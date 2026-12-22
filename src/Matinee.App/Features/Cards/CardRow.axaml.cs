using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Matinee.App.Focusing;

namespace Matinee.App.Features.Cards;

/// <summary>
/// A horizontal card row: opens scrolled so <see cref="FocusIndex"/> is the first visible card (order never changes)
/// and has hover arrows that page by whole cards (see <see cref="RowScroll"/>).
/// </summary>
public partial class CardRow : UserControl, INavItems
{
    /// <summary>Gap between cards, as the right margin of each item container.</summary>
    public const double Spacing = 16;

    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<CardRow, IEnumerable?>(nameof(ItemsSource));
    public static readonly StyledProperty<IDataTemplate?> ItemTemplateProperty =
        AvaloniaProperty.Register<CardRow, IDataTemplate?>(nameof(ItemTemplate));
    public static readonly StyledProperty<double> ItemWidthProperty =
        AvaloniaProperty.Register<CardRow, double>(nameof(ItemWidth), 200);
    public static readonly StyledProperty<double> ImageHeightProperty =
        AvaloniaProperty.Register<CardRow, double>(nameof(ImageHeight), 100);
    public static readonly StyledProperty<int?> FocusIndexProperty =
        AvaloniaProperty.Register<CardRow, int?>(nameof(FocusIndex));

    private INotifyCollectionChanged? _observed;
    private bool _focusPending = true;
    private bool _attached;

    public CardRow()
    {
        InitializeComponent();
        Scroller.ScrollChanged += (_, _) => UpdateArrows();
        Scroller.LayoutUpdated += (_, _) => ApplyPendingFocus();
        UpdateArrowPosition();
    }

    public IEnumerable? ItemsSource { get => GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }
    public IDataTemplate? ItemTemplate { get => GetValue(ItemTemplateProperty); set => SetValue(ItemTemplateProperty, value); }
    public double ItemWidth { get => GetValue(ItemWidthProperty); set => SetValue(ItemWidthProperty, value); }
    /// <summary>Height of the card images; only used to centre the arrows on them.</summary>
    public double ImageHeight { get => GetValue(ImageHeightProperty); set => SetValue(ImageHeightProperty, value); }
    /// <summary>Index of the card to show first; null leaves the row at its start.</summary>
    public int? FocusIndex { get => GetValue(FocusIndexProperty); set => SetValue(FocusIndexProperty, value); }

    // ---- The keyboard: a row is one line of cards ----

    int INavItems.Count => Items.ItemCount;
    int INavItems.Columns => Math.Max(Items.ItemCount, 1);
    int INavItems.LinesPerPage => 1;

    IEnumerable<(int Index, InputElement Control)> INavItems.InView => Items.GetRealizedContainers()
        .Where(c => c.Bounds.X >= Scroller.Offset.X - 1 && c.Bounds.X + ItemWidth <= Scroller.Offset.X + Scroller.Viewport.Width + 1)
        .Select(c => (Index: Items.IndexFromContainer(c), Control: CardIn(c)))
        .Where(c => c.Control is not null)
        .OrderBy(c => c.Index)
        .Select(c => (c.Index, c.Control!));

    int INavItems.IndexOf(Visual control) =>
        control.GetSelfAndVisualAncestors().OfType<Control>().Select(Items.IndexFromContainer).FirstOrDefault(i => i >= 0, -1);

    string? INavItems.IdAt(int index) => IdOf(Items.Items[index]);

    int INavItems.IndexOfId(string id) => Items.Items.ToList().FindIndex(i => IdOf(i) == id);

    InputElement? INavItems.Build(int index)
    {
        Items.ScrollIntoView(index);
        return Items.ContainerFromIndex(index) is { } container ? CardIn(container) : null;
    }

    private static InputElement? CardIn(Control container) => container.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(c => c.Focusable);

    private static string? IdOf(object? item) => item switch
    {
        MediaCardViewModel card => card.Item.Id,
        PersonCardViewModel person => person.Person.Id,
        _ => null,
    };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty)
        {
            Unobserve();
            _observed = change.NewValue as INotifyCollectionChanged;
            if (_attached) Observe();
            _focusPending = true;
        }
        else if (change.Property == FocusIndexProperty)
            _focusPending = true;
        else if (change.Property == ImageHeightProperty)
            UpdateArrowPosition();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Observe();
        _focusPending = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        Unobserve();
    }

    private void Observe()
    {
        if (_observed != null) _observed.CollectionChanged += OnItemsChanged;
    }

    private void Unobserve()
    {
        if (_observed != null) _observed.CollectionChanged -= OnItemsChanged;
    }

    // Only a reload (Reset, or the first Add into an empty collection) re-arms the focus; edits while the user is
    // scrolled must not jump the row back.
    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset
            || (e.Action == NotifyCollectionChangedAction.Add && sender is ICollection c && c.Count == (e.NewItems?.Count ?? 0)))
            _focusPending = true;
    }

    private void ApplyPendingFocus()
    {
        if (!_focusPending || Scroller.Extent.Width <= 0) return;
        _focusPending = false;
        if (FocusIndex is not { } index) return;
        var x = RowScroll.FocusOffset(index, ItemWidth, Spacing, Scroller.Viewport.Width, Scroller.Extent.Width);
        Scroller.Offset = new Vector(x, 0);
    }

    private void UpdateArrowPosition()
    {
        var top = 4 + ImageHeight / 2 - 20;
        BackArrow.Margin = new Thickness(4, top, 0, 0);
        ForwardArrow.Margin = new Thickness(0, top, 4, 0);
    }

    private void UpdateArrows()
    {
        var s = Scroller;
        BackArrow.IsVisible = RowScroll.CanGoBack(s.Offset.X);
        ForwardArrow.IsVisible = RowScroll.CanGoForward(s.Offset.X, s.Viewport.Width, s.Extent.Width);
    }

    private void OnBack(object? sender, RoutedEventArgs e) =>
        Scroller.Offset = new Vector(
            RowScroll.Back(Scroller.Offset.X, Scroller.Viewport.Width, Scroller.Extent.Width, ItemWidth, Spacing), 0);

    private void OnForward(object? sender, RoutedEventArgs e) =>
        Scroller.Offset = new Vector(
            RowScroll.Forward(Scroller.Offset.X, Scroller.Viewport.Width, Scroller.Extent.Width, ItemWidth, Spacing), 0);
}
