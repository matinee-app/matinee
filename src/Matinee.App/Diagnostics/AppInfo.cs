using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Matinee.App.Diagnostics;

/// <summary>What a bug report needs to know about this copy of Matinee and the PC. Nothing here identifies the user.</summary>
public static class AppInfo
{
    /// <summary>The version without the commit after '+'; null when the build has none.</summary>
    public static string? Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];

    public static string Runtime => RuntimeInformation.FrameworkDescription;

    /// <summary>As winver says it: <c>Windows 11 24H2 (OS Build 26100.2314)</c>.</summary>
    public static string Windows()
    {
        if (!OperatingSystem.IsWindows()) return RuntimeInformation.OSDescription;
        var build = Environment.OSVersion.Version.Build;
        var name = build >= 22000 ? "Windows 11" : "Windows 10"; // the registry's product name still says 10 on 11
        var (release, revision) = ReadRelease();
        return $"{name}{(release is null ? "" : " " + release)} (OS Build {build}{(revision is null ? "" : "." + revision)})";
    }

    [SupportedOSPlatform("windows")]
    private static (string? Release, int? Revision) ReadRelease()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            return (key?.GetValue("DisplayVersion") as string, key?.GetValue("UBR") as int?);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return default;
        }
    }
}
