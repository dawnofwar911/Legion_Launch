using LegionDeck.Core.GoTweaks;
using LegionDeck.Core.Services;
using LegionDeck.GUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace LegionDeck.GUI.Views;

/// <summary>
/// Console-style home: live GoTweaks hardware strip, "Continue playing" hero, recently played
/// and installed games as big horizontal rows.
/// </summary>
public sealed partial class HomePage : Page
{
    private readonly LocalLibraryService _libraryService = new();
    private readonly MetadataService _metadataService = new();
    private readonly SteamGridDbService _sgdb = new(App.Config);
    private readonly ObservableCollection<LibraryGameViewModel> _recent = new();
    private readonly ObservableCollection<LibraryGameViewModel> _installed = new();
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private LibraryGameViewModel? _hero;
    private bool _focusedOnce;

    public HomePage()
    {
        InitializeComponent();
        RecentGrid.ItemsSource = _recent;
        InstalledGrid.ItemsSource = _installed;
        _statusTimer.Tick += async (_, _) => await RefreshStatusAsync();
        PlayHistoryService.Instance.Changed += () => DispatcherQueue.TryEnqueue(async () => await LoadGamesAsync());

        // Device 29 Nov: after scrolling down, Up from a tile jumped to the tab bar and the page
        // stayed scrolled. Route Up from the rows back through the page, and scroll to the top
        // when the hero (or strip) gets focus.
        RecentGrid.XYFocusUp = HeroPlayButton;
        HeroPlayButton.GotFocus += (_, _) => PageScroll.ChangeView(null, 0, null);
        RecentGrid.GotFocus += (_, _) => BringIntoViewOf(RecentHeader);
        InstalledGrid.GotFocus += (_, _) => BringIntoViewOf(InstalledHeader);
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _statusTimer.Start();
        await RefreshStatusAsync();
        await LoadGamesAsync();
        FocusHero();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _statusTimer.Stop();
    }

