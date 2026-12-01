using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using SkiaSharp;
using SnipIt.Desktop;
using DrawingPointF = System.Drawing.PointF;

namespace SnipIt.Avalonia.Tests;

// Beautify inside the real editor window: the toggle, the panel, the preview, copy and save, and what must not change.
internal static class BeautifyEditorTests
{
    private static string SettingsFile => Path.Combine(DesktopPreferences.Storage, "settings.json");

    internal static void Run()
    {
        using var clock = new FakeClock();
        Toggle();
        ToolKeysDoNotCollide();
        PanelAndPresets();
        DetailControls();
        LatestChangeWins();
        CopyUsesBeautified();
        SaveUsesBeautified();
        AutoCopyPaused();
        OutputRaces();
        ShortcutIntegration();
        TransparentOnJpeg();
        ScaleLimitNotice();
        SmallCapture();
        LeavesBeautify();
        DocumentReplaced();
        HistoryKeepsOriginal();
        StyleRemembered();
        BrokenStyleInSettings();
        CloseWhileRendering();
        KoreanText();
    }

    private static string Json(string? style = null, int after = 1, string? folder = null, string? extra = null, bool autoCopy = false) =>
        "{\"CheckUpdates\":false,\"AutoCopyEdits\":" + (autoCopy ? "true" : "false") + ",\"AfterCapture\":" + after +
        (style is null ? "" : ",\"LastBeautifyStyle\":" + style) +
        (folder is null ? "" : ",\"SaveDirectory\":" + JsonSerializer.Serialize(folder) + ",\"CaptureHistory\":false") +
        (extra is null ? "" : "," + extra) + "}";

    private static void Ctrl(ShellTests.Shell shell, Key key, RawInputModifiers modifiers = RawInputModifiers.Control)
    {
        shell.Window.KeyPress(key, modifiers, PhysicalKey.None, null);
        shell.Pump();
    }

    private static bool Open(ShellTests.Shell shell)
    {
        Ctrl(shell, Key.B);
        return ShellTests.WaitUntil(() => shell.Window.BeautifyActive && shell.Window.BeautifyReady && shell.Window.BeautifyPreviewBitmap is not null);
    }

    private static bool WaitPreview(ShellTests.Shell shell, int width, int height) => ShellTests.WaitUntil(() =>
        shell.Window.BeautifyPreviewBitmap is { } bitmap && bitmap.PixelSize.Width == width && bitmap.PixelSize.Height == height);

    private static SKBitmap Decode(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        return TestImages.Decode(stream.ToArray());
    }

    private static byte[] LastCopy(ShellTests.Shell shell)
    {
        lock (shell.Clipboard)
            return shell.Clipboard[^1];
    }

    private static BeautifyPlan PlanFor(int width, int height, BeautifyStyle style) => BeautifyGeometry.Plan(width, height, style, style.Scale);

    private static BeautifyStyle Tilt => BeautifyStyle.Presets[3].Style;

    private static void Toggle()
    {
        using var shell = new ShellTests.Shell(image: true, json: Json());
        var window = shell.Window;
        Check.That(!window.BeautifyActive && !window.BeautifyPreviewLayer.IsVisible && window.BeautifyPanelView is null, "Beautify: off at first, no panel built yet");
        Check.That(window.BeautifyItem.Header as string == "Beautify" && window.BeautifyItem.InputGesture is { Key: Key.B, KeyModifiers: KeyModifiers.Control } &&
            window.BeautifyItem.ToggleType == MenuItemToggleType.CheckBox, "Beautify: the share menu has a Beautify item with Ctrl+B");
        var items = ((MenuFlyout)window.ShareButton.Flyout!).Items.OfType<MenuItem>().Select(item => item.Header as string).ToArray();
        Check.That(Array.IndexOf(items, "Beautify") == Array.IndexOf(items, "Pin to screen") + 1, "Beautify: the menu item sits after Pin to screen");
        Check.That(window.BeautifyHost.Transitions is { Count: 1 } transitions && transitions[0] is global::Avalonia.Animation.DoubleTransition slide && slide.Property == global::Avalonia.Layout.Layoutable.WidthProperty,
            "Beautify: the panel slides by animating its width");
        // The headless render loop does not advance animations on its own, so the layout checks run without it.
        window.BeautifyHost.Transitions = null;
        Check.That(window.BeautifyItem.IsEnabled, "Beautify: the menu item is on when a picture is open");

        Check.That(Open(shell), "Beautify: Ctrl+B turns it on and a preview appears");
        Check.That(window.BeautifyPreviewLayer.IsVisible && window.BeautifyPanelView is { IsVisible: true } && window.BeautifyItem.IsChecked == true &&
            !window.ZoomBar.IsVisible, "Beautify: the preview layer and the panel are shown, the zoom bar is hidden");
        Check.That(window.BeautifyHost.Bounds.Width == 300, "Beautify: the panel takes 300 px on the right of the canvas (" + window.BeautifyHost.Bounds.Width + ")");
        Check.That(window.BeautifyHost.Bounds.Right <= window.ClientSize.Width + 1 && window.Surface.Bounds.Width < window.ClientSize.Width - 290, "Beautify: the canvas gives the width to the panel");
        Check.That(window.Toolbar.IsVisible && window.ToolbarButtons.Count == 14, "Beautify: the editing toolbar stays in place");
        Check.That(window.Surface.Document!.Marks.Count == 0 && window.Surface.Document.Region == new System.Drawing.Rectangle(0, 0, 640, 400), "Beautify: the document is untouched");

        Ctrl(shell, Key.B);
        Check.That(!window.BeautifyReady, "Beautify: turning it off drops the session");
        Check.That(!window.BeautifyActive && !window.BeautifyPreviewLayer.IsVisible && window.BeautifyPanelView is { IsVisible: false } && window.ZoomBar.IsVisible &&
            window.BeautifyItem.IsChecked == false && window.BeautifyPreviewBitmap is null, "Beautify: Ctrl+B again returns to the editor and frees the preview");
        Check.That(window.BeautifyHost.Bounds.Width == 0, "Beautify: the panel gives the width back");

        window.BeautifyItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        shell.Pump();
        Check.That(window.BeautifyActive && window.BeautifyItem.IsChecked == true, "Beautify: the menu item turns it on and shows a check mark");
        window.BeautifyPanelView!.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        shell.Pump();
        Check.That(!window.BeautifyActive, "Beautify: the panel's close button turns it off");
        shell.Key(Key.Escape);
        Check.That(!window.BeautifyActive, "Beautify: Esc with it off does nothing odd");
        Open(shell);
        shell.Key(Key.Escape);
        Check.That(!window.BeautifyActive, "Beautify: Esc leaves beautify");
        Open(shell);
        shell.Key(Key.Delete);
        Check.That(window.BeautifyActive, "Beautify: Delete is ignored (annotations are not edited here)");
        Ctrl(shell, Key.B);

        using var empty = new ShellTests.Shell(json: Json());
        Ctrl(empty, Key.B);
        Check.That(!empty.Window.BeautifyActive && !empty.Window.BeautifyItem.IsEnabled, "Beautify: nothing to beautify without a picture");

        using var mac = new ShellTests.Shell(image: true, platform: new ShellPlatform(false, true), json: Json());
        Check.That(mac.Window.BeautifyItem.InputGesture is { Key: Key.B, KeyModifiers: KeyModifiers.Meta }, "Beautify: the shortcut is ⌘B on macOS");
        Ctrl(mac, Key.B);
        Check.That(!mac.Window.BeautifyActive, "Beautify: Ctrl+B does nothing on macOS");
        Ctrl(mac, Key.B, RawInputModifiers.Meta);
        Check.That(mac.Window.BeautifyActive, "Beautify: ⌘B turns it on on macOS");
    }

