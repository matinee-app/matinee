using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Navigation;
using Matinee.Core.Account;

namespace Matinee.App.Tests;

/// <summary>An <see cref="ISecretStore"/> in memory. <see cref="LegacyToken"/> stands for the pre-profiles token.bin.</summary>
public sealed class InMemorySecretStore(string? legacyToken = null) : ISecretStore
{
    private readonly Dictionary<string, string> _tokens = [];

    public string? LegacyToken { get; } = legacyToken;
    public IReadOnlyDictionary<string, string> Tokens => _tokens;

    public string? ReadToken(string signInId) => _tokens.GetValueOrDefault(signInId);
    public void WriteToken(string signInId, string token) => _tokens[signInId] = token;
    public void DeleteToken(string signInId) => _tokens.Remove(signInId);

    public bool AdoptLegacyToken(string signInId)
    {
        if (LegacyToken is not { } token) return false;
        _tokens[signInId] = token;
        return true;
    }
}

/// <summary>An <see cref="ISecretStore"/> whose writes and deletes fail (DPAPI or disk trouble); reads and adopting work.</summary>
public sealed class FailingSecretStore(string? legacyToken = null) : ISecretStore
{
    private readonly Dictionary<string, string> _tokens = [];

    public string? ReadToken(string signInId) => _tokens.GetValueOrDefault(signInId);
    public void WriteToken(string signInId, string token) => throw new System.Security.Cryptography.CryptographicException("DPAPI failed");
    public void DeleteToken(string signInId) => throw new IOException("the token file is locked");

    public bool AdoptLegacyToken(string signInId)
    {
        if (legacyToken is not { } token) return false;
        _tokens[signInId] = token;
        return true;
    }
}

public static class LegacySeed
{
    /// <summary>Writes a pre-profiles <c>account.json</c> into <paramref name="dir"/>, as the previous version did.
    /// Pair it with <c>new InMemorySecretStore("tok-abc")</c> for its token.bin; startup migrates both.</summary>
    public static void SeedLegacyAccount(string dir, string serverUri = "http://jellyfin.example.com:8096/", string serverName = "Pi",
        string userId = "user-1", string userName = "alex") =>
        File.WriteAllText(System.IO.Path.Combine(dir, "account.json"),
            $$"""{"ServerUri":"{{serverUri}}","ServerName":"{{serverName}}","UserId":"{{userId}}","UserName":"{{userName}}"}""");
}

/// <summary>A temp data directory, deleted on dispose.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
    }
}

/// <summary>A <see cref="RootViewModel"/> whose login/shell factories count calls and record the login message.</summary>
public sealed class RootProbe
{
    private sealed class Screen : ObservableObject;

    public int LoginShown;
    public int ShellShown;
    public string? LastLoginMessage;

    public RootViewModel Root { get; }

    public RootProbe() => Root = new RootViewModel(
        request =>
        {
            Interlocked.Increment(ref LoginShown);
            LastLoginMessage = request.Message;
            return new Screen();
        },
        () =>
        {
            Interlocked.Increment(ref ShellShown);
            return new Screen();
        },
        TimeProvider.System);
}

/// <summary>An <see cref="Features.Shell.IAccounts"/> that lists <paramref name="signedIn"/> and records what it's asked.</summary>
public sealed class FakeAccounts(params Features.Shell.AccountEntry[] signedIn) : ObservableObject, Features.Shell.IAccounts
{
    public List<string> SignedOut { get; } = [];
    public List<(string Title, string Message, string ConfirmLabel)> Asked { get; } = [];
    public bool Answer { get; set; }
    public int Added { get; private set; }
    public IReadOnlyList<Features.Shell.AccountEntry> SignedIn { get; private set; } = signedIn;
    public Features.Shell.AccountEntry? Current => SignedIn.FirstOrDefault(a => a.IsCurrent);
    public bool IsBusy { get; private set; }
    public string? SigningOutId { get; private set; }
    public IReadOnlyList<Features.Shell.AccountEntry> NotSignedIn { get; private set; } = [];
    public string? RemovingId { get; private set; }
    public List<string> SignedInTo { get; } = [];
    public List<string> Removed { get; } = [];
    public List<string> Switched { get; } = [];

