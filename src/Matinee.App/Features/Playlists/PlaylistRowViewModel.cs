using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Cards;
using Matinee.App.Formatting;
using Matinee.Core;

namespace Matinee.App.Features.Playlists;

/// <summary>One entry of a playlist page: its place in the list, its card, and its runtime (or the time left).</summary>
/// <param name="key">Unique on the page, even when an old playlist has a title twice under one entry id.</param>
public sealed partial class PlaylistRowViewModel(PlaylistEntry entry, string key, MediaCardViewModel card, PlaylistViewModel page)
    : ObservableObject
{
    public PlaylistEntry Entry { get; } = entry;
    public string Key { get; } = key;
    public MediaCardViewModel Card { get; } = card;
    public string Duration { get; } = Labels.TimeLeft(entry.Item);

    /// <summary>For the row's menu, which offers "Remove from playlist" when the page can be edited.</summary>
    public PlaylistViewModel Page { get; } = page;

    [ObservableProperty]
    public partial int Number { get; set; }

    [RelayCommand]
    private void Remove() => Page.Remove(this);
}
