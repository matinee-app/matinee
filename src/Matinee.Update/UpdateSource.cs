namespace Matinee.Update;

/// <summary>Where release files come from: a small read for the manifest and signature, a streamed download for the package.</summary>
public interface IUpdateSource
{
    /// <summary>Reads a whole file. Throws <see cref="UpdateCheckException"/> ("size") past <paramref name="maxBytes"/>.</summary>
    Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct);

    /// <summary>
    /// Downloads to <c>destination + ".part"</c> and renames it on success. Throws <see cref="UpdateCheckException"/>
    /// ("size") once more than <paramref name="expectedSize"/> bytes arrive, or if fewer do. The <c>.part</c> file is
    /// deleted on any failure or cancellation. <paramref name="progress"/> gets a fraction from 0 to 1.
    /// </summary>
    Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct);
}

/// <summary>Reads release files over HTTP(S) from a base URL.</summary>
public sealed class HttpUpdateSource(HttpClient http, Uri baseUri) : IUpdateSource
{
    public async Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct)
    {
        using var response = await SendAsync(name, ct).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength > maxBytes) throw new UpdateCheckException("size");
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await UpdateTransfer.ReadAllAsync(stream, maxBytes, ct).ConfigureAwait(false);
    }

    public async Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await SendAsync(name, ct).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength > expectedSize) throw new UpdateCheckException("size");
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await UpdateTransfer.DownloadAsync(stream, destination, expectedSize, progress, ct).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(string name, CancellationToken ct)
    {
        // The name is one path segment: "a/b", "..", "?" and "#" must not change which URL is fetched.
        if (name is "" or "." or "..") throw new UpdateCheckException("name");
        var uri = new Uri(baseUri, Uri.EscapeDataString(name));
        var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        try
        {
            response.EnsureSuccessStatusCode();
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }
}

/// <summary>Reads release files from a local folder (a mirror, or a build's output directory).</summary>
public sealed class FolderUpdateSource(string folder) : IUpdateSource
{
    public async Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct)
    {
        await using var stream = Open(name);
        if (stream.Length > maxBytes) throw new UpdateCheckException("size");
        return await UpdateTransfer.ReadAllAsync(stream, maxBytes, ct).ConfigureAwait(false);
    }

    public async Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct)
    {
        await using var stream = Open(name);
        if (stream.Length > expectedSize) throw new UpdateCheckException("size");
        await UpdateTransfer.DownloadAsync(stream, destination, expectedSize, progress, ct).ConfigureAwait(false);
    }

    private FileStream Open(string name)
    {
        // A name is a file directly in the folder; anything with a separator or ".." would read outside it.
        if (name.Length == 0 || name.Contains("..", StringComparison.Ordinal)
            || name.IndexOfAny(['/', '\\', ':']) >= 0)
            throw new UpdateCheckException("name");
        return new FileStream(Path.Combine(folder, name), FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
    }
}

/// <summary>Picks the update source: the default GitHub release, an <c>http(s)</c> base URL, or a local folder.</summary>
public static class UpdateSources
{
    public static readonly Uri Default = new("https://github.com/matinee-app/matinee/releases/latest/download/");

    /// <summary>The release's page on GitHub, where the user of a portable copy downloads the new version by hand.</summary>
    public static Uri ReleasePage(string tag) =>
        new("https://github.com/matinee-app/matinee/releases/tag/" + Uri.EscapeDataString(tag));

    public static IUpdateSource Resolve(string? overrideValue, HttpClient http)
    {
        if (string.IsNullOrWhiteSpace(overrideValue)) return new HttpUpdateSource(http, Default);

        var value = overrideValue.Trim();
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!value.EndsWith('/')) value += "/";
            return new HttpUpdateSource(http, new Uri(value));
        }

        return new FolderUpdateSource(value);
    }
}

internal static class UpdateTransfer
{
    private const int BufferSize = 81920;

    public static async Task<byte[]> ReadAllAsync(Stream source, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[Math.Min(BufferSize, maxBytes + 1)];
        int read;
        while ((read = await source.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes) throw new UpdateCheckException("size");
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    public static async Task DownloadAsync(Stream source, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct)
    {
        var part = destination + ".part";
        try
        {
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            await using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                var chunk = new byte[BufferSize];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > expectedSize) throw new UpdateCheckException("size");
                    await file.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
                    progress?.Report(expectedSize == 0 ? 0 : (double)total / expectedSize);
                }

                if (total != expectedSize) throw new UpdateCheckException("size");
            }

            File.Move(part, destination, overwrite: true);
            progress?.Report(1.0);
        }
        catch
        {
            try { File.Delete(part); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
