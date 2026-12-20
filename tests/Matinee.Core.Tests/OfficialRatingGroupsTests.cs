namespace Matinee.Core.Tests;

public sealed class OfficialRatingGroupsTests
{
    private static IEnumerable<(string Label, string Values)> Groups(params string[] ratings) =>
        OfficialRatingGroups.Group(ratings).Select(g => (g.Label, string.Join(",", g.Values)));

    [Fact]
    public void CountryPrefixedVariantJoinsTheBareRating() =>
        Assert.Equal([("G", "G"), ("PG-13", "PG-13,US-PG-13"), ("R", "R")], Groups("G", "PG-13", "R", "US-PG-13"));

    [Fact]
    public void VariantsOfSeveralCountriesJoinOneEntry() =>
        Assert.Equal([("12", "12,DE-12,gb-12"), ("DE-16", "DE-16")], Groups("12", "DE-12", "DE-16", "gb-12"));

    [Fact]
    public void PrefixedRatingWithoutABareOneStaysAsItIs() =>
        Assert.Equal([("DE-12", "DE-12"), ("US-R", "US-R")], Groups("DE-12", "US-R"));

    [Fact]
    public void TvAndNcAreRatingsNotCountries() =>
        Assert.Equal([("MA", "MA"), ("NC-17", "NC-17"), ("17", "17"), ("TV-MA", "TV-MA")], Groups("MA", "NC-17", "17", "TV-MA"));

    [Fact]
    public void GroupSitsWhereItsFirstValueIsAndDuplicatesAreDropped() =>
        Assert.Equal([("PG", "PG,US-PG"), ("US-R", "US-R")], Groups("US-PG", "US-R", "PG", "PG"));

    [Fact]
    public void FilterCountCountsAGroupOnce() =>
        Assert.Equal(2, (LibraryQuery.Default with { OfficialRatings = ["PG-13", "US-PG-13"], Genres = ["Drama"] }).FilterCount);
}
