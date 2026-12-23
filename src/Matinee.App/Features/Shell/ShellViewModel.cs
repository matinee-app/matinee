using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Shortcuts;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Details;
using Matinee.App.Features.Home;
using Matinee.App.Features.Library;
using Matinee.App.Features.Search;
using Matinee.App.Features.Settings;
using Matinee.App.Features.Series;
using Matinee.App.Navigation;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;

namespace Matinee.App.Features.Shell;

/// <summary>A rail entry. <see cref="IconKey"/> names a geometry in Theme/Icons.axaml.</summary>
public sealed partial class RailItem(string label, string iconKey, Func<PageViewModel> create, MediaLibrary? library = null)
    : ObservableObject
{
    [ObservableProperty]
    public partial string Label { get; private set; } = label;

    [ObservableProperty]
    public partial string IconKey { get; private set; } = iconKey;

    public Func<PageViewModel> Create { get; } = create;

    /// <summary>The library a library entry opens; null for Home, Search and Settings.</summary>
    public MediaLibrary? Library { get; private set; } = library;

    /// <summary>The server renamed the library (or changed its type): same entry, so it stays selected.</summary>
    internal void Update(MediaLibrary library, string iconKey)
    {
        Library = library;
        Label = library.Name;
        IconKey = iconKey;
    }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>"Hide from rail"; null for Home, Search and Settings, which always show.</summary>
    public IRelayCommand? HideCommand { get; init; }

    /// <summary>"Customize rail…": Settings › Side rail; null like <see cref="HideCommand"/>.</summary>
    public IRelayCommand? CustomizeCommand { get; init; }
}

