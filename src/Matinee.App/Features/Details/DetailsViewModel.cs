using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Shell;
using Matinee.App.Formatting;
using Matinee.Core;
using Matinee.Core.Episodes;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Details;

/// <summary>
/// A movie or episode: meta line, overview, audio and subtitle pickers (preselected from the series' memory or the
/// global defaults), and Resume / Start over. Changing a picker for an episode updates its series' memory; for a
/// movie the pick applies to this play only. An item with several versions (media sources) gets a version picker; the
/// chosen one is what plays. Under that: the tagline, ratings and "ends at", the cast and crew (each opens their
/// titles), a Trailer button, and for movies a row of similar titles fetched after the page is up.
/// </summary>
public sealed partial class DetailsViewModel : ServerPageViewModel
{
    private PlaybackSource? _source;
    private readonly Core.Threading.UiContext _ui = Core.Threading.UiContext.Capture();
    private ITimer? _clock;

    /// <summary>How often "Ends at" is worked out again while the page is open.</summary>
    internal static readonly TimeSpan ClockInterval = TimeSpan.FromSeconds(30);

    /// <summary>How many similar titles the row asks for.</summary>
    internal const int SimilarLimit = 12;

    private readonly ICardActions? _actions;
    private readonly ShellViewModel? _shell;

    public DetailsViewModel(MediaItem item, ShellContext context, ICardActions? actions = null, ShellViewModel? shell = null)
        : base(context)
    {
        Item = item;
        _actions = actions;
        _shell = shell;
        Tracks.Picked += _ => Remember();
        UserState = new ItemUserState(context, item);
    }

    public MediaItem Item { get; private set; }

    /// <summary>The watched and favorite buttons.</summary>
    public ItemUserState UserState { get; }

    protected override void OnUserDataChanged(Core.UserData.UserDataChange change) => UserState.Apply(change);

    /// <summary>The audio and subtitle pickers, preselected from the series' memory or the global defaults.</summary>
    public TrackPicker Tracks { get; } = new();

    [ObservableProperty]
    public partial MediaItemDetails? Details { get; private set; }

    /// <summary>The item's versions, in the server's order; the picker shows only with two or more.</summary>
    public ObservableCollection<VersionOption> Versions { get; } = [];

    [ObservableProperty]
    public partial bool HasVersions { get; private set; }

    /// <summary>The version that plays. Changing it reloads the track pickers (keeping the pick by language).</summary>
    [ObservableProperty]
    public partial VersionOption? SelectedVersion { get; set; }

    private bool _loadingVersions;

    partial void OnSelectedVersionChanged(VersionOption? value)
    {
        // A ComboBox being torn down sets null; that's not a choice.
        if (_loadingVersions || value is null || ReferenceEquals(value.Source, _source)) return;
        var keep = Core.Tracks.TrackPreferences.FromPick(Tracks.SelectedAudio?.Audio, Tracks.SelectedSubtitle?.Subtitle, null);
        UseSource(value.Source, keep);
    }

    /// <summary>Makes <paramref name="source"/> the one that plays: the pickers and the bitrate in the meta line follow.</summary>
    private void UseSource(PlaybackSource source, TrackPreference? keep)
    {
        _source = source;
        Meta = MetaLine(Details, source);
        Tracks.Load(source, Context.Planner.Plan(Item, source, ResumeChoice.Resume, keep).Tracks);
    }

    private static string MetaLine(MediaItemDetails? details, PlaybackSource? source) => details is null ? "" : string.Join(" · ", new[]
    {
        details.Year?.ToString(CultureInfo.CurrentCulture),
        Labels.Runtime(details.Item.Runtime),
        details.OfficialRating,
        Labels.Bitrate(source?.Bitrate),
    }.Where(p => !string.IsNullOrEmpty(p)));

