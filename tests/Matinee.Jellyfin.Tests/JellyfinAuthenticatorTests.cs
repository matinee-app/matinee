using System.Net;
using System.Text.Json;

namespace Matinee.Jellyfin.Tests;

public class JellyfinAuthenticatorTests
{
    private static readonly JellyfinClientInfo Client = new("Living Room PC", "device-123", "0.1.0");
    private static readonly Uri Server = new("http://jellyfin.example.com:8096/");
    private const string NoTokenHeader =
        "MediaBrowser Client=\"Matinee\", Device=\"Living Room PC\", DeviceId=\"device-123\", Version=\"0.1.0\"";
    private const string AuthResult = """{"User":{"Id":"user-1","Name":"alex"},"AccessToken":"tok-abc","ServerId":"srv"}""";

    private static (JellyfinAuthenticator, StubHttpHandler) Create()
    {
        var stub = new StubHttpHandler();
        return (new JellyfinAuthenticator(new HttpClient(stub), Client), stub);
    }

    [Fact]
    public async Task LoginPostsCredentialsAndParsesSession()
    {
        var (auth, stub) = Create();
        stub.EnqueueOk(AuthResult);

        var session = await auth.LoginAsync(Server, "alex", "s3cret", CancellationToken.None);

        var request = Assert.Single(stub.Requests);
        Assert.Equal(HttpMethod.Post, request.Message.Method);
        Assert.Equal("/Users/AuthenticateByName", request.Path);
        using var body = JsonDocument.Parse(request.Body!);
        Assert.Equal("alex", body.RootElement.GetProperty("Username").GetString());
        Assert.Equal("s3cret", body.RootElement.GetProperty("Pw").GetString());
        Assert.Equal(NoTokenHeader, request.Authorization);
        Assert.Equal(new JellyfinSession(Server, "user-1", "tok-abc", "alex"), session);
    }

    [Fact]
    public async Task LoginKeepsPathBase()
    {
        var (auth, stub) = Create();
        stub.EnqueueOk(AuthResult);

        await auth.LoginAsync(new Uri("https://x/jellyfin/"), "alex", "pw", CancellationToken.None);

        Assert.Equal("/jellyfin/Users/AuthenticateByName", stub.Requests[0].Path);
    }

    [Fact]
    public async Task WrongPasswordThrowsAuthExpired()
    {
        var (auth, stub) = Create();
        stub.Enqueue(HttpStatusCode.Unauthorized);

        await Assert.ThrowsAsync<AuthExpiredException>(() => auth.LoginAsync(Server, "alex", "wrong", CancellationToken.None));
    }

    [Fact]
    public async Task QuickConnectFlow()
    {
        var (auth, stub) = Create();
        stub.EnqueueOk("""{"Secret":"sec-1","Code":"123456","Authenticated":false}""")
            .EnqueueOk("""{"Secret":"sec-1","Code":"123456","Authenticated":false}""")
            .EnqueueOk("""{"Secret":"sec-1","Code":"123456","Authenticated":true}""")
            .EnqueueOk(AuthResult);

        var code = await auth.InitiateQuickConnectAsync(Server, CancellationToken.None);
        var first = await auth.IsQuickConnectApprovedAsync(Server, code.Secret, CancellationToken.None);
        var second = await auth.IsQuickConnectApprovedAsync(Server, code.Secret, CancellationToken.None);
        var session = await auth.CompleteQuickConnectAsync(Server, code.Secret, CancellationToken.None);

        Assert.Equal(new QuickConnectCode("sec-1", "123456"), code);
        Assert.False(first);
        Assert.True(second);
        Assert.Equal(new JellyfinSession(Server, "user-1", "tok-abc", "alex"), session);

        Assert.Equal((HttpMethod.Post, "/QuickConnect/Initiate"), (stub.Requests[0].Message.Method, stub.Requests[0].Path));
        Assert.Equal((HttpMethod.Get, "/QuickConnect/Connect", "?secret=sec-1"),
            (stub.Requests[1].Message.Method, stub.Requests[1].Path, stub.Requests[1].Query));
        Assert.Equal((HttpMethod.Post, "/Users/AuthenticateWithQuickConnect"), (stub.Requests[3].Message.Method, stub.Requests[3].Path));
        using var body = JsonDocument.Parse(stub.Requests[3].Body!);
        Assert.Equal("sec-1", body.RootElement.GetProperty("Secret").GetString());
        Assert.All(stub.Requests, r => Assert.Equal(NoTokenHeader, r.Authorization));
    }

