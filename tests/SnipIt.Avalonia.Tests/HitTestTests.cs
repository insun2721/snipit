using Avalonia.Media;
using SnipIt.Desktop;
using DrawingRectangle = System.Drawing.Rectangle;
using PointF = System.Drawing.PointF;

namespace SnipIt.Avalonia.Tests;

internal static class HitTestTests
{
    private static readonly DrawingRectangle Region = new(0, 0, 200, 150);

    internal static void Run()
    {
        Tolerance();
        OpenStrokes();
        Outlines();
        Areas();
        Text();
        Step();
        Stacking();
        CroppedRegion();
    }

    private static Annotation Create(EditorTool tool, PointF start, PointF end, float width = 4) =>
        Annotation.Create(tool, [start, end], Colors.Red, width, false)!;

    private static int Hit(IReadOnlyList<Annotation> marks, float x, float y, double scale = 1, DrawingRectangle? region = null) =>
        AnnotationGeometry.HitTest(marks, new PointF(x, y), scale, region ?? Region);

    private static void Tolerance()
    {
        Check.That(AnnotationGeometry.Tolerance(1) == 6 && AnnotationGeometry.Tolerance(2) == 3 && AnnotationGeometry.Tolerance(0.5) == 12,
            "Hit: the tolerance is 6 screen pixels expressed in document units");
        Check.That(double.IsFinite(AnnotationGeometry.Tolerance(0)), "Hit: a zero scale does not divide by zero");
    }

    private static void OpenStrokes()
    {
        var line = new[] { Create(EditorTool.Line, new(10, 10), new(110, 10), 4) };
        Check.Equal(0, Hit(line, 60, 10), "Hit line: on the line");
        Check.Equal(0, Hit(line, 60, 16), "Hit line: exactly at the tolerance (6) is a hit");
        Check.Equal(-1, Hit(line, 60, 16.5f), "Hit line: just past the tolerance misses");
        Check.Equal(0, Hit(line, 8, 10), "Hit line: a little past the start cap still hits");
        Check.Equal(-1, Hit(line, 120, 10), "Hit line: beyond the end misses");
        Check.Equal(0, Hit(line, 60, 13, scale: 2), "Hit line: at 200% zoom the tolerance shrinks to 3");
        Check.Equal(-1, Hit(line, 60, 13.5f, scale: 2), "Hit line: at 200% zoom 3.5 away misses");
        Check.Equal(0, Hit(line, 60, 22, scale: 0.5f), "Hit line: at 50% zoom the tolerance grows to 12");

        var thick = new[] { Create(EditorTool.Line, new(10, 60), new(110, 60), 40) };
        Check.Equal(0, Hit(thick, 60, 79), "Hit line: a thick line is selectable across half its width");
        Check.Equal(-1, Hit(thick, 60, 81), "Hit line: past half the width misses");

        var pencil = new[] { Annotation.Create(EditorTool.Pencil, [new(10, 10), new(10, 50), new(60, 50)], Colors.Red, 4, false)! };
        Check.That(Hit(pencil, 10, 30) == 0 && Hit(pencil, 35, 52) == 0 && Hit(pencil, 35, 30) == -1,
            "Hit pencil: follows every segment, not the bounding box");

        var arrow = new[] { Create(EditorTool.Arrow, new(10, 100), new(110, 100)) };
        Check.That(Hit(arrow, 50, 100) == 0 && Hit(arrow, 50, 120) == -1, "Hit arrow: shaft hits");
        Check.Equal(0, Hit(arrow, 100, 108), "Hit arrow: head wings hit");

        var highlight = new[] { Annotation.Create(EditorTool.Highlight, [new(10, 20), new(100, 20)], Colors.Red, 4, false)! };
        Check.That(Hit(highlight, 50, 29) == 0 && Hit(highlight, 50, 30) == -1, "Hit highlighter: half of its wide stroke is the reach");
    }

    private static void Outlines()
    {
        var rectangle = new[] { Create(EditorTool.Rectangle, new(20, 20), new(120, 80)) };
        Check.Equal(0, Hit(rectangle, 20, 50), "Hit rectangle: on the left edge");
        Check.Equal(0, Hit(rectangle, 120, 80), "Hit rectangle: on a corner");
        Check.Equal(0, Hit(rectangle, 26, 50), "Hit rectangle: inside but within the tolerance of an edge");
        Check.Equal(-1, Hit(rectangle, 27, 50), "Hit rectangle: inside past the tolerance misses");
        Check.Equal(-1, Hit(rectangle, 70, 50), "Hit rectangle: the interior is not selected");
        Check.Equal(0, Hit(rectangle, 14, 50), "Hit rectangle: outside within the tolerance hits");
        Check.Equal(-1, Hit(rectangle, 13, 50), "Hit rectangle: outside past the tolerance misses");
        Check.Equal(0, Hit(rectangle, 70, 20), "Hit rectangle: the top edge (closing segment included)");

        var ellipse = new[] { Create(EditorTool.Ellipse, new(20, 20), new(120, 80)) };
        Check.That(Hit(ellipse, 20, 50) == 0 && Hit(ellipse, 70, 20) == 0, "Hit ellipse: on the outline");
        Check.That(Hit(ellipse, 70, 50) == -1, "Hit ellipse: the interior is not selected");
        Check.That(Hit(ellipse, 20, 20) == -1, "Hit ellipse: the bounding-box corner is empty space");
    }

