using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Matinee.App.Features.Cards;
using Matinee.App.Features.Home;
using Matinee.App.Features.Shell;
using Matinee.Core;
using Matinee.Core.UserData;

namespace Matinee.App.Tests;

public sealed class MediaCardViewModelTests : IDisposable
{
    private readonly ShellFixture _f = new();

    public void Dispose() => _f.Dispose();

    private sealed class RecordingActions : ICardActions
    {
        public List<(string Id, bool Played, bool Value)> PlayedCalls { get; } = [];
        public List<(string Id, bool IsFavorite, bool Value)> FavoriteCalls { get; } = [];
        public void Open(MediaItem item) { }
        public Task PlayAsync(MediaItem item) => Task.CompletedTask;

        public Task SetPlayedAsync(MediaItem item, bool played)
        {
            PlayedCalls.Add((item.Id, item.Played, played));
            return Task.CompletedTask;
        }

        public Task SetFavoriteAsync(MediaItem item, bool favorite)
        {
            FavoriteCalls.Add((item.Id, item.IsFavorite, favorite));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void ApplyUpdatesOnlyMatchingItem()
    {
        var card = new MediaCardViewModel(ShellFixture.Item("m1"), CardShape.Poster, new RecordingActions());

        card.Apply(new UserDataChange("m2", true, true));
        Assert.False(card.Played);
        Assert.False(card.IsFavorite);

        card.Apply(new UserDataChange("m1", true, null));
        Assert.True(card.Played);
        Assert.False(card.IsFavorite);
        Assert.Equal("Mark as unwatched", card.WatchedLabel);

        card.Apply(new UserDataChange("m1", null, true));
        Assert.True(card.Played);
        Assert.True(card.IsFavorite);
        Assert.Equal("Remove from favorites", card.FavoriteLabel);
    }

    [Fact]
    public void CardKnowsItIsCurrent()
    {
        var item = ShellFixture.Item("m1");
        Assert.False(new MediaCardViewModel(item, CardShape.Poster, new RecordingActions()).IsCurrent);
        Assert.True(new MediaCardViewModel(item, CardShape.Poster, new RecordingActions(), isCurrent: true).IsCurrent);
    }

    [AvaloniaFact]
    public void EpisodeRowCardClampsOverviewAndShowsBadgeOnlyWhenCurrent()
    {
        var item = ShellFixture.Item("ep-1", MediaItemKind.Episode) with { Overview = string.Join(" ", Enumerable.Repeat("A long overview sentence.", 40)) };
        foreach (var current in new[] { false, true })
        {
            var card = new EpisodeRowCard { DataContext = new MediaCardViewModel(item, CardShape.Landscape, new RecordingActions(), isCurrent: current) };
            var window = new Window { Width = 400, Height = 600, Content = card };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var overview = card.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == item.Overview);
            Assert.Equal(3, overview.MaxLines);
            Assert.True(overview.IsEffectivelyVisible);
            var badge = card.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("nowViewing"));
            Assert.Equal(current, badge.IsEffectivelyVisible);
            window.Close();
        }
    }

    [Fact]
    public void PlaylistCardShowsThePlaylistIconAndCannotBeMarkedWatched()
    {
        var card = new MediaCardViewModel(ShellFixture.Item("p1", MediaItemKind.Playlist), CardShape.Poster, new RecordingActions());

        Assert.Equal("IconPlaylists", card.PlaceholderIcon);
        Assert.False(card.CanMarkWatched);
    }

    [Fact]
    public void CollectionCardCannotBeMarkedWatched()
    {
        Assert.False(new MediaCardViewModel(ShellFixture.Item("c1", MediaItemKind.Collection), CardShape.Poster, new RecordingActions())
            .CanMarkWatched);
        Assert.True(new MediaCardViewModel(ShellFixture.Item("m1"), CardShape.Poster, new RecordingActions()).CanMarkWatched);
    }

    [Fact]
    public async Task ToggleWatchedCallsActionsWithOppositeState()
    {
        var actions = new RecordingActions();
        var card = new MediaCardViewModel(ShellFixture.Item("m1"), CardShape.Poster, actions);
        card.Apply(new UserDataChange("m1", true, true)); // the card now shows watched + favorite

        await card.ToggleWatchedCommand.ExecuteAsync(null);
        await card.ToggleFavoriteCommand.ExecuteAsync(null);

        Assert.Equal([("m1", true, false)], actions.PlayedCalls);     // passes the state shown now, asks for the opposite
        Assert.Equal([("m1", true, false)], actions.FavoriteCalls);
    }

    [Fact]
    public async Task HomeCardsFollowAChangeMadeElsewhere()
    {
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s1")];
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        await home.OnNavigatedToAsync(CancellationToken.None);

        await _f.Context.UserData.SetPlayedAsync(ShellFixture.Item("ep-1", MediaItemKind.Episode), true);

        Assert.True(home.NextUp().Single().Played);
    }

    [Fact]
    public async Task ClosedPageStopsListening()
    {
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s1")];
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        shell.Pages.Push(home);
        await home.CurrentLoad!;
        var card = home.NextUp().Single();

        shell.Pages.Clear();
        await _f.Context.UserData.SetPlayedAsync(ShellFixture.Item("ep-1", MediaItemKind.Episode), true);

        Assert.False(card.Played);
    }

