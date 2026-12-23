using System.Globalization;

namespace Matinee.App.Diagnostics;

/// <summary>Settings › About's Help card, and the button of the notice after a crash. Nothing is sent from here: the
/// links open in the browser, and a report is a file on the user's PC.</summary>
public sealed class HelpDesk(Func<string?> jellyfinVersion, Func<ProblemReport> createReport, Func<IReportFilePicker?> picker,
    Func<Uri, bool> openUrl, Action<string> notify, Action<string, Exception> logError, TimeProvider time)
{
    public void ReportProblem() => Open(HelpLinks.ReportProblem(AppInfo.Version, AppInfo.Windows(), jellyfinVersion()));

    public void SuggestFeature() => Open(HelpLinks.SuggestFeature);

    /// <summary>Asks where, then saves; the notice says how it went. Nothing happens when the user cancels.</summary>
    public async Task SaveReportAsync()
    {
        if (picker() is not { } files) return;
        try
        {
            var name = $"Matinee-report-{time.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.txt";
            if (await files.PickAsync(name) is not { } picked) return;
            await using (var file = picked)
            {
                await Task.Run(async () =>
                {
                    // Whole first, so only the disk itself can leave half a report behind.
                    using var whole = new MemoryStream();
                    await createReport().WriteAsync(whole, CancellationToken.None);
                    whole.Position = 0;
                    await whole.CopyToAsync(file);
                    await file.FlushAsync();
                });
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            logError("report", e);
            notify("Couldn't save the report.");
            return;
        }
        notify("Report saved. Look it over before you share it.");
    }

    private void Open(Uri link)
    {
        if (!openUrl(link)) notify("Couldn't open your browser.");
    }
}
