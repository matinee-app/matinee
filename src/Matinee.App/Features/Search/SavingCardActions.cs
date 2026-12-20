using Matinee.App.Features.Cards;
using Matinee.Core;

namespace Matinee.App.Features.Search;

/// <summary>The search page's cards: opening one first remembers the search it came from, then the shell opens it.
/// Everything else goes straight to the shell.</summary>
internal sealed class SavingCardActions(ICardActions shell, Action opened) : ICardActions
{
    public void Open(MediaItem item)
    {
        opened();
        shell.Open(item);
    }

    public Task PlayAsync(MediaItem item) => shell.PlayAsync(item);
    public Task SetPlayedAsync(MediaItem item, bool played) => shell.SetPlayedAsync(item, played);
    public Task SetFavoriteAsync(MediaItem item, bool favorite) => shell.SetFavoriteAsync(item, favorite);
    public Playlists.PlaylistActions? Playlists => shell.Playlists;
}