    [Fact]
    public async Task ServerErrorThrowsHttpRequestException()
    {
        var (auth, stub) = Create();
        stub.Enqueue(HttpStatusCode.InternalServerError);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => auth.LoginAsync(Server, "alex", "pw", CancellationToken.None));
        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
    }

    [Fact]
    public async Task NonAsciiDeviceNameIsSentAsAscii()
    {
        // SocketsHttpHandler rejects non-ASCII header values, which would break every request.
        var stub = new StubHttpHandler().EnqueueOk(AuthResult);
        var auth = new JellyfinAuthenticator(new HttpClient(stub), new JellyfinClientInfo("Máté-PC ősz 电脑", "device-123", "0.1.0"));

        await auth.LoginAsync(Server, "alex", "pw", CancellationToken.None);

        var header = stub.Requests[0].Authorization!;
        Assert.Contains("Device=\"Mate-PC osz ??\"", header);
        Assert.All(header, c => Assert.InRange(c, ' ', '~'));
    }

    [Fact]
    public async Task QuickConnectSecretIsEscapedInQuery()
    {
        var (auth, stub) = Create();
        stub.EnqueueOk("""{"Authenticated":false}""");

        await auth.IsQuickConnectApprovedAsync(Server, "a b&c", CancellationToken.None);

        Assert.Equal("?secret=a%20b%26c", stub.Requests[0].Query);
    }

    [Fact]
    public void SessionToStringRedactsToken()
    {
        var text = new JellyfinSession(Server, "user-1", "tok-abc", "alex").ToString();

        Assert.DoesNotContain("tok-abc", text);
        Assert.Contains("user-1", text);
        Assert.Contains("***", text);
    }

    [Fact]
    public void QuickConnectCodeToStringRedactsSecret()
    {
        var text = new QuickConnectCode("sec-1", "123456").ToString();

        Assert.DoesNotContain("sec-1", text);
        Assert.Contains("123456", text);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task QuickConnectDisabledThrowsUnavailable(HttpStatusCode status)
    {
        var (auth, stub) = Create();
        stub.Enqueue(status);

        await Assert.ThrowsAsync<QuickConnectUnavailableException>(() => auth.InitiateQuickConnectAsync(Server, CancellationToken.None));
    }

    [Fact]
    public async Task LogoutPostsWithTokenAndSwallowsErrors()
    {
        var (auth, stub) = Create();
        var session = new JellyfinSession(Server, "user-1", "tok-abc", "alex");
        stub.Enqueue(HttpStatusCode.NoContent)
            .Enqueue(HttpStatusCode.InternalServerError)
            .Enqueue(HttpStatusCode.Unauthorized)
            .EnqueueException(new HttpRequestException("down"));

        for (var i = 0; i < 4; i++) await auth.LogoutAsync(session, CancellationToken.None);

        Assert.Equal((HttpMethod.Post, "/Sessions/Logout"), (stub.Requests[0].Message.Method, stub.Requests[0].Path));
        Assert.Equal(NoTokenHeader + ", Token=\"tok-abc\"", stub.Requests[0].Authorization);
    }

    [Fact]
    public async Task BaseUriWithoutTrailingSlashKeepsPathBase()
    {
        var (auth, stub) = Create();
        stub.EnqueueOk(AuthResult);

        await auth.LoginAsync(new Uri("https://x/jellyfin"), "alex", "pw", CancellationToken.None);

        Assert.Equal("/jellyfin/Users/AuthenticateByName", stub.Requests[0].Path);
    }
}
