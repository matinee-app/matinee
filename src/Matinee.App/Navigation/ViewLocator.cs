using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Matinee.App.Navigation;

/// <summary>Maps view models to views with a plain switch: no reflection, no naming conventions, trim-safe.
/// Every screen task adds its pair here.</summary>
public sealed class ViewLocator : IDataTemplate
{
    public static Control Create(object viewModel) => viewModel switch
    {
        Features.Login.LoginViewModel => new Features.Login.LoginView(),
        Features.Shell.ShellViewModel => new Features.Shell.ShellView(),
        Features.Home.HomeViewModel => new Features.Home.HomeView(),
        Features.Library.LibraryViewModel => new Features.Library.LibraryView(),
        Features.Series.SeriesViewModel => new Features.Series.SeriesView(),
        Features.Series.SeasonViewModel => new Features.Series.SeasonView(),
        Features.Playlists.PlaylistViewModel => new Features.Playlists.PlaylistView(),
        Features.Details.DetailsViewModel => new Features.Details.DetailsView(),
        Features.Search.SearchViewModel => new Features.Search.SearchView(),
        Features.Settings.SettingsViewModel => new Features.Settings.SettingsView(),
        Features.Player.PlayerViewModel => new Features.Player.PlayerView(),
        Features.Profiles.ProfilePickerViewModel => new Features.Profiles.ProfilePickerView(),
        Features.Profiles.ProfileEditorViewModel => new Features.Profiles.ProfileEditorView(),
        _ => Placeholder(viewModel.GetType().Name, "No view registered."),
    };

    // One view per page for as long as the page lives: going back re-shows the same view, so its scroll position
    // (and anything else the view holds) is as the user left it. Entries go away with their page.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PageViewModel, Control> PageViews = new();

    public Control? Build(object? param) => param switch
    {
        null => null,
        PageViewModel page => PageViews.GetValue(page, p => Create(p)),
        _ => Create(param),
    };

    public bool Match(object? data) => data is ObservableObject;

    private static Control Placeholder(string title, string? message) => new StackPanel
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Spacing = 8,
        Children =
        {
            new TextBlock { Text = title, Classes = { "display" } },
            new TextBlock { Text = message ?? "", Classes = { "caption" } },
        },
    };
}
