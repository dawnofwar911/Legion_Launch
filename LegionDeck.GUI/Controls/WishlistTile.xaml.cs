using LegionDeck.GUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LegionDeck.GUI.Controls;

public sealed partial class WishlistTile : UserControl
{
    public static readonly DependencyProperty ItemProperty =
        DependencyProperty.Register(nameof(Item), typeof(SteamWishlistItemViewModel), typeof(WishlistTile), new PropertyMetadata(null));

    public SteamWishlistItemViewModel? Item
    {
        get => (SteamWishlistItemViewModel?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public WishlistTile() => InitializeComponent();
}
