using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using LegionDeck.Core.Services;
using LegionDeck.Core.Models;
using LegionDeck.GUI.Models;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System;
using System.Threading;
using System.IO;
using System.Text.Json;
using System.Net.Http;
using System.Collections.Concurrent;

namespace LegionDeck.GUI.Views;

public sealed partial class WishlistPage : Page
{
    private ObservableCollection<SteamWishlistItemViewModel> Wishlist { get; } = new();
    private readonly SteamWishlistService _wishlistService = new(App.Config);
    private readonly SubscriptionLibraryService _subLibraryService = new();
    private readonly ItadApiService _itadService;
    private readonly SteamGridDbService _sgdbService;
    private readonly ConfigService _configService = new();
    private readonly XboxDataService _xboxData = new();
    private readonly EaDataService _eaData = new();
    private readonly UbisoftDataService _ubisoftData = new();
    private readonly HttpClient _httpClient = new();
    private readonly SteamAuthService _steamAuth = new();
    private readonly MetadataService _metadataService;
    private readonly GameEnrichmentService _enrichmentService;
    
    private readonly string _cachePath;
    private int _lastSelectedIndex = -1;
    private bool _isDataLoaded = false;

    public WishlistPage()
    {
        this.InitializeComponent();
        _itadService = new ItadApiService(_configService);
        _sgdbService = new SteamGridDbService(_configService);
        _metadataService = new MetadataService();
        _enrichmentService = new GameEnrichmentService(_configService, _metadataService);
        
        WishlistGridView.ItemsSource = Wishlist;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _cachePath = Path.Combine(appData, "LegionDeck", "Cache", "wishlist_cache.json");
        
        this.Loaded += WishlistPage_Loaded;
    }

