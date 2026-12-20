using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Matinee.App.Navigation;

/// <summary>A two-button question over the window, optionally with a one-line text box (a name to give).
/// <see cref="Answer"/> completes once, with the button pressed (false when the dialog is dismissed any other way).
/// With a text box, Confirm stays disabled while the text is blank.</summary>
public sealed partial class ConfirmDialogViewModel(string title, string message, string confirmLabel, bool hasInput = false,
    string placeholder = "") : ObservableObject
{
    private readonly TaskCompletionSource<bool> _answer = new();

    public string Title { get; } = title;

    public string Message { get; } = message;

    public bool HasMessage => Message.Length > 0;

    public string ConfirmLabel { get; } = confirmLabel;

    public bool HasInput { get; } = hasInput;

    public string Placeholder { get; } = placeholder;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string Text { get; set; } = "";

    public Task<bool> Answer => _answer.Task;

    private bool CanConfirm => !HasInput || !string.IsNullOrWhiteSpace(Text);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm() => _answer.TrySetResult(true);

    [RelayCommand]
    private void Cancel() => _answer.TrySetResult(false);
}
