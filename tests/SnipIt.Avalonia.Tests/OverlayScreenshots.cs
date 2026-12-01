using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Renders the quick card, a pin and the toasts headlessly for a visual check, on a neutral backdrop so the shadow shows.
// Only runs when SNIPIT_SHELL_SCREENSHOTS names a folder.
internal static class OverlayScreenshots
{
    private static bool dark;

    internal static void Run()
    {
        var folder = Environment.GetEnvironmentVariable("SNIPIT_SHELL_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(folder))
        {
            Console.WriteLine("SKIP overlay screenshots (set SNIPIT_SHELL_SCREENSHOTS to a folder to write them)");
            return;
        }
        Directory.CreateDirectory(folder);
        using var clock = new FakeClock();
        foreach (var theme in new[] { "Light", "Dark" })
        {
            AppTheme.Apply(theme);
            dark = theme == AppTheme.Dark;
            QuickCard(folder, theme);
            Pin(folder, theme);
            Toasts(folder, theme);
        }
        AppTheme.Apply(AppTheme.Auto);
        Check.That(Directory.GetFiles(folder, "*.png").Length >= 12, "Overlay screenshots: files were written to " + folder);
    }

    private static byte[] Sample(int width, int height, float hue)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using (var paint = new SKPaint())
        {
            paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height),
                [SKColor.FromHsv(hue, 45, 95), SKColor.FromHsv((hue + 60) % 360, 55, 80)], SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, width, height, paint);
        }
        using var card = new SKPaint { Color = new SKColor(255, 255, 255, 235), IsAntialias = true };
        canvas.DrawRoundRect(width * 0.12f, height * 0.18f, width * 0.5f, height * 0.42f, 10, 10, card);
        using var ink = new SKPaint { Color = new SKColor(30, 40, 60), IsAntialias = true };
        using var font = new SKFont { Size = Math.Max(10, width / 22f) };
        canvas.DrawText("Quarterly report", width * 0.16f, height * 0.34f, font, ink);
        canvas.DrawText("Revenue up 12%", width * 0.16f, height * 0.46f, font, ink);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // The headless frame has no alpha, so the transparent margin of these windows is given a desktop-like backdrop
    // for the picture; on a real desktop it is transparent and only the shadow shows there.
    private static void Save(TopLevel window, string folder, string name, bool backdrop)
    {
        if (backdrop && window is Window plain)
            plain.Background = new global::Avalonia.Media.SolidColorBrush(dark
                ? global::Avalonia.Media.Color.FromRgb(0x2B, 0x31, 0x3A) : global::Avalonia.Media.Color.FromRgb(0xB8, 0xC4, 0xD4));
        ShellTests.Pause(300);
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered for " + name);
        using (var file = File.Create(Path.Combine(folder, name + ".png")))
            frame.Save(file, new PngBitmapEncoderOptions());
        Console.WriteLine("  wrote " + name + ".png");
    }

    private static void QuickCard(string folder, string theme)
    {
        var name = theme.ToLowerInvariant();
        var card = new QuickCardWindow();
        card.SetCapture(Sample(900, 560, 200), copied: true);
        card.Show();
        Dispatcher.UIThread.RunJobs();
        card.UpdateLayout();
        Save(card, folder, $"a-quickcard-{name}", backdrop: true);
        card.ShowResult("Saved: SnipIt_2026-12-01_103000.png", error: false);
        card.UpdateLayout();
        Save(card, folder, $"a2-quickcard-saved-{name}", backdrop: true);
        card.ShowResult("SnipIt has no permission to save in D:\\Shots.", error: true);
        card.UpdateLayout();
        Save(card, folder, $"a3-quickcard-error-{name}", backdrop: true);
        card.Close();

        var small = new QuickCardWindow();
        small.SetCapture(Sample(220, 90, 20), copied: false);
        small.Show();
        small.UpdateLayout();
        Save(small, folder, $"a4-quickcard-small-notcopied-{name}", backdrop: true);
        small.Close();
    }

    private static void Pin(string folder, string theme)
    {
        var name = theme.ToLowerInvariant();
        var pin = new PinWindow(Sample(460, 300, 140), new PixelPoint(300, 200), null);
        pin.Show();
        Dispatcher.UIThread.RunJobs();
        pin.UpdateLayout();
        Save(pin, folder, $"b-pin-{name}", backdrop: true);
        pin.SetOpacity(0.6);
        pin.UpdateLayout();
        Save(pin, folder, $"b2-pin-opacity60-{name}", backdrop: true);
        pin.SetOpacity(1);
        pin.ZoomBy(-4, new PixelPoint(400, 300));
        pin.UpdateLayout();
        Save(pin, folder, $"b3-pin-zoomed-out-{name}", backdrop: true);
        pin.Close();
    }

    private static void Toasts(string folder, string theme)
    {
        var name = theme.ToLowerInvariant();
        using var shell = new ShellTests.Shell(json: $$"""{"CheckUpdates":false,"AfterCapture":1,"Theme":"{{theme}}"}""");
        shell.Window.Width = 1100;
        shell.Window.Height = 640;
        shell.Window.ShowImage(Sample(900, 560, 200));
        shell.Pump();
        shell.Window.Notify(ToastKind.Success, "Saved: SnipIt_2026-12-01_103000.png", [new ToastAction("Open folder", () => { })]);
        shell.Pump();
        Save(shell.Window, folder, $"c-toast-success-{name}", backdrop: false);
        shell.Window.ToastArea.Clear();

        shell.Window.Notify(ToastKind.Error, "Could not save the file in D:\\Shots.",
            [new ToastAction("Try again", () => { }), new ToastAction("Save as…", () => { })]);
        shell.Pump();
        Save(shell.Window, folder, $"d-toast-error-{name}", backdrop: false);

        shell.Window.Notify(ToastKind.Info, "Capture cancelled.");
        shell.Window.Notify(ToastKind.Success, "Copied to clipboard.");
        shell.Pump();
        Save(shell.Window, folder, $"e-toast-stack-{name}", backdrop: false);
        shell.Window.ToastArea.Clear();
    }
}
