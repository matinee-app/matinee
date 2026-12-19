using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Shell;
using Matinee.Jellyfin;
using Matinee.Core.Threading;

namespace Matinee.App.Features.Login;

public enum LoginStep { Server, Credentials, QuickConnect }

/// <summary>
/// Sign-in in three steps: the server address (probed before anything else), then username/password or Quick Connect.
/// Nothing is stored here; <see cref="SignedIn"/> hands the session to the app, which saves it.
/// </summary>
public sealed partial class LoginViewModel : ObservableObject
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    private readonly ServerProbe _probe;
    private readonly Func<Uri, JellyfinAuthenticator> _authenticatorFor;
    private readonly TimeProvider _time;
    private readonly UiContext _ui = UiContext.Capture();
    private PublicServerInfo? _server;
    private QuickConnectSession? _quickConnect;

    /// <param name="authenticatorFor">The authenticator for one attempt (a password sign-in, or one Quick Connect
    /// session) at the probed server's address.</param>
    public LoginViewModel(ServerProbe probe, Func<Uri, JellyfinAuthenticator> authenticatorFor, TimeProvider time, string? message, string? lastServer)
    {
        _probe = probe;
        _authenticatorFor = authenticatorFor;
        _time = time;
        ErrorMessage = message;
        ServerAddress = lastServer ?? "";
    }

    /// <summary>Raised once, on a successful sign-in.</summary>
    public event Action<JellyfinSession, PublicServerInfo>? SignedIn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsServerStep), nameof(IsCredentialsStep), nameof(IsQuickConnectStep))]
    public partial LoginStep Step { get; private set; }

    [ObservableProperty]
    public partial string ServerAddress { get; set; }

    [ObservableProperty]
    public partial string Username { get; set; } = "";

    [ObservableProperty]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    public partial string? ServerName { get; private set; }

    [ObservableProperty]
    public partial string? QuickConnectCode { get; private set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand), nameof(SignInCommand), nameof(StartQuickConnectCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartQuickConnectCommand))]
    public partial bool IsQuickConnectAvailable { get; private set; }

    public bool IsServerStep => Step == LoginStep.Server;
    public bool IsCredentialsStep => Step == LoginStep.Credentials;
    public bool IsQuickConnectStep => Step == LoginStep.QuickConnect;

    private bool NotBusy => !IsBusy;
    private bool CanStartQuickConnect => !IsBusy && IsQuickConnectAvailable;

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task ConnectAsync() => Busy(async () =>
    {
        try
        {
            _server = await _probe.ProbeAsync(ServerAddress, CancellationToken.None);
        }
        catch (ServerProbeException e)
        {
            ErrorMessage = e.Reason switch
            {
                ProbeFailure.InvalidAddress => "That doesn't look like a server address.",
                ProbeFailure.Unreachable => "Can't reach that server. Check the address and that it's running.",
                ProbeFailure.NotJellyfin => "That address answered, but it isn't a Jellyfin server.",
                _ => e.Message,
            };
            return;
        }
        ServerName = _server.ServerName;
        ServerAddress = _server.ServerUri.ToString();
        IsQuickConnectAvailable = _server.QuickConnectEnabled;
        Step = LoginStep.Credentials;
    });

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task SignInAsync() => Busy(async () =>
    {
        if (_server is null) return;
        if (string.IsNullOrWhiteSpace(Username))
        {
            ErrorMessage = "Enter your username.";
            return;
        }
        try
        {
            var session = await _authenticatorFor(_server.ServerUri).LoginAsync(_server.ServerUri, Username.Trim(), Password, CancellationToken.None);
            Complete(session);
        }
        catch (AuthExpiredException)
        {
            ErrorMessage = "Wrong username or password.";
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            ErrorMessage = $"Can't reach {_server.ServerName}.";
        }
        catch (Exception e) when (ServerErrors.IsUnexpectedReply(e))
        {
            ErrorMessage = "Sign-in failed: the server sent an unexpected reply.";
        }
    });

    [RelayCommand(CanExecute = nameof(CanStartQuickConnect))]
    private Task StartQuickConnectAsync() => Busy(async () =>
    {
        if (_server is null) return;
        try
        {
            var auth = _authenticatorFor(_server.ServerUri);
            var code = await auth.InitiateQuickConnectAsync(_server.ServerUri, CancellationToken.None);
            QuickConnectCode = code.Code;
            Step = LoginStep.QuickConnect;
            _quickConnect = new QuickConnectSession(this, auth, _server.ServerUri, code.Secret);
        }
        catch (QuickConnectUnavailableException)
        {
            ErrorMessage = "Quick Connect is turned off on this server.";
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            ErrorMessage = $"Can't reach {_server.ServerName}.";
        }
        catch (Exception e) when (ServerErrors.IsUnexpectedReply(e))
        {
            ErrorMessage = "Quick Connect failed: the server sent an unexpected reply.";
        }
    });

    [RelayCommand]
    private void CancelQuickConnect()
    {
        StopQuickConnect();
        Step = LoginStep.Credentials;
    }

    [RelayCommand]
    private void ChangeServer()
    {
        StopQuickConnect();
        Password = "";
        ErrorMessage = null;
        Step = LoginStep.Server;
    }

    /// <summary>Test hook: the Quick Connect poll in flight, if any.</summary>
    internal Task PollingSettled() => _quickConnect?.InFlight ?? Task.CompletedTask;

    private void StopQuickConnect()
    {
        _quickConnect?.Dispose();
        _quickConnect = null;
        QuickConnectCode = null;
    }

    private void Complete(JellyfinSession session)
    {
        StopQuickConnect();
        ErrorMessage = null;
        SignedIn?.Invoke(session, _server!);
    }

    private async Task Busy(Func<Task> work)
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await work();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnUi(Action action) => _ui.Run(action);

    /// <summary>Polls every <see cref="PollInterval"/> until approved or disposed. A one-shot timer re-armed after each
    /// poll, so polls never overlap on a slow server.</summary>
    private sealed class QuickConnectSession : IDisposable
    {
        private readonly LoginViewModel _owner;
        private readonly JellyfinAuthenticator _auth;
        private readonly Uri _server;
        private readonly string _secret;
        private readonly CancellationTokenSource _cts = new();
        private readonly ITimer _timer;

        public QuickConnectSession(LoginViewModel owner, JellyfinAuthenticator auth, Uri server, string secret)
        {
            _owner = owner;
            _auth = auth;
            _server = server;
            _secret = secret;
            _timer = owner._time.CreateTimer(_ => owner.OnUi(() => InFlight = PollAsync()), null, PollInterval, Timeout.InfiniteTimeSpan);
        }

        public Task? InFlight { get; private set; }

        public void Dispose()
        {
            _cts.Cancel();
            _timer.Dispose();
            _cts.Dispose();
        }

        private async Task PollAsync()
        {
            if (_cts.IsCancellationRequested) return;
            var ct = _cts.Token; // taken once: the source may be disposed while this poll is in flight
            try
            {
                if (await _auth.IsQuickConnectApprovedAsync(_server, _secret, ct))
                {
                    var session = await _auth.CompleteQuickConnectAsync(_server, _secret, ct);
                    if (!_cts.IsCancellationRequested) _owner.Complete(session);
                    return;
                }
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is HttpRequestException { StatusCode: null } or OperationCanceledException)
            {
                // A network blip or an HTTP timeout (not our own cancellation, handled above): keep polling.
            }
            catch (Exception)
            {
                _owner.StopQuickConnect();
                _owner.Step = LoginStep.Credentials;
                _owner.ErrorMessage = "Quick Connect stopped. Start it again.";
                return;
            }
            if (!_cts.IsCancellationRequested) _timer.Change(PollInterval, Timeout.InfiniteTimeSpan);
        }
    }
}
