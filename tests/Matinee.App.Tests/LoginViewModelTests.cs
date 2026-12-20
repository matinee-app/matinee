using System.Net;
using Matinee.App.Features.Login;
using Matinee.Core.Account;
using Matinee.Jellyfin;
using Matinee.Jellyfin.Tests;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

public class LoginViewModelTests
{
    private const string Info = """{"ServerName":"Pi","Version":"10.10.3"}""";
    private const string AuthResult = """{"User":{"Id":"user-1","Name":"alex"},"AccessToken":"tok-abc"}""";
    private static readonly JellyfinClientInfo Client = new("PC", "device-1", "0.1.0");

    private readonly StubHttpHandler _http = new();
    private readonly FakeTimeProvider _time = new();
    private readonly List<(JellyfinSession Session, PublicServerInfo Server, string DeviceId)> _signedIn = [];
    private readonly List<string?> _attemptUsers = [];

    private static ServerAccount AccountAt(string address) => new("0123456789abcdef0123456789abcdef", ServerTypes.Jellyfin,
        "srv-1", "Pi", new Uri(address), "user-1", "alex", "fedcba9876543210fedcba9876543210", "00112233445566778899aabbccddeeff");

    private LoginViewModel Create(string? message = null, string? lastServer = null, HttpMessageHandler? handler = null,
        Action? cancel = null, Action? switchProfile = null)
    {
        var client = new HttpClient(handler ?? _http);
        var vm = new LoginViewModel(new ServerProbe(client, Client), (uri, user) =>
        {
            _attemptUsers.Add(user);
            return new LoginAttempt(new JellyfinAuthenticator(client, Client), Client.DeviceId);
        }, _time, new LoginRequest(message, lastServer is null ? null : AccountAt(lastServer), cancel, switchProfile));
        vm.SignedIn += (session, server, deviceId) => _signedIn.Add((session, server, deviceId));
        return vm;
    }

    private async Task<LoginViewModel> AtCredentials(bool quickConnect = true)
    {
        var vm = Create();
        _http.EnqueueOk(Info).EnqueueOk(quickConnect ? "true" : "false");
        vm.ServerAddress = "jellyfin.example.com:8096";
        await vm.ConnectCommand.ExecuteAsync(null);
        return vm;
    }

    [Fact]
    public async Task ConnectMovesToCredentialsWithServerName()
    {
        var vm = await AtCredentials();

        Assert.Equal(LoginStep.Credentials, vm.Step);
        Assert.Equal("Pi", vm.ServerName);
        Assert.Null(vm.ErrorMessage);
    }

    [Theory]
    [InlineData("", "That doesn't look like a server address.")]
    [InlineData("jellyfin.example.com:8096", "Can't reach that server. Check the address and that it's running.")]
    public async Task ProbeFailuresShowTheirMessage(string address, string message)
    {
        var vm = Create();
        _http.EnqueueException(new HttpRequestException("refused"));
        vm.ServerAddress = address;

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal(LoginStep.Server, vm.Step);
        Assert.Equal(message, vm.ErrorMessage);
    }

    [Fact]
    public async Task NotJellyfinShowsMessage()
    {
        var vm = Create();
        _http.EnqueueOk("""{"hello":1}""");
        vm.ServerAddress = "jellyfin.example.com:8096";

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal("That address answered, but it isn't a Jellyfin server.", vm.ErrorMessage);
    }

    [Fact]
    public async Task OldServerShowsProbeMessage()
    {
        var vm = Create();
        _http.EnqueueOk("""{"ServerName":"Pi","Version":"10.9.11"}""");
        vm.ServerAddress = "jellyfin.example.com:8096";

        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal("This server runs Jellyfin 10.9.11. Matinee needs 10.10 or newer.", vm.ErrorMessage);
    }

    [Fact]
    public async Task WrongPasswordShowsMessageAndStoresNothing()
    {
        var vm = await AtCredentials();
        _http.Enqueue(HttpStatusCode.Unauthorized);
        vm.Username = "alex";
        vm.Password = "wrong";

        await vm.SignInCommand.ExecuteAsync(null);

        Assert.Equal("Wrong username or password.", vm.ErrorMessage);
        Assert.Empty(_signedIn);
        Assert.Equal(LoginStep.Credentials, vm.Step);
    }