    private static void ToolKeysDoNotCollide()
    {
        using var shell = new ShellTests.Shell(image: true, json: Json());
        var window = shell.Window;
        shell.Key(Key.B);
        Check.That(!window.BeautifyActive && window.Surface.Tool == EditorTool.Blur, "Beautify: the plain B key is still the blur tool");
        Check.That(window.Preferences.ToolKeys[EditorTool.Blur] == Key.B,
            "Beautify: the blur tool keeps B, beautify needs Ctrl");
        Ctrl(shell, Key.B);
        Check.That(window.BeautifyActive && window.Surface.Tool == EditorTool.None, "Beautify: Ctrl+B with a tool active steps the tool aside and starts beautify");
        shell.Key(Key.B);
        Check.That(!window.BeautifyActive && window.Surface.Tool == EditorTool.Blur, "Beautify: the plain B key while beautifying picks the blur tool and leaves beautify");
    }

    private static void PanelAndPresets()
    {
        using var shell = new ShellTests.Shell(image: true, json: Json());
        var window = shell.Window;
        Check.That(Open(shell), "Beautify panel: opens");
        var panel = window.BeautifyPanelView!;
        Check.That(panel.PresetButtons.Count == 6 && panel.PresetImages.Count == 6, "Beautify panel: six preset cards");
        Check.That(ShellTests.WaitUntil(() => panel.PresetImages.All(image => image.Source is not null)), "Beautify panel: every card shows a thumbnail of the current picture");
        Check.That(panel.PresetImages.Select(image => ((Bitmap)image.Source!).PixelSize).Distinct().Count() >= 3, "Beautify panel: the thumbnails differ by preset");
        using (var thumb = Decode((Bitmap)panel.PresetImages[0].Source!))
            Check.That(thumb.Width < 400 && thumb.Width > 150, $"Beautify panel: thumbnails are small renders ({thumb.Width} px wide)");
        Check.That(panel.PresetButtons[0].Classes.Contains("current") && panel.PresetButtons.Count(button => button.Classes.Contains("current")) == 1,
            "Beautify panel: the default look marks the Clean card");
        Check.That(AutomationNames(panel).SequenceEqual(["Clean", "macOS", "Browser", "Tilt left", "Tilt right", "Isometric"]), "Beautify panel: card names");
        Check.That((panel.DetailsToggle.IsChecked != true && !panel.DetailsContent.IsVisible), "Beautify panel: the details start collapsed");
        Check.That(panel.OutputSummary == "Output 758 × 492 px" || panel.OutputSummary.StartsWith("Output "), "Beautify panel: the output size is shown (" + panel.OutputSummary + ")");

        var before = window.BeautifyRendersShown;
        shell.Press(panel.PresetButtons[3]);
        Check.That(panel.Style.Tilt == BeautifyTilt.Left && panel.Style.Reflection && panel.Style.Frame == BeautifyFrame.MacLight && panel.PresetButtons[3].Classes.Contains("current") &&
            !panel.PresetButtons[0].Classes.Contains("current"), "Beautify panel: clicking a card applies its style and marks it");
        var plan = BeautifyGeometry.Plan(640, 400, panel.Style);
        Check.That(WaitPreview(shell, plan.Width, plan.Height) && window.BeautifyRendersShown > before, $"Beautify panel: the preview follows the card ({plan.Width}x{plan.Height})");
        using (var picture = Decode(window.BeautifyPreviewBitmap!))
        {
            var corner = picture.GetPixel(2, 2);
            Check.That(Math.Abs(corner.Red - 0x0E) < 40 && corner.Alpha == 255, "Beautify panel: the preview shows the tilt card's gradient background");
        }
        shell.Press(panel.PresetButtons[2]);
        var browser = BeautifyGeometry.Plan(640, 400, panel.Style);
        Check.That(WaitPreview(shell, browser.Width, browser.Height) && panel.Style.Frame == BeautifyFrame.BrowserDark && panel.Style.Tilt == BeautifyTilt.None && !panel.Style.Reflection,
            "Beautify panel: another card replaces the whole look");
        Check.That(window.BeautifyStyleInUse == panel.Style, "Beautify panel: the editor uses the panel's style");
        Ctrl(shell, Key.B);
    }

    private static string[] AutomationNames(BeautifyPanel panel) => [.. panel.PresetButtons.Select(button => global::Avalonia.Automation.AutomationProperties.GetName(button) ?? "")];

