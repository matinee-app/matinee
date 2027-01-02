using Matinee.Core.Playback;

namespace Matinee.Tests.Fakes;

/// <summary>An in-memory <see cref="IPlayer"/> for tests (shared with the App tests as a linked file). Records what it
/// was told to do; <see cref="Emit"/>, <see cref="RaiseEnded"/> and <see cref="RaiseFailed"/> play the player's side.</summary>
public sealed class FakePlayer : IPlayer
{
    public PlayerState State { get; set; } = PlayerState.Initial;

    /// <summary>What <see cref="ReadStats"/> returns; <see cref="StatsReads"/> counts the reads.</summary>
    public PlaybackStats Stats { get; set; } = PlaybackStats.Empty;
    public int StatsReads => Volatile.Read(ref _statsReads);
    private int _statsReads;

    public PlaybackStats ReadStats()
    {
        Interlocked.Increment(ref _statsReads);
        return Stats;
    }

    public event Action<PlayerState>? StateChanged;
    public event Action? Ended;
    public event Action<string>? Failed;

    public List<PlayerMedia> Loads { get; } = [];
    public List<TimeSpan> Seeks { get; } = [];
    public List<TimeSpan> SeeksBy { get; } = [];
    public int? SelectedAudio { get; private set; }
    public int? SelectedSubtitle { get; private set; }
    public int DisposeCount { get; private set; }

    /// <summary>Runs on each load; completes at once by default.</summary>
    public Func<PlayerMedia, Task> LoadBehaviour { get; set; } = _ => Task.CompletedTask;

    public async Task LoadAsync(PlayerMedia media, CancellationToken ct)
    {
        Loads.Add(media);
        await LoadBehaviour(media);
        ct.ThrowIfCancellationRequested();
        SelectedAudio = media.Tracks.AudioIndex;
        SelectedSubtitle = media.Tracks.SubtitleIndex;
        SubtitleDelay = AudioDelay = TimeSpan.Zero;
        State = State with { Position = media.Start, IsPaused = false };
    }

    public void SetPaused(bool paused) => Emit(State with { IsPaused = paused });

    public void Seek(TimeSpan position)
    {
        Seeks.Add(position);
        State = State with { Position = position };
    }

    public void SeekBy(TimeSpan delta) => SeeksBy.Add(delta);

    public void SetVolume(int percent) => Emit(State with { Volume = Math.Clamp(percent, 0, PlayerVolume.Max) });

    public void SetMuted(bool muted) => Emit(State with { IsMuted = muted });

    public void SetSpeed(double speed) => Emit(State with { Speed = PlaybackSpeed.Clamp(speed) });

    /// <summary>The last night mode set (<see cref="NightModeSets"/> counts the calls).</summary>
    public bool NightMode { get; private set; }
    public int NightModeSets { get; private set; }

    public void SetNightMode(bool on)
    {
        NightMode = on;
        NightModeSets++;
    }

    public SpeakerMode Speakers { get; private set; }

    public void SetSpeakers(SpeakerMode speakers) => Speakers = speakers;

    public string? AspectOverride { get; private set; }
    public bool FillScreen { get; private set; }
    public bool Deinterlace { get; private set; }

    /// <summary>The paths <see cref="SaveFrameAsync"/> was given; with <see cref="FailSaveFrame"/> it throws instead.</summary>
    public List<string> SavedFrames { get; } = [];
    public bool FailSaveFrame { get; set; }

    public void SetAspectOverride(string? ratio) => AspectOverride = ratio;
    public void SetFillScreen(bool on) => FillScreen = on;
    public void SetDeinterlace(bool on) => Deinterlace = on;

    /// <summary>When set, a save finishes only once this completes.</summary>
    public Task? HoldSaveFrame { get; set; }

    public async Task SaveFrameAsync(string path)
    {
        if (FailSaveFrame) throw new PlayerException("No frame");
        SavedFrames.Add(path);
        if (HoldSaveFrame is { } hold) await hold;
    }

    public void SelectAudio(int? serverIndex) => SelectedAudio = serverIndex;

    public void SelectSubtitle(int? serverIndex) => SelectedSubtitle = serverIndex;

    /// <summary>Null until it was set.</summary>
    public double? SubtitleScale { get; private set; }
    public void SetSubtitleScale(double scale) => SubtitleScale = scale;

    public TimeSpan SubtitleDelay { get; private set; }
    public TimeSpan AudioDelay { get; private set; }
    public void SetSubtitleDelay(TimeSpan delay) => SubtitleDelay = delay;
    public void SetAudioDelay(TimeSpan delay) => AudioDelay = delay;

    public void Emit(PlayerState state)
    {
        State = state;
        StateChanged?.Invoke(state);
    }

    public void RaiseEnded() => Ended?.Invoke();

    public void RaiseFailed(string message) => Failed?.Invoke(message);

    public ValueTask DisposeAsync()
    {
        DisposeCount++;
        return ValueTask.CompletedTask;
    }
}
