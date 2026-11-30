using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace LegionDeck.GUI.Controls;

/// <summary>
/// Shared controller behaviour for a game grid (Library, Wishlist, Subscriptions):
/// remembers the tile that was opened, sends focus entering the grid to that tile,
/// keeps the whole focus border on screen, and puts focus back after Back.
/// </summary>
public sealed class GridFocusMemory
{
    private readonly GridView _grid;

    /// <summary>Index of the last opened tile, or -1.</summary>
    public int LastIndex { get; set; } = -1;

    public GridFocusMemory(GridView grid)
    {
        _grid = grid;
        _grid.ItemClick += (_, e) => LastIndex = _grid.Items.IndexOf(e.ClickedItem);
        _grid.GettingFocus += OnGettingFocus;
        _grid.GotFocus += OnGotFocus;
    }

    private void OnGettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (args.NewFocusedElement != _grid || _grid.Items.Count == 0) return;
        var index = LastIndex >= 0 && LastIndex < _grid.Items.Count ? LastIndex : 0;
        if (_grid.ContainerFromIndex(index) is Control container && args.TrySetNewFocusedElement(container))
            args.Handled = true;
    }

    // The focus border sits outside the tile; scroll far enough that the whole border shows
    // (device 30 Nov: it was cut off on the bottom row).
    private static void OnGotFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is GridViewItem gvi)
            gvi.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true, TargetRect = new Windows.Foundation.Rect(-12, -24, gvi.ActualWidth + 24, gvi.ActualHeight + 56) });
    }

    /// <summary>Focus the remembered tile (or the first). Returns false when the grid is empty.</summary>
    public bool Focus()
    {
        if (_grid.Items.Count == 0) return false;
        var index = LastIndex >= 0 && LastIndex < _grid.Items.Count ? LastIndex : 0;
        _grid.ScrollIntoView(_grid.Items[index]);
        if (_grid.ContainerFromIndex(index) is Control container) return container.Focus(FocusState.Keyboard);
        return _grid.Focus(FocusState.Keyboard);
    }

    /// <summary>After Back: wait for layout, then focus the remembered tile.</summary>
    public async Task RestoreAsync()
    {
        await Task.Delay(100);
        Focus();
    }
}