/// <summary>
/// The signed-in frame: the rail (Home and Search, then the libraries, then collections and
/// playlists; Settings pinned at the bottom) and the page
/// stack. Nothing touches the network until <see cref="StartAsync"/>, which the view calls once it's on screen.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject, IBackNavigable, ICardActions, IClosable, IRefreshable
{
    private readonly ShellContext _context;

    internal ShellContext Context => _context;
    private Task<IReadOnlyList<MediaLibrary>>? _libraries;
    private IReadOnlyList<MediaLibrary> _fetched = []; // the last list the server gave
    private bool _started;
    private readonly SettingsMemory _settingsMemory = new();

    public ShellViewModel(ShellContext context)
    {
        _context = context;
        Shortcuts = context.Shortcuts ?? new ShortcutService();
        RailState = new RailState(context.Settings, context.Notify);
        _playlists = new Features.Playlists.PlaylistActions(context);
        Home = new RailItem("Home", "IconHome", () => new HomeViewModel(_context, this));
        Search = new RailItem("Search", "IconSearch", () => new SearchViewModel(_context, this));
        SettingsItem = new RailItem("Settings", "IconSettings", () => new SettingsViewModel(_context, _settingsMemory, GetLibrariesAsync, RailState));
        if (context.RailLayout is { } layout) layout.Changed += FillRail;
        if (context.Accounts is { } accounts) Switcher = new AccountSwitcherViewModel(accounts);
        if (context.Profiles is { } profiles) ProfileSwitcher = new ProfileSwitcherViewModel(profiles);
        Pages.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Navigator.CanGoBack)) OnPropertyChanged(nameof(CanGoBack));
        };
    }

    public bool CanGoBack => Pages.CanGoBack;

    /// <summary>The shortcuts in use.</summary>
    public ShortcutService Shortcuts { get; }

    /// <summary>What a shortcut does in the shell. Back is the window's: it works on the screens without the shell too.</summary>
    /// <returns>True when it did something.</returns>
    public bool Run(AppCommand command)
    {
        switch (command)
        {
            case AppCommand.Search: // the view focuses its box
                SelectCommand.Execute(Search);
                return true;
            case AppCommand.FocusSearchBox when Pages.Current is SearchViewModel search:
                search.RequestFocus();
                return true;
            case AppCommand.Refresh when ReloadAllCommand.CanExecute(null): // the same as the rail's refresh button
                ReloadAllCommand.Execute(null);
                return true;
            default:
                return false;
        }
    }

    /// <summary>The rail's libraries, in the account's order; hidden ones aren't listed.</summary>
    public ObservableCollection<RailItem> Libraries { get; } = [];

    /// <summary>The rail's collections and playlists, under the libraries.</summary>
    public ObservableCollection<RailItem> Collections { get; } = [];

    /// <summary>Open, with names beside the icons, or slim.</summary>
    public RailState RailState { get; }

    /// <summary>The server button's state; null when the shell has no <see cref="IAccounts"/> (tests).</summary>
    public AccountSwitcherViewModel? Switcher { get; }

    /// <summary>The profile button's state; null when the shell has no <see cref="Profiles.IProfiles"/> (tests).</summary>
    public ProfileSwitcherViewModel? ProfileSwitcher { get; }

    public RailItem Home { get; }
    public RailItem Search { get; }
    public RailItem SettingsItem { get; }

    public Navigator Pages { get; } = new();

    [ObservableProperty]
    public partial RailItem? Selected { get; set; }

    partial void OnSelectedChanged(RailItem? oldValue, RailItem? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is null) return;
        newValue.IsSelected = true;
        Pages.Reset(newValue.Create());
    }

    /// <summary>Rail click: switch to the item, or, when it's already selected, go back to its root page.</summary>
    [RelayCommand]
    private void Select(RailItem item)
    {
        if (Selected == item)
        {
            Pages.PopToRoot();
            // Ctrl+F (or a click) on Search while it's open: back to the search box.
            (Pages.Current as SearchViewModel)?.RequestFocus();
        }
        else
        {
            Selected = item;
        }
    }

    /// <summary>Shows Home and fills the rail with the server's libraries.</summary>
    public async Task StartAsync()
    {
        if (_started) return;
        _started = true;
        Selected = Home;
        try
        {
            await GetLibrariesAsync(CancellationToken.None);
        }
        catch (Exception)
        {
            // Home shows the error (or the guard sends the user to login); the rail keeps Home and Search
            // until a later fetch (Home's Retry) succeeds.
        }
    }

    /// <summary>The server's libraries, fetched once and shared by the rail and Home. A failed fetch is retried on
    /// the next call; the first successful one also fills the rail.</summary>
    public Task<IReadOnlyList<MediaLibrary>> GetLibrariesAsync(CancellationToken ct)
    {
        var cached = _libraries;
        if (cached is null || cached.IsFaulted || cached.IsCanceled)
            _libraries = cached = FetchLibrariesAsync();
        return cached.WaitAsync(ct);
    }

    private async Task<IReadOnlyList<MediaLibrary>> FetchLibrariesAsync()
    {
        var libraries = await _context.Server.GetLibrariesAsync(CancellationToken.None); // resumes on the UI thread
        _fetched = libraries;
        FillRail();
        return libraries;
    }

    /// <summary>Makes the rail's entries match the server's libraries in the account's saved order, without the hidden
    /// ones. An entry whose library is still there is kept (the same object), so the selected one stays selected; that one
    /// is kept even while it's hidden, and its page stays open.</summary>
    private void FillRail()
    {
        var existing = new Dictionary<string, RailItem>();
        foreach (var item in Libraries.Concat(Collections).Append(Selected))
            if (item?.Library is { } library) existing.TryAdd(library.Id, item);
        var groups = RailLayout.Resolve(_fetched, _context.RailLayout?.Load() ?? []).Where(e => e.Visible)
            .ToLookup(e => e.Group, e => ItemFor(e.Library));
        Match(Libraries, [.. groups[RailGroup.Libraries]]);
        Match(Collections, [.. groups[RailGroup.Collections]]);

        RailItem ItemFor(MediaLibrary library)
        {
            if (existing.GetValueOrDefault(library.Id) is not { } item) return LibraryItem(library);
            if (item.Library != library) item.Update(library, IconFor(library));
            return item;
        }
    }

    /// <summary>Makes <paramref name="items"/> hold <paramref name="wanted"/>, in order, touching only what differs.</summary>
    private static void Match(ObservableCollection<RailItem> items, List<RailItem> wanted)
    {
        foreach (var stale in items.Except(wanted).ToList()) items.Remove(stale);
        for (var i = 0; i < wanted.Count; i++)
        {
            var current = items.IndexOf(wanted[i]);
            if (current < 0) items.Insert(i, wanted[i]);
            else if (current != i) items.Move(current, i);
        }
    }

    /// <summary>The refresh button and F5: the server's libraries and collections again, and the current page. The
    /// page, its sort and filter, the back stack and the selection all stay; a failed library fetch keeps the rail.</summary>
    [RelayCommand]
    private async Task ReloadAllAsync()
    {
        _context.Collections.Invalidate();
        _context.UserData.Invalidate();
        _playlists.Clear(); // a playlist made in Jellyfin web shows in the card menus
        _libraries = null;
        var libraries = GetLibrariesAsync(CancellationToken.None); // started first, so a reloading Home shares it
        Pages.Current?.RetryCommand.Execute(null);
        try
        {
            await libraries;
        }
        catch (Exception)
        {
            // The page shows the outage (or the guard sends the user to login); the rail stays as it was.
        }
    }

    /// <summary>The shell is replaced (sign-out, expiry): stop all page work tied to this session.</summary>
    public void Close()
    {
        if (_context.RailLayout is { } layout) layout.Changed -= FillRail;
        Switcher?.Close();
        ProfileSwitcher?.Close();
        _playlists.Close();
        Pages.Clear();
    }

    /// <summary>After playback: reload the page underneath (resume positions, Next Up and watched marks changed). The
    /// pages under that one reload when they show again.</summary>
    public void Refresh()
    {
        _context.UserData.Invalidate();
        _playlists.Clear(); // a playlist made in another app shows in the card menus after a refresh
        Pages.Current?.RetryCommand.Execute(null);
    }

    private readonly Features.Playlists.PlaylistActions _playlists;

    public Features.Playlists.PlaylistActions Playlists => _playlists;

    Features.Playlists.PlaylistActions? ICardActions.Playlists => _playlists;

    public bool TryGoBack()
    {
        if (!Pages.CanGoBack) return false;
        Pages.GoBack();
        return true;
    }

    public void Open(MediaItem item) => Pages.Push(item.Kind switch
    {
        MediaItemKind.Series => new SeriesViewModel(item, _context, this),
        MediaItemKind.Season => new SeasonViewModel(item, _context, this,
            ct => _context.Server.GetEpisodesAsync(item.SeriesId ?? item.Id, ct)),
        MediaItemKind.Collection => LibraryViewModel.ForCollection(item, _context, this),
        MediaItemKind.Playlist => new Features.Playlists.PlaylistViewModel(item, _context, this),
        _ => new DetailsViewModel(item, _context, this, this),
    });

    /// <summary>A grid of every movie and show with <paramref name="genre"/>, from all libraries (a clickable genre).</summary>
    public void OpenGenre(string genre) => Pages.Push(LibraryViewModel.ForGenre(genre, _context, this));

    /// <summary>A show's page from a link (an episode's or a season's). The page loads the show's details itself.</summary>
    public void OpenSeries(string seriesId, string? seriesName) =>
        Open(new MediaItem(seriesId, seriesName ?? "", MediaItemKind.Series, null, null, null, null, null, null, false));

    /// <summary>A person's movies and shows in the library, as a grid with the usual sort and filters. Each person's
    /// page remembers its own choice; one without a choice yet starts from the one all of them used to share.</summary>
    public void OpenPerson(Person person) => Pages.Push(new LibraryViewModel(person.Name,
        Core.Settings.GridStateStore.MemberKey(PersonGridFamily, person.Id),
        (query, start, count, ct) => _context.Server.GetPersonItemsAsync(person.Id, query, start, count, ct), _context, this));

    internal const string PersonGridFamily = "person";

    /// <summary>An episode's season page. The season is looked up among its show's seasons first, so the page gets the
    /// real item (its watched and favorite buttons start right). Does nothing without both IDs, or when the user has
    /// moved to another page by the time the server answers; a season that's gone gets a notice.</summary>
    public Task OpenSeasonAsync(MediaItem episode) => _context.Guard.RunAsync(async () =>
    {
        if (episode is not { SeriesId: { } seriesId, SeasonId: { } seasonId }) return;
        var from = Pages.Current;
        try
        {
            var seasons = await _context.Server.GetSeasonsAsync(seriesId, CancellationToken.None);
            if (Pages.Current != from) return; // the user moved on while the server answered
            if (seasons.FirstOrDefault(s => s.Id == seasonId) is { } season) Open(season);
            else _context.Notify("This season is no longer on the server.");
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            _context.LogError?.Invoke("page", e);
            _context.Notify($"Can't reach {_context.ServerName}.");
        }
        catch (Exception e) when (ServerErrors.IsUnexpectedReply(e))
        {
            _context.LogError?.Invoke("page", e);
            _context.Notify("Couldn't open the season: the server sent an unexpected reply.");
        }
    });

    public Task SetPlayedAsync(MediaItem item, bool played) => UserDataCommands.SetPlayedAsync(_context, item, played);

    public Task SetFavoriteAsync(MediaItem item, bool favorite) => UserDataCommands.SetFavoriteAsync(_context, item, favorite);

    /// <summary>Play straight from a card: the series' remembered tracks, resuming where the server says.</summary>
    public Task PlayAsync(MediaItem item) => LaunchAsync(async () =>
        await _context.Planner.PlanAsync(item, ResumeChoice.Resume, CancellationToken.None));

    /// <summary>"Play all" or "Shuffle": builds the queue (which may fetch episodes or a collection's members), then
    /// plays its first item like a card play, with the queue attached so next and autoplay follow it.</summary>
    public Task PlayQueueAsync(Func<CancellationToken, Task<PlayQueue>> build) => LaunchAsync(async () =>
    {
        var queue = await build(CancellationToken.None);
        if (queue.First is not { } first)
        {
            _context.Notify("Nothing to play here.");
            return null;
        }
        var request = await _context.Planner.PlanAsync(first, ResumeChoice.Resume, CancellationToken.None);
        return request with { Queue = queue };
    });

    private Task LaunchAsync(Func<Task<PlayRequest?>> plan) => _context.Guard.RunAsync(async () =>
    {
        try
        {
            if (await plan() is { } request) await _context.Launcher.LaunchAsync(request, CancellationToken.None);
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            _context.LogError?.Invoke("page", e);
            _context.Notify($"Can't reach {_context.ServerName}.");
        }
        catch (InvalidDataException e)
        {
            _context.LogError?.Invoke("playback", e);
            _context.Notify("This item has no playable file.");
        }
        catch (System.Text.Json.JsonException e)
        {
            _context.LogError?.Invoke("playback", e);
            _context.Notify("Couldn't start playback: the server sent an unexpected reply.");
        }
    });

    private RailItem LibraryItem(MediaLibrary library)
    {
        RailItem? item = null;
        // Reads the entry's library when the page opens, so a rename (Refresh) reaches pages opened after it.
        item = new RailItem(library.Name, IconFor(library), () => new LibraryViewModel(item!.Library!, _context, this), library)
        {
            HideCommand = new RelayCommand(() => Hide(item!.Library!.Id)),
            CustomizeCommand = new RelayCommand(CustomizeRail),
        };
        return item;
    }

    /// <summary>Takes a library out of the rail; its page stays open if it's on show. Saves nothing when the saved layout
    /// can't be read right now, so the user's order isn't lost.</summary>
    private void Hide(string libraryId)
    {
        if (_context.RailLayout is not { } store) return;
        IReadOnlyList<LayoutChoice> saved;
        try
        {
            saved = store.LoadStrict();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _context.LogError?.Invoke("page", e);
            _context.Notify("Couldn't read your side rail layout.");
            return;
        }
        var entries = RailLayout.Resolve(_fetched, saved).Select(e => e.Library.Id == libraryId ? e with { Visible = false } : e);
        store.Save(RailLayout.Merge([.. entries], saved));
    }

    private void CustomizeRail() => ShowSettings(SettingsCategory.SideRail);

    /// <summary>Opens Settings on a category, also when it is open on another one.</summary>
    internal void ShowSettings(SettingsCategory category)
    {
        _settingsMemory.Category = category;
        SelectCommand.Execute(SettingsItem);
        if (Pages.Current is SettingsViewModel settings) settings.Category = category;
    }

    private static string IconFor(MediaLibrary library) => library.Kind switch
    {
        LibraryKind.Movies => "IconMovies",
        LibraryKind.Shows => "IconShows",
        LibraryKind.Collections => "IconCollections",
        LibraryKind.Playlists => "IconPlaylists",
        _ => "IconFolder",
    };
}
