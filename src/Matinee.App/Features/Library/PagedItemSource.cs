using Matinee.Core;
using Matinee.App.Diagnostics;

namespace Matinee.App.Features.Library;

/// <summary>
/// A server-paged item list for virtualized grids. Only the pages a visible row asks for are fetched, each at most
/// once at a time; a failed page is retried on its next access, but no sooner than 2 s later (so a scroll over a
/// dead connection doesn't hammer the Pi).
/// </summary>
public sealed class PagedItemSource(
    Func<int, int, CancellationToken, Task<PagedResult<MediaItem>>> fetch,
    int pageSize = 100,
    TimeProvider? time = null)
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly Dictionary<int, IReadOnlyList<MediaItem>> _pages = [];
    private readonly HashSet<int> _loading = [];
    private readonly Dictionary<int, DateTimeOffset> _failedAt = [];
    private CancellationToken _ct;

    public int Count { get; private set; }

    public int PageSize => pageSize;

    /// <summary>(start index, count) of a page that just arrived. Raised on the fetch's thread.</summary>
    public event Action<int, int>? RangeLoaded;

    /// <summary>(page index, error) of a page that failed. Raised on the fetch's thread.</summary>
    public event Action<int, Exception>? PageFailed;

    /// <summary>Loads the first page and the total count. Later page loads use <paramref name="ct"/> too.</summary>
    public async Task InitializeAsync(CancellationToken ct)
    {
        _ct = ct;
        var first = await fetch(0, pageSize, ct).ConfigureAwait(false);
        lock (_gate)
        {
            _pages[0] = first.Items;
            Count = first.TotalCount;
        }
    }

    /// <summary>The item if its page is already here, else null; unlike <see cref="Get"/> it starts no load.</summary>
    public MediaItem? Cached(int index)
    {
        if (index < 0 || index >= Count) return null;
        var page = index / pageSize;
        lock (_gate)
            return _pages.TryGetValue(page, out var items) && index - page * pageSize < items.Count ? items[index - page * pageSize] : null;
    }

    /// <summary>The item, or null while its page loads (the first access starts the load) or when out of range.</summary>
    public MediaItem? Get(int index)
    {
        if (index < 0 || index >= Count) return null;
        var page = index / pageSize;
        lock (_gate)
        {
            if (_pages.TryGetValue(page, out var items))
                return index - page * pageSize < items.Count ? items[index - page * pageSize] : null;
            if (_loading.Contains(page)) return null;
            if (_failedAt.TryGetValue(page, out var failed) && _time.GetUtcNow() - failed < RetryDelay) return null;
            _loading.Add(page);
        }
        LoadPageAsync(page).Forget();
        return null;
    }

    private async Task LoadPageAsync(int page)
    {
        try
        {
            var result = await fetch(page * pageSize, pageSize, _ct).ConfigureAwait(false);
            lock (_gate)
            {
                _pages[page] = result.Items;
                _failedAt.Remove(page);
                _loading.Remove(page);
            }
            RangeLoaded?.Invoke(page * pageSize, result.Items.Count);
        }
        catch (Exception e) when (!_ct.IsCancellationRequested)
        {
            lock (_gate)
            {
                _failedAt[page] = _time.GetUtcNow();
                _loading.Remove(page);
            }
            PageFailed?.Invoke(page, e);
        }
        catch (OperationCanceledException)
        {
            lock (_gate) _loading.Remove(page);
        }
    }
}