    [Fact]
    public async Task SignInTimeoutShowsUnreachableMessage()
    {
        var vm = await AtCredentials();
        _http.EnqueueException(new TaskCanceledException("HttpClient.Timeout of 15 seconds elapsed"));
        vm.Username = "alex";

        await vm.SignInCommand.ExecuteAsync(null);

        Assert.Equal("Can't reach Pi.", vm.ErrorMessage);
        Assert.Empty(_signedIn);
    }

    [Fact]
    public async Task SignInUnexpectedReplyShowsMessage()
    {
        var vm = await AtCredentials();
        _http.EnqueueOk("<html>proxy login page</html>");
        vm.Username = "alex";

        await vm.SignInCommand.ExecuteAsync(null);

        Assert.Equal("Sign-in failed: the server sent an unexpected reply.", vm.ErrorMessage);
    }

    [Fact]
    public async Task QuickConnectTimeoutShowsUnreachableMessage()
    {
        var vm = await AtCredentials();
        _http.EnqueueException(new TaskCanceledException("timeout"));

        await vm.StartQuickConnectCommand.ExecuteAsync(null);

        Assert.Equal("Can't reach Pi.", vm.ErrorMessage);
        Assert.Equal(LoginStep.Credentials, vm.Step);
    }

    [Fact]
    public async Task SuccessfulLoginRaisesSignedInOnce()
    {
        var vm = await AtCredentials();
        _http.EnqueueOk(AuthResult);
        vm.Username = " alex ";
        vm.Password = "pw";

        await vm.SignInCommand.ExecuteAsync(null);

        var (session, server, deviceId) = Assert.Single(_signedIn);
        Assert.Equal(("user-1", "tok-abc", "alex"), (session.UserId, session.AccessToken, session.UserName));
        Assert.Equal("Pi", server.ServerName);
        Assert.Equal(Client.DeviceId, deviceId); // the attempt's own id
        Assert.Equal(["alex"], _attemptUsers); // the typed name, trimmed
    }

    [Fact]
    public async Task QuickConnectPollsEveryThreeSecondsUntilApproved()
    {
        var vm = await AtCredentials();
        _http.EnqueueOk("""{"Secret":"sec","Code":"123456"}""")
            .EnqueueOk("""{"Authenticated":false}""")
            .EnqueueOk("""{"Authenticated":true}""")
            .EnqueueOk(AuthResult);

        await vm.StartQuickConnectCommand.ExecuteAsync(null);
        Assert.Equal(LoginStep.QuickConnect, vm.Step);
        Assert.Equal("123456", vm.QuickConnectCode);
        var afterInitiate = _http.Requests.Count;

        _time.Advance(TimeSpan.FromSeconds(2.9));
        await vm.PollingSettled();
        Assert.Equal(afterInitiate, _http.Requests.Count); // not yet

        _time.Advance(TimeSpan.FromSeconds(0.1));
        await vm.PollingSettled();
        Assert.Equal(afterInitiate + 1, _http.Requests.Count);
        Assert.Empty(_signedIn);

        _time.Advance(TimeSpan.FromSeconds(3));
        await vm.PollingSettled();
        Assert.Equal(Client.DeviceId, Assert.Single(_signedIn).DeviceId);
        Assert.Equal([null], _attemptUsers); // Quick Connect: one attempt, no user name
        Assert.Equal("/Users/AuthenticateWithQuickConnect", _http.Requests[^1].Path);
    }

    [Fact]
    public async Task QuickConnectPollTimeoutKeepsPolling()
    {
        var vm = await AtCredentials();
        _http.EnqueueOk("""{"Secret":"sec","Code":"123456"}""")
            .EnqueueException(new TaskCanceledException("HttpClient.Timeout of 15 seconds elapsed"))
            .EnqueueOk("""{"Authenticated":true}""")
            .EnqueueOk(AuthResult);
        await vm.StartQuickConnectCommand.ExecuteAsync(null);

        _time.Advance(LoginViewModel.PollInterval);
        await vm.PollingSettled();
        Assert.Null(vm.ErrorMessage);
        Assert.Equal(LoginStep.QuickConnect, vm.Step);

        _time.Advance(LoginViewModel.PollInterval);
        await vm.PollingSettled();
        Assert.Single(_signedIn);
    }

    [Fact]
    public async Task CancelQuickConnectStopsPolling()
    {
        var vm = await AtCredentials();
        _http.EnqueueOk("""{"Secret":"sec","Code":"123456"}""");
        await vm.StartQuickConnectCommand.ExecuteAsync(null);
        var requests = _http.Requests.Count;

        vm.CancelQuickConnectCommand.Execute(null);
        _time.Advance(TimeSpan.FromSeconds(30));
        await vm.PollingSettled();

        Assert.Equal(requests, _http.Requests.Count);
        Assert.Equal(LoginStep.Credentials, vm.Step);
        Assert.Null(vm.QuickConnectCode);
    }

