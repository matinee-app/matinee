namespace Matinee.App.Diagnostics;

/// <summary>What the operating system recorded about crashed programs.</summary>
public interface ICrashEvents
{
    /// <summary>The crash entries newer than <paramref name="time"/>, of any program. May throw.</summary>
    IReadOnlyList<CrashEvent> Since(DateTimeOffset time);
}

/// <summary>One entry of Windows' Application log: <see cref="ApplicationError"/> names the program and what failed in
/// it, <see cref="DotNetRuntime"/> has the exception but not the program's path.</summary>
public sealed record CrashEvent(int Id, DateTimeOffset Time, int ProcessId, string? Version, string? Module, string? Code,
    string? Path, string? Text)
{
    public const int ApplicationError = 1000;
    public const int DotNetRuntime = 1026;
}
