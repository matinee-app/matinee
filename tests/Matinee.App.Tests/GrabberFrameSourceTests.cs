using Matinee.App.Playback;
using Matinee.Mpv;

namespace Matinee.App.Tests;

public sealed class GrabberFrameSourceTests
{
    /// <summary>Starting an mpv takes a while. The player closes its previews on the UI thread, which mustn't wait.</summary>
    [WindowsFact("starts a real mpv")]
    public async Task ClosingWhileMpvStartsDoesNotWaitForIt()
    {
        using var starting = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        MpvFrameGrabber? made = null;
        var source = new GrabberFrameSource(() =>
        {
            starting.Set();
            go.Wait();
            return made = MpvFrameGrabber.Create();
        }, new Uri("http://127.0.0.1:9/nothing"), new Dictionary<string, string>(), 240);
        var open = Task.Run(() => source.OpenAsync(CancellationToken.None));
        Assert.True(starting.Wait(TimeSpan.FromSeconds(10)));

        try
        {
            await Task.Run(() => source.DisposeAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            go.Set();
        }

        // The mpv that came too late is closed too, and whoever waited for it hears so.
        await Assert.ThrowsAsync<ObjectDisposedException>(() => open.WaitAsync(TimeSpan.FromSeconds(10)));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => made!.GrabAsync(TimeSpan.Zero, 240, CancellationToken.None));
    }
}
