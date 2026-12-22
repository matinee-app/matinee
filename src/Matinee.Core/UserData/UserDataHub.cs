namespace Matinee.Core.UserData;

/// <summary>A watched or favorite change for one item. Null means that flag didn't change.</summary>
public sealed record UserDataChange(string ItemId, bool? Played, bool? IsFavorite)
{
    /// <summary><paramref name="items"/> as they are after this change. A season or show marked watched marks every
    /// episode in it (the server does the same), and a show its seasons; a favorite is the item's own.</summary>
    public IReadOnlyList<MediaItem> ApplyTo(IReadOnlyList<MediaItem> items) => [.. items.Select(item =>
        item.Id == ItemId ? item with { Played = Played ?? item.Played, IsFavorite = IsFavorite ?? item.IsFavorite }
        : Played is { } played && (item.SeasonId == ItemId || item.SeriesId == ItemId) ? item with { Played = played }
        : item)];
}

/// <summary>
/// Marks items watched or favorite and tells every open page. The change is announced before the server replies, so the
/// UI updates at once; if the call fails, the old value is announced and the error rethrown. The item passed in carries
/// the state the caller shows now (the value to go back to). Raise from the UI thread: handlers run on the caller's thread.
/// </summary>
public sealed class UserDataHub(IMediaServer server)
{
    private long _version, _invalidations;

    public event Action<UserDataChange>? Changed;

    /// <summary>Counts every announced change, reverts included, and every <see cref="Invalidate"/>, so a page can tell
    /// it went stale.</summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>Counts only the calls of <see cref="Invalidate"/>, for what follows the announced changes itself.</summary>
    public long Invalidations => Interlocked.Read(ref _invalidations);

    /// <summary>The watched state on the server may have changed without an announcement (something was played): what
    /// pages loaded before is stale.</summary>
    public void Invalidate()
    {
        Interlocked.Increment(ref _invalidations);
        Interlocked.Increment(ref _version);
    }

    public Task SetPlayedAsync(MediaItem item, bool played) => ApplyAsync(
        item, new UserDataChange(item.Id, played, null), new UserDataChange(item.Id, item.Played, null),
        () => server.SetPlayedAsync(item.Id, played, CancellationToken.None));

    /// <summary>Marks several items ("Mark watched up to here"): all are announced at once, then the server is called
    /// one item at a time (no batch endpoint, and a small server shouldn't get them all at once). If a call fails, that
    /// item and the ones after it are put back and the error rethrown; the ones before it stay done.</summary>
    public async Task SetPlayedAsync(IReadOnlyList<MediaItem> items, bool played)
    {
        foreach (var item in items) Announce(new UserDataChange(item.Id, played, null));
        for (var i = 0; i < items.Count; i++)
        {
            try
            {
                await server.SetPlayedAsync(items[i].Id, played, CancellationToken.None);
            }
            catch
            {
                for (var j = i; j < items.Count; j++) Announce(new UserDataChange(items[j].Id, items[j].Played, null));
                throw;
            }
        }
    }

    public Task SetFavoriteAsync(MediaItem item, bool favorite) => ApplyAsync(
        item, new UserDataChange(item.Id, null, favorite), new UserDataChange(item.Id, null, item.IsFavorite),
        () => server.SetFavoriteAsync(item.Id, favorite, CancellationToken.None));

    private async Task ApplyAsync(MediaItem item, UserDataChange change, UserDataChange revert, Func<Task> call)
    {
        Announce(change);
        try
        {
            await call();
        }
        catch
        {
            Announce(revert);
            // Putting back one flag can't tell which of its episodes were watched before.
            if (change.Played is not null && item.Kind is MediaItemKind.Season or MediaItemKind.Series) Invalidate();
            throw;
        }
    }

    private void Announce(UserDataChange change)
    {
        Interlocked.Increment(ref _version);
        Changed?.Invoke(change);
    }
}
