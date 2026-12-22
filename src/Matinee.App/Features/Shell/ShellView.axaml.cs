using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Diagnostics;
using Matinee.App.Focusing;
using Matinee.App.Navigation;

namespace Matinee.App.Features.Shell;

public partial class ShellView : UserControl
{
    /// <summary>How far the list of libraries fades out at an edge with more behind it.</summary>
    private const double FadeHeight = 24;

    /// <summary>In a shell lower than this, a fixed Home and Search would leave room for fewer than about three
    /// libraries.</summary>
    private const double MinFixedTopHeight = 640;

    /// <summary>Moves the focus over the rail and the page; the window gives it the keys.</summary>
    public FocusNavigator Keyboard { get; }

    /// <summary>Where the focus starts on a page and returns to.</summary>
    public PageFocus PageFocus { get; }

    public ShellView()
    {
        InitializeComponent();
        Keyboard = new FocusNavigator(this, RailPanel, PageHost);
        PageFocus = new PageFocus(Keyboard, PageHost, FocusBesidePage, ReturnBesidePage);
        Keyboard.LeavingLeft += () => FocusRail();
        Keyboard.LeavingRail += PageFocus.GoToPage;
        Keyboard.LeavingBelow += PageFocus.GoToPage;
        RailPanel.AddHandler(GotFocusEvent, OnRailFocused, RoutingStrategies.Bubble, handledEventsToo: true);
        ShellUpdateHost.AddHandler(GotFocusEvent, (_, _) =>
        {
            PageFocus.LeftPage();
            _wasInBanner = true;
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        RailPanel.AddHandler(LostFocusEvent, (_, _) => CloseRailTip(), RoutingStrategies.Bubble, handledEventsToo: true);
        RailPanel.AddHandler(Button.ClickEvent, OnRailClick);
        RailScroller.ScrollChanged += (_, _) => FadeRailEdges();
        AddHandler(GotFocusEvent, ShowFocusGivenBack);
    }

    private void ShowFocusGivenBack(object? sender, FocusChangedEventArgs e)
    {
        if (PageFocus.IsKeyboard && e.Source is Control { IsFocused: true } control) FocusNavigator.ShowGivenFocus(control, e.NavigationMethod);
    }

    static ShellView() => MenuFocus.KeepOpenOnRelease();

    /// <summary>A key that moves the focus, on its way to the control that has it.</summary>
    public bool HandleKey(NavAction action, bool isRepeat)
    {
        if (Keyboard.Focused is null && !Keyboard.IsWaiting)
            return action is not (NavAction.Select or NavAction.Back or NavAction.Menu) && PageFocus.Reveal(action);
        // Held, Space would press what the focus starts on in the page it opened. MainWindow stops a held Enter.
        if (action == NavAction.Select && isRepeat && Keyboard.Focused is Button) return true;
        if (action == NavAction.Menu)
        {
            // What the Menu key does by itself.
            if (Keyboard.Focused is not { } focused || !Keyboard.Contains(focused)) return false;
            var request = new ContextRequestedEventArgs();
            focused.RaiseEvent(request);
            return request.Handled;
        }
        if (action is not (NavAction.Select or NavAction.Back)) PageFocus.Forget();
        return Keyboard.Handle(action, isRepeat);
    }

    private bool FocusBesidePage() => FocusNavigator.Focus(PageBackButton) || FocusRail();

    // ---- The rail with the keyboard ----

    private Control? _railFocus; // what had the focus in the rail last
    private object? _railItem;
    private Control? _railTip;

    /// <summary>Goes to the open page's entry.</summary>
    private bool FocusRail() => Keyboard.Stops().Find(s => s.IsRail) is { } rail && Keyboard.Enter(rail, null, NavAction.Left);

    /// <summary>Esc with no page to go back to: to the rail, and from there to the page.</summary>
    public bool SwitchBetweenRailAndPage()
    {
        if (IsInRail(Keyboard.Focused)) PageFocus.GoToPage();
        else if (!FocusRail()) return false;
        return true;
    }

    public bool IsInRail(Control? control) => control is not null && RailPanel.IsVisualAncestorOf(control);

    private bool _wasInBanner; // and not in the rail, when the focus was beside the page

    private bool ReturnBesidePage()
    {
        if (!_wasInBanner) return ReturnToRail();
        // Its buttons replace each other. With none left it is over, or installing.
        if (Keyboard.Stops().Find(s => ShellUpdateHost.IsVisualAncestorOf(s.Element)) is { } banner) return Keyboard.Enter(banner, null, NavAction.Down);
        _wasInBanner = false;
        PageFocus.GoToPage();
        return true;
    }

    /// <summary>The focus went away with its entry: a refresh may have moved it, or the server has it no longer.</summary>
    private bool ReturnToRail()
    {
        if (_railFocus is null) return false;
        if (_railFocus.IsAttachedToVisualTree() && FocusNavigator.Focus(_railFocus)) return true;
        return (RailPanel.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => _railItem is not null && b.DataContext == _railItem) is { } entry
            && FocusNavigator.Focus(entry)) || FocusRail();
    }

    private void OnRailFocused(object? sender, FocusChangedEventArgs e)
    {
        if (e.Source is not Control control) return;
        PageFocus.LeftPage();
        _wasInBanner = false;
        (_railFocus, _railItem) = (control, control.DataContext as RailItem);
        // The closed rail shows icons only, and a tooltip waits for the mouse.
        if (e.NavigationMethod is not (NavigationMethod.Directional or NavigationMethod.Tab)
            || DataContext is not ShellViewModel { RailState.ShowsNames: false }) return;
        _railTip = control;
        ToolTip.SetPlacement(control, PlacementMode.Right); // not at the mouse
        ToolTip.SetIsOpen(control, true);
    }

    private void CloseRailTip()
    {
        if (_railTip is not { } control) return;
        _railTip = null;
        ToolTip.SetIsOpen(control, false);
        control.ClearValue(ToolTip.PlacementProperty);
    }

    /// <summary>Enter on the entry of the page that is open already: no page change will move the focus.</summary>
    private void OnRailClick(object? sender, RoutedEventArgs e)
    {
        if (PageFocus.IsKeyboard && e.Source is Button { DataContext: RailItem { IsSelected: true } } && _pages is { CanGoBack: false }) PageFocus.GoToPage();
    }

    private Navigator? _pages;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_pages is not null) _pages.PropertyChanged -= OnPagesChanged;
        _pages = (DataContext as ShellViewModel)?.Pages;
        if (_pages is not null) _pages.PropertyChanged += OnPagesChanged;
        PageFocus.PageChanged(_pages?.Current);
    }

    private void OnPagesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Navigator.Current)) PageFocus.PageChanged(_pages?.Current);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        SetWide(e.NewSize.Width >= RailState.MinOpenWidth);
        ScrollRailTop(e.NewSize.Height < MinFixedTopHeight);
    }

    /// <summary>A rail that closes or opens because of the window's width does so at once: only the user's own click
    /// slides it. So it's also in place in the first frame.</summary>
    private void SetWide(bool wide)
    {
        if (DataContext is not ShellViewModel shell) return;
        if (shell.RailState.IsWide != wide)
        {
            RailPanel.Classes.Remove("animated");
            shell.RailState.IsWide = wide;
        }
        if (!RailPanel.Classes.Contains("animated")) RailPanel.Classes.Add("animated");
    }

    /// <summary>Home and Search scroll with the libraries, or stay fixed above them.</summary>
    private void ScrollRailTop(bool scroll)
    {
        if (scroll == (RailTop.Parent == RailList)) return;
        if (scroll)
        {
            Rail.Children.Remove(RailTop);
            RailList.Children.Insert(0, RailTop);
        }
        else
        {
            RailList.Children.Remove(RailTop);
            Rail.Children.Insert(Rail.Children.IndexOf(RailScroller), RailTop); // the scroller fills what is left, so it stays last
        }
    }

    /// <summary>Fades the top or bottom of the libraries while there are more that way.</summary>
    private void FadeRailEdges()
    {
        var (offset, height) = (RailScroller.Offset.Y, RailScroller.Viewport.Height);
        var (above, below) = (offset > 0.5, offset + height < RailScroller.Extent.Height - 0.5);
        if (height <= 0 || !(above || below))
        {
            RailScroller.OpacityMask = null;
            return;
        }
        var fade = Math.Min(FadeHeight / height, 0.5);
        RailScroller.OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(above ? Colors.Transparent : Colors.Black, 0),
                new GradientStop(Colors.Black, fade),
                new GradientStop(Colors.Black, 1 - fade),
                new GradientStop(below ? Colors.Transparent : Colors.Black, 1),
            },
        };
    }

    /// <summary>An entry's tooltip is its name, so an open rail shows it only when the name beside the icon is cut
    /// off.</summary>
    private void OnRailTipOpening(object? sender, CancelRoutedEventArgs e)
    {
        if (sender is not Button button) return;
        var name = button.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Classes.Contains("railName"));
        if (DataContext is ShellViewModel { RailState.ShowsNames: true } && name is not null && !name.TextLayout.TextLines.Any(l => l.HasCollapsed)) e.Cancel = true;
    }

    /// <summary>Home, Search and Settings always show, so they have no menu.</summary>
    private void OnRailMenuRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is Button { DataContext: RailItem { HideCommand: null } }) e.Handled = true;
    }

    /// <summary>Choosing a row or Add a server closes the flyout, once the click is done: a button raises Click before it
    /// reads its command, and hiding the flyout here would take the button out of the tree and its bound command with
    /// it, so the click would do nothing.</summary>
    private void OnServerFlyoutClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => ServerButton.Flyout?.Hide());

    private void OnProfileFlyoutClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => ProfileButton.Flyout?.Hide());

    private void OnCloseAppClick(object? sender, RoutedEventArgs e) => (TopLevel.GetTopLevel(this) as Window)?.Close();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        // After the first frame: the window paints before any request goes to the server.
        if (DataContext is ShellViewModel shell)
            Dispatcher.UIThread.Post(() => shell.StartAsync().Forget(), DispatcherPriority.Background);
    }
}
