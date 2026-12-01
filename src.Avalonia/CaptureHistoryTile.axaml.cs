using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace SnipIt.Desktop;

internal sealed partial class CaptureHistoryTile : UserControl
{
    private CaptureHistoryPanel? Panel => this.FindAncestorOfType<CaptureHistoryPanel>();

    public CaptureHistoryTile()
    {
        InitializeComponent();
        InitializeImageContextMenu();
        var select = UiLanguage.Get("Select capture");
        var delete = UiLanguage.Get("Delete this capture");
        var pin = UiLanguage.Get("Pin image");
        AutomationProperties.SetName(PinCaptureButton, pin);
        ToolTip.SetTip(PinCaptureButton, pin);
        AutomationProperties.SetName(SelectCaptureButton, select);
        AutomationProperties.SetName(DeleteCaptureButton, delete);
        ToolTip.SetTip(SelectCaptureButton, select);
        ToolTip.SetTip(DeleteCaptureButton, delete);
        AttachedToVisualTree += (_, _) => UpdateSelection();
        DataContextChanged += (_, _) => UpdateSelection();
        SelectCaptureButton.Click += (_, _) =>
        {
            if (DataContext is CaptureHistory.Entry entry)
                Panel?.MarkCapture(entry, SelectCaptureButton.IsChecked == true);
            UpdateSelection();
        };
        PinCaptureButton.Click += (_, _) =>
        {
            if (DataContext is CaptureHistory.Entry entry)
                Panel?.RequestImageAction(entry, HistoryImageAction.Pin);
        };
        DeleteCaptureButton.Click += (_, _) =>
        {
            if (DataContext is CaptureHistory.Entry entry)
                Panel?.DeleteCapture(entry);
        };
    }

    private void InitializeImageContextMenu()
    {
        CaptureHistory.Entry? target = null;
        CaptureHistoryPanel? panel = null;
        var menu = new ContextMenu();
        menu.Opening += (_, args) =>
        {
            target = DataContext as CaptureHistory.Entry;
            panel = Panel;
            args.Cancel = target is null || panel is null;
        };
        foreach (var (label, action) in new[]
        {
            ("Open in editor", HistoryImageAction.Open), ("Copy", HistoryImageAction.Copy),
            ("Pin image", HistoryImageAction.Pin), ("Save as…", HistoryImageAction.Save),
            ("Recognize text (OCR)", HistoryImageAction.RecognizeText)
        })
        {
            var item = new MenuItem { Header = UiLanguage.Get(label) };
            if (action == HistoryImageAction.Open)
                item.InputGesture = new KeyGesture(Key.Enter);
            item.Click += (_, _) =>
            {
                if (target is { } entry)
                    panel?.RequestImageAction(entry, action);
            };
            menu.Items.Add(item);
        }

        var delete = new MenuItem { Header = UiLanguage.Get("Delete from history"), InputGesture = new KeyGesture(Key.Delete) };
        delete.Click += (_, _) =>
        {
            if (target is { } entry)
                panel?.DeleteCapture(entry);
        };
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        ContextMenu = menu;
    }

    internal void UpdateSelection()
    {
        var marked = DataContext is CaptureHistory.Entry entry && Panel?.IsMarked(entry) == true;
        // The thumbnail alone does not say when it was taken.
        ToolTip.SetTip(this, DataContext is CaptureHistory.Entry capture ? UiLanguage.Format("Captured {0}", capture) : null);
        SelectCaptureButton.IsChecked = marked;
        Classes.Set("marked", marked);
    }
}
