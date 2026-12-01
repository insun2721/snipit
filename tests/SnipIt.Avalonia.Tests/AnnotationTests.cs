using Avalonia.Media;
using SnipIt.Desktop;
using PointF = System.Drawing.PointF;

namespace SnipIt.Avalonia.Tests;

internal static class AnnotationTests
{
    private static readonly PointF[] Drag = [new(10, 20), new(60, 50)];

    internal static void Run()
    {
        TooShortPaths();
        Shapes();
        DegenerateShapes();
        Pencil();
        Highlight();
        Arrow();
    }

    private static Annotation? Create(EditorTool tool, IReadOnlyList<PointF> path, float width = 4, bool horizontal = false) =>
        Annotation.Create(tool, path, Colors.Red, width, horizontal);

    private static void TooShortPaths()
    {
        foreach (var tool in Enum.GetValues<EditorTool>())
            Check.That(Create(tool, []) is null && Create(tool, [new PointF(1, 1)]) is null,
                $"{tool}: path shorter than 2 points returns null");
        Check.That(Create(EditorTool.None, Drag) is null && Create(EditorTool.Crop, Drag) is null && Create(EditorTool.Text, Drag) is null,
            "None, Crop and Text are not created from a drag");
    }

    private static void Shapes()
    {
        var line = Create(EditorTool.Line, Drag)!;
        Check.That(line.Points.Count == 2 && !line.Closed && line.Points[0] == Drag[0] && line.Points[1] == Drag[1] && line.StrokeWidth == 4,
            "Line: two points, open, keeps width");

        var rectangle = Create(EditorTool.Rectangle, Drag, 6)!;
        Check.That(rectangle.Points.Count == 4 && rectangle.Closed && rectangle.StrokeWidth == 6 && rectangle.Effect == EditorTool.None,
            "Rectangle: four points, closed");
        Check.That(rectangle.Points[0] == new PointF(10, 20) && rectangle.Points[1] == new PointF(60, 20)
            && rectangle.Points[2] == new PointF(60, 50) && rectangle.Points[3] == new PointF(10, 50),
            "Rectangle: corners follow the drag");

        var ellipse = Create(EditorTool.Ellipse, Drag)!;
        Check.That(ellipse.Points.Count == 64 && ellipse.Closed, "Ellipse: 64 points, closed");
        Check.That(ellipse.Points.All(point => point.X >= 9.99f && point.X <= 60.01f && point.Y >= 19.99f && point.Y <= 50.01f),
            "Ellipse: points stay inside the drag bounds");

        foreach (var tool in new[] { EditorTool.Mosaic, EditorTool.Blur })
        {
            var effect = Create(tool, Drag)!;
            Check.That(effect.Points.Count == 4 && effect.Closed && effect.Effect == tool && effect.Color == Colors.White && effect.StrokeWidth == 2,
                $"{tool}: four-point closed area carrying the effect");
        }
    }

    private static void DegenerateShapes()
    {
        PointF[] flatX = [new(10, 20), new(10, 50)];
        PointF[] flatY = [new(10, 20), new(60, 20)];
        PointF[] same = [new(10, 20), new(10, 20)];
        foreach (var tool in new[] { EditorTool.Rectangle, EditorTool.Ellipse, EditorTool.Mosaic, EditorTool.Blur })
            Check.That(Create(tool, flatX) is null && Create(tool, flatY) is null, $"{tool}: zero width or height returns null");
        foreach (var tool in new[] { EditorTool.Line, EditorTool.Arrow })
            Check.That(Create(tool, same) is null, $"{tool}: identical start and end returns null");
        Check.That(Create(EditorTool.Line, flatY) is not null && Create(EditorTool.Arrow, flatY) is not null,
            "Line and Arrow accept axis-aligned drags");
    }

    private static void Pencil()
    {
        PointF[] path = [new(0, 0), new(5, 9), new(7, 3), new(20, 20)];
        var pencil = Create(EditorTool.Pencil, path, 3)!;
        Check.That(pencil.Points.Count == 4 && !pencil.Closed && pencil.StrokeWidth == 3 && pencil.Color == Colors.Red,
            "Pencil: keeps every sampled point, open");
        Check.That(Create(EditorTool.Pencil, [new PointF(3, 3), new PointF(3, 3)]) is not null, "Pencil: a dot-like path is accepted");
    }

    private static void Highlight()
    {
        PointF[] slanted = [new(10, 20), new(100, 60)];
        var free = Create(EditorTool.Highlight, slanted, 4)!;
        Check.That(!free.Closed && free.Points.Count == 2 && free.Points[1] == slanted[1], "Highlight: deliberate slant is preserved");
        Check.That(free.Color.A == 105 && free.StrokeWidth == 18, "Highlight: translucent yellow with wide stroke");
        Check.That(Create(EditorTool.Highlight, slanted, 1)!.StrokeWidth == 8, "Highlight: stroke width has a minimum of 8");

        var locked = Create(EditorTool.Highlight, slanted, 4, horizontal: true)!;
        Check.That(locked.Points.All(point => point.Y == 20), "Highlight: horizontal lock flattens the stroke");
    }

    private static void Arrow()
    {
        var arrow = Create(EditorTool.Arrow, Drag, 4)!;
        Check.That(arrow.Points.Count == 5 && !arrow.Closed, "Arrow: shaft plus two head wings, open");
        Check.That(arrow.Points[0] == Drag[0] && arrow.Points[1] == Drag[1] && arrow.Points[3] == Drag[1],
            "Arrow: starts at the start point and the head returns to the tip");
        var shortArrow = Create(EditorTool.Arrow, [new PointF(0, 0), new PointF(10, 0)])!;
        Check.That(shortArrow.Points.All(point => float.IsFinite(point.X) && float.IsFinite(point.Y)), "Arrow: very short arrows stay finite");
    }
}
