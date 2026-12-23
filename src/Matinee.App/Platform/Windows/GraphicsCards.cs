using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Matinee.App.Platform.Windows;

/// <summary>The names of the PC's graphics cards, for a problem report.</summary>
[SupportedOSPlatform("windows")]
public static unsafe partial class GraphicsCards
{
    private const uint MirroringDriver = 0x8; // screen sharing tools, not a card

    /// <summary>Each name once, separated by commas; null when Windows names none.</summary>
    public static string? Names()
    {
        var names = new List<string>();
        for (uint i = 0; ; i++)
        {
            var device = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
            if (!EnumDisplayDevicesW(null, i, &device, 0)) break;
            var name = new string(device.DeviceString);
            if ((device.StateFlags & MirroringDriver) == 0 && name.Length > 0 && !names.Contains(name)) names.Add(name);
        }
        return names.Count == 0 ? null : string.Join(", ", names);
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevicesW(string? device, uint index, DisplayDevice* found, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayDevice
    {
        public uint Size;
        public fixed char DeviceName[32];
        public fixed char DeviceString[128];
        public uint StateFlags;
        public fixed char DeviceId[128];
        public fixed char DeviceKey[128];
    }
}
