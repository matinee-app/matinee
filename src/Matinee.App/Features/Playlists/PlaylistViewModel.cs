using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Shell;
using Matinee.App.Formatting;
using Matinee.Core;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Playlists;

/// <summary>One entry of a playlist page: its place in the list, its card, and its runtime (or the time left).</summary>
public sealed record PlaylistRowViewModel(int Number, MediaCardViewModel Card, string Duration);

/// <summary>A playlist's movies, episodes and videos in the playlist's own order, with Play all and Shuffle. Read-only:
/// nothing here changes the playlist.</summary>
public sealed partial class PlaylistViewModel(MediaItem playlist, ShellContext context, ShellViewModel shell) : ServerPageViewModel(context)
{
    private IReadOnlyList<MediaItem> _items = [];
    private int _generation;

    public MediaItem Playlist { get; } = playlist;

    public string Title => Playlist.Name;

    public ObservableCollection<PlaylistRowViewModel> Rows { get; } = [];

    protected override IEnumerable<MediaCardViewModel> Cards => Rows.Select(r => r.Card);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPlayAll))]
    public partial bool HasItems { get; private set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>Play all and Shuffle show once there is something to play.</summary>
    public bool CanPlayAll => HasItems;

    public const string EmptyMessage = "This playlist is empty.";

    protected override async Task LoadAsync(CancellationToken ct)
    {
        var generation = ++_generation;
        var items = await Server.GetPlaylistItemsAsync(Playlist.Id, ct);
        if (generation != _generation) return; // a newer load has taken over
        _items = items;
        Rows.Clear();
        var number = 0;
        foreach (var item in items)
        {
            var episode = item.Kind == MediaItemKind.Episode;
            var card = new MediaCardViewModel(item, CardShape.Landscape, shell,
                subtitle: episode ? Labels.CodeAndName(item) : "",
                title: episode ? item.SeriesName ?? item.Name : item.Name);
            Rows.Add(new PlaylistRowViewModel(++number, card, Labels.TimeLeft(item)));
        }
        HasItems = Rows.Count > 0;
        IsEmpty = Rows.Count == 0;
    }

    /// <summary>The list as shown, from the first item (resumed if it was left part-way, as every Play all is).</summary>
    [RelayCommand]
    private Task PlayAllAsync() => shell.PlayQueueAsync(_ => Task.FromResult(PlayQueue.Of(_items, shuffle: false)));

    [RelayCommand]
    private Task ShuffleAsync() => shell.PlayQueueAsync(_ => Task.FromResult(PlayQueue.Of(_items, shuffle: true)));
}
