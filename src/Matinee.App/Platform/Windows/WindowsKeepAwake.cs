using System.Runtime.Versioning;

namespace Matinee.App.Platform.Windows;

/// <summary>SetThreadExecutionState on the UI thread, which lives as long as the request. mpv's own screensaver
/// blocking may not apply to an embedded mpv, so Matinee asks Windows itself.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsKeepAwake : IKeepAwake
{
    private bool _awake;

    public void Set(bool awake)
    {
        if (awake == _awake) return;
        _awake = awake;
        // Returns 0 on failure. Nothing else would keep the screen on, so a failed request is let go.
        _ = Win32.SetThreadExecutionState(awake
            ? Win32.ES_CONTINUOUS | Win32.ES_SYSTEM_REQUIRED | Win32.ES_DISPLAY_REQUIRED
            : Win32.ES_CONTINUOUS);
    }

    public void Touch() => _ = Win32.SetThreadExecutionState(Win32.ES_SYSTEM_REQUIRED | Win32.ES_DISPLAY_REQUIRED);
}
