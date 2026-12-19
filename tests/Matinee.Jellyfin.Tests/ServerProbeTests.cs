using System.Net;

namespace Matinee.Jellyfin.Tests;

public class ServerProbeTests
{
    private static readonly JellyfinClientInfo Client = new("PC", "device-1", "0.1.0");
    private const string Info = """{"LocalAddress":"http://192.0.2.10:8096","ServerName":"Pi","Version":"10.10.3","ProductName":"Jellyfin Server","Id":"srv","StartupWizardCompleted":true}""";

    private static (ServerProbe, StubHttpHandler) Create()
    {
        var stub = new StubHttpHandler();
        return (new ServerProbe(new HttpClient(stub), Client), stub);
    }

    private static async Task<ServerProbeException> Fails(ServerProbe probe, string input) =>
        await Assert.ThrowsAsync<ServerProbeException>(() => probe.ProbeAsync(input, CancellationToken.None));

    [Fact]
    public async Task ProbesTypedAddressFirst()
    {
        var (probe, stub) = Create();
        stub.EnqueueOk(Info).EnqueueOk("true");

        var info = await probe.ProbeAsync("https://media.example.com/jellyfin", CancellationToken.None);

        Assert.Equal(new PublicServerInfo(new Uri("https://media.example.com/jellyfin/"), "Pi", new Version(10, 10, 3), true, "srv"), info);
        Assert.Equal("/jellyfin/System/Info/Public", stub.Requests[0].Path);
        Assert.Equal("/jellyfin/QuickConnect/Enabled", stub.Requests[1].Path);
    }

    [Fact]
    public async Task FallsBackToPort8096WhenNoPortTyped()
    {
        var (probe, stub) = Create();
        stub.EnqueueException(new HttpRequestException("refused")).EnqueueOk(Info).EnqueueOk("false");

        var info = await probe.ProbeAsync("jellyfin.example.com", CancellationToken.None);

        Assert.Equal("http://jellyfin.example.com:8096/", info.ServerUri.ToString());
        Assert.Equal(["http://jellyfin.example.com/System/Info/Public", "http://jellyfin.example.com:8096/System/Info/Public"],
            stub.Requests.Take(2).Select(r => r.Message.RequestUri!.ToString()));
    }

    [Fact]
    public async Task FallsBackWhenFirstCandidateIsNotJellyfin()
    {
        // e.g. a router or another web server answering on port 80
        var (probe, stub) = Create();
        stub.Enqueue(HttpStatusCode.NotFound, "<html/>").EnqueueOk(Info).EnqueueOk("true");

        var info = await probe.ProbeAsync("jellyfin.example.com", CancellationToken.None);

        Assert.Equal("http://jellyfin.example.com:8096/", info.ServerUri.ToString());
    }

    [Theory]
    [InlineData("jellyfin.example.com:8096")]
    [InlineData("http://jellyfin.example.com")]
    public async Task DoesNotTryFallbackWhenPortOrSchemeTyped(string input)
    {
        var (probe, stub) = Create();
        stub.EnqueueException(new HttpRequestException("refused"));

        var ex = await Fails(probe, input);

        Assert.Equal(ProbeFailure.Unreachable, ex.Reason);
        Assert.Single(stub.Requests);
    }

    [Fact]
    public async Task OldServerIsUnsupported()
    {
        var (probe, stub) = Create();
        stub.EnqueueOk(Info.Replace("10.10.3", "10.9.11"));

        var ex = await Fails(probe, "jellyfin.example.com:8096");

        Assert.Equal(ProbeFailure.UnsupportedVersion, ex.Reason);
        Assert.Equal("This server runs Jellyfin 10.9.11. Matinee needs 10.10 or newer.", ex.Message);
    }

    [Fact]
    public async Task NonJellyfinResponseIsNotJellyfin()
    {
        var (probe, stub) = Create();
        stub.EnqueueOk("""{"hello":1}""");

        Assert.Equal(ProbeFailure.NotJellyfin, (await Fails(probe, "jellyfin.example.com:8096")).Reason);
    }

    [Fact]
    public async Task UnreachableWhenAllCandidatesFail()
    {
        var (probe, stub) = Create();
        stub.EnqueueException(new HttpRequestException("refused")).EnqueueException(new TaskCanceledException("timeout"));

        Assert.Equal(ProbeFailure.Unreachable, (await Fails(probe, "jellyfin.example.com")).Reason);
        Assert.Equal(2, stub.Requests.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ht!tp://")]
    public async Task GarbageAddressIsInvalid(string input)
    {
        var (probe, stub) = Create();

        Assert.Equal(ProbeFailure.InvalidAddress, (await Fails(probe, input)).Reason);
        Assert.Empty(stub.Requests);
    }

    [Fact]
    public async Task QuickConnectFlagReadFromEnabledEndpoint()
    {
        var (probe, stub) = Create();
        stub.EnqueueOk(Info).EnqueueOk("false");

        Assert.False((await probe.ProbeAsync("jellyfin.example.com:8096", CancellationToken.None)).QuickConnectEnabled);
    }

    [Fact]
    public async Task QuickConnectFlagFalseWhenEndpointFails()
    {
        var (probe, stub) = Create();
        stub.EnqueueOk(Info).Enqueue(HttpStatusCode.InternalServerError);

        Assert.False((await probe.ProbeAsync("jellyfin.example.com:8096", CancellationToken.None)).QuickConnectEnabled);
    }

    [Fact]
    public async Task ServerNameFallsBackToHost()
    {
        var (probe, stub) = Create();
        stub.EnqueueOk("""{"Version":"10.10.0"}""").EnqueueOk("true");

        Assert.Equal("jellyfin.example.com", (await probe.ProbeAsync("jellyfin.example.com:8096", CancellationToken.None)).ServerName);
    }

    [Fact]
    public async Task ProbeReturnsTheServerId()
    {
        var (probe, stub) = Create();
        stub.EnqueueOk(Info.Replace("\"Id\":\"srv\"", "\"Id\":\"abc123\"")).EnqueueOk("true");

        Assert.Equal("abc123", (await probe.ProbeAsync("jellyfin.example.com:8096", CancellationToken.None)).ServerId);
    }

    [Fact]
    public async Task ProbeWithoutIdLeavesServerIdNull()
    {
        var (probe, stub) = Create();
        stub.EnqueueOk("""{"ServerName":"Pi","Version":"10.10.3"}""").EnqueueOk("true");

        Assert.Null((await probe.ProbeAsync("jellyfin.example.com:8096", CancellationToken.None)).ServerId);
    }

    [Fact]
    public async Task GetServerIdReadsOnlyThatAddress()
    {
        var (probe, stub) = Create();
        stub.EnqueueOk("""{"Id":"abc123","Version":"10.10.3"}""");

        var id = await probe.GetServerIdAsync(new Uri("http://h:8096/"), CancellationToken.None);

        Assert.Equal("abc123", id);
        Assert.Equal(["http://h:8096/System/Info/Public"], stub.Requests.Select(r => r.Message.RequestUri!.ToString()));
    }

    [Fact]
    public async Task CallerCancellationIsNotReportedAsUnreachable()
    {
        var (probe, stub) = Create();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        stub.EnqueueException(new TaskCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => probe.ProbeAsync("jellyfin.example.com", cts.Token));
    }
}
