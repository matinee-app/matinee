using System.Diagnostics;
using System.Security.Cryptography;


namespace Matinee.Mpv.Tests;

public class PublishLayoutTests
{
    private const string PinnedSha256 = "88504ee5560942a955405e99dfb5971368e4cf851321f36565bf2a667271db1b";

    /// <summary>Takes a few seconds; far past that it hangs.</summary>
    private static readonly TimeSpan HungAfter = TimeSpan.FromMinutes(3);

#if DEBUG
    private const string Configuration = "Debug";
#else
    private const string Configuration = "Release";
#endif

    [WindowsFact("checks the shipped win-x64 libmpv")]
    [Trait("Category", "Publish")]
    public async Task PublishOutputCarriesPinnedLibmpv()
    {
        // A library publish is enough to show the DLL flows into publish output (the app's publish uses the same item).
        // --no-build: the test build built the project; building it again here would write its bin and obj while other
        // tests run.
        var repo = FindRepoRoot();
        var output = Path.Combine(Path.GetTempPath(), "matinee-publish-test", Guid.NewGuid().ToString("N"));
        try
        {
            var psi = new ProcessStartInfo("dotnet", $"publish \"{Path.Combine(repo, "src", "Matinee.Mpv", "Matinee.Mpv.csproj")}\" --no-build -c {Configuration} -o \"{output}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true, // From a runner without a console (an IDE), dotnet would otherwise flash one up.
            };
            using var process = Process.Start(psi)!;
            // Both at once: a process that fills the pipe nobody reads stops for good.
            var log = Task.WhenAll(process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
            try
            {
                await process.WaitForExitAsync().WaitAsync(HungAfter);
            }
            catch (TimeoutException)
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail($"dotnet publish still ran after {HungAfter.TotalMinutes} minutes: {string.Concat(await log)}");
            }
            Assert.True(process.ExitCode == 0, string.Concat(await log));

            var dll = Path.Combine(output, "libmpv-2.dll");
            Assert.True(File.Exists(dll), "libmpv-2.dll is missing from the publish output");
            using var stream = File.OpenRead(dll);
            Assert.Equal(PinnedSha256, Convert.ToHexStringLower(SHA256.HashData(stream)));
        }
        finally
        {
            if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
        }
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Matinee.slnx"))) return dir.FullName;
        throw new InvalidOperationException("Matinee.slnx not found above the test output.");
    }
}
