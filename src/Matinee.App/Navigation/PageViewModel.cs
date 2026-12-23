using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Matinee.App.Navigation;

/// <summary>
/// A page in the shell's back stack. <see cref="OnNavigatedToAsync"/> runs once when the page is first shown (and
/// again on Retry); its token is cancelled when the page leaves the stack (popped or reset), not when another page is
/// pushed over it. Load failures never escape: they become <see cref="ErrorMessage"/> via <see cref="DescribeError"/>.
/// </summary>
public abstract partial class PageViewModel : ObservableObject
{
    private readonly CancellationTokenSource _lifetime = new();
    private bool _opened;

    protected PageViewModel() => RetryCommand = new AsyncRelayCommand(LoadAsync);

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    public IAsyncRelayCommand RetryCommand { get; }

    /// <summary>Cancelled when the page leaves the stack.</summary>
    protected CancellationToken Lifetime => _lifetime.Token;

    internal bool IsClosed => _lifetime.IsCancellationRequested;

    /// <summary>The most recent load, so tests (and callers) can await it.</summary>
    internal Task? CurrentLoad { get; private set; }

    public virtual Task OnNavigatedToAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>The message shown above Retry when a load fails. Override for page-specific wording.</summary>
    protected virtual string DescribeError(Exception error) => "Something went wrong.";

    /// <summary>The newest load failed and the page shows it: for the log, since the message doesn't say why.</summary>
    protected virtual void OnLoadFailed(Exception error) { }

    internal void Open()
    {
        if (_opened) return;
        _opened = true;
        CurrentLoad = LoadAsync();
    }

    internal void Close()
    {
        if (_lifetime.IsCancellationRequested) return;
        _lifetime.Cancel();
        OnClosed();
    }

    /// <summary>Called once by <see cref="Close"/>, after <see cref="Lifetime"/> is cancelled: the page is leaving the
    /// stack (popped, a rail switch, or the window closing).</summary>
    protected virtual void OnClosed() { }

    /// <summary>The page became current again because the one over it was popped.</summary>
    protected internal virtual void OnRevealed() { }

    private Task LoadAsync() => CurrentLoad = RunLoadAsync();

    /// <summary>Loads again now, even while an earlier load still runs (Retry would wait its turn). The page itself must
    /// ignore what the older load brings back.</summary>
    protected Task ReloadAsync() => LoadAsync();

    /// <summary>Only the newest of overlapping loads (see <see cref="ReloadAsync"/>) clears the spinner or shows an error:
    /// an older one finishing, or failing because it was superseded, says nothing about what's on screen now.</summary>
    private async Task RunLoadAsync()
    {
        if (_lifetime.IsCancellationRequested) return;
        var generation = ++_loadGeneration;
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            await OnNavigatedToAsync(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            if (generation != _loadGeneration) return;
            ErrorMessage = DescribeError(e);
            OnLoadFailed(e);
        }
        finally
        {
            if (generation == _loadGeneration) IsLoading = false;
        }
    }

    private int _loadGeneration; // UI thread
}
