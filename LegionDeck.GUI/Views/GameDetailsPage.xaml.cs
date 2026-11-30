using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Media;
using LegionDeck.GUI.Models;
using LegionDeck.Core.Services;
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using Windows.UI;
using System.Threading.Tasks;

namespace LegionDeck.GUI.Views;

public sealed partial class GameDetailsPage : Page
{
    private object? _gameViewModel;
    private readonly LocalLibraryService _libraryService = new();
    private readonly SteamGridDbService _sgdbService;
    private readonly ConfigService _configService;
    private readonly MetadataService _metadataService;
    private readonly SteamStoreService _steamStoreService;
    private readonly IgdbService _igdbService;

    public GameDetailsPage()
    {
        this.InitializeComponent();
        _configService = App.Config;
        _sgdbService = new SteamGridDbService(_configService);
        _metadataService = new MetadataService();
        _steamStoreService = new SteamStoreService();
        _igdbService = new IgdbService(_configService);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _gameViewModel = e.Parameter;

        if (_gameViewModel is LibraryGameViewModel libraryVM)
        {
            HideButton.Visibility = Visibility.Visible;
            FavouriteButton.Visibility = Visibility.Visible;
            UpdateFavouriteButton(libraryVM);
            GameTitle.Text = libraryVM.Name;
            GameSource.Text = libraryVM.Source;
            SetBadgeColor(libraryVM.Source);

            _ = LoadHardwareInfoAsync(libraryVM);
            _ = LoadIgdbDetailsAsync(libraryVM.Name, libraryVM.GameData.Id);
            if (libraryVM.GameData.IsInstalled)
            {
                UninstallButton.Visibility = Visibility.Visible;
                if (!string.IsNullOrEmpty(libraryVM.GameData.InstallPath))
                {
                    InstallInfoText.Text = $"Installed in {libraryVM.GameData.InstallPath}";
                    _ = ShowInstallSizeAsync(libraryVM.GameData.InstallPath);
                }
            }

            // Check cache for hero image first
            var cachedHero = _metadataService.GetHero(libraryVM.GameData.Id);
            if (!string.IsNullOrEmpty(cachedHero))
            {
                HeroImage.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(cachedHero));
            }
            else
            {
                HeroImage.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(libraryVM.ImgCapsule));
                _ = LoadHeroImageAsync(libraryVM, libraryVM.GameData.Id);
            }

            if (libraryVM.GameData.IsInstalled)
            {
                PlayButton.Visibility = Visibility.Visible;
                GameDescription.Text = $"This game is installed from {libraryVM.Source}.";
            }
            else
            {
                InstallButton.Visibility = Visibility.Visible;
                GameDescription.Text = $"This game is in your {libraryVM.Source} library but not installed.";
            }
            
