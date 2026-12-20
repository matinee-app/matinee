using Avalonia;

namespace Matinee.App.Platform.Windows;

/// <summary>Where the controls overlay goes, in physical screen pixels: the main window's client area (the system
/// title bar is outside it). Physical pixels avoid any DIP conversion between two windows that can sit on monitors with different DPI.</summary>
public static class OverlayPlacement
{
    /// <param name="offScreenMargin">The part of the client area outside the screen (DIPs), as Avalonia reports it
    /// (<c>Window.OffScreenMargin</c>; zero unless the window extends its client area into the frame). Avalonia insets
    /// its content by this much, so the overlay does too.</param>
    public static PixelRect Compute(PixelPoint clientOrigin, PixelSize clientSize, double scaling,
        Thickness offScreenMargin = default)
    {
        int Px(double dip) => (int)Math.Round(dip * scaling);
        var (left, top, right, bottom) = (Px(offScreenMargin.Left), Px(offScreenMargin.Top), Px(offScreenMargin.Right), Px(offScreenMargin.Bottom));
        var width = Math.Max(0, clientSize.Width - left - right);
        var height = Math.Max(0, clientSize.Height - top - bottom);
        return new PixelRect(clientOrigin.X + left, clientOrigin.Y + top, width, height);
    }
}
