using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Player;
using Matinee.App.Features.Shell;
using Matinee.App.Shortcuts;
using Matinee.Core;
using Matinee.Core.Playback;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

/// <summary>Tooltips and buttons name the key an action has now, in the layout the keyboard has now.</summary>
public sealed class ShortcutTipTests : IDisposable
{
    private readonly PlayerFixture _f = new();
    private readonly FakeKeyNames _names = new();
    private readonly ShortcutService _shortcuts;

    public ShortcutTipTests() => _shortcuts = new ShortcutService(_names);

    public void Dispose() => _f.Dispose();

    private void Change(ShortcutAction action, params KeyChord[] keys) => _shortcuts.Use(_shortcuts.Set.With(action, keys));

    private (Window Window, PlayerOverlayView View) ShowOverlay()
    {
        var vm = new PlayerViewModel(
            new PlayRequest(PlayerFixture.Movie, ShellFixture.Source("movie-1"), new TrackSelection(1, null), TimeSpan.Zero),
            _ => throw new InvalidOperationException("Nothing plays here."), _f.Shell.Settings, new FakeTimeProvider(), a => a(), _shortcuts);
        var view = new PlayerOverlayView { DataContext = vm };
        var window = new Window { Width = 1280, Height = 720, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    private static List<string?> Tips(Control view) =>
        [.. view.GetVisualDescendants().OfType<Button>().Select(b => ToolTip.GetTip(b) as string)];

    [AvaloniaFact]
    public void TooltipsFollowAChange()
    {
        var (window, view) = ShowOverlay();
        Assert.Contains("Mute (M)", Tips(view));

        Change(ShortcutCatalog.Of(PlayerCommand.ToggleMute), new KeyChord(PhysicalKey.U));
        Assert.Contains("Mute (U)", Tips(view));
        Change(ShortcutCatalog.Of(PlayerCommand.ToggleMute));
        Assert.Contains("Mute", Tips(view));
        window.Close();
    }

    /// <summary>A screen reader says "button" for an icon without a name.</summary>
    [AvaloniaFact]
    public void EveryPlayerButtonHasANameWithoutItsKey()
    {
        var (window, view) = ShowOverlay();
        var names = view.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("player"))
            .Select(b => (Tip: ToolTip.GetTip(b), Name: ControlAutomationPeer.CreatePeerForElement(b).GetName())).ToList();

        Assert.Contains(names, b => b.Name == "Mute");
        Assert.All(names, b => Assert.False(string.IsNullOrEmpty(b.Name) || b.Name.Contains('('), $"{b.Tip}: '{b.Name}'"));
        window.Close();
    }

    [AvaloniaFact]
    public void TooltipsFollowTheLayout()
    {
        var (window, view) = ShowOverlay();
        Assert.Contains("Playback speed ([ / ])", Tips(view));

        _names.Hungarian = true;
        _shortcuts.NamesChanged();

        Assert.Contains("Playback speed (Ő / Ú)", Tips(view));
        window.Close();
    }

    [AvaloniaFact]
    public void SaveFrameButtonNamesItsKey()
    {
        var (window, view) = ShowOverlay();
        var video = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoButton");
        var flyout = (Flyout)video.Flyout!;
        flyout.ShowAt(video);
        Dispatcher.UIThread.RunJobs();
        var save = ((Control)flyout.Content!).GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "SaveFrameButton");
        Assert.Equal("Save frame (P)", save.Content);

        Change(ShortcutCatalog.Of(PlayerCommand.SaveFrame), new KeyChord(PhysicalKey.J));

        Assert.Equal("Save frame (J)", save.Content);
        flyout.Hide();
        window.Close();
    }

    [AvaloniaFact]
    public void RefreshTipFollowsAChange()
    {
        var view = new ShellView { DataContext = new ShellViewModel(_f.Shell.Context with { Shortcuts = _shortcuts }) };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var button = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RefreshButton");
        Assert.Equal("Refresh (F5)", ToolTip.GetTip(button));

        Change(ShortcutCatalog.Of(AppCommand.Refresh), new KeyChord(PhysicalKey.R, KeyModifiers.Control));

        Assert.Equal("Refresh (Ctrl+R)", ToolTip.GetTip(button));
        window.Close();
    }

    [AvaloniaFact]
    public void ADetachedControlStopsListening()
    {
        var (window, view) = ShowOverlay();
        var mute = view.GetVisualDescendants().OfType<Button>().Single(b => ToolTip.GetTip(b) is "Mute (M)");
        window.Close();
        window.Content = null;
        Dispatcher.UIThread.RunJobs();

        Change(ShortcutCatalog.Of(PlayerCommand.ToggleMute), new KeyChord(PhysicalKey.U));

        Assert.Equal("Mute (M)", ToolTip.GetTip(mute));
    }

    /// <summary>A key written into a view would go on naming the default after the person changes it.</summary>
    [Fact]
    public void NoViewNamesAChangeableKeyByHand()
    {
        var views = Directory.GetFiles(AppSources(), "*.axaml", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")).ToList();
        Assert.NotEmpty(views);
        var literals = views.SelectMany(f => Regex.Matches(File.ReadAllText(f), @"(?:ToolTip\.Tip|Content)=""([^""{]*\([^""]*\))""")
            .Select(m => $"{Path.GetFileName(f)}: {m.Groups[1].Value}")).ToList();

        Assert.DoesNotContain(literals, l => !l.EndsWith(" (Esc)", StringComparison.Ordinal)
            && !l.EndsWith(" (Enter)", StringComparison.Ordinal)); // these two can't be changed
    }

    private static string AppSources([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "src", "Matinee.App"));
}
