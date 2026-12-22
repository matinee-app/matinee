using System.Security.Cryptography;
using System.Text;

namespace Matinee.Update.Tests;

public class ManifestVerifierTests
{
    private const string Manifest =
        """{"schema":1,"version":"0.7.0","tag":"v0.7.0","packages":{"win-x64":{"file":"a.zip","size":1234,"sha256":"aa","installer":{"file":"s.exe","size":12,"sha256":"bb"}}}}""";

    private static (byte[] Json, byte[] Signature, string PublicPem) Sign(string manifest)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var json = Encoding.UTF8.GetBytes(manifest);
        var signature = key.SignData(json, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return (json, signature, key.ExportSubjectPublicKeyInfoPem());
    }

    [Fact]
    public void VerifiesAndParsesASignedManifest()
    {
        var (json, signature, pem) = Sign(Manifest);

        var manifest = ManifestVerifier.VerifyAndParse(json, signature, pem);

        Assert.Equal(new AppVersion(0, 7, 0), manifest.Version);
        Assert.Equal("v0.7.0", manifest.Tag);
        Assert.Equal("aa", manifest.Packages["win-x64"].Sha256);
        Assert.Equal("a.zip", manifest.Packages["win-x64"].File);
        Assert.Equal(1234, manifest.Packages["win-x64"].Size);
    }

    [Fact]
    public void RejectsATamperedManifest()
    {
        var (json, signature, pem) = Sign(Manifest);
        json[^3] ^= 1;

        var e = Assert.Throws<UpdateCheckException>(() => ManifestVerifier.VerifyAndParse(json, signature, pem));
        Assert.Equal("signature", e.Message);
    }

    [Fact]
    public void RejectsASignatureFromAnotherKey()
    {
        var (json, signature, _) = Sign(Manifest);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.Throws<UpdateCheckException>(() =>
            ManifestVerifier.VerifyAndParse(json, signature, other.ExportSubjectPublicKeyInfoPem()));
    }

    [Fact]
    public void RejectsAGarbageSignatureOrKey()
    {
        var (json, _, pem) = Sign(Manifest);

        Assert.Throws<UpdateCheckException>(() => ManifestVerifier.VerifyAndParse(json, [1, 2, 3], pem));
        Assert.Throws<UpdateCheckException>(() => ManifestVerifier.VerifyAndParse(json, [1, 2, 3], "not a key"));
    }

    [Theory]
    [InlineData("\"packages\"", "packages")]                                               // not JSON
    [InlineData("\"schema\":1", "\"schema\":2")]
    [InlineData("\"version\":\"0.7.0\"", "\"version\":\"0.7.0-beta\"")]
    [InlineData(",\"sha256\":\"aa\"", "")]                                                // package without sha256
    [InlineData(",\"sha256\":\"bb\"", "")]                                                // installer without sha256
    [InlineData(",\"size\":12,", ",")]                                                    // installer without size
    [InlineData("{\"file\":\"s.exe\",\"size\":12,\"sha256\":\"bb\"}", "\"s.exe\"")]       // installer not an object
    public void RejectsABadManifest(string valid, string bad)
    {
        var json = Encoding.UTF8.GetBytes(Manifest.Replace(valid, bad));

        Assert.Throws<UpdateCheckException>(() => ReleaseManifest.Parse(json));
    }

    [Fact]
    public void ParsesAPackagesInstaller()
    {
        var json = """{"schema":1,"version":"0.12.0","tag":"v0.12.0","packages":{"win-x64":{"file":"Matinee-0.12.0-win-x64.zip","size":10,"sha256":"aa","installer":{"file":"Matinee-0.12.0-win-x64-setup.exe","size":12,"sha256":"bb"}}}}"""u8;
        var package = ReleaseManifest.Parse(json).Packages["win-x64"];
        Assert.Equal(new ManifestPackage("Matinee-0.12.0-win-x64-setup.exe", 12, "bb"), package.Installer);
    }

    [Fact]
    public void APackageWithoutAnInstallerStillParses() // schema-1 manifests from before this change
    {
        var json = """{"schema":1,"version":"0.11.1","tag":"v0.11.1","packages":{"win-x64":{"file":"a.zip","size":1,"sha256":"aa"}}}"""u8;
        Assert.Null(ReleaseManifest.Parse(json).Packages["win-x64"].Installer);
    }

    [Fact]
    public void TrustedKeyIsTheCommittedPublicKey()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "build", "release-signing.pub.pem")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var committed = File.ReadAllText(Path.Combine(dir.FullName, "build", "release-signing.pub.pem"));

        Assert.Equal(Normalise(committed), Normalise(TrustedKey.Pem));
    }

    private static string Normalise(string text) => text.Replace("\r\n", "\n").Trim();
}
