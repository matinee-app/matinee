using System.Collections.Concurrent;
using System.Net;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Features.Playlists;

public enum PlaylistChangeKind { Created, Renamed, Deleted, Contents }

/// <summary>A change made in this session, for the pages showing playlists. <paramref name="Name"/>: a rename's new
/// name.</summary>
public sealed record PlaylistChange(string Id, PlaylistChangeKind Kind, string? Name = null);

/// <summary>How a playlist call ended. <see cref="Refused"/>: the server answered, but didn't do it, so what it has may
/// differ from what's on screen; <see cref="NoAnswer"/>: it couldn't be reached, or the session has expired.</summary>
public enum PlaylistOutcome { Done, Refused, NoAnswer }

/// <summary>What cards and pages do with whole playlists: the "Add to playlist" list (the user's video playlists they may
/// edit, asked for once, kept until <see cref="Clear"/> or a change), adding, making, renaming and deleting. Failures
/// become notices; what was done is raised as <see cref="Changed"/>.</summary>
public sealed class PlaylistActions(ShellContext context)
{
    private Task<IReadOnlyList<MediaItem>>? _playlists;
    private readonly ConcurrentDictionary<string, bool> _canEdit = new();

    private readonly Dictionary<string, Task> _edits = [];

    public event Action<PlaylistChange>? Changed;

    /// <summary>The session is over: nothing it still finishes may offer an Undo in the next one.</summary>
    public bool IsClosed { get; private set; }

    public void Close() => IsClosed = true;

    /// <summary>The edits of a playlist's entries still on their way; never faults. Kept here, not on the page, so a page
    /// opened right after leaving one waits for what that one was doing.</summary>
    public Task PendingEdits(string playlistId) => _edits.GetValueOrDefault(playlistId, Task.CompletedTask);

    /// <summary>Runs <paramref name="edit"/>, which mustn't throw, once the playlist's earlier edits are done.</summary>
    internal async Task QueueEditAsync(string playlistId, Func<Task> edit)
    {
        var before = PendingEdits(playlistId);
        var done = new TaskCompletionSource();
        _edits[playlistId] = done.Task;
        try
        {
            await before;
            await edit();
        }
        finally
        {
            done.SetResult();
        }
    }

    /// <summary>The playlists the user may add to, by name. A failed load isn't kept, so the next menu asks again.</summary>
    public async Task<IReadOnlyList<MediaItem>> GetPlaylistsAsync()
    {
        var load = _playlists ??= LoadAsync();
        try
        {
            return await load;
        }
        catch (Exception e)
        {
            if (_playlists == load) _playlists = null;
            context.LogError?.Invoke("playlists", e); // the card's menu can't show it
            throw;
        }
    }

    private async Task<IReadOnlyList<MediaItem>> LoadAsync()
    {
        var all = await context.Server.GetPlaylistsAsync(CancellationToken.None);
        var editable = await Task.WhenAll(all.Select(p => CanEditAsync(p.Id)));
        return [.. all.Where((_, i) => editable[i])];
    }

    /// <summary>Whether the user may change a playlist. When the server doesn't say, yes: a change it then refuses gets a
    /// notice.</summary>
    public async Task<bool> CanEditAsync(string playlistId)
    {
        if (_canEdit.TryGetValue(playlistId, out var known)) return known;
        try
        {
            return _canEdit[playlistId] = await context.Server.CanEditPlaylistAsync(playlistId, CancellationToken.None);
        }
        catch (Exception e)
        {
            context.LogError?.Invoke("playlists", e);
            return true; // an expired session reaches the guard through the page's own call
        }
    }

    /// <summary>Forget the list and who may edit what (Refresh, a change made here, or a refusal).</summary>
    public void Clear()
    {
        _playlists = null;
        _canEdit.Clear();
    }

    /// <summary>Sends the item as is: a show or season goes to the server, which decides what it stores.</summary>
    public async Task AddAsync(MediaItem playlist, MediaItem item)
    {
        var added = await TryAsync(() => context.Server.AddToPlaylistAsync(playlist.Id, [item.Id], CancellationToken.None),
            $"Couldn't add to {playlist.Name}.");
        if (added != PlaylistOutcome.Done) return;
        context.Notify($"Added to {playlist.Name}.");
        Raise(new(playlist.Id, PlaylistChangeKind.Contents));
    }

    public async Task CreateWithAsync(MediaItem item)
    {
        if (context.Prompt is not { } prompt || await prompt("New playlist", "Name", "Create", "") is not { Length: > 0 } name) return;
        var id = "";
        var created = await TryAsync(async () => id = await context.Server.CreatePlaylistAsync(name, [item.Id], CancellationToken.None),
            "Couldn't create the playlist.");
        if (created != PlaylistOutcome.Done) return;
        Clear();
        context.Notify($"Created {name}.");
        Raise(new(id, PlaylistChangeKind.Created));
    }

    /// <summary>Asks for a new name, starting from the current one.</summary>
    public async Task RenameAsync(MediaItem playlist)
    {
        if (context.Prompt is not { } prompt
            || await prompt("Rename playlist", "Name", "Rename", playlist.Name) is not { Length: > 0 } name
            || name == playlist.Name) return;
        var renamed = await TryAsync(() => context.Server.RenamePlaylistAsync(playlist.Id, name, CancellationToken.None),
            $"Couldn't rename {playlist.Name}.");
        if (renamed != PlaylistOutcome.Done) return;
        Clear();
        Raise(new(playlist.Id, PlaylistChangeKind.Renamed, name));
    }

    /// <summary>Asks first. One that's gone already counts as deleted.</summary>
    public async Task DeleteAsync(MediaItem playlist)
    {
        if (context.Confirm is not { } confirm || !await confirm($"Delete {playlist.Name}?",
                "The playlist is deleted from the server. The movies and episodes in it stay in your library.", "Delete")) return;
        await PendingEdits(playlist.Id); // or they'd fail on a playlist that's gone
        var deleted = await TryAsync(async () =>
        {
            try
            {
                await context.Server.DeletePlaylistAsync(playlist.Id, CancellationToken.None);
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
            }
        }, $"Couldn't delete {playlist.Name}.");
        if (deleted != PlaylistOutcome.Done) return;
        Clear();
        context.Notify($"Deleted {playlist.Name}.");
        Raise(new(playlist.Id, PlaylistChangeKind.Deleted));
    }

    internal void Raise(PlaylistChange change) => Changed?.Invoke(change);

    /// <summary>Runs a playlist call. An answer with a status code (a playlist deleted meanwhile, a refusal) reads as
    /// <paramref name="failed"/>; no answer at all as the server being out of reach. An expired session goes through the
    /// guard.</summary>
    internal async Task<PlaylistOutcome> TryAsync(Func<Task> action, string failed)
    {
        var outcome = PlaylistOutcome.NoAnswer;
        await context.Guard.RunAsync(async () =>
        {
            try
            {
                await action();
                outcome = PlaylistOutcome.Done;
            }
            catch (Exception e) when (e is HttpRequestException { StatusCode: not null } || ServerErrors.IsUnexpectedReply(e))
            {
                context.LogError?.Invoke("playlists", e);
                outcome = PlaylistOutcome.Refused;
                Clear(); // the playlist may be gone, or no longer the user's to edit
                context.Notify(failed);
            }
            catch (Exception e) when (ServerErrors.IsUnreachable(e) || e is IOException) // IOException: cut off mid-reply
            {
                context.LogError?.Invoke("playlists", e);
                context.Notify($"Can't reach {context.ServerName}.");
            }
        });
        return outcome;
    }
}
