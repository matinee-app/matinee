using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Details;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Features.Series;

/// <summary>A series: backdrop header, overview, and its seasons; under them the cast (each opens their titles), and
/// a row of similar titles fetched after the page is up. A Trailer button when the show has one. Episodes are fetched
/// once here and shared by every season page opened from it.</summary>
public sealed partial class SeriesViewModel(MediaItem series, ShellContext context, ShellViewModel shell)
    : ServerPageViewModel(context), ICardActions
{
    private Task<IReadOnlyList<MediaItem>>? _episodes;
    private IReadOnlyList<MediaItem> _seasons = [];
    private long _episodesAt, _seasonsAt; // UserData.Invalidations when each was asked for

    public MediaItem Series { get; } = series;

    /// <summary>The watched (every episode) and favorite buttons.</summary>
    public ItemUserState UserState { get; } = new(context, series);

    /// <summary>Marking the show watched marks every episode (the server does the same), so its season cards follow. The
    /// shared lists follow every change too, also those made on a season page over this one.</summary>
    protected override void OnUserDataChanged(Core.UserData.UserDataChange change)
    {
        UserState.Apply(change);
        _seasons = change.ApplyTo(_seasons);
        // A fetch still running may or may not bring the change: the next page asks again.
        _episodes = _episodes is { IsCompletedSuccessfully: true } loaded ? Task.FromResult(change.ApplyTo(loaded.Result)) : null;
        if (change.ItemId != Series.Id || change.Played is not { } played) return;
        foreach (var card in Seasons) card.Apply(new Core.UserData.UserDataChange(card.Item.Id, played, null));
    }

    public ObservableCollection<MediaCardViewModel> Seasons { get; } = [];

    [ObservableProperty]
    public partial MediaItemDetails? Details { get; private set; }

    [ObservableProperty]
    public partial string Meta { get; private set; } = "";

    [ObservableProperty]
    public partial string SeasonCount { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasNoSeasons { get; private set; }

    public ImageRef? Backdrop => Details?.Item.Backdrop ?? Series.Backdrop;

    /// <summary>The collections holding this show ("Part of: …"), filled after the page loads.</summary>
    public ObservableCollection<MediaItem> PartOf { get; } = [];

    public bool HasPartOf => PartOf.Count > 0;

    /// <summary>The fill of <see cref="PartOf"/> started by the last load, if any (tests await it).</summary>
    internal Task? PendingPartOf { get; private set; }

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenCollection(MediaItem collection) => shell.Open(collection);

    /// <summary>The show's genres ("Genres: Crime  Drama"), each a link to every movie and show with it.</summary>
    public bool HasGenres => Details is { Genres.Count: > 0 };

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void OpenGenre(string genre) => shell.OpenGenre(genre);

    /// <summary>The cast, then the crew credited on the show; each card opens the person's titles.</summary>
    public ObservableCollection<PersonCardViewModel> People { get; } = [];

    [ObservableProperty]
    public partial bool HasPeople { get; private set; }

    /// <summary>A local trailer to play, or a web one to open.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayTrailerCommand))]
    public partial bool HasTrailer { get; private set; }

    [CommunityToolkit.Mvvm.Input.RelayCommand(CanExecute = nameof(HasTrailer))]
    private Task PlayTrailerAsync() => Context.Guard.RunAsync(() =>
        Details is { } details ? DetailExtras.PlayTrailerAsync(Context, details, Lifetime) : Task.CompletedTask);

    /// <summary>Shows like this one, as posters. Filled after the page is up; a failure hides the row.</summary>
    public ObservableCollection<MediaCardViewModel> Similar { get; } = [];

    [ObservableProperty]
    public partial bool HasSimilar { get; private set; }

    /// <summary>The fill of <see cref="Similar"/> started by the last load, if any (tests await it).</summary>
    internal Task? PendingSimilar { get; private set; }

    private int _generation;

    /// <summary>A reload keeps the row on screen until the new list arrives; a fill that finishes after a newer load
    /// started is ignored.</summary>
    private async Task FillSimilarAsync(int generation, CancellationToken ct)
    {
        var items = await DetailExtras.FetchSimilarAsync(Server, Series.Id, ct, Context.LogError);
        if (generation == _generation) HasSimilar = DetailExtras.ShowSimilar(Similar, items, this);
    }

    private long _loadedAt = -1;

    /// <summary>Back from a season page where episodes were marked (one by one, or "up to here") or played: the seasons'
    /// watched ticks are stale, so after any such change since the last load, coming back reloads them.</summary>
    protected internal override void OnRevealed()
    {
        if (_loadedAt < 0 || Context.UserData.Version == _loadedAt) return;
        RetryCommand.Execute(null);
    }

    protected override async Task LoadAsync(CancellationToken ct)
    {
        _loadedAt = Context.UserData.Version; // a change while loading still counts as unseen
        var seasonsAt = Context.UserData.Invalidations;
        var generation = ++_generation;
        PendingSimilar = null;
        var detailsFetch = Server.GetItemDetailsAsync(Series.Id, ct);
        var seasonsFetch = Server.GetSeasonsAsync(Series.Id, ct);
        await Task.WhenAll(detailsFetch, seasonsFetch); // both observed, whichever fails
        var seasons = await seasonsFetch;
        Details = await detailsFetch;
        UserState.Reset(Details.Item);
        PendingPartOf = CollectionLinks.FillAsync(Context, Series.Id, PartOf, () => OnPropertyChanged(nameof(HasPartOf)), ct);
        OnPropertyChanged(nameof(Backdrop));
        Meta = Details.Year?.ToString(CultureInfo.CurrentCulture) ?? "";
        OnPropertyChanged(nameof(HasGenres));
        HasPeople = DetailExtras.FillPeople(People, Details, shell.OpenPerson);
        HasTrailer = DetailExtras.HasTrailer(Details);
        PendingSimilar = Context.Guard.RunAsync(() => FillSimilarAsync(generation, ct));

        _seasons = seasons;
        _seasonsAt = seasonsAt;
        Seasons.Clear();
        foreach (var season in seasons) Seasons.Add(new MediaCardViewModel(season, CardShape.Poster, this));
        SeasonCount = seasons.Count == 1 ? "1 season" : $"{seasons.Count} seasons";
        HasNoSeasons = seasons.Count == 0;
    }

    /// <summary>The series' episodes, fetched once (a failed fetch is retried on the next call), and again after
    /// playback or a refresh.</summary>
    internal Task<IReadOnlyList<MediaItem>> GetEpisodesAsync(CancellationToken ct)
    {
        var cached = _episodes;
        var now = Context.UserData.Invalidations;
        if (cached is null || cached.IsFaulted || cached.IsCanceled || _episodesAt != now)
        {
            _episodesAt = now;
            _episodes = cached = Server.GetEpisodesAsync(Series.Id, Lifetime);
        }
        return cached.WaitAsync(ct);
    }

    /// <summary>The seasons this page loaded; from the server when playback or a refresh made them stale.</summary>
    private async Task<IReadOnlyList<MediaItem>> GetSeasonsAsync(CancellationToken ct)
    {
        var now = Context.UserData.Invalidations;
        if (_seasonsAt == now) return _seasons;
        var seasons = await Server.GetSeasonsAsync(Series.Id, ct);
        _seasonsAt = now;
        return _seasons = seasons;
    }

    /// <summary>Every episode in aired order, from the first.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task PlayAllAsync() => shell.PlayQueueAsync(async ct => Core.Playback.PlayQueue.Series(await GetEpisodesAsync(ct), shuffle: false));

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task ShuffleAsync() => shell.PlayQueueAsync(async ct => Core.Playback.PlayQueue.Series(await GetEpisodesAsync(ct), shuffle: true));

    void ICardActions.Open(MediaItem item)
    {
        if (item.Kind == MediaItemKind.Season) shell.Pages.Push(new SeasonViewModel(item, Context, shell, GetEpisodesAsync, Series, GetSeasonsAsync));
        else shell.Open(item);
    }

    Task ICardActions.PlayAsync(MediaItem item) => shell.PlayAsync(item);
    Task ICardActions.SetPlayedAsync(MediaItem item, bool played) => shell.SetPlayedAsync(item, played);
    Task ICardActions.SetFavoriteAsync(MediaItem item, bool favorite) => shell.SetFavoriteAsync(item, favorite);

    protected override IEnumerable<MediaCardViewModel> Cards => Seasons.Concat(Similar);
}
