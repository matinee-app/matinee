using Matinee.App.Diagnostics;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

public sealed class CrashWatchTests : IDisposable
{
    private const string Exe = @"C:\Matinee\Matinee.exe";

    private readonly TempDir _dir = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeEvents _events = new();

    public void Dispose() => _dir.Dispose();

    private sealed class FakeEvents : ICrashEvents
    {
        public List<CrashEvent> All { get; } = [];
        public Exception? Error { get; set; }

        public IReadOnlyList<CrashEvent> Since(DateTimeOffset time) =>
            Error is null ? [.. All.Where(e => e.Time > time)] : throw Error;
    }

    /// <summary>A start of the copy at <paramref name="path"/>, as this process.</summary>
    private CrashWatch Watch(int processId = 1, string path = Exe) =>
        new(_dir.Path, path, processId, "0.28.1", _events, _time, new LogMask(""));

    /// <summary>A start that finds nothing, then an hour of use.</summary>
    private void StartedBefore()
    {
        Watch().Check();
        _time.Advance(TimeSpan.FromHours(1));
    }

    private CrashEvent Native(int processId, string path = Exe, string module = "libmpv-2.dll", string code = "c0000005") =>
        new(CrashEvent.ApplicationError, _time.GetUtcNow(), processId, "0.28.1.0", module, code, path, null);

    private CrashEvent Managed(int processId, string text) =>
        new(CrashEvent.DotNetRuntime, _time.GetUtcNow(), processId, null, null, null, null, text);

    [Fact]
    public void ANativeCrashIsFoundOnce()
    {
        StartedBefore();
        _events.All.Add(Native(7));
        _time.Advance(TimeSpan.FromMinutes(5));

        var crash = Watch().Check();

        Assert.Equal((7, "libmpv-2.dll", "c0000005"), (crash?.ProcessId, crash?.Module, crash?.Code));
        Assert.Null(Watch().Check());
        Assert.Equal(7, Watch().Latest?.ProcessId); // still there for a report
    }

    [Fact]
    public void WhatWindowsWroteAboutOneCrashIsOneCrash()
    {
        StartedBefore();
        _events.All.Add(Managed(7, "Application: Matinee.exe\nException Info: System.InvalidOperationException: at http://jelly.home/x"));
        _events.All.Add(Native(7, module: "KERNELBASE.dll", code: "e0434352"));
        _time.Advance(TimeSpan.FromSeconds(2));
        _events.All.Add(Native(7, module: "KERNELBASE.dll", code: "c000041d"));
        _time.Advance(TimeSpan.FromMinutes(5));

        var crash = Watch().Check();

        Assert.Equal("e0434352", crash?.Code);
        Assert.Equal("System.InvalidOperationException: at http://<server>/x", crash?.Error);
    }

    [Fact]
    public void ACrashMatineeNotedIsNotFoundAgainWhenWindowsRecordsItLater()
    {
        StartedBefore();
        new CrashRecord(_time.GetUtcNow(), 7, "0.28.1", Error: "boom").WriteTo(_dir.Path, Exe);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("boom", Watch().Check()?.Error);

        _time.Advance(TimeSpan.FromSeconds(1));
        _events.All.Add(Native(7, module: "KERNELBASE.dll"));
        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.Null(Watch().Check());
        Assert.Equal(("boom", "KERNELBASE.dll"), (Watch().Latest?.Error, Watch().Latest?.Module));
    }

    [Fact]
    public void ACrashOnlyDotNetWroteAboutIsOursWhenItWasOurLastStart()
    {
        StartedBefore();
        _events.All.Add(Managed(1, "Application: Other.exe\nStack: at Other.Main()"));
        Assert.Null(Watch(2).Check());

        _time.Advance(TimeSpan.FromMinutes(5));
        _events.All.Add(Managed(2, "Application: Matinee.exe\nStack: at Matinee.Mpv.Render()"));
        _time.Advance(TimeSpan.FromMinutes(5));

        var crash = Watch(3).Check();
        Assert.Equal((2, "0.28.1"), (crash?.ProcessId, crash?.Version));
        Assert.Contains("Matinee.Mpv.Render", crash?.Error);
    }

    [Fact]
    public void CopiesThatShareTheDataFolderEachHearOfTheirOwnCrash()
    {
        const string zip = @"D:\Zip\Matinee.exe";
        Watch(1).Check();
        Watch(2, zip).Check();
        _time.Advance(TimeSpan.FromHours(1));
        _events.All.Add(Native(1));
        new CrashRecord(_time.GetUtcNow(), 2, "0.28.1", Error: "boom").WriteTo(_dir.Path, zip);
        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(2, Watch(3, zip).Check()?.ProcessId);
        Assert.Equal(1, Watch(4).Check()?.ProcessId);
    }

    [Fact]
    public void ADamagedStateDoesntBringBackAnOldCrash()
    {
        new CrashRecord(_time.GetUtcNow(), 7, "0.28.1", Error: "boom").WriteTo(_dir.Path, Exe);
        Assert.NotNull(Watch().Check());
        File.WriteAllText(Assert.Single(Directory.GetFiles(_dir.Path, "crash-watch-*")), "{");

        Assert.Null(Watch().Check());
    }

    [Fact]
    public void AReusedProcessIdIsAnotherCrash()
    {
        StartedBefore();
        _events.All.Add(Native(7));
        _time.Advance(TimeSpan.FromHours(1));
        Assert.NotNull(Watch().Check());

        _time.Advance(TimeSpan.FromHours(1));
        _events.All.Add(Native(7));
        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.NotNull(Watch().Check());
    }

    [Fact]
    public void AnotherCopysCrashIsNotOurs()
    {
        StartedBefore();
        _events.All.Add(Native(7, path: @"D:\dev\Matinee.exe"));
        _events.All.Add(Managed(7, "Exception Info: boom"));
        _events.All.Add(Managed(8, "Exception Info: whose?"));
        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.Null(Watch().Check());
    }

    [Fact]
    public void TheFirstRunLeavesOldCrashesAlone()
    {
        _events.All.Add(Native(7));
        _time.Advance(TimeSpan.FromDays(1));

        Assert.Null(Watch().Check());
    }

    [Fact]
    public void AnUnreadableEventLogStillLeavesMatineesOwnNote()
    {
        StartedBefore();
        _events.Error = new UnauthorizedAccessException();
        Assert.Null(Watch().Check());

        _time.Advance(TimeSpan.FromMinutes(5));
        new CrashRecord(_time.GetUtcNow(), 7, "0.28.1", Error: "boom").WriteTo(_dir.Path, Exe);
        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal("boom", Watch().Check()?.Error);
    }
}
