using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.Core.Settings;

namespace Matinee.App.Theming;

/// <summary>The theme in use: the profile's, or the system's while no profile is in use. One for the app's life;
/// <see cref="App"/> puts it on the screen. Used on the UI thread.</summary>
public sealed partial class ThemeService : ObservableObject
{
    [ObservableProperty] public partial AppTheme Current { get; private set; }

    public void Use(AppTheme theme) => Current = theme;
}
