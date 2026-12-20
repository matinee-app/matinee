using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Features.Playlists;

/// <summary>"Add to playlist" for cards: the user's video playlists (asked for once, kept until <see cref="Clear"/> or
/// a new playlist), adding an item to one, and making a new one with the item in it. Failures become notices.</summary>
public sealed class PlaylistActions(ShellContext context)
{
    private Task<IReadOnlyList<MediaItem>>? _playlists;

    /// <summary>The playlists by name. A failed load isn't kept, so the next menu asks again.</summary>
    public async Task<IReadOnlyList<MediaItem>> GetPlaylistsAsync()
    {
        var load = _playlists ??= context.Server.GetPlaylistsAsync(CancellationToken.None);
        try
        {
            return await load;
        }
        catch
        {
            if (_playlists == load) _playlists = null;
            throw;
        }
    }

    /// <summary>Forget the list (Refresh, or after a playlist was made here).</summary>
    public void Clear() => _playlists = null;

    /// <summary>Sends the item as is: a show or season goes to the server, which decides what it stores.</summary>
    public Task AddAsync(MediaItem playlist, MediaItem item) => RunAsync(async () =>
    {
        await context.Server.AddToPlaylistAsync(playlist.Id, [item.Id], CancellationToken.None);
        context.Notify($"Added to {playlist.Name}.");
    }, $"Couldn't add to {playlist.Name}.");

    public Task CreateWithAsync(MediaItem item) => RunAsync(async () =>
    {
        if (context.Prompt is not { } prompt || await prompt("New playlist", "Name", "Create") is not { Length: > 0 } name) return;
        await context.Server.CreatePlaylistAsync(name, [item.Id], CancellationToken.None);
        Clear();
        context.Notify($"Created {name}.");
    }, "Couldn't create the playlist.");

    /// <summary>An answer with a status code (a playlist deleted meanwhile, a refusal) reads as <paramref name="failed"/>;
    /// no answer at all as the server being out of reach. An expired session goes through the guard.</summary>
    private Task RunAsync(Func<Task> action, string failed) => context.Guard.RunAsync(async () =>
    {
        try
        {
            await action();
        }
        catch (HttpRequestException e) when (e.StatusCode is not null)
        {
            context.Notify(failed);
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            context.Notify($"Can't reach {context.ServerName}.");
        }
        catch (Exception e) when (ServerErrors.IsUnexpectedReply(e))
        {
            context.Notify(failed);
        }
    });
}
