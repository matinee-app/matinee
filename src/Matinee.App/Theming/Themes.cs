using Avalonia.Styling;
using Matinee.Core.Settings;

namespace Matinee.App.Theming;

/// <summary>A theme as Settings offers it, and the set of colours in <c>Theme/Colors.axaml</c> it stands for.</summary>
public sealed record ThemeOption(AppTheme Theme, string Label, ThemeVariant Variant);

/// <summary>The themes to choose from. How to add one: see <c>Theme/Colors.axaml</c>.</summary>
public static class Themes
{
    /// <summary>In the order Settings lists them. The first follows the operating system, on every platform Avalonia runs on.</summary>
    public static IReadOnlyList<ThemeOption> All { get; } =
    [
        new(AppTheme.System, "Same as system", ThemeVariant.Default),
        new(AppTheme.Light, "Light", ThemeVariant.Light),
        new(AppTheme.Dark, "Dark", ThemeVariant.Dark),
    ];

    public static ThemeOption Of(AppTheme theme) => All.FirstOrDefault(option => option.Theme == theme) ?? All[0];
}
