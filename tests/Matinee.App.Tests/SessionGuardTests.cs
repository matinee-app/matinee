using Matinee.App.Navigation;
using Matinee.Jellyfin;

namespace Matinee.App.Tests;

public class SessionGuardTests
{
    [Fact]
    public async Task SessionGuardClearsTokenAndShowsLogin()
    {
        var probe = new RootProbe();
        var secrets = new InMemorySecretStore("tok-abc");
        var guard = new SessionGuard(probe.Root, secrets);

        await guard.RunAsync(() => throw new AuthExpiredException());

        Assert.Null(secrets.LegacyToken);
        Assert.Equal(1, probe.LoginShown);
        Assert.Equal("Your session expired. Sign in again.", probe.LastLoginMessage);
    }

    [Fact]
    public async Task ExpiryStillShowsLoginWhenTheTokenCantBeDeleted()
    {
        var probe = new RootProbe();
        var guard = new SessionGuard(probe.Root, new FailingSecretStore("tok-abc"));

        await guard.RunAsync(() => throw new AuthExpiredException());
        await guard.RunAsync(() => throw new AuthExpiredException());

        Assert.Equal(1, probe.LoginShown);
        Assert.Equal(SessionGuard.ExpiredMessage, probe.LastLoginMessage);
    }

    [Fact]
    public async Task ConcurrentAuthExpiredNavigatesToLoginOnce()
    {
        var probe = new RootProbe();
        var guard = new SessionGuard(probe.Root, new InMemorySecretStore("tok-abc"));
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
        var secrets = new InMemorySecretStore("tok-new");
        var guard = new SessionGuard(probe.Root, secrets);

        guard.Retire();
        await guard.RunAsync(() => throw new AuthExpiredException());

        Assert.Equal(0, probe.LoginShown);
        Assert.Equal("tok-new", secrets.LegacyToken);
    }

    [Fact]
    public async Task OtherErrorsPassThrough()
    {
        var guard = new SessionGuard(new RootProbe().Root, new InMemorySecretStore("tok"));

        await Assert.ThrowsAsync<HttpRequestException>(() => guard.RunAsync(() => throw new HttpRequestException("down")));
    }
}
