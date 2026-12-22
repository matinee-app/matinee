using System.Net;

namespace Matinee.Update.Tests;

public sealed class UpdateSourceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-src-" + Guid.NewGuid().ToString("N"));

    public UpdateSourceTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private sealed class UnknownLengthContent(byte[] body) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(body).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false;
        }
    }

    private static HttpResponseMessage Bytes(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    /// <summary>A source of <c>pkg.zip</c>: "folder", "http", or "chunked" (HTTP without a Content-Length).</summary>
    private IUpdateSource Source(string kind, byte[] body)
    {
        if (kind == "folder")
        {
            File.WriteAllBytes(Path.Combine(_dir, "pkg.zip"), body);
            return new FolderUpdateSource(_dir);
        }

        var handler = new StubHandler(_ => kind == "chunked"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnknownLengthContent(body) }
            : Bytes(body));
        return new HttpUpdateSource(new HttpClient(handler), new Uri("https://example.test/dl/"));
    }

    private List<IUpdateSource> Sources(byte[] body) => [Source("folder", body), Source("http", body)];

    private string Destination() => Path.Combine(_dir, "out-" + Guid.NewGuid().ToString("N") + ".zip");

    [Fact]
    public async Task ReadsABody()
    {
        foreach (var source in Sources([1, 2, 3]))
            Assert.Equal(new byte[] { 1, 2, 3 }, await source.ReadAsync("pkg.zip", 100, CancellationToken.None));
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("http")]
    [InlineData("chunked")]
    public async Task ReadOverTheLimitThrowsSize(string kind)
    {
        var e = await Assert.ThrowsAsync<UpdateCheckException>(() =>
            Source(kind, new byte[5000]).ReadAsync("pkg.zip", 1000, CancellationToken.None));

        Assert.Equal("size", e.Message);
    }

    [Fact]
    public async Task DownloadWritesTheFileAndLeavesNoPart()
    {
        var body = new byte[100_000];
        new Random(1).NextBytes(body);
        foreach (var source in Sources(body))
        {
            var destination = Destination();
            await source.DownloadAsync("pkg.zip", destination, body.Length, null, CancellationToken.None);

            Assert.Equal(body, await File.ReadAllBytesAsync(destination));
            Assert.False(File.Exists(destination + ".part"));
        }
    }

    [Theory]
    [InlineData("folder", 150_000)]
    [InlineData("http", 150_000)]
    [InlineData("chunked", 150_000)]
    [InlineData("chunked", 50_000)]
    public async Task DownloadOfTheWrongSizeThrowsSizeAndLeavesNoFile(string kind, int actual)
    {
        var destination = Destination();

        var e = await Assert.ThrowsAsync<UpdateCheckException>(() =>
            Source(kind, new byte[actual]).DownloadAsync("pkg.zip", destination, 100_000, null, CancellationToken.None));

        Assert.Equal("size", e.Message);
        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(destination + ".part"));
    }

    [Theory]
    [InlineData("folder", false)]
    [InlineData("folder", true)]
    [InlineData("http", false)]
    [InlineData("http", true)]
    public async Task CancelledDownloadLeavesNoFile(string kind, bool midStream)
    {
        var body = new byte[500_000];
        using var cts = new CancellationTokenSource();
        var destination = Destination();
        var progress = new SyncProgress(_ =>
        {
            Assert.True(File.Exists(destination + ".part"));
            cts.Cancel();
        });
        if (!midStream) cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Source(kind, body).DownloadAsync("pkg.zip", destination, body.Length, progress, cts.Token));

        Assert.False(File.Exists(destination));
        Assert.False(File.Exists(destination + ".part"));
    }

    [Fact]
    public async Task DownloadReportsProgressUpTo1()
    {
        var body = new byte[300_000];
        foreach (var source in Sources(body))
        {
            var seen = new List<double>();
            await source.DownloadAsync("pkg.zip", Destination(), body.Length, new SyncProgress(seen.Add), CancellationToken.None);

            Assert.NotEmpty(seen);
            Assert.Equal(1.0, seen[^1]);
            Assert.All(seen, v => Assert.InRange(v, 0.0, 1.0));
        }
    }

    [Fact]
    public async Task MissingFileOrNotFoundThrows()
    {
        var folder = new FolderUpdateSource(_dir);
        await Assert.ThrowsAnyAsync<Exception>(() => folder.ReadAsync("nope.json", 100, CancellationToken.None));

        var http = new HttpUpdateSource(
            new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))), new Uri("https://example.test/"));
        await Assert.ThrowsAnyAsync<Exception>(() => http.ReadAsync("nope.json", 100, CancellationToken.None));
    }

    [Theory]
    [InlineData("../evil.zip")]
    [InlineData("sub/evil.zip")]
    [InlineData("sub\\evil.zip")]
    [InlineData("..")]
    public async Task FolderSourceRejectsANameThatEscapesTheFolder(string name)
    {
        var source = new FolderUpdateSource(_dir);

        var e = await Assert.ThrowsAsync<UpdateCheckException>(() => source.ReadAsync(name, 100, CancellationToken.None));
        Assert.Equal("name", e.Message);
        e = await Assert.ThrowsAsync<UpdateCheckException>(() =>
            source.DownloadAsync(name, Path.Combine(_dir, "x"), 100, null, CancellationToken.None));
        Assert.Equal("name", e.Message);
    }

    [Fact]
    public async Task HttpSourceEscapesTheNameAsOneSegment()
    {
        var handler = new StubHandler(_ => Bytes([1]));
        var source = new HttpUpdateSource(new HttpClient(handler), new Uri("https://example.test/dl/"));

        await source.ReadAsync("a b/../c?d#e.zip", 100, CancellationToken.None);

        Assert.Equal("https://example.test/dl/a%20b%2F..%2Fc%3Fd%23e.zip", handler.Requests.Single().AbsoluteUri);
    }

    [Fact]
    public void ResolvePicksHttpForUrlsAndFolderOtherwise()
    {
        using var http = new HttpClient();

        Assert.IsType<HttpUpdateSource>(UpdateSources.Resolve("https://example.test/releases", http));
        Assert.IsType<HttpUpdateSource>(UpdateSources.Resolve("http://example.test/releases/", http));
        Assert.IsType<FolderUpdateSource>(UpdateSources.Resolve(_dir, http));
        Assert.IsType<FolderUpdateSource>(UpdateSources.Resolve(@"D:\releases", http));
    }

    [Fact]
    public void ResolveDefaultsToGithubLatestDownload()
    {
        using var http = new HttpClient();

        Assert.Equal("https://github.com/matinee-app/matinee/releases/latest/download/", UpdateSources.Default.AbsoluteUri);
        Assert.IsType<HttpUpdateSource>(UpdateSources.Resolve(null, http));
        Assert.IsType<HttpUpdateSource>(UpdateSources.Resolve("", http));
    }

    [Fact]
    public void ReleasePageIsTheTagsGithubPage()
    {
        Assert.Equal("https://github.com/matinee-app/matinee/releases/tag/v0.7.0", UpdateSources.ReleasePage("v0.7.0").AbsoluteUri);
        // The tag comes from the signed manifest, but it is one path segment all the same.
        Assert.Equal("https://github.com/matinee-app/matinee/releases/tag/a%2F..%3Fb", UpdateSources.ReleasePage("a/..?b").AbsoluteUri);
    }

    [Fact]
    public async Task HttpSourceRejectsAnEmptyOrDotName()
    {
        var source = new HttpUpdateSource(new HttpClient(new StubHandler(_ => Bytes([1]))), new Uri("https://example.test/dl/"));

        foreach (var name in new[] { "", ".", ".." })
        {
            var e = await Assert.ThrowsAsync<UpdateCheckException>(() => source.ReadAsync(name, 100, CancellationToken.None));
            Assert.Equal("name", e.Message);
        }
    }
}
