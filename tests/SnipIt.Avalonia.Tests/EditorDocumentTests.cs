using Avalonia.Media;
using SkiaSharp;
using SnipIt.Desktop;
using DrawingRectangle = System.Drawing.Rectangle;
using PointF = System.Drawing.PointF;

namespace SnipIt.Avalonia.Tests;

internal static class EditorDocumentTests
{
    private static readonly SKColor White = SKColors.White;

    internal static void Run()
    {
        Open();
        AddUndoRedo();
        CropAndRestore();
        ExportPixels();
        Effects();
    }

    private static EditorDocument NewDocument() => EditorDocument.Open(TestImages.Png(100, 80, White));

    private static Annotation Rectangle() =>
        Annotation.Create(EditorTool.Rectangle, [new PointF(10, 10), new PointF(60, 50)], Colors.Red, 4, false)!;

    private static SKColor PixelAt(byte[] png, int x, int y)
    {
        using var bitmap = TestImages.Decode(png);
        return bitmap.GetPixel(x, y);
    }

    private static bool IsRed(SKColor color) => color.Red > 240 && color.Green < 20 && color.Blue < 20;

    private static void Open()
    {
        using var document = NewDocument();
        Check.Equal(new DrawingRectangle(0, 0, 100, 80), document.Region, "Open: region covers the whole image");
        Check.That(document.Preview.PixelSize.Width == 100 && document.Preview.PixelSize.Height == 80,
            "Open: preview bitmap has the source size");
        Check.That(!document.CanUndo && !document.CanRedo && document.Marks.Count == 0, "Open: no edit history");
        Check.That(!document.UseRasterPreview, "Open: vector preview is enough without effects");
        Check.That(PixelAt(document.Export(document.Region), 5, 5) == White, "Open: unedited export keeps source pixels");
        Check.Throws<InvalidDataException>(() => EditorDocument.Open([1, 2, 3, 4]), "Open: invalid bytes are rejected");
    }

    private static void AddUndoRedo()
    {
        using var document = NewDocument();
        document.Add(Rectangle());
        Check.That(document.Marks.Count == 1 && document.CanUndo && !document.CanRedo, "Add: annotation recorded as an undoable edit");

        Check.That(document.Undo() && document.Marks.Count == 0 && !document.CanUndo && document.CanRedo,
            "Undo: removes the annotation and enables redo");
        Check.That(!document.Undo(), "Undo: nothing left returns false");
        Check.That(document.Redo() && document.Marks.Count == 1 && document.CanUndo && !document.CanRedo,
            "Redo: restores the annotation");
        Check.That(!document.Redo(), "Redo: nothing left returns false");

        document.Undo();
        document.Add(Annotation.Create(EditorTool.Line, [new PointF(0, 0), new PointF(20, 20)], Colors.Blue, 2, false)!);
        Check.That(!document.CanRedo && document.Marks.Count == 1, "Add after undo discards the redo branch");

        var points = new List<PointF> { new(0, 0), new(30, 30) };
        document.Add(new Annotation(points, Colors.Red));
        points[1] = new PointF(99, 99);
        Check.That(document.Marks[^1].Points[1] == new PointF(30, 30), "Add: annotation points are copied");
    }

    private static void CropAndRestore()
    {
        using var document = NewDocument();
        var region = new DrawingRectangle(5, 5, 70, 60);
        document.Crop(region);
        Check.That(document.Region == region && document.CanUndo, "Crop: region updated as an undoable edit");

        document.Crop(region);
        document.Undo();
        Check.That(document.Region == new DrawingRectangle(0, 0, 100, 80) && !document.CanUndo,
            "Crop: repeating the same region adds no history, undo restores the full region");
        document.Redo();
        Check.That(document.Region == region, "Crop: redo reapplies the region");

        document.Add(Rectangle());
        document.Undo();
        document.Undo();
        Check.That(document.Region == new DrawingRectangle(0, 0, 100, 80) && !document.CanUndo && document.CanRedo,
            "Crop + annotation: undo walks back across both edits");
    }

    private static void ExportPixels()
    {
        using var document = NewDocument();
        document.Add(Rectangle());

        var full = document.Export(new DrawingRectangle(0, 0, 100, 80));
        Check.That(IsRed(PixelAt(full, 10, 20)), "Export: annotation changes pixels on its stroke");
        Check.That(PixelAt(full, 30, 30) == White, "Export: rectangle interior stays untouched");
        Check.That(PixelAt(full, 80, 70) == White, "Export: area away from the annotation stays untouched");

        document.Undo();
        Check.That(PixelAt(document.Export(new DrawingRectangle(0, 0, 100, 80)), 10, 20) == White,
            "Export: undo removes the annotation from output");
        document.Redo();

        document.Crop(new DrawingRectangle(5, 5, 70, 60));
        var cropped = document.Export(document.Region);
        using (var bitmap = TestImages.Decode(cropped))
            Check.That(bitmap.Width == 70 && bitmap.Height == 60, "Export: cropped output has the cropped size");
        Check.That(IsRed(PixelAt(cropped, 5, 15)), "Export: annotation is translated into the cropped output");
        Check.That(PixelAt(cropped, 65, 55) == White, "Export: cropped output keeps surrounding pixels");
    }

    private static byte[] Checkerboard(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                bitmap.SetPixel(x, y, (x + y) % 2 == 0 ? SKColors.Black : SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void Effects()
    {
        using var document = EditorDocument.Open(Checkerboard(100, 80));
        var before = document.Export(new DrawingRectangle(0, 0, 100, 80));
        Check.That(PixelAt(before, 25, 25) != PixelAt(before, 26, 25), "Mosaic setup: source alternates pixel by pixel");

        document.Add(Annotation.Create(EditorTool.Mosaic, [new PointF(20, 20), new PointF(70, 60)], Colors.Red, 4, false)!);
        Check.That(document.UseRasterPreview, "Mosaic: preview switches to the raster path");
        Check.That(document.RasterPreview.PixelSize.Width == 100 && document.RasterPreview.PixelSize.Height == 80,
            "Mosaic: raster preview has the source size");

        var mosaic = document.Export(new DrawingRectangle(0, 0, 100, 80));
        Check.That(PixelAt(mosaic, 25, 25) == PixelAt(mosaic, 26, 25) && PixelAt(mosaic, 25, 25) == PixelAt(mosaic, 25, 26),
            "Mosaic: pixels inside the area are merged into blocks");
        Check.That(PixelAt(mosaic, 5, 5) == PixelAt(before, 5, 5) && PixelAt(mosaic, 6, 5) == PixelAt(before, 6, 5),
            "Mosaic: pixels outside the area are untouched");

        var cropped = document.Export(new DrawingRectangle(10, 10, 80, 60));
        using (var bitmap = TestImages.Decode(cropped))
            Check.That(bitmap.Width == 80 && bitmap.Height == 60, "Mosaic: cropped export has the cropped size");
        Check.That(PixelAt(cropped, 15, 15) == PixelAt(cropped, 16, 15), "Mosaic: cropped export keeps the mosaic blocks");

        document.Add(Annotation.Create(EditorTool.Blur, [new PointF(0, 0), new PointF(30, 30)], Colors.Red, 4, false)!);
        var blurred = document.Export(new DrawingRectangle(0, 0, 100, 80));
        Check.That(PixelAt(blurred, 10, 10) != PixelAt(before, 10, 10) || PixelAt(blurred, 11, 10) != PixelAt(before, 11, 10),
            "Blur: pixels inside the area change");
    }
}
