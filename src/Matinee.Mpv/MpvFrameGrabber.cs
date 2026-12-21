using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Matinee.Core.Playback;
using Matinee.Core.Trickplay;

namespace Matinee.Mpv;

/// <summary>
/// A hidden libmpv that draws keyframes into memory for seek-bar previews. It never touches the playing instance and
/// reads the file over its own connection. Settings measured in the trickplay spike: FFmpeg's HTTP reader
/// (<c>lavf://</c>, mpv's curl reader reads megabytes ahead after every seek), no demuxer thread (a ~200 ms wait per
/// seek otherwise), no cache, keyframe seeks, software decoding on two threads (every decoder thread keeps frames of its
/// own: with one per core a 4K 10-bit file took some 700 MB, with two 240 MB and grabs about as fast). HDR files get a
/// tone-mapping filter, since the software renderer would blow them out.
/// One thread owns mpv: grabs queue up and run one at a time, in call order.
/// </summary>
public sealed class MpvFrameGrabber : IAsyncDisposable
{
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(30), FrameTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DefaultJoinTimeout = TimeSpan.FromSeconds(5);
    private const int MaxEventsPerIdle = 100;

    /// <summary>Scale first, so the tone mapping works on a small picture.</summary>
    internal const string ToneMapFilter =
        "lavfi=[scale=640:-2,zscale=transfer=linear:npl=100,format=gbrpf32le,zscale=primaries=bt709," +
        "tonemap=tonemap=hable:desat=0,zscale=transfer=bt709:matrix=bt709:range=tv,format=yuv420p]";

    private sealed record Job(Action Run, Action Abandon);

    private readonly MpvHandle _mpv;
    private readonly Action<string>? _log;
    private readonly TimeSpan _joinTimeout;
    private readonly BlockingCollection<Job> _jobs = new();
    private readonly Thread _thread;
    private readonly GCHandle _self;
    private nint _render;
    private int _updatePending;
    private int _disposed;
    private volatile bool _stopping;

    // Event state, touched only by the worker thread.
    private bool _fileLoaded, _restarted;
    private bool? _endedWithError;
    private (long Width, long Height) _size = (16, 9);

    private MpvFrameGrabber(MpvHandle mpv, Action<string>? log, TimeSpan joinTimeout)
    {
        _mpv = mpv;
        _log = log;
        _joinTimeout = joinTimeout;
        _self = GCHandle.Alloc(this);
        _thread = new Thread(Loop) { IsBackground = true, Name = "mpv previews" };
    }

    /// <summary>True once the open file turned out to be HDR (PQ or HLG): its frames are tone-mapped.</summary>
    public bool IsHdr { get; private set; }

    /// <summary>For tests: the underlying handle.</summary>
    internal MpvHandle Handle => _mpv;

    public static MpvFrameGrabber Create(Action<string>? log = null) => Create(log, DefaultJoinTimeout);

    /// <param name="joinTimeout">How long <see cref="DisposeAsync"/> waits in all (tests shorten it).</param>
    internal static MpvFrameGrabber Create(Action<string>? log, TimeSpan joinTimeout)
    {
        var mpv = MpvHandle.Create();
        MpvFrameGrabber? grabber = null;
        try
        {
            foreach (var (name, value) in Options) mpv.SetOption(name, value);
            mpv.Initialize();
            mpv.RequestLogMessages("warn");
            grabber = new MpvFrameGrabber(mpv, log, joinTimeout);
            grabber.CreateRenderContext();
            grabber._thread.Start();
            return grabber;
        }
        catch
        {
            if (grabber is not null)
            {
                if (grabber._render != 0) MpvRender.mpv_render_context_free(grabber._render);
                grabber._self.Free();
            }
            mpv.Dispose();
            throw;
        }
    }

    // config=no keeps a user mpv.conf out; never log-file (it would hold the Authorization header).
    private static readonly (string, string)[] Options =
    [
        ("config", "no"), ("terminal", "no"), ("input-default-bindings", "no"), ("load-scripts", "no"), ("ytdl", "no"),
        ("osc", "no"), ("vo", "libmpv"), ("hwdec", "no"), ("vd-lavc-threads", "2"), ("aid", "no"), ("sid", "no"), ("sub-auto", "no"),
        ("audio-file-auto", "no"), ("pause", "yes"), ("idle", "yes"), ("keep-open", "yes"), ("hr-seek", "no"),
        ("cache", "no"), ("demuxer-readahead-secs", "0"), ("demuxer-max-back-bytes", "0"), ("demuxer-thread", "no"),
    ];

