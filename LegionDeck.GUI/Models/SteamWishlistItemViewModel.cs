using Microsoft.UI.Xaml;
using LegionDeck.Core.Models;

namespace LegionDeck.GUI.Models;

public class SteamWishlistItemViewModel : SteamWishlistItem
{
    public SteamWishlistItemViewModel() { }

    public SteamWishlistItemViewModel(SteamWishlistItem item)
    {
        this.AppId = item.AppId;
        this.Name = item.Name;
        // Default to Steam vertical art
        this.ImgCapsule = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{item.AppId}/library_600x900_2x.jpg";
    }

    public bool IsOnGamePass { get; set; }
    public bool IsOnEaPlay { get; set; }
    public bool IsOnEaPlayPro { get; set; }
    public bool IsOnUbisoftPlus { get; set; }
    public bool UserHasAccess { get; set; }

    public Visibility GamePassVisibility => IsOnGamePass ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EaPlayVisibility => IsOnEaPlay ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EaPlayProVisibility => IsOnEaPlayPro ? Visibility.Visible : Visibility.Collapsed;
    public Visibility UbisoftPlusVisibility => IsOnUbisoftPlus ? Visibility.Visible : Visibility.Collapsed;
    
    // Cheapest current deal from IsThereAnyDeal (set during sync, cached with the item).
    public decimal? BestPrice { get; set; }
    public string? PriceCurrency { get; set; }
    public int PriceCut { get; set; }
    public string? PriceShop { get; set; }
    public decimal? HistoricalLow { get; set; }

    public string PriceText => BestPrice is decimal p
        ? (PriceCurrency == "GBP" ? $"£{p:0.00}" : $"{p:0.00} {PriceCurrency}") + (string.IsNullOrEmpty(PriceShop) ? "" : $" at {PriceShop}")
        : "";
    public Visibility PriceVisibility => BestPrice.HasValue && !UserHasAccess ? Visibility.Visible : Visibility.Collapsed;
    public string CutText => PriceCut > 0 ? $"-{PriceCut}%" : "";
    public Visibility CutVisibility => PriceCut > 0 && !UserHasAccess ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LowestEverVisibility => BestPrice.HasValue && HistoricalLow.HasValue && HistoricalLow > 0 && BestPrice <= HistoricalLow && !UserHasAccess ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Bump when the sync adds data, so older caches are refreshed in the background.</summary>
    public const int CurrentCacheVersion = 3;
    public int CacheVersion { get; set; }
    public string? SteamPriceText { get; set; }

    /// <summary>Store where this game is already in the library (Epic giveaways etc.), set at load; not cached.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? OwnedOn { get; set; }
    /// <summary>The game's id in that store's library (the Xbox product id for Game Pass / Xbox), set at load; not cached.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? OwnedOnId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string OwnedOnText => OwnedOn ?? "";
    [System.Text.Json.Serialization.JsonIgnore]
    public Visibility OwnedOnVisibility => OwnedOn != null ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>One line under every tile: owned elsewhere, the best deal, or the Steam price.</summary>
    public string DetailText =>
        OwnedOn != null ? $"In your {OwnedOn} library"
        : UserHasAccess ? "Included with your subscription"
        : BestPrice.HasValue ? PriceText
                : !string.IsNullOrEmpty(SteamPriceText) ? $"{SteamPriceText} on Steam"
        : ReleaseDateComingSoon ? "No pre-order deals yet" : "No deals found";

    /// <summary>Release line only for games not out yet: "Coming 2027", "Coming soon" (Alex, 30 Nov: released games don't need a date).</summary>
    public string ReleaseText =>
        !ReleaseDateComingSoon ? ""
        : string.IsNullOrWhiteSpace(ReleaseDate) || ReleaseDate.Contains("To be announced", StringComparison.OrdinalIgnoreCase)
            ? "Coming soon" : $"Coming {ReleaseDate}";
    public Visibility ReleaseVisibility => string.IsNullOrEmpty(ReleaseText) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Cover as an ImageSource; binding Image.Source to a string crashes x:Bind on null/"" (see XamlBindingSafetyTests).</summary>
    public Microsoft.UI.Xaml.Media.ImageSource? CoverImage
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ImgCapsule)) return null;
            try { return new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new System.Uri(ImgCapsule)); }
            catch (System.Exception ex) { LegionDeck.Core.Services.AppLog.Swallowed(ex); return null; }
        }
    }

    public string AccessStatus => UserHasAccess ? "FREE TO PLAY" : "";
    public Visibility AccessVisibility => UserHasAccess ? Visibility.Visible : Visibility.Collapsed;
}
