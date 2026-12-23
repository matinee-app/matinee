using Matinee.Core.Episodes;
using Matinee.Core.Segments;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Core.Threading;

namespace Matinee.Core.Playback;

/// <summary>
/// One player lifetime: loads the request, reports to the server, resolves skippable segments (with the player's
/// duration, so an item without a runtime still gets them), and turns mid-playback track switches into series track
/// memory. Across items it owns the series' episode list, the end-of-episode "up next" offer with its countdown, and
/// episode switches; and it reconnects a stream that drops. Not thread-safe: call it, and let the player raise its
/// events, on one thread (the UI thread in the app); countdown ticks go through <c>post</c>, by default the synchronization context it was created on.
/// </summary>
public sealed partial class PlaybackSession
{
    public static readonly TimeSpan Countdown = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>The end-of-episode offer. <see cref="CountdownLeft"/> is null when autoplay is off or cancelled.</summary>
    public sealed record UpNext(MediaItem Episode, TimeSpan? CountdownLeft);

    private readonly Action<Action> _post;
    private readonly IPlayer _player;
    private readonly IMediaServer _server;
    private readonly PlaybackPlanner _planner;
    private readonly TrackMemoryStore _memory;
    private readonly Func<AppSettings> _settings;
    private readonly TimeProvider _time;
    private readonly Action<string, Exception>? _logError;

    private PlaybackReporter? _reporter;
    private IReadOnlyList<SkipSegment>? _serverSegments;
    private bool _segmentsResolved;
    private bool _lastPaused;
    private Task<IReadOnlyList<MediaItem>>? _episodes;
    private ITimer? _countdown;
    private bool _switching;
    private bool _ended;
    // Work that awaited something re-checks these afterwards: after StopAsync nothing new starts, and a switch to
    // another item makes anything still running for the old one (the end-of-file handling) stand down.
    private bool _stopped;
    private int _generation;
    // Auto-skip: the segments of this item already skipped (or undone), so each skips once; and the last one, for undo.
    private readonly HashSet<SkipSegment> _autoSkipped = [];
    private SkipSegment? _undoable;
    // The target of the last user seek: the segment it lands in isn't auto-skipped until playback has been in it and
    // left. Kept as a position, so a seek before the segments resolve counts too, and a report from before the seek
    // landed doesn't end it.
    private TimeSpan? _userSeek;
    private bool _userSeekLanded;

    public PlaybackSession(IPlayer player, IMediaServer server, PlaybackPlanner planner, TrackMemoryStore memory,
        Func<AppSettings> settings, TimeProvider time, Action<Action>? post = null,
        Action<string, Exception>? logError = null)
    {
        _player = player;
        _server = server;
        _planner = planner;
        _memory = memory;
        _settings = settings;
        _time = time;
        _logError = logError;
        // Countdown ticks come from a timer thread: run them where the session lives (the UI thread in the app).
        _post = post ?? UiContext.Capture().AsPost();
        _player.StateChanged += OnStateChanged;
        _player.Ended += () => PendingEnd = OnEndedAsync();
        _player.Failed += _ => OnConnectionLost();
    }

    /// <summary>What's playing. Set by <see cref="StartAsync"/>.</summary>
    public PlayRequest Current { get; private set; } = null!;

    /// <summary>The current picks, as server stream indexes.</summary>
    public TrackSelection Tracks { get; private set; } = new(null, null);

    /// <summary>Empty until the duration is known.</summary>
    public IReadOnlyList<SkipSegment> Segments { get; private set; } = [];

    /// <summary>The segment the position is in (Start &lt;= position &lt; End), if any.</summary>
    public SkipSegment? ActiveSegment { get; private set; }

    /// <summary>The series' episodes, refetched on every episode start (the previous list stands until the new one lands).
    /// Empty for movies, or when no fetch has succeeded.</summary>
    public IReadOnlyList<MediaItem> Episodes { get; private set; } = [];

    /// <summary>Set at the end of an episode when there's a next one.</summary>
    public UpNext? Next { get; private set; }

    /// <summary>The last track-memory save (tests await it).</summary>
    public Task? PendingSave { get; private set; }

    /// <summary>The handling of the last end of file (tests await it).</summary>
    public Task? PendingEnd { get; private set; }

    /// <summary>The last episode switch the countdown started (tests await it).</summary>
    public Task? PendingSwitch { get; private set; }

    /// <summary>Raised when <see cref="Current"/>, <see cref="Tracks"/>, <see cref="Segments"/>,
    /// <see cref="ActiveSegment"/>, <see cref="Episodes"/>, <see cref="Next"/> or <see cref="Reconnect"/> changed.</summary>
    public event Action? Changed;

