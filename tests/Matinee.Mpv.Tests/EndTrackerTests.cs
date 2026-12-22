namespace Matinee.Mpv.Tests;

/// <summary>An end of file 60 s into a 60 s video: the end, or a dropped stream? Taken for the end, it marks the item watched
/// and starts the next one.</summary>
public sealed class EndTrackerTests
{
    private static readonly TimeSpan Duration = S(60);
    private readonly EndTracker _end = new();

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private void Report(params double[] positions)
    {
        foreach (var p in positions) _end.Reported(S(p), Duration);
    }

    [Fact]
    public void WalkingUpToTheEndIsTheEnd()
    {
        _end.Loading(S(0));
        Report(1, 20, 40, 53, 56, 59, 60);
        Assert.True(_end.IsAtEnd(Duration));
    }

    [Fact]
    public void StartingOrSeekingNearTheEndIsTheEndToo()
    {
        _end.Loading(S(57));
        Report(57, 60);
        Assert.True(_end.IsAtEnd(Duration));

        _end.Loading(S(0));
        Report(5);
        _end.Seeking(S(58));
        Report(58);
        _end.SeekDone(S(58), Duration);
        Report(60);
        Assert.True(_end.IsAtEnd(Duration));
    }

    [Theory]
    [InlineData(false)] // the leap, then the seek "done" there
    [InlineData(true)] // the seek "done" at its target, then the leap
    public void ALeapToTheEndAfterASeekWithoutDataIsNot(bool doneFirst)
    {
        _end.Loading(S(0));
        Report(5);
        _end.Seeking(S(40));
        Report(40);
        if (doneFirst) _end.SeekDone(S(40), Duration);
        Report(60);
        if (!doneFirst) _end.SeekDone(S(60), Duration);

        Assert.False(_end.IsAtEnd(Duration));
        Assert.Equal(S(40), _end.Position);
    }

    [Fact]
    public void PlayingOnAfterASeekReachesTheEnd()
    {
        _end.Loading(S(0));
        _end.Seeking(S(40));
        _end.SeekDone(S(40), Duration);
        Report(40, 48, 53, 57, 60);
        Assert.True(_end.IsAtEnd(Duration));
    }
}
