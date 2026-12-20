using Matinee.Core.Playback;

namespace Matinee.Core.Tests;

public class PlaybackSpeedTests
{
    [Fact]
    public void StepsAreQuarterSteps() => Assert.Equal([0.5, 0.75, 1, 1.25, 1.5, 1.75, 2], PlaybackSpeed.Steps);

    [Theory]
    [InlineData(1, 1, 1.25)]
    [InlineData(1, -1, 0.75)]
    [InlineData(2, 1, 2)]
    [InlineData(0.5, -1, 0.5)]
    [InlineData(1.1, 1, 1.25)]
    [InlineData(1.1, -1, 1)]
    [InlineData(3, -1, 2)]
    [InlineData(0.1, 1, 0.5)]
    public void StepGoesToTheNextStep(double current, int direction, double expected) =>
        Assert.Equal(expected, PlaybackSpeed.Step(current, direction));

    [Theory]
    [InlineData(1, "1×")]
    [InlineData(1.5, "1.5×")]
    [InlineData(0.75, "0.75×")]
    [InlineData(2, "2×")]
    public void LabelsUseTheMultiplicationSign(double speed, string expected) =>
        Assert.Equal(expected, PlaybackSpeed.Label(speed));

    [Theory]
    [InlineData(4, 2)]
    [InlineData(0.1, 0.5)]
    [InlineData(1.3, 1.3)]
    public void ClampKeepsTheRange(double speed, double expected) => Assert.Equal(expected, PlaybackSpeed.Clamp(speed));

    [Fact]
    public void InitialStateIsNormalSpeed() => Assert.Equal(1, PlayerState.Initial.Speed);
}
