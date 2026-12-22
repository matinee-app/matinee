using System.Security.Cryptography;
using System.Text;
using Matinee.App.Updates;
using Matinee.Update;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

public sealed class UpdateBannerViewModelTests : IDisposable
{
    private static readonly AppVersion Current = new(0, 6, 0);
    private static readonly AppVersion Next = new(0, 7, 0);
    private static readonly AppVersion Newer = new(0, 8, 0);
    private const string SetupName = "Matinee-0.7.0-win-x64-setup.exe";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "matinee-banner-" + Guid.NewGuid().ToString("N"));
    private readonly string _release;
    private readonly string _install;
    private readonly string _data;
    private readonly string _pem;
    private readonly byte[] _package = Encoding.UTF8.GetBytes(new string('x', 5000));
    private readonly byte[] _setup = Encoding.UTF8.GetBytes(new string('s', 3000));
    private readonly List<Uri> _opened = [];
    private readonly List<Exception> _logged = [];

    public UpdateBannerViewModelTests()
    {
        _release = Directory.CreateDirectory(Path.Combine(_root, "release")).FullName;
        _install = Directory.CreateDirectory(Path.Combine(_root, "apps", "Matinee")).FullName;
        _data = Path.Combine(_root, "data");
        File.WriteAllText(Path.Combine(_install, "Matinee.exe"), "exe");
        File.WriteAllText(Path.Combine(_install, InstallFolder.Uninstaller), "uninstaller");
        Directory.CreateDirectory(Path.Combine(_root, "temp"));
        _pem = WriteRelease();
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private string SetupSha => Convert.ToHexStringLower(SHA256.HashData(_setup));

    private string StagedSetup => Path.Combine(_data, "updates", "0.7.0", SetupName);

    private string Marker => Path.Combine(_data, "updates", "0.7.0", "attempted");

    private string WriteRelease()
    {
        File.WriteAllBytes(Path.Combine(_release, "Matinee-0.7.0-win-x64.zip"), _package);
        File.WriteAllBytes(Path.Combine(_release, SetupName), _setup);
        var zipSha = Convert.ToHexStringLower(SHA256.HashData(_package));
        var manifest = "{\"schema\":1,\"version\":\"0.7.0\",\"tag\":\"v0.7.0\",\"packages\":{\"win-x64\":"
            + $"{{\"file\":\"Matinee-0.7.0-win-x64.zip\",\"size\":{_package.Length},\"sha256\":\"{zipSha}\","
            + $"\"installer\":{{\"file\":\"{SetupName}\",\"size\":{_setup.Length},\"sha256\":\"{SetupSha}\"}}}}}}}}";
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var json = Encoding.UTF8.GetBytes(manifest);
        File.WriteAllBytes(Path.Combine(_release, "release.json"), json);
        File.WriteAllBytes(Path.Combine(_release, "release.json.sig"),
            key.SignData(json, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        return key.ExportSubjectPublicKeyInfoPem();
    }

    /// <summary>A setup downloaded on an earlier run, already in the updates folder.</summary>
    private void Stage(bool attempted = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StagedSetup)!);
        File.WriteAllBytes(StagedSetup, _setup);
        if (attempted) File.WriteAllBytes(Marker, []);
    }

    /// <summary>Reads from the release folder; a download reports 42 % and then waits for the gate (or the token).</summary>
    private sealed class HeldSource(IUpdateSource inner, Task gate) : IUpdateSource
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> Downloads { get; } = [];

        public Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct) => inner.ReadAsync(name, maxBytes, ct);

        public async Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct)
        {
            lock (Downloads) Downloads.Add(name);
            Started.TrySetResult();
            progress?.Report(0.42);
            try
            {
                await gate.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                Cancelled.TrySetResult();
                throw;
            }
            await inner.DownloadAsync(name, destination, expectedSize, progress, ct);
        }
    }

    private sealed class BrokenSource(IUpdateSource inner) : IUpdateSource
    {
        public Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct) => inner.ReadAsync(name, maxBytes, ct);

        public Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct) =>
            throw new IOException("connection reset");
    }

    private sealed class SwitchingSource(IUpdateSource broken, IUpdateSource working) : IUpdateSource
    {
        public bool Working { get; set; }

        public Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct) => working.ReadAsync(name, maxBytes, ct);

        public Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct) =>
            (Working ? working : broken).DownloadAsync(name, destination, expectedSize, progress, ct);
    }

    /// <summary>Starts nothing: records each launch and hands back a setup that runs until <see cref="Exit"/> (the latest one's) is completed.</summary>
    private sealed class FakeLauncher(bool starts) : ISetupLauncher
    {
        public List<IReadOnlyList<string>> Launches { get; } = [];
        public TaskCompletionSource<int> Exit { get; private set; } = new();

        public Task<int>? TryStart(string setup, IReadOnlyList<string> args, string installFolder)
        {
            // Exit first: the setup starts off the test's thread, and a test that sees the launch takes this Exit.
            Exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (Launches) Launches.Add(args.ToList());
            return starts ? Exit.Task : null;
        }
    }

    private (UpdateService Service, FakeLauncher Launcher) Service(IUpdateSource? source = null, bool launches = true)
    {
        source ??= new FolderUpdateSource(_release);
        var launcher = new FakeLauncher(launches);
        var service = new UpdateService(new UpdateChecker(source, _pem), source, Current, "win-x64", _install,
            _data, Path.Combine(_root, "temp"), new FakeInstallRecords(perUser: _install), launcher, () => false, new FakeTimeProvider(), (_, _) => { });
        return (service, launcher);
    }

    private UpdateBannerViewModel Banner(UpdateService service, bool metered = false) =>
        new(service, () => metered, uri =>
        {
            _opened.Add(uri);
            return true;
        }, _logged.Add);

    /// <summary>A banner whose look for a staged setup waits until <paramref name="gate"/> is set.</summary>
    private UpdateBannerViewModel HeldFindBanner(UpdateService service, ManualResetEventSlim gate, bool metered = false) =>
        new(service, () => metered, _ => true, _logged.Add)
        {
            FindStaged = offer =>
            {
                Assert.True(gate.Wait(Wait.DefaultTimeout), "the test never let the find go on");
                return service.FindStaged(offer);
            },
        };

    /// <summary>An offer as a check of the release folder makes it, for the given kind of install.</summary>
    private UpdateOffer Offer(InstallKind kind, AppVersion? version = null, string? sha = null)
    {
        var v = version ?? Next;
        var package = new ManifestPackage($"Matinee-{v}-win-x64.zip", _package.Length, "00",
            new ManifestPackage($"Matinee-{v}-win-x64-setup.exe", _setup.Length, sha ?? SetupSha));
        var manifest = new ReleaseManifest(v, $"v{v}", new Dictionary<string, ManifestPackage> { ["win-x64"] = package });
        return new UpdateOffer(v, kind, new CheckResult.Available(manifest, package, [], []));
    }

    private static Task ReadyOf(UpdateBannerViewModel banner) =>
        Wait.Until(() => banner.State == BannerState.Ready, "the banner to say the update is ready");

    /// <summary>An offer's staged setup is looked for off the UI thread: the banner gets to its state a moment later.</summary>
    private static Task StateOf(UpdateBannerViewModel banner, BannerState state) =>
        Wait.Until(() => banner.State == state, $"the banner to be {state}");

    private static Task LaunchesOf(FakeLauncher launcher, int count) =>
        Wait.Until(() => launcher.Launches.Count == count, $"{count} setup launch(es)");

    private static void AssertNoButtons(UpdateBannerViewModel banner)
    {
        Assert.False(banner.CanDownload);
        Assert.False(banner.CanRestart);
        Assert.False(banner.CanRetry);
        Assert.False(banner.IsDownloading);
        Assert.False(banner.CanDismiss);
    }

    [Fact]
    public async Task PortableOfferOpensTheReleasePage()
    {
        var (service, launcher) = Service();
        var banner = Banner(service);

        banner.Show(Offer(InstallKind.Portable));

        Assert.Equal(BannerState.Available, banner.State);
        Assert.Equal("Matinee 0.7.0 is available.", banner.Text);
        Assert.True(banner.CanDownload);
        Assert.True(banner.CanDismiss);
        await banner.DownloadCommand.ExecuteAsync(null);

        Assert.Equal([UpdateSources.ReleasePage("v0.7.0")], _opened);
        Assert.Equal(BannerState.Available, banner.State);
        Assert.False(File.Exists(StagedSetup));
        Assert.Empty(launcher.Launches);
    }

    [Fact]
    public async Task InstalledOfferDownloadsQuietlyThenShowsReady()
    {
        var gate = new TaskCompletionSource();
        var source = new HeldSource(new FolderUpdateSource(_release), gate.Task);
        var (service, launcher) = Service(source);
        var banner = Banner(service);

        await service.CheckNowAsync(CancellationToken.None);
        await source.Started.Task.WaitAsync(Wait.DefaultTimeout);

        Assert.Equal(BannerState.Hidden, banner.State);
        Assert.False(banner.IsVisible);
        gate.SetResult();
        await ReadyOf(banner);

        Assert.Equal("Matinee 0.7.0 is ready.", banner.Text);
        Assert.True(banner.CanRestart);
        Assert.True(banner.CanDismiss);
        Assert.False(banner.CanDownload);
        Assert.False(banner.ShowsShield);
        Assert.True(File.Exists(StagedSetup));
        Assert.Empty(launcher.Launches);
    }

    [Fact]
    public async Task MeteredOfferWaitsForDownload()
    {
        var (service, _) = Service();
        var banner = Banner(service, metered: true);

        await service.CheckNowAsync(CancellationToken.None);
        await StateOf(banner, BannerState.Available);

        Assert.Equal("Matinee 0.7.0 is available.", banner.Text);
        Assert.False(File.Exists(StagedSetup));
        await banner.DownloadCommand.ExecuteAsync(null);

        Assert.Equal(BannerState.Ready, banner.State);
        Assert.Equal("Matinee 0.7.0 is ready.", banner.Text);
        Assert.True(File.Exists(StagedSetup));
    }

    [Theory]
    [InlineData(false, BannerState.Ready, "Matinee 0.7.0 is ready.")]
    [InlineData(true, BannerState.Failed, "Couldn't install Matinee 0.7.0.")]
    public async Task AStagedSetupShowsReadyOrThatItFailedBeforeWithoutDownloading(bool attempted, BannerState state, string text)
    {
        Stage(attempted);
        var (service, launcher) = Service(new BrokenSource(new FolderUpdateSource(_release)));
        var banner = Banner(service);

        await service.CheckNowAsync(CancellationToken.None);
        await StateOf(banner, state);

        Assert.Equal(text, banner.Text);
        Assert.Equal(attempted, banner.CanRetry);
        Assert.Equal(!attempted, banner.CanRestart);
        Assert.True(banner.CanDismiss);
        Assert.Empty(launcher.Launches);
        Assert.Empty(_logged);
    }

    [Fact]
    public async Task RestartShowsInstalling()
    {
        Stage();
        var (service, launcher) = Service();
        var banner = Banner(service);
        await service.CheckNowAsync(CancellationToken.None);
        await ReadyOf(banner);

        var restart = banner.RestartCommand.ExecuteAsync(null);

        // Said at once, buttons gone; the setup is checked and started off the UI thread.
        Assert.Equal(BannerState.Installing, banner.State);
        Assert.Equal("Installing Matinee 0.7.0…", banner.Text);
        Assert.True(banner.IsVisible);
        AssertNoButtons(banner);
        await LaunchesOf(launcher, 1);
        Assert.Contains("/RELAUNCH", Assert.Single(launcher.Launches));
        Assert.Equal(BannerState.Installing, banner.State);
        Assert.False(restart.IsCompleted);
    }

    [Fact]
    public async Task SetupThatExitsEarlyShowsNotInstalled()
    {
        Stage();
        var (service, launcher) = Service();
        var banner = Banner(service);
        await service.CheckNowAsync(CancellationToken.None);
        await ReadyOf(banner);
        var restart = banner.RestartCommand.ExecuteAsync(null);
        await LaunchesOf(launcher, 1);

        launcher.Exit.SetResult(1);
        await restart;

        Assert.Equal(BannerState.Failed, banner.State);
        Assert.Equal("The update wasn't installed.", banner.Text);
        Assert.True(banner.CanRestart);
        Assert.False(banner.CanRetry);
        Assert.True(banner.CanDismiss);

        // Restart to update is there again, and starts setup again.
        _ = banner.RestartCommand.ExecuteAsync(null);
        await LaunchesOf(launcher, 2);
        Assert.Equal(BannerState.Installing, banner.State);
    }

    [Fact]
    public async Task LauncherRefusalShowsNotInstalled()
    {
        Stage();
        var (service, launcher) = Service(launches: false);
        var banner = Banner(service);
        await service.CheckNowAsync(CancellationToken.None);
        await ReadyOf(banner);

        await banner.RestartCommand.ExecuteAsync(null);

        Assert.Equal(BannerState.Failed, banner.State);
        Assert.Equal("The update wasn't installed.", banner.Text);
        Assert.True(banner.CanRestart);
        Assert.Single(launcher.Launches);
    }

    /// <summary>Restart, and Retry after a failed install, start setup, which asks for admin rights on an all-users install.</summary>
    [Theory]
    [InlineData(false, BannerState.Ready)]
    [InlineData(true, BannerState.Failed)]
    public async Task StartingSetupForAllUsersShowsTheShield(bool attempted, BannerState state)
    {
        Stage(attempted);
        var allUsers = Banner(Service().Service);
        var perUser = Banner(Service().Service);

        allUsers.Show(Offer(InstallKind.AllUsers));
        perUser.Show(Offer(InstallKind.PerUser));
        await StateOf(allUsers, state);
        await StateOf(perUser, state);

        Assert.Equal((!attempted, attempted), (allUsers.ShowsShield, allUsers.RetryShowsShield));
        Assert.Equal((false, false), (perUser.ShowsShield, perUser.RetryShowsShield));
    }

    /// <summary>Retry after a failed download only downloads again: no shield, also on an all-users install.</summary>
    [Fact]
    public async Task RetryAfterAFailedDownloadHasNoShield()
    {
        var (service, _) = Service(new BrokenSource(new FolderUpdateSource(_release)));
        var banner = Banner(service, metered: true);
        banner.Show(Offer(InstallKind.AllUsers));
        await StateOf(banner, BannerState.Available);

        await banner.DownloadCommand.ExecuteAsync(null);

        Assert.Equal(BannerState.Failed, banner.State);
        Assert.True(banner.CanRetry);
        Assert.False(banner.RetryShowsShield);
    }

    [Fact]
    public async Task RetryClearsTheAttemptFirst()
    {
        Stage(attempted: true);
        // The old marker can be deleted but not written over: setup only starts if Retry cleared it first.
        if (OperatingSystem.IsWindows()) File.SetAttributes(Marker, FileAttributes.Hidden);
        else File.SetUnixFileMode(Marker, UnixFileMode.UserRead);
        var (service, launcher) = Service();
        var banner = Banner(service);
        await service.CheckNowAsync(CancellationToken.None);
        await StateOf(banner, BannerState.Failed);

        _ = banner.RetryCommand.ExecuteAsync(null);

        await LaunchesOf(launcher, 1);
        Assert.Equal(BannerState.Installing, banner.State);
        Assert.Equal("Installing Matinee 0.7.0…", banner.Text);
    }

    [Fact]
    public async Task QuietDownloadFailureOffersDownload()
    {
        var (service, _) = Service(new BrokenSource(new FolderUpdateSource(_release)));
        var banner = Banner(service);

        await service.CheckNowAsync(CancellationToken.None);
        await Wait.Until(() => banner.State == BannerState.Available, "the banner to offer the download");

        Assert.Equal("Matinee 0.7.0 is available.", banner.Text);
        Assert.True(banner.CanDownload);
        Assert.IsType<IOException>(Assert.Single(_logged));
    }

    [Fact]
    public async Task LaterHidesForTheRun()
    {
        var banner = Banner(Service().Service, metered: true);
        banner.Show(Offer(InstallKind.PerUser));
        await StateOf(banner, BannerState.Available);

        banner.LaterCommand.Execute(null);
        banner.Show(Offer(InstallKind.PerUser));
        banner.Show(Offer(InstallKind.PerUser, new AppVersion(0, 8, 0)));

        Assert.Equal(BannerState.Hidden, banner.State);
    }

    [Fact]
    public async Task CheckForUpdatesAfterLaterBringsTheBannerBack()
    {
        var (service, _) = Service();
        var banner = Banner(service);
        await service.CheckNowAsync(CancellationToken.None);
        await ReadyOf(banner);
        banner.LaterCommand.Execute(null);

        // The next automatic check stays quiet; the user asking does not.
        await service.CheckNowAsync(CancellationToken.None);
        Assert.Equal(BannerState.Hidden, banner.State);
        var result = await service.CheckForUserAsync(CancellationToken.None);

        Assert.IsType<CheckResult.Available>(result);
        await ReadyOf(banner);
        Assert.Equal("Matinee 0.7.0 is ready.", banner.Text);
    }

    /// <summary>
    /// "Check for updates" while the update downloads quietly shows that download, with its progress and Cancel; it is
    /// still one download.
    /// </summary>
    [Fact]
    public async Task CheckForUpdatesDuringAQuietDownloadShowsIt()
    {
        var gate = new TaskCompletionSource();
        var source = new HeldSource(new FolderUpdateSource(_release), gate.Task);
        var (service, _) = Service(source);
        var banner = Banner(service);
        await service.CheckNowAsync(CancellationToken.None);
        await source.Started.Task.WaitAsync(Wait.DefaultTimeout);
        Assert.Equal(BannerState.Hidden, banner.State);

        await service.CheckForUserAsync(CancellationToken.None);

        await StateOf(banner, BannerState.Downloading);
        await Wait.Until(() => banner.Text == "Downloading Matinee 0.7.0… 42%", "the joined download's progress");
        Assert.True(banner.IsDownloading);
        Assert.True(banner.CancelCommand.CanExecute(null));
        gate.SetResult();
        await ReadyOf(banner);
        Assert.Equal("Matinee 0.7.0 is ready.", banner.Text);
        Assert.Equal([SetupName], source.Downloads);
        Assert.Empty(_logged);
    }

    /// <summary>Cancel on a quiet download the user brought into view stops it: nothing is staged, and it doesn't come back as ready.</summary>
    [Fact]
    public async Task CancellingAJoinedQuietDownloadStopsIt()
    {
        var gate = new TaskCompletionSource();
        var source = new HeldSource(new FolderUpdateSource(_release), gate.Task);
        var (service, _) = Service(source);
        var banner = Banner(service);
        await service.CheckNowAsync(CancellationToken.None);
        await source.Started.Task.WaitAsync(Wait.DefaultTimeout);
        await service.CheckForUserAsync(CancellationToken.None);
        await StateOf(banner, BannerState.Downloading);

        banner.CancelCommand.Execute(null);

        await StateOf(banner, BannerState.Available);
        Assert.Equal("Matinee 0.7.0 is available.", banner.Text);
        await source.Cancelled.Task.WaitAsync(Wait.DefaultTimeout); // the shared download itself stopped
        // A new download of that version waits for the cancelled one to have cleared up, so this one is a second
        // download, and the banner (which didn't ask for it) stays as it is.
        gate.SetResult();
        var again = await service.DownloadAsync(Offer(InstallKind.PerUser), null, CancellationToken.None);
        Assert.Equal(StagedSetup, again.Setup);
        Assert.Equal(2, source.Downloads.Count);
        Assert.Equal(BannerState.Available, banner.State);
        Assert.Empty(_logged);
    }

    /// <summary>
    /// "Check for updates" while the banner hashes a staged setup isn't lost. Here the user said Later during the
    /// hash (so what the hash found isn't shown), then asked: the manual offer is shown once the hash is done.
    /// </summary>
    [Fact]
    public async Task CheckForUpdatesWhileTheStagedSetupIsLookedForIsShownAfterwards()
    {
        var (service, _) = Service();
        using var gate = new ManualResetEventSlim(true);
        var banner = HeldFindBanner(service, gate, metered: true);
        banner.Show(Offer(InstallKind.PerUser));
        await StateOf(banner, BannerState.Available);

        gate.Reset();
        banner.Show(Offer(InstallKind.PerUser, Newer));
        banner.LaterCommand.Execute(null);
        banner.Show(Offer(InstallKind.PerUser, Newer) with { Manual = true });
        Assert.Equal(BannerState.Hidden, banner.State);
        gate.Set();

        await Wait.Until(() => banner.Text == "Matinee 0.8.0 is available.", "the manual offer to be shown");
        Assert.Equal(BannerState.Available, banner.State);
    }

    /// <summary>An automatic offer that arrives during the hash is shown too, once the hash is done.</summary>
    [Fact]
    public async Task AnOfferThatArrivesWhileLookingIsShownAfterwards()
    {
        var (service, _) = Service();
        using var gate = new ManualResetEventSlim(false);
        var banner = HeldFindBanner(service, gate, metered: true);

        banner.Show(Offer(InstallKind.PerUser));
        banner.Show(Offer(InstallKind.PerUser, Newer));
        gate.Set();

        await Wait.Until(() => banner.Text == "Matinee 0.8.0 is available.", "the later offer to be shown");
        Assert.Equal(BannerState.Available, banner.State);
    }

    /// <summary>
    /// While a newer offer's staged setup is looked for, the banner keeps showing the older offer, and Download fetches
    /// that one: the text and the download agree.
    /// </summary>
    [Fact]
    public async Task WhileLookingTheTextAndDownloadStayOnTheShownOffer()
    {
        var download = new TaskCompletionSource();
        var source = new HeldSource(new FolderUpdateSource(_release), download.Task);
        var (service, _) = Service(source);
        using var gate = new ManualResetEventSlim(true);
        var banner = HeldFindBanner(service, gate, metered: true);
        banner.Show(Offer(InstallKind.PerUser));
        await StateOf(banner, BannerState.Available);

        gate.Reset();
        banner.Show(Offer(InstallKind.PerUser, Newer));
        Assert.Equal("Matinee 0.7.0 is available.", banner.Text);
        var downloading = banner.DownloadCommand.ExecuteAsync(null);
        await Wait.Until(() => banner.Text == "Downloading Matinee 0.7.0… 42%", "the shown offer's download");
        download.SetResult();
        await downloading;
        Assert.Equal([SetupName], source.Downloads);
        Assert.Equal(BannerState.Ready, banner.State);
        Assert.Equal("Matinee 0.7.0 is ready.", banner.Text);

        // The find ends after the download: the newer offer is shown then (on a metered connection, item 38).
        gate.Set();
        await Wait.Until(() => banner.Text == "Matinee 0.8.0 is available.", "the newer offer to be shown");
    }

    [Fact]
    public async Task CheckForUpdatesWhileTheBannerIsShownChangesNothing()
    {
        var (service, _) = Service(new BrokenSource(new FolderUpdateSource(_release)));
        var banner = Banner(service, metered: true);
        await service.CheckNowAsync(CancellationToken.None);
        await StateOf(banner, BannerState.Available);
        await banner.DownloadCommand.ExecuteAsync(null);
        Assert.Equal(BannerState.Failed, banner.State);

        await service.CheckForUserAsync(CancellationToken.None);

        Assert.Equal(BannerState.Failed, banner.State);
        Assert.Equal("Couldn't download the update.", banner.Text);
    }

    [Fact]
    public async Task AnOfferForTheVersionAlreadyShownChangesNothing()
    {
        var banner = Banner(Service().Service, metered: true);
        banner.Show(Offer(InstallKind.PerUser));
        await StateOf(banner, BannerState.Available);
        var changes = new List<string?>();
        banner.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        banner.Show(Offer(InstallKind.PerUser));

        Assert.Empty(changes);
    }

    [Fact]
    public async Task DownloadProgressUpdatesText()
    {
        var gate = new TaskCompletionSource();
        var (service, _) = Service(new HeldSource(new FolderUpdateSource(_release), gate.Task));
        var banner = Banner(service, metered: true);
        await service.CheckNowAsync(CancellationToken.None);
        await StateOf(banner, BannerState.Available);

        var download = banner.DownloadCommand.ExecuteAsync(null);
        await Wait.Until(() => banner.Text.EndsWith("42%", StringComparison.Ordinal), "the banner to show 42%");

        Assert.Equal(BannerState.Downloading, banner.State);
        Assert.Equal("Downloading Matinee 0.7.0… 42%", banner.Text);
        Assert.Equal(0.42, banner.Progress, 3);
        Assert.False(banner.CanDismiss);
        gate.SetResult();
        await download;
        Assert.Equal(BannerState.Ready, banner.State);
    }

    [Fact]
    public async Task CancelReturnsToAvailable()
    {
        var gate = new TaskCompletionSource();
        var (service, launcher) = Service(new HeldSource(new FolderUpdateSource(_release), gate.Task));
        var banner = Banner(service, metered: true);
        await service.CheckNowAsync(CancellationToken.None);
        await StateOf(banner, BannerState.Available);
        var download = banner.DownloadCommand.ExecuteAsync(null);
        await Wait.Until(() => banner.Progress > 0, "download progress");

        banner.CancelCommand.Execute(null);
        await download;

        Assert.Equal(BannerState.Available, banner.State);
        Assert.Equal("Matinee 0.7.0 is available.", banner.Text);
        Assert.Empty(launcher.Launches);
    }

    [Theory]
    [InlineData(false, "Couldn't download the update.")]
    [InlineData(true, "The update didn't pass its check.")]
    public async Task AFailedDownloadSaysWhyAndOffersRetry(bool tampered, string text)
    {
        var working = new FolderUpdateSource(_release);
        var banner = Banner(Service(tampered ? working : new BrokenSource(working)).Service, metered: true);
        banner.Show(Offer(InstallKind.PerUser, sha: tampered ? new string('0', 64) : null)); // the file served doesn't hash to this
        await StateOf(banner, BannerState.Available);

        await banner.DownloadCommand.ExecuteAsync(null);

        Assert.Equal(BannerState.Failed, banner.State);
        Assert.Equal(text, banner.Text);
        Assert.True(banner.RetryCommand.CanExecute(null));
        Assert.False(banner.DownloadCommand.CanExecute(null));
        Assert.False(banner.CanRestart);
    }

    [Fact]
    public async Task RetryRunsTheDownloadAgain()
    {
        var source = new SwitchingSource(new BrokenSource(new FolderUpdateSource(_release)), new FolderUpdateSource(_release));
        var (service, launcher) = Service(source);
        var banner = Banner(service, metered: true);
        await service.CheckNowAsync(CancellationToken.None);
        await StateOf(banner, BannerState.Available);
        await banner.DownloadCommand.ExecuteAsync(null);
        Assert.Equal(BannerState.Failed, banner.State);

        source.Working = true;
        await banner.RetryCommand.ExecuteAsync(null);

        Assert.Equal(BannerState.Ready, banner.State);
        Assert.Empty(launcher.Launches);
    }

    [Fact]
    public async Task AnUpdateAlreadyRunningSaysSoWithOnlyLater()
    {
        var (service, launcher) = Service();
        var banner = Banner(service, metered: true);
        await service.CheckNowAsync(CancellationToken.None);
        await StateOf(banner, BannerState.Available);

        // A setup started for this install holds the lock.
        using (new LockHolder(_install))
            await banner.DownloadCommand.ExecuteAsync(null);

        Assert.Equal(BannerState.Blocked, banner.State);
        Assert.Equal("Matinee is already being updated.", banner.Text);
        Assert.False(banner.RetryCommand.CanExecute(null));
        Assert.True(banner.LaterCommand.CanExecute(null));
        Assert.Empty(launcher.Launches);
    }

    /// <summary>A newer release arrives while an older one is ready: Restart for the older one stays until the newer is staged.</summary>
    [Fact]
    public async Task ANewerOfferKeepsTheStagedOneOnShowUntilItIsStaged()
    {
        Stage();
        File.WriteAllBytes(Path.Combine(_release, $"Matinee-{Newer}-win-x64-setup.exe"), _setup);
        var gate = new TaskCompletionSource();
        var source = new HeldSource(new FolderUpdateSource(_release), gate.Task);
        var (service, _) = Service(source);
        var banner = Banner(service);
        banner.Show(Offer(InstallKind.PerUser));
        await ReadyOf(banner);

        banner.Show(Offer(InstallKind.PerUser, Newer));
        await source.Started.Task.WaitAsync(Wait.DefaultTimeout);

        Assert.Equal(BannerState.Ready, banner.State);
        Assert.Equal("Matinee 0.7.0 is ready.", banner.Text);
        Assert.True(banner.CanRestart);
        gate.SetResult();
        await Wait.Until(() => banner.Text == "Matinee 0.8.0 is ready.", "the newer update to be ready");
        Assert.Equal(BannerState.Ready, banner.State);
    }

    [Fact]
    public async Task ANewerOfferThatFailsToDownloadLeavesTheStagedOneOnShow()
    {
        Stage();
        var (service, _) = Service(new BrokenSource(new FolderUpdateSource(_release)));
        var banner = Banner(service);
        banner.Show(Offer(InstallKind.PerUser));
        await ReadyOf(banner);

        banner.Show(Offer(InstallKind.PerUser, Newer));
        await Wait.Until(() => _logged.Count == 1, "the failed download to be logged");

        Assert.Equal(BannerState.Ready, banner.State);
        Assert.Equal("Matinee 0.7.0 is ready.", banner.Text);
        Assert.True(banner.CanRestart);
    }

    /// <summary>A metered connection downloads nothing by itself, so the ready update isn't given up for one that has yet
    /// to be fetched. The newer one still comes once an offer finds the connection unmetered.</summary>
    [Fact]
    public async Task OnAMeteredConnectionANewerOfferLeavesTheReadyOneOnShow()
    {
        Stage();
        File.WriteAllBytes(Path.Combine(_release, $"Matinee-{Newer}-win-x64-setup.exe"), _setup);
        var (service, _) = Service();
        using var gate = new ManualResetEventSlim(true);
        var metered = new Queue<bool>([true, false]);
        var banner = new UpdateBannerViewModel(service, metered.Dequeue, _ => true, _logged.Add)
        {
            FindStaged = offer =>
            {
                Assert.True(gate.Wait(Wait.DefaultTimeout), "the test never let the find go on");
                return service.FindStaged(offer);
            },
        };
        banner.Show(Offer(InstallKind.PerUser));
        await ReadyOf(banner);

        gate.Reset();
        banner.Show(Offer(InstallKind.PerUser, Newer)); // metered
        banner.Show(Offer(InstallKind.PerUser, Newer)); // waits for the first, then unmetered
        gate.Set();

        await Wait.Until(() => banner.Text != "Matinee 0.7.0 is ready.", "the newer update to take over");
        Assert.Equal("Matinee 0.8.0 is ready.", banner.Text);
        Assert.Empty(metered);
    }

    [Fact]
    public async Task ABrowserThatWontOpenIsLogged()
    {
        var (service, _) = Service();
        var banner = new UpdateBannerViewModel(service, () => false, _ => false, _logged.Add);
        banner.Show(Offer(InstallKind.Portable));

        await banner.DownloadCommand.ExecuteAsync(null);

        Assert.Contains("releases/tag/v0.7.0", Assert.IsType<InvalidOperationException>(Assert.Single(_logged)).Message);
        Assert.Equal(BannerState.Available, banner.State);
    }
}
