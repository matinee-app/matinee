using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Matinee.Mpv.Tests.Support;

/// <summary>A minimal HTTP/1.1 server on 127.0.0.1 for mpv to stream from: serves registered byte arrays by path,
/// honours <c>Range: bytes=a-</c>, and records each request's path and headers.</summary>
public sealed class LocalMediaServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentDictionary<string, (byte[] Body, string ContentType)> _files = new();
    private readonly CancellationTokenSource _stop = new();

    public LocalMediaServer()
    {
        _listener.Start();
        _ = AcceptLoopAsync();
    }

    public ConcurrentQueue<Request> Requests { get; } = new();

    public Uri Url(string path) => new($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{path}");

    public void Add(string path, byte[] body, string contentType) => _files[path] = (body, contentType);

    private readonly ConcurrentDictionary<string, long> _truncate = new();

    /// <summary>Every response for <paramref name="path"/> announces the full length but the connection drops after
    /// <paramref name="bytes"/> bytes of the file: a stream that dies mid-play.</summary>
    public void TruncateAfter(string path, long bytes) => _truncate[path] = bytes;

    /// <summary>Ends <see cref="TruncateAfter"/> or <see cref="Silence"/> for <paramref name="path"/>: the server is back.</summary>
    public void Restore(string path)
    {
        _truncate.TryRemove(path, out _);
        _silent.TryRemove(path, out _);
    }

    private readonly ConcurrentDictionary<string, bool> _silent = new();

    /// <summary>Requests for <paramref name="path"/> are taken but never answered.</summary>
    public void Silence(string path) => _silent[path] = true;

    public sealed record Request(string Path, IReadOnlyDictionary<string, string> Headers);

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception)
            {
                return;
            }
            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                while (true)
                {
                    var requestLine = await reader.ReadLineAsync(_stop.Token);
                    if (string.IsNullOrEmpty(requestLine)) return;
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    string? line;
                    while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(_stop.Token)))
                    {
                        var colon = line.IndexOf(':');
                        if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
                    }
                    var path = requestLine.Split(' ')[1];
                    Requests.Enqueue(new Request(path, headers));
                    await RespondAsync(stream, path, headers);
                }
            }
            catch (Exception)
            {
                // The client went away.
            }
        }
    }

    private async Task RespondAsync(NetworkStream stream, string path, Dictionary<string, string> headers)
    {
        var key = path.Split('?')[0];
        if (!_files.TryGetValue(key, out var file))
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n"));
            return;
        }
        if (_silent.ContainsKey(key)) await Wait.Forever(_stop.Token);
        var start = 0L;
        var status = "200 OK";
        var extra = "";
        if (headers.TryGetValue("Range", out var range) && range.StartsWith("bytes=", StringComparison.Ordinal))
        {
            start = long.Parse(range["bytes=".Length..].Split('-')[0], CultureInfo.InvariantCulture);
            status = "206 Partial Content";
            extra = $"Content-Range: bytes {start}-{file.Body.Length - 1}/{file.Body.Length}\r\n";
        }
        var length = file.Body.Length - start;
        var head = $"HTTP/1.1 {status}\r\nContent-Type: {file.ContentType}\r\nContent-Length: {length}\r\nAccept-Ranges: bytes\r\n{extra}\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        if (_truncate.TryGetValue(key, out var cut))
        {
            if (cut > start) await stream.WriteAsync(file.Body.AsMemory((int)start, (int)(cut - start)));
            throw new IOException("truncated"); // closes the connection
        }
        await stream.WriteAsync(file.Body.AsMemory((int)start));
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }
}
