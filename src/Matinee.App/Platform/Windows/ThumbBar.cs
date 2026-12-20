using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Microsoft.Win32;

namespace Matinee.App.Platform.Windows;

/// <summary>
/// Play/pause and next-episode buttons on the main window's taskbar thumbnail (<c>ITaskbarList3</c>). Windows allows
/// adding the buttons once per taskbar button, after it exists (<c>TaskbarButtonCreated</c>, sent again when Explorer
/// restarts); after that they're only updated, and hidden while nothing plays. Clicks arrive as <c>WM_COMMAND</c> with
/// <c>THBN_CLICKED</c> through Avalonia's window-procedure hook. The icons are drawn for the window's DPI and the taskbar's
/// theme, and redrawn when either changes (<c>WM_DPICHANGED</c>, <c>WM_SETTINGCHANGE</c> "ImmersiveColorSet"). UI thread
/// only.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class ThumbBar : IDisposable
{
    private const uint IdPlayPause = 1, IdNext = 2;
    private const uint WmCommand = 0x0111, ThbnClicked = 0x1800;
    private const uint ThbIcon = 0x2, ThbTooltip = 0x4, ThbFlags = 0x8;
    private const uint ThbfEnabled = 0, ThbfDisabled = 0x1, ThbfHidden = 0x8;
    private const uint WmDpiChanged = 0x02E0, WmSettingChange = 0x001A;
    private const int SmCxSmIcon = 49;

    // ITaskbarList3 (IUnknown, ITaskbarList, ITaskbarList2, then its own members)
    private const int SlotHrInit = 3, SlotThumbBarAddButtons = 15, SlotThumbBarUpdateButtons = 16;
    private static readonly Guid ClsidTaskbarList = new("56fdf344-fd6d-11d0-958a-006097c9a090");
    private static readonly Guid IidTaskbarList3 = new("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf");

    private readonly Window _window;
    private readonly nint _hwnd;
    private readonly uint _taskbarCreated;
    private readonly Win32Properties.CustomWndProcHookCallback _hook;
    private readonly Action<MediaButton> _onClick;
    private readonly Action<Exception> _onError;
    private nint _taskbar;
    private IconSet? _icons;
    private bool _added, _visible, _paused, _hasNext;

    /// <param name="onError">A failure inside the window procedure (it can't throw there).</param>
    public ThumbBar(Window window, Action<MediaButton> onClick, Action<Exception> onError)
    {
        _window = window;
        _hwnd = window.TryGetPlatformHandle()?.Handle ?? throw new InvalidOperationException("No window handle.");
        _onClick = onClick;
        _onError = onError;
        _taskbarCreated = RegisterWindowMessageW("TaskbarButtonCreated");
        _taskbar = CreateTaskbarList();
        _icons = new IconSet(IconSize(GetDpiForWindow(_hwnd)), LightTaskbar());
        _hook = WndProc;
        WndProcHookChain.Add(window, _hook);
    }

    /// <summary>An initialised ITaskbarList3 (released by the caller).</summary>
    internal static nint CreateTaskbarList()
    {
        var clsid = ClsidTaskbarList;
        var iid = IidTaskbarList3;
        WinRt.Check(CoCreateInstance(&clsid, 0, 1 /* CLSCTX_INPROC_SERVER */, &iid, out var taskbar));
        try
        {
            WinRt.Check(((delegate* unmanaged<nint, int>)WinRt.Slot(taskbar, SlotHrInit))(taskbar));
        }
        catch
        {
            WinRt.Release(taskbar);
            throw;
        }
        return taskbar;
    }

    public void Show(bool paused, bool hasNext)
    {
        _visible = true;
        _paused = paused;
        _hasNext = hasNext;
        Apply();
    }

    public void Hide()
    {
        _visible = false;
        Apply();
    }

    /// <summary>Adds the buttons the first time they're shown, updates them afterwards. Adding fails while the taskbar
    /// button doesn't exist yet; it's retried on <c>TaskbarButtonCreated</c>.</summary>
    private void Apply()
    {
        if (_taskbar == 0 || (!_added && !_visible)) return;
        var buttons = stackalloc ThumbButton[2];
        var hidden = _visible ? 0 : ThbfHidden;
        var icons = _icons!.Icons;
        Fill(&buttons[0], IdPlayPause, _paused ? icons.Play : icons.Pause, _paused ? "Play" : "Pause",
            ThbfEnabled | hidden);
        Fill(&buttons[1], IdNext, icons.Next, "Next episode", (_hasNext ? ThbfEnabled : ThbfDisabled) | hidden);
        var slot = _added ? SlotThumbBarUpdateButtons : SlotThumbBarAddButtons;
        var hr = ((delegate* unmanaged<nint, nint, uint, ThumbButton*, int>)WinRt.Slot(_taskbar, slot))(_taskbar, _hwnd, 2, buttons);
        if (_added) WinRt.Check(hr);
        else _added = hr >= 0;
    }

    private static void Fill(ThumbButton* button, uint id, nint icon, string tip, uint flags)
    {
        button->Mask = ThbIcon | ThbTooltip | ThbFlags;
        button->Id = id;
        button->Icon = icon;
        button->Flags = flags;
        var length = Math.Min(tip.Length, ThumbButton.TipLength - 1);
        for (var i = 0; i < length; i++) button->Tip[i] = tip[i];
        button->Tip[length] = '\0';
    }

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        try
        {
            if (msg == _taskbarCreated)
            {
                _added = false; // a new taskbar button (Explorer restarted): add them again
                if (_visible) Apply();
            }
            else if (msg == WmCommand && ((nuint)wParam >> 16 & 0xffff) == ThbnClicked)
            {
                var id = (uint)((nuint)wParam & 0xffff);
                if (id == IdPlayPause) _onClick(MediaButton.TogglePlayPause);
                else if (id == IdNext) _onClick(MediaButton.Next);
                else return 0;
                handled = true;
            }
            else if (IconChangeOf(msg, lParam) is var change and not IconChange.None)
            {
                // WM_DPICHANGED carries the new DPI (LOWORD of wParam); the window may not report it yet.
                RefreshIcons(change == IconChange.Dpi ? (uint)((nuint)wParam & 0xffff) : GetDpiForWindow(_hwnd));
            }
        }
        catch (Exception e) when (e is COMException or ExternalException or InvalidOperationException
                                      or UnauthorizedAccessException)
        {
            _onError(e);
        }
        return 0;
    }

    /// <summary>Redraws the icons for <paramref name="dpi"/> and the taskbar's theme when either changed, and puts them on
    /// the buttons. Never handled: Avalonia acts on these messages too.</summary>
    private void RefreshIcons(uint dpi)
    {
        if (_icons is null) return;
        using var replaced = _icons.Update(IconSize(dpi), LightTaskbar());
        if (replaced is not null) Apply();
    }

    /// <summary>The taskbar follows the "Windows mode" (system) theme, not the apps' one.</summary>
    private static bool LightTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_taskbar == 0) return;
        WndProcHookChain.Remove(_window, _hook); // the buttons go with the window's taskbar button
        WinRt.Release(_taskbar);
        _taskbar = 0;
        _icons?.Dispose();
        _icons = null;
    }

    internal enum IconChange { None, Dpi, Theme }

    /// <summary>What a window message changes about the icons: their size (<c>WM_DPICHANGED</c>: the window moved to a
    /// monitor with another scale, or its monitor's scale changed), or their colour (<c>WM_SETTINGCHANGE</c>
    /// "ImmersiveColorSet": the Windows mode, light or dark, among others).</summary>
    internal static IconChange IconChangeOf(uint msg, nint lParam) =>
        msg == WmDpiChanged ? IconChange.Dpi
        : msg == WmSettingChange && lParam != 0
          && MemoryMarshal.CreateReadOnlySpanFromNullTerminated((char*)lParam).SequenceEqual("ImmersiveColorSet")
            ? IconChange.Theme
        : IconChange.None;

    /// <summary>The small-icon size at <paramref name="dpi"/>.</summary>
    internal static int IconSize(uint dpi)
    {
        var size = GetSystemMetricsForDpi(SmCxSmIcon, dpi);
        return size > 0 ? size : 16;
    }

    /// <summary>The icons for one size and taskbar theme, rebuilt when either changes.</summary>
    internal sealed class IconSet(int size, bool lightTaskbar) : IDisposable
    {
        private (int Size, bool Light) _built = (size, lightTaskbar);

        public ThumbBarIcons Icons { get; private set; } = ThumbBarIcons.Create(size, lightTaskbar);

        /// <summary>Rebuilds for <paramref name="size"/> and the theme, returning the icons replaced (dispose them once
        /// the buttons show the new ones), or null when they already fit.</summary>
        public ThumbBarIcons? Update(int size, bool lightTaskbar)
        {
            if (_built == (size, lightTaskbar)) return null;
            var old = Icons;
            Icons = ThumbBarIcons.Create(size, lightTaskbar);
            _built = (size, lightTaskbar);
            return old;
        }

        public void Dispose() => Icons.Dispose();
    }

    /// <summary>THUMBBUTTON.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ThumbButton
    {
        public const int TipLength = 260;
        public uint Mask;
        public uint Id;
        public uint Bitmap;
        public nint Icon;
        public fixed char Tip[TipLength];
        public uint Flags;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, out nint result);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessageW(string name);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetricsForDpi(int index, uint dpi);
}
