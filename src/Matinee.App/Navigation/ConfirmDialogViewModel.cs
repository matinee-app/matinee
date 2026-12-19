using CommunityToolkit.Mvvm.Input;

namespace Matinee.App.Navigation;

/// <summary>A two-button question over the window. <see cref="Answer"/> completes once, with the button pressed (false
/// when the dialog is dismissed any other way).</summary>
public sealed partial class ConfirmDialogViewModel(string title, string message, string confirmLabel)
{
    private readonly TaskCompletionSource<bool> _answer = new();

    public string Title { get; } = title;

    public string Message { get; } = message;

    public string ConfirmLabel { get; } = confirmLabel;

    public Task<bool> Answer => _answer.Task;

    [RelayCommand]
    private void Confirm() => _answer.TrySetResult(true);

    [RelayCommand]
    private void Cancel() => _answer.TrySetResult(false);
}
