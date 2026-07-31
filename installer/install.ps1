# Meeting Recorder installer
# Downloads the latest released MeetingRecorder.exe and puts a shortcut on the Desktop.
$ErrorActionPreference = "Stop"
$repo = "intern12345678/meeting-recorder"
$installDir = Join-Path $env:LOCALAPPDATA "MeetingRecorder"

Write-Host ""
Write-Host "Installing Meeting Recorder..." -ForegroundColor Cyan

try {
    $release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest"
} catch {
    Write-Host "Could not reach GitHub to download the app. Are you online?" -ForegroundColor Red
    exit 1
}
$asset = $release.assets | Where-Object { $_.name -eq "MeetingRecorder.exe" } | Select-Object -First 1
if (-not $asset) {
    Write-Host "No MeetingRecorder.exe found in the latest release." -ForegroundColor Red
    exit 1
}

New-Item -ItemType Directory -Force -Path $installDir | Out-Null
$exePath = Join-Path $installDir "MeetingRecorder.exe"
Write-Host "Downloading $($release.tag_name)..."
Invoke-WebRequest $asset.browser_download_url -OutFile $exePath

# Desktop + Start Menu shortcuts
$shell = New-Object -ComObject WScript.Shell
foreach ($where in @([Environment]::GetFolderPath("Desktop"),
                     (Join-Path ([Environment]::GetFolderPath("Programs")) ""))) {
    $lnk = $shell.CreateShortcut((Join-Path $where "Meeting Recorder.lnk"))
    $lnk.TargetPath = $exePath
    $lnk.WorkingDirectory = $installDir
    $lnk.Description = "Record meeting audio to MP3"
    $lnk.Save()
}

Write-Host ""
Write-Host "Done! 'Meeting Recorder' is now on your Desktop and in the Start Menu." -ForegroundColor Green
Write-Host "Windows may warn about an app from an unknown publisher the first time you"
Write-Host "open it - click 'More info' then 'Run anyway'."
