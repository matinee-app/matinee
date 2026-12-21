using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Matinee.Mpv;

/// <summary>
/// One libmpv instance. libmpv is thread-safe, except that <see cref="WaitEvent"/> must only be called from one thread.
/// <see cref="Dispose"/> blocks until mpv has shut down, so callers run it off the UI thread.
/// </summary>
public sealed unsafe class MpvHandle : IDisposable
{
    private nint _ctx;

    private MpvHandle(nint ctx) => _ctx = ctx;

    /// <summary>Creates an uninitialized instance. A missing libmpv-2.dll surfaces as <see cref="DllNotFoundException"/>.</summary>
    public static MpvHandle Create()
    {
        var ctx = MpvNative.mpv_create();
        if (ctx == 0) throw new MpvException("mpv_create failed.", -1);
        return new MpvHandle(ctx);
    }

    private nint Ctx => _ctx != 0 ? _ctx : throw new ObjectDisposedException(nameof(MpvHandle));

    /// <summary>The raw mpv_handle, for the render API.</summary>
    internal nint Pointer => Ctx;

    public void SetOption(string name, string value)
    {
        fixed (byte* n = Utf8(name))
        fixed (byte* v = Utf8(value))
            Check(MpvNative.mpv_set_option_string(Ctx, n, v), $"set option {name}");
    }

    public void Initialize() => Check(MpvNative.mpv_initialize(Ctx), "initialize");

    public void Command(params string[] args)
    {
        var buffers = args.Select(a => GCHandle.Alloc(Utf8(a), GCHandleType.Pinned)).ToArray();
        try
        {
            var ptrs = stackalloc byte*[args.Length + 1];
            for (var i = 0; i < args.Length; i++) ptrs[i] = (byte*)buffers[i].AddrOfPinnedObject();
            ptrs[args.Length] = null;
            Check(MpvNative.mpv_command(Ctx, ptrs), $"command {args.FirstOrDefault()}");
        }
        finally
        {
            foreach (var b in buffers) b.Free();
        }
    }

    public void SetProperty(string name, string value)
    {
        fixed (byte* n = Utf8(name))
        fixed (byte* v = Utf8(value))
            Check(MpvNative.mpv_set_property_string(Ctx, n, v), $"set {name}");
    }

    /// <summary>Sets a string-list property as an MPV_FORMAT_NODE array, so no separator inside a value is ever parsed.</summary>
    public void SetStringList(string name, IReadOnlyList<string> values)
    {
        var buffers = values.Select(v => GCHandle.Alloc(Utf8(v), GCHandleType.Pinned)).ToArray();
        try
        {
            var items = stackalloc MpvNative.Node[Math.Max(values.Count, 1)];
            for (var i = 0; i < values.Count; i++)
                items[i] = new MpvNative.Node { String = (byte*)buffers[i].AddrOfPinnedObject(), Format = MpvFormat.String };
            var list = new MpvNative.NodeList { Num = values.Count, Values = items, Keys = null };
            var node = new MpvNative.Node { List = &list, Format = MpvNative.FormatNodeArray };
            fixed (byte* n = Utf8(name))
                Check(MpvNative.mpv_set_property(Ctx, n, MpvFormat.Node, &node), $"set {name}");
        }
        finally
        {
            foreach (var b in buffers) b.Free();
        }
    }

    public string? GetString(string name)
    {
        byte* value = null;
        fixed (byte* n = Utf8(name))
        {
            if (MpvNative.mpv_get_property(Ctx, n, MpvFormat.String, &value) < 0) return null;
        }
        try
        {
            return Marshal.PtrToStringUTF8((nint)value);
        }
        finally
        {
            MpvNative.mpv_free(value);
        }
    }

    public double? GetDouble(string name)
    {
        double value;
        fixed (byte* n = Utf8(name))
            return MpvNative.mpv_get_property(Ctx, n, MpvFormat.Double, &value) < 0 ? null : value;
    }

    public long? GetInt64(string name)
    {
        long value;
        fixed (byte* n = Utf8(name))
            return MpvNative.mpv_get_property(Ctx, n, MpvFormat.Int64, &value) < 0 ? null : value;
    }

    public bool? GetFlag(string name)
    {
        int value;
        fixed (byte* n = Utf8(name))
            return MpvNative.mpv_get_property(Ctx, n, MpvFormat.Flag, &value) < 0 ? null : value != 0;
    }

    /// <summary>Reads a property as a node; null unless it's an array of strings.</summary>
    public IReadOnlyList<string>? GetStringList(string name)
    {
        MpvNative.Node node;
        fixed (byte* n = Utf8(name))
        {
            if (MpvNative.mpv_get_property(Ctx, n, MpvFormat.Node, &node) < 0) return null;
        }
        try
        {
            if (node.Format != MpvNative.FormatNodeArray || node.List is null) return null;
            var result = new List<string>(node.List->Num);
            for (var i = 0; i < node.List->Num; i++)
            {
                var item = node.List->Values[i];
                if (item.Format != MpvFormat.String) return null;
                result.Add(Marshal.PtrToStringUTF8((nint)item.String) ?? "");
            }
            return result;
        }
        finally
        {
            MpvNative.mpv_free_node_contents(&node);
        }
    }

