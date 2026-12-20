using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Matinee.App.Platform.Windows;
using SkiaSharp;

namespace Matinee.App.Tests;

[SupportedOSPlatform("windows")]
public class ThumbBarTests
{
    [WindowsFact]
    public void ThumbButtonHasTheNativeLayout()
    {
        // THUMBBUTTON on x64: DWORD, UINT, UINT, (pad), HICON, WCHAR[260], DWORD, (pad).
        Assert.Equal(552, Marshal.SizeOf<ThumbBar.ThumbButton>());
        Assert.Equal(16, (int)Marshal.OffsetOf<ThumbBar.ThumbButton>(nameof(ThumbBar.ThumbButton.Icon)));
        Assert.Equal(544, (int)Marshal.OffsetOf<ThumbBar.ThumbButton>(nameof(ThumbBar.ThumbButton.Flags)));
    }

    [WindowsFact]
    public void TheTaskbarListIsCreated()
    {
        var taskbar = ThumbBar.CreateTaskbarList();
        Assert.NotEqual(0, taskbar);
        WinRt.Release(taskbar);
    }

    [WindowsFact]
    public void GlyphsRenderCentredWithStraightAlpha()
    {
        using var typeface = SKTypeface.FromFamilyName("Segoe MDL2 Assets");
        Assert.SkipWhen(typeface.FamilyName != "Segoe MDL2 Assets", "Segoe MDL2 Assets isn't installed");

        var pixels = ThumbBarIcons.Render(typeface, ThumbBarIcons.PlayGlyph, 16, SKColors.White);

        Assert.Equal(16 * 16 * 4, pixels.Length);
        var drawn = Enumerable.Range(0, 256).Where(i => pixels[i * 4 + 3] > 0).ToList();
        Assert.NotEmpty(drawn);
        // White stays white at every alpha (not darkened by premultiplication).
        Assert.All(drawn, i => Assert.Equal(255, pixels[i * 4]));
        // Roughly centred: the drawn pixels' mean column and row are near the middle.
        Assert.InRange(drawn.Average(i => i % 16), 5.5, 9.5);
        Assert.InRange(drawn.Average(i => i / 16), 5.5, 9.5);
    }

    private const uint WmDpiChanged = 0x02E0, WmSettingChange = 0x001A, WmSize = 0x0005;

    [WindowsFact]
    public void ADpiChangeChangesTheIcons() =>
        Assert.Equal(ThumbBar.IconChange.Dpi, ThumbBar.IconChangeOf(WmDpiChanged, 0));

    [WindowsFact]
    public void ASettingChangeChangesTheIconsOnlyForTheColourSet()
    {
        Assert.Equal(ThumbBar.IconChange.Theme, SettingChange("ImmersiveColorSet"));
        Assert.Equal(ThumbBar.IconChange.None, SettingChange("Policy"));
        Assert.Equal(ThumbBar.IconChange.None, ThumbBar.IconChangeOf(WmSettingChange, 0));
    }

    private static ThumbBar.IconChange SettingChange(string setting)
    {
        var text = Marshal.StringToHGlobalUni(setting);
        try
        {
            return ThumbBar.IconChangeOf(WmSettingChange, text);
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    [WindowsFact]
    public void OtherMessagesDoNotChangeTheIcons() => Assert.Equal(ThumbBar.IconChange.None, ThumbBar.IconChangeOf(WmSize, 0));

    [WindowsFact]
    public void TheIconSizeFollowsTheDpi()
    {
        Assert.Equal(16, ThumbBar.IconSize(96));
        Assert.Equal(32, ThumbBar.IconSize(192));
    }

    [WindowsFact]
    public void TheIconSetIsRebuiltOnlyWhenTheSizeOrThemeChanges()
    {
        using var set = new ThumbBar.IconSet(16, lightTaskbar: false);
        var first = set.Icons;

        Assert.Null(set.Update(16, lightTaskbar: false));
        Assert.Same(first, set.Icons);

        using (var replaced = set.Update(24, lightTaskbar: false))
            Assert.Same(first, replaced);
        var second = set.Icons;
        Assert.NotSame(first, second);

        using (var replaced = set.Update(24, lightTaskbar: true))
            Assert.Same(second, replaced);
        Assert.NotSame(second, set.Icons);
    }

    [WindowsFact]
    public void IconsAreCreated()
    {
        using (var typeface = SKTypeface.FromFamilyName("Segoe MDL2 Assets"))
            Assert.SkipWhen(typeface.FamilyName != "Segoe MDL2 Assets", "Segoe MDL2 Assets isn't installed");

        using var icons = ThumbBarIcons.Create(16, lightTaskbar: false);

        Assert.NotEqual(0, icons.Play);
        Assert.NotEqual(0, icons.Pause);
        Assert.NotEqual(0, icons.Next);
    }
}
