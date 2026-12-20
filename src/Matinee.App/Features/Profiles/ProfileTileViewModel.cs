using Avalonia.Media.Imaging;

namespace Matinee.App.Features.Profiles;

/// <summary>One profile's avatar and name: a picker tile, or a row in the rail's profile flyout.</summary>
public sealed class ProfileTileViewModel(ProfileEntry entry, Bitmap? picture)
{
    public ProfileEntry Entry { get; } = entry;
    public string Name => Entry.Name;
    public string Color => Entry.Color;
    public bool IsCurrent => Entry.IsCurrent;
    public Bitmap? Picture { get; } = picture;
}
