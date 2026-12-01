using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Renders the region overlay and the countdown window headlessly for a visual check. The overlay gets a made-up desktop
// picture; nothing real is captured and no real overlay opens. Only runs when SNIPIT_OVERLAY_SCREENSHOTS names a folder.
[SupportedOSPlatform("windows")]
internal static class RegionOverlayScreenshots
{
    internal static void Run()
    {
        var folder = Environment.GetEnvironmentVariable("SNIPIT_OVERLAY_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(folder))
        {
            Console.WriteLine("SKIP region overlay screenshots (set SNIPIT_OVERLAY_SCREENSHOTS to a folder to write them)");
            return;
        }
        Directory.CreateDirectory(folder);
        Overlay(folder);
        foreach (var theme in new[] { "Light", "Dark" })
        {
            AppTheme.Apply(theme);
            Countdown(folder, theme.ToLowerInvariant(), theme == AppTheme.Dark);
        }
        AppTheme.Apply(AppTheme.Auto);
        Check.That(Directory.GetFiles(folder, "*.png").Length >= 12, "Region overlay screenshots: files were written to " + folder);
    }

    private static readonly PixelRect Desktop = new(0, 0, 1280, 800);

    // A made-up desktop: wallpaper gradient and two application windows with a title bar.
    private static byte[] DesktopPng()
    {
        using var bitmap = new SKBitmap(Desktop.Width, Desktop.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using (var paint = new SKPaint())
        {
            paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(Desktop.Width, Desktop.Height),
                [new SKColor(0x2E, 0x5E, 0x9E), new SKColor(0x8E, 0x5B, 0xA8)], SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, Desktop.Width, Desktop.Height, paint);
        }
        using var font = new SKFont { Size = 15 };
        using var ink = new SKPaint { Color = new SKColor(30, 40, 60), IsAntialias = true };
        void Window(float x, float y, float width, float height, string title, SKColor bar, string[] lines)
        {
            using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 70), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8) };
            canvas.DrawRect(x + 2, y + 6, width, height, shadow);
            using var body = new SKPaint { Color = new SKColor(250, 251, 253) };
            canvas.DrawRect(x, y, width, height, body);
            using var header = new SKPaint { Color = bar };
            canvas.DrawRect(x, y, width, 32, header);
            using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.DrawText(title, x + 12, y + 21, font, white);
            for (var line = 0; line < lines.Length; line++)
                canvas.DrawText(lines[line], x + 20, y + 64 + line * 26, font, ink);
        }
        Window(110, 90, 560, 380, "Quarterly report — Notes", new SKColor(0x1B, 0x64, 0xDA),
            ["Revenue up 12% on the quarter", "Open items", "  1. Send the summary to the team", "  2. Update the pricing page", "  3. Book the review meeting"]);
        Window(620, 250, 540, 400, "Team chat", new SKColor(0x0A, 0x8A, 0x5A),
            ["Anna: the build is green", "Ben: shipping the fix today", "Cara: can someone review #482?"]);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static DetectedWindow[] Windows =>
    [
        new(2, new PixelRect(620, 250, 540, 400), "Team chat", 300),
        new(1, new PixelRect(110, 90, 560, 380), "Quarterly report — Notes", 200),
    ];

    private static void Save(TopLevel window, string folder, string name)
    {
        Dispatcher.UIThread.RunJobs();
        ShellTests.Pause(150);
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered for " + name);
        using (var file = File.Create(Path.Combine(folder, name + ".png")))
            frame.Save(file, new PngBitmapEncoderOptions());
        Console.WriteLine("  wrote " + name + ".png");
    }

    private static void Overlay(string folder)
    {
        var png = DesktopPng();
        using var stream = new MemoryStream(png);
        using var preview = new Bitmap(stream);
        WindowsCaptureOverlay Open(bool adjust, PixelPoint pointer, out List<string> copied)
        {
            var log = new List<string>();
            copied = log;
            var overlay = WindowsCaptureOverlay.Create(new DesktopSnapshot(Desktop, png), preview, editOnEscape: false,
                new DesktopPreferences { AdjustBeforeConfirm = adjust }, Windows,
                new WindowsCaptureOverlay.Seams { CopyText = text => { log.Add(text); return Task.CompletedTask; }, InitialPointer = pointer });
            overlay.Show();
            Dispatcher.UIThread.RunJobs();
            overlay.UpdateLayout();
            return overlay;
        }
        Point At(WindowsCaptureOverlay overlay, int x, int y) => new(x - overlay.Position.X, y - overlay.Position.Y);

        // Window detection: the window under the pointer is outlined and named.
        var detect = Open(adjust: false, new PixelPoint(300, 200), out _);
        detect.MouseMove(At(detect, 300, 200));
        Save(detect, folder, "a-overlay-window-detect");
        detect.MouseMove(At(detect, 800, 400));
        Save(detect, folder, "a2-overlay-window-detect-chat");
        detect.Close();

        // Dragging: W × H above the area, the loupe with coordinates and HEX.
        var drag = Open(adjust: false, new PixelPoint(700, 300), out _);
        drag.MouseMove(At(drag, 700, 520));
        drag.MouseDown(At(drag, 700, 520), MouseButton.Left);
        drag.MouseMove(At(drag, 905, 610));
        Save(drag, folder, "b-overlay-selecting-size");
        drag.MouseMove(At(drag, 140, 120));
        Save(drag, folder, "b2-overlay-selecting-up-left");
        drag.MouseUp(At(drag, 140, 120), MouseButton.Left);
        drag.Close();

        // A selection at the top edge: the label moves inside.
        var top = Open(adjust: false, new PixelPoint(400, 6), out _);
        top.MouseMove(At(top, 400, 6));
        top.MouseDown(At(top, 400, 6), MouseButton.Left);
        top.MouseMove(At(top, 640, 120));
        Save(top, folder, "b3-overlay-label-inside-top-edge");
        top.MouseUp(At(top, 640, 120), MouseButton.Left);
        top.Close();

        // The loupe: HEX and the short note after C.
        var loupe = Open(adjust: false, new PixelPoint(640, 330), out var copied);
        loupe.MouseMove(At(loupe, 640, 330));
        Save(loupe, folder, "c-overlay-loupe-hex");
        loupe.KeyPress(Key.C, RawInputModifiers.None, PhysicalKey.None, null);
        Save(loupe, folder, "c2-overlay-loupe-copied");
        Check.That(copied.Count == 1 && copied[0].StartsWith('#') && copied[0].Length == 7, "Region overlay screenshots: C used the injected clipboard only");
        loupe.Close();

        // Adjust before confirm: handles and the new hint.
        var adjust = Open(adjust: true, new PixelPoint(300, 150), out _);
        adjust.MouseMove(At(adjust, 300, 150));
        adjust.MouseDown(At(adjust, 300, 150), MouseButton.Left);
        adjust.MouseMove(At(adjust, 560, 380));
        adjust.MouseUp(At(adjust, 560, 380), MouseButton.Left);
        Save(adjust, folder, "d-overlay-adjusting-handles");
        adjust.Close();

        // Adjust before confirm: a click on a window picks it and shows the handles instead of finishing.
        var picked = Open(adjust: true, new PixelPoint(300, 200), out _);
        picked.MouseMove(At(picked, 300, 200));
        picked.MouseDown(At(picked, 300, 200), MouseButton.Left);
        picked.MouseUp(At(picked, 300, 200), MouseButton.Left);
        Save(picked, folder, "g-overlay-adjust-after-window-click");
        picked.Close();

        // The idle overlay: the hint.
        var idle = Open(adjust: false, new PixelPoint(1200, 760), out _);
        idle.MouseMove(At(idle, 1200, 760));
        Save(idle, folder, "e-overlay-idle-hint");
        idle.Close();
    }

    private static void Countdown(string folder, string name, bool dark)
    {
        var window = new CountdownWindow(5);
        window.Background = new SolidColorBrush(dark ? Color.FromRgb(0x2B, 0x31, 0x3A) : Color.FromRgb(0xB8, 0xC4, 0xD4));
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Save(window, folder, $"f-countdown-{name}");
        window.Close();
    }
}
