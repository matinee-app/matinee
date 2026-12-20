using System.ComponentModel;

namespace Matinee.App.Features.Shell;

/// <summary>One signed-in server account, as the server button and Settings list it.</summary>
public sealed record AccountEntry(string Id, string ServerName, string UserName, string ServerAddress, bool IsCurrent);

/// <summary>
/// The current profile's signed-in accounts and the changes between them. Switching, adding, signing out and session
/// expiry run one at a time; a request that arrives while one runs waits for it.
/// </summary>
public interface IAccounts : INotifyPropertyChanged
{
    /// <summary>The accounts with a token, in the order they were added (file order); raises PropertyChanged.</summary>
    IReadOnlyList<AccountEntry> SignedIn { get; }

    /// <summary>The current profile's accounts without a token (signed out, or whose token can't be read), in file
    /// order; raises PropertyChanged.</summary>
    IReadOnlyList<AccountEntry> NotSignedIn { get; }

    /// <summary>The account the session is on; null while signed out.</summary>
    AccountEntry? Current { get; }

    /// <summary>A switch, add or sign-out is running.</summary>
    bool IsBusy { get; }

    /// <summary>The account being signed out of (its row shows busy); null otherwise.</summary>
    string? SigningOutId { get; }

    /// <summary>The account being removed (its row shows busy); null otherwise.</summary>
    string? RemovingId { get; }

    /// <summary>Ends the current session and starts this account's; nothing happens for the current one.</summary>
    Task SwitchToAsync(string accountId);

    /// <summary>Login over the kept shell, empty, with Cancel back to it.</summary>
    void AddServer();

    /// <summary>Login over the kept shell, prefilled with this signed-out account, with Cancel back to it.</summary>
    void SignIn(string accountId);

    /// <summary>Forgets the signed-out account for good, with no confirmation (callers confirm).</summary>
    Task RemoveAsync(string accountId);

    /// <summary>Signs the account out, with no confirmation (callers confirm).</summary>
    Task SignOutAsync(string accountId);

    /// <summary>A yes/no question over the window (the root's confirmation dialog).</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmLabel);
}
