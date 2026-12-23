using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace Matinee.App.Platform.Windows;

/// <summary>What a window message says about the app's end.</summary>
public enum SessionSignal
{
    None,

    /// <summary>Restart Manager asks the app to close (<c>ENDSESSION_CLOSEAPP</c>): setup is about to update it.</summary>
    SetupWantsClose,

    /// <summary>Windows is shutting down, restarting or signing the user out.</summary>
    SessionEnding,
}

/// <summary>Reads <c>WM_QUERYENDSESSION</c> and <c>WM_ENDSESSION</c>. Pure, so it is tested on every platform.</summary>
public static class SessionSignals
{
    private const uint WM_QUERYENDSESSION = 0x11, WM_ENDSESSION = 0x16;
    private const nint ENDSESSION_CLOSEAPP = 0x1;

    /// <summary>
    /// <c>WM_QUERYENDSESSION</c>, or a <c>WM_ENDSESSION</c> whose <paramref name="wParam"/> says the end goes ahead:
    /// <see cref="SessionSignal.SetupWantsClose"/> with <c>ENDSESSION_CLOSEAPP</c>, else
    /// <see cref="SessionSignal.SessionEnding"/>. Anything else (an end that was cancelled too) is
    /// <see cref="SessionSignal.None"/>.
    /// </summary>
    public static SessionSignal Classify(uint msg, nint wParam, nint lParam)
    {
        // WM_QUERYENDSESSION's wParam is reserved; WM_ENDSESSION's is FALSE when the end was cancelled.
        if (msg != WM_QUERYENDSESSION && !(msg == WM_ENDSESSION && wParam != 0)) return SessionSignal.None;
        return (lParam & ENDSESSION_CLOSEAPP) != 0 ? SessionSignal.SetupWantsClose : SessionSignal.SessionEnding;
    }
}

/// <summary>
/// Watches the app's top-level windows for the end of the session and for setup's close request. Restart Manager asks
/// every top-level window (the main window, the player overlay), each with a query and then an end. It only listens:
/// Avalonia's own reply to each message stands, and Avalonia closes the app.
/// </summary>
public sealed class SessionWatcher
{
    private readonly ConditionalWeakTable<TopLevel, Win32Properties.CustomWndProcHookCallback> _hooks = [];
    private const uint WM_ENDSESSION = 0x16;
    private bool _endQueried;
    private bool _osShutdown;
    // The main window is closing for the operating system; it counts once that close has gone ahead (Closed).
    private bool _closingForOS;
    private bool _closedForOS;

    /// <summary>
    /// Windows is shutting down, restarting or signing out, or Restart Manager is closing the app by way of Avalonia's
    /// own window (setup or the uninstaller): a window was asked and the end wasn't cancelled, the lifetime's
    /// <c>ShutdownRequested</c> came from the operating system (and the end wasn't cancelled since), or the main window
    /// closed for the operating system.
    /// </summary>
    public bool SessionEnding => _endQueried || _osShutdown || _closedForOS;

    /// <summary>Setup asked the app to close, so it can update it, and hasn't called that off since.</summary>
    public bool ClosingForSetup { get; private set; }

    /// <summary>
    /// Raised when the end, or Restart Manager's request, is called off (<c>WM_ENDSESSION</c> FALSE): a main-window
    /// close put off while the player stops is the app's own from then on (<see cref="MainWindow.ForgetDeferredCloseReason"/>).
    /// </summary>
    public event Action? EndCalledOff;

    /// <summary>Listens to <paramref name="window"/>'s messages; a window already watched is left as it is.</summary>
    [SupportedOSPlatform("windows")]
    public void Attach(TopLevel window)
    {
        if (_hooks.TryGetValue(window, out _)) return;
        Win32Properties.CustomWndProcHookCallback hook = Hook;
        _hooks.Add(window, hook); // the window keeps it alive as long as its hook may be called
        WndProcHookChain.Add(window, hook);
    }

    private nint Hook(nint hwnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        OnMessage(msg, wParam, lParam);
        return 0;
    }

    internal void OnMessage(uint msg, nint wParam, nint lParam)
    {
        switch (SessionSignals.Classify(msg, wParam, lParam))
        {
            case SessionSignal.SetupWantsClose:
                ClosingForSetup = true;
                break;
            case SessionSignal.SessionEnding:
                _endQueried = true;
                break;
            case SessionSignal.None when msg == WM_ENDSESSION && wParam == 0:
                // The end, or Restart Manager's request, was called off (another app refused): the app goes on, and
                // a later plain close is a plain close again (it installs on close).
                _endQueried = false;
                _osShutdown = false;
                _closingForOS = false;
                ClosingForSetup = false;
                EndCalledOff?.Invoke();
                break;
        }
    }

    /// <summary>
    /// The lifetime's <c>ShutdownRequested</c>. Avalonia's own window answers <c>WM_QUERYENDSESSION</c> with it (and
    /// then shuts down), maybe before any watched window sees the message; but the lifetime's own <c>TryShutdown</c>,
    /// when the last window closes, raises it too. Only a request while the operating system is ending the session
    /// (<see cref="IsSystemShuttingDown"/>) counts. Avalonia's <c>ShutdownRequestedEventArgs.IsOSShutdown</c> says the
    /// same but is internal in 12.1.6.
    /// </summary>
    public void OnShutdownRequested(bool isOSShutdown)
    {
        if (isOSShutdown) _osShutdown = true;
    }

    /// <summary>
    /// The main window is closing. A close the operating system asked for (<see cref="WindowCloseReason.OSShutdown"/>)
    /// is no plain close: Restart Manager's request can reach Avalonia's own window first, which then closes ours with
    /// <c>SM_SHUTTINGDOWN</c> unset and no setup message seen by any watched window. It counts once the window has
    /// closed (<see cref="OnWindowClosed"/>). A close the main window puts off to stop the player, and then makes
    /// itself, is still the close it was: the app passes its <see cref="MainWindow.DeferredCloseReason"/>. A close
    /// that is refused for good leaves nothing behind once the next one (the user's, later) is judged; a called-off
    /// session end clears it too.
    /// </summary>
    public void OnWindowClosing(WindowCloseReason reason) => _closingForOS = reason == WindowCloseReason.OSShutdown;

    /// <summary>The main window has closed: for the operating system if its last <see cref="OnWindowClosing"/> said so.</summary>
    public void OnWindowClosed()
    {
        if (_closingForOS) _closedForOS = true;
    }

    /// <summary>Windows is ending the session (<c>SM_SHUTTINGDOWN</c>); not set by Restart Manager's close for setup.</summary>
    [SupportedOSPlatform("windows")]
    public static bool IsSystemShuttingDown() => Win32.GetSystemMetrics(Win32.SM_SHUTTINGDOWN) != 0;
}
