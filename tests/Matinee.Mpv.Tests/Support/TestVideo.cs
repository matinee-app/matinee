namespace Matinee.Mpv.Tests.Support;

/// <summary>
/// A 60 s, 320×180 test-pattern video with a keyframe every 2 s, encoded once per test run by libmpv itself (FFmpeg's
/// testsrc2 through mpv's encoding mode), so the tests need no fixture file and CI has nothing extra to fetch.
/// Null when this libmpv can't encode (<see cref="LastError"/> says why).
/// </summary>
public static class TestVideo
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan KeyframeInterval = TimeSpan.FromSeconds(2);

    private static readonly Lazy<string?> File = new(Encode, LazyThreadSafetyMode.ExecutionAndPublication);

    public static string? Path => File.Value;

    /// <summary>Why encoding failed, for a skipped test's message.</summary>
    public static string? LastError { get; private set; }

    public static byte[]? Bytes => Path is { } p ? System.IO.File.ReadAllBytes(p) : null;

    private static string? Encode()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "matinee-tests", $"testsrc-{Guid.NewGuid():N}.mkv");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        MpvEndFileReason? ended = null;
        try
        {
            // The muxer writes its index when mpv shuts down, so the handle is destroyed before the file is checked.
            using (var mpv = MpvHandle.Create())
            {
                foreach (var (k, v) in new[]
                {
                    ("config", "no"), ("terminal", "no"), ("idle", "yes"), ("aid", "no"),
                    ("o", path), ("of", "matroska"), ("ovc", "libx264"), ("ovcopts", "g=50,preset=ultrafast,crf=30"),
                })
                    mpv.SetOption(k, v);
                mpv.Initialize();
                mpv.Command("loadfile", $"av://lavfi:testsrc2=duration={(int)Duration.TotalSeconds}:size=320x180:rate=25");
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(90);
                while (DateTime.UtcNow < deadline)
                {
                    var e = mpv.WaitEvent(0.5);
                    if (e.Id is MpvEventId.EndFile)
                    {
                        ended = e.EndReason;
                        break;
                    }
                }
            }
            if (ended != MpvEndFileReason.Eof) LastError = $"encoding ended with {ended?.ToString() ?? "a timeout"}";
            else if (!System.IO.File.Exists(path) || new FileInfo(path).Length == 0) LastError = "no file was written";
            else
            {
                AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteQuietly(path); // every test may use it until then
                return path;
            }
            DeleteQuietly(path);
            return null;
        }
        catch (Exception e) when (e is MpvException or IOException)
        {
            LastError = e.Message;
            return null;
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            System.IO.File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A small file left in %TEMP%.
        }
    }
}