    /// <summary>The end of the file with nothing to play next: the player should close.</summary>
    public event Action? Finished;

    /// <summary>The next item couldn't be started (the message is for the user and never holds the token).</summary>
    public event Action<string>? Failed;

    /// <summary>Loads <paramref name="request"/> and starts reporting. Throws <see cref="PlayerException"/> when the
    /// file can't be opened.</summary>
    public async Task StartAsync(PlayRequest request, CancellationToken ct)
    {
        _ended = false;
        if (request.Queue is not null) Queue = request.Queue;
        Current = request;
        Tracks = request.Tracks;
        Segments = [];
        ActiveSegment = null;
        _serverSegments = null;
        _segmentsResolved = false;
        _autoSkipped.Clear();
        _undoable = null;
        _userSeek = null;
        _userSeekLanded = false;
        Changed?.Invoke();

        var generation = _generation;
        // Every start refetches, so the list carries what was watched since (the previous episode's Stopped report was
        // sent before this start). Until it lands, or if it fails, the previous list stands.
        if (request.Item.SeriesKey() is { } seriesId)
            _episodes = FetchEpisodesAsync(seriesId, generation);
        var segments = FetchSegmentsAsync(request.Item.Id, ct);
        await _player.LoadAsync(PlayerMedia.From(request), ct);
        _lastPaused = _player.State.IsPaused;

        _reporter = CreateReporter();
        _reporter.Start(Snapshot);
        // A slow segments fetch doesn't hold up Playing: they resolve when it completes, back on the session's thread.
        _ = ResolveWhenFetchedAsync(segments, generation);
    }

    private async Task ResolveWhenFetchedAsync(Task<IReadOnlyList<SkipSegment>> fetch, int generation)
    {
        IReadOnlyList<SkipSegment> segments;
        try
        {
            segments = await fetch.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return; // the start was cancelled
        }
        Post(() =>
        {
            if (Superseded(generation) || _serverSegments is not null) return;
            _serverSegments = segments;
            TryResolveSegments(_player.State);
            UpdateActiveSegment(_player.State.Position);
        });
    }

