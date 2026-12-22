using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Profiles;
using Matinee.App.Theming;
using Matinee.Core.Settings;

namespace Matinee.App.Tests;

/// <summary>Every theme can be read: text on each background it is used on, and the bar that marks the open page.</summary>
public sealed class ThemeColorTests
{
    private const double Text = 4.5, Mark = 3; // WCAG 2.2 AA

    public static TheoryData<AppTheme> ThemesWithColors => [.. Themes.All.Where(t => t.Variant != ThemeVariant.Default).Select(t => t.Theme)];

    [AvaloniaTheory]
    [MemberData(nameof(ThemesWithColors))]
    public void TextAndMarksStandOutFromTheirBackground(AppTheme theme)
    {
        string[] pages = ["Bg", "Rail", "Surface", "SurfaceHover"];
        (string[] Fronts, string[] Backs, double Least)[] pairs =
        [
            (["Text", "TextMuted", "AccentInk", "AccentInkHover", "Danger", "DangerHover"], pages, Text),
            (["OnAccent"], ["Accent", "AccentHover"], Text),
            (["AccentLine"], ["Rail", "Surface"], Mark),
        ];

        var tooFaint =
            from pair in pairs
            from front in pair.Fronts
            from back in pair.Backs
            let ratio = Contrast(ColorOf(front, theme), ColorOf(back, theme))
            where ratio < pair.Least
            select $"{front} on {back}: {ratio:0.00}, needs {pair.Least}";

        Assert.Empty(tooFaint);
    }

    /// <summary>Sliders, checkboxes, text boxes and default buttons are Fluent's own: they turned blue in the light theme.</summary>
    [AvaloniaTheory]
    [MemberData(nameof(ThemesWithColors))]
    public void StockControlsTakeTheThemesAccent(AppTheme theme) =>
        Assert.Equal(ColorOf("Accent", theme), Resource("SystemControlHighlightAccentBrush", theme));

    /// <summary>"Play now", "Skip intro", "Save": the app's own text colour won over the button's, near-white on amber.</summary>
    [AvaloniaTheory]
    [MemberData(nameof(ThemesWithColors))]
    public void AnAccentButtonsLabelTakesTheColorMadeForIt(AppTheme theme)
    {
        var plain = new Button { Classes = { "accent" }, Content = "Play now" };
        var own = new Button { Classes = { "accent" }, Content = new TextBlock { Text = "Skip intro" } };
        new Window { RequestedThemeVariant = Themes.Of(theme).Variant, Content = new StackPanel { Children = { plain, own } } }.Show();
        Dispatcher.UIThread.RunJobs();

        foreach (var button in new[] { plain, own })
            Assert.Equal(ColorOf("OnAccent", theme),
                Assert.IsAssignableFrom<ISolidColorBrush>(button.GetVisualDescendants().OfType<TextBlock>().Single().Foreground).Color);
    }

    /// <summary>A movie's or show's page: its grey text and links lie on the picture, which can be black.</summary>
    [AvaloniaFact]
    public void DarkTextStandsOutWhereADarkPictureFadesIntoThePage()
    {
        Assert.True(Application.Current!.TryGetResource("BackdropFadeBrush", ThemeVariant.Light, out var brush));
        var fade = Assert.IsType<LinearGradientBrush>(brush);
        // The highest line (above a title of two lines) starts 235 pixels down the 380 of the picture.
        var text = (235 / 380.0 - fade.StartPoint.Point.Y) / (1 - fade.StartPoint.Point.Y);
        var veil = fade.GradientStops.Where(s => s.Offset <= text).MaxBy(s => s.Offset)!.Color;
        byte OnBlack(byte channel) => (byte)(channel * veil.A / 255);
        var back = Color.FromRgb(OnBlack(veil.R), OnBlack(veil.G), OnBlack(veil.B));

        foreach (var front in new[] { "Text", "TextMuted", "AccentInk" })
            Assert.InRange(Contrast(ColorOf(front, AppTheme.Light), back), Text, 21);
    }

    [AvaloniaTheory]
    [MemberData(nameof(ThemesWithColors))]
    public void ThePencilStandsOutOnTheDimmedPictureOfAProfile(AppTheme theme)
    {
        var picker = new ProfilePickerViewModel(new FakeProfiles(), new ProfilesRequest(true, null));
        var window = new Window { RequestedThemeVariant = Themes.Of(theme).Variant, Content = new ProfilePickerView { DataContext = picker } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var pencil = window.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First(p => p.Name == "EditMark");
        var scrim = Assert.IsAssignableFrom<ISolidColorBrush>(((Border)pencil.Parent!).Background).Color;

        Assert.InRange(Contrast(Assert.IsAssignableFrom<ISolidColorBrush>(pencil.Stroke).Color, Color.FromRgb(scrim.R, scrim.G, scrim.B)), Text, 21);
        window.Close();
    }

    [AvaloniaFact]
    public void TheAppShowsTheThemeInUseAndEachChangeOfIt()
    {
        var app = (App)Application.Current!;
        var before = app.RequestedThemeVariant;
        var theme = new ThemeService();
        theme.Use(AppTheme.Light);
        try
        {
            app.Follow(theme);
            Assert.Equal(ThemeVariant.Light, app.RequestedThemeVariant);

            theme.Use(AppTheme.Dark);
            Assert.Equal(ThemeVariant.Dark, app.RequestedThemeVariant);
        }
        finally
        {
            app.RequestedThemeVariant = before;
        }
    }

    private static Color ColorOf(string token, AppTheme theme) => Resource(token + "Brush", theme);

    private static Color Resource(string key, AppTheme theme)
    {
        Assert.True(Application.Current!.TryGetResource(key, Themes.Of(theme).Variant, out var brush), $"{theme} has no {key}");
        return Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
    }

    private static double Contrast(Color a, Color b)
    {
        var (light, dark) = (Math.Max(Luminance(a), Luminance(b)), Math.Min(Luminance(a), Luminance(b)));
        return (light + 0.05) / (dark + 0.05);
    }

    private static double Luminance(Color c)
    {
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

        static double Linear(byte channel)
        {
            var v = channel / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
    }
}