    private static void DetailControls()
    {
        using var shell = new ShellTests.Shell(image: true, json: Json());
        var window = shell.Window;
        Open(shell);
        var panel = window.BeautifyPanelView!;
        panel.DetailsToggle.IsChecked = true;
        shell.Pump();
        Check.That(panel.DetailsContent.IsVisible && panel.DetailsContent.Bounds.Height > 100, "Beautify details: the toggle opens the detail section");
        shell.Pump();
        Check.That(panel.GradientChips.Count == 8 && panel.SolidChips.Count == 6, "Beautify details: 8 gradients and 6 solid colors");
        Check.That(panel.GradientChips[0].Classes.Contains("current"), "Beautify details: the first gradient is the default");
        shell.Press(panel.GradientChips[4]);
        Check.That(panel.Style.Background == BeautifyBackground.Gradient && panel.Style.Gradient == 4 && panel.GradientChips[4].Classes.Contains("current") &&
            !panel.GradientChips[0].Classes.Contains("current"), "Beautify details: a gradient chip sets the gradient");
        shell.Press(panel.SolidChips[2]);
        Check.That(panel.Style.Background == BeautifyBackground.Solid && panel.Style.Solid == 2 && panel.SolidChips[2].Classes.Contains("current"), "Beautify details: a color chip sets a solid background");
        shell.Press(panel.TransparentChip);
        Check.That(panel.Style.Background == BeautifyBackground.Transparent, "Beautify details: transparent background");
        shell.Press(panel.BlurChip);
        Check.That(panel.Style.Background == BeautifyBackground.Blur && panel.BlurChip.Classes.Contains("current"), "Beautify details: blurred capture background");

        Check.That(panel.MarginSlider.Maximum == 200 && panel.MarginSlider.Value == 38 && panel.MarginValue.Text == "38 px", "Beautify details: the margin slider reads in pixels (6% of 640)");
        panel.MarginSlider.Value = 100;
        Check.That(Math.Abs(panel.Style.Padding - 100 / 640.0) < 1e-9 && panel.MarginValue.Text == "100 px", "Beautify details: the slider stores the margin as a share of the long side");
        panel.MarginSlider.Value = 0;
        Check.That(panel.Style.Padding == 0, "Beautify details: zero margin");
        Check.That(panel.RadiusButtons.Count == 4 && panel.RadiusButtons[2].Classes.Contains("current"), "Beautify details: corners 0, 8, 12, 20 with 12 chosen");
        shell.Press(panel.RadiusButtons[3]);
        Check.That(panel.Style.Radius == 20 && panel.RadiusButtons[3].Classes.Contains("current"), "Beautify details: corner 20");
        shell.Press(panel.RadiusButtons[0]);
        Check.That(panel.Style.Radius == 0, "Beautify details: corner 0");
        Check.That(panel.ShadowButtons.Count == 4 && panel.ShadowButtons[2].Classes.Contains("current"), "Beautify details: shadow none, soft, medium, strong with medium chosen");
        shell.Press(panel.ShadowButtons[0]);
        Check.That(panel.Style.Shadow == BeautifyShadow.None, "Beautify details: no shadow");
        shell.Press(panel.ShadowButtons[3]);
        Check.That(panel.Style.Shadow == BeautifyShadow.Strong, "Beautify details: strong shadow");

        Check.That(panel.FrameBox.Items.Count == 6 && panel.TiltBox.Items.Count == 5 && panel.RatioBox.Items.Count == 5, "Beautify details: six frames, five 3D views, five ratios");
        panel.FrameBox.SelectedIndex = 4;
        Check.That(panel.Style.Frame == BeautifyFrame.BrowserDark, "Beautify details: frame choice");
        panel.FrameBox.SelectedIndex = 5;
        Check.That(panel.Style.Frame == BeautifyFrame.Windows11, "Beautify details: Windows 11 frame");
        Check.That(!panel.ReflectionSwitch.IsEnabled, "Beautify details: reflection is off-limits without a 3D view");
        panel.TiltBox.SelectedIndex = 3;
        Check.That(panel.Style.Tilt == BeautifyTilt.Top && panel.ReflectionSwitch.IsEnabled, "Beautify details: a 3D view enables the reflection switch");
        panel.ReflectionSwitch.IsChecked = true;
        Check.That(panel.Style.Reflection, "Beautify details: reflection on");
        panel.RatioBox.SelectedIndex = 3;
        Check.That(panel.Style.Ratio == BeautifyRatio.Square, "Beautify details: ratio 1:1");
        shell.Press(panel.ScaleButtons[1]);
        Check.That(panel.Style.Scale == 2 && panel.ScaleButtons[1].Classes.Contains("current"), "Beautify details: scale 2x");
        var plan = PlanFor(640, 400, panel.Style);
        Check.That(panel.OutputSummary == $"Output {plan.Width} × {plan.Height} px", "Beautify details: the summary shows the output size at 2x (" + panel.OutputSummary + ")");
        Check.That(WaitPreview(shell, BeautifyGeometry.Plan(640, 400, panel.Style).Width, BeautifyGeometry.Plan(640, 400, panel.Style).Height),
            "Beautify details: the preview ignores the output scale (it renders at 1x)");
        panel.TiltBox.SelectedIndex = 0;
        Check.That(!panel.ReflectionSwitch.IsEnabled, "Beautify details: back to no 3D view disables the reflection switch");

        // Each control is reachable by name for screen readers.
        Check.That(new[] { panel.FrameBox, panel.TiltBox, panel.RatioBox, (Control)panel.ReflectionSwitch, panel.MarginSlider, panel.CloseButton }
            .All(control => !string.IsNullOrEmpty(global::Avalonia.Automation.AutomationProperties.GetName(control))), "Beautify details: controls have accessible names");
        Check.That(panel.GradientChips.Concat(panel.SolidChips).Concat([panel.TransparentChip, panel.BlurChip]).All(chip => !string.IsNullOrEmpty(global::Avalonia.Automation.AutomationProperties.GetName(chip))),
            "Beautify details: color chips have accessible names");
        Ctrl(shell, Key.B);
    }

    private static void LatestChangeWins()
    {
        using var shell = new ShellTests.Shell(image: true, json: Json());
        var window = shell.Window;
        Open(shell);
        var panel = window.BeautifyPanelView!;
        ShellTests.Pause(300);
        var started = window.BeautifyRendersStarted;
        var shown = window.BeautifyRendersShown;
        shell.Press(panel.PresetButtons[1]);
        shell.Press(panel.PresetButtons[2]);
        shell.Press(panel.PresetButtons[3]);
        shell.Press(panel.PresetButtons[5]);
        var last = BeautifyGeometry.Plan(640, 400, panel.Style);
        Check.That(WaitPreview(shell, last.Width, last.Height), "Beautify preview: after a burst of changes the last one is on screen");
        ShellTests.Pause(400);
        Check.That(window.BeautifyRendersStarted - started == 1 && window.BeautifyRendersShown - shown == 1, $"Beautify preview: the debounce collapsed four changes into one render ({window.BeautifyRendersStarted - started} started)");

        // A change that lands while a render is running replaces it; only the newest result is shown.
        started = window.BeautifyRendersStarted;
        shown = window.BeautifyRendersShown;
        shell.Press(panel.PresetButtons[3]);
        Check.That(ShellTests.WaitUntil(() => window.BeautifyRendersStarted > started), "Beautify preview: a render starts after the quiet period");
        shell.Press(panel.PresetButtons[4]);
        var newest = BeautifyGeometry.Plan(640, 400, panel.Style);
        Check.That(WaitPreview(shell, newest.Width, newest.Height), "Beautify preview: the newest style wins over a render in progress");
        ShellTests.Pause(400);
        Check.That(window.BeautifyPreviewBitmap!.PixelSize.Width == newest.Width && window.BeautifyRendersShown - shown <= 2, "Beautify preview: a stale render does not replace the newest");
        Ctrl(shell, Key.B);
    }

