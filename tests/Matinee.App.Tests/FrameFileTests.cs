using Matinee.App.Features.Player;

namespace Matinee.App.Tests;

public class FrameFileTests
{
    private static readonly string Folder = Path.Combine("C:", "Pictures", "Matinee");

    [Fact]
    public void TitleAndPosition() =>
        Assert.Equal(Path.Combine(Folder, "The Expanse S01E02 00-12-34.png"),
            FrameFile.PathFor(Folder, "The Expanse S01E02", new TimeSpan(0, 12, 34), _ => false));

    [Fact]
    public void HoursPastADayAndFractionsAreFine() =>
        Assert.Equal("Film 02-05-09.png",
            Path.GetFileName(FrameFile.PathFor(Folder, "Film", new TimeSpan(0, 2, 5, 9, 900), _ => false)));

    [Fact]
    public void CharactersWindowsRefusesAreRemoved() =>
        Assert.Equal("Show Part 12 Who 00-00-01.png",
            Path.GetFileName(FrameFile.PathFor(Folder, "Show: Part 1/2 \"Who?\"", TimeSpan.FromSeconds(1), _ => false)));

    [Fact]
    public void AnEmptyTitleIsFrame() =>
        Assert.Equal("Frame 00-00-01.png", Path.GetFileName(FrameFile.PathFor(Folder, " ?* ", TimeSpan.FromSeconds(1), _ => false)));

    [Fact]
    public void TrailingDotsAreDropped() =>
        Assert.Equal("Wait 00-00-01.png", Path.GetFileName(FrameFile.PathFor(Folder, "Wait...", TimeSpan.FromSeconds(1), _ => false)));

    [Fact]
    public void ALongTitleIsCut()
    {
        var name = Path.GetFileName(FrameFile.PathFor(Folder, new string('a', 400), TimeSpan.FromSeconds(1), _ => false));

        Assert.Equal(new string('a', FrameFile.MaxTitleLength) + " 00-00-01.png", name);
    }

    [Fact]
    public void AClashIsNumbered()
    {
        var taken = new HashSet<string>
        {
            Path.Combine(Folder, "Film 00-00-01.png"),
            Path.Combine(Folder, "Film 00-00-01 (2).png"),
        };

        Assert.Equal("Film 00-00-01 (3).png",
            Path.GetFileName(FrameFile.PathFor(Folder, "Film", TimeSpan.FromSeconds(1), taken.Contains)));
    }
}
