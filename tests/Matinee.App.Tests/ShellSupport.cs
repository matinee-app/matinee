using Matinee.App.Features.Shell;
using Matinee.App.Navigation;
using Matinee.App.Playback;
using Matinee.Core;
using Matinee.Core.Playback;
using Matinee.Core.Settings;
using Matinee.Core.Tracks;
using Matinee.Core.UserData;
using Matinee.Core.Collections;
using Matinee.Tests.Fakes;

namespace Matinee.App.Tests;

public sealed class RecordingLauncher : IPlaybackLauncher
{
    public List<PlayRequest> Requests { get; } = [];

    public Task LaunchAsync(PlayRequest request, CancellationToken ct)
    {
        Requests.Add(request);
        return Task.CompletedTask;
    }
}

/// <summary>A shell context over a <see cref="FakeMediaServer"/>, with recording launcher and notices.</summary>
public sealed class ShellFixture : IDisposable
{
    private readonly TempDir _dir = new();

    public FakeMediaServer Server { get; } = new();
    public RootProbe Root { get; } = new();
    public RecordingLauncher Launcher { get; } = new();
    public List<string> Notices { get; } = [];
    public TrackMemoryStore Memory { get; }
    public SettingsStore Settings { get; }
    public ShellContext Context { get; set; }
    public Matinee.App.Shortcuts.ShortcutService Shortcuts { get; } = new();
    public string DataDirectory => _dir.Path;

    public ShellFixture()
    {
        Memory = new TrackMemoryStore(_dir.Path);
        Settings = new SettingsStore(_dir.Path);
        var guard = new SessionGuard(() => Root.Root.ShowLogin(new Matinee.App.Features.Login.LoginRequest(SessionGuard.ExpiredMessage, null)), new InMemorySecretStore(), "0123456789abcdef0123456789abcdef");
        Context = new ShellContext(
            Server,
            "Pi",
            guard,
            new PlaybackPlanner(Server, Memory, () => Settings.Load().DefaultTracks, () => Settings.Load().Versions),
            Launcher,
            Memory,
            Settings,
            TimeProvider.System,
            Notices.Add,
            new UserDataHub(Server),
            new CollectionIndex(Server),
            new GridStateStore(_dir.Path),
            RecentSearches: new RecentSearchStore(_dir.Path),
            Prompt: (title, _, _, initial) =>
            {
                Prompts.Add(title);
                PromptInitial = initial;
                return Task.FromResult(PromptAnswer);
            },
            HomeLayout: new HomeLayoutStore(_dir.Path),
            RailLayout: new RailLayoutStore(_dir.Path),
            Shortcuts: Shortcuts,
            Confirm: (title, _, _) =>
            {
                Confirms.Add(title);
                return Task.FromResult(ConfirmAnswer);
            },
            NotifyAction: (message, label, action) =>
            {
                Notices.Add($"{message} [{label}]");
                NoticeAction = action;
            });
    }

    /// <summary>What the name prompt answers (null: cancelled), and the titles it was asked with.</summary>
    public string? PromptAnswer { get; set; }
    public List<string> Prompts { get; } = [];
    public string? PromptInitial { get; private set; }

    /// <summary>What a confirmation answers, and the titles it was asked with.</summary>
    public bool ConfirmAnswer { get; set; } = true;
    public List<string> Confirms { get; } = [];

    /// <summary>What the last notice's button does.</summary>
    public Action? NoticeAction { get; private set; }

    public static MediaItem Item(string id, MediaItemKind kind = MediaItemKind.Movie, TimeSpan? resume = null, string? seriesId = null) =>
        new(id, id, kind, seriesId, seriesId is null ? null : "Show", kind == MediaItemKind.Episode ? 1 : null,
            kind == MediaItemKind.Episode ? 1 : null, TimeSpan.FromMinutes(44), resume, false);

    public static PlaybackSource Source(string id) => new(id, "ms-" + id, new Uri($"http://fake/Videos/{id}/stream"),
        new Dictionary<string, string>(), 10_000_000, TimeSpan.FromMinutes(44),
        [new AudioTrack(1, "eng", "English", true)], [], []);

    public void Dispose()
    {
        // A write still running would hold a file in the folder, or make the folder again after its delete.
        Settings.FlushAsync(CancellationToken.None).WaitAsync(Wait.DefaultTimeout).GetAwaiter().GetResult();
        Memory.Drain();
        Assert.True(Context.Grids.Flush(Wait.DefaultTimeout), "the grid writes still ran");
        Assert.True(Context.RecentSearches!.Flush(Wait.DefaultTimeout), "the recent searches were still being written");
        Assert.True(Context.HomeLayout!.Flush(Wait.DefaultTimeout), "the home layout was still being written");
        Assert.True(Context.RailLayout!.Flush(Wait.DefaultTimeout), "the rail layout was still being written");
        _dir.Dispose();
    }
}
