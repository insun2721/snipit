using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    // Menu names for the bindable capture modes and tools, shared by Settings and the shortcut list.
    internal static string CaptureModeLabel(CaptureMode mode) => mode switch
    {
        CaptureMode.Region => "Select area",
        CaptureMode.Desktop => "Full screen",
        CaptureMode.Window => "Active window",
        CaptureMode.Gif => "Record GIF",
        CaptureMode.LastSilent => "Open last silent capture",
        _ => "Scrolling capture"
    };

    internal static string ToolLabel(EditorTool tool) => tool switch
    {
        EditorTool.None => "Select tool",
        EditorTool.Pencil => "Freehand",
        EditorTool.Highlight => "Highlighter",
        _ => tool.ToString()
    };

    private async Task ShowShortcutsAsync()
    {
        var command = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";
        var wheel = UiLanguage.Get("wheel");
        var left = new StackPanel { Spacing = 3 };
        var right = new StackPanel { Spacing = 3 };
        var list = left;

        void Heading(string title) => list.Children.Add(new TextBlock
        {
            Text = UiLanguage.Get(title), FontWeight = FontWeight.SemiBold, FontSize = 14,
            Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 14, 0, 4)
        });

        void Row(string action, params string[] keys)
        {
            var chips = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 5, LineSpacing = 3,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            foreach (var key in keys)
                chips.Children.Add(new Border
                {
                    [!Border.BackgroundProperty] = Palette.Brush("SnipBadgeBrush"),
                    [!Border.BorderBrushProperty] = Palette.Brush("SnipBadgeBorderBrush"), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2),
                    Child = new TextBlock { Text = key, FontSize = 12,
                        [!TextBlock.ForegroundProperty] = Palette.Brush("SnipControlTextBrush") }
                });
            var name = new TextBlock { Text = UiLanguage.Get(action), TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, MinHeight = 27,
                Children = { name, chips } };
            Grid.SetColumn(chips, 1);
            list.Children.Add(row);
        }

        Heading("Capture");
        foreach (var (mode, binding) in preferences.CaptureKeys)
        {
            var shown = !OperatingSystem.IsMacOS() ? binding : MacCaptureShortcuts.TryParse(binding, out _) ? MacCaptureShortcuts.Display(binding) : "";
            Row(CaptureModeLabel(mode), shown.Length == 0 ? UiLanguage.Get("Not assigned") : shown);
        }
        if (!OperatingSystem.IsLinux())
        {
            Row("Move the area while dragging", UiLanguage.Get("Hold Space"));
            Row("Pick a window instead of an area", UiLanguage.Get("Space"));
        }
        Row("Cancel the selection", "Esc");

        Heading("Editor");
        Row("Open image", command + "O");
        Row("Paste image", command + "V");
        Row("Copy", command + "C");
        Row("Save as…", command + "S");
        Row("Undo", command + "Z");
        Row("Redo", OperatingSystem.IsMacOS() ? "⌘⇧Z" : "Ctrl+Y");
        Row("Pin image", OperatingSystem.IsMacOS() ? "⌘⇧P" : "Ctrl+Shift+P");
        Row("Show or hide capture history", OperatingSystem.IsMacOS() ? "⌘⇧H" : "Ctrl+Shift+H");
        Row("Zoom", $"{command}{wheel}", command + "+", command + "−");
        Row("Fit image to window", command + "0");
        Row("Actual size (100%)", command + "1");
        Row("Apply crop", "Enter");
        Row("Leave the tool or cancel text", "Esc");
        Row("Keyboard shortcuts", "F1");

        Heading("Tools");
        foreach (var (tool, key) in preferences.ToolKeys)
            Row(ToolLabel(tool), key == Key.None ? UiLanguage.Get("Not assigned") : key.ToString());
        Row("Draw a square or circle", "Shift+" + UiLanguage.Get("Drag"));

        list = right;
        Heading("Capture history");
        Row("Open in editor", "Enter");
        Row("Delete from history", "Delete");
        Row("Drag into another app", UiLanguage.Get("Drag"));
        Row("Image menu", UiLanguage.Get("Right-click"));

        Heading("Pinned image");
        Row("Move", UiLanguage.Get("Drag"));
        Row("Resize", UiLanguage.Get("Drag a corner"), $"{command}{wheel}", "+", "−");
        Row("Actual size (100%)", command + "1");
        Row("Image opacity", wheel, "↑", "↓");
        Row("Copy", command + "C");
        Row("Save as…", command + "S");
        Row("Image menu", UiLanguage.Get("Right-click"));
        Row("Close pinned image", "Esc", command + "W");

        var note = new TextBlock { Text = UiLanguage.Get("Change shortcuts in Settings."), TextWrapping = TextWrapping.Wrap,
            [!TextBlock.ForegroundProperty] = Palette.Brush("SnipMutedBrush"), VerticalAlignment = VerticalAlignment.Center };
        var close = new Button { Content = UiLanguage.Get("Close"), Classes = { "dialogAction" }, IsDefault = true, IsCancel = true,
            MinWidth = 80, VerticalAlignment = VerticalAlignment.Center };
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { note, close } };
        Grid.SetColumn(close, 1);
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 32, Children = { left, right } };
        Grid.SetColumn(right, 1);
        var scroll = new ScrollViewer { Content = columns, Margin = new Thickness(0, 4, 0, 0),
            Padding = new Thickness(0, 0, 10, 0), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var heading = new TextBlock { Text = UiLanguage.Get("Keyboard shortcuts"), Classes = { "sectionHeading" } };
        var layout = new Grid { Margin = new Thickness(24, 18), RowSpacing = 10,
            RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { heading, scroll, footer } };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footer, 2);
        var dialog = new Window
        {
            Title = UiLanguage.Get("SnipIt keyboard shortcuts"), Classes = { "secondary" },
            Width = 760, Height = 650, MinWidth = 580, MinHeight = 350,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Icon = Icon, Content = layout
        };
        close.Click += (_, _) => dialog.Close();
        ShowEditor();
        await dialog.ShowDialog(this);
    }
}