    [Fact]
    public async Task FailedToggleShowsOneNoticeAndReverts()
    {
        _f.Server.NextUp = [ShellFixture.Item("ep-1", MediaItemKind.Episode, seriesId: "s1")];
        _f.Server.Throws[nameof(_f.Server.SetPlayedAsync)] = new HttpRequestException("down");
        var shell = new ShellViewModel(_f.Context);
        var home = new HomeViewModel(_f.Context, shell);
        await home.OnNavigatedToAsync(CancellationToken.None);
        var card = home.NextUp().Single();

        await card.ToggleWatchedCommand.ExecuteAsync(null);

        Assert.False(card.Played);
        Assert.Equal(["Can't reach Pi."], _f.Notices);
    }

    [Fact]
    public async Task ServerErrorNoticeNamesTheItem()
    {
        _f.Server.Throws[nameof(_f.Server.SetFavoriteAsync)] = new InvalidDataException("odd reply");
        var shell = new ShellViewModel(_f.Context);

        await shell.SetFavoriteAsync(ShellFixture.Item("Dune"), true);

        Assert.Equal(["Couldn't update Dune."], _f.Notices);
    }

    private static List<string> ShownBadges(Control card, MediaItem item)
    {
        card.DataContext = new MediaCardViewModel(item, card is PosterCard ? CardShape.Poster : CardShape.Landscape, new RecordingActions());
        var window = new Window { Content = card };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var row = card.GetVisualDescendants().OfType<CardBadges>().Single();
        var shown = row.GetVisualDescendants().OfType<Border>()
            .Where(b => b.Classes.Contains("badge") && b.IsVisible)
            .Select(b => b.Classes.Contains("favorite") ? "favorite" : b.Classes.Contains("watched") ? "watched" : "?")
            .ToList();
        window.Close();
        return shown;
    }

    [AvaloniaFact]
    public void PosterBadgesShowFavoriteThenWatched() =>
        Assert.Equal(["favorite", "watched"], ShownBadges(new PosterCard(), ShellFixture.Item("m1") with { Played = true, IsFavorite = true }));

    [AvaloniaFact]
    public void LandscapeBadgesShowFavoriteThenWatched() =>
        Assert.Equal(["favorite", "watched"],
            ShownBadges(new LandscapeCard(), ShellFixture.Item("e1", MediaItemKind.Episode, TimeSpan.FromMinutes(5), "s1") with { Played = true, IsFavorite = true }));

    [AvaloniaFact]
    public void OnlyFavoriteShowsOnlyTheHeart() =>
        Assert.Equal(["favorite"], ShownBadges(new PosterCard(), ShellFixture.Item("m1") with { IsFavorite = true }));

    [AvaloniaFact]
    public void BadgeFollowsAFavoriteChange()
    {
        var item = ShellFixture.Item("m1");
        var vm = new MediaCardViewModel(item, CardShape.Poster, new RecordingActions());
        var card = new PosterCard { DataContext = vm };
        var window = new Window { Content = card };
        window.Show();

        vm.Apply(new UserDataChange("m1", null, true));
        Dispatcher.UIThread.RunJobs();

        var heart = card.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("favorite"));
        Assert.True(heart.IsVisible);
        window.Close();
    }

    [Fact]
    public void EpisodePosterShowsSeriesNameAndCode()
    {
        var episode = new MediaItem("e1", "The Return", MediaItemKind.Episode, "s1", "Dragon Ball", 2, 5, null, null, false);
        var card = new MediaCardViewModel(episode, CardShape.Poster, new RecordingActions());
        Assert.Equal("Dragon Ball", card.Title);
        Assert.Equal("S2 E5 · The Return", card.Subtitle);
    }

    [Fact]
    public void MoviePosterHasNoSubtitle() =>
        Assert.Null(new MediaCardViewModel(ShellFixture.Item("m1"), CardShape.Poster, new RecordingActions()).Subtitle);

    [Fact]
    public void ExplicitTitleAndSubtitleStillWinOnAnEpisodePoster()
    {
        var episode = new MediaItem("e1", "The Return", MediaItemKind.Episode, "s1", "Dragon Ball", 2, 5, null, null, false);
        var card = new MediaCardViewModel(episode, CardShape.Poster, new RecordingActions(), subtitle: "sub", title: "The Return");
        Assert.Equal(("The Return", "sub"), (card.Title, card.Subtitle));
    }

    [Fact]
    public void EpisodePosterWithoutAShowNameShowsItsNameOnce()
    {
        var episode = new MediaItem("e1", "The Return", MediaItemKind.Episode, null, null, 2, 5, null, null, false);
        var card = new MediaCardViewModel(episode, CardShape.Poster, new RecordingActions());
        Assert.Equal(("The Return", "S2 E5"), (card.Title, card.Subtitle));
    }

    [Fact]
    public void EpisodePosterWithNeitherShowNorNumbersHasNoSubtitle()
    {
        var episode = new MediaItem("e1", "The Return", MediaItemKind.Episode, null, null, null, null, null, null, false);
        Assert.Null(new MediaCardViewModel(episode, CardShape.Poster, new RecordingActions()).Subtitle);
    }
}
