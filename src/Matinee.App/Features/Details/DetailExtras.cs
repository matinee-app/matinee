using System.Collections.ObjectModel;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Details;

/// <summary>What the movie, episode and series pages share under the overview: the cast and crew row, the Trailer
/// button and the "More like this" row.</summary>
internal static class DetailExtras
{
    /// <summary>How many similar titles the row asks for.</summary>
    internal const int SimilarLimit = 12;

    /// <summary>Replaces <paramref name="row"/> with the item's cast, then directors and writers; true if there are any.</summary>
    public static bool FillPeople(ObservableCollection<PersonCardViewModel> row, MediaItemDetails details, Action<Person> open)
    {
        row.Clear();
        foreach (var person in details.People) row.Add(new PersonCardViewModel(person, open));
        return row.Count > 0;
    }

    /// <summary>A local trailer to play, or a web one to open.</summary>
    public static bool HasTrailer(MediaItemDetails details) => details.LocalTrailerCount > 0 || details.RemoteTrailers.Count > 0;

    /// <summary>Titles like <paramref name="itemId"/>, or null when the fetch failed. The row is extra, so any failure
    /// but cancelling or an expired login (which still reaches the session guard) just hides it.</summary>
    public static async Task<IReadOnlyList<MediaItem>?> FetchSimilarAsync(IMediaServer server, string itemId, CancellationToken ct,
        Action<string, Exception>? logError = null)
    {
        try
        {
            return await server.GetSimilarAsync(itemId, SimilarLimit, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is not Jellyfin.AuthExpiredException)
        {
            logError?.Invoke("page", e);
            return null;
        }
    }

    /// <summary>Replaces <paramref name="row"/> with <paramref name="items"/> as posters (none after a failed fetch);
    /// true if there are any.</summary>
    public static bool ShowSimilar(ObservableCollection<MediaCardViewModel> row, IReadOnlyList<MediaItem>? items, ICardActions actions)
    {
        row.Clear();
        foreach (var item in items ?? []) row.Add(new MediaCardViewModel(item, CardShape.Poster, actions));
        return row.Count > 0;
    }

    /// <summary>The first local trailer, played from the start in the player; with none (or none left on the server),
    /// the first web trailer in the browser. Trailers are only asked for here, on the click. Problems become notices.</summary>
    public static async Task PlayTrailerAsync(ShellContext context, MediaItemDetails details, CancellationToken lifetime)
    {
        try
        {
            if (details.LocalTrailerCount > 0)
            {
                var trailers = await context.Server.GetLocalTrailersAsync(details.Item.Id, lifetime);
                if (trailers.Count > 0)
                {
                    var request = await context.Planner.PlanAsync(trailers[0], ResumeChoice.StartOver, lifetime);
                    await context.Launcher.LaunchAsync(request, lifetime);
                    return;
                }
            }
            if (details.RemoteTrailers.Count > 0)
            {
                if (context.OpenUrl?.Invoke(details.RemoteTrailers[0]) != true)
                    context.Notify("Couldn't open the trailer in your browser.");
                return;
            }
            context.Notify("The trailer is no longer on the server.");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            // The page closed while the server answered.
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            context.LogError?.Invoke("playback", e);
            context.Notify($"Can't reach {context.ServerName}.");
        }
        catch (InvalidDataException e)
        {
            context.LogError?.Invoke("playback", e);
            context.Notify("The trailer has no playable file.");
        }
        catch (System.Text.Json.JsonException e)
        {
            context.LogError?.Invoke("playback", e);
            context.Notify("Couldn't play the trailer: the server sent an unexpected reply.");
        }
    }
}
