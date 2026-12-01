using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using SkiaSharp;
using SnipIt.Desktop;
using DrawingPointF = System.Drawing.PointF;

namespace SnipIt.Avalonia.Tests;

// Builds the real EditorWindow in a headless window and drives it like a user: the new shell (top bar, floating toolbar,
// options bar, film strip, home screen) and the behaviour attached to it.
internal static class ShellTests
{
    internal static string SettingsFile => Path.Combine(DesktopPreferences.Storage, "settings.json");

    // Existing shell tests drive the editor after a capture; the quick card has its own tests.
    internal const string ShellJson = """{"CheckUpdates":false,"AfterCapture":1}""";

    internal sealed class Shell : IDisposable
    {
        internal EditorWindow Window { get; }
        internal EditorSurface Surface => Window.Surface;
        internal List<byte[]> Clipboard { get; } = [];

        internal Shell(bool image = false, ShellPlatform? platform = null, string? json = null, Action? beforeOpen = null)
        {
            Directory.CreateDirectory(DesktopPreferences.Storage);
            File.WriteAllText(SettingsFile, json ?? ShellJson);
            beforeOpen?.Invoke();
            Window = new EditorWindow(null, platform);
            Window.ClipboardWriter = bytes =>
            {
                lock (Clipboard)
                    Clipboard.Add(bytes);
                return Task.CompletedTask;
            };
            Window.Show();
            if (image)
                Window.ShowImage(TestImages.Png(640, 400, new SKColor(120, 160, 200)));
            Pump();
        }

        internal void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            Window.UpdateLayout();
        }

        internal void Key(Key key)
        {
            Window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            Pump();
        }

        // Window position of a point in image pixels (the image is fit to the window).
        internal Point ViewOf(float x, float y)
        {
            var layout = Surface.GetTextLayout(new DrawingPointF(x, y))!.Value.Position;
            return Surface.TranslatePoint(layout, Window)!.Value;
        }

        internal void Click(float x, float y)
        {
            var point = ViewOf(x, y);
            Window.MouseDown(point, MouseButton.Left);
            Window.MouseUp(point, MouseButton.Left);
            Pump();
        }

        internal void Press(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }

