using Matinee.Core.Account;

namespace Matinee.Core.Tests;

public sealed class ProfileNamesTests
{
    private static readonly Profile Jill = new("p-jill", "Jill", [], null);

    [Fact]
    public void BlankIsEmpty() => Assert.Equal(ProfileNameError.Empty, ProfileNames.Check("  ", [Jill], null));

    [Fact]
    public void ThirtyOneCharactersIsTooLong() =>
        Assert.Equal(ProfileNameError.TooLong, ProfileNames.Check(new string('a', 31), [], null));

    [Fact]
    public void ThirtyCharactersIsFine() => Assert.Null(ProfileNames.Check(new string('a', 30), [], null));

    [Fact]
    public void LengthCountsAfterTheTrim() => Assert.Null(ProfileNames.Check(" " + new string('a', 30) + " ", [], null));

    [Fact]
    public void DuplicateIgnoringCaseIsTaken() => Assert.Equal(ProfileNameError.Taken, ProfileNames.Check("jill", [Jill], null));

    [Fact]
    public void ItsOwnNameInAnotherCaseIsFine() => Assert.Null(ProfileNames.Check("JILL", [Jill], Jill.Id));

    [Fact]
    public void OtherNameIsFine() => Assert.Null(ProfileNames.Check(" Kids ", [Jill], null));

    [Fact]
    public void CleanTrims() => Assert.Equal("Kids", ProfileNames.Clean(" Kids "));
}
