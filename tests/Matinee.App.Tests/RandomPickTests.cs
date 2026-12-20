using Matinee.App.Features.Details;
using Matinee.App.Features.Library;
using Matinee.App.Features.Series;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>The grid's "Random pick": one title from what the grid shows, opened on its page.</summary>
public sealed class RandomPickTests : IDisposable
{
    private static readonly MediaLibrary Movies = new("lib-movies", "Movies", LibraryKind.Movies);
    private readonly ShellFixture _f = new();
    private readonly List<(LibraryQuery Query, int Start, int Count)> _calls = [];
    private readonly ShellViewModel _shell;
    private int _total = 30;

    public RandomPickTests()
    {
        _shell = new ShellViewModel(_f.Context);
        _f.Server.LibraryPage = (_, query, start, count) =>
        {
            lock (_calls) _calls.Add((query, start, count));
            return Page(_total, start, count);
        };
    }

    public void Dispose() => _f.Dispose();

    private static PagedResult<MediaItem> Page(int total, int start, int count, MediaItemKind kind = MediaItemKind.Movie) =>
        new(Enumerable.Range(start, Math.Max(0, Math.Min(count, total - start)))
            .Select(i => new MediaItem($"m{i}", $"m{i}", kind, null, null, null, null, null, null, false))
            .ToList(), total);

    private Task<LibraryViewModel> Loaded(params int[] draws)
    {
        var queue = new Queue<int>(draws);
        return Loaded(_ => queue.Dequeue());
    }

    private async Task<LibraryViewModel> Loaded(Func<int, int> nextIndex)
    {
        var vm = new LibraryViewModel(Movies, _f.Context, _shell) { NextIndex = nextIndex };
        vm.OnViewportWidthChanged(1000);
        _shell.Pages.Push(vm); // opening the page loads it
        await vm.CurrentLoad!;
        return vm;
    }

    private string? OpenedId => _shell.Pages.Current switch
    {
        DetailsViewModel details => details.Item.Id,
        SeriesViewModel series => series.Series.Id,
        _ => null,
    };

    [Fact]
    public async Task PicksTheCachedTitleAndOpensItsPage()
    {
        var vm = await Loaded(7);
        var before = _calls.Count;

        await vm.RandomPickCommand.ExecuteAsync(null);

        Assert.Equal("m7", OpenedId);
        Assert.Equal(before, _calls.Count); // its page was already here
    }

    [Fact]
    public async Task FetchesOnePositionWithTheGridsQueryWhenNotLoaded()
    {
        _total = 500;
        await _f.Context.Grids.SaveQuery("lib-movies", LibraryQuery.Default with { UnwatchedOnly = true, Genres = ["Comedy"] });
        var vm = await Loaded(412);

        await vm.RandomPickCommand.ExecuteAsync(null);

        Assert.Equal("m412", OpenedId);
        Assert.Equal((vm.Query, 412, 1), _calls[^1]);
        Assert.Equal(LibraryQuery.Default with { UnwatchedOnly = true, Genres = ["Comedy"] }, _f.Context.Grids.QueryFor("lib-movies"));
    }

    [Fact]
    public async Task NeverPicksTheSamePositionTwiceInARow()
    {
        // 30 titles: after the first pick the draw is out of 29, and positions from the last pick on move up by one.
        var maxes = new List<int>();
        var draws = new Queue<int>([5, 5, 4]);
        var vm = await Loaded(max => { maxes.Add(max); return draws.Dequeue(); });
        var opened = new List<string?>();

        for (var i = 0; i < 3; i++)
        {
            await vm.RandomPickCommand.ExecuteAsync(null);
            opened.Add(OpenedId);
            _shell.Pages.GoBack();
        }

        Assert.Equal(["m5", "m6", "m4"], opened);
        Assert.Equal([30, 29, 29], maxes);
    }

    [Fact]
    public async Task OneTitleGridAlwaysPicksIt()
    {
        _total = 1;
        var vm = await Loaded(0, 0);

        await vm.RandomPickCommand.ExecuteAsync(null);
        _shell.Pages.GoBack();
        await vm.RandomPickCommand.ExecuteAsync(null);

        Assert.Equal("m0", OpenedId);
    }

    [Fact]
    public async Task ShrunkListPicksAgainWithinTheNewTotal()
    {
        _total = 500;
        var vm = await Loaded(450, 120);
        _total = 200; // titles went away since the grid loaded

        await vm.RandomPickCommand.ExecuteAsync(null);

        Assert.Equal("m120", OpenedId);
        Assert.Equal([450, 120], _calls.Skip(1).Select(c => c.Start));
    }

    [Fact]
    public async Task FailedPickOpensNothing()
    {
        _total = 500;
        var vm = await Loaded(300);
        _f.Server.Throws["GetLibraryItemsAsync"] = new HttpRequestException("down");

        await vm.RandomPickCommand.ExecuteAsync(null);

        Assert.Same(vm, _shell.Pages.Current);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task ExpiredLoginGoesToLogin()
    {
        _total = 500;
        var vm = await Loaded(300);
        _f.Server.Throws["GetLibraryItemsAsync"] = new Matinee.Jellyfin.AuthExpiredException();

        await vm.RandomPickCommand.ExecuteAsync(null);

        Assert.Equal(1, _f.Root.LoginShown);
    }

    [Fact]
    public async Task ShowOpensTheSeriesPage()
    {
        _f.Server.LibraryPage = (_, _, start, count) => Page(3, start, count, MediaItemKind.Series);
        var vm = await Loaded(2);

        await vm.RandomPickCommand.ExecuteAsync(null);

        Assert.IsType<SeriesViewModel>(_shell.Pages.Current);
        Assert.Equal("m2", OpenedId);
    }

    [Fact]
    public async Task EmptyGridCannotPick()
    {
        _total = 0;
        var vm = await Loaded();
        Assert.False(vm.CanRandomPick);

        await vm.RandomPickCommand.ExecuteAsync(null);

        Assert.Same(vm, _shell.Pages.Current);
    }

    [Fact]
    public async Task LoadedGridCanPick()
    {
        var vm = await Loaded();
        Assert.True(vm.CanRandomPick);
    }
}
