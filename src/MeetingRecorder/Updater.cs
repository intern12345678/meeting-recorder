using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;

namespace MeetingRecorder;

/// <summary>
/// Self-update from GitHub releases: check the latest tag, download the new
/// single-file exe, swap it in (running exe is renamed to .old, which the next
/// launch deletes), and restart.
/// </summary>
public static class Updater
{
    private const string Repo = "intern12345678/meeting-recorder";
    private const string AssetName = "MeetingRecorder.exe";

    public static Version Current => typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);

    public static string Fmt(Version v) => v.Build >= 0 ? v.ToString(3) : v.ToString(2);

    /// <summary>Delete the leftover .old exe from a previous update, if any.</summary>
    public static void CleanupOldVersion()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe != null && File.Exists(exe + ".old")) File.Delete(exe + ".old");
        }
        catch { /* still locked by the old process exiting; next launch gets it */ }
    }

    /// <summary>Returns the newer version and its download URL, or null if up to date.</summary>
    public static async Task<(Version Version, string Url)?> CheckAsync()
    {
        using var http = NewClient();
        var json = await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest");
        using var doc = JsonDocument.Parse(json);
        var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return null;

        string? url = null;
        foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
            if (asset.GetProperty("name").GetString() == AssetName)
                url = asset.GetProperty("browser_download_url").GetString();
        if (url == null) return null;

        var current = Normalize(Current);
        return Normalize(latest) > current ? (Normalize(latest), url) : null;
    }

    /// <summary>Downloads the new exe, swaps it in, and restarts the app.</summary>
    public static async Task DownloadAndRestartAsync(string url, IProgress<string> progress)
    {
        var exe = Environment.ProcessPath
                  ?? throw new InvalidOperationException("Can't locate the running app file");
        var temp = Path.Combine(Path.GetTempPath(), "MeetingRecorder.update.exe");

        using (var http = NewClient())
        using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? -1;
            await using var source = await response.Content.ReadAsStreamAsync();
            await using var dest = File.Create(temp);
            var buffer = new byte[1 << 16];
            long done = 0, lastReported = 0;
            int n;
            while ((n = await source.ReadAsync(buffer)) > 0)
            {
                await dest.WriteAsync(buffer.AsMemory(0, n));
                done += n;
                if (done - lastReported > 2 << 20)
                {
                    lastReported = done;
                    progress.Report(total > 0
                        ? $"Downloading update… {done / 1048576} of {total / 1048576} MB"
                        : $"Downloading update… {done / 1048576} MB");
                }
            }
        }

        progress.Report("Installing update and restarting…");
        var old = exe + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(exe, old);                       // a running exe can be renamed, not overwritten
        try { File.Move(temp, exe); }
        catch { File.Move(old, exe); throw; }      // put the old one back if the swap fails

        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        Application.Exit();
    }

    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(v.Build, 0));

    private static HttpClient NewClient()
    {
        var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("MeetingRecorder", Fmt(Current)));
        return http;
    }
}
