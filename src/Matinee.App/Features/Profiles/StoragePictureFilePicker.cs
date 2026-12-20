using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Matinee.App.Features.Profiles;

/// <summary>The system's file picker, filtered to the picture types a profile picture can be made from.</summary>
public sealed class StoragePictureFilePicker(TopLevel topLevel) : IPictureFilePicker
{
    private static readonly FilePickerFileType Pictures = new("Pictures")
    {
        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"],
        MimeTypes = ["image/png", "image/jpeg", "image/webp", "image/bmp"],
    };

    /// <summary>The picked file's bytes, read up to just past <see cref="AvatarPictures.MaxBytes"/> (enough for
    /// <see cref="AvatarPictures.Prepare"/> to refuse a larger one); null when cancelled.</summary>
    public async Task<Stream?> PickAsync()
    {
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a picture",
            AllowMultiple = false,
            FileTypeFilter = [Pictures],
        });
        if (files.Count == 0) return null;
        using var file = files[0];
        await using var source = await file.OpenReadAsync();
        var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while (copy.Length <= AvatarPictures.MaxBytes && (read = await source.ReadAsync(buffer)) > 0) copy.Write(buffer, 0, read);
        copy.Position = 0;
        return copy;
    }
}
