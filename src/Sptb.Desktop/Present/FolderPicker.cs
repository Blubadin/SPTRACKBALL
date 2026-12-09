using Microsoft.Win32;

namespace Sptb.Desktop.Present;

/// <summary>Asks the user for a folder (where the exported clips go).</summary>
public interface IFolderPicker
{
    /// <summary>Shows the dialog; returns the absolute path of the chosen folder, or null when cancelled.</summary>
    string? PickFolder(string title, string initialFolder);
}

/// <summary><see cref="IFolderPicker"/> with the WPF folder dialog.</summary>
public sealed class WpfFolderPicker : IFolderPicker
{
    /// <inheritdoc/>
    public string? PickFolder(string title, string initialFolder)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = false };
        if (!string.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder))
        {
            dialog.InitialDirectory = initialFolder;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
