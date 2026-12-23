using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.Jellyfin;
using Matinee.Core.Threading;

namespace Matinee.App.Features.Login;

public enum LoginStep { Server, Credentials, QuickConnect }

/// <summary>One sign-in attempt: the authenticator it uses and the device id that authenticator sends.</summary>
public sealed record LoginAttempt(JellyfinAuthenticator Auth, string DeviceId);

/// <summary>
/// Sign-in in three steps: the server address (probed before anything else), then username/password or Quick Connect.
/// The address stays visible, locked, on the later steps; Change server unlocks it.
/// Nothing is stored here; <see cref="SignedIn"/> hands the session to the app, which saves it.
/// </summary>
public sealed partial class LoginViewModel : ObservableObject, IBackNavigable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    private readonly ServerProbe _probe;
    private readonly Func<Uri, string?, LoginAttempt> _attemptFor;
    private readonly TimeProvider _time;
    private readonly UiContext _ui = UiContext.Capture();
    private readonly Action? _cancel;
    private PublicServerInfo? _server;
    private QuickConnectSession? _quickConnect;

    /// <param name="attemptFor">One attempt (a password sign-in, or one Quick Connect session) at the probed server's
    /// address, for the trimmed user name typed (null for Quick Connect).</param>
    public LoginViewModel(ServerProbe probe, Func<Uri, string?, LoginAttempt> attemptFor, TimeProvider time, LoginRequest request)
    {
        _probe = probe;
        _attemptFor = attemptFor;
        _time = time;
        _cancel = request.Cancel;
        _switchProfile = request.SwitchProfile;
        ErrorMessage = request.Message;
        ServerAddress = request.Prefill?.ServerUri.ToString() ?? "";
    }

    /// <summary>Logs a failure whose message doesn't say why (area, error).</summary>
    public Action<string, Exception>? LogError { get; init; }

    /// <summary>Raised once, on a successful sign-in, with the device id the token was issued to.</summary>
    public event Action<JellyfinSession, PublicServerInfo, string>? SignedIn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsServerStep), nameof(IsServerLocked), nameof(IsCredentialsStep), nameof(IsQuickConnectStep))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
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

    /// <summary>Past the server step: the probed address stays on screen, read only, until Change server.</summary>
    public bool IsServerLocked => !IsServerStep;
    public bool IsCredentialsStep => Step == LoginStep.Credentials;
    public bool IsQuickConnectStep => Step == LoginStep.QuickConnect;

    private bool NotBusy => !IsBusy;
    private bool CanConnect => !IsBusy && IsServerStep;
    private bool CanStartQuickConnect => !IsBusy && IsQuickConnectAvailable;

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private Task ConnectAsync() => Busy(async () =>
    {
        try
        {
            _server = await _probe.ProbeAsync(ServerAddress, CancellationToken.None);
        }
        catch (ServerProbeException e)
        {
            if (e.InnerException is not null) LogError?.Invoke("login", e); // a certificate, a name that isn't known, a refusal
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
            var userName = Username.Trim();
            var attempt = _attemptFor(_server.ServerUri, userName);
            var session = await attempt.Auth.LoginAsync(_server.ServerUri, userName, Password, CancellationToken.None);
            Complete(session, attempt.DeviceId);
        }
        catch (AuthExpiredException)
        {
            ErrorMessage = "Wrong username or password.";
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            LogError?.Invoke("login", e);
            ErrorMessage = $"Can't reach {_server.ServerName}.";
        }
        catch (Exception e) when (ServerErrors.IsUnexpectedReply(e))
        {
            LogError?.Invoke("login", e);
            ErrorMessage = "Sign-in failed: the server sent an unexpected reply.";
        }
    });

    [RelayCommand(CanExecute = nameof(CanStartQuickConnect))]
    private Task StartQuickConnectAsync() => Busy(async () =>
    {
        if (_server is null) return;
        try
        {
            var attempt = _attemptFor(_server.ServerUri, null);
            var code = await attempt.Auth.InitiateQuickConnectAsync(_server.ServerUri, CancellationToken.None);
            QuickConnectCode = code.Code;
            Step = LoginStep.QuickConnect;
            _quickConnect = new QuickConnectSession(this, attempt, _server.ServerUri, code.Secret);
        }
        catch (QuickConnectUnavailableException)
        {
            ErrorMessage = "Quick Connect is turned off on this server.";
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            LogError?.Invoke("login", e);
            ErrorMessage = $"Can't reach {_server.ServerName}.";
        }
        catch (Exception e) when (ServerErrors.IsUnexpectedReply(e))
        {
            LogError?.Invoke("login", e);
            ErrorMessage = "Quick Connect failed: the server sent an unexpected reply.";
        }
    });

    [RelayCommand]
    private void CancelQuickConnect()
    {
        StopQuickConnect();
        Step = LoginStep.Credentials;
    }

    private readonly Action? _switchProfile;

    /// <summary>Whether the Switch profile button shows (other profiles exist, and this one has no account to go back
    /// to).</summary>
    public bool CanSwitchProfile => _switchProfile is not null;

    [RelayCommand]
    private void SwitchProfile()
    {
        StopQuickConnect();
        _switchProfile?.Invoke();
    }

    /// <summary>Whether there is somewhere to go back to (login opened over a signed-in shell).</summary>
    public bool CanCancel => _cancel is not null;

    // Back (Esc, Alt+Left, the back mouse button) leaves an Add-server login like its Cancel button, from any step; a
    // first-start or expired login has nowhere to go. _cancel never changes, so CanGoBack never raises PropertyChanged.
    bool IBackNavigable.CanGoBack => CanCancel;

    bool IBackNavigable.TryGoBack()
    {
        if (!CanCancel) return false;
        Cancel();
        return true;
    }

    [RelayCommand]
    private void Cancel()
    {
        StopQuickConnect();
        _cancel?.Invoke();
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

    private void Complete(JellyfinSession session, string deviceId)
    {
        StopQuickConnect();
        ErrorMessage = null;
        SignedIn?.Invoke(session, _server!, deviceId);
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
        private readonly LoginAttempt _attempt;
        private readonly Uri _server;
        private readonly string _secret;
        private readonly CancellationTokenSource _cts = new();
        private readonly ITimer _timer;

        public QuickConnectSession(LoginViewModel owner, LoginAttempt attempt, Uri server, string secret)
        {
            _owner = owner;
            _attempt = attempt;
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
                if (await _attempt.Auth.IsQuickConnectApprovedAsync(_server, _secret, ct))
                {
                    var session = await _attempt.Auth.CompleteQuickConnectAsync(_server, _secret, ct);
                    if (!_cts.IsCancellationRequested) _owner.Complete(session, _attempt.DeviceId);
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
            catch (Exception e)
            {
                _owner.LogError?.Invoke("login", e);
                _owner.StopQuickConnect();
                _owner.Step = LoginStep.Credentials;
                _owner.ErrorMessage = "Quick Connect stopped. Start it again.";
                return;
            }
            if (!_cts.IsCancellationRequested) _timer.Change(PollInterval, Timeout.InfiniteTimeSpan);
        }
    }
}
