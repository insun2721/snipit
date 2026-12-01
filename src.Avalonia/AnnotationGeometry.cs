using System.Runtime.CompilerServices;
using Avalonia.Media;
using SkiaSharp;
using DrawingRectangle = System.Drawing.Rectangle;
using PointF = System.Drawing.PointF;
using RectangleF = System.Drawing.RectangleF;

namespace SnipIt.Desktop;

internal static class AnnotationGeometry
{
    internal const double HitTolerancePixels = 6;
    private const double LightTextMaxLuminance = 0.30;
    private static readonly Color LightDigit = Colors.White;
    private static readonly Color DarkDigit = Colors.Black;

    internal static float StepDiameter(float width) => MathF.Max(24, width * 6);

    // White digits while they keep at least 3:1 contrast (WCAG large text) against the fill, black otherwise.
    internal static bool StepUsesLightText(Color fill) => RelativeLuminance(fill) <= LightTextMaxLuminance;

    internal static Color StepTextColor(Color fill) => StepUsesLightText(fill) ? LightDigit : DarkDigit;

    internal static float StepFontSize(float diameter, string text) =>
        diameter * (text.Length <= 1 ? 0.56f : text.Length == 2 ? 0.46f : 0.36f);

    internal static double RelativeLuminance(Color color)
    {
        static double Linear(byte value)
        {
            var channel = value / 255.0;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    internal static int NextStepNumber(IEnumerable<Annotation> marks)
    {
        var highest = 0;
        foreach (var mark in marks)
            if (mark.Effect == EditorTool.Step && int.TryParse(mark.Text, out var number) && number > highest)
                highest = number;
        return highest + 1;
    }

    // One concrete family name, resolved once, so the screen (Avalonia) and the export (Skia) draw the same digits.
    internal static readonly string StepFontFamily = SKTypeface.Default.FamilyName;

    // Process-lifetime typeface shared by every export; never disposed.
    internal static readonly SKTypeface StepTypeface =
        SKTypeface.FromFamilyName(StepFontFamily, SKFontStyle.Bold) ?? SKTypeface.Default;

    internal static Annotation Translate(Annotation mark, float dx, float dy) =>
        mark with { Points = mark.Points.Select(point => new PointF(point.X + dx, point.Y + dy)).ToArray() };

    internal static double Tolerance(double scale) => HitTolerancePixels / Math.Max(scale, 0.0001);

    // Topmost annotation index under the document-space point, or -1. Scale is view pixels per document pixel.
    internal static int HitTest(IReadOnlyList<Annotation> marks, PointF point, double scale, DrawingRectangle region)
    {
        if (point.X < region.Left || point.X > region.Right || point.Y < region.Top || point.Y > region.Bottom)
            return -1;

        var tolerance = Tolerance(scale);
        for (var index = marks.Count - 1; index >= 0; index--)
        {
            var mark = marks[index];
            if (Intersects(Bounds(mark), region) && Hits(mark, point, tolerance))
                return index;
        }
        return -1;
    }

    internal static bool Hits(Annotation mark, PointF point, double tolerance)
    {
        var points = mark.Points;
        switch (mark.Effect)
        {
            case EditorTool.Text:
                return Contains(TextBounds(mark), point);
            case EditorTool.Mosaic or EditorTool.Blur:
                return Contains(Bounds(mark), point);
            case EditorTool.Step:
                return Distance(points[0], point) <= StepDiameter(mark.StrokeWidth) / 2;
        }

        var reach = Math.Max(mark.StrokeWidth / 2.0, tolerance);
        if (points.Count == 1)
            return Distance(points[0], point) <= reach;
        for (var index = 1; index < points.Count; index++)
            if (DistanceToSegment(point, points[index - 1], points[index]) <= reach)
                return true;
        return mark.Closed && DistanceToSegment(point, points[^1], points[0]) <= reach;
    }

    // Document-space box that contains everything the annotation draws.
    internal static RectangleF Bounds(Annotation mark)
    {
        var points = mark.Points;
        if (mark.Effect == EditorTool.Text)
            return TextBounds(mark);
        if (mark.Effect == EditorTool.Step)
        {
            var radius = StepDiameter(mark.StrokeWidth) / 2;
            return new RectangleF(points[0].X - radius, points[0].Y - radius, radius * 2, radius * 2);
        }

        var left = points.Min(point => point.X);
        var top = points.Min(point => point.Y);
        var right = points.Max(point => point.X);
        var bottom = points.Max(point => point.Y);
        var margin = mark.Effect is EditorTool.Mosaic or EditorTool.Blur ? 0 : mark.StrokeWidth / 2;
        return new RectangleF(left - margin, top - margin, right - left + margin * 2, bottom - top + margin * 2);
    }

    // Annotations are immutable records, so the measured box can be keyed by reference.
    private static readonly ConditionalWeakTable<Annotation, StrongBox<RectangleF>> TextBoundsCache = new();

    internal static RectangleF TextBounds(Annotation mark) =>
        TextBoundsCache.GetValue(mark, key => new StrongBox<RectangleF>(MeasureText(key))).Value;

    private static RectangleF MeasureText(Annotation mark)
    {
        using var font = AnnotationFont.Create(mark);
        var metrics = font.Font.Metrics;
        var width = font.Font.MeasureText(mark.Text ?? "");
        var baseline = mark.Points[0].Y + mark.StrokeWidth;
        return new RectangleF(mark.Points[0].X, baseline + metrics.Ascent, width, metrics.Descent - metrics.Ascent);
    }

    private static bool Intersects(RectangleF bounds, DrawingRectangle region) =>
        bounds.Right >= region.Left && bounds.Left <= region.Right && bounds.Bottom >= region.Top && bounds.Top <= region.Bottom;

    private static bool Contains(RectangleF bounds, PointF point) =>
        point.X >= bounds.Left && point.X <= bounds.Right && point.Y >= bounds.Top && point.Y <= bounds.Bottom;

    private static double Distance(PointF a, PointF b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    private static double DistanceToSegment(PointF point, PointF start, PointF end)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared == 0)
            return Distance(point, start);
        var along = Math.Clamp(((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared, 0, 1);
        return Math.Sqrt(Math.Pow(point.X - (start.X + along * dx), 2) + Math.Pow(point.Y - (start.Y + along * dy), 2));
    }
}

internal sealed class AnnotationFont : IDisposable
{
    private readonly SKFontStyle style;
    private readonly SKTypeface? preferred;
    private readonly SKTypeface? fallback;

    internal SKFont Font { get; }

    private AnnotationFont(Annotation mark)
    {
        var text = mark.Text ?? "";
        var sample = text.EnumerateRunes().FirstOrDefault(rune => rune.Value > 127);
        style = new SKFontStyle(mark.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            SKFontStyleWidth.Normal, mark.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        preferred = SKFontManager.Default.MatchFamily(mark.FontFamily, style);
        fallback = sample.Value != 0 && (preferred is null || preferred.GetGlyph(sample.Value) == 0)
            ? SKFontManager.Default.MatchCharacter(sample.Value) : null;
        Font = new SKFont(fallback ?? preferred ?? SKTypeface.Default, mark.StrokeWidth);
    }

    internal static AnnotationFont Create(Annotation mark) => new(mark);

    public void Dispose()
    {
        Font.Dispose();
        fallback?.Dispose();
        preferred?.Dispose();
        style.Dispose();
    }
}
