using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Focusing;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Player;

/// <summary>The player's controls, drawn in the overlay window above the video. Pointer movement over it shows the
/// controls; a double-click on the video area toggles fullscreen; a single click does nothing.</summary>
public partial class PlayerOverlayView : UserControl
{
    private static readonly Cursor Hidden = new(StandardCursorType.None);
    private readonly PlayerFocus _focus;
    private PlayerViewModel? _vm;

    // The episode the episode menu was last built around, to tell a list refresh from a new episode.
    private string? _menuCurrentId;

    private Flyout ChaptersFlyout => (Flyout)ChaptersButton.Flyout!;
    private Flyout EpisodesFlyout => (Flyout)EpisodesButton.Flyout!;
    private Flyout TracksFlyout => (Flyout)TracksButton.Flyout!;
    private Flyout SpeedFlyout => (Flyout)SpeedButton.Flyout!;
    private Flyout VideoFlyout => (Flyout)VideoButton.Flyout!;

    public PlayerOverlayView()
    {
        InitializeComponent();
        _focus = new PlayerFocus(this);
        PointerMoved += (_, e) =>
        {
            if (HasMoved(e)) _vm?.OnPointerMoved();
        };
        VideoArea.DoubleTapped += (_, e) =>
        {
            _vm?.ToggleFullscreenCommand.Execute(null);
            e.Handled = true;
        };
        // The content only: the bars' faded strips cover much of a windowed video and must not hold the controls up.
        foreach (var bar in new Control[] { TitleArea, TopButtons, BottomContent })
        {
            bar.PointerEntered += (_, _) => SetOverControls(true);
            bar.PointerExited += (_, _) => SetOverControls(false);
        }
        foreach (var flyout in new[] { ChaptersFlyout, EpisodesFlyout, TracksFlyout, SpeedFlyout, VideoFlyout })
        {
            flyout.Opening += (_, _) =>
            {
                if (flyout.Content is Control content) content.DataContext = _vm;
            };
            flyout.Opened += (_, _) => SetMenuOpen(true);
            flyout.Closed += (_, _) => SetMenuOpen(false);
        }
        // Below these the bar with every button (chapters, next, episodes) has no room for them. Mute, the wheel and the
        // keys still set the volume.
        RootGrid.SizeChanged += (_, e) =>
        {
            VolumeSlider.IsVisible = e.NewSize.Width >= 820;
            EndsAt.IsVisible = e.NewSize.Width >= 960; // it widens the clock; the time left alone does not
        };
        ChaptersFlyout.Opening += (_, _) => ChaptersScroll.MaxHeight = Math.Min(480, RoomAbove(ChaptersButton));
        EpisodesFlyout.Opening += (_, _) => EpisodesScroll.MaxHeight = Math.Min(480, RoomAbove(EpisodesButton));
        TracksFlyout.Opening += (_, _) =>
        {
            const double headingAndRows = 130;
            AudioList.MaxHeight = SubtitleList.MaxHeight = Math.Min(360, RoomAbove(TracksButton) - headingAndRows);
        };
        // After layout, so the rows exist and have their places.
        EpisodesFlyout.Opened += (_, _) => Dispatcher.UIThread.Post(ScrollToCurrentEpisode, DispatcherPriority.Loaded);
        ChaptersFlyout.Opened += (_, _) => Dispatcher.UIThread.Post(ScrollToCurrentChapter, DispatcherPriority.Loaded);
        // A row can grow when the keyboard reaches it: once it has, all of it comes into view.
        ChaptersScroll.AddHandler(GotFocusEvent, (_, e) =>
        {
            if (e.Source is not Control row) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (row.IsFocused) row.BringIntoView();
            }, DispatcherPriority.Loaded);
        }, handledEventsToo: true);
        WireVolumeSlider();
        RootGrid.PointerWheelChanged += OnWheel;
        // Saving closes the menu, so the notice that names the file shows over the picture.
        SaveFrameButton.Click += (_, _) => VideoFlyout.Hide();
        // A pick closes the speed menu (one choice, unlike the tracks menu's two lists). Once opened: the binding
        // selects the current speed while the menu opens, which isn't a pick.
        var speedMenuShown = false;
        SpeedFlyout.Opened += (_, _) => speedMenuShown = true;
        SpeedFlyout.Closed += (_, _) => speedMenuShown = false;
        SpeedList.SelectionChanged += (_, e) =>
        {
            if (speedMenuShown && e.AddedItems.Count > 0) SpeedFlyout.Hide();
        };
        // A click on the speed already checked changes nothing, so no SelectionChanged: it closes the menu too.
        SpeedList.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left && e.Source is Visual source
                && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null) SpeedFlyout.Hide();
        }, handledEventsToo: true);
        EpisodesScroll.AddHandler(GotFocusEvent, (_, e) => _episodesPlace = (e.Source as Control)?.DataContext, handledEventsToo: true);
    }

    // Screen pixels. A mouse at rest can tremble by one or two.
    private const double Nudge = 4;

    // Where the pointer was when it last counted as moved.
    private PixelPoint? _pointer;

    /// <summary>Not every move event is one: Windows also sends them to a mouse at rest, for instance when what is under it
    /// changes, as when the controls hide. Counting those would bring the controls straight back, over and over. On the
    /// screen, as the window can move under the mouse. Kept when the pointer leaves, since that may be Windows' doing too.</summary>
    private bool HasMoved(PointerEventArgs e)
    {
        var now = this.PointToScreen(e.GetPosition(this));
        if (_pointer is { } was && Point.Distance(was.ToPoint(1), now.ToPoint(1)) <= Nudge) return false;
        _pointer = now;
        return true;
    }

    // Whose row or header has the focus in the episode menu, or had it before the menu was built anew.
    private object? _episodesPlace;

    private Flyout? OpenFlyout => Array.Find([ChaptersFlyout, EpisodesFlyout, TracksFlyout, SpeedFlyout, VideoFlyout], f => f.IsOpen);

    /// <summary>What is in the menu that is open.</summary>
    internal Control? OpenMenu => OpenFlyout?.Content as Control;

    /// <summary>The height a menu that opens upwards from <paramref name="button"/> can have and stay in the window.</summary>
    private double RoomAbove(Button button)
    {
        const double paddingAndGap = 32;
        return Math.Max(200, (button.TranslatePoint(default, RootGrid)?.Y ?? 0) - paddingAndGap);
    }

    // Whether the pointer is pressed on the volume slider without Shift, so the value it sets sticks to 100%.
    private bool _snapVolume;

    /// <summary>A pointer drag on the volume slider sticks to 100% (Shift held drags freely); a double-click resets to
    /// 100%. The pointer events tunnel, so the snap state is current before the
    /// slider moves its value, and are seen even after the slider handles them. The double-click is the second press's
    /// click count, not DoubleTapped: the first press jumps the thumb under the pointer, so the second lands on the
    /// thumb rather than the track, and a gesture needs both on one element.</summary>
    private void WireVolumeSlider()
    {
        const RoutingStrategies tunnel = RoutingStrategies.Tunnel;
        VolumeSlider.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.ClickCount == 2 && e.GetCurrentPoint(VolumeSlider).Properties.IsLeftButtonPressed)
            {
                // Handled before the slider sees it, so this press doesn't also move or start dragging the thumb.
                _snapVolume = false;
                _vm?.ResetVolume();
                e.Handled = true;
                return;
            }
            _snapVolume = !e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        }, tunnel, true);
        VolumeSlider.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(VolumeSlider).Properties.IsLeftButtonPressed)
                _snapVolume = !e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        }, tunnel, true);
        VolumeSlider.AddHandler(PointerReleasedEvent, (_, _) => _snapVolume = false, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        VolumeSlider.AddHandler(PointerCaptureLostEvent, (_, _) => _snapVolume = false, RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
        VolumeSlider.ValueChanged += (_, e) =>
        {
            if (!_snapVolume) return;
            var snapped = PlayerVolume.SnapToNormal((int)Math.Round(e.NewValue));
            if (snapped == PlayerVolume.Normal && e.NewValue != snapped) VolumeSlider.Value = snapped;
        };
    }

    // Wheel movement not yet worth a step: a touchpad sends many small ones, a mouse wheel's notch is a whole one.
    private double _wheel;

    /// <summary>The wheel anywhere over the video or the controls steps the volume like the arrow keys. Not while a menu
    /// or the key help is open: they scroll, and pass on the wheel at their ends.</summary>
    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_vm is not { IsMenuOpen: false, IsKeyHelpOpen: false } vm || e.Delta.Y == 0) return;
        e.Handled = true;
        if (Math.Sign(e.Delta.Y) != Math.Sign(_wheel)) _wheel = 0;
        _wheel += e.Delta.Y;
        if (Math.Abs(_wheel) < 1) return;
        vm.StepVolume(Math.Sign(_wheel));
        _wheel = 0;
    }

    /// <summary>Scrolls the episode now playing near the top of the menu, with a little room above it (the scroll
    /// viewer clamps this at the end of the list). When the user collapsed its season, that season's header instead.</summary>
    private void ScrollToCurrentEpisode()
    {
        var all = EpisodesScroll.GetVisualDescendants().ToList();
        Visual? target = (Visual?)all.OfType<Button>().FirstOrDefault(b => b.DataContext is EpisodeEntry { IsCurrent: true })
            ?? all.OfType<Expander>().FirstOrDefault(x => x.DataContext is SeasonGroup g && g.Episodes.Any(e => e.IsCurrent));
        ScrollNearTop(EpisodesScroll, target);
    }

    private void ScrollToCurrentChapter() => ScrollNearTop(ChaptersScroll,
        ChaptersScroll.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext is ChapterRow { IsCurrent: true }));

    private static void ScrollNearTop(ScrollViewer menu, Visual? target)
    {
        if (target is null || menu.Content is not Visual content || target.TranslatePoint(default, content) is not { } top) return;
        const double above = 24;
        menu.Offset = new Vector(0, Math.Max(0, top.Y - above));
    }

    /// <summary>Another video's chapters: to its current one, or out of the menu when it has none.</summary>
    private void OnChapterMenuReplaced()
    {
        if (!ChaptersFlyout.IsOpen) return;
        if (_vm is not { ChapterMenu.Count: > 0 })
        {
            ChaptersFlyout.Hide();
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (!ChaptersFlyout.IsOpen) return;
            ScrollToCurrentChapter();
            if (!_focus.UsesKeyboard) return;
            var all = FocusNavigator.Members(ChaptersScroll);
            if ((all.Find(NavGroup.GetIsStart) ?? all.FirstOrDefault()) is { } row) FocusNavigator.Focus(row);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The menu was rebuilt. While it's open, a new current episode (autoplay, Next) is scrolled to. A refreshed
    /// list for the same one stays put: the view model keeps its seasons as they were, so the scroll offset still fits.</summary>
    private void OnEpisodeMenuRebuilt()
    {
        var current = _vm?.EpisodeMenu.SelectMany(g => g.Episodes).FirstOrDefault(e => e.IsCurrent)?.Episode.Id;
        var newEpisode = current != _menuCurrentId;
        _menuCurrentId = current;
        if (!EpisodesFlyout.IsOpen) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (newEpisode) ScrollToCurrentEpisode();
            FocusEpisodesAgain(newEpisode);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>What had the focus is gone with the old list: to the same row of the new one, or to the new episode's.</summary>
    private void FocusEpisodesAgain(bool newEpisode)
    {
        if (!EpisodesFlyout.IsOpen || !_focus.UsesKeyboard) return; // someone using the mouse may have scrolled away
        var all = FocusNavigator.Members(EpisodesScroll);
        var same = newEpisode ? null : all.Find(c => (c.DataContext, _episodesPlace) switch
        {
            (EpisodeEntry now, EpisodeEntry then) => now.Episode.Id == then.Episode.Id && now.IsPlacedSpecial == then.IsPlacedSpecial,
            (SeasonGroup now, SeasonGroup then) => now.Title == then.Title,
            _ => false,
        });
        if ((same ?? all.Find(NavGroup.GetIsStart) ?? all.FirstOrDefault()) is { } row) FocusNavigator.Focus(row);
    }

    private void SetOverControls(bool value)
    {
        if (_vm is not null) _vm.IsPointerOverControls = value;
    }

    private void SetMenuOpen(bool value)
    {
        if (_vm is not null) _vm.IsMenuOpen = value;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            if (_vm.Input.Controls == _focus) _vm.Input.Controls = null;
        }
        _vm = DataContext as PlayerViewModel;
        if (_vm is null) return;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.Input.Controls = _focus;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.EpisodeMenu):
                OnEpisodeMenuRebuilt();
                break;
            case nameof(PlayerViewModel.ChapterMenu):
                OnChapterMenuReplaced();
                break;
            case nameof(PlayerViewModel.IsMenuOpen) when _vm is { IsMenuOpen: false }:
                // Esc closes the menus through the view model.
                ChaptersFlyout.Hide();
                EpisodesFlyout.Hide();
                TracksFlyout.Hide();
                SpeedFlyout.Hide();
                VideoFlyout.Hide();
                break;
            case nameof(PlayerViewModel.IsLoading) when _vm is { IsLoading: false }:
                Dispatcher.UIThread.Post(_focus.Settle); // once the command that loaded it is over too
                break;
            case nameof(PlayerViewModel.PreviewFraction) or nameof(PlayerViewModel.PreviewVisible):
                PlacePreview();
                break;
            case nameof(PlayerViewModel.ControlsVisible):
                // The cursor hides with the controls.
                RootGrid.Cursor = _vm is { ControlsVisible: false } ? Hidden : null;
                if (_vm is { ControlsVisible: false }) _focus.OnControlsHidden();
                break;
        }
    }

    /// <summary>One of the player's windows became active.</summary>
    internal void OnActivated() => _focus.Restore();

    /// <summary>The mouse was pressed, in the controls' window or a menu.</summary>
    internal void OnPointerPressed()
    {
        _vm?.Input.PointerPressed();
        _focus.OnPointerPressed();
    }

    /// <summary>Centres the preview over the pointer's spot on the seek bar, kept within the bar, just above it.</summary>
    private void PlacePreview()
    {
        if (_vm is not { PreviewVisible: true } || SeekBarControl.TranslatePoint(default, RootGrid) is not { } barTopLeft) return;
        var width = PreviewBox.Width;
        var barWidth = SeekBarControl.Bounds.Width;
        var left = barTopLeft.X + Math.Clamp(_vm.PreviewFraction * barWidth - width / 2, 0, Math.Max(0, barWidth - width));
        var bottom = RootGrid.Bounds.Height - barTopLeft.Y + 8;
        PreviewBox.Margin = new Thickness(left, 0, 0, bottom);
    }

    private void OnChapterClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ChapterRow chapter } || _vm is null) return;
        _focus.Leave(); // to watch it
        ChaptersFlyout.Hide();
        _vm.GoToChapterCommand.Execute(chapter);
    }

    private void OnEpisodeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: EpisodeEntry entry } || _vm is null) return;
        _focus.Leave(); // to watch it
        EpisodesFlyout.Hide();
        _vm.PlayEpisodeCommand.Execute(entry.Episode);
    }
}
