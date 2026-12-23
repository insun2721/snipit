using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SnipIt.Utils;
using DrawingPoint = System.Drawing.Point;
using DrawingPointF = System.Drawing.PointF;
using DrawingRectangle = System.Drawing.Rectangle;

namespace SnipIt.Desktop;

internal enum EditorTool
{
    None,
    Crop,
    Rectangle,
    Arrow,
    Pencil,
    Line,
    Ellipse,
    Text,
    Highlight,
    Mosaic,
    Blur
}

internal sealed class EditorSurface : Control
{
    private const double MarginAroundImage = 28;
    private static readonly IBrush ImageMatte = new SolidColorBrush(Color.FromRgb(248, 250, 253));
    private static readonly Pen ImageOutline = new(new SolidColorBrush(Color.FromRgb(192, 204, 220)), 1);
    private static readonly IBrush Shade = new SolidColorBrush(Color.FromArgb(CropSelection.OutsideShadeAlpha, 0, 0, 0));
    private static readonly Pen CropOutlineOuter = new(Brushes.White, 3);
    private static readonly Pen CropOutlineInner = new(new SolidColorBrush(Color.FromRgb(49, 130, 246)), 1);
    private static readonly Pen HandleOutline = new(Brushes.Black, 5, lineCap: PenLineCap.Round);
    private static readonly Pen HandleFill = new(Brushes.White, 3, lineCap: PenLineCap.Round);
    private static readonly Cursor Cross = new(StandardCursorType.Cross);
    private static readonly Cursor Horizontal = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor Vertical = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor ForwardDiagonal = new(StandardCursorType.TopRightCorner);
    private static readonly Cursor BackDiagonal = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor MoveImage = new(StandardCursorType.SizeAll);

    private readonly List<DrawingPointF> stroke = [];
    private Color strokeColor;
    private float strokeWidth;
    private bool shiftHeld;
    private CropSelection? crop;
    private double? zoom;
    private Vector pan;
    private Point? panStart;
    private Vector originalPan;
    internal EditorDocument? Document { get; private set; }
    internal Bitmap? AnimationFrame { get; set; }
    internal EditorTool Tool { get; private set; }
    internal Color SelectedColor { get; set; } = Color.FromRgb(234, 49, 64);
    internal float SelectedWidth { get; set; } = 4;
    internal bool EqualSides { get; set; }
    internal event Action? RegionChanged;
    internal event Action? HistoryChanged;
    internal event Action? ZoomChanged;
    internal event Action<DrawingPointF>? TextRequested;

    internal DrawingRectangle ExportRegion => crop is null
        ? Document!.Region
        : ToDocument(crop.Bounds);

    internal void SetDocument(EditorDocument document)
    {
        Document = document;
        SetTool(EditorTool.None);
        HistoryChanged?.Invoke();
    }

    internal void SetFit(bool fit)
    {
        zoom = fit ? null : 1;
        pan = default;
        InvalidateVisual();
        ZoomChanged?.Invoke();
    }

    private double DeviceScale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    internal int ZoomPercent => ImageLayout() is { } layout ? Math.Max(1, (int)Math.Round(layout.Scale * DeviceScale * 100)) : 0;

