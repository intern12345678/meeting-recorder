using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MeetingRecorder;

/// <summary>
/// Captures the meeting audio (WASAPI loopback of the speaker device) plus the
/// user's microphone, mixes both to mono 44.1 kHz, and writes a WAV file.
/// Call <see cref="EncodeToMp3"/> after stopping to get the final mp3.
/// </summary>
public sealed class AudioRecorder : IDisposable
{
    private const int SampleRate = 44100;

    private WasapiLoopbackCapture? _loopback;
    private WasapiCapture? _mic;
    private WasapiOut? _silencePlayer;   // keeps loopback delivering data even when the call is quiet
    private BufferedWaveProvider? _loopbackBuffer;
    private BufferedWaveProvider? _micBuffer;
    private SampleToWaveProvider16? _mixedOutput;
    private WaveFileWriter? _writer;
    private Thread? _writerThread;
    private readonly Stopwatch _clock = new();
    private volatile bool _recording;

    public float LoopbackPeak { get; private set; }
    public float MicPeak { get; private set; }

    /// <summary>While true, the mic channel is written as silence (meeting audio unaffected).</summary>
    public bool MicMuted { get; set; }
    public TimeSpan Elapsed => _clock.Elapsed;
    public string? WavPath { get; private set; }
    public Exception? CaptureError { get; private set; }
    public event Action? Failed;

    public bool IsRecording => _recording;

