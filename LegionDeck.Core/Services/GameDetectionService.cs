using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LegionDeck.Core.Models;

namespace LegionDeck.Core.Services;

public class GameDetectionService
{
    private readonly GameProcessMonitor _monitor;
    private readonly LibraryCacheService _cacheService;
    private readonly ConfigService _configService;
    private List<LocalLibraryService.InstalledGame> _allGames = new();
        private Dictionary<int, LocalLibraryService.InstalledGame> _runningGames = new();
        
        // Store original settings to restore
        private string? _originalResolution; 
        
        // Mapping of common process names to game names
        private static readonly Dictionary<string, string> _executableOverrides = new(StringComparer.OrdinalIgnoreCase)
        {
            { "bf6", "Battlefield 6" },
            { "FallGuys_client_game", "Fall Guys" },
            { "FortniteClient-Win64-Shipping", "Fortnite" },
            { "Overwatch", "Overwatch 2" },
            { "Wow", "World of Warcraft" },
            { "WowClassic", "World of Warcraft" },
            { "Diablo III", "Diablo III" },
            { "Diablo IV", "Diablo IV" },
            { "StarCraftII", "StarCraft II" }
        };
    
            public event Action<LocalLibraryService.InstalledGame>? GameStarted;
            public event Action<LocalLibraryService.InstalledGame>? GameStopped;
        
            public GameDetectionService(GameProcessMonitor monitor, LibraryCacheService cacheService, ConfigService configService)
            {
                _monitor = monitor;
                _cacheService = cacheService;
                _configService = configService;
                _monitor.ProcessStarted += OnProcessStarted;
                _monitor.ProcessStopped += OnProcessStopped;
                
                _ = LoadGamesAsync();
            }
        
            private async Task LoadGamesAsync()
            {
                var sources = new[] { "Steam", "Xbox", "Ubisoft", "EA", "Epic", "Battle.net" };
                var all = new List<LocalLibraryService.InstalledGame>();
                // Installed games first: the store caches are owned-game lists and often have no
                // install path (or miss the game entirely), so a launched game's exe never matched.
                try
                {
                    var installed = await new LocalLibraryService().GetInstalledGamesAsync();
                    all.AddRange(installed.Where(g => !string.IsNullOrEmpty(g.InstallPath)));
                    Log($"GameDetectionService: {all.Count} installed games with install folders.");
                }
                catch (Exception ex) { Log($"GameDetectionService: installed-games scan failed: {ex.Message}"); }
                foreach (var source in sources)
                {
                    all.AddRange(await _cacheService.LoadLibraryAsync(source));
                }
                _allGames = all;
                Log($"GameDetectionService: Loaded {_allGames.Count} games from cache for matching.");
            }
        
