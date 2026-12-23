using System.Text.Json;
using Matinee.Core.Account;

namespace Matinee.Core.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "profiles.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static SignInCandidate Candidate(string userName = "alex", string userId = "user-alex", string? serverId = "srv1",
        string uri = "http://jellyfin.local:8096/", string? deviceId = null) =>
        new(ServerTypes.Jellyfin, serverId, "Home", new Uri(uri), userId, userName, deviceId ?? Guid.NewGuid().ToString("N"));

    private static async Task<SignInPlan> SignInAsync(ProfileStore store, SignInCandidate candidate)
    {
        var plan = store.ResolveSignIn(candidate);
        await store.CommitSignInAsync(plan, T0, CancellationToken.None);
        return plan;
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    private void WriteFile(string json)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, json);
    }

    private static readonly string ProfileId = Guid.NewGuid().ToString("N");
    private static readonly string JellyfinId = Guid.NewGuid().ToString("N");
    private static readonly string OtherId = Guid.NewGuid().ToString("N");
    private static readonly string SignIn1 = Guid.NewGuid().ToString("N");
    private static readonly string SignIn2 = Guid.NewGuid().ToString("N");
    private static readonly string Device = Guid.NewGuid().ToString("N");

    private static string JellyfinAccountJson(string extra = "") => $$"""
        {
          "id": "{{JellyfinId}}",
          "serverType": "jellyfin",
          "serverId": null,
          "serverName": "Home",
          "serverUri": "http://jellyfin.local:8096/",
          "userId": "user-alex",
          "userName": "alex",
          "signInId": "{{SignIn1}}",
          "deviceId": "{{Device}}"{{extra}}
        }
        """;

    private static string FileWith(string accountsJson) => $$"""
        {
          "version": 1,
          "lastProfileId": "{{ProfileId}}",
          "futureTop": "t",
          "profiles": [
            {
              "id": "{{ProfileId}}",
              "name": "Mate",
              "lastAccountId": "{{JellyfinId}}",
              "futureProfile": [1, 2],
              "accounts": [ {{accountsJson}} ]
            }
          ]
        }
        """;

    private JsonElement Accounts()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
        return doc.RootElement.GetProperty("profiles")[0].GetProperty("accounts").Clone();
    }

    private static readonly string IdA = Guid.NewGuid().ToString("N");
    private static readonly string IdB = Guid.NewGuid().ToString("N");
    private static readonly string IdC = Guid.NewGuid().ToString("N");

    private static string AccountJson(string id, string? lastUsed) => $$"""
        {
          "id": "{{id}}", "serverType": "jellyfin", "serverId": null, "serverName": "Home",
          "serverUri": "http://jellyfin.local:8096/", "userId": "u-{{id}}", "userName": "n-{{id}}",
          "signInId": "{{SignIn1}}", "deviceId": "{{Device}}"{{(lastUsed is null ? "" : $", \"lastUsed\": \"{lastUsed}\"")}}
        }
        """;

    private static string ThreeAccountFile(string lastAccountId, string? usedA = null, string? usedB = null, string? usedC = null) => $$"""
        {
          "version": 1,
          "lastProfileId": "{{ProfileId}}",
          "profiles": [ { "id": "{{ProfileId}}", "name": "Mate", "lastAccountId": "{{lastAccountId}}",
            "accounts": [ {{AccountJson(IdA, usedA)}}, {{AccountJson(IdB, usedB)}}, {{AccountJson(IdC, usedC)}} ] } ]
        }
        """;

    private static string Stamp(DateTimeOffset t) => t.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    private static string[] Order(ProfileStore store) =>
        [.. store.Load().Profiles[0].ByRecency().Select(a => a.Id)];

    // Removing one account

    private static readonly string OtherProfileId = Guid.NewGuid().ToString("N");

    private static string TwoProfileFile() => $$"""
        {
          "version": 1,
          "lastProfileId": "{{ProfileId}}",
          "profiles": [
            { "id": "{{ProfileId}}", "name": "Mate", "lastAccountId": "{{IdA}}", "futureProfile": true,
              "accounts": [ {{AccountJson(IdA, null)}}, {{AccountJson(IdB, null).Replace("\"deviceId\"", "\"futureAccount\": 7, \"deviceId\"", StringComparison.Ordinal)}} ] },
            { "id": "{{OtherProfileId}}", "name": "Jill", "accounts": [ {{AccountJson(IdC, null)}} ] }
          ]
        }
        """;

    [Fact]
    public async Task RemovingAnAccountTakesItOutOfItsProfileOnly()
    {
        WriteFile(TwoProfileFile());
        var store = new ProfileStore(_dir);

        var removed = await store.RemoveAccountAsync(ProfileId, IdB, CancellationToken.None);

        Assert.Equal(IdB, removed?.Id);
        var profiles = store.Load().Profiles;
        Assert.Equal([IdA], profiles.Single(p => p.Id == ProfileId).Accounts.Select(a => a.Id));
        Assert.Equal([IdC], profiles.Single(p => p.Id == OtherProfileId).Accounts.Select(a => a.Id));
        Assert.Equal(IdA, profiles.Single(p => p.Id == ProfileId).LastAccountId);
    }

    [Fact]
    public async Task RemovingTheLastUsedAccountClearsTheProfilesLastAccount()
    {
        WriteFile(TwoProfileFile());
        var store = new ProfileStore(_dir);

        await store.RemoveAccountAsync(ProfileId, IdA, CancellationToken.None);

        var mate = store.Load().Profiles.Single(p => p.Id == ProfileId);
        Assert.Null(mate.LastAccountId);
        Assert.Equal([IdB], mate.Accounts.Select(a => a.Id));
    }

    [Theory]
    [InlineData("unknown account")]
    [InlineData("unknown profile")]
    [InlineData("another profile's account")]
    public async Task RemovingAnAccountTheProfileDoesNotHaveWritesNothing(string which)
    {
        WriteFile(TwoProfileFile());
        var before = File.ReadAllBytes(FilePath);
        var unknown = Guid.NewGuid().ToString("N");
        var (profileId, accountId) = which switch
        {
            "unknown account" => (ProfileId, unknown),
            "unknown profile" => (unknown, IdA),
            _ => (OtherProfileId, IdA),
        };

        Assert.Null(await new ProfileStore(_dir).RemoveAccountAsync(profileId, accountId, CancellationToken.None));
        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    [Fact]
    public async Task RemovingAnAccountKeepsUnknownMembers()
    {
        WriteFile(TwoProfileFile());

        await new ProfileStore(_dir).RemoveAccountAsync(ProfileId, IdA, CancellationToken.None);

        var text = File.ReadAllText(FilePath);
        Assert.Contains("\"futureProfile\": true", text);
        Assert.Contains("\"futureAccount\": 7", text);
    }

    [Fact]
    public void ByRecencyPutsNewestFirstThenLastAccountThenFileOrder()
    {
        WriteFile(ThreeAccountFile(IdA, usedB: Stamp(T0.AddMinutes(2)), usedC: Stamp(T0.AddMinutes(1))));
        Assert.Equal([IdB, IdC, IdA], Order(new ProfileStore(_dir)));

        WriteFile(ThreeAccountFile(IdC));
        Assert.Equal([IdC, IdA, IdB], Order(new ProfileStore(_dir)));
    }

    [Fact]
    public async Task MarkUsedWritesLastUsedAndLastAccountInOneWrite()
    {
        var store = new ProfileStore(_dir);
        var a = (await SignInAsync(store, Candidate(userId: "u-a", userName: "a"))).Account;
        await SignInAsync(store, Candidate(userId: "u-b", userName: "b"));
        var usedAt = T0.AddHours(1);

        await store.MarkUsedAsync(a.Id, usedAt, CancellationToken.None);

        using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
        var profile = doc.RootElement.GetProperty("profiles")[0];
        Assert.Equal(a.Id, profile.GetProperty("lastAccountId").GetString());
        Assert.Equal(profile.GetProperty("id").GetString(), doc.RootElement.GetProperty("lastProfileId").GetString());
        Assert.Equal(Stamp(usedAt), profile.GetProperty("accounts")[0].GetProperty("lastUsed").GetString());
        Assert.Equal(a.Id, store.Load().Current!.Value.Account.Id);
    }

    [Fact]
    public async Task MarkUsedOfAnUnknownAccountWritesNothing()
    {
        var store = new ProfileStore(_dir);
        await SignInAsync(store, Candidate());
        var before = File.ReadAllBytes(FilePath);

        await store.MarkUsedAsync(OtherId, T0.AddHours(1), CancellationToken.None);

        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    [Fact]
    public async Task CommitSignInStampsLastUsed()
    {
        var store = new ProfileStore(_dir);
        var plan = store.ResolveSignIn(Candidate());
        await store.CommitSignInAsync(plan, T0, CancellationToken.None);

        Assert.Equal(T0, store.Load().Profiles[0].LastUsed![plan.Account.Id]);
    }

    [Fact]
    public async Task AnUnparseableLastUsedIsIgnoredAndKept()
    {
        WriteFile(ThreeAccountFile(IdA, usedA: "yesterday", usedC: Stamp(T0)));
        var store = new ProfileStore(_dir);
        Assert.Equal([IdC, IdA, IdB], Order(store));

        await store.MarkUsedAsync(IdC, T0.AddMinutes(5), CancellationToken.None);

        Assert.Equal("yesterday", Accounts()[0].GetProperty("lastUsed").GetString());
        Assert.Equal([IdC, IdA, IdB], Order(store));
    }

    [Fact]
    public void MissingFileLoadsEmpty()
    {
        var snapshot = new ProfileStore(_dir).Load();

        Assert.Empty(snapshot.Profiles);
        Assert.Null(snapshot.LastProfileId);
        Assert.Empty(ProfileSnapshot.Empty.Profiles);
        Assert.Null(ProfileSnapshot.Empty.LastProfileId);
        Assert.Null(snapshot.Current);
    }

    [Fact]
    public async Task AnUnknownVersionOrLastProfileShapeStillLoadsAndIsWrittenBack()
    {
        WriteFile(FileWith(JellyfinAccountJson())
            .Replace("\"version\": 1", "\"version\": \"2\"")
            .Replace($"\"lastProfileId\": \"{ProfileId}\"", "\"lastProfileId\": 7"));
        var store = new ProfileStore(_dir);

        var (profile, account) = store.Load().Current!.Value;
        Assert.Equal(ProfileId, profile.Id);
        Assert.Equal(JellyfinId, account.Id);
        Assert.Null(store.Load().LastProfileId);

        await store.SetServerIdentityAsync(JellyfinId, "srv1", null, CancellationToken.None);

        using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
        Assert.Equal("2", doc.RootElement.GetProperty("version").GetString());
        Assert.False(File.Exists(FilePath + ".corrupt"));
    }

    [Fact]
    public async Task FirstSignInCreatesProfileNamedAfterUser()
    {
        var candidate = Candidate();
        var plan = await SignInAsync(new ProfileStore(_dir), candidate);

        Assert.Equal("alex", plan.NewProfileName);
        var (profile, account) = new ProfileStore(_dir).Load().Current!.Value;
        Assert.Equal("alex", profile.Name);
        Assert.Equal(candidate.DeviceId, account.DeviceId);
        Assert.Equal("user-alex", account.UserId);
        Assert.Equal("srv1", account.ServerId);
        Assert.Matches("^[0-9a-f]{32}$", account.Id);
        Assert.Matches("^[0-9a-f]{32}$", account.SignInId);
        Assert.Matches("^[0-9a-f]{32}$", profile.Id);
        var text = File.ReadAllText(FilePath);
        Assert.Contains("\"version\": 1", text);
        Assert.Contains("\"serverType\": \"jellyfin\"", text);
    }

    [Fact]
    public void BlankUserNameNamesTheProfileMe()
    {
        var plan = new ProfileStore(_dir).ResolveSignIn(Candidate(userName: " "));

        Assert.Equal("Me", plan.NewProfileName);
    }

    [Fact]
    public async Task SameUserSameServerIdReusesAccount()
    {
        var store = new ProfileStore(_dir);
        var first = (await SignInAsync(store, Candidate())).Account;

        var second = Candidate(uri: "https://public.example.com/", deviceId: Guid.NewGuid().ToString("N"));
        var plan = await SignInAsync(store, second);

        Assert.Null(plan.NewProfileName);
        var profile = Assert.Single(new ProfileStore(_dir).Load().Profiles);
        var account = Assert.Single(profile.Accounts);
        Assert.Equal(first.Id, account.Id);
        Assert.Equal(first.SignInId, account.SignInId);
        Assert.Equal(second.DeviceId, account.DeviceId);
        Assert.Equal(new Uri("https://public.example.com/"), account.ServerUri);
    }

    [Fact]
    public async Task SameUserSameAddressWithoutServerIdReusesAccount()
    {
        var store = new ProfileStore(_dir);
        var first = (await SignInAsync(store, Candidate(serverId: null))).Account;
        Assert.Null(first.ServerId);

        await SignInAsync(store, Candidate(serverId: "srv1", uri: "HTTP://Jellyfin.Local:8096"));

        var account = Assert.Single(Assert.Single(new ProfileStore(_dir).Load().Profiles).Accounts);
        Assert.Equal(first.Id, account.Id);
        Assert.Equal("srv1", account.ServerId);
    }

    [Fact]
    public async Task ReuseKeepsTheKnownServerIdWhenTheCandidateHasNone()
    {
        var store = new ProfileStore(_dir);
        await SignInAsync(store, Candidate(serverId: "srv1"));

        await SignInAsync(store, Candidate(serverId: null));

        Assert.Equal("srv1", Assert.Single(Assert.Single(store.Load().Profiles).Accounts).ServerId);
    }

    [Fact]
    public async Task DifferentServerIdsAreDifferentAccounts()
    {
        var store = new ProfileStore(_dir);
        await SignInAsync(store, Candidate(serverId: "a"));
        await SignInAsync(store, Candidate(serverId: "b"));

        var snapshot = new ProfileStore(_dir).Load();
        Assert.Equal(2, Assert.Single(snapshot.Profiles).Accounts.Count);
        Assert.Equal("b", snapshot.Current!.Value.Account.ServerId);
    }

    [Fact]
    public async Task AnotherUserCreatesSecondAccountAndMakesItCurrent()
    {
        var store = new ProfileStore(_dir);
        var alex = (await SignInAsync(store, Candidate())).Account;
        var bob = (await SignInAsync(store, Candidate(userName: "bob", userId: "user-bob"))).Account;

        var snapshot = new ProfileStore(_dir).Load();
        var profile = Assert.Single(snapshot.Profiles);
        Assert.Equal("alex", profile.Name);
        Assert.Equal([alex.Id, bob.Id], profile.Accounts.Select(a => a.Id));
        Assert.NotEqual(alex.SignInId, bob.SignInId);
        Assert.Equal(bob.Id, snapshot.Current!.Value.Account.Id);
        Assert.Equal("bob", snapshot.Current!.Value.Account.UserName);
    }

    [Fact]
    public async Task SignInGoesToTheLastProfileEvenWithoutAUsableAccount()
    {
        WriteFile(FileWith("""{ "id": "bad" }"""));
        var store = new ProfileStore(_dir);
        Assert.Null(store.Load().Current);

        var plan = await SignInAsync(store, Candidate());

        Assert.Equal(ProfileId, plan.ProfileId);
        Assert.Null(plan.NewProfileName);
        var profile = Assert.Single(store.Load().Profiles);
        Assert.Equal("Mate", profile.Name);
        Assert.Equal(plan.Account.Id, store.Load().Current!.Value.Account.Id);
    }

    [Fact]
    public async Task UnknownServerTypeIsSkippedAndKept()
    {
        var plex = $$"""
            {
              "id": "{{OtherId}}",
              "serverType": "plex",
              "serverId": "plex-1",
              "serverName": "Plex",
              "serverUri": "http://plex.local:32400/",
              "userId": "user-p",
              "userName": "alex",
              "signInId": "{{SignIn2}}",
              "deviceId": "{{Device}}",
              "futureField": 7
            }
            """;
        WriteFile(FileWith(plex + "," + JellyfinAccountJson(""", "futureField": 8""")));
        var original = Accounts();
        var store = new ProfileStore(_dir);

        var account = Assert.Single(Assert.Single(store.Load().Profiles).Accounts);
        Assert.Equal(JellyfinId, account.Id);

        await store.SetServerIdentityAsync(JellyfinId, "srv9", null, CancellationToken.None);

        var accounts = Accounts();
        Assert.Equal(2, accounts.GetArrayLength());
        Assert.True(JsonElement.DeepEquals(original[0], accounts[0]));
        Assert.Equal(7, accounts[0].GetProperty("futureField").GetInt32());
        Assert.Equal(JellyfinId, accounts[1].GetProperty("id").GetString());
        Assert.Equal("srv9", accounts[1].GetProperty("serverId").GetString());
        Assert.Equal(8, accounts[1].GetProperty("futureField").GetInt32());
        using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
        Assert.Equal("t", doc.RootElement.GetProperty("futureTop").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("profiles")[0].GetProperty("futureProfile").GetArrayLength());
        Assert.Equal("srv9", new ProfileStore(_dir).Load().Current!.Value.Account.ServerId);
    }

    [Fact]
    public async Task MalformedAccountElementDoesNotSinkTheFile()
    {
        var malformed = $$"""
            { "id": "{{OtherId}}", "serverType": "jellyfin", "userId": 5, "serverUri": "http://x/" }
            """;
        WriteFile(FileWith(malformed + "," + JellyfinAccountJson()));
        var store = new ProfileStore(_dir);

        Assert.Equal(JellyfinId, Assert.Single(Assert.Single(store.Load().Profiles).Accounts).Id);

        await store.SetServerIdentityAsync(JellyfinId, "srv9", null, CancellationToken.None);

        var accounts = Accounts();
        Assert.Equal(5, accounts[0].GetProperty("userId").GetInt32());
        Assert.Equal("srv9", accounts[1].GetProperty("serverId").GetString());
    }

    [Theory]
    [InlineData("\"10.10.3\"", "10.10.3")]
    [InlineData("12", null)]
    [InlineData("null", null)]
    public async Task AServerVersionThatCantBeReadCountsAsUnknown(string json, string? expected)
    {
        WriteFile(FileWith(JellyfinAccountJson().Replace($"\"id\": \"{JellyfinId}\"", $"\"serverVersion\": {json}, \"id\": \"{JellyfinId}\"")));
        var store = new ProfileStore(_dir);
        Assert.Equal(expected, store.Load().Current!.Value.Account.ServerVersion);

        await store.SetServerIdentityAsync(JellyfinId, "srv9", null, CancellationToken.None);
        Assert.Equal(("srv9", expected), (store.Load().Current!.Value.Account.ServerId, store.Load().Current!.Value.Account.ServerVersion));

        await store.SetServerIdentityAsync(JellyfinId, null, "10.11.4", CancellationToken.None);
        Assert.Equal(("srv9", "10.11.4"), (store.Load().Current!.Value.Account.ServerId, store.Load().Current!.Value.Account.ServerVersion));
    }

    [Fact]
    public void IdsThatAreNotGuidsMakeTheAccountUnusable()
    {
        var traversal = JellyfinAccountJson().Replace($"\"id\": \"{JellyfinId}\"", """ "id": "..\\..\\x" """);
        WriteFile(FileWith(traversal));
        var store = new ProfileStore(_dir);

        Assert.Empty(Assert.Single(store.Load().Profiles).Accounts);
        Assert.Throws<ArgumentException>(() => store.AccountDirectory("..\\x"));
        Assert.Equal(Path.Combine(_dir, "accounts", JellyfinId), store.AccountDirectory(JellyfinId));
    }

    [Theory]
    [InlineData("serverType", "\"plex\"")]
    [InlineData("signInId", "\"abc\"")]
    [InlineData("deviceId", "\"abc\"")]
    [InlineData("userId", "null")]
    [InlineData("serverUri", "null")]
    [InlineData("serverUri", "\"ftp://jellyfin.local/\"")]
    [InlineData("serverUri", "\"jellyfin.local\"")]
    public void AccountsThatFailValidationAreUnusable(string member, string value)
    {
        using var doc = JsonDocument.Parse(JellyfinAccountJson());
        var members = doc.RootElement.EnumerateObject()
            .Select(p => p.Name == member ? $"\"{p.Name}\": {value}" : $"\"{p.Name}\": {p.Value.GetRawText()}");
        WriteFile(FileWith("{" + string.Join(",", members) + "}"));

        Assert.Empty(Assert.Single(new ProfileStore(_dir).Load().Profiles).Accounts);
    }

    [Fact]
    public async Task CorruptFileIsMovedAsideBeforeNextWrite()
    {
        WriteFile("{not json");
        var store = new ProfileStore(_dir);
        Assert.Empty(store.Load().Profiles);

        var plan = await SignInAsync(store, Candidate());

        Assert.Equal("{not json", File.ReadAllText(FilePath + ".corrupt"));
        Assert.Equal(plan.Account.Id, new ProfileStore(_dir).Load().Current!.Value.Account.Id);
    }

    [Fact]
    public async Task LockedFileFailsTheUpdateWithoutWriting()
    {
        var store = new ProfileStore(_dir);
        await SignInAsync(store, Candidate());
        var before = File.ReadAllText(FilePath);
        var plan = store.ResolveSignIn(Candidate(userName: "bob", userId: "user-bob"));

        using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => store.CommitSignInAsync(plan, T0, CancellationToken.None));
        }

        Assert.Equal(before, File.ReadAllText(FilePath));
        Assert.False(File.Exists(FilePath + ".corrupt"));
    }

    [Fact]
    public async Task ConcurrentUpdatesBothLand()
    {
        var store = new ProfileStore(_dir);
        var a = (await SignInAsync(store, Candidate(serverId: null))).Account;
        var planB = store.ResolveSignIn(Candidate(userName: "bob", userId: "user-bob", serverId: null));

        await Task.WhenAll(
            Task.Run(() => store.CommitSignInAsync(planB, T0, CancellationToken.None)),
            Task.Run(() => store.SetServerIdentityAsync(a.Id, "srvX", null, CancellationToken.None)));

        var snapshot = new ProfileStore(_dir).Load();
        var accounts = Assert.Single(snapshot.Profiles).Accounts;
        Assert.Equal("srvX", accounts.Single(x => x.Id == a.Id).ServerId);
        Assert.Contains(accounts, x => x.Id == planB.Account.Id);
        Assert.Equal(planB.Account.Id, snapshot.Current!.Value.Account.Id);
    }

    [Fact]
    public async Task CreateMigratedWritesACurrentAccount()
    {
        var store = new ProfileStore(_dir);
        var account = new ServerAccount(JellyfinId, ServerTypes.Jellyfin, null, "Home", new Uri("http://jellyfin.local:8096/"),
            "user-alex", "alex", SignIn1, Device);

        store.CreateMigrated(ProfileId, "alex", account);

        var (profile, loaded) = new ProfileStore(_dir).Load().Current!.Value;
        Assert.Equal(ProfileId, profile.Id);
        Assert.Equal("alex", profile.Name);
        Assert.Equal(account, loaded);
        Assert.Contains("\"serverId\": null", await File.ReadAllTextAsync(FilePath));
    }

    [Fact]
    public async Task CommitKeepsAServerIdFilledInAfterResolve()
    {
        var store = new ProfileStore(_dir);
        var first = (await SignInAsync(store, Candidate(serverId: null))).Account;
        var plan = store.ResolveSignIn(Candidate(serverId: null));
        Assert.Equal(first.Id, plan.Account.Id);

        await store.SetServerIdentityAsync(first.Id, "srv1", null, CancellationToken.None);
        await store.CommitSignInAsync(plan, T0, CancellationToken.None);

        Assert.Equal("srv1", Assert.Single(Assert.Single(store.Load().Profiles).Accounts).ServerId);
    }

    [Fact]
    public async Task ResolveSignInOnALockedFileThrows()
    {
        var store = new ProfileStore(_dir);
        await SignInAsync(store, Candidate());

        using var _ = new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.ThrowsAny<IOException>(() => store.ResolveSignIn(Candidate(userName: "bob", userId: "user-bob")));
    }

    [Fact]
    public void ResolveSignInOnACorruptFileStartsANewProfile()
    {
        WriteFile("{not json");

        Assert.Equal("alex", new ProfileStore(_dir).ResolveSignIn(Candidate()).NewProfileName);
    }

    [Fact]
    public void DifferentServerTypesAreDifferentAccounts()
    {
        var uri = new Uri("http://jellyfin.local:8096/");
        var one = new ServerAccount(JellyfinId, ServerTypes.Jellyfin, "srv1", "Home", uri, "u", "alex", SignIn1, Device);

        Assert.True(one.IsSameAccount(one with { Id = OtherId }));
        Assert.False(one.IsSameAccount(one with { ServerType = "plex" }));
    }

    [Fact]
    public void CacheKeyIsSixteenHexAndDiffersByServer()
    {
        var uri = new Uri("http://jellyfin.local:8096/");
        var one = new ServerAccount(JellyfinId, ServerTypes.Jellyfin, "srv1", "Home", uri, "u", "alex", SignIn1, Device);
        var two = one with { ServerId = "srv2" };
        var noId = one with { ServerId = null };

        Assert.Matches("^[0-9a-f]{16}$", one.CacheKey);
        Assert.NotEqual(one.CacheKey, two.CacheKey);
        Assert.Equal(ServerKeys.CacheKeyFor("srv1", uri), one.CacheKey);
        Assert.Equal("srv1", one.ServerKey);
        Assert.Equal("http://jellyfin.local:8096", noId.ServerKey);
        Assert.Equal(ServerKeys.CacheKeyFor(null, new Uri("HTTP://JELLYFIN.local:8096")), noId.CacheKey);
    }

    [Fact]
    public void AddressKeyIsLowerCaseWithoutTrailingSlashOrQuery()
    {
        Assert.Equal("https://media.example.com/jellyfin",
            ServerAccount.AddressKey(new Uri("HTTPS://Media.Example.com/Jellyfin/?x=1#y")));
    }
}
