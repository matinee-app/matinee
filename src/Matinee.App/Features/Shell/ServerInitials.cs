namespace Matinee.App.Features.Shell;

/// <summary>The one or two letters on the server button.</summary>
public static class ServerInitials
{
    /// <summary>The first letter or digit of the first two words, upper-case; a single word gives its first two. "?" when
    /// the name has no letters or digits.</summary>
    public static string For(string serverName)
    {
        var words = serverName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Where(char.IsLetterOrDigit).ToArray())
            .Where(w => w.Length > 0)
            .ToList();
        if (words.Count == 0) return "?";
        var letters = words.Count == 1 ? words[0].Take(2) : [words[0][0], words[1][0]];
        return new string([.. letters]).ToUpperInvariant();
    }
}
