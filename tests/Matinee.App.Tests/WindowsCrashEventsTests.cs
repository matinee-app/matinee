using System.Runtime.Versioning;
using Matinee.App.Platform.Windows;

namespace Matinee.App.Tests;

[SupportedOSPlatform("windows")]
public sealed class WindowsCrashEventsTests
{
    [WindowsFact("reads Windows' event log")]
    public void TheEventLogAnswersTheQuery()
    {
        var since = DateTimeOffset.UtcNow.AddDays(-2);

        var found = new WindowsCrashEvents().Since(since); // throws when Windows refuses the query

        Assert.All(found, e => Assert.True(e.Time >= since));
    }

    [Theory]
    [InlineData(570052, 570052)]
    [InlineData("0x1a2b", 0x1a2b)]
    [InlineData("1A2B", 0x1a2b)]
    [InlineData("", null)]
    public void TheProcessIdIsReadAsEachWindowsVersionWritesIt(object value, int? expected) =>
        Assert.Equal(expected, WindowsCrashEvents.ProcessId(value));
}