    /// <param name="micDevice">May be null — recording then captures meeting audio only.</param>
    public void Start(MMDevice speakerDevice, MMDevice? micDevice, string wavPath)
    {
        if (_recording) throw new InvalidOperationException("Already recording");
        WavPath = wavPath;
        CaptureError = null;
        MicMuted = true;    // every recording starts with the mic muted; user unmutes deliberately

        _loopback = new WasapiLoopbackCapture(speakerDevice);
        _loopbackBuffer = MakeBuffer(_loopback.WaveFormat);
        _loopback.DataAvailable += (_, e) =>
        {
            _loopbackBuffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
            LoopbackPeak = Peak(e.Buffer, e.BytesRecorded, _loopback.WaveFormat);
        };
        _loopback.RecordingStopped += (_, e) => OnCaptureStopped(e.Exception);

        if (micDevice != null)
        {
            _mic = new WasapiCapture(micDevice);
            _micBuffer = MakeBuffer(_mic.WaveFormat);
            _mic.DataAvailable += (_, e) =>
            {
                // Feed zeros while muted so the mic stream keeps its timing in the mix.
                if (MicMuted) Array.Clear(e.Buffer, 0, e.BytesRecorded);
                _micBuffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
                MicPeak = MicMuted ? 0 : Peak(e.Buffer, e.BytesRecorded, _mic.WaveFormat);
            };
            _mic.RecordingStopped += (_, e) => OnCaptureStopped(e.Exception);
        }

        var mixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 1))
        {
            ReadFully = true
        };
        mixer.AddMixerInput(ToMono44100(_loopbackBuffer));
        if (_micBuffer != null) mixer.AddMixerInput(ToMono44100(_micBuffer));
        _mixedOutput = new SampleToWaveProvider16(mixer);

        _writer = new WaveFileWriter(wavPath, _mixedOutput.WaveFormat);

        // WASAPI loopback goes silent (no callbacks) when nothing is playing on the
        // device; playing silence guarantees a steady stream so the mix stays aligned.
        _silencePlayer = new WasapiOut(speakerDevice, AudioClientShareMode.Shared, false, 200);
        _silencePlayer.Init(new SilenceProvider(WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2)));
        _silencePlayer.Play();

        _recording = true;
        _clock.Restart();
        _loopback.StartRecording();
        _mic?.StartRecording();

        _writerThread = new Thread(WriterLoop) { IsBackground = true, Name = "wav-writer" };
        _writerThread.Start();
        KeepSystemAwake(true);
    }

    /// <summary>Stops capture and finalizes the WAV. Safe to call more than once.</summary>
    public void Stop()
    {
        if (!_recording) return;
        _recording = false;
        _clock.Stop();
        try { _loopback?.StopRecording(); } catch { /* device may be gone */ }
        try { _mic?.StopRecording(); } catch { }
        try { _silencePlayer?.Stop(); } catch { }
        _writerThread?.Join(3000);
        DrainRemainder();
        _writer?.Dispose();
        _writer = null;
        _loopback?.Dispose(); _loopback = null;
        _mic?.Dispose(); _mic = null;
        _silencePlayer?.Dispose(); _silencePlayer = null;
        KeepSystemAwake(false);
    }

    public void EncodeToMp3(string mp3Path)
    {
        if (WavPath == null || !File.Exists(WavPath))
            throw new InvalidOperationException("No recording to encode");
        using var reader = new WaveFileReader(WavPath);
        MediaFoundationEncoder.EncodeToMp3(reader, mp3Path, 128000);
    }

    public void DeleteWav()
    {
        try { if (WavPath != null && File.Exists(WavPath)) File.Delete(WavPath); } catch { }
    }

    public void Dispose() => Stop();

    // ---- internals -------------------------------------------------------

    private static BufferedWaveProvider MakeBuffer(WaveFormat format) => new(format)
    {
        BufferDuration = TimeSpan.FromSeconds(10),
        DiscardOnBufferOverflow = true
    };

    private static ISampleProvider ToMono44100(IWaveProvider source)
    {
        ISampleProvider samples = source.ToSampleProvider();
        if (samples.WaveFormat.Channels > 1)
            samples = new DownmixToMonoProvider(samples);
        if (samples.WaveFormat.SampleRate != SampleRate)
            samples = new WdlResamplingSampleProvider(samples, SampleRate);
        return samples;
    }

    /// <summary>
    /// Writes mixed audio to the WAV paced by the wall clock, so the file length
    /// tracks real time even if one device briefly under-delivers.
    /// </summary>
    private void WriterLoop()
    {
        var buffer = new byte[SampleRate * 2]; // 1 second of 16-bit mono
        long samplesWritten = 0;
        while (_recording)
        {
            Thread.Sleep(100);
            long target = (long)(_clock.Elapsed.TotalSeconds * SampleRate);
            while (samplesWritten < target && _recording)
            {
                int want = (int)Math.Min(target - samplesWritten, SampleRate) * 2;
                int got = _mixedOutput!.Read(buffer, 0, want);
                if (got <= 0) break;
                lock (this) { _writer?.Write(buffer, 0, got); }
                samplesWritten += got / 2;
            }
        }
    }

    /// <summary>Flush whatever is still buffered after capture stops (up to 10 s).</summary>
    private void DrainRemainder()
    {
        if (_writer == null || _mixedOutput == null) return;
        int remaining = Math.Max(_loopbackBuffer?.BufferedBytes ?? 0, _micBuffer?.BufferedBytes ?? 0);
        if (remaining <= 0) return;
        var buffer = new byte[SampleRate * 2];
        // Rough conversion: buffered source bytes -> mono 16-bit samples is bounded
        // by 10 s; just pull until both source buffers are empty.
        while ((_loopbackBuffer?.BufferedBytes ?? 0) > 0 || (_micBuffer?.BufferedBytes ?? 0) > 0)
        {
            int got = _mixedOutput.Read(buffer, 0, buffer.Length);
            if (got <= 0) break;
            lock (this) { _writer.Write(buffer, 0, got); }
        }
    }

    private void OnCaptureStopped(Exception? ex)
    {
        if (ex != null && _recording)
        {
            CaptureError = ex;
            Failed?.Invoke();
        }
    }

    private static float Peak(byte[] buffer, int bytes, WaveFormat format)
    {
        float peak = 0;
        if (format.BitsPerSample == 32)
        {
            for (int i = 0; i + 3 < bytes; i += 4)
            {
                float v = Math.Abs(BitConverter.ToSingle(buffer, i));
                if (v > peak) peak = v;
            }
        }
        else if (format.BitsPerSample == 16)
        {
            for (int i = 0; i + 1 < bytes; i += 2)
            {
                float v = Math.Abs(BitConverter.ToInt16(buffer, i) / 32768f);
                if (v > peak) peak = v;
            }
        }
        return Math.Min(peak, 1f);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    private static void KeepSystemAwake(bool on)
    {
        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001;
        SetThreadExecutionState(on ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED : ES_CONTINUOUS);
    }
}

/// <summary>Averages any number of channels down to mono.</summary>
internal sealed class DownmixToMonoProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private float[] _sourceBuffer = Array.Empty<float>();

    public DownmixToMonoProvider(ISampleProvider source)
    {
        _source = source;
        _channels = source.WaveFormat.Channels;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        int needed = count * _channels;
        if (_sourceBuffer.Length < needed) _sourceBuffer = new float[needed];
        int got = _source.Read(_sourceBuffer, 0, needed);
        int frames = got / _channels;
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            for (int c = 0; c < _channels; c++) sum += _sourceBuffer[f * _channels + c];
            buffer[offset + f] = sum / _channels;
        }
        return frames;
    }
}
