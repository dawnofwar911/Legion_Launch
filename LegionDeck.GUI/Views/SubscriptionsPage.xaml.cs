using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using LegionDeck.Core.Services;
using LegionDeck.GUI.Models;
using System;
using System.Threading.Tasks;
using System.Collections.ObjectModel;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;

namespace LegionDeck.GUI.Views;

public sealed partial class SubscriptionsPage : Page
{
    private readonly XboxDataService _xboxData = new();
    private readonly EaDataService _eaData = new();
    private readonly UbisoftDataService _ubisoftData = new();
    private ObservableCollection<SteamWishlistItemViewModel> Matches { get; } = new();
    
    private readonly string _wishlistCachePath;

    public SubscriptionsPage()
    {
        this.InitializeComponent();
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _wishlistCachePath = Path.Combine(appData, "LegionDeck", "Cache", "wishlist_cache.json");
        
        MatchesGridView.ItemsSource = Matches;
        _focus = new Controls.GridFocusMemory(MatchesGridView);
    }

    private readonly Controls.GridFocusMemory _focus;
    private DateTime _lastStatusCheck = DateTime.MinValue;
    private DateTime _lastCacheWrite = DateTime.MinValue;
    private bool _refreshing;

    /// <summary>
    /// Only re-check when something could have changed: the subscription checks are cached for
    /// 15 minutes and the matches only reload when the wishlist cache file changes
    /// (Alex, 30 Nov: the page refreshed on every visit).
    /// </summary>
    private bool NeedsRefresh =>
        DateTime.Now - _lastStatusCheck > TimeSpan.FromMinutes(15) ||
        (File.Exists(_wishlistCachePath) && File.GetLastWriteTime(_wishlistCachePath) != _lastCacheWrite);

    private void MatchesGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SteamWishlistItemViewModel vm) Frame.Navigate(typeof(GameDetailsPage), vm);
    }

    private async Task RefreshDashboard()
    {
        if (_refreshing) return;
        _refreshing = true;
        try { await RefreshDashboardCore(); }
        finally { _refreshing = false; }
    }

    private async Task RefreshDashboardCore()
    {
        // Silent when there's already something on screen.
        LoadingRing.IsActive = Matches.Count == 0;
        NoMatchesText.Visibility = Visibility.Collapsed;
        _lastStatusCheck = DateTime.Now;

        // 1. Refresh Status
        var xboxTask = _xboxData.GetGamePassSubscriptionDetailsAsync();
        var eaTask = _eaData.GetEaPlaySubscriptionDetailsAsync();
        var ubiTask = _ubisoftData.GetUbisoftPlusSubscriptionDetailsAsync();

        await Task.WhenAll(xboxTask, eaTask, ubiTask);

        // Settings > My subscriptions wins over detection (Game Pass can't be detected reliably).
        var (xboxStatus, xboxManual) = App.Config.ResolveSubscription("XBOX", xboxTask.Result);
        var (eaStatus, eaManual) = App.Config.ResolveSubscription("EA", eaTask.Result);
        var (ubiStatus, ubiManual) = App.Config.ResolveSubscription("UBISOFT", ubiTask.Result);

        // Only confirmed statuses count; "Unknown ..." and "Not signed in" never unlock matches.
        bool hasGP = xboxStatus is "Xbox Game Pass Ultimate" or "PC Game Pass" or "Xbox Game Pass";
        bool hasEA = eaStatus is "EA Play" or "EA Play Pro";

        // The card title already says "Xbox Game Pass"; a plain detection shows as Active, a known tier by name.
        var xboxShown = xboxStatus == "Xbox Game Pass" ? "Active" : xboxStatus;
        // PC Game Pass and Ultimate both include EA Play, so don't show None when it comes through Game Pass.
        var eaShown = (!hasEA && hasGP && eaStatus is "None" or "Error" or "") ? "Included with your Game Pass" : eaStatus;
        XboxStatusText.Text = xboxManual ? $"{xboxShown} (set in Settings)" : xboxShown;
        EaStatusText.Text = eaManual ? $"{eaShown} (set in Settings)" : eaShown;
        UbiStatusText.Text = ubiManual ? $"{ubiStatus} (set in Settings)" : ubiStatus;
        bool hasEaPro = eaStatus == "EA Play Pro";
        bool hasUbi = ubiStatus.StartsWith("Ubisoft+");

        // 2. Load Cached Wishlist and Filter
        if (File.Exists(_wishlistCachePath))
        {
            try
            {
                _lastCacheWrite = File.GetLastWriteTime(_wishlistCachePath);
                var json = await File.ReadAllTextAsync(_wishlistCachePath);
                var cachedItems = JsonSerializer.Deserialize<List<SteamWishlistItemViewModel>>(json);
                
                if (cachedItems != null)
                {
                    var matches = cachedItems.Where(item => 
                        (item.IsOnGamePass && hasGP) ||
                        (item.IsOnEaPlay && (hasEA || hasGP)) ||
                        (item.IsOnEaPlayPro && hasEaPro) ||
                        (item.IsOnUbisoftPlus && hasUbi)
                    ).ToList();

                    // Keep the list (and the focused tile) when nothing changed.
                    if (!matches.Select(m => m.AppId).SequenceEqual(Matches.Select(m => m.AppId)))
                    {
                        Matches.Clear();
                        foreach (var m in matches) Matches.Add(m);
                    }
                }
            }
            catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
        }

        LoadingRing.IsActive = false;
        NoMatchesText.Visibility = Matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    
    protected override async void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.NavigationMode == Microsoft.UI.Xaml.Navigation.NavigationMode.Back)
            await _focus.RestoreAsync();
        if (NeedsRefresh) await RefreshDashboard();
    }
}
