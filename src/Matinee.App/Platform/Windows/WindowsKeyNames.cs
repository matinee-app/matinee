using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Input;
using Matinee.App.Shortcuts;

namespace Matinee.App.Platform.Windows;

/// <summary>What the keys type in the keyboard layout Matinee's windows have now. <see cref="Watch"/> keeps it current.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsKeyNames : IKeyNames
{
    private const uint WM_INPUTLANGCHANGE = 0x0051;
    private const uint MAPVK_VSC_TO_VK_EX = 3;
    /// <summary>ToUnicodeEx: leave the keyboard's state alone, so an accent key asked about doesn't join the next letter typed.</summary>
    private const uint KeepState = 4;
    private const int VK_SHIFT = 0x10;

    /// <summary>The scan code of every key that types a character.</summary>
    private static readonly Dictionary<PhysicalKey, uint> ScanCodes = new()
    {
        [PhysicalKey.Digit1] = 0x02, [PhysicalKey.Digit2] = 0x03, [PhysicalKey.Digit3] = 0x04, [PhysicalKey.Digit4] = 0x05,
        [PhysicalKey.Digit5] = 0x06, [PhysicalKey.Digit6] = 0x07, [PhysicalKey.Digit7] = 0x08, [PhysicalKey.Digit8] = 0x09,
        [PhysicalKey.Digit9] = 0x0A, [PhysicalKey.Digit0] = 0x0B, [PhysicalKey.Minus] = 0x0C, [PhysicalKey.Equal] = 0x0D,
        [PhysicalKey.Q] = 0x10, [PhysicalKey.W] = 0x11, [PhysicalKey.E] = 0x12, [PhysicalKey.R] = 0x13, [PhysicalKey.T] = 0x14,
        [PhysicalKey.Y] = 0x15, [PhysicalKey.U] = 0x16, [PhysicalKey.I] = 0x17, [PhysicalKey.O] = 0x18, [PhysicalKey.P] = 0x19,
        [PhysicalKey.BracketLeft] = 0x1A, [PhysicalKey.BracketRight] = 0x1B,
        [PhysicalKey.A] = 0x1E, [PhysicalKey.S] = 0x1F, [PhysicalKey.D] = 0x20, [PhysicalKey.F] = 0x21, [PhysicalKey.G] = 0x22,
        [PhysicalKey.H] = 0x23, [PhysicalKey.J] = 0x24, [PhysicalKey.K] = 0x25, [PhysicalKey.L] = 0x26,
        [PhysicalKey.Semicolon] = 0x27, [PhysicalKey.Quote] = 0x28, [PhysicalKey.Backquote] = 0x29, [PhysicalKey.Backslash] = 0x2B,
        [PhysicalKey.Z] = 0x2C, [PhysicalKey.X] = 0x2D, [PhysicalKey.C] = 0x2E, [PhysicalKey.V] = 0x2F, [PhysicalKey.B] = 0x30,
        [PhysicalKey.N] = 0x31, [PhysicalKey.M] = 0x32, [PhysicalKey.Comma] = 0x33, [PhysicalKey.Period] = 0x34, [PhysicalKey.Slash] = 0x35,
        [PhysicalKey.IntlBackslash] = 0x56, [PhysicalKey.IntlRo] = 0x73, [PhysicalKey.IntlYen] = 0x7D,
    };

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> _watched = [];
    private nint _layout = Win32.GetKeyboardLayout(0);

    /// <summary>Takes up <paramref name="layout"/>, or the one Windows says is current. True when it's another one.</summary>
    public bool Refresh(nint layout = 0)
    {
        if (layout == 0) layout = Win32.GetKeyboardLayout(0);
        if (layout == _layout) return false;
        _layout = layout;
        return true;
    }

    public unsafe string? Typed(PhysicalKey key, bool shift)
    {
        if (!ScanCodes.TryGetValue(key, out var scanCode)) return null;
        var virtualKey = Win32.MapVirtualKeyEx(scanCode, MAPVK_VSC_TO_VK_EX, _layout);
        if (virtualKey == 0) return null;
        var state = stackalloc byte[256];
        new Span<byte>(state, 256).Clear();
        if (shift) state[VK_SHIFT] = 0x80;
        const int capacity = 8;
        var text = stackalloc char[capacity];
        var length = Win32.ToUnicodeEx(virtualKey, scanCode, state, text, capacity, KeepState, _layout);
        // Negative: a key that only adds an accent; the accent itself is there.
        return length == 0 ? null : new string(text, 0, length < 0 ? 1 : Math.Min(length, capacity));
    }

    /// <summary>Tells <paramref name="shortcuts"/> when the layout changes: Windows says so to the window in front, and a
    /// switch made in another app shows when Matinee is next in front. A window already watched (shown again) is left
    /// as it is.</summary>
    public void Watch(Window window, ShortcutService shortcuts)
    {
        if (!_watched.TryAdd(window, this)) return;
        WndProcHookChain.Add(window, (nint _, uint msg, nint _, nint lParam, ref bool _) =>
        {
            if (msg == WM_INPUTLANGCHANGE && Refresh(lParam)) shortcuts.NamesChanged();
            return 0;
        });
        window.Activated += (_, _) =>
        {
            if (Refresh()) shortcuts.NamesChanged();
        };
    }
}
