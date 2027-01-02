using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Input;
using Matinee.App.Shortcuts;
using Matinee.App.Features.Details;
using Matinee.App.Formatting;
using Matinee.App.Diagnostics;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Threading;

namespace Matinee.App.Features.Player;

/// <summary>
/// What the overlay controls show and do: title, clock, progress with chapter and segment marks, buffering, volume,
/// track pickers, the episode menu, the skip button and the end screen. The controls show on hover and hide 3 s after
/// the pointer stops (or at once when it leaves the video), except while paused, while a menu is open or while the
/// pointer is over the control bar. A click on the video never pauses: only the button and the keys do.
/// </summary>
public sealed partial class PlayerViewModel : ObservableObject
{
    private static readonly TimeSpan HideAfter = TimeSpan.FromSeconds(3);

    private readonly PlayRequest _request;
    private readonly Func<IPlayer, PlaybackSession> _createSession;
    private readonly SettingsStore _settings;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly TimeSpan _seekStep;
    private readonly MediaCommandGate _mediaGate;

    private IPlayer? _player;
    private PlaybackSession? _session;
    private ITimer? _hideTimer;
    private Task? _close;
    private string? _optionsItemId;
    private bool _syncing;
    // What Marks and EpisodeMenu were last built from: they're rebuilt only when these change, not on every session
    // change (a countdown tick, a segment entered).
    private (TimeSpan? Duration, IReadOnlyList<SkipSegment>? Segments, PlaybackSource? Source) _marksBuiltFrom;
    private (IReadOnlyList<MediaItem>? Episodes, string? CurrentId) _menuBuiltFrom;

