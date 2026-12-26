using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Matinee.App.Controls;

/// <summary>A tooltip that repeats a text already on the control: with <c>TrimmedTip.IsOn</c> it opens only while some text
/// in the control is cut off. The text itself goes in <c>ToolTip.Tip</c> as usual.</summary>
public static class TrimmedTip
{
    public static readonly AttachedProperty<bool> IsOnProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsOn", typeof(TrimmedTip));

    static TrimmedTip() => ToolTip.ToolTipOpeningEvent.AddClassHandler<Control>((control, e) =>
    {
        if (e.Source == control && GetIsOn(control) && !IsCutOff(control)) e.Cancel = true;
    });

    public static bool GetIsOn(Control control) => control.GetValue(IsOnProperty);
    public static void SetIsOn(Control control, bool value) => control.SetValue(IsOnProperty, value);

    private static bool IsCutOff(Control control) => control.GetSelfAndVisualDescendants().OfType<TextBlock>()
        .Any(t => t.IsEffectivelyVisible && t.TextLayout.TextLines.Any(l => l.HasCollapsed));
}
