using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Matinee.App.Platform.Windows;

namespace Matinee.App.Tests;

[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private string TokenFile => Path.Combine(_dir.Path, "token.bin");

    public void Dispose() => _dir.Dispose();

    private const string IdA = "0123456789abcdef0123456789abcdef";
    private const string IdB = "fedcba9876543210fedcba9876543210";
    private string KeyedFile => Path.Combine(_dir.Path, "secrets", IdA + ".bin");

    /// <summary>A token.bin as the pre-profiles version wrote it: same entropy and scope.</summary>
    private void WriteLegacyToken(string token) => File.WriteAllBytes(TokenFile,
        ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes("Matinee.v1"), DataProtectionScope.CurrentUser));

    [WindowsFact("DPAPI")]
    public void DpapiRoundTrip()
    {
        new DpapiSecretStore(_dir.Path).WriteToken(IdA, "tok-abc-123");

        Assert.Equal("tok-abc-123", new DpapiSecretStore(_dir.Path).ReadToken(IdA));
    }

    [WindowsFact("DPAPI")]
    public void MissingTokenReadsAsNull() => Assert.Null(new DpapiSecretStore(_dir.Path).ReadToken(IdA));

    [WindowsFact("DPAPI")]
    public void DpapiCorruptFileReadsAsNull()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(KeyedFile)!);
        File.WriteAllBytes(KeyedFile, [1, 2, 3, 4]);

        Assert.Null(new DpapiSecretStore(_dir.Path).ReadToken(IdA));
    }

    [WindowsFact("DPAPI")]
    public void DpapiFileIsNotPlaintext()
    {
        new DpapiSecretStore(_dir.Path).WriteToken(IdA, "tok-abc-123");

        var bytes = File.ReadAllBytes(KeyedFile);
        Assert.DoesNotContain("tok-abc-123", Encoding.UTF8.GetString(bytes));
        Assert.DoesNotContain("tok-abc-123", Encoding.Unicode.GetString(bytes));
    }

    [WindowsFact("DPAPI")]
    public void DeleteRemovesToken()
    {
        var store = new DpapiSecretStore(_dir.Path);
        store.WriteToken(IdA, "tok");

        store.DeleteToken(IdA);
        store.DeleteToken(IdA); // idempotent

        Assert.Null(store.ReadToken(IdA));
    }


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
        WriteLegacyToken("legacy-tok");
        var original = File.ReadAllBytes(TokenFile);
        var store = new DpapiSecretStore(_dir.Path);

        Assert.True(store.AdoptLegacyToken(IdA));

        Assert.Equal("legacy-tok", store.ReadToken(IdA));
        Assert.Equal(original, File.ReadAllBytes(TokenFile));
    }

    [WindowsFact("DPAPI")]
    public void ALockedLegacyTokenThrowsRatherThanReadingAsNone()
    {
        WriteLegacyToken("legacy-tok");
        var store = new DpapiSecretStore(_dir.Path);

        using (new FileStream(TokenFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => store.AdoptLegacyToken(IdA));

        Assert.Null(store.ReadToken(IdA));
    }

    [Fact]
    public void AdoptLegacyTokenWithoutOneIsFalse()
    {
        var store = new DpapiSecretStore(_dir.Path);

        Assert.False(store.AdoptLegacyToken(IdA));
        Assert.Null(store.ReadToken(IdA));
    }
}
