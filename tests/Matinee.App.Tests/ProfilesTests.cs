using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Matinee.App.Features.Login;
using Matinee.App.Features.Profiles;
using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.Core.Account;
using Matinee.Jellyfin;
using Matinee.Jellyfin.Tests;
using SkiaSharp;

namespace Matinee.App.Tests;

/// <summary>Several profiles: start-up, the picker, switching, creating, editing and removing, and login.</summary>
public sealed class ProfilesTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private const string ServerA = "http://jellyfin.example.com:8096/";
    private const string ServerB = "http://media.example.org:8096/";
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private string FilePath => Path.Combine(_dir.Path, "profiles.json");

    private AppServices Create(ISecretStore secrets, HttpMessageHandler http) =>
        AppServices.Create(new AppEnvironment(_dir.Path, secrets, http, http, TimeProvider.System));

    private Task<string> SeedProfileAsync(string name, string color = "teal") =>
        new ProfileStore(_dir.Path).CreateProfileAsync(name, color, CancellationToken.None);

    /// <summary>Commits a sign-in into <paramref name="profileId"/> as an earlier run would have; that profile becomes
    /// the last one.</summary>
    private async Task<ServerAccount> SeedAccountAsync(InMemorySecretStore secrets, string? profileId, string server,
        string userId, string userName, string? token, DateTimeOffset usedAt)
    {
        var profiles = new ProfileStore(_dir.Path);
        var (serverId, serverName) = server == ServerA ? ("srv-a", "Pi") : ("srv-b", "Den");
        var plan = profiles.ResolveSignIn(new SignInCandidate(ServerTypes.Jellyfin, serverId, serverName, new Uri(server),
            userId, userName, StorageIds.New()), profileId);
        await profiles.CommitSignInAsync(plan, usedAt, CancellationToken.None);
        if (token is not null) secrets.WriteToken(plan.Account.SignInId, token);
        return plan.Account;
    }

    /// <summary>Mate (alex on A) and Jill (bob on B), Mate used last.</summary>
    private async Task<(string Mate, string Jill, ServerAccount Alex, ServerAccount Bob)> SeedTwoProfilesAsync(
        InMemorySecretStore secrets, bool jillSignedIn = true)
    {
        var alex = await SeedAccountAsync(secrets, null, ServerA, "user-1", "alex", "tok-alex", T0);
        var mate = new ProfileStore(_dir.Path).Load().Profiles.Single().Id;
        var jill = await SeedProfileAsync("Jill");
        var bob = await SeedAccountAsync(secrets, jill, ServerB, "user-2", "bob", jillSignedIn ? "tok-bob" : null, T0.AddHours(1));
        await new ProfileStore(_dir.Path).SetLastProfileAsync(mate, CancellationToken.None);
        return (mate, jill, alex, bob);
    }

    private static Task SignInAsync(LoginViewModel login, StubHttpHandler http, string address, string serverId,
        string serverName, string userId, string userName, string token)
    {
        http.EnqueueOk($$"""{"Id":"{{serverId}}","ServerName":"{{serverName}}","Version":"10.10.3"}""").EnqueueOk("false")
            .EnqueueOk($$"""{"User":{"Id":"{{userId}}","Name":"{{userName}}"},"AccessToken":"{{token}}"}""");
        return Run();

        async Task Run()
        {
            login.ServerAddress = address;
            await login.ConnectCommand.ExecuteAsync(null);
            login.Username = userName;
            await login.SignInCommand.ExecuteAsync(null);
        }
    }

    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(300, 300);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return AvatarPictures.Prepare(new MemoryStream(data.ToArray()));
    }

    // Start-up

    [AvaloniaFact]
    public async Task OneProfileOpensItsAccountWithNoPicker()
    {
        var secrets = new InMemorySecretStore();
        var alex = await SeedAccountAsync(secrets, null, ServerA, "user-1", "alex", "tok-alex", T0);

        var services = Create(secrets, new StubHttpHandler());

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Equal(alex.Id, services.Account?.Id);
        Assert.Equal("alex", services.ProfileService.Current?.Name);
    }

    [AvaloniaFact]
    public async Task TwoProfilesShowThePickerAndMakeNoRequest()
    {
        var secrets = new InMemorySecretStore();
        var (mate, _, _, _) = await SeedTwoProfilesAsync(secrets);
        var http = new StubHttpHandler();

        var services = Create(secrets, http);

        Assert.Equal(RootScreen.Profiles, services.Root.Screen);
        var picker = Assert.IsType<ProfilePickerViewModel>(services.Root.Current);
        Assert.False(picker.CanGoBack);
        Assert.Equal(mate, picker.FocusedTile?.Entry.Id);
        Assert.Null(services.SignedInState);
        Assert.Empty(http.Requests);
    }

    [AvaloniaFact]
    public async Task TheStartUpPickerHasNoProfileInUseYet()
    {
        var secrets = new InMemorySecretStore();
        var (mate, _, _, _) = await SeedTwoProfilesAsync(secrets);

        var services = Create(secrets, new StubHttpHandler());

        Assert.Null(services.ProfileService.Current);
        Assert.DoesNotContain(services.ProfileService.All, p => p.IsCurrent);
        Assert.Equal(mate, services.ProfileService.LastUsedId);
        var picker = Assert.IsType<ProfilePickerViewModel>(services.Root.Current);
        picker.ToggleManageCommand.Execute(null);
        picker.PickCommand.Execute(picker.Tiles.Single(t => t.Entry.Id == mate));
        Assert.True(picker.Editor!.CanRemove);
    }

    [AvaloniaFact]
    public void NoProfilesShowLogin()
    {
        var services = Create(new InMemorySecretStore(), new StubHttpHandler());
        Assert.Equal(RootScreen.Login, services.Root.Screen);
        Assert.False(Assert.IsType<LoginViewModel>(services.Root.Current).CanSwitchProfile);
    }

    [AvaloniaFact]
    public async Task ALastProfileThatIsGoneWithTwoLeftShowsThePicker()
    {
        var secrets = new InMemorySecretStore();
        await SeedTwoProfilesAsync(secrets);
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"lastProfileId\": \"", "\"lastProfileId\": \"gone", StringComparison.Ordinal));

        var services = Create(secrets, new StubHttpHandler());

        Assert.Equal(RootScreen.Profiles, services.Root.Screen);
    }

    // Settings

    [AvaloniaFact]
    public async Task EachProfileKeepsItsOwnPersonalSettings()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, _, _) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(mate);

        await services.Settings.UpdateAsync(s => s with { SubtitleScale = 1.5 }, CancellationToken.None);
        await services.ProfileService.SwitchToAsync(jill);
        Assert.Equal(1.0, services.Settings.Load().SubtitleScale);
        await services.ProfileService.SwitchToAsync(mate);

        Assert.Equal(1.5, services.Settings.Load().SubtitleScale);
    }

    [AvaloniaFact]
    public async Task SwitchingProfileSwitchesTheShortcuts()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, _, _) = await SeedTwoProfilesAsync(secrets, jillSignedIn: false); // Jill's switch ends on the login screen
        var mates = new Matinee.Core.Settings.SettingsStore(_dir.Path).ForProfile(new ProfileStore(_dir.Path).ProfileDirectory(mate), () => true);
        await mates.UpdateAsync(s => s with { Shortcuts = new Dictionary<string, IReadOnlyList<string>> { ["App.Back"] = ["Ctrl+B"] } }, CancellationToken.None);
        var services = Create(secrets, new StubHttpHandler());
        Assert.False(services.Shortcuts.Set.HasChanges); // nobody picked yet
        Assert.Same(services.Shortcuts, services.Root.Shortcuts);

        await services.ProfileService.SwitchToAsync(mate);
        Assert.Equal(["Ctrl+B"], services.Shortcuts.Set.Changes["App.Back"]);
        Assert.Same(services.Shortcuts, Assert.IsType<ShellViewModel>(services.Root.Current).Shortcuts);

        await services.ProfileService.SwitchToAsync(jill);
        Assert.False(services.Shortcuts.Set.HasChanges);
        await services.ProfileService.SwitchToAsync(mate);
        Assert.True(services.Shortcuts.Set.HasChanges);
    }

    [AvaloniaFact]
    public async Task ApplicationSettingsAreSharedAcrossProfiles()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, _, _) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(mate);

        await services.Settings.UpdateAsync(s => s with { HardwareDecoding = false }, CancellationToken.None);
        await services.ProfileService.SwitchToAsync(jill);

        Assert.False(services.Settings.Load().HardwareDecoding);
    }

    [AvaloniaFact]
    public async Task ANewShellReadsTheNewProfilesSettings()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, _, _) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(mate);

        await services.ProfileService.SwitchToAsync(jill);

        var shell = Assert.IsType<ShellViewModel>(services.Root.Current);
        Assert.Equal(services.Profiles.ProfileDirectory(jill), shell.Context.Settings.ProfileDirectory);
    }

    [AvaloniaFact]
    public async Task AVolumeSavedAfterASwitchLandsInTheProfileTheVideoStartedIn()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, _, _) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(mate);
        var mates = services.Settings; // what a player started in Mate holds

        await services.ProfileService.SwitchToAsync(jill);
        await mates.UpdateAsync(s => s with { Volume = 40 }, CancellationToken.None);

        Assert.Equal(100, services.Settings.Load().Volume);
        await services.ProfileService.SwitchToAsync(mate);
        Assert.Equal(40, services.Settings.Load().Volume);
    }

    [AvaloniaFact]
    public async Task BeforeAPickTheStoreIsUnbound()
    {
        var secrets = new InMemorySecretStore();
        await SeedTwoProfilesAsync(secrets);

        var services = Create(secrets, new StubHttpHandler());

        Assert.Null(services.Settings.ProfileDirectory);
    }

    [AvaloniaFact]
    public async Task TheProfileInUseSavesItsSettingsBeforeProfilesJsonHasIt()
    {
        // A first sign-in shows the shell before the new profile is written to profiles.json (and that write can fail).
        var secrets = new InMemorySecretStore();
        var (mate, _, _, _) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(mate);
        File.Delete(FilePath);

        await services.Settings.UpdateAsync(s => s with { SubtitleScale = 1.5 }, CancellationToken.None);

        Assert.Equal(1.5, services.Settings.Load().SubtitleScale);
    }

    [AvaloniaFact]
    public async Task AVolumeSaveForARemovedProfileDoesNotRecreateItsFolder()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, _, _) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(jill);
        var jills = services.Settings;
        await services.ProfileService.SwitchToAsync(mate);
        await services.ProfileService.RemoveAsync(jill);

        await jills.UpdateAsync(s => s with { Volume = 40 }, CancellationToken.None);

        Assert.False(Directory.Exists(services.Profiles.ProfileDirectory(jill)));
    }

    // Switching

    [AvaloniaFact]
    public async Task PickingAProfileOpensItsMostRecentSignedInAccount()
    {
        var secrets = new InMemorySecretStore();
        var (_, jill, _, bob) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());

        await services.ProfileService.SwitchToAsync(jill);

        Assert.Equal(RootScreen.Shell, services.Root.Screen);
        Assert.Equal(bob.Id, services.Account?.Id);
        Assert.Equal(jill, services.ProfileService.Current?.Id);
        Assert.Equal(["bob"], services.Accounts.SignedIn.Select(a => a.UserName));
        Assert.Equal(jill, services.Profiles.Load().LastProfileId);
    }

    [AvaloniaFact]
    public async Task SwitchingProfileMidSessionRetiresTheOldGuard()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, alex, bob) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(mate);
        var oldGuard = services.Guard;

        await services.ProfileService.SwitchToAsync(jill);
        var shell = services.Root.Current;
        await oldGuard.RunAsync(() => throw new AuthExpiredException());

        Assert.Same(shell, services.Root.Current);
        Assert.Equal(bob.Id, services.Account?.Id);
        Assert.Equal("tok-alex", secrets.ReadToken(alex.SignInId));
    }

    [AvaloniaFact]
    public async Task SwitchingProfileFlushesTheOldAccountsQueuedGridChoice()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, alex, _) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(mate);
        var grids = services.SignedInState!.Grids;
        grids.BeforeQueryWrite = () => Thread.Sleep(500);
        _ = grids.SaveQuery("lib-1", Core.LibraryQuery.Default with { Descending = true });

        await services.ProfileService.SwitchToAsync(jill);

        Assert.True(File.Exists(Path.Combine(services.Profiles.AccountDirectory(alex.Id), "grid-state.json")));
    }

    [AvaloniaFact]
    public async Task AProfileWithNoSignedInAccountShowsLoginWithSwitchProfile()
    {
        var secrets = new InMemorySecretStore();
        var (_, jill, _, _) = await SeedTwoProfilesAsync(secrets, jillSignedIn: false);
        var services = Create(secrets, new StubHttpHandler());

        await services.ProfileService.SwitchToAsync(jill);

        var login = Assert.IsType<LoginViewModel>(services.Root.Current);
        Assert.True(login.CanSwitchProfile);
        Assert.False(login.CanCancel);
        Assert.Equal(ServerB, login.ServerAddress); // prefilled with Jill's last account
        Assert.Null(services.SignedInState);

        login.SwitchProfileCommand.Execute(null);

        Assert.IsType<ProfilePickerViewModel>(services.Root.Current);
    }

    [AvaloniaFact]
    public async Task TheNextStartShowsThePickerFocusedOnTheLastProfile()
    {
        var secrets = new InMemorySecretStore();
        var (_, jill, _, _) = await SeedTwoProfilesAsync(secrets);
        await Create(secrets, new StubHttpHandler()).ProfileService.SwitchToAsync(jill);

        var next = Create(secrets, new StubHttpHandler());

        Assert.Equal(jill, Assert.IsType<ProfilePickerViewModel>(next.Root.Current).FocusedTile?.Entry.Id);
    }

    [AvaloniaFact]
    public async Task ManagingProfilesFromTheShellKeepsItForBack()
    {
        var secrets = new InMemorySecretStore();
        var (mate, _, _, _) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(mate);
        var shell = services.Root.Current;

        services.ProfileService.ShowPicker();
        var picker = Assert.IsType<ProfilePickerViewModel>(services.Root.Current);
        Assert.True(picker.IsManaging);
        picker.BackCommand.Execute(null);

        Assert.Same(shell, services.Root.Current);
    }

    // Sign-in

    [AvaloniaFact]
    public async Task ASignInLandsInThePickedProfileEvenWhenSavingTheLastProfileFailed()
    {
        var secrets = new InMemorySecretStore();
        var alex = await SeedAccountAsync(secrets, null, ServerA, "user-1", "alex", "tok-alex", T0);
        var jill = await SeedProfileAsync("Jill");
        var http = new StubHttpHandler();
        var services = Create(secrets, http);

        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read)) // reads work, writes fail
        {
            await services.ProfileService.SwitchToAsync(jill);
        }
        await SignInAsync(Assert.IsType<LoginViewModel>(services.Root.Current), http, "media.example.org:8096", "srv-b",
            "Den", "user-3", "carol", "tok-carol");
        await services.SignInSettled();

        var profiles = services.Profiles.Load().Profiles;
        Assert.Equal(["alex"], profiles.Single(p => p.Id != jill).Accounts.Select(a => a.UserName));
        Assert.Equal(["carol"], profiles.Single(p => p.Id == jill).Accounts.Select(a => a.UserName));
        Assert.Equal(jill, services.ProfileService.Current?.Id);
        Assert.Equal("tok-alex", secrets.ReadToken(alex.SignInId));
    }

    [AvaloniaFact]
    public async Task ASignInFinishingAfterSwitchingAwayLandsNowhere()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, _, bob) = await SeedTwoProfilesAsync(secrets);
        var kids = await SeedProfileAsync("Kids");
        var stub = new StubHttpHandler();
        var http = new HoldingHandler(stub, "/Users/AuthenticateByName");
        var services = Create(secrets, http);
        await services.ProfileService.SwitchToAsync(kids);
        var login = Assert.IsType<LoginViewModel>(services.Root.Current);

        var signingIn = SignInAsync(login, stub, "media.example.org:8096", "srv-b", "Den", "user-9", "eve", "tok-eve");
        await http.Requested.Task;
        await services.ProfileService.SwitchToAsync(jill);
        http.Release.SetResult();
        await signingIn;
        await services.SignInSettled();

        Assert.Equal(bob.Id, services.Account?.Id);
        Assert.Empty(services.Profiles.Load().Profiles.Single(p => p.Id == kids).Accounts);
        Assert.Single(services.Profiles.Load().Profiles.Single(p => p.Id == jill).Accounts);
        Assert.Single(services.Profiles.Load().Profiles.Single(p => p.Id == mate).Accounts);
    }

    // Creating and editing

    [AvaloniaFact]
    public async Task CreateAddsAProfileWithItsColorAndPicture()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, null, ServerA, "user-1", "alex", "tok-alex", T0);
        var services = Create(secrets, new StubHttpHandler());

        var id = await services.ProfileService.CreateAsync("Kids", "plum", new PictureChange.Replace(Png()));

        var kids = services.Profiles.Load().Profiles.Single(p => p.Id == id);
        Assert.Equal(("Kids", "plum"), (kids.Name, kids.Color));
        Assert.True(File.Exists(Path.Combine(services.Profiles.ProfileDirectory(id), kids.Avatar!)));
        var entry = services.ProfileService.All.Single(p => p.Id == id);
        Assert.False(entry.IsCurrent);
        Assert.NotNull(services.ProfileService.PictureOf(entry));
    }

    [AvaloniaFact]
    public async Task ReplacingAPictureDeletesTheOldFile()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, null, ServerA, "user-1", "alex", "tok-alex", T0);
        var services = Create(secrets, new StubHttpHandler());
        var id = await services.ProfileService.CreateAsync("Kids", "plum", new PictureChange.Replace(Png()));
        var first = services.Profiles.Load().Profiles.Single(p => p.Id == id).Avatar!;

        await services.ProfileService.UpdateAsync(id, "Kids", "plum", new PictureChange.Replace(Png()));

        var second = services.Profiles.Load().Profiles.Single(p => p.Id == id).Avatar!;
        Assert.NotEqual(first, second);
        Assert.False(File.Exists(Path.Combine(services.Profiles.ProfileDirectory(id), first)));
        Assert.True(File.Exists(Path.Combine(services.Profiles.ProfileDirectory(id), second)));
    }

    [AvaloniaFact]
    public async Task RemovingAPictureDeletesTheFile()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, null, ServerA, "user-1", "alex", "tok-alex", T0);
        var services = Create(secrets, new StubHttpHandler());
        var id = await services.ProfileService.CreateAsync("Kids", "plum", new PictureChange.Replace(Png()));
        var file = services.Profiles.Load().Profiles.Single(p => p.Id == id).Avatar!;

        await services.ProfileService.UpdateAsync(id, "Little ones", "teal", new PictureChange.Remove());

        var kids = services.Profiles.Load().Profiles.Single(p => p.Id == id);
        Assert.Equal(("Little ones", "teal", (string?)null), (kids.Name, kids.Color, kids.Avatar));
        Assert.False(File.Exists(Path.Combine(services.Profiles.ProfileDirectory(id), file)));
    }

    // Removing

    [AvaloniaFact]
    public async Task RemovingRevokesAndForgetsOnlyThatProfilesAccounts()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, alex, bob) = await SeedTwoProfilesAsync(secrets);
        var http = new StubHttpHandler().Enqueue(System.Net.HttpStatusCode.NoContent);
        var services = Create(secrets, http);
        await services.ProfileService.SwitchToAsync(mate);
        var grids = Path.Combine(services.Profiles.AccountDirectory(bob.Id), "grid-state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(grids)!);
        File.WriteAllText(grids, "{}");
        await services.ProfileService.UpdateAsync(jill, "Jill", "teal", new PictureChange.Replace(Png()));

        await services.ProfileService.RemoveAsync(jill);

        var logout = Assert.Single(http.Requests, r => r.Path.EndsWith("/Sessions/Logout", StringComparison.Ordinal));
        Assert.Contains("tok-bob", logout.Authorization);
        Assert.Null(secrets.ReadToken(bob.SignInId));
        Assert.Equal("tok-alex", secrets.ReadToken(alex.SignInId));
        Assert.Equal([mate], services.Profiles.Load().Profiles.Select(p => p.Id));
        Assert.Equal([mate], services.ProfileService.All.Select(p => p.Id));
        Assert.False(Directory.Exists(services.Profiles.AccountDirectory(bob.Id)));
        Assert.False(Directory.Exists(services.Profiles.ProfileDirectory(jill)));
        Assert.Equal(alex.Id, services.Account?.Id);
    }

    [AvaloniaFact]
    public async Task RemovingOfflineStillFinishesInTime()
    {
        var secrets = new InMemorySecretStore();
        var (mate, jill, _, bob) = await SeedTwoProfilesAsync(secrets);
        await SeedAccountAsync(secrets, jill, ServerA, "user-4", "dora", "tok-dora", T0.AddHours(2));
        var services = Create(secrets, new SilentHandler());
        await services.ProfileService.SwitchToAsync(mate);

        var watch = Stopwatch.StartNew();
        await services.ProfileService.RemoveAsync(jill);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.Null(secrets.ReadToken(bob.SignInId));
        Assert.Equal([mate], services.Profiles.Load().Profiles.Select(p => p.Id));
    }

    [AvaloniaFact]
    public async Task TheProfileInUseIsNotRemoved()
    {
        var secrets = new InMemorySecretStore();
        var (mate, _, alex, _) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(mate);

        await services.ProfileService.RemoveAsync(mate);

        Assert.Equal(2, services.Profiles.Load().Profiles.Count);
        Assert.Equal("tok-alex", secrets.ReadToken(alex.SignInId));
    }

    // Colours

    [AvaloniaFact]
    public async Task EditingKeepsAColorKeyFromANewerBuildUnlessAnotherIsPicked()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, null, ServerA, "user-1", "alex", "tok-alex", T0);
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"color\": \"blue\"", "\"color\": \"chartreuse\"", StringComparison.Ordinal));
        var services = Create(secrets, new StubHttpHandler());
        var entry = services.ProfileService.Current!;
        Assert.Equal(ProfilePalette.FallbackKey, entry.Color);

        await services.ProfileService.UpdateAsync(entry.Id, "Alexa", entry.Color, new PictureChange.Keep());
        var kept = services.Profiles.Load().Profiles[0];
        Assert.Equal(("Alexa", "chartreuse"), (kept.Name, kept.Color));

        await services.ProfileService.UpdateAsync(entry.Id, "Alexa", "teal", new PictureChange.Keep());
        Assert.Equal("teal", services.Profiles.Load().Profiles[0].Color);
    }

    [AvaloniaFact]
    public async Task TheColorFillGivesAProfileWithNoColorOneOnce()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, null, ServerA, "user-1", "alex", "tok-alex", T0);
        File.WriteAllText(FilePath, File.ReadAllText(FilePath).Replace("\"color\": \"blue\",", "", StringComparison.Ordinal));
        var services = Create(secrets, new StubHttpHandler());
        Assert.Null(services.Profiles.Load().Profiles[0].Color);
        Assert.Equal(ProfilePalette.FallbackKey, services.ProfileService.Current?.Color);

        await services.FillProfileColorsAsync();
        var written = File.GetLastWriteTimeUtc(FilePath);
        await services.FillProfileColorsAsync();

        Assert.Equal("blue", services.Profiles.Load().Profiles[0].Color);
        Assert.Equal("blue", services.ProfileService.Current?.Color);
        Assert.Equal(written, File.GetLastWriteTimeUtc(FilePath));
    }

    // Login

    [AvaloniaFact]
    public async Task ExpiryWithNoOtherAccountButOtherProfilesOffersSwitchProfile()
    {
        var secrets = new InMemorySecretStore();
        var (mate, _, _, _) = await SeedTwoProfilesAsync(secrets);
        var services = Create(secrets, new StubHttpHandler());
        await services.ProfileService.SwitchToAsync(mate);

        await services.Guard.RunAsync(() => throw new AuthExpiredException());

        var login = Assert.IsType<LoginViewModel>(services.Root.Current);
        Assert.True(login.CanSwitchProfile);
        Assert.False(login.CanCancel);
    }

    [AvaloniaFact]
    public async Task ASingleProfilesLoginHasNoSwitchProfile()
    {
        var secrets = new InMemorySecretStore();
        await SeedAccountAsync(secrets, null, ServerA, "user-1", "alex", "tok-alex", T0);
        var services = Create(secrets, new StubHttpHandler());

        await services.Guard.RunAsync(() => throw new AuthExpiredException());

        Assert.False(Assert.IsType<LoginViewModel>(services.Root.Current).CanSwitchProfile);
    }

    private sealed class HoldingHandler(StubHttpHandler inner, string path) : DelegatingHandler(inner)
    {
        public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(path, StringComparison.Ordinal))
            {
                Requested.TrySetResult();
                await Release.Task;
            }
            return await base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class SilentHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new OperationCanceledException(cancellationToken);
        }
    }
}
