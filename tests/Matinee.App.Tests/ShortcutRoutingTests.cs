using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Details;
using Matinee.App.Features.Player;
using Matinee.App.Shortcuts;
using Matinee.Core;
using Matinee.Core.Playback;

namespace Matinee.App.Tests;

/// <summary>Key presses reach the actions the person's shortcuts give them, in the real windows.</summary>
public sealed class ShortcutRoutingTests : IDisposable
{
    private readonly PlayerFixture _f = new();

    public void Dispose() => _f.Dispose();

    private ShortcutService Shortcuts => _f.Shell.Shortcuts;

    private void Change(ShortcutAction action, params KeyChord[] keys) => Shortcuts.Use(Shortcuts.Set.With(action, keys));

    private MainWindow Window()
    {
        var window = new MainWindow { DataContext = _f.Root };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private bool OnDetails => _f.ShellVm.Pages.Current is DetailsViewModel;

    private int Loads => _f.Shell.Server.Calls.Count(c => c.StartsWith("GetItemDetailsAsync", StringComparison.Ordinal));

    [AvaloniaFact]
    public async Task ThePlayerUsesTheChangedKey()
    {
        await _f.OpenDetailsAsync();
        Change(ShortcutCatalog.Of(PlayerCommand.ToggleMute), new KeyChord(PhysicalKey.U));
        var vm = await _f.PlayAsync();

        Assert.False(vm.HandleKey(Key.M, KeyModifiers.None, PhysicalKey.M));
        Assert.False(_f.Player.State.IsMuted);
        Assert.True(vm.HandleKey(Key.U, KeyModifiers.None, PhysicalKey.U));
        Assert.True(_f.Player.State.IsMuted);
    }

    /// <summary>Next ignores a held key's repeats, so both of the player's windows must tell it when the key is let go: else
    /// the next press does nothing.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryNewPressOfNextWorksInBothWindows(bool overOverlay)
    {
        await _f.OpenDetailsAsync();
        MediaItem[] films = [.. Enumerable.Range(1, 3).Select(i => ShellFixture.Item($"film-{i}"))];
        await _f.Launcher.LaunchAsync(new PlayRequest(films[0], ShellFixture.Source(films[0].Id), new TrackSelection(1, null),
            TimeSpan.Zero) { Queue = PlayQueue.Of(films, shuffle: false) }, CancellationToken.None);
        var vm = _f.Root.Player!;
        await vm.StartWithAsync(0);
        Window window = Window();
        if (overOverlay)
        {
            window = new PlayerOverlayWindow { DataContext = vm };
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs();
        }

        Press(window, PhysicalKey.N, RawInputModifiers.Shift);
        await vm.PlayNextEpisodeCommand.ExecutionTask!;
        Press(window, PhysicalKey.N, RawInputModifiers.Shift);
        await vm.PlayNextEpisodeCommand.ExecutionTask!;
        Assert.Equal("film-2", vm.CurrentItem.Id);

        window.KeyReleaseQwerty(PhysicalKey.N, RawInputModifiers.Shift);
        Press(window, PhysicalKey.N, RawInputModifiers.Shift);
        await vm.PlayNextEpisodeCommand.ExecutionTask!;
        Assert.Equal("film-3", vm.CurrentItem.Id);
    }

    [AvaloniaFact]
    public async Task RefreshOnAnotherKey()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "RefreshButton").Focus();
        Change(ShortcutCatalog.Of(AppCommand.Refresh), new KeyChord(PhysicalKey.R, KeyModifiers.Control));
        var before = Loads;