            // Check cache for description
            var cachedDesc = _metadataService.GetDescription(libraryVM.GameData.Id);
            if (!string.IsNullOrEmpty(cachedDesc))
            {
                GameDescription.Text = cachedDesc;
            }
            else
            {
                _ = LoadGameDetailsAsync(libraryVM, libraryVM.GameData.Id, libraryVM.Name);
            }
        }
        else if (_gameViewModel is SteamWishlistItemViewModel wishlistVM)
        {
            GameTitle.Text = wishlistVM.Name;
            GameSource.Text = "Steam";
            SetBadgeColor("Steam");
            _ = LoadIgdbDetailsAsync(wishlistVM.Name ?? "", wishlistVM.AppId.ToString());
            
            var cachedHero = _metadataService.GetHero(wishlistVM.AppId.ToString());
            if (!string.IsNullOrEmpty(cachedHero))
            {
                HeroImage.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(cachedHero));
            }
            else
            {
                HeroImage.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(wishlistVM.ImgCapsule));
                _ = LoadHeroImageAsync(wishlistVM, wishlistVM.AppId.ToString());
            }

            StoreButton.Content = StoreLabel(wishlistVM);
            StoreButton.Visibility = Visibility.Visible;
            
            SubscriptionPanel.Visibility = (wishlistVM.IsOnGamePass || wishlistVM.IsOnEaPlay || wishlistVM.IsOnEaPlayPro || wishlistVM.IsOnUbisoftPlus) 
                ? Visibility.Visible : Visibility.Collapsed;
            
            GPBadge.Visibility = wishlistVM.GamePassVisibility;
            EABadge.Visibility = wishlistVM.EaPlayVisibility;
            EAProBadge.Visibility = wishlistVM.EaPlayProVisibility;
            UbiBadge.Visibility = wishlistVM.UbisoftPlusVisibility;

            GameDescription.Text = "This game is on your Steam Wishlist.";
            
            // Check cache for description
            var cachedDesc = _metadataService.GetDescription(wishlistVM.AppId.ToString());
            if (!string.IsNullOrEmpty(cachedDesc))
            {
                 GameDescription.Text = cachedDesc;
            }
            else
            {
                _ = LoadGameDetailsAsync(wishlistVM, wishlistVM.AppId.ToString(), wishlistVM.Name);
            }
        }
    }

    private async Task LoadGameDetailsAsync(object viewModel, string cacheId, string gameName)
    {
        int? appId = null;
        string? description = null;

        if (viewModel is SteamWishlistItemViewModel wishlistVM)
        {
            appId = wishlistVM.AppId;
        }
        else if (viewModel is LibraryGameViewModel libraryVM && libraryVM.Source == "Steam")
        {
             if (int.TryParse(libraryVM.GameData.Id, out int id))
             {
                 appId = id;
             }
        }

        // 1. Try Steam Store API first (if it has an AppID)
        if (appId.HasValue)
        {
            var details = await _steamStoreService.GetStoreDetailsAsync(appId.Value);
            if (details != null && !string.IsNullOrEmpty(details.ShortDescription))
            {
                description = details.ShortDescription;
            }
        }

        // 2. If no Steam description, try IGDB
        if (string.IsNullOrEmpty(description))
        {
            description = await _igdbService.GetGameDescriptionAsync(gameName);
        }

        // 3. Update UI and Cache
        if (!string.IsNullOrEmpty(description))
        {
            _metadataService.SetDescription(cacheId, description);
            DispatcherQueue.TryEnqueue(() => 
            {
                GameDescription.Text = description;
            });
        }
    }

    private async Task LoadHeroImageAsync(object viewModel, string cacheId)
    {
        string? heroUrl = null;

        if (viewModel is SteamWishlistItemViewModel wishlistVM)
        {
            heroUrl = await _sgdbService.GetHeroImageAsync(wishlistVM.AppId);
        }
        else if (viewModel is LibraryGameViewModel libraryVM)
        {
            if (libraryVM.Source == "Steam" && int.TryParse(libraryVM.GameData.Id, out int appId))
            {
                heroUrl = await _sgdbService.GetHeroImageAsync(appId);
            }
            
            if (string.IsNullOrEmpty(heroUrl))
            {
                var gameId = await _sgdbService.SearchGameIdAsync(libraryVM.Name);
                if (gameId.HasValue)
                {
                    heroUrl = await _sgdbService.GetHeroImageByGameIdAsync(gameId.Value);
                }
            }
        }

        if (!string.IsNullOrEmpty(heroUrl))
        {
            _metadataService.SetHero(cacheId, heroUrl);
            DispatcherQueue.TryEnqueue(() =>
            {
                HeroImage.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(heroUrl));
            });
        }
    }

    private void SetBadgeColor(string source)
    {
        Color color = source.ToLower() switch
        {
            "steam" => Color.FromArgb(255, 23, 26, 33), // Steam Dark Blue/Grey
            "xbox" => Color.FromArgb(255, 16, 124, 16), // Xbox Green
            string s when s.Contains("ea") => Color.FromArgb(255, 255, 71, 71),   // EA Red
            "ubisoft" => Color.FromArgb(255, 0, 112, 255), // Ubisoft Blue
            "epic" => Color.FromArgb(255, 51, 51, 51),    // Epic Grey
            _ => (Color)Resources["SystemAccentColor"]
        };
        SourceBadge.Background = new SolidColorBrush(color);
    }

    private async void PlayButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gameViewModel is LibraryGameViewModel libraryVM)
        {
            await _libraryService.LaunchGameAsync(libraryVM.GameData);
        }
    }

    private async void InstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gameViewModel is LibraryGameViewModel libraryVM)
        {
            await _libraryService.LaunchGameAsync(libraryVM.GameData);
        }
    }

    private void StoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gameViewModel is SteamWishlistItemViewModel wishlistVM)
        {
            var uri = StoreUri(wishlistVM);
            AppLog.Write("details", $"Store button for {wishlistVM.Name}: {uri}");
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
    }

    /// <summary>
    /// Where the store button goes for a wishlist game: the Xbox app when it's in your Xbox /
    /// Game Pass library or on Game Pass, otherwise Steam (Alex, 30 Nov).
    /// </summary>
    private static string StoreUri(SteamWishlistItemViewModel vm)
    {
        if (vm.OwnedOn == "Xbox" && !string.IsNullOrEmpty(vm.OwnedOnId))
            return $"msxbox://game/?productId={Uri.EscapeDataString(vm.OwnedOnId)}";
        if (vm.IsOnGamePass)
            return $"ms-windows-store://search/?query={Uri.EscapeDataString(vm.Name ?? "")}";
        return $"steam://store/{vm.AppId}";
    }

    private static string StoreLabel(SteamWishlistItemViewModel vm) =>
        vm.OwnedOn == "Xbox" && !string.IsNullOrEmpty(vm.OwnedOnId) ? "Open in Xbox app"
        : vm.IsOnGamePass ? "Find in Microsoft Store"
        : "Open in Steam";


    /// <summary>Set when the user hides a game here; the library removes it on return.</summary>
    public static string? HiddenGameId { get; set; }

    private void HideButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gameViewModel is LibraryGameViewModel vm)
        {
            HiddenGameId = vm.GameData.Id;
            if (this.Frame.CanGoBack) this.Frame.GoBack();
        }
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (this.Frame.CanGoBack)
        {
            this.Frame.GoBack();
        }
    }

    private async System.Threading.Tasks.Task LoadHardwareInfoAsync(LibraryGameViewModel vm)
    {
        var history = PlayHistoryService.Instance.GetRecent(int.MaxValue)
            .FirstOrDefault(h => h.Game.Source == vm.Source && h.Game.Id == vm.GameData.Id);
        // The larger of LegionDeck's own tracking and the store's (Steam reports lifetime hours).
        double seconds = Math.Max(history?.TotalSeconds ?? 0, vm.GameData.PlaytimeMinutes * 60.0);
        DateTime? last = history?.LastPlayedUtc ?? vm.GameData.LastPlayedUtc;
        if (vm.GameData.LastPlayedUtc is DateTime storeLast && (last == null || storeLast > last)) last = storeLast;
        PlaytimeText.Text = seconds <= 0 && last == null ? "Not played yet"
            : last == null ? FormatPlaytime(seconds)
            : $"{FormatPlaytime(seconds)} · last played {last.Value.ToLocalTime():d MMM yyyy, HH:mm}";

        var list = await LegionDeck.Core.GoTweaks.GoTweaksService.Instance.GetRegisteredGameExecutablesAsync();
        if (list == null) { GoTweaksRegisteredText.Text = "GoTweaks isn't running."; return; }
        var exe = vm.GameData.MainExecutable;
        bool known = !string.IsNullOrEmpty(exe) && list.Any(p => p.Equals(exe, StringComparison.OrdinalIgnoreCase)
                                                             || Path.GetFileName(p).Equals(Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase));
        GoTweaksRegisteredText.Text = known ? "Recognised by GoTweaks as a game."
            : "LegionDeck tells GoTweaks about this game the first time it's detected running.";
    }

    // Size on disk and free space on that drive (computed off the UI thread).
    private async Task ShowInstallSizeAsync(string path)
    {
        var (size, free) = await Task.Run(() =>
        {
            long total = 0;
            try
            {
                foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                    total += f.Length;
            }
            catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
            long freeBytes = -1;
            try { freeBytes = new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace; } catch (System.Exception __ex2) { LegionDeck.Core.Services.AppLog.Swallowed(__ex2); }
            return (total, freeBytes);
        });
        static string Gb(long b) => $"{b / 1024d / 1024 / 1024:0.0} GB";
        var text = $"Installed in {path}";
        if (size > 0) text += $" · {Gb(size)}";
        if (free >= 0) text += $" · {Gb(free)} free on {Path.GetPathRoot(path)}";
        DispatcherQueue.TryEnqueue(() => InstallInfoText.Text = text);
    }

    // Hands off to the store's own uninstall (Steam has a direct link); everything else
    // opens Windows' Installed apps, where the game can be removed.
    private async void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gameViewModel is not LibraryGameViewModel vm) return;
        var dialog = new ContentDialog
        {
            Title = $"Uninstall {vm.Name}?",
            Content = vm.Source == "Steam" ? "Steam will ask you to confirm." : $"This opens Windows' Installed apps, where you can remove it ({vm.Source} games are removed there or in {vm.Source}'s app).",
            PrimaryButtonText = "Continue",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var uri = vm.Source == "Steam" ? $"steam://uninstall/{vm.GameData.Id}" : "ms-settings:appsfeatures";
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch (System.Exception __ex3) { LegionDeck.Core.Services.AppLog.Swallowed(__ex3); }
    }

    private void UpdateFavouriteButton(LibraryGameViewModel vm) =>
        FavouriteButton.Content = FavoritesService.Instance.IsFavorite(vm.Source, vm.GameData.Id) ? "★ Favourite" : "☆ Favourite";

    private void FavouriteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gameViewModel is LibraryGameViewModel vm)
        {
            FavoritesService.Instance.Toggle(vm.Source, vm.GameData.Id);
            UpdateFavouriteButton(vm);
        }
    }

    private static string FormatPlaytime(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        if (t.TotalMinutes < 1) return "Just started";
        if (t.TotalHours < 1) return $"Played {(int)t.TotalMinutes} min";
        return $"Played {t.TotalHours:0.#} h";
    }

    // Year · developer · genres · rating, plus screenshots, from IGDB (cached per game).
    private async Task LoadIgdbDetailsAsync(string name, string cacheId)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        IgdbService.GameDetails? details = null;
        var key = cacheId + "#igdb";
        var cached = _metadataService.GetDescription(key);
        if (!string.IsNullOrEmpty(cached))
        {
            try { details = System.Text.Json.JsonSerializer.Deserialize<IgdbService.GameDetails>(cached); } catch (System.Exception __ex4) { LegionDeck.Core.Services.AppLog.Swallowed(__ex4); }
        }
        if (details == null)
        {
            details = await _igdbService.GetGameDetailsAsync(name);
            if (details == null) return;
            _metadataService.SetDescription(key, System.Text.Json.JsonSerializer.Serialize(details));
        }

        var parts = new System.Collections.Generic.List<string>();
        if (details.Year is int y) parts.Add(y.ToString());
        if (!string.IsNullOrEmpty(details.Developer)) parts.Add(details.Developer!);
        if (details.Genres.Count > 0) parts.Add(string.Join(", ", details.Genres.Take(3)));
        if (details.Rating is int r) parts.Add($"★ {r}");

        DispatcherQueue.TryEnqueue(() =>
        {
            GameFacts.Text = string.Join("  ·  ", parts);
            if (string.IsNullOrEmpty(GameDescription.Text) || GameDescription.Text.StartsWith("This game is"))
                if (!string.IsNullOrEmpty(details.Summary)) GameDescription.Text = details.Summary;
            ScreenshotsPanel.Children.Clear();
            foreach (var url in details.Screenshots)
            {
                // A focusable wrapper so the D-pad can land on screenshots (device 30 Nov:
                // couldn't reach them); focusing one scrolls it into view on both axes.
                var shot = new Button
                {
                    Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(8),
                    Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    UseSystemFocusVisuals = true,
                    Content = new Border
                    {
                        CornerRadius = new CornerRadius(8),
                        Width = 400, Height = 225,
                        Child = new Image { Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill, Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(url)) }
                    }
                };
                AutomationProperties.SetName(shot, "Screenshot");
                var index = ScreenshotsPanel.Children.Count;
                var all = details.Screenshots;
                shot.Click += async (_, _) => await ShowScreenshotViewerAsync(all, index);
                shot.GotFocus += (s, _) => ((FrameworkElement)s).StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true, VerticalAlignmentRatio = 0.5 });
                ScreenshotsPanel.Children.Add(shot);
            }
            ScreenshotsScroller.Visibility = details.Screenshots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            LinkActionsToScreenshots();
        });
    }

    private void StackPanel_Loaded(object sender, RoutedEventArgs e) => FocusFirstAction();

    /// <summary>
    /// Down from any action button goes to the first screenshot. XY navigation only found the
    /// screenshots straight below the first button, so from the others Down did nothing
    /// (device 30 Nov). Up from any screenshot returns to the first visible action.
    /// </summary>
    private void LinkActionsToScreenshots()
    {
        var actions = new[] { PlayButton, InstallButton, StoreButton, FavouriteButton, UninstallButton, HideButton, BackButton };
        var first = ScreenshotsPanel.Children.OfType<Button>().FirstOrDefault();
        foreach (var b in actions) b.XYFocusDown = first;
        var top = actions.FirstOrDefault(b => b.Visibility == Visibility.Visible);
        foreach (var shot in ScreenshotsPanel.Children.OfType<Button>()) shot.XYFocusUp = top;
    }

    /// <summary>
    /// Put controller focus on the first visible action. Wishlist games have no Play/Install,
    /// and with nothing focused the whole page took focus and the D-pad couldn't reach a
    /// button (device 30 Nov).
    /// </summary>
    private void FocusFirstAction()
    {
        // Left-most visible button, in on-screen order. FocusState.Keyboard, not Programmatic:
        // gamepad input reaches us synthesised, so Programmatic focus drew no focus rectangle and
        // the page opened looking like nothing was selected (device 30 Nov). Re-apply after
        // layout too, because the tile that opened the page can grab focus back as it unloads.
        Button? target = new[] { PlayButton, InstallButton, StoreButton, FavouriteButton, UninstallButton, HideButton, BackButton }
            .FirstOrDefault(b => b.Visibility == Visibility.Visible);
        if (target == null) return;
        target.Focus(FocusState.Keyboard);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            if (focused != target) target.Focus(FocusState.Keyboard);
            target.StartBringIntoView();
        });
    }

    private bool _viewerOpen;

    /// <summary>A on a screenshot: show it large. Previous/Next step through, B closes.</summary>
    private async Task ShowScreenshotViewerAsync(System.Collections.Generic.IList<string> urls, int index)
    {
        if (_viewerOpen || urls.Count == 0 || XamlRoot == null) return;
        _viewerOpen = true;
        try
        {
            var size = XamlRoot.Size;
            var image = new Image
            {
                Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform,
                MaxWidth = size.Width * 0.85,
                MaxHeight = size.Height * 0.7
            };
            var counter = new TextBlock { Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center };
            void Show()
            {
                image.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(urls[index]));
                counter.Text = $"{index + 1} of {urls.Count}";
            }
            Show();

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Content = new StackPanel { Spacing = 8, Children = { image, counter } },
                PrimaryButtonText = urls.Count > 1 ? "Previous" : null,
                SecondaryButtonText = urls.Count > 1 ? "Next" : null,
                CloseButtonText = "Close",
                DefaultButton = urls.Count > 1 ? ContentDialogButton.Secondary : ContentDialogButton.Close
            };
            dialog.Resources["ContentDialogMaxWidth"] = size.Width * 0.9;
            dialog.Resources["ContentDialogMaxHeight"] = size.Height * 0.95;
            dialog.PrimaryButtonClick += (_, e) => { e.Cancel = true; index = (index - 1 + urls.Count) % urls.Count; Show(); };
            dialog.SecondaryButtonClick += (_, e) => { e.Cancel = true; index = (index + 1) % urls.Count; Show(); };
            await dialog.ShowAsync();
        }
        catch (Exception ex) { LegionDeck.Core.Services.AppLog.Swallowed(ex); }
        finally { _viewerOpen = false; }
    }
}
