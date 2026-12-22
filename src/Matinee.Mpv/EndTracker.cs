namespace Matinee.Mpv;

/// <summary>
/// Tells the end of the file from a stream that dropped: mpv reports both as an end of file. After a drop it stops where
/// its cache ran out, or, when a seek gets no data, leaps to the end, before or after it calls the seek done. So an end
/// counts only when playback walked up to it, or a seek went there.
/// </summary>
internal sealed class EndTracker
{
    /// <summary>How far before the end an end of file still counts as the real end.</summary>
    internal static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(5);

    private TimeSpan _followed;
    private TimeSpan? _seekTarget;

    /// <summary>Where playback really got to, or was sent: the place to carry on after a drop.</summary>
    public TimeSpan Position => _seekTarget ?? _followed;

    public bool IsAtEnd(TimeSpan? duration) => duration is not { } d || Position >= d - Tolerance;

    public void Loading(TimeSpan start)
    {
        _followed = start;
        _seekTarget = null;
    }

    public void Seeking(TimeSpan target) => _seekTarget = target;

    /// <summary>mpv calls the last seek done, at <paramref name="position"/>.</summary>
    public void SeekDone(TimeSpan position, TimeSpan? duration)
    {
        if (NearEnd(position, duration)) return; // maybe a leap: the target stands
        _seekTarget = null;
        _followed = position;
    }

    public void Reported(TimeSpan position, TimeSpan? duration)
    {
        if (NearEnd(position, duration) && position - _followed > Tolerance) return; // a leap
        _followed = position;
    }

    private static bool NearEnd(TimeSpan position, TimeSpan? duration) => duration is { } d && position >= d - Tolerance;
}
