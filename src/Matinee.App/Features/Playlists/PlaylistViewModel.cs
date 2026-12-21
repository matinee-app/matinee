using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Controls;
using Matinee.App.Diagnostics;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Shell;
using Matinee.App.Formatting;
using Matinee.Core;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Playlists;

/// <summary>A playlist's movies, episodes and videos in the playlist's own order, with Play all and Shuffle. A user who may
/// edit it can reorder and remove rows; both show at once, and the server is told one change at a time. When it can't
/// be told, the page goes back to the last order the server confirmed.</summary>
public sealed partial class PlaylistViewModel : ServerPageViewModel, IReorderSource
{
    private readonly ShellViewModel _shell;
    private readonly PlaylistActions _actions;
    private int _generation;

    private int _editBatch; // a failed edit starts a new batch; those waiting behind it are dropped
    private IReadOnlyList<PlaylistRowViewModel> _confirmed = [];
    private WaitingMove? _waitingMove; // the newest edit, when it's a move that hasn't started

    public PlaylistViewModel(MediaItem playlist, ShellContext context, ShellViewModel shell) : base(context)
    {
        Playlist = playlist;
        _shell = shell;
        _actions = shell.Playlists;
        _actions.Changed += OnPlaylistChanged;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(CanDelete))]
    public partial MediaItem Playlist { get; private set; }

    public string Title => Playlist.Name;

    public ObservableCollection<PlaylistRowViewModel> Rows { get; } = [];

    protected override IEnumerable<MediaCardViewModel> Cards => Rows.Select(r => r.Card);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPlayAll))]
    public partial bool HasItems { get; private set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>Play all and Shuffle show once there is something to play.</summary>
    public bool CanPlayAll => HasItems;

    /// <summary>The user may reorder, remove and rename. Known once the server has said so.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Reorder))]
    public partial bool CanEdit { get; private set; }

    /// <summary>The list has loaded: false behind an error.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDelete))]
    public partial bool IsLoaded { get; private set; }

    public bool CanDelete => IsLoaded && Playlist.CanDelete;

    /// <summary>What the list reorders through; null when it can't be reordered.</summary>
    public IReorderSource? Reorder => CanEdit ? this : null;

    public const string EmptyMessage = "This playlist is empty.";

    /// <summary>The edits on their way (tests await them).</summary>
    internal Task PendingEdits => _actions.PendingEdits(Playlist.Id);

    protected override async Task LoadAsync(CancellationToken ct)
    {
        var generation = ++_generation;
        var canEdit = _actions.CanEditAsync(Playlist.Id); // alongside the list; never faults
        IReadOnlyList<PlaylistEntry> entries;
        Task edits;
        try
        {
            do
            {
                edits = PendingEdits;
                await edits;
                entries = await Server.GetPlaylistItemsAsync(Playlist.Id, ct);
            }
            while (edits != PendingEdits && generation == _generation); // edited meanwhile: this answer may predate that
        }
        catch (Exception e) when (generation == _generation)
        {
            if (e is HttpRequestException { StatusCode: HttpStatusCode.NotFound }) _actions.Clear(); // gone from the card menus too
            Show([], failed: true); // the error replaces the list: Play all must not play what may no longer be there
            _confirmed = [];
            throw;
        }
        if (generation != _generation) return; // a newer load has taken over
        Show(RowsFor(entries));
        _confirmed = [.. Rows];
        var editable = await canEdit;
        if (generation == _generation) CanEdit = editable;
    }

    /// <summary>A row for every entry, keeping the ones on screen that haven't changed.</summary>
    private List<PlaylistRowViewModel> RowsFor(IReadOnlyList<PlaylistEntry> entries)
    {
        var shown = Rows.ToDictionary(r => r.Key);
        var seen = new Dictionary<string, int>();
        var rows = new List<PlaylistRowViewModel>();
        foreach (var entry in entries)
        {
            var times = seen[entry.Id] = seen.GetValueOrDefault(entry.Id) + 1;
            var key = times == 1 ? entry.Id : $"{entry.Id}#{times}";
            if (shown.TryGetValue(key, out var row) && row.Entry == entry
                && row.Card.Played == entry.Item.Played && row.Card.IsFavorite == entry.Item.IsFavorite) // changed here, undone elsewhere
            {
                rows.Add(row);
                continue;
            }
            var item = entry.Item;
            var episode = item.Kind == MediaItemKind.Episode;
            rows.Add(new PlaylistRowViewModel(entry, key, new MediaCardViewModel(item, CardShape.Landscape, _shell,
                subtitle: episode ? Labels.CodeAndName(item) : "",
                title: episode ? item.SeriesName ?? item.Name : item.Name), this));
        }
        return rows;
    }

    /// <summary>Makes <see cref="Rows"/> equal <paramref name="rows"/>, touching only what differs so the list stays
    /// where it's scrolled.</summary>
    /// <param name="failed">The load failed: no rows, and the error (not the empty text) says why.</param>
    private void Show(IReadOnlyList<PlaylistRowViewModel> rows, bool failed = false)
    {
        var wanted = rows.ToHashSet();
        for (var i = Rows.Count - 1; i >= 0; i--)
            if (!wanted.Contains(Rows[i])) Rows.RemoveAt(i);
        for (var i = 0; i < rows.Count; i++)
        {
            if (i < Rows.Count && Rows[i] == rows[i]) continue;
            var at = Rows.IndexOf(rows[i]);
            if (at < 0) Rows.Insert(i, rows[i]);
            else Rows.Move(at, i);
        }
        RowsChanged(failed);
    }

    private void RowsChanged(bool failed = false)
    {
        for (var i = 0; i < Rows.Count; i++) Rows[i].Number = i + 1;
        HasItems = Rows.Count > 0;
        IsEmpty = Rows.Count == 0 && !failed;
        IsLoaded = !failed;
        if (failed) CanEdit = false;
    }

    /// <summary>A playlist deleted in another app answers 404: say so, not that the server is out of reach.</summary>
    protected override string DescribeError(Exception error) =>
        error is HttpRequestException { StatusCode: HttpStatusCode.NotFound }
            ? "This playlist is no longer on the server."
            : base.DescribeError(error);

    // ---- Reorder and remove ----

    string IReorderSource.KeyOf(object row) => ((PlaylistRowViewModel)row).Key;

    bool IReorderSource.MoveTo(object row, int index) => MoveTo((PlaylistRowViewModel)row, index);

    /// <summary>The server is told which entry the row now follows, not its place: the playlist can hold music this page
    /// doesn't show.</summary>
    internal bool MoveTo(PlaylistRowViewModel row, int index)
    {
        var at = Rows.IndexOf(row);
        if (!CanEdit || at < 0 || at == index || index < 0 || index >= Rows.Count) return false;
        Rows.Move(at, index);
        RowsChanged();
        // Steps of the same row that are still waiting (Alt+↓ held down) become one move.
        var waiting = _waitingMove is { Started: false } last && last.Row == row;
        var move = waiting ? _waitingMove! : _waitingMove = new WaitingMove(row);
        move.After = index == 0 ? null : Rows[index - 1].Entry.Id;
        move.Rows = [.. Rows];
        if (!waiting)
        {
            Edit(() =>
            {
                move.Started = true;
                return Server.MoveInPlaylistAsync(Playlist.Id, row.Entry.Id, move.After, CancellationToken.None);
            }, () => move.Rows, $"Couldn't move {row.Entry.Item.Name}.", () =>
            {
                // An old playlist's title that's there twice: the server can't tell which of the two is meant.
                if (IsTwice(row.Entry.Id) || (move.After is { } after && IsTwice(after))) ReloadAsync().Forget();
            });
        }
        return true;

        bool IsTwice(string entryId) => Rows.Count(r => r.Entry.Id == entryId) > 1;
    }

    private sealed class WaitingMove(PlaylistRowViewModel row)
    {
        public PlaylistRowViewModel Row { get; } = row;
        public bool Started { get; set; }
        public string? After { get; set; }
        public IReadOnlyList<PlaylistRowViewModel> Rows { get; set; } = [];
    }

    /// <summary>Takes the row out at once; the notice then has an Undo. An old playlist's second copy of the title goes
    /// too when both share an entry id, as it does on the server.</summary>
    internal void Remove(PlaylistRowViewModel row)
    {
        var at = Rows.IndexOf(row);
        if (!CanEdit || at < 0) return;
        var (entry, name) = (row.Entry, row.Entry.Item.Name);
        List<string> above = [.. Rows.Take(at).Select(r => r.Entry.Id).Where(id => id != entry.Id).Reverse()];
        for (var i = Rows.Count - 1; i >= 0; i--)
            if (Rows[i].Entry.Id == entry.Id) Rows.RemoveAt(i);
        RowsChanged();
        _waitingMove = null;
        IReadOnlyList<PlaylistRowViewModel> left = [.. Rows];
        Edit(() => Server.RemoveFromPlaylistAsync(Playlist.Id, entry.Id, CancellationToken.None), () => left, $"Couldn't remove {name}.",
            () =>
            {
                if (!_actions.IsClosed) Context.NotifyAction?.Invoke($"Removed {name}.", "Undo", () => PutBack(entry.Item, above));
            });
    }

    /// <summary>Undo: Jellyfin adds the item at the end, then it moves after the nearest entry that was above it and is
    /// still there. Works after this page has closed too: whichever page shows the playlist then reloads.</summary>
    /// <param name="above">The entries that were above it, nearest first.</param>
    private void PutBack(MediaItem item, List<string> above)
    {
        _waitingMove = null;
        Edit(async () =>
        {
            await Server.AddToPlaylistAsync(Playlist.Id, [item.Id], CancellationToken.None);
            // From here on it's in the playlist, wherever it ends up; the pages reload once this edit is over.
            _actions.Raise(new(Playlist.Id, PlaylistChangeKind.Contents));
            var entries = await Server.GetPlaylistItemsAsync(Playlist.Id, CancellationToken.None);
            var added = entries.LastOrDefault(e => e.Item.Id == item.Id) ?? throw new InvalidDataException("The item wasn't added.");
            var after = above.FirstOrDefault(id => entries.Any(e => e.Id == id));
            await Server.MoveInPlaylistAsync(Playlist.Id, added.Id, after, CancellationToken.None);
        }, () => _confirmed, $"Couldn't put {item.Name} back.");
    }

    /// <summary>Queues an edit <see cref="Rows"/> already shows.</summary>
    /// <param name="after">The rows once the server has done it.</param>
    private void Edit(Func<Task> call, Func<IReadOnlyList<PlaylistRowViewModel>> after, string failed, Action? done = null)
    {
        var batch = _editBatch;
        _actions.QueueEditAsync(Playlist.Id, async () =>
        {
            if (batch != _editBatch) return; // one before it failed, and the page went back
            var outcome = PlaylistOutcome.NoAnswer;
            try
            {
                outcome = await _actions.TryAsync(call, failed);
                if (outcome == PlaylistOutcome.Done)
                {
                    _confirmed = after();
                    done?.Invoke();
                    return;
                }
            }
            catch (Exception e)
            {
                Diagnostics.TaskExtensions.Report(e); // a bug: said and logged as any other, without stopping the edits after this one
            }
            _editBatch++;
            _waitingMove = null;
            if (IsLoaded) Show(_confirmed);
            // The server has something else than this page thought: show that. (Out of reach, there's nothing to ask.)
            if (outcome == PlaylistOutcome.Refused) ReloadAsync().Forget();
        }).Forget();
    }

    // ---- The playlist itself ----

    [RelayCommand]
    private Task RenameAsync() => _actions.RenameAsync(Playlist);

    [RelayCommand]
    private Task DeleteAsync() => _actions.DeleteAsync(Playlist);

    private void OnPlaylistChanged(PlaylistChange change)
    {
        if (change.Id != Playlist.Id || IsClosed) return;
        if (change is { Kind: PlaylistChangeKind.Renamed, Name: { } name }) Playlist = Playlist with { Name = name };
        else if (change.Kind != PlaylistChangeKind.Deleted || _shell.Pages.Current != this || !_shell.TryGoBack())
            ReloadAsync().Forget(); // deleted under another page: the reload says it's gone
    }

    protected override void OnPageClosed() => _actions.Changed -= OnPlaylistChanged;

    // ---- Playing ----

    private PlayQueue Queue(bool shuffle) => PlayQueue.Of([.. Rows.Select(r => r.Entry.Item)], shuffle);

    /// <summary>The list as shown, from the first item (resumed if it was left part-way, as every Play all is).</summary>
    [RelayCommand]
    private Task PlayAllAsync() => _shell.PlayQueueAsync(_ => Task.FromResult(Queue(shuffle: false)));

    [RelayCommand]
    private Task ShuffleAsync() => _shell.PlayQueueAsync(_ => Task.FromResult(Queue(shuffle: true)));
}
