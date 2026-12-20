using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Features.Series;

/// <summary>A series: backdrop header, overview, and its seasons. Episodes are fetched once here and shared by every
/// season page opened from it.</summary>
public sealed partial class SeriesViewModel(MediaItem series, ShellContext context, ShellViewModel shell)
    : ServerPageViewModel(context), ICardActions
{
    private Task<IReadOnlyList<MediaItem>>? _episodes;
    private IReadOnlyList<MediaItem> _seasons = [];

    public MediaItem Series { get; } = series;

    /// <summary>The watched (every episode) and favorite buttons.</summary>
    public ItemUserState UserState { get; } = new(context, series);

    /// <summary>Marking the show watched marks every episode (the server does the same), so its season cards follow.</summary>
    protected override void OnUserDataChanged(Core.UserData.UserDataChange change)
    {
        UserState.Apply(change);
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

    private long _loadedAt = -1;

    /// <summary>Back from a season page where episodes were marked (one by one, or "up to here"): the seasons' watched
    /// ticks and the shared episode list are stale, so after any watched or favorite change since the last load,
    /// coming back reloads both.</summary>
    protected internal override void OnRevealed()
    {
        if (_loadedAt < 0 || Context.UserData.Version == _loadedAt) return;
        _episodes = null;
        RetryCommand.Execute(null);
    }

    protected override async Task LoadAsync(CancellationToken ct)
    {
        _loadedAt = Context.UserData.Version; // a change while loading still counts as unseen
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

        _seasons = seasons;
        Seasons.Clear();
        foreach (var season in seasons) Seasons.Add(new MediaCardViewModel(season, CardShape.Poster, this));
        SeasonCount = seasons.Count == 1 ? "1 season" : $"{seasons.Count} seasons";
        HasNoSeasons = seasons.Count == 0;
    }

    /// <summary>The series' episodes, fetched once (a failed fetch is retried on the next call).</summary>
    internal Task<IReadOnlyList<MediaItem>> GetEpisodesAsync(CancellationToken ct)
    {
        var cached = _episodes;
        if (cached is null || cached.IsFaulted || cached.IsCanceled)
            _episodes = cached = Server.GetEpisodesAsync(Series.Id, Lifetime);
        return cached.WaitAsync(ct);
    }

    /// <summary>Every episode in aired order, from the first.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task PlayAllAsync() => shell.PlayQueueAsync(async ct => Core.Playback.PlayQueue.Series(await GetEpisodesAsync(ct), shuffle: false));

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task ShuffleAsync() => shell.PlayQueueAsync(async ct => Core.Playback.PlayQueue.Series(await GetEpisodesAsync(ct), shuffle: true));

    void ICardActions.Open(MediaItem item)
    {
        if (item.Kind == MediaItemKind.Season) shell.Pages.Push(new SeasonViewModel(item, Context, shell, GetEpisodesAsync, Series,
                _ => Task.FromResult<IReadOnlyList<MediaItem>>(_seasons)));
        else shell.Open(item);
    }

    Task ICardActions.PlayAsync(MediaItem item) => shell.PlayAsync(item);
    Task ICardActions.SetPlayedAsync(MediaItem item, bool played) => shell.SetPlayedAsync(item, played);
    Task ICardActions.SetFavoriteAsync(MediaItem item, bool favorite) => shell.SetFavoriteAsync(item, favorite);

    protected override IEnumerable<MediaCardViewModel> Cards => Seasons;
}
