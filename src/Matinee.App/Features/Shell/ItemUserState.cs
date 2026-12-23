using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Matinee.Core;
using Matinee.Core.UserData;

namespace Matinee.App.Features.Shell;

/// <summary>Watched and favorite through the shared hub: the hub announces the change at once and puts it back on
/// failure; this only tells the user what went wrong.</summary>
public static class UserDataCommands
{
    public static Task SetPlayedAsync(ShellContext context, MediaItem item, bool played) =>
        RunAsync(context, item, () => context.UserData.SetPlayedAsync(item, played));

    public static Task SetFavoriteAsync(ShellContext context, MediaItem item, bool favorite) =>
        RunAsync(context, item, () => context.UserData.SetFavoriteAsync(item, favorite));

    /// <summary>Several items at once (the hub calls the server one by one and puts back what it couldn't do).</summary>
    public static Task SetPlayedAsync(ShellContext context, IReadOnlyList<MediaItem> items, bool played) => context.Guard.RunAsync(async () =>
    {
        try
        {
            await context.UserData.SetPlayedAsync(items, played);
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            context.LogError?.Invoke("page", e);
            context.Notify($"Can't reach {context.ServerName}.");
        }
        catch (Exception e) when (e is not Jellyfin.AuthExpiredException)
        {
            context.LogError?.Invoke("page", e);
            context.Notify(played ? "Couldn't mark those episodes watched." : "Couldn't mark those episodes unwatched.");
        }
    });

    private static Task RunAsync(ShellContext context, MediaItem item, Func<Task> update) => context.Guard.RunAsync(async () =>
    {
        try
        {
            await update();
        }
        catch (Exception e) when (ServerErrors.IsUnreachable(e))
        {
            context.LogError?.Invoke("page", e);
            context.Notify($"Can't reach {context.ServerName}.");
        }
        catch (Exception e) when (e is not Jellyfin.AuthExpiredException)
        {
            context.LogError?.Invoke("page", e);
            context.Notify($"Couldn't update {item.Name}.");
        }
    });
}

/// <summary>An item page's watched and favorite buttons (details, series, season; a collection's page shows only the
/// heart).</summary>
public sealed partial class ItemUserState : ObservableObject
{
    private readonly ShellContext _context;

    public ItemUserState(ShellContext context, MediaItem item)
    {
        _context = context;
        Reset(item);
    }

    public MediaItem Item { get; private set; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatchedLabel))]
    public partial bool IsPlayed { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteLabel))]
    public partial bool IsFavorite { get; private set; }

    public bool CanMarkWatched => Item.Kind != MediaItemKind.Collection;

    public string WatchedLabel => IsPlayed ? "Mark as unwatched" : "Mark as watched";
    public string FavoriteLabel => IsFavorite ? "Remove from favorites" : "Add to favorites";

    /// <summary>The page loaded a fresher copy of its item.</summary>
    public void Reset(MediaItem item)
    {
        Item = item;
        IsPlayed = item.Played;
        IsFavorite = item.IsFavorite;
        OnPropertyChanged(nameof(CanMarkWatched));
    }

    public void Apply(UserDataChange change)
    {
        if (change.ItemId != Item.Id) return;
        if (change.Played is { } played) IsPlayed = played;
        if (change.IsFavorite is { } favorite) IsFavorite = favorite;
    }

    private MediaItem Shown => Item with { Played = IsPlayed, IsFavorite = IsFavorite };

    [RelayCommand]
    private Task ToggleWatchedAsync() => UserDataCommands.SetPlayedAsync(_context, Shown, !IsPlayed);

    [RelayCommand]
    private Task ToggleFavoriteAsync() => UserDataCommands.SetFavoriteAsync(_context, Shown, !IsFavorite);
}
