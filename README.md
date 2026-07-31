# Meeting Recorder

A tiny Windows app that records **both sides of a meeting** (Teams, Zoom, Google
Meet — anything you can hear on your PC) plus **your own voice**, and saves it
as a single MP3 file you can put anywhere.

No settings to change in Teams. No drivers. Just press **Record** before the
call and **Stop and save** after.

## Easiest install (recommended)

1. Go to the [**Releases**](../../releases/latest) page and download
   **`MeetingRecorder.exe`**.
2. Put it anywhere (Desktop is fine) and double-click it.
3. The first time, Windows will show a blue "Windows protected your PC" screen
   because the app isn't from the Microsoft Store — click **More info**, then
   **Run anyway**. (This happens once.)

## Or: install from this repo

1. Click the green **Code** button above → **Download ZIP**, and unzip it.
2. Double-click **`Install Meeting Recorder.bat`**.
3. A "Meeting Recorder" shortcut appears on your Desktop and Start Menu.

## How to use it

1. Open Meeting Recorder **before** (or during) your call. It automatically
   picks the speaker and microphone your PC uses for calls — you normally don't
   need to touch the dropdowns.
2. Press the green **⏺ Record** button.
3. Join the meeting like normal.
   - The **top bar** moves when people in the meeting talk.
   - The **bottom bar** moves when *you* talk.
   - If the top bar never moves while someone is speaking, the meeting is
     playing through a different speaker — pick the right one in the top
     dropdown (the one you actually hear the call through), then press Record
     again.
4. **Your mic starts muted in the recording.** When you unmute yourself in
   the meeting to talk, press the orange **🔊 Unmute** button too (or hit
   **Ctrl+Alt+M** from any window) so your voice goes into the recording;
   press it again (or Ctrl+Alt+M) when you re-mute in the meeting. Orange
   button = your mic is NOT being recorded. Meeting audio records the whole
   time either way.
5. When the meeting ends, press **⏹ Stop and save** and choose where to save
   the MP3.

That's it. The MP3 has everything mixed together, ready to share or transcribe.

## Good to know

- **No microphone? No problem** — the app records the meeting audio anyway;
  only your own voice is left out.

- **Your volume knob doesn't matter** — the recording is taken digitally, so it
  sounds the same even if your speakers are quiet. Muting the *meeting app's
  speaker* does silence the recording, though.
- **Everything your PC plays gets recorded** while you record — close music or
  videos in other windows.
- If you switch to a **Bluetooth headset mid-call**, the app keeps recording
  the old device — stop, click "refresh device list", and start again.
- Recording keeps your PC awake, so a long meeting won't be cut off by sleep.
- **Updates are built in** — click *"check for updates"* at the bottom of the
  window and the app fetches the newest version and restarts itself.
- **Ask before you record.** Follow your company's policy and local law on
  recording calls — this app does not announce that it's recording.

## For developers

C# / .NET 8 WinForms + [NAudio](https://github.com/naudio/NAudio).
Meeting audio is captured with WASAPI loopback on the selected output device,
the mic as a second WASAPI stream; both are downmixed to mono, resampled to
44.1 kHz, mixed, and written to WAV, then encoded to MP3 with Windows Media
Foundation on stop.

```
dotnet publish src/MeetingRecorder/MeetingRecorder.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Tag a `v*` release to make GitHub Actions build and attach the exe.
