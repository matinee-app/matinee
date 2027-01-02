namespace Matinee.Core.Playback;

/// <summary>
/// What the player can say about the file it's playing, for the playback info overlay. Every member is null when the
/// player doesn't know it (nothing loaded, no video, a property this player lacks). Names follow mpv's properties:
/// <see cref="Container"/> <c>file-format</c>, <see cref="VideoCodec"/> <c>video-format</c>, <see cref="Gamma"/> and
/// <see cref="Primaries"/> <c>video-params/*</c>, <see cref="Fps"/> <c>container-fps</c> (else <c>estimated-vf-fps</c>),
/// <see cref="HardwareDecoder"/> <c>hwdec-current</c> ("no" or empty when decoding in software),
/// <see cref="DroppedFrames"/> <c>frame-drop-count</c>, <see cref="DecoderDroppedFrames"/>
/// <c>decoder-frame-drop-count</c>, <see cref="DelayedFrames"/> <c>vo-delayed-frame-count</c>, bitrates in bits per second.
/// </summary>
public sealed record PlaybackStats
{
    public static PlaybackStats Empty { get; } = new();

    public string? Container { get; init; }
    public string? VideoCodec { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public string? Gamma { get; init; }
    public string? Primaries { get; init; }
    public double? Fps { get; init; }
    public string? HardwareDecoder { get; init; }
    public long? DroppedFrames { get; init; }
    public long? DecoderDroppedFrames { get; init; }
    public long? DelayedFrames { get; init; }
    public string? AudioCodec { get; init; }
    public int? AudioChannels { get; init; }
    public string? AudioLayout { get; init; }

    /// <summary>The layout sent to the audio device, after any downmix; null without an open device.</summary>
    public string? AudioOutputLayout { get; init; }
    public long? VideoBitrate { get; init; }
    public long? AudioBitrate { get; init; }
}
