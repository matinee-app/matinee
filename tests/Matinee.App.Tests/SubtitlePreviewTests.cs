using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Settings;
using Matinee.Core.Settings;

namespace Matinee.App.Tests;

public sealed class SubtitlePreviewTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    private static SubtitlePreview Rendered(SubtitleStyle style, double scale = 1.0)
    {
        var preview = new SubtitlePreview { Width = 480, Height = 270, SubtitleStyle = style, Scale = scale };
        var window = new Window { Width = 600, Height = 400, Content = preview };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame(); // runs Render
        window.Close();
        return preview;
    }

    [AvaloniaFact]
    public void PositionMovesTheLine()
    {
        var bottom = Rendered(SubtitleStyle.Default).TextBounds;
        var top = Rendered(SubtitleStyle.Default with { Position = 0 }).TextBounds;

        Assert.True(bottom.Bottom > 240 && bottom.Bottom <= 270, $"bottom line at {bottom}");
        Assert.True(top.Top < 30, $"top line at {top}");
    }

    [AvaloniaFact]
    public void ScaleGrowsTheText()
    {
        var normal = Rendered(SubtitleStyle.Default).TextBounds;
        var big = Rendered(SubtitleStyle.Default, scale: 2).TextBounds;

        Assert.True(big.Height > normal.Height * 1.5, $"{normal.Height} → {big.Height}");
    }

    [AvaloniaFact]
    public void BoxShadowAndOddFontStillRender()
    {
        var preview = Rendered(SubtitleStyle.Default with
        {
            BackgroundBox = true, ShadowOffset = 2, OutlineSize = 0, Font = "No Such Font", TextColor = "#80FFFF00",
        });

        Assert.True(preview.TextBounds.Width > 0);
    }

    [AvaloniaFact]
    public async Task SettingsCardShowsThePreviewAndFollowsChanges()
    {
        var page = new SettingsViewModel(_f.Context) { Category = SettingsCategory.AudioAndSubtitles };
        await page.OnNavigatedToAsync(CancellationToken.None);
        var window = new Window { Width = 1280, Height = 2400, Content = new SettingsView { DataContext = page } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var preview = window.GetVisualDescendants().OfType<SubtitlePreview>().Single();
        page.SubtitleStyle.Position = 50;
        page.SubtitleStyle.BackgroundBox = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(50, preview.SubtitleStyle.Position);
        Assert.True(preview.SubtitleStyle.BackgroundBox);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Subtitle style");
        // The colour pickers' swatches: the hex string becomes a brush.
        var swatches = window.GetVisualDescendants().OfType<Border>().Where(b => b.DataContext is ColorChoice && b.Width == 14).ToList();
        Assert.Equal(2, swatches.Count);
        Assert.All(swatches, s => Assert.Equal(Avalonia.Media.Color.Parse(((ColorChoice)s.DataContext!).Hex),
            Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(s.Background).Color));
        await page.PendingSave!;
        window.Close();
    }
}
