using System.Runtime.InteropServices;

namespace Matinee.Mpv;

/// <summary>The libmpv C API (mpv/client.h), as far as Matinee uses it.</summary>
internal static unsafe partial class MpvNative
{
    private const string Lib = "libmpv-2.dll";

    /// <summary>MPV_FORMAT_NODE_ARRAY (only ever inside a node).</summary>
    public const MpvFormat FormatNodeArray = (MpvFormat)7;

    /// <summary>MPV_FORMAT_NODE_MAP (only ever inside a node).</summary>
    public const MpvFormat FormatNodeMap = (MpvFormat)8;

    [LibraryImport(Lib)] public static partial nint mpv_create();
    [LibraryImport(Lib)] public static partial int mpv_initialize(nint ctx);
    [LibraryImport(Lib)] public static partial void mpv_terminate_destroy(nint ctx);
    [LibraryImport(Lib)] public static partial int mpv_set_option_string(nint ctx, byte* name, byte* data);
    [LibraryImport(Lib)] public static partial int mpv_set_property_string(nint ctx, byte* name, byte* data);
    [LibraryImport(Lib)] public static partial int mpv_set_property(nint ctx, byte* name, MpvFormat format, void* data);
    [LibraryImport(Lib)] public static partial int mpv_get_property(nint ctx, byte* name, MpvFormat format, void* data);
    [LibraryImport(Lib)] public static partial int mpv_command(nint ctx, byte** args);
    [LibraryImport(Lib)] public static partial int mpv_observe_property(nint ctx, ulong id, byte* name, MpvFormat format);
    [LibraryImport(Lib)] public static partial int mpv_request_log_messages(nint ctx, byte* minLevel);
    [LibraryImport(Lib)] public static partial Event* mpv_wait_event(nint ctx, double timeout);
    [LibraryImport(Lib)] public static partial void mpv_wakeup(nint ctx);
    [LibraryImport(Lib)] public static partial void mpv_free(void* data);
    [LibraryImport(Lib)] public static partial void mpv_free_node_contents(Node* node);
    [LibraryImport(Lib)] public static partial nint mpv_error_string(int error);

    [StructLayout(LayoutKind.Sequential)]
    public struct Event
    {
        public MpvEventId EventId;
        public int Error;
        public ulong ReplyUserdata;
        public void* Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventProperty
    {
        public byte* Name;
        public MpvFormat Format;
        public void* Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventLogMessage
    {
        public byte* Prefix;
        public byte* Level;
        public byte* Text;
        public int LogLevel;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventStartFile
    {
        public long PlaylistEntryId;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventEndFile
    {
        public MpvEndFileReason Reason;
        public int Error;
        public long PlaylistEntryId;
        public long PlaylistInsertId;
        public int PlaylistInsertNumEntries;
    }

    /// <summary>mpv_node: an 8-byte union followed by the format.</summary>
    [StructLayout(LayoutKind.Explicit)]
    public struct Node
    {
        [FieldOffset(0)] public byte* String;
        [FieldOffset(0)] public int Flag;
        [FieldOffset(0)] public long Int64;
        [FieldOffset(0)] public double Double;
        [FieldOffset(0)] public NodeList* List;
        [FieldOffset(8)] public MpvFormat Format;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NodeList
    {
        public int Num;
        public Node* Values;
        public byte** Keys;
    }
}
