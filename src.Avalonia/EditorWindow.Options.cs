using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private readonly List<(ToggleButton Button, Color Color)> swatches = [];
    private StrokeWidthOption[] widthOptions = [];
    private Button customColorButton = null!;
    private Border customColorDot = null!;
    private Avalonia.Controls.Shapes.Path customColorPlus = null!;
    private Color customColorCurrent;
    private bool syncingOptions;

    internal DesktopPreferences Preferences => preferences;
    internal Button CustomColorButton => customColorButton;
    internal bool OptionsBarVisible => ToolOptions.IsVisible;
    internal bool ColorOptionsVisible => ToolOptions.IsVisible && ColorOptions.IsVisible;
    internal bool WidthOptionsVisible => ToolOptions.IsVisible && WidthOptions.IsVisible;
    internal bool TextOptionsVisible => ToolOptions.IsVisible && TextOptions.IsVisible;
    internal bool CropOptionsVisible => ToolOptions.IsVisible && CropOptions.IsVisible;

    private void InitializeOptions()
    {
        foreach (var (name, color) in AnnotationPalette.Swatches)
        {
            var dot = new Border
            {
                Width = 15,
                Height = 15,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(color),
                BorderThickness = color is { R: 255, G: 255, B: 255 } or { R: 25, G: 31, B: 40 } ? new Thickness(1) : default
            };
            dot.Themed(Border.BorderBrushProperty, "IconStrokeBrush");
            var button = new ToggleButton { Classes = { "swatch" }, Content = dot };
            ToolTip.SetTip(button, UiLanguage.Get(name));
            AutomationProperties.SetName(button, UiLanguage.Get(name));
            var swatch = color;
            button.Click += (_, _) => PickColor(swatch);
            swatches.Add((button, color));
            ColorPalette.Children.Add(button);
        }
        InitializeCustomColor();

        widthOptions = new[] { 1, 2, 3, 4, 5, 6, 8, 10, 12, 16, 20, 24, 32, 40, 48 }
            .Select(pixels => new StrokeWidthOption(pixels)).ToArray();
        StrokeWidthPicker.ItemsSource = widthOptions;
        StrokeWidthPicker.SelectedItem = widthOptions.Single(option => option.Pixels == 4);
        StrokeWidthPicker.SelectionChanged += (_, _) =>
        {
            if (!syncingOptions && StrokeWidthPicker.SelectedItem is StrokeWidthOption option)
                PickWidth(option.Pixels);
        };
        UpdateColorSelection(Surface.SelectedColor);
    }

    private void InitializeCustomColor()
    {
        customColorPlus = UiParts.Icon("PlusIcon", "fit", "customPlus");
        customColorDot = new Border { Width = 15, Height = 15, CornerRadius = new CornerRadius(8), IsVisible = false };
        customColorButton = new Button { Classes = { "swatch" }, Content = new Grid { Children = { customColorPlus, customColorDot } } };
        var label = UiLanguage.Get("Custom color");
        ToolTip.SetTip(customColorButton, label);
        AutomationProperties.SetName(customColorButton, label);

        var input = new TextBox { Width = 132, MaxLength = 7, PlaceholderText = "#RRGGBB" };
        AutomationProperties.SetName(input, UiLanguage.Get("HEX color"));
        var error = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap, MaxWidth = 170, FontSize = 12 }
            .Themed(TextBlock.ForegroundProperty, "DangerBrush");
        var apply = new Button { Classes = { "action", "primary" }, Content = UiLanguage.Get("Apply"),
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var panel = new StackPanel
        {
            Spacing = 6,
            Children = { new TextBlock { Text = UiLanguage.Get("HEX color"), FontSize = 12 }.Themed(TextBlock.ForegroundProperty, "MutedBrush"),
                input, error, apply }
        };
        var flyout = new Flyout { Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft };
        customColorButton.Flyout = flyout;

        void Commit()
        {
            if (AnnotationPalette.TryParseHex(input.Text, out var color))
            {
                ShowHexError(input, error, null);
                flyout.Hide();
                PickColor(color);
                return;
            }
            ShowHexError(input, error, UiLanguage.Get("Enter a HEX color such as #RRGGBB."));
            input.Focus();
        }

        apply.Click += (_, _) => Commit();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit();
                e.Handled = true;
            }
        };
        input.TextChanged += (_, _) => ShowHexError(input, error, null);
        flyout.Opened += (_, _) =>
        {
            input.Text = AnnotationPalette.ToHex(customColorCurrent);
            input.Focus();
            input.SelectAll();
        };
        ColorPalette.Children.Add(customColorButton);
    }

    private static void ShowHexError(TextBox input, TextBlock label, string? message)
    {
        input.Classes.Set("invalid", message is not null);
        label.Text = message;
        label.IsVisible = message is not null;
    }

    private void UpdateColorSelection(Color color)
    {
        customColorCurrent = color;
        foreach (var (button, swatch) in swatches)
            button.IsChecked = swatch == color;
        var custom = swatches.All(item => item.Color != color);
        customColorButton.Classes.Set("current", custom);
        customColorDot.IsVisible = custom;
        customColorPlus.IsVisible = !custom;
        if (custom)
            customColorDot.Background = new SolidColorBrush(color);
    }

    // The selection tool restyles the selected annotation; every other tool changes (and remembers) its own color.
    private void PickColor(Color color)
    {
        var tool = Surface.Tool;
        if (tool == EditorTool.None)
            Surface.ApplyStyleToSelection(color, null);
        else
        {
            Surface.SelectedColor = color;
            if (DesktopPreferences.ColorTools.Contains(tool))
            {
                preferences.SetToolColor(tool, color);
                SavePreferences();
            }
            ApplyInlineTextStyle();
        }
        UpdateColorSelection(color);
    }

    private void PickWidth(float width)
    {
        var tool = Surface.Tool;
        if (tool == EditorTool.None)
        {
            Surface.ApplyStyleToSelection(null, width);
            return;
        }
        Surface.SelectedWidth = width;
        if (DesktopPreferences.WidthTools.Contains(tool))
        {
            preferences.SetToolWidth(tool, width);
            SavePreferences();
        }
    }

    private void OnTextSizeChanged()
    {
        UpdateInlineTextPosition();
        if (syncingOptions || Surface.Tool != EditorTool.Text || TextSizePicker.SelectedItem is not int size)
            return;
        preferences.SetToolWidth(EditorTool.Text, size);
        SavePreferences();
    }

    private void LoadToolStyle(EditorTool tool)
    {
        if (DesktopPreferences.ColorTools.Contains(tool))
            Surface.SelectedColor = preferences.ToolColor(tool);
        if (tool != EditorTool.Text && DesktopPreferences.WidthTools.Contains(tool))
            Surface.SelectedWidth = preferences.ToolWidth(tool);
    }

    private void SelectWidth(float width)
    {
        var nearest = widthOptions.MinBy(option => Math.Abs(option.Pixels - width));
        if (nearest is not null && !ReferenceEquals(StrokeWidthPicker.SelectedItem, nearest))
            StrokeWidthPicker.SelectedItem = nearest;
    }

    private void SelectTextSize(float size)
    {
        if (TextSizePicker.ItemsSource is not IEnumerable<int> sizes)
            return;
        var nearest = sizes.MinBy(item => Math.Abs(item - size));
        if (TextSizePicker.SelectedItem is not int current || current != nearest)
            TextSizePicker.SelectedItem = nearest;
    }

    private static string HintFor(EditorTool tool, Annotation? selected) => tool switch
    {
        EditorTool.Crop => "Drag an edge or corner, or draw a new area.",
        EditorTool.Rectangle => "Drag diagonally to draw a rectangle.",
        EditorTool.Arrow => "Drag from the tail to the arrow tip.",
        EditorTool.Pencil => "Drag on the image to draw.",
        EditorTool.Line => "Drag between two points.",
        EditorTool.Ellipse => "Drag to draw an ellipse.",
        EditorTool.Text => "Click the image to type. Enter applies, Esc cancels.",
        EditorTool.Highlight => "Drag to highlight. Hold Shift for a horizontal stroke.",
        EditorTool.Mosaic => "Drag a rectangle to pixelate it.",
        EditorTool.Blur => "Drag a rectangle to blur it.",
        EditorTool.Step => "Click the image to place a numbered marker.",
        _ => selected is { Effect: EditorTool.Mosaic or EditorTool.Blur }
            ? "Mosaic and blur have no color or width. Drag to move, Delete to remove."
            : selected is not null ? "Drag to move. Delete removes it, Esc deselects." : ""
    };

    private void UpdateToolOptions()
    {
        var tool = Surface.Tool;
        var selected = Surface.SelectedAnnotation;
        foreach (var (mode, button) in toolButtons)
            button.IsChecked = tool == mode;
        var rules = ToolOptionSet.For(tool, selected);
        ToolOptions.IsVisible = Surface.Document is not null && rules.Any;
        ColorOptions.IsVisible = rules.Color;
        WidthOptions.IsVisible = rules.Width;
        TextOptions.IsVisible = rules.Text;
        CropOptions.IsVisible = rules.Crop;
        ToolHint.IsVisible = rules.Hint;
        ToolHint.Text = UiLanguage.Get(HintFor(tool, selected));
        var restyling = tool == EditorTool.None && selected is not null;
        syncingOptions = true;
        try
        {
            if (rules.Color)
                UpdateColorSelection(restyling ? selected!.Color : Surface.SelectedColor);
            if (rules.Width)
                SelectWidth(restyling ? (selected!.Highlighter ? selected.StrokeWidth / 4.5f : selected.StrokeWidth) : Surface.SelectedWidth);
            if (rules.Text)
            {
                LoadInlineTextFonts();
                SelectTextSize(preferences.ToolWidth(EditorTool.Text));
            }
        }
        finally
        {
            syncingOptions = false;
        }
    }
}
