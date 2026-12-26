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

    [Theory]
    [InlineData(120, Key.PageDown, 300, "Part A")]
    [InlineData(480, Key.PageDown, 720, "Chapter 3")] // it has no name
    [InlineData(1200, Key.PageDown, null, null)] // after the last
    [InlineData(360, Key.PageUp, 300, "Part A")] // well into a chapter: restarts it
    [InlineData(722, Key.PageUp, 300, "Part A")] // near its start: the one before
    public async Task ChapterKeysJumpFromThePosition(int fromSeconds, Key key, int? toSeconds, string? notice)
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromSeconds(fromSeconds));

        vm.HandleKey(key, KeyModifiers.None);

        Assert.Equal(toSeconds is { } to ? [TimeSpan.FromSeconds(to)] : [], _player.Seeks);
        Assert.Equal(notice, vm.Notice);
    }

    [Theory]
    [InlineData(2, Key.PageDown, 5, 12)]
    [InlineData(14, Key.PageUp, 12, 5)] // the first restarts "Chapter 3"
    public async Task AChapterKeyTwiceBeforeTheSeekLandsStepsOn(int from, Key key, int first, int second)
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(from));

        vm.HandleKey(key, KeyModifiers.None);
        At(TimeSpan.FromMinutes(from)); // mpv still reports the old position
        vm.HandleKey(key, KeyModifiers.None);

        Assert.Equal([TimeSpan.FromMinutes(first), TimeSpan.FromMinutes(second)], _player.Seeks);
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
        var one = await Started(Source("ep1", [new Chapter("Only", TimeSpan.Zero)]));
        one.OnSeekHover(0.5);
        Assert.Equal((false, 0, null), (one.HasChapters, one.ChapterMenu.Count, one.PreviewChapter));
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

    private static string? CurrentChapter(PlayerViewModel vm) => vm.ChapterMenu.SingleOrDefault(c => c.IsCurrent)?.Name;

    [Fact]
    public async Task TheChapterMenuListsNamesAndTimesInOrder()
    {
        var vm = await Started(Source("ep1", [Chapters[2], Chapters[0], Chapters[1]]));

        Assert.Equal([("Prologue", "0:00"), ("Part A", "5:00"), ("Chapter 3", "12:00")], vm.ChapterMenu.Select(c => (c.Name, c.Time)));
    }

    [Fact]
    public async Task ThePickedChapterIsCurrentBeforeTheSeekLands()
    {
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(6));
        Assert.Equal("Part A", CurrentChapter(vm));

        vm.GoToChapterCommand.Execute(vm.ChapterMenu[1]); // the current one: back to its start
        vm.GoToChapterCommand.Execute(vm.ChapterMenu[2]);

        Assert.Equal([TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(12)], _player.Seeks);
        Assert.Equal(("Chapter 3", "Chapter 3"), (vm.Notice, CurrentChapter(vm)));
        At(TimeSpan.FromMinutes(6)); // mpv still reports the old position
        Assert.Equal("Chapter 3", CurrentChapter(vm));
        At(TimeSpan.FromMinutes(12) - TimeSpan.FromMilliseconds(5)); // it can land on the frame just before
        Assert.Equal("Chapter 3", CurrentChapter(vm));
    }

    [Fact]
    public async Task NoChapterIsNamedBeforeTheFirst()
    {
        var vm = await Started(Source("ep1", [new Chapter("Late", TimeSpan.FromMinutes(6)), new Chapter("Later", TimeSpan.FromMinutes(12))]));
        At(TimeSpan.FromMinutes(1));

        Assert.Null(CurrentChapter(vm));
        vm.OnSeekHover(0.1);
        Assert.Null(vm.PreviewChapter);
        vm.OnSeekHover(0.25); // right at its start
        Assert.Equal("Late", vm.PreviewChapter);
        vm.OnSeekHover(null);
        Assert.Null(vm.PreviewChapter);
    }

    /// <summary>A jump that hasn't landed belongs to the video it was made in, and so does the name in the preview.</summary>
    [Fact]
    public async Task AnotherVideoStartsWithItsOwnChapters()
    {
        var e2 = E1 with { Id = "ep2", EpisodeNumber = 2 };
        _server.Episodes = _ => [E1, e2];
        _server.Sources = id => Source(id, [new Chapter("First", TimeSpan.Zero), new Chapter("Second", TimeSpan.FromMinutes(10))]);
        var vm = await Started(Source("ep1", Chapters));
        vm.GoToChapterCommand.Execute(vm.ChapterMenu[2]);
        vm.OnSeekHover(0.75);
        string? whileLoading = null; // the player still has the old video's position
        _player.LoadBehaviour = _ =>
        {
            whileLoading = CurrentChapter(vm);
            return Task.CompletedTask;
        };

        await vm.PlayEpisodeCommand.ExecuteAsync(e2);
        At(TimeSpan.FromSeconds(1));

        Assert.Equal("First", whileLoading);
        Assert.Equal(["First", "Second"], vm.ChapterMenu.Select(c => c.Name));
        Assert.Equal(("First", "Second"), (CurrentChapter(vm), vm.PreviewChapter));
    }

    /// <summary>New rows would lose the open menu's focus.</summary>
    [Fact]
    public async Task TheSameChaptersKeepTheirRows()
    {
        var e2 = E1 with { Id = "ep2", EpisodeNumber = 2 };
        _server.Episodes = _ => [E1, e2];
        _server.Sources = id => Source(id, [.. Chapters]);
        var vm = await Started(Source("ep1", Chapters));
        var rows = vm.ChapterMenu;

        await vm.PlayEpisodeCommand.ExecuteAsync(e2);

        Assert.Equal("ep2", vm.CurrentItem.Id);
        Assert.Same(rows, vm.ChapterMenu);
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

        vm.HandleKeyUp(Key.S);
        vm.HandleKey(Key.S, KeyModifiers.None);
        Assert.Null(_player.SelectedSubtitle);
        Assert.Equal("Subtitles off", vm.Notice);
        Assert.Equal(SubtitleMode.Off, _memory.Get("series-1")?.SubtitleMode);

        vm.HandleKeyUp(Key.S);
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

        vm.HandleKeyUp(Key.A);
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
        Assert.Contains(new PlayerKeyHelp("?", "Show these keys"), vm.KeyHelp.SelectMany(c => c).SelectMany(g => g.Rows));

        vm.HandleKey(Key.OemQuestion, KeyModifiers.Shift);
        Assert.True(vm.IsKeyHelpOpen);
        vm.HandleKeyUp(Key.OemQuestion);
        vm.HandleKey(Key.OemQuestion, KeyModifiers.Shift);
        Assert.False(vm.IsKeyHelpOpen);

        vm.ToggleKeyHelpCommand.Execute(null);
        Assert.True(vm.IsKeyHelpOpen);
    }

    [Fact]
    public async Task EscapeClosesTheKeyHelpThenTheInfoCardThenThePlayer()
    {
        var vm = await Started();
        vm.ToggleInfoCommand.Execute(null);
        vm.ToggleKeyHelpCommand.Execute(null);

        vm.HandleKey(Key.Escape, KeyModifiers.None);
        Assert.False(vm.IsKeyHelpOpen);
        Assert.True(vm.Info.IsOpen);

        vm.HandleKeyUp(Key.Escape);
        vm.HandleKey(Key.Escape, KeyModifiers.None);
        Assert.False(vm.Info.IsOpen);
        Assert.Null(vm.PendingClose);

        vm.HandleKeyUp(Key.Escape);
        vm.HandleKey(Key.Escape, KeyModifiers.None);
        Assert.NotNull(vm.PendingClose);
        await vm.PendingClose;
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

    [Theory]
    [InlineData(null, 4.8)] // the seek bar
    [InlineData(Key.D2, 4.8)]
    [InlineData(Key.PageDown, 5)] // "Part A" starts inside the intro
    public async Task SeekingIntoTheIntroDoesNotAutoSkipIt(Key? key, double minutes)
    {
        await _settings.SaveAsync(AppSettings.Default with { AutoSkip = AutoSkipMode.Intro }, CancellationToken.None);
        _server.Segments = _ => [new SkipSegment(SegmentKind.Intro, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(6))];
        var vm = await Started(Source("ep1", Chapters));
        At(TimeSpan.FromMinutes(1));

        if (key is { } pressed) vm.HandleKey(pressed, KeyModifiers.None);
        else vm.SeekToCommand.Execute(0.2);
        At(TimeSpan.FromMinutes(1)); // the seek hasn't landed yet
        At(TimeSpan.FromMinutes(minutes));

        Assert.Equal([TimeSpan.FromMinutes(minutes)], _player.Seeks);
        Assert.Null(vm.AutoSkippedLabel);
        Assert.Equal("Skip intro", vm.SkipLabel);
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
        var shown = card.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToHashSet();
        Assert.All(vm.KeyHelp.SelectMany(c => c), g =>
        {
            Assert.Contains(g.Title, shown);
            Assert.All(g.Rows, r => Assert.True(shown.Contains(r.Keys) && shown.Contains(r.Action), r.Action));
        });

        overlay.MouseDown(new Avalonia.Point(640, 360), MouseButton.Left);
        overlay.MouseUp(new Avalonia.Point(640, 360), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.False(vm.IsKeyHelpOpen);
        Assert.False(card.IsVisible);
        overlay.AllowClose = true;
        overlay.Close();
    }
}