    private async Task<IReadOnlyList<SkipSegment>> FetchSegmentsAsync(string itemId, CancellationToken ct)
    {
        try
        {
            return await _server.GetSegmentsAsync(itemId, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logError?.Invoke("playback", e);
            return []; // Chapters still work.
        }
    }

    /// <summary>The list is applied on the session's thread, like segments. A fetch that lands after a newer start has
    /// begun is dropped; a failed one keeps the list there was (none on the first start: no episode menu and no
    /// autoplay, and playback carries on). Returns the freshest usable list, for autoplay.</summary>
    private async Task<IReadOnlyList<MediaItem>> FetchEpisodesAsync(string seriesId, int generation)
    {
        IReadOnlyList<MediaItem> episodes;
        try
        {
            episodes = await _server.GetEpisodesAsync(seriesId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _logError?.Invoke("playback", e);
            return Episodes; // keep the previous list
        }
        Post(() =>
        {
            if (Superseded(generation)) return;
            Episodes = episodes;
            Changed?.Invoke();
        });
        return episodes;
    }

    private PlaybackReporter CreateReporter() => new(_server, _time, e => _logError?.Invoke("playback", e));

    private PlaybackReport Snapshot()
    {
        var state = _player.State;
        return new PlaybackReport(Current.Item.Id, Current.Source.MediaSourceId, state.Position, state.IsPaused,
            Tracks.AudioIndex, Tracks.SubtitleIndex);
    }

    private void OnStateChanged(PlayerState state)
    {
        if (_reporter is null || Reconnect is not null) return; // a load on its way pauses and resumes by itself
        WatchForStall(state);
        if (state.IsPaused != _lastPaused)
        {
            _lastPaused = state.IsPaused;
            _reporter.ReportNow();
        }
        TryResolveSegments(state);
        UpdateActiveSegment(state.Position);
        if (Next is not null && !_switching && !_stopped && SeekedBackFromEnd(state)) ResumeAfterEnd();
    }

    /// <summary>How far before the end a position counts as "went back" while the end screen is up.</summary>
    private static readonly TimeSpan EndTolerance = TimeSpan.FromSeconds(5);

    private bool SeekedBackFromEnd(PlayerState state) =>
        state.KnownDuration(Current.Source) is { } duration && duration > TimeSpan.Zero
        && state.Position < duration - EndTolerance;

    /// <summary>The user went back from the end screen: drop the offer and keep watching. The end already reported
    /// Stopped, so reporting starts again (Playing, then Progress).</summary>
    private void ResumeAfterEnd()
    {
        StopCountdown();
        Next = null;
        _ended = false;
        _reporter = CreateReporter();
        _reporter.Start(Snapshot);
        Changed?.Invoke();
    }

    /// <summary>Once per item: the player's duration when known, else the server's runtime when it has one.</summary>
    private void TryResolveSegments(PlayerState state)
    {
        if (_segmentsResolved || _serverSegments is null) return;
        var duration = state.KnownDuration(Current.Source);
        if (duration is null) return;
        _segmentsResolved = true;
        Segments = SegmentDetector.Resolve(_serverSegments, Current.Source.Chapters, duration.Value, _settings().ChapterKeywords);
        Changed?.Invoke();
    }

    private void UpdateActiveSegment(TimeSpan position)
    {
        var active = Segments.FirstOrDefault(s => s.Start <= position && position < s.End);
        var seekedInto = active is not null && _userSeek is { } target && active.Start <= target && target < active.End;
        if (seekedInto) _userSeekLanded = true;
        else if (_userSeekLanded) (_userSeek, _userSeekLanded) = (null, false);
        if (active is not null && !seekedInto && ShouldAutoSkip(active))
        {
            _autoSkipped.Add(active);
            _undoable = active;
            _player.Seek(active.End);
            AutoSkipped?.Invoke(active);
            active = null; // the seek leaves it
        }
        if (active == ActiveSegment) return;
        ActiveSegment = active;
        Changed?.Invoke();
    }

    private bool ShouldAutoSkip(SkipSegment segment) =>
        !_autoSkipped.Contains(segment) && (_settings().AutoSkip, segment.Kind) switch
        {
            (AutoSkipMode.Intro, SegmentKind.Intro) => true,
            (AutoSkipMode.IntroAndCredits, _) => true,
            _ => false,
        };

    /// <summary>A segment was skipped by itself (the "Auto-skip" setting): the player shows a note with an undo.</summary>
    public event Action<SkipSegment>? AutoSkipped;

    /// <summary>Goes back to the start of the segment last auto-skipped. It isn't skipped again: the button shows.
    /// Once per skip.</summary>
    public void UndoAutoSkip()
    {
        if (_undoable is not { } segment) return;
        _undoable = null;
        _player.Seek(segment.Start);
    }

    /// <summary>A seek the user asked for (seek bar, chapter and percent keys). Landing in a segment doesn't auto-skip
    /// it (the button shows); playing on into one still does.</summary>
    public void Seek(TimeSpan position)
    {
        _userSeek = position;
        _userSeekLanded = false;
        _player.Seek(position);
    }

    /// <summary>Seeks to the end of the active segment; nothing without one.</summary>
    public void Skip()
    {
        if (ActiveSegment is { } segment) _player.Seek(segment.End);
    }

    public void SelectAudio(AudioTrack track)
    {
        _player.SelectAudio(track.Index);
        Tracks = Tracks with { AudioIndex = track.Index };
        OnTracksChanged();
    }

    /// <summary>Null turns subtitles off.</summary>
    public void SelectSubtitle(SubtitleTrack? track)
    {
        _player.SelectSubtitle(track?.Index);
        Tracks = Tracks with { SubtitleIndex = track?.Index };
        OnTracksChanged();
    }

    private void OnTracksChanged()
    {
        Remember();
        _reporter?.ReportNow();
        Changed?.Invoke();
    }

    /// <summary>Episodes: the pick becomes the series' preference (by language, mode and title tag), exactly as on the
    /// details page. Movies: the pick applies to this play only.</summary>
    private void Remember()
    {
        if (Current.Item.SeriesKey() is not { } seriesId) return;
        var audio = Current.Source.AudioTracks.FirstOrDefault(t => t.Index == Tracks.AudioIndex);
        var subtitle = Current.Source.SubtitleTracks.FirstOrDefault(t => t.Index == Tracks.SubtitleIndex);
        _memory.RememberPick(seriesId, audio, subtitle);
        PendingSave = _memory.TrySaveAsync();
    }

    private bool Superseded(int generation) => _stopped || generation != _generation;

    private async Task OnEndedAsync()
    {
        if (_stopped || _switching || _ended || _reporter is null) return;
        _ended = true;
        var generation = _generation;
        var duration = _player.State.Duration ?? Current.Source.Duration;
        await _reporter.StopAsync(Snapshot() with { Position = duration });

        var episodes = _episodes is null ? [] : await _episodes;
        if (Superseded(generation)) return;
        var next = NextAfterCurrent(episodes);
        if (next is null)
        {
            Finished?.Invoke();
            return;
        }
        var autoplay = _settings().AutoplayNext;
        Next = new UpNext(next, autoplay ? Countdown : null);
        Changed?.Invoke();
        if (autoplay) _countdown = _time.CreateTimer(_ => Post(OnCountdownTick), null, Tick, Tick);
        // Seeked back while the end was still being reported (no offer yet to drop then): drop it now.
        if (SeekedBackFromEnd(_player.State)) ResumeAfterEnd();
    }

    private void OnCountdownTick()
    {
        if (_stopped) return;
        if (Next is not { CountdownLeft: { } left } next || _countdown is null) return;
        left -= Tick;
        Next = next with { CountdownLeft = left };
        Changed?.Invoke();
        if (left > TimeSpan.Zero) return;
        StopCountdown();
        PendingSwitch = PlayNextNowAsync();
    }

    /// <summary>The episode after the current one, at any point (the one autoplay would pick). Null for movies, the
    /// last episode, or while the episode list hasn't loaded.</summary>
    public MediaItem? NextEpisode => NextAfterCurrent(Episodes);

    /// <summary>The "Play all" or "Shuffle" being played, if any. Kept across switches; dropped when the user picks
    /// something that isn't in it (the episode menu), so the show's aired order takes over again.</summary>
    public PlayQueue? Queue { get; private set; }

    /// <summary>The queue's next item while the current one is queued (null at its end), else the show's next episode.</summary>
    private MediaItem? NextAfterCurrent(IReadOnlyList<MediaItem> episodes) =>
        Queue is { } queue && queue.Contains(Current.Item.Id)
            ? queue.After(Current.Item.Id)
            : NextEpisodeResolver.Next(episodes, Current.Item.Id);

    /// <summary>Plays <see cref="NextEpisode"/> now, wherever the position is. Nothing without one, or while a switch
    /// is already running.</summary>
    public Task PlayNextEpisodeAsync() =>
        NextEpisode is { } next ? PlayEpisodeAsync(next, CancellationToken.None) : Task.CompletedTask;

    /// <summary>Plays <see cref="Next"/> now. Nothing without one, or while a switch is already running.</summary>
    public Task PlayNextNowAsync() => Next is { } next ? PlayEpisodeAsync(next.Episode, CancellationToken.None) : Task.CompletedTask;

    /// <summary>Stops the countdown; the offer stays, without one.</summary>
    public void CancelUpNext()
    {
        StopCountdown();
        if (Next is null) return;
        Next = Next with { CountdownLeft = null };
        Changed?.Invoke();
    }

    /// <summary>Stops the current item (reporting it), plans <paramref name="episode"/> with its series' memory and
    /// resume position, and plays it. Concurrent calls load once. Failures raise <see cref="Failed"/>.</summary>
    public async Task PlayEpisodeAsync(MediaItem episode, CancellationToken ct)
    {
        if (_switching || _stopped) return;
        _switching = true;
        _generation++;
        StopReconnecting();
        if (Queue is { } queue && !queue.Contains(episode.Id)) Queue = null;
        try
        {
            StopCountdown();
            if (_reporter is not null) await _reporter.StopAsync();
            Next = null;
            Segments = [];
            ActiveSegment = null;
            Changed?.Invoke();

            PlayRequest request;
            try
            {
                request = await _planner.PlanAsync(episode, ResumeChoice.Resume, ct, like: Current.Source);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _logError?.Invoke("playback", e);
                if (!_stopped) Failed?.Invoke("Couldn't start the next episode.");
                return;
            }
            if (_stopped) return; // closed while planning: the player may already be gone
            try
            {
                await StartAsync(request, ct);
            }
            catch (PlayerException e)
            {
                if (!_stopped) Failed?.Invoke(e.Message);
            }
            catch (Exception e) when (_stopped && e is OperationCanceledException or ObjectDisposedException)
            {
                // Closed while loading.
            }
        }
        finally
        {
            _switching = false;
        }
    }

    private void StopCountdown()
    {
        _countdown?.Dispose();
        _countdown = null;
    }

    private void Post(Action action)
    {
        _post(action);
    }

    /// <summary>Reports Stopped once and stops the countdown. Doesn't dispose the player.</summary>
    public Task StopAsync()
    {
        _stopped = true;
        StopReconnecting();
        StopCountdown();
        Next = null;
        return _reporter?.StopAsync() ?? Task.CompletedTask;
    }
}
