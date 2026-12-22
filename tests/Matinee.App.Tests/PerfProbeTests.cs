using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Matinee.App.Diagnostics;
using Matinee.Core;

namespace Matinee.App.Tests;

[Collection(nameof(StartupTraceTests))] // waits for StartupTrace.HomeInteractive, which other tests raise
public sealed class PerfProbeTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void ChooseLibraryPicksTheLargestByIdNotName()
    {
        var small = new MediaLibrary("lib-1", "Movies", LibraryKind.Movies);
        var large = new MediaLibrary("lib-2", "Movies", LibraryKind.Movies);

        Assert.Equal("lib-2", PerfProbe.ChooseLibrary([(small, 3), (large, 9)])?.Id);
    }

    [Fact]
    public void ChooseLibraryOfNothingIsNull() => Assert.Null(PerfProbe.ChooseLibrary([]));

    /// <summary>Every request fails: the server is down.</summary>
    private sealed class DownServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("refused"));
    }

    [AvaloniaFact]
    public async Task ProbeGivesUpWhenHomeNeverLoads()
    {
        StartupTrace.Reset(); // not left "already raised" by another test, which would hide a Home marked despite failing
        LegacySeed.SeedLegacyAccount(_dir.Path);
        var http = new DownServer();
        var services = AppServices.Create(new AppEnvironment(_dir.Path, new InMemorySecretStore("tok-abc"), http, http, TimeProvider.System));
        var window = new MainWindow { DataContext = services.Root };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var probe = new PerfProbe(services, window).StartAsync(TimeSpan.FromMilliseconds(300));
        await Wait.Until(() =>
        {
            Dispatcher.UIThread.RunJobs();
            return probe.IsCompleted;
        }, "the probe to give up");
        await probe;

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(_dir.Path, "perf-probe.json")));
        Assert.Equal("Home didn't load.", json.RootElement.GetProperty("error").GetString());
    }
}