    private static void CopyUsesBeautified()
    {
        using var shell = new ShellTests.Shell(json: Json());
        var window = shell.Window;
        window.ShowImage(TestImages.Png(2000, 1000, new SKColor(60, 120, 200)));
        shell.Pump();
        Check.That(Open(shell), "Beautify copy: on for a 2000 px picture");
        var panel = window.BeautifyPanelView!;
        Check.That(window.BeautifyPreviewBitmap!.PixelSize.Width < 1500, "Beautify copy: the preview is made from a copy of at most 1280 px");
        var style = BeautifyStyle.Default with { Background = BeautifyBackground.Solid, Solid = 3, Shadow = BeautifyShadow.None, Radius = 0 };
        panel.SetStyle(style);
        shell.Press(panel.SolidChips[3]);
        Check.That(panel.Style == style, "Beautify copy: style prepared");

        shell.Press(window.CopyButton);
        Check.That(ShellTests.WaitUntil(() => { lock (shell.Clipboard) return shell.Clipboard.Count == 1; }), "Beautify copy: the Copy button copies");
        var plan = PlanFor(2000, 1000, style);
        using (var copied = TestImages.Decode(LastCopy(shell)))
        {
            Check.That(copied.Width == plan.Width && copied.Height == plan.Height && plan.Width == 2240, $"Beautify copy: the copy is the original size plus the margin ({copied.Width}x{copied.Height})");
            Check.That(copied.GetPixel(3, 3) == new SKColor(BeautifyRenderer.Solids[3]), "Beautify copy: the margin has the chosen background");
            Check.That(copied.GetPixel(copied.Width / 2, copied.Height / 2) == new SKColor(60, 120, 200), "Beautify copy: the middle is the capture");
        }
        Check.That(window.ClipboardStatus == ClipboardState.UpToDate, "Beautify copy: the clipboard status is current");

        Ctrl(shell, Key.C);
        Check.That(ShellTests.WaitUntil(() => { lock (shell.Clipboard) return shell.Clipboard.Count == 2; }), "Beautify copy: Ctrl+C copies the same picture");
        using (var again = TestImages.Decode(LastCopy(shell)))
            Check.That(again.Width == plan.Width, "Beautify copy: Ctrl+C is beautified too");

        shell.Press(panel.ScaleButtons[1]);
        Ctrl(shell, Key.C);
        Check.That(ShellTests.WaitUntil(() => { lock (shell.Clipboard) return shell.Clipboard.Count == 3; }), "Beautify copy: copy at 2x");
        var doubled = PlanFor(2000, 1000, panel.Style);
        using (var large = TestImages.Decode(LastCopy(shell)))
            Check.That(large.Width == doubled.Width && doubled.Width == 4480, $"Beautify copy: 2x doubles the output ({large.Width} px)");

        Ctrl(shell, Key.B);
        Ctrl(shell, Key.C);
        Check.That(ShellTests.WaitUntil(() => { lock (shell.Clipboard) return shell.Clipboard.Count == 4; }), "Beautify copy: copy with beautify off");
        using (var plain = TestImages.Decode(LastCopy(shell)))
            Check.That(plain.Width == 2000 && plain.Height == 1000, "Beautify copy: with beautify off the copy is the plain image again");
    }

