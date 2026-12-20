using System.Net;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Playlists;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

public sealed class PlaylistActionsTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private readonly PlaylistActions _actions;

    private static readonly MediaItem Marathon = new("p1", "Marathon", MediaItemKind.Playlist, null, null, null, null, null, null, false);
    private static readonly MediaItem Comfort = new("p2", "Comfort", MediaItemKind.Playlist, null, null, null, null, null, null, false);
    private static readonly MediaItem Movie = ShellFixture.Item("m1");
    private static readonly MediaItem Show = ShellFixture.Item("s1", MediaItemKind.Series);

    public PlaylistActionsTests()
    {
        _f.Server.Playlists = [Comfort, Marathon];
        _actions = new PlaylistActions(_f.Context);
    }

    public void Dispose() => _f.Dispose();

    private int PlaylistLoads => _f.Server.Calls.Count(c => c == "GetPlaylistsAsync()");

    [Fact]
    public async Task AddSendsTheItemAndNotifies()
    {
        await _actions.AddAsync(Marathon, Movie);

        Assert.Contains("AddToPlaylistAsync(p1, m1)", _f.Server.Calls);
        Assert.Equal(["Added to Marathon."], _f.Notices);
    }

    [Fact]
    public async Task AddingAShowSendsTheShowId()
    {
        await _actions.AddAsync(Marathon, Show);

        Assert.Contains("AddToPlaylistAsync(p1, s1)", _f.Server.Calls);
        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("GetEpisodesAsync", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreatePromptsAndCreatesWithTheItem()
    {
        await _actions.GetPlaylistsAsync();
        _f.PromptAnswer = "Weekend";

        await _actions.CreateWithAsync(Movie);

        Assert.Equal(["New playlist"], _f.Prompts);
        Assert.Contains("CreatePlaylistAsync(Weekend, m1)", _f.Server.Calls);
        Assert.Equal(["Created Weekend."], _f.Notices);
        await _actions.GetPlaylistsAsync();
        Assert.Equal(2, PlaylistLoads); // the new playlist shows next time
    }

    [Fact]
    public async Task CreateCancelledDoesNothing()
    {
        _f.PromptAnswer = null;

        await _actions.CreateWithAsync(Movie);

        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("CreatePlaylistAsync", StringComparison.Ordinal));
        Assert.Empty(_f.Notices);
    }

    [Fact]
    public async Task AddToADeletedPlaylistNotifies()
    {
        _f.Server.Throws["AddToPlaylistAsync"] = new HttpRequestException("gone", null, HttpStatusCode.NotFound);

        await _actions.AddAsync(Marathon, Movie);

        Assert.Equal(["Couldn't add to Marathon."], _f.Notices);
    }

    [Fact]
    public async Task AddWhileUnreachableNotifies()
    {
        _f.Server.Throws["AddToPlaylistAsync"] = new HttpRequestException("down");

        await _actions.AddAsync(Marathon, Movie);

        Assert.Equal(["Can't reach Pi."], _f.Notices);
    }

    [Fact]
    public async Task CreateFailureNotifies()
    {
        _f.PromptAnswer = "Weekend";
        _f.Server.Throws["CreatePlaylistAsync"] = new HttpRequestException("bad", null, HttpStatusCode.BadRequest);

        await _actions.CreateWithAsync(Movie);

        Assert.Equal(["Couldn't create the playlist."], _f.Notices);
    }

    [Fact]
    public async Task PlaylistsAreCachedUntilClear()
    {
        Assert.Equal(["p2", "p1"], (await _actions.GetPlaylistsAsync()).Select(p => p.Id));
        await _actions.GetPlaylistsAsync();
        Assert.Equal(1, PlaylistLoads);

        _actions.Clear();
        await _actions.GetPlaylistsAsync();

        Assert.Equal(2, PlaylistLoads);
    }

    [Fact]
    public async Task AFailedLoadIsNotCached()
    {
        _f.Server.Throws["GetPlaylistsAsync"] = new HttpRequestException("down");
        await Assert.ThrowsAsync<HttpRequestException>(_actions.GetPlaylistsAsync);

        _f.Server.Throws.Clear();

        Assert.Equal(2, (await _actions.GetPlaylistsAsync()).Count);
    }

    // ---- The card's submenu ----

    private sealed class Actions(PlaylistActions? playlists) : ICardActions
    {
        public PlaylistActions? Playlists => playlists;
        public void Open(MediaItem item) { }
        public Task PlayAsync(MediaItem item) => Task.CompletedTask;
        public Task SetPlayedAsync(MediaItem item, bool played) => Task.CompletedTask;
        public Task SetFavoriteAsync(MediaItem item, bool favorite) => Task.CompletedTask;
    }

    [Fact]
    public async Task MenuListsPlaylistsThenNewPlaylist()
    {
        var card = new MediaCardViewModel(Movie, CardShape.Poster, new Actions(_actions));
        Assert.True(card.CanAddToPlaylist);

        await card.LoadPlaylistMenuAsync();

        Assert.Equal(["Comfort", "Marathon", "New playlist…"], card.PlaylistMenu.Select(e => e.Label));
        await card.PlaylistMenu[1].Command.ExecuteAsync(null);
        Assert.Contains("AddToPlaylistAsync(p1, m1)", _f.Server.Calls);
        _f.PromptAnswer = "Weekend";
        await card.PlaylistMenu[^1].Command.ExecuteAsync(null);
        Assert.Contains("CreatePlaylistAsync(Weekend, m1)", _f.Server.Calls);
    }

    [Fact]
    public async Task MenuOffersNewPlaylistWhenTheListFailsToLoad()
    {
        _f.Server.Throws["GetPlaylistsAsync"] = new HttpRequestException("down");
        var card = new MediaCardViewModel(Movie, CardShape.Poster, new Actions(_actions));

        await card.LoadPlaylistMenuAsync();

        Assert.Equal(["New playlist…"], card.PlaylistMenu.Select(e => e.Label));
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task SubmenuStartsWithALoadingLineAndFillsFromTheCard()
    {
        var card = new MediaCardViewModel(Movie, CardShape.Poster, new Actions(_actions));
        var item = new Avalonia.Controls.MenuItem { DataContext = card };
        PlaylistSubmenu.SetIsPlaylistMenu(item, true);
        Assert.Equal(["Loading…"], Headers(item));

        await PlaylistSubmenu.FillAsync(item, card);

        Assert.Equal(["Comfort", "Marathon", "New playlist…"], Headers(item));
    }

    private static IEnumerable<object?> Headers(Avalonia.Controls.MenuItem item) =>
        item.ItemsSource!.Cast<Avalonia.Controls.MenuItem>().Select(i => i.Header);

    [Theory]
    [InlineData(MediaItemKind.Playlist)]
    [InlineData(MediaItemKind.Collection)]
    public void NoAddToPlaylistOnPlaylistOrCollectionCards(MediaItemKind kind)
    {
        var card = new MediaCardViewModel(ShellFixture.Item("x", kind), CardShape.Poster, new Actions(_actions));

        Assert.False(card.CanAddToPlaylist);
    }

    [Fact]
    public void NoAddToPlaylistWithoutPlaylistActions() =>
        Assert.False(new MediaCardViewModel(Movie, CardShape.Poster, new Actions(null)).CanAddToPlaylist);

    [Fact]
    public async Task TheRefreshButtonAndF5ClearThePlaylists()
    {
        var shell = new ShellViewModel(_f.Context);
        var playlists = ((ICardActions)shell).Playlists!;
        await playlists.GetPlaylistsAsync();

        await shell.ReloadAllCommand.ExecuteAsync(null);
        await playlists.GetPlaylistsAsync();

        Assert.Equal(2, PlaylistLoads);
    }

    [Fact]
    public async Task TheShellOffersPlaylistsAndRefreshClearsThem()
    {
        var shell = new ShellViewModel(_f.Context);
        var playlists = ((ICardActions)shell).Playlists!;
        await playlists.GetPlaylistsAsync();

        shell.Refresh();
        await playlists.GetPlaylistsAsync();

        Assert.Equal(2, PlaylistLoads);
    }
}
