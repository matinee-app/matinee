using Matinee.Core.Account;

namespace Matinee.App.Features.Login;

/// <summary>
/// The device id one login screen sends. The prefilled account's user signing in again at its address sends that
/// account's id, so the token goes to the same device as before. Anything else (another address, another user, or
/// Quick Connect, where the user isn't known yet) gets one fresh id for this screen, so two accounts on one server
/// never look like one device.
/// </summary>
public sealed class LoginDevice(ServerAccount? prefilled)
{
    private readonly string _fresh = StorageIds.New();

    /// <param name="userName">The user name typed, or null when it isn't known (Quick Connect).</param>
    public string DeviceIdFor(Uri server, string? userName) =>
        prefilled is not null
        && !string.IsNullOrWhiteSpace(userName)
        && string.Equals(userName, prefilled.UserName, StringComparison.OrdinalIgnoreCase)
        && ServerAccount.AddressKey(server) == ServerAccount.AddressKey(prefilled.ServerUri)
            ? prefilled.DeviceId
            : _fresh;
}
