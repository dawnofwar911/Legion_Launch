using Microsoft.UI.Xaml.Navigation;

namespace LegionDeck.GUI
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        public static LegionDeck.Core.Services.ConfigService Config { get; private set; }
        private static Window? window;
        private LegionDeck.Core.Services.GameProcessMonitor? _processMonitor;
        private LegionDeck.Core.Services.GameDetectionService? _gameDetectionService;

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
    public App()
    {
        Config = new LegionDeck.Core.Services.ConfigService();
        this.InitializeComponent();
        this.UnhandledException += App_UnhandledException;
        // async void handlers (35 of them) and fire-and-forget tasks: log instead of dying.
        AppDomain.CurrentDomain.UnhandledException += (_, a) =>
            LegionDeck.Core.Services.AppLog.Write("crash", $"Unhandled (terminating={a.IsTerminating}): {a.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, a) =>
        {
            LegionDeck.Core.Services.AppLog.Write("task", $"Unobserved task exception: {a.Exception}");
            a.SetObserved();
        };
        var logDir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck");
        System.IO.Directory.CreateDirectory(logDir); // first run on a clean machine
        System.IO.File.AppendAllText(System.IO.Path.Combine(logDir, "startup.log"), $"--- APP START {DateTime.Now} ---\n");
    }

        private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            Log($"Unhandled Exception: {e.Message}\n{e.Exception}");
            // Keep the launcher running: a failed button handler shouldn't close LegionDeck.
            e.Handled = true;
        }

        // startup.log is appended to by every service and grew past 4 MB. Keep one previous copy.
        private static void RotateLogIfLarge()
        {
            try
            {
                var path = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
                var info = new System.IO.FileInfo(path);
                if (info.Exists && info.Length > 2 * 1024 * 1024)
                    System.IO.File.Move(path, path + ".1", overwrite: true);
            }
            catch { /* never block start-up on logging */ }
        }

        private void Log(string message)
        {
            try
            {
                var path = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
                var dir = System.IO.Path.GetDirectoryName(path);
                if (dir != null) System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(path, $"{System.DateTime.Now:yyyy-MM-dd HH:mm:ss} - {message}\n");
            }
            catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
        }

        /// <summary>
        /// Invoked when the application is launched normally by the end user.  Other entry points
        /// will be used such as when the application is launched to open a specific file.
        /// </summary>
        // One LegionDeck at a time: a second launch (Start menu, autostart, a shortcut) just
        // brings the running one to the front.
        private static System.Threading.Mutex? _singleInstance;
        private const string ActivateEventName = @"Local\LegionDeck.GUI.Activate";

        private bool EnsureSingleInstance()
        {
            _singleInstance = new System.Threading.Mutex(true, @"Local\LegionDeck.GUI.SingleInstance", out bool first);
            if (!first)
            {
                try { using var ev = System.Threading.EventWaitHandle.OpenExisting(ActivateEventName); ev.Set(); } catch (System.Exception __ex2) { LegionDeck.Core.Services.AppLog.Swallowed(__ex2); }
                Log("Another LegionDeck is running; asked it to come to the front and exiting.");
                return false;
            }
            var activate = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, ActivateEventName);
            var ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            new System.Threading.Thread(() =>
            {
                while (activate.WaitOne()) ui.TryEnqueue(Services.WindowHelper.BringToFront);
            }) { IsBackground = true, Name = "LegionDeck activate listener" }.Start();
            return true;
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            RotateLogIfLarge();
            Log("OnLaunched started");
            if (!EnsureSingleInstance()) { Exit(); return; }
            
            var cache = new LegionDeck.Core.Services.LibraryCacheService();

            // Start process monitor and detection
            _processMonitor = new LegionDeck.Core.Services.GameProcessMonitor();
            _gameDetectionService = new LegionDeck.Core.Services.GameDetectionService(_processMonitor, cache, Config);
            
            // Play history for Home ("Continue playing"), however the game was started.
            _gameDetectionService.GameStarted += g => LegionDeck.Core.Services.PlayHistoryService.Instance.RecordStarted(g);
            _gameDetectionService.GameStopped += g => LegionDeck.Core.Services.PlayHistoryService.Instance.RecordStopped(g);
            // Come back to the front when you quit a game, like a console (Settings toggle).
            _gameDetectionService.GameStopped += g =>
            {
                if (!Config.ReturnAfterGame) return;
                Log($"{g.Name} closed; returning to LegionDeck.");
                window?.DispatcherQueue.TryEnqueue(Services.WindowHelper.BringToFront);
            };

            _processMonitor.Start();

            // Connect to the GoTweaks helper if it's installed. When available it owns power/TDP,
            // and LegionDeck only registers game executables with it.
            _ = Task.Run(() =>
            {
                var n = LegionDeck.Core.Services.SecureTokenStore.MigrateAll();
                if (n > 0) Log($"Encrypted {n} legacy sign-in file(s).");
            });

            _ = Task.Run(async () =>
            {
                var connected = await LegionDeck.Core.GoTweaks.GoTweaksService.Instance.EnsureConnectedAsync();
                Log(connected ? "GoTweaks helper connected; hardware control delegated to GoTweaks." : "GoTweaks helper not available; LegionDeck does no hardware control of its own (install GoTweaks for TDP, fans and profiles).");
            });

            // Background update of library cache - start early
            _ = Task.Run(async () => {
                var updater = new LegionDeck.Core.Services.LibraryUpdateService();
                await updater.UpdateAllAsync();
            });

            window = new Window();
            window.Title = "LegionDeck";
            
            // Initialize Gamepad Service singleton
            new Services.GamepadService();

            Frame rootFrame = new Frame();
            rootFrame.NavigationFailed += OnNavigationFailed;
            window.Content = rootFrame;

            if (rootFrame.Content == null)
            {
                rootFrame.Navigate(typeof(MainPage), e.Arguments);
            }

            window.Activate();

            // LegionDeck icon in the title bar / taskbar / Alt+Tab.
            try { window.AppWindow?.SetIcon(System.IO.Path.Combine(System.AppContext.BaseDirectory, "Assets", "LegionDeck.ico")); } catch (System.Exception __ex3) { LegionDeck.Core.Services.AppLog.Swallowed(__ex3); }
            window.Title = "LegionDeck";

            // Console-style: borderless full screen by default (Settings > Full screen, or F11).
            if (Config.StartFullscreen) SetFullscreen(true);
        }

        public static Window? MainWindow => window;

        public static bool IsFullscreen =>
            window?.AppWindow?.Presenter?.Kind == Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen;

        public static void SetFullscreen(bool on)
        {
            try
            {
                window?.AppWindow?.SetPresenter(on
                    ? Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen
                    : Microsoft.UI.Windowing.AppWindowPresenterKind.Default);
            }
            catch { /* presenter change is cosmetic; never crash start-up */ }
        }

        /// <summary>
        /// Invoked when Navigation to a certain page fails
        /// </summary>
        /// <param name="sender">The Frame which failed navigation</param>
        /// <param name="e">Details about the navigation failure</param>
        void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
        }
    }
}
