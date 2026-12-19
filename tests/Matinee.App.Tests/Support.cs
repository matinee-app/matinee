using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Navigation;
using Matinee.Core.Account;

namespace Matinee.App.Tests;

/// <summary>An <see cref="ISecretStore"/> in memory. The parameterless members work on the pre-profiles token.</summary>
public sealed class InMemorySecretStore(string? legacyToken = null) : ISecretStore
{
    private readonly Dictionary<string, string> _tokens = [];

    public string? LegacyToken { get; private set; } = legacyToken;
    public IReadOnlyDictionary<string, string> Tokens => _tokens;

    public string? ReadToken() => LegacyToken;
    public void WriteToken(string token) => LegacyToken = token;
    public void DeleteToken() => LegacyToken = null;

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

    public string? ReadToken() => legacyToken;
    public void WriteToken(string token) => throw new System.Security.Cryptography.CryptographicException("DPAPI failed");
    public void DeleteToken() => throw new IOException("token.bin is locked");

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
        message =>
        {
            Interlocked.Increment(ref LoginShown);
            LastLoginMessage = message;
            return new Screen();
        },
        () =>
        {
            Interlocked.Increment(ref ShellShown);
            return new Screen();
        },
        TimeProvider.System);
}
