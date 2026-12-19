using Matinee.App.Features.Login;
using Matinee.Core.Account;

namespace Matinee.App.Tests;

public class LoginDeviceTests
{
    private static readonly ServerAccount Prefilled = new("0123456789abcdef0123456789abcdef", ServerTypes.Jellyfin, "srv-1", "Pi",
        new Uri("http://jellyfin.example.com:8096/"), "user-1", "alex", "fedcba9876543210fedcba9876543210",
        "00112233445566778899aabbccddeeff");

    [Fact]
    public void PrefilledAddressAndUserUseItsDeviceId()
    {
        var device = new LoginDevice(Prefilled, []);

        Assert.Equal(Prefilled.DeviceId, device.DeviceIdFor(new Uri("HTTP://Jellyfin.Example.com:8096"), "Alex"));
    }

    [Fact]
    public void PrefilledAddressWithAnotherUserUsesTheFreshId()
    {
        var device = new LoginDevice(Prefilled, []);

        var id = device.DeviceIdFor(Prefilled.ServerUri, "bob");

        Assert.True(StorageIds.IsValid(id));
        Assert.NotEqual(Prefilled.DeviceId, id);
        Assert.Equal(id, device.DeviceIdFor(new Uri("http://other.example.com/"), "alex"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void NoUserNameUsesTheFreshId(string? userName) => // Quick Connect: who signs in isn't known yet
        Assert.NotEqual(Prefilled.DeviceId, new LoginDevice(Prefilled, []).DeviceIdFor(Prefilled.ServerUri, userName));

    [Fact]
    public void OtherAddressUsesOneFreshIdPerLoginScreen()
    {
        var other = new Uri("http://other.example.com:8096/");
        var device = new LoginDevice(Prefilled, []);

        var id = device.DeviceIdFor(other, "alex");

        Assert.True(StorageIds.IsValid(id));
        Assert.NotEqual(Prefilled.DeviceId, id);
        Assert.Equal(id, device.DeviceIdFor(other, "alex"));
        Assert.NotEqual(id, new LoginDevice(Prefilled, []).DeviceIdFor(other, "alex"));
    }

    [Fact]
    public void NoPrefillUsesFreshId()
    {
        var device = new LoginDevice(null, []);

        var id = device.DeviceIdFor(Prefilled.ServerUri, "alex");

        Assert.True(StorageIds.IsValid(id));
        Assert.NotEqual(Prefilled.DeviceId, id);
    }

    [Fact]
    public void AKnownAccountsUserGetsItsDeviceIdWithoutPrefill()
    {
        var device = new LoginDevice(null, [Prefilled]);

        Assert.Equal(Prefilled.DeviceId, device.DeviceIdFor(new Uri("HTTP://Jellyfin.Example.com:8096"), "Alex"));
    }

    [Fact]
    public void AnotherUserOnAKnownServerGetsTheFreshId()
    {
        var device = new LoginDevice(null, [Prefilled]);

        var id = device.DeviceIdFor(Prefilled.ServerUri, "bob");

        Assert.NotEqual(Prefilled.DeviceId, id);
        Assert.True(StorageIds.IsValid(id));
    }
}
