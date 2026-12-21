using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Controls;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Library;
using Matinee.App.Features.Playlists;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>Changing a playlist from its page and its card: reorder, remove with Undo, rename, delete.</summary>
public sealed class PlaylistEditingTests : IDisposable
{
    private readonly ShellFixture _f = new();
    private readonly ShellViewModel _shell;
    private List<MediaItem> _items = [.. new[] { "a", "b", "c", "d" }.Select(id => ShellFixture.Item(id))];

    private static readonly MediaItem Playlist =
        new("p1", "Marathon", MediaItemKind.Playlist, null, null, null, null, null, null, false, CanDelete: true);

    private static HttpRequestException Refusal(HttpStatusCode status = HttpStatusCode.Forbidden) => new("no", null, status);

    public PlaylistEditingTests()
    {
        _shell = new ShellViewModel(_f.Context);
        _f.Server.PlaylistItems = _ => _items;
        _f.Server.Playlists = [Playlist];
    }

    public void Dispose() => _f.Dispose();

    private async Task<PlaylistViewModel> Opened()
    {
        _shell.Pages.Push(new HomeStandIn());
        _shell.Open(Playlist);
        var page = (PlaylistViewModel)_shell.Pages.Current!;
        await page.CurrentLoad!;
        return page;
    }

    private sealed class HomeStandIn : Matinee.App.Navigation.PageViewModel;

    private static string Order(PlaylistViewModel page) => string.Join(' ', page.Rows.Select(r => r.Card.Item.Id));

    private List<string> Edits => [.. _f.Server.Calls.Where(c => c.Contains("InPlaylist", StringComparison.Ordinal)
        || c.Contains("ToPlaylist", StringComparison.Ordinal) || c.Contains("FromPlaylist", StringComparison.Ordinal))];

    /// <summary>Holds calls to <paramref name="member"/> until the returned source completes.</summary>
    private TaskCompletionSource Hold(string member)
    {
        var gate = new TaskCompletionSource();
        _f.Server.BeforeCall = (name, _) => name == member ? gate.Task : Task.CompletedTask;
        return gate;
    }

    // ---- Reorder ----

    [Theory]
    [InlineData(0, 2, "b c a d", "entry-a, entry-c")]
    [InlineData(3, 1, "a d b c", "entry-d, entry-a")]
    [InlineData(2, 0, "c a b d", "entry-c, first")]
    public async Task AMoveShowsAtOnceAndNamesTheEntryAbove(int from, int to, string order, string call)
    {
        var page = await Opened();
        var gate = Hold("MoveInPlaylistAsync");

        Assert.True(page.MoveTo(page.Rows[from], to));

        Assert.Equal(order, Order(page));
        Assert.Equal([1, 2, 3, 4], page.Rows.Select(r => r.Number));
        gate.SetResult();
        await page.PendingEdits;
        Assert.Equal([$"MoveInPlaylistAsync(p1, {call})"], Edits);
        Assert.Empty(_f.Notices);
    }

    [Fact]
    public async Task ARefusedMoveGoesBackAndReloads()
    {
        var page = await Opened();
        _f.Server.Throws["MoveInPlaylistAsync"] = Refusal();
        _items = [_items[1], _items[0]]; // what the server really has

        page.MoveTo(page.Rows[0], 2);
        await page.PendingEdits;
        await page.CurrentLoad!;

        Assert.Equal(["Couldn't move a."], _f.Notices);
        Assert.Equal("b a", Order(page));
    }

    [Fact]
    public async Task AMoveWithTheServerOutOfReachGoesBackAndKeepsTheRows()
    {
        var page = await Opened();
        _f.Server.Throws["MoveInPlaylistAsync"] = new HttpRequestException("down");
        _f.Server.Throws["GetPlaylistItemsAsync"] = new HttpRequestException("down");

        page.MoveTo(page.Rows[0], 2);
        await page.PendingEdits;

        Assert.Equal("a b c d", Order(page));
        Assert.Equal([1, 2, 3, 4], page.Rows.Select(r => r.Number));
        Assert.Equal(["Can't reach Pi."], _f.Notices);
        Assert.Null(page.ErrorMessage);
    }

