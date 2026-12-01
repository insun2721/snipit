using Avalonia.Headless;
using Avalonia.Media.Imaging;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Writes real beautify output and headless editor frames to a folder for a visual check.
// Only runs when SNIPIT_BEAUTIFY_SCREENSHOTS names a folder; SNIPIT_BEAUTIFY_SAMPLE can point at a screenshot to dress up.
internal static class BeautifyScreenshots
{
    internal static string? Folder
    {
        get
        {
            var folder = Environment.GetEnvironmentVariable("SNIPIT_BEAUTIFY_SCREENSHOTS");
            return string.IsNullOrWhiteSpace(folder) ? null : folder;
        }
    }

    // An application-window-like picture: title bar, sidebar, text lines and a chart, so frames and tilt can be judged.
    internal static SKBitmap Sample(int width = 1160, int height = 720)
    {
        if (Environment.GetEnvironmentVariable("SNIPIT_BEAUTIFY_SAMPLE") is { Length: > 0 } path && File.Exists(path) && SKBitmap.Decode(path) is { } custom)
            return custom;
        var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(0xF5, 0xF7, 0xFA));
        using var fill = new SKPaint { IsAntialias = true };
        using var font = new SKFont { Size = height / 34f };
        using var bold = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default, height / 28f);
        fill.Color = SKColors.White;
        canvas.DrawRect(0, 0, width, height / 11f, fill);
        fill.Color = new SKColor(0x1B, 0x64, 0xDA);
        canvas.DrawRoundRect(width * 0.02f, height * 0.025f, width * 0.1f, height * 0.05f, 8, 8, fill);
        fill.Color = new SKColor(0x19, 0x1F, 0x28);
        canvas.DrawText("Quarterly report", width * 0.15f, height * 0.065f, bold, fill);
        fill.Color = new SKColor(0xE8, 0xEE, 0xF6);
        canvas.DrawRect(0, height / 11f, width * 0.2f, height, fill);
        for (var row = 0; row < 7; row++)
        {
            fill.Color = row == 1 ? new SKColor(0xD0, 0xE2, 0xFF) : new SKColor(0xE8, 0xEE, 0xF6);
            canvas.DrawRoundRect(width * 0.015f, height * (0.15f + row * 0.075f), width * 0.17f, height * 0.055f, 6, 6, fill);
            fill.Color = new SKColor(0x48, 0x60, 0x7E);
            canvas.DrawText("Menu item " + (row + 1), width * 0.03f, height * (0.19f + row * 0.075f), font, fill);
        }
        string[] lines = ["Revenue up 12% year over year", "Active users 48,200", "Churn down to 2.1%", "New regions: Seoul, Tokyo, Austin"];
        for (var index = 0; index < lines.Length; index++)
        {
            fill.Color = new SKColor(0x19, 0x1F, 0x28);
            canvas.DrawText(lines[index], width * 0.25f, height * (0.2f + index * 0.07f), font, fill);
        }
        var bars = new[] { 0.35f, 0.5f, 0.42f, 0.7f, 0.62f, 0.85f };
        for (var index = 0; index < bars.Length; index++)
        {
            fill.Color = index == bars.Length - 1 ? new SKColor(0x1B, 0x64, 0xDA) : new SKColor(0x8F, 0xB6, 0xF5);
            var barHeight = height * 0.3f * bars[index];
            canvas.DrawRoundRect(width * (0.27f + index * 0.1f), height * 0.92f - barHeight, width * 0.07f, barHeight, 6, 6, fill);
        }
        return bitmap;
    }

    private static void Write(string folder, string name, SKBitmap bitmap)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), data.ToArray());
        Console.WriteLine("  wrote " + name + ".png");
    }

    internal static void Run()
    {
        if (Folder is not { } folder)
        {
            Console.WriteLine("SKIP beautify screenshots (set SNIPIT_BEAUTIFY_SCREENSHOTS to a folder to write them)");
            return;
        }
        Directory.CreateDirectory(folder);
        Outputs(folder);
        foreach (var theme in new[] { "Light", "Dark" })
            Editor(folder, theme);
    }


    // The editor with the beautify panel open, as the window renders it.
    private static void Editor(string folder, string theme)
    {
        var lower = theme.ToLowerInvariant();
        using var shell = new ShellTests.Shell(json: $$"""{"CheckUpdates":false,"AfterCapture":1,"AutoCopyEdits":false,"Theme":"{{theme}}"}""");
        var window = shell.Window;
        window.Width = 1280;
        window.Height = 820;
        using (var source = Sample())
        using (var encoded = source.Encode(SKEncodedImageFormat.Png, 100))
            window.ShowImage(encoded.ToArray());
        shell.Pump();
        window.BeautifyHost.Transitions = null;
        window.ToggleBeautify();
        ShellTests.WaitUntil(() => window.BeautifyReady && window.BeautifyPreviewBitmap is not null);
        var panel = window.BeautifyPanelView!;
        ShellTests.WaitUntil(() => panel.PresetImages.All(image => image.Source is not null));
        Frame(shell, folder, "editor-presets-" + lower);

        shell.Press(panel.PresetButtons[3]);
        panel.DetailsToggle.IsChecked = true;
        window.Height = 1180;
        var plan = BeautifyGeometry.Plan(1160, 720, panel.Style);
        ShellTests.WaitUntil(() => window.BeautifyPreviewBitmap is { } bitmap && bitmap.PixelSize.Width > 0 && Math.Abs(bitmap.PixelSize.Width - plan.Width) < 4);
        Frame(shell, folder, "editor-details-tilt-" + lower);
    }

    private static void Frame(ShellTests.Shell shell, string folder, string name)
    {
        ShellTests.Pause(400);
        shell.Pump();
        var frame = shell.Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered for " + name);
        using (var file = File.Create(Path.Combine(folder, name + ".png")))
            frame.Save(file, new PngBitmapEncoderOptions());
        Console.WriteLine("  wrote " + name + ".png");
    }

    // The real output of every preset, as copy and save would produce it.
    private static void Outputs(string folder)
    {
        using var source = Sample();
        var results = new List<SKBitmap>();
        try
        {
            foreach (var preset in BeautifyStyle.Presets)
            {
                var png = BeautifyOutput.RenderPng(source, preset.Style);
                var bitmap = SKBitmap.Decode(png);
                results.Add(bitmap);
                File.WriteAllBytes(Path.Combine(folder, "output-" + preset.Key + ".png"), png);
                Console.WriteLine($"  wrote output-{preset.Key}.png ({bitmap.Width}x{bitmap.Height})");
            }
            using var left = BeautifyRenderer.Render(source, BeautifyStyle.Presets[3].Style);
            var plan = BeautifyGeometry.Plan(source.Width, source.Height, BeautifyStyle.Presets[3].Style);
            var zoom = SKRectI.Create(0, (int)(plan.CardBounds.Bottom - plan.CardBounds.Height * 0.25f), left.Width, (int)(plan.CardBounds.Height * 0.25f + plan.ReflectionExtent + plan.Padding * 0.6f));
            using var crop = new SKBitmap();
            left.ExtractSubset(crop, zoom);
            Write(folder, "reflection-zoom", crop.Copy());

            const int cell = 640;
            using var sheet = new SKBitmap(cell * 3 + 40, (int)(cell * 0.7) * 2 + 30);
            using (var canvas = new SKCanvas(sheet))
            {
                canvas.Clear(SKColors.White);
                for (var index = 0; index < results.Count; index++)
                {
                    var scale = Math.Min((cell - 10f) / results[index].Width, (cell * 0.7f - 10) / results[index].Height);
                    var width = results[index].Width * scale;
                    var height = results[index].Height * scale;
                    using var image = SKImage.FromBitmap(results[index]);
                    canvas.DrawImage(image, SKRect.Create(10 + index % 3 * (cell + 10) + (cell - width) / 2, 10 + index / 3 * (cell * 0.7f + 10) + (cell * 0.7f - height) / 2, width, height),
                        new SKSamplingOptions(SKCubicResampler.Mitchell));
                }
            }
            Write(folder, "sheet", sheet);
        }
        finally
        {
            foreach (var bitmap in results)
                bitmap.Dispose();
        }
        Check.That(Directory.GetFiles(folder, "output-*.png").Length >= 6, "Screenshots: six preset outputs were written to " + folder);
    }
}
