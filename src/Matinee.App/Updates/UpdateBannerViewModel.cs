using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Diagnostics;
using Matinee.Core.Threading;
using Matinee.Update;

namespace Matinee.App.Updates;

public enum BannerState { Hidden, Available, Downloading, Ready, Installing, Failed, Blocked }

/// <summary>What went wrong in <see cref="BannerState.Failed"/>, which decides the button it offers.</summary>
internal enum BannerFailure
{
    /// <summary>The download failed or didn't verify: Retry downloads again.</summary>
    Download,

    /// <summary>A setup started on an earlier run didn't install: Retry clears that attempt and starts it again.</summary>
    Install,

    /// <summary>The setup started from this banner ended (or never started) while Matinee is still open: Restart again.</summary>
    SetupExited,
}

/// <summary>
/// The update strip. For an installed copy it downloads an offered setup quietly (or, on a metered connection, when the
/// user presses Download), then says it's ready; "Restart to update" starts the setup, which closes Matinee itself. A
/// portable copy gets "Download", which opens the release page. "Later" hides it for the rest of this run, whatever the
/// service offers afterwards, until the user asks with "Check for updates" (a <see cref="UpdateOffer.Manual"/> offer).
/// </summary>
public sealed partial class UpdateBannerViewModel : ObservableObject
{
    private readonly UpdateService _service;
    private readonly Func<bool> _isMetered;
    private readonly Func<Uri, bool> _openBrowser;
    private readonly Action<Exception>? _log;
    // Offers arrive on a thread-pool thread; the state is only ever touched on the context this was created on.
    private readonly UiContext _ui = UiContext.Capture();
    private UpdateOffer? _offer;
    private StagedUpdate? _staged;
    private AppVersion? _shown;
    private bool _dismissed;
    private bool _allUsers;
    private bool _downloadingQuietly;
    private bool _finding;
    // An offer that arrived while the staged setup was being looked for: shown once the find is over.
    private UpdateOffer? _pending;
    // The quiet download's, while it runs and the user hasn't taken it over. Never disposed: a download in the open
    // that took it over may still cancel it after it ended (it has no timer, so nothing leaks).
    private CancellationTokenSource? _quiet;
    private CancellationTokenSource? _download;

    public UpdateBannerViewModel(UpdateService service, Func<bool> isMetered, Func<Uri, bool> openBrowser,
        Action<Exception>? log = null)
    {
        _service = service;
        _isMetered = isMetered;
        _openBrowser = openBrowser;
        _log = log;
        FindStaged = service.FindStaged;
        service.Offered += OnOffered;
    }

