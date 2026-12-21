using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Shortcuts;

namespace Matinee.App.Features.Settings;

/// <summary>
/// The Shortcuts page. While a row waits for a key, every key pressed in the window is that row's: they're taken at the
/// window, before any control. The key that ends the wait is taken until it's let go, so holding it doesn't press the
/// button that gets the focus next, or the question's. A click elsewhere, another window or leaving the page ends the wait.
/// </summary>
public partial class ShortcutsPage : UserControl
{
    private TopLevel? _top;
    private ShortcutSettings? _vm;

    public ShortcutsPage() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.Finished -= FocusRow;
        _vm = DataContext as ShortcutSettings;
        if (_vm is not null) _vm.Finished += FocusRow;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        if (_top is null) return;
        _top.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        _top.AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        _top.AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (_top is WindowBase window) window.Deactivated += OnDeactivated;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_top is not null)
        {
            _top.RemoveHandler(KeyDownEvent, OnKeyDown);
            _top.RemoveHandler(KeyUpEvent, OnKeyUp);
            _top.RemoveHandler(PointerPressedEvent, OnPointerPressed);
            if (_top is WindowBase window) window.Deactivated -= OnDeactivated;
        }
        _top = null;
        LetGo();
    }

    private void OnDeactivated(object? sender, EventArgs e) => LetGo();

    /// <summary>Ends the wait, and stops expecting a key's release: it may never come here.</summary>
    private void LetGo()
    {
        if (_vm is null) return;
        _vm.HeldKey = null;
        _vm.Cancel();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        if (_vm.HeldKey == e.PhysicalKey)
        {
            e.Handled = true;
            return;
        }
        if (_vm.Recording is null) return;
        if (!IsEffectivelyVisible)
        {
            LetGo();
            return;
        }
        e.Handled = true;
        var chord = KeyChord.From(e.Key, e.KeyModifiers, e.PhysicalKey);
        if (ShortcutRules.IsModifier(chord.Key)) return;
        _vm.HeldKey = e.PhysicalKey;
        if (chord.Key == PhysicalKey.Escape) _vm.CancelByKey();
        else _ = _vm.RecordAsync(chord);
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (_vm?.HeldKey != e.PhysicalKey) return;
        _vm.HeldKey = null;
        e.Handled = true;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm?.Recording is not { } row) return;
        var inRow = e.Source is Visual source && this.IsVisualAncestorOf(source)
            && source.GetSelfAndVisualAncestors().OfType<Control>().Any(c => c.DataContext == row);
        if (inRow) return;
        _vm.Cancel();
        FocusRow(row, unlessFocused: true); // the button that started it was hidden, and lost the focus
    }

    private void FocusRow(ShortcutRow row) => FocusRow(row, unlessFocused: false);

    /// <summary>The row's keys were rebuilt, or were out of sight: its + is there whatever keys it has. After the layout
    /// pass that shows it, and after a dialog has given the focus back.</summary>
    /// <param name="unlessFocused">Leave the focus where a click has put it.</param>
    private void FocusRow(ShortcutRow row, bool unlessFocused) => Dispatcher.UIThread.Post(() =>
    {
        if (unlessFocused && _top?.FocusManager?.GetFocusedElement() is not null) return;
        if (IsEffectivelyVisible && _vm?.Recording is null)
            this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext == row && b.Classes.Contains("addKey"))?.Focus();
    }, DispatcherPriority.Input);
}
