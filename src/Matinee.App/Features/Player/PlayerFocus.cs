using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Matinee.App.Focusing;

namespace Matinee.App.Features.Player;

/// <summary>
/// The focus in the player's controls and cards. While watching nothing over the video can have it, so a click never changes
/// what Space and the arrows do; the overlay's class <c>keys</c> turns that over while in the controls. The controls' window
/// needn't be the active one for this: the keys go to what has the focus.
/// </summary>
internal sealed class PlayerFocus : IPlayerControls
{
    private const string InControls = "keys";

    private readonly PlayerOverlayView _view;
    private readonly FocusNavigator _navigator;
    private Control? _place; // what has the focus, or had it last
    private bool _isIn, _settling;

    public PlayerFocus(PlayerOverlayView view)
    {
        _view = view;
        _navigator = new FocusNavigator(view.RootGrid) { Keeps = (_, _) => false };
        view.RootGrid.AddHandler(InputElement.GotFocusEvent, OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        view.RootGrid.LayoutUpdated += (_, _) => Settle();
        view.AttachedToVisualTree += (_, _) => UsesKeyboard = false;
    }

    private PlayerViewModel? Vm => _view.DataContext as PlayerViewModel;

    public bool IsActive => _isIn || _view.OpenMenu is not null || Vm is { IsKeyHelpOpen: true };

    /// <summary>The focus is shown: a key or an action moved it last. Menus go by it when they open.</summary>
    public bool UsesKeyboard
    {
        get => TopLevel.GetTopLevel(_view)?.GetValue(MenuFocus.UsesKeyboardProperty) == true;
        private set => TopLevel.GetTopLevel(_view)?.SetValue(MenuFocus.UsesKeyboardProperty, value);
    }

    /// <summary>A click works as it does while watching, also on what has the focus: this comes before the button sees it.</summary>
    public void OnPointerPressed()
    {
        Leave();
        UsesKeyboard = false;
    }

    private Control[] Cards => [_view.ConnectionErrorCard, _view.ReconnectingCard, _view.UpNextCard];

    public bool Enter(NavAction action)
    {
        if (Vm is not { } vm) return false;
        vm.ShowControls();
        SetIn(true);
        _view.RootGrid.UpdateLayout(); // the bars may just have come up
        if (FocusCard() || FocusNavigator.Focus(action == NavAction.Up ? _view.KeyHelpButton : _view.PlayPauseButton)) return true;
        Leave();
        return false;
    }

    public bool Handle(NavAction action, bool isRepeat)
    {
        if (Vm is not { } vm) return false;
        if (_view.OpenMenu is { } menu)
        {
            UsesKeyboard = true;
            if (action == NavAction.Back) vm.IsMenuOpen = false;
            else if (action != NavAction.Select) MenuFocus.Handle(menu, action);
            else if (TopLevel.GetTopLevel(menu)?.FocusManager?.GetFocusedElement() is InputElement choice)
            {
                vm.Input.Press(choice);
                if (menu == _view.SpeedList) vm.IsMenuOpen = false; // also for the speed in use, as a click does
            }
            return true;
        }
        if (vm.IsKeyHelpOpen)
        {
            if (action is NavAction.Up or NavAction.Down) _view.KeyHelpCard.Scroll(action == NavAction.Down ? 1 : -1);
            else if (action is NavAction.Select or NavAction.Back) vm.IsKeyHelpOpen = false;
            return true;
        }
        if (action == NavAction.Back)
        {
            Leave();
            return true;
        }
        _view.RootGrid.UpdateLayout();
        if (Focused is not { } focused)
        {
            // What had it is off for longer than a moment.
            if (action != NavAction.Select) FocusNeighbour();
            return true;
        }
        if (action is NavAction.PageUp or NavAction.PageDown)
        {
            vm.Input.ChangeChapter(action);
            return true;
        }
        if (action == NavAction.Select)
        {
            if (focused == _view.SeekBarControl) vm.TogglePauseCommand.Execute(null);
            else vm.Input.Press(focused);
            return true;
        }
        if (focused == _view.SeekBarControl && action is NavAction.Left or NavAction.Right)
            vm.Execute(action == NavAction.Left ? PlayerCommand.SeekBack : PlayerCommand.SeekForward);
        // Sideways it is left: there is more of the bar beyond it.
        else if (focused == _view.VolumeSlider && action is NavAction.Up or NavAction.Down)
            vm.StepVolume(action == NavAction.Up ? 1 : -1);
        else
            _navigator.Handle(action, isRepeat);
        return true;
    }

    /// <summary>Back to watching.</summary>
    public void Leave()
    {
        if (!_isIn) return;
        var hadFocus = Focused is not null;
        SetIn(false);
        SetPlace(null); // it may be gone by the next time
        if (hadFocus) TopLevel.GetTopLevel(_view)?.FocusManager?.Focus(null);
    }

    /// <summary>The bars hid. A card, and the skip and undo buttons, stay up without them, and so does the focus there: a
    /// late Enter on Cancel must not play the next episode.</summary>
    public void OnControlsHidden()
    {
        if (_isIn && (_place is null || !IsOutsideBars(_place))) Leave();
    }

    /// <summary>One of the player's windows is active again. The focus was dropped when the other one, or another app, took
    /// over.</summary>
    public void Restore()
    {
        if (!_isIn || _view.OpenMenu is not null || Focused is not null) return;
        if (_place is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true }) FocusNavigator.Focus(_place);
        else Settle();
    }

