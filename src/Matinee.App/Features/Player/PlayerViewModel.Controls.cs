using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Shortcuts;
using Matinee.App.Features.Details;
using Matinee.Core;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Player;

/// <summary>Issue #36: chapter navigation, percent seek, track cycling and the key help.</summary>
public sealed partial class PlayerViewModel
{
    /// <summary>Within this of a chapter's start, "previous chapter" goes to the one before (as mpv does).</summary>
    private static readonly TimeSpan ChapterRestartThreshold = TimeSpan.FromSeconds(3);

    /// <summary>A chapter must start this far past the position to count as "next" (a seek still landing).</summary>
    private static readonly TimeSpan ChapterAhead = TimeSpan.FromMilliseconds(500);

    /// <summary>A seek to a chapter can land this little before its start, and is in that chapter all the same.</summary>
    private static readonly TimeSpan ChapterLandsWithin = TimeSpan.FromMilliseconds(50);

    /// <summary>The file has two or more chapters: the chapter buttons show.</summary>
    [ObservableProperty] public partial bool HasChapters { get; private set; }

    /// <summary>The chapters by start time; none when there are fewer than two.</summary>
    [ObservableProperty] public partial IReadOnlyList<ChapterRow> ChapterMenu { get; private set; } = [];

    /// <summary>The chapter under the pointer on the seek bar, if there is one.</summary>
    [ObservableProperty] public partial string? PreviewChapter { get; private set; }

    /// <summary>The key map is shown over the video.</summary>
    [ObservableProperty] public partial bool IsKeyHelpOpen { get; set; }

    /// <summary>The shortcuts in use (the person's, with the keyboard layout's key names).</summary>
    public ShortcutService Shortcuts { get; }

    /// <summary>The key help's columns, from the shortcuts themselves.</summary>
    public IReadOnlyList<IReadOnlyList<PlayerKeyGroup>> KeyHelp => ShortcutHelp.Columns(Shortcuts);

    public string KeyHelpHint => Shortcuts.Set.KeysOf(ShortcutCatalog.Of(PlayerCommand.ShowKeyHelp)) is [var key, ..]
        ? $"Press {Shortcuts.Name(key)} or Esc, or click, to close."
        : "Press Esc, or click, to close.";

    private void OnShortcutsChanged()
    {
        OnPropertyChanged(nameof(KeyHelp));
        OnPropertyChanged(nameof(KeyHelpHint));
    }

    partial void OnIsKeyHelpOpenChanged(bool value)
    {
        if (value) ControlsVisible = true;
        else RestartHideTimer();
    }

    [RelayCommand]
    private void ToggleKeyHelp() => IsKeyHelpOpen = !IsKeyHelpOpen;

    private List<Chapter> OrderedChapters() => [.. Current.Source.Chapters.OrderBy(c => c.Start)];

    // ---- User seeks ----

    /// <summary>A reported position this close to a seek's target means the seek landed.</summary>
    private static readonly TimeSpan SeekLandedWithin = TimeSpan.FromSeconds(1);

    /// <summary>A seek that hasn't landed by then is taken as lost: the reported position counts again.</summary>
    private static readonly TimeSpan SeekLandsWithin = TimeSpan.FromSeconds(10);

    /// <summary>The last absolute seek the user asked for, until mpv reports the position there. The chapter keys go
    /// from it, so a second press before then steps on instead of targeting the same chapter again.</summary>
    private (TimeSpan Target, DateTimeOffset At)? _pendingSeek;

    /// <summary>Seek bar, percent and chapter keys: the session knows it was deliberate (no auto-skip where it lands).</summary>
    private void UserSeek(TimeSpan position)
    {
        if (_session is null || IsConnectionLost) return;
        _pendingSeek = (position, _time.GetUtcNow());
        _session.Seek(position);
        MarkCurrentChapter();
    }

    /// <summary>Where the chapter keys go from: a seek still landing, else the position.</summary>
    private TimeSpan ChapterPosition(Core.Playback.PlayerState state) =>
        _pendingSeek is { } seek && _time.GetUtcNow() - seek.At < SeekLandsWithin ? seek.Target : state.Position;

    private void TrackSeekLanding(Core.Playback.PlayerState state)
    {
        if (_pendingSeek is { } seek && (state.Position - seek.Target).Duration() <= SeekLandedWithin) _pendingSeek = null;
    }

    /// <summary>The start of the next chapter, if there's one after the position.</summary>
    [RelayCommand]
    private void NextChapter()
    {
        if (_player is not { } p) return;
        var chapters = OrderedChapters();
        var position = ChapterPosition(p.State);
        var index = chapters.FindIndex(c => c.Start > position + ChapterAhead);
        if (index >= 0) GoToChapter(chapters, index);
    }

