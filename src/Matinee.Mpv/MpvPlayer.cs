using System.Globalization;
using Matinee.Core.Playback;

namespace Matinee.Mpv;

/// <summary>
/// <see cref="IPlayer"/> over libmpv. One background thread drains mpv's events; state changes and events reach
/// subscribers through <c>post</c> (the UI thread's dispatcher in the app). The token travels only in the HTTP header
/// list, and mpv never writes a log file.
/// </summary>
public sealed class MpvPlayer : IPlayer
{
    private static readonly TimeSpan PositionPostInterval = TimeSpan.FromMilliseconds(250);

    internal enum Prop : ulong
    {
        TimePos = 1, Duration, CacheDuration, CacheTime, CacheSpeed, Pause, PausedForCache, Mute, EofReached, Volume, Speed, Seeking,
    }

    private readonly MpvHandle _mpv;
    private readonly PlayerOptions _options;
    private readonly Action<Action> _post;
    private readonly Thread _events;
    private readonly Lock _gate = new();

    private readonly PostThrottle _throttle;

    // Read anywhere (Volatile); every read-modify-write takes _gate, so a new file's reset and the event thread's
    // updates never overwrite each other.
    private PlayerState _state = PlayerState.Initial;
    private int _disposed;
    private bool _destroyed;

    // Guarded by _gate.
    private TaskCompletionSource? _load;
    private PlayerMedia? _media;
    private IReadOnlyList<MpvTrack> _tracks = [];
    private bool _loaded;
    private bool _endedRaised;
    // From a load until mpv starts the new file: events still queued for the previous file are ignored.
    private bool _previousFile;
    private readonly EndTracker _end = new();
    // The playlist entry of the last load. mpv counts them up, also when a stream turns out to point to another file, so
    // an event of a lower one is about a file that has been replaced.
    private long? _entry;

    private MpvPlayer(MpvHandle mpv, PlayerOptions options, Action<Action> post, TimeSpan joinTimeout)
    {
        _mpv = mpv;
        _joinTimeout = joinTimeout;
        _options = options;
        _post = post;
        _throttle = new PostThrottle(post, TimeProvider.System, PositionPostInterval);
        _events = new Thread(EventLoop) { IsBackground = true, Name = "mpv events" };
    }

    /// <summary>For tests: the underlying handle.</summary>
    internal MpvHandle Handle => _mpv;

    private static readonly TimeSpan DefaultJoinTimeout = TimeSpan.FromSeconds(5);

    /// <summary>How long <see cref="DisposeAsync"/> waits for the event thread (tests shorten it, per player).</summary>
    private readonly TimeSpan _joinTimeout;

    /// <summary>True once the handle has been destroyed (mpv_terminate_destroy ran).</summary>
    internal bool Destroyed => Volatile.Read(ref _destroyed);

    public PlayerState State => Volatile.Read(ref _state);

    public event Action<PlayerState>? StateChanged;
    public event Action? Ended;
    public event Action<string>? Failed;

    public static MpvPlayer Create(IVideoSurface surface, PlayerOptions options, Action<Action> post) =>
        Create(surface, options, post, DefaultJoinTimeout);

    internal static MpvPlayer Create(IVideoSurface surface, PlayerOptions options, Action<Action> post, TimeSpan joinTimeout)
    {
        var mpv = MpvHandle.Create();
        try
        {
            surface.Configure(mpv);
            Configure(mpv, options);
            mpv.Initialize();
            mpv.RequestLogMessages("warn");
            var player = new MpvPlayer(mpv, options, post, joinTimeout);
            player.Observe();
            player._events.Start();
            return player;
        }
        catch
        {
            mpv.Dispose();
            throw;
        }
    }