        public void Dispose()
        {
            Window.Close();
            Dispatcher.UIThread.RunJobs();
            File.Delete(SettingsFile);
        }
    }

    // The test thread is the UI thread, so continuations of awaits only run while the dispatcher is pumped.
    internal static void Pause(int milliseconds)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    internal static bool WaitUntil(Func<bool> condition, int milliseconds = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                return false;
            Pause(10);
        }
        return true;
    }

    internal static void Run()
    {
        ToolbarLayout();
        ToolbarTips();
        HomeAndCanvas();
        PlatformModes();
        TopBar();
        OptionsBarRules();
        OptionsBarForSelection();
        ToolMemory();
        CustomColor();
        FilmstripToggle();
        FilmstripEntries();
        AutoCopyBehaviour();
        AutoCopyLifetime();
        AutoCopyAndClipboardGate();
        AutoCopyAndCapture();
        CaptureModeMemory();
        CropAutoCopy();
        DropRules();
        SettingsAdditions();
        WindowStateRetry();
        SettingsUpdateButton();
        MacNotation();
    }

    private static string[] Names(IEnumerable<Button> buttons) => buttons.Select(button => AutomationProperties.GetName(button) ?? "").ToArray();

    private static Annotation Frame() =>
        Annotation.Create(EditorTool.Rectangle, [new DrawingPointF(100, 100), new DrawingPointF(300, 200)], Colors.Red, 4, false)!;

    private static void ToolbarLayout()
    {
        using var shell = new Shell(image: true);
        var buttons = shell.Window.ToolbarButtons;
        Check.Equal(14, buttons.Count, "Toolbar: 12 tools plus undo and redo");
        Check.That(Names(buttons).SequenceEqual(["Select", "Crop", "Arrow", "Rectangle", "Ellipse", "Line", "Pen", "Text", "Number",
            "Highlighter", "Mosaic", "Blur", "Undo", "Redo"]), "Toolbar: order is select, crop | shapes | mosaic, blur | undo, redo");
        Check.That(buttons.Take(12).All(button => button is ToggleButton) && buttons[12] is not ToggleButton && buttons[13] is not ToggleButton,
            "Toolbar: tools are toggle buttons, undo and redo plain buttons");
        Check.That(buttons.All(button => button.Content is global::Avalonia.Controls.Shapes.Path), "Toolbar: every button shows only an icon");
        Check.That(shell.Window.ToolbarPanel.Children.OfType<Border>().Count(border => border.Classes.Contains("vsep")) == 3,
            "Toolbar: three separators between the four groups");
        Check.That(shell.Window.ToolButton(EditorTool.None).IsChecked == true && shell.Window.ToolButton(EditorTool.Arrow).IsChecked != true,
            "Toolbar: the select tool is active at first");

        var bar = shell.Window.Toolbar;
        Check.That(bar.IsVisible && bar.Bounds.Width > 400 && bar.Bounds.Height < 60, "Toolbar: one row at the default window size");
        var center = bar.TranslatePoint(new Point(bar.Bounds.Width / 2, 0), shell.Window)!.Value.X;
        Check.That(Math.Abs(center - shell.Window.ClientSize.Width / 2) < 2, "Toolbar: centered above the canvas");

        shell.Window.Width = 760;
        shell.Pump();
        Check.That(bar.Bounds.Right <= shell.Window.ClientSize.Width && bar.Bounds.Left >= 0, "Toolbar: not clipped at 760 px");
        shell.Window.Width = 1100;
    }

    private static void ToolbarTips()
    {
        using (var shell = new Shell(image: true))
        {
            var tips = shell.Window.ToolbarButtons.Select(shell.Window.ToolTipOf).ToArray();
            Check.That(tips.SequenceEqual(["Select (V)", "Crop (C)", "Arrow (A)", "Rectangle (R)", "Ellipse (E)", "Line (L)", "Pen (P)", "Text (T)",
                "Number (N)", "Highlighter (H)", "Mosaic (M)", "Blur (B)", "Undo (Ctrl+Z)", "Redo (Ctrl+Y)"]),
                "Toolbar tips: name and the default key of every tool");

            shell.Window.Preferences.ToolKeys[EditorTool.Rectangle] = Key.K;
            shell.Window.Preferences.ToolKeys[EditorTool.Blur] = Key.None;
            shell.Window.RefreshToolbarTips();
            Check.Equal("Rectangle (K)", shell.Window.ToolTipOf(shell.Window.ToolButton(EditorTool.Rectangle)), "Toolbar tips: a changed key shows in the tooltip");
            Check.Equal("Blur", shell.Window.ToolTipOf(shell.Window.ToolButton(EditorTool.Blur)), "Toolbar tips: a tool without a key shows only its name");
        }

        using (var shell = new Shell(image: true, json: """{"CheckUpdates":false,"ToolKeys":{"Arrow":""" + (int)Key.Q + "}}"))
            Check.Equal("Arrow (Q)", shell.Window.ToolTipOf(shell.Window.ToolButton(EditorTool.Arrow)), "Toolbar tips: keys from settings.json are used at startup");

        using (var shell = new Shell(image: true, platform: new ShellPlatform(false, true)))
        {
            var undo = shell.Window.ToolbarButtons[^2];
            var redo = shell.Window.ToolbarButtons[^1];
            Check.That(shell.Window.ToolTipOf(undo) == "Undo (⌘Z)" && shell.Window.ToolTipOf(redo) == "Redo (⌘⇧Z)", "Toolbar tips: macOS shows ⌘ shortcuts");
        }

        using (var shell = new Shell(image: true, json: """{"CheckUpdates":false,"KoreanInterface":true}"""))
        {
            Check.Equal("사각형 (R)", shell.Window.ToolTipOf(shell.Window.ToolButton(EditorTool.Rectangle)), "Toolbar tips: translated names keep the key");
            Check.Equal("번호 (N)", shell.Window.ToolTipOf(shell.Window.ToolButton(EditorTool.Step)), "Toolbar tips: the number tool is translated");
        }
        UiLanguage.Korean = false;
    }

    private static void HomeAndCanvas()
    {
        using var shell = new Shell();
        var window = shell.Window;
        Check.That(window.Home.IsVisible && !window.EditBars.IsVisible && !window.Strip.IsVisible && !window.ZoomBar.IsVisible,
            "Home: without a document the home screen shows and the editing bars and film strip are hidden");
        Check.That(string.IsNullOrEmpty(window.DocumentTitle.Text) && string.IsNullOrEmpty(window.DimensionsText.Text) && !window.TitleBlock.IsVisible,
            "Home: no document title or size");
        Check.That(!window.CopyButton.IsEnabled && !window.SaveButton.IsEnabled && window.CaptureButton.IsEnabled,
            "Home: copy and save are off, capture is on");
        Check.Equal(5, window.Home.ModeCardCount, "Home: one card per capture mode on Windows");

        window.ShowImage(TestImages.Png(640, 400, new SKColor(10, 80, 160)));
        shell.Pump();
        Check.That(!window.Home.IsVisible && window.EditBars.IsVisible && window.Strip.IsVisible && window.ZoomBar.IsVisible && window.TitleBlock.IsVisible,
            "Canvas: with a document the home screen is replaced by the canvas, toolbar and film strip");
        Check.That(window.DocumentTitle.Text == "Untitled" && window.DimensionsText.Text == "640 × 400",
            "Canvas: title Untitled and the size as W × H");
        Check.That(window.CopyButton.IsEnabled && window.SaveButton.IsEnabled, "Canvas: copy and save are on");

        window.Surface.SetTool(EditorTool.Crop);
        shell.Pump();
        Check.That(window.DimensionsText.Text == "640 × 400", "Canvas: the size follows the crop area");
    }

    private static void PlatformModes()
    {
        using (var shell = new Shell(platform: new ShellPlatform(true, false)))
        {
            Check.That(shell.Window.ModeSegment.IsVisible && shell.Window.VisibleCaptureModes.SequenceEqual(
                [CaptureMode.Region, CaptureMode.Desktop, CaptureMode.Window, CaptureMode.Scrolling, CaptureMode.Gif]),
                "Modes: Windows shows area, screen, window, scroll and GIF in the segment");
            Check.Equal(5, shell.Window.Home.ModeCardCount, "Modes: Windows home shows five cards");
        }
        foreach (var (name, platform) in new[] { ("macOS", new ShellPlatform(false, true)), ("Linux", new ShellPlatform(false, false)) })
        {
            using var shell = new Shell(platform: platform);
            Check.That(!shell.Window.ModeSegment.IsVisible && shell.Window.VisibleCaptureModes.Count == 0,
                $"Modes: {name} has no mode segment, only the capture button (area)");
            Check.That(shell.Window.Home.ModeCardCount == 1 && shell.Window.LastCaptureMode == CaptureMode.Region,
                $"Modes: {name} home offers only the area card");
        }
        using (var shell = new Shell(platform: new ShellPlatform(false, true), json: """{"CheckUpdates":false,"LastCaptureMode":""" + (int)CaptureMode.Gif + "}"))
            Check.Equal(CaptureMode.Region, shell.Window.LastCaptureMode, "Modes: a stored mode that this system lacks falls back to area");
        Check.That(ShellPlatform.Current.Windows == OperatingSystem.IsWindows(), "Modes: the default platform is the running system");
    }

    private static void TopBar()
    {
        using var shell = new Shell(image: true, json: """{"CheckUpdates":false,"LastCaptureMode":""" + (int)CaptureMode.Desktop + "}");
        var window = shell.Window;
        Check.Equal(CaptureMode.Desktop, window.LastCaptureMode, "Top bar: the capture button uses the last mode");
        Check.That(window.ToolTipOf(window.CaptureButton)?.StartsWith("Capture: Full screen") == true,
            "Top bar: the capture button's tooltip names the mode it will use");

        var share = ((MenuFlyout)window.ShareButton.Flyout!).Items.OfType<MenuItem>().Select(item => item.Header as string).ToArray();
        Check.That(share.SequenceEqual(["Save as…", "Open save folder", "Recognize text (OCR)", "Pin to screen", "Paste image", "Open image"]),
            "Top bar: the share menu offers save as, open folder, OCR, pin, paste and open");
        var all = window.GetVisualDescendants().OfType<Control>().ToArray();
        Check.That(!all.Any(control => AutomationProperties.GetName(control) == "More actions") &&
            !all.OfType<MenuItem>().Any(item => item.Header as string is "Capture history" or "Fit image to window" or "Settings"),
            "Top bar: the ⋯ menu is gone");
        Check.That(!window.UpdateButton.IsVisible, "Top bar: no update pill without an update");
        Check.That(window.ClipboardStatus == ClipboardState.Hidden && !window.ClipboardChip.IsVisible, "Top bar: no clipboard status without edits");
        Check.That(AutomationProperties.GetName(window.SettingsButton) == "Settings", "Top bar: the gear opens the settings");

        foreach (var (width, tight) in new[] { (1300, false), (1000, false), (760, true) })
        {
            window.Width = width;
            shell.Pump();
            var segmentRight = window.ModeSegment.TranslatePoint(new Point(window.ModeSegment.Bounds.Width, 0), window)!.Value.X;
            var rightEdge = window.CopyButton.TranslatePoint(new Point(0, 0), window)!.Value.X;
            Check.That(segmentRight < rightEdge, $"Top bar: left and right groups do not overlap at {width} px");
            var gear = window.SettingsButton.TranslatePoint(new Point(window.SettingsButton.Bounds.Width, 0), window)!.Value.X;
            Check.That(gear <= window.ClientSize.Width, $"Top bar: the gear stays inside the window at {width} px" + (tight ? " (tight)" : ""));
        }
        window.Width = 1100;
    }

    private static void OptionsBarRules()
    {
        var rules = new (EditorTool Tool, bool Color, bool Width, bool Text, bool Crop, bool Bar)[]
        {
            (EditorTool.None, false, false, false, false, false),
            (EditorTool.Crop, false, false, false, true, true),
            (EditorTool.Arrow, true, true, false, false, true), (EditorTool.Rectangle, true, true, false, false, true),
            (EditorTool.Ellipse, true, true, false, false, true), (EditorTool.Line, true, true, false, false, true),
            (EditorTool.Pencil, true, true, false, false, true), (EditorTool.Step, true, true, false, false, true),
            (EditorTool.Text, true, false, true, false, true), (EditorTool.Highlight, false, true, false, false, true),
            (EditorTool.Mosaic, false, false, false, false, true), (EditorTool.Blur, false, false, false, false, true)
        };
        foreach (var (tool, color, width, text, crop, bar) in rules)
        {
            var set = ToolOptionSet.For(tool, null);
            Check.That(set.Color == color && set.Width == width && set.Text == text && set.Crop == crop && set.Any == bar,
                $"Options rules: {tool} shows the expected options");
        }

        using var shell = new Shell(image: true);
        var window = shell.Window;
        Check.That(!window.OptionsBarVisible, "Options bar: hidden for the select tool without a selection");
        foreach (var (tool, color, width, text, crop, bar) in rules.Skip(1))
        {
            window.ToolButton(tool).IsChecked = true;
            shell.Press(window.ToolButton(tool));
            var shown = window.OptionsBarVisible && window.ColorOptionsVisible == color && window.WidthOptionsVisible == width &&
                window.TextOptionsVisible == text && window.CropOptionsVisible == crop;
            Check.That(shown && window.OptionsBarVisible == bar, $"Options bar: {tool} shows color={color} width={width} text={text} crop={crop}");
            Check.That(window.ToolButton(tool).IsChecked == true && shell.Surface.Tool == tool, $"Options bar: {tool} is the active tool");
        }
        Check.That(window.ToolHint.IsVisible && window.ToolHint.Text == "Drag a rectangle to blur it.", "Options bar: a short hint accompanies the tool");

        shell.Key(Key.Escape);
        Check.That(shell.Surface.Tool == EditorTool.None && !window.OptionsBarVisible && window.ToolButton(EditorTool.None).IsChecked == true,
            "Options bar: Esc returns to the select tool and hides the bar");
        shell.Key(Key.C);
        Check.That(shell.Surface.Tool == EditorTool.Crop && window.CropOptionsVisible, "Options bar: the C key opens crop with its apply and cancel buttons");
        shell.Press(window.CancelCropButton);
        Check.That(shell.Surface.Tool == EditorTool.None && !window.OptionsBarVisible, "Options bar: Cancel leaves crop");
        shell.Key(Key.V);
        Check.That(shell.Surface.Tool == EditorTool.None, "Options bar: V selects the select tool");
    }

    private static void OptionsBarForSelection()
    {
        using var shell = new Shell(image: true);
        var window = shell.Window;
        var document = shell.Surface.Document!;
        document.Add(Frame());
        document.Add(Annotation.Create(EditorTool.Mosaic, [new DrawingPointF(350, 50), new DrawingPointF(450, 120)], Colors.White, 2, false)!);
        document.Add(new Annotation([new DrawingPointF(100, 300)], Colors.Red, StrokeWidth: 24, Effect: EditorTool.Text, Text: "Hello"));
        document.Add(Annotation.Create(EditorTool.Highlight, [new DrawingPointF(400, 250), new DrawingPointF(560, 250)], Colors.Red, 4, false)!);
        shell.Surface.SetTool(EditorTool.None);
        shell.Pump();

        shell.Click(100, 150);
        Check.That(shell.Surface.SelectedIndex == 0 && window.OptionsBarVisible && window.ColorOptionsVisible && window.WidthOptionsVisible &&
            !window.TextOptionsVisible && !window.CropOptionsVisible, "Selection options: a rectangle shows color and width");
        Check.That(window.ToolHint.Text == "Drag to move. Delete removes it, Esc deselects.", "Selection options: a move and delete hint");

        // Color change through the swatches restyles the selected annotation as one undo step.
        var blue = window.ColorPalette.Children.OfType<ToggleButton>().ElementAt(1);
        shell.Press(blue);
        var changed = document.Marks[0];
        Check.That(changed.Color == AnnotationPalette.Swatches[1].Value && shell.Surface.SelectedIndex == 0 && document.CanUndo,
            "Selection options: choosing a color applies it to the selected annotation");
        Check.That(window.ColorPalette.Children.OfType<ToggleButton>().ElementAt(1).IsChecked == true &&
            window.ColorPalette.Children.OfType<ToggleButton>().ElementAt(0).IsChecked != true, "Selection options: the swatch shows the new color");
        Check.That(window.Preferences.ToolColors.Count == 0, "Selection options: restyling a selection is not remembered as a tool color");

        window.StrokeWidthPicker.SelectedItem = new StrokeWidthOption(12);
        shell.Pump();
        Check.That(document.Marks[0].StrokeWidth == 12 && document.Marks[0].Color == AnnotationPalette.Swatches[1].Value && shell.Surface.SelectedIndex == 0,
            "Selection options: choosing a width applies it to the selected annotation");
        Check.That(window.Preferences.ToolWidths.Count == 0, "Selection options: the width is not remembered as a tool width either");
        Check.That(shell.Surface.StepHistory(redo: false) && shell.Surface.StepHistory(redo: false) && document.Marks[0].StrokeWidth == 4 &&
            document.Marks[0].Color == Colors.Red, "Selection options: both changes undo");

        shell.Click(400, 85);
        Check.That(shell.Surface.SelectedIndex == 1 && window.OptionsBarVisible && !window.ColorOptionsVisible && !window.WidthOptionsVisible,
            "Selection options: a mosaic shows only its hint");
        Check.That(window.ToolHint.Text!.StartsWith("Mosaic and blur have no color"), "Selection options: the mosaic hint explains why");

        var layout = AnnotationGeometry.TextBounds(document.Marks[2]);
        shell.Click(layout.X + layout.Width / 2, layout.Y + layout.Height / 2);
        Check.That(shell.Surface.SelectedIndex == 2 && window.ColorOptionsVisible && !window.WidthOptionsVisible,
            "Selection options: text shows color only");
        var before = document.Marks[2];
        shell.Press(window.ColorPalette.Children.OfType<ToggleButton>().ElementAt(2));
        Check.That(document.Marks[2].Color == AnnotationPalette.Swatches[2].Value && document.Marks[2].StrokeWidth == before.StrokeWidth &&
            document.Marks[2].Text == "Hello", "Selection options: choosing a color recolors the selected text and keeps its size");

        shell.Click(480, 250);
        Check.That(shell.Surface.SelectedIndex == 3 && !window.ColorOptionsVisible && window.WidthOptionsVisible,
            "Selection options: the highlighter shows width only");
        var yellow = document.Marks[3].Color;
        window.StrokeWidthPicker.SelectedItem = new StrokeWidthOption(6);
        shell.Pump();
        Check.That(document.Marks[3].StrokeWidth == 27 && document.Marks[3].Color == yellow, "Selection options: the highlighter scales its width and keeps its color");

        shell.Key(Key.Escape);
        Check.That(shell.Surface.SelectedIndex == -1 && !window.OptionsBarVisible, "Selection options: deselecting hides the bar again");
    }

    private static void ToolMemory()
    {
        string stored;
        using (var shell = new Shell(image: true))
        {
            var window = shell.Window;
            IEnumerable<ToggleButton> Swatches() => window.ColorPalette.Children.OfType<ToggleButton>();

            shell.Key(Key.R);
            shell.Press(Swatches().ElementAt(1));
            window.StrokeWidthPicker.SelectedItem = new StrokeWidthOption(12);
            shell.Pump();
            Check.That(shell.Surface.SelectedColor == AnnotationPalette.Swatches[1].Value && shell.Surface.SelectedWidth == 12,
                "Tool memory: the rectangle takes the chosen color and width");

            shell.Key(Key.A);
            Check.That(shell.Surface.SelectedColor == AnnotationPalette.Default && shell.Surface.SelectedWidth == 4 && Swatches().First().IsChecked == true,
                "Tool memory: the arrow keeps its own default color and width");
            shell.Press(Swatches().ElementAt(2));
            window.StrokeWidthPicker.SelectedItem = new StrokeWidthOption(8);
            shell.Pump();

            shell.Key(Key.R);
            Check.That(shell.Surface.SelectedColor == AnnotationPalette.Swatches[1].Value && shell.Surface.SelectedWidth == 12 &&
                Swatches().ElementAt(1).IsChecked == true && ((StrokeWidthOption)window.StrokeWidthPicker.SelectedItem!).Pixels == 12,
                "Tool memory: back on the rectangle its color and width are restored in the model and the options bar");
            shell.Key(Key.A);
            Check.That(shell.Surface.SelectedColor == AnnotationPalette.Swatches[2].Value && shell.Surface.SelectedWidth == 8,
                "Tool memory: and the arrow keeps what it was given");

            shell.Key(Key.H);
            Check.That(shell.Surface.SelectedWidth == 4 && !window.ColorOptionsVisible, "Tool memory: the highlighter has its own width and no color");
            shell.Key(Key.T);
            Check.That(window.TextOptionsVisible && window.TextSizePicker.SelectedItem is 28, "Tool memory: text starts at size 28");
            window.TextSizePicker.SelectedItem = 48;
            shell.Press(Swatches().ElementAt(4));
            shell.Key(Key.V);
            shell.Key(Key.T);
            Check.That(window.TextSizePicker.SelectedItem is 48 && shell.Surface.SelectedColor == AnnotationPalette.Swatches[4].Value,
                "Tool memory: text keeps its size and color");
            stored = File.ReadAllText(SettingsFile);
        }

        var loaded = JsonSerializer.Deserialize<DesktopPreferences>(stored)!;
        Check.That(loaded.ToolColor(EditorTool.Rectangle) == AnnotationPalette.Swatches[1].Value && loaded.ToolWidth(EditorTool.Rectangle) == 12 &&
            loaded.ToolColor(EditorTool.Arrow) == AnnotationPalette.Swatches[2].Value && loaded.ToolWidth(EditorTool.Arrow) == 8 &&
            loaded.ToolWidth(EditorTool.Text) == 48 && loaded.ToolColor(EditorTool.Text) == AnnotationPalette.Swatches[4].Value,
            "Tool memory: the choices are saved in settings.json");

        // A fresh window picks them up.
        using var again = new Shell(image: true, json: stored);
        again.Key(Key.R);
        Check.That(again.Surface.SelectedColor == AnnotationPalette.Swatches[1].Value && again.Surface.SelectedWidth == 12,
            "Tool memory: a new window starts with the remembered rectangle style");
    }

    private static void CustomColor()
    {
        using var shell = new Shell(image: true);
        var window = shell.Window;
        shell.Key(Key.L);
        var flyout = (Flyout)window.CustomColorButton.Flyout!;
        var panel = (StackPanel)flyout.Content!;
        var input = panel.Children.OfType<TextBox>().Single();
        var error = panel.Children.OfType<TextBlock>().Last();
        var apply = panel.Children.OfType<Button>().Single();

        input.Text = "not a color";
        shell.Pump();
        shell.Press(apply);
        Check.That(error.IsVisible && input.Classes.Contains("invalid") && shell.Surface.SelectedColor == AnnotationPalette.Default,
            "Custom color: an invalid value marks the field and shows an error, and changes nothing");
        Check.Equal("Enter a HEX color such as #RRGGBB.", error.Text!, "Custom color: the error says what is expected");
        input.Text = "#12";
        shell.Pump();
        shell.Press(apply);
        Check.That(error.IsVisible && shell.Surface.SelectedColor == AnnotationPalette.Default, "Custom color: a too short value is rejected");
        input.Text = "#00A0FF";
        shell.Pump();
        Check.That(!error.IsVisible && !input.Classes.Contains("invalid"), "Custom color: typing again clears the error");
        shell.Press(apply);
        var expected = Color.FromRgb(0, 160, 255);
        Check.That(shell.Surface.SelectedColor == expected && !error.IsVisible, "Custom color: a valid HEX value becomes the line color");
        Check.That(window.CustomColorButton.Classes.Contains("current") && window.ColorPalette.Children.OfType<ToggleButton>().All(button => button.IsChecked != true),
            "Custom color: the plus button shows the custom color as the current one");
        Check.That(DesktopPreferences.Load().ToolColor(EditorTool.Line) == expected, "Custom color: it is remembered for the line tool");

        shell.Key(Key.R);
        Check.That(!window.CustomColorButton.Classes.Contains("current") && window.ColorPalette.Children.OfType<ToggleButton>().First().IsChecked == true,
            "Custom color: another tool shows its own palette color again");
        input.Text = "ff8800";
        shell.Pump();
        shell.Press(apply);
        Check.That(shell.Surface.SelectedColor == Color.FromRgb(255, 136, 0), "Custom color: HEX without # is accepted");
    }

    private static void FilmstripToggle()
    {
        using (var shell = new Shell(image: true))
        {
            var window = shell.Window;
            Check.That(window.FilmstripExpanded && window.Strip.IsVisible, "Film strip: expanded by default with a document");
            shell.Key(Key.F);
            Check.That(!window.FilmstripExpanded && !window.Strip.ExpandedView.IsVisible && window.Strip.CollapsedView.IsVisible,
                "Film strip: F collapses it to a slim bar");
            Check.That(!DesktopPreferences.Load().HistoryVisible, "Film strip: the collapsed state is saved at once");
            shell.Key(Key.F);
            Check.That(window.FilmstripExpanded && DesktopPreferences.Load().HistoryVisible, "Film strip: F expands it again and saves that");

            shell.Press(window.Strip.CollapseButton);
            Check.That(!window.FilmstripExpanded && !DesktopPreferences.Load().HistoryVisible, "Film strip: the collapse button does the same");
            shell.Press(window.Strip.ExpandButton);
            Check.That(window.FilmstripExpanded, "Film strip: the expand button restores it");

            shell.Key(Key.T);
            shell.Click(200, 150);
            Check.That(window.InlineTextLayer.IsVisible && window.InlineTextInput.IsKeyboardFocusWithin, "Film strip: setup — typing a text annotation");
            shell.Key(Key.F);
            Check.That(window.FilmstripExpanded, "Film strip: F typed into a text field does not toggle it");
        }

        using (var shell = new Shell(image: true, json: """{"CheckUpdates":false,"HistoryVisible":false}"""))
            Check.That(!shell.Window.FilmstripExpanded && shell.Window.Strip.CollapsedView.IsVisible, "Film strip: starts collapsed when settings say so");

        using (var shell = new Shell())
        {
            shell.Key(Key.F);
            Check.That(shell.Window.Home.IsVisible && !shell.Window.Strip.IsVisible, "Film strip: it stays out of the home screen");
        }
    }

    private static string AddCapture(int shade)
    {
        var entry = CaptureHistory.Add(TestImages.Png(320, 200, new SKColor((byte)shade, (byte)(255 - shade), 120)));
        File.SetCreationTimeUtc(entry.Path, DateTime.UtcNow.AddSeconds(-shade));
        return entry.Path;
    }

    private static void FilmstripEntries()
    {
        Directory.CreateDirectory(DesktopPreferences.Storage);
        foreach (var leftover in CaptureHistory.List())
            CaptureHistory.Delete(leftover);
        var paths = new[] { AddCapture(10), AddCapture(60), AddCapture(110), AddCapture(160) };
        try
        {
            // Home screen first: the recent grid.
            using (var shell = new Shell())
            {
                Check.That(shell.Window.Home.RecentCount == 4, "Home: the recent captures are listed");
            }
            var many = Enumerable.Range(1, 7).Select(index => AddCapture(170 + index * 10)).ToArray();
            using (var shell = new Shell())
            {
                Check.Equal(HomeView.RecentLimit, shell.Window.Home.RecentCount, "Home: at most eight recent captures");
            }
            foreach (var path in many)
                File.Delete(path);

            using (var shell = new Shell(image: true))
            {
                var window = shell.Window;
                var strip = window.Strip;
                Check.Equal(4, strip.EntryCount, "Film strip: lists the saved captures");
                var tiles = strip.GetVisualDescendants().OfType<FilmstripTile>().ToArray();
                Check.That(tiles.Length == 4 && tiles.All(tile => !tile.Classes.Contains("open") && !tile.Classes.Contains("marked")),
                    "Film strip: one tile per capture, none highlighted for an unsaved document");

                strip.OpenPath = paths[1];
                Check.That(tiles.Count(tile => tile.Classes.Contains("open")) == 1 && tiles.Single(tile => tile.Classes.Contains("open")).Entry!.Path == paths[1],
                    "Film strip: the open capture is highlighted");

                var entry = tiles[0].Entry!;
                strip.TilePressed(tiles[2].Entry!, KeyModifiers.Control);
                strip.TilePressed(tiles[3].Entry!, KeyModifiers.Control);
                Check.That(strip.Selection.Count == 2 && tiles.Count(tile => tile.Classes.Contains("marked")) == 2,
                    "Film strip: Ctrl+click marks several tiles");
                strip.TilePressed(tiles[0].Entry!, KeyModifiers.Shift);
                Check.That(strip.Selection.Count == 4, "Film strip: Shift+click extends over the range");
                Check.That(window.Surface.Document!.Marks.Count == 0 && !window.IsBusy, "Film strip: selecting does not open anything");

                strip.Focus();
                shell.Window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
                shell.Pump();
                Check.That(paths.All(File.Exists), "Film strip: Backspace never deletes captures");
                shell.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                shell.Pump();
                Check.That(paths.All(File.Exists) && strip.DeleteConfirmationOpen && strip.EntryCount == 4,
                    "Film strip: Delete with several captures marked asks first");
                shell.Press(strip.DeleteCancelButton!);
                Check.That(paths.All(File.Exists) && !strip.DeleteConfirmationOpen && strip.Selection.Count == 4,
                    "Film strip: Cancel keeps the captures and the selection");
                shell.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                shell.Pump();
                shell.Press(strip.DeleteConfirmButton!);
                Check.That(paths.All(path => !File.Exists(path)) && strip.EntryCount == 0 && strip.EmptyText.IsVisible && !strip.DeleteConfirmationOpen,
                    "Film strip: confirming deletes the marked captures");
                Check.That(window.Surface.Document is not null, "Film strip: the document being edited stays open");
                Check.That(entry.Path == paths[0], "Film strip: entries carry their file path");
            }

            var solo = new[] { AddCapture(30), AddCapture(80) };
            try
            {
                using var shell = new Shell(image: true);
                var window = shell.Window;
                var strip = window.Strip;
                shell.Pump();
                var tiles = strip.GetVisualDescendants().OfType<FilmstripTile>().ToArray();
                strip.TilePressed(tiles[0].Entry!, KeyModifiers.None);
                Check.That(WaitUntil(() => window.Surface.Document!.Region.Width == 320), "Film strip: a plain click opens the capture");
                shell.Pump();
                Check.That(strip.Selection.Count == 0 && window.Surface.IsFocused && window.DocumentTitle.Text == Path.GetFileName(solo[0]) &&
                    strip.OpenPath == solo[0], "Film strip: opening marks nothing and returns the focus to the canvas");
                shell.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                shell.Window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
                shell.Pump();
                Check.That(solo.All(File.Exists) && strip.EntryCount == 2, "Film strip: Delete and Backspace after opening do not delete the capture");

                strip.TilePressed(tiles[1].Entry!, KeyModifiers.Control);
                strip.TilePressed(tiles[1].Entry!, KeyModifiers.Control);
                Check.That(strip.Selection.Count == 0 && strip.IsFocused, "Film strip: setup — focus on the strip with nothing marked");
                shell.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                shell.Pump();
                Check.That(solo.All(File.Exists) && !strip.DeleteConfirmationOpen, "Film strip: Delete with nothing marked does nothing");

                strip.TilePressed(tiles[1].Entry!, KeyModifiers.Control);
                shell.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                shell.Pump();
                Check.That(!File.Exists(solo[1]) && File.Exists(solo[0]) && !strip.DeleteConfirmationOpen && strip.EntryCount == 1,
                    "Film strip: one marked capture is deleted without asking, the opened one stays");
            }
            finally
            {
                foreach (var path in solo)
                    File.Delete(path);
            }

            var again = new[] { AddCapture(20), AddCapture(70) };
            using (var shell = new Shell(image: true))
            {
                var strip = shell.Window.Strip;
                Check.That(strip.ClearButton.IsVisible && (string)strip.ClearButton.Content! == "Delete all", "Film strip: a delete all link");
                shell.Press(strip.ClearButton);
                Check.That(again.All(File.Exists) && (string)strip.ClearButton.Content! == "Confirm delete all", "Film strip: delete all asks for confirmation first");
                shell.Press(strip.ClearButton);
                Check.That(again.All(path => !File.Exists(path)) && strip.EntryCount == 0, "Film strip: the second click deletes everything");
            }
        }
        finally
        {
            foreach (var path in paths)
                File.Delete(path);
        }
    }

    private static void AutoCopyBehaviour()
    {
        using (var shell = new Shell(image: true))
        {
            var window = shell.Window;
            Check.That(window.ClipboardStatus == ClipboardState.Hidden && shell.Clipboard.Count == 0,
                "Clipboard: opening an image does not touch the clipboard");
            shell.Key(Key.R);
            shell.Key(Key.V);
            Check.That(window.ClipboardStatus == ClipboardState.Hidden, "Clipboard: switching tools changes nothing");

            shell.Surface.InsertText(new DrawingPointF(40, 40), "one", Colors.Red, 24, null, false, false);
            Check.That(window.ClipboardStatus == ClipboardState.Copying && window.ClipboardChip.IsVisible, "Clipboard: an edit shows the copying state");
            Pause(100);
            shell.Surface.InsertText(new DrawingPointF(40, 100), "two", Colors.Red, 24, null, false, false);
            Pause(100);
            shell.Surface.InsertText(new DrawingPointF(40, 160), "three", Colors.Red, 24, null, false, false);

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (window.ClipboardStatus != ClipboardState.UpToDate && DateTime.UtcNow < deadline)
                Pause(20);
            Check.That(window.ClipboardStatus == ClipboardState.UpToDate && window.ClipboardStatusText.Text == "Clipboard up to date",
                "Clipboard: after the quiet period the status reads up to date");
            lock (shell.Clipboard)
            {
                Check.Equal(1, shell.Clipboard.Count, "Clipboard: three quick edits put the image on the clipboard once");
                using var copied = TestImages.Decode(shell.Clipboard[0]);
                Check.That(copied.Width == 640 && copied.Height == 400, "Clipboard: the copy is the whole edited image");
            }

            // Undo is an edit too.
            shell.Window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, null);
            Check.That(window.ClipboardStatus == ClipboardState.Copying, "Clipboard: undo schedules a new copy");
            Pause(600);
            shell.Pump();
            lock (shell.Clipboard)
                Check.Equal(2, shell.Clipboard.Count, "Clipboard: undo puts the new state on the clipboard");

            shell.Surface.SetTool(EditorTool.Crop);
            shell.Pump();
            Pause(500);
            shell.Pump();
            lock (shell.Clipboard)
                Check.Equal(2, shell.Clipboard.Count, "Clipboard: entering the crop tool without moving the area copies nothing");

            window.ShowImage(TestImages.Png(300, 200, SKColors.Orange));
            shell.Pump();
            Check.That(window.ClipboardStatus == ClipboardState.Hidden && !window.ClipboardChip.IsVisible,
                "Clipboard: opening another image hides the status");
        }

        using (var shell = new Shell(image: true, json: """{"CheckUpdates":false,"AutoCopyEdits":false}"""))
        {
            shell.Surface.InsertText(new DrawingPointF(40, 40), "off", Colors.Red, 24, null, false, false);
            Pause(600);
            shell.Pump();
            lock (shell.Clipboard)
                Check.That(shell.Clipboard.Count == 0 && shell.Window.ClipboardStatus == ClipboardState.Hidden && !shell.Window.ClipboardChip.IsVisible,
                    "Clipboard: with the setting off edits copy nothing and the status stays hidden");
        }
    }

    private static void Edit(Shell shell, string text, float y = 40) =>
        shell.Surface.InsertText(new DrawingPointF(40, y), text, Colors.Red, 24, null, false, false);

    // Several exports can overlap; a replaced or closed document must outlive all of them.
    private static void AutoCopyLifetime()
    {
        foreach (var closeWindow in new[] { false, true })
        {
            var shell = new Shell(image: true);
            var window = shell.Window;
            var slow = new ManualResetEventSlim();
            var calls = 0;
            window.Exporter = (document, region) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                    slow.Wait(10000);
                return document.Export(region);
            };
            var disposed = new List<EditorDocument>();
            window.DocumentDisposed += document => disposed.Add(document);
            var first = shell.Surface.Document!;
            var label = closeWindow ? "closing the window" : "opening another image";

            Edit(shell, "one");
            Check.That(WaitUntil(() => calls == 1), "Export lifetime: the first export starts and stays busy (" + label + ")");
            Edit(shell, "two", 100);
            Check.That(WaitUntil(() => calls == 2 && shell.Clipboard.Count == 1), "Export lifetime: the second, faster export finishes (" + label + ")");

            if (closeWindow)
                window.Close();
            else
                window.ShowImage(TestImages.Png(300, 200, SKColors.Orange));
            shell.Pump();
            Pause(100);
            Check.That(disposed.Count == 0, "Export lifetime: the document is not disposed while the slow export still reads it (" + label + ")");
            slow.Set();
            Check.That(WaitUntil(() => disposed.Contains(first)), "Export lifetime: it is disposed once every export has finished (" + label + ")");
            if (!closeWindow)
                shell.Dispose();
            else
                File.Delete(SettingsFile);
        }
    }

    // An automatic copy that waits for the clipboard while a newer edit arrives must not write afterwards.
    private static void AutoCopyAndClipboardGate()
    {
        using var shell = new Shell(image: true);
        var writes = 0;
        var release = new TaskCompletionSource();
        shell.Window.ClipboardWriter = async _ =>
        {
            if (Interlocked.Increment(ref writes) == 1)
                await release.Task;
        };
        Edit(shell, "one");
        Check.That(WaitUntil(() => writes == 1), "Clipboard gate: the first copy is writing and holds the clipboard");
        Edit(shell, "two", 100);
        Pause(700);
        Check.Equal(1, writes, "Clipboard gate: the second copy waits for the first");
        Edit(shell, "three", 160);
        Pause(100);
        release.SetResult();
        Check.That(WaitUntil(() => writes >= 2), "Clipboard gate: the newest copy writes after the first");
        Pause(900);
        Check.Equal(2, writes, "Clipboard gate: the copy that was replaced while waiting never writes");
    }

    private static byte[] Capture(int width) => TestImages.Png(width, 200, SKColors.Purple);

    private static void AutoCopyAndCapture()
    {
        foreach (var historyEntry in CaptureHistory.List())
            CaptureHistory.Delete(historyEntry);
        using (var shell = new Shell(image: true))
        {
            var source = new TaskCompletionSource<byte[]?>();
            shell.Window.CaptureSource = _ => source.Task;
            Edit(shell, "waiting");
            Check.That(shell.Window.ClipboardStatus == ClipboardState.Copying, "Capture: setup - an automatic copy is waiting");
            var run = shell.Window.RunCaptureAsync(CaptureMode.Region);
            Pause(800);
            Check.That(shell.Clipboard.Count == 0, "Capture: a capture in progress cancels the waiting automatic copy");
            source.SetResult(Capture(321));
            Check.That(WaitUntil(() => run.IsCompleted), "Capture: the capture completes");
            Pause(800);
            shell.Pump();
            lock (shell.Clipboard)
            {
                Check.That(shell.Clipboard.Count == 1, "Capture: only the capture is copied, the old edit never overwrites it");
                using var copied = TestImages.Decode(shell.Clipboard[0]);
                Check.That(copied.Width == 321, "Capture: the clipboard holds the new capture");
            }
            Check.That(shell.Window.ClipboardStatus == ClipboardState.UpToDate && shell.Surface.Document!.Region.Width == 321,
                "Capture: the new capture is open and the clipboard is up to date");
        }

        using (var shell = new Shell(image: true))
        {
            shell.Window.CaptureSource = _ => Task.FromResult<byte[]?>(null);
            Edit(shell, "kept");
            var run = shell.Window.RunCaptureAsync(CaptureMode.Region);
            Check.That(WaitUntil(() => run.IsCompleted), "Capture: a canceled capture completes");
            Check.That(WaitUntil(() => shell.Clipboard.Count == 1), "Capture: when nothing was captured the waiting edit is copied after all");
            lock (shell.Clipboard)
            {
                using var copied = TestImages.Decode(shell.Clipboard[0]);
                Check.That(copied.Width == 640, "Capture: and it is the edited image");
            }
        }
        foreach (var historyEntry in CaptureHistory.List())
            CaptureHistory.Delete(historyEntry);
    }

    private static void CaptureModeMemory()
    {
        using var shell = new Shell(image: true, json: """{"CheckUpdates":false,"LastCaptureMode":""" + (int)CaptureMode.Region + "}");
        var window = shell.Window;
        var release = new TaskCompletionSource<byte[]?>();
        window.CaptureSource = _ => release.Task;
        var first = window.RunCaptureAsync(CaptureMode.Window);
        Check.That(window.IsBusy && window.LastCaptureMode == CaptureMode.Window, "Capture mode: a capture that starts is remembered");
        var second = window.RunCaptureAsync(CaptureMode.Desktop);
        Check.That(second.IsCompleted && window.LastCaptureMode == CaptureMode.Window,
            "Capture mode: a request refused because the editor is busy is not remembered");
        release.SetResult(null);
        Check.That(WaitUntil(() => first.IsCompleted && !window.IsBusy), "Capture mode: the capture ends");
        Check.That(DesktopPreferences.Load().LastCaptureMode == CaptureMode.Window, "Capture mode: the remembered mode is saved");
        Check.That(window.ToolTipOf(window.CaptureButton)?.StartsWith("Capture: Active window") == true, "Capture mode: the capture button names it");

        window.RememberCaptureMode(CaptureMode.LastSilent);
        Check.Equal(CaptureMode.Window, window.LastCaptureMode, "Capture mode: the silent-capture shortcut is never remembered");
    }

    private static void CropAutoCopy()
    {
        void DragLeftEdge(Shell shell)
        {
            shell.Key(Key.C);
            var start = shell.ViewOf(0, 200);
            shell.Window.MouseDown(start, MouseButton.Left);
            shell.Window.MouseMove(shell.ViewOf(60, 200));
            shell.Window.MouseMove(shell.ViewOf(150, 200));
            shell.Window.MouseUp(shell.ViewOf(150, 200), MouseButton.Left);
            shell.Pump();
        }

        using (var shell = new Shell(image: true))
        {
            DragLeftEdge(shell);
            var area = shell.Surface.ExportRegion;
            Check.That(area.X > 100 && area.Width < 540, "Crop copy: setup - the crop area was moved");
            Pause(800);
            Check.That(shell.Clipboard.Count == 0 && shell.Window.ClipboardStatus == ClipboardState.Hidden,
                "Crop copy: an unapplied crop area is not copied");
            shell.Press(shell.Window.ApplyCropButton);
            Check.That(WaitUntil(() => shell.Clipboard.Count == 1), "Crop copy: applying the crop copies the result");
            lock (shell.Clipboard)
            {
                using var copied = TestImages.Decode(shell.Clipboard[0]);
                Check.That(copied.Width == area.Width && copied.Height == 400, "Crop copy: the copy is the cropped image");
            }
        }

        using (var shell = new Shell(image: true))
        {
            DragLeftEdge(shell);
            shell.Press(shell.Window.CancelCropButton);
            Pause(800);
            Check.That(shell.Clipboard.Count == 0 && shell.Window.ClipboardStatus == ClipboardState.Hidden && shell.Surface.Document!.Region.Width == 640,
                "Crop copy: canceling the crop copies nothing");
        }
    }

    private static T Find<T>(Control root, Func<T, bool> match) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(match);

    private static void SettingsUpdateButton()
    {
        var preferences = new DesktopPreferences { CaptureHistory = true, AutoCopyEdits = true };
        var window = new SettingsWindow(preferences);
        Find<CheckBox>(window, box => box.Content as string == "Keep capture history").IsChecked = false;
        Find<CheckBox>(window, box => box.Content as string == "Update the clipboard after each edit").IsChecked = false;
        var check = Find<Button>(window, button => button.Content as string == "Check for updates");
        Check.That(check.IsVisible == OperatingSystem.IsWindows(), "Settings: the update check is offered on Windows only");
        if (OperatingSystem.IsWindows())
        {
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check.That(window.CheckUpdatesRequested && !preferences.CaptureHistory && !preferences.AutoCopyEdits,
                "Settings: Check for updates applies the changes made so far, then asks for the update dialog");
        }
        window.Close();

        preferences = new DesktopPreferences();
        window = new SettingsWindow(preferences);
        Find<CheckBox>(window, box => box.Content as string == "Keep capture history").IsChecked = false;
        var key = Find<TextBox>(window, box => box.Text == "R");
        key.Text = "F";
        if (OperatingSystem.IsWindows())
        {
            Find<Button>(window, button => button.Content as string == "Check for updates").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check.That(!window.CheckUpdatesRequested && preferences.CaptureHistory && window.StatusMessage!.StartsWith("F is reserved"),
                "Settings: an invalid change stops Check for updates, shows the error and stores nothing");
        }
        window.Close();
    }

    private static void MacNotation()
    {
        using var shell = new Shell(image: true, platform: new ShellPlatform(false, true));
        Check.That(shell.Window.PasteItem.InputGesture is { Key: Key.V, KeyModifiers: KeyModifiers.Meta } &&
            shell.Window.OpenImageItem.InputGesture is { Key: Key.O, KeyModifiers: KeyModifiers.Meta },
            "macOS: the menu shortcuts use the command key");
        Check.That((ToolTip.GetTip(shell.Window.Strip.Strip) as string)!.StartsWith("⌘+click"), "macOS: the film strip hint names the command key");
        using var other = new Shell(image: true);
        Check.That(other.Window.PasteItem.InputGesture is { KeyModifiers: KeyModifiers.Control } &&
            (ToolTip.GetTip(other.Window.Strip.Strip) as string)!.StartsWith("Ctrl+click"), "Windows: the menu shortcuts and hint use Ctrl");
    }

    private static void DropRules()
    {
        foreach (var path in new[] { "a.png", "B.JPG", "c.jpeg", "d.Bmp", "e.gif", @"C:\x y\f.PNG" })
            Check.That(EditorWindow.IsDroppableImage(path), $"Drop: {path} can be opened");
        foreach (var path in new[] { "a.txt", "b", "c.png.exe", "d.webp", "", null })
            Check.That(!EditorWindow.IsDroppableImage(path), $"Drop: {path ?? "null"} is refused");

        using var shell = new Shell();
        var file = Path.Combine(DesktopPreferences.Storage, "dropped.png");
        File.WriteAllBytes(file, TestImages.Png(123, 77, SKColors.Teal));
        var opening = shell.Window.OpenFileAsync(file);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!opening.IsCompleted && DateTime.UtcNow < deadline)
            Pause(10);
        opening.GetAwaiter().GetResult();
        shell.Pump();
        Check.That(shell.Surface.Document is { } document && document.Region.Width == 123 && !shell.Window.Home.IsVisible,
            "Drop: opening a dropped file shows it in the editor");
        File.Delete(file);
    }

    // A failed write of the window state must be retried the next time, even if nothing changed in between.
    private static void WindowStateRetry()
    {
        using var shell = new Shell(image: true);
        var window = shell.Window;
        window.Strip.IsExpanded = false;
        File.Delete(SettingsFile);
        Directory.CreateDirectory(SettingsFile);
        window.SaveWindowState();
        Check.That(Directory.Exists(SettingsFile) && !File.Exists(SettingsFile), "Window state: the failed write left no file behind");
        Directory.Delete(SettingsFile, recursive: true);

        window.SaveWindowState();
        Check.That(File.Exists(SettingsFile) && !DesktopPreferences.Load().HistoryVisible,
            "Window state: after a failed write the next save writes again although nothing changed since");
        var stamp = File.GetLastWriteTimeUtc(SettingsFile);
        Pause(30);
        window.SaveWindowState();
        Check.That(File.GetLastWriteTimeUtc(SettingsFile) == stamp, "Window state: an unchanged state after a successful write is not written again");
    }

    private static void SettingsAdditions()
    {
        var window = new SettingsWindow(new DesktopPreferences { AutoCopyEdits = false });
        Check.That(window.AutoCopyBox.IsChecked == false, "Settings: the clipboard-after-edit box shows the stored value");
        window.Close();
        window = new SettingsWindow(new DesktopPreferences());
        Check.That(window.AutoCopyBox.IsChecked == true && !window.CheckUpdatesRequested, "Settings: auto copy is on by default");
        window.Close();
    }
}
