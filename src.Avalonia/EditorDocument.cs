using Avalonia.Media.Imaging;
using SkiaSharp;
using DrawingRectangle = System.Drawing.Rectangle;

namespace SnipIt.Desktop;

internal sealed class EditorDocument : IDisposable
{
    private readonly record struct Edit(DrawingRectangle Before, DrawingRectangle After, Annotation? Mark);

    private readonly SKBitmap pixels;
    private readonly List<Annotation> marks = [];
    private readonly Stack<Edit> undo = [];
    private readonly Stack<Edit> redo = [];
    private Bitmap? editedPreview;

    internal Bitmap Preview { get; }
    internal DrawingRectangle Region { get; private set; }
    internal IReadOnlyList<Annotation> Marks => marks;
    internal bool CanUndo => undo.Count > 0;
    internal bool CanRedo => redo.Count > 0;
    internal bool UseRasterPreview => marks.Any(mark => mark.Effect != EditorTool.None);
    internal Bitmap RasterPreview
    {
        get
        {
            if (editedPreview is null)
            {
                using var stream = new MemoryStream(Export(new DrawingRectangle(0, 0, pixels.Width, pixels.Height)));
                editedPreview = new Bitmap(stream);
            }
            return editedPreview;
        }
    }

    private EditorDocument(SKBitmap pixels, Bitmap preview)
    {
        this.pixels = pixels;
        Preview = preview;
        Region = new DrawingRectangle(0, 0, pixels.Width, pixels.Height);
    }

    internal static EditorDocument Open(byte[] data)
    {
        var pixels = SKBitmap.Decode(data) ?? throw new InvalidDataException("Could not open this image.");
        try
        {
            using var encoded = pixels.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = encoded.AsStream();
            return new EditorDocument(pixels, new Bitmap(stream));
        }
        catch
        {
            pixels.Dispose();
            throw;
        }
    }

    internal void Add(Annotation annotation) =>
        Commit(new Edit(Region, Region, annotation with { Points = [.. annotation.Points] }));

    internal void Crop(DrawingRectangle region)
    {
        if (region != Region)
            Commit(new Edit(Region, region, null));
    }

    internal bool Undo()
    {
        if (!undo.TryPop(out var edit))
            return false;
        if (edit.Mark is not null)
            marks.RemoveAt(marks.Count - 1);
        InvalidatePreview();
        Region = edit.Before;
        redo.Push(edit);
        return true;
    }

    internal bool Redo()
    {
        if (!redo.TryPop(out var edit))
            return false;
        Apply(edit);
        return true;
    }

    private void Commit(Edit edit)
    {
        redo.Clear();
        Apply(edit);
    }

    private void Apply(Edit edit)
    {
        if (edit.Mark is { } annotation)
            marks.Add(annotation);
        Region = edit.After;
        InvalidatePreview();
        undo.Push(edit);
    }

