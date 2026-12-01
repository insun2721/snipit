using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace SnipIt.Desktop;

// The side panel of the editor for beautify: preset cards with live thumbnails and a collapsed "Details" section.
// It only holds the chosen style; rendering and applying it is the editor's job.
internal sealed class BeautifyPanel : UserControl
{
    internal const double PanelWidth = 300;
    internal const int MaxMarginPixels = 200;

    private readonly List<Action> syncs = [];
    private readonly List<Button> presetButtons = [];
    private readonly List<Image> presetImages = [];
    private readonly List<Button> gradientChips = [];
    private readonly List<Button> solidChips = [];
    private readonly List<Button> radiusButtons = [];
    private readonly List<Button> shadowButtons = [];
    private readonly List<Button> scaleButtons = [];
    private readonly TextBlock outputText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock tiltNote = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private bool syncing;
    private int originalWidth = 1000;
    private int originalHeight = 600;

    internal BeautifyStyle Style { get; private set; }
    internal event Action<BeautifyStyle>? StyleChanged;
    internal event Action? CloseRequested;

    internal IReadOnlyList<Button> PresetButtons => presetButtons;
    internal IReadOnlyList<Image> PresetImages => presetImages;
    internal IReadOnlyList<Button> GradientChips => gradientChips;
    internal IReadOnlyList<Button> SolidChips => solidChips;
    internal IReadOnlyList<Button> RadiusButtons => radiusButtons;
    internal IReadOnlyList<Button> ShadowButtons => shadowButtons;
    internal IReadOnlyList<Button> ScaleButtons => scaleButtons;
    internal Button TransparentChip { get; }
    internal Button BlurChip { get; }
    internal Button CloseButton { get; }
    internal ToggleButton DetailsToggle { get; } = new() { Classes = { "beautifyDisclosure" }, IsChecked = false };
    internal TextBlock DetailsLabel { get; } = new() { Text = UiLanguage.Get("Details"), FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
    internal StackPanel DetailsContent { get; private set; } = null!;
    internal Slider MarginSlider { get; }
    internal TextBlock MarginValue { get; } = new();
    internal ComboBox FrameBox { get; }
    internal ComboBox TiltBox { get; }
    internal ComboBox RatioBox { get; }
    internal ToggleSwitch ReflectionSwitch { get; }
    internal string OutputSummary => outputText.Text ?? "";
    internal bool TiltNoteVisible => tiltNote.IsVisible;
    internal bool TiltAvailable => BeautifyGeometry.TiltAllowed(originalWidth, originalHeight);

    // Sizes are sized by the long side of the original capture, so the slider reads in original pixels.
    private int LongSide => Math.Max(originalWidth, originalHeight);
    private double MarginMaximum => Math.Min(MaxMarginPixels, LongSide * BeautifyStyle.MaxPadding);

    internal BeautifyPanel(BeautifyStyle style)
    {
        Style = style.Normalized();
        Width = PanelWidth;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };

        CloseButton = new Button { Classes = { "quickIcon" }, Content = UiParts.Icon("CloseIcon") };
        ToolTip.SetTip(CloseButton, UiLanguage.Get("Close beautify"));
        AutomationProperties.SetName(CloseButton, UiLanguage.Get("Close beautify"));
        CloseButton.Click += (_, _) => CloseRequested?.Invoke();
        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                UiParts.Icon("BeautifyIcon", "accent"),
                new TextBlock { Text = UiLanguage.Get("Beautify for sharing"), FontWeight = FontWeight.SemiBold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center }
            }
        };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(16, 12, 10, 4),
            Children = { title, CloseButton } };
        Grid.SetColumn(CloseButton, 1);
        root.Children.Add(header);

        var presets = new UniformGrid { Columns = 2 };
        for (var index = 0; index < BeautifyStyle.Presets.Length; index++)
            presets.Children.Add(CreatePreset(index));

        MarginSlider = new Slider { Minimum = 0, Maximum = MaxMarginPixels, SmallChange = 1, LargeChange = 10, Classes = { "beautifySlider" } };
        AutomationProperties.SetName(MarginSlider, UiLanguage.Get("Margin"));
        MarginSlider.ValueChanged += (_, e) =>
        {
            if (syncing)
                return;
            Apply(Style with { Padding = Math.Round(e.NewValue) / LongSide });
        };
        FrameBox = Combo("Window frame", [("None", BeautifyFrame.None), ("macOS light", BeautifyFrame.MacLight), ("macOS dark", BeautifyFrame.MacDark),
            ("Browser light", BeautifyFrame.BrowserLight), ("Browser dark", BeautifyFrame.BrowserDark), ("Windows 11", BeautifyFrame.Windows11)],
            style => style.Frame, (style, value) => style with { Frame = value });
        TiltBox = Combo("3D view", [("None", BeautifyTilt.None), ("Tilt left", BeautifyTilt.Left), ("Tilt right", BeautifyTilt.Right),
            ("From above", BeautifyTilt.Top), ("Isometric", BeautifyTilt.Isometric)],
            style => style.Tilt, (style, value) => style with { Tilt = value });
        RatioBox = Combo("Output ratio", [("Automatic", BeautifyRatio.Auto), ("16:9", BeautifyRatio.Wide), ("4:3", BeautifyRatio.Standard),
            ("1:1", BeautifyRatio.Square), ("4:5", BeautifyRatio.Portrait)],
            style => style.Ratio, (style, value) => style with { Ratio = value });
        ReflectionSwitch = new ToggleSwitch { OnContent = UiLanguage.Get("On"), OffContent = UiLanguage.Get("Off") };
        AutomationProperties.SetName(ReflectionSwitch, UiLanguage.Get("Reflection"));
        ReflectionSwitch.IsCheckedChanged += (_, _) =>
        {
            if (!syncing)
                Apply(Style with { Reflection = ReflectionSwitch.IsChecked == true });
        };
        TransparentChip = new Button { Classes = { "beautifyChip" } };
        BlurChip = new Button { Classes = { "beautifyChip" } };

        var details = new StackPanel { Spacing = 14, Margin = new Thickness(0, 6, 0, 0) };
        details.Children.Add(Section("Background", BackgroundChips()));
        details.Children.Add(Section("Margin", new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            Children = { MarginSlider, MarginValue.Themed(TextBlock.ForegroundProperty, "MutedBrush") }
        }));
        Grid.SetColumn(MarginValue, 1);
        MarginValue.VerticalAlignment = VerticalAlignment.Center;
        MarginValue.MinWidth = 44;
        MarginValue.TextAlignment = TextAlignment.Right;
        details.Children.Add(Section("Corners", Segment(BeautifyStyle.Radii.Select(radius => (radius.ToString(), radius)).ToArray(),
            style => style.Radius, (style, value) => style with { Radius = value }, radiusButtons)));
        details.Children.Add(Section("Shadow", Segment([("None", BeautifyShadow.None), ("Soft", BeautifyShadow.Soft), ("Medium", BeautifyShadow.Medium),
            ("Strong", BeautifyShadow.Strong)], style => style.Shadow, (style, value) => style with { Shadow = value }, shadowButtons)));
        details.Children.Add(Section("Window frame", FrameBox));
        tiltNote.Text = UiLanguage.Get("3D needs a capture of at least 200 px.");
        tiltNote.Classes.Add("hint");
        details.Children.Add(Section("3D view", new StackPanel { Spacing = 6, Children = { TiltBox, tiltNote } }));
        details.Children.Add(Section("Reflection", ReflectionSwitch));
        details.Children.Add(Section("Output ratio", RatioBox));
        details.Children.Add(Section("Scale", Segment([("1×", 1), ("2×", 2)], style => style.Scale, (style, value) => style with { Scale = value }, scaleButtons)));

        var chevron = UiParts.Icon("ChevronIcon", "fit", "chevron");
        chevron.Width = chevron.Height = 10;
        var disclosure = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { DetailsLabel, chevron } };
        Grid.SetColumn(chevron, 1);
        DetailsToggle.Content = disclosure;
        AutomationProperties.SetName(DetailsToggle, DetailsLabel.Text);
        DetailsContent = details;
        details.IsVisible = false;
        DetailsToggle.IsCheckedChanged += (_, _) => details.IsVisible = DetailsToggle.IsChecked == true;
        var label = new TextBlock { Text = UiLanguage.Get("Presets"), FontWeight = FontWeight.SemiBold };
        outputText.Classes.Add("hint");
        var body = new StackPanel { Spacing = 10, Margin = new Thickness(16, 6, 16, 16), Children = { label, presets, DetailsToggle, details, outputText } };
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        Content = new Border { Classes = { "beautifyPanel" }, Child = root };
        SyncAll();
    }

    // Moves the panel to a new capture: the margin slider reads in its pixels, and 3D needs a big enough picture.
    internal void SetImageSize(int width, int height)
    {
        originalWidth = Math.Max(1, width);
        originalHeight = Math.Max(1, height);
        SyncAll();
    }

    internal void SetStyle(BeautifyStyle style)
    {
        Style = style.Normalized();
        SyncAll();
    }

    internal void SetOutput(BeautifyPlan? plan, BeautifyStyle style)
    {
        if (plan is null)
        {
            outputText.Text = UiLanguage.Get("Preparing…");
            return;
        }
        var text = string.Format(UiLanguage.Get("Output {0} × {1} px"), plan.Width, plan.Height);
        if (plan.ScaleReduced)
            text += "\n" + string.Format(UiLanguage.Get("Output is limited to 8192 px, so the scale was lowered to {0}×."), plan.Scale.ToString("0.0#"));
        outputText.Text = text;
    }

    internal void SetThumbnail(int index, Bitmap? bitmap)
    {
        if (index < 0 || index >= presetImages.Count)
            return;
        presetImages[index].Source = bitmap;
    }

    internal void ClearThumbnails()
    {
        foreach (var image in presetImages)
            image.Source = null;
    }

    private void Apply(BeautifyStyle style)
    {
        style = style.Normalized();
        if (style == Style)
            return;
        Style = style;
        SyncAll();
        StyleChanged?.Invoke(style);
    }

    private void SyncAll()
    {
        syncing = true;
        try
        {
            foreach (var sync in syncs)
                sync();
            var longSide = LongSide;
            MarginSlider.Maximum = Math.Max(1, MarginMaximum);
            MarginSlider.Value = Math.Clamp(Math.Round(Style.Padding * longSide), 0, MarginSlider.Maximum);
            MarginValue.Text = $"{(int)MarginSlider.Value} px";
            ReflectionSwitch.IsChecked = Style.Reflection;
            var tilted = Style.Tilt != BeautifyTilt.None && TiltAvailable;
            ReflectionSwitch.IsEnabled = tilted;
            TiltBox.IsEnabled = TiltAvailable;
            tiltNote.IsVisible = !TiltAvailable;
            for (var index = 0; index < presetButtons.Count; index++)
            {
                var preset = BeautifyStyle.Presets[index];
                presetButtons[index].IsEnabled = TiltAvailable || preset.Style.Tilt == BeautifyTilt.None;
                presetButtons[index].Classes.Set("current", presetButtons[index].IsEnabled && Style.SameLook(preset.Style));
            }
            for (var index = 0; index < gradientChips.Count; index++)
                gradientChips[index].Classes.Set("current", Style.Background == BeautifyBackground.Gradient && Style.Gradient == index);
            for (var index = 0; index < solidChips.Count; index++)
                solidChips[index].Classes.Set("current", Style.Background == BeautifyBackground.Solid && Style.Solid == index);
            TransparentChip.Classes.Set("current", Style.Background == BeautifyBackground.Transparent);
            BlurChip.Classes.Set("current", Style.Background == BeautifyBackground.Blur);
        }
        finally
        {
            syncing = false;
        }
    }

    private Button CreatePreset(int index)
    {
        var preset = BeautifyStyle.Presets[index];
        var image = new Image { Stretch = Stretch.Uniform };
        presetImages.Add(image);
        var thumb = new Border { Classes = { "beautifyThumb" }, Height = 78, Child = image };
        var label = new TextBlock { Text = UiLanguage.Get(preset.Label), FontSize = 12, FontWeight = FontWeight.Medium,
            HorizontalAlignment = HorizontalAlignment.Center };
        var button = new Button { Classes = { "beautifyPreset" }, Margin = new Thickness(0, 0, index % 2 == 0 ? 8 : 0, 8),
            Content = new StackPanel { Spacing = 5, Children = { thumb, label } } };
        ToolTip.SetTip(button, UiLanguage.Get(preset.Label));
        AutomationProperties.SetName(button, UiLanguage.Get(preset.Label));
        button.Click += (_, _) =>
        {
            if (button.IsEnabled)
                Apply(Style.WithPreset(preset.Style));
        };
        presetButtons.Add(button);
        return button;
    }

    private static Color Swatch(uint argb) => Color.FromUInt32(argb);

    private Control BackgroundChips()
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 4, LineSpacing = 4 };
        for (var index = 0; index < BeautifyStyle.GradientCount; index++)
        {
            var colors = BeautifyRenderer.Gradients[index];
            var fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = [new GradientStop(Swatch(colors[0]), 0), new GradientStop(Swatch(colors[1]), 1)]
            };
            var chip = Chip(new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = fill },
                string.Format(UiLanguage.Get("Gradient {0}"), index + 1));
            var gradient = index;
            chip.Click += (_, _) => Apply(Style with { Background = BeautifyBackground.Gradient, Gradient = gradient });
            gradientChips.Add(chip);
            panel.Children.Add(chip);
        }
        for (var index = 0; index < BeautifyStyle.SolidCount; index++)
        {
            var swatch = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Swatch(BeautifyRenderer.Solids[index])), BorderThickness = new Thickness(1) }
                .Themed(Border.BorderBrushProperty, "ControlBorderBrush");
            var chip = Chip(swatch, string.Format(UiLanguage.Get("Color {0}"), index + 1));
            var solid = index;
            chip.Click += (_, _) => Apply(Style with { Background = BeautifyBackground.Solid, Solid = solid });
            solidChips.Add(chip);
            panel.Children.Add(chip);
        }
        Fill(TransparentChip, new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.5),
            Child = new Avalonia.Controls.Shapes.Path { Stretch = Stretch.Fill, StrokeThickness = 1.5, Data = Geometry.Parse("M 0,1 L 1,0") }
                .Themed(Avalonia.Controls.Shapes.Shape.StrokeProperty, "IconStrokeBrush") }
            .Themed(Border.BorderBrushProperty, "IconStrokeBrush"), UiLanguage.Get("Transparent"));
        TransparentChip.Click += (_, _) => Apply(Style with { Background = BeautifyBackground.Transparent });
        panel.Children.Add(TransparentChip);
        Fill(BlurChip, UiParts.Icon("BlurIcon"), UiLanguage.Get("Blurred capture"));
        BlurChip.Click += (_, _) => Apply(Style with { Background = BeautifyBackground.Blur });
        panel.Children.Add(BlurChip);
        return panel;
    }

    private static Button Chip(Control content, string name)
    {
        var chip = new Button { Classes = { "beautifyChip" } };
        Fill(chip, content, name);
        return chip;
    }

    private static void Fill(Button chip, Control content, string name)
    {
        chip.Content = content;
        ToolTip.SetTip(chip, name);
        AutomationProperties.SetName(chip, name);
    }

    private Control Section(string name, Control content)
    {
        var label = new TextBlock { Text = UiLanguage.Get(name), FontSize = 12 };
        label.Classes.Add("muted");
        return new StackPanel { Spacing = 6, Children = { label, content } };
    }

    private Control Segment<T>((string Label, T Value)[] items, Func<BeautifyStyle, T> get, Func<BeautifyStyle, T, BeautifyStyle> set, List<Button> buttons)
    {
        var grid = new UniformGrid { Rows = 1 };
        foreach (var (text, value) in items)
        {
            var button = new Button { Classes = { "beautifyOption" }, Content = UiLanguage.Get(text), Margin = new Thickness(0, 0, 4, 0) };
            AutomationProperties.SetName(button, UiLanguage.Get(text));
            button.Click += (_, _) => Apply(set(Style, value));
            buttons.Add(button);
            grid.Children.Add(button);
        }
        syncs.Add(() =>
        {
            for (var index = 0; index < items.Length; index++)
                buttons[index].Classes.Set("current", EqualityComparer<T>.Default.Equals(items[index].Value, get(Style)));
        });
        return grid;
    }

    private ComboBox Combo<T>(string name, (string Label, T Value)[] items, Func<BeautifyStyle, T> get, Func<BeautifyStyle, T, BeautifyStyle> set)
    {
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 32 };
        foreach (var (text, value) in items)
            box.Items.Add(new ComboBoxItem { Content = UiLanguage.Get(text), Tag = value });
        AutomationProperties.SetName(box, UiLanguage.Get(name));
        box.SelectionChanged += (_, _) =>
        {
            if (!syncing && box.SelectedItem is ComboBoxItem { Tag: T value })
                Apply(set(Style, value));
        };
        syncs.Add(() =>
        {
            for (var index = 0; index < items.Length; index++)
                if (EqualityComparer<T>.Default.Equals(items[index].Value, get(Style)))
                    box.SelectedIndex = index;
        });
        return box;
    }
}
