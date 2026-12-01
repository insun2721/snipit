using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;
using SnipIt.Desktop;
using DrawingRectangle = System.Drawing.Rectangle;
using PointF = System.Drawing.PointF;

namespace SnipIt.Avalonia.Tests;

// The preview bitmaps are filled straight from Skia pixels (no PNG round trip); their content must still match the export.
internal static class PreviewBitmapTests
{
    internal static void Run()
    {
        OpenCopiesPixels();
        PremultipliedAlphaSurvivesOpen();
        EditedPreviewMatchesExport();
        PreviewWithoutAnnotation();
        PreviewsAreIndependentOfTheDocumentLifetime();
    }

    private static byte[] Raw(Bitmap bitmap)
    {
        var stride = bitmap.PixelSize.Width * 4;
        var buffer = new byte[stride * bitmap.PixelSize.Height];
        var native = Marshal.AllocHGlobal(buffer.Length);
        try
        {
            bitmap.CopyPixels(new PixelRect(bitmap.PixelSize), native, buffer.Length, stride);
            Marshal.Copy(native, buffer, 0, buffer.Length);
        }
        finally
        {
            Marshal.FreeHGlobal(native);
        }
        return buffer;
    }

    // Raw premultiplied BGRA bytes of a decoded PNG.
    private static byte[] Raw(byte[] png)
    {
        using var bitmap = SKBitmap.Decode(png);
        using var converted = bitmap.Copy(SKColorType.Bgra8888);
        return converted.GetPixelSpan().ToArray();
    }

    private static int MaxDifference(byte[] a, byte[] b)
    {
        if (a.Length != b.Length)
            return int.MaxValue;
        var most = 0;
        for (var index = 0; index < a.Length; index++)
            most = Math.Max(most, Math.Abs(a[index] - b[index]));
        return most;
    }

    private static byte[] Gradient(int width, int height, byte alpha = 255)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                bitmap.SetPixel(x, y, new SKColor((byte)(x * 255 / width), (byte)(y * 255 / height), (byte)((x + y) % 256), alpha));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void OpenCopiesPixels()
    {
        var png = Gradient(97, 61);
        using var document = EditorDocument.Open(png);
        Check.That(document.Preview is WriteableBitmap && document.Preview.PixelSize == new PixelSize(97, 61),
            "Preview: the document preview is a bitmap of the source size");
        Check.That(Math.Abs(document.Preview.Dpi.X - 96) < 0.01 && document.Preview.Size.Width == 97,
            "Preview: 96 dpi, so one preview pixel is one document pixel");
        Check.Equal(0, MaxDifference(Raw(document.Preview), Raw(png)), "Preview: pixels are copied exactly from the decoded image (odd width, row padding safe)");
    }

    private static void PremultipliedAlphaSurvivesOpen()
    {
        var png = Gradient(40, 30, alpha: 128);
        using var document = EditorDocument.Open(png);
        Check.Equal(0, MaxDifference(Raw(document.Preview), Raw(png)), "Preview: a translucent image keeps its premultiplied pixels");
    }

    private static EditorDocument Busy()
    {
        var document = EditorDocument.Open(Gradient(220, 160));
        document.Add(Annotation.Create(EditorTool.Rectangle, [new PointF(20, 20), new PointF(120, 90)], Colors.Red, 5, false)!);
        document.Add(Annotation.Create(EditorTool.Mosaic, [new PointF(100, 60), new PointF(200, 140)], Colors.Red, 4, false)!);
        document.Add(Annotation.Create(EditorTool.Blur, [new PointF(10, 100), new PointF(80, 150)], Colors.Red, 4, false)!);
        document.Add(Annotation.CreateStep(new PointF(160, 40), Colors.Blue, 6, 7));
        document.Add(new Annotation([new PointF(30, 120)], Colors.Green, StrokeWidth: 22, Effect: EditorTool.Text, Text: "Hi"));
        document.Add(Annotation.Create(EditorTool.Highlight, [new PointF(10, 10), new PointF(200, 12)], Colors.Red, 4, false)!);
        return document;
    }

    private static void EditedPreviewMatchesExport()
    {
        using var document = Busy();
        var exported = Raw(document.Export(new DrawingRectangle(0, 0, 220, 160)));
        var preview = document.RasterPreview;
        Check.That(preview is WriteableBitmap && preview.PixelSize == new PixelSize(220, 160) && ReferenceEquals(preview, document.RasterPreview),
            "Raster preview: full-size bitmap, cached until the document changes");
        Check.That(MaxDifference(Raw(preview), exported) <= 1,
            "Raster preview: the pixels match the exported image (annotations, step marker, text, mosaic, blur)");

        document.Add(Annotation.Create(EditorTool.Line, [new PointF(0, 0), new PointF(50, 50)], Colors.Red, 3, false)!);
        Check.That(!ReferenceEquals(preview, document.RasterPreview) &&
            MaxDifference(Raw(document.RasterPreview), Raw(document.Export(new DrawingRectangle(0, 0, 220, 160)))) <= 1,
            "Raster preview: an edit renders a new preview that matches the new export");
    }

    private static void PreviewWithoutAnnotation()
    {
        using var document = Busy();
        foreach (var index in new[] { 0, 1, 3, 4 })
        {
            var skipped = document.Marks[index];
            using var without = document.CreateRasterPreviewWithout(skipped);
            var actual = Raw(without);
            document.RemoveAt(index);
            var expected = Raw(document.Export(new DrawingRectangle(0, 0, 220, 160)));
            document.Undo();
            Check.That(MaxDifference(actual, expected) <= 1, $"Preview without: leaving out annotation {index} equals the export without it");
        }
        Check.That(ReferenceEquals(document.Marks[0], document.Marks[0]) && document.Marks.Count == 6 && document.CanUndo,
            "Preview without: the document itself is not changed");
    }

    private static void PreviewsAreIndependentOfTheDocumentLifetime()
    {
        Bitmap preview;
        using (var document = Busy())
            preview = document.CreateRasterPreviewWithout(document.Marks[0]);
        Check.That(Raw(preview).Length == 220 * 160 * 4, "Preview without: the bitmap stays valid after the document is disposed");
        preview.Dispose();
    }
}
