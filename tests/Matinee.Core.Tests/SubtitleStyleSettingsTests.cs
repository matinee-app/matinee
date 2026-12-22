using Matinee.Core.Settings;

namespace Matinee.Core.Tests;

public sealed class SubtitleStyleSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "matinee-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private async Task<AppSettings> LoadFrom(string json)
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(Path.Combine(_dir, "settings.json"), json);
        return new SettingsStore(_dir).Load();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "SubtitleStyle": {} }""")]
    public async Task MissingStyleLoadsMpvsOwnDefaults(string json)
    {
        var s = (await LoadFrom(json)).SubtitleStyle;

        Assert.Equal(("sans-serif", "#FFFFFF", "#000000", 1.65, 0.0, false, 100.0, false),
            (s.Font, s.TextColor, s.OutlineColor, s.OutlineSize, s.ShadowOffset, s.BackgroundBox, s.Position, s.OverrideEmbedded));
        Assert.Equal(AppSettings.Default.SubtitleStyle, s);
    }

    [Fact]
    public async Task StyleRoundTrips()
    {
        var custom = AppSettings.Default with
        {
            SubtitleStyle = new SubtitleStyle
            {
                Font = "Segoe UI", TextColor = "#FFFF00", OutlineColor = "#80202020", OutlineSize = 3, ShadowOffset = 1.5,
                BackgroundBox = true, Position = 85, OverrideEmbedded = true,
            },
        };
        await new SettingsStore(_dir).SaveAsync(custom, CancellationToken.None);

        Assert.Equal(custom, new SettingsStore(_dir).Load());
    }

    [Fact]
    public async Task OneChangedMemberIsAllThatsWritten()
    {
        var store = new SettingsStore(_dir);
        await store.SaveAsync(AppSettings.Default with { SubtitleStyle = SubtitleStyle.Default with { Position = 90 } },
            CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(_dir, "settings.json"));
        Assert.Contains("\"Position\": 90", json);
        Assert.DoesNotContain("Font", json);
        Assert.DoesNotContain("OutlineSize", json);
    }

    [Fact]
    public async Task OutOfRangeNumbersAreClamped()
    {
        var s = (await LoadFrom("""{ "SubtitleStyle": { "OutlineSize": 40, "ShadowOffset": -2, "Position": 300 } }""")).SubtitleStyle;

        Assert.Equal((SubtitleLimits.MaxOutlineSize, 0.0, 100.0), (s.OutlineSize, s.ShadowOffset, s.Position));

        s = (await LoadFrom("""{ "SubtitleStyle": { "OutlineSize": -1, "ShadowOffset": 99, "Position": -5 } }""")).SubtitleStyle;
        Assert.Equal((0.0, SubtitleLimits.MaxShadowOffset, 0.0), (s.OutlineSize, s.ShadowOffset, s.Position));
    }

    [Theory]
    [InlineData("#ff00aa", "#FF00AA")]
    [InlineData("#80ff00aa", "#80FF00AA")]
    [InlineData("red", "#FFFFFF")]
    [InlineData("#12345", "#FFFFFF")]
    [InlineData("#GGGGGG", "#FFFFFF")]
    [InlineData("", "#FFFFFF")]
    public async Task ColoursAreValidated(string stored, string expected) =>
        Assert.Equal(expected, (await LoadFrom($$"""{ "SubtitleStyle": { "TextColor": "{{stored}}" } }""")).SubtitleStyle.TextColor);

    [Fact]
    public async Task BadOutlineColourFallsBackToBlack() =>
        Assert.Equal("#000000", (await LoadFrom("""{ "SubtitleStyle": { "OutlineColor": "nope" } }""")).SubtitleStyle.OutlineColor);

    [Theory]
    [InlineData("  Arial  ", "Arial")]
    [InlineData("   ", "sans-serif")]
    [InlineData("", "sans-serif")]
    public async Task FontIsTrimmedAndEmptyMeansDefault(string stored, string expected) =>
        Assert.Equal(expected, (await LoadFrom($$"""{ "SubtitleStyle": { "Font": "{{stored}}" } }""")).SubtitleStyle.Font);

    [Fact]
    public async Task OverlongFontFallsBackToDefault() =>
        Assert.Equal("sans-serif",
            (await LoadFrom($$"""{ "SubtitleStyle": { "Font": "{{new string('a', 200)}}" } }""")).SubtitleStyle.Font);

    [Fact]
    public void NormalizeHandlesNonFiniteNumbers()
    {
        var s = (SubtitleStyle.Default with { OutlineSize = double.NaN, ShadowOffset = double.PositiveInfinity, Position = double.NaN })
            .Normalize();

        Assert.Equal((1.65, 0.0, 100.0), (s.OutlineSize, s.ShadowOffset, s.Position));
    }

    [Fact]
    public void StylesCompareByValue()
    {
        Assert.Equal(AppSettings.Default with { SubtitleStyle = SubtitleStyle.Default with { Position = 80 } },
            AppSettings.Default with { SubtitleStyle = SubtitleStyle.Default with { Position = 80 } });
        Assert.NotEqual(AppSettings.Default, AppSettings.Default with { SubtitleStyle = SubtitleStyle.Default with { Position = 80 } });
    }
}
