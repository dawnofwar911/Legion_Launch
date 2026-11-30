using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace LegionDeck.Core.Services;

/// <summary>
/// Self-update from GitHub Releases (CI publishes v1.0.&lt;commit count&gt; on every push to main).
/// Install: download the zip, then an elevated PowerShell step waits for LegionDeck to exit,
/// mirrors the files into the install folder and starts LegionDeck again (un-elevated).
/// </summary>
public class UpdateService
{
    private const string LatestUrl = "https://api.github.com/repos/dawnofwar911/Legion_Launch/releases/latest";
    private static readonly HttpClient Http = CreateClient();

    public record Release(Version Version, string Tag, string ZipUrl);

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LegionDeck-Updater");
        return c;
    }

    public static Version CurrentVersion =>
        Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 0);

    /// <summary>True when the build wasn't stamped with a version (1.0.0), so "up to date" can't be judged.</summary>
    public static bool IsUnversionedBuild => CurrentVersion.Major == 1 && CurrentVersion.Minor == 0 && CurrentVersion.Build <= 0;

    /// <summary>Result of the last check: whether it reached GitHub, and the newest version it saw.</summary>
    public bool LastCheckSucceeded { get; private set; }
    public Version? LatestSeen { get; private set; }

    /// <summary>The latest release if it's newer than this build, else null.</summary>
    public async Task<Release?> CheckAsync()
    {
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(LatestUrl));
            var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v'), out var latest)) return null;
            string? zip = null;
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
                if (a.GetProperty("name").GetString()?.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) == true)
                    zip = a.GetProperty("browser_download_url").GetString();
            var current = CurrentVersion;
            var cur = new Version(current.Major, current.Minor, Math.Max(current.Build, 0));
            var lat = new Version(latest.Major, latest.Minor, Math.Max(latest.Build, 0));
            LatestSeen = lat;
            LastCheckSucceeded = true;
            Log($"Update check: running {cur}, latest {lat}.");
            return zip != null && lat > cur ? new Release(lat, tag, zip) : null;
        }
        catch (Exception ex) { Log($"Update check failed: {ex.Message}"); return null; }
    }

    /// <summary>Downloads and stages the release, then starts the elevated installer. The caller should exit the app.</summary>
    public async Task<bool> InstallAsync(Release release, IProgress<double>? progress = null)
    {
        try
        {
            var work = Path.Combine(Path.GetTempPath(), "LegionDeckUpdate");
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            var zipPath = Path.Combine(work, "update.zip");

            using (var resp = await Http.GetAsync(release.ZipUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? -1;
                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var dst = File.Create(zipPath);
                var buf = new byte[1 << 16];
                long done = 0; int n;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }

            var staged = Path.Combine(work, "files");
            ZipFile.ExtractToDirectory(zipPath, staged);
            if (!File.Exists(Path.Combine(staged, "LegionDeck.GUI.exe"))) { Log("Update zip has no LegionDeck.GUI.exe; aborting."); return false; }

            var installDir = AppContext.BaseDirectory.TrimEnd('\\');
            var script = Path.Combine(work, "install.ps1");
            File.WriteAllText(script, $@"
$ErrorActionPreference = 'Stop'
try {{
  Wait-Process -Id {Environment.ProcessId} -Timeout 30 -ErrorAction SilentlyContinue
  Get-Process LegionDeck.GUI, LegionDeck.CLI -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Milliseconds 500
  robocopy '{staged}' '{installDir}' /MIR /NFL /NDL /NJH /NJS /NP /R:2 /W:1 | Out-Null
  if ($LASTEXITCODE -ge 8) {{ throw ""robocopy failed ($LASTEXITCODE)"" }}
  # explorer.exe starts it un-elevated, as the signed-in user.
  Start-Process explorer.exe '{Path.Combine(installDir, "LegionDeck.GUI.exe")}'
}} catch {{
  Write-Host $_ -ForegroundColor Red
  Read-Host 'LegionDeck update failed. Press Enter to close'
}}
");
            Log($"Installing {release.Tag} into {installDir}.");
            Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"")
            {
                UseShellExecute = true,
                Verb = "runas", // Program Files needs admin: one UAC prompt
            });
            return true;
        }
        catch (Exception ex) { Log($"Update install failed: {ex.Message}"); return false; }
    }

    private static void Log(string message)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [Update] {message}\n");
        }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
    }
}