            private void OnProcessStarted(string processName, int pid, string? executablePath)
            {
                // Try to match process to a game
                var game = MatchProcessToGame(processName, pid, executablePath, out var matchedByPath);
                if (game != null)
                {
                    bool isNewGame = !_runningGames.Values.Any(g => g.Id == game.Id);
                    _runningGames[pid] = game;
                    Log($"[GAME DETECTED] {game.Name} (Source: {game.Source}, PID: {pid})");
                    
                    if (isNewGame)
                    {
                        // Get user preference for this game
                        var profile = _configService.GetProfile(game.Id);

                        if (GoTweaks.GoTweaksService.Instance.IsAvailable)
                        {
                            // GoTweaks owns power/TDP via its own per-game profiles. Make sure it
                            // treats this exe as a game, then stay out of its way.
                            // Only hand GoTweaks exes we matched by install folder. A name-only match can be
                            // wrong, and a wrong entry makes GoTweaks treat that app as a game.
                            if (matchedByPath && !string.IsNullOrEmpty(executablePath))
                            {
                                var exe = executablePath;
                                _ = Task.Run(async () =>
                                {
                                    var ok = await GoTweaks.GoTweaksService.Instance.RegisterGameExecutableAsync(exe);
                                    Log($"GoTweaks: registered {exe} as a game: {ok}");
                                });
                            }
                        }
                        else
                        {
                            Log($"Applying per-game power mode: {(LenovoPowerService.PowerMode)profile.PowerMode}");
                            LenovoPowerService.SetPowerMode((LenovoPowerService.PowerMode)profile.PowerMode);
                        }
                        
                        // 2. Apply Resolution/Refresh Rate
                        if (!string.IsNullOrEmpty(profile.Resolution))
                        {
                            // Capture current state if not already captured
                            if (_runningGames.Count == 1) 
                            {
                                _originalResolution = DisplayService.GetCurrentMode();
                                Log($"Saved original display mode: {_originalResolution}");
                            }
        
                            var parts = profile.Resolution.Split(',');
                            if (parts.Length == 2 && int.TryParse(parts[0], out int w) && int.TryParse(parts[1], out int h))
                            {
                                Log($"Applying per-game resolution: {w}x{h} @ {profile.RefreshRate ?? 60}Hz");
                                DisplayService.SetDisplayMode(w, h, profile.RefreshRate ?? 60);
                            }
                        }
        
                        // Lock Windows key for handheld gaming (GoTweaks handles buttons itself)
                        if (!GoTweaks.GoTweaksService.Instance.IsAvailable)
                            LenovoPowerService.SetWinKeyLock(true);
                        GameStarted?.Invoke(game);
                    }
                }
            }    
        private void OnProcessStopped(string processName, int pid)
        {
            if (_runningGames.Remove(pid, out var game))
            {
                Log($"[GAME STOPPED] {game.Name} (PID: {pid})");
                
                // Revert settings if no other games are running
                if (!_runningGames.Any())
                {
                    Log("No games running. Restoring defaults.");
                    if (!GoTweaks.GoTweaksService.Instance.IsAvailable)
                    {
                        LenovoPowerService.SetPowerMode(LenovoPowerService.PowerMode.Balanced);
                        LenovoPowerService.SetWinKeyLock(false);
                    }
                    
                    // Restore Display
                    if (!string.IsNullOrEmpty(_originalResolution))
                    {
                        Log($"Restoring display mode: {_originalResolution}");
                        // Parse "1920x1200 @ 144Hz"
                        try 
                        {
                            var parts = _originalResolution.Split('@');
                            var resParts = parts[0].Trim().Split('x');
                            var hzPart = parts[1].Trim().Replace("Hz", "");
                            
                            if (int.TryParse(resParts[0], out int w) && 
                                int.TryParse(resParts[1], out int h) && 
                                int.TryParse(hzPart, out int hz))
                            {
                                DisplayService.SetDisplayMode(w, h, hz);
                            }
                        } 
                        catch { Log("Failed to parse original resolution string."); }
                        _originalResolution = null;
                    }
                }
                
                GameStopped?.Invoke(game);
            }
        }
    private LocalLibraryService.InstalledGame? MatchProcessToGame(string processName, int pid, string? executablePath, out bool matchedByPath)
    {
        matchedByPath = false;
        var nameNoExt = Path.GetFileNameWithoutExtension(processName);
        if (IsSystemProcess(nameNoExt)) return null;
        if (!string.IsNullOrEmpty(executablePath) && IsInLauncherOrToolFolder(executablePath)) return null;

        // 1. Try hardcoded overrides
        if (_executableOverrides.TryGetValue(nameNoExt, out var overridenName))
        {
            var match = _allGames.FirstOrDefault(g => g.Name.Equals(overridenName, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }

        // 2. Try matching by Executable Path (Most reliable for non-Steam and Xbox)
        if (!string.IsNullOrEmpty(executablePath))
        {
            // A. Check if path is within a known install path
            // Folder boundary required, and a store's own root (e.g. ...\Steam) never counts as a game folder.
            var matchByPath = _allGames.FirstOrDefault(g => IsUnderGameFolder(executablePath, g.InstallPath));
            
            if (matchByPath != null) { matchedByPath = true; return matchByPath; }

            // B. Heuristic: Check if the path contains the game name (useful for WindowsApps/XboxGames)
            if (executablePath.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase) || 
                executablePath.Contains("XboxGames", StringComparison.OrdinalIgnoreCase) ||
                executablePath.Contains("EA Games", StringComparison.OrdinalIgnoreCase) ||
                executablePath.Contains("Epic Games", StringComparison.OrdinalIgnoreCase))
            {
                var matchByNameInPath = _allGames.FirstOrDefault(g => 
                {
                    var cleanName = CleanForSearch(g.Name);
                    return !string.IsNullOrEmpty(cleanName) && executablePath.Contains(cleanName, StringComparison.OrdinalIgnoreCase);
                });
                
                if (matchByNameInPath != null) { matchedByPath = true; return matchByNameInPath; }
            }
        }

        // 3. Try matching by Name: exact only. Substring matching caught git.exe as
        //    "Far Cry Primal - DIGITal Apex", Code.exe as "Hitman: CODEname 47" and
        //    steam.exe as "STEAMWorld Heist".
        var cleanProcessName = CleanForSearch(nameNoExt);
        if (cleanProcessName.Length < 3) return null;
        var matchByName = _allGames.FirstOrDefault(g =>
            CleanForSearch(g.Name).Equals(cleanProcessName, StringComparison.OrdinalIgnoreCase));

        if (matchByName != null) return matchByName;
        
        return null;
    }

    private string CleanForSearch(string name)
    {
        return name.Replace(" ", "").Replace(":", "").Replace("™", "").Replace("®", "").Replace("-", "").Trim().ToLowerInvariant();
    }

    private static readonly HashSet<string> _ignoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows
        "explorer", "svchost", "runtimebroker", "searchhost", "taskmgr", "cmd", "powershell", "pwsh",
        "conhost", "dllhost", "openconsole", "windowsterminal", "gamebar", "gamebarftserver",
        // Browsers and dev tools
        "msedge", "msedgewebview2", "chrome", "firefox", "code", "devenv", "git", "dotnet", "msbuild",
        // Store launchers and their helpers (never games themselves)
        "steam", "steamwebhelper", "steamservice", "gameoverlayui", "epicgameslauncher", "epicwebhelper",
        "eadesktop", "eabackgroundservice", "ealauncher", "upc", "uplaywebcore", "ubisoftconnect",
        "battle.net", "agent", "xboxpcapp", "gamingservices",
        // Crash reporters and helpers that live inside game folders
        "UnityCrashHandler64", "UnityCrashHandler32", "CrashReportClient", "CrashpadHandler",
        "crashpad_handler", "BugSplatHelper", "CrashSender", "EasyAntiCheat", "EasyAntiCheat_EOS",
        "BEService", "BEService_x64", "vc_redist.x64", "vc_redist.x86", "dxsetup", "UE4PrereqSetup_x64",
        // LegionDeck and GoTweaks
        "LegionDeck.GUI", "LegionDeck.CLI", "XboxGamingBarHelper", "PresentMon"
    };

