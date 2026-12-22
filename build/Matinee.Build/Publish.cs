using System.IO.Enumeration;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Matinee.Build;

/// <summary>
/// Builds the portable Windows package: a self-contained, ReadyToRun win-x64 folder (with a matinee-files.txt listing
/// everything) and its zip, whose files sit under a top-level Matinee/ folder. Writes
/// artifacts/publish/Matinee/ and artifacts/Matinee-&lt;version&gt;-win-x64.zip, then checks the result: the exe and the
/// pinned libmpv are there, no debug symbols or diagnostics files, the GPL text is included, every shipped third-party
/// DLL has a notice, and the libmpv source copy for this build is kept (see THIRD-PARTY-NOTICES.md).
/// The libmpv hash and the source archive names come from build/deps.json, the single pin.
/// </summary>
internal static class Publish
{
    private const string Platform = "win-x64";

    // Every shipped DLL that isn't ours or the .NET runtime's must have a notice (its licence travels with it).
    private static readonly (string Pattern, string Component)[] Noticed =
    [
        ("Avalonia*.dll", "Avalonia"), ("av_libglesv2.dll", "ANGLE"), ("CommunityToolkit.Mvvm.dll", "CommunityToolkit.Mvvm"),
        ("SkiaSharp.dll", "SkiaSharp"), ("libSkiaSharp.dll", "Skia"), ("HarfBuzzSharp.dll", "HarfBuzzSharp"),
        ("libHarfBuzzSharp.dll", "HarfBuzz"), ("MicroCom.Runtime.dll", "MicroCom"), ("Tmds.DBus.Protocol.dll", "Tmds.DBus"),
        ("msquic.dll", "MsQuic"), ("libmpv-2.dll", "libmpv"), ("SDL3.dll", "SDL"), ("SDL3-CS.dll", "SDL3-CS"),
    ];

    private static readonly Regex Framework = new(
        @"^(System\.|Microsoft\.|mscorlib|netstandard|WindowsBase|clr|coreclr|hostfxr|hostpolicy|mscordaccore|mscordbi|mscorrc|createdump|api-ms-|ucrtbase|Matinee)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static void Run(string platform, TextWriter log)
    {
        if (platform != Platform) throw new BuildFailure($"only {Platform} packages are supported so far, not '{platform}'");
        var repo = Files.RepoRoot;
        var manifestPath = Path.Combine(repo, "build", "deps.json");
        var pin = DepsManifest.Load(manifestPath).Pin(platform, manifestPath);
        var pinnedLibmpvSha256 = pin.Archives.SelectMany(a => a.Extract)
            .Single(e => e.To.EndsWith("/libmpv-2.dll", StringComparison.Ordinal)).Sha256;
        var sourceArchives = pin.Files.Where(f => f.To.StartsWith("lib/mpv/source/", StringComparison.Ordinal)).Select(f => f.Name).ToList();

        var appProject = Path.Combine(repo, "src", "Matinee.App", "Matinee.App.csproj");
        var version = XDocument.Load(Path.Combine(repo, "Directory.Build.props")).Descendants("Version")
            .Select(v => v.Value.Trim()).FirstOrDefault(v => v.Length > 0)
            ?? throw new BuildFailure("no <Version> in Directory.Build.props");

        var output = Path.Combine(repo, "artifacts", "publish", "Matinee");
        if (Directory.Exists(output)) Directory.Delete(output, recursive: true);

        Processes.Exec("dotnet", ["publish", appProject, "-c", "Release", "-r", platform, "--self-contained", "true",
            "-p:PublishReadyToRun=true", "-p:DebugType=none", "-o", output]);

        // DebugType=none covers our assemblies, so none of our symbols may be here; SkiaSharp and HarfBuzzSharp ship native
        // .pdb files of their own, which are removed.
        var ours = Directory.GetFiles(output, "Matinee*.pdb", SearchOption.AllDirectories);
        if (ours.Length > 0) throw new BuildFailure($"our debug symbols in the package: {string.Join(", ", ours.Select(Path.GetFileName))}");
        foreach (var pdb in Directory.GetFiles(output, "*.pdb", SearchOption.AllDirectories)) File.Delete(pdb);

        foreach (var file in new[] { "LICENSE", "THIRD-PARTY-NOTICES.md", "README.md" })
        {
            var source = Path.Combine(repo, file);
            if (!File.Exists(source)) throw new BuildFailure($"{file} is missing from the repository");
            File.Copy(source, Path.Combine(output, file));
        }
        CopyDirectory(Path.Combine(repo, "licenses"), Path.Combine(output, "licenses"));

        // Checks.
        if (!File.Exists(Path.Combine(output, "Matinee.exe"))) throw new BuildFailure("Matinee.exe is missing");
        var libmpv = Path.Combine(output, "libmpv-2.dll");
        if (!File.Exists(libmpv)) throw new BuildFailure("libmpv-2.dll is missing");
        var hash = Files.Sha256(libmpv);
        if (hash != pinnedLibmpvSha256) throw new BuildFailure($"libmpv-2.dll has sha256 {hash}, expected the pinned {pinnedLibmpvSha256}");
        foreach (var name in new[] { "mpv.log", "trace.log", "perf-probe.json" })
        {
            if (Directory.GetFiles(output, name, SearchOption.AllDirectories).Length > 0) throw new BuildFailure($"{name} must not be in the package");
        }

        var notices = File.ReadAllText(Path.Combine(repo, "THIRD-PARTY-NOTICES.md"));
        foreach (var dll in Directory.GetFiles(output, "*.dll", SearchOption.TopDirectoryOnly).Select(Path.GetFileName).Order(StringComparer.Ordinal))
        {
            if (Framework.IsMatch(dll!)) continue;
            var component = Noticed.Where(n => FileSystemName.MatchesSimpleExpression(n.Pattern, dll!, ignoreCase: true))
                .Select(n => n.Component).FirstOrDefault()
                ?? throw new BuildFailure($"{dll} ships without a third-party notice: add it to THIRD-PARTY-NOTICES.md and Publish.cs");
            if (!Regex.IsMatch(notices, $@"^## {Regex.Escape(component)}\b", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                throw new BuildFailure($"THIRD-PARTY-NOTICES.md has no '## {component}' section (for {dll})");
        }
        if (!Directory.Exists(Path.Combine(output, "licenses"))) throw new BuildFailure("the licenses folder is missing from the package");
        ProductMetadata.Check(output, version);

        var mpvDir = Processes.Capture("dotnet", ["msbuild", Path.Combine(repo, "src", "Matinee.Mpv", "Matinee.Mpv.csproj"), "-getProperty:MpvDir"]);
        if (mpvDir.Length == 0) throw new BuildFailure("could not read MpvDir from src/Matinee.Mpv");
        var sourceDir = Path.Combine(mpvDir, "source");
        foreach (var archive in sourceArchives)
        {
            if (!File.Exists(Path.Combine(sourceDir, archive)))
                throw new BuildFailure($"Keep the libmpv source for this build next to the release: {archive} is missing from {sourceDir} (see THIRD-PARTY-NOTICES.md)");
        }

        var zip = Path.Combine(repo, "artifacts", $"Matinee-{version}-{platform}.zip");
        if (File.Exists(zip)) File.Delete(zip);
        // Last of all, after every copy, so the list names everything that ships.
        PackageLayout.WriteFileList(output, version);
        PackageLayout.Zip(output, zip);
        log.WriteLine($"{zip} ({Math.Round(new FileInfo(zip).Length / 1048576.0, 1)} MB)");
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) CopyDirectory(dir, Path.Combine(to, Path.GetFileName(dir)));
    }
}
