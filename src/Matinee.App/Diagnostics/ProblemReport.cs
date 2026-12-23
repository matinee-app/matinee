using System.Globalization;
using System.Text;

namespace Matinee.App.Diagnostics;

/// <summary>What a report says about this copy of Matinee; null for what isn't known.</summary>
public sealed record ReportFacts(string? Matinee, string? Kind, string? Windows, string? Runtime, string? Graphics, string? Jellyfin);

/// <summary>
/// The text file a user attaches to an issue: the versions, the last crash and the log. Every line is masked again
/// (<see cref="LogMask"/>), since the log may have entries from before a server was known. Reads files: off the UI thread.
/// </summary>
public sealed class ProblemReport(ReportFacts facts, CrashRecord? crash, ErrorLog log)
{
    public async Task WriteAsync(Stream target, CancellationToken ct)
    {
        await using var text = new StreamWriter(target, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);
        await Raw("Matinee problem report");
        await Raw("Please look this over before you share it, and remove anything you don't want public. Server addresses, sign-in");
        await Raw("tokens and your Windows user folder are already hidden. Titles and item ids can still show.");

        await Heading("Versions");
        await Field("Matinee: ", $"{facts.Matinee ?? "unknown"}{(facts.Kind is null ? "" : $" ({facts.Kind})")}");
        await Field("Windows: ", facts.Windows ?? "unknown");
        await Field(".NET: ", facts.Runtime ?? "unknown");
        await Field("Graphics: ", facts.Graphics ?? "unknown");
        await Field("Jellyfin: ", facts.Jellyfin ?? "unknown");

        await Heading("Last crash");
        if (crash is null) await Line("None found.");
        else
        {
            await Field("Time: ", crash.Time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            await Field("Matinee: ", crash.Version ?? "unknown");
            if (crash.Module is not null) await Field("In: ", crash.Module);
            if (crash.Code is not null) await Field("Code: ", crash.Code);
            foreach (var line in crash.Error?.Split('\n') ?? []) await Line(line.TrimEnd('\r'));
        }

        await Heading("Log");
        var any = await CopyAsync(log.PreviousPath);
        any |= await CopyAsync(log.FilePath);
        if (!any) await Line("Empty.");

        Task Raw(string line) => text.WriteLineAsync(line.AsMemory(), ct);

        Task Line(string line) => Raw(log.Mask.Apply(line));

        // The name is ours: a server called "jellyfin" must not hide it.
        Task Field(string name, string value) => Raw(name + log.Mask.Apply(value));

        async Task Heading(string title)
        {
            await Raw("");
            await Raw($"== {title} ==");
        }

        // False when there is no such file. One that can't be read is said so: the rest of the report is still worth having.
        async Task<bool> CopyAsync(string path)
        {
            try
            {
                await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(file);
                while (await reader.ReadLineAsync(ct) is { } line) await Line(line);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                await Line($"({Path.GetFileName(path)} couldn't be read)");
            }
            return true;
        }
    }
}
