using Matinee.App.Platform.Windows;

namespace Matinee.App.Tests;

public sealed class SessionSignalTests
{
    private const uint QueryEndSession = 0x11, EndSession = 0x16, Close = 0x10;
    private const nint CloseApp = 0x1, Logoff = unchecked((int)0x80000000);

    [Theory]
    [InlineData(0x11u, 0, 0x1, SessionSignal.SetupWantsClose)]
    [InlineData(0x16u, 1, 0x1, SessionSignal.SetupWantsClose)]
    [InlineData(0x11u, 0, 0x0, SessionSignal.SessionEnding)]
    [InlineData(0x11u, 0, unchecked((int)0x80000000), SessionSignal.SessionEnding)] // ENDSESSION_LOGOFF
    [InlineData(0x16u, 0, 0x1, SessionSignal.None)]  // the end was cancelled
    [InlineData(0x10u, 0, 0x0, SessionSignal.None)]  // WM_CLOSE
    public void ClassifiesSessionMessages(uint msg, int wParam, int lParam, SessionSignal expected) =>
        Assert.Equal(expected, SessionSignals.Classify(msg, wParam, lParam));

    [Fact]
    public void ASetupCloseIsNotASessionEnd()
    {
        var watcher = new SessionWatcher();

        // Restart Manager asks every top-level window: the main window and the player overlay, query then end.
        for (var window = 0; window < 2; window++)
        {
            watcher.OnMessage(QueryEndSession, 0, CloseApp);
            watcher.OnMessage(EndSession, 1, CloseApp);
        }

        Assert.True(watcher.ClosingForSetup);
        Assert.False(watcher.SessionEnding);
    }

    [Fact]
    public void ASessionEndIsNotASetupClose()
    {
        var watcher = new SessionWatcher();

        watcher.OnMessage(Close, 0, 0);
        Assert.False(watcher.SessionEnding);

        watcher.OnMessage(QueryEndSession, 0, Logoff);
        watcher.OnMessage(EndSession, 1, Logoff);

        Assert.True(watcher.SessionEnding);
        Assert.False(watcher.ClosingForSetup);
    }

    [Fact]
    public void ACancelledSessionEndIsForgotten()
    {
        var watcher = new SessionWatcher();

        watcher.OnMessage(QueryEndSession, 0, Logoff);
        watcher.OnMessage(EndSession, 0, Logoff); // another app refused: the session goes on

        Assert.False(watcher.SessionEnding);
    }

    /// <summary>The lifetime's OS-started shutdown request goes with a session end that is then cancelled: a later plain close installs.</summary>
    [Fact]
    public void ACancelledSessionEndForgetsTheOSShutdownRequest()
    {
        var watcher = new SessionWatcher();

        watcher.OnShutdownRequested(isOSShutdown: true);
        watcher.OnMessage(QueryEndSession, 0, Logoff);
        watcher.OnMessage(EndSession, 0, Logoff);

        Assert.False(watcher.SessionEnding);
        Assert.False(watcher.ClosingForSetup);
    }

    /// <summary>
    /// Restart Manager calls its request off (another app refused): Matinee stays, a later plain close installs, and
    /// a new request counts again.
    /// </summary>
    [Fact]
    public void ACancelledSetupCloseRequestIsForgotten()
    {
        var watcher = new SessionWatcher();

        watcher.OnMessage(QueryEndSession, 0, CloseApp);
        Assert.True(watcher.ClosingForSetup);
        watcher.OnMessage(EndSession, 0, CloseApp);

        Assert.False(watcher.ClosingForSetup);
        Assert.False(watcher.SessionEnding);

        watcher.OnMessage(QueryEndSession, 0, CloseApp);
        Assert.True(watcher.ClosingForSetup);
    }

    /// <summary>
    /// A main-window close for the operating system that is refused for good (no close follows it from the app) leaves
    /// nothing behind: the user's own close, later, is a plain close.
    /// </summary>
    [Fact]
    public void ARefusedWindowCloseForTheOSIsForgottenAtTheNextClose()
    {
        var watcher = new SessionWatcher();

        watcher.OnWindowClosing(Avalonia.Controls.WindowCloseReason.OSShutdown); // refused: no Closed follows
        Assert.False(watcher.SessionEnding);

        watcher.OnWindowClosing(Avalonia.Controls.WindowCloseReason.WindowClosing); // the user's own close, later
        watcher.OnWindowClosed();
        Assert.False(watcher.SessionEnding);
    }

    /// <summary>A session end called off while a close for the operating system was still under way clears it.</summary>
    [Fact]
    public void ACalledOffEndClearsAWindowCloseUnderWay()
    {
        var watcher = new SessionWatcher();
        var calledOff = 0;
        watcher.EndCalledOff += () => calledOff++;

        watcher.OnWindowClosing(Avalonia.Controls.WindowCloseReason.OSShutdown);
        watcher.OnMessage(EndSession, 0, CloseApp);
        watcher.OnWindowClosed();

        Assert.False(watcher.SessionEnding);
        Assert.Equal(1, calledOff);
    }

    /// <summary>Once the main window has closed for the operating system the app is going: a cancel arriving after that changes nothing.</summary>
    [Fact]
    public void AWindowClosedForTheOSStaysCounted()
    {
        var watcher = new SessionWatcher();

        watcher.OnWindowClosing(Avalonia.Controls.WindowCloseReason.OSShutdown);
        watcher.OnWindowClosed();
        watcher.OnMessage(EndSession, 0, Logoff);

        Assert.True(watcher.SessionEnding);
    }

    /// <summary>The lifetime's own TryShutdown (the last window closed) raises ShutdownRequested too: only one the
    /// operating system started counts as the session ending.</summary>
    [Fact]
    public void OnlyAnOSShutdownRequestEndsTheSession()
    {
        var watcher = new SessionWatcher();

        watcher.OnShutdownRequested(isOSShutdown: false);
        Assert.False(watcher.SessionEnding);

        watcher.OnShutdownRequested(isOSShutdown: true);
        Assert.True(watcher.SessionEnding);
        Assert.False(watcher.ClosingForSetup);
    }

    /// <summary>A main window closed for the operating system (Restart Manager through Avalonia's own window, say) is
    /// no plain close; the user's close and the app's own shutdown are.</summary>
    [Fact]
    public void AWindowClosedForTheOSIsNotAPlainClose()
    {
        var watcher = new SessionWatcher();

        watcher.OnWindowClosing(Avalonia.Controls.WindowCloseReason.WindowClosing);
        watcher.OnWindowClosing(Avalonia.Controls.WindowCloseReason.ApplicationShutdown);
        watcher.OnWindowClosed();
        Assert.False(watcher.SessionEnding);

        watcher.OnWindowClosing(Avalonia.Controls.WindowCloseReason.OSShutdown);
        watcher.OnWindowClosed();
        Assert.True(watcher.SessionEnding);
        Assert.False(watcher.ClosingForSetup);
    }

    /// <summary>A test run is not a session end: a plain close must still install.</summary>
    [WindowsFact]
    public void TheSystemIsNotShuttingDownNow()
    {
        if (OperatingSystem.IsWindows()) Assert.False(SessionWatcher.IsSystemShuttingDown());
    }
}