    [Fact]
    public async Task QuickConnectHiddenWhenDisabled()
    {
        var vm = await AtCredentials(quickConnect: false);

        Assert.False(vm.IsQuickConnectAvailable);
        Assert.False(vm.StartQuickConnectCommand.CanExecute(null));
    }

    [Fact]
    public async Task QuickConnectUnavailableShowsMessage()
    {
        var vm = await AtCredentials();
        _http.Enqueue(HttpStatusCode.Unauthorized);

        await vm.StartQuickConnectCommand.ExecuteAsync(null);

        Assert.Equal("Quick Connect is turned off on this server.", vm.ErrorMessage);
        Assert.Equal(LoginStep.Credentials, vm.Step);
    }

    [Fact]
    public async Task BusyPreventsDoubleSubmit()
    {
        var gate = new GatedHandler(_http);
        var vm = Create(handler: gate);
        _http.EnqueueOk(Info).EnqueueOk("true");
        vm.ServerAddress = "jellyfin.example.com:8096";

        var first = vm.ConnectCommand.ExecuteAsync(null);
        Assert.True(vm.IsBusy);
        Assert.False(vm.ConnectCommand.CanExecute(null));
        gate.Release();
        await first;

        Assert.False(vm.IsBusy);
        Assert.Equal(2, _http.Requests.Count); // one probe + the Quick Connect check, not two probes
    }

    [Fact]
    public void ExpiryMessageAndLastServerArePrefilled()
    {
        var vm = Create("Your session expired. Sign in again.", "http://jellyfin.example.com:8096/");

        Assert.Equal("Your session expired. Sign in again.", vm.ErrorMessage);
        Assert.Equal("http://jellyfin.example.com:8096/", vm.ServerAddress);
        Assert.Equal(LoginStep.Server, vm.Step);
    }

    [Fact]
    public async Task ChangeServerGoesBackToServerStep()
    {
        var vm = await AtCredentials();
        vm.Password = "secret";

        vm.ChangeServerCommand.Execute(null);

        Assert.Equal(LoginStep.Server, vm.Step);
        Assert.Equal("", vm.Password);
        Assert.False(vm.IsServerLocked);
        Assert.True(vm.ConnectCommand.CanExecute(null));
        Assert.Equal("http://jellyfin.example.com:8096/", vm.ServerAddress);
    }

    [Fact]
    public async Task ProbedAddressStaysLockedOnTheCredentialsStep()
    {
        var vm = Create();
        Assert.False(vm.IsServerLocked);

        _http.EnqueueOk(Info).EnqueueOk("true");
        vm.ServerAddress = "jellyfin.example.com:8096";
        await vm.ConnectCommand.ExecuteAsync(null);

        Assert.True(vm.IsServerLocked);
        Assert.Equal("http://jellyfin.example.com:8096/", vm.ServerAddress);
        // Enter on the locked address must not probe again.
        Assert.False(vm.ConnectCommand.CanExecute(null));
    }

    /// <summary>Holds every request until <see cref="Release"/>.</summary>
    private sealed class GatedHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _gate.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await _gate.Task.WaitAsync(ct);
            return await base.SendAsync(request, ct);
        }
    }

    [Fact]
    public void CancelShowsOnlyWithACancelAction()
    {
        Assert.False(Create().CanCancel);
        Assert.True(Create(cancel: () => { }).CanCancel);
    }

    [Fact]
    public void CancelRunsIt()
    {
        var cancelled = 0;
        var vm = Create(cancel: () => cancelled++);

        vm.CancelCommand.Execute(null);

        Assert.Equal(1, cancelled);
    }

    [Fact]
    public void NoPrefillMeansAnEmptyAddress() => Assert.Equal("", Create().ServerAddress);

    [Fact]
    public void SwitchProfileShowsOnlyWithItsAction()
    {
        Assert.False(Create().CanSwitchProfile);
        Assert.True(Create(switchProfile: () => { }).CanSwitchProfile);
    }

    [Fact]
    public void SwitchProfileRunsIt()
    {
        var switched = 0;
        Create(switchProfile: () => switched++).SwitchProfileCommand.Execute(null);
        Assert.Equal(1, switched);
    }
}
