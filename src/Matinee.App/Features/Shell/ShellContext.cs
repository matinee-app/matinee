using Matinee.App.Navigation;
using Matinee.App.Playback;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Core.UserData;
using Matinee.Core.Collections;
using Matinee.App.Features.Cards;

namespace Matinee.App.Features.Shell;

/// <summary>What the signed-in pages share. Built by <see cref="AppServices"/>; tests build it over a fake server.
/// <see cref="Prompt"/> asks for one line of text over the window (title, placeholder, confirm label, text to start from):
/// the trimmed text, or null when cancelled. <see cref="Confirm"/> asks a yes/no question (title, message, confirm label).
/// <see cref="LogError"/> logs a failure the page shows or works around (area, error).
/// <see cref="NotifyAction"/> is <see cref="Notify"/> with a button (message, button, what it does).</summary>
public sealed record ShellContext(
    IMediaServer Server,
    string ServerName,
    SessionGuard Guard,
    PlaybackPlanner Planner,
    IPlaybackLauncher Launcher,
    TrackMemoryStore TrackMemory,
    SettingsStore Settings,
    TimeProvider Time,
    Action<string> Notify,
    UserDataHub UserData,
    CollectionIndex Collections,
    GridStateStore Grids,
    IAccounts? Accounts = null,
    PreviewDiskCache? Previews = null,
    Updates.UpdateService? Updates = null,
    Func<Uri, bool>? OpenUrl = null,
    Profiles.IProfiles? Profiles = null,
    RecentSearchStore? RecentSearches = null,
    Func<string, string, string, string, Task<string?>>? Prompt = null,
    HomeLayoutStore? HomeLayout = null,
    Func<string, string, string, Task<bool>>? Confirm = null,
    Action<string, string, Action>? NotifyAction = null,
    Shortcuts.ShortcutService? Shortcuts = null,
    RailLayoutStore? RailLayout = null,
    Theming.ThemeService? Theme = null,
    Action<bool>? UseGamepad = null,
    Gamepads.PadNamesInUse? PadNames = null,
    Action<string, Exception>? LogError = null,
    Diagnostics.HelpDesk? Help = null);

/// <summary>A page that talks to the server: 401s go through the session guard, and network failures read
/// "Can't reach {server}." above Retry.</summary>
public abstract class ServerPageViewModel : PageViewModel
{
    /// <summary>Listens for watched and favorite changes from the moment it exists until it leaves the stack, so a page
    /// under another one stays current too.</summary>
    protected ServerPageViewModel(ShellContext context)
    {
        Context = context;
        context.UserData.Changed += HandleUserDataChanged;
    }

    protected ShellContext Context { get; }

    /// <summary>The cards this page shows; each follows watched and favorite changes for its item.</summary>
    protected virtual IEnumerable<MediaCardViewModel> Cards => [];

    /// <summary>After the cards have taken a change: page-specific state (an item page's own buttons).</summary>
    protected virtual void OnUserDataChanged(UserDataChange change) { }

    private void HandleUserDataChanged(UserDataChange change)
    {
        if (IsClosed) return;
        foreach (var card in Cards) card.Apply(change);
        OnUserDataChanged(change);
    }

    /// <summary>Sealed so no page can skip unsubscribing (a page under another one would keep receiving changes, and
    /// stay alive, forever). Pages put their own teardown in <see cref="OnPageClosed"/>.</summary>
    protected sealed override void OnClosed()
    {
        Context.UserData.Changed -= HandleUserDataChanged;
        OnPageClosed();
    }

    /// <summary>The page is leaving the stack, after it has stopped listening for changes.</summary>
    protected virtual void OnPageClosed() { }

    protected IMediaServer Server => Context.Server;

    public sealed override Task OnNavigatedToAsync(CancellationToken ct) => Context.Guard.RunAsync(() => LoadAsync(ct));

    protected abstract Task LoadAsync(CancellationToken ct);

    protected override void OnLoadFailed(Exception error) => Context.LogError?.Invoke("page", error);

    protected override string DescribeError(Exception error) => ServerErrors.IsUnreachable(error)
        ? $"Can't reach {Context.ServerName}."
        : base.DescribeError(error);
}
