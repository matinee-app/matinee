using Matinee.Core.Account;

namespace Matinee.App.Features.Login;

/// <summary>
/// The device id one login screen sends. The prefilled account's user signing in again at its address sends that
/// account's id, so the token goes to the same device as before. Anything else (another address, another user, or
/// Quick Connect, where the user isn't known yet) gets one fresh id for this screen, so two accounts on one server
/// never look like one device. <paramref name="known"/> are the profile's accounts: signing in again as one of them,
/// prefilled or not, keeps its device.
/// </summary>
public sealed class LoginDevice(ServerAccount? prefilled, IReadOnlyList<ServerAccount> known)
{
    private readonly string _fresh = StorageIds.New();

    /// <param name="userName">The user name typed, or null when it isn't known (Quick Connect).</param>
    public string DeviceIdFor(Uri server, string? userName)
    {
        if (string.IsNullOrWhiteSpace(userName)) return _fresh;
        var key = ServerAccount.AddressKey(server);
        foreach (var account in prefilled is null ? known : known.Prepend(prefilled))
        {
            if (string.Equals(userName, account.UserName, StringComparison.OrdinalIgnoreCase)
                && key == ServerAccount.AddressKey(account.ServerUri))
                return account.DeviceId;
        }
        return _fresh;
    }
}
