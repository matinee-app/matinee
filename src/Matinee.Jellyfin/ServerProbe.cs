using System.Text.Json;
using Matinee.Jellyfin.Dto;

namespace Matinee.Jellyfin;

public sealed record PublicServerInfo(Uri ServerUri, string ServerName, Version Version, bool QuickConnectEnabled, string? ServerId = null);

public enum ProbeFailure { InvalidAddress, Unreachable, NotJellyfin, UnsupportedVersion }

public sealed class ServerProbeException(ProbeFailure reason, string message) : Exception(message)
{
    public ProbeFailure Reason { get; } = reason;
}

/// <summary>Turns what the user typed into a reachable, supported Jellyfin server before asking for credentials.</summary>
public sealed class ServerProbe(HttpClient http, JellyfinClientInfo client)
{
    private const int DefaultJellyfinPort = 8096;
    private static readonly Version MinimumVersion = new(10, 10, 0);
    private static readonly TimeSpan CandidateTimeout = TimeSpan.FromSeconds(5);

    public async Task<PublicServerInfo> ProbeAsync(string input, CancellationToken ct)
    {
        Uri typed;
        try
        {
            typed = ServerAddress.Normalize(input);
        }
        catch (FormatException e)
        {
            throw new ServerProbeException(ProbeFailure.InvalidAddress, e.Message);
        }

        var answeredButNotJellyfin = false;
        foreach (var candidate in Candidates(input, typed))
        {
            var (info, notJellyfin) = await TryCandidateAsync(candidate, ct).ConfigureAwait(false);
            if (info is not null) return info with { QuickConnectEnabled = await QuickConnectEnabledAsync(candidate, ct).ConfigureAwait(false) };
            answeredButNotJellyfin |= notJellyfin;
        }

        throw answeredButNotJellyfin
            ? new ServerProbeException(ProbeFailure.NotJellyfin, "That address answered, but it isn't a Jellyfin server.")
            : new ServerProbeException(ProbeFailure.Unreachable, "Can't reach that server.");
    }

    /// <summary>The address as typed; and when the user typed neither a scheme nor a port, Jellyfin's default port too.</summary>
    private static IEnumerable<Uri> Candidates(string input, Uri typed)
    {
        yield return typed;
        var text = input.Trim();
        var hasScheme = text.Contains("://", StringComparison.Ordinal);
        var hasPort = !hasScheme && Uri.TryCreate("http://" + text, UriKind.Absolute, out var parsed) && !parsed.IsDefaultPort;
        if (!hasScheme && !hasPort && typed.Port != DefaultJellyfinPort)
            yield return new UriBuilder(typed) { Port = DefaultJellyfinPort }.Uri;
    }

    /// <returns>The server info, or null plus whether something answered that isn't a (supported) Jellyfin.</returns>
    private async Task<(PublicServerInfo? Info, bool NotJellyfin)> TryCandidateAsync(Uri server, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(CandidateTimeout);
        PublicSystemInfoDto dto;
        try
        {
            using var request = JellyfinHttp.Request(HttpMethod.Get, server, "System/Info/Public", client, null);
            dto = await JellyfinHttp.SendAsync(http, request, JellyfinJsonContext.Default.PublicSystemInfoDto, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is HttpRequestException { StatusCode: not null } or AuthExpiredException or JsonException or InvalidDataException)
        {
            return (null, true); // something answered with an HTTP status or a non-Jellyfin body
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return (null, false); // connection failure or timeout
        }

        if (!Version.TryParse(dto.Version, out var version)) return (null, true);
        if (version < MinimumVersion)
            throw new ServerProbeException(ProbeFailure.UnsupportedVersion,
                $"This server runs Jellyfin {dto.Version}. Matinee needs 10.10 or newer.");

        var name = string.IsNullOrWhiteSpace(dto.ServerName) ? server.Host : dto.ServerName;
        return (new PublicServerInfo(server, name, version, false, BlankToNull(dto.Id)), false);
    }

    /// <summary>The server's id from System/Info/Public on exactly this address; null when blank. Failures throw like any Jellyfin call.</summary>
    public async Task<string?> GetServerIdAsync(Uri server, CancellationToken ct)
    {
        using var request = JellyfinHttp.Request(HttpMethod.Get, server, "System/Info/Public", client, null);
        var dto = await JellyfinHttp.SendAsync(http, request, JellyfinJsonContext.Default.PublicSystemInfoDto, ct).ConfigureAwait(false);
        return BlankToNull(dto.Id);
    }

    private static string? BlankToNull(string? id) => string.IsNullOrWhiteSpace(id) ? null : id;

    private async Task<bool> QuickConnectEnabledAsync(Uri server, CancellationToken ct)
    {
        try
        {
            using var request = JellyfinHttp.Request(HttpMethod.Get, server, "QuickConnect/Enabled", client, null);
            return await JellyfinHttp.SendAsync(http, request, JellyfinJsonContext.Default.Boolean, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is not OutOfMemoryException)
        {
            return false;
        }
    }
}
