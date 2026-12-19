using Matinee.Core.Account;

namespace Matinee.App.Features.Login;

/// <summary>
/// The device id one login screen sends. Signing in again to the prefilled account's address sends that account's id,
/// so the token goes to the same device as before; any other address gets one fresh id for this screen.
/// </summary>
public sealed class LoginDevice(ServerAccount? prefilled)
{
    private readonly string _fresh = StorageIds.New();

    public string DeviceIdFor(Uri server) =>
        prefilled is not null && ServerAccount.AddressKey(server) == ServerAccount.AddressKey(prefilled.ServerUri)
            ? prefilled.DeviceId
            : _fresh;
}
