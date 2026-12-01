using System.Globalization;
using Avalonia.Media;
using SnipIt.Utils;
using Point = System.Drawing.PointF;

namespace SnipIt.Desktop;

internal sealed record StrokeWidthOption(int Pixels)
{
    public double PreviewThickness => 2 * Math.Sqrt(Pixels) - 1;
}

internal sealed record Annotation(IReadOnlyList<Point> Points, Color Color, bool Closed = false,
    float StrokeWidth = 4, EditorTool Effect = EditorTool.None, string? Text = null, string? FontFamily = null,
    bool Bold = false, bool Italic = false, bool Highlighter = false)
{
    internal static Annotation CreateStep(Point center, Color color, float width, int number) =>
        new([center], color, StrokeWidth: width, Effect: EditorTool.Step, Text: number.ToString(CultureInfo.InvariantCulture));

    internal static Annotation? Create(EditorTool tool, IReadOnlyList<Point> path, Color color, float width, bool horizontal)
    {
        if (path.Count < 2)
            return null;
        if (tool == EditorTool.Pencil)
            return new Annotation(path, color, StrokeWidth: width);
        if (tool == EditorTool.Highlight)
            return new Annotation(HighlighterStroke.Align(path.ToArray(), horizontal), Color.FromArgb(105, 255, 222, 25),
                StrokeWidth: Math.Max(8, width * 4.5f), Highlighter: true);

        var start = path[0];
        var end = path[^1];
        if (tool == EditorTool.Line && start != end)
            return new Annotation([start, end], color, StrokeWidth: width);
        if (tool == EditorTool.Ellipse && start.X != end.X && start.Y != end.Y)
        {
            var middle = new Point((start.X + end.X) / 2, (start.Y + end.Y) / 2);
            var radii = new Point(MathF.Abs(start.X - end.X) / 2, MathF.Abs(start.Y - end.Y) / 2);
            var points = Enumerable.Range(0, 64).Select(index =>
            {
                var angle = index * MathF.Tau / 64;
                return new Point(middle.X + MathF.Cos(angle) * radii.X, middle.Y + MathF.Sin(angle) * radii.Y);
            }).ToArray();
            return new Annotation(points, color, Closed: true, StrokeWidth: width);
        }
        if (tool is EditorTool.Mosaic or EditorTool.Blur && start.X != end.X && start.Y != end.Y)
            return new Annotation([start, new(end.X, start.Y), end, new(start.X, end.Y)], Colors.White,
                Closed: true, StrokeWidth: 2, Effect: tool);
        if (tool == EditorTool.Rectangle && start.X != end.X && start.Y != end.Y)
            return new Annotation([start, new(end.X, start.Y), end, new(start.X, end.Y)], color, Closed: true, StrokeWidth: width);
        if (tool != EditorTool.Arrow || start == end)
            return null;

        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        var head = Math.Min(length * 0.45f, Math.Max(26, width * 5));
        var backX = end.X - dx / length * head;
        var backY = end.Y - dy / length * head;
        var wingX = -dy / length * head * 0.55f;
        var wingY = dx / length * head * 0.55f;
        return new Annotation([start, end, new(backX + wingX, backY + wingY), end, new(backX - wingX, backY - wingY)],
            color, StrokeWidth: width);
    }
}
