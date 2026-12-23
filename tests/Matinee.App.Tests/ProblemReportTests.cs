using System.Text;
using Matinee.App.Diagnostics;
using Microsoft.Extensions.Time.Testing;

namespace Matinee.App.Tests;

public sealed class ProblemReportTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero));
    private readonly ErrorLog _log;
    private readonly List<string> _notices = [];
    private readonly List<Uri> _opened = [];

    public ProblemReportTests() => _log = new ErrorLog(_dir.Path, _time);

    public void Dispose() => _dir.Dispose();

    private sealed class Picker(Func<Stream?> file) : IReportFilePicker
    {
        public string? Name { get; private set; }

        public Task<Stream?> PickAsync(string suggestedName)
        {
            Name = suggestedName;
            return Task.FromResult(file());
        }
    }

    private ProblemReport Report(CrashRecord? crash = null) =>
        new(new ReportFacts("0.28.1", "installed", "Windows 11", ".NET 10", "A card", null), crash, _log);

    private HelpDesk Desk(IReportFilePicker? picker = null, bool browser = true, string? jellyfin = "10.11.4") =>
        new(() => jellyfin, () => Report(), () => picker, uri =>
        {
            _opened.Add(uri);
            return browser;
        }, _notices.Add, (_, _) => { }, _time);

    private static async Task<string> TextOf(ProblemReport report)
    {
        using var stream = new MemoryStream();
        await report.WriteAsync(stream, CancellationToken.None);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [Fact]
    public async Task TheReportHasVersionsCrashAndBothLogsInOrderWithNothingPrivate()
    {
        // As an older Matinee wrote them: nothing but tokens was hidden then.
        File.WriteAllText(_log.PreviousPath, "earlier (jelly.home:8096)\n");
        File.WriteAllText(_log.FilePath, "later http://jelly.home:8096/Items?api_key=secret\n");
        _log.Mask.AddServer(new Uri("http://jelly.home:8096/"));
        _log.Mask.AddServer(new Uri("http://jellyfin:8096/")); // must not hide the report's own words

        var text = await TextOf(Report(new CrashRecord(_time.GetUtcNow(), 7, "0.28.0", "libmpv-2.dll", "c0000005")));

        string[] inOrder = ["Matinee: 0.28.1 (installed)", "Jellyfin: unknown", "In: libmpv-2.dll", "earlier (<server>)", "later http://<server>/Items?api_key=***"];
        Assert.Equal(inOrder, inOrder.Where(text.Contains).OrderBy(part => text.IndexOf(part, StringComparison.Ordinal)));
        Assert.DoesNotContain("jelly.home", text);
        Assert.DoesNotContain("secret", text);
    }

    [Fact]
    public async Task ThereIsAReportWithoutALogOrACrash()
    {
        var text = await TextOf(Report());

        Assert.Contains("None found.", text);
        Assert.Contains("Empty.", text);
    }

    [Fact]
    public async Task SavingWritesTheFileAndSaysSo()
    {
        var path = Path.Combine(_dir.Path, "report.txt");
        var picker = new Picker(() => File.Create(path));

        await Desk(picker).SaveReportAsync();

        Assert.StartsWith("Matinee-report-2026-11-", picker.Name);
        Assert.StartsWith("Matinee problem report", File.ReadAllText(path));
        Assert.Equal(["Report saved. Look it over before you share it."], _notices);
    }

    [Fact]
    public async Task AFailedSaveIsSaidAndACancelledOneIsNot()
    {
        await Desk(new Picker(() => null)).SaveReportAsync();
        Assert.Empty(_notices);

        await Desk(new Picker(() => throw new UnauthorizedAccessException())).SaveReportAsync();
        await Desk(new Picker(() => new MemoryStream([], writable: false))).SaveReportAsync(); // fails while writing
        Assert.Equal(["Couldn't save the report.", "Couldn't save the report."], _notices);
    }

    [Fact]
    public void TheBugFormGetsOnlyTheVersionsThatAreKnown()
    {
        Assert.Equal("https://github.com/matinee-app/matinee/issues/new?template=bug_report.yml&matinee-version=0.28.1"
                     + "&windows-version=Windows%2011%2024H2%20%28OS%20Build%2026100.1%29&jellyfin-version=10.11.4%26x",
            HelpLinks.ReportProblem("0.28.1", "Windows 11 24H2 (OS Build 26100.1)", "10.11.4&x").AbsoluteUri);

        Desk(jellyfin: null).ReportProblem();
        Assert.DoesNotContain("jellyfin", Assert.Single(_opened).Query);
        Assert.Empty(_notices);
    }

    [Fact]
    public void ABrowserThatWontOpenIsSaid()
    {
        Desk(browser: false).SuggestFeature();

        Assert.Equal(["Couldn't open your browser."], _notices);
    }
}