    public void FocusHero()
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (HeroCard.Visibility == Visibility.Visible) HeroPlayButton.Focus(FocusState.Keyboard);
            else if (InstalledGrid.Items.Count > 0 && InstalledGrid.ContainerFromIndex(0) is Control c) c.Focus(FocusState.Keyboard);
        });
    }

    private void BringIntoViewOf(UIElement header)
    {
        try
        {
            var y = header.TransformToVisual((UIElement)PageScroll.Content).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            PageScroll.ChangeView(null, Math.Max(0, y - 12), null);
        }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
    }

    private LibraryGameViewModel ToViewModel(LocalLibraryService.InstalledGame g)
    {
        var vm = new LibraryGameViewModel(g);
        var cover = _metadataService.GetCover(g.Id);
        if (!string.IsNullOrEmpty(cover)) vm.ImgCapsule = cover;
        return vm;
    }

    private async Task LoadGamesAsync()
    {
        try
        {
            var installed = await _libraryService.GetInstalledGamesAsync();
            var installedByKey = installed.GroupBy(g => $"{g.Source}|{g.Id}").ToDictionary(x => x.Key, x => x.First());

            // Recently played: prefer the live installed entry (accurate install state/launch info).
            var recent = PlayHistoryService.Instance.GetRecent(12)
                .Select(h => installedByKey.TryGetValue($"{h.Game.Source}|{h.Game.Id}", out var live) ? (h, live) : (h, h.Game))
                .Where(x => !_metadataService.IsHidden(x.Item2.Id) && !CompanionTools.IsTool(x.Item2.Id, x.Item2.Source, x.Item2.Name))
                .ToList();

            _recent.Clear();
            foreach (var (_, g) in recent.Skip(1)) _recent.Add(ToViewModel(g));
            RecentHeader.Visibility = RecentGrid.Visibility = _recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            InstalledGrid.XYFocusUp = _recent.Count > 0 ? RecentGrid : HeroPlayButton;

            var recentKeys = recent.Select(r => $"{r.Item2.Source}|{r.Item2.Id}").ToHashSet();
            _installed.Clear();
            foreach (var g in installed.Where(g => !recentKeys.Contains($"{g.Source}|{g.Id}") && !_metadataService.IsHidden(g.Id) && !CompanionTools.IsTool(g.Id, g.Source, g.Name))
                                       .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
                _installed.Add(ToViewModel(g));
            EmptyText.Visibility = _installed.Count == 0 && recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _ = FillMissingCoversAsync(_recent.Concat(_installed).ToList());

            // Hero: the last thing you played, else the first installed game.
            if (recent.Count > 0)
            {
                var (entry, game) = recent[0];
                SetHero(ToViewModel(game), "CONTINUE PLAYING", Describe(entry));
            }
            else if (_installed.Count > 0)
            {
                var first = _installed[0];
                _installed.RemoveAt(0);
                SetHero(first, "READY TO PLAY", first.Source);
            }
            else HeroCard.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) { Log($"Home load failed: {ex.Message}"); }
    }

    // Home showed blank tiles for games the Library page hadn't enriched yet (Balatro,
    // Fall Guys). Look up missing covers here too: Steam by app id, others by exact name.
    private bool _fillingCovers;
    private async Task FillMissingCoversAsync(System.Collections.Generic.List<LibraryGameViewModel> games)
    {
        if (_fillingCovers) return;
        _fillingCovers = true;
        try
        {
            foreach (var vm in games.Where(g => !_metadataService.HasCover(g.GameData.Id)).Take(30))
            {
                string? url = null;
                if (vm.Source == "Steam" && int.TryParse(vm.GameData.Id, out var appId))
                    url = await _sgdb.GetVerticalCoverAsync(appId);
                if (url == null && await _sgdb.SearchGameIdAsync(vm.Name) is int sgdbId)
                    url = await _sgdb.GetVerticalCoverByGameIdAsync(sgdbId);
                if (string.IsNullOrEmpty(url)) continue;
                _metadataService.SetCover(vm.GameData.Id, url);
                vm.ImgCapsule = url;
                if (_hero?.GameData.Id == vm.GameData.Id && HeroImage.Source == null)
                    try { HeroImage.Source = new BitmapImage(new Uri(url)); } catch (System.Exception __ex2) { LegionDeck.Core.Services.AppLog.Swallowed(__ex2); }
            }
        }
        catch (Exception ex) { Log($"Cover lookup failed: {ex.Message}"); }
        finally { _fillingCovers = false; }
    }

    private static string Describe(PlayHistoryService.Entry e)
    {
        var ago = DateTime.UtcNow - e.LastPlayedUtc;
        string when = ago.TotalMinutes < 2 ? "just now"
            : ago.TotalHours < 1 ? $"{(int)ago.TotalMinutes} min ago"
            : ago.TotalDays < 1 ? $"{(int)ago.TotalHours} h ago"
            : ago.TotalDays < 2 ? "yesterday"
            : $"{(int)ago.TotalDays} days ago";
        var played = e.TotalSeconds >= 60 ? $" · {TimeSpan.FromSeconds(e.TotalSeconds).TotalHours:0.#} h played" : "";
        return $"{e.Game.Source} · last played {when}{played}";
    }

    private void SetHero(LibraryGameViewModel vm, string label, string subtitle)
    {
        _hero = vm;
        HeroLabel.Text = label;
        HeroTitle.Text = vm.Name;
        HeroSubtitle.Text = subtitle;
        var running = PlayHistoryService.Instance.IsRunning(vm.GameData);
        HeroPlayButton.Content = running ? "Playing" : vm.IsInstalled ? "Play" : "Install";
        var art = _metadataService.GetHero(vm.GameData.Id) ?? vm.ImgCapsule;
        try { HeroImage.Source = string.IsNullOrEmpty(art) ? null : new BitmapImage(new Uri(art)); } catch { HeroImage.Source = null; }
        HeroCard.Visibility = Visibility.Visible;
    }

    private async void HeroPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_hero == null || PlayHistoryService.Instance.IsRunning(_hero.GameData)) return;
        await _libraryService.LaunchGameAsync(_hero.GameData);
    }

    private void HeroDetails_Click(object sender, RoutedEventArgs e)
    {
        if (_hero != null) Frame.Navigate(typeof(GameDetailsPage), _hero);
    }

    private void Tile_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryGameViewModel vm) Frame.Navigate(typeof(GameDetailsPage), vm);
    }

    private static readonly string[] ModeNames = { "", "Quiet", "Balanced", "Performance" };

    private async Task RefreshStatusAsync()
    {
        try
        {
            var battery = Windows.System.Power.PowerManager.RemainingChargePercent;
            var charging = Windows.System.Power.PowerManager.PowerSupplyStatus != Windows.System.Power.PowerSupplyStatus.NotPresent;
            BatteryText.Text = $"{battery}%{(charging ? " ⚡" : "")}";

            var s = await GoTweaksService.Instance.GetStatusAsync();
            if (s == null)
            {
                ModeText.Text = "GoTweaks off";
                TdpText.Text = FanText.Text = "—";
                TempText.Text = CpuLoad.Read() is int l ? $"{l}% load" : "—";
                return;
            }
            ModeText.Text = s.PerformanceMode switch
            {
                int m when m >= 1 && m <= 3 => ModeNames[m],
                255 => s.AutoTdpEnabled == true ? "Auto TDP" : "Custom",
                _ => "—",
            };
            TdpText.Text = s.CurrentTdpWatts is double w ? $"{w:0} W"
                         : s.TdpSlowWatts is int slow ? $"{slow} W limit" : "—";
            // GoTweaks only reads the CPU temperature while its fan page is open, so fall back
            // to CPU load (device 29 Nov: the CPU box was always "—").
            TempText.Text = s.CpuTempC is int t ? $"{t} °C" : CpuLoad.Read() is int load ? $"{load}% load" : "—";
            FanText.Text = s.FanRpm is int rpm ? $"{rpm} rpm" : "—";
        }
        catch (Exception ex) { Log($"Status refresh failed: {ex.Message}"); }
    }

    /// <summary>System-wide CPU load from GetSystemTimes deltas (no admin, no extra packages).</summary>
    private static class CpuLoad
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        private static long _idle, _total;

        public static int? Read()
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
            var total = kernel + user; // kernel time includes idle
            var dIdle = idle - _idle; var dTotal = total - _total;
            _idle = idle; _total = total;
            if (dTotal <= 0) return null;
            return (int)Math.Round(100.0 * (dTotal - dIdle) / dTotal);
        }
    }

    private static void Log(string message)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - [HomePage] {message}\n");
        }
        catch (System.Exception __ex3) { LegionDeck.Core.Services.AppLog.Swallowed(__ex3); }
    }
}
