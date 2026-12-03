using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using IconPath = Avalonia.Controls.Shapes.Path;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private static readonly (CaptureMode Mode, string Label, string Icon)[] CaptureModes =
    [
        (CaptureMode.Region, "Select area", "CaptureIcon"),
        (CaptureMode.Desktop, "Full screen", "DesktopIcon"),
        (CaptureMode.Window, "Active window", "WindowIcon"),
        (CaptureMode.Scrolling, "Scrolling capture", "ScrollIcon"),
        (CaptureMode.Gif, "Record GIF", "GifIcon")
    ];

    private readonly List<(CaptureMode Mode, string Label, Button? Segment, Button Card, Border Badge, TextBlock Hint)>
        captureModeButtons = [];

    private IconPath LineIcon(string key, bool accent = false)
    {
        var icon = UiChrome.Icon(key);
        if (accent)
            icon.Classes.Add("modeIcon");
        return icon;
    }

    // Windows offers every capture mode and macOS the still ones; Linux has the desktop portal's single capture.
    internal static bool HasCaptureModes => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    internal static bool CaptureModeAvailable(CaptureMode mode) => OperatingSystem.IsWindows() ||
        mode == CaptureMode.Region || OperatingSystem.IsMacOS() && mode is CaptureMode.Desktop or CaptureMode.Window;

    private void InitializeCaptureModes()
    {
        foreach (var (mode, label, icon) in CaptureModes)
        {
            if (!CaptureModeAvailable(mode))
                continue;
            var name = HasCaptureModes ? label : "Capture";
            Button? segment = null;
            if (HasCaptureModes)
            {
                segment = new Button { Classes = { "segmentAction" }, Content = LineIcon(icon) };
                segment.Classes.Set("defaultCapture", mode == CaptureMode.Region);
                AutomationProperties.SetName(segment, name);
                segment.Click += async (_, _) => await RunCaptureAsync(mode);
                HeaderModes.Children.Add(segment);
            }

            var badgeText = new TextBlock { FontSize = 12, Classes = { "muted" } };
            var badge = new Border
            {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2), HorizontalAlignment = HorizontalAlignment.Center,
                [!Border.BackgroundProperty] = Palette.Brush("SnipEditorSoftBrush"),
                Child = badgeText
            };
            var tile = new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Center,
                [!Border.BackgroundProperty] = Palette.Brush("SnipAccentWashBrush"),
                Child = LineIcon(icon, accent: true)
            };
            var card = new Button
            {
                Classes = { "modeCard" },
                Content = new StackPanel
                {
                    Spacing = 7,
                    Children =
                    {
                        tile,
                        new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center,
                            TextWrapping = TextWrapping.Wrap },
                        badge
                    }
                }
            };
            AutomationProperties.SetName(card, name);
            card.Click += async (_, _) => await RunCaptureAsync(mode);
            HomeModes.Children.Add(card);
            captureModeButtons.Add((mode, name, segment, card, badge, badgeText));
        }
    }

    private void UpdateCaptureModeHints()
    {
        foreach (var (mode, label, segment, card, badge, hint) in captureModeButtons)
        {
            var key = CaptureShortcut(mode);
            badge.IsVisible = key.Length != 0;
            hint.Text = key;
            ToolTip.SetTip(card, WithShortcut(label, key));
            if (segment is not null)
                ToolTip.SetTip(segment, WithShortcut(label, key));
        }
    }

    private string CaptureShortcut(CaptureMode mode) =>
        OperatingSystem.IsMacOS() ? MacCaptureShortcuts.Display(preferences.CaptureKeys[mode]) : preferences.CaptureKeys[mode];

    private void InitializeTools()
    {
        var index = 0;
        foreach (var (tool, name, icon) in new[]
        {
            (EditorTool.None, "Pointer", "SelectIcon"), (EditorTool.Crop, "Crop", "CropIcon"),
            (EditorTool.Arrow, "Arrow", "ArrowIcon"), (EditorTool.Rectangle, "Rectangle", "RectangleIcon"),
            (EditorTool.Ellipse, "Ellipse", "EllipseIcon"), (EditorTool.Line, "Line", "LineIcon"),
            (EditorTool.Pencil, "Freehand", "PencilIcon"), (EditorTool.Text, "Text", "TextIcon"),
            (EditorTool.Highlight, "Highlighter", "HighlighterIcon"), (EditorTool.Mosaic, "Mosaic", "MosaicIcon"),
            (EditorTool.Blur, "Blur", "BlurIcon")
        })
        {
            if (tool is EditorTool.Arrow or EditorTool.Mosaic)
                EditTools.Children.Insert(index++, new Border { Classes = { "toolSeparator" } });
            var button = new ToggleButton { Classes = { "action", "tool" }, Content = LineIcon(icon) };
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) => SelectTool(tool != EditorTool.None && button.IsChecked == true ? tool : EditorTool.None);
            EditTools.Children.Insert(index++, button);
            toolButtons.Add(tool, button);
        }
    }
}
