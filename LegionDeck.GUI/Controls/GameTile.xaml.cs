using System;
using LegionDeck.GUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LegionDeck.GUI.Controls;

public sealed partial class GameTile : UserControl
{
    public static readonly DependencyProperty ItemProperty =
        DependencyProperty.Register(nameof(Item), typeof(LibraryGameViewModel), typeof(GameTile), new PropertyMetadata(null));

    public static readonly DependencyProperty ShowStatusProperty =
        DependencyProperty.Register(nameof(ShowStatus), typeof(bool), typeof(GameTile),
            new PropertyMetadata(false, (d, e) => ((GameTile)d).StatusLine.Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed));

    public LibraryGameViewModel? Item
    {
        get => (LibraryGameViewModel?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    /// <summary>Show the "READY TO PLAY" / "IN CLOUD" line under the name (Library).</summary>
    public bool ShowStatus
    {
        get => (bool)GetValue(ShowStatusProperty);
        set => SetValue(ShowStatusProperty, value);
    }

    /// <summary>The cover failed to load; the page can look up a replacement.</summary>
    public event EventHandler<ExceptionRoutedEventArgs>? CoverFailed;

    public GameTile() => InitializeComponent();

    private void Cover_ImageFailed(object sender, ExceptionRoutedEventArgs e) => CoverFailed?.Invoke(this, e);
}
