using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace SnipIt.Desktop;

internal sealed partial class CaptureHistoryTile : UserControl
{
    private CaptureHistoryPanel? Panel => this.FindAncestorOfType<CaptureHistoryPanel>();

    public CaptureHistoryTile()
    {
        InitializeComponent();
        var select = UiLanguage.Get("Select capture");
        var delete = UiLanguage.Get("Delete this capture");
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
        DeleteCaptureButton.Click += (_, _) =>
        {
            if (DataContext is CaptureHistory.Entry entry)
                Panel?.DeleteCapture(entry);
        };
    }

    internal void UpdateSelection()
    {
        var marked = DataContext is CaptureHistory.Entry entry && Panel?.IsMarked(entry) == true;
        SelectCaptureButton.IsChecked = marked;
        Classes.Set("marked", marked);
    }
}