    [Fact]
    public async Task EditsGoOneAtATimeAndTheOnesBehindAFailureAreDropped()
    {
        var page = await Opened();
        var gate = Hold("MoveInPlaylistAsync");
        _f.Server.Throws["MoveInPlaylistAsync"] = new HttpRequestException("down");

        page.MoveTo(page.Rows[0], 3);
        page.Rows[0].RemoveCommand.Execute(null);
        Assert.Equal("c d a", Order(page));
        Assert.Equal(["MoveInPlaylistAsync(p1, entry-a, entry-d)"], Edits); // the removal waits

        gate.SetResult();
        await page.PendingEdits;

        Assert.Single(Edits);
        Assert.Equal("a b c d", Order(page));
        Assert.Single(_f.Notices);
    }

    [Fact]
    public async Task AFailureGoesBackOnlyToTheLastConfirmedOrder()
    {
        var page = await Opened();
        page.MoveTo(page.Rows[0], 1);
        await page.PendingEdits;
        _f.Server.Throws["MoveInPlaylistAsync"] = new HttpRequestException("down");

        page.MoveTo(page.Rows[0], 3);
        await page.PendingEdits;

        Assert.Equal("b a c d", Order(page));
    }

    [Fact]
    public async Task ARefreshUnderAnEditDoesntShowTheListFromBeforeIt()
    {
        var page = await Opened();
        var gate = Hold("GetPlaylistItemsAsync");
        page.RetryCommand.Execute(null);

        page.MoveTo(page.Rows[0], 3); // while the older list is on its way
        var before = _items;
        _f.Server.PlaylistItems = _ => _f.Server.Calls.Count(c => c.StartsWith("GetPlaylistItems", StringComparison.Ordinal)) <= 2
            ? before : [before[1], before[2], before[3], before[0]];
        gate.SetResult();
        await page.CurrentLoad!;

        Assert.Equal("b c d a", Order(page));
    }

    [Fact]
    public async Task PlayAllFollowsTheNewOrder()
    {
        _f.Server.Sources = ShellFixture.Source;
        var page = await Opened();
        page.MoveTo(page.Rows[3], 0);

        await page.PlayAllCommand.ExecuteAsync(null);

        Assert.Equal(["d", "a", "b", "c"], Assert.Single(_f.Launcher.Requests).Queue!.Items.Select(i => i.Id));
    }

    // ---- Remove and Undo ----

    [Fact]
    public async Task RemoveTakesTheRowOutAndOffersUndo()
    {
        var page = await Opened();

        page.Rows[1].RemoveCommand.Execute(null);

        Assert.Equal("a c d", Order(page));
        Assert.Equal([1, 2, 3], page.Rows.Select(r => r.Number));
        await page.PendingEdits;
        Assert.Equal(["RemoveFromPlaylistAsync(p1, entry-b)"], Edits);
        Assert.Equal(["Removed b. [Undo]"], _f.Notices);
    }

    [Fact]
    public async Task UndoPutsTheItemBackWhereItWas()
    {
        var page = await Opened();
        page.Rows[2].RemoveCommand.Execute(null);
        await page.PendingEdits;

        _f.NoticeAction!();
        await page.PendingEdits;
        await page.CurrentLoad!;

        Assert.Equal(["AddToPlaylistAsync(p1, c)", "MoveInPlaylistAsync(p1, entry-c, entry-b)"], Edits.Skip(1));
        Assert.Equal("a b c d", Order(page)); // the page shows what the server has now
    }

