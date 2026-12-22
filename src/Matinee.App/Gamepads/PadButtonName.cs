using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace Matinee.App.Gamepads;

/// <summary>A gamepad button's name as it is printed on it: text, or one of PlayStation's shapes in the text's color.</summary>
public sealed class PadButtonName : Decorator
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<PadButtonName, string?>(nameof(Text));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) Show();
    }

    private void Show()
    {
        var icon = Text switch
        {
            PadNames.Cross => "IconPadCross",
            PadNames.Circle => "IconPadCircle",
            PadNames.Square => "IconPadSquare",
            PadNames.Triangle => "IconPadTriangle",
            _ => null,
        };
        // A shape says nothing to a screen reader, so there this is the word.
        AutomationProperties.SetName(this, icon is null ? null : Text);
        AutomationProperties.SetAccessibilityView(this, icon is null ? AccessibilityView.Default : AccessibilityView.Content);
        AutomationProperties.SetControlTypeOverride(this, icon is null ? null : AutomationControlType.Text);
        if (icon is null)
        {
            Child = new TextBlock { Text = Text, VerticalAlignment = VerticalAlignment.Center };
            return;
        }
        // Drawn in a 24 by 24 box, so that all four keep their sizes to each other.
        var shape = new Path { Width = 24, Height = 24, StrokeThickness = 2.6, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        shape.Bind(Path.DataProperty, this.GetResourceObservable(icon));
        shape.Bind(Shape.StrokeProperty, this.GetObservable(TextElement.ForegroundProperty));
        Child = new Viewbox
        {
            Width = 14, Height = 14, Child = shape,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        };
    }
}
