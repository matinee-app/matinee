using Matinee.Core.Account;
using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class LegacyMigrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));

    private const string AccountJson = """{"ServerUri":"http://jellyfin.local:8096/","ServerName":"Home","UserId":"user-alex","UserName":"alex"}""";
    private const string TrackJson = """{"series-1":{"Audio":"jpn","Subtitle":"eng"}}""";
    private const string UiJson = """{"Window":null,"Queries":{"lib-1":{"Sort":"DateAdded","Descending":true,"UnwatchedOnly":true,"FavoritesOnly":false}}}""";
    private const string OldDevice = "0123456789abcdef0123456789abcdef";
    private static readonly LibraryQuery SavedQuery = new(LibrarySort.DateAdded, true, true, false);

    public LegacyMigrationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string Path_(string name) => Path.Combine(_dir, name);

    private void Write(string name, string content) => File.WriteAllText(Path_(name), content);

    private ProfileStore Profiles() => new(_dir);

    private sealed class FakeSecrets : ISecretStore
    {
        public string? Legacy { get; set; }
        public Dictionary<string, string> Tokens { get; } = [];
        public Exception? AdoptFailure { get; set; }

        public string? ReadToken(string signInId) => Tokens.GetValueOrDefault(signInId);
        public void WriteToken(string signInId, string token) => Tokens[signInId] = token;
        public void DeleteToken(string signInId) => Tokens.Remove(signInId);

        public bool AdoptLegacyToken(string signInId)
        {
            if (AdoptFailure is { } failure)
            {
                AdoptFailure = null;
                throw failure;
            }
            if (Legacy is null) return false;
            Tokens[signInId] = Legacy;
            return true;
        }
    }

    [Fact]
    public void MigratesAFullOldLayout()
    {
        Write("account.json", AccountJson);
        Write("device.json", $$"""{"DeviceId":"{{OldDevice}}"}""");
        Write("track-memory.json", TrackJson);
        Write("ui-state.json", UiJson);
        var secrets = new FakeSecrets { Legacy = "tok" };
        var profiles = Profiles();

        Assert.True(LegacyMigration.RunIfNeeded(_dir, profiles, secrets));

        var (profile, account) = profiles.Load().Current!.Value;
        Assert.Equal("alex", profile.Name);
        Assert.Equal(new Uri("http://jellyfin.local:8096/"), account.ServerUri);
        Assert.Equal("user-alex", account.UserId);
        Assert.Equal(OldDevice, account.DeviceId);
        Assert.Null(account.ServerId);
        Assert.Equal("tok", secrets.Tokens[account.SignInId]);
        var folder = profiles.AccountDirectory(account.Id);
        Assert.Equal(TrackJson, File.ReadAllText(Path.Combine(folder, "track-memory.json")));
        Assert.Equal(SavedQuery, new GridStateStore(folder).QueryFor("lib-1"));
    }

    [Fact]
    public void MigrationLeavesOldFilesInPlace()
    {
        var files = new Dictionary<string, string>
        {
            ["account.json"] = AccountJson, ["device.json"] = $$"""{"DeviceId":"{{OldDevice}}"}""",
            ["track-memory.json"] = TrackJson, ["ui-state.json"] = UiJson,
        };
        foreach (var (name, content) in files) Write(name, content);
        var before = files.Keys.ToDictionary(n => n, n => File.ReadAllBytes(Path_(n)));
        var secrets = new FakeSecrets { Legacy = "tok" };

        Assert.True(LegacyMigration.RunIfNeeded(_dir, Profiles(), secrets));

        foreach (var name in files.Keys) Assert.Equal(before[name], File.ReadAllBytes(Path_(name)));
        Assert.Equal("tok", secrets.Legacy);
    }

    [Fact]
    public void NoTokenStillMigratesTheAccount()
    {
        Write("account.json", AccountJson);
        var secrets = new FakeSecrets();
        var profiles = Profiles();

        Assert.True(LegacyMigration.RunIfNeeded(_dir, profiles, secrets));

        var account = profiles.Load().Current!.Value.Account;
        Assert.Empty(secrets.Tokens);
        Assert.True(StorageIds.IsValid(account.DeviceId));
    }

    [Fact]
    public void NonGuidDeviceIdGetsANewOne()
    {
        Write("account.json", AccountJson);
        Write("device.json", """{"DeviceId":"..\\..\\x"}""");
        var profiles = Profiles();

        Assert.True(LegacyMigration.RunIfNeeded(_dir, profiles, new FakeSecrets()));

        Assert.True(StorageIds.IsValid(profiles.Load().Current!.Value.Account.DeviceId));
    }

    [Fact]
    public void ABlankUserNameGivesTheProfileTheFallbackName()
    {
        Write("account.json", """{"ServerUri":"http://jellyfin.local:8096/","ServerName":"Home","UserId":"user-alex","UserName":""}""");
        var profiles = Profiles();

        Assert.True(LegacyMigration.RunIfNeeded(_dir, profiles, new FakeSecrets()));

        Assert.Equal("Me", profiles.Load().Current!.Value.Profile.Name);
    }

    [Fact]
    public void NoAccountFileMigratesNothing()
    {
        Assert.False(LegacyMigration.RunIfNeeded(_dir, Profiles(), new FakeSecrets()));
        Assert.False(File.Exists(Path_("profiles.json")));
    }

    [Fact]
    public void CorruptAccountFileMigratesNothing()
    {
        Write("account.json", "{ not json");

        Assert.False(LegacyMigration.RunIfNeeded(_dir, Profiles(), new FakeSecrets()));
        Assert.False(File.Exists(Path_("profiles.json")));
    }

    [Fact]
    public void AnAccountFileWithoutAnAddressMigratesNothing()
    {
        Write("account.json", "{}");

        Assert.False(LegacyMigration.RunIfNeeded(_dir, Profiles(), new FakeSecrets()));
        Assert.False(File.Exists(Path_("profiles.json")));
    }

    [Fact]
    public void ExistingProfilesFileSkipsMigration()
    {
        Write("account.json", AccountJson);
        Write("profiles.json", """{"version":1,"profiles":[]}""");
        var secrets = new FakeSecrets { Legacy = "tok" };

        Assert.False(LegacyMigration.RunIfNeeded(_dir, Profiles(), secrets));
        Assert.Empty(secrets.Tokens);
        Assert.Equal("""{"version":1,"profiles":[]}""", File.ReadAllText(Path_("profiles.json")));
    }

    [Fact]
    public void FailureBeforeCommitRetriesCleanly()
    {
        Write("account.json", AccountJson);
        var secrets = new FakeSecrets { Legacy = "tok", AdoptFailure = new IOException("locked") };
        var profiles = Profiles();

        Assert.False(LegacyMigration.RunIfNeeded(_dir, profiles, secrets));
        Assert.False(File.Exists(Path_("profiles.json")));

        Assert.True(LegacyMigration.RunIfNeeded(_dir, profiles, secrets));
        var account = profiles.Load().Current!.Value.Account;
        Assert.Equal(account.SignInId, Assert.Single(secrets.Tokens).Key);
        Assert.Equal("tok", secrets.Tokens[account.SignInId]);
    }

    [Fact]
    public void EachFailureIsLogged()
    {
        Write("account.json", AccountJson);
        var locked = new IOException("locked");
        var logged = new List<Exception>();

        Assert.False(LegacyMigration.RunIfNeeded(_dir, Profiles(), new FakeSecrets { AdoptFailure = locked }, logged.Add));

        Assert.Same(locked, Assert.Single(logged));
    }

    [Fact]
    public void ALockedAccountFileIsAFailureNotNothingToMigrate()
    {
        Write("account.json", AccountJson);
        var profiles = Profiles();
        var logged = new List<Exception>();

        using (new FileStream(Path_("account.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(LegacyMigration.RunIfNeeded(_dir, profiles, new FakeSecrets(), logged.Add));
            Assert.False(File.Exists(Path_("profiles.json")));
        }

        Assert.IsAssignableFrom<IOException>(Assert.Single(logged));
        Assert.True(LegacyMigration.RunIfNeeded(_dir, profiles, new FakeSecrets()));
    }

    [Fact]
    public void AnAccountWithoutAUserIdMigratesNothingAndAdoptsNoToken()
    {
        Write("account.json", """{"ServerUri":"http://jellyfin.local:8096/","ServerName":"Home","UserId":null,"UserName":"alex"}""");
        var secrets = new FakeSecrets { Legacy = "tok" };

        Assert.False(LegacyMigration.RunIfNeeded(_dir, Profiles(), secrets));

        Assert.Empty(secrets.Tokens);
        Assert.False(File.Exists(Path_("profiles.json")));
    }

    [Fact]
    public void ALockedDeviceFileRetriesAndKeepsTheOldDeviceId()
    {
        Write("account.json", AccountJson);
        Write("device.json", $$"""{"DeviceId":"{{OldDevice}}"}""");
        var profiles = Profiles();

        using (new FileStream(Path_("device.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(LegacyMigration.RunIfNeeded(_dir, profiles, new FakeSecrets()));
            Assert.False(File.Exists(Path_("profiles.json")));
        }

        Assert.True(LegacyMigration.RunIfNeeded(_dir, profiles, new FakeSecrets()));
        Assert.Equal(OldDevice, profiles.Load().Current!.Value.Account.DeviceId);
    }

    [Fact]
    public void ALockedUiStateFileRetriesAndKeepsTheQueries()
    {
        Write("account.json", AccountJson);
        Write("ui-state.json", UiJson);
        var profiles = Profiles();

        using (new FileStream(Path_("ui-state.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(LegacyMigration.RunIfNeeded(_dir, profiles, new FakeSecrets()));
            Assert.False(File.Exists(Path_("profiles.json")));
        }

        Assert.True(LegacyMigration.RunIfNeeded(_dir, profiles, new FakeSecrets()));
        var folder = profiles.AccountDirectory(profiles.Load().Current!.Value.Account.Id);
        Assert.Equal(SavedQuery, new GridStateStore(folder).QueryFor("lib-1"));
    }

    [Theory]
    [InlineData("jellyfin.local")]
    [InlineData("ftp://jellyfin.local/")]
    public void AnAddressThatIsNotAbsoluteHttpMigratesNothing(string address)
    {
        Write("account.json", $$"""{"ServerUri":"{{address}}","ServerName":"Home","UserId":"user-alex","UserName":"alex"}""");

        Assert.False(LegacyMigration.RunIfNeeded(_dir, Profiles(), new FakeSecrets()));
        Assert.False(File.Exists(Path_("profiles.json")));
    }
}
