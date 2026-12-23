using Matinee.Core.Playback;
using Matinee.Tests.Fakes;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.Core.Tests;

public class PlaybackReporterTests
{
    private const string Start = nameof(IMediaServer.ReportPlaybackStartAsync);
    private const string Progress = nameof(IMediaServer.ReportPlaybackProgressAsync);
    private const string Stopped = nameof(IMediaServer.ReportPlaybackStoppedAsync);

    private readonly FakeMediaServer _server = new();
    private readonly FakeTimeProvider _time = new();
    private TimeSpan _position = TimeSpan.FromSeconds(5);

    private PlaybackReport Snapshot() => new("ep1", "ms1", _position, false, 1, null);

    private PlaybackReporter Started()
    {
        var reporter = new PlaybackReporter(_server, _time);
        reporter.Start(Snapshot);
        return reporter;
    }

    private int Count(string member) => _server.Calls.Count(c => c.StartsWith(member + "(", StringComparison.Ordinal));

    [Fact]
    public void StartReportsPlayingImmediately()
    {
        Started();
        Assert.Equal([$"{Start}(ep1)"], _server.Calls);
    }

    [Fact]
    public void ProgressEveryTenSeconds()
    {
        Started();
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(3, Count(Progress));
    }

    [Fact]
    public void ReportNowSendsProgressAndRestartsInterval()
    {
        var reporter = Started();
        _time.Advance(TimeSpan.FromSeconds(7));
        reporter.ReportNow();
        Assert.Equal(1, Count(Progress));

        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(1, Count(Progress));
        _time.Advance(TimeSpan.FromSeconds(7));
        Assert.Equal(2, Count(Progress));
    }

    [Fact]
    public async Task ReportsStayInOrderWhenServerIsSlow()
    {
        var gate = new TaskCompletionSource();
        _server.BeforeCall = (member, _) => member == Start ? gate.Task : Task.CompletedTask;
        var reporter = Started();

        reporter.ReportNow();
        Assert.Equal([$"{Start}(ep1)"], _server.Calls);

        gate.SetResult();
        await Wait.Until(() => _server.Calls.Count == 2, "the held report's successor");
        Assert.Equal([$"{Start}(ep1)", $"{Progress}(ep1)"], _server.Calls);
    }

    [Fact]
    public void FailedReportDoesNotStopLaterOnes()
    {
        var errors = new List<Exception>();
        _server.Throws[Start] = new HttpRequestException("down");
        var reporter = new PlaybackReporter(_server, _time, errors.Add);
        reporter.Start(Snapshot);

        reporter.ReportNow();

        Assert.Single(errors);
        Assert.Equal(1, Count(Progress));
    }

    [Fact]
    public void AnOutageIsHandedOnOnceUntilAReportGetsThrough()
    {
        var errors = new List<Exception>();
        var reporter = new PlaybackReporter(_server, _time, errors.Add);
        reporter.Start(Snapshot);

        _server.Throws[Progress] = new HttpRequestException("down");
        reporter.ReportNow();
        reporter.ReportNow();
        Assert.Single(errors);

        _server.Throws.Clear();
        reporter.ReportNow();
        _server.Throws[Progress] = new HttpRequestException("down again");
        reporter.ReportNow();
        Assert.Equal(["down", "down again"], errors.Select(e => e.Message));
    }

    [Fact]
    public async Task StopSendsStoppedOnceWithFinalPosition()
    {
        var reporter = Started();
        await reporter.StopAsync(Snapshot() with { Position = TimeSpan.FromMinutes(42) });
        await reporter.StopAsync();

        Assert.Equal(1, Count(Stopped));
        Assert.Equal(TimeSpan.FromMinutes(42), _server.Reports[^1].Position);
    }

    [Fact]
    public async Task StopWithoutFinalUsesSnapshot()
    {
        var reporter = Started();
        _position = TimeSpan.FromSeconds(77);
        await reporter.StopAsync();
        Assert.Equal(TimeSpan.FromSeconds(77), _server.Reports[^1].Position);
    }

    [Fact]
    public async Task NoReportsAfterStop()
    {
        var reporter = Started();
        await reporter.StopAsync();
        var calls = _server.Calls.Count;

        reporter.ReportNow();
        _time.Advance(TimeSpan.FromSeconds(60));

        Assert.Equal(calls, _server.Calls.Count);
    }

    [Fact]
    public async Task StopGivesUpAfterThreeSeconds()
    {
        var reporter = Started();
        _server.BeforeCall = (member, _) => member == Stopped ? new TaskCompletionSource().Task : Task.CompletedTask;

        var stop = reporter.StopAsync();
        Assert.False(stop.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(3));

        await stop.WaitAsync(Wait.DefaultTimeout);
    }
}
