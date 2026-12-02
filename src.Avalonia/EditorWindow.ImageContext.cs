using Avalonia.Controls;
using Avalonia.Input;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private void InitializeImageContextMenu()
    {
        var menu = new ContextMenu();
        menu.Opening += (_, args) => args.Cancel = Surface.Document is null || busy;

        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        void Add(string label, Action action, KeyGesture? shortcut = null)
        {
            var item = UiChrome.MenuAction(label, shortcut);
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add("Copy", async () => await RunAsync(CopyAsync), new KeyGesture(Key.C, command));
        Add("Save as…", async () => await RunAsync(SaveAsync), new KeyGesture(Key.S, command));
        Add("Pin image", async () => await RunAsync(PinCurrentImageAsync), new KeyGesture(Key.P, command | KeyModifiers.Shift));
        Add("Recognize text (OCR)", async () => await RunAsync(RecognizeTextAsync));
        menu.Items.Add(new Separator());
        Add("Fit image to window", () => Surface.SetFit(true));
        Add("Actual size (100%)", () => Surface.SetFit(false));
        Surface.ContextMenu = menu;
    }

    private Task RunHistoryImageActionAsync(CaptureHistory.Entry entry, HistoryImageAction action) => RunAsync(async () =>
    {
        var isCurrent = historyEntry?.Path == entry.Path && Surface.Document is not null;
        if (action == HistoryImageAction.Open && isCurrent)
            return;

        var bytes = isCurrent
            ? gifPlayback?.Data ?? Surface.Document!.Export(Surface.ExportRegion)
            : await File.ReadAllBytesAsync(entry.Path, closing.Token);

        switch (action)
        {
            case HistoryImageAction.Open:
                ShowImage(bytes, preserveGif: entry.IsGif);
                historyEntry = entry;
                break;
            case HistoryImageAction.Copy:
                await CopyImageWithStatusAsync(bytes);
                break;
            case HistoryImageAction.Pin:
                ShowPinnedImage(bytes, preserveGif: entry.IsGif);
                break;
            case HistoryImageAction.Save:
                await SaveImageAsync(bytes, gif: entry.IsGif);
                break;
            case HistoryImageAction.RecognizeText:
                await RecognizeImageTextAsync(bytes);
                break;
        }
    });
}
