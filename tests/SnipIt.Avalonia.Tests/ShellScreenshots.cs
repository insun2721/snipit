using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Threading;
using SkiaSharp;
using SnipIt.Desktop;
using DrawingPointF = System.Drawing.PointF;

namespace SnipIt.Avalonia.Tests;

// Renders the shell headlessly into PNG files for a visual check. Only runs when SNIPIT_SHELL_SCREENSHOTS names a folder.
internal static class ShellScreenshots
{
    internal static void Run()
    {
        var folder = Environment.GetEnvironmentVariable("SNIPIT_SHELL_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(folder))
        {
            Console.WriteLine("SKIP shell screenshots (set SNIPIT_SHELL_SCREENSHOTS to a folder to write them)");
            return;
        }
        Directory.CreateDirectory(folder);
        foreach (var theme in new[] { "Light", "Dark" })
        {
            Home(folder, theme);
            DocumentWithArrow(folder, theme);
            SelectedAnnotation(folder, theme);
            Narrow(folder, theme);
            ColorFlyout(folder, theme);
        }
        Check.That(Directory.GetFiles(folder, "*.png").Length >= 8, "Screenshots: eight files were written to " + folder);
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

    private static void AddHistory()
    {
        foreach (var hue in new[] { 20f, 140f, 210f, 280f, 330f, 80f })
        {
            var entry = CaptureHistory.Add(Sample(480, 300, hue));
            File.SetCreationTimeUtc(entry.Path, DateTime.UtcNow.AddMinutes(-hue));
        }
    }

    private static void ClearHistory()
    {
        foreach (var entry in CaptureHistory.List())
            CaptureHistory.Delete(entry);
    }

    // Thumbnails decode on a worker and need the dispatcher to land; give them a moment.
    private static void Settle(ShellTests.Shell shell)
    {
        ShellTests.Pause(500);
        shell.Pump();
    }

    private static void Save(ShellTests.Shell shell, string folder, string name)
    {
        Settle(shell);
        var frame = shell.Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered for " + name);
        using (var file = File.Create(Path.Combine(folder, name + ".png")))
            frame.Save(file, new PngBitmapEncoderOptions());
        Console.WriteLine("  wrote " + name + ".png");
    }

    private static string Json(string theme) => $$"""{"CheckUpdates":false,"Theme":"{{theme}}"}""";

    private static void Home(string folder, string theme)
    {
        ClearHistory();
        AddHistory();
        using var shell = new ShellTests.Shell(json: Json(theme));
        shell.Window.Width = 1100;
        shell.Window.Height = 740;
        Save(shell, folder, $"a-home-{theme.ToLowerInvariant()}");
        ClearHistory();
    }

    private static void DocumentWithArrow(string folder, string theme)
    {
        ClearHistory();
        AddHistory();
        using var shell = new ShellTests.Shell(image: false, json: Json(theme));
        shell.Window.Width = 1100;
        shell.Window.Height = 740;
        shell.Window.ShowImage(Sample(900, 560, 200));
        var document = shell.Surface.Document!;
        document.Add(Annotation.Create(EditorTool.Rectangle, [new DrawingPointF(90, 90), new DrawingPointF(470, 300)], AnnotationPalette.Swatches[0].Value, 4, false)!);
        document.Add(Annotation.CreateStep(new DrawingPointF(90, 90), AnnotationPalette.Swatches[1].Value, 6, 1));
        shell.Surface.SetTool(EditorTool.None);
        shell.Key(Key.A);
        var entries = CaptureHistory.List();
        shell.Window.Strip.OpenPath = entries[1].Path;
        shell.Window.Strip.TilePressed(entries[3], KeyModifiers.Control);
        shell.Window.Strip.TilePressed(entries[4], KeyModifiers.Control);
        Save(shell, folder, $"b-arrow-filmstrip-{theme.ToLowerInvariant()}");
        ClearHistory();
    }

    private static void SelectedAnnotation(string folder, string theme)
    {
        ClearHistory();
        AddHistory();
        using var shell = new ShellTests.Shell(image: false, json: Json(theme));
        shell.Window.Width = 1100;
        shell.Window.Height = 740;
        shell.Window.ShowImage(Sample(900, 560, 200));
        var document = shell.Surface.Document!;
        document.Add(Annotation.Create(EditorTool.Rectangle, [new DrawingPointF(90, 90), new DrawingPointF(470, 300)], AnnotationPalette.Swatches[0].Value, 4, false)!);
        document.Add(Annotation.CreateStep(new DrawingPointF(90, 90), AnnotationPalette.Swatches[1].Value, 6, 1));
        shell.Surface.SetTool(EditorTool.None);
        shell.Pump();
        shell.Click(90, 200);
        Save(shell, folder, $"c-selected-{theme.ToLowerInvariant()}");
        ClearHistory();
    }

    private static void ColorFlyout(string folder, string theme)
    {
        ClearHistory();
        using var shell = new ShellTests.Shell(image: false, json: Json(theme));
        shell.Window.Width = 1100;
        shell.Window.Height = 560;
        shell.Window.ShowImage(Sample(900, 560, 200));
        shell.Key(Key.R);
        var flyout = (Flyout)shell.Window.CustomColorButton.Flyout!;
        flyout.ShowAt(shell.Window.CustomColorButton);
        shell.Pump();
        var input = ((StackPanel)flyout.Content!).Children.OfType<TextBox>().Single();
        input.Text = "zzz";
        shell.Pump();
        ((StackPanel)flyout.Content!).Children.OfType<Button>().Single().RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Save(shell, folder, $"e-color-flyout-{theme.ToLowerInvariant()}");
        flyout.Hide();
    }

    private static void Narrow(string folder, string theme)
    {
        ClearHistory();
        AddHistory();
        using var shell = new ShellTests.Shell(image: false, json: Json(theme));
        shell.Window.Width = 760;
        shell.Window.Height = 560;
        shell.Window.ShowImage(Sample(900, 560, 200));
        shell.Surface.Document!.Add(Annotation.Create(EditorTool.Rectangle, [new DrawingPointF(90, 90), new DrawingPointF(470, 300)],
            AnnotationPalette.Swatches[0].Value, 4, false)!);
        shell.Key(Key.T);
        shell.Pump();
        Save(shell, folder, $"d-narrow-text-{theme.ToLowerInvariant()}");
        ClearHistory();
    }
}
