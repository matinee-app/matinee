using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Shell;

namespace Matinee.App.Features.Settings;

public partial class SettingsView : UserControl
{
    // The Audio & subtitles page's layout (widths include the page's 32 margins).
    private const double CardsMinWidth = 520, CardsMaxWidth = 704;
    private const double PreviewMinWidth = 360, PreviewMaxWidth = 800;
    /// <summary>What the preview card adds around the preview beside the cards: its margins (24 left, 32 right) and
    /// padding (16 each side).</summary>
    private const double PreviewChrome = 24 + 32 + 2 * 16;
    /// <summary>Above the cards, the preview takes at most this share of the page's height, so the controls stay usable.</summary>
    private const double PreviewAboveMaxHeightShare = 0.3;

    /// <summary>The page width from which the preview sits beside the cards rather than above them.</summary>
    internal const double PreviewBesideMinWidth = CardsMinWidth + PreviewChrome + PreviewMinWidth;

    public SettingsView()
    {
        InitializeComponent();
        // Keyword fields apply when left (and on Enter, through their key bindings).
        IntroBox.LostFocus += (_, _) => (DataContext as SettingsViewModel)?.CommitKeywords();
        OutroBox.LostFocus += (_, _) => (DataContext as SettingsViewModel)?.CommitKeywords();
        HomeRowsList.IdOf = row => ((HomeRowSetting)row).Id;
        RailLibrariesList.IdOf = RailCollectionsList.IdOf = row => ((RailLayoutRow)row).Library.Id;
        CategoryList.AddHandler(Button.ClickEvent, OnCategoryClick);
        SubtitlesPage.SizeChanged += (_, e) => PlacePreview(e.NewSize);
        PlacePreview(default);
    }

    /// <summary>A category opened with the keyboard gets the focus too. Once the click is done: a button raises Click before it
    /// runs its command.</summary>
    private void OnCategoryClick(object? sender, RoutedEventArgs e)
    {
        if (this.FindAncestorOfType<ShellView>() is not { PageFocus: { IsKeyboard: true } focus, Keyboard: var keyboard }) return;
        Dispatcher.UIThread.Post(() => focus.GoTo(() => keyboard.EnterRegion(Pages, atStart: true)));
    }

    /// <summary>True while the subtitle preview sits beside the controls (tests).</summary>
    internal bool PreviewBeside { get; private set; }

    /// <summary>
    /// Keeps the subtitle preview in view, and as large as the page allows, while the controls scroll. On a wide page it
    /// is a card to the right of the cards, growing (16:9) into the free width up to <see cref="PreviewMaxWidth"/>; the
    /// cards give up some of their width for it, down to <see cref="CardsMinWidth"/>. On a narrower page it is a band
    /// pinned above the cards, as wide as they are but no taller than a share of the page, ruled off from the list.
    /// </summary>
    private void PlacePreview(Size page)
    {
        var beside = page.Width >= PreviewBesideMinWidth;
        PreviewBeside = beside;
        SubtitlePreviewPane.Classes.Set("beside", beside);
        SubtitlePreviewPane.Classes.Set("above", !beside);

        double width;
        var cards = SubtitlesPage.ColumnDefinitions[0];
        if (beside)
        {
            var cardsWidth = Math.Clamp(page.Width - PreviewChrome - PreviewMaxWidth, CardsMinWidth, CardsMaxWidth);
            width = Math.Min(PreviewMaxWidth, page.Width - cardsWidth - PreviewChrome);
            cards.Width = new GridLength(cardsWidth);
        }
        else
        {
            width = Math.Min(Math.Min(page.Width, CardsMaxWidth) - 2 * 32, page.Height * PreviewAboveMaxHeightShare * 16 / 9);
            cards.Width = new GridLength(1, GridUnitType.Star);
        }
        width = Math.Max(0, Math.Floor(width));
        SubtitlePreviewBox.Width = width;
        SubtitlePreviewBox.Height = Math.Floor(width * 9 / 16);

        Grid.SetColumn(SubtitlePreviewPane, beside ? 1 : 0);
        Grid.SetRow(SubtitlePreviewPane, 0);
        Grid.SetRowSpan(SubtitlePreviewPane, beside ? 2 : 1);
        Grid.SetColumn(SubtitlesScroller, 0);
        Grid.SetRow(SubtitlesScroller, beside ? 0 : 1);
        Grid.SetRowSpan(SubtitlesScroller, beside ? 2 : 1);
    }
}