    [ObservableProperty]
    public partial string Meta { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResume))]
    public partial string? ResumeLabel { get; private set; }

    public bool HasResume => ResumeLabel is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand), nameof(ResumeCommand), nameof(StartOverCommand))]
    public partial bool CanPlay { get; private set; }

    [ObservableProperty]
    public partial string? UnplayableMessage { get; private set; }

    public string Title => Item.Name;

    public string? Subtitle => Item.Kind == MediaItemKind.Episode ? Labels.SeriesAndCode(Item) : null;

    private bool IsEpisode => Item.Kind == MediaItemKind.Episode;

    /// <summary>Episodes: the show's name, a link to its page ("Dragon Ball › Season 2 · S2 E5").</summary>
    public string? SeriesName => IsEpisode ? Item.SeriesName : null;

    /// <summary>Episodes: the season, a link to its page.</summary>
    public string? SeasonLabel => IsEpisode && Item.SeasonId is not null
        ? Item.SeasonName ?? (Item.SeasonNumber is { } n ? $"Season {n}" : "Season")
        : null;

    public string? EpisodeCode => IsEpisode ? Labels.EpisodeCode(Item) : null;

    public bool HasEpisodeCode => EpisodeCode is not null;

    public bool HasSeriesLink => IsEpisode && Item.SeriesId is not null;

    public bool HasSeasonLink => HasSeriesLink && Item.SeasonId is not null;

    /// <summary>The line above the title when there are no links to show it with.</summary>
    public string? PlainSubtitle => HasSeriesLink ? null : Subtitle;

    [RelayCommand]
    private void OpenSeries()
    {
        if (HasSeriesLink) _shell?.OpenSeries(Item.SeriesId!, Item.SeriesName);
    }

    [RelayCommand]
    private Task OpenSeasonAsync() => HasSeasonLink && _shell is { } shell ? shell.OpenSeasonAsync(Item) : Task.CompletedTask;

    public ImageRef? Backdrop => Details?.Item.Backdrop ?? Item.Backdrop;

    /// <summary>The collections holding this movie ("Part of: …"), filled after the page loads.</summary>
    public ObservableCollection<MediaItem> PartOf { get; } = [];

    public bool HasPartOf => PartOf.Count > 0;

    /// <summary>The fill of <see cref="PartOf"/> started by the last load, if any (tests await it).</summary>
    internal Task? PendingPartOf { get; private set; }

    /// <summary>Episodes: every episode of this season in order, as a row; this one is marked and scrolled to.</summary>
    public ObservableCollection<MediaCardViewModel> SeasonEpisodes { get; } = [];

    [ObservableProperty]
    public partial int? CurrentEpisodeIndex { get; private set; }

    [ObservableProperty]
    public partial bool HasSeasonEpisodes { get; private set; }

    public string SeasonRowTitle => SeasonLabel ?? "Episodes";

    protected override IEnumerable<MediaCardViewModel> Cards => SeasonEpisodes.Concat(Similar);

    // --- Issue #34: people, more info, trailers, similar titles ---

    /// <summary>The cast, then directors and writers; each card opens the person's titles.</summary>
    public ObservableCollection<PersonCardViewModel> People { get; } = [];

    [ObservableProperty]
    public partial bool HasPeople { get; private set; }

    [ObservableProperty]
    public partial string? Tagline { get; private set; }

    /// <summary>"★ 7.4 · Critics 96% · Ends at 21:43": the parts the item has. "Ends at" only for something playable.</summary>
    [ObservableProperty]
    public partial string InfoLine { get; private set; } = "";

    /// <summary>Studios, as labelled lines under the overview (genres have their own line of links).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DetailFact> Facts { get; private set; } = [];

    /// <summary>The item's genres, each a link to every movie and show with it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GenresLabel), nameof(HasGenres))]
    public partial IReadOnlyList<string> Genres { get; private set; } = [];

    public string GenresLabel => Genres.Count == 1 ? "Genre" : "Genres";

    public bool HasGenres => Genres.Count > 0;

    [RelayCommand]
    private void OpenGenre(string genre) => _shell?.OpenGenre(genre);

    /// <summary>A local trailer to play, or a web one to open.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayTrailerCommand))]
    public partial bool HasTrailer { get; private set; }

    /// <summary>Movies: titles like this one, as posters. Filled after the page is up; a failure hides the row.</summary>
    public ObservableCollection<MediaCardViewModel> Similar { get; } = [];

    [ObservableProperty]
    public partial bool HasSimilar { get; private set; }

    /// <summary>The fill of <see cref="Similar"/> started by the last load, if any (tests await it).</summary>
    internal Task? PendingSimilar { get; private set; }

    private void FillExtras(MediaItemDetails details)
    {
        People.Clear();
        foreach (var person in details.People) People.Add(new PersonCardViewModel(person, OpenPerson));
        HasPeople = People.Count > 0;
        Tagline = details.Tagline;
        Genres = details.Genres;
        var facts = new List<DetailFact>();
        if (details.Studios.Count > 0) facts.Add(new(details.Studios.Count == 1 ? "Studio" : "Studios", string.Join(", ", details.Studios)));
        Facts = facts;
        HasTrailer = details.LocalTrailerCount > 0 || details.RemoteTrailers.Count > 0;
    }

    private void OpenPerson(Person person) => _shell?.OpenPerson(person);

    private void UpdateInfoLine()
    {
        if (Details is not { } details) return;
        InfoLine = string.Join(" · ", new[]
        {
            Labels.CommunityRating(details.CommunityRating),
            Labels.CriticRating(details.CriticRating),
            CanPlay ? Labels.EndsAt(Context.Time.GetLocalNow(), Labels.Remaining(Item)) : "",
        }.Where(p => p.Length > 0));
    }

    /// <summary>Keeps "Ends at" current while the page is open; stopped when it leaves the stack.</summary>
    private void StartClock() =>
        _clock ??= Context.Time.CreateTimer(_ => _ui.Post(() =>
        {
            if (!IsClosed) UpdateInfoLine();
        }), null, ClockInterval, ClockInterval);

    protected override void OnPageClosed()
    {
        _clock?.Dispose();
        _clock = null;
    }

    /// <summary>Like the season row: extra, so any failure but cancelling just hides it, and a stale fill is ignored.</summary>
    private async Task FillSimilarAsync(ICardActions actions, int generation, CancellationToken ct)
    {
        try
        {
            var items = await Server.GetSimilarAsync(Item.Id, SimilarLimit, ct);
            if (generation != _generation) return;
            Similar.Clear();
            foreach (var item in items) Similar.Add(new MediaCardViewModel(item, CardShape.Poster, actions));
            HasSimilar = Similar.Count > 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is not Jellyfin.AuthExpiredException)
        {
            if (generation == _generation) HideSimilar();
        }
    }

    private void HideSimilar()
    {
        Similar.Clear();
        HasSimilar = false;
    }

    /// <summary>The first local trailer, played from the start in the player; with none (or none left on the server),
    /// the first web trailer in the browser. Trailers are only asked for here, on the click.</summary>
    [RelayCommand(CanExecute = nameof(HasTrailer))]
    private Task PlayTrailerAsync() => Context.Guard.RunAsync(async () =>
    {
        if (Details is not { } details) return;
        try
        {
            if (details.LocalTrailerCount > 0)
            {
                var trailers = await Server.GetLocalTrailersAsync(Item.Id, Lifetime);
                if (trailers.Count > 0)
                {
                    var request = await Context.Planner.PlanAsync(trailers[0], ResumeChoice.StartOver, Lifetime);
                    await Context.Launcher.LaunchAsync(request, Lifetime);
                    return;
                }
            }
            if (details.RemoteTrailers.Count > 0)
            {
                if (Context.OpenUrl?.Invoke(details.RemoteTrailers[0]) != true)
                    Context.Notify("Couldn't open the trailer in your browser.");
                return;
            }
            Context.Notify("The trailer is no longer on the server.");
        }
        catch (OperationCanceledException) when (Lifetime.IsCancellationRequested)
        {
            // The page closed while the server answered.
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            Context.Notify($"Can't reach {Context.ServerName}.");
        }
        catch (InvalidDataException)
        {
            Context.Notify("The trailer has no playable file.");
        }
        catch (System.Text.Json.JsonException)
        {
            Context.Notify("Couldn't play the trailer: the server sent an unexpected reply.");
        }
    });

    /// <summary>The fill of <see cref="SeasonEpisodes"/> started by the last load, if any (tests await it).</summary>
    internal Task? PendingSiblings { get; private set; }

    /// <summary>Opening this page's own card does nothing; everything else goes to the page's actions.</summary>
    private sealed class SiblingActions(DetailsViewModel page, ICardActions inner) : ICardActions
    {
        public void Open(MediaItem item)
        {
            if (item.Id != page.Item.Id) inner.Open(item);
        }

        public Task PlayAsync(MediaItem item) => inner.PlayAsync(item);
        public Task SetPlayedAsync(MediaItem item, bool played) => inner.SetPlayedAsync(item, played);
        public Task SetFavoriteAsync(MediaItem item, bool favorite) => inner.SetFavoriteAsync(item, favorite);
    }

    private int _generation;

    /// <summary>The row is extra: a failure other than cancelling the load just hides it. An expired login still
    /// reaches the session guard (the fill runs outside the page's own guarded load). A reload leaves the row as it is
    /// and replaces it when the new fetch arrives; a fill that finishes after a newer load started is ignored.</summary>
    private async Task FillSiblingsAsync(ICardActions actions, string seriesId, int generation, CancellationToken ct)
    {
        try
        {
            var all = await Server.GetEpisodesAsync(seriesId, ct);
            var inSeason = all.Where(e => (Item.SeasonId is not null && e.SeasonId is not null
                ? e.SeasonId == Item.SeasonId
                : e.SeasonNumber == Item.SeasonNumber) || AiredOrder.IsPlacedIn(e, Item.SeasonNumber));
            var ordered = AiredOrder.Sort(inSeason, usePlacement: Item.SeasonNumber != AiredOrder.SpecialsSeason);
            if (generation != _generation) return; // a newer load has taken over
            SeasonEpisodes.Clear();
            foreach (var e in ordered)
                SeasonEpisodes.Add(new MediaCardViewModel(e, CardShape.Landscape, actions, title: AiredOrder.IsPlacedIn(e, Item.SeasonNumber) ? Labels.SpecialAndName(e) : Labels.CodeAndName(e), isCurrent: e.Id == Item.Id));
            var current = ordered.ToList().FindIndex(e => e.Id == Item.Id);
            HasSeasonEpisodes = SeasonEpisodes.Count >= 2;
            CurrentEpisodeIndex = current >= 0 ? current : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is not Jellyfin.AuthExpiredException)
        {
            if (generation == _generation) HideSiblings();
        }
    }

    private void HideSiblings()
    {
        SeasonEpisodes.Clear();
        CurrentEpisodeIndex = null;
        HasSeasonEpisodes = false;
    }

    [RelayCommand]
    private void OpenCollection(MediaItem collection) => _actions?.Open(collection);

    /// <summary>The track-memory save started by the last picker change, if any (tests await it).</summary>
    internal Task? PendingSave { get; private set; }

    protected override async Task LoadAsync(CancellationToken ct)
    {
        var generation = ++_generation;
        PendingSiblings = null;
        PendingSimilar = null;
        var details = await Server.GetItemDetailsAsync(Item.Id, ct);
        Details = details;
        Item = details.Item;
        UserState.Reset(Item);
        foreach (var name in new[] { nameof(Title), nameof(Subtitle), nameof(SeriesName), nameof(SeasonLabel), nameof(EpisodeCode),
                     nameof(HasEpisodeCode), nameof(SeasonRowTitle), nameof(HasSeriesLink), nameof(HasSeasonLink), nameof(PlainSubtitle) })
            OnPropertyChanged(name);
        // A reload (coming back from the player, say) keeps the version the user chose while the server still lists it;
        // otherwise the one their version preference picks.
        var playable = details.Playable;
        var chosen = _source is { } previous ? playable.FirstOrDefault(s => s.MediaSourceId == previous.MediaSourceId) : null;
        _source = chosen ?? (playable.Count > 0 ? Context.Planner.Preferred(playable) : null);
        FillVersions(playable);
        OnPropertyChanged(nameof(Backdrop));
        Meta = MetaLine(details, _source);
        ResumeLabel = Item.ResumePosition is { } resume && resume > TimeSpan.Zero ? $"Resume from {Labels.Position(resume)}" : null;

        if (Item.Kind == MediaItemKind.Movie)
            PendingPartOf = CollectionLinks.FillAsync(Context, Item.Id, PartOf, () => OnPropertyChanged(nameof(HasPartOf)), ct);
        if (IsEpisode && Item.SeriesId is { } seriesId && _actions is { } actions)
            PendingSiblings = Context.Guard.RunAsync(() => FillSiblingsAsync(new SiblingActions(this, actions), seriesId, generation, ct));
        else
            HideSiblings();
        // A reload keeps the row on screen until the new list arrives.
        if (Item.Kind == MediaItemKind.Movie && _actions is { } cardActions)
            PendingSimilar = Context.Guard.RunAsync(() => FillSimilarAsync(cardActions, generation, ct));
        else
            HideSimilar();

        FillExtras(details);
        CanPlay = _source is not null;
        UnplayableMessage = CanPlay ? null : "This item has no playable file.";
        UpdateInfoLine();
        StartClock();
        if (_source is null) return;

        Tracks.Load(_source, Context.Planner.Plan(Item, _source, ResumeChoice.Resume).Tracks);
    }

    private void FillVersions(IReadOnlyList<PlaybackSource> playable)
    {
        _loadingVersions = true;
        try
        {
            Versions.Clear();
            for (var i = 0; i < playable.Count; i++) Versions.Add(VersionOption.For(playable[i], i + 1));
            SelectedVersion = Versions.FirstOrDefault(v => ReferenceEquals(v.Source, _source));
            HasVersions = Versions.Count > 1;
        }
        finally
        {
            _loadingVersions = false;
        }
    }

    /// <summary>Episodes: the pick becomes the series' preference (by language) so the next episode uses it.</summary>
    private void Remember()
    {
        if (Item.SeriesKey() is not { } seriesId) return;
        Context.TrackMemory.RememberPick(seriesId, Tracks.SelectedAudio?.Audio, Tracks.SelectedSubtitle?.Subtitle);
        PendingSave = Context.TrackMemory.TrySaveAsync();
    }

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private Task ResumeAsync() => LaunchAsync(ResumeChoice.Resume);

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private Task StartOverAsync() => LaunchAsync(ResumeChoice.StartOver);

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private Task PlayAsync() => LaunchAsync(ResumeChoice.StartOver);

    private async Task LaunchAsync(ResumeChoice choice)
    {
        if (_source is null) return;
        var request = Context.Planner.Plan(Item, _source, choice) with
        {
            Tracks = new TrackSelection(Tracks.SelectedAudio?.Audio?.Index, Tracks.SelectedSubtitle?.Subtitle?.Index),
        };
        await Context.Launcher.LaunchAsync(request, Lifetime);
    }
}
