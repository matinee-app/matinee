using Matinee.App.Features.Details;
using Matinee.App.Features.Playlists;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

public sealed class PlaylistViewModelTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private readonly ShellViewModel _shell;

    private static readonly MediaItem Playlist =
        new("p1", "Marathon", MediaItemKind.Playlist, null, null, null, null, null, null, false);

    private static readonly MediaItem E2 = ShellFixture.Item("e2", MediaItemKind.Episode, seriesId: "s1");
    private static readonly MediaItem M1 = ShellFixture.Item("m1", resume: TimeSpan.FromMinutes(10));
    private static readonly MediaItem E1 = ShellFixture.Item("e1", MediaItemKind.Episode, seriesId: "s1");

    public PlaylistViewModelTests()
    {
        _shell = new ShellViewModel(_f.Context);
        _f.Server.Sources = ShellFixture.Source;
        _f.Server.PlaylistItems = _ => [M1, E2, E1];
    }

    public void Dispose() => _f.Dispose();

    private async Task<PlaylistViewModel> Loaded()
    {
        var vm = new PlaylistViewModel(Playlist, _f.Context, _shell);
        await vm.RetryCommand.ExecuteAsync(null); // a load as the page stack runs it: failures become ErrorMessage
        return vm;
    }

    [Fact]
    public async Task RowsKeepThePlaylistsOrder()
    {
        var vm = await Loaded();

        Assert.Equal("Marathon", vm.Title);
        Assert.Equal(["m1", "e2", "e1"], vm.Rows.Select(r => r.Card.Item.Id));
        Assert.Equal([1, 2, 3], vm.Rows.Select(r => r.Number));
        Assert.Contains("GetPlaylistItemsAsync(p1)", _f.Server.Calls);
    }

    [Fact]
    public async Task PlayAllQueuesInOrderAndResumesTheFirst()
    {
        var vm = await Loaded();
        Assert.True(vm.CanPlayAll);

        await vm.PlayAllCommand.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal(["m1", "e2", "e1"], request.Queue!.Items.Select(i => i.Id));
        Assert.Equal("m1", request.Item.Id);
        Assert.Equal(TimeSpan.FromMinutes(10), request.StartPosition);
    }

    [Fact]
    public async Task ShuffleQueuesTheSameItems()
    {
        var vm = await Loaded();

        await vm.ShuffleCommand.ExecuteAsync(null);

        var request = Assert.Single(_f.Launcher.Requests);
        Assert.Equal(["e1", "e2", "m1"], request.Queue!.Items.Select(i => i.Id).Order());
        Assert.Equal(request.Queue.First, request.Item);
    }

    [Fact]
    public async Task EmptyPlaylistSaysSoAndHidesPlayAll()
    {
        _f.Server.PlaylistItems = _ => [];

        var vm = await Loaded();

        Assert.True(vm.IsEmpty);
        Assert.False(vm.CanPlayAll);
        Assert.Equal("This playlist is empty.", PlaylistViewModel.EmptyMessage);
    }

    [Fact]
    public async Task UnreachableServerShowsRetry()
    {
        _f.Server.Throws["GetPlaylistItemsAsync"] = new HttpRequestException("down");

        var vm = await Loaded();

        Assert.NotNull(vm.ErrorMessage);
        Assert.Contains("reach", vm.ErrorMessage);
        Assert.False(vm.IsEmpty);
    }

    [Fact]
    public async Task DeletedPlaylistSaysSoAndDropsItsRows()
    {
        var vm = await Loaded();
        _f.Server.Throws["GetPlaylistItemsAsync"] = new HttpRequestException("gone", null, System.Net.HttpStatusCode.NotFound);

        await vm.RetryCommand.ExecuteAsync(null);

        Assert.Equal("This playlist is no longer on the server.", vm.ErrorMessage);
        Assert.Empty(vm.Rows);
        Assert.False(vm.CanPlayAll);
    }

    [Fact]
    public async Task RowOpensTheItemsPage()
    {
        var vm = await Loaded();

        vm.Rows[0].Card.OpenCommand.Execute(null);

        Assert.IsType<DetailsViewModel>(_shell.Pages.Current);
    }

    [Fact]
    public async Task WatchedChangeReachesRows()
    {
        var vm = await Loaded();

        await _f.Context.UserData.SetPlayedAsync(E2, true);

        Assert.True(vm.Rows[1].Card.Played);
    }

    [Fact]
    public void PlaylistCardOpensThePlaylistPage()
    {
        _shell.Open(Playlist);

        Assert.IsType<PlaylistViewModel>(_shell.Pages.Current);
    }
}
