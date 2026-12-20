using Avalonia;
using Matinee.App.Platform.Windows;

namespace Matinee.App.Tests;

public class OverlayPlacementTests
{
    [Fact]
    public void CoversTheWholeClient() =>
        Assert.Equal(new PixelRect(100, 200, 1920, 1200),
            OverlayPlacement.Compute(new PixelPoint(100, 200), new PixelSize(1920, 1200), scaling: 1.5));

    [Fact]
    public void TinyClientNeverGivesNegativeSize() =>
        Assert.Equal(new PixelRect(10, 10, 0, 0),
            OverlayPlacement.Compute(new PixelPoint(0, 0), new PixelSize(16, 16), scaling: 1.25, offScreenMargin: new Thickness(8)));

    [Fact]
    public void MaximizedWindowSkipsTheOffScreenMargin() =>
        // Maximized with an extended client area: the client rect overhangs the screen by the resize frame.
        Assert.Equal(new PixelRect(0, 0, 2560, 1369),
            OverlayPlacement.Compute(new PixelPoint(-10, -10), new PixelSize(2580, 1389), scaling: 1.25,
                offScreenMargin: new Thickness(8)));
}
