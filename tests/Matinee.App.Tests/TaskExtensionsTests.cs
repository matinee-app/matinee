using Matinee.App.Diagnostics;
using TaskExtensions = Matinee.App.Diagnostics.TaskExtensions;

namespace Matinee.App.Tests;

/// <summary>The reporter is static, and any test running alongside can report a fault to it.</summary>
[CollectionDefinition(nameof(TaskExtensionsTests), DisableParallelization = true)]
public sealed class TaskExtensionsCollection;

[Collection(nameof(TaskExtensionsTests))]
public sealed class TaskExtensionsTests : IDisposable
{
    private readonly List<Exception> _reported = [];
    private readonly Action<Exception>? _previous = TaskExtensions.FaultReporter;

    public TaskExtensionsTests() => TaskExtensions.FaultReporter = e =>
    {
        lock (_reported) _reported.Add(e);
    };

    public void Dispose() => TaskExtensions.FaultReporter = _previous;

    [Fact]
    public void ForgetReportsAFault()
    {
        var error = new InvalidOperationException("x");

        Task.FromException(error).Forget();

        Assert.Same(error, Assert.Single(_reported));
    }

    [Fact]
    public void ForgetIgnoresCancellation()
    {
        Task.FromCanceled(new CancellationToken(true)).Forget();

        Assert.Empty(_reported);
    }

    [Fact]
    public void ForgetReportsALaterFault()
    {
        var pending = new TaskCompletionSource();
        var error = new InvalidOperationException("later");
        pending.Task.Forget();
        Assert.Empty(_reported);

        pending.SetException(error); // continuations run synchronously here

        Assert.Same(error, Assert.Single(_reported));
    }
}
