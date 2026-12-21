using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Player;
using Matinee.App.Shortcuts;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>Issue #36: chapter keys, percent seek, track cycling, the key help and auto-skip, in the player view model.</summary>
public sealed class PlayerMoreControlsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeMediaServer _server = new();
    private readonly FakePlayer _player = new();
    private readonly FakeTimeProvider _time = new();
    private readonly TrackMemoryStore _memory;
    private readonly SettingsStore _settings;

    private static readonly AudioTrack Japanese = new(1, "jpn", null, true);
    private static readonly AudioTrack English = new(2, "eng", null, false);
    private static readonly SubtitleTrack Stylized = new(3, "eng", "Stylized", false, false, false, null, "Stylized");
    private static readonly SubtitleTrack Basic = new(4, "eng", "Basic", false, false, false, null, "Basic");

    private static readonly IReadOnlyList<Chapter> Chapters =
    [
        new("Prologue", TimeSpan.Zero),
        new("Part A", TimeSpan.FromMinutes(5)),
        new("", TimeSpan.FromMinutes(12)),
    ];

    private static readonly MediaItem E1 =
        new("ep1", "Episode 1", MediaItemKind.Episode, "series-1", "Show", 1, 1, TimeSpan.FromMinutes(24), null, false);

    public PlayerMoreControlsTests()
    {
        _memory = new TrackMemoryStore(_dir.Path);
        _settings = new SettingsStore(_dir.Path);
        _server.Sources = id => Source(id);
        _server.Episodes = _ => [E1];
    }

    public void Dispose()
    {
        _memory.Drain(); // a track pick is saved in the background
        _dir.Dispose();
    }

    private static PlaybackSource Source(string id, IReadOnlyList<Chapter>? chapters = null,
        IReadOnlyList<AudioTrack>? audio = null, IReadOnlyList<SubtitleTrack>? subtitles = null) => new(
        id, "ms", new Uri($"http://fake/Videos/{id}/stream?static=true"), new Dictionary<string, string>(), null,
        TimeSpan.FromMinutes(24), audio ?? [Japanese, English], subtitles ?? [Stylized, Basic], chapters ?? []);

    private async Task<PlayerViewModel> Started(PlaybackSource? source = null)
    {
        var request = new PlayRequest(E1, source ?? Source(E1.Id), new TrackSelection(1, 3), TimeSpan.Zero);
        var vm = new PlayerViewModel(
            request,
            p => new PlaybackSession(p, _server, new PlaybackPlanner(_server, _memory, () => AppSettings.Default.DefaultTracks),
                _memory, _settings.Load, _time, a => a()),
            _settings, _time, a => a());
        await vm.StartAsync(_player);
        return vm;
    }

    private void At(TimeSpan position) =>
        _player.Emit(_player.State with { Position = position, Duration = TimeSpan.FromMinutes(24) });

    // ---- Chapters ----

    [Fact]
    public async Task NextChapterJumpsToTheFollowingOne()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(2));

        vm.HandleKey(Key.PageDown, KeyModifiers.None);

        Assert.Equal([TimeSpan.FromMinutes(5)], _player.Seeks);
        Assert.Equal("Part A", vm.Notice);
    }

    [Fact]
    public async Task NextChapterTwiceBeforeTheSeekLandsStepsOn()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(2));

        vm.HandleKey(Key.PageDown, KeyModifiers.None);
        At(TimeSpan.FromMinutes(2)); // mpv still reports the old position
        vm.HandleKey(Key.PageDown, KeyModifiers.None);

        Assert.Equal([TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(12)], _player.Seeks);
    }

    [Fact]
    public async Task PreviousChapterTwiceBeforeTheSeekLandsStepsBack()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(14));

        vm.HandleKey(Key.PageUp, KeyModifiers.None); // restarts "Chapter 3" at 12:00
        At(TimeSpan.FromMinutes(14)); // mpv still reports the old position
        vm.HandleKey(Key.PageUp, KeyModifiers.None);

        Assert.Equal([TimeSpan.FromMinutes(12), TimeSpan.FromMinutes(5)], _player.Seeks);
    }

    [Fact]
    public async Task AChapterKeyAfterTheSeekLandedGoesFromThePosition()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(2));

        vm.HandleKey(Key.PageDown, KeyModifiers.None);
        At(TimeSpan.FromMinutes(5)); // landed
        At(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(4)); // and played on
        vm.HandleKey(Key.PageUp, KeyModifiers.None);

        Assert.Equal([TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5)], _player.Seeks); // restarts "Part A"
    }

    [Fact]
    public async Task AChapterKeyAfterAnotherSeekGoesFromThePosition()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(2));

        vm.HandleKey(Key.PageDown, KeyModifiers.None);
        vm.SeekToCommand.Execute(0.75); // 18:00
        At(TimeSpan.FromMinutes(2)); // neither has landed
        vm.HandleKey(Key.PageUp, KeyModifiers.None);

        Assert.Equal(TimeSpan.FromMinutes(12), _player.Seeks[^1]); // from 18:00, not from 5:00
    }

    [Fact]
    public async Task NextChapterAfterTheLastDoesNothing()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(20));

        vm.HandleKey(Key.PageDown, KeyModifiers.None);

        Assert.Empty(_player.Seeks);
    }

    [Fact]
    public async Task PreviousChapterRestartsTheCurrentOneWhenWellIntoIt()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(6));

        vm.HandleKey(Key.PageUp, KeyModifiers.None);

        Assert.Equal([TimeSpan.FromMinutes(5)], _player.Seeks);
        Assert.Equal("Part A", vm.Notice);
    }

    [Fact]
    public async Task PreviousChapterNearAChapterStartGoesToTheOneBefore()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(12) + TimeSpan.FromSeconds(2));

        vm.HandleKey(Key.PageUp, KeyModifiers.None);

        Assert.Equal([TimeSpan.FromMinutes(5)], _player.Seeks);
    }

    [Fact]
    public async Task UnnamedChapterIsNumbered()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(8));

        vm.HandleKey(Key.PageDown, KeyModifiers.None);

        Assert.Equal("Chapter 3", vm.Notice);
    }

    [Fact]
    public async Task ChapterKeysWithoutChaptersDoNothing()
    {
        var vm = await Started();
        At(TimeSpan.FromMinutes(8));

        Assert.True(vm.HandleKey(Key.PageDown, KeyModifiers.None));
        vm.HandleKey(Key.PageUp, KeyModifiers.None);

        Assert.Empty(_player.Seeks);
        Assert.False(vm.HasChapters);
    }

    [Fact]
    public async Task HasChaptersNeedsTwo()
    {
        Assert.True((await Started(Source("ep1", Chapters))).HasChapters);
        Assert.False((await Started(Source("ep1", [new Chapter("Only", TimeSpan.Zero)]))).HasChapters);
    }

    [Fact]
    public async Task ChapterButtonsUseTheSameCommands()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(2));

        vm.NextChapterCommand.Execute(null);
        vm.PreviousChapterCommand.Execute(null);

        Assert.Equal([TimeSpan.FromMinutes(5), TimeSpan.Zero], _player.Seeks);
    }

    // ---- Percent seek ----

    [Theory]
    [InlineData(Key.D0, 0)]
    [InlineData(Key.D5, 12)]
    [InlineData(Key.NumPad9, 21.6)]
    public async Task NumberKeysJumpThroughTheFile(Key key, double minutes)
    {
        var vm = await Started();
        At(TimeSpan.FromMinutes(3));

        vm.HandleKey(key, KeyModifiers.None);

        Assert.Equal([TimeSpan.FromMinutes(minutes)], _player.Seeks);
    }

    // ---- Track cycling ----

    [Fact]
    public async Task SCyclesSubtitlesThroughOffAndRemembersThePick()
    {
        var vm = await Started();
        Assert.Equal(Stylized, vm.Tracks.SelectedSubtitle?.Subtitle);

        vm.HandleKey(Key.S, KeyModifiers.None);
        Assert.Equal(4, _player.SelectedSubtitle);
        Assert.Equal($"Subtitles: {vm.Tracks.SelectedSubtitle!.Label}", vm.Notice);
        Assert.Equal(new TrackPreference("jpn", SubtitleMode.Full, "eng", "Basic"), _memory.Get("series-1"));

        vm.HandleKey(Key.S, KeyModifiers.None);
        Assert.Null(_player.SelectedSubtitle);
        Assert.Equal("Subtitles off", vm.Notice);
        Assert.Equal(SubtitleMode.Off, _memory.Get("series-1")?.SubtitleMode);

        vm.HandleKey(Key.S, KeyModifiers.None);
        Assert.Equal(3, _player.SelectedSubtitle);
    }

    [Fact]
    public async Task ACyclesAudioAndRemembersThePick()
    {
        var vm = await Started();

        vm.HandleKey(Key.A, KeyModifiers.None);
        Assert.Equal(2, _player.SelectedAudio);
        Assert.Equal($"Audio: {vm.Tracks.SelectedAudio!.Label}", vm.Notice);
        Assert.Equal("eng", _memory.Get("series-1")?.AudioLanguage);

        vm.HandleKey(Key.A, KeyModifiers.None);
        Assert.Equal(1, _player.SelectedAudio);
    }

    [Fact]
    public async Task NothingToCycleSaysSo()
    {
        var vm = await Started(Source("ep1", audio: [Japanese], subtitles: []));

        vm.HandleKey(Key.A, KeyModifiers.None);
        Assert.Equal("Only one audio track", vm.Notice);
        vm.HandleKey(Key.S, KeyModifiers.None);
        Assert.Equal("No subtitles", vm.Notice);
        Assert.Null(_memory.Get("series-1"));
    }

    // ---- Key help ----

    [Fact]
    public async Task QuestionMarkTogglesTheKeyHelp()
    {
        var vm = await Started();
        Assert.False(vm.IsKeyHelpOpen);
        Assert.Contains(new PlayerKeyHelp("?", "Show these keys"), vm.KeyHelp);

        vm.HandleKey(Key.OemQuestion, KeyModifiers.Shift);
        Assert.True(vm.IsKeyHelpOpen);
        vm.HandleKey(Key.OemQuestion, KeyModifiers.Shift);
        Assert.False(vm.IsKeyHelpOpen);

        vm.ToggleKeyHelpCommand.Execute(null);
        Assert.True(vm.IsKeyHelpOpen);
    }

    [Fact]
    public async Task EscapeClosesTheKeyHelpBeforeFullscreen()
    {
        var vm = await Started();
        vm.IsFullscreen = true;
        vm.ToggleKeyHelpCommand.Execute(null);

        vm.HandleKey(Key.Escape, KeyModifiers.None);
        Assert.False(vm.IsKeyHelpOpen);
        Assert.True(vm.IsFullscreen);

        vm.HandleKey(Key.Escape, KeyModifiers.None);
        Assert.False(vm.IsFullscreen);
        Assert.Null(vm.PendingClose);
    }

    [Fact]
    public async Task KeyHelpKeepsTheControlsUp()
    {
        var vm = await Started();
        vm.ToggleKeyHelpCommand.Execute(null);

        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.True(vm.ControlsVisible);
    }

    // ---- Auto-skip ----

    [Fact]
    public async Task AutoSkipShowsANoteWithUndo()
    {
        await _settings.SaveAsync(AppSettings.Default with { AutoSkip = AutoSkipMode.IntroAndCredits }, CancellationToken.None);
        _server.Segments = _ =>
        [
            new SkipSegment(SegmentKind.Intro, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3)),
            new SkipSegment(SegmentKind.Outro, TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(22)),
        ];
        var vm = await Started();

        At(TimeSpan.FromMinutes(1));
        Assert.Equal("Skipped intro", vm.AutoSkippedLabel);
        Assert.Null(vm.SkipLabel);

        vm.UndoAutoSkipCommand.Execute(null);
        Assert.Equal([TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(1)], _player.Seeks);
        Assert.Null(vm.AutoSkippedLabel);
        At(TimeSpan.FromMinutes(1));
        Assert.Equal("Skip intro", vm.SkipLabel);

        At(TimeSpan.FromMinutes(20));
        Assert.Equal("Skipped credits", vm.AutoSkippedLabel);
        _time.Advance(TimeSpan.FromSeconds(4.9));
        Assert.NotNull(vm.AutoSkippedLabel);
        _time.Advance(TimeSpan.FromSeconds(0.2));
        Assert.Null(vm.AutoSkippedLabel);
    }

    private async Task<PlayerViewModel> AutoSkippingIntro(PlaybackSource? source = null)
    {
        await _settings.SaveAsync(AppSettings.Default with { AutoSkip = AutoSkipMode.Intro }, CancellationToken.None);
        _server.Segments = _ => [new SkipSegment(SegmentKind.Intro, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(6))];
        var vm = await Started(source);
        At(TimeSpan.FromMinutes(1));
        return vm;
    }

    [Fact]
    public async Task SeekingIntoTheIntroWithTheSeekBarDoesNotAutoSkipIt()
    {
        var vm = await AutoSkippingIntro();

        vm.SeekToCommand.Execute(0.2); // 4:48
        At(TimeSpan.FromMinutes(1)); // the seek hasn't landed yet
        At(TimeSpan.FromMinutes(4.8));

        Assert.Equal([TimeSpan.FromMinutes(4.8)], _player.Seeks);
        Assert.Null(vm.AutoSkippedLabel);
        Assert.Equal("Skip intro", vm.SkipLabel);
    }

    [Fact]
    public async Task SeekingIntoTheIntroWithAPercentKeyDoesNotAutoSkipIt()
    {
        var vm = await AutoSkippingIntro();

        vm.HandleKey(Key.D2, KeyModifiers.None);
        At(TimeSpan.FromMinutes(4.8));

        Assert.Equal([TimeSpan.FromMinutes(4.8)], _player.Seeks);
        Assert.Null(vm.AutoSkippedLabel);
    }

    [Fact]
    public async Task SeekingIntoTheIntroWithAChapterKeyDoesNotAutoSkipIt()
    {
        var vm = await AutoSkippingIntro(Source("ep1", Chapters)); // "Part A" starts at 5:00, inside the intro

        vm.HandleKey(Key.PageDown, KeyModifiers.None);
        At(TimeSpan.FromMinutes(5));

        Assert.Equal([TimeSpan.FromMinutes(5)], _player.Seeks);
        Assert.Null(vm.AutoSkippedLabel);
    }

    [Fact]
    public async Task NoAutoSkipByDefault()
    {
        _server.Segments = _ => [new SkipSegment(SegmentKind.Intro, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3))];
        var vm = await Started();

        At(TimeSpan.FromMinutes(2));

        Assert.Null(vm.AutoSkippedLabel);
        Assert.Equal("Skip intro", vm.SkipLabel);
        Assert.Empty(_player.Seeks);
    }

    [AvaloniaFact]
    public async Task KeyHelpCardShowsEveryRowAndAClickClosesIt()
    {
        var vm = await Started();
        var overlay = new PlayerOverlayWindow { DataContext = vm, Width = 1280, Height = 720 };
        overlay.Show();
        vm.ToggleKeyHelpCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var card = overlay.GetVisualDescendants().OfType<KeyHelpView>().Single();
        Assert.True(card.IsVisible);
        var rows = card.GetVisualDescendants().OfType<ItemsControl>().Single().ItemsView.Count;
        Assert.Equal(vm.KeyHelp.Count, rows);

        overlay.MouseDown(new Avalonia.Point(640, 360), MouseButton.Left);
        overlay.MouseUp(new Avalonia.Point(640, 360), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.False(vm.IsKeyHelpOpen);
        Assert.False(card.IsVisible);
        overlay.AllowClose = true;
        overlay.Close();
    }
}
