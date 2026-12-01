using Avalonia.Media;
using SkiaSharp;
using SnipIt.Desktop;
using DrawingRectangle = System.Drawing.Rectangle;
using PointF = System.Drawing.PointF;

namespace SnipIt.Avalonia.Tests;

internal static class StepMarkerTests
{
    private static readonly SKColor Background = new(200, 200, 200);

    internal static void Run()
    {
        Numbering();
        Sizing();
        DigitColor();
        ExportedPixels();
        VectorPreview();
    }

    private static Annotation Step(EditorDocument document, Color color, float width = 8, float x = 100, float y = 100) =>
        Annotation.CreateStep(new PointF(x, y), color, width, AnnotationGeometry.NextStepNumber(document.Marks));

    private static EditorDocument NewDocument() => EditorDocument.Open(TestImages.Png(200, 200, Background));

    private static void Numbering()
    {
        using var document = NewDocument();
        Check.Equal(1, AnnotationGeometry.NextStepNumber(document.Marks), "Step: the first marker is 1");
        for (var count = 0; count < 3; count++)
            document.Add(Step(document, Colors.Red, x: 20 + count * 40));
        Check.That(document.Marks.Select(mark => mark.Text).SequenceEqual(["1", "2", "3"]), "Step: markers are numbered 1, 2, 3");
        Check.That(document.Marks.All(mark => mark.Effect == EditorTool.Step), "Step: markers carry the Step tool");

        document.RemoveAt(1);
        Check.Equal(4, AnnotationGeometry.NextStepNumber(document.Marks), "Step: after deleting 2 the next marker is 4 (max + 1)");
        document.Undo();
        Check.Equal(4, AnnotationGeometry.NextStepNumber(document.Marks), "Step: undoing the deletion keeps max + 1");

        document.RemoveAt(2);
        Check.Equal(3, AnnotationGeometry.NextStepNumber(document.Marks), "Step: deleting the highest marker lowers the next number");
        document.RemoveAt(1);
        document.RemoveAt(0);
        Check.Equal(1, AnnotationGeometry.NextStepNumber(document.Marks), "Step: with no markers left the next one is 1");

        document.Add(new Annotation([new PointF(1, 1), new PointF(9, 9)], Colors.Red));
        document.Add(new Annotation([new PointF(5, 5)], Colors.Red, Effect: EditorTool.Text, Text: "42"));
        Check.Equal(1, AnnotationGeometry.NextStepNumber(document.Marks), "Step: other annotations and text digits are not counted");
        Check.Equal(2, AnnotationGeometry.NextStepNumber([Annotation.CreateStep(new PointF(0, 0), Colors.Red, 4, 1),
            new Annotation([new PointF(0, 0)], Colors.Red, Effect: EditorTool.Step, Text: "x")]),
            "Step: a damaged number is ignored");
    }

    private static void Sizing()
    {
        Check.That(AnnotationGeometry.StepDiameter(1) == 24 && AnnotationGeometry.StepDiameter(4) == 24, "Step: thin widths use the 24px minimum");
        Check.That(AnnotationGeometry.StepDiameter(8) == 48 && AnnotationGeometry.StepDiameter(20) == 120,
            "Step: larger widths scale the diameter by 6");
        var marker = Annotation.CreateStep(new PointF(30, 40), Colors.Red, 4, 7);
        Check.That(marker.Points.Count == 1 && marker.Points[0] == new PointF(30, 40) && marker.Text == "7" && !marker.Closed,
            "Step: one center point and the number as text");
        Check.That(Annotation.Create(EditorTool.Step, [new PointF(0, 0), new PointF(20, 20)], Colors.Red, 4, false) is null,
            "Step: a drag never creates a marker (click only)");
    }

