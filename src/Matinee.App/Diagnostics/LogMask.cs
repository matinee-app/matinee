using System.Text.RegularExpressions;
using Matinee.Mpv;

namespace Matinee.App.Diagnostics;

/// <summary>
/// Takes what identifies the user out of a line before it is written: tokens (<see cref="MpvLog.Redact"/>), the servers
/// they use, and their Windows user folder. Any thread.
/// </summary>
/// <param name="userProfileFolder">Shown as <c>%USERPROFILE%</c>; blank for none.</param>
public sealed partial class LogMask(string userProfileFolder)
{
    public const string Server = "<server>";

    private readonly Lock _gate = new();
    private readonly HashSet<string> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<Regex?> _profile = new(() => ProfilePattern(userProfileFolder));
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private Regex? _servers, _subpaths; // made when a line is written, not at startup; null until then and after a new server

    public static LogMask ForCurrentUser() =>
        new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>Hides this server's host from now on, also where it stands without http in front, and the folder it is
    /// served from, if it has one.</summary>
    public void AddServer(Uri server)
    {
        if (!server.IsAbsoluteUri || server.Host.Length == 0) return;
        lock (_gate)
        {
            var isNew = _hosts.Add(server.Host);
            if (_hosts.Add(server.IdnHost) || isNew) _servers = null;
            if (server.AbsolutePath.Trim('/') is { Length: > 0 } path && _paths.Add(path)) _subpaths = null;
        }
    }

    public string Apply(string line)
    {
        line = MpvLog.Redact(line);
        line = AddressPattern().Replace(line, m => IsPublic(m.Groups["host"].Value) ? m.Value : m.Groups["scheme"].Value + Server);
        line = HostAndPortPattern().Replace(line, $"({Server})");
        var (servers, subpaths) = Patterns();
        if (servers is not null) line = servers.Replace(line, Server);
        if (subpaths is not null) line = subpaths.Replace(line, "/<path>");
        return _profile.Value?.Replace(line, "%USERPROFILE%") ?? line;
    }

    private (Regex? Servers, Regex? Subpaths) Patterns()
    {
        lock (_gate)
        {
            if (_servers is null && _hosts.Count > 0)
            {
                // Longest first, and never part of a longer name: "home" is not hidden in "home.example".
                var hosts = _hosts.OrderByDescending(h => h.Length)
                    .Select(h => h.Contains(':') ? @"\[?" + Regex.Escape(h.Trim('[', ']')) + @"\]?" : Regex.Escape(h));
                _servers = new Regex($@"(?<![\w.-])(?:{string.Join('|', hosts)})(?::\d+)?(?![\w-]|\.\w)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
            if (_subpaths is null && _paths.Count > 0)
            {
                // Only where an address or a path starts, not a folder further in.
                var paths = _paths.OrderByDescending(p => p.Length).Select(Regex.Escape);
                _subpaths = new Regex($@"(?<=^|[\s>""'(])/(?:{string.Join('|', paths)})(?![\w.%-])",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
            return (_servers, _subpaths);
        }
    }

    /// <summary>GitHub's own hosts, where updates come from: they say nothing about the user.</summary>
    private static bool IsPublic(string host) =>
        host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
        || (host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase) && !host.Contains('@'));

    private static Regex? ProfilePattern(string folder)
    {
        var parts = folder.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null; // none, or a whole drive
        // Either slash, doubled or not (escaped text), and not the start of a longer folder name.
        return new Regex(string.Join(@"[\\/]+", parts.Select(Regex.Escape)) + @"(?![\w-])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    // The host with its port and any user:password@ in front, up to the path.
    [GeneratedRegex("""(?<scheme>https?://)(?<host>[^\s/?#"'<>(),;]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    // How .NET names the server a connection failed to, known to us or not: "No such host is known. (jelly.home:8096)".
    [GeneratedRegex(@"\([^\s()]+:\d+\)", RegexOptions.CultureInvariant)]
    private static partial Regex HostAndPortPattern();
}
