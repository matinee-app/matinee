using Avalonia.Headless.XUnit;
using System.Security.Cryptography;
using System.Text;
using Matinee.App.Updates;
using Matinee.Update;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

public sealed class UpdateServiceTests : IDisposable
{
    private static readonly AppVersion Current = new(0, 6, 0);
    private static readonly AppVersion Next = new(0, 7, 0);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "matinee-update-svc-" + Guid.NewGuid().ToString("N"));
    private readonly string _release;
    private readonly string _data;
    private readonly string _install;
    private readonly string _tempPath;
    private readonly string _pem;
    private readonly byte[] _package = Encoding.UTF8.GetBytes(new string('x', 5000));
    private readonly byte[] _setup = Encoding.UTF8.GetBytes(new string('s', 3000));
    private readonly CountingTime _time = new();
    private readonly List<(string Category, Exception Error)> _logged = [];

    public UpdateServiceTests()
    {
        _release = Directory.CreateDirectory(Path.Combine(_root, "release")).FullName;
        _data = Path.Combine(_root, "data");
        _install = Directory.CreateDirectory(Path.Combine(_root, "apps", "Matinee")).FullName;
        _tempPath = Directory.CreateDirectory(Path.Combine(_root, "temp")).FullName;

        File.WriteAllText(Path.Combine(_install, "Matinee.exe"), "exe");
        File.WriteAllText(Path.Combine(_install, InstallFolder.Uninstaller), "uninstaller");

        _pem = WriteRelease();
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>Counts how often a timer fired. They fire inside <see cref="FakeTimeProvider.Advance"/>, so the count is
    /// final when it returns, where the check a timer starts runs on another thread.</summary>
    private sealed class CountingTime : FakeTimeProvider
    {
        public int Fired;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(s =>
            {
                Interlocked.Increment(ref Fired);
                callback(s);
            }, state, dueTime, period);
    }

    private const string SetupName = "Matinee-0.7.0-win-x64-setup.exe";

    /// <summary>
    /// Writes the zip, the setup and a test-key-signed manifest naming them (the setup with <paramref name="setupSha"/>
    /// and <paramref name="setupName"/> when given); returns the test key's public PEM.
    /// </summary>
    private string WriteRelease(string? setupSha = null, string setupName = SetupName)
    {
        File.WriteAllBytes(Path.Combine(_release, "Matinee-0.7.0-win-x64.zip"), _package);
        File.WriteAllBytes(Path.Combine(_release, SetupName), _setup);
        var zipSha = Convert.ToHexStringLower(SHA256.HashData(_package));
        setupSha ??= Convert.ToHexStringLower(SHA256.HashData(_setup));
        var manifest = "{\"schema\":1,\"version\":\"0.7.0\",\"tag\":\"v0.7.0\",\"packages\":{\"win-x64\":"
            + $"{{\"file\":\"Matinee-0.7.0-win-x64.zip\",\"size\":{_package.Length},\"sha256\":\"{zipSha}\","
            + $"\"installer\":{{\"file\":\"{setupName}\",\"size\":{_setup.Length},\"sha256\":\"{setupSha}\"}}}}}}}}";
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var json = Encoding.UTF8.GetBytes(manifest);
        File.WriteAllBytes(Path.Combine(_release, "release.json"), json);
        File.WriteAllBytes(Path.Combine(_release, "release.json.sig"),
            key.SignData(json, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        return key.ExportSubjectPublicKeyInfoPem();
    }

    /// <summary>Counts manifest reads and package downloads, and holds each one until <paramref name="gate"/> opens.</summary>
    private sealed class CountingSource(IUpdateSource inner, Task? gate = null) : IUpdateSource
    {
        public int Reads;
        public int Downloads;

        public async Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct)
        {
            if (name == "release.json") Interlocked.Increment(ref Reads);
            if (gate is not null) await gate;
            return await inner.ReadAsync(name, maxBytes, ct);
        }

        public async Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct)
        {
            Interlocked.Increment(ref Downloads);
            if (gate is not null) await gate;
            await inner.DownloadAsync(name, destination, expectedSize, progress, ct);
        }
    }

    /// <summary>A download that leaves half a file behind and then fails.</summary>
    private sealed class CuttingSource : IUpdateSource
    {
        public Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct) => throw new NotSupportedException();

        public Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(destination, "half");
            throw new IOException("connection reset");
        }
    }

    /// <summary>Records each start; the setup "runs" until <see cref="Exit"/> completes (never, unless a test does it).</summary>
    private sealed class FakeSetupLauncher(bool starts = true) : ISetupLauncher
    {
        public List<(string Setup, IReadOnlyList<string> Args, string Install)> Starts { get; } = [];
        public TaskCompletionSource<int> Exit { get; } = new();

        public Task<int>? TryStart(string setup, IReadOnlyList<string> args, string installFolder)
        {
            Starts.Add((setup, args.ToList(), installFolder));
            return starts ? Exit.Task : null;
        }
    }

    /// <param name="records">Inno's uninstall entries; by default this user's names the install (a per-user install).</param>
    private UpdateService Create(IUpdateSource source, string? install = null, FakeSetupLauncher? launcher = null,
        string? pem = null, Func<bool>? otherInstancesRunning = null, FakeInstallRecords? records = null,
        Func<bool>? uninstalling = null, Action<Task<int>>? untilSetupRuns = null, Func<bool>? setupRunning = null) =>
        new(new UpdateChecker(source, pem ?? _pem), source, Current, "win-x64", install ?? _install, _data, _tempPath,
            records ?? new FakeInstallRecords(perUser: install ?? _install), launcher ?? new FakeSetupLauncher(), otherInstancesRunning ?? (() => false), _time,
            (category, error) => _logged.Add((category, error)), uninstalling, untilSetupRuns, setupRunning);

    private IUpdateSource Folder() => new FolderUpdateSource(_release);

    private static async Task<UpdateOffer> Offer(UpdateService service)
    {
        UpdateOffer? offer = null;
        service.Offered += o => offer = o;
        await service.CheckNowAsync(CancellationToken.None);
        return offer!;
    }

    private string Staged => Path.Combine(_data, "updates", "0.7.0");
    private string StagedSetup => Path.Combine(Staged, SetupName);
    private string Marker => Path.Combine(Staged, "attempted");
    private string SetupLog => Path.Combine(Staged, "setup.log");

    [Fact]
    public async Task StartChecksAfter10SecondsAndEvery24Hours()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new CountingSource(Folder(), gate.Task);
        using var service = Create(source);
        using var offered = new SemaphoreSlim(0);
        service.Offered += _ => offered.Release();

        service.Start();
        _time.Advance(TimeSpan.FromSeconds(9));
        Assert.Equal(0, _time.Fired);

        _time.Advance(TimeSpan.FromSeconds(1));
        var first = service.CheckNowAsync(CancellationToken.None); // shares the scheduled check, held at the gate
        gate.SetResult();
        await first; // over for good: the next one can't join it
        Assert.True(await offered.WaitAsync(Wait.DefaultTimeout));
        Assert.Equal(1, source.Reads);

        _time.Advance(TimeSpan.FromHours(23));
        Assert.Equal(1, _time.Fired);
        _time.Advance(TimeSpan.FromHours(1));
        Assert.True(await offered.WaitAsync(Wait.DefaultTimeout));
        Assert.Equal(2, source.Reads);
    }

    [Fact]
    public void StartWithAutomaticChecksOffNeverChecks()
    {
        var source = new CountingSource(Folder());
        using var service = Create(source);

        service.Start(automaticChecks: false);
        _time.Advance(TimeSpan.FromHours(25));

        Assert.Equal(0, _time.Fired);
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public async Task TurningAutomaticChecksOnStartsTheScheduleAndOffStopsIt()
    {
        var source = new CountingSource(Folder());
        using var service = Create(source);
        using var offered = new SemaphoreSlim(0);
        service.Offered += _ => offered.Release();
        service.Start(automaticChecks: false);

        service.SetAutomaticChecks(true);
        _time.Advance(UpdateService.FirstCheckDelay);
        Assert.True(await offered.WaitAsync(Wait.DefaultTimeout));
        Assert.Equal(1, source.Reads);

        service.SetAutomaticChecks(false);
        _time.Advance(TimeSpan.FromHours(25));
        Assert.Equal(1, _time.Fired);
        Assert.Equal(1, source.Reads);
    }

    [Fact]
    public void SetAutomaticChecksBeforeStartDoesNothing()
    {
        var source = new CountingSource(Folder());
        using var service = Create(source);

        service.SetAutomaticChecks(true);
        _time.Advance(TimeSpan.FromHours(25));

        Assert.Equal(0, _time.Fired);
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public void TheSettingWinsOverSetupsChoiceWhichWinsOverOn()
    {
        var records = new FakeInstallRecords(perUser: _install);
        using var service = Create(Folder(), records: records);
        Assert.Equal(InstallKind.PerUser, service.Kind);

        Assert.True(service.AutomaticChecks(null)); // setup left the box ticked
        records.UpdateChecksOff.Add(InstallKind.PerUser);
        Assert.False(service.AutomaticChecks(null)); // setup's box was unticked
        Assert.True(service.AutomaticChecks(true));
        Assert.False(service.AutomaticChecks(false));
    }

    [Fact]
    public void APortableCopyChecksUnlessTheSettingSaysNo()
    {
        var records = new FakeInstallRecords(); // no uninstall entry names the folder
        records.UpdateChecksOff.Add(InstallKind.PerUser);
        using var service = Create(Folder(), records: records);
        Assert.Equal(InstallKind.Portable, service.Kind);

        Assert.True(service.AutomaticChecks(null));
        Assert.False(service.AutomaticChecks(false));
    }

    [Fact]
    public async Task AutomaticCheckFailuresAreOnlyLogged()
    {
        File.Delete(Path.Combine(_release, "release.json"));
        using var service = Create(Folder());
        var offered = false;
        service.Offered += _ => offered = true;

        service.Start();
        _time.Advance(TimeSpan.FromSeconds(10));
        await Wait.Until(() => _logged.Count > 0, "the failure to be logged");

        Assert.False(offered);
        Assert.Equal("update", Assert.Single(_logged).Category);
    }

    [Fact]
    public async Task ManualCheckRaisesOfferedWithTheCheck()
    {
        using var service = Create(Folder());

        var offer = await Offer(service);

        Assert.Equal(Next, offer.Version);
        Assert.Equal(InstallKind.PerUser, offer.Kind);
        Assert.Equal(Next, offer.Check.Manifest.Version);
    }

    [Fact]
    public async Task OfferCarriesTheInstallKind()
    {
        var underTemp = Directory.CreateDirectory(Path.Combine(_tempPath, "unzipped", "Matinee")).FullName;
        File.WriteAllText(Path.Combine(underTemp, InstallFolder.Uninstaller), "u");
        var unzipped = Directory.CreateDirectory(Path.Combine(_root, "apps", "Unzipped")).FullName;

        async Task<InstallKind> KindFor(string install)
        {
            using var service = Create(Folder(), install);
            Assert.Equal(service.Kind, (await Offer(service)).Kind);
            return service.Kind;
        }

        Assert.Equal(InstallKind.Portable, await KindFor(underTemp));
        Assert.Equal(InstallKind.Portable, await KindFor(unzipped));
        Assert.Equal(InstallKind.PerUser, await KindFor(_install));
    }

    /// <summary>The kind is what Inno recorded, not what this user may write: HKLM's entry is all users, HKCU's only me.</summary>
    [Fact]
    public void KindComesFromTheUninstallEntries()
    {
        using var allUsers = Create(Folder(), records: new FakeInstallRecords(allUsers: _install));
        using var perUser = Create(Folder(), records: new FakeInstallRecords(perUser: _install));
        using var neither = Create(Folder(), records: new FakeInstallRecords());

        Assert.Equal(InstallKind.AllUsers, allUsers.Kind);
        Assert.Equal(InstallKind.PerUser, perUser.Kind);
        Assert.Equal(InstallKind.Portable, neither.Kind);
    }

    [Fact]
    public async Task TwoChecksAtOnceReadTheManifestOnce()
    {
        var open = new TaskCompletionSource();
        var source = new CountingSource(Folder(), open.Task);
        using var service = Create(source);
        var offers = 0;
        service.Offered += _ => offers++;

        var first = service.CheckNowAsync(CancellationToken.None);
        var second = service.CheckNowAsync(CancellationToken.None);
        open.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, source.Reads);
        Assert.Equal(1, offers);
    }

    [Fact]
    public async Task DownloadsTheInstallerNotTheZip()
    {
        using var service = Create(Folder());
        var offer = await Offer(service);

        var staged = await service.DownloadAsync(offer, null, CancellationToken.None);

        Assert.Equal(new StagedUpdate(Next, StagedSetup, Attempted: false), staged);
        Assert.Equal(_setup, File.ReadAllBytes(staged.Setup));
        Assert.Equal([StagedSetup], Directory.GetFileSystemEntries(Staged));
    }

    [Fact]
    public async Task AVerifiedStagedSetupIsNotFetchedAgain()
    {
        var source = new CountingSource(Folder());
        using var service = Create(source);
        var offer = await Offer(service);
        await service.DownloadAsync(offer, null, CancellationToken.None);

        var again = await service.DownloadAsync(offer, null, CancellationToken.None);

        Assert.Equal(1, source.Downloads);
        Assert.Equal(StagedSetup, again.Setup);
    }

    [Fact]
    public async Task AStagedSetupWithTheWrongHashIsFetchedAgain()
    {
        var source = new CountingSource(Folder());
        using var service = Create(source);
        var offer = await Offer(service);
        await service.DownloadAsync(offer, null, CancellationToken.None);
        File.WriteAllBytes(StagedSetup, new byte[_setup.Length]);

        var again = await service.DownloadAsync(offer, null, CancellationToken.None);

        Assert.Equal(2, source.Downloads);
        Assert.Equal(_setup, File.ReadAllBytes(again.Setup));
    }

    [Fact]
    public async Task APortableCopyDoesNotDownload()
    {
        File.Delete(Path.Combine(_install, InstallFolder.Uninstaller));
        var source = new CountingSource(Folder());
        using var service = Create(source);
        var offer = await Offer(service);

        var error = await Assert.ThrowsAsync<UpdateCheckException>(() => service.DownloadAsync(offer, null, CancellationToken.None));

        Assert.Equal("package", error.Message);
        Assert.Equal(0, source.Downloads);
        Assert.False(Directory.Exists(Staged));
    }

    [Theory]
    [InlineData("../Matinee-setup.exe")]
    [InlineData("sub/Matinee-setup.exe")]
    public async Task AnInstallerNameThatIsNotABareFileNameIsRefused(string name)
    {
        var pem = WriteRelease(setupName: name);
        var source = new CountingSource(Folder());
        using var service = Create(source, pem: pem);
        var offer = await Offer(service);
        Assert.Equal(name, offer.Check.Package.Installer!.File);

        var error = await Assert.ThrowsAsync<UpdateCheckException>(() => service.DownloadAsync(offer, null, CancellationToken.None));

        Assert.Equal("package", error.Message);
        Assert.Equal(0, source.Downloads);
    }

    [Fact]
    public async Task TwoDownloadsAtOnceDownloadOnce()
    {
        var open = new TaskCompletionSource();
        var source = new CountingSource(Folder());
        // Hold the package download open until both calls are in.
        using var service = Create(new GateOnDownload(source, open.Task));
        var offer = await Offer(service);

        var first = service.DownloadAsync(offer, null, CancellationToken.None);
        var second = service.DownloadAsync(offer, null, CancellationToken.None);
        open.SetResult();
        var results = await Task.WhenAll(first, second);

        Assert.Equal(1, source.Downloads);
        Assert.Equal(results[0], results[1]);
    }

    /// <summary>A caller that joins a download already under way hears its progress too, starting with the latest figure.</summary>
    [Fact]
    public async Task ACallerThatJoinsADownloadHearsItsProgress()
    {
        var open = new TaskCompletionSource();
        var source = new ReportingSource(Folder(), open.Task);
        using var service = Create(source);
        var offer = await Offer(service);
        var heard = new List<double>();
        var progress = new SyncProgress(value => { lock (heard) heard.Add(value); });

        var first = service.DownloadAsync(offer, null, CancellationToken.None);
        await source.Reported.Task.WaitAsync(Wait.DefaultTimeout);
        var second = service.DownloadAsync(offer, progress, CancellationToken.None);
        open.SetResult();
        await Task.WhenAll(first, second);

        lock (heard) Assert.Equal([0.5, 1.0], heard);
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    /// <summary>Reports half way, waits for the gate, then reports the end.</summary>
    private sealed class ReportingSource(IUpdateSource inner, Task gate) : IUpdateSource
    {
        public TaskCompletionSource Reported { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct) => inner.ReadAsync(name, maxBytes, ct);

        public async Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct)
        {
            progress?.Report(0.5);
            Reported.TrySetResult();
            await gate;
            await inner.DownloadAsync(name, destination, expectedSize, null, ct);
            progress?.Report(1.0);
        }
    }

    private sealed class GateOnDownload(IUpdateSource inner, Task gate) : IUpdateSource
    {
        public Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct) =>
            inner.ReadAsync(name, maxBytes, ct);

        public async Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct)
        {
            await gate;
            await inner.DownloadAsync(name, destination, expectedSize, progress, ct);
        }
    }

    [Fact]
    public async Task FailedDownloadLeavesNoStagedFiles()
    {
        using var service = Create(Folder());
        var offer = await Offer(service);
        using var failing = Create(new CuttingSource());

        await Assert.ThrowsAsync<IOException>(() => failing.DownloadAsync(offer, null, CancellationToken.None));

        Assert.False(Directory.Exists(Staged));
    }

    [Fact]
    public async Task DownloadRefusesWhileASetupHoldsTheLock()
    {
        var source = new CountingSource(Folder());
        using var service = Create(source);
        var offer = await Offer(service);
        // What that setup is installing from: it must not be deleted or downloaded again under it.
        Directory.CreateDirectory(Staged);
        File.WriteAllText(StagedSetup, "in use");
        using var setup = new LockHolder(_install);

        var error = await Assert.ThrowsAsync<UpdateCheckException>(() => service.DownloadAsync(offer, null, CancellationToken.None));

        Assert.Equal("busy", error.Message);
        Assert.Equal(0, source.Downloads);
        Assert.Equal("in use", File.ReadAllText(StagedSetup));
    }

    [Fact]
    public async Task TamperedPackageLeavesNoStagedFiles()
    {
        // The signed manifest names a different hash than the setup on disk has.
        var pem = WriteRelease(setupSha: new string('0', 64));
        using var service = Create(Folder(), pem: pem);
        var offer = await Offer(service);

        var error = await Assert.ThrowsAsync<UpdateCheckException>(() => service.DownloadAsync(offer, null, CancellationToken.None));

        Assert.Equal("package", error.Message);
        Assert.False(Directory.Exists(Staged));
    }

    /// <summary>
    /// The first package download writes half a file, says it started, and waits for <see cref="Release"/> (or for its
    /// token): then it fails with <paramref name="failure"/> if given, or finishes. Seeing its token cancelled, it
    /// gives up once <see cref="GivesUp"/> is done, as a real transfer that is closing its file would. Later downloads
    /// don't wait.
    /// </summary>
    private sealed class BlockingSource(IUpdateSource inner, Exception? failure = null) : IUpdateSource
    {
        private int _downloads;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task GivesUp { get; init; } = Task.CompletedTask;
        public int Downloads => _downloads;

        public Task<byte[]> ReadAsync(string name, long maxBytes, CancellationToken ct) =>
            inner.ReadAsync(name, maxBytes, ct);

        public async Task DownloadAsync(string name, string destination, long expectedSize, IProgress<double>? progress, CancellationToken ct)
        {
            if (Interlocked.Increment(ref _downloads) == 1)
            {
                await using var half = new FileStream(destination + ".part", FileMode.Create);
                Started.SetResult();
                try
                {
                    await Release.Task.WaitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    await GivesUp;
                    throw;
                }

                if (failure is not null) throw failure;
            }

            await inner.DownloadAsync(name, destination, expectedSize, progress, ct);
        }
    }


    [Fact]
    public async Task CancelledDownloadLeavesNoStagedFiles()
    {
        var source = new BlockingSource(Folder());
        using var service = Create(source);
        var offer = await Offer(service);
        using var cancel = new CancellationTokenSource();
        var download = service.DownloadAsync(offer, null, cancel.Token);
        await source.Started.Task;

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
        await Wait.Until(() => !Directory.Exists(Staged), "the staged files to be removed");
    }

    [Fact]
    public async Task RetryAfterCancelWaitsForTheCancelledDownloadToClearUp()
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new BlockingSource(Folder()) { GivesUp = closed.Task };
        using var service = Create(source);
        var offer = await Offer(service);
        using var cancel = new CancellationTokenSource();
        var first = service.DownloadAsync(offer, null, cancel.Token);
        await source.Started.Task;
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        // Straight away, while the cancelled one is still closing its file.
        var retry = service.DownloadAsync(offer, null, CancellationToken.None);
        Assert.Equal(1, source.Downloads);
        closed.SetResult();
        var staged = await retry;

        Assert.Equal(2, source.Downloads);
        Assert.Equal(_setup, File.ReadAllBytes(staged.Setup));
    }

    [Fact]
    public async Task OneCallerCancellingLeavesTheOtherDownloadRunning()
    {
        var source = new BlockingSource(Folder());
        using var service = Create(source);
        var offer = await Offer(service);
        using var cancelA = new CancellationTokenSource();
        var a = service.DownloadAsync(offer, null, cancelA.Token);
        var b = service.DownloadAsync(offer, null, CancellationToken.None);
        await source.Started.Task;

        await cancelA.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a);
        source.Release.SetResult();
        var staged = await b;

        Assert.Equal(1, source.Downloads);
        Assert.Equal(_setup, File.ReadAllBytes(staged.Setup));
    }

    [Fact]
    public async Task WhenEveryCallerCancelsTheDownloadStopsAndClearsUp()
    {
        var source = new BlockingSource(Folder());
        using var service = Create(source);
        var offer = await Offer(service);
        using var cancelA = new CancellationTokenSource();
        using var cancelB = new CancellationTokenSource();
        var a = service.DownloadAsync(offer, null, cancelA.Token);
        var b = service.DownloadAsync(offer, null, cancelB.Token);
        await source.Started.Task;

        await cancelA.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a);
        Assert.True(Directory.Exists(Staged), "one caller is still waiting");
        await cancelB.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => b);

        await Wait.Until(() => !Directory.Exists(Staged), "the staged files to be removed");
        Assert.Equal(1, source.Downloads);
    }

    [Fact]
    public async Task AFailedDownloadReachesEveryWaiter()
    {
        var failure = new IOException("disk full");
        var source = new BlockingSource(Folder(), failure);
        using var service = Create(source);
        var offer = await Offer(service);
        var a = service.DownloadAsync(offer, null, CancellationToken.None);
        var b = service.DownloadAsync(offer, null, CancellationToken.None);
        await source.Started.Task;

        source.Release.SetResult();

        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => a));
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => b));
        Assert.Equal(1, source.Downloads);
        await Wait.Until(() => !Directory.Exists(Staged), "the staged files to be removed");
    }

    [Fact]
    public async Task AThrowingOfferedSubscriberDoesNotFailTheCheck()
    {
        using var service = Create(Folder());
        var other = 0;
        service.Offered += _ => throw new InvalidOperationException("boom");
        service.Offered += _ => other++;

        var result = await service.CheckNowAsync(CancellationToken.None);

        Assert.IsType<CheckResult.Available>(result);
        Assert.Equal(1, other);
        Assert.Equal("update", Assert.Single(_logged).Category);
    }

    private string[] RestartArgs(string scope) =>
        ["/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", scope, "/LOG=" + SetupLog, "/RELAUNCH"];

    private string[] OnCloseArgs =>
        ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS", "/CURRENTUSER", "/LOG=" + SetupLog];

    /// <summary>The setup as an earlier run left it: downloaded and verified, with nothing of this run behind it.</summary>
    private void StageDirectly()
    {
        Directory.CreateDirectory(Staged);
        File.WriteAllBytes(StagedSetup, _setup);
    }

    [Fact]
    public async Task StartSetupPassesTheRestartArguments()
    {
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher);
        var staged = await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

        var running = service.StartSetup(staged, SetupMode.Restart);

        Assert.Same(launcher.Exit.Task, running);
        var (setup, args, install) = Assert.Single(launcher.Starts);
        Assert.Equal(StagedSetup, setup);
        Assert.Equal(RestartArgs("/CURRENTUSER"), args);
        Assert.Equal(_install, install);
        Assert.True(File.Exists(Marker));
    }

    [Fact]
    public async Task StartSetupForAnAllUsersInstallAsksForAllUsers()
    {
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher, records: new FakeInstallRecords(allUsers: _install));
        var staged = await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

        Assert.NotNull(service.StartSetup(staged, SetupMode.Restart));

        Assert.Equal(RestartArgs("/ALLUSERS"), Assert.Single(launcher.Starts).Args);
    }

    [Fact]
    public async Task StartSetupRefusesASetupThatNoLongerMatches()
    {
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher);
        var staged = await service.DownloadAsync(await Offer(service), null, CancellationToken.None);
        File.WriteAllBytes(StagedSetup, new byte[_setup.Length]);

        Assert.Null(service.StartSetup(staged, SetupMode.Restart));

        Assert.Empty(launcher.Starts);
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public void StartSetupNeedsThisRunsOffer()
    {
        StageDirectly();
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher);

        Assert.Null(service.StartSetup(new StagedUpdate(Next, StagedSetup, Attempted: false), SetupMode.Restart));

        Assert.Empty(launcher.Starts);
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public async Task AFailedLaunchLeavesNoMarker()
    {
        var launcher = new FakeSetupLauncher(starts: false);
        using var service = Create(Folder(), launcher: launcher);
        var staged = await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

        Assert.Null(service.StartSetup(staged, SetupMode.Restart));

        Assert.Single(launcher.Starts);
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public async Task AnAttemptedSetupIsReportedAsAttempted()
    {
        using var service = Create(Folder());
        var offer = await Offer(service);
        await service.DownloadAsync(offer, null, CancellationToken.None);
        Assert.False(service.FindStaged(offer)!.Attempted);

        File.WriteAllText(Marker, "");

        Assert.True(service.FindStaged(offer)!.Attempted);
        Assert.True((await service.DownloadAsync(offer, null, CancellationToken.None)).Attempted);
    }

    [Fact]
    public async Task FindStagedFindsOnlyAVerifiedSetup()
    {
        var source = new CountingSource(Folder());
        using var service = Create(source);
        var offer = await Offer(service);
        Assert.Null(service.FindStaged(offer));

        StageDirectly();
        Assert.Equal(new StagedUpdate(Next, StagedSetup, Attempted: false), service.FindStaged(offer));

        File.WriteAllBytes(StagedSetup, new byte[_setup.Length]);
        Assert.Null(service.FindStaged(offer));
        Assert.Equal(0, source.Downloads);
    }

    [Fact]
    public async Task ClearAttemptRemovesTheMarker()
    {
        using var service = Create(Folder());
        var staged = await service.DownloadAsync(await Offer(service), null, CancellationToken.None);
        File.WriteAllText(Marker, "");

        service.ClearAttempt(staged);

        Assert.False(File.Exists(Marker));
        Assert.True(File.Exists(StagedSetup));
    }

    [Fact]
    public async Task InstallOnCloseNeedsThisRunsReadyUpdate()
    {
        StageDirectly();
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher);
        var offer = await Offer(service);
        Assert.NotNull(service.FindStaged(offer));

        Assert.False(service.InstallOnClose());

        Assert.Empty(launcher.Starts);
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public async Task InstallOnCloseStartsTheVerySilentSetup()
    {
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher);
        await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

        Assert.True(service.InstallOnClose());

        var (setup, args, install) = Assert.Single(launcher.Starts);
        Assert.Equal(StagedSetup, setup);
        Assert.Equal(OnCloseArgs, args);
        Assert.Equal(_install, install);
        Assert.True(File.Exists(Marker));
    }

    [Fact]
    public async Task InstallOnCloseSkipsAnAttemptedUpdate()
    {
        Directory.CreateDirectory(Staged);
        File.WriteAllText(Marker, "");
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher);
        var staged = await service.DownloadAsync(await Offer(service), null, CancellationToken.None);
        Assert.True(staged.Attempted);

        Assert.False(service.InstallOnClose());

        Assert.Empty(launcher.Starts);
    }

    [Fact]
    public async Task InstallOnCloseSkipsWhenAnotherWindowIsOpen()
    {
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher, otherInstancesRunning: () => true);
        await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

        Assert.False(service.InstallOnClose());

        Assert.Empty(launcher.Starts);
        Assert.False(File.Exists(Marker));
    }

    [Fact]
    public async Task InstallOnCloseSkipsAnAllUsersInstall()
    {
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher, records: new FakeInstallRecords(allUsers: _install));
        await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

        Assert.False(service.InstallOnClose());

        Assert.Empty(launcher.Starts);
    }

    /// <summary>Uninstalled while Matinee was open: closing it must not install it again.</summary>
    [Fact]
    public async Task InstallOnCloseSkipsAnInstallThatHasGone()
    {
        var records = new FakeInstallRecords(perUser: _install);
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher, records: records);
        await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

        records.PerUser = null; // the uninstall entry went
        Assert.False(service.InstallOnClose());
        records.PerUser = Path.Combine(_root, "elsewhere", "Matinee"); // installed again, somewhere else
        Assert.False(service.InstallOnClose());
        records.PerUser = _install;
        File.Delete(Path.Combine(_install, InstallFolder.Uninstaller)); // the uninstaller went
        Assert.False(service.InstallOnClose());

        Assert.Empty(launcher.Starts);
        Assert.False(File.Exists(Marker));
    }

    /// <summary>
    /// The uninstaller asks for Matinee to be closed, and the user does: a plain close, with the uninstall entry and
    /// the uninstaller still there. Its mutex says an uninstall is under way, so nothing starts.
    /// </summary>
    [Fact]
    public async Task InstallOnCloseSkipsWhileUninstalling()
    {
        var uninstalling = true;
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher, uninstalling: () => uninstalling);
        await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

        Assert.False(service.InstallOnClose());
        Assert.Empty(launcher.Starts);
        Assert.False(File.Exists(Marker));

        uninstalling = false; // the uninstall was cancelled: the next close installs
        Assert.True(service.InstallOnClose());
        Assert.Single(launcher.Starts);
    }

    /// <summary>
    /// Matinee waits for the setup it started on close to take over (to hold its own mutex) before it exits, so an
    /// uninstaller started meanwhile always finds one of the two running. Only after a setup was started.
    /// </summary>
    [Fact]
    public async Task InstallOnCloseWaitsForTheSetupToTakeOver()
    {
        var waited = new List<Task<int>>();
        var others = true;
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher, otherInstancesRunning: () => others, untilSetupRuns: waited.Add);
        await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

        Assert.False(service.InstallOnClose());
        Assert.Empty(waited);

        others = false;
        Assert.True(service.InstallOnClose());
        Assert.Same(launcher.Exit.Task, Assert.Single(waited));
    }

    [Fact]
    public void TheWaitForSetupEndsOnceSetupHoldsItsMutex()
    {
        var asked = 0;

        Assert.True(UpdateServiceFactory.WaitForSetupToTakeOver(new TaskCompletionSource<int>().Task, () => ++asked == 3,
            TimeSpan.MaxValue));

        Assert.Equal(3, asked);
    }

    [Fact]
    public void TheWaitForSetupEndsWhenTheSetupHasEnded() =>
        Assert.False(UpdateServiceFactory.WaitForSetupToTakeOver(Task.FromResult(1), () => false, TimeSpan.MaxValue));

    [Fact]
    public void TheWaitForSetupIsCapped()
    {
#pragma warning disable RS0030 // the wait blocks in real time; only its lower bound is checked, so a slow runner can't fail it
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Assert.False(UpdateServiceFactory.WaitForSetupToTakeOver(new TaskCompletionSource<int>().Task, () => false,
            TimeSpan.FromMilliseconds(100)));

        Assert.True(clock.Elapsed >= TimeSpan.FromMilliseconds(100));
#pragma warning restore RS0030
        Assert.True(UpdateServiceFactory.SetupTakeOverLimit <= TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// A setup run by hand (or by winget) asks Matinee to close; however that close looks, Matinee.Setup exists while
    /// that setup runs, so nothing starts on close. Restart to update starts its setup directly, never through here.
    /// </summary>
    [Fact]
    public async Task InstallOnCloseSkipsWhileASetupRuns()
    {
        var setupRunning = true;
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher, setupRunning: () => setupRunning);
        var staged = await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

        Assert.False(service.InstallOnClose());
        Assert.Empty(launcher.Starts);
        Assert.False(File.Exists(Marker));

        // Restart to update isn't held back by it (it is what that check would see once its own setup runs).
        Assert.NotNull(service.StartSetup(staged, SetupMode.Restart));
        Assert.Single(launcher.Starts);
    }

    [Fact]
    public async Task InstallOnCloseSkipsAfterRestartToUpdate()
    {
        var launcher = new FakeSetupLauncher();
        using var service = Create(Folder(), launcher: launcher);
        var staged = await service.DownloadAsync(await Offer(service), null, CancellationToken.None);
        Assert.NotNull(service.StartSetup(staged, SetupMode.Restart));
        // The marker gone too: it is the setup this run already started that rules it out.
        service.ClearAttempt(staged);

        Assert.False(service.InstallOnClose());

        Assert.Single(launcher.Starts);
    }

    /// <summary>The app's exit: setup's own close request and a Windows shutdown or sign-out never install on close.</summary>
    [AvaloniaFact]
    public async Task ExitInstallsOnlyOnAPlainClose()
    {
        var launcher = new FakeSetupLauncher();
        var service = Create(Folder(), launcher: launcher);
        var http = new Jellyfin.Tests.StubHttpHandler();
        var services = AppServices.Create(new AppEnvironment(_data, new InMemorySecretStore(), http, http,
            TimeProvider.System, CreateUpdates: _ => service));
        using (service)
        {
            await service.DownloadAsync(await Offer(service), null, CancellationToken.None);

            services.OnExit(sessionEnding: true, closingForSetup: false);
            services.OnExit(sessionEnding: false, closingForSetup: true);
            Assert.Empty(launcher.Starts);

            services.OnExit(sessionEnding: false, closingForSetup: false);
            var (_, args, _) = Assert.Single(launcher.Starts);
            Assert.Equal(OnCloseArgs, args);
        }
    }

    /// <summary>Setup's close request, called off while settings were written (Restart Manager cancelled it): Matinee stays open.</summary>
    [AvaloniaFact]
    public async Task ACloseForSetupThatWasCalledOffLeavesMatineeOpen()
    {
        var http = new Jellyfin.Tests.StubHttpHandler();
        var services = AppServices.Create(new AppEnvironment(_data, new InMemorySecretStore(), http, http, TimeProvider.System));
        var exits = 0;
        services.Exit = () => exits++;

        await services.CloseForSetupAsync(() => false);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, exits);

        await services.CloseForSetupAsync(() => true);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, exits);
    }

    [Fact]
    public void CleanUpRemovesOnlyInstalledVersions()
    {
        var updates = Path.Combine(_data, "updates");
        foreach (var name in new[] { "0.5.0", "0.6.0", "0.7.0", "junk" })
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(updates, name)).FullName, "x"), "x");
        using var service = Create(Folder());

        service.Start();

        Assert.Equal(["0.7.0", "junk"], Directory.GetDirectories(updates).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void StartWithoutAnUpdatesFolderIsFine()
    {
        using var service = Create(Folder());

        service.Start();

        Assert.Empty(_logged);
    }
}
