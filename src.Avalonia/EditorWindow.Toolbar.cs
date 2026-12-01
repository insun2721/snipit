using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private static readonly (string Name, (EditorTool Tool, string Icon)[] Tools)[] ToolGroups =
    [
        ("Selection", [(EditorTool.None, "SelectIcon"), (EditorTool.Crop, "CropIcon")]),
        ("Draw", [(EditorTool.Arrow, "ArrowIcon"), (EditorTool.Rectangle, "RectangleIcon"), (EditorTool.Ellipse, "EllipseIcon"),
            (EditorTool.Line, "LineIcon"), (EditorTool.Pencil, "PencilIcon"), (EditorTool.Text, "TextIcon"),
            (EditorTool.Step, "StepIcon"), (EditorTool.Highlight, "HighlighterIcon")]),
        ("Hide", [(EditorTool.Mosaic, "MosaicIcon"), (EditorTool.Blur, "BlurIcon")])
    ];

    private readonly Dictionary<EditorTool, ToggleButton> toolButtons = [];
    private Button undoButton = null!;
    private Button redoButton = null!;

    // Toolbar buttons in display order: tools first, then undo and redo.
    internal IReadOnlyList<Button> ToolbarButtons => ToolbarPanel.Children.OfType<StackPanel>()
        .SelectMany(group => group.Children).OfType<Button>().ToArray();

    internal string? ToolTipOf(Button button) => ToolTip.GetTip(button) as string;

    internal ToggleButton ToolButton(EditorTool tool) => toolButtons[tool];

    private static string ToolName(EditorTool tool) => tool switch
    {
        EditorTool.None => "Select",
        EditorTool.Crop => "Crop",
        EditorTool.Rectangle => "Rectangle",
        EditorTool.Arrow => "Arrow",
        EditorTool.Pencil => "Pen",
        EditorTool.Line => "Line",
        EditorTool.Ellipse => "Ellipse",
        EditorTool.Text => "Text",
        EditorTool.Highlight => "Highlighter",
        EditorTool.Mosaic => "Mosaic",
        EditorTool.Blur => "Blur",
        _ => "Number"
    };

    private static void AddIconButton(Button button, string name, string iconKey)
    {
        button.Classes.Add("tb");
        button.Content = UiParts.Icon(iconKey);
        AutomationProperties.SetName(button, UiLanguage.Get(name));
    }

    private void InitializeToolbar()
    {
        foreach (var (_, tools) in ToolGroups)
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var (tool, iconKey) in tools)
            {
                var button = new ToggleButton();
                AddIconButton(button, ToolName(tool), iconKey);
                button.Click += (_, _) => SelectTool(tool != EditorTool.None && button.IsChecked == true ? tool : EditorTool.None);
                toolButtons.Add(tool, button);
                group.Children.Add(button);
            }
            ToolbarPanel.Children.Add(group);
            ToolbarPanel.Children.Add(new Border { Classes = { "vsep" } });
        }
        undoButton = new Button();
        redoButton = new Button();
        AddIconButton(undoButton, "Undo", "UndoIcon");
        AddIconButton(redoButton, "Redo", "RedoIcon");
        undoButton.Click += (_, _) => StepHistory(redo: false);
        redoButton.Click += (_, _) => StepHistory(redo: true);
        ToolbarPanel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2,
            Children = { undoButton, redoButton } });
        RefreshToolbarTips();
    }

    // Tooltips show the current key of each tool, so they are rebuilt whenever the settings change.
    internal void RefreshToolbarTips()
    {
        foreach (var (tool, button) in toolButtons)
        {
            var key = preferences.ToolKeys.TryGetValue(tool, out var assigned) ? assigned : Key.None;
            ToolTip.SetTip(button, ShortcutText.WithKey(UiLanguage.Get(ToolName(tool)), key));
        }
        var mac = platform.MacOS;
        ToolTip.SetTip(undoButton, ShortcutText.Undo(UiLanguage.Get("Undo"), mac));
        ToolTip.SetTip(redoButton, ShortcutText.Redo(UiLanguage.Get("Redo"), mac));
    }
}