    private static void Configure(MpvHandle mpv, PlayerOptions options)
    {
        // Never "log-file": at debug level it contains the Authorization header. config=no keeps a user mpv.conf out.
        (string Name, string Value)[] settings =
        [
            ("config", "no"),
            ("terminal", "no"),
            ("load-scripts", "no"),
            ("ytdl", "no"),
            ("idle", "yes"),
            ("hwdec", options.HardwareDecoding ? "auto-safe" : "no"),
            ("osc", "no"),
            ("input-default-bindings", "no"),
            ("input-vo-keyboard", "no"),
            ("input-cursor", "no"),
            ("cursor-autohide", "no"),
            ("keep-open", "yes"),
            // A stream that drops ends like a file does, and must not come back paused. A real end is paused in RaiseEndedOnce.
            ("keep-open-pause", "no"),
            ("cache", "yes"),
            ("demuxer-max-bytes", $"{options.CacheMiB}MiB"),
            ("demuxer-max-back-bytes", "64MiB"),
            ("volume-max", PlayerVolume.Max.ToString(CultureInfo.InvariantCulture)),
            ("screenshot-format", "png"),
        ];
        foreach (var (name, value) in settings) mpv.SetOption(name, value);
        foreach (var (name, value) in SubtitleOptions.For(options.SubtitleStyle ?? Core.Settings.SubtitleStyle.Default, options.SubtitleScale))
            mpv.SetOption(name, value);
        if (options.NullAudio) mpv.SetOption("ao", "null");
    }

    private void Observe()
    {
        _mpv.Observe((ulong)Prop.TimePos, "time-pos", MpvFormat.Double);
        _mpv.Observe((ulong)Prop.Duration, "duration", MpvFormat.Double);
        _mpv.Observe((ulong)Prop.CacheDuration, "demuxer-cache-duration", MpvFormat.Double);
        _mpv.Observe((ulong)Prop.CacheTime, "demuxer-cache-time", MpvFormat.Double);
        _mpv.Observe((ulong)Prop.CacheSpeed, "cache-speed", MpvFormat.Double);
        _mpv.Observe((ulong)Prop.Pause, "pause", MpvFormat.Flag);
        _mpv.Observe((ulong)Prop.PausedForCache, "paused-for-cache", MpvFormat.Flag);
        _mpv.Observe((ulong)Prop.Mute, "mute", MpvFormat.Flag);
        _mpv.Observe((ulong)Prop.EofReached, "eof-reached", MpvFormat.Flag);
        _mpv.Observe((ulong)Prop.Volume, "volume", MpvFormat.Double);
        _mpv.Observe((ulong)Prop.Speed, "speed", MpvFormat.Double);
        _mpv.Observe((ulong)Prop.Seeking, "seeking", MpvFormat.Flag);
    }

    public async Task LoadAsync(PlayerMedia media, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var load = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _load?.TrySetCanceled(CancellationToken.None); // superseded by this load, not cancelled by its caller
            _load = load;
            _media = media;
            _loaded = false;
            _endedRaised = false;
            _end.Loading(media.Start);
            _tracks = [];
            _previousFile = true;
            _entry = null;
            // A new file: nothing of the previous one's position, duration or cache carries over (volume and mute do).
            Volatile.Write(ref _state, _state with
            {
                Position = media.Start, Duration = null, IsBuffering = false, IsSeeking = false,
                BufferedAhead = null, BufferedUntil = null, DownloadSpeed = null,
            });
        }

        _mpv.Command("change-list", "http-header-fields", "clr", "");
        foreach (var (name, value) in media.Headers)
            _mpv.Command("change-list", "http-header-fields", "append", $"{name}: {value}");
        _mpv.SetStringList("sub-files", media.Subtitles.Where(s => s is { IsExternal: true, ExternalUri: not null })
            .Select(s => s.ExternalUri!.AbsoluteUri).ToList());
        _mpv.SetProperty("start", media.Start.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
        _mpv.SetProperty("pause", "yes");
        // mpv keeps both delays across loadfile; a delay belongs to one file.
        _mpv.SetProperty("sub-delay", "0");
        _mpv.SetProperty("audio-delay", "0");
        // Escaped (AbsoluteUri, never ToString()): a space or a non-ASCII letter in a path must reach the server encoded.
        // Under the gate, so the event thread can't see the new file start before its number is known.
        lock (_gate)
        {
            _mpv.Command("loadfile", media.StreamUri.AbsoluteUri, "replace");
            if (_load == load) _entry = _mpv.GetInt64("playlist/0/id");
        }

        await using (ct.Register(() =>
        {
            if (load.TrySetCanceled(ct)) TryCommand("stop");
        }))
        {
            await load.Task.ConfigureAwait(false);
        }
    }

    public void SetPaused(bool paused) => TrySetProperty("pause", paused ? "yes" : "no");

