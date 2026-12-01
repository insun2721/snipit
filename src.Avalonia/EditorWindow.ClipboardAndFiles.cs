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
        var progress = Notify(ToastKind.Info, "Recognizing text…", keep: true);
        string text;
        try { text = await TextRecognition.ReadAsync(document.Export(Surface.ExportRegion), closing.Token); }
        finally { progress.Dismiss(); }
        if (text.Length == 0)
        {
            ShowInfo("No text recognized.");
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
            ShowError("The save folder does not exist yet.");
            return;
        }
        if (!await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(directory)))
            ShowError("Could not open the save folder.");
    }

    // Ctrl+S and the Save button: straight into the save folder under the file name pattern.
    private async Task SaveInstantAsync() => await SaveEditorImageAsync(await OutputPngAsync(InstantSave.FormatFor(preferences)));

    // Ctrl+Shift+S and "Save as…": the file dialog.
    private async Task SaveAsDialogAsync() => await SaveWithDialogAsync(await OutputPngAsync());

    private async Task SaveWithDialogAsync(byte[] png)
    {
        var format = InstantSave.FormatFor(preferences);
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

        png = FlattenForFile(png, file.Name);
        var data = await Task.Run(() => ImageExport.Encode(png, file.Name), closing.Token);
        await using (var stream = await file.OpenWriteAsync())
        {
            if (stream.CanSeek)
                stream.SetLength(0);
            await stream.WriteAsync(data, closing.Token);
        }
        ShowSaved(file.TryGetLocalPath(), file.Name);
    }

    private async Task CopyAsync()
    {
        autoCopy.Cancel();
        await CopyImageAsync(await OutputPngAsync());
        MarkClipboardBaseline();
        SetClipboardStatus(ClipboardState.UpToDate);
        ShowSuccess("Copied to clipboard.");
    }

    // Avalonia's Windows clipboard hands the data over lazily, but FlushAsync (OleFlushClipboard) renders every format into the
    // system clipboard and lets go of the bitmap, so it can be freed once the flush succeeded (it stays if the flush threw).
    // macOS puts the bitmap on the pasteboard as a promise that is fulfilled when another app pastes, and X11 and Wayland answer
    // paste requests later; on those systems the bitmap must stay alive until the next copy replaces it.
    internal static bool RendersClipboardOnFlush => RendersClipboardOnFlushOverride ?? OperatingSystem.IsWindows();

    // Tests set this to walk through both branches on one system.
    internal static bool? RendersClipboardOnFlushOverride { get; set; }

    // Tests replace this to run without a system clipboard.
    internal Func<byte[], Task>? ClipboardWriter { get; set; }

    // Tests replace these two to run the decoded-bitmap path without touching the system clipboard.
    internal Func<Bitmap, Task>? ClipboardBitmapSetter { get; set; }
    internal Func<Task>? ClipboardFlusher { get; set; }

    // Whether a decoded copy of the last copied image is still held for a clipboard that fetches it later.
    internal bool HoldsClipboardBitmap => clipboardBitmap is not null;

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
            var clipboard = Clipboard;
            if (clipboard is null && (ClipboardBitmapSetter is null || ClipboardFlusher is null))
                throw new InvalidOperationException("Clipboard unavailable.");
            using var stream = new MemoryStream(bytes);
            var bitmap = new Bitmap(stream);
            try
            {
                await (ClipboardBitmapSetter?.Invoke(bitmap) ?? clipboard!.SetBitmapAsync(bitmap));
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
            clipboardBitmap?.Dispose();
            clipboardBitmap = bitmap;
            await (ClipboardFlusher?.Invoke() ?? clipboard!.FlushAsync());
            if (RendersClipboardOnFlush)
            {
                clipboardBitmap = null;
                bitmap.Dispose();
            }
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
            ShowInfo("No image on the clipboard.");
            return;
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        ShowImage(stream.ToArray());
    }
}
