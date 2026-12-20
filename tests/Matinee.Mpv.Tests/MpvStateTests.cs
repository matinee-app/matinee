using Matinee.Core.Playback;

namespace Matinee.Mpv.Tests;

/// <summary>
/// How mpv's property events update the player state. After a new load and before mpv starts the new file, events
/// still queued for the previous file must not put its position, duration or cache back (CI saw the previous file's
/// 3 s position land after a load had reset it to the new file's start).
/// </summary>
public class MpvStateTests
{
    private static readonly PlayerState Reset = PlayerState.Initial with
    {
        Position = TimeSpan.FromSeconds(1), Duration = null, IsPaused = true,
    };

    [Theory]
    [InlineData((int)MpvPlayer.Prop.TimePos, 3.0)]
    [InlineData((int)MpvPlayer.Prop.Duration, 3.0)]
    [InlineData((int)MpvPlayer.Prop.CacheDuration, 10.0)]
    [InlineData((int)MpvPlayer.Prop.CacheTime, 13.0)]
    [InlineData((int)MpvPlayer.Prop.CacheSpeed, 1000.0)]
    [InlineData((int)MpvPlayer.Prop.PausedForCache, true)]
    public void ThePreviousFilesEventsDontCarryOver(int prop, object value)
    {
        Assert.Equal(Reset, MpvPlayer.Apply(Reset, (MpvPlayer.Prop)prop, value, previousFile: true));
    }

    [Fact]
    public void ThePlayersOwnSettingsStillApplyBetweenFiles()
    {
        Assert.False(MpvPlayer.Apply(Reset, MpvPlayer.Prop.Pause, false, previousFile: true).IsPaused);
        Assert.True(MpvPlayer.Apply(Reset, MpvPlayer.Prop.Mute, true, previousFile: true).IsMuted);
        Assert.Equal(40, MpvPlayer.Apply(Reset, MpvPlayer.Prop.Volume, 40.0, previousFile: true).Volume);
        Assert.Equal(1.5, MpvPlayer.Apply(Reset, MpvPlayer.Prop.Speed, 1.5, previousFile: true).Speed);
    }

    [Fact]
    public void OnceTheNewFileStartedItsEventsApply()
    {
        var next = MpvPlayer.Apply(Reset, MpvPlayer.Prop.TimePos, 2.5, previousFile: false);
        Assert.Equal(TimeSpan.FromSeconds(2.5), next.Position);
        Assert.Equal(TimeSpan.FromSeconds(3), MpvPlayer.Apply(Reset, MpvPlayer.Prop.Duration, 3.0, previousFile: false).Duration);
    }
}
