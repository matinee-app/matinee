using System.Collections.ObjectModel;
using Matinee.Core;

namespace Matinee.App.Features.Shell;

/// <summary>"Part of: …" on a movie's or a show's page: the collections holding the item, filled after the page's own
/// load. A failure leaves the list empty; it never becomes the page's error.</summary>
public static class CollectionLinks
{
    /// <returns>False when the index couldn't be built (so a later Retry can rebuild it).</returns>
    public static async Task<bool> FillAsync(ShellContext context, string itemId, ObservableCollection<MediaItem> target,
        Action changed, CancellationToken ct)
    {
        try
        {
            var collections = await context.Collections.ContainingAsync(itemId, ct);
            target.Clear();
            foreach (var collection in collections) target.Add(collection);
            changed();
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            context.LogError?.Invoke("page", e);
            target.Clear(); // the links are extra: without them the page still works
            changed();
            return false;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
    }
}
