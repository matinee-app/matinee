using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Matinee.App.Diagnostics;
using Matinee.App.Features.Cards;
using Matinee.App.Focusing;

namespace Matinee.App.Features.Playlists;

/// <summary>Makes a card menu's "Add to playlist" item fill its submenu from its card when it opens: the playlists by
/// name, then "New playlist…". Until the first open it holds one disabled line, so the submenu arrow shows.</summary>
public static class PlaylistSubmenu
{
    public static readonly AttachedProperty<bool> IsPlaylistMenuProperty =
        AvaloniaProperty.RegisterAttached<MenuItem, bool>("IsPlaylistMenu", typeof(PlaylistSubmenu));

    public static bool GetIsPlaylistMenu(MenuItem item) => item.GetValue(IsPlaylistMenuProperty);

    public static void SetIsPlaylistMenu(MenuItem item, bool value) => item.SetValue(IsPlaylistMenuProperty, value);

    static PlaylistSubmenu() => IsPlaylistMenuProperty.Changed.AddClassHandler<MenuItem>((item, e) =>
    {
        if (e.NewValue is not true) return;
        item.ItemsSource = new[] { new MenuItem { Header = "Loading…", IsEnabled = false } };
        item.SubmenuOpened += OnSubmenuOpened;
    });

    private static void OnSubmenuOpened(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || !ReferenceEquals(e.Source, item) || item.DataContext is not MediaCardViewModel card) return;
        FillAsync(item, card).Forget();
    }

    internal static async Task FillAsync(MenuItem item, MediaCardViewModel card)
    {
        await card.LoadPlaylistMenuAsync();
        item.ItemsSource = card.PlaylistMenu.Select(entry => new MenuItem { Header = entry.Label, Command = entry.Command }).ToList();
        // Opened with a key, the submenu had only the disabled line, and the focus stayed on the item itself.
        if (!item.IsSubMenuOpen || !item.IsFocused || !MenuFocus.OpenedWithKeys(item)) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (item.IsSubMenuOpen && item.IsFocused) item.ContainerFromIndex(0)?.Focus();
        }, DispatcherPriority.Loaded); // once they are laid out
    }
}
