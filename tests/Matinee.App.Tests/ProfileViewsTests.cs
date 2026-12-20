using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using Matinee.App.Features.Profiles;
using Matinee.App.Navigation;
using SkiaSharp;

namespace Matinee.App.Tests;

public sealed class ProfileViewsTests
{
    private sealed class Screen : ObservableObject;

    private readonly FakeProfiles _profiles = new();

    private static Window Host(Control content)
    {
        var window = new Window { Width = 1000, Height = 700, Content = content };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static IEnumerable<Button> Tiles(Window window) =>
        window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("profileTile"));

    private (Window Window, ProfilePickerViewModel Picker) Picker(ProfilesRequest? request = null)
    {
        var picker = new ProfilePickerViewModel(_profiles, request ?? new ProfilesRequest(false, null));
        return (Host(new ProfilePickerView { DataContext = picker }), picker);
    }

    private static Avalonia.Media.Imaging.Bitmap Bitmap()
    {
        using var bitmap = new SKBitmap(256, 256);
        bitmap.Erase(SKColors.Orange);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return AvatarPictures.Decode(data.ToArray());
    }

    [AvaloniaFact]
    public void AvatarShowsTheGlyphOnItsColorWithoutAPicture()
    {
        var avatar = new AvatarView { Size = 36, ColorKey = "plum" };
        var window = Host(avatar);

        Assert.True(Named<Image>(window, "Glyph").IsVisible);
        Assert.False(Named<Image>(window, "Picture").IsVisible);
        Assert.Equal(Color.Parse("#8A5A9E"), Assert.IsType<SolidColorBrush>(avatar.Background).Color);
        Assert.Equal(36, avatar.Width);
        window.Close();
    }

    [AvaloniaFact]
    public void AvatarShowsThePictureWhenSet()
    {
        var picture = Bitmap();
        var window = Host(new AvatarView { Size = 120, ColorKey = "blue", Picture = picture });

        Assert.Same(picture, Named<Image>(window, "Picture").Source);
        Assert.True(Named<Image>(window, "Picture").IsVisible);
        Assert.False(Named<Image>(window, "Glyph").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void AnUnknownColorShowsTheFallback()
    {
        var avatar = new AvatarView { ColorKey = "chartreuse" };
        Assert.Equal(Color.Parse("#5F6B7A"), Assert.IsType<SolidColorBrush>(avatar.Background).Color);
    }

    [AvaloniaFact]
    public void ThePickerShowsOneTilePerProfilePlusAdd()
    {
        var (window, _) = Picker();

        Assert.Equal(3, Tiles(window).Count());
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Who's watching?");
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Add profile");
        window.Close();
    }

    [AvaloniaFact]
    public void FocusStartsOnTheCurrentProfileAndEnterPicksIt()
    {
        var (window, _) = Picker();

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["p-mate"], _profiles.Switched);
        window.Close();
    }

    [AvaloniaFact]
    public void ArrowKeysMoveBetweenTiles()
    {
        var (window, _) = Picker();

        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["p-jill"], _profiles.Switched);
        window.Close();
    }

    [AvaloniaFact]
    public void EscapeOverTheShellGoesBackToIt()
    {
        var shell = new Screen();
        RootViewModel? root = null;
        root = new RootViewModel(_ => new Screen(), () => shell, TimeProvider.System,
            request => new ProfilePickerViewModel(_profiles, request));
        root.ShowShell();
        var window = new MainWindow { DataContext = root };
        window.Show();
        root.ShowProfilesOverShell(new ProfilesRequest(true, root.RestoreShell));
        Dispatcher.UIThread.RunJobs();

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(shell, root.Current);
        window.Close();
    }

    [AvaloniaFact]
    public void TheManageButtonFollowsTheMode()
    {
        var (window, picker) = Picker();
        var button = Named<Button>(window, "ManageButton");
        Assert.Equal("Manage profiles", button.Content);

        picker.ToggleManageCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Done", button.Content);
        Assert.Contains(window.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>(), p => p.Name == "EditMark" && p.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheEditorShowsTheNameErrorInline()
    {
        var (window, picker) = Picker();
        picker.AddCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        await picker.Editor!.SaveCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        var error = Named<TextBlock>(window, "NameError");
        Assert.True(error.IsVisible);
        Assert.Equal("Enter a name", error.Text);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Add profile" && t.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void TheEditorHidesRemoveForTheProfileInUse()
    {
        var (window, picker) = Picker(new ProfilesRequest(true, null));
        picker.PickCommand.Execute(picker.Tiles.Single(t => t.Entry.Id == "p-mate"));
        Dispatcher.UIThread.RunJobs();

        Assert.False(Named<Button>(window, "RemoveButton").IsVisible);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
            t => t.Text == "Switch to another profile to remove this one." && t.IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void TheEditorOffersRemoveForAnotherProfile()
    {
        var (window, picker) = Picker(new ProfilesRequest(true, null));
        picker.PickCommand.Execute(picker.Tiles.Single(t => t.Entry.Id == "p-jill"));
        Dispatcher.UIThread.RunJobs();

        Assert.True(Named<Button>(window, "RemoveButton").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void TheViewLocatorMapsThePicker() =>
        Assert.IsType<ProfilePickerView>(ViewLocator.Create(new ProfilePickerViewModel(_profiles, new ProfilesRequest(false, null))));

    [AvaloniaFact]
    public void TheEditorsColorsFitOnOneRow()
    {
        var (window, picker) = Picker();
        picker.AddCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var swatches = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("swatch")).ToList();
        Assert.Equal(Matinee.Core.Account.ProfilePalette.Colors.Count, swatches.Count);
        Assert.Single(swatches.Select(b => Avalonia.VisualExtensions.TranslatePoint(b, new Avalonia.Point(0, 0), window)!.Value.Y).Distinct());
        window.Close();
    }

    [AvaloniaFact]
    public void ATileShowsOnlyItsRingWhenFocused()
    {
        var (window, _) = Picker();

        // Every other control takes the theme's default focus rectangle (FocusAdorner null); a tile's own empty
        // adorner replaces it, so its coloured ring is the only focus mark.
        Assert.Null(Named<Button>(window, "ManageButton").FocusAdorner);
        Assert.All(Tiles(window), tile =>
        {
            var adorner = Assert.IsAssignableFrom<Avalonia.Controls.ITemplate<Control>>(tile.FocusAdorner).Build();
            Assert.Empty(adorner.GetLogicalChildren());
            Assert.IsType<Panel>(adorner);
        });
        window.Close();
    }
}