    internal void StepZoom(int steps) => ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), steps);

    internal (Point Position, double Scale)? GetTextLayout(DrawingPointF point)
    {
        if (Document is not { } document || ImageLayout() is not { } layout)
            return null;

        var region = document.Region;
        return (new Point(layout.Image.X + (point.X - region.X) * layout.Scale,
            layout.Image.Y + (point.Y - region.Y) * layout.Scale), layout.Scale);
    }

    internal void InsertText(DrawingPointF position, string text, Color color, float fontSize, string? family, bool bold, bool italic)
    {
        if (Document is not { } document)
            return;
        document.Add(new Annotation([position], color, StrokeWidth: fontSize, Effect: EditorTool.Text, Text: text,
            FontFamily: family, Bold: bold, Italic: italic));
        HistoryChanged?.Invoke();
        InvalidateVisual();
    }

    internal void SetTool(EditorTool tool)
    {
        Tool = tool;
        crop = tool == EditorTool.Crop && Document is { } document ? new CropSelection(document.Region.Size) : null;
        stroke.Clear();
        panStart = null;
        Cursor = tool switch { EditorTool.None => null, EditorTool.Crop => MoveImage, _ => Cross };
        RegionChanged?.Invoke();
        InvalidateVisual();
    }

    internal void ApplyCrop()
    {
        if (Document is not null && crop is not null)
            Document.Crop(ExportRegion);
        SetTool(EditorTool.None);
        HistoryChanged?.Invoke();
    }

    internal bool StepHistory(bool redo)
    {
        if (Document is not { } document || !(redo ? document.Redo() : document.Undo()))
            return false;

        SetTool(Tool);
        HistoryChanged?.Invoke();
        return true;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Document is not { } document || ImageLayout() is not { } layout)
            return;

        var (image, scale) = layout;
        var source = document.Region;
        var rasterized = document.UseRasterPreview;
        var bitmap = AnimationFrame ?? (rasterized ? document.RasterPreview : document.Preview);
        var bitmapScale = bitmap.Size.Width / bitmap.PixelSize.Width;
        context.DrawRectangle(ImageMatte, ImageOutline, image.Inflate(0.5));
        context.DrawImage(bitmap,
            new Rect(source.X * bitmapScale, source.Y * bitmapScale,
                source.Width * bitmapScale, source.Height * bitmapScale), image);

        using (context.PushClip(image))
        {
            if (!rasterized)
                foreach (var mark in document.Marks)
                    DrawAnnotation(context, mark, image, scale, source);
            if (CurrentMark() is { } preview)
                DrawAnnotation(context, preview, image, scale, source);

            if (crop is not null)
                DrawCrop(context, image, scale);
        }
    }

    // Shift draws a square or circle, or a level highlighter stroke.
    private Annotation? CurrentMark()
    {
        IReadOnlyList<DrawingPointF> path = stroke;
        if (Tool is EditorTool.Rectangle or EditorTool.Ellipse && (EqualSides || shiftHeld) && stroke.Count > 1)
            path = [stroke[0], SquareDrag.End(stroke[0], stroke[^1], Document!.Region)];
        return Annotation.Create(Tool, path, strokeColor, strokeWidth, shiftHeld);
    }

    private static void DrawAnnotation(DrawingContext context, Annotation annotation, Rect image, double scale, DrawingRectangle source)
    {
        Point Map(DrawingPointF point) =>
            new(image.X + (point.X - source.X) * scale, image.Y + (point.Y - source.Y) * scale);

        var geometry = new StreamGeometry();
        var points = annotation.Points;
        using (var path = geometry.Open())
        {
            path.BeginFigure(Map(points[0]), false);
            for (var index = 1; index < points.Count; index++)
                path.LineTo(Map(points[index]));
            path.EndFigure(annotation.Closed);
        }
        var pen = new Pen(new SolidColorBrush(annotation.Color), annotation.StrokeWidth * scale,
            lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        context.DrawGeometry(null, pen, geometry);
    }

    private void DrawCrop(DrawingContext context, Rect image, double scale)
    {
        if (crop is null)
            return;

        Span<DrawingRectangle> outside = stackalloc DrawingRectangle[CropSelection.OutsideRegionCount];
        crop.GetOutsideBounds(outside);
        foreach (var region in outside)
            context.FillRectangle(Shade, ToView(region.X, region.Y, region.Width, region.Height, image, scale));

        var bounds = crop.Bounds;
        var outline = ToView(bounds.X, bounds.Y, bounds.Width, bounds.Height, image, scale);
        context.DrawRectangle(null, CropOutlineOuter, outline);
        context.DrawRectangle(null, CropOutlineInner, outline);
        foreach (var edges in CropSelection.Handles)
        {
            var handle = crop.HandlePath(edges, scale, scale, 1, 1);
            var start = new Point(image.X + handle.Start.X, image.Y + handle.Start.Y);
            var middle = new Point(image.X + handle.Middle.X, image.Y + handle.Middle.Y);
            var end = new Point(image.X + handle.End.X, image.Y + handle.End.Y);
            context.DrawLine(HandleOutline, start, middle);
            context.DrawLine(HandleOutline, middle, end);
            context.DrawLine(HandleFill, start, middle);
            context.DrawLine(HandleFill, middle, end);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (ImageLayout() is not { } layout || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        var position = e.GetPosition(this);
        var edges = HitTest(position, layout);
        if (!layout.Image.Contains(position) && edges == CropEdges.None)
            return;
        // While cropping, the edges and corners set the crop; a drag anywhere else moves the image, as without a tool.
        if (crop is not null && edges != CropEdges.None)
            crop.StartDrag(ToPixel(position, layout), edges);
        else if (Tool == EditorTool.None || crop is not null)
        {
            panStart = position;
            originalPan = pan;
        }
        else if (Tool == EditorTool.Text)
        {
            TextRequested?.Invoke(ToAnnotationPoint(ToPixel(position, layout)));
            e.Handled = true;
            return;
        }
        else
        {
            stroke.Clear();
            stroke.Add(ToAnnotationPoint(ToPixel(position, layout)));
            strokeColor = SelectedColor;
            strokeWidth = SelectedWidth;
            shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        }

        Focus();
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (ImageLayout() is not { } layout)
            return;
        var position = e.GetPosition(this);
        var point = ToPixel(position, layout);
        if (panStart is { } anchor)
        {
            pan = originalPan + (position - anchor);
            InvalidateVisual();
        }
        else if (crop is { IsDragging: true })
        {
            var previous = crop.Bounds;
            crop.Move(point);
            if (crop.Bounds != previous)
                RegionChanged?.Invoke();
            InvalidateVisual();
        }
        else if (stroke.Count != 0)
        {
            SetShift(e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            var markPoint = ToAnnotationPoint(point);
            if (markPoint == stroke[^1])
                return;
            if (Tool is EditorTool.Pencil or EditorTool.Highlight || stroke.Count == 1)
                stroke.Add(markPoint);
            else
                stroke[1] = markPoint;
            InvalidateVisual();
        }
        else if (crop is not null)
        {
            Cursor = HitTest(position, layout) switch
            {
                CropEdges.Left or CropEdges.Right => Horizontal,
                CropEdges.Top or CropEdges.Bottom => Vertical,
                (CropEdges.Left | CropEdges.Top) or (CropEdges.Right | CropEdges.Bottom) => BackDiagonal,
                (CropEdges.Right | CropEdges.Top) or (CropEdges.Left | CropEdges.Bottom) => ForwardDiagonal,
                _ => MoveImage
            };
        }
    }

    // Pressing or releasing Shift changes the shape at once, without waiting for the pointer to move.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.LeftShift or Key.RightShift)
            SetShift(true);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.LeftShift or Key.RightShift)
            SetShift(false);
    }

    private void SetShift(bool held)
    {
        if (stroke.Count == 0 || shiftHeld == held)
            return;
        shiftHeld = held;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured != this)
            return;

        OnPointerMoved(e);
        if (Document is { } document && CurrentMark() is { } annotation)
        {
            document.Add(annotation);
            HistoryChanged?.Invoke();
        }
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        crop?.EndDrag();
        panStart = null;
        stroke.Clear();
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0)
            return;
        e.Handled = ZoomAt(e.GetPosition(this), e.Delta.Y);
    }

    private bool ZoomAt(Point anchor, double steps)
    {
        if (ImageLayout() is not { } layout)
            return false;
        var current = layout.Scale * DeviceScale;
        var next = Math.Clamp(current * Math.Pow(1.2, steps), 0.001, 12);
        pan += (anchor - layout.Image.Center) * (1 - next / current);
        zoom = next;
        InvalidateVisual();
        ZoomChanged?.Invoke();
        return true;
    }

    private CropEdges HitTest(Point point, (Rect Image, double Scale) layout) =>
        crop?.HitTest(point.X - layout.Image.X, point.Y - layout.Image.Y, layout.Scale, layout.Scale, 8, 8)
        ?? CropEdges.None;

    private (Rect Image, double Scale)? ImageLayout()
    {
        if (Document is not { } document || Bounds.Width <= 2 * MarginAroundImage || Bounds.Height <= 2 * MarginAroundImage)
            return null;

        var region = document.Region;
        var scale = zoom is { } activeZoom ? activeZoom / DeviceScale : Math.Min(
            (Bounds.Width - 2 * MarginAroundImage) / region.Width, (Bounds.Height - 2 * MarginAroundImage) / region.Height);
        var width = region.Width * scale;
        var height = region.Height * scale;
        return (new Rect((Bounds.Width - width) / 2 + pan.X, (Bounds.Height - height) / 2 + pan.Y, width, height), scale);
    }

    private DrawingPoint ToPixel(Point point, (Rect Image, double Scale) layout)
    {
        var region = Document!.Region;
        return new DrawingPoint(Math.Clamp((int)Math.Round((point.X - layout.Image.X) / layout.Scale), 0, region.Width),
            Math.Clamp((int)Math.Round((point.Y - layout.Image.Y) / layout.Scale), 0, region.Height));
    }

    private DrawingRectangle ToDocument(DrawingRectangle local)
    {
        local.Offset(Document!.Region.Location);
        return local;
    }

    private DrawingPointF ToAnnotationPoint(DrawingPoint local) =>
        new(local.X + Document!.Region.X, local.Y + Document.Region.Y);

    private static Rect ToView(int x, int y, int width, int height, Rect image, double scale) =>
        new(image.X + x * scale, image.Y + y * scale, width * scale, height * scale);
}
