using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Matinee.App.Controls;

namespace Matinee.App.Gamepads;

/// <summary>Types into a text box with a gamepad. The box keeps the focus and gets what a keyboard would send it, so its own
/// rules hold (the longest name, search while typing). A real keyboard can type into it meanwhile.</summary>
public partial class ScreenKeyboard : UserControl
{
    private const int RowLength = 10;

    private readonly List<Button> _keyButtons = [];
    private readonly TextBlock _capitals = HintText(), _nextSet = HintText();
    private readonly PadNamesInUse _names;
    private ScreenKeyboardModel _keys = new();
    private TextBox? _box;

    public ScreenKeyboard() : this(new()) { } // for the XAML loader

    public ScreenKeyboard(PadNamesInUse names)
    {
        _names = names;
        InitializeComponent();
        IsVisible = false;
        for (var i = 0; i < 4 * RowLength; i++)
        {
            var (row, column) = (i / RowLength, i % RowLength);
            // Not to take the focus from the box.
            var key = new Button { Classes = { "key" }, Focusable = false };
            key.Click += (_, _) =>
            {
                _keys.MoveTo(row, column);
                Handle(PadButton.A);
            };
            _keyButtons.Add(key);
            KeyGrid.Children.Add(key);
        }
        AddHint(PadButton.A, HintText("Type"));
        AddHint(PadButton.X, HintText("Delete"));
        AddHint(PadButton.Y, HintText("Space"));
        AddHint(PadButton.LB, HintText("Left"));
        AddHint(PadButton.RB, HintText("Right"));
        AddHint(PadButton.LT, _capitals);
        AddHint(PadButton.RT, _nextSet);
        AddHint(PadButton.Menu, HintText("Done"));
        AddHint(PadButton.B, HintText("Close"));

        Panel.PointerPressed += (_, e) => e.Handled = true;
        Beside.PointerPressed += (_, e) =>
        {
            Close();
            e.Handled = true;
        };
    }

    public bool IsOpen => _box is not null;

    /// <summary>It opened or closed.</summary>
    public event Action? IsOpenChanged;

    /// <summary>Which buttons repeat while it is open and they are held. Not the triggers: they switch.</summary>
    public static bool Repeats(PadButton button) => button is PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right
        or PadButton.X or PadButton.LB or PadButton.RB;

    /// <summary>Opens for a box that has the focus.</summary>
    public void Open(TextBox box)
    {
        if (_box is not null) Close();
        _keys = new();
        _box = box;
        // A box nobody has been in has its caret before the text, where there is nothing to delete.
        if (box.CaretIndex == 0 && box.SelectionStart == box.SelectionEnd) box.CaretIndex = box.Text?.Length ?? 0;
        box.PropertyChanged += OnBoxChanged;
        box.LostFocus += OnBoxLostFocus;
        box.DetachedFromVisualTree += OnBoxGone;
        BoxName.Text = AutomationProperties.GetName(box) is { Length: > 0 } name ? name : box.PlaceholderText;
        IsVisible = true;
        ShowKeys();
        ShowText();
        IsOpenChanged?.Invoke();
    }

    public void Close()
    {
        if (_box is not { } box) return;
        _box = null;
        box.PropertyChanged -= OnBoxChanged;
        box.LostFocus -= OnBoxLostFocus;
        box.DetachedFromVisualTree -= OnBoxGone;
        IsVisible = false;
        IsOpenChanged?.Invoke();
    }

    public void Handle(PadButton button)
    {
        if (_box is not { } box) return;
        switch (button)
        {
            case PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right:
                _keys.Move(PadKeys.ActionOf(button)!.Value);
                break;
            case PadButton.A:
                Type(box, _keys.Current);
                _keys.Typed();
                break;
            case PadButton.Y:
                Type(box, " ");
                break;
            case PadButton.X:
                Press(box, Key.Back);
                break;
            case PadButton.LB:
                MoveCaret(box, -1);
                break;
            case PadButton.RB:
                MoveCaret(box, 1);
                break;
            case PadButton.LT:
                _keys.Shift();
                break;
            case PadButton.RT:
                _keys.NextSet();
                break;
            case PadButton.Menu:
                Done(box);
                return;
            case PadButton.B:
                Close();
                return;
        }
        ShowKeys();
    }

    /// <summary>What Enter does there, or on to the form's next box.</summary>
    private void Done(TextBox box)
    {
        Close();
        if (OnEnter.GetNext(box) is { IsEffectivelyVisible: true } next && next.Focus(NavigationMethod.Directional)) Open(next);
        else Press(box, Key.Enter);
    }