    /// <summary>The start of this chapter, or of the one before when near this one's start.</summary>
    [RelayCommand]
    private void PreviousChapter()
    {
        if (_player is not { } p) return;
        var chapters = OrderedChapters();
        if (chapters.Count == 0) return;
        var position = ChapterPosition(p.State);
        var current = chapters.FindLastIndex(c => c.Start <= position);
        if (current >= 0 && position - chapters[current].Start > ChapterRestartThreshold) GoToChapter(chapters, current);
        else if (current > 0) GoToChapter(chapters, current - 1);
        else UserSeek(TimeSpan.Zero);
    }

    [RelayCommand]
    private void GoToChapter(ChapterRow chapter) => GoToChapter(chapter.Start, chapter.Name);

    private void GoToChapter(List<Chapter> chapters, int index) => GoToChapter(chapters[index].Start, ChapterRow.NameOf(chapters, index));

    private void GoToChapter(TimeSpan start, string name)
    {
        if (IsConnectionLost) return;
        UserSeek(start);
        ShowNotice(name);
    }

    private IReadOnlyList<Chapter> _chapterMenuBuiltFrom = [];

    private void ShowChapters(PlayRequest request, bool isNewItem)
    {
        List<Chapter> chapters = [.. request.Source.Chapters.OrderBy(c => c.Start)];
        HasChapters = chapters.Count >= 2;
        var isNewList = !chapters.SequenceEqual(_chapterMenuBuiltFrom); // the same ones can come in a new list
        if (isNewList)
        {
            _chapterMenuBuiltFrom = chapters;
            ChapterMenu = HasChapters ? [.. chapters.Select((c, i) => new ChapterRow(ChapterRow.NameOf(chapters, i), c.Start))] : [];
            ShowPreviewChapter();
        }
        // The player still has the old video's position when a new one is shown, until it loads. From then on it reports.
        if (isNewItem) MarkCurrentChapter(request.StartPosition);
        else if (isNewList) MarkCurrentChapter();
    }

    private ChapterRow? ChapterAt(TimeSpan position) => ChapterMenu.LastOrDefault(c => c.Start <= position);

    private void MarkCurrentChapter()
    {
        if (_player is { } p) MarkCurrentChapter(ChapterPosition(p.State) + ChapterLandsWithin);
    }

    private void MarkCurrentChapter(TimeSpan position)
    {
        var current = ChapterAt(position);
        foreach (var chapter in ChapterMenu) chapter.IsCurrent = chapter == current;
    }

    private void ShowPreviewChapter() => PreviewChapter = _hoverPosition is { } position ? ChapterAt(position)?.Name : null;

    private void SeekPercent(int percent) => SeekTo(percent / 100.0);

    /// <summary>The next subtitle option ("Off" included), picked as the track menu would (so it's remembered).</summary>
    private void CycleSubtitles()
    {
        var options = Tracks.SubtitleOptions;
        if (options.Count <= 1)
        {
            ShowNotice("No subtitles");
            return;
        }
        var next = NextOf(options, Tracks.SelectedSubtitle);
        Tracks.SelectedSubtitle = next;
        ShowNotice(next.Subtitle is null ? "Subtitles off" : $"Subtitles: {next.Label}");
    }

    /// <summary>The next audio track, picked as the track menu would (so it's remembered).</summary>
    private void CycleAudio()
    {
        var options = Tracks.AudioOptions;
        if (options.Count <= 1)
        {
            ShowNotice("Only one audio track");
            return;
        }
        var next = NextOf(options, Tracks.SelectedAudio);
        Tracks.SelectedAudio = next;
        ShowNotice($"Audio: {next.Label}");
    }

    private static TrackOption NextOf(IList<TrackOption> options, TrackOption? selected) =>
        options[(options.IndexOf(selected!) + 1) % options.Count];

    // ---- Auto-skip ----

    private static readonly TimeSpan AutoSkippedNoteFor = TimeSpan.FromSeconds(5);
    private ITimer? _autoSkipTimer;

    /// <summary>"Skipped intro" / "Skipped credits" with an Undo button, for a few seconds after an auto-skip.</summary>
    [ObservableProperty] public partial string? AutoSkippedLabel { get; private set; }

    private void OnAutoSkipped(Core.SkipSegment segment)
    {
        AutoSkippedLabel = segment.Kind == Core.SegmentKind.Intro ? "Skipped intro" : "Skipped credits";
        _autoSkipTimer?.Dispose();
        _autoSkipTimer = _time.CreateTimer(_ => _post(() => AutoSkippedLabel = null), null, AutoSkippedNoteFor,
            Timeout.InfiniteTimeSpan);
    }

    [RelayCommand]
    private void UndoAutoSkip()
    {
        _autoSkipTimer?.Dispose();
        AutoSkippedLabel = null;
        if (!IsConnectionLost) _session?.UndoAutoSkip();
    }
}