    public void SignIn(string accountId) => SignedInTo.Add(accountId);

    public Task RemoveAsync(string accountId)
    {
        Removed.Add(accountId);
        return Task.CompletedTask;
    }

    /// <summary>Replaces the signed-out list and raises PropertyChanged, as the real service does.</summary>
    public void SetNotSignedIn(params Features.Shell.AccountEntry[] entries)
    {
        NotSignedIn = entries;
        OnPropertyChanged(nameof(NotSignedIn));
    }

    public void SetRemoving(bool busy, string? removingId)
    {
        IsBusy = busy;
        RemovingId = removingId;
        OnPropertyChanged(nameof(RemovingId));
        OnPropertyChanged(nameof(IsBusy));
    }
    public Task SwitchToAsync(string accountId)
    {
        Switched.Add(accountId);
        return Task.CompletedTask;
    }
    public void AddServer() => Added++;

    public Task SignOutAsync(string accountId)
    {
        SignedOut.Add(accountId);
        return Task.CompletedTask;
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel)
    {
        Asked.Add((title, message, confirmLabel));
        return Task.FromResult(Answer);
    }

    /// <summary>Replaces the list and raises PropertyChanged, as the real service does when its snapshot changes.</summary>
    public void Set(params Features.Shell.AccountEntry[] entries)
    {
        SignedIn = entries;
        OnPropertyChanged(nameof(SignedIn));
        OnPropertyChanged(nameof(Current));
    }

    public void SetBusy(bool busy, string? signingOutId = null)
    {
        IsBusy = busy;
        SigningOutId = signingOutId;
        OnPropertyChanged(nameof(SigningOutId));
        OnPropertyChanged(nameof(IsBusy));
    }
}

public static class StoreDrain
{
    /// <summary>Waits for every track-memory save already started: saves run one at a time in call order, so one more
    /// ends after them.</summary>
    public static void Drain(this Core.Tracks.TrackMemoryStore memory) =>
        memory.TrySaveAsync().WaitAsync(Wait.DefaultTimeout).GetAwaiter().GetResult();
}

/// <summary>A server that never answers: each request ends only when it's cancelled.</summary>
public sealed class SilentHandler : HttpMessageHandler
{
    private int _requests;

    /// <summary>How many requests have arrived.</summary>
    public int Requests => Volatile.Read(ref _requests);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requests);
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new OperationCanceledException(cancellationToken);
    }
}

/// <summary>Holds the signed-in account's next grid write until a change of session waits for it (<see
/// cref="Core.Settings.GridStateStore.Flush"/> blocks the UI thread), or, were there no such wait, until that change has
/// moved on without it. The app then waits as long as the write takes, not its usual 2 s. Make it on the UI thread.</summary>
internal sealed class HeldGridWrite : IDisposable
{
    private readonly ManualResetEventSlim _changing = new();
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HeldGridWrite(AppServices services)
    {
        var ui = Thread.CurrentThread;
        services.FlushTimeout = Timeout.InfiniteTimeSpan;
        services.Accounts.PropertyChanged += (_, _) =>
        {
            if (services.Accounts.IsBusy) _changing.Set();
        };
        services.SignedInState!.Grids.BeforeQueryWrite = () =>
        {
            _started.TrySetResult();
            _changing.Wait();
            SpinWait.SpinUntil(() => ui.ThreadState.HasFlag(ThreadState.WaitSleepJoin));
        };
    }

    /// <summary>Done once the write has its turn and is held.</summary>
    public Task Started => _started.Task;

    public void Dispose() => _changing.Set();
}
