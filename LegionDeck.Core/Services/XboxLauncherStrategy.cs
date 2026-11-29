using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using static LegionDeck.Core.Services.LocalLibraryService;

namespace LegionDeck.Core.Services;

public class XboxLauncherStrategy : ILauncherStrategy
{
    public bool CanHandle(string source) => source?.ToLower() == "xbox";

    public Task LaunchAsync(InstalledGame game)
    {
        if (!game.IsInstalled)
        {
            Start(game, $"msxbox://game/?productId={game.Id}", "Installing");
            return Task.CompletedTask;
        }

        // 1. The Xbox app's launch link (needs the Executable Id from MicrosoftGame.config).
        if (!string.IsNullOrEmpty(game.LaunchUri) && !game.LaunchUri.StartsWith("ms-windows-store:", StringComparison.OrdinalIgnoreCase))
        {
            Start(game, game.LaunchUri, "Launching");
            return Task.CompletedTask;
        }

        // 2. The game's own exe from its install folder (GDK games run directly).
        var exe = FindGameExe(game.InstallPath);
        if (exe != null)
        {
            LocalLibraryService.Log($"[Xbox] Launching {game.Name} via exe: {exe}");
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
            return Task.CompletedTask;
        }

        // 3. The game's page in the Xbox app (has a Play button), never the Store page.
        Start(game, $"msxbox://game/?productId={game.Id}", "Opening Xbox app for");
        return Task.CompletedTask;
    }

    private static void Start(InstalledGame game, string uri, string verb)
    {
        LocalLibraryService.Log($"[Xbox] {verb} {game.Name} via URI: {uri}");
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }

    /// <summary>gamelaunchhelper.exe if present, else the Executable Name from MicrosoftGame.config.</summary>
    private static string? FindGameExe(string? installPath)
    {
        if (string.IsNullOrEmpty(installPath) || !Directory.Exists(installPath)) return null;
        try
        {
            foreach (var dir in new[] { Path.Combine(installPath, "Content"), installPath })
            {
                if (!Directory.Exists(dir)) continue;
                var helper = Path.Combine(dir, "gamelaunchhelper.exe");
                if (File.Exists(helper)) return helper;

                var config = Path.Combine(dir, "MicrosoftGame.config");
                if (!File.Exists(config)) continue;
                var m = Regex.Match(File.ReadAllText(config), "<Executable\\b[^>]*?\\bName=\"([^\"]+)\"", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (m.Success)
                {
                    var exe = Path.Combine(dir, m.Groups[1].Value);
                    if (File.Exists(exe)) return exe;
                }
            }
        }
        catch (Exception ex) { LocalLibraryService.Log($"[Xbox] Exe lookup failed: {ex.Message}"); }
        return null;
    }
}