    /// <summary>Looks for an offer's verified setup on disk (<see cref="UpdateService.FindStaged"/>); tests hold it to see the gap.</summary>
    internal Func<UpdateOffer, StagedUpdate?> FindStaged { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible), nameof(CanDownload), nameof(CanRestart), nameof(CanRetry),
        nameof(IsDownloading), nameof(CanDismiss), nameof(ShowsShield), nameof(RetryShowsShield))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand), nameof(RestartCommand), nameof(RetryCommand),
        nameof(CancelCommand), nameof(LaterCommand))]
    public partial BannerState State { get; private set; }

    // Set before State, so a change of both notifies once; changing it alone (Failed to Failed) notifies too.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRestart), nameof(CanRetry), nameof(ShowsShield), nameof(RetryShowsShield))]
    [NotifyCanExecuteChangedFor(nameof(RestartCommand), nameof(RetryCommand))]
    private partial BannerFailure Failure { get; set; }

    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    /// <summary>0 to 1, while downloading.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    public bool IsVisible => State != BannerState.Hidden;
    public bool CanDownload => State == BannerState.Available;
    public bool CanRestart => State == BannerState.Ready || (State == BannerState.Failed && Failure == BannerFailure.SetupExited);
    public bool CanRetry => State == BannerState.Failed && Failure != BannerFailure.SetupExited;
    public bool IsDownloading => State == BannerState.Downloading;

    /// <summary>"Later" is there in every visible state but while downloading (that one has Cancel) and installing.</summary>
    public bool CanDismiss => State is BannerState.Available or BannerState.Ready or BannerState.Failed or BannerState.Blocked;

    /// <summary>The UAC shield on "Restart to update" when the setup will ask for admin rights (an all-users install).</summary>
    public bool ShowsShield => _allUsers && CanRestart;

    /// <summary>
    /// The UAC shield on "Retry" when it starts the setup again (a failed install, not a failed download) on an
    /// all-users install, where setup asks for admin rights.
    /// </summary>
    public bool RetryShowsShield => _allUsers && CanRetry && Failure == BannerFailure.Install;

    // A banner at work (downloading, quietly or not, or with a setup running) isn't interrupted by another offer. One
    // looking for a staged setup keeps the offer for when it is done (Show).
    private bool AtWork => _downloadingQuietly || State is BannerState.Downloading or BannerState.Installing;

    // While it worked behind the scenes the user moved on: Later, a download in the open, or Restart to update. What
    // it found is not shown over that.
    private bool Interrupted => _dismissed || State is BannerState.Downloading or BannerState.Installing;

    private void OnOffered(UpdateOffer offer) => _ui.Run(() => Show(offer));

    /// <summary>
    /// Shows an offer, unless one for this version is already shown, the user said "Later", or the banner is at work.
    /// A manual offer brings a hidden banner back; one that is showing stays as it is. A manual offer for the version
    /// being downloaded quietly shows that download (Downloading, with Cancel). One that arrives while the staged setup
    /// is looked for waits until that is done. A setup already staged for an older version (Ready, or Failed with
    /// Restart or Retry) stays on show until the newer one is staged; on a metered connection, where that waits for the
    /// user, the newer offer is passed over until one finds the connection unmetered.
    /// </summary>
    internal void Show(UpdateOffer offer)
    {
        if (_finding)
        {
            // The latest one counts; a manual one stays manual whatever came after it.
            _pending = _pending is { Manual: true } && !offer.Manual ? offer with { Manual = true } : offer;
            return;
        }
        if (offer.Manual && State == BannerState.Hidden && TakeOverQuietDownload(offer)) return;
        if (AtWork) return;
        if (offer.Manual && State == BannerState.Hidden)
        {
            _dismissed = false;
            _shown = null;
        }
        if (_dismissed || _shown == offer.Version) return;
        var keep = _staged is not null && State is BannerState.Ready or BannerState.Failed;
        if (offer.Kind == InstallKind.Portable)
        {
            Take(offer, keep: false);
            ShowAvailable();
            return;
        }

        FindThenShowAsync(offer, keep).Forget();
    }

    /// <summary>
    /// The offer is the one on show from now on. Only once the banner has decided what to say about it, so the text
    /// and what Download fetches never disagree; until then the one before stays.
    /// </summary>
    private void Take(UpdateOffer offer, bool keep)
    {
        _shown = offer.Version;
        _offer = offer;
        if (!keep) _staged = null;
        _allUsers = offer.Kind == InstallKind.AllUsers;
        Progress = 0;
    }

    /// <summary>
    /// Looks for the offer's setup on disk (hashing some 70 MB, so off the UI thread), then shows it or gets it. An
    /// offer that came meanwhile is shown afterwards.
    /// </summary>
    private async Task FindThenShowAsync(UpdateOffer offer, bool keep)
    {
        _finding = true;
        StagedUpdate? staged = null;
        Exception? failure = null;
        try
        {
            staged = await Task.Run(() => FindStaged(offer));
        }
        catch (Exception e)
        {
            failure = e;
        }
        finally
        {
            _finding = false;
        }

        if (failure is not null) _log?.Invoke(failure);
        // A metered connection: nothing is downloaded until the user asks.
        var waits = failure is null && staged is null && _isMetered();
        // An offer passed over for the setup on show isn't taken, so it is looked at again next time.
        if (!Interrupted && !(keep && waits))
        {
            Take(offer, keep);
            // An offer whose setup can't be staged: Download says so in the open.
            if (failure is not null || waits) ShowAvailable();
            else if (staged is not null) ShowStaged(staged);
            else DownloadQuietlyAsync(offer, keep).Forget();
        }

        if (_pending is { } next)
        {
            _pending = null;
            Show(next);
        }
    }

    /// <param name="keep">An older staged setup is on show: it stays there until this one is staged, also if this download fails.</param>
    private async Task DownloadQuietlyAsync(UpdateOffer offer, bool keep)
    {
        var quiet = _quiet = new CancellationTokenSource();
        _downloadingQuietly = true;
        if (!keep) State = BannerState.Hidden;
        try
        {
            var staged = await _service.DownloadAsync(offer, null, quiet.Token);
            if (StillQuiet(quiet) && !Interrupted) ShowStaged(staged);
        }
        catch (OperationCanceledException) when (quiet.IsCancellationRequested)
        {
            // Taken over by a download in the open, which the user cancelled: that one says so.
        }
        catch (UpdateCheckException busy) when (busy.Message == UpdateService.Busy)
        {
            if (StillQuiet(quiet) && !Interrupted) ShowBusy();
        }
        catch (Exception e)
        {
            // Taken over: the download in the open reports the same failure.
            if (StillQuiet(quiet))
            {
                _log?.Invoke(e);
                if (!keep && !Interrupted) ShowAvailable();
            }
        }
        finally
        {
            if (StillQuiet(quiet))
            {
                _quiet = null;
                _downloadingQuietly = false;
            }
        }
    }

    private bool StillQuiet(CancellationTokenSource quiet) => ReferenceEquals(_quiet, quiet);

    /// <summary>
    /// The user asked ("Check for updates") while the offer's setup downloads quietly: the banner shows that download,
    /// joining it (one download, its progress shown); Cancel stops it.
    /// </summary>
    private bool TakeOverQuietDownload(UpdateOffer offer)
    {
        if (_quiet is not { } quiet || _offer is not { } current || current.Version != offer.Version) return false;
        _quiet = null;
        _downloadingQuietly = false;
        _dismissed = false;
        DownloadInTheOpenAsync(current, quiet).Forget();
        return true;
    }

    private void ShowAvailable()
    {
        _staged = null;
        Text = $"Matinee {_offer!.Version} is available.";
        State = BannerState.Available;
    }

    private void ShowStaged(StagedUpdate staged)
    {
        _staged = staged;
        if (staged.Attempted)
        {
            Fail(BannerFailure.Install, $"Couldn't install Matinee {staged.Version}.");
            return;
        }

        Text = $"Matinee {staged.Version} is ready.";
        State = BannerState.Ready;
    }

    private void Fail(BannerFailure failure, string text)
    {
        Failure = failure;
        Text = text;
        State = BannerState.Failed;
    }

    /// <summary>A setup (from this window or another) is already at work on this install: nothing to retry, only Later.</summary>
    private void ShowBusy()
    {
        Text = "Matinee is already being updated.";
        State = BannerState.Blocked;
    }

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private Task DownloadAsync()
    {
        if (_offer is not { } offer) return Task.CompletedTask;
        if (offer.Kind == InstallKind.Portable)
        {
            var page = UpdateSources.ReleasePage(offer.Check.Manifest.Tag);
            if (!_openBrowser(page)) _log?.Invoke(new InvalidOperationException($"Couldn't open {page} in the browser."));
            return Task.CompletedTask;
        }
        return DownloadInTheOpenAsync(offer);
    }

    [RelayCommand(CanExecute = nameof(CanRestart))]
    private Task RestartAsync() => _staged is { } staged ? InstallAsync(staged) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private Task RetryAsync()
    {
        if (Failure == BannerFailure.Install && _staged is { } staged)
        {
            _service.ClearAttempt(staged);
            return InstallAsync(staged);
        }
        return _offer is { } offer ? DownloadInTheOpenAsync(offer) : Task.CompletedTask;
    }

    /// <param name="joined">The quiet download this one took over: Cancel stops it too, or it would finish unseen.</param>
    private async Task DownloadInTheOpenAsync(UpdateOffer offer, CancellationTokenSource? joined = null)
    {
        using var cts = _download = new CancellationTokenSource();
        try
        {
            State = BannerState.Downloading;
            ReportProgress(0);
            ShowStaged(await _service.DownloadAsync(offer, new UiProgress(_ui, ReportProgress), cts.Token));
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Here, not from a registration on the token: this catch can run (and end the method) inside Cancel.
            joined?.Cancel();
            ShowAvailable();
        }
        catch (UpdateCheckException busy) when (busy.Message == UpdateService.Busy)
        {
            ShowBusy();
        }
        catch (Exception e)
        {
            _log?.Invoke(e);
            Fail(BannerFailure.Download, e is UpdateCheckException { Message: "package" }
                ? "The update didn't pass its check."
                : "Couldn't download the update.");
        }
        finally
        {
            _download = null;
        }
    }

    /// <summary>
    /// Says it's installing (which takes the buttons away, so it can't be started twice) and starts the setup off the
    /// UI thread (it is hashed once more first). Setup asks Matinee to close once it gets going; if it ends first (UAC
    /// declined, an early failure) Matinee is still here, and the banner says the update wasn't installed.
    /// </summary>
    private async Task InstallAsync(StagedUpdate staged)
    {
        Text = $"Installing Matinee {staged.Version}…";
        State = BannerState.Installing;
        Task<int>? running;
        try
        {
            // StartNew, not Run: Run would wait for the setup itself, not just for it to start.
            running = await Task.Factory.StartNew(() => _service.StartSetup(staged, SetupMode.Restart),
                CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
        }
        catch (Exception e)
        {
            _log?.Invoke(e);
            running = null;
        }

        if (running is null)
        {
            if (_service.IsUpdating) ShowBusy();
            else Fail(BannerFailure.SetupExited, "The update wasn't installed.");
            return;
        }

        try
        {
            await running;
        }
        catch (Exception e)
        {
            _log?.Invoke(e);
        }
        Fail(BannerFailure.SetupExited, "The update wasn't installed.");
    }

    /// <summary>
    /// Progress reported through the banner's own context. <see cref="Progress{T}"/> would post each report to the
    /// thread pool when there is no context (unit tests), where a late 100% could land after the banner shows "ready";
    /// here a report runs inline there, before the download completes, and is posted to the UI thread in the app.
    /// </summary>
    private sealed class UiProgress(UiContext ui, Action<double> report) : IProgress<double>
    {
        public void Report(double value) => ui.Run(() => report(value));
    }

    private void ReportProgress(double fraction)
    {
        if (State != BannerState.Downloading) return;
        Progress = Math.Clamp(fraction, 0, 1);
        Text = $"Downloading Matinee {_offer!.Version}… {(int)Math.Round(Progress * 100)}%";
    }

    [RelayCommand(CanExecute = nameof(IsDownloading))]
    private void Cancel() => _download?.Cancel();

    [RelayCommand(CanExecute = nameof(CanDismiss))]
    private void Later()
    {
        _dismissed = true;
        State = BannerState.Hidden;
    }

    /// <summary>Drives the banner into a state without a service round-trip (for rendering it in tests and screenshots).</summary>
    /// <param name="setupExited">For <see cref="BannerState.Failed"/>: the setup ended without installing (Restart), not a failed download (Retry).</param>
    /// <param name="installFailed">For <see cref="BannerState.Failed"/>: a setup from an earlier run didn't install (Retry starts it again).</param>
    internal void Preview(BannerState state, string version = "0.7.0", int percent = 0, bool needsAdmin = false,
        bool setupExited = false, bool installFailed = false)
    {
        Progress = percent / 100.0;
        _allUsers = needsAdmin;
        Failure = setupExited ? BannerFailure.SetupExited : installFailed ? BannerFailure.Install : BannerFailure.Download;
        Text = state switch
        {
            BannerState.Downloading => $"Downloading Matinee {version}… {percent}%",
            BannerState.Ready => $"Matinee {version} is ready.",
            BannerState.Installing => $"Installing Matinee {version}…",
            BannerState.Failed => setupExited ? "The update wasn't installed."
                : installFailed ? $"Couldn't install Matinee {version}." : "Couldn't download the update.",
            BannerState.Blocked => "Matinee is already being updated.",
            _ => $"Matinee {version} is available.",
        };
        State = state;
    }
}
