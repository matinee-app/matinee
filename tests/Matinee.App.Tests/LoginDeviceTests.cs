using Matinee.App.Features.Login;
using Matinee.Core.Account;

namespace Matinee.App.Tests;

public class LoginDeviceTests
{
    private static readonly ServerAccount Prefilled = new("0123456789abcdef0123456789abcdef", ServerTypes.Jellyfin, "srv-1", "Pi",
        new Uri("http://jellyfin.example.com:8096/"), "user-1", "alex", "fedcba9876543210fedcba9876543210",
        "00112233445566778899aabbccddeeff");

    [Fact]
    public void PrefilledAddressUsesItsDeviceId()
    {
        var device = new LoginDevice(Prefilled);

        Assert.Equal(Prefilled.DeviceId, device.DeviceIdFor(new Uri("HTTP://Jellyfin.Example.com:8096")));
    }

    [Fact]
    public void OtherAddressUsesOneFreshIdPerLoginScreen()
    {
        var other = new Uri("http://other.example.com:8096/");
        var device = new LoginDevice(Prefilled);

        var id = device.DeviceIdFor(other);

        Assert.True(StorageIds.IsValid(id));
        Assert.NotEqual(Prefilled.DeviceId, id);
        Assert.Equal(id, device.DeviceIdFor(other));
        Assert.NotEqual(id, new LoginDevice(Prefilled).DeviceIdFor(other));
    }

    [Fact]
    public void NoPrefillUsesFreshId()
    {
        var device = new LoginDevice(null);

        var id = device.DeviceIdFor(Prefilled.ServerUri);

        Assert.True(StorageIds.IsValid(id));
        Assert.NotEqual(Prefilled.DeviceId, id);
    }
}
