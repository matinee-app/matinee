using Matinee.App.Diagnostics;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

public sealed class CrashRecordTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void AFatalErrorIsLoggedAndLeftForTheNextStart()
    {
        var log = new ErrorLog(_dir.Path, _time);

        new FatalErrors(_dir.Path, "Matinee.exe", _time, log).Record(new InvalidOperationException("GET http://jelly.home/Items"));

        var record = CrashRecord.ReadFrom(_dir.Path, "Matinee.exe");
        Assert.NotNull(record);
        Assert.Equal(_time.GetUtcNow(), record.Time);
        Assert.Equal(Environment.ProcessId, record.ProcessId);
        Assert.Contains("InvalidOperationException: GET http://<server>/Items", record.Error);
        Assert.Contains("[fatal] System.InvalidOperationException", File.ReadAllText(log.FilePath));
    }

    [Fact]
    public void AFolderThatCantBeWrittenNeverThrows()
    {
        var file = Path.Combine(_dir.Path, "not-a-dir");
        File.WriteAllText(file, "x");

        new FatalErrors(file, "Matinee.exe", _time, new ErrorLog(file, _time)).Record(new InvalidOperationException("boom"));

        Assert.Null(CrashRecord.ReadFrom(file, "Matinee.exe"));
    }
}