        Press(window, PhysicalKey.F5);
        Assert.Equal(before, Loads);
        Press(window, PhysicalKey.R, RawInputModifiers.Control);
        Assert.Equal(before + 1, Loads);
    }

    [AvaloniaFact]
    public async Task BackOnAnotherKey()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        Change(ShortcutCatalog.Of(AppCommand.Back), new KeyChord(PhysicalKey.B, KeyModifiers.Control));

        Press(window, PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        Assert.True(OnDetails);
        Press(window, PhysicalKey.B, RawInputModifiers.Control);
        Assert.False(OnDetails);

        _f.ShellVm.Open(PlayerFixture.Movie);
        Dispatcher.UIThread.RunJobs();
        Press(window, PhysicalKey.Escape); // always
        Assert.False(OnDetails);
    }

    /// <summary>Search with a page under it, so Back has somewhere to go, and its box focused.</summary>
    private async Task<(MainWindow, TextBox)> InTheSearchBoxAsync()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        _f.ShellVm.Pages.Push(new Matinee.App.Features.Search.SearchViewModel(_f.Shell.Context, _f.ShellVm));
        Dispatcher.UIThread.RunJobs();
        var box = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "QueryBox");
        box.Text = "blade";
        box.Focus();
        Dispatcher.UIThread.RunJobs();
        return (window, box);
    }

    [AvaloniaFact]
    public async Task TextEditingWinsOverAShortcut()
    {
        var (window, box) = await InTheSearchBoxAsync();
        var page = _f.ShellVm.Pages.Current;
        Change(ShortcutCatalog.Of(AppCommand.Back), new KeyChord(PhysicalKey.A, KeyModifiers.Control));

        Press(window, PhysicalKey.A, RawInputModifiers.Control);

        Assert.Same(page, _f.ShellVm.Pages.Current);
        Assert.Equal("blade", box.SelectedText);
    }

    [AvaloniaFact]
    public async Task AltLeftGoesBackFromATextBox()
    {
        var (window, _) = await InTheSearchBoxAsync();
        Press(window, PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        Assert.True(OnDetails);
    }

    [AvaloniaFact]
    public async Task NothingRunsWhileRecording()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "RefreshButton").Focus();
        Shortcuts.IsRecording = true;
        var before = Loads;

        Press(window, PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
        Press(window, PhysicalKey.F, RawInputModifiers.Control);
        Press(window, PhysicalKey.F5);

        Assert.True(OnDetails);
        Assert.Equal(before, Loads);
    }

    [AvaloniaFact]
    public async Task NothingRunsUnderADialog()
    {
        await _f.OpenDetailsAsync();
        var window = Window();
        window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "RefreshButton").Focus();
        var answer = _f.Root.ConfirmAsync("Sure?", "", "Yes");
        Dispatcher.UIThread.RunJobs();
        var before = Loads;

        Press(window, PhysicalKey.F5);
        Press(window, PhysicalKey.ArrowLeft, RawInputModifiers.Alt);

        Assert.True(OnDetails);
        Assert.Equal(before, Loads);
        Press(window, PhysicalKey.Escape);
        Assert.False(await answer);
    }

    [AvaloniaFact]
    public async Task TheKeyHelpFollowsAChangeUntilThePlayerCloses()
    {
        await _f.OpenDetailsAsync();
        var vm = await _f.PlayAsync();
        Assert.Equal("Press ? or Esc, or click, to close.", vm.KeyHelpHint);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Change(ShortcutCatalog.Of(PlayerCommand.ShowKeyHelp), new KeyChord(PhysicalKey.H));

        Assert.Equal("Press H or Esc, or click, to close.", vm.KeyHelpHint);
        Assert.Contains(new PlayerKeyHelp("H", "Show these keys"), vm.KeyHelp.SelectMany(c => c).SelectMany(g => g.Rows));
        Assert.Contains(nameof(vm.KeyHelp), raised);
        Assert.Contains(nameof(vm.KeyHelpHint), raised);
        Change(ShortcutCatalog.Of(PlayerCommand.ShowKeyHelp));
        Assert.Equal("Press Esc, or click, to close.", vm.KeyHelpHint);

        await vm.CloseAsync();
        raised.Clear();
        Change(ShortcutCatalog.Of(PlayerCommand.ToggleMute));
        Assert.DoesNotContain(nameof(vm.KeyHelp), raised);
    }
}
