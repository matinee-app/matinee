using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Formatting;
using Matinee.Core;
using Matinee.Core.UserData;

namespace Matinee.App.Features.Cards;

public enum CardShape { Poster, Landscape }

/// <summary>Where a card's clicks go (the shell).</summary>
public interface ICardActions
{
    void Open(MediaItem item);
    Task PlayAsync(MediaItem item);

    /// <summary><paramref name="item"/> carries the state the card shows now, so a failed call can put it back.</summary>
    Task SetPlayedAsync(MediaItem item, bool played);

    /// <inheritdoc cref="SetPlayedAsync"/>
    Task SetFavoriteAsync(MediaItem item, bool favorite);

    /// <summary>"Add to playlist" for the cards; null where cards don't offer it.</summary>
    Features.Playlists.PlaylistActions? Playlists => null;
}

/// <summary>One card: a 2:3 poster or a 16:9 landscape tile with an optional progress bar. Watched and favorite follow
/// <see cref="Apply"/>, so a change made anywhere shows on every card for that item.</summary>
public sealed partial class MediaCardViewModel : ObservableObject
{
    private readonly ICardActions _actions;

    private readonly Func<Task>? _markWatchedUpToHere;

    /// <param name="markWatchedUpToHere">An episode on its season page: marks it and every episode before it.</param>
    public MediaCardViewModel(MediaItem item, CardShape shape, ICardActions actions, string? subtitle = null, string? title = null,
        bool isCurrent = false, Func<Task>? markWatchedUpToHere = null)
    {
        _markWatchedUpToHere = markWatchedUpToHere;
        Item = item;
        IsCurrent = isCurrent;
        Shape = shape;
        _actions = actions;
        Image = shape == CardShape.Poster ? item.Poster : item.Landscape ?? item.Backdrop;
        // An episode card is titled with its show, whatever the shape; the episode goes underneath.
        var episode = item.Kind == MediaItemKind.Episode;
        Title = title ?? (episode ? item.SeriesName ?? item.Name : item.Name);
        Subtitle = subtitle ?? (shape == CardShape.Landscape ? Labels.NextUp(item) : episode ? PosterEpisodeLine(item) : null);
        Progress = Labels.Progress(item);
        Played = item.Played;
        IsFavorite = item.IsFavorite;
    }

    /// <summary>"S2 E5 · Title" under the show's name; without a show name the title is already the episode's, so only
    /// the code is left (or nothing).</summary>
    private static string? PosterEpisodeLine(MediaItem item) =>
        string.IsNullOrEmpty(item.SeriesName) ? Labels.EpisodeCode(item) : Labels.CodeAndName(item);

    public MediaItem Item { get; }

    /// <summary>The item the page is about, marked "Now viewing" in a sibling row.</summary>
    public bool IsCurrent { get; }
    public CardShape Shape { get; }
    public ImageRef? Image { get; }
    public string Title { get; }
    public string? Subtitle { get; }
    public double? Progress { get; }
    public bool HasProgress => Progress is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatchedLabel))]
    public partial bool Played { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteLabel))]
    public partial bool IsFavorite { get; private set; }

    /// <summary>Marking a collection or a playlist watched would mark every member, whole shows included: too much for
    /// one click.</summary>
    public bool CanMarkWatched => Item.Kind is not (MediaItemKind.Collection or MediaItemKind.Playlist);

    public string WatchedLabel => Played ? "Mark as unwatched" : "Mark as watched";
    public string FavoriteLabel => IsFavorite ? "Remove from favorites" : "Add to favorites";

    /// <summary>The kind icon shown while there's no image (or none exists).</summary>
    public string PlaceholderIcon => Item.Kind switch
    {
        MediaItemKind.Movie => "IconMovies",
        MediaItemKind.Series or MediaItemKind.Season or MediaItemKind.Episode => "IconShows",
        MediaItemKind.Playlist => "IconPlaylists",
        _ => "IconFolder",
    };

    public void Apply(UserDataChange change)
    {
        if (change.ItemId != Item.Id) return;
        if (change.Played is { } played) Played = played;
        if (change.IsFavorite is { } favorite) IsFavorite = favorite;
    }

    private MediaItem Shown => Item with { Played = Played, IsFavorite = IsFavorite };

    [RelayCommand]
    private void Open() => _actions.Open(Item);

    [RelayCommand]
    private Task PlayAsync() => _actions.PlayAsync(Item);

    [RelayCommand]
    private Task ToggleWatchedAsync() => _actions.SetPlayedAsync(Shown, !Played);

    [RelayCommand]
    private Task ToggleFavoriteAsync() => _actions.SetFavoriteAsync(Shown, !IsFavorite);

    // ---- Add to playlist ----

    /// <summary>Movies, shows, seasons, episodes and videos can go in a playlist; collections and playlists can't.</summary>
    public bool CanAddToPlaylist => _actions.Playlists is not null &&
        Item.Kind is MediaItemKind.Movie or MediaItemKind.Series or MediaItemKind.Season or MediaItemKind.Episode or MediaItemKind.Other;

    /// <summary>The submenu: the playlists by name, then "New playlist…". Filled when the card's menu opens.</summary>
    public System.Collections.ObjectModel.ObservableCollection<Features.Playlists.PlaylistMenuEntry> PlaylistMenu { get; } = [];

    /// <summary>Fills <see cref="PlaylistMenu"/>; when the list can't be had, only "New playlist…" is offered.</summary>
    public async Task LoadPlaylistMenuAsync()
    {
        if (_actions.Playlists is not { } playlists) return;
        IReadOnlyList<MediaItem> list;
        try
        {
            list = await playlists.GetPlaylistsAsync();
        }
        catch (Exception)
        {
            list = []; // a menu can't show an error; an expired session is caught by the next page load
        }
        PlaylistMenu.Clear();
        foreach (var playlist in list)
            PlaylistMenu.Add(new(playlist.Name, new AsyncRelayCommand(() => playlists.AddAsync(playlist, Item))));
        PlaylistMenu.Add(new("New playlist…", new AsyncRelayCommand(() => playlists.CreateWithAsync(Item))));
    }

    public bool CanMarkWatchedUpToHere => _markWatchedUpToHere is not null;

    [RelayCommand]
    private Task MarkWatchedUpToHereAsync() => _markWatchedUpToHere?.Invoke() ?? Task.CompletedTask;
}
