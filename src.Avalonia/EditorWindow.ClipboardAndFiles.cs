using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private async Task RecognizeTextAsync()
    {
        if (Surface.Document is not { } document)
            return;
        await RecognizeImageTextAsync(document.Export(Surface.ExportRegion));
    }

    private async Task RecognizeImageTextAsync(byte[] bytes)
    {
        SetStatus("Recognizing text…");
        var text = await TextRecognition.ReadAsync(bytes, closing.Token);
        if (text.Length == 0)
        {
            SetStatus("No text recognized.");
            return;
        }
        var input = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = text };
        var copy = new Button { Content = "Copy text", Classes = { "dialogAction", "primary" } };
        var dialog = new Window { Title = UiLanguage.Get("Recognized text"), Classes = { "secondary" }, Width = 565, Height = 370,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var layout = new Grid { Margin = new Thickness(16), RowSpacing = 8, RowDefinitions = new RowDefinitions("*,Auto"),
            Children = { input, copy } };
        Grid.SetRow(copy, 1);
        dialog.Content = layout;
        copy.Click += async (_, _) =>
        {
            if (dialog.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(string.IsNullOrEmpty(input.SelectedText) ? text : input.SelectedText);
                await clipboard.FlushAsync();
                copy.Content = UiLanguage.Get("Copied");
            }
        };
        SetStatus("");
        UiLanguage.Apply(dialog);
        await dialog.ShowDialog(this);
    }

    private async Task OpenAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiLanguage.Get("Open an image"),
            FileTypeFilter = [FilePickerFileTypes.ImageAll]
        });
        if (files.Count == 0)
            return;

        using var file = files[0];
        await using var stream = await file.OpenReadAsync();
        using var data = new MemoryStream();
        await stream.CopyToAsync(data, closing.Token);
        ShowImage(data.ToArray());
    }

    private Task SaveAsync() => SaveImageAsync(gifPlayback?.Data ?? Surface.Document!.Export(Surface.ExportRegion),
        gif: gifPlayback is not null);

    private async Task SaveImageAsync(byte[] bytes, bool directly = false, TopLevel? owner = null, bool gif = false)
    {
        var format = gif ? "gif" : preferences.SaveFormat is "png" or "jpg" or "bmp" or "gif" ? preferences.SaveFormat : "png";
        if (directly)
        {
            var directory = string.IsNullOrWhiteSpace(preferences.SaveDirectory)
                ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) : preferences.SaveDirectory;
            Directory.CreateDirectory(directory);
            var name = $"SnipIt-{DateTime.Now:yyyyMMdd-HHmmss-fff}.{format}";
            var encoded = gif ? bytes : await Task.Run(() => ImageExport.Encode(bytes, name), closing.Token);
            await using var output = new FileStream(Path.Combine(directory, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await output.WriteAsync(encoded, closing.Token);
            SetStatus(UiLanguage.Format("Saved {0}", name));
            return;
        }
        var storage = (owner ?? this).StorageProvider;
        using var defaultFolder = !string.IsNullOrWhiteSpace(preferences.SaveDirectory) && Directory.Exists(preferences.SaveDirectory)
            ? await storage.TryGetFolderFromPathAsync(preferences.SaveDirectory)
            : null;
        FilePickerFileType[] formats = [FilePickerFileTypes.ImagePng,
            new FilePickerFileType(UiLanguage.Get("JPEG image")) { Patterns = ["*.jpg", "*.jpeg"] },
            new FilePickerFileType(UiLanguage.Get("Bitmap image")) { Patterns = ["*.bmp"] },
            new FilePickerFileType(UiLanguage.Get("GIF image")) { Patterns = ["*.gif"] }];
        var suggested = format switch { "jpg" => 1, "bmp" => 2, "gif" => 3, _ => 0 };
        using var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = UiLanguage.Get(gif ? "Save GIF recording" : "Save screenshot"),
            // Named after when it is saved, such as 20261207_153045.png, so saves do not overwrite one another.
            SuggestedFileName = $"{DateTime.Now:yyyyMMdd_HHmmss}.{format}",
            DefaultExtension = format,
            SuggestedStartLocation = defaultFolder,
            FileTypeChoices = gif ? [formats[suggested]] : [formats[suggested], .. formats.Where((_, index) => index != suggested)]
        });
        if (file is null)
            return;

        if (gif && !string.Equals(Path.GetExtension(file.Name), ".gif", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a .gif filename to keep the animation.");
        var data = gif ? bytes : await Task.Run(() => ImageExport.Encode(bytes, file.Name), closing.Token);
        await using (var stream = await file.OpenWriteAsync())
        {
            if (stream.CanSeek)
                stream.SetLength(0);
            await stream.WriteAsync(data, closing.Token);
        }
        SetStatus(UiLanguage.Format("Saved {0}", file.Name));
    }

    private Task CopyAsync() => CopyImageWithStatusAsync(Surface.Document!.Export(Surface.ExportRegion));

    private async Task CopyImageWithStatusAsync(byte[] bytes)
    {
        await CopyImageAsync(bytes);
        SetStatus("Copied to clipboard.");
    }

    private async Task CopyImageAsync(byte[] bytes, TopLevel? owner = null)
    {
        var clipboard = (owner ?? this).Clipboard ?? throw new InvalidOperationException("Clipboard unavailable.");
        using var stream = new MemoryStream(bytes);
        // The clipboard may request the image after SetBitmapAsync has completed.
        var bitmap = new Bitmap(stream);
        try
        {
            await clipboard.SetBitmapAsync(bitmap);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        clipboardBitmap?.Dispose();
        clipboardBitmap = bitmap;
        await clipboard.FlushAsync();
    }

    private async Task PasteAsync()
    {
        if (await ReadClipboardImageAsync() is { } bytes)
            ShowImage(bytes);
    }

    private async Task<byte[]?> ReadClipboardImageAsync()
    {
        var clipboard = Clipboard ?? throw new InvalidOperationException("Clipboard unavailable.");
        var bitmap = await clipboard.TryGetBitmapAsync();
        if (bitmap is null)
        {
            SetStatus("No image on the clipboard.");
            return null;
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        return stream.ToArray();
    }
}
