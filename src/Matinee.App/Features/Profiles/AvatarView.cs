using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Matinee.App.Features.Profiles;

/// <summary>
/// A profile's avatar: a circle in its colour showing its picture, else the drawn person (<c>ProfileGlyph</c> in
/// Theme/Branding.axaml). One control at every size: the rail (36), the flyout (24), the picker and the editor (120).
/// </summary>
public sealed class AvatarView : Border
{
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<AvatarView, double>(nameof(Size), 36);

    public static readonly StyledProperty<string?> ColorKeyProperty = AvaloniaProperty.Register<AvatarView, string?>(nameof(ColorKey));

    public static readonly StyledProperty<Bitmap?> PictureProperty = AvaloniaProperty.Register<AvatarView, Bitmap?>(nameof(Picture));

    private readonly Image _glyph = new() { Name = "Glyph", Stretch = Stretch.Uniform };
    private readonly Image _picture = new() { Name = "Picture", Stretch = Stretch.UniformToFill };

    public AvatarView()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        if (Application.Current?.TryGetResource("ProfileGlyph", null, out var glyph) == true) _glyph.Source = glyph as IImage;
        Child = new Grid { Children = { _glyph, _picture } };
        Update();
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>The palette key; null or an unknown key shows the fallback colour.</summary>
    public string? ColorKey
    {
        get => GetValue(ColorKeyProperty);
        set => SetValue(ColorKeyProperty, value);
    }

    public Bitmap? Picture
    {
        get => GetValue(PictureProperty);
        set => SetValue(PictureProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SizeProperty || change.Property == ColorKeyProperty || change.Property == PictureProperty) Update();
    }

    private void Update()
    {
        Width = Height = Size;
        CornerRadius = new CornerRadius(Size / 2);
        Background = ProfileColorConverter.BrushFor(ColorKey);
        _picture.Source = Picture;
        _picture.IsVisible = Picture is not null;
        _glyph.IsVisible = Picture is null;
    }
}
