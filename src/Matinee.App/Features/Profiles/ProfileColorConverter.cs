using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Matinee.Core.Account;

namespace Matinee.App.Features.Profiles;

/// <summary>A profile colour's palette key to its brush (the fallback colour for none or an unknown key).</summary>
public sealed class ProfileColorConverter : IValueConverter
{
    public static ProfileColorConverter Instance { get; } = new();

    private static readonly Dictionary<string, IBrush> Brushes = ProfilePalette.Colors.ToDictionary(
        c => c.Key, c => (IBrush)new SolidColorBrush(Color.Parse(c.Hex)));

    public static IBrush BrushFor(string? key) => Brushes[ProfilePalette.Resolve(key).Key];

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => BrushFor(value as string);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