    [Fact]
    public async Task UndoGoesAfterTheNearestEntryStillThere()
    {
        var page = await Opened();
        page.Rows[2].RemoveCommand.Execute(null);
        await page.PendingEdits;
        _items.RemoveAt(1); // b is gone too

        _f.NoticeAction!();
        await page.PendingEdits;

        Assert.Equal("MoveInPlaylistAsync(p1, entry-c, entry-a)", Edits[^1]);
    }

    [Fact]
    public async Task UndoOfTheFirstRowPutsItFirst()
    {
        var page = await Opened();
        page.Rows[0].RemoveCommand.Execute(null);
        await page.PendingEdits;

        _f.NoticeAction!();
        await page.PendingEdits;

        Assert.Equal("MoveInPlaylistAsync(p1, entry-a, first)", Edits[^1]);
    }

    [Fact]
    public async Task UndoAfterLeavingReachesThePageOpenedSince()
    {
        var page = await Opened();
        page.Rows[0].RemoveCommand.Execute(null);
        await page.PendingEdits;
        _shell.TryGoBack();
        var all = _items;
        _items = [.. all.Skip(1)];
        _shell.Open(Playlist);
        var second = (PlaylistViewModel)_shell.Pages.Current!;
        await second.CurrentLoad!;
        Assert.Equal("b c d", Order(second));

        _items = all;
        _f.NoticeAction!();
        await page.PendingEdits;
        await second.CurrentLoad!;

        Assert.Equal("a b c d", Order(second));
    }

    [Fact]
    public async Task RemovingTheLastRowShowsTheEmptyText()
    {
        _items = [_items[0]];
        var page = await Opened();

        page.Rows[0].RemoveCommand.Execute(null);

        Assert.True(page.IsEmpty);
        Assert.False(page.CanPlayAll);
    }

    [Fact]
    public async Task ATitleTwiceIsTwoRowsAndGoesTogether()
    {
        _items = [_items[0], _items[1], _items[0]]; // an old playlist: one entry id for both
        var page = await Opened();
        Assert.Equal(3, page.Rows.Select(r => r.Key).Distinct().Count());

        page.Rows[2].RemoveCommand.Execute(null);

        Assert.Equal("b", Order(page)); // as the server does
    }

    [Fact]
    public async Task AReloadKeepsTheRowsThatDidntChange()
    {
        var page = await Opened();
        var rows = page.Rows.ToList();
        var resets = 0;
        page.Rows.CollectionChanged += (_, _) => resets++;

        await page.RetryCommand.ExecuteAsync(null);

        Assert.Equal(rows, page.Rows);
        Assert.Equal(0, resets); // the list stays where it's scrolled
    }

    // ---- Edits when things go wrong around them ----

    [Fact]
    public async Task ADroppedConnectionGoesBackAndLaterEditsStillWork()
    {
        var page = await Opened();
        _f.Server.Throws["MoveInPlaylistAsync"] = new IOException("the response ended early");

        page.MoveTo(page.Rows[0], 2);
        await page.PendingEdits;
        Assert.Equal("a b c d", Order(page));
        Assert.Equal(["Can't reach Pi."], _f.Notices);

        _f.Server.Throws.Clear();
        page.MoveTo(page.Rows[0], 1);
        await page.PendingEdits;
        Assert.Equal("MoveInPlaylistAsync(p1, entry-a, entry-b)", Edits[^1]);
        Assert.Equal(2, Edits.Count);
        await page.RetryCommand.ExecuteAsync(null);
        Assert.Null(page.ErrorMessage);
    }

    [Fact]
    public async Task AnUnexpectedErrorDoesntStopTheEditsAfterIt()
    {
        var page = await Opened();
        _f.Server.Throws["MoveInPlaylistAsync"] = new InvalidOperationException("a bug");
        page.MoveTo(page.Rows[0], 2);
        await page.PendingEdits;
        Assert.Equal("a b c d", Order(page));

        _f.Server.Throws.Clear();
        page.MoveTo(page.Rows[0], 1);
        await page.PendingEdits;

        Assert.Equal(2, Edits.Count);
        Assert.Equal("b a c d", Order(page));
    }