    private static void Type(TextBox box, string text) =>
        box.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Source = box, Text = text });

    private static void Press(TextBox box, Key key)
    {
        var window = TopLevel.GetTopLevel(box);
        box.RaiseEvent(new PadKeyEventArgs { RoutedEvent = KeyDownEvent, Source = box, Key = key });
        // The press may have taken the box away with its dialog. The window must hear of the release all the same.
        var target = TopLevel.GetTopLevel(box) is null && window is not null ? (InputElement)window : box;
        target.RaiseEvent(new PadKeyEventArgs { RoutedEvent = KeyUpEvent, Source = target, Key = key });
    }

    /// <summary>Not with the arrow keys: pressed by a gamepad, those leave the box.</summary>
    private static void MoveCaret(TextBox box, int by)
    {
        var text = box.Text ?? "";
        var (start, end) = Selection(box);
        var to = start != end ? (by < 0 ? start : end) : Math.Clamp(box.CaretIndex + by, 0, text.Length);
        if (to > 0 && to < text.Length && char.IsLowSurrogate(text[to]) && char.IsHighSurrogate(text[to - 1])) to += by;
        box.ClearSelection();
        box.CaretIndex = to;
    }

    private static (int Start, int End) Selection(TextBox box) =>
        (Math.Min(box.SelectionStart, box.SelectionEnd), Math.Max(box.SelectionStart, box.SelectionEnd));

    private void OnBoxChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBox.TextProperty || e.Property == TextBox.CaretIndexProperty
            || e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty) ShowText();
        else if (e.Property == TextBox.IsReadOnlyProperty) Close();
    }

    private void OnBoxGone(object? sender, VisualTreeAttachmentEventArgs e) => Close();

    // With another window in front the box has no focus either, and gets it back.
    private void OnBoxLostFocus(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (_box is { IsFocused: false } box && box == sender && TopLevel.GetTopLevel(this) is Window { IsActive: true }) Close();
    });

    private void ShowKeys()
    {
        var rows = _keys.Rows;
        for (var i = 0; i < _keyButtons.Count; i++)
        {
            var (row, column) = (i / RowLength, i % RowLength);
            _keyButtons[i].Content = new TextBlock { Text = rows[row][column].ToString(), FontSize = 17 };
            _keyButtons[i].Classes.Set("current", (row, column) == (_keys.Row, _keys.Column));
        }
        _capitals.Text = _keys.Capitals switch
        {
            CapitalLetters.Off => "Capital",
            CapitalLetters.Next => "All capitals",
            _ => "Small letters",
        };
        _nextSet.Text = _keys.NextSetName;
    }

    private void ShowText()
    {
        if (_box is not { } box) return;
        var text = box.Text ?? "";
        if (box.PasswordChar != default && !box.RevealPassword) text = new string(box.PasswordChar, text.Length);
        text = text.Replace(' ', '\u00A0'); // a space at the end has no width
        var (start, end) = Selection(box);
        if (start == end) start = end = box.CaretIndex;
        (start, end) = (Math.Clamp(start, 0, text.Length), Math.Clamp(end, 0, text.Length));
        (Before.Text, SelectedText.Text, After.Text) = (text[..start], text[start..end], text[end..]);
        Selected.IsVisible = start != end;
        Caret.IsVisible = start == end;
        Dispatcher.UIThread.Post(ScrollToCaret, DispatcherPriority.Loaded); // once it is laid out
    }

    private void ScrollToCaret()
    {
        var at = Before.Bounds.Width + (Selected.IsVisible ? Selected.Bounds.Width : 0);
        var (from, width) = (TextScroll.Offset.X, TextScroll.Viewport.Width);
        if (at < from || at > from + width - 4) TextScroll.Offset = new Vector(Math.Max(0, at - width / 2), 0);
    }

    private static TextBlock HintText(string text = "") => new() { Text = text, Classes = { "caption" }, VerticalAlignment = VerticalAlignment.Center };

    private void AddHint(PadButton button, TextBlock text)
    {
        var name = new PadButtonName { VerticalAlignment = VerticalAlignment.Center };
        name.Bind(PadButtonName.TextProperty, new Binding(nameof(PadNamesInUse.Current))
        {
            Source = _names, Converter = new FuncValueConverter<PadNames, string>(names => names?.Of(button) ?? ""),
        });
        TextElement.SetFontSize(name, 12);
        TextElement.SetFontWeight(name, FontWeight.SemiBold);
        var hint = new Button
        {
            Classes = { "hint" },
            Focusable = false,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Children = { name, text },
            },
        };
        hint.Bind(AutomationProperties.NameProperty, text.GetObservable(TextBlock.TextProperty));
        hint.Click += (_, _) => Handle(button);
        Hints.Children.Add(hint);
    }
}