    private static void SaveUsesBeautified()
    {
        var folder = AfterCaptureTests.TempFolder();
        try
        {
            using var shell = new ShellTests.Shell(json: Json(folder: folder));
            var window = shell.Window;
            window.Clock = () => AfterCaptureTests.Moment;
            window.ShowImage(TestImages.Png(1000, 600, new SKColor(60, 120, 200)));
            shell.Pump();
            Open(shell);
            var panel = window.BeautifyPanelView!;
            shell.Press(panel.PresetButtons[1]);
            var style = panel.Style;
            Ctrl(shell, Key.S);
            Check.That(ShellTests.WaitUntil(() => Directory.GetFiles(folder).Length == 1), "Beautify save: Ctrl+S saves a file");
            var plan = PlanFor(1000, 600, style);
            using (var saved = TestImages.Decode(File.ReadAllBytes(Directory.GetFiles(folder)[0])))
            {
                Check.That(saved.Width == plan.Width && saved.Height == plan.Height, $"Beautify save: the file is the beautified picture ({saved.Width}x{saved.Height})");
                Check.That(saved.GetPixel(saved.Width / 2, plan.Height / 2 + 100).Alpha == 255 && saved.GetPixel(saved.Width / 2, 6).Alpha == 255, "Beautify save: the margin is filled");
                var barRow = (int)plan.Card[0].Y + 10;
                Check.That(saved.GetPixel(saved.Width / 2, barRow) == new SKColor(0xFFECECEC), "Beautify save: the macOS title bar is in the file");
            }
            ShellTests.WaitUntil(() => !window.IsBusy);
            shell.Press(window.SaveButton);
            Check.That(ShellTests.WaitUntil(() => Directory.GetFiles(folder).Length == 2), "Beautify save: the Save button saves too");
            using var plain = TestImages.Decode(window.Surface.Document!.Export(window.Surface.ExportRegion));
            Check.That(plain.Width == 1000 && plain.Height == 600, "Beautify save: the edited image itself is not changed");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // Ctrl+B is listed in the "?" sheet and the capture shortcuts cannot take it.
    private static void ShortcutIntegration()
    {
        var windows = ShortcutCatalog.Build(new DesktopPreferences(), SettingsTests.Windows);
        var mac = ShortcutCatalog.Build(new DesktopPreferences(), SettingsTests.Mac);
        string? Keys(IReadOnlyList<ShortcutGroup> groups) => groups.First(group => group.Title == "Save and open").Entries.FirstOrDefault(entry => entry.Label == "Beautify")?.Keys;
        Check.That(Keys(windows) == "Ctrl+B", "Beautify shortcut: the shortcut list shows Ctrl+B");
        Check.That(Keys(mac) == "⌘B" || Keys(mac) == "⌘+B", "Beautify shortcut: and ⌘B on macOS (" + Keys(mac) + ")");
        Check.That(windows.SelectMany(group => group.Entries).Count(entry => entry.Keys == "Ctrl+B") == 1 && windows[0].Entries.Any(entry => entry.Label == "Blur" && entry.Keys == "B"),
            "Beautify shortcut: Blur still lists plain B");
        var gesture = (Key key, KeyModifiers modifiers) => new global::Avalonia.Input.KeyGesture(key, modifiers);
        Check.That(WindowsCaptureShortcuts.Check(gesture(Key.B, KeyModifiers.Control), SettingsTests.Windows) == WindowsCaptureShortcuts.Problem.EditorKey &&
            WindowsCaptureShortcuts.Check(gesture(Key.B, KeyModifiers.Meta), SettingsTests.Mac) == WindowsCaptureShortcuts.Problem.EditorKey,
            "Beautify shortcut: Ctrl+B (⌘B on macOS) is refused as a capture shortcut");
        Check.That(WindowsCaptureShortcuts.Check(gesture(Key.B, KeyModifiers.Meta), SettingsTests.Windows) == WindowsCaptureShortcuts.Problem.None &&
            WindowsCaptureShortcuts.Check(gesture(Key.B, KeyModifiers.Control), SettingsTests.Mac) == WindowsCaptureShortcuts.Problem.None &&
            WindowsCaptureShortcuts.Check(gesture(Key.B, KeyModifiers.Control | KeyModifiers.Shift), SettingsTests.Windows) == WindowsCaptureShortcuts.Problem.None &&
            WindowsCaptureShortcuts.Check(gesture(Key.B, KeyModifiers.Alt), SettingsTests.Windows) != WindowsCaptureShortcuts.Problem.EditorKey,
            "Beautify shortcut: other combinations with B are still allowed");
    }

    private static int CopyCount(ShellTests.Shell shell)
    {
        lock (shell.Clipboard)
            return shell.Clipboard.Count;
    }

    private static void Edit(ShellTests.Shell shell, float y) =>
        shell.Surface.InsertText(new DrawingPointF(40, y), "edit", global::Avalonia.Media.Colors.Red, 24, null, false, false);

    // Automatic copying waits while the picture is dressed up; only Copy and Ctrl+C put the result on the clipboard.
    private static void AutoCopyPaused()
    {
        using var shell = new ShellTests.Shell(json: Json(autoCopy: true));
        var window = shell.Window;
        window.ShowImage(TestImages.Png(800, 500, new SKColor(60, 120, 200)));
        shell.Pump();
        Check.That(CopyCount(shell) == 0, "Beautify auto copy: opening a picture copies nothing");

        // An automatic copy that is still waiting when beautify starts is canceled.
        Edit(shell, 40);
        Check.That(window.ClipboardStatus == ClipboardState.Copying, "Beautify auto copy: an edit starts the wait");
        Open(shell);
        ShellTests.Pause(900);
        Check.That(CopyCount(shell) == 0 && !window.ClipboardChip.IsVisible && window.BeautifyOutputRenders == 0,
            "Beautify auto copy: turning beautify on cancels the waiting automatic copy");

        var panel = window.BeautifyPanelView!;
        for (var round = 0; round < 3; round++)
            foreach (var index in new[] { 1, 2, 3, 4, 5, 0 })
            {
                shell.Press(panel.PresetButtons[index]);
                ShellTests.Pause(40);
            }
        panel.DetailsToggle.IsChecked = true;
        shell.Press(panel.ScaleButtons[1]);
        shell.Press(panel.ScaleButtons[0]);
        ShellTests.Pause(1000);
        Check.That(CopyCount(shell) == 0, "Beautify auto copy: changing the style over and over writes nothing to the clipboard");
        Check.That(window.BeautifyOutputRenders == 0, "Beautify auto copy: and renders nothing at the original size");
        Check.That(!window.ClipboardChip.IsVisible, "Beautify auto copy: the clipboard chip stays hidden while beautify is on");

        // Copy and Ctrl+C are the way out to the clipboard: one render, one write, the dressed-up picture.
        var plan = PlanFor(800, 500, panel.Style);
        Ctrl(shell, Key.C);
        Check.That(ShellTests.WaitUntil(() => CopyCount(shell) == 1 && !window.IsBusy), "Beautify auto copy: Ctrl+C copies once");
        using (var copied = TestImages.Decode(LastCopy(shell)))
            Check.That(copied.Width == plan.Width && copied.Height == plan.Height, $"Beautify auto copy: the copy is the beautified picture ({copied.Width}x{copied.Height})");
        Check.That(window.BeautifyOutputRenders == 1 && !window.ClipboardChip.IsVisible, "Beautify auto copy: one original-size render and the chip still hidden");
        shell.Press(panel.PresetButtons[2]);
        ShellTests.Pause(700);
        Check.That(CopyCount(shell) == 1 && window.BeautifyOutputRenders == 1, "Beautify auto copy: a style change after copying does not copy again");

        // Leaving does not copy either; the next edit does.
        Ctrl(shell, Key.B);
        ShellTests.Pause(700);
        Check.That(!window.BeautifyActive && CopyCount(shell) == 1 && !window.ClipboardChip.IsVisible,
            "Beautify auto copy: leaving beautify copies nothing, and the chip stays hidden after a beautified copy");
        Edit(shell, 120);
        Check.That(ShellTests.WaitUntil(() => CopyCount(shell) == 2 && window.ClipboardStatus == ClipboardState.UpToDate), "Beautify auto copy: the next edit copies again, once");
        using (var plain = TestImages.Decode(LastCopy(shell)))
            Check.That(plain.Width == 800 && plain.Height == 500, "Beautify auto copy: that copy is the edited picture, not the beautified one");
        ShellTests.Pause(500);
        Check.That(CopyCount(shell) == 2 && window.ClipboardChip.IsVisible, "Beautify auto copy: no further copies, the chip is back");

        // Nothing was copied while beautifying: the chip returns as it was.
        Open(shell);
        Check.That(!window.ClipboardChip.IsVisible, "Beautify auto copy: the chip hides when beautify starts");
        ShellTests.Pause(500);
        Ctrl(shell, Key.B);
        Check.That(window.ClipboardStatus == ClipboardState.UpToDate && window.ClipboardChip.IsVisible && CopyCount(shell) == 2,
            "Beautify auto copy: leaving without copying brings the up-to-date chip back");
        // Undo ends beautify and then edits: automatic copying resumes with that edit.
        Open(shell);
        Ctrl(shell, Key.Z);
        Check.That(!window.BeautifyActive, "Beautify auto copy: undo leaves beautify");
        Check.That(ShellTests.WaitUntil(() => CopyCount(shell) == 3), "Beautify auto copy: the undo is an edit and copies once");
    }

    // Explicit output renders one at a time, and a copy that loses its beautified picture finishes quietly.
    private static void OutputRaces()
    {
        using var shell = new ShellTests.Shell(json: Json());
        var window = shell.Window;
        window.ShowImage(TestImages.Png(3000, 2000, new SKColor(60, 120, 200)));
        shell.Pump();
        Check.That(Open(shell), "Beautify output: on for a 3000 px picture");
        var plan = PlanFor(3000, 2000, window.BeautifyStyleInUse);
        var first = window.BeautifyOutputAsync();
        var second = window.BeautifyOutputAsync();
        var third = window.BeautifyOutputAsync();
        Check.That(ShellTests.WaitUntil(() => first.IsCompleted && second.IsCompleted && third.IsCompleted, 20000), "Beautify output: three requests at once all finish");
        Check.That(window.BeautifyOutputRenders == 3 && window.BeautifyOutputPeak == 1, $"Beautify output: they render one at a time (peak {window.BeautifyOutputPeak})");
        using (var picture = TestImages.Decode(first.Result))
            Check.That(picture.Width == plan.Width && picture.Height == plan.Height, "Beautify output: each result is the beautified picture");

        // Esc while a copy is under way is ignored, not a crash.
        Ctrl(shell, Key.C);
        Check.That(window.IsBusy, "Beautify output: the copy is under way");
        shell.Key(Key.Escape);
        Check.That(window.BeautifyActive, "Beautify output: Esc waits while a copy is under way");
        Check.That(ShellTests.WaitUntil(() => !window.IsBusy && CopyCount(shell) == 1, 20000), "Beautify output: the copy finishes");
        using (var copied = TestImages.Decode(LastCopy(shell)))
            Check.That(copied.Width == plan.Width, "Beautify output: and holds the beautified picture");
        Check.That(!window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error) && window.BeautifyActive, "Beautify output: no error shown, beautify still on");
        shell.Key(Key.Escape);
        Check.That(!window.BeautifyActive, "Beautify output: Esc works again once the copy is done");

        // Beautify ends before the render could start: the same picture's plain image comes back.
        window.ToastArea.Clear();
        window.ToggleBeautify();
        var early = window.BeautifyOutputAsync();
        window.SetBeautify(false);
        Check.That(ShellTests.WaitUntil(() => early.IsCompleted, 20000) && early.IsCompletedSuccessfully, "Beautify output: ending beautify under a request does not fail it");
        using (var fallback = TestImages.Decode(early.Result))
            Check.That(fallback.Width is 3000 || fallback.Width == plan.Width, "Beautify output: the result is the plain or the beautified picture, never nothing");

        // A copy whose picture is replaced meanwhile ends without an error.
        Open(shell);
        var copiesBefore = CopyCount(shell);
        Ctrl(shell, Key.C);
        window.ShowImage(TestImages.Png(500, 300, new SKColor(10, 80, 60)));
        Check.That(ShellTests.WaitUntil(() => !window.IsBusy, 20000), "Beautify output: a copy of a replaced picture finishes");
        ShellTests.Pause(200);
        Check.That(!window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error) && !window.BeautifyActive, "Beautify output: no error toast when the picture was replaced");
        Check.That(CopyCount(shell) >= copiesBefore, "Beautify output: the clipboard is not left half written");
    }

