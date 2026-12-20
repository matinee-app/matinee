using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Player;

/// <summary>One entry of the aspect menu: the mpv ratio ("2.35:1"), or null for the file's own (Auto).</summary>
public sealed record AspectOption(string? Value, string Label);

/// <summary>The Video menu and its keys: an aspect ratio override (C), fill screen (W), deinterlace (D) and save the frame
/// (P). mpv keeps all three settings across files, so they last for every video played in a row; fill screen is also the
/// profile's (applied at start, saved on close, like night mode), the others start from the default in a new player.</summary>
public sealed partial class PlayerViewModel
{
    public static IReadOnlyList<AspectOption> AspectOptions { get; } =
    [
        new(null, "Auto"), new("16:9", "16:9"), new("4:3", "4:3"),
        new("1.85:1", "1.85:1"), new("2.35:1", "2.35:1"), new("2.39:1", "2.39:1"),
    ];

    /// <summary>The menu's checked aspect. Picking one sets it.</summary>
    [ObservableProperty] public partial AspectOption? SelectedAspect { get; set; } = AspectOptions[0];

    [ObservableProperty] public partial bool IsFillScreen { get; private set; }
    [ObservableProperty] public partial bool IsDeinterlace { get; private set; }

    /// <summary>The menu's switches, bound both ways: a click or a drag of the knob sets it, and a key moves the switch.</summary>
    public bool FillScreenSwitch
    {
        get => IsFillScreen;
        set
        {
            if (value != IsFillScreen) ToggleFillScreen();
        }
    }

    public bool DeinterlaceSwitch
    {
        get => IsDeinterlace;
        set
        {
            if (value != IsDeinterlace) ToggleDeinterlace();
        }
    }

    partial void OnIsFillScreenChanged(bool value) => OnPropertyChanged(nameof(FillScreenSwitch));
    partial void OnIsDeinterlaceChanged(bool value) => OnPropertyChanged(nameof(DeinterlaceSwitch));

    // Frames still being written: their names are taken, though the files aren't there yet.
    private readonly HashSet<string> _framesSaving = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where saved frames go; Pictures\Matinee unless a test says otherwise.</summary>
    public string FramesFolder { get; init; } = FrameFile.DefaultFolder;

    /// <summary>The last save started from a key (tests await it).</summary>
    public Task? PendingFrame { get; private set; }

    // The options, for the info overlay's timer thread.
    private VideoOptions _videoForInfo = VideoOptions.Default;
    private AspectOption _aspect = AspectOptions[0];

    private void CycleAspect()
    {
        var index = AspectOptions.ToList().FindIndex(o => o == _aspect);
        ApplyAspect(AspectOptions[(index + 1) % AspectOptions.Count]);
    }

    partial void OnSelectedAspectChanged(AspectOption? value)
    {
        if (_syncing) return;
        if (value is not null && value != _aspect) ApplyAspect(value);
        // Ctrl+click unchecks in a list, but the aspect stays: check it again once the list is done with the click.
        else if (value is null) _post(() => SyncAspect());
    }

    private void ApplyAspect(AspectOption option)
    {
        if (_player is null) return;
        _player.SetAspectOverride(option.Value);
        _aspect = option;
        SyncAspect();
        PublishVideoOptions();
        ShowNotice(option.Value is null ? "Aspect auto" : $"Aspect {option.Label}");
    }

    private void SyncAspect()
    {
        var wasSyncing = _syncing;
        _syncing = true;
        try
        {
            SelectedAspect = _aspect;
        }
        finally
        {
            _syncing = wasSyncing;
        }
    }

    [RelayCommand]
    private void ToggleFillScreen()
    {
        if (_player is null) return;
        ApplyFillScreen(!IsFillScreen);
        ShowNotice(IsFillScreen ? "Fill screen on" : "Fill screen off");
    }

    private void ApplyFillScreen(bool on)
    {
        _player?.SetFillScreen(on);
        IsFillScreen = on;
        PublishVideoOptions();
    }

    [RelayCommand]
    private void ToggleDeinterlace()
    {
        if (_player is not { } p) return;
        p.SetDeinterlace(!IsDeinterlace);
        IsDeinterlace = !IsDeinterlace;
        PublishVideoOptions();
        ShowNotice(IsDeinterlace ? "Deinterlace on" : "Deinterlace off");
    }

    private void PublishVideoOptions() =>
        Volatile.Write(ref _videoForInfo, new VideoOptions(_aspect.Value, IsFillScreen, IsDeinterlace));

    /// <summary>The frame on screen, without subtitles, as a PNG in <see cref="FramesFolder"/>; a notice names the file.</summary>
    [RelayCommand]
    private async Task SaveFrameAsync()
    {
        if (_player is not { } p) return;
        var path = FrameFile.PathFor(FramesFolder, Title, p.State.Position, f => _framesSaving.Contains(f) || File.Exists(f));
        _framesSaving.Add(path);
        try
        {
            await p.SaveFrameAsync(path);
            ShowNotice($"Frame saved: {Path.GetFileName(path)}");
        }
        catch (PlayerException)
        {
            ShowNotice("Couldn't save the frame");
        }
        finally
        {
            _framesSaving.Remove(path);
        }
    }
}
