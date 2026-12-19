using System.Text.Json;
using System.Text.RegularExpressions;

namespace Matinee.Build.Tests;

/// <summary>build/screenshots/titles.json drives the screenshot lab (lab.ps1): every title must make a valid Windows
/// folder name, and the watched / resume marks must point at episodes that exist.</summary>
public class ScreenshotLabTests
{
    private static JsonElement Titles()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Repo.PathOf("build/screenshots/titles.json")));
        return doc.RootElement.Clone();
    }

    private static IEnumerable<JsonElement> Movies => Titles().GetProperty("movies").EnumerateArray();

    private static IEnumerable<JsonElement> Shows => Titles().GetProperty("shows").EnumerateArray();

    private static IEnumerable<JsonElement> All => Movies.Concat(Shows);

    private static string? Optional(JsonElement e, string name) =>
        e.TryGetProperty(name, out var value) ? value.GetString() : null;

    [Fact]
    public void TitlesFileParses()
    {
        Assert.InRange(Movies.Count(), 15, 25);
        Assert.InRange(Shows.Count(), 3, 4);
    }

    [Fact]
    public void TitleNamesAreValidFolderNames()
    {
        foreach (var item in All)
        {
            var title = item.GetProperty("title").GetString()!;
            Assert.False(string.IsNullOrWhiteSpace(title));
            Assert.True(title.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) < 0, title);
            Assert.False(title.EndsWith('.') || title.EndsWith(' '), title);
            Assert.InRange(item.GetProperty("year").GetInt32(), 1900, 2100);
        }
    }

    [Fact]
    public void TitlesAreUnique()
    {
        var keys = All.Select(e => $"{e.GetProperty("title").GetString()} ({e.GetProperty("year").GetInt32()})").ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void ShowsHaveSeasons()
    {
        foreach (var show in Shows)
        {
            var seasons = show.GetProperty("seasons").EnumerateArray().Select(s => s.GetInt32()).ToList();
            Assert.NotEmpty(seasons);
            Assert.All(seasons, count => Assert.InRange(count, 1, 30));

            foreach (var mark in new[] { Optional(show, "watchedThrough"), Optional(show, "resume") })
            {
                if (mark is null) continue;
                var match = Regex.Match(mark, @"^S(\d{2})E(\d{2})$");
                Assert.True(match.Success, mark);
                var season = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                var episode = int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                Assert.InRange(season, 1, seasons.Count);
                Assert.InRange(episode, 1, seasons[season - 1]);
            }
        }
    }

    [Fact]
    public void ReadmeScreenshotsExist()
    {
        var readme = File.ReadAllText(Repo.PathOf("README.md"));
        var linked = Regex.Matches(readme, @"docs/screenshots/[\w-]+\.png").Select(m => m.Value).Distinct().ToList();

        Assert.Equal(
            ["collection.png", "home.png", "player.png", "seek-preview.png", "series.png", "settings-1.png", "settings-2.png"],
            linked.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.All(linked, path => Assert.True(File.Exists(Repo.PathOf(path)), path));
        Assert.Contains("Video frame from *Sol Levante* © Netflix, CC BY 4.0. Posters and artwork belong to their owners " +
            "and come from TMDB through Jellyfin.", readme.ReplaceLineEndings(" "), StringComparison.Ordinal);
    }

    [Fact]
    public void MovieStatesAreKnown()
    {
        var states = Movies.Select(m => Optional(m, "state")).ToList();
        Assert.All(states, s => Assert.True(s is null or "watched" or "resume", s));
        Assert.True(states.Count(s => s == "watched") >= 2);
        Assert.True(states.Count(s => s == "resume") >= 2);
    }
}
