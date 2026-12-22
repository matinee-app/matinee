using Avalonia;
using Avalonia.Controls;

namespace Matinee.App.Focusing;

public enum NavGroupKind
{
    None,

    /// <summary>Cards or rows that may not exist yet, by number: the control is an <see cref="INavItems"/> or has one in
    /// <see cref="NavGroup.ItemsProperty"/>.</summary>
    Items,

    /// <summary>A column of controls: up and down.</summary>
    List,

    /// <summary>A toolbar or a set of links: any arrow, to the nearest.</summary>
    Cluster,
}

/// <summary>Declares the parts of a page that Tab stops at once and the arrows move through (see
/// <see cref="FocusNavigator"/>).</summary>
public static class NavGroup
{
    public static readonly AttachedProperty<NavGroupKind> KindProperty =
        AvaloniaProperty.RegisterAttached<Control, NavGroupKind>("Kind", typeof(NavGroup));

    /// <summary>Tells the group apart after a reload has built it anew (Home's rows).</summary>
    public static readonly AttachedProperty<string?> IdProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Id", typeof(NavGroup));

    /// <summary>On a page's view: the page's keys are the navigator's.</summary>
    public static readonly AttachedProperty<bool> IsPageProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsPage", typeof(NavGroup));

    /// <summary>Where the focus is when the page opens; of several, the first that shows and can be used. In a list, where
    /// entering it always goes: the entry of the open page.</summary>
    public static readonly AttachedProperty<bool> IsStartProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsStart", typeof(NavGroup));

    /// <summary>Where Down (or Up) goes from here, instead of to the nearest.</summary>
    public static readonly AttachedProperty<Control?> DownProperty =
        AvaloniaProperty.RegisterAttached<Control, Control?>("Down", typeof(NavGroup));

    /// <inheritdoc cref="DownProperty"/>
    public static readonly AttachedProperty<Control?> UpProperty =
        AvaloniaProperty.RegisterAttached<Control, Control?>("Up", typeof(NavGroup));

    /// <summary>Where Right goes from here, instead of to the nearest: a group or a region.</summary>
    public static readonly AttachedProperty<Control?> RightProperty =
        AvaloniaProperty.RegisterAttached<Control, Control?>("Right", typeof(NavGroup));

    /// <summary>For everything in here: where Left goes once nothing is beside it. Up and Down never go there.</summary>
    public static readonly AttachedProperty<Control?> LeftProperty =
        AvaloniaProperty.RegisterAttached<Control, Control?>("Left", typeof(NavGroup), inherits: true);

    /// <summary>A part of the page with groups of its own, beside another part: it is entered from the side, never with Up or
    /// Down, and remembers where the focus was in it.</summary>
    public static readonly AttachedProperty<bool> IsRegionProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsRegion", typeof(NavGroup));

    /// <summary>On what scrolls under the Back button: how much of its top that takes, where the focus wouldn't be seen.</summary>
    public static readonly AttachedProperty<double> CoveredTopProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("CoveredTop", typeof(NavGroup), inherits: true);

    /// <summary>The items of a group that isn't an <see cref="INavItems"/> itself.</summary>
    public static readonly AttachedProperty<INavItems?> ItemsProperty =
        AvaloniaProperty.RegisterAttached<Control, INavItems?>("Items", typeof(NavGroup));

    private static readonly AttachedProperty<int> LastIndexProperty =
        AvaloniaProperty.RegisterAttached<Control, int>("LastIndex", typeof(NavGroup), -1);

    private static readonly AttachedProperty<WeakReference<Control>?> LastMemberProperty =
        AvaloniaProperty.RegisterAttached<Control, WeakReference<Control>?>("LastMember", typeof(NavGroup));

    public static NavGroupKind GetKind(Control control) => control.GetValue(KindProperty);
    public static void SetKind(Control control, NavGroupKind value) => control.SetValue(KindProperty, value);
    public static string? GetId(Control control) => control.GetValue(IdProperty);
    public static void SetId(Control control, string? value) => control.SetValue(IdProperty, value);
    public static bool GetIsPage(Control control) => control.GetValue(IsPageProperty);
    public static void SetIsPage(Control control, bool value) => control.SetValue(IsPageProperty, value);
    public static bool GetIsStart(Control control) => control.GetValue(IsStartProperty);
    public static void SetIsStart(Control control, bool value) => control.SetValue(IsStartProperty, value);
    public static Control? GetDown(Control control) => control.GetValue(DownProperty);
    public static void SetDown(Control control, Control? value) => control.SetValue(DownProperty, value);
    public static Control? GetUp(Control control) => control.GetValue(UpProperty);
    public static void SetUp(Control control, Control? value) => control.SetValue(UpProperty, value);
    public static Control? GetRight(Control control) => control.GetValue(RightProperty);
    public static void SetRight(Control control, Control? value) => control.SetValue(RightProperty, value);
    public static Control? GetLeft(Control control) => control.GetValue(LeftProperty);
    public static void SetLeft(Control control, Control? value) => control.SetValue(LeftProperty, value);
    public static bool GetIsRegion(Control control) => control.GetValue(IsRegionProperty);
    public static void SetIsRegion(Control control, bool value) => control.SetValue(IsRegionProperty, value);
    public static double GetCoveredTop(Control control) => control.GetValue(CoveredTopProperty);
    public static void SetCoveredTop(Control control, double value) => control.SetValue(CoveredTopProperty, value);
    public static INavItems? GetItems(Control control) => control.GetValue(ItemsProperty);
    public static void SetItems(Control control, INavItems? value) => control.SetValue(ItemsProperty, value);

    /// <summary>The group shows something else now: it is entered as if for the first time.</summary>
    public static void ForgetPlace(Control group)
    {
        group.ClearValue(LastIndexProperty);
        group.ClearValue(LastMemberProperty);
    }

    internal static int GetLastIndex(Control group) => group.GetValue(LastIndexProperty);
    internal static void SetLastIndex(Control group, int value) => group.SetValue(LastIndexProperty, value);
    internal static WeakReference<Control>? GetLastMember(Control group) => group.GetValue(LastMemberProperty);
    internal static void SetLastMember(Control group, WeakReference<Control>? value) => group.SetValue(LastMemberProperty, value);
}
