using Avalonia.Controls;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private void InitializeImageContextMenu()
    {
        var menu = new ContextMenu();
        menu.Opening += (_, args) => args.Cancel = Surface.Document is null || busy;

        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = UiLanguage.Get(label) };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add("Copy", async () => await RunAsync(CopyAsync));
        Add("Pin image", async () => await RunAsync(PinCurrentImageAsync));
        Add("Save as…", async () => await RunAsync(SaveAsync));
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
            ? Surface.Document!.Export(Surface.ExportRegion)
            : await File.ReadAllBytesAsync(entry.Path, closing.Token);

        switch (action)
        {
            case HistoryImageAction.Open:
                ShowImage(bytes);
                historyEntry = entry;
                break;
            case HistoryImageAction.Copy:
                await CopyImageWithStatusAsync(bytes);
                break;
            case HistoryImageAction.Pin:
                ShowPinnedImage(bytes);
                break;
            case HistoryImageAction.Save:
                await SaveImageAsync(bytes);
                break;
            case HistoryImageAction.RecognizeText:
                await RecognizeImageTextAsync(bytes);
                break;
        }
    });
}