    [Fact]
    public async Task APageOpenedWhileTheLastOnesEditIsUnderWayWaitsForIt()
    {
        var page = await Opened();
        var gate = Hold("RemoveFromPlaylistAsync");
        page.Rows[0].RemoveCommand.Execute(null);
        _shell.TryGoBack();
        var loads = _f.Server.Calls.Count(c => c.StartsWith("GetPlaylistItems", StringComparison.Ordinal));

        _shell.Open(Playlist);
        var second = (PlaylistViewModel)_shell.Pages.Current!;
        Assert.Equal(loads, _f.Server.Calls.Count(c => c.StartsWith("GetPlaylistItems", StringComparison.Ordinal)));
        _items = [.. _items.Skip(1)];
        gate.SetResult();
        await second.CurrentLoad!;

        Assert.Equal("b c d", Order(second));
    }

    [Fact]
    public async Task MovingARowNextToATitleThatsThereTwiceShowsWhatTheServerMadeOfIt()
    {
        _items = [_items[0], _items[1], _items[0]]; // an old playlist: "after a" could be either
        var page = await Opened();
        var made = _items = [_items[0], _items[0], _items[1]];

        page.MoveTo(page.Rows[2], 0);
        await page.PendingEdits;
        await page.CurrentLoad!;

        Assert.Equal(2, _f.Server.Calls.Count(c => c.StartsWith("GetPlaylistItems", StringComparison.Ordinal)));
        Assert.Equal(made.Select(i => i.Id), page.Rows.Select(r => r.Card.Item.Id));
    }

    [Fact]
    public async Task AReloadCorrectsAMarkChangedHereAndUndoneElsewhere()
    {
        var page = await Opened();
        await _f.Context.UserData.SetPlayedAsync(_items[0], true);
        Assert.True(page.Rows[0].Card.Played);

        await page.RetryCommand.ExecuteAsync(null); // the server still has it unwatched

        Assert.False(page.Rows[0].Card.Played);
    }

    [Fact]
    public async Task AnUndoThatOnlyGotHalfwayShowsTheItemWhereItIs()
    {
        var page = await Opened();
        var all = _items;
        page.Rows[0].RemoveCommand.Execute(null);
        await page.PendingEdits;
        _items = [.. all.Skip(1), all[0]]; // added at the end…
        _f.Server.Throws["MoveInPlaylistAsync"] = new HttpRequestException("down"); // …and then nothing

        _f.NoticeAction!();
        await page.PendingEdits;
        await page.CurrentLoad!;

        Assert.Equal("b c d a", Order(page));
    }

    [Fact]
    public async Task NoUndoIsOfferedOnceTheSessionIsOver()
    {
        var page = await Opened();
        var gate = Hold("RemoveFromPlaylistAsync");
        page.Rows[0].RemoveCommand.Execute(null);

        _shell.Close(); // another account or profile
        gate.SetResult();
        await page.PendingEdits;

        Assert.Null(_f.NoticeAction);
    }

    [Fact]
    public async Task DeletingWaitsForTheEditsUnderWay()
    {
        var page = await Opened();
        var gate = Hold("MoveInPlaylistAsync");
        page.MoveTo(page.Rows[0], 2);

        var deleting = page.DeleteCommand.ExecuteAsync(null);
        Assert.DoesNotContain("DeletePlaylistAsync(p1)", _f.Server.Calls);
        gate.SetResult();
        await deleting;

        Assert.Equal(["Deleted Marathon."], _f.Notices);
    }

