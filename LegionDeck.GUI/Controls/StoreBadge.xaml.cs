using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LegionDeck.GUI.Controls;

public sealed partial class StoreBadge : UserControl
{
    public static readonly DependencyProperty StoreProperty =
        DependencyProperty.Register(nameof(Store), typeof(string), typeof(StoreBadge), new PropertyMetadata(""));

    /// <summary>Store name as shown ("Steam", "Xbox", "Epic"...). Empty hides the badge.</summary>
    public string Store
    {
        get => (string)GetValue(StoreProperty);
        set => SetValue(StoreProperty, value);
    }

    public StoreBadge()
    {
        InitializeComponent();
        RegisterPropertyChangedCallback(StoreProperty, (_, _) => UpdateVisibility());
        UpdateVisibility();
    }

    private void UpdateVisibility() => Visibility = string.IsNullOrEmpty(Store) ? Visibility.Collapsed : Visibility.Visible;
}