    /// <summary>Reads a property as a node; null unless it's an array of maps whose values are all strings (such as
    /// <c>decoder-list</c>).</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, string>>? GetMapList(string name)
    {
        MpvNative.Node node;
        fixed (byte* n = Utf8(name))
        {
            if (MpvNative.mpv_get_property(Ctx, n, MpvFormat.Node, &node) < 0) return null;
        }
        try
        {
            if (node.Format != MpvNative.FormatNodeArray || node.List is null) return null;
            var result = new List<IReadOnlyDictionary<string, string>>(node.List->Num);
            for (var i = 0; i < node.List->Num; i++)
            {
                var item = node.List->Values[i];
                if (item.Format != MpvNative.FormatNodeMap || item.List is null) return null;
                var map = new Dictionary<string, string>(item.List->Num, StringComparer.Ordinal);
                for (var j = 0; j < item.List->Num; j++)
                {
                    var value = item.List->Values[j];
                    if (value.Format != MpvFormat.String) return null;
                    map[Marshal.PtrToStringUTF8((nint)item.List->Keys[j]) ?? ""] = Marshal.PtrToStringUTF8((nint)value.String) ?? "";
                }
                result.Add(map);
            }
            return result;
        }
        finally
        {
            MpvNative.mpv_free_node_contents(&node);
        }
    }

    public void Observe(ulong id, string name, MpvFormat format)
    {
        fixed (byte* n = Utf8(name))
            Check(MpvNative.mpv_observe_property(Ctx, id, n, format), $"observe {name}");
    }

    public void RequestLogMessages(string minLevel)
    {
        fixed (byte* l = Utf8(minLevel))
            Check(MpvNative.mpv_request_log_messages(Ctx, l), "request log messages");
    }

    /// <summary>Waits for the next event (a negative timeout waits forever). One thread only.</summary>
    public MpvEvent WaitEvent(double timeoutSeconds)
    {
        var e = MpvNative.mpv_wait_event(Ctx, timeoutSeconds);
        if (e is null) return default;
        string? propertyName = null, logLevel = null, logText = null;
        object? value = null;
        MpvEndFileReason? reason = null;
        long? entry = null;
        var error = e->Error;
        switch (e->EventId)
        {
            case MpvEventId.PropertyChange when e->Data is not null:
                var p = (MpvNative.EventProperty*)e->Data;
                propertyName = Marshal.PtrToStringUTF8((nint)p->Name);
                value = p->Data is null ? null : p->Format switch
                {
                    MpvFormat.Double => *(double*)p->Data,
                    MpvFormat.Flag => *(int*)p->Data != 0,
                    MpvFormat.Int64 => *(long*)p->Data,
                    MpvFormat.String => Marshal.PtrToStringUTF8((nint)(*(byte**)p->Data)),
                    _ => null,
                };
                break;
            case MpvEventId.LogMessage when e->Data is not null:
                var log = (MpvNative.EventLogMessage*)e->Data;
                logLevel = Marshal.PtrToStringUTF8((nint)log->Level);
                logText = $"[{Marshal.PtrToStringUTF8((nint)log->Prefix)}] {Marshal.PtrToStringUTF8((nint)log->Text)?.TrimEnd()}";
                break;
            case MpvEventId.EndFile when e->Data is not null:
                var end = (MpvNative.EventEndFile*)e->Data;
                reason = end->Reason;
                error = end->Error;
                entry = end->PlaylistEntryId;
                break;
            case MpvEventId.StartFile when e->Data is not null:
                entry = ((MpvNative.EventStartFile*)e->Data)->PlaylistEntryId;
                break;
        }
        return new MpvEvent(e->EventId, error, e->ReplyUserdata, propertyName, value, reason, logLevel, logText, entry);
    }

    /// <summary>Makes a pending <see cref="WaitEvent"/> return.</summary>
    public void Wakeup()
    {
        var ctx = _ctx;
        if (ctx != 0) MpvNative.mpv_wakeup(ctx);
    }

    /// <summary>mpv_terminate_destroy: blocks until mpv has quit. Idempotent.</summary>
    public void Dispose()
    {
        var ctx = Interlocked.Exchange(ref _ctx, 0);
        if (ctx != 0) MpvNative.mpv_terminate_destroy(ctx);
    }

    public static string ErrorString(int error) =>
        Marshal.PtrToStringUTF8(MpvNative.mpv_error_string(error)) ?? error.ToString(CultureInfo.InvariantCulture);

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + '\0');

    private static void Check(int rc, string what)
    {
        if (rc < 0) throw new MpvException($"mpv {what} failed: {ErrorString(rc)}", rc);
    }
}
