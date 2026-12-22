using System.Globalization;
using Matinee.Core.Settings;

namespace Matinee.Mpv;

/// <summary>The mpv options for the subtitle size and style. The style is normalized first, so a hand-edited value
/// never reaches mpv out of range.</summary>
public static class SubtitleOptions
{
    public static IReadOnlyList<(string Name, string Value)> For(SubtitleStyle style, double scale)
    {
        var s = style.Normalize();
        return
        [
            ("sub-scale", Number(scale)),
            ("sub-font", s.Font),
            ("sub-color", s.TextColor),
            ("sub-outline-color", s.OutlineColor),
            ("sub-outline-size", Number(s.OutlineSize)),
            ("sub-shadow-offset", Number(s.ShadowOffset)),
            ("sub-border-style", s.BackgroundBox ? "background-box" : "outline-and-shadow"),
            ("sub-pos", Number(s.Position)),
            // "scale" is mpv's default: ASS keeps its own styles, only the size applies. "force" overrides them all.
            ("sub-ass-override", s.OverrideEmbedded ? "force" : "scale"),
        ];
    }

    internal static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