    private Control? Focused => _navigator.Focused is { } focused && _navigator.Contains(focused) ? focused : null;

    private bool IsOutsideBars(Control control) => !_view.TopBar.IsVisualAncestorOf(control) && !_view.BottomBar.IsVisualAncestorOf(control);

    private void SetIn(bool value)
    {
        _isIn = value;
        UsesKeyboard = value;
        _view.Classes.Set(InControls, value);
    }

    private bool FocusCard() => Array.Find(Cards, c => c.IsEffectivelyVisible) is { } card
        && card.GetVisualDescendants().OfType<Button>().FirstOrDefault(NavGroup.GetIsStart) is { } main && FocusNavigator.Focus(main);

    private void OnGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (!_isIn || e.Source is not Control { IsFocused: true } focused) return;
        SetPlace(focused);
        FocusNavigator.ShowGivenFocus(focused, e.NavigationMethod);
    }

    private void SetPlace(Control? place)
    {
        if (_place == place) return;
        if (_place is not null) _place.PropertyChanged -= OnPlaceChanged;
        _place = place;
        if (_place is not null) _place.PropertyChanged += OnPlaceChanged;
    }

    /// <summary>"Next episode" is off while it loads, and gets the focus back for another press.</summary>
    private void OnPlaceChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == InputElement.IsEffectivelyEnabledProperty && e.NewValue is true && _isIn && Focused is null) FocusNavigator.Focus(_place!);
    }

    /// <summary>What had the focus went away, or off for good: "Next episode" in the last one.</summary>
    public void Settle()
    {
        if (!_isIn || _settling || _place is null || Focused is not null || Vm is not { } vm) return;
        var isOff = !_place.IsEffectivelyEnabled && !IsOutsideBars(_place) && !vm.IsLoading && !vm.PlayNextEpisodeCommand.IsRunning;
        if (_place.IsEffectivelyVisible && !isOff) return;
        _settling = true; // moving the focus lays out, and that comes here again
        try
        {
            if (!IsOutsideBars(_place)) FocusNeighbour();
            else if (!FocusCard()) Leave();
        }
        finally
        {
            _settling = false;
        }
    }

    /// <summary>The next button of the bar that can have the focus, else the one before.</summary>
    private void FocusNeighbour()
    {
        var bar = _view.TopBar.IsVisualAncestorOf(_place!) ? _view.TopBar : (Control)_view.BottomBar;
        var all = bar.GetVisualDescendants().OfType<Control>().ToList();
        var at = all.IndexOf(_place!);
        var next = all.Skip(at + 1).Concat(all.Take(Math.Max(at, 0)).Reverse())
            .FirstOrDefault(c => c is { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true });
        if (next is null || !FocusNavigator.Focus(next)) Leave();
    }
}
