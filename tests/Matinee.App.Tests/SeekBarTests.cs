using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Matinee.App.Features.Player;

namespace Matinee.App.Tests;

public sealed class SeekBarTests
{
    /// <summary>Another window taking the mouse mid-drag: no release and no leave follow.</summary>
    [AvaloniaFact]
    public void LosingTheMouseMidDragHidesThePreviewAndDoesNotSeek()
    {
        double? hovered = null;
        var seeks = 0;
        IPointer? pointer = null;
        var bar = new SeekBar
        {
            HoverCommand = new RelayCommand<double?>(f => hovered = f),
            SeekCommand = new RelayCommand<double>(_ => seeks++),
        };
        bar.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
        var window = new Window { Width = 400, Height = 100, Content = bar };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.MouseMove(new Point(100, 50));
        window.MouseDown(new Point(100, 50), MouseButton.Left);
        window.MouseMove(new Point(200, 50));
        Assert.Equal(0.5, hovered);

        pointer!.Capture(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Null(hovered);
        Assert.Equal(0, seeks);
    }
}
