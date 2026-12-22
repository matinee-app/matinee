using Matinee.App.Features.Shell;
using Matinee.Core.Settings;

namespace Matinee.App.Tests;

public sealed class RailStateTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly SettingsStore _settings;
    private readonly RailState _rail;

    public RailStateTests()
    {
        _settings = new SettingsStore(_dir.Path);
        _rail = new RailState(_settings, _ => { });
    }

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task TheChoiceIsKeptForTheNextStart()
    {
        Assert.True(_rail.ShowsNames);

        _rail.ToggleCommand.Execute(null);
        await _rail.PendingSave;

        Assert.False(new RailState(_settings, _ => { }).ShowsNames);
    }

    [Fact]
    public async Task ANarrowWindowMakesTheRailSlimWithoutChangingTheChoice()
    {
        _rail.IsWide = false;
        await _rail.PendingSave;

        Assert.False(_rail.ShowsNames);
        Assert.False(_rail.ToggleCommand.CanExecute(null));
        Assert.True(_settings.Load().RailOpen);

        _rail.IsWide = true;
        Assert.True(_rail.ShowsNames);
    }

    [Fact]
    public async Task QuickTogglesSaveTheLastChoice()
    {
        _rail.ToggleCommand.Execute(null);
        var first = _rail.PendingSave;
        _rail.ToggleCommand.Execute(null);
        await Task.WhenAll(first, _rail.PendingSave);

        Assert.True(_settings.Load().RailOpen);
    }
}
