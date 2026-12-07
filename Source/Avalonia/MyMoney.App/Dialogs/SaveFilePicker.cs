using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Microsoft.Win32;

namespace MyMoney.App.Dialogs;

/// <summary>Answers the core's save-file dialog (exports) with the platform's save picker.</summary>
public static class SaveFilePicker
{
    /// <summary>The handler for <see cref="SaveFileDialog.Handler"/>: the chosen path, or null when cancelled.</summary>
    public static string? Ask(SaveFileDialog dialog) => Modal.Wait(() => AskAsync(dialog));

    /// <summary>Shows the save picker over the active window, with the dialog's WPF-style filter.</summary>
    public static async Task<string?> AskAsync(SaveFileDialog dialog)
    {
        if (Modal.GetOwner() is not TopLevel owner)
        {
            return null;
        }
        List<FilePickerFileType> types = ParseFilter(dialog.Filter);
        IStorageFile? file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = dialog.Title,
            SuggestedFileName = dialog.FileName,
            FileTypeChoices = types,
            DefaultExtension = types.FirstOrDefault()?.Patterns?.FirstOrDefault()?.TrimStart('*', '.'),
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    /// <summary>Turns "CSV files (*.csv)|*.csv|XML files (*.xml)|*.xml" into picker file types.</summary>
    internal static List<FilePickerFileType> ParseFilter(string? filter)
    {
        List<FilePickerFileType> types = [];
        string[] parts = (filter ?? string.Empty).Split('|');
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            types.Add(new FilePickerFileType(parts[i]) { Patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries) });
        }
        return types;
    }
}
