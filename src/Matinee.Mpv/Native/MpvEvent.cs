namespace Matinee.Mpv;

public enum MpvFormat { None = 0, String = 1, Flag = 3, Int64 = 4, Double = 5, Node = 6 }

public enum MpvEventId
{
    None = 0,
    Shutdown = 1,
    LogMessage = 2,
    CommandReply = 5,
    StartFile = 6,
    EndFile = 7,
    FileLoaded = 8,
    AudioReconfig = 18,
    PlaybackRestart = 21,
    PropertyChange = 22,
}

public enum MpvEndFileReason { Eof = 0, Stop = 2, Quit = 3, Error = 4, Redirect = 5 }

/// <summary>A managed copy of <c>mpv_event</c>. <see cref="Value"/> is a double, bool, long or string, per the format the
/// property was observed with (null when unavailable).</summary>
public readonly record struct MpvEvent(
    MpvEventId Id,
    int Error,
    ulong ReplyUserdata,
    string? PropertyName,
    object? Value,
    MpvEndFileReason? EndReason,
    string? LogLevel,
    string? LogText,
    long? PlaylistEntryId = null);
