using System.Globalization;
using System.Text;

namespace Matinee.App.Features.Player;

/// <summary>Where a saved frame goes: <c>&lt;title&gt; &lt;hh-mm-ss&gt;.png</c> in the folder, with the characters Windows
/// refuses in a file name dropped, and " (2)", " (3)"… when the name is taken.</summary>
public static class FrameFile
{
    /// <summary>Pictures\Matinee.</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Matinee");

    private static readonly HashSet<char> Invalid = [.. Path.GetInvalidFileNameChars(), '<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>Titles are cut to this, so the name stays well inside Windows' 255.</summary>
    public const int MaxTitleLength = 200;

    public static string PathFor(string folder, string title, TimeSpan position, Func<string, bool> exists)
    {
        var stem = $"{Clean(title)} {Stamp(position)}";
        var path = Path.Combine(folder, stem + ".png");
        for (var n = 2; exists(path); n++) path = Path.Combine(folder, $"{stem} ({n}).png");
        return path;
    }

    private static string Stamp(TimeSpan position)
    {
        var p = position < TimeSpan.Zero ? TimeSpan.Zero : position;
        return string.Create(CultureInfo.InvariantCulture, $"{(int)p.TotalHours:00}-{p.Minutes:00}-{p.Seconds:00}");
    }

    private static string Clean(string title)
    {
        var text = new StringBuilder(title.Length);
        foreach (var c in title)
            if (!Invalid.Contains(c) && !char.IsControl(c)) text.Append(c);
        // Runs of spaces left by dropped characters, and trailing dots (Windows strips them) go too.
        var cleaned = string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        if (cleaned.Length > MaxTitleLength) cleaned = cleaned[..MaxTitleLength].TrimEnd('.', ' ');
        return cleaned.Length == 0 ? "Frame" : cleaned;
    }
}
