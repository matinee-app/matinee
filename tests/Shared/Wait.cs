using System.Diagnostics;

namespace Matinee.Tests;

/// <summary>Waits for something another thread does. Tests wait on a condition, never for a fixed time: a slow CI runner
/// only makes the wait longer, never a failure.</summary>
public static class Wait
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Polls <paramref name="condition"/> until it holds; fails the test after the timeout.</summary>
#pragma warning disable RS0030 // the one place that polls in real time
    public static async Task Until(Func<bool> condition, string what, TimeSpan? timeout = null)
    {
        var limit = timeout ?? DefaultTimeout;
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > limit) Assert.Fail($"Timed out after {limit.TotalSeconds:0.#} s waiting for {what}");
            await Task.Delay(10);
        }
    }

    /// <summary>Work that never ends by itself, only when <paramref name="ct"/> cancels it.</summary>
    public static Task Forever(CancellationToken ct) => Task.Delay(Timeout.Infinite, ct);
#pragma warning restore RS0030
}