    private bool IsSystemProcess(string name) => _ignoredProcesses.Contains(name);

    // Folders that hold launchers or tools, never games. Matched on the exe's own folder only,
    // so games installed under e.g. Steam\steamapps\common are unaffected.
    private static readonly string[] _launcherFolders =
    {
        @"\Steam", @"\Epic Games\Launcher\Portal\Binaries\Win64", @"\EA Desktop\EA Desktop",
        @"\Ubisoft Game Launcher", @"\Battle.net", @"\Microsoft VS Code", @"\GoTweaks\Helper"
    };

    private static bool IsInLauncherOrToolFolder(string exePath)
    {
        var dir = (Path.GetDirectoryName(exePath) ?? "").TrimEnd('\\');
        return _launcherFolders.Any(f => dir.EndsWith(f, StringComparison.OrdinalIgnoreCase))
            || dir.Contains(@"\Git\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnderGameFolder(string exePath, string? installPath)
    {
        if (string.IsNullOrWhiteSpace(installPath)) return false;
        var root = installPath.TrimEnd('\\', '/');
        // Reject drive roots and store roots that hold many games or the launcher itself.
        if (root.Length <= 3) return false;
        var leaf = Path.GetFileName(root);
        if (leaf.Equals("Steam", StringComparison.OrdinalIgnoreCase) || leaf.Equals("common", StringComparison.OrdinalIgnoreCase) ||
            leaf.Equals("steamapps", StringComparison.OrdinalIgnoreCase) || leaf.Equals("Epic Games", StringComparison.OrdinalIgnoreCase) ||
            leaf.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase) || leaf.Equals("XboxGames", StringComparison.OrdinalIgnoreCase) ||
            leaf.Equals("Program Files", StringComparison.OrdinalIgnoreCase) || leaf.Equals("Program Files (x86)", StringComparison.OrdinalIgnoreCase))
            return false;
        return exePath.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private void Log(string message)
    {
        try
        {
            var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck");
            Directory.CreateDirectory(logDir);
            var path = Path.Combine(logDir, "startup.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [GameDetectionService] {message}\n");
        }
        catch {{ }}
    }
}