    private unsafe void CreateRenderContext()
    {
        var api = Utf8("sw");
        fixed (byte* a = api)
        {
            var p = stackalloc MpvRender.Param[2];
            p[0] = new MpvRender.Param { Type = MpvRender.ParamApiType, Data = a };
            p[1] = default;
            nint ctx;
            Check(MpvRender.mpv_render_context_create(&ctx, _mpv.Pointer, p), "create the render context");
            _render = ctx;
        }
        MpvRender.mpv_render_context_set_update_callback(_render, (nint)(delegate* unmanaged<nint, void>)&OnUpdate,
            GCHandle.ToIntPtr(_self));
    }

    /// <summary>Called on mpv's render thread: only flags that a frame may be ready.</summary>
    [UnmanagedCallersOnly]
    private static void OnUpdate(nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is MpvFrameGrabber grabber) Volatile.Write(ref grabber._updatePending, 1);
    }

    /// <summary>Loads the stream and decodes its first frame. Throws <see cref="PlayerException"/> when it can't be
    /// opened.</summary>
    public Task OpenAsync(Uri stream, IReadOnlyDictionary<string, string> headers, CancellationToken ct) => Enqueue(() =>
    {
        _mpv.Command("change-list", "http-header-fields", "clr", "");
        foreach (var (name, value) in headers) _mpv.Command("change-list", "http-header-fields", "append", $"{name}: {value}");
        _mpv.SetProperty("vf", "");
        IsHdr = false;
        _fileLoaded = false;
        _endedWithError = null;
        Drain();
        DropPendingFrame();
        _restarted = false;
        _mpv.Command("loadfile", Address(stream), "replace");
        WaitUntil(() => _fileLoaded || _endedWithError is not null, OpenTimeout, "the stream to open", ct);
        if (!_fileLoaded) throw new PlayerException("Couldn't open the stream for previews.");
        // The load's own playback-restart too, not just a frame: left queued, the first grab would take it for its own.
        WaitForRestartAndFrame("the first frame", ct);
        if (_mpv.GetInt64("dwidth") is > 0 and var w && _mpv.GetInt64("dheight") is > 0 and var h) _size = (w, h);
        if (_mpv.GetString("video-params/gamma") is "pq" or "hlg")
        {
            IsHdr = true;
            _mpv.SetProperty("vf", ToneMapFilter);
        }
        return 0;
    }, ct);

    /// <summary>The keyframe at or before <paramref name="position"/>, <paramref name="width"/> pixels wide (height from
    /// the video's aspect, even). The frame carries the asked position.</summary>
    public Task<VideoFrame> GrabAsync(TimeSpan position, int width, CancellationToken ct) => Enqueue(() =>
    {
        // Nothing from an earlier load or seek may count for this one: a stale playback-restart would let the grab draw
        // the previous position's frame.
        Drain();
        DropPendingFrame();
        _restarted = false;
        _mpv.Command("seek", position.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture), "absolute+keyframes");
        WaitForRestartAndFrame($"a frame at {position}", ct);
        var height = Math.Max(2, (int)Math.Round(width * (double)_size.Height / _size.Width / 2) * 2);
        return Render(position, width, height);
    }, ct);

    private unsafe VideoFrame Render(TimeSpan position, int width, int height)
    {
        var stride = (width * 4 + 63) / 64 * 64; // 64-byte rows let mpv use its fast paths
        var size = (nuint)(stride * height);
        var buffer = NativeMemory.AlignedAlloc(size, 64);
        try
        {
            var dims = stackalloc int[2] { width, height };
            var s = (nuint)stride;
            fixed (byte* format = Utf8("bgr0"))
            {
                var p = stackalloc MpvRender.Param[5];
                p[0] = new MpvRender.Param { Type = MpvRender.ParamSwSize, Data = dims };
                p[1] = new MpvRender.Param { Type = MpvRender.ParamSwFormat, Data = format };
                p[2] = new MpvRender.Param { Type = MpvRender.ParamSwStride, Data = &s };
                p[3] = new MpvRender.Param { Type = MpvRender.ParamSwPointer, Data = buffer };
                p[4] = default;
                Check(MpvRender.mpv_render_context_render(_render, p), "draw a frame");
            }
            var bytes = new byte[(int)size];
            Marshal.Copy((nint)buffer, bytes, 0, bytes.Length);
            return new VideoFrame(position, width, height, stride, bytes);
        }
        finally
        {
            NativeMemory.AlignedFree(buffer);
        }
    }

    private static string Address(Uri stream) => stream.IsFile
        ? stream.LocalPath
        : stream.Scheme is "http" or "https" ? "lavf://" + stream.AbsoluteUri : stream.AbsoluteUri;

    // ---- The worker thread ----

    private Task<T> Enqueue<T>(Func<T> work, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new Job(
            () =>
            {
                if (ct.IsCancellationRequested)
                {
                    done.TrySetCanceled(ct);
                    return;
                }
                try
                {
                    done.TrySetResult(work());
                }
                catch (OperationCanceledException e)
                {
                    done.TrySetCanceled(e.CancellationToken);
                }
                catch (Exception e)
                {
                    done.TrySetException(e);
                }
            },
            () => done.TrySetException(new ObjectDisposedException(nameof(MpvFrameGrabber))));
        try
        {
            // Unbounded, so Add never waits. A cancelled job still goes in: it cancels its own task when it runs.
            _jobs.Add(job, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            throw new ObjectDisposedException(nameof(MpvFrameGrabber)); // disposed while adding
        }
        return done.Task;
    }

    private void Loop()
    {
        while (!_stopping)
        {
            if (_jobs.TryTake(out var job, 10)) job.Run();
            else
                // Drain what queued up (a log burst) before the next wait, capped so a flood can't starve the grabs.
                for (var i = 0; i < MaxEventsPerIdle && Pump(0); i++) { }
        }
    }

    /// <summary>Handles the next mpv event, if any, within <paramref name="timeoutSeconds"/>; false when there was none.</summary>
    private bool Pump(double timeoutSeconds)
    {
        var e = _mpv.WaitEvent(timeoutSeconds);
        switch (e.Id)
        {
            case MpvEventId.FileLoaded:
                _fileLoaded = true;
                break;
            case MpvEventId.EndFile:
                _endedWithError = e.EndReason == MpvEndFileReason.Error;
                break;
            case MpvEventId.PlaybackRestart:
                _restarted = true;
                break;
            case MpvEventId.LogMessage when e.LogText is not null:
                _log?.Invoke(MpvLog.Redact(e.LogText));
                break;
        }
        return e.Id != MpvEventId.None;
    }

    private void WaitUntil(Func<bool> done, TimeSpan timeout, string what, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!done())
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            ct.ThrowIfCancellationRequested();
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Timed out waiting for {what}.");
            Pump(0.005);
        }
    }

    /// <summary>Waits for mpv's playback-restart after a load or a seek. mpv sends it once the new frame has been shown,
    /// and with this render API "shown" means drawn by us: every frame mpv offers meanwhile is drawn (and dropped), so
    /// the frame that's current when the restart arrives is the new position's.</summary>
    private void WaitForRestartAndFrame(string what, CancellationToken ct) =>
        WaitUntil(() =>
        {
            if (TakeFrame()) Render(TimeSpan.Zero, 16, 16);
            return _restarted;
        }, FrameTimeout, what, ct);

    /// <summary>Handles every event already queued, so a later wait sees only what happens after it starts.</summary>
    private void Drain()
    {
        while (Pump(0)) { }
    }

    private bool TakeFrame() =>
        Interlocked.Exchange(ref _updatePending, 0) == 1 && (MpvRender.mpv_render_context_update(_render) & MpvRender.UpdateFrame) != 0;

    private void DropPendingFrame()
    {
        Interlocked.Exchange(ref _updatePending, 0);
        MpvRender.mpv_render_context_update(_render);
    }

    /// <summary>Stops the worker (pending grabs fail with <see cref="ObjectDisposedException"/>), then frees the render
    /// context and destroys mpv, all within the join timeout (5 s by default); whatever is still running then finishes in the background.
    /// Idempotent.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stopping = true;
        _jobs.CompleteAdding();
        _mpv.Wakeup();
        var watch = Stopwatch.StartNew();
        var joined = await Task.Run(() => _thread.Join(_joinTimeout)).ConfigureAwait(false);
        while (_jobs.TryTake(out var job)) job.Abandon();
        // Freeing mpv (mpv_terminate_destroy) can be slow too, so it shares the same bound: whatever is left of it
        // after the join, or none when the worker is still running. Past the bound it finishes in the background.
        var destroy = Task.Run(() =>
        {
            if (!joined) _thread.Join();
            Destroy();
        });
        var left = joined ? _joinTimeout - watch.Elapsed : TimeSpan.Zero;
        if (left <= TimeSpan.Zero) return;
        try
        {
            await destroy.WaitAsync(left).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
    }

    /// <summary>Test hook: runs at the start of the teardown that frees mpv (a test makes it hang).</summary>
    internal Action? BeforeDestroy { get; set; }

    private void Destroy()
    {
        BeforeDestroy?.Invoke();
        MpvRender.mpv_render_context_free(_render); // before the core goes
        _render = 0;
        _mpv.Dispose();
        _self.Free();
        _jobs.Dispose();
    }

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    private static void Check(int error, string what)
    {
        if (error < 0) throw new MpvException($"Couldn't {what}: {MpvHandle.ErrorString(error)}", error);
    }
}
