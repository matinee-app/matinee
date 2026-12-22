using Matinee.App.Features.Series;
using Matinee.App.Features.Shell;
using Matinee.Core;

namespace Matinee.App.Tests;

/// <summary>The series page's cast, trailer and "More like this", as the movie page has them.</summary>
public sealed class SeriesExtrasTests : DetailExtrasTestBase
{
    private static readonly MediaItem Show = new("series-1", "Northern Lights", MediaItemKind.Series, null, null, null, null, null, null, false);

    protected override MediaItemDetails Title => new(Show, "Overview.", 2020, ["Crime"], null, null) { People = [Emily, John] };

    protected override async Task<Extras> Open(MediaItemDetails details)
    {
        var (page, shell) = await Load(details);
        return new(page, shell, page.Details, page.People, page.HasPeople, page.Similar, page.HasSimilar, page.HasTrailer, page.PlayTrailerCommand);
    }

    private async Task<(SeriesViewModel Page, ShellViewModel Shell)> Load(MediaItemDetails? details = null)
    {
        _f.Server.Details = _ => details ?? Title;
        var context = Context;
        var shell = new ShellViewModel(context);
        var page = new SeriesViewModel(Show, context, shell);
        await page.OnNavigatedToAsync(CancellationToken.None);
        if (page.PendingSimilar is { } similar) await similar;
        return (page, shell);
    }

    [Fact]
    public async Task ReloadDoesNotDoubleThePeople()
    {
        var (page, _) = await Load();

        await page.RetryCommand.ExecuteAsync(null);

        Assert.Equal(2, page.People.Count);
    }

    [Fact]
    public async Task OpeningASimilarShowOpensItsPage()
    {
        var other = new MediaItem("series-2", "Southern Skies", MediaItemKind.Series, null, null, null, null, null, null, false);
        _f.Server.Similar = _ => [other];
        var (page, shell) = await Load();

        page.Similar[0].OpenCommand.Execute(null);

        var next = Assert.IsType<SeriesViewModel>(shell.Pages.Current);
        Assert.Equal("series-2", next.Series.Id);
    }
}
