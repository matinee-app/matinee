using Matinee.App.Platform;
using Avalonia.Input;
using Matinee.App.Features.Player;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

public sealed class PlayerViewModelTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();
    private readonly FakeTimeProvider _time = new();
    private readonly TrackMemoryStore _memory;
    private readonly SettingsStore _settings;

    private static readonly SubtitleTrack Stylized = new(3, "eng", "Stylized", false, false, false, null, "Stylized");
    private static readonly SubtitleTrack Basic = new(4, "eng", "Basic", false, false, false, null, "Basic");

    private static readonly MediaItem E1 = Ep("ep1", 1, 1);
    private static readonly MediaItem E2 = Ep("ep2", 1, 2);
    private static readonly MediaItem S2E1 = Ep("ep3", 2, 1);

    public PlayerViewModelTests()
    {
        _memory = new TrackMemoryStore(_dir.Path);
        _settings = new SettingsStore(_dir.Path);
        _server.Sources = id => Source(id);
        _server.Episodes = _ => [E1, E2, S2E1];
    }

    public void Dispose()
    {
        _memory.Drain(); // a track pick is saved in the background
        _dir.Dispose();
    }

    private static MediaItem Ep(string id, int season, int episode) =>
        new(id, $"Episode {episode}", MediaItemKind.Episode, "series-1", "Show", season, episode, TimeSpan.FromMinutes(24), null, false);

    private static MediaItem Movie() =>
        new("movie", "Film", MediaItemKind.Movie, null, null, null, null, TimeSpan.FromMinutes(90), null, false);

    private static PlaybackSource Source(string id, IReadOnlyList<Chapter>? chapters = null) => new(
        id, "ms", new Uri($"http://fake/Videos/{id}/stream?static=true"), new Dictionary<string, string>(), null,
        TimeSpan.FromMinutes(24), [new AudioTrack(1, "jpn", null, true)], [Stylized, Basic], chapters ?? []);

    private PlayerViewModel Vm(MediaItem? item = null, PlaybackSource? source = null, PlayQueue? queue = null)
    {
        item ??= E1;
        var request = new PlayRequest(item, source ?? Source(item.Id), new TrackSelection(1, 3), TimeSpan.Zero) { Queue = queue };
        return new PlayerViewModel(
            request,
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, _memory, () => AppSettings.Default.DefaultTracks),
                _memory, _settings.Load, _time, a => a()),
            _settings, _time, a => a());
    }

    private async Task<PlayerViewModel> Started(MediaItem? item = null, PlaybackSource? source = null)
    {
        var vm = Vm(item, source);
        await vm.StartAsync(_player);
        return vm;
    }

    private void Emit(Func<PlayerState, PlayerState> change) => _player.Emit(change(_player.State));

    [Fact]
    public async Task TitleForEpisodeAndMovie()
    {
        var episode = await Started();
        Assert.Equal("Show · S1 E1", episode.Title);
        Assert.Equal("Episode 1", episode.Subtitle);

        var movie = Vm(Movie());
        Assert.Equal("Film", movie.Title);
        Assert.Null(movie.Subtitle);
    }

    [Fact]
    public async Task ClockAndProgressFollowPlayerState()
    {
        var vm = await Started();
        Emit(s => s with { Position = TimeSpan.FromMinutes(6), Duration = TimeSpan.FromMinutes(24), BufferedUntil = TimeSpan.FromMinutes(12) });

        Assert.Equal("6:00", vm.PositionLabel);
        Assert.Equal("24:00", vm.DurationLabel);
        Assert.Equal(0.25, vm.Progress, 3);
        Assert.Equal(0.5, vm.BufferedUntil, 3);
    }

    [Fact]
    public async Task DurationFallsBackToSourceThenDashes()
    {
        var vm = await Started();
        Assert.Equal("24:00", vm.DurationLabel);

        var noRuntime = Source("ep1") with { Duration = TimeSpan.Zero };
        var unknown = Vm(source: noRuntime);
        Assert.Equal("--:--", unknown.DurationLabel);
    }

    [Fact]
    public async Task MarksPlaceChaptersAndSegmentsAsFractions()
    {
        _server.Segments = _ => [new SkipSegment(SegmentKind.Intro, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3))];
        var source = Source("ep1", [new Chapter("Prologue", TimeSpan.Zero), new Chapter("Part A", TimeSpan.FromMinutes(12))]);
        var vm = await Started(source: source);
        Emit(s => s with { Duration = TimeSpan.FromMinutes(24) });

        Assert.Contains(new SeekMark(SeekMarkKind.Chapter, 0.5, 0.5), vm.Marks);
        Assert.Contains(vm.Marks, m => m.Kind == SeekMarkKind.Intro && Math.Abs(m.Start - 1 / 24.0) < 1e-9 && Math.Abs(m.End - 3 / 24.0) < 1e-9);
        Assert.DoesNotContain(vm.Marks, m => m is { Kind: SeekMarkKind.Chapter, Start: 0 });
    }

    [Fact]
    public async Task BufferingLabelShowsOnlyWhileStalled()
    {
        var vm = await Started();
        Emit(s => s with { IsBuffering = false, BufferedAhead = TimeSpan.FromSeconds(12), DownloadSpeed = 3_400_000 });
        Assert.Null(vm.BufferingLabel);

        Emit(s => s with { IsBuffering = true });
        Assert.Equal("Buffering · 12 s buffered · 3.4 MB/s", vm.BufferingLabel);

        Emit(s => s with { IsBuffering = false });
        Assert.Null(vm.BufferingLabel);
    }

    [Fact]
    public async Task LoadingUntilFirstLoadCompletes()
    {
        var loaded = new TaskCompletionSource();
        _player.LoadBehaviour = _ => loaded.Task;
        var vm = Vm();
        Assert.True(vm.IsLoading);

        var start = vm.StartAsync(_player);
        Assert.True(vm.IsLoading);
        loaded.SetResult();
        await start;
        Assert.False(vm.IsLoading);
    }

    [Theory]
    [InlineData(null, KeyModifiers.None)] // the button
    [InlineData(Key.N, KeyModifiers.Shift)]
    [InlineData(Key.MediaNextTrack, KeyModifiers.None)]
    public async Task TheButtonAndTheKeysPlayTheNextEpisode(Key? key, KeyModifiers modifiers)
    {
        var vm = await Started();
        Assert.True(vm.HasNextEpisode);

        if (key is { } pressed) Assert.True(vm.HandleKey(pressed, modifiers));
        else vm.PlayNextEpisodeCommand.Execute(null);
        await vm.PlayNextEpisodeCommand.ExecutionTask!;

        Assert.Equal(2, _player.Loads.Count);
        Assert.Equal("Show · S1 E2", vm.Title);
        Assert.Equal("ep2", vm.CurrentItem.Id);
        Assert.False(vm.IsLoading);
    }

    /// <summary>Windows repeats a held key: the repeats that come once the new episode has loaded do nothing.</summary>
    [Theory]
    [InlineData(Key.N, KeyModifiers.Shift)]
    [InlineData(Key.MediaNextTrack, KeyModifiers.None)]
    public async Task HoldingTheNextKeyMovesOneEpisode(Key key, KeyModifiers modifiers)
    {
        var vm = await Started();
        vm.HandleKey(key, modifiers);
        await vm.PlayNextEpisodeCommand.ExecutionTask!;

        _time.Advance(TimeSpan.FromSeconds(1)); // past the media-command gate
        Assert.True(vm.HandleKey(key, modifiers));
        await vm.PlayNextEpisodeCommand.ExecutionTask!;
        Assert.Equal("ep2", vm.CurrentItem.Id);

        vm.HandleKeyUp(key);
        vm.HandleKey(key, modifiers);
        await vm.PlayNextEpisodeCommand.ExecutionTask!;
        Assert.Equal("ep3", vm.CurrentItem.Id);
    }

    [Fact]
    public async Task NextWhileAPickedEpisodeLoadsKeepsTheSpinner()
    {
        var vm = await Started();
        var loaded = new TaskCompletionSource();
        _player.LoadBehaviour = _ => loaded.Task;
        var picked = vm.PlayEpisodeCommand.ExecuteAsync(E2);

        vm.HandleKey(Key.N, KeyModifiers.Shift);
        await vm.PlayNextEpisodeCommand.ExecutionTask!;
        Assert.True(vm.IsLoading);

        loaded.SetResult();
        await picked;
        Assert.False(vm.IsLoading);
        Assert.Equal("ep2", vm.CurrentItem.Id);
    }

    [Fact]
    public async Task MediaNextFollowsAPlayAllQueue()
    {
        var film2 = Movie() with { Id = "movie2", Name = "Film 2" };
        var queue = PlayQueue.Of([S2E1, Movie(), film2], shuffle: false);
        var vm = Vm(S2E1, queue: queue);
        await vm.StartAsync(_player);
        Assert.True(vm.HasNextEpisode); // the last episode of the show, but not of the queue

        vm.HandleMediaCommand(PlayerCommand.NextEpisode);
        await vm.PlayNextEpisodeCommand.ExecutionTask!;

        Assert.Equal("Film", vm.Title);
        Assert.True(vm.HasNextEpisode);
        Assert.True(vm.ShowsNextButton); // a movie has no episodes, but the queue goes on
        _time.Advance(TimeSpan.FromSeconds(1)); // past the media-command gate
        await vm.PlayNextEpisodeCommand.ExecuteAsync(null);
        Assert.Equal("Film 2", vm.Title);
        Assert.False(vm.HasNextEpisode);
    }

    [Fact]
    public async Task NoNextEpisodeOnLastOrMovie()
    {
        foreach (var item in new[] { S2E1, Movie() })
        {
            var vm = await Started(item);
            Assert.False(vm.HasNextEpisode);
            Assert.False(vm.PlayNextEpisodeCommand.CanExecute(null));
            Assert.Equal(item == S2E1, vm.ShowsNextButton);
        }
    }

    // ---- Media keys and Windows' media controls ----

    [Fact]
    public async Task PlayAndPauseFromWindowsAreNotToggles()
    {
        var vm = await Started();

        vm.HandleMediaCommand(PlayerCommand.Pause);
        Assert.True(vm.IsPaused);
        _time.Advance(TimeSpan.FromSeconds(1));
        vm.HandleMediaCommand(PlayerCommand.Pause);
        Assert.True(vm.IsPaused);
        vm.HandleMediaCommand(PlayerCommand.Play);
        Assert.False(vm.IsPaused);
        vm.HandleMediaCommand(PlayerCommand.Play);
        Assert.False(vm.IsPaused);
    }

    [Fact]
    public async Task RestartSeeksToTheStart()
    {
        var vm = await Started();
        Emit(s => s with { Position = TimeSpan.FromMinutes(5) });

        Assert.True(vm.HandleKey(Key.MediaPreviousTrack, KeyModifiers.None));

        Assert.Equal(TimeSpan.Zero, _player.Seeks[^1]);
    }

    [Fact]
    public async Task StopClosesThePlayer()
    {
        var vm = await Started();
        var closed = 0;
        vm.Closed += () => closed++;
        vm.IsFullscreen = true;

        vm.HandleMediaCommand(PlayerCommand.Stop);
        await vm.PendingClose!;

        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task AMediaKeyThatAlsoReachesWindowsActsOnce()
    {
        var vm = await Started();

        vm.HandleKey(Key.MediaPlayPause, KeyModifiers.None);
        Assert.True(vm.IsPaused);
        vm.HandleMediaCommand(PlayerCommand.Play); // Windows' copy of the same press
        Assert.True(vm.IsPaused);

        _time.Advance(TimeSpan.FromSeconds(1));
        vm.HandleMediaCommand(PlayerCommand.Play);
        Assert.False(vm.IsPaused);
    }

    [Fact]
    public async Task ControlsHideAfterThreeSecondsWithoutPointerMovement()
    {
        var vm = await Started();
        vm.OnPointerMoved();
        Assert.True(vm.ControlsVisible);

        _time.Advance(TimeSpan.FromSeconds(2));
        vm.OnPointerMoved();
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.True(vm.ControlsVisible);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(vm.ControlsVisible);
    }

    [Fact]
    public async Task PointerMovingShowsControlsAndLeavingHidesThem()
    {
        var vm = await Started();
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.False(vm.ControlsVisible);

        vm.OnPointerMoved();
        Assert.True(vm.ControlsVisible);
        vm.OnPointerExited();
        Assert.False(vm.ControlsVisible);
    }

    [Fact]
    public async Task ControlsStayWhilePausedOrMenuOpenOrPointerOverControls()
    {
        var vm = await Started();

        _player.SetPaused(true);
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.True(vm.ControlsVisible);
        _player.SetPaused(false);

        vm.IsMenuOpen = true;
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.True(vm.ControlsVisible);
        vm.IsMenuOpen = false;

        vm.IsPointerOverControls = true;
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.True(vm.ControlsVisible);

        vm.IsPointerOverControls = false;
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.False(vm.ControlsVisible);
    }

    [Fact]
    public async Task PointerLeavingWhilePausedOrMenuOpenKeepsControls()
    {
        var vm = await Started();
        _player.SetPaused(true);
        vm.OnPointerExited();
        Assert.True(vm.ControlsVisible);

        _player.SetPaused(false);
        vm.OnPointerMoved();
        vm.IsMenuOpen = true;
        vm.OnPointerExited();
        Assert.True(vm.ControlsVisible);
    }

    [Fact]
    public async Task PausingShowsControls()
    {
        var vm = await Started();
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.False(vm.ControlsVisible);

        vm.HandleKey(Key.Space, KeyModifiers.None);

        Assert.True(_player.State.IsPaused);
        Assert.True(vm.ControlsVisible);
    }

    [Fact]
    public async Task SkipLabelFollowsActiveSegment()
    {
        _server.Segments = _ =>
        [
            new SkipSegment(SegmentKind.Intro, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3)),
            new SkipSegment(SegmentKind.Outro, TimeSpan.FromMinutes(22), TimeSpan.FromMinutes(24)),
        ];
        var vm = await Started();

        Emit(s => s with { Position = TimeSpan.FromMinutes(2), Duration = TimeSpan.FromMinutes(24) });
        Assert.Equal("Skip intro", vm.SkipLabel);
        Emit(s => s with { Position = TimeSpan.FromMinutes(10) });
        Assert.Null(vm.SkipLabel);
        Emit(s => s with { Position = TimeSpan.FromMinutes(23) });
        Assert.Equal("Skip credits", vm.SkipLabel);

        vm.SkipCommand.Execute(null);
        Assert.Equal([TimeSpan.FromMinutes(24)], _player.Seeks);
    }

    [Fact]
    public async Task EnterSkipsTheSegmentThenPlaysWhatsNext()
    {
        _server.Segments = _ => [new SkipSegment(SegmentKind.Outro, TimeSpan.FromMinutes(22), TimeSpan.FromMinutes(24))];
        var vm = await Started();
        Emit(s => s with { Position = TimeSpan.FromMinutes(10), Duration = TimeSpan.FromMinutes(24) });
        Assert.False(vm.HandleKey(Key.Enter, KeyModifiers.None)); // nothing to skip: not the player's key

        Emit(s => s with { Position = TimeSpan.FromMinutes(23) });
        vm.IsMenuOpen = true;
        Assert.False(vm.HandleKey(Key.Enter, KeyModifiers.None)); // the menu's
        vm.IsMenuOpen = false;
        Assert.True(vm.HandleKey(Key.Enter, KeyModifiers.None));
        Assert.Equal([TimeSpan.FromMinutes(24)], _player.Seeks);

        Emit(s => s with { Position = TimeSpan.FromMinutes(24) });
        _player.RaiseEnded();
        vm.HandleKey(Key.Enter, KeyModifiers.None); // still held from the skip
        Assert.NotNull(vm.UpNextTitle);

        vm.HandleKeyUp(Key.Enter);
        vm.HandleKey(Key.Enter, KeyModifiers.None);
        await vm.PlayNextNowCommand.ExecutionTask!;
        Assert.Equal("ep2", vm.CurrentItem.Id);
    }

    [Fact]
    public async Task SeekButtonsUseConfiguredStep()
    {
        await _settings.SaveAsync(AppSettings.Default with { SeekStepSeconds = 30 }, CancellationToken.None);
        var vm = await Started();

        vm.SeekBackCommand.Execute(null);
        vm.SeekForwardCommand.Execute(null);
        vm.HandleKey(Key.Right, KeyModifiers.None);
        vm.HandleKey(Key.Right, KeyModifiers.None); // held: goes on seeking

        Assert.Equal([-30, 30, 30, 30], _player.SeeksBy.Select(s => s.TotalSeconds));
        Assert.Equal("30", vm.SeekStepLabel);
    }

    [Fact]
    public async Task SeekToFractionSeeksIntoDuration()
    {
        var vm = await Started();
        Emit(s => s with { Duration = TimeSpan.FromMinutes(20) });

        vm.SeekToCommand.Execute(0.25);

        Assert.Equal([TimeSpan.FromMinutes(5)], _player.Seeks);
    }

    [Theory]
    [InlineData(98, Key.Up, 100)] // onto the grid
    [InlineData(98, Key.Down, 95)]
    [InlineData(100, Key.Up, 105)] // past 100: boost
    [InlineData(105, Key.Down, 100)]
    [InlineData(145, Key.Up, 150)]
    public async Task VolumeKeysStepByFiveOntoTheGrid(int from, Key key, int expected)
    {
        var vm = await Started();
        Emit(s => s with { Volume = from });

        vm.HandleKey(key, KeyModifiers.None);

        Assert.Equal(expected, _player.State.Volume);
        Assert.Equal(expected, vm.Volume);
        Assert.Equal($"Volume {expected}%", vm.Notice);
    }

    [Fact]
    public async Task TurningTheVolumeUpUnmutes()
    {
        var vm = await Started();
        Emit(s => s with { Volume = 50 });
        vm.HandleKey(Key.M, KeyModifiers.None);
        Assert.Equal("Muted", vm.Notice);

        vm.HandleKey(Key.Down, KeyModifiers.None);
        Assert.True(_player.State.IsMuted);
        Assert.Equal("Volume 45% (muted)", vm.Notice);
        vm.HandleKey(Key.Up, KeyModifiers.None);
        Assert.False(_player.State.IsMuted);
        Assert.Equal("Volume 50%", vm.Notice);

        vm.ToggleMuteCommand.Execute(null);
        vm.Volume = 60; // the slider
        Assert.False(_player.State.IsMuted);
        Assert.Equal("Volume 60%", vm.Notice);
    }

    [Theory]
    [InlineData(Key.Right)]
    [InlineData(Key.D5)]
    [InlineData(Key.MediaPreviousTrack)]
    public async Task ASeekKeyShowsThePositionWhileTheControlsAreHidden(Key key)
    {
        var vm = await Started();
        vm.HandleKey(key, KeyModifiers.None);
        Assert.False(vm.IsSeekNoticeOpen); // the controls show it

        vm.HandleKeyUp(key);
        vm.OnPointerExited();
        vm.HandleKey(key, KeyModifiers.None);
        Assert.True(vm.IsSeekNoticeOpen);

        vm.HandleKey(Key.Up, KeyModifiers.None);
        Assert.False(vm.IsSeekNoticeOpen); // one notice at a time
        vm.HandleKey(Key.Right, KeyModifiers.None);
        Assert.Null(vm.Notice);
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.False(vm.IsSeekNoticeOpen);
    }

    [Fact]
    public async Task StartAppliesSavedVolume()
    {
        await _settings.SaveAsync(AppSettings.Default with { Volume = 40 }, CancellationToken.None);
        await Started();
        Assert.Equal(40, _player.State.Volume);
    }

    [Fact]
    public async Task EscClosesMenuThenLeavesFullscreenThenCloses()
    {
        var vm = await Started();
        var closed = 0;
        vm.Closed += () => closed++;
        vm.IsMenuOpen = true;
        vm.IsFullscreen = true;

        Assert.True(vm.HandleKey(Key.Escape, KeyModifiers.None));
        Assert.False(vm.IsMenuOpen);
        Assert.True(vm.IsFullscreen);

        vm.HandleKeyUp(Key.Escape);
        vm.HandleKey(Key.Escape, KeyModifiers.None);
        Assert.False(vm.IsFullscreen);
        vm.HandleKey(Key.Escape, KeyModifiers.None); // still held: doesn't go on to close the player
        Assert.Null(vm.PendingClose);
        Assert.Equal(0, closed);

        vm.HandleKeyUp(Key.Escape);
        vm.HandleKey(Key.Escape, KeyModifiers.None);
        await vm.CloseAsync();
        Assert.Equal(1, closed);
    }

    [Fact]
    public async Task FullscreenKeyAndCommandToggle()
    {
        var vm = await Started();
        vm.HandleKey(Key.F, KeyModifiers.None);
        vm.HandleKey(Key.F, KeyModifiers.None); // held: Windows repeats it
        Assert.True(vm.IsFullscreen);
        vm.ToggleFullscreenCommand.Execute(null);
        Assert.False(vm.IsFullscreen);
    }

    [Fact]
    public async Task PickingSubtitleGoesThroughSession()
    {
        var vm = await Started();
        Assert.Equal("Stylized", vm.Tracks.SelectedSubtitle?.Label);

        vm.Tracks.SelectedSubtitle = vm.Tracks.SubtitleOptions.Single(o => o.Subtitle == Basic);

        Assert.Equal(4, _player.SelectedSubtitle);
        Assert.Equal(new TrackPreference("jpn", SubtitleMode.Full, "eng", "Basic"), _memory.Get("series-1"));

        vm.Tracks.SelectedSubtitle = vm.Tracks.SubtitleOptions[0];
        Assert.Null(_player.SelectedSubtitle);
    }

    [Fact]
    public async Task EpisodeMenuGroupsBySeasonAndMarksCurrent()
    {
        var vm = await Started();

        Assert.Equal(["Season 1", "Season 2"], vm.EpisodeMenu.Select(g => g.Title));
        Assert.Equal(["S1 E1", "S1 E2"], vm.EpisodeMenu[0].Episodes.Select(e => e.Code));
        Assert.Equal(["Episode 1", "Episode 2"], vm.EpisodeMenu[0].Episodes.Select(e => e.Name));
        Assert.Equal([true, false], vm.EpisodeMenu.Select(g => g.IsExpanded));
        Assert.True(vm.EpisodeMenu[0].Episodes[0].IsCurrent);
        Assert.False(vm.EpisodeMenu[0].Episodes[1].IsCurrent);
    }

    [Fact]
    public async Task PlayingAnEpisodeFromTheMenuSwitches()
    {
        var vm = await Started();
        vm.IsMenuOpen = true;

        await vm.PlayEpisodeCommand.ExecuteAsync(S2E1);

        Assert.False(vm.IsMenuOpen);
        Assert.Equal("Show · S2 E1", vm.Title);
        Assert.True(vm.EpisodeMenu[1].Episodes[0].IsCurrent);
    }

    [Fact]
    public async Task UpNextLabelCountsDown()
    {
        var vm = await Started();
        Emit(s => s with { Position = TimeSpan.FromMinutes(24), Duration = TimeSpan.FromMinutes(24) });
        _player.RaiseEnded();

        Assert.Equal("S1 E2 · Episode 2", vm.UpNextTitle);
        Assert.Equal("Up next in 10", vm.UpNextLabel);
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal("Up next in 7", vm.UpNextLabel);

        vm.CancelUpNextCommand.Execute(null);
        Assert.Equal("Up next", vm.UpNextLabel);
    }

    [Fact]
    public async Task UpNextNamesTheShowWhenItIsAnother()
    {
        var other = Ep("other", 1, 1) with { SeriesId = "series-2", SeriesName = "Other Show", Name = "Pilot" };
        var vm = Vm(E1, queue: PlayQueue.Of([E1, other], shuffle: false));
        await vm.StartAsync(_player);

        Emit(s => s with { Position = TimeSpan.FromMinutes(24), Duration = TimeSpan.FromMinutes(24) });
        _player.RaiseEnded();

        Assert.Equal("Other Show · S1 E1 · Pilot", vm.UpNextTitle);
    }

    [Fact]
    public async Task MarksIgnoreSubSecondDurationChanges()
    {
        var vm = await Started();
        Emit(s => s with { Duration = TimeSpan.FromMinutes(24) });
        var marks = vm.Marks;

        Emit(s => s with { Duration = TimeSpan.FromMinutes(24) + TimeSpan.FromMilliseconds(400) });
        Assert.Same(marks, vm.Marks);

        Emit(s => s with { Duration = TimeSpan.FromMinutes(25) });
        Assert.NotSame(marks, vm.Marks);
    }

    [Fact]
    public async Task EpisodeMenuIsNotRebuiltOnCountdownTicks()
    {
        var vm = await Started();
        Emit(s => s with { Position = TimeSpan.FromMinutes(24), Duration = TimeSpan.FromMinutes(24) });
        _player.RaiseEnded();
        var menu = vm.EpisodeMenu;
        var marks = vm.Marks;

        _time.Advance(TimeSpan.FromSeconds(3));

        Assert.Equal("Up next in 7", vm.UpNextLabel);
        Assert.Same(menu, vm.EpisodeMenu);
        Assert.Same(marks, vm.Marks);
    }

    [Fact]
    public async Task CloseSavesVolumeAndDisposesPlayerOnce()
    {
        var vm = await Started();
        Emit(s => s with { Volume = 55 });

        await vm.CloseAsync();
        await vm.CloseAsync();

        Assert.Equal(1, _player.DisposeCount);
        Assert.Equal(55, _settings.Load().Volume);
        Assert.Contains(_server.Calls, c => c.StartsWith(nameof(IMediaServer.ReportPlaybackStoppedAsync), StringComparison.Ordinal));
    }

    /// <summary>A slow server must not keep the video playing, or the player on screen. Quitting still waits for the
    /// report: <see cref="PlayerViewModel.CloseAsync"/> ends after it.</summary>
    [Fact]
    public async Task ClosingDoesNotWaitForASlowServerToStopTheVideo()
    {
        var vm = await Started();
        var answer = new TaskCompletionSource();
        _server.BeforeCall = (member, _) => member == nameof(IMediaServer.ReportPlaybackStoppedAsync) ? answer.Task : Task.CompletedTask;
        var closed = 0;
        vm.Closed += () => closed++;

        var close = vm.CloseAsync();
        await Wait.Until(() => closed == 1, "the player to close");

        Assert.Equal(1, _player.DisposeCount);
        Assert.False(vm.StopReported.IsCompleted);
        Assert.False(close.IsCompleted);
        answer.SetResult();
        await close.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(vm.StopReported.IsCompleted);
    }

    [Fact]
    public async Task SessionFinishedRaisesClosed()
    {
        var vm = await Started(Movie());
        var closed = 0;
        vm.Closed += () => closed++;

        _player.RaiseEnded();
        await vm.PendingClose!;

        Assert.Equal(1, closed);
        Assert.Equal(1, _player.DisposeCount);
    }

    [Fact]
    public async Task LoadFailureClosesWithMessage()
    {
        _player.LoadBehaviour = _ => throw new PlayerException("Couldn't open the stream: loading failed");
        var vm = Vm();
        string? failure = null;
        var closed = 0;
        vm.Failed += m => failure = m;
        vm.Closed += () => closed++;

        await vm.StartAsync(_player);

        Assert.Equal("Couldn't open the stream: loading failed", failure);
        Assert.Equal(1, closed);
        Assert.Equal(1, _player.DisposeCount);
    }

    [Fact]
    public async Task CloseDuringFirstLoadIsQuiet()
    {
        var loaded = new TaskCompletionSource();
        _player.LoadBehaviour = _ => loaded.Task;
        var vm = Vm();
        string? failure = null;
        var closed = 0;
        vm.Failed += m => failure = m;
        vm.Closed += () => closed++;

        var start = vm.StartAsync(_player);
        await vm.CloseAsync();
        loaded.SetCanceled();
        await start;

        Assert.Null(failure);
        Assert.Equal(1, closed);
        Assert.Equal(1, _player.DisposeCount);
    }

    [Fact]
    public async Task CloseSurvivesUnwritableSettings()
    {
        var vm = await Started();
        Emit(s => s with { Volume = 55 });
        Directory.CreateDirectory(Path.Combine(_dir.Path, "settings.json")); // can't be replaced by a file
        var closed = 0;
        vm.Closed += () => closed++;

        await vm.CloseAsync();

        Assert.Equal(1, closed);
        Assert.Equal(1, _player.DisposeCount);
    }

    [Fact]
    public async Task SubtitleDelayStepsAndShowsNotice()
    {
        var vm = await Started();

        vm.HandleKey(Key.X, KeyModifiers.None);
        vm.HandleKey(Key.X, KeyModifiers.None);
        Assert.Equal(TimeSpan.FromMilliseconds(200), _player.SubtitleDelay);
        Assert.Equal("Subtitle delay +200 ms", vm.Notice);

        vm.HandleKey(Key.Z, KeyModifiers.None);
        vm.HandleKey(Key.Z, KeyModifiers.None);
        Assert.Equal("Subtitle delay 0 ms", vm.Notice);
        vm.HandleKey(Key.Z, KeyModifiers.None);
        Assert.Equal(TimeSpan.FromMilliseconds(-100), _player.SubtitleDelay);
        Assert.Equal("Subtitle delay −100 ms", vm.Notice);

        vm.SubtitleDelay.DownCommand.Execute(null); // the menu carries on from the keys
        Assert.Equal(TimeSpan.FromMilliseconds(-200), _player.SubtitleDelay);
        Assert.Equal("−200 ms", vm.SubtitleDelay.Value);
        vm.SubtitleDelay.ResetCommand.Execute(null);
        Assert.Equal(TimeSpan.Zero, _player.SubtitleDelay);
        Assert.Equal("0 ms", vm.SubtitleDelay.Value);
    }

    [Fact]
    public async Task TheSubtitleSizeChangesAtOnceAndIsSavedOnClose()
    {
        await _settings.SaveAsync(AppSettings.Default with { SubtitleScale = 1.8 }, CancellationToken.None);
        var vm = await Started();
        Assert.Equal("180%", vm.SubtitleSize.Value);

        for (var i = 0; i < 3; i++) vm.SubtitleSize.UpCommand.Execute(null);
        Assert.Equal(2.0, _player.SubtitleScale); // the end of the range in Settings
        Assert.Equal("200%", vm.SubtitleSize.Value);
        vm.SubtitleSize.ResetCommand.Execute(null);
        vm.SubtitleSize.DownCommand.Execute(null);
        Assert.Equal(0.9, _player.SubtitleScale);

        await vm.CloseAsync();
        Assert.Equal(0.9, _settings.Load().SubtitleScale);
    }

    [Fact]
    public async Task ASubtitleSizeSetElsewhereIsKeptWhenThePlayerDidNotChangeIt()
    {
        var vm = await Started();
        vm.HandleKey(Key.N, KeyModifiers.None); // something to save
        await _settings.UpdateAsync(s => s with { SubtitleScale = 1.5 }, CancellationToken.None);

        await vm.CloseAsync();

        Assert.Equal(1.5, _settings.Load().SubtitleScale);
    }

    [Fact]
    public async Task AudioDelayUsesControl()
    {
        var vm = await Started();

        vm.HandleKey(Key.Z, KeyModifiers.Control);

        Assert.Equal(TimeSpan.FromMilliseconds(-100), _player.AudioDelay);
        Assert.Equal(TimeSpan.Zero, _player.SubtitleDelay);
        Assert.Equal("Audio delay −100 ms", vm.Notice);

        vm.AudioDelay.UpCommand.Execute(null);
        vm.AudioDelay.UpCommand.Execute(null);
        Assert.Equal(TimeSpan.FromMilliseconds(100), _player.AudioDelay);
        Assert.Equal("+100 ms", vm.AudioDelay.Value);
    }

    [Fact]
    public async Task NoticeFadesAfterAboutOneAndAHalfSeconds()
    {
        var vm = await Started();
        vm.HandleKey(Key.X, KeyModifiers.None);

        _time.Advance(TimeSpan.FromMilliseconds(1400));
        Assert.NotNull(vm.Notice);
        vm.HandleKey(Key.X, KeyModifiers.None); // a repeat press restarts the fade
        _time.Advance(TimeSpan.FromMilliseconds(1400));
        Assert.Equal("Subtitle delay +200 ms", vm.Notice);
        _time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Null(vm.Notice);
    }

    [Fact]
    public async Task DelaysResetOnNextEpisode()
    {
        var vm = await Started();
        vm.HandleKey(Key.X, KeyModifiers.None);
        vm.HandleKey(Key.X, KeyModifiers.Control);
        Emit(s => s with { Position = TimeSpan.FromMinutes(24), Duration = TimeSpan.FromMinutes(24) });
        _player.RaiseEnded();
        _time.Advance(TimeSpan.FromSeconds(10)); // autoplay countdown
        Assert.Equal(2, _player.Loads.Count);
        Assert.Equal(("0 ms", "0 ms"), (vm.SubtitleDelay.Value, vm.AudioDelay.Value));

        vm.HandleKey(Key.X, KeyModifiers.None);
        vm.HandleKey(Key.X, KeyModifiers.Control);

        Assert.Equal(TimeSpan.FromMilliseconds(100), _player.SubtitleDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(100), _player.AudioDelay);
    }

    private sealed class RecordingKeepAwake : IKeepAwake
    {
        public List<bool> Calls { get; } = [];
        public bool? Last => Calls.Count == 0 ? null : Calls[^1];
        public void Set(bool awake) => Calls.Add(awake);
    }

    private PlayerViewModel Vm(RecordingKeepAwake keepAwake, MediaItem? item = null)
    {
        item ??= E1;
        var request = new PlayRequest(item, Source(item.Id), new TrackSelection(1, 3), TimeSpan.Zero);
        return new PlayerViewModel(
            request,
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, _memory, () => AppSettings.Default.DefaultTracks),
                _memory, _settings.Load, _time, a => a()),
            _settings, _time, a => a())
        {
            KeepAwake = keepAwake,
        };
    }

    [Fact]
    public async Task KeptAwakeOnlyWhilePlaying()
    {
        var awake = new RecordingKeepAwake();
        var load = new TaskCompletionSource();
        _player.LoadBehaviour = _ => load.Task;
        var vm = Vm(awake);

        var start = vm.StartAsync(_player);
        Emit(s => s with { IsPaused = false });
        Assert.DoesNotContain(true, awake.Calls); // still loading

        load.SetResult();
        await start;
        Assert.True(awake.Last);

        Emit(s => s with { IsPaused = true });
        Assert.False(awake.Last);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeepAwakeIsReleasedOnCloseAndWhenTheFileFails(bool fails)
    {
        var awake = new RecordingKeepAwake();
        var vm = Vm(awake);
        await vm.StartAsync(_player);
        Emit(s => s with { IsPaused = false });
        Assert.True(awake.Last);

        if (fails)
        {
            _player.RaiseFailed("The stream stopped.");
            await vm.PendingClose!;
        }
        else await vm.CloseAsync();

        Assert.False(awake.Last);
    }

    private sealed class NoFrames : Matinee.App.Playback.IFrameSource
    {
        public Task OpenAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<Core.Trickplay.VideoFrame> GetAsync(TimeSpan position, CancellationToken ct) =>
            Wait.Forever(ct).ContinueWith<Core.Trickplay.VideoFrame>(_ => throw new OperationCanceledException(ct), ct);
        public bool Disposed { get; private set; }
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private (PlayerViewModel Vm, List<(PlayRequest Request, NoFrames Source)> Made) WithPreviews()
    {
        var made = new List<(PlayRequest, NoFrames)>();
        var request = new PlayRequest(E1, Source(E1.Id), new TrackSelection(1, 3), TimeSpan.Zero);
        var vm = new PlayerViewModel(
            request,
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, _memory, () => AppSettings.Default.DefaultTracks),
                _memory, _settings.Load, _time, a => a()),
            _settings, _time, a => a())
        {
            TrickplayFactory = (r, player) =>
            {
                var source = new NoFrames();
                made.Add((r, source));
                return new Matinee.App.Playback.TrickplayService(source, Slots(r), player, a => a(), fill: false);
            },
        };
        return (vm, made);
    }

    [Fact]
    public async Task PreviewsStartWithPlaybackAndStopOnClose()
    {
        var (vm, made) = WithPreviews();

        await vm.StartAsync(_player);
        Assert.Single(made);

        await vm.CloseAsync();
        Assert.True(made[0].Source.Disposed);
    }

    [Fact]
    public async Task SettingOffMeansNoService()
    {
        await _settings.SaveAsync(AppSettings.Default with { SeekBarPreviews = false }, CancellationToken.None);
        var (vm, made) = WithPreviews();

        await vm.StartAsync(_player);

        Assert.Empty(made);
    }

    [Fact]
    public async Task NextEpisodeGetsItsOwnPreviews()
    {
        var (vm, made) = WithPreviews();
        await vm.StartAsync(_player);
        Emit(s => s with { Position = TimeSpan.FromMinutes(24), Duration = TimeSpan.FromMinutes(24) });
        _player.RaiseEnded();
        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(["ep1", "ep2"], made.Select(m => m.Request.Item.Id));
        Assert.True(made[0].Source.Disposed);
    }

    [Fact]
    public async Task PreviewTimeFollowsHover()
    {
        var (vm, _) = WithPreviews();
        await vm.StartAsync(_player);

        vm.OnSeekHover(0.5);
        Assert.True(vm.PreviewVisible);
        Assert.Equal("12:00", vm.PreviewTime); // half of 24 minutes
        Assert.Equal(0.5, vm.PreviewFraction);
        Assert.Null(vm.Preview); // nothing made yet: only the time shows

        vm.OnSeekHover(null);
        Assert.False(vm.PreviewVisible);
    }

    [Fact]
    public async Task HoverShowsTimeEvenWithPreviewsOff()
    {
        await _settings.SaveAsync(AppSettings.Default with { SeekBarPreviews = false }, CancellationToken.None);
        var vm = await Started();

        vm.OnSeekHover(0.25);

        Assert.True(vm.PreviewVisible);
        Assert.Equal("6:00", vm.PreviewTime);
    }

    [Fact]
    public async Task PreviewsWaitUntilTheVideoPlays()
    {
        var load = new TaskCompletionSource();
        _player.LoadBehaviour = _ => load.Task;
        var (vm, made) = WithPreviews();

        var start = vm.StartAsync(_player);
        Emit(s => s with { IsPaused = false, IsBuffering = true });
        Assert.Empty(made); // still loading: the video's own startup comes first

        load.SetResult();
        await start;
        Assert.Empty(made); // loaded and unpaused, but stalled

        Emit(s => s with { IsBuffering = false });
        Assert.Single(made);
        Emit(s => s with { Position = TimeSpan.FromSeconds(5) });
        Assert.Single(made);
    }

    private sealed class StuckSource : Matinee.App.Playback.IFrameSource
    {
        public Task OpenAsync(CancellationToken ct) => Task.CompletedTask;
        public Task<Core.Trickplay.VideoFrame> GetAsync(TimeSpan position, CancellationToken ct) =>
            new TaskCompletionSource<Core.Trickplay.VideoFrame>().Task; // a download that never ends, ignoring ct
        public ValueTask DisposeAsync() => new(new TaskCompletionSource().Task); // never finishes either
    }

    [Fact]
    public async Task ClosingDoesNotWaitForPreviews()
    {
        var request = new PlayRequest(E1, Source(E1.Id), new TrackSelection(1, 3), TimeSpan.Zero);
        var vm = new PlayerViewModel(
            request,
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, _memory, () => AppSettings.Default.DefaultTracks),
                _memory, _settings.Load, _time, a => a()),
            _settings, _time, a => a())
        {
            TrickplayFactory = (r, player) =>
                new Matinee.App.Playback.TrickplayService(new StuckSource(), Slots(r), player, a => a()),
        };
        await vm.StartAsync(_player);
        Emit(s => s with { IsPaused = false, BufferedAhead = TimeSpan.FromMinutes(1) });

        await vm.CloseAsync().WaitAsync(Wait.DefaultTimeout);

        Assert.Equal(1, _player.DisposeCount);
    }

    private sealed class FakeImage(byte slot = 0) : Avalonia.Media.IImage, IDisposable
    {
        public byte Slot { get; } = slot;
        public bool Disposed { get; private set; }
        public Avalonia.Size Size => new(4, 2);
        public void Draw(Avalonia.Media.DrawingContext context, Avalonia.Rect sourceRect, Avalonia.Rect destRect) { }
        public void Dispose() => Disposed = true;
    }

    private static Core.Trickplay.PreviewSlots Slots(PlayRequest request) => new(request.Source.Duration, TimeSpan.FromSeconds(10));

    // ---- Fixed-slot previews: what the hover shows ----

    private static readonly Core.Trickplay.PreviewSlots Episode = new(TimeSpan.FromMinutes(24), TimeSpan.FromSeconds(10));

    /// <summary>Grabs that wait until the test completes them.</summary>
    private sealed class HeldFrames : Matinee.App.Playback.IFrameSource
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<TimeSpan, TaskCompletionSource<Core.Trickplay.VideoFrame>> _pending = new();
        public Task OpenAsync(CancellationToken ct) => Task.CompletedTask;

        public Task<Core.Trickplay.VideoFrame> GetAsync(TimeSpan position, CancellationToken ct)
        {
            var tcs = _pending.GetOrAdd(position, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
            ct.Register(() => tcs.TrySetCanceled(ct));
            return tcs.Task;
        }

        public bool Requested(int slot) => _pending.ContainsKey(Episode.Middle(slot));

        public void Complete(int slot) =>
            _pending[Episode.Middle(slot)].TrySetResult(new Core.Trickplay.VideoFrame(Episode.Middle(slot), 4, 2, 16, new byte[32]));

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class SavedSlots(Dictionary<int, byte[]> saved) : Matinee.App.Playback.IPreviewStore
    {
        public IReadOnlyDictionary<int, byte[]> Load() => saved;
        public void Save(int slot, byte[] jpeg) { }
    }

    private sealed record SlotPreviews(PlayerViewModel Vm, HeldFrames Source, List<FakeImage> Images)
    {
        public Matinee.App.Playback.TrickplayService? Service { get; set; }
    }

    /// <summary>A player whose previews use <see cref="Episode"/> slots, no background fill, the given saved slots,
    /// and images tagged with their slot.</summary>
    private async Task<SlotPreviews> WithSlots(params int[] saved)
    {
        var images = new List<FakeImage>();
        var source = new HeldFrames();
        var request = new PlayRequest(E1, Source(E1.Id), new TrackSelection(1, 3), TimeSpan.Zero);
        SlotPreviews? made = null;
        var vm = new PlayerViewModel(
            request,
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, _memory, () => AppSettings.Default.DefaultTracks),
                _memory, _settings.Load, _time, a => a()),
            _settings, _time, a => a())
        {
            TrickplayFactory = (r, player) => made!.Service = new Matinee.App.Playback.TrickplayService(source, Episode, player, a => a(),
                new SavedSlots(saved.ToDictionary(i => i, i => new[] { (byte)i })),
                encode: f => [(byte)Episode.IndexOf(f.Position)], fill: false),
            JpegToImage = bytes =>
            {
                var image = new FakeImage(bytes[0]);
                lock (images) images.Add(image);
                return image;
            },
        };
        made = new SlotPreviews(vm, source, images);
        await vm.StartAsync(_player);
        Emit(s => s with { IsPaused = false });
        if (saved.Length > 0) await Wait.Until(() => saved.All(slot => made.Service?.ImageFor(slot) is not null), "the saved slots");
        return made;
    }


    private static double FractionOf(int slot, double within = 0.5) => (slot + within) / Episode.Count;

    [Fact]
    public async Task HoverShowsTheSlotsSavedImageAtOnce()
    {
        var p = await WithSlots(72);

        p.Vm.OnSeekHover(FractionOf(72));

        Assert.Equal(72, Assert.IsType<FakeImage>(p.Vm.Preview).Slot);
    }

    [Fact]
    public async Task HoverOnAMissingSlotShowsTimeThenTheImage()
    {
        var p = await WithSlots();

        p.Vm.OnSeekHover(0.5);
        Assert.Null(p.Vm.Preview);
        Assert.Equal("12:00", p.Vm.PreviewTime);

        await Wait.Until(() => p.Source.Requested(72), "the hover grab");
        p.Source.Complete(72);
        await Wait.Until(() => p.Vm.Preview is not null, "the thumbnail");
        Assert.Equal(72, Assert.IsType<FakeImage>(p.Vm.Preview).Slot);
    }

    [Fact]
    public async Task ImageNeverChangesWithinASlot()
    {
        var p = await WithSlots();
        p.Vm.OnSeekHover(FractionOf(72, 0.1));
        await Wait.Until(() => p.Source.Requested(72), "the hover grab");
        p.Source.Complete(72);
        await Wait.Until(() => p.Vm.Preview is not null, "the thumbnail");
        var shown = p.Vm.Preview;

        p.Vm.OnSeekHover(FractionOf(72, 0.9)); // still slot 72
        await Wait.Until(() => p.Source.Requested(71), "a neighbour grab");
        p.Source.Complete(71);
        await Wait.Until(() => p.Source.Requested(73), "the other neighbour");
        p.Source.Complete(73);
        await Wait.Until(() => p.Service!.ImageFor(73) is not null, "the neighbours made");

        Assert.Same(shown, p.Vm.Preview);
        Assert.Single(p.Images, i => i.Slot == 72);
    }

    [Fact]
    public async Task MovingToAnotherSlotSwapsAndFreesTheOldImage()
    {
        var p = await WithSlots(72, 80);

        p.Vm.OnSeekHover(FractionOf(72));
        var first = Assert.IsType<FakeImage>(p.Vm.Preview);
        p.Vm.OnSeekHover(FractionOf(80));

        Assert.Equal(80, Assert.IsType<FakeImage>(p.Vm.Preview).Slot);
        Assert.True(first.Disposed);
    }

    [Fact]
    public async Task ReadyEventForAnotherSlotChangesNothing()
    {
        var p = await WithSlots();
        p.Vm.OnSeekHover(FractionOf(73));
        await Wait.Until(() => p.Source.Requested(73), "the first hover's grab");

        p.Vm.OnSeekHover(FractionOf(72)); // the pointer moves on while 73 is being made
        p.Source.Complete(73);
        await Wait.Until(() => p.Service!.ImageFor(73) is not null, "slot 73 made");

        Assert.Null(p.Vm.Preview);
    }
}
