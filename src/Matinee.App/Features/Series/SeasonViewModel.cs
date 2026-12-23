using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Library;
using Matinee.App.Features.Shell;
using Matinee.App.Formatting;
using Matinee.Core;
using Matinee.Core.Episodes;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Series;

/// <summary>One line of a season's episode grid.</summary>
public sealed record EpisodeRow(IReadOnlyList<MediaCardViewModel> Cards);

/// <summary>One season's episodes in order, with "Continue" on the first one not yet watched.</summary>
public sealed partial class SeasonViewModel(
    MediaItem season,
    ShellContext context,
    ShellViewModel shell,
    Func<CancellationToken, Task<IReadOnlyList<MediaItem>>> seriesEpisodes,
    MediaItem? series = null,
    Func<CancellationToken, Task<IReadOnlyList<MediaItem>>>? seriesSeasons = null) : ServerPageViewModel(context), ICardActions
{
    public MediaItem Season { get; } = season;

    /// <summary>The watched (every episode) and favorite buttons.</summary>
    public ItemUserState UserState { get; } = new(context, season);

    /// <summary>Marking the season watched marks every episode in it (the server does the same), so its cards and the
    /// Continue button follow.</summary>
    protected override void OnUserDataChanged(Core.UserData.UserDataChange change)
    {
        UserState.Apply(change);
        if (_loadedEpisodes is not null) _loadedEpisodes = change.ApplyTo(_loadedEpisodes);
        if (_loadedSeasons is not null) _loadedSeasons = change.ApplyTo(_loadedSeasons);
        if (change.Played is not { } played) return;
        if (change.ItemId == Season.Id)
            foreach (var card in Episodes) card.Apply(new Core.UserData.UserDataChange(card.Item.Id, played, null));
        else if (Episodes.All(c => c.Item.Id != change.ItemId)) return;
        NextToWatch = Episodes.FirstOrDefault(c => !c.Played)?.Item;
    }

    /// <summary>"Mark watched up to here": this episode and every one before it in aired order, earlier seasons
    /// included (specials not placed in a season are left out, as autoplay does). In the Specials season it's the
    /// specials before it. Episodes already watched aren't sent again.</summary>
    private Task MarkWatchedUpToAsync(MediaItem episode)
    {
        var all = _loadedEpisodes ?? [];
        var order = Season.SeasonNumber == AiredOrder.SpecialsSeason
            ? AiredOrder.Season(all, AiredOrder.SpecialsSeason)
            : PlayQueue.Series(all, shuffle: false).Items.ToList();
        var index = order.FindIndex(e => e.Id == episode.Id);
        if (index < 0) return Task.CompletedTask;
        var unwatched = order.Take(index + 1)
            .Where(e => !e.Played).ToList();
        return unwatched.Count == 0 ? Task.CompletedTask : UserDataCommands.SetPlayedAsync(Context, unwatched, true);
    }

    public string SeriesName => series?.Name ?? Season.SeriesName ?? "";

    /// <summary>The show's name above the season title links back to the show.</summary>
    public bool HasSeriesLink => Season.SeriesId is not null;

    [RelayCommand]
    private void OpenSeries()
    {
        if (Season.SeriesId is { } id) shell.OpenSeries(id, SeriesName);
    }

    public ImageRef? Backdrop => series?.Backdrop ?? Season.Backdrop;

    private const double CardWidth = 320, Gap = 16;

    public ObservableCollection<MediaCardViewModel> Episodes { get; } = [];

    /// <summary><see cref="Episodes"/> split into lines, so the page builds only those near the screen: every card
    /// built holds its decoded image.</summary>
    public ObservableCollection<EpisodeRow> EpisodeRows { get; } = [];

    private int _columns = 3; // until the view reports its width, which it does before the episodes arrive

    /// <summary>Re-flows the lines when the number of columns changes.</summary>
    public void OnViewportWidthChanged(double width)
    {
        var columns = GridRows.Columns(width, CardWidth, Gap);
        if (columns == _columns) return;
        _columns = columns;
        FillEpisodeRows();
    }

    private void FillEpisodeRows()
    {
        EpisodeRows.Clear();
        foreach (var row in GridRows.Build(Episodes.Count, _columns))
            EpisodeRows.Add(new EpisodeRow(Episodes.Skip(row.Start).Take(row.Count).ToList()));
    }

    /// <summary>Every season of the show, as a row on the page; the current one is marked and scrolled to.</summary>
    public ObservableCollection<MediaCardViewModel> SiblingSeasons { get; } = [];

    [ObservableProperty]
    public partial int? CurrentSeasonIndex { get; private set; }

    [ObservableProperty]
    public partial bool HasSiblingSeasons { get; private set; }

    protected override IEnumerable<MediaCardViewModel> Cards => Episodes.Concat(SiblingSeasons);

    // What the last load brought, kept up with every watched and favorite change since (also in the other seasons).
    private IReadOnlyList<MediaItem>? _loadedEpisodes;
    private IReadOnlyList<MediaItem>? _loadedSeasons;
    private long _loadedAt; // UserData.Invalidations when they were asked for
    private int _generation;

    /// <summary>The season list's source: the one this page was given, else the show's seasons from the server.</summary>
    private Func<CancellationToken, Task<IReadOnlyList<MediaItem>>>? SeasonsSource =>
        seriesSeasons ?? (Season.SeriesId is { } id ? ct => Server.GetSeasonsAsync(id, ct) : null);

    /// <summary>What this page already loaded, handed to a season page opened from its row so the hop fetches nothing.
    /// Used once: a later reload of that page (after playback) goes back to the real source. Nothing loaded yet (or the
    /// load failed), or something played since, falls back to the source.</summary>
    private Func<CancellationToken, Task<IReadOnlyList<MediaItem>>> OnceFrom(
        Func<IReadOnlyList<MediaItem>?> loaded, Func<CancellationToken, Task<IReadOnlyList<MediaItem>>> source)
    {
        var used = false;
        return ct =>
        {
            if (!used && _loadedAt == Context.UserData.Invalidations && loaded() is { } list)
            {
                used = true;
                return Task.FromResult(list);
            }
            used = true;
            return source(ct);
        };
    }

    void ICardActions.Open(MediaItem item)
    {
        if (item.Id == Season.Id) return; // already here
        if (item.Kind != MediaItemKind.Season)
        {
            shell.Open(item);
            return;
        }
        var seasons = SeasonsSource;
        shell.Pages.Push(new SeasonViewModel(item, Context, shell, OnceFrom(() => _loadedEpisodes, seriesEpisodes), series,
            seasons is null ? null : OnceFrom(() => _loadedSeasons, seasons)));
    }

    Task ICardActions.PlayAsync(MediaItem item) => shell.PlayAsync(item);
    Playlists.PlaylistActions? ICardActions.Playlists => ((ICardActions)shell).Playlists;
    Task ICardActions.SetPlayedAsync(MediaItem item, bool played) => shell.SetPlayedAsync(item, played);
    Task ICardActions.SetFavoriteAsync(MediaItem item, bool favorite) => shell.SetFavoriteAsync(item, favorite);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNextToWatch))]
    [NotifyCanExecuteChangedFor(nameof(ContinueCommand))]
    public partial MediaItem? NextToWatch { get; private set; }

    public bool HasNextToWatch => NextToWatch is not null;

    [ObservableProperty]
    public partial bool HasNoEpisodes { get; private set; }

    /// <summary>Back from a page over this one: marks made there are already shown, but after playback or a refresh the
    /// episodes have to come from the server again.</summary>
    protected internal override void OnRevealed()
    {
        if (_loadedEpisodes is not null && _loadedAt != Context.UserData.Invalidations) RetryCommand.Execute(null);
    }

    protected override async Task LoadAsync(CancellationToken ct)
    {
        var loadedAt = Context.UserData.Invalidations;
        var generation = ++_generation;
        var allEpisodes = await seriesEpisodes(ct);
        if (generation != _generation) return; // a newer load has taken over
        _loadedEpisodes = allEpisodes;
        _loadedSeasons = null; // from the load before
        _loadedAt = loadedAt;
        var episodes = AiredOrder.Season(allEpisodes, Season.SeasonNumber);

        Episodes.Clear();
        foreach (var episode in episodes)
        {
            Episodes.Add(new MediaCardViewModel(episode, CardShape.Landscape, shell, Labels.TimeLeft(episode),
                AiredOrder.IsPlacedIn(episode, Season.SeasonNumber) ? Labels.SpecialAndName(episode) : Labels.NumberAndName(episode),
                markWatchedUpToHere: () => MarkWatchedUpToAsync(episode)));
        }
        FillEpisodeRows();
        NextToWatch = episodes.FirstOrDefault(e => !e.Played);
        HasNoEpisodes = episodes.Count == 0;

        await FillSiblingSeasonsAsync(allEpisodes, generation, ct);
    }

    /// <summary>The seasons row is extra: any failure other than cancelling the page's load just hides it. A reload
    /// leaves the row showing what it had and replaces it in one step when the new list arrives; a fill that finishes
    /// after a newer load started is ignored.</summary>
    private async Task FillSiblingSeasonsAsync(IReadOnlyList<MediaItem> allEpisodes, int generation, CancellationToken ct)
    {
        try
        {
            if (SeasonsSource is not { } source)
            {
                HideSiblingSeasons();
                return;
            }
            var seasons = await source(ct);
            if (generation != _generation) return;
            _loadedSeasons = seasons;

            SiblingSeasons.Clear();
            foreach (var other in seasons)
            {
                var count = AiredOrder.Season(allEpisodes, other.SeasonNumber).Count;
                SiblingSeasons.Add(new MediaCardViewModel(other, CardShape.Poster, this, Labels.EpisodeCount(count),
                    isCurrent: other.Id == Season.Id));
            }
            HasSiblingSeasons = SiblingSeasons.Count >= 2;
            var current = seasons.ToList().FindIndex(x => x.Id == Season.Id);
            CurrentSeasonIndex = current >= 0 ? current : null;
            if (current >= 0) UserState.Reset(seasons[current]);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is not Jellyfin.AuthExpiredException) // an expired login must still reach the session guard
        {
            Context.LogError?.Invoke("page", e);
            if (generation == _generation) HideSiblingSeasons();
        }
    }

    private void HideSiblingSeasons()
    {
        SiblingSeasons.Clear();
        CurrentSeasonIndex = null;
        HasSiblingSeasons = false;
    }

    /// <summary>This season's episodes as the page lists them, from the first.</summary>
    [RelayCommand]
    private Task PlayAllAsync() => shell.PlayQueueAsync(async ct => PlayQueue.Season(await seriesEpisodes(ct), Season.SeasonNumber, shuffle: false));

    [RelayCommand]
    private Task ShuffleAsync() => shell.PlayQueueAsync(async ct => PlayQueue.Season(await seriesEpisodes(ct), Season.SeasonNumber, shuffle: true));

    [RelayCommand(CanExecute = nameof(HasNextToWatch))]
    private Task ContinueAsync() => NextToWatch is { } next ? shell.PlayAsync(next) : Task.CompletedTask;
}
