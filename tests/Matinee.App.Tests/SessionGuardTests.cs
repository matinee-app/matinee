using Matinee.App.Features.Login;
using Matinee.App.Navigation;
using Matinee.Jellyfin;

namespace Matinee.App.Tests;

public class SessionGuardTests
{
    private const string SignIn = "0123456789abcdef0123456789abcdef";
    private const string OtherSignIn = "fedcba9876543210fedcba9876543210";

    private static InMemorySecretStore Secrets(string token)
    {
        var secrets = new InMemorySecretStore();
        secrets.WriteToken(SignIn, token);
        return secrets;
    }

    [Fact]
    public async Task SessionGuardClearsOnlyItsTokenAndShowsLogin()
    {
        var probe = new RootProbe();
        var secrets = Secrets("tok-abc");
        secrets.WriteToken(OtherSignIn, "tok-other");
        var guard = new SessionGuard(() => probe.Root.ShowLogin(new LoginRequest(SessionGuard.ExpiredMessage, null)), secrets, SignIn);

        await guard.RunAsync(() => throw new AuthExpiredException());

        Assert.Null(secrets.ReadToken(SignIn));
        Assert.Equal("tok-other", secrets.ReadToken(OtherSignIn));
        Assert.Equal(1, probe.LoginShown);
        Assert.Equal("Your session expired. Sign in again.", probe.LastLoginMessage);
    }

    [Fact]
    public async Task ExpiryStillShowsLoginWhenTheTokenCantBeDeleted()
    {
        var probe = new RootProbe();
        var guard = new SessionGuard(() => probe.Root.ShowLogin(new LoginRequest(SessionGuard.ExpiredMessage, null)), new FailingSecretStore(), SignIn);

        await guard.RunAsync(() => throw new AuthExpiredException());
        await guard.RunAsync(() => throw new AuthExpiredException());

        Assert.Equal(1, probe.LoginShown);
        Assert.Equal(SessionGuard.ExpiredMessage, probe.LastLoginMessage);
    }

    [Fact]
    public async Task ConcurrentAuthExpiredNavigatesToLoginOnce()
    {
        var probe = new RootProbe();
        var guard = new SessionGuard(() => probe.Root.ShowLogin(new LoginRequest(SessionGuard.ExpiredMessage, null)), Secrets("tok-abc"), SignIn);
        var gate = new TaskCompletionSource();

        var calls = Enumerable.Range(0, 10).Select(_ => Task.Run(() => guard.RunAsync(async () =>
        {
            await gate.Task;
            throw new AuthExpiredException();
        }))).ToArray();
        gate.SetResult();
        await Task.WhenAll(calls);

        Assert.Equal(1, probe.LoginShown);
    }

    [Fact]
    public async Task RetiredGuardIgnoresAuthExpiry()
    {
        var probe = new RootProbe();
        var secrets = Secrets("tok-new");
        var guard = new SessionGuard(() => probe.Root.ShowLogin(new LoginRequest(SessionGuard.ExpiredMessage, null)), secrets, SignIn);

        guard.Retire();
        await guard.RunAsync(() => throw new AuthExpiredException());

        Assert.Equal(0, probe.LoginShown);
        Assert.Equal("tok-new", secrets.ReadToken(SignIn));
    }

    [Fact]
    public async Task OtherErrorsPassThrough()
    {
        var guard = new SessionGuard(() => { }, Secrets("tok"), SignIn);

        await Assert.ThrowsAsync<HttpRequestException>(() => guard.RunAsync(() => throw new HttpRequestException("down")));
    }
}
