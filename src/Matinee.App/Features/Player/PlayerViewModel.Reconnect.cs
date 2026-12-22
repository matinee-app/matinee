using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.Core.Playback;

namespace Matinee.App.Features.Player;

/// <summary>A dropped connection: the session tries by itself, then the card offers "Try again". Close and Esc leave at any
/// moment, and the controls stay up for it.</summary>
public sealed partial class PlayerViewModel
{
    /// <summary>The session is trying to get the stream back.</summary>
    [ObservableProperty] public partial bool IsReconnecting { get; private set; }

    /// <summary>The card's title once it gave up; null otherwise.</summary>
    [ObservableProperty] public partial string? ConnectionError { get; private set; }

    /// <summary>"Stopped at 42:10".</summary>
    [ObservableProperty] public partial string? StoppedAtLabel { get; private set; }

    /// <summary>Nothing plays, so there is nothing to pause, seek or skip.</summary>
    internal bool IsConnectionLost => IsReconnecting || ConnectionError is not null;

    [RelayCommand]
    private void TryAgain() => _session?.TryAgain();

    private void ShowReconnect(ReconnectStatus? status)
    {
        var wasLost = IsConnectionLost;
        IsReconnecting = status is ReconnectStatus.Trying;
        ConnectionError = status switch
        {
            ReconnectStatus.ServerUnreachable => "Can't reach the server",
            ReconnectStatus.StreamStopped => "The video stopped",
            _ => null,
        };
        if (IsConnectionLost == wasLost)
        {
            UpdateKeepAwake();
            return;
        }
        if (IsConnectionLost) StoppedAtLabel = $"Stopped at {PositionLabel}";
        if (_player is { } p) OnStateChanged(p.State);
        ShowControls();
    }

    /// <summary>The player starts a loaded file without delays, but it's still the same video.</summary>
    private void OnReconnected()
    {
        SetSubtitleDelay(_subtitleDelay);
        SetAudioDelay(_audioDelay);
    }
}