    private void Log(string message)
    {
        try
        {
            var path = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "LegionDeck", "startup.log");
            System.IO.File.AppendAllText(path, $"{System.DateTime.Now:yyyy-MM-dd HH:mm:ss} - [WishlistPage] {message}\n");
        }
        catch (System.Exception __ex1) { LegionDeck.Core.Services.AppLog.Swallowed(__ex1); }
    }

    protected override async void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        
        if (e.NavigationMode == Microsoft.UI.Xaml.Navigation.NavigationMode.Back)
        {
            // Restore focus to grid when coming back
            await Task.Delay(100);
            
            if (_lastSelectedIndex >= 0 && _lastSelectedIndex < WishlistGridView.Items.Count)
            {
                var item = WishlistGridView.Items[_lastSelectedIndex];
                WishlistGridView.ScrollIntoView(item);
                
                var container = WishlistGridView.ContainerFromIndex(_lastSelectedIndex) as Control;
                container?.Focus(FocusState.Keyboard);
            }
            else
            {
                WishlistGridView.Focus(FocusState.Keyboard);
            }
        }
    }

    private async void WishlistPage_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_isDataLoaded) return;

            Log("WishlistPage_Loaded started");
            await LoadFromCache();
            
            if (Wishlist.Count == 0)
            {
                Log("Cache empty or not found.");
                _ = SyncWishlistAsync();
            }
            else
            {
                _isDataLoaded = true;
                // The cache is shown straight away, but refresh it in the background when it's old
                // or predates price and subscription data (otherwise prices and Game Pass badges never appear).
                var age = DateTime.Now - File.GetLastWriteTime(_cachePath);
                bool noEnrichment = Wishlist.Any(w => w.CacheVersion < SteamWishlistItemViewModel.CurrentCacheVersion);
                if (age > TimeSpan.FromHours(12) || noEnrichment)
                {
                    Log($"Wishlist cache is {(noEnrichment ? "from an older version" : $"{age.TotalHours:F0} h old")}; refreshing in the background.");
                    _ = SyncWishlistAsync();
                }
            }
            
            // Focus item container
            if (Wishlist.Any())
            {
                if (WishlistGridView.SelectedIndex < 0) WishlistGridView.SelectedIndex = 0;
                
                await Task.Delay(100);
                var container = WishlistGridView.ContainerFromIndex(WishlistGridView.SelectedIndex) as Control;
                container?.Focus(FocusState.Programmatic);
            }
        }
        catch (Exception ex)
        {
            Log($"Error loading wishlist: {ex.Message}");
        }
    }

    private async Task LoadFromCache()
    {
        if (File.Exists(_cachePath))
        {
            try
            {
                var json = await File.ReadAllTextAsync(_cachePath);
                var cachedItems = JsonSerializer.Deserialize<List<SteamWishlistItemViewModel>>(json);
                if (cachedItems != null)
                {
                    cachedItems = await MarkOwnedAsync(cachedItems);
                    Wishlist.Clear();
                    foreach (var item in cachedItems)
                    {
                        Wishlist.Add(item);
                    }
                    Log($"Loaded {Wishlist.Count} items from cache");
                }
            }
            catch (Exception ex)
            {
                Log($"Failed to load cache: {ex.Message}");
            }
        }
        else
        {
            Log("No cache file found.");
        }
    }

    /// <summary>
    /// Games you already own on Steam are dropped (Steam's own list can lag, or come from the
    /// saved copy when Steam can't be reached). Installed games are dropped too. Games owned (not installed) on another store stay, labelled with
    /// that store and listed first, so you can install them from there instead (Alex, 30 Nov).
    /// </summary>
    private static async Task<List<SteamWishlistItemViewModel>> MarkOwnedAsync(List<SteamWishlistItemViewModel> items)
    {
        try
        {
            var cache = new LibraryCacheService();
            var steam = await cache.LoadLibraryAsync("Steam");
            var steamIds = new HashSet<string>(steam.Select(g => g.Id));
            var steamNames = new HashSet<string>(steam.Select(g => LocalLibraryService.NormalizeName(g.Name)).Where(k => k.Length > 0));
            var dropped = items.Where(i => steamIds.Contains(i.AppId.ToString()) || steamNames.Contains(LocalLibraryService.NormalizeName(i.Name))).ToList();
            if (dropped.Count > 0)
                AppLog.Write("wishlist", $"Hiding {dropped.Count} wishlist games you own on Steam: " + string.Join(", ", dropped.Select(d => d.Name)));
            items = items.Except(dropped).ToList();

            // Installed games (any launcher) don't need to be on the list at all (Alex, 30 Nov).
            var installed = new HashSet<string>();
            try
            {
                foreach (var g in await Task.Run(() => new LocalLibraryService().GetInstalledGames()))
                {
                    var key = LocalLibraryService.NormalizeName(g.Name);
                    if (key.Length > 0) installed.Add(key);
                }
            }
            catch (Exception ex) { AppLog.Swallowed(ex); }

            var owned = new Dictionary<string, string>();
            var ownedIds = new Dictionary<string, string>();
            foreach (var store in new[] { "Epic", "EA", "Ubisoft", "Battle.net", "Xbox" })
                foreach (var g in await cache.LoadLibraryAsync(store))
                {
                    var key = LocalLibraryService.NormalizeName(g.Name);
                    if (key.Length == 0) continue;
                    if (g.IsInstalled) installed.Add(key);
                    if (owned.TryAdd(key, store)) ownedIds[key] = g.Id;
                }

            var installedHits = items.Where(i => installed.Contains(LocalLibraryService.NormalizeName(i.Name))).ToList();
            if (installedHits.Count > 0)
                AppLog.Write("wishlist", $"Hiding {installedHits.Count} installed wishlist games: " + string.Join(", ", installedHits.Select(d => d.Name)));
            items = items.Except(installedHits).ToList();

            foreach (var i in items)
            {
                var key = LocalLibraryService.NormalizeName(i.Name);
                i.OwnedOn = owned.TryGetValue(key, out var store) ? store : null;
                i.OwnedOnId = i.OwnedOn != null && ownedIds.TryGetValue(key, out var id) ? id : null;
            }
            var n = items.Count(i => i.OwnedOn != null);
            if (n > 0) AppLog.Write("wishlist", $"{n} wishlist games are already in another library: " + string.Join(", ", items.Where(i => i.OwnedOn != null).Select(i => $"{i.Name} ({i.OwnedOn})")));
            return items.OrderByDescending(i => i.OwnedOn != null).ToList();
        }
        catch (Exception ex) { AppLog.Swallowed(ex); return items; }
    }

    /// <summary>Swap in a refreshed list, keeping the focused game selected where possible.</summary>
    private void ReplaceWishlist(List<SteamWishlistItemViewModel> ordered)
    {
        var selectedId = (WishlistGridView.SelectedItem as SteamWishlistItemViewModel)?.AppId;
        bool hadFocus = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) is GridViewItem;
        Wishlist.Clear();
        foreach (var i in ordered) Wishlist.Add(i);
        var idx = selectedId is int id ? ordered.FindIndex(i => i.AppId == id) : -1;
        if (idx < 0 && ordered.Count > 0) idx = 0;
        if (idx < 0) return;
        WishlistGridView.SelectedIndex = idx;
        if (hadFocus)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                (WishlistGridView.ContainerFromIndex(idx) as Control)?.Focus(FocusState.Keyboard));
    }

    private async Task SaveToCache(List<SteamWishlistItemViewModel> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            var json = JsonSerializer.Serialize(items);
            await File.WriteAllTextAsync(_cachePath, json);
            Log("Saved wishlist to cache");
        }
        catch (Exception ex)
        {
            Log($"Failed to save cache: {ex.Message}");
        }
    }

    private async Task<bool> RemoteImageExists(string url)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var request = new HttpRequestMessage(HttpMethod.Head, url);
            var response = await _httpClient.SendAsync(request, cts.Token);
            return response.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    private async void SyncButton_Click(object sender, RoutedEventArgs e)
    {
        await SyncWishlistAsync();
    }

    private void SortByName_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem item)
        {
            var list = Wishlist.ToList();
            if (item.Tag?.ToString() == "NameAsc")
                list = list.OrderBy(g => g.Name).ToList();
            else
                list = list.OrderByDescending(g => g.Name).ToList();

            Wishlist.Clear();
            foreach (var g in list) Wishlist.Add(g);
        }
    }

    private async Task SyncWishlistAsync(bool retryOnAuthFailure = true)
    {
        Log("SyncWishlistAsync started");
        // With saved games on screen, refresh silently and swap the list in when done
        // (Alex, 30 Nov: the visible re-load on every launch was slow). Spinner only when empty.
        bool silent = Wishlist.Count > 0;
        LoadingRing.IsActive = !silent;
        
        try
        {
            List<SteamWishlistItem> items;
            try
            {
                items = await _wishlistService.GetWishlistAsync();
                Log($"Fetched {items.Count} items from SteamWishlistService");
            }
            catch (Exception ex) when (Wishlist.Count > 0 && !(ex is UnauthorizedAccessException && retryOnAuthFailure))
            {
                // Steam's list couldn't be fetched (session expired, offline): still refresh prices,
                // release dates and Game Pass for the games we already have, so tiles aren't blank.
                Log($"Couldn't fetch the wishlist from Steam ({ex.GetType().Name}: {ex.Message}); refreshing details for the {Wishlist.Count} saved games instead.");
                items = Wishlist.Select(w => new SteamWishlistItem { AppId = w.AppId, Name = w.Name, Priority = w.Priority, Added = w.Added }).ToList();
            }
            
            if (!silent) Wishlist.Clear();
            var processedItems = new ConcurrentBag<SteamWishlistItemViewModel>();
            
            var gpStatus = App.Config.ResolveSubscription("XBOX", await _xboxData.GetGamePassSubscriptionDetailsAsync()).Status;
            bool hasGP = gpStatus is "Xbox Game Pass Ultimate" or "PC Game Pass" or "Xbox Game Pass";
            
            var eaStatus = App.Config.ResolveSubscription("EA", await _eaData.GetEaPlaySubscriptionDetailsAsync()).Status;
            bool hasEA = eaStatus is "EA Play" or "EA Play Pro";

            var ubiStatus = App.Config.ResolveSubscription("UBISOFT", await _ubisoftData.GetUbisoftPlusSubscriptionDetailsAsync()).Status;
            bool hasUbi = ubiStatus.StartsWith("Ubisoft+");

            // Fetch EA lists once per sync
            var eaStandardList = await _subLibraryService.GetEaPlayStandardGamesAsync();
            var eaProList = await _subLibraryService.GetEaPlayProGamesAsync();
            var eaStandardNames = new HashSet<string>(eaStandardList.Select(g => g.Name.ToLower()));
            var eaProNames = new HashSet<string>(eaProList.Select(g => g.Name.ToLower()));

            var semaphore = new SemaphoreSlim(5);
            var tasks = items.Select(async item =>
            {
                await semaphore.WaitAsync();
                try
                {
                    var info = await _wishlistService.GetAppInfoAsync(item.AppId);
                    if (info?.Name != null) item.Name = info.Name;
                    if (info != null)
                    {
                        item.ReleaseDateComingSoon = info.ComingSoon;
                        item.ReleaseDate = info.ReleaseDate;
                    }

                    var vm = new SteamWishlistItemViewModel(item) { SteamPriceText = info?.SteamPrice, CacheVersion = SteamWishlistItemViewModel.CurrentCacheVersion };
                    
                    bool artFound = false;
                    var sgdbArt = await _sgdbService.GetVerticalCoverAsync(item.AppId);
                    if (!string.IsNullOrEmpty(sgdbArt))
                    {
                        vm.ImgCapsule = sgdbArt;
                        artFound = true;
                    }

                    if (!artFound)
                    {
                        var verticalUrl = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{item.AppId}/library_600x900_2x.jpg";
                        if (await RemoteImageExists(verticalUrl))
                        {
                            vm.ImgCapsule = verticalUrl;
                            artFound = true;
                        }
                    }

                    if (!artFound)
                    {
                        // Fallback: Try searching SGDB by name
                        var gameId = await _sgdbService.SearchGameIdAsync(item.Name ?? $"Steam App {item.AppId}");
                        if (gameId.HasValue)
                        {
                            var coverUrl = await _sgdbService.GetVerticalCoverByGameIdAsync(gameId.Value);
                            if (!string.IsNullOrEmpty(coverUrl))
                            {
                                vm.ImgCapsule = coverUrl;
                                artFound = true;
                            }
                        }
                    }

                    if (!artFound)
                    {
                        vm.ImgCapsule = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{item.AppId}/header.jpg";
                    }

                    if (!string.IsNullOrEmpty(item.Name))
                    {
                        var plains = await _itadService.GetPlainIdsAsync(item.Name);
                        vm.PlainIds = plains;
                        if (plains.Any())
                        {
                            var subs = await _itadService.IsOnSubscriptionAsync(plains);
                            var allSubs = subs.Values.SelectMany(x => x).Distinct().ToList();
                            
                            string lowerName = vm.Name?.ToLower() ?? "";
                            vm.IsOnGamePass = allSubs.Any(s => s.Contains("Game Pass"));
                            vm.IsOnEaPlay = allSubs.Any(s => s.Contains("EA Play")) || eaStandardNames.Contains(lowerName);
                            // Only mark as Pro if it's in the Pro list AND NOT in the Standard list
                            vm.IsOnEaPlayPro = eaProNames.Contains(lowerName) && !eaStandardNames.Contains(lowerName);
                            vm.IsOnUbisoftPlus = allSubs.Any(s => s.Contains("Ubisoft+"));

                            bool hasEaPro = eaStatus.Contains("Pro");
                            bool hasEaStandard = eaStatus.Contains("EA Play") && !hasEaPro;

                            vm.UserHasAccess = (vm.IsOnGamePass && hasGP) || 
                                               (vm.IsOnEaPlay && (hasEA || hasGP)) || 
                                               (vm.IsOnEaPlayPro && hasEaPro) ||
                                               (vm.IsOnUbisoftPlus && hasUbi);

                            if (!vm.UserHasAccess && await _itadService.GetBestPriceAsync(plains[0]) is { } price)
                            {
                                vm.BestPrice = price.Amount;
                                vm.PriceCurrency = price.Currency;
                                vm.PriceCut = price.Cut;
                                vm.PriceShop = price.Shop;
                                vm.HistoricalLow = price.HistoricalLow;
                            }
                        }
                    }

                    processedItems.Add(vm);
                    if (!silent) DispatcherQueue.TryEnqueue(() => Wishlist.Add(vm));
                }
                finally { semaphore.Release(); }
            });

            await Task.WhenAll(tasks);
            var done = processedItems.ToList();
            Log($"Wishlist details: {done.Count} games, {done.Count(v => v.BestPrice.HasValue)} with ITAD deals, " +
                $"{done.Count(v => v.UserHasAccess)} included, {done.Count(v => v.ReleaseDateComingSoon)} coming soon, " +
                $"{done.Count(v => !string.IsNullOrEmpty(v.SteamPriceText))} with a Steam price, {done.Count(v => v.PlainIds.Count == 0)} not matched on ITAD.");

            // Games you can already play with your subscriptions first, then the biggest discounts.
            var ordered = await MarkOwnedAsync(processedItems.OrderByDescending(i => i.UserHasAccess).ThenByDescending(i => i.PriceCut).ThenBy(i => i.Name).ToList());
            DispatcherQueue.TryEnqueue(() => ReplaceWishlist(ordered));
            await SaveToCache(processedItems.ToList());
            _isDataLoaded = true;
            Log("Sync completed successfully");
            
            // Start background enrichment
            _ = EnrichWishlistAsync(processedItems.ToList());
        }
        catch (UnauthorizedAccessException)
        {
            // Keep the cookie file: deleting it also lost the SteamID the library sync needs,
            // and a successful refresh overwrites it anyway.

            if (retryOnAuthFailure)
            {
                Log("Steam session expired. Attempting silent refresh...");
                // Use RefreshSessionAsync to try and renew cookies without showing a window
                var success = await _steamAuth.RefreshSessionAsync();
                if (success)
                {
                    Log("Silent refresh successful. Retrying sync...");
                    await SyncWishlistAsync(false); // Retry once
                }
                else
                {
                     Log("Silent refresh failed. User interaction required (Login in Settings). Refreshing details for saved games.");
                     await SyncWishlistAsync(false);
                }
            }
            else
            {
                Log("Steam session expired and retry failed.");
            }
        }
        catch (Exception ex)
        {
            Log($"Error during sync: {ex.Message}\n{ex.StackTrace}");
        }
        finally
        {
            if (!retryOnAuthFailure || LoadingRing.IsActive) 
                LoadingRing.IsActive = false;
        }
    }

    private async Task EnrichWishlistAsync(List<SteamWishlistItemViewModel> items)
    {
        Log("Starting background enrichment...");
        foreach (var item in items)
        {
            try
            {
                // We pass "Steam" as source because wishlist items are by definition from Steam
                await _enrichmentService.EnrichGameAsync(item.AppId.ToString(), item.Name, "Steam");
                await Task.Delay(250); // Be polite
            }
            catch (Exception ex)
            {
                Log($"Enrichment failed for {item.Name}: {ex.Message}");
            }
        }
        Log("Background enrichment completed.");
    }

    private void WishlistGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SteamWishlistItemViewModel vm)
        {
            _lastSelectedIndex = WishlistGridView.Items.IndexOf(vm);
            Log($"Wishlist item clicked: {vm.Name} (Index: {_lastSelectedIndex}). Navigating to details.");
            this.Frame.Navigate(typeof(GameDetailsPage), vm);
        }
    }

    private void WishlistGridView_GettingFocus(UIElement sender, Microsoft.UI.Xaml.Input.GettingFocusEventArgs args)
    {
        if (args.NewFocusedElement == WishlistGridView && WishlistGridView.Items.Count > 0)
        {
            // If we have a saved index, use it
            int index = _lastSelectedIndex >= 0 ? _lastSelectedIndex : 0;
            var container = WishlistGridView.ContainerFromIndex(index) as Control;
            if (container != null)
            {
                args.TrySetNewFocusedElement(container);
                args.Handled = true;
            }
        }
    }

    private void WishlistGridView_LostFocus(object sender, RoutedEventArgs e)
    {
        // No explicit selected index to clear if SelectionMode="None", 
        // but we ensure focus restoration logic is ready for return.
    }

    private void WishlistGridView_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        // Add specific wishlist gamepad logic here if needed (e.g. Y for refresh)
        if (e.Key == Windows.System.VirtualKey.GamepadY || e.Key == Windows.System.VirtualKey.Y)
        {
             _ = SyncWishlistAsync();
             e.Handled = true;
        }
    }

    // The focus border sits outside the tile; scroll far enough that the whole border shows
    // (device 30 Nov: it was cut off on the bottom row).
    private void Grid_BringFocusedIntoView(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is GridViewItem gvi)
            gvi.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true, TargetRect = new Windows.Foundation.Rect(-12, -24, gvi.ActualWidth + 24, gvi.ActualHeight + 56) });
    }
}
