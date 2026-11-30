using LegionDeck.Core.Services;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System;

namespace LegionDeck.GUI.Models;

public class LibraryGameViewModel : INotifyPropertyChanged
{
    public LocalLibraryService.InstalledGame GameData { get; }
    
    private string _name;
    public string Name 
    { 
        get => _name;
        set
        {
            if (_name != value)
            {
                _name = value;
                OnPropertyChanged();
            }
        }
    }

    private string _imgCapsule;
    public string ImgCapsule
    {
        get => _imgCapsule;
        set
        {
            value = SafeImageUrl(value);
            if (_imgCapsule != value)
            {
                _imgCapsule = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CoverImage));
            }
        }
    }

    /// <summary>
    /// x:Bind converts the string to an ImageSource and throws on "" or anything that isn't a URI
    /// (device 30 Nov: HomePage crashed after the covers_v4 reset), so keep only usable values.
    /// </summary>
    public static string SafeImageUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null!;
        value = value.Trim();
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeFile || uri.Scheme == "ms-appx" || uri.Scheme == "ms-appdata")
            ? value : null!;
    }

    /// <summary>
    /// The cover as an ImageSource. Binding Image.Source to the string made x:Bind call
    /// XamlBindingHelper.ConvertValue, which throws ArgumentException("value") for null/empty
    /// (device 30 Nov: Home crashed on every start). Null here just leaves the tile blank.
    /// </summary>
    public Microsoft.UI.Xaml.Media.ImageSource? CoverImage
    {
        get
        {
            if (string.IsNullOrEmpty(_imgCapsule)) return null;
            try { return new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(_imgCapsule)); }
            catch (Exception ex) { AppLog.Swallowed(ex); return null; }
        }
    }

    public string Source => GameData.Source;
    public bool IsInstalled => GameData.IsInstalled;
    public bool IsNotRedeemed => Source.Contains("(Not Redeemed)", StringComparison.OrdinalIgnoreCase) || 
                                 Source.Contains("(Unclaimed)", StringComparison.OrdinalIgnoreCase);

    public string StatusText 
    {
        get
        {
            if (IsNotRedeemed) return "NOT REDEEMED";
            if (IsInstalled) return "READY TO PLAY";
            return "IN CLOUD";
        }
    }

    private string _type = "game"; 
    public string Type
    {
        get => _type;
        set
        {
            if (_type != value)
            {
                _type = value;
                OnPropertyChanged();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public LibraryGameViewModel(LocalLibraryService.InstalledGame game)
    {
        GameData = game;
        _name = game.Name;
        
        if (!string.IsNullOrEmpty(game.BackgroundImage))
        {
            _imgCapsule = SafeImageUrl(game.BackgroundImage);
        }
        else if (game.Source == "Steam")
            _imgCapsule = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{game.Id}/library_600x900_2x.jpg";
        else
            _imgCapsule = null!; // no cover yet: the tile shows the game's name instead of Spacewar's art
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}