using System.Runtime.Versioning;
using System.Text;
using Matinee.App.Platform.Windows;

namespace Matinee.App.Tests;

[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private string TokenFile => Path.Combine(_dir.Path, "token.bin");

    public void Dispose() => _dir.Dispose();

    [WindowsFact("DPAPI")]
    public void DpapiRoundTrip()
    {
        new DpapiSecretStore(_dir.Path).WriteToken("tok-abc-123");

        Assert.Equal("tok-abc-123", new DpapiSecretStore(_dir.Path).ReadToken());
    }

    [WindowsFact("DPAPI")]
    public void MissingTokenReadsAsNull() => Assert.Null(new DpapiSecretStore(_dir.Path).ReadToken());

    [WindowsFact("DPAPI")]
    public void DpapiCorruptFileReadsAsNull()
    {
        File.WriteAllBytes(TokenFile, [1, 2, 3, 4]);

        Assert.Null(new DpapiSecretStore(_dir.Path).ReadToken());
    }

    [WindowsFact("DPAPI")]
    public void DpapiFileIsNotPlaintext()
    {
        new DpapiSecretStore(_dir.Path).WriteToken("tok-abc-123");

        var bytes = File.ReadAllBytes(TokenFile);
        Assert.DoesNotContain("tok-abc-123", Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain("tok-abc-123", Encoding.Unicode.GetString(bytes));
    }

    [WindowsFact("DPAPI")]
    public void DeleteRemovesToken()
    {
        var store = new DpapiSecretStore(_dir.Path);
        store.WriteToken("tok");

        store.DeleteToken();
        store.DeleteToken(); // idempotent

        Assert.Null(store.ReadToken());
    }

    private const string IdA = "0123456789abcdef0123456789abcdef";
    private const string IdB = "fedcba9876543210fedcba9876543210";

    [WindowsFact("DPAPI")]
    public void KeyedTokensDoNotOverwriteEachOther()
    {
        var store = new DpapiSecretStore(_dir.Path);
        store.WriteToken(IdA, "tok-a");
        store.WriteToken(IdB, "tok-b");

        Assert.Equal("tok-a", store.ReadToken(IdA));
        Assert.Equal("tok-b", store.ReadToken(IdB));
        store.DeleteToken(IdA);
        Assert.Null(store.ReadToken(IdA));
        Assert.Equal("tok-b", store.ReadToken(IdB));
    }

    [WindowsFact("DPAPI")]
    public void RejectsSignInIdsThatAreNotGuids()
    {
        var store = new DpapiSecretStore(_dir.Path);

        Assert.Throws<ArgumentException>(() => store.WriteToken("..\\x", "t"));
        Assert.Throws<ArgumentException>(() => store.ReadToken("..\\x"));
        Assert.Throws<ArgumentException>(() => store.DeleteToken("..\\x"));
        Assert.Throws<ArgumentException>(() => store.AdoptLegacyToken("..\\x"));
    }

    [WindowsFact("DPAPI")]
    public void AdoptLegacyTokenCopiesAndKeepsTheOriginal()
    {
        var store = new DpapiSecretStore(_dir.Path);
        store.WriteToken("legacy-tok");

        Assert.True(store.AdoptLegacyToken(IdA));

        Assert.Equal("legacy-tok", store.ReadToken(IdA));
        Assert.True(File.Exists(TokenFile));
        Assert.Equal("legacy-tok", store.ReadToken());
    }

    [Fact]
    public void AdoptLegacyTokenWithoutOneIsFalse()
    {
        var store = new DpapiSecretStore(_dir.Path);

        Assert.False(store.AdoptLegacyToken(IdA));
        Assert.Null(store.ReadToken(IdA));
    }
}
