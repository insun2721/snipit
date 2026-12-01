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
        SetStatus("Recognizing text…");
        var text = await TextRecognition.ReadAsync(document.Export(Surface.ExportRegion), closing.Token);
        if (text.Length == 0)
        {
            SetStatus("No text recognized.");
            return;
        }
        var input = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = text };
        var copy = new Button { Content = "Copy text" };
        var dialog = new Window { Title = UiLanguage.Get("Recognized text"), Classes = { "themed" }, Width = 565, Height = 370,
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
            Title = "Open an image",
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

    private async Task OpenSaveFolderAsync()
    {
        var directory = string.IsNullOrWhiteSpace(preferences.SaveDirectory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) : preferences.SaveDirectory;
        if (!Directory.Exists(directory))
        {
            SetStatus("The save folder does not exist yet.");
            return;
        }
        if (!await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(directory)))
            SetStatus("Could not open the save folder.");
    }

    private Task SaveAsync() => SaveImageAsync(Surface.Document!.Export(Surface.ExportRegion));

    private async Task SaveImageAsync(byte[] png, bool directly = false)
    {
        var format = preferences.SaveFormat is "png" or "jpg" or "bmp" or "gif" ? preferences.SaveFormat : "png";
        if (directly)
        {
            var directory = string.IsNullOrWhiteSpace(preferences.SaveDirectory)
                ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) : preferences.SaveDirectory;
            Directory.CreateDirectory(directory);
            var name = $"SnipIt-{DateTime.Now:yyyyMMdd-HHmmss-fff}.{format}";
            var bytes = await Task.Run(() => ImageExport.Encode(png, name), closing.Token);
            await using var output = new FileStream(Path.Combine(directory, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await output.WriteAsync(bytes, closing.Token);
            SetStatus($"Saved {name}");
            return;
        }
        using var defaultFolder = !string.IsNullOrWhiteSpace(preferences.SaveDirectory) && Directory.Exists(preferences.SaveDirectory)
            ? await StorageProvider.TryGetFolderFromPathAsync(preferences.SaveDirectory)
            : null;
        FilePickerFileType[] formats = [FilePickerFileTypes.ImagePng,
            new FilePickerFileType("JPEG image") { Patterns = ["*.jpg", "*.jpeg"] },
            new FilePickerFileType("Bitmap image") { Patterns = ["*.bmp"] },
            new FilePickerFileType("GIF image") { Patterns = ["*.gif"] }];
        var suggested = format switch { "jpg" => 1, "bmp" => 2, "gif" => 3, _ => 0 };
        using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save screenshot",
            SuggestedFileName = $"SnipIt.{format}",
            DefaultExtension = format,
            SuggestedStartLocation = defaultFolder,
            FileTypeChoices = [formats[suggested], .. formats.Where((_, index) => index != suggested)]
        });
        if (file is null)
            return;

        var data = await Task.Run(() => ImageExport.Encode(png, file.Name), closing.Token);
        await using (var stream = await file.OpenWriteAsync())
        {
            if (stream.CanSeek)
                stream.SetLength(0);
            await stream.WriteAsync(data, closing.Token);
        }
        SetStatus($"Saved {file.Name}");
    }

    private async Task CopyAsync()
    {
        autoCopy.Cancel();
        await CopyImageAsync(Surface.Document!.Export(Surface.ExportRegion));
        MarkClipboardBaseline();
        SetClipboardStatus(ClipboardState.UpToDate);
        SetStatus("Copied to clipboard.");
    }

    // Tests replace this to run without a system clipboard.
    internal Func<byte[], Task>? ClipboardWriter { get; set; }

    // A canceled copy (an automatic one that a newer edit replaced) gives up while waiting and again once it has the gate.
    private async Task CopyImageAsync(byte[] bytes, CancellationToken cancellation = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(closing.Token, cancellation);
        // Manual and automatic copies can overlap; the last one to start must also be the last one on the clipboard.
        await clipboardGate.WaitAsync(linked.Token);
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            if (ClipboardWriter is { } writer)
            {
                await writer(bytes);
                return;
            }
            var clipboard = Clipboard ?? throw new InvalidOperationException("Clipboard unavailable.");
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
        finally
        {
            clipboardGate.Release();
        }
    }

    private async Task PasteAsync()
    {
        var clipboard = Clipboard ?? throw new InvalidOperationException("Clipboard unavailable.");
        var bitmap = await clipboard.TryGetBitmapAsync();
        if (bitmap is null)
        {
            SetStatus("No image on the clipboard.");
            return;
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        ShowImage(stream.ToArray());
    }
}
