using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;

namespace Matinee.App.Shortcuts;

/// <summary>
/// Attached properties that name an action's current key in a view:
/// <c>&lt;Button s:ShortcutTip.Actions="ToggleMute" s:ShortcutTip.Tip="Mute" /&gt;</c> has the tooltip "Mute (M)".
/// The view's root binds <c>Source</c> once; everything in it inherits it. A control follows changes only while it's on
/// screen (the service outlives every view) and catches up when it's shown again. The tip without its keys is also the
/// control's name for a screen reader, unless the view gives it one.
/// </summary>
public static class ShortcutTip
{
    public static readonly AttachedProperty<ShortcutService?> SourceProperty =
        AvaloniaProperty.RegisterAttached<Control, ShortcutService?>("Source", typeof(ShortcutTip), inherits: true);

    /// <summary>The ids of the actions to name (<see cref="ShortcutAction.Id"/>), separated by commas.</summary>
    public static readonly AttachedProperty<string?> ActionsProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Actions", typeof(ShortcutTip));

    /// <summary>The tooltip, without the keys.</summary>
    public static readonly AttachedProperty<string?> TipProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Tip", typeof(ShortcutTip));

    /// <summary>The button's own text, without the keys.</summary>
    public static readonly AttachedProperty<string?> TextProperty =
        AvaloniaProperty.RegisterAttached<ContentControl, string?>("Text", typeof(ShortcutTip));

    private static readonly AttachedProperty<Listener?> ListenerProperty =
        AvaloniaProperty.RegisterAttached<Control, Listener?>("Listener", typeof(ShortcutTip));

    static ShortcutTip()
    {
        ActionsProperty.Changed.AddClassHandler<Control>((control, _) => Follow(control));
        TipProperty.Changed.AddClassHandler<Control>((control, _) => Follow(control));
        TextProperty.Changed.AddClassHandler<ContentControl>((control, _) => Follow(control));
        SourceProperty.Changed.AddClassHandler<Control>((control, _) => control.GetValue(ListenerProperty)?.Update());
    }

    public static ShortcutService? GetSource(Control control) => control.GetValue(SourceProperty);
    public static void SetSource(Control control, ShortcutService? value) => control.SetValue(SourceProperty, value);
    public static string? GetActions(Control control) => control.GetValue(ActionsProperty);
    public static void SetActions(Control control, string? value) => control.SetValue(ActionsProperty, value);
    public static string? GetTip(Control control) => control.GetValue(TipProperty);
    public static void SetTip(Control control, string? value) => control.SetValue(TipProperty, value);
    public static string? GetText(ContentControl control) => control.GetValue(TextProperty);
    public static void SetText(ContentControl control, string? value) => control.SetValue(TextProperty, value);

    private static void Follow(Control control)
    {
        if (control.GetValue(ListenerProperty) is not { } listener)
            control.SetValue(ListenerProperty, listener = new Listener(control));
        listener.Update();
    }

    /// <summary>One control's link to the service: held while the control is in the visual tree.</summary>
    private sealed class Listener
    {
        private readonly Control _control;
        private ShortcutService? _heard;
        private bool _onScreen;
        private string? _name;
        private IDisposable? _named;

        public Listener(Control control)
        {
            _control = control;
            _onScreen = TopLevel.GetTopLevel(control) is not null;
            control.AttachedToVisualTree += (_, _) => { _onScreen = true; Update(); };
            control.DetachedFromVisualTree += (_, _) => { _onScreen = false; Listen(null); };
        }

        public void Update()
        {
            var source = GetSource(_control);
            Listen(_onScreen ? source : null);
            if (GetTip(_control) is { } tip)
            {
                ToolTip.SetTip(_control, Named(source, tip));
                Name(tip);
            }
            if (_control is ContentControl button && GetText(button) is { } text) button.Content = Named(source, text);
        }

        /// <summary>At a style's priority, so a name set in the view wins.</summary>
        private void Name(string tip)
        {
            if (tip == _name) return;
            _name = tip;
            _named?.Dispose();
            _named = _control.SetValue(AutomationProperties.NameProperty, tip, BindingPriority.Style);
        }

        private void Listen(ShortcutService? source)
        {
            if (ReferenceEquals(source, _heard)) return;
            if (_heard is not null) _heard.Changed -= Update;
            _heard = source;
            if (source is not null) source.Changed += Update;
        }

        private string Named(ShortcutService? source, string text)
        {
            if (source is null || GetActions(_control) is not { } ids) return text;
            var actions = ids.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(ShortcutCatalog.ById).ToArray();
            return source.Tip(text, actions);
        }
    }
}
