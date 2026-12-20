using Matinee.App.Features.Profiles;

namespace Matinee.App.Tests;

public sealed class ProfilePickerViewModelTests
{
    private readonly FakeProfiles _profiles = new();
    private int _backs;

    private ProfilePickerViewModel AtStartup() => new(_profiles, new ProfilesRequest(Manage: false, Back: null));
    private ProfilePickerViewModel OverShell() => new(_profiles, new ProfilesRequest(Manage: true, Back: () => _backs++));

    private static ProfileTileViewModel Tile(ProfilePickerViewModel picker, string id) => picker.Tiles.Single(t => t.Entry.Id == id);

    [Fact]
    public async Task PickSwitches()
    {
        var picker = AtStartup();
        await picker.PickCommand.ExecuteAsync(Tile(picker, "p-jill"));
        Assert.Equal(["p-jill"], _profiles.Switched);
    }

    [Fact]
    public async Task PickCurrentAtStartupSwitches()
    {
        var picker = AtStartup();
        await picker.PickCommand.ExecuteAsync(Tile(picker, "p-mate"));
        Assert.Equal(["p-mate"], _profiles.Switched);
    }

    [Fact]
    public async Task PickCurrentOverShellGoesBack()
    {
        var picker = OverShell();
        picker.ToggleManageCommand.Execute(null); // out of manage mode

        await picker.PickCommand.ExecuteAsync(Tile(picker, "p-mate"));

        Assert.Equal(1, _backs);
        Assert.Empty(_profiles.Switched);
    }

    [Fact]
    public async Task ManageModeOpensTheEditorInsteadOfSwitching()
    {
        var picker = AtStartup();
        Assert.Equal("Manage profiles", picker.ManageLabel);
        picker.ToggleManageCommand.Execute(null);
        Assert.Equal("Done", picker.ManageLabel);

        await picker.PickCommand.ExecuteAsync(Tile(picker, "p-jill"));

        Assert.Empty(_profiles.Switched);
        Assert.Equal("Edit profile", picker.Editor?.Title);
        Assert.Equal("Jill", picker.Editor?.Name);
    }

    [Fact]
    public void OverShellStartsInManageMode() => Assert.True(OverShell().IsManaging);

    [Fact]
    public void AddOpensAnEmptyEditor()
    {
        var picker = AtStartup();
        picker.AddCommand.Execute(null);
        Assert.Equal(("Add profile", ""), (picker.Editor!.Title, picker.Editor.Name));
    }

    [Fact]
    public void BackOnlyWhenTheRequestHasOne()
    {
        Assert.False(AtStartup().CanGoBack);
        var picker = OverShell();
        Assert.True(picker.CanGoBack);
        Assert.True(picker.TryGoBack());
        Assert.Equal(1, _backs);
    }

    [Fact]
    public void BackClosesAnOpenEditorFirst()
    {
        var picker = AtStartup();
        picker.AddCommand.Execute(null);
        Assert.True(picker.CanGoBack);

        Assert.True(picker.TryGoBack());

        Assert.Null(picker.Editor);
        Assert.False(picker.CanGoBack);
    }

    [Fact]
    public void TilesFollowProfileChanges()
    {
        var picker = AtStartup();
        _profiles.Set(FakeProfiles.Mate, FakeProfiles.Jill, new ProfileEntry("p-kids", "Kids", "teal", null, false));
        Assert.Equal(["p-mate", "p-jill", "p-kids"], picker.Tiles.Select(t => t.Entry.Id));
    }

    [Fact]
    public void FocusStartsOnTheCurrentProfile()
    {
        _profiles.Set(FakeProfiles.Jill, FakeProfiles.Mate);
        Assert.Equal("p-mate", AtStartup().FocusedTile?.Entry.Id);
    }

    [Fact]
    public void FocusStartsOnTheLastUsedProfileWhenNoneIsInUse()
    {
        _profiles.Set(FakeProfiles.Mate with { IsCurrent = false }, FakeProfiles.Jill);
        _profiles.LastUsedId = "p-jill";
        Assert.Equal("p-jill", AtStartup().FocusedTile?.Entry.Id);
    }

    [Fact]
    public void FocusStartsOnTheFirstWithNoCurrent()
    {
        _profiles.Set(FakeProfiles.Jill, FakeProfiles.Mate with { IsCurrent = false });
        Assert.Equal("p-jill", AtStartup().FocusedTile?.Entry.Id);
    }

    [Fact]
    public void CommandsWaitWhileBusy()
    {
        var picker = AtStartup();
        _profiles.SetBusy(true);
        Assert.False(picker.PickCommand.CanExecute(Tile(picker, "p-jill")));
        _profiles.SetBusy(false);
        Assert.True(picker.PickCommand.CanExecute(Tile(picker, "p-jill")));
    }

    [Fact]
    public void SavingInTheEditorClosesIt()
    {
        var picker = AtStartup();
        picker.AddCommand.Execute(null);
        picker.Editor!.Name = "Kids";

        picker.Editor.SaveCommand.Execute(null);

        Assert.Null(picker.Editor);
    }
}
