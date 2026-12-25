using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace ToolBox.Desktop.Friends;

/// <summary>A file the user chose. <see cref="Size"/> is known before anything is read, so a huge file is refused unread.</summary>
public sealed record PickedFile(string Name, long Size, Func<CancellationToken, Task<string>> ReadTextAsync);

/// <summary>Lets the user choose a character card file. An interface because a real dialog is not available in CI.</summary>
public interface IFilePicker
{
    /// <summary>The chosen file, or null if the user cancelled.</summary>
    Task<PickedFile?> PickCardAsync(CancellationToken ct = default);
}

/// <summary>The real file dialog, opened from the main window.</summary>
public sealed class AvaloniaFilePicker : IFilePicker
{
    /// <summary>Never reads more than this many bytes, whatever <see cref="PickedFile.Size"/> said.</summary>
    public const long ReadCap = FriendsLimits.ImportBytes + 1;

    public async Task<PickedFile?> PickCardAsync(CancellationToken ct = default)
    {
        var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (window?.StorageProvider is not { CanOpen: true } storage) throw new InvalidOperationException("No file dialog is available.");
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import a character card",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Character card (JSON)") { Patterns = ["*.json"] }],
        });
        if (files.Count == 0) return null;
        IStorageFile file = files[0];
        long size = (long)((await file.GetBasicPropertiesAsync()).Size ?? 0UL);
        return new PickedFile(file.Name, size, async token =>
        {
            await using Stream stream = await file.OpenReadAsync();
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, token)) > 0)
            {
                if (buffer.Length + read > ReadCap) throw new InvalidDataException("The file is larger than the import limit.");
                buffer.Write(chunk, 0, read);
            }
            return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
        });
    }
}

/// <summary>Limits the host enforces that the page checks first, so a refusal does not cost a round trip. The host stays the authority.</summary>
public static class FriendsLimits
{
    /// <summary>The host's import body cap (1 MiB).</summary>
    public const long ImportBytes = 1024 * 1024;
}
