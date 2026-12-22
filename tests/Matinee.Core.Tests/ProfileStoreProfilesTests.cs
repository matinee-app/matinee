using System.Text.Json;
using Matinee.Core.Account;

namespace Matinee.Core.Tests;

/// <summary>Profiles themselves: create, edit, remove, the last profile, colours and pictures.</summary>
public sealed class ProfileStoreProfilesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "profiles.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly string P1 = Guid.NewGuid().ToString("N");
    private static readonly string P2 = Guid.NewGuid().ToString("N");
    private static readonly string Account1 = Guid.NewGuid().ToString("N");
    private static readonly string SignIn1 = Guid.NewGuid().ToString("N");
    private static readonly string Device = Guid.NewGuid().ToString("N");
    private static readonly string Avatar = "avatar-" + Guid.NewGuid().ToString("N") + ".png";

    private static SignInCandidate Candidate(string userName = "alex", string userId = "user-alex") =>
        new(ServerTypes.Jellyfin, "srv1", "Home", new Uri("http://jellyfin.local:8096/"), userId, userName, Guid.NewGuid().ToString("N"));

    /// <summary>Two profiles (P1 current, with one usable account and one unusable one; P2 empty) and unknown members on
    /// every level.</summary>
    private void WriteTwoProfiles(string p2Extra = "")
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, $$"""
            {
              "version": 1,
              "lastProfileId": "{{P1}}",
              "x-top": 1,
              "profiles": [
                {
                  "id": "{{P1}}",
                  "name": "Mate",
                  "x-profile": [1, 2],
                  "lastAccountId": "{{Account1}}",
                  "accounts": [
                    { "id": "{{Account1}}", "serverType": "jellyfin", "serverId": "srv1", "serverName": "Home",
                      "serverUri": "http://jellyfin.local:8096/", "userId": "user-alex", "userName": "alex",
                      "signInId": "{{SignIn1}}", "deviceId": "{{Device}}", "x-account": true },
                    { "id": "not-an-id", "serverType": "plex" }
                  ]
                },
                {
                  "id": "{{P2}}",
                  "name": "Jill"{{p2Extra}},
                  "accounts": []
                }
              ]
            }
            """);
    }

    private JsonElement Root()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
        return doc.RootElement.Clone();
    }

    private JsonElement ProfileElement(string id) =>
        Root().GetProperty("profiles").EnumerateArray().First(p => p.GetProperty("id").GetString() == id);

    [Fact]
    public async Task CreateUpdateRemoveKeepOtherProfilesAndUnknownMembers()
    {
        WriteTwoProfiles();
        var before = ProfileElement(P1);
        var store = new ProfileStore(_dir);

        var kids = await store.CreateProfileAsync("Kids", "teal", CancellationToken.None);
        await store.UpdateProfileAsync(kids, "Little ones", "plum", null, CancellationToken.None);
        await store.RemoveProfileAsync(P2, CancellationToken.None);

        Assert.True(JsonElement.DeepEquals(before, ProfileElement(P1)));
        Assert.Equal(1, Root().GetProperty("x-top").GetInt32());
        var snapshot = store.Load();
        Assert.Equal([P1, kids], snapshot.Profiles.Select(p => p.Id));
        Assert.Equal(("Little ones", "plum"), (snapshot.Profiles[1].Name, snapshot.Profiles[1].Color));
        Assert.Equal(P1, snapshot.LastProfileId); // creating doesn't change the last profile
    }

    [Fact]
    public async Task ColorAndAvatarRoundTrip()
    {
        WriteTwoProfiles();
        var store = new ProfileStore(_dir);

        Assert.True(await store.UpdateProfileAsync(P2, "Jill", "teal", Avatar, CancellationToken.None));

        var jill = store.Load().Profiles.Single(p => p.Id == P2);
        Assert.Equal(("teal", Avatar), (jill.Color, jill.Avatar));
    }

    [Theory]
    [InlineData(nameof(ProfileStore.UpdateProfileAsync))]
    [InlineData(nameof(ProfileStore.RemoveProfileAsync))]
    [InlineData(nameof(ProfileStore.SetLastProfileAsync))]
    public async Task ChangingAnUnknownProfileWritesNothing(string method)
    {
        WriteTwoProfiles();
        var before = File.ReadAllBytes(FilePath);
        var store = new ProfileStore(_dir);
        var unknown = Guid.NewGuid().ToString("N");

        switch (method)
        {
            case nameof(ProfileStore.UpdateProfileAsync):
                Assert.False(await store.UpdateProfileAsync(unknown, "X", "blue", null, CancellationToken.None));
                break;
            case nameof(ProfileStore.RemoveProfileAsync):
                Assert.Null(await store.RemoveProfileAsync(unknown, CancellationToken.None));
                break;
            default:
                await store.SetLastProfileAsync(unknown, CancellationToken.None);
                break;
        }

        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    [Fact]
    public async Task AvatarThatIsNotAMatineeFileNameReadsAsNoneAndIsKept()
    {
        WriteTwoProfiles(""", "avatar": "..\\..\\evil.png" """);
        var store = new ProfileStore(_dir);

        Assert.Null(store.Load().Profiles.Single(p => p.Id == P2).Avatar);
        await store.SetLastProfileAsync(P2, CancellationToken.None);

        Assert.Equal("..\\..\\evil.png", ProfileElement(P2).GetProperty("avatar").GetString());
    }

    [Fact]
    public void AvatarFileNames()
    {
        Assert.True(AvatarFiles.IsValid(Avatar));
        Assert.Matches("^avatar-[0-9a-f]{32}\\.png$", AvatarFiles.NewName());
        Assert.False(AvatarFiles.IsValid("avatar-x.png"));
        Assert.False(AvatarFiles.IsValid(null));
        Assert.False(AvatarFiles.IsValid("C:\\" + Avatar));
    }

    [Fact]
    public async Task RemoveReturnsItsAccountsAndClearsTheLastProfile()
    {
        WriteTwoProfiles();
        var store = new ProfileStore(_dir);

        var removed = await store.RemoveProfileAsync(P1, CancellationToken.None);

        Assert.Equal([Account1], removed!.Select(a => a.Id));
        Assert.Equal([P2], store.Load().Profiles.Select(p => p.Id));
        Assert.False(Root().TryGetProperty("lastProfileId", out var last) && last.ValueKind == JsonValueKind.String);
    }

    [Fact]
    public async Task SetLastProfile()
    {
        WriteTwoProfiles();
        var store = new ProfileStore(_dir);

        await store.SetLastProfileAsync(P2, CancellationToken.None);

        Assert.Equal(P2, store.Load().LastProfileId);
    }

    [Fact]
    public async Task FillColorsSetsOnlyMissing()
    {
        WriteTwoProfiles(""", "color": "rose" """);
        var store = new ProfileStore(_dir);

        await store.FillColorsAsync([(P1, "blue"), (P2, "terracotta")], CancellationToken.None);

        Assert.Equal(["blue", "rose"], store.Load().Profiles.Select(p => p.Color));
    }

    [Fact]
    public async Task FillColorsWithNothingToFillWritesNothing()
    {
        WriteTwoProfiles(""", "color": "rose" """);
        var before = File.ReadAllBytes(FilePath);

        await new ProfileStore(_dir).FillColorsAsync([(P2, "blue")], CancellationToken.None);

        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    [Fact]
    public async Task ResolveSignInIntoNamedProfile()
    {
        WriteTwoProfiles();
        var store = new ProfileStore(_dir);

        var plan = store.ResolveSignIn(Candidate(), P2); // alex is P1's account, not P2's

        Assert.Equal(P2, plan.ProfileId);
        Assert.Null(plan.NewProfileName);
        Assert.NotEqual(Account1, plan.Account.Id);
    }

    [Fact]
    public async Task ResolveSignInIntoAMissingProfilePlansItWithThatId()
    {
        WriteTwoProfiles(""", "color": "blue" """);
        var store = new ProfileStore(_dir);
        var id = Guid.NewGuid().ToString("N");

        var plan = store.ResolveSignIn(Candidate(), id);
        await store.CommitSignInAsync(plan, T0, CancellationToken.None);

        Assert.Equal(id, plan.ProfileId);
        Assert.Equal("terracotta", store.Load().Profiles.Single(p => p.Id == id).Color);
    }

    [Fact]
    public async Task FirstSignInGetsTheFirstColor()
    {
        var store = new ProfileStore(_dir);

        var plan = store.ResolveSignIn(Candidate());
        await store.CommitSignInAsync(plan, T0, CancellationToken.None);

        Assert.Equal("blue", plan.NewProfileColor);
        Assert.Equal("blue", store.Load().Profiles[0].Color);
    }

    [Fact]
    public async Task LockedFileFailsProfileChangesWithoutWriting()
    {
        WriteTwoProfiles();
        var store = new ProfileStore(_dir);
        var before = File.ReadAllText(FilePath);

        using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => store.CreateProfileAsync("Kids", "teal", CancellationToken.None));
            await Assert.ThrowsAnyAsync<IOException>(() => store.UpdateProfileAsync(P2, "J", "teal", null, CancellationToken.None));
            await Assert.ThrowsAnyAsync<IOException>(() => store.RemoveProfileAsync(P2, CancellationToken.None));
            await Assert.ThrowsAnyAsync<IOException>(() => store.SetLastProfileAsync(P2, CancellationToken.None));
            await Assert.ThrowsAnyAsync<IOException>(() => store.FillColorsAsync([(P1, "blue")], CancellationToken.None));
        }

        Assert.Equal(before, File.ReadAllText(FilePath));
    }

    [Fact]
    public void ProfileDirectory()
    {
        var store = new ProfileStore(_dir);
        Assert.Equal(Path.Combine(_dir, "profiles", P1), store.ProfileDirectory(P1));
        Assert.Throws<ArgumentException>(() => store.ProfileDirectory("..\\x"));
    }
}