    public void Seek(TimeSpan position)
    {
        lock (_gate) _end.Seeking(position);
        TryCommand("seek", position.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), "absolute+exact");
    }

    public void SeekBy(TimeSpan delta)
    {
        lock (_gate)
        {
            var target = _state.Position + delta;
            _end.Seeking(target > TimeSpan.Zero ? target : TimeSpan.Zero);
        }
        TryCommand("seek", delta.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), "relative+exact");
    }

    public void SetVolume(int percent) => TrySetProperty("volume", Math.Clamp(percent, 0, PlayerVolume.Max).ToString(CultureInfo.InvariantCulture));

    public void SetMuted(bool muted) => TrySetProperty("mute", muted ? "yes" : "no");

    public void SetSpeed(double speed) =>
        TrySetProperty("speed", PlaybackSpeed.Clamp(speed).ToString("0.###", CultureInfo.InvariantCulture));

    /// <summary>Night mode's audio filters, in order. A fast compressor (from -28 dB at 6:1, 2 ms attack, 200 ms release,
    /// +6 dB makeup) holds down short bangs that a window-based leveller lets through. Then dynaudnorm (75 ms frames, a
    /// 25-frame window of about 2 s, up to 20× gain, peaks at 0.55, which leaves headroom for a boost to about 120 %: mpv's volume is cubic)
    /// lifts quiet stretches. Measured on test audio: a dialogue-to-bang gap of 26 dB becomes about 2 dB (dynaudnorm
    /// alone: 10 dB, and the bangs barely quieter). Labelled, so they read as night mode in <c>af</c>.</summary>
    internal const string NightModeFilter =
        "@nightcomp:acompressor=threshold=-28dB:ratio=6:attack=2:release=200:makeup=2," +
        "@night:dynaudnorm=f=75:g=25:p=0.55:m=20";

    // Guards the three below and the mpv options made from them: the event thread changes them too.
    private readonly Lock _audioGate = new();
    private bool _nightMode;
    private SpeakerMode _speakers;
    // The layout night mode mixes down to before it levels; null leaves the channels as they are.
    private string? _nightMix;

    /// <summary>mpv keeps the filters across files.</summary>
    public void SetNightMode(bool on)
    {
        lock (_audioGate)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            _nightMode = on;
            _nightMix = _speakers == SpeakerMode.Stereo ? "stereo" : on ? DeviceMix() : null;
            ApplyNightMode();
        }
    }

    /// <summary>Sets the whole <c>af</c> list (Matinee sets no other filter). mpv mixes surround down after its filters, and
    /// there the channels add up: levelled to 0.55 each, they reached 1.33. So when there are fewer speakers than channels,
    /// the mix comes first and night mode levels its result.</summary>
    private void ApplyNightMode() => TrySetProperty("af",
        !_nightMode ? "" : _nightMix is { } mix ? $"@nightmix:format=channels={mix},{NightModeFilter}" : NightModeFilter);

    /// <summary>The layout the open device takes, when that is fewer channels than the file has; otherwise null.</summary>
    private string? DeviceMix() =>
        _mpv.GetInt64("audio-out-params/channel-count") is { } speakers && _mpv.GetInt64("audio-params/channel-count") > speakers
            ? _mpv.GetString("audio-out-params/channels")
            : null;

    /// <summary>What a device takes is known only once it's open. The mix, once set, stays until night mode or the speakers
    /// are set again: with it, the device is only ever offered that layout.</summary>
    private void OnAudioReconfig()
    {
        lock (_audioGate)
        {
            if (!_nightMode || _nightMix is not null) return;
            _nightMix = DeviceMix();
            if (_nightMix is not null) ApplyNightMode();
        }
    }

    /// <summary>mpv <c>audio-channels</c>. With its default, <c>auto-safe</c>, mpv offers Windows the file's own layout and
    /// mixes down only when that is refused. Some drivers accept surround for two speakers, and then the mix is theirs.</summary>
    public void SetSpeakers(SpeakerMode speakers)
    {
        // Together under the gate: setting audio-channels closes the device, so the event thread can't take the layout of
        // the old mode for what the device takes.
        lock (_audioGate)
        {
            _speakers = speakers;
            _nightMix = speakers == SpeakerMode.Stereo ? "stereo" : null;
            if (_nightMode) ApplyNightMode();
            TrySetProperty("audio-channels", speakers == SpeakerMode.Stereo ? "stereo" : "auto-safe");
        }
    }

    public void SetAspectOverride(string? ratio) => TrySetProperty("video-aspect-override", ratio ?? "no"); // "no": the file's own (-1 is deprecated)

    public void SetFillScreen(bool on) => TrySetProperty("panscan", on ? "1" : "0");

    public void SetDeinterlace(bool on) => TrySetProperty("deinterlace", on ? "yes" : "no");

    /// <summary>mpv's <c>screenshot-to-file … video</c>, off the caller's thread (encoding a 4K PNG takes a while), under
    /// the read gate so the handle isn't destroyed meanwhile. The folder is created first.</summary>
    public Task SaveFrameAsync(string path) => Task.Run(() =>
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new PlayerException($"Can't create the folder for {Path.GetFileName(path)}: {e.Message}");
        }
        lock (_readGate)
        {
            if (Volatile.Read(ref _disposed) != 0 || Destroyed) throw new PlayerException("The player is closed.");
            try
            {
                _mpv.Command("screenshot-to-file", path, "video");
            }
            catch (MpvException e)
            {
                throw new PlayerException($"No frame saved: {e.Message}");
            }
        }
        if (!File.Exists(path)) throw new PlayerException("No frame saved.");
    });

    public void SetSubtitleScale(double scale) => TrySetProperty("sub-scale", SubtitleOptions.Number(scale));

    public void SetSubtitleDelay(TimeSpan delay) => TrySetProperty("sub-delay", Seconds(delay));

    public void SetAudioDelay(TimeSpan delay) => TrySetProperty("audio-delay", Seconds(delay));

    private static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);

    public void SelectAudio(int? serverIndex)
    {
        if (Snapshot() is ({ } media, var tracks)) TrySetProperty("aid", AudioId(serverIndex, media, tracks));
    }

    public void SelectSubtitle(int? serverIndex)
    {
        if (Snapshot() is ({ } media, var tracks)) TrySetProperty("sid", SubtitleId(serverIndex, media, tracks));
    }

    // ReadStats runs on a timer thread: the handle must not be destroyed under it.
    private readonly Lock _readGate = new();

    public PlaybackStats ReadStats()
    {
        lock (_readGate)
        {
            return Volatile.Read(ref _disposed) != 0 || Destroyed ? PlaybackStats.Empty : ReadStatsCore();
        }
    }

    private PlaybackStats ReadStatsCore()
    {
        try
        {
            return new PlaybackStats
            {
                Container = _mpv.GetString("file-format"),
                VideoCodec = _mpv.GetString("video-format"),
                Width = Int("video-params/w"),
                Height = Int("video-params/h"),
                Gamma = _mpv.GetString("video-params/gamma"),
                Primaries = _mpv.GetString("video-params/primaries"),
                Fps = Positive(_mpv.GetDouble("container-fps")) ?? Positive(_mpv.GetDouble("estimated-vf-fps")),
                HardwareDecoder = _mpv.GetString("hwdec-current"),
                DroppedFrames = _mpv.GetInt64("frame-drop-count"),
                DecoderDroppedFrames = _mpv.GetInt64("decoder-frame-drop-count"),
                DelayedFrames = _mpv.GetInt64("vo-delayed-frame-count"),
                AudioCodec = _mpv.GetString("audio-codec-name"),
                AudioChannels = Int("audio-params/channel-count"),
                AudioLayout = _mpv.GetString("audio-params/hr-channels"),
                AudioOutputLayout = _mpv.GetString("audio-out-params/hr-channels"),
                VideoBitrate = _mpv.GetInt64("video-bitrate"),
                AudioBitrate = _mpv.GetInt64("audio-bitrate"),
            };
        }
        catch (ObjectDisposedException)
        {
            return PlaybackStats.Empty; // closed while reading
        }

        int? Int(string name) => _mpv.GetInt64(name) is { } v ? (int)v : null;
        static double? Positive(double? v) => v is > 0 && double.IsFinite(v.Value) ? v : null;
    }

    private (PlayerMedia? Media, IReadOnlyList<MpvTrack> Tracks) Snapshot()
    {
        lock (_gate) return (_media, _tracks);
    }

    private static string AudioId(int? serverIndex, PlayerMedia media, IReadOnlyList<MpvTrack> tracks) =>
        serverIndex is { } i && TrackMap.ToMpvAudio(i, media.Audio, tracks) is { } id
            ? id.ToString(CultureInfo.InvariantCulture)
            : "auto";

    private static string SubtitleId(int? serverIndex, PlayerMedia media, IReadOnlyList<MpvTrack> tracks) =>
        serverIndex is { } i && TrackMap.ToMpvSubtitle(i, media.Subtitles, tracks) is { } id
            ? id.ToString(CultureInfo.InvariantCulture)
            : "no";

    private void EventLoop()
    {
        while (true)
        {
            MpvEvent e;
            try
            {
                e = _mpv.WaitEvent(-1);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            switch (e.Id)
            {
                case MpvEventId.Shutdown:
                    return;
                case MpvEventId.PropertyChange:
                    OnProperty((Prop)e.ReplyUserdata, e.Value);
                    break;
                case MpvEventId.StartFile:
                    lock (_gate) _previousFile = !(e.PlaylistEntryId >= _entry);
                    break;
                case MpvEventId.FileLoaded:
                    OnFileLoaded();
                    break;
                case MpvEventId.PlaybackRestart:
                    OnPlaybackRestart();
                    break;
                case MpvEventId.AudioReconfig:
                    OnAudioReconfig();
                    break;
                case MpvEventId.EndFile when e.EndReason == MpvEndFileReason.Error:
                    OnEndFileError(e.Error, e.PlaylistEntryId);
                    break;
                case MpvEventId.LogMessage when e.LogText is not null:
                    _options.Log?.Invoke(MpvLog.Redact(e.LogText));
                    break;
            }
        }
    }

    private void OnFileLoaded()
    {
        lock (_gate)
        {
            if (_previousFile) return; // a file that a newer load has replaced
        }
        var tracks = ReadTracks();
        TaskCompletionSource? load;
        PlayerMedia? media;
        lock (_gate)
        {
            if (_previousFile) return; // replaced just now
            _tracks = tracks;
            _loaded = true;
            load = _load;
            media = _media;
        }
        if (media is not null)
        {
            TrySetProperty("aid", AudioId(media.Tracks.AudioIndex, media, tracks));
            TrySetProperty("sid", SubtitleId(media.Tracks.SubtitleIndex, media, tracks));
        }
        TrySetProperty("pause", "no");
        load?.TrySetResult();
    }

    private void OnPlaybackRestart()
    {
        if (_mpv.GetDouble("time-pos") is not { } position || !double.IsFinite(position)) return;
        lock (_gate)
        {
            if (!_previousFile) _end.SeekDone(TimeSpan.FromSeconds(position), _state.Duration);
        }
    }

    private void OnEndFileError(int error, long? entry)
    {
        var reason = MpvHandle.ErrorString(error);
        TaskCompletionSource? load;
        bool loaded;
        lock (_gate)
        {
            if (!(entry >= _entry)) return; // a file that a newer load has replaced
            load = _load;
            loaded = _loaded;
        }
        if (!loaded)
        {
            load?.TrySetException(new PlayerException($"Couldn't open the stream: {reason}"));
            return;
        }
        _post(() => Failed?.Invoke($"The stream stopped: {reason}"));
    }

    private List<MpvTrack> ReadTracks()
    {
        var count = _mpv.GetInt64("track-list/count") ?? 0;
        var tracks = new List<MpvTrack>((int)count);
        for (var i = 0; i < count; i++)
        {
            var prefix = $"track-list/{i}/";
            tracks.Add(new MpvTrack(
                _mpv.GetInt64(prefix + "id") ?? -1,
                _mpv.GetString(prefix + "type") ?? "",
                _mpv.GetFlag(prefix + "external") ?? false,
                _mpv.GetString(prefix + "external-filename"),
                _mpv.GetInt64(prefix + "ff-index")));
        }
        return tracks;
    }

    private void OnProperty(Prop prop, object? value)
    {
        var flag = value is true;
        if (prop == Prop.EofReached)
        {
            if (flag) RaiseEndedOnce();
            else ResetEnded(); // seeked back from the end: the next end is a new one
            return;
        }
        lock (_gate)
        {
            var s = _state;
            var next = Apply(s, prop, value, _previousFile);
            if (prop == Prop.TimePos && !_previousFile) _end.Reported(next.Position, next.Duration);
            if (next == s) return;
            Volatile.Write(ref _state, next);
        }
        _throttle.Signal(positionOnly: prop is Prop.TimePos or Prop.CacheDuration or Prop.CacheTime or Prop.CacheSpeed,
            () => StateChanged?.Invoke(State));
    }

    /// <summary>The state after one property event; <paramref name="previousFile"/>: it may belong to the file a load replaced,
    /// so the file's own values (position, duration, cache) are left as the load reset them.</summary>
    internal static PlayerState Apply(PlayerState s, Prop prop, object? value, bool previousFile)
    {
        static TimeSpan? Seconds(object? v) => v is double d && double.IsFinite(d) ? TimeSpan.FromSeconds(Math.Max(0, d)) : null;
        if (previousFile && prop is Prop.TimePos or Prop.Duration or Prop.CacheDuration or Prop.CacheTime or Prop.CacheSpeed
                or Prop.PausedForCache or Prop.Seeking)
            return s;
        var flag = value is true;
        return prop switch
        {
            Prop.TimePos => s with { Position = Seconds(value) ?? s.Position },
            Prop.Duration => s with { Duration = Seconds(value) is { } d && d > TimeSpan.Zero ? d : null },
            Prop.CacheDuration => s with { BufferedAhead = Seconds(value) },
            Prop.CacheTime => s with { BufferedUntil = Seconds(value) },
            Prop.CacheSpeed => s with { DownloadSpeed = value as double? },
            Prop.Pause => s with { IsPaused = flag },
            Prop.PausedForCache => s with { IsBuffering = flag },
            Prop.Seeking => s with { IsSeeking = flag },
            Prop.Mute => s with { IsMuted = flag },
            Prop.Volume => s with { Volume = value is double v ? (int)Math.Round(v) : s.Volume },
            Prop.Speed => s with { Speed = value is double sp && double.IsFinite(sp) ? sp : s.Speed },
            _ => s,
        };
    }

    /// <summary>Seeked back from the end: the next end is a new one.</summary>
    private void ResetEnded()
    {
        lock (_gate)
        {
            if (_loaded) _endedRaised = false;
        }
    }

    /// <summary>mpv reports a connection that dropped mid-file as an ordinary end of file (it plays out the cache, then
    /// eof-reached). Only one that <see cref="EndTracker"/> takes for the real end is <see cref="Ended"/>; else it's
    /// <see cref="Failed"/> (otherwise the item would be reported watched and the next episode would start).</summary>
    private void RaiseEndedOnce()
    {
        bool dropped;
        lock (_gate)
        {
            if (!_loaded || _endedRaised) return;
            _endedRaised = true;
            dropped = !_end.IsAtEnd(_state.Duration);
            if (dropped)
            {
                Volatile.Write(ref _state, _state with { Position = _end.Position, IsBuffering = false, IsSeeking = false });
                _previousFile = true; // nothing it still reports counts, a position at the end least of all
            }
        }
        if (dropped)
        {
            _post(() => Failed?.Invoke("The stream stopped before the end."));
            return;
        }
        TrySetProperty("pause", "yes");
        _post(() => Ended?.Invoke());
    }

    private void TrySetProperty(string name, string value)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        try
        {
            _mpv.SetProperty(name, value);
        }
        catch (MpvException)
        {
            // Not applicable right now (e.g. no file loaded); nothing to do.
        }
    }

    private void TryCommand(params string[] args)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        try
        {
            _mpv.Command(args);
        }
        catch (MpvException)
        {
            // e.g. seeking with no file loaded.
        }
    }

    /// <summary>Quits mpv and waits (at most the join timeout, 5 s by default) for the event thread to see the shutdown, then
    /// destroys the handle off the caller's thread. The handle is never destroyed while that thread may still be in
    /// mpv_wait_event: if it hasn't stopped in time (held up in a post), this returns and the destroy waits for it in
    /// the background. Idempotent.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        lock (_gate) _load?.TrySetCanceled();
        var joined = await Task.Run(() =>
        {
            try
            {
                _mpv.Command("quit");
            }
            catch (MpvException)
            {
                // Shutting down already: the wakeup below still ends a wait.
            }
            _mpv.Wakeup();
            return _events.Join(_joinTimeout);
        }).ConfigureAwait(false);
        if (joined)
        {
            Destroy();
            return;
        }
        _ = Task.Run(() =>
        {
            _events.Join();
            Destroy();
        });
    }

    private void Destroy()
    {
        lock (_readGate) _mpv.Dispose();
        Volatile.Write(ref _destroyed, true);
    }
}
