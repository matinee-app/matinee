using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Matinee.App.Diagnostics;

/// <summary>Asks where a problem report goes.</summary>
public interface IReportFilePicker
{
    /// <summary>The chosen file, open and empty; null when cancelled.</summary>
    Task<Stream?> PickAsync(string suggestedName);
}

/// <summary>The system's Save as dialog.</summary>
public sealed class StorageReportFilePicker(TopLevel topLevel) : IReportFilePicker
{
    public async Task<Stream?> PickAsync(string suggestedName)
    {
        using var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save report",
            SuggestedFileName = suggestedName,
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType("Text") { Patterns = ["*.txt"] }],
        });
        return file is null ? null : await file.OpenWriteAsync();
    }
}
