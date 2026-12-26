using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;

namespace Matinee.App.Tests;

/// <summary>What the mouse does to the player's controls while a video plays.</summary>
public sealed class PlayerAutoHideTests : IDisposable
{
    private readonly PlayerOverlayFixture _f = new();

    public void Dispose() => _f.Dispose();

    private void Mouse(double x)
    {
        _f.Window.MouseMove(new Point(x, 360));
        PlayerOverlayFixture.Pump();
    }

    private void Wait(double seconds)
    {
        _f.Time.Advance(TimeSpan.FromSeconds(seconds));
        PlayerOverlayFixture.Pump();
    }

    [AvaloniaTheory]
    [InlineData(0)] // Windows sends moves to a mouse at rest
    [InlineData(1)] // a sensor that trembles
    public async Task AMouseAtRestLetsTheControlsHideAndStayHidden(double tremble)
    {
        await _f.StartAsync();
        Mouse(640);
        Wait(2);
        Mouse(640 + tremble);
        Wait(1.5);
        Assert.False(_f.Vm.ControlsVisible); // hidden on time

        Mouse(640);
        Mouse(640 + tremble);
        Assert.False(_f.Vm.ControlsVisible);

        for (var x = 641; x <= 650; x++) Mouse(x); // slow, but on its way
        Assert.True(_f.Vm.ControlsVisible);
    }
}
