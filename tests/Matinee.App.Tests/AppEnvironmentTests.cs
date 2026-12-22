namespace Matinee.App.Tests;

/// <summary>MATINEE_DATA_DIR moves everything Matinee keeps (sign-in, settings, caches, logs) to another folder, for a
/// throwaway instance next to the real one; unset, it's %LOCALAPPDATA%\Matinee as always.</summary>
public class AppEnvironmentTests
{
    private static readonly string LocalAppData = Path.Combine(Path.GetTempPath(), "local-app-data");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void UnsetOrBlankUsesTheMatineeFolderInLocalAppData(string? value) =>
        Assert.Equal(Path.Combine(LocalAppData, "Matinee"), AppEnvironment.ResolveDataDirectory(value, LocalAppData));

    [Fact]
    public void SetUsesThatFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "screenshot-lab", "app");
        Assert.Equal(folder, AppEnvironment.ResolveDataDirectory(folder, LocalAppData));
    }

    [Fact]
    public void RelativeFolderIsMadeFull() =>
        Assert.Equal(Path.GetFullPath("lab-app"), AppEnvironment.ResolveDataDirectory("lab-app", LocalAppData));
}