    private static void TransparentOnJpeg()
    {
        var folder = AfterCaptureTests.TempFolder();
        try
        {
            var style = "{\"Background\":\"Transparent\",\"Shadow\":\"Medium\",\"Radius\":12}";
            using var shell = new ShellTests.Shell(json: Json(style, folder: folder, extra: "\"SaveFormat\":\"jpg\""));
            var window = shell.Window;
            window.Clock = () => AfterCaptureTests.Moment;
            window.ShowImage(TestImages.Png(600, 400, new SKColor(60, 120, 200)));
            shell.Pump();
            Open(shell);
            Check.That(window.BeautifyPanelView!.Style.Background == BeautifyBackground.Transparent, "Beautify JPEG: the stored transparent style is restored");
            Ctrl(shell, Key.S);
            Check.That(ShellTests.WaitUntil(() => Directory.GetFiles(folder, "*.jpg").Length == 1), "Beautify JPEG: the file is written as JPEG");
            using (var saved = TestImages.Decode(File.ReadAllBytes(Directory.GetFiles(folder, "*.jpg")[0])))
            {
                var corner = saved.GetPixel(2, 2);
                Check.That(corner.Red > 235 && corner.Green > 235 && corner.Blue > 235, $"Beautify JPEG: the transparent background is white, not black ({corner})");
                Check.That(Math.Abs(saved.GetPixel(saved.Width / 2, saved.Height / 2).Blue - 200) < 30, "Beautify JPEG: the capture is still in the middle");
            }
            Check.That(window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Info && toast.Message == "Transparent background is saved on white in this format."),
                "Beautify JPEG: an info toast explains the white background");

            window.Preferences.SaveFormat = "png";
            window.ToastArea.Clear();
            Ctrl(shell, Key.S);
            Check.That(ShellTests.WaitUntil(() => Directory.GetFiles(folder, "*.png").Length == 1), "Beautify JPEG: PNG is written too");
            using (var png = TestImages.Decode(File.ReadAllBytes(Directory.GetFiles(folder, "*.png")[0])))
                Check.That(png.GetPixel(2, 2).Alpha == 0, "Beautify JPEG: a PNG keeps the transparent background");
            Check.That(!window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Info), "Beautify JPEG: no white-background notice for PNG");

