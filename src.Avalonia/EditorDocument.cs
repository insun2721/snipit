using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using DrawingRectangle = System.Drawing.Rectangle;

namespace SnipIt.Desktop;

internal sealed class EditorDocument : IDisposable
{
    private abstract record Edit;
    private sealed record InsertEdit(int Index, Annotation Mark) : Edit;
    private sealed record RemoveEdit(int Index, Annotation Mark) : Edit;
    private sealed record ReplaceEdit(int Index, Annotation Before, Annotation After) : Edit;
    private sealed record CropEdit(DrawingRectangle Before, DrawingRectangle After) : Edit;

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
    internal bool UseRasterPreview => marks.Any(mark => mark.Effect is EditorTool.Text or EditorTool.Mosaic or EditorTool.Blur);
    internal Bitmap RasterPreview
    {
        get
        {
            return editedPreview ??= RenderToBitmap(skipped: null);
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
        SKBitmap? decoded = null;
        try
        {
            if (data is { Length: > 0 })
                decoded = SKBitmap.Decode(data);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new InvalidDataException("Could not open this image.", exception);
        }
        var pixels = decoded ?? throw new InvalidDataException("Could not open this image.");
        try
        {
            return new EditorDocument(pixels, CopyToBitmap(pixels));
        }
        catch
        {
            pixels.Dispose();
            throw;
        }
    }

    // Opens the untouched image of a history entry with its saved annotations and crop. Nothing is put on the undo stack.
    // Throws InvalidDataException when the edits do not fit the image.
    internal static EditorDocument Open(byte[] data, HistoryEdits edits)
    {
        var document = Open(data);
        try
        {
            var bounds = new DrawingRectangle(0, 0, document.pixels.Width, document.pixels.Height);
            if (edits.Width != bounds.Width || edits.Height != bounds.Height)
                throw new InvalidDataException("The saved edits belong to an image of another size.");
            if (!HistorySidecar.FitsInside(edits.Region, bounds.Width, bounds.Height))
                throw new InvalidDataException("The saved crop area is outside the image.");
            document.marks.AddRange(edits.Marks.Select(Copy));
            document.Region = edits.Region;
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    // The annotations and crop as they are now, for saving next to the flat result.
    internal HistoryEdits Edits => new([.. marks], Region, pixels.Width, pixels.Height);

    // True when the result is the untouched image: no annotation and no crop.
    internal bool IsUnedited => marks.Count == 0 && Region == new DrawingRectangle(0, 0, pixels.Width, pixels.Height);

    // The image without annotations or crop.
    internal byte[] ExportOriginal()
    {
        using var encoded = pixels.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static WriteableBitmap NewBitmap(int width, int height) =>
        new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);

    private static SKImageInfo InfoOf(ILockedFramebuffer framebuffer)
    {
        if (framebuffer.Format != PixelFormat.Bgra8888 || framebuffer.AlphaFormat != AlphaFormat.Premul)
            throw new NotSupportedException("Unexpected bitmap pixel format.");
        return new SKImageInfo(framebuffer.Size.Width, framebuffer.Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
    }

    // The preview bitmap is filled straight from the decoded pixels; no PNG round trip.
    private static WriteableBitmap CopyToBitmap(SKBitmap source)
    {
        var target = NewBitmap(source.Width, source.Height);
        try
        {
            using var framebuffer = target.Lock();
            using var pixmap = source.PeekPixels();
            if (pixmap is null || !pixmap.ReadPixels(InfoOf(framebuffer), framebuffer.Address, framebuffer.RowBytes))
                throw new InvalidDataException("Could not open this image.");
            return target;
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }

    // Skia draws straight into the bitmap's memory, so the edited preview needs no intermediate copy or encoding.
    private WriteableBitmap RenderToBitmap(Annotation? skipped)
    {
        var target = NewBitmap(pixels.Width, pixels.Height);
        try
        {
            using var framebuffer = target.Lock();
            using var wrapper = new SKBitmap();
            if (!wrapper.InstallPixels(InfoOf(framebuffer), framebuffer.Address, framebuffer.RowBytes))
                throw new InvalidOperationException("Could not render the preview.");
            DrawInto(wrapper, new DrawingRectangle(0, 0, pixels.Width, pixels.Height), skipped);
            return target;
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }

    internal int IndexOf(Annotation annotation)
    {
        for (var index = 0; index < marks.Count; index++)
            if (ReferenceEquals(marks[index], annotation))
                return index;
        return -1;
    }

    internal void Add(Annotation annotation) => Commit(new InsertEdit(marks.Count, Copy(annotation)));

    internal void RemoveAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, marks.Count);
        Commit(new RemoveEdit(index, marks[index]));
    }

    internal void Replace(int index, Annotation annotation)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, marks.Count);
        Commit(new ReplaceEdit(index, marks[index], Copy(annotation)));
    }

    internal void Crop(DrawingRectangle region)
    {
        if (region != Region)
            Commit(new CropEdit(Region, region));
    }

    internal bool Undo()
    {
        if (!undo.TryPop(out var edit))
            return false;
        Apply(edit, forward: false);
        redo.Push(edit);
        return true;
    }

    internal bool Redo()
    {
        if (!redo.TryPop(out var edit))
            return false;
        Apply(edit, forward: true);
        undo.Push(edit);
        return true;
    }

    private static Annotation Copy(Annotation annotation) => annotation with { Points = [.. annotation.Points] };

    private void Commit(Edit edit)
    {
        redo.Clear();
        Apply(edit, forward: true);
        undo.Push(edit);
    }

    private void Apply(Edit edit, bool forward)
    {
        switch (edit)
        {
            case InsertEdit insert when forward: marks.Insert(insert.Index, insert.Mark); break;
            case InsertEdit insert: marks.RemoveAt(insert.Index); break;
            case RemoveEdit remove when forward: marks.RemoveAt(remove.Index); break;
            case RemoveEdit remove: marks.Insert(remove.Index, remove.Mark); break;
            case ReplaceEdit replace: marks[replace.Index] = forward ? replace.After : replace.Before; break;
            case CropEdit crop: Region = forward ? crop.After : crop.Before; break;
        }
        InvalidatePreview();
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

    // Full-size raster of the document without one annotation; the caller owns and disposes the bitmap.
    internal Bitmap CreateRasterPreviewWithout(Annotation skipped) => RenderToBitmap(skipped);

    private SKBitmap RenderPixels(DrawingRectangle region, Annotation? skipped = null)
    {
        var result = new SKBitmap(region.Width, region.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        try
        {
            DrawInto(result, region, skipped);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    private void DrawInto(SKBitmap result, DrawingRectangle region, Annotation? skipped = null)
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
                if (ReferenceEquals(mark, skipped))
                    continue;
                var points = mark.Points;
                if (mark.Effect == EditorTool.Text)
                {
                    using var font = AnnotationFont.Create(mark);
                    paint.Color = new SKColor(mark.Color.R, mark.Color.G, mark.Color.B, mark.Color.A);
                    paint.IsStroke = false;
                    canvas.DrawText(mark.Text!, points[0].X, points[0].Y + mark.StrokeWidth, SKTextAlign.Left, font.Font, paint);
                    paint.IsStroke = true;
                    continue;
                }
                if (mark.Effect == EditorTool.Step)
                {
                    DrawStep(canvas, paint, mark);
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

    private static void DrawStep(SKCanvas canvas, SKPaint paint, Annotation mark)
    {
        var center = mark.Points[0];
        var diameter = AnnotationGeometry.StepDiameter(mark.StrokeWidth);
        var text = mark.Text ?? "";
        var digits = AnnotationGeometry.StepTextColor(mark.Color);
        paint.IsStroke = false;
        paint.Color = new SKColor(mark.Color.R, mark.Color.G, mark.Color.B, mark.Color.A);
        canvas.DrawCircle(center.X, center.Y, diameter / 2, paint);

        using var font = new SKFont(AnnotationGeometry.StepTypeface, AnnotationGeometry.StepFontSize(diameter, text));
        using var outline = font.GetTextPath(text, new SKPoint(0, 0));
        if (outline is not null && !outline.Bounds.IsEmpty)
        {
            outline.Offset(center.X - outline.Bounds.MidX, center.Y - outline.Bounds.MidY);
            paint.Color = new SKColor(digits.R, digits.G, digits.B, 255);
            canvas.DrawPath(outline, paint);
        }
        paint.IsStroke = true;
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
            using var reduced = source.Resize(new SKImageInfo(Math.Max(1, visible.Width / 14), Math.Max(1, visible.Height / 14)),
                new SKSamplingOptions(SKFilterMode.Linear));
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