    [Fact]
    public async Task StepsOfOneRowThatAreStillWaitingBecomeOneMove()
    {
        var page = await Opened();
        var gate = Hold("MoveInPlaylistAsync");
        var row = page.Rows[0];

        page.MoveTo(row, 1); // under way
        page.MoveTo(row, 2); // waits…
        page.MoveTo(row, 3); // …and this takes its place (Alt+↓ held down)
        gate.SetResult();
        await page.PendingEdits;

        Assert.Equal(["MoveInPlaylistAsync(p1, entry-a, entry-b)", "MoveInPlaylistAsync(p1, entry-a, entry-d)"], Edits);
        Assert.Equal("b c d a", Order(page));

        page.MoveTo(page.Rows[0], 1); // a later edit is its own
        await page.PendingEdits;
        Assert.Equal(3, Edits.Count);
    }

    // ---- Someone else's playlist ----

    [Fact]
    public async Task AReadOnlyPlaylistCantBeChanged()
    {
        _f.Server.CanEditPlaylist = _ => false;

        var page = await Opened();

        Assert.False(page.CanEdit);
        Assert.Null(page.Reorder);
        Assert.False(page.MoveTo(page.Rows[0], 1));
        page.Rows[0].RemoveCommand.Execute(null);
        Assert.Equal("a b c d", Order(page));
        Assert.Empty(Edits);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePageShowsWhatTheUserMayDo(bool canEdit)
    {
        _f.Server.CanEditPlaylist = _ => canEdit;
        var page = await Opened();
        var window = new Window { Width = 1100, Height = 700, Content = new PlaylistView { DataContext = page } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Button Named(string name) => window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
        Assert.Equal(canEdit, Named("RenameButton").IsVisible);
        Assert.True(Named("DeleteButton").IsVisible);
        var list = window.GetVisualDescendants().OfType<ReorderList>().Single();
        var grips = list.GetVisualDescendants().OfType<Control>().Where(c => c.Classes.Contains("grip")).ToList();
        Assert.Equal(4, grips.Count);
        Assert.All(grips, g => Assert.Equal(canEdit, g.IsVisible));

        var menu = list.GetVisualDescendants().OfType<Button>().First(b => b.ContextMenu is not null).ContextMenu!;
        menu.Open();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(canEdit, menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == "Remove from playlist").IsVisible);
        window.Close();
    }

    private async Task<(Window, ReorderList)> InWindow()
    {
        var page = await Opened();
        var window = new Window
        {
            Width = 1100, Height = 500, // the last rows are below the fold
            Content = new DockPanel { Children = { new Button { Content = "rail", [DockPanel.DockProperty] = Dock.Left }, new PlaylistView { DataContext = page } } },
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, window.GetVisualDescendants().OfType<ReorderList>().Single());
    }

    /// <summary>Presses the first row's grip and drags it past the third row's middle.</summary>
    private static void DragFirstToThird(Window window, ReorderList list)
    {
        Avalonia.Point Middle(int row)
        {
            var grip = list.ContainerFromIndex(row)!.GetVisualDescendants().OfType<Control>().Single(c => c.Classes.Contains("grip"));
            return grip.TranslatePoint(new Avalonia.Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), window)!.Value;
        }
        var to = Middle(2);
        window.MouseDown(Middle(0), MouseButton.Left);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, list.Landing);
    }

    [AvaloniaFact]
    public async Task DraggingARowByItsGripMovesItOnTheServer()
    {
        var (window, list) = await InWindow();
        var page = (PlaylistViewModel)_shell.Pages.Current!;

        DragFirstToThird(window, list);
        window.MouseUp(default, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        await page.PendingEdits;

        Assert.Equal("b c a d", Order(page));
        Assert.Equal(["MoveInPlaylistAsync(p1, entry-a, entry-c)"], Edits);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AReloadMidDragCancelsIt()
    {
        var (window, list) = await InWindow();
        var page = (PlaylistViewModel)_shell.Pages.Current!;
        DragFirstToThird(window, list);

        _items = [_items[1], _items[0]];
        await page.RetryCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(list.Landing);
        window.MouseUp(default, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("b a", Order(page));
        Assert.Empty(Edits);
        Assert.All(list.GetRealizedContainers(), r => Assert.DoesNotContain(":dragged", r.Classes));
        window.Close();
    }

    private static string? FocusedRow(Window window) =>
        window.FocusManager!.GetFocusedElement() is Button { DataContext: PlaylistRowViewModel row } b && b.Classes.Contains("card") ? row.Card.Item.Id : null;

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TabGoesFromRowToRow(bool afterAMove)
    {
        var (window, list) = await InWindow();
        List<string?> seen = [];
        if (afterAMove)
        {
            window.MouseMove(list.TranslatePoint(new Avalonia.Point(500, 60), window)!.Value);
            window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null); // b a c d, on a
        }
        else list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<Button>().First().Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();
        seen.Add(FocusedRow(window));
        while (seen.Count < (afterAMove ? 3 : 4))
        {
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            seen.Add(FocusedRow(window));
        }

        Assert.Equal(afterAMove ? ["a", "c", "d"] : ["a", "b", "c", "d"], seen);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ThePlayTriangleSitsInTheMiddleOfItsButton()
    {
        var (window, list) = await InWindow();
        var play = list.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("playOverlay"));
        var icon = play.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();

        var shape = icon.RenderedGeometry!.Bounds.Center;
        var at = icon.TranslatePoint(shape, play)!.Value;

        Assert.InRange(at.X, 24, 26.5); // a play triangle looks centred a touch to the right
        Assert.InRange(at.Y, 23.5, 24.5);
        window.Close();
    }

    // ---- Rename ----

    [Fact]
    public async Task RenameStartsFromTheNameAndShowsAtOnce()
    {
        var page = await Opened();
        _f.PromptAnswer = "Weekend";

        await page.RenameCommand.ExecuteAsync(null);

        Assert.Equal("Marathon", _f.PromptInitial);
        Assert.Contains("RenamePlaylistAsync(p1, Weekend)", _f.Server.Calls);
        Assert.Equal("Weekend", page.Title);
        Assert.True(page.CanDelete);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Marathon")]
    public async Task RenameCancelledOrUnchangedDoesNothing(string? answer)
    {
        var page = await Opened();
        _f.PromptAnswer = answer;

        await page.RenameCommand.ExecuteAsync(null);

        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("RenamePlaylist", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARefusedRenameKeepsTheNameAndNotifies()
    {
        var page = await Opened();
        _f.PromptAnswer = "Weekend";
        _f.Server.Throws["RenamePlaylistAsync"] = Refusal();

        await page.RenameCommand.ExecuteAsync(null);

        Assert.Equal("Marathon", page.Title);
        Assert.Equal(["Couldn't rename Marathon."], _f.Notices);
    }

    // ---- Delete ----

    [Fact]
    public async Task DeleteAsksThenGoesBackAndLeavesTheMenus()
    {
        var page = await Opened();
        Assert.Single(await _shell.Playlists.GetPlaylistsAsync());
        _f.Server.Playlists = [];

        await page.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(["Delete Marathon?"], _f.Confirms);
        Assert.Contains("DeletePlaylistAsync(p1)", _f.Server.Calls);
        Assert.IsType<HomeStandIn>(_shell.Pages.Current);
        Assert.Equal(["Deleted Marathon."], _f.Notices);
        Assert.Empty(await _shell.Playlists.GetPlaylistsAsync());
    }

    [Fact]
    public async Task DeleteCancelledDoesNothing()
    {
        var page = await Opened();
        _f.ConfirmAnswer = false;

        await page.DeleteCommand.ExecuteAsync(null);

        Assert.DoesNotContain(_f.Server.Calls, c => c.StartsWith("DeletePlaylist", StringComparison.Ordinal));
        Assert.Same(page, _shell.Pages.Current);
    }

    [Fact]
    public async Task ARefusedDeleteStaysOnThePage()
    {
        var page = await Opened();
        _f.Server.Throws["DeletePlaylistAsync"] = Refusal();

        await page.DeleteCommand.ExecuteAsync(null);

        Assert.Same(page, _shell.Pages.Current);
        Assert.Equal(["Couldn't delete Marathon."], _f.Notices);
    }

    [Fact]
    public async Task DeletingOneThatsAlreadyGoneCounts()
    {
        var page = await Opened();
        _f.Server.Throws["DeletePlaylistAsync"] = Refusal(HttpStatusCode.NotFound);

        await page.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(["Deleted Marathon."], _f.Notices);
        Assert.NotSame(page, _shell.Pages.Current);
    }

    // ---- The card and the grid ----

    [Fact]
    public async Task ThePlaylistCardOffersRenameAndDelete()
    {
        _f.Server.CanEditPlaylist = _ => false;
        var card = new MediaCardViewModel(Playlist, CardShape.Poster, _shell);
        Assert.True(card.CanRenamePlaylist && card.CanDeletePlaylist); // the owner's: no need to wait for the server

        await card.LoadPlaylistAccessAsync();
        Assert.False(card.CanRenamePlaylist);

        var movie = new MediaCardViewModel(ShellFixture.Item("m1"), CardShape.Poster, _shell);
        await movie.LoadPlaylistAccessAsync();
        Assert.False(movie.CanRenamePlaylist || movie.CanDeletePlaylist);
    }

    [Fact]
    public async Task TheGridReloadsAfterAChangeOnItsCardOrOnAPageOverIt()
    {
        _f.Server.LibraryPage = (_, _, _, _) => new([Playlist], 1);
        var library = new MediaLibrary("lib-p", "Playlists", LibraryKind.Playlists);
        var grid = new LibraryViewModel(library, _f.Context, _shell);
        _shell.Pages.Reset(grid);
        await grid.CurrentLoad!;
        int Loads() => _f.Server.Calls.Count(c => c.StartsWith("GetLibraryItemsAsync", StringComparison.Ordinal));
        Assert.Equal(1, Loads());

        await _shell.Playlists.DeleteAsync(Playlist);
        await grid.CurrentLoad!;
        Assert.Equal(2, Loads());

        _shell.Open(Playlist);
        await _shell.Pages.Current!.CurrentLoad!;
        await ((PlaylistViewModel)_shell.Pages.Current!).DeleteCommand.ExecuteAsync(null);
        await grid.CurrentLoad!;
        Assert.Same(grid, _shell.Pages.Current);
        Assert.Equal(3, Loads());
    }

    // ---- "Add to playlist" ----

    [Fact]
    public async Task TheMenuLeavesOutPlaylistsTheUserCantEdit()
    {
        _f.Server.Playlists = [Playlist, Playlist with { Id = "p2", Name = "Theirs" }];
        _f.Server.CanEditPlaylist = id => id == "p1";

        Assert.Equal(["Marathon"], (await _shell.Playlists.GetPlaylistsAsync()).Select(p => p.Name));
    }

    [Fact]
    public async Task TheMenuKeepsAPlaylistWhenTheServerDoesntSay()
    {
        _f.Server.Throws["CanEditPlaylistAsync"] = Refusal(HttpStatusCode.InternalServerError);

        Assert.Single(await _shell.Playlists.GetPlaylistsAsync());
    }

    [Fact]
    public async Task AddingToOneThatsGoneDropsItFromTheMenu()
    {
        await _shell.Playlists.GetPlaylistsAsync();
        _f.Server.Playlists = [];
        _f.Server.Throws["AddToPlaylistAsync"] = Refusal(HttpStatusCode.NotFound);

        await _shell.Playlists.AddAsync(Playlist, ShellFixture.Item("m1"));

        Assert.Empty(await _shell.Playlists.GetPlaylistsAsync());
    }
}
