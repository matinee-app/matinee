namespace Matinee.App.Features.Shell;

/// <summary>How a failed server call reads to the user. The wording stays with each screen; this only classifies.</summary>
public static class ServerErrors
{
    /// <summary>Connection failures and timeouts (HttpClient reports a timeout as a cancellation).</summary>
    public static bool IsUnreachable(Exception error) => error is HttpRequestException or TaskCanceledException or TimeoutException;

    /// <summary>Nothing to log: the work was called off, or the sign-in expired (login says so). A timeout, which HttpClient
    /// also reports as a cancellation, is worth logging.</summary>
    public static bool IsExpected(Exception error) =>
        error is Jellyfin.AuthExpiredException or OperationCanceledException { InnerException: not TimeoutException };

    /// <summary>A proxy's HTML page, a truncated body, a reply missing fields.</summary>
    public static bool IsUnexpectedReply(Exception error) => error is System.Text.Json.JsonException or InvalidDataException;
}