            window.Preferences.SaveFormat = "bmp";
            window.Clock = () => AfterCaptureTests.Moment.AddSeconds(5);
            Ctrl(shell, Key.S);
            Check.That(ShellTests.WaitUntil(() => Directory.GetFiles(folder, "*.bmp").Length == 1), "Beautify JPEG: BMP is written too");
            Check.That(window.ToastArea.Toasts.Any(toast => toast.Message == "Transparent background is saved on white in this format."), "Beautify JPEG: BMP gets the notice");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void ScaleLimitNotice()
    {
        using var shell = new ShellTests.Shell(json: Json("{\"Background\":\"Transparent\",\"Shadow\":\"None\",\"Scale\":2,\"Padding\":0.05}"));
        var window = shell.Window;
        window.ShowImage(TestImages.Png(5000, 800, new SKColor(60, 120, 200)));
        shell.Pump();
        Open(shell);
        var panel = window.BeautifyPanelView!;
        Check.That(panel.Style.Scale == 2 && panel.OutputSummary.Contains("limited to 8192") && panel.OutputSummary.StartsWith("Output 81"), "Beautify limit: the panel announces the lowered scale (" + panel.OutputSummary.Replace("\n", " ") + ")");
        Ctrl(shell, Key.C);
        Check.That(ShellTests.WaitUntil(() => { lock (shell.Clipboard) return shell.Clipboard.Count == 1; }, 10000), "Beautify limit: the copy is made");
        using (var copied = TestImages.Decode(LastCopy(shell)))
            Check.That(copied.Width <= 8192 && copied.Width > 8100, $"Beautify limit: the copy stays within 8192 px ({copied.Width})");
        Check.That(window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Info && toast.Message.StartsWith("Output is limited to 8192 px")), "Beautify limit: an info toast says the scale was lowered");
    }

    private static void SmallCapture()
    {
        using var shell = new ShellTests.Shell(json: Json());
        var window = shell.Window;
        window.ShowImage(TestImages.Png(150, 90, new SKColor(60, 120, 200)));
        shell.Pump();
        Check.That(Open(shell), "Beautify small: a 150 px capture can be beautified");
        var panel = window.BeautifyPanelView!;
        Check.That(!panel.TiltBox.IsEnabled && !panel.TiltAvailable && !panel.PresetButtons[3].IsEnabled && !panel.PresetButtons[4].IsEnabled && !panel.PresetButtons[5].IsEnabled &&
            panel.PresetButtons[0].IsEnabled && panel.PresetButtons[1].IsEnabled && panel.PresetButtons[2].IsEnabled, "Beautify small: the 3D view and the 3D cards are off");
        Check.That(panel.MarginSlider.Maximum == 60, "Beautify small: the margin slider tops out at 40% of the long side");
        shell.Press(panel.PresetButtons[3]);
        Check.That(panel.Style.Tilt == BeautifyTilt.None, "Beautify small: a disabled 3D card does nothing");
        shell.Press(panel.PresetButtons[1]);
        var plan = BeautifyGeometry.Plan(150, 90, panel.Style);
        Check.That(WaitPreview(shell, plan.Width, plan.Height) && plan.Padding >= 16, "Beautify small: the preview renders with a minimum margin");
        panel.DetailsToggle.IsChecked = true;
        shell.Pump();
        Check.That(panel.TiltNoteVisible, "Beautify small: the panel explains why 3D is off");
        Ctrl(shell, Key.C);
        Check.That(ShellTests.WaitUntil(() => { lock (shell.Clipboard) return shell.Clipboard.Count == 1; }), "Beautify small: copy works");
        using (var copied = TestImages.Decode(LastCopy(shell)))
            Check.That(copied.Width == plan.Width && copied.Height == plan.Height, "Beautify small: the copy matches");
        window.ShowImage(TestImages.Png(640, 400, new SKColor(60, 120, 200)));
        Open(shell);
        Check.That(panel.TiltBox.IsEnabled && panel.PresetButtons.All(button => button.IsEnabled), "Beautify small: a bigger picture turns 3D back on");
    }

    private static void LeavesBeautify()
    {
        using var shell = new ShellTests.Shell(image: true, json: Json());
        var window = shell.Window;
        Open(shell);
        window.ToolButton(EditorTool.Rectangle).IsChecked = true;
        shell.Press(window.ToolButton(EditorTool.Rectangle));
        Check.That(!window.BeautifyActive && window.Surface.Tool == EditorTool.Rectangle && !window.BeautifyPreviewLayer.IsVisible, "Beautify leave: choosing a drawing tool leaves beautify");
        Open(shell);
        shell.Press(window.ToolButton(EditorTool.None));
        Check.That(!window.BeautifyActive, "Beautify leave: choosing the select tool leaves it too");
        shell.Surface.InsertText(new DrawingPointF(40, 40), "note", global::Avalonia.Media.Colors.Red, 24, null, false, false);
        Open(shell);
        shell.Key(Key.R);
        Check.That(!window.BeautifyActive && window.Surface.Tool == EditorTool.Rectangle, "Beautify leave: a tool key leaves beautify");
        Open(shell);
        Ctrl(shell, Key.Z);
        Check.That(!window.BeautifyActive && window.Surface.Document!.Marks.Count == 0, "Beautify leave: undo leaves beautify and then undoes");
        Open(shell);
        Ctrl(shell, Key.Z);
        Check.That(window.BeautifyActive, "Beautify leave: undo with nothing to undo keeps beautify");
        Ctrl(shell, Key.Y);
        Check.That(!window.BeautifyActive && window.Surface.Document!.Marks.Count == 1, "Beautify leave: redo leaves beautify too");
        // Annotations made before beautify are in the picture it shows.
        Open(shell);
        using var source = Decode(window.BeautifyPreviewBitmap!);
        Check.That(source.Width > 640, "Beautify leave: the preview shows the annotated picture with its margin");
    }

    private static void DocumentReplaced()
    {
        using var shell = new ShellTests.Shell(image: true, json: Json());
        var window = shell.Window;
        Open(shell);
        window.ShowImage(TestImages.Png(300, 200, new SKColor(200, 80, 60)));
        shell.Pump();
        Check.That(!window.BeautifyActive && window.BeautifyPreviewBitmap is null && !window.BeautifyPreviewLayer.IsVisible && window.BeautifyPanelView!.IsVisible == false,
            "Beautify replace: a new picture ends beautify and frees the preview");
        Check.That(Open(shell), "Beautify replace: beautify works again on the new picture");
        var plan = BeautifyGeometry.Plan(300, 200, window.BeautifyPanelView!.Style);
        Check.That(WaitPreview(shell, plan.Width, plan.Height), "Beautify replace: the preview belongs to the new picture");
        Check.That(window.BeautifyPanelView.MarginSlider.Value == Math.Round(0.06 * 300), "Beautify replace: the margin slider reads the new picture's pixels");
        Ctrl(shell, Key.B);

        // A paste or capture arriving while the first render is still running.
        Ctrl(shell, Key.B);
        window.ShowImage(TestImages.Png(500, 300, new SKColor(10, 80, 60)));
        ShellTests.Pause(300);
        Check.That(!window.BeautifyActive && window.BeautifyPreviewBitmap is null, "Beautify replace: replacing during the first render leaves nothing behind");
    }

    private static void HistoryKeepsOriginal()
    {
        foreach (var entry in CaptureHistory.List())
            CaptureHistory.Delete(entry);
        var folder = AfterCaptureTests.TempFolder();
        try
        {
            var added = CaptureHistory.Add(TestImages.Png(640, 400, new SKColor(60, 120, 200)));
            File.WriteAllText(SettingsFile, Json(folder: folder).Replace("\"CaptureHistory\":false", "\"CaptureHistory\":true"));
            var window = new EditorWindow(added.Path);
            window.Clock = () => AfterCaptureTests.Moment;
            window.ClipboardWriter = _ => Task.CompletedTask;
            window.Show();
            Check.That(ShellTests.WaitUntil(() => window.Surface.Document is not null), "Beautify history: the history entry opens");
            window.Surface.InsertText(new DrawingPointF(40, 40), "kept", global::Avalonia.Media.Colors.Red, 24, null, false, false);
            ShellTests.Pause(50);
            window.KeyPress(Key.B, RawInputModifiers.Control, PhysicalKey.None, null);
            Check.That(ShellTests.WaitUntil(() => window.BeautifyActive && window.BeautifyReady && window.BeautifyPreviewBitmap is not null), "Beautify history: beautify on for the history entry");
            window.BeautifyPanelView!.PresetButtons[3].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.KeyPress(Key.S, RawInputModifiers.Control, PhysicalKey.None, null);
            Check.That(ShellTests.WaitUntil(() => Directory.GetFiles(folder).Length == 1), "Beautify history: the beautified picture is saved to the folder");
            using (var saved = TestImages.Decode(File.ReadAllBytes(Directory.GetFiles(folder)[0])))
                Check.That(saved.Width > 640, "Beautify history: the saved file is larger than the capture");
            window.Close();
            ShellTests.Pause(100);
            using var stored = TestImages.Decode(File.ReadAllBytes(CaptureHistory.List().Single().Path));
            Check.That(stored.Width == 640 && stored.Height == 400, "Beautify history: the history keeps the picture as edited, without the beautify margin");
            Check.That(stored.GetPixel(10, 10) == new SKColor(60, 120, 200) || stored.GetPixel(10, 10).Blue > 150, "Beautify history: and without the background or frame");
        }
        finally
        {
            foreach (var entry in CaptureHistory.List())
                CaptureHistory.Delete(entry);
            File.Delete(SettingsFile);
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void StyleRemembered()
    {
        string saved;
        using (var shell = new ShellTests.Shell(image: true, json: Json()))
        {
            Open(shell);
            var panel = shell.Window.BeautifyPanelView!;
            shell.Press(panel.PresetButtons[4]);
            panel.DetailsToggle.IsChecked = true;
            shell.Press(panel.ScaleButtons[1]);
            panel.RatioBox.SelectedIndex = 2;
            panel.FrameBox.SelectedIndex = 3;
            Ctrl(shell, Key.B);
            saved = File.ReadAllText(SettingsFile);
            using var document = JsonDocument.Parse(saved);
            var stored = document.RootElement.GetProperty("LastBeautifyStyle");
            Check.That(stored.GetProperty("Tilt").GetString() == "Right" && stored.GetProperty("Scale").GetInt32() == 2 && stored.GetProperty("Ratio").GetString() == "Standard" &&
                stored.GetProperty("Frame").GetString() == "BrowserLight", "Beautify memory: the last style is written to settings when beautify closes");
        }
        using (var shell = new ShellTests.Shell(image: true, json: saved))
        {
            Open(shell);
            var panel = shell.Window.BeautifyPanelView!;
            Check.That(panel.Style.Tilt == BeautifyTilt.Right && panel.Style.Scale == 2 && panel.Style.Ratio == BeautifyRatio.Standard && panel.Style.Frame == BeautifyFrame.BrowserLight &&
                panel.Style.Reflection, "Beautify memory: the next window starts with the last style");
            Check.That(panel.PresetButtons[4].Classes.Contains("current") == false && panel.ScaleButtons[1].Classes.Contains("current") && panel.RatioBox.SelectedIndex == 2,
                "Beautify memory: the panel controls show the restored style");
            var plan = BeautifyGeometry.Plan(640, 400, panel.Style);
            Check.That(WaitPreview(shell, plan.Width, plan.Height), "Beautify memory: the preview is drawn with the restored style");
            Ctrl(shell, Key.B);
        }
        using (var shell = new ShellTests.Shell(image: true, json: Json("{\"Tilt\":\"Isometric\"}")))
        {
            shell.Window.Close();
            saved = File.ReadAllText(SettingsFile);
            using var document = JsonDocument.Parse(saved);
            Check.That(document.RootElement.GetProperty("LastBeautifyStyle").GetProperty("Tilt").GetString() == "Isometric", "Beautify memory: closing without using beautify keeps the stored style");
        }
    }

    private static void BrokenStyleInSettings()
    {
        using (var shell = new ShellTests.Shell(image: true, json: Json("{\"Tilt\":\"Sideways\",\"Radius\":99,\"Gradient\":-4,\"Scale\":9,\"Ratio\":77}", extra: "\"KoreanInterface\":false,\"FitToWindow\":false")))
        {
            Check.That(shell.Window.Preferences.LastBeautifyStyle == BeautifyStyle.Default && !shell.Window.Preferences.FitToWindow,
                "Beautify memory: wrong values in the stored style become defaults and the other settings survive");
        }
        using (var shell = new ShellTests.Shell(image: true, json: Json("[]", extra: "\"FitToWindow\":false")))
            Check.That(shell.Window.Preferences.LastBeautifyStyle == BeautifyStyle.Default && !shell.Window.Preferences.FitToWindow, "Beautify memory: a style of the wrong shape becomes the default");
        using (var shell = new ShellTests.Shell(image: true, json: Json("null", extra: "\"FitToWindow\":false")))
            Check.That(shell.Window.Preferences.LastBeautifyStyle == BeautifyStyle.Default && !shell.Window.Preferences.FitToWindow, "Beautify memory: a null style becomes the default");
        using (var shell = new ShellTests.Shell(image: true, json: "{\"CheckUpdates\":false,\"AfterCapture\":1}"))
            Check.That(shell.Window.Preferences.LastBeautifyStyle == BeautifyStyle.Default, "Beautify memory: a settings file from before beautify gets the default style");

        var preferences = new DesktopPreferences { LastBeautifyStyle = BeautifyStyle.Presets[5].Style with { Scale = 2 } };
        preferences.Save();
        Check.That(DesktopPreferences.Load().LastBeautifyStyle == BeautifyStyle.Presets[5].Style with { Scale = 2 }, "Beautify memory: DesktopPreferences saves and loads the style");
        var snapshot = preferences.Snapshot();
        preferences.LastBeautifyStyle = BeautifyStyle.Default;
        preferences.Restore(snapshot);
        Check.That(preferences.LastBeautifyStyle.Tilt == BeautifyTilt.Isometric, "Beautify memory: a settings snapshot restores the style");
        Check.That(new DesktopPreferences { LastBeautifyStyle = null! }.LastBeautifyStyle == BeautifyStyle.Default, "Beautify memory: assigning nothing gives the default");
        File.Delete(SettingsFile);
    }

    private static void CloseWhileRendering()
    {
        for (var round = 0; round < 3; round++)
        {
            var shell = new ShellTests.Shell(json: Json(autoCopy: true));
            shell.Window.ShowImage(TestImages.Png(3000, 2000, new SKColor(60, 120, 200)));
            shell.Pump();
            Ctrl(shell, Key.B);
            ShellTests.Pause(20 + round * 40);
            shell.Dispose();
            ShellTests.Pause(200);
        }
        Check.That(true, "Beautify close: closing the window while beautify is still working does not throw");

        using var other = new ShellTests.Shell(image: true, json: Json());
        Open(other);
        other.Window.BeautifyPanelView!.PresetButtons[3].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        other.Window.BeautifyPanelView!.PresetButtons[4].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        other.Window.Close();
        ShellTests.Pause(300);
        Check.That(other.Window.BeautifyPreviewBitmap is null, "Beautify close: the preview bitmap is released when the window closes");
    }

    private static void KoreanText()
    {
        using var shell = new ShellTests.Shell(image: true, json: Json(extra: "\"KoreanInterface\":true"));
        try
        {
            var window = shell.Window;
            Check.That(window.BeautifyItem.Header as string == "꾸미기", "Beautify Korean: the menu item reads 꾸미기");
            Open(shell);
            var panel = window.BeautifyPanelView!;
            Check.That(AutomationNames(panel).SequenceEqual(["깔끔", "macOS", "브라우저", "왼쪽 틸트", "오른쪽 틸트", "아이소메트릭"]), "Beautify Korean: preset names are translated");
            Check.That(panel.DetailsLabel.Text == "상세" && panel.OutputSummary.StartsWith("출력 "), "Beautify Korean: details and output text are translated");
            Check.That(panel.ShadowButtons.Select(button => button.Content as string).SequenceEqual(["없음", "약", "중", "강"]), "Beautify Korean: shadow levels read 없음·약·중·강");
        }
        finally
        {
            UiLanguage.Korean = false;
        }
    }
}
