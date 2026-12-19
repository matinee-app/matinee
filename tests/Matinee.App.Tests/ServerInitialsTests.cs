using Matinee.App.Features.Shell;

namespace Matinee.App.Tests;

public sealed class ServerInitialsTests
{
    [Theory]
    [InlineData("Home Jellyfin", "HJ")]
    [InlineData("jellyfin", "JE")]
    [InlineData("Anna's server", "AS")]
    [InlineData("  ", "?")]
    [InlineData("", "?")]
    [InlineData("4K Media Box", "4M")]
    [InlineData("--- !!!", "?")]
    [InlineData("x", "X")]
    public void TakesTheFirstLettersOfTheFirstTwoWords(string name, string expected) =>
        Assert.Equal(expected, ServerInitials.For(name));
}