    private static void Areas()
    {
        foreach (var tool in new[] { EditorTool.Mosaic, EditorTool.Blur })
        {
            var area = new[] { Create(tool, new(20, 20), new(120, 80)) };
            Check.That(Hit(area, 70, 50) == 0 && Hit(area, 20, 20) == 0 && Hit(area, 120, 80) == 0, $"Hit {tool}: the whole area is hit");
            Check.That(Hit(area, 121, 50) == -1 && Hit(area, 70, 19) == -1, $"Hit {tool}: outside the area misses (no tolerance)");
        }
    }

    private static void Text()
    {
        var text = new Annotation([new PointF(30, 30)], Colors.Red, StrokeWidth: 20, Effect: EditorTool.Text, Text: "Hello");
        var bounds = AnnotationGeometry.TextBounds(text);
        Check.That(bounds.Width > 10 && bounds.Height > 10, "Hit text: the glyph box has a size");
        var marks = new[] { text };
        var centerX = bounds.X + bounds.Width / 2;
        var centerY = bounds.Y + bounds.Height / 2;
        Check.Equal(0, Hit(marks, centerX, centerY), "Hit text: inside the glyph box");
        Check.Equal(-1, Hit(marks, bounds.Left - 1, centerY), "Hit text: left of the box misses");
        Check.Equal(-1, Hit(marks, bounds.Right + 1, centerY), "Hit text: right of the box misses");
        Check.Equal(-1, Hit(marks, centerX, bounds.Bottom + 1), "Hit text: below the box misses");

        var larger = AnnotationGeometry.TextBounds(text with { StrokeWidth = 40 });
        Check.That(larger.Width > bounds.Width * 1.5f, "Hit text: the box follows the font size");
    }

    private static void Step()
    {
        var marks = new[] { Annotation.CreateStep(new PointF(100, 60), Colors.Red, 4, 1) };
        Check.That(Hit(marks, 100, 60) == 0 && Hit(marks, 112, 60) == 0 && Hit(marks, 108, 68) == 0, "Hit step: inside the circle");
        Check.That(Hit(marks, 112.5f, 60) == -1 && Hit(marks, 109, 69) == -1, "Hit step: outside the circle misses (no tolerance)");
        var large = new[] { Annotation.CreateStep(new PointF(100, 60), Colors.Red, 8, 1) };
        Check.That(Hit(large, 123, 60) == 0 && Hit(large, 125, 60) == -1, "Hit step: the circle follows the thickness (diameter 48)");
    }

    private static void Stacking()
    {
        var bottom = Create(EditorTool.Mosaic, new(20, 20), new(120, 80));
        var top = Create(EditorTool.Blur, new(60, 40), new(160, 100));
        Check.Equal(1, Hit([bottom, top], 80, 60), "Hit stacking: where two marks overlap, the later one wins");
        Check.Equal(0, Hit([bottom, top], 30, 30), "Hit stacking: outside the upper mark the lower one is hit");
        Check.Equal(1, Hit([top, bottom], 80, 60), "Hit stacking: list order, not mark kind, decides");

        var line = Create(EditorTool.Line, new(10, 60), new(190, 60), 4);
        var marker = Annotation.CreateStep(new PointF(100, 60), Colors.Red, 4, 1);
        Check.Equal(1, Hit([line, marker], 100, 60), "Hit stacking: a marker above a line is picked first");
        Check.Equal(1, Hit([marker, line], 100, 60), "Hit stacking: a line above a marker is picked first");
        Check.Equal(0, Hit([line, marker], 40, 60), "Hit stacking: away from the marker the line is hit");
    }

    private static void CroppedRegion()
    {
        var cropped = new DrawingRectangle(0, 0, 50, 50);
        var hidden = new[] { Create(EditorTool.Line, new(54, 5), new(54, 45)) };
        Check.Equal(0, Hit(hidden, 52, 20, region: new DrawingRectangle(0, 0, 100, 100)), "Hit crop: setup — the line is hit when visible");
        Check.Equal(-1, Hit(hidden, 50, 20, region: cropped), "Hit crop: an annotation fully outside the crop is excluded, even within tolerance");

        var straddling = new[] { Create(EditorTool.Mosaic, new(40, 40), new(100, 100)) };
        Check.Equal(0, Hit(straddling, 45, 45, region: cropped), "Hit crop: an annotation partly inside the crop is still selectable");
        Check.Equal(-1, Hit(straddling, 70, 70, region: cropped), "Hit crop: points outside the crop never hit");

        var below = new[] { Create(EditorTool.Mosaic, new(10, 10), new(40, 40)), Create(EditorTool.Mosaic, new(120, 120), new(180, 180)) };
        Check.Equal(0, Hit(below, 20, 20, region: cropped), "Hit crop: a hidden upper mark does not shadow a visible lower one");
    }
}
