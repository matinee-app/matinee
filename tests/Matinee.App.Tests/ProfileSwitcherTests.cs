using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Shell;

namespace Matinee.App.Tests;

public sealed class ProfileSwitcherTests : IDisposable
{
    private readonly FakeProfiles _profiles = new();
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Fact]
    public void ProfileSwitcherShowsCurrentNameColorAndTooltip()
    {
        var vm = new ProfileSwitcherViewModel(_profiles);

        Assert.Equal("Mate", vm.Name);
        Assert.Equal("blue", vm.ColorKey);
        Assert.Equal("Profile: Mate", vm.ToolTip);
        Assert.Equal(["Mate", "Jill"], vm.Rows.Select(r => r.Name));
        Assert.Equal([true, false], vm.Rows.Select(r => r.IsCurrent));
    }

    [Fact]
    public async Task PickOtherSwitches()
    {
        var vm = new ProfileSwitcherViewModel(_profiles);

        await vm.PickCommand.ExecuteAsync(vm.Rows[1]);

        Assert.Equal(["p-jill"], _profiles.Switched);
    }

    [Fact]
    public async Task PickCurrentDoesNothing()
    {
        var vm = new ProfileSwitcherViewModel(_profiles);

        await vm.PickCommand.ExecuteAsync(vm.Rows[0]);

        Assert.Empty(_profiles.Switched);
    }

    [Fact]
    public void ManageShowsPicker()
    {
        var vm = new ProfileSwitcherViewModel(_profiles);

        vm.ManageCommand.Execute(null);

        Assert.Equal(1, _profiles.PickerShown);
    }

    [Fact]
    public void FollowsProfileChanges()
    {
        var vm = new ProfileSwitcherViewModel(_profiles);

        _profiles.Set(FakeProfiles.Mate with { IsCurrent = false }, FakeProfiles.Jill with { IsCurrent = true, Name = "Jilly" });

        Assert.Equal("Jilly", vm.Name);
        Assert.Equal("terracotta", vm.ColorKey);
        Assert.Equal("Profile: Jilly", vm.ToolTip);
        Assert.Equal([false, true], vm.Rows.Select(r => r.IsCurrent));

        vm.Close();
        _profiles.Set(FakeProfiles.Mate);
        Assert.Equal("Jilly", vm.Name);
    }

    [Fact]
    public void WaitsWhileBusy()
    {
        var vm = new ProfileSwitcherViewModel(_profiles);

        _profiles.SetBusy(true);

        Assert.False(vm.PickCommand.CanExecute(vm.Rows[1]));
        Assert.False(vm.ManageCommand.CanExecute(null));
        _profiles.SetBusy(false);
        Assert.True(vm.ManageCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task RailBottomSectionOrder()
    {
        var accounts = new FakeAccounts(new AccountEntry("b1", "Den", "bob", "http://b/", true));
        var shell = new ShellViewModel(_f.Context with { Accounts = accounts, Profiles = _profiles });
        var view = new ShellView { DataContext = shell };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        await shell.StartAsync();
        Dispatcher.UIThread.RunJobs();

        var rail = view.GetVisualDescendants().OfType<DockPanel>().First(d => d.Name == "Rail");
        var bottomUp = rail.Children.Where(c => DockPanel.GetDock(c) == Dock.Bottom).Select(c => c switch
        {
            Button { Name: { } name } => name,
            ContentControl => "Settings",
            Border { Classes: var classes } when classes.Contains("railDivider") => "divider",
            _ => c.GetType().Name,
        }).ToList();
        Assert.Equal(["Settings", "RefreshButton", "divider", "ServerButton", "ProfileButton", "divider"], bottomUp);
        var scroller = Assert.IsType<ScrollViewer>(rail.Children[^1]);
        Assert.IsType<ItemsControl>(scroller.Content);

        var profileButton = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ProfileButton");
        Assert.Equal("Profile: Mate", ToolTip.GetTip(profileButton));
        Assert.Contains(profileButton.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Mate");
        var serverButton = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ServerButton");
        Assert.Contains(serverButton.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Den");

        profileButton.Flyout!.ShowAt(profileButton);
        Dispatcher.UIThread.RunJobs();
        var texts = ((Control)((Flyout)profileButton.Flyout).Content!).GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Who's watching?", texts);
        Assert.Contains("Jill", texts);
        Assert.Contains("Manage profiles\u2026", texts);
        window.Close();
    }
}