    public PlayerViewModel(PlayRequest request, Func<IPlayer, PlaybackSession> createSession, SettingsStore settings,
        TimeProvider time, Action<Action>? post = null, ShortcutService? shortcuts = null)
    {
        Shortcuts = shortcuts ?? new ShortcutService();
        Shortcuts.Changed += OnShortcutsChanged;
        Input = new PlayerInput(this);
        _request = request;
        _createSession = createSession;
        _settings = settings;
        _time = time;
        _post = post ?? UiContext.Capture().AsPost();
        _seekStep = TimeSpan.FromSeconds(Math.Max(1, settings.Load().SeekStepSeconds));
        _mediaGate = new MediaCommandGate(time);
        Info = new PlaybackInfoViewModel(time, _post) { Read = ReadInfo };
        Tracks.Picked += OnTrackPicked;
        SeekStepLabel = ((int)_seekStep.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        ShowItem(request);
        UpdateClock(PlayerState.Initial with { IsPaused = false });
    }

    private PlayRequest Current => _session?.Current ?? _request;

    /// <summary>The item now playing (follows episode switches); Windows' media controls show it.</summary>
    [ObservableProperty] public partial MediaItem CurrentItem { get; private set; }

    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string? Subtitle { get; private set; }
    [ObservableProperty] public partial bool IsEpisode { get; private set; }
    [ObservableProperty] public partial string PositionLabel { get; private set; } = "0:00";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClockTotal))]
    public partial string DurationLabel { get; private set; } = "--:--";
    /// <summary>The duration in seconds (0 while unknown), for the seek bar's hover time.</summary>
    [ObservableProperty] public partial double DurationSeconds { get; private set; }
    [ObservableProperty] public partial double Progress { get; private set; }
    [ObservableProperty] public partial double BufferedUntil { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<SeekMark> Marks { get; private set; } = [];
    [ObservableProperty] public partial bool IsPaused { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; } = true;
    [ObservableProperty] public partial string? BufferingLabel { get; private set; }
    [ObservableProperty] public partial int Volume { get; set; } = 100;

    /// <summary>The volume slider's end, as the double a slider takes (XAML will not widen the int constant).</summary>
    public static double MaxVolume => PlayerVolume.Max;

    [ObservableProperty] public partial bool IsMuted { get; private set; }
    [ObservableProperty] public partial string? SkipLabel { get; private set; }
    [ObservableProperty] public partial string SeekStepLabel { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<SeasonGroup> EpisodeMenu { get; private set; } = [];
    [ObservableProperty] public partial string? UpNextTitle { get; private set; }
    [ObservableProperty] public partial string? UpNextLabel { get; private set; }
    [ObservableProperty] public partial bool HasCountdown { get; private set; }

    /// <summary>There's an episode after this one (drives the next-episode button and Shift+N).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayNextEpisodeCommand))]
    public partial bool HasNextEpisode { get; private set; }

    /// <summary>The next button shows: for an episode, and for a movie in a playlist or "Play all" (disabled on the last).</summary>
    [ObservableProperty] public partial bool ShowsNextButton { get; private set; }
    [ObservableProperty] public partial string NextButtonTip { get; private set; } = "Next episode";

    [ObservableProperty] public partial bool ControlsVisible { get; private set; } = true;
    /// <summary>The whole app's, which follows it: see <see cref="Navigation.RootViewModel.IsFullscreen"/>.</summary>
    [ObservableProperty] public partial bool IsFullscreen { get; set; }
    /// <summary>Keep the window above other windows while this player is open (not remembered).</summary>
    [ObservableProperty] public partial bool IsPinned { get; set; }
    [ObservableProperty] public partial bool IsMenuOpen { get; set; }
    [ObservableProperty] public partial bool IsPointerOverControls { get; set; }

    /// <summary>The track menu's pickers, for the item now playing.</summary>
    public TrackPicker Tracks { get; } = new();

    /// <summary>Set when the player closes itself (end, failure, Esc); tests await it.</summary>
    public Task? PendingClose { get; private set; }

    /// <summary>The player has closed (stopped, reported, disposed).</summary>
    public event Action? Closed;

    /// <summary>Raised just before <see cref="Closed"/> when playback couldn't go on.</summary>
    public event Action<string>? Failed;

    /// <summary>Creates the player for a video window (mpv in the app).</summary>
    public Func<nint, IPlayer>? PlayerFactory { get; init; }

    /// <summary>Keeps the PC awake while a video plays (not while loading, paused or closed).</summary>
    public Platform.IKeepAwake? KeepAwake { get; init; }

    /// <summary>Logs why the player couldn't start (area, error).</summary>
    public Action<string, Exception>? LogError { get; init; }

    partial void OnIsLoadingChanged(bool value)
    {
        UpdateKeepAwake();
        TryStartPreviews();
    }

    private void UpdateKeepAwake() =>
        KeepAwake?.Set(_player is not null && !IsLoading && _close is null && !_player.State.IsPaused && ConnectionError is null);

    public const string MissingPlayerMessage = "Can't play: libmpv is missing or broken.";

    private bool _startRequested;

    /// <summary>The view calls this once the video window exists: creates the player through
    /// <see cref="PlayerFactory"/> and starts. A missing or broken libmpv closes the player with a message.</summary>
    public async Task StartWithAsync(nint videoWindow)
    {
        if (_startRequested) return; // one player per view model, whoever asks first
        _startRequested = true;
        IPlayer player;
        try
        {
            player = (PlayerFactory ?? throw new InvalidOperationException("No player factory."))(videoWindow);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
                                      or Mpv.MpvException)
        {
            LogError?.Invoke("playback", e);
            await (PendingClose = CloseCoreAsync(MissingPlayerMessage));
            return;
        }
        await StartAsync(player);
    }

    /// <summary>Starts playback on <paramref name="player"/>.</summary>
    public async Task StartAsync(IPlayer player)
    {
        _player = player;
        _session = _createSession(player);
        _session.Changed += OnSessionChanged;
        _session.AutoSkipped += OnAutoSkipped;
        _session.Reconnected += OnReconnected;
        _session.Finished += () => PendingClose = CloseCoreAsync(null);
        _session.Failed += message => PendingClose = CloseCoreAsync(message);
        player.StateChanged += OnStateChanged;
        var saved = _settings.Load();
        player.SetVolume(saved.Volume);
        ApplyNightMode(saved.NightMode);
        ApplySpeakers(saved.Speakers);
        ApplyFillScreen(saved.FillScreen);
        ShowSubtitleSize(saved.SubtitleScale);
        PickTimeLeft(saved.ShowTimeLeft);
        try
        {
            await _session.StartAsync(_request, CancellationToken.None);
        }
        catch (PlayerException e)
        {
            await (PendingClose = CloseCoreAsync(e.Message));
            return;
        }
        catch (Exception e) when (_close is not null && e is OperationCanceledException or ObjectDisposedException)
        {
            return; // closed while the first file was loading
        }
        IsLoading = false;
        OnStateChanged(player.State);
        OnSessionChanged();
        ShowControls();
    }

    /// <summary>What the player's windows, and a gamepad, send to it.</summary>
    public PlayerInput Input { get; }

    public void OnPointerMoved() => ShowControls();

    /// <summary>The pointer left the video area: hide now, unless something keeps the controls up.</summary>
    public void OnPointerExited()
    {
        if (KeepControls || Input.Controls is { IsActive: true }) return;
        _hideTimer?.Dispose();
        ControlsVisible = false;
    }

    /// <summary>The shortcuts. Keys come here through <see cref="Input"/>.</summary>
    /// <returns>True when the key belongs to the player.</returns>
    /// <param name="physical">The key's place (<c>KeyEventArgs.PhysicalKey</c>), which is what shortcuts go by; without one,
    /// the place a US keyboard has <paramref name="key"/> at.</param>
    public bool HandleKey(Key key, KeyModifiers modifiers, PhysicalKey physical = PhysicalKey.None)
    {
        var chord = KeyChord.From(key, modifiers, physical);
        var place = Place(key, physical);
        var repeat = place == _heldKey;
        if (Shortcuts.Set.Find(ShortcutGroup.Player, chord)?.Player is not { } command) return repeat;
        // Enter belongs to an open menu's list, and to nobody while there's nothing to skip.
        if (command == PlayerCommand.Skip && !repeat && (IsMenuOpen || !CanSkip)) return false;
        if (!PlayerCommands.Repeats(command)) _heldKey = place;
        // The gate hears of the repeats too: Windows' copy of a long press is still a copy.
        var allowed = !chord.IsMedia || _mediaGate.Allow(command, MediaCommandSource.Keyboard);
        if (allowed && !repeat) Execute(command);
        return true;
    }

    // The key of a command that acts once per press, until it is let go: Windows repeats a held key, which would flip a
    // toggle back, or skip the next episode once it has loaded. Avalonia doesn't say which presses are repeats.
    private PhysicalKey? _heldKey;

    private static PhysicalKey Place(Key key, PhysicalKey physical) =>
        physical != PhysicalKey.None ? physical : KeyChord.From(key, KeyModifiers.None, physical).Key;

    /// <summary>A key was let go: its next press is a new one.</summary>
    public void HandleKeyUp(Key key, PhysicalKey physical = PhysicalKey.None)
    {
        if (Place(key, physical) == _heldKey) _heldKey = null;
    }

    /// <summary>Another app has the keyboard: a held key's release may never come here.</summary>
    public void ForgetHeldKey() => _heldKey = null;

    /// <summary>A command from Windows' media controls (media flyout, lock screen, headset, taskbar buttons).</summary>
    public void HandleMediaCommand(PlayerCommand command)
    {
        if (_mediaGate.Allow(command, MediaCommandSource.System)) Execute(command);
    }

    internal void Execute(PlayerCommand command)
    {
        if (PlayerCommands.PercentOf(command) is { } percent)
        {
            SeekPercent(percent);
            return;
        }
        switch (command)
        {
            case PlayerCommand.TogglePause: TogglePause(); break;
            case PlayerCommand.Play: SetPaused(false); break;
            case PlayerCommand.Pause: SetPaused(true); break;
            case PlayerCommand.Restart: Restart(); break;
            case PlayerCommand.Stop: PendingClose = CloseAsync(); break;
            case PlayerCommand.SeekBack: SeekBack(); break;
            case PlayerCommand.SeekForward: SeekForward(); break;
            case PlayerCommand.VolumeUp: StepVolume(1); break;
            case PlayerCommand.VolumeDown: StepVolume(-1); break;
            case PlayerCommand.ToggleMute: ToggleMute(); break;
            case PlayerCommand.ToggleFullscreen: ToggleFullscreen(); break;
            case PlayerCommand.Escape: Escape(); break;
            case PlayerCommand.Back: PendingClose = CloseAsync(); break;
            case PlayerCommand.SubtitleDelayDown: ShiftSubtitleDelay(-1); ShowNotice($"Subtitle delay {SubtitleDelay.Value}"); break;
            case PlayerCommand.SubtitleDelayUp: ShiftSubtitleDelay(1); ShowNotice($"Subtitle delay {SubtitleDelay.Value}"); break;
            case PlayerCommand.AudioDelayDown: ShiftAudioDelay(-1); ShowNotice($"Audio delay {AudioDelay.Value}"); break;
            case PlayerCommand.AudioDelayUp: ShiftAudioDelay(1); ShowNotice($"Audio delay {AudioDelay.Value}"); break;
            case PlayerCommand.ToggleInfo: Info.Toggle(); break;
            case PlayerCommand.NextEpisode:
                if (PlayNextEpisodeCommand.CanExecute(null)) PlayNextEpisodeCommand.Execute(null);
                break;
            case PlayerCommand.PreviousChapter: PreviousChapter(); break;
            case PlayerCommand.NextChapter: NextChapter(); break;
            case PlayerCommand.CycleSubtitles: CycleSubtitles(); break;
            case PlayerCommand.CycleAudio: CycleAudio(); break;
            case PlayerCommand.ShowKeyHelp: ToggleKeyHelp(); break;
            case PlayerCommand.SpeedDown: StepSpeed(-1); break;
            case PlayerCommand.SpeedUp: StepSpeed(1); break;
            case PlayerCommand.SpeedReset: ResetSpeed(); break;
            case PlayerCommand.ToggleNightMode: ToggleNightMode(); break;
            case PlayerCommand.CycleAspect: CycleAspect(); break;
            case PlayerCommand.ToggleFillScreen: ToggleFillScreen(); break;
            case PlayerCommand.ToggleDeinterlace: ToggleDeinterlace(); break;
            case PlayerCommand.SaveFrame: PendingFrame = SaveFrameAsync(); break;
            case PlayerCommand.Skip: SkipOrPlayNext(); break;
        }
    }

    /// <summary>Back to the start, as if the item had just started: an intro there is auto-skipped as on a start.</summary>
    private void Restart()
    {
        if (_player is null || IsConnectionLost) return;
        _pendingSeek = (TimeSpan.Zero, _time.GetUtcNow());
        _player.Seek(TimeSpan.Zero);
        ShowSeekNotice();
    }

    /// <summary>Esc: close an open menu, else the key help, else the playback info, else close the player.
    /// With the connection lost it closes the player from the playback info too: the way out takes one press. It never leaves
    /// fullscreen, which is the whole app's: on a TV, a gamepad's B would put Matinee in a window.</summary>
    private void Escape()
    {
        if (IsMenuOpen) IsMenuOpen = false;
        else if (IsKeyHelpOpen) IsKeyHelpOpen = false;
        else if (IsConnectionLost) PendingClose = CloseAsync();
        else if (Info.IsOpen) Info.IsOpen = false;
        else PendingClose = CloseAsync();
    }

    [RelayCommand]
    private void TogglePause()
    {
        if (_player is { } p) SetPaused(!p.State.IsPaused);
    }

    private void SetPaused(bool paused)
    {
        if (!IsConnectionLost) _player?.SetPaused(paused);
    }

    [RelayCommand]
    private void SeekBack() => SeekBy(-_seekStep);

    [RelayCommand]
    private void SeekForward() => SeekBy(_seekStep);

    private void SeekBy(TimeSpan delta)
    {
        if (IsConnectionLost) return;
        _pendingSeek = null; // where it lands isn't known here
        _player?.SeekBy(delta);
        ShowSeekNotice();
    }

    [RelayCommand]
    private void SeekTo(double fraction)
    {
        if (IsConnectionLost || _player is not { } p || Duration(p.State) is not { } d) return;
        UserSeek(d * Math.Clamp(fraction, 0, 1));
        ShowSeekNotice();
    }

    /// <summary>One volume step up (<paramref name="direction"/> &gt; 0) or down, onto the next multiple of five:
    /// the arrow keys and the wheel. Up also unmutes; down leaves it muted.</summary>
    public void StepVolume(int direction)
    {
        if (_player is not { } p) return;
        var volume = PlayerVolume.Step(Volume, direction);
        var muted = p.State.IsMuted && direction < 0;
        p.SetVolume(volume);
        if (!muted) Unmute(p);
        ShowNotice(VolumeNotice(volume, muted));
    }

    private static string VolumeNotice(int volume, bool muted) => muted ? $"Volume {volume}% (muted)" : $"Volume {volume}%";

    /// <summary>Back to unamplified volume: a double-click on the slider.</summary>
    public void ResetVolume()
    {
        if (_player is not { } p) return;
        p.SetVolume(PlayerVolume.Normal);
        Unmute(p);
        ShowNotice(VolumeNotice(PlayerVolume.Normal, muted: false));
    }

    private static void Unmute(IPlayer player)
    {
        if (player.State.IsMuted) player.SetMuted(false);
    }

    [RelayCommand]
    private void ToggleMute()
    {
        if (_player is not { } p) return;
        var mute = !p.State.IsMuted;
        p.SetMuted(mute);
        ShowNotice(mute ? "Muted" : "Sound on");
    }

    [RelayCommand]
    private void ToggleFullscreen() => IsFullscreen = !IsFullscreen;

    [RelayCommand]
    private void TogglePin() => IsPinned = !IsPinned;

    [RelayCommand]
    private void ToggleInfo() => Info.Toggle();

    // ---- Playback info overlay ----

    /// <summary>The playback info overlay (<c>I</c>).</summary>
    public PlaybackInfoViewModel Info { get; }

    // The version playing, for the info overlay's timer thread (set on the UI thread).
    private PlaybackSource? _infoSource;

    private IReadOnlyList<InfoLine>? ReadInfo()
    {
        var player = _player;
        if (player is null || Volatile.Read(ref _infoSource) is not { } source || IsLoading) return null;
        return PlaybackInfo.Lines(player.ReadStats(), player.State, source, Volatile.Read(ref _nightModeForInfo),
            Volatile.Read(ref _videoForInfo));
    }

    [RelayCommand]
    private void Skip() => _session?.Skip();

    internal bool CanSkip => UpNextTitle is not null || SkipLabel is not null || ConnectionError is not null;

    /// <summary>Enter: "Try again" after a lost connection, the end screen's "Play now", else the skip button.</summary>
    private void SkipOrPlayNext()
    {
        if (ConnectionError is not null) TryAgain();
        else if (UpNextTitle is not null) PlayNextNowCommand.Execute(null);
        else Skip();
    }

    [RelayCommand]
    private async Task PlayEpisodeAsync(MediaItem episode)
    {
        if (_session is null) return;
        IsMenuOpen = false;
        await SwitchAsync(_session, s => s.PlayEpisodeAsync(episode, CancellationToken.None));
    }

    [RelayCommand]
    private async Task PlayNextNowAsync()
    {
        if (_session is not null) await SwitchAsync(_session, s => s.PlayNextNowAsync());
    }

    /// <summary>Jumps to the next episode from anywhere in this one (credits that aren't the end of the file).</summary>
    [RelayCommand(CanExecute = nameof(HasNextEpisode))]
    private async Task PlayNextEpisodeAsync()
    {
        if (_session is not null) await SwitchAsync(_session, s => s.PlayNextEpisodeAsync());
    }

    private int _switches;

    /// <summary>Loading until every switch asked for is over: the session ignores one asked for during another, which
    /// then ends at once, while the first still loads.</summary>
    private async Task SwitchAsync(PlaybackSession session, Func<PlaybackSession, Task> play)
    {
        _switches++;
        IsLoading = true;
        try
        {
            await play(session);
        }
        finally
        {
            if (--_switches == 0) IsLoading = false;
        }
    }

    [RelayCommand]
    private void CancelUpNext() => _session?.CancelUpNext();

    [RelayCommand]
    private Task Close() => CloseAsync();

    /// <summary>Stops, keeps the volume for next time and disposes the player; <see cref="Closed"/> follows at once. The
    /// task ends when the server has the stop report too (<see cref="StopReported"/>), so quitting can wait for it.
    /// Once.</summary>
    public Task CloseAsync() => CloseCoreAsync(null);

    /// <summary>Done when the server has the stop report, or didn't answer in time.</summary>
    public Task StopReported { get; private set; } = Task.CompletedTask;

    private Task CloseCoreAsync(string? failure) => _close ??= CloseOnceAsync(failure);

    private async Task CloseOnceAsync(string? failure)
    {
        Shortcuts.Changed -= OnShortcutsChanged; // it outlives this player
        Info.Dispose();
        _hideTimer?.Dispose();
        _noticeTimer?.Dispose();
        _autoSkipTimer?.Dispose();
        _endTimer?.Dispose();
        KeepAwake?.Set(false);
        StopPreviews(); // not awaited: nothing they make reaches this view model any more, and closing must not wait on them
        // The report holds the position as of now. It isn't waited for here: a slow server must not keep the video going.
        if (_session is not null) StopReported = _session.StopAsync();
        if (_player is not null)
        {
            await SavePlayerSettingsAsync(_player.State.Volume, IsNightMode, IsFillScreen, IsTimeLeftPicked, _pickedSubtitleScale, _pickedSpeakers);
            _player.StateChanged -= OnStateChanged;
            await _player.DisposeAsync();
        }
        if (failure is not null) Failed?.Invoke(failure);
        Closed?.Invoke();
        await StopReported;
    }

    /// <summary>The volume, night mode, fill screen and clock, as they are now, and a subtitle size and speakers picked here,
    /// for the next playback.</summary>
    private async Task SavePlayerSettingsAsync(int volume, bool nightMode, bool fillScreen, bool timeLeft, double? subtitleScale,
        SpeakerMode? speakers)
    {
        try
        {
            // Only these change: a setting changed elsewhere meanwhile is kept.
            var current = _settings.Load();
            if (current.Volume != volume || current.NightMode != nightMode || current.FillScreen != fillScreen
                || current.ShowTimeLeft != timeLeft
                || (subtitleScale is { } picked && !current.SubtitleScale.Equals(picked))
                || (speakers is { } mode && current.Speakers != mode))
                await _settings.UpdateAsync(s => s with
                    {
                        Volume = volume, NightMode = nightMode, FillScreen = fillScreen, ShowTimeLeft = timeLeft,
                        SubtitleScale = subtitleScale ?? s.SubtitleScale, Speakers = speakers ?? s.Speakers,
                    },
                    CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Next time starts as before.
        }
    }

    // ---- State from the player ----

    private void OnStateChanged(PlayerState state)
    {
        TrackSeekLanding(state);
        _syncing = true;
        try
        {
            if (!IsConnectionLost) IsPaused = state.IsPaused; // a load pauses and resumes by itself
            Volume = state.Volume;
            IsMuted = state.IsMuted;
            SyncSpeed(state);
            UpdateKeepAwake();
            TryStartPreviews();
        }
        finally
        {
            _syncing = false;
        }
        BufferingLabel = IsConnectionLost ? null : Labels.Buffering(state.IsBuffering, state.BufferedAhead, state.DownloadSpeed);
        UpdateClock(state);
        UpdateMarks(state);
        MarkCurrentChapter();
    }

    private TimeSpan? Duration(PlayerState state) => state.KnownDuration(Current.Source);

    private void UpdateClock(PlayerState state)
    {
        PositionLabel = Labels.Position(state.Position);
        DurationSeconds = Duration(state)?.TotalSeconds ?? 0;
        if (Duration(state) is { } d)
        {
            DurationLabel = Labels.Position(d);
            Progress = Math.Clamp(state.Position / d, 0, 1);
            BufferedUntil = state.BufferedUntil is { } until ? Math.Clamp(until / d, 0, 1) : 0;
        }
        else
        {
            DurationLabel = "--:--";
            Progress = 0;
            BufferedUntil = 0;
        }
        UpdateTimeLeft(state);
    }

    /// <summary>A duration that moves by less than this doesn't move the marks visibly: they aren't rebuilt.</summary>
    private static readonly TimeSpan MarkDurationTolerance = TimeSpan.FromSeconds(1);

    private static bool SameDuration(TimeSpan? a, TimeSpan? b) =>
        a is { } x && b is { } y ? (x - y).Duration() < MarkDurationTolerance : a is null && b is null;

    private void UpdateMarks(PlayerState state)
    {
        var inputs = (Duration(state), _session?.Segments, Current.Source);
        if (SameDuration(inputs.Item1, _marksBuiltFrom.Duration) && ReferenceEquals(inputs.Item2, _marksBuiltFrom.Segments)
            && ReferenceEquals(inputs.Item3, _marksBuiltFrom.Source)) return;
        _marksBuiltFrom = inputs;
        if (inputs.Item1 is not { } d || d <= TimeSpan.Zero)
        {
            Marks = [];
            return;
        }
        var marks = Current.Source.Chapters
            .Where(c => c.Start > TimeSpan.Zero && c.Start < d)
            .Select(c => new SeekMark(SeekMarkKind.Chapter, c.Start / d, c.Start / d))
            .Concat((_session?.Segments ?? []).Select(s => new SeekMark(
                s.Kind == SegmentKind.Intro ? SeekMarkKind.Intro : SeekMarkKind.Outro, s.Start / d, s.End / d)))
            .ToList();
        Marks = marks;
    }

    /// <summary>The slider: like the keys, louder also unmutes.</summary>
    partial void OnVolumeChanged(int oldValue, int newValue)
    {
        if (_syncing || _player is not { } p) return;
        var muted = p.State.IsMuted && newValue < oldValue;
        p.SetVolume(newValue);
        if (!muted) Unmute(p);
        ShowNotice(VolumeNotice(newValue, muted));
    }

    partial void OnIsPausedChanged(bool value)
    {
        if (value) ShowControls();
        else RestartHideTimer();
    }

    partial void OnIsMenuOpenChanged(bool value)
    {
        if (value) ControlsVisible = true;
        else RestartHideTimer();
    }

    partial void OnIsPointerOverControlsChanged(bool value)
    {
        if (!value) RestartHideTimer();
    }

    // ---- Auto-hide ----

    private bool KeepControls => IsPaused || IsMenuOpen || IsKeyHelpOpen || IsPointerOverControls || IsConnectionLost;

    internal void ShowControls()
    {
        ControlsVisible = true;
        RestartHideTimer();
    }

    private void RestartHideTimer()
    {
        _hideTimer?.Dispose();
        if (_close is not null) return;
        _hideTimer = _time.CreateTimer(_ => _post(TryHide), null, HideAfter, Timeout.InfiniteTimeSpan);
    }

    private void TryHide()
    {
        if (!KeepControls) ControlsVisible = false;
    }

    // ---- Notices ----

    private static readonly TimeSpan NoticeFor = TimeSpan.FromMilliseconds(1500);
    private ITimer? _noticeTimer;

    /// <summary>A short line over the video ("Subtitle delay +200 ms"), shown even while the controls are hidden.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    private void ShowNotice(string text)
    {
        IsSeekNoticeOpen = false;
        Notice = text;
        RestartNoticeTimer();
    }

    /// <summary>The clock and a thin progress bar, for a moment after a seek with the controls hidden (they show both
    /// themselves). It takes the notice's place, and follows the position as the seek lands.</summary>
    [ObservableProperty]
    public partial bool IsSeekNoticeOpen { get; private set; }

    private void ShowSeekNotice()
    {
        if (ControlsVisible || _player is null) return;
        Notice = null;
        IsSeekNoticeOpen = true;
        RestartNoticeTimer();
    }

    partial void OnControlsVisibleChanged(bool value)
    {
        if (value) IsSeekNoticeOpen = false;
    }

    private void RestartNoticeTimer()
    {
        _noticeTimer?.Dispose();
        _noticeTimer = _time.CreateTimer(_ => _post(() =>
        {
            Notice = null;
            IsSeekNoticeOpen = false;
        }), null, NoticeFor, Timeout.InfiniteTimeSpan);
    }

    /// <summary>A new file starts with no delay (the player resets mpv's on every load) and its own previews.</summary>
    private void OnItemChanged(PlayRequest current)
    {
        if (current.Item.Id == _delayItemId) return;
        _delayItemId = current.Item.Id;
        _pendingSeek = null; // it was in the old video
        SetSubtitleDelay(TimeSpan.Zero);
        SetAudioDelay(TimeSpan.Zero);
        RestartPreviews(current);
    }

    // ---- Seek-bar previews ----

    private Playback.TrickplayService? _previews;
    private TimeSpan? _hoverPosition;

    /// <summary>Makes the previews for one video (the app wires the server's tiles or the hidden mpv). Not called when
    /// the "Seek bar previews" setting is off.</summary>
    public Func<PlayRequest, IPlayer, Playback.TrickplayService?>? TrickplayFactory { get; init; }

    /// <summary>Turns a slot's thumbnail (JPEG bytes) into an image; tests swap it.</summary>
    public Func<byte[], Avalonia.Media.IImage?> JpegToImage { get; init; } = Playback.PreviewJpeg.ToImage;

    [ObservableProperty] public partial bool PreviewVisible { get; private set; }
    [ObservableProperty] public partial string? PreviewTime { get; private set; }

    /// <summary>Where along the bar (0–1) the preview sits.</summary>
    [ObservableProperty] public partial double PreviewFraction { get; private set; }

    /// <summary>The thumbnail, or null while none is near (only the time shows).</summary>
    [ObservableProperty] public partial Avalonia.Media.IImage? Preview { get; private set; }

    private PlayRequest? _previewsWaitingFor;

    /// <summary>The old video's previews stop now; the new video's start once it actually plays, so the hidden reader
    /// never competes with the video's own startup.</summary>
    private void RestartPreviews(PlayRequest current)
    {
        StopPreviews();
        _previewsWaitingFor = current;
        TryStartPreviews();
    }

    private void TryStartPreviews()
    {
        if (_previewsWaitingFor is not { } current || _player is null || IsLoading || _close is not null) return;
        var state = _player.State;
        if (state.IsPaused || state.IsBuffering) return;
        _previewsWaitingFor = null;
        if (TrickplayFactory is null || !_settings.Load().SeekBarPreviews) return;
        var previews = TrickplayFactory(current, _player);
        if (previews is null) return;
        _previews = previews;
        previews.SlotReady += slot => OnSlotReady(previews, slot);
        previews.Failed += () =>
        {
            if (_previews != previews) return;
            StopPreviews(); // previews are off for this video; the time label stays
        };
        previews.Start();
    }

    private void StopPreviews() => StopPreviewsAsync().Forget();

    private Task StopPreviewsAsync()
    {
        var old = _previews;
        _previews = null;
        ShowSlot(null);
        return old?.DisposeAsync().AsTask() ?? Task.CompletedTask;
    }

    /// <summary>The pointer is over the seek bar at <paramref name="fraction"/> (null: it left). The time always
    /// shows; the image is the nearest frame made so far, then the exact one when it arrives.</summary>
    [RelayCommand]
    private void SeekHover(double? fraction) => OnSeekHover(fraction);

    /// <summary>What the seek bar's hover command does (callable directly).</summary>
    public void OnSeekHover(double? fraction)
    {
        if (fraction is not { } f || DurationSeconds <= 0)
        {
            PreviewVisible = false;
            _hoverPosition = null;
            _hoverSlot = null;
            ShowPreviewChapter();
            _previews?.Hover(null);
            return;
        }
        var position = TimeSpan.FromSeconds(DurationSeconds * Math.Clamp(f, 0, 1));
        _hoverPosition = position;
        PreviewFraction = f;
        PreviewTime = Labels.Position(position);
        ShowPreviewChapter();
        PreviewVisible = true;
        if (_previews is null) return;
        _hoverSlot = _previews.Slots.Count > 0 ? _previews.Slots.IndexOf(position) : null;
        if (_hoverSlot != _shownSlot) ShowSlot(_hoverSlot);
        _previews.Hover(position);
    }

    private void OnSlotReady(Playback.TrickplayService source, int slot)
    {
        if (source != _previews || _hoverPosition is null || slot != _hoverSlot || _shownSlot == slot) return;
        ShowSlot(slot); // the slot under the pointer was just made
    }

    private int? _hoverSlot, _shownSlot;

    /// <summary>Shows the slot's thumbnail, or nothing while it isn't made. Converts only when the slot changes, so a
    /// pointer moving within a slot never changes the picture, and frees the image it replaces.</summary>
    private void ShowSlot(int? slot)
    {
        var bytes = slot is { } s && _previews is { } previews ? previews.ImageFor(s) : null;
        var showing = bytes is null ? null : slot;
        if (showing == _shownSlot && (showing is null || Preview is not null)) return;
        var old = Preview;
        _shownSlot = showing;
        Preview = bytes is null ? null : JpegToImage(bytes);
        (old as IDisposable)?.Dispose();
    }

    // ---- From the session ----

    private void OnSessionChanged()
    {
        if (_session is null) return;
        OnItemChanged(_session.Current);
        ShowItem(_session.Current);
        Tracks.Show(_session.Tracks);
        ShowReconnect(_session.Reconnect);
        SkipLabel = IsConnectionLost ? null : _session.ActiveSegment?.Kind switch
        {
            SegmentKind.Intro => "Skip intro",
            SegmentKind.Outro => "Skip credits",
            _ => null,
        };
        if (_player is not null) UpdateMarks(_player.State);
        var menuInputs = (_session.Episodes, _session.Current.Item.Id);
        if (!ReferenceEquals(menuInputs.Episodes, _menuBuiltFrom.Episodes) || menuInputs.Id != _menuBuiltFrom.CurrentId)
        {
            // A refreshed list for the same episode keeps the seasons the user opened or closed; a new episode starts over.
            var keep = menuInputs.Id == _menuBuiltFrom.CurrentId ? EpisodeMenu : null;
            _menuBuiltFrom = menuInputs;
            EpisodeMenu = EpisodeMenuBuilder.Build(menuInputs.Episodes, menuInputs.Id, keep);
        }
        HasNextEpisode = _session.NextEpisode is not null;
        var next = _session.Next;
        UpNextTitle = next is null ? null : Labels.UpNext(next.Episode, _session.Current.Item);
        HasCountdown = next?.CountdownLeft is not null;
        UpNextLabel = next is null ? null
            : next.CountdownLeft is { } left ? $"Up next in {(int)Math.Ceiling(left.TotalSeconds)}" : "Up next";
    }

    /// <summary>Title, subtitle and the track pickers for the item now playing.</summary>
    private void ShowItem(PlayRequest request)
    {
        var item = request.Item;
        Volatile.Write(ref _infoSource, request.Source);
        CurrentItem = item;
        ShowChapters(request, isNewItem: _optionsItemId != item.Id);
        IsEpisode = item.Kind == MediaItemKind.Episode;
        var queue = _session is null ? request.Queue : _session.Queue;
        ShowsNextButton = IsEpisode || queue is { Items.Count: > 1 } && queue.Contains(item.Id);
        NextButtonTip = IsEpisode ? "Next episode" : "Next video";
        if (IsEpisode)
        {
            Title = Labels.SeriesAndCode(item);
            if (Title.Length == 0) Title = item.Name;
            Subtitle = item.Name;
        }
        else
        {
            Title = item.Name;
            Subtitle = null;
        }

        if (_optionsItemId == item.Id) return;
        _optionsItemId = item.Id;
        Tracks.Load(request.Source, request.Tracks);
    }

    private void OnTrackPicked(TrackOption option)
    {
        if (option.Audio is { } audio) _session?.SelectAudio(audio);
        else _session?.SelectSubtitle(option.Subtitle);
    }
}