    private static void DigitColor()
    {
        Check.That(AnnotationGeometry.StepTextColor(Colors.Black) == Colors.White, "Step: dark fill gets white digits");
        Check.That(AnnotationGeometry.StepTextColor(Color.FromRgb(27, 100, 218)) == Colors.White, "Step: blue fill gets white digits");
        Check.That(AnnotationGeometry.StepTextColor(Color.FromRgb(234, 49, 64)) == Colors.White, "Step: red fill gets white digits");
        Check.That(AnnotationGeometry.StepTextColor(Colors.White) == Colors.Black, "Step: white fill gets black digits");
        Check.That(AnnotationGeometry.StepTextColor(Color.FromRgb(255, 193, 7)) == Colors.Black, "Step: amber fill gets black digits");
        Check.That(AnnotationGeometry.StepTextColor(Color.FromRgb(255, 222, 25)) == Colors.Black, "Step: yellow fill gets black digits");
        Check.That(Math.Abs(AnnotationGeometry.RelativeLuminance(Colors.White) - 1) < 1e-9 &&
            AnnotationGeometry.RelativeLuminance(Colors.Black) == 0, "Step: relative luminance spans 0 to 1");
        Check.That(AnnotationGeometry.StepFontSize(48, "1") > AnnotationGeometry.StepFontSize(48, "10") &&
            AnnotationGeometry.StepFontSize(48, "10") > AnnotationGeometry.StepFontSize(48, "100"), "Step: longer numbers use a smaller font");
    }

    private static SKColor PixelAt(byte[] png, int x, int y)
    {
        using var bitmap = TestImages.Decode(png);
        return bitmap.GetPixel(x, y);
    }

    private static bool Close(SKColor a, SKColor b, int tolerance = 6) =>
        Math.Abs(a.Red - b.Red) <= tolerance && Math.Abs(a.Green - b.Green) <= tolerance && Math.Abs(a.Blue - b.Blue) <= tolerance;

    private static int CountNear(byte[] png, int x, int y, int radius, SKColor color)
    {
        using var bitmap = TestImages.Decode(png);
        var count = 0;
        for (var dy = -radius; dy <= radius; dy++)
            for (var dx = -radius; dx <= radius; dx++)
                if (Close(bitmap.GetPixel(x + dx, y + dy), color, 20))
                    count++;
        return count;
    }

    private static void ExportedPixels()
    {
        var red = new SKColor(234, 49, 64);
        using (var document = NewDocument())
        {
            document.Add(Step(document, Color.FromRgb(red.Red, red.Green, red.Blue)));
            var png = document.Export(new DrawingRectangle(0, 0, 200, 200));
            Check.That(Close(PixelAt(png, 100, 119), red), "Step export: the circle is filled with the current color");
            Check.That(Close(PixelAt(png, 82, 100), red) && Close(PixelAt(png, 118, 100), red), "Step export: the fill reaches the circle edge");
            Check.That(Close(PixelAt(png, 100, 150), Background) && Close(PixelAt(png, 130, 100), Background),
                "Step export: nothing is drawn outside the circle");
            Check.That(CountNear(png, 100, 100, 14, SKColors.White) > 20, "Step export: dark fill gets white digit pixels at the center");

            var cropped = document.Export(new DrawingRectangle(50, 50, 100, 100));
            Check.That(Close(PixelAt(cropped, 50, 69), red), "Step export: the marker moves with a crop");
        }

        using (var light = NewDocument())
        {
            light.Add(Step(light, Colors.White));
            var png = light.Export(new DrawingRectangle(0, 0, 200, 200));
            Check.That(Close(PixelAt(png, 100, 119), new SKColor(255, 255, 255)), "Step export: a white marker is filled white");
            Check.That(CountNear(png, 100, 100, 14, SKColors.Black) > 20, "Step export: light fill gets black digit pixels at the center");
        }
    }

    private static void VectorPreview()
    {
        using var document = NewDocument();
        document.Add(Step(document, Colors.Red));
        Check.That(!document.UseRasterPreview, "Step: markers stay on the vector preview path (no raster re-encode per edit)");
        document.Add(Annotation.Create(EditorTool.Mosaic, [new PointF(0, 0), new PointF(30, 30)], Colors.Red, 4, false)!);
        Check.That(document.UseRasterPreview, "Step: a mosaic still switches the preview to raster, which draws the markers too");
        Check.That(PixelAt(document.Export(new DrawingRectangle(0, 0, 200, 200)), 100, 119).Red > 200, "Step: markers are exported alongside effects");
    }
}