    internal byte[] Export(DrawingRectangle region)
    {
        var full = new DrawingRectangle(0, 0, pixels.Width, pixels.Height);
        if (region != full && marks.Any(mark => mark.Effect is EditorTool.Mosaic or EditorTool.Blur))
        {
            using var rendered = RenderPixels(full);
            using var subset = new SKBitmap();
            if (!rendered.ExtractSubset(subset, new SKRectI(region.Left, region.Top, region.Right, region.Bottom)))
                throw new InvalidOperationException("Could not crop the image.");
            using var cropped = subset.Encode(SKEncodedImageFormat.Png, 100);
            return cropped.ToArray();
        }
        using var bitmap = RenderPixels(region);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private SKBitmap RenderPixels(DrawingRectangle region)
    {
        // A Mac capture keeps the color profile of its display; everything else is plain sRGB, which needs none.
        var colors = pixels.ColorSpace is { IsSrgb: false } space ? space : null;
        var result = new SKBitmap(new SKImageInfo(region.Width, region.Height, SKColorType.Bgra8888, SKAlphaType.Premul, colors));
        try
        {
            DrawInto(result, region);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private void DrawInto(SKBitmap result, DrawingRectangle region)
    {
        using (var canvas = new SKCanvas(result))
        using (var paint = new SKPaint
        {
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsStroke = true,
            IsAntialias = true
        })
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Translate(-region.X, -region.Y);
            canvas.DrawBitmap(pixels, 0, 0);
            foreach (var mark in marks)
            {
                var points = mark.Points;
                if (mark.Effect == EditorTool.Text)
                {
                    var text = mark.Text!;
                    var sample = text.EnumerateRunes().FirstOrDefault(rune => rune.Value > 127);
                    using var style = new SKFontStyle(mark.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
                        SKFontStyleWidth.Normal, mark.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
                    using var preferred = SKFontManager.Default.MatchFamily(mark.FontFamily, style);
                    using var fallback = sample.Value != 0 && (preferred is null || preferred.GetGlyph(sample.Value) == 0)
                        ? SKFontManager.Default.MatchCharacter(sample.Value) : null;
                    using var font = new SKFont(fallback ?? preferred ?? SKTypeface.Default, mark.StrokeWidth);
                    paint.Color = new SKColor(mark.Color.R, mark.Color.G, mark.Color.B, mark.Color.A);
                    paint.IsStroke = false;
                    canvas.DrawText(text, points[0].X, points[0].Y + mark.StrokeWidth, SKTextAlign.Left, font, paint);
                    paint.IsStroke = true;
                    continue;
                }
                if (mark.Effect is EditorTool.Mosaic or EditorTool.Blur)
                {
                    ApplyEffect(canvas, result, region, mark);
                    continue;
                }
                using var path = new SKPath();
                path.MoveTo(points[0].X, points[0].Y);
                for (var index = 1; index < points.Count; index++)
                    path.LineTo(points[index].X, points[index].Y);
                if (mark.Closed)
                    path.Close();
                paint.Color = new SKColor(mark.Color.R, mark.Color.G, mark.Color.B, mark.Color.A);
                paint.StrokeWidth = mark.StrokeWidth;
                canvas.DrawPath(path, paint);
            }
            canvas.Flush();
        }
    }

    private static void ApplyEffect(SKCanvas canvas, SKBitmap rendered, DrawingRectangle renderedRegion, Annotation mark)
    {
        var area = DrawingRectangle.FromLTRB((int)mark.Points.Min(point => point.X), (int)mark.Points.Min(point => point.Y),
            (int)mark.Points.Max(point => point.X), (int)mark.Points.Max(point => point.Y));
        var visible = DrawingRectangle.Intersect(area, renderedRegion);
        if (visible.Width <= 0 || visible.Height <= 0)
            return;

        canvas.Flush();
        using var subset = new SKBitmap();
        if (!rendered.ExtractSubset(subset, new SKRectI(visible.Left - renderedRegion.X, visible.Top - renderedRegion.Y,
            visible.Right - renderedRegion.X, visible.Bottom - renderedRegion.Y)))
            return;
        using var source = subset.Copy();
        var destination = SKRect.Create(visible.X, visible.Y, visible.Width, visible.Height);
        if (mark.Effect == EditorTool.Mosaic)
        {
            using var reduced = source.Resize(new SKImageInfo(Math.Max(1, visible.Width / 14), Math.Max(1, visible.Height / 14),
                SKImageInfo.PlatformColorType, SKAlphaType.Premul, source.ColorSpace), new SKSamplingOptions(SKFilterMode.Linear));
            if (reduced is null)
                return;
            using var image = SKImage.FromBitmap(reduced);
            canvas.DrawImage(image, destination, new SKSamplingOptions(SKFilterMode.Nearest));
        }
        else
        {
            using var filter = SKImageFilter.CreateBlur(7, 7, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { ImageFilter = filter };
            var previous = canvas.Save();
            canvas.ClipRect(destination);
            canvas.DrawBitmap(source, visible.X, visible.Y, paint);
            canvas.RestoreToCount(previous);
        }
    }

    private void InvalidatePreview()
    {
        editedPreview?.Dispose();
        editedPreview = null;
    }

    public void Dispose()
    {
        InvalidatePreview();
        Preview.Dispose();
        pixels.Dispose();
    }
}
