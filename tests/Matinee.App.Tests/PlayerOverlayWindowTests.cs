using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Matinee.App.Features.Player;

namespace Matinee.App.Tests;

public class PlayerOverlayWindowTests
{
    [AvaloniaFact]
    public void ClosingTheOverlayClosesTheMainWindowInstead()
    {
        // Alt+F4 while the overlay has focus would otherwise close only the controls and leave the video playing.
        var main = new Window();
        var mainClosing = 0;
        main.Closing += (_, e) =>
        {
            mainClosing++;
            e.Cancel = true; // keep it open for the assertions
        };
        main.Show();
        var overlay = new PlayerOverlayWindow();
        overlay.Show(main);

        overlay.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.True(overlay.IsVisible);
        Assert.Equal(1, mainClosing);
    }

    [AvaloniaFact]
    public void OverlayClosesWhenAllowed()
    {
        var main = new Window();
        main.Show();
        var overlay = new PlayerOverlayWindow();
        overlay.Show(main);

        overlay.AllowClose = true;
        overlay.Close();

        Assert.False(overlay.IsVisible);
    }

    [AvaloniaFact]
    public void OverlayClosesWithItsOwner()
    {
        var main = new Window();
        main.Show();
        var overlay = new PlayerOverlayWindow();
        overlay.Show(main);

        main.Close();

        Assert.False(overlay.IsVisible);
        Assert.False(main.IsVisible);
    }

    /// <summary>The controls are drawn over the video: a light theme's dark icons would be lost on it.</summary>
    [AvaloniaFact]
    public void TheControlsStayDarkInALightApp()
    {
        var app = Avalonia.Application.Current!;
        var before = app.RequestedThemeVariant;
        app.RequestedThemeVariant = ThemeVariant.Light;
        try
        {
            var overlay = new PlayerOverlayWindow();
            overlay.Show();

            Assert.Equal(ThemeVariant.Dark, overlay.ActualThemeVariant);
            overlay.Close();
        }
        finally
        {
            app.RequestedThemeVariant = before;
        }
    }

    [AvaloniaFact]
    public void OverlayIsSeeThroughSoTheVideoShows()
    {
        // The theme gives every Window an opaque background; the overlay must override it (1/255 alpha: invisible,
        // but still hit-tested), or it covers the video with a solid colour.
        var overlay = new PlayerOverlayWindow();
        overlay.Show();
        Dispatcher.UIThread.RunJobs();

        var brush = Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(overlay.Background);
        Assert.True(brush.Color.A <= 1, $"overlay background alpha is {brush.Color.A}");
        overlay.Close();
    }
}
