#if DEBUG
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Matinee.App.Diagnostics;
using Matinee.App.Platform.Windows;

namespace Matinee.App.Features.Player;

/// <summary>The parts of a picture of the player, for the screenshot scripts, which run Matinee on a desktop nobody sees: the
/// video is black in a capture there, a capture of the controls has no transparency, and no pointer can stay over the seek
/// bar. A window message asks for each. Never in a Release build.</summary>
internal static class PlayerPicture
{
    private const uint Message = 0x8000 + 78; // WM_APP + 78
    private const int Save = 0, HoverSeekBar = 1;

    /// <summary>Writes <c>controls.png</c> and <c>frame.png</c> to <paramref name="folder"/> when asked.</summary>
    [SupportedOSPlatform("windows")]
    public static void TakeRequests(Window main, string folder) =>
        WndProcHookChain.Add(main, (nint _, uint msg, nint wParam, nint lParam, ref bool handled) =>
        {
            if (msg != Message) return 0;
            if (main.OwnedWindows.OfType<PlayerOverlayWindow>().FirstOrDefault() is not { DataContext: PlayerViewModel player } controls) return 0;
            if (wParam == HoverSeekBar) player.OnSeekHover((int)lParam / 1000.0); // thousandths of the bar
            else if (wParam == Save) SaveAsync(controls, player, folder).Forget();
            return 0;
        });

    private static async Task SaveAsync(Window controls, PlayerViewModel player, string folder)
    {
        Directory.CreateDirectory(folder);
        var scaling = controls.RenderScaling;
        using (var picture = new RenderTargetBitmap(PixelSize.FromSize(controls.ClientSize, scaling), new Vector(96 * scaling, 96 * scaling)))
        {
            picture.Render(controls);
            picture.Save(Path.Combine(folder, "controls.png"), new PngBitmapEncoderOptions());
        }
        // Last: the script waits for it. Moved into place whole.
        var part = Path.Combine(folder, "part.png");
        await player.SaveFrameToAsync(part);
        File.Move(part, Path.Combine(folder, "frame.png"), overwrite: true);
    }
}

public sealed partial class PlayerViewModel
{
    internal Task SaveFrameToAsync(string path) => _player?.SaveFrameAsync(path) ?? Task.CompletedTask;
}
#endif
