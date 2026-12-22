using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Matinee.App.Features.Player;

/// <summary>
/// The progress bar: track, buffered range, played range, chapter ticks and intro/outro ranges, drawn flat. Dragging
/// previews the position; the seek happens on release (<see cref="SeekCommand"/> with the fraction 0–1). Hovering shows
/// a preview of the spot under the pointer (through <see cref="HoverCommand"/>).
/// </summary>
public sealed class SeekBar : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<SeekBar, double>(nameof(Value));
    public static readonly StyledProperty<double> BufferedProperty = AvaloniaProperty.Register<SeekBar, double>(nameof(Buffered));
    public static readonly StyledProperty<double> DurationSecondsProperty = AvaloniaProperty.Register<SeekBar, double>(nameof(DurationSeconds));
    public static readonly StyledProperty<IReadOnlyList<SeekMark>?> MarksProperty =
        AvaloniaProperty.Register<SeekBar, IReadOnlyList<SeekMark>?>(nameof(Marks));
    public static readonly StyledProperty<ICommand?> SeekCommandProperty = AvaloniaProperty.Register<SeekBar, ICommand?>(nameof(SeekCommand));

    /// <summary>Executed with the fraction (0–1) under the pointer as it moves or drags, and with null when it leaves.</summary>
    public static readonly StyledProperty<ICommand?> HoverCommandProperty = AvaloniaProperty.Register<SeekBar, ICommand?>(nameof(HoverCommand));

    private const double TrackHeight = 4, HoverTrackHeight = 6, ThumbRadius = 7;
    private double? _drag;
    private bool _hover;

    static SeekBar()
    {
        AffectsRender<SeekBar>(ValueProperty, BufferedProperty, MarksProperty, IsFocusedProperty);
        FocusableProperty.OverrideDefaultValue<SeekBar>(false);
        CursorProperty.OverrideDefaultValue<SeekBar>(new Cursor(StandardCursorType.Hand));
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Buffered { get => GetValue(BufferedProperty); set => SetValue(BufferedProperty, value); }
    public double DurationSeconds { get => GetValue(DurationSecondsProperty); set => SetValue(DurationSecondsProperty, value); }
    public IReadOnlyList<SeekMark>? Marks { get => GetValue(MarksProperty); set => SetValue(MarksProperty, value); }
    public ICommand? SeekCommand { get => GetValue(SeekCommandProperty); set => SetValue(SeekCommandProperty, value); }
    public ICommand? HoverCommand { get => GetValue(HoverCommandProperty); set => SetValue(HoverCommandProperty, value); }

    private void Hover(double? fraction)
    {
        if (HoverCommand?.CanExecute(fraction) == true) HoverCommand.Execute(fraction);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 200 : availableSize.Width, ThumbRadius * 2 + 4);

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        if (width <= 0) return;
        var height = _hover || IsFocused || _drag is not null ? HoverTrackHeight : TrackHeight;
        var top = (Bounds.Height - height) / 2;
        var accent = Brush("AccentBrush", Brushes.Orange);
        var played = Math.Clamp(_drag ?? Value, 0, 1);

        context.DrawRectangle(Brush("ProgressTrackBrush", Brushes.DimGray), null, new Rect(0, top, width, height), height / 2, height / 2);
        var buffered = Math.Clamp(Buffered, 0, 1);
        if (buffered > 0)
            context.DrawRectangle(new SolidColorBrush(Colors.White, 0.25), null, new Rect(0, top, width * buffered, height), height / 2, height / 2);

        foreach (var mark in Marks ?? [])
        {
            if (mark.Kind == SeekMarkKind.Chapter) continue;
            var range = new Rect(width * mark.Start, top, Math.Max(2, width * (mark.End - mark.Start)), height);
            context.DrawRectangle(new SolidColorBrush(((ISolidColorBrush)accent).Color, 0.35), null, range);
        }

        context.DrawRectangle(accent, null, new Rect(0, top, width * played, height), height / 2, height / 2);

        var tick = new SolidColorBrush(Colors.Black, 0.6);
        foreach (var mark in Marks ?? [])
            if (mark.Kind == SeekMarkKind.Chapter)
                context.DrawRectangle(tick, null, new Rect(width * mark.Start - 1, top, 2, height));

        if (_hover || IsFocused || _drag is not null)
            context.DrawEllipse(Brush("TextBrush", Brushes.White), null, new Point(width * played, Bounds.Height / 2), ThumbRadius, ThumbRadius);
    }

    private double FractionAt(PointerEventArgs e) => Bounds.Width <= 0 ? 0 : Math.Clamp(e.GetPosition(this).X / Bounds.Width, 0, 1);

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _hover = true;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = false;
        if (_drag is null) Hover(null);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this);
        _drag = FractionAt(e);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var fraction = FractionAt(e);
        if (_drag is not null)
        {
            _drag = fraction;
            InvalidateVisual();
        }
        Hover(fraction);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag is not { } fraction) return;
        _drag = null;
        e.Pointer.Capture(null);
        if (SeekCommand?.CanExecute(fraction) == true) SeekCommand.Execute(fraction);
        if (!IsPointerOver) Hover(null);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_drag is null) return; // let go of in OnPointerReleased
        _drag = null;
        Hover(null); // taken away mid-drag (another window came up): no leave follows, and a move shows it again
        InvalidateVisual();
    }
}
