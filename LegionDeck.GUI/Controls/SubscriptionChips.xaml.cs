using LegionDeck.GUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LegionDeck.GUI.Controls;

public sealed partial class SubscriptionChips : UserControl
{
    public static readonly DependencyProperty ItemProperty =
        DependencyProperty.Register(nameof(Item), typeof(SteamWishlistItemViewModel), typeof(SubscriptionChips), new PropertyMetadata(null));

    public SteamWishlistItemViewModel? Item
    {
        get => (SteamWishlistItemViewModel?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    public SubscriptionChips() => InitializeComponent();
}
