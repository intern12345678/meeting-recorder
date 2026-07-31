using NAudio.CoreAudioApi;

namespace MeetingRecorder;

public sealed class MainForm : Form
{
    private readonly ComboBox _speakerCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380 };
    private readonly ComboBox _micCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380 };
    private readonly ProgressBar _speakerLevel = new() { Width = 380, Height = 10, Maximum = 100, Style = ProgressBarStyle.Continuous };
    private readonly ProgressBar _micLevel = new() { Width = 380, Height = 10, Maximum = 100, Style = ProgressBarStyle.Continuous };
    private readonly Button _recordButton = new() { Width = 380, Height = 64, Font = new Font("Segoe UI", 14f, FontStyle.Bold) };
    private readonly Button _muteButton = new() { Width = 380, Height = 42, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
    private readonly Label _timeLabel = new() { AutoSize = true, Font = new Font("Segoe UI", 22f, FontStyle.Bold), Text = "00:00:00" };
    private readonly Label _statusLabel = new() { AutoSize = true, ForeColor = Color.DimGray, Text = "Pick your devices (already set to your defaults), then press Record." };
    private readonly LinkLabel _refreshLink = new() { AutoSize = true, Text = "refresh device list" };
    private readonly LinkLabel _updateLink = new() { AutoSize = true };
    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 100 };

    private readonly AudioRecorder _recorder = new();
    private List<MMDevice> _speakers = new();
    private List<MMDevice> _mics = new();
    private bool _busySaving;

    public MainForm()
    {
        Text = "Meeting Recorder";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        ClientSize = new Size(420, 436);
        Font = new Font("Segoe UI", 9.5f);

        var speakerCaption = new Label { AutoSize = true, Text = "Meeting audio  (the speaker/headphones you hear the call through):" };
        var micCaption = new Label { AutoSize = true, Text = "Your microphone:" };

        int x = 20, y = 14;
        speakerCaption.Location = new Point(x, y); y += 22;
        _speakerCombo.Location = new Point(x, y); y += 28;
        _speakerLevel.Location = new Point(x, y); y += 20;
        micCaption.Location = new Point(x, y); y += 22;
        _micCombo.Location = new Point(x, y); y += 28;
        _micLevel.Location = new Point(x, y); y += 18;
        _refreshLink.Location = new Point(x, y); y += 28;
        _timeLabel.Location = new Point(x + 110, y); y += 46;
        _recordButton.Location = new Point(x, y); y += 74;
        _muteButton.Location = new Point(x, y); y += 50;
        _statusLabel.Location = new Point(x, y);
        _statusLabel.MaximumSize = new Size(380, 0);
        _updateLink.Location = new Point(x, ClientSize.Height - 24);
        _updateLink.Text = UpdateLinkIdleText;

        Controls.AddRange(new Control[]
        {
            speakerCaption, _speakerCombo, _speakerLevel,
            micCaption, _micCombo, _micLevel,
            _refreshLink, _timeLabel, _recordButton, _muteButton, _statusLabel, _updateLink
        });

        SetIdleLook();
        _recordButton.Click += async (_, _) => await ToggleRecording();
        _muteButton.Click += (_, _) => ToggleMicMute();
        _refreshLink.LinkClicked += (_, _) => LoadDevices();
        _updateLink.LinkClicked += async (_, _) => await CheckForUpdates();
        _uiTimer.Tick += (_, _) => UpdateMeters();
        _uiTimer.Start();
        _recorder.Failed += () => BeginInvoke(OnCaptureFailure);
        FormClosing += OnFormClosing;

        LoadDevices();
    }

    private void LoadDevices()
    {
        if (_recorder.IsRecording) return;
        var enumerator = new MMDeviceEnumerator();
        _speakers = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        _mics = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList();

        FillCombo(_speakerCombo, _speakers, DefaultId(enumerator, DataFlow.Render));
        FillCombo(_micCombo, _mics, DefaultId(enumerator, DataFlow.Capture));

        if (_mics.Count == 0)
        {
            _micCombo.Items.Add("(no microphone — your voice won't be recorded)");
            _micCombo.SelectedIndex = 0;
        }

        if (_speakers.Count == 0)
        {
            _statusLabel.Text = "No speaker/headphones found — plug one in, then click 'refresh device list'.";
            _recordButton.Enabled = false;
        }
        else
        {
            _recordButton.Enabled = true;
            _statusLabel.Text = _mics.Count == 0
                ? "No microphone found — recording will capture the meeting audio only.\nPress Record when ready."
                : "Pick your devices (already set to your defaults), then press Record.";
        }
    }

    private bool HasMic => _mics.Count > 0;

    private static string? DefaultId(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        // Teams/Zoom use the "communications" default device; fall back to the media default.
        try { return enumerator.GetDefaultAudioEndpoint(flow, Role.Communications).ID; }
        catch
        {
            try { return enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia).ID; }
            catch { return null; }
        }
    }

    private static void FillCombo(ComboBox combo, List<MMDevice> devices, string? defaultId)
    {
        combo.Items.Clear();
        int selected = 0;
        for (int i = 0; i < devices.Count; i++)
        {
            combo.Items.Add(devices[i].FriendlyName);
            if (devices[i].ID == defaultId) selected = i;
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = selected;
    }

    private async Task ToggleRecording()
    {
        if (_busySaving) return;
        if (!_recorder.IsRecording)
        {
            try
            {
                string wav = Path.Combine(Path.GetTempPath(), $"MeetingRecorder_{DateTime.Now:yyyyMMdd_HHmmss}.wav");
                _recorder.Start(_speakers[_speakerCombo.SelectedIndex],
                                HasMic ? _mics[_micCombo.SelectedIndex] : null, wav);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not start recording:\n\n" + ex.Message,
                    "Meeting Recorder", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            SetRecordingLook();
        }
        else
        {
            await StopAndSave();
        }
    }

    private async Task StopAndSave()
    {
        _busySaving = true;
        _recordButton.Enabled = false;
        _statusLabel.Text = "Finishing up and converting to MP3…";
        var duration = _recorder.Elapsed;
        await Task.Run(_recorder.Stop);

        string mp3Temp = Path.ChangeExtension(_recorder.WavPath!, ".mp3");
        try
        {
            await Task.Run(() => _recorder.EncodeToMp3(mp3Temp));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                $"Converting to MP3 failed ({ex.Message}).\n\nThe raw recording was kept here:\n{_recorder.WavPath}",
                "Meeting Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            SetIdleLook();
            _busySaving = false;
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "Save your meeting recording",
            Filter = "MP3 audio|*.mp3",
            FileName = $"Meeting_{DateTime.Now:yyyy-MM-dd_HH-mm}.mp3",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        string finalPath;
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            finalPath = dialog.FileName;
        }
        else
        {
            var fallbackDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Meeting Recordings");
            Directory.CreateDirectory(fallbackDir);
            finalPath = Path.Combine(fallbackDir, Path.GetFileName(dialog.FileName));
        }
        try
        {
            File.Move(mp3Temp, finalPath, overwrite: true);
            _recorder.DeleteWav();
            _statusLabel.Text = $"Saved {duration:hh\\:mm\\:ss} recording to:\n{finalPath}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not save to that location ({ex.Message}).\nThe MP3 is here:\n{mp3Temp}",
                "Meeting Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        SetIdleLook();
        _busySaving = false;
    }

    private void OnCaptureFailure()
    {
        if (!_recorder.IsRecording) return;
        MessageBox.Show(this,
            "An audio device stopped responding (was it unplugged?).\n" +
            "The recording up to this point will be saved.",
            "Meeting Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        _ = StopAndSave();
    }

    private async void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_recorder.IsRecording) return;
        e.Cancel = true;
        var answer = MessageBox.Show(this, "You're still recording. Stop and save the recording?",
            "Meeting Recorder", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer == DialogResult.Yes) await StopAndSave();
    }

    // Global hotkey: Ctrl+Alt+M (NOT Ctrl+Shift+M — that's Teams' own mute key,
    // and a global registration would steal it from Teams).
    private const int HotkeyId = 1;
    private const int WM_HOTKEY = 0x0312;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterHotKey(Handle, HotkeyId, 0x0002 | 0x0001 /* Ctrl+Alt */, (uint)Keys.M);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotKey(Handle, HotkeyId);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && (int)m.WParam == HotkeyId) ToggleMicMute();
        base.WndProc(ref m);
    }

    private void ToggleMicMute()
    {
        if (!_recorder.IsRecording || !HasMic) return;
        _recorder.MicMuted = !_recorder.MicMuted;
        UpdateMuteLook();
    }

    private void UpdateMuteLook()
    {
        if (_recorder.IsRecording && HasMic && _recorder.MicMuted)
        {
            _muteButton.Text = "🔊  Unmute — your mic is NOT being recorded   (Ctrl+Alt+M)";
            _muteButton.BackColor = Color.DarkOrange;
            _muteButton.ForeColor = Color.White;
        }
        else
        {
            _muteButton.Text = "🔇  Mute my mic in the recording   (Ctrl+Alt+M)";
            _muteButton.BackColor = Color.Gainsboro;
            _muteButton.ForeColor = Color.Black;
        }
    }

    private static string UpdateLinkIdleText => $"v{Updater.Fmt(Updater.Current)} — check for updates";

    private async Task CheckForUpdates()
    {
        if (_recorder.IsRecording || _busySaving) return;
        _updateLink.Enabled = false;
        _updateLink.Text = "checking for updates…";
        try
        {
            var found = await Updater.CheckAsync();
            if (found == null)
            {
                _updateLink.Text = $"v{Updater.Fmt(Updater.Current)} — you're up to date";
                return;
            }
            var answer = MessageBox.Show(this,
                $"A new version is available: {Updater.Fmt(found.Value.Version)} " +
                $"(you have {Updater.Fmt(Updater.Current)}).\n\n" +
                "Download it and restart the app now?",
                "Meeting Recorder", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
            {
                _updateLink.Text = UpdateLinkIdleText;
                return;
            }
            _recordButton.Enabled = false;
            _updateLink.Text = "updating…";
            var progress = new Progress<string>(s => _statusLabel.Text = s);
            await Updater.DownloadAndRestartAsync(found.Value.Url, progress);
            // app restarts; nothing more to do here
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not update:\n\n" + ex.Message +
                "\n\nYou can also download the newest version yourself from\n" +
                "github.com/intern12345678/meeting-recorder/releases",
                "Meeting Recorder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _updateLink.Text = UpdateLinkIdleText;
            _recordButton.Enabled = true;
        }
        finally
        {
            _updateLink.Enabled = !_recorder.IsRecording;
        }
    }

    private void UpdateMeters()
    {
        if (_recorder.IsRecording)
        {
            _speakerLevel.Value = (int)Math.Min(100, _recorder.LoopbackPeak * 130);
            _micLevel.Value = (int)Math.Min(100, _recorder.MicPeak * 130);
            _timeLabel.Text = _recorder.Elapsed.ToString(@"hh\:mm\:ss");
        }
        else
        {
            _speakerLevel.Value = 0;
            _micLevel.Value = 0;
        }
    }

    private void SetRecordingLook()
    {
        _recordButton.Text = "⏹  Stop and save";
        _recordButton.BackColor = Color.Firebrick;
        _recordButton.ForeColor = Color.White;
        _muteButton.Enabled = HasMic;
        UpdateMuteLook();
        _speakerCombo.Enabled = _micCombo.Enabled = _refreshLink.Enabled = _updateLink.Enabled = false;
        _statusLabel.Text = HasMic
            ? "Recording. Your mic starts MUTED — press the orange button (or\nCtrl+Alt+M) to put your voice in the recording. The top bar moves when\npeople in the meeting talk; if it never moves, check that the meeting\nis using the speaker selected above."
            : "Recording meeting audio (no microphone). The top bar moves when\npeople in the meeting talk; if it never moves, check that the meeting\nis using the speaker selected above.";
    }

    private void SetIdleLook()
    {
        _recordButton.Text = "⏺  Record";
        _recordButton.BackColor = Color.FromArgb(0, 120, 60);
        _recordButton.ForeColor = Color.White;
        _recordButton.Enabled = true;
        _muteButton.Enabled = false;
        UpdateMuteLook();
        _speakerCombo.Enabled = _micCombo.Enabled = _refreshLink.Enabled = _updateLink.Enabled = true;
        _timeLabel.Text = "00:00:00";
        if (string.IsNullOrEmpty(_statusLabel.Text) || _statusLabel.Text.StartsWith("Recording"))
            _statusLabel.Text = "Pick your devices (already set to your defaults), then press Record.";
    }
}
