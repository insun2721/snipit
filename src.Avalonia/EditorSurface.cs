using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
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
    Blur,
    Step
}

internal sealed class EditorSurface : Control
{
    private const double MarginAroundImage = 28;
    private static readonly IBrush Shade = new SolidColorBrush(Color.FromArgb(CropSelection.OutsideShadeAlpha, 0, 0, 0));
    private static readonly Pen CropOutlineOuter = new(Brushes.White, 3);
    private static readonly Pen CropOutlineInner = new(new SolidColorBrush(Color.FromRgb(49, 130, 246)), 1);
    private static readonly Pen HandleOutline = new(Brushes.Black, 5, lineCap: PenLineCap.Round);
    private static readonly Pen HandleFill = new(Brushes.White, 3, lineCap: PenLineCap.Round);
    private static readonly IDashStyle SelectionDash = new ImmutableDashStyle([4, 3], 0);
    private static readonly Typeface StepTypeface = new(new FontFamily(AnnotationGeometry.StepFontFamily), FontStyle.Normal, FontWeight.Bold);
    // Digit outlines at document scale, keyed by text and font size; only touched on the UI thread.
    private static readonly Dictionary<(string Text, float Size), (Geometry Outline, Rect Bounds)> StepDigits = [];
    private static readonly Cursor Cross = new(StandardCursorType.Cross);
    private static readonly Cursor Move = new(StandardCursorType.SizeAll);
    private static readonly Cursor Horizontal = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor Vertical = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor ForwardDiagonal = new(StandardCursorType.TopRightCorner);
    private static readonly Cursor BackDiagonal = new(StandardCursorType.TopLeftCorner);

    private readonly List<DrawingPointF> stroke = [];
    private Pen? imageOutline;
    private Color strokeColor;
    private float strokeWidth;
    private bool horizontalHighlight;
    private CropSelection? crop;
    private Annotation? selected;
    private Annotation? moving;
    // Raster of the document without the annotation being dragged; rendered once at the first move, dropped on release.
    private Bitmap? movingBase;
    private Pen? selectionPen;
    private Pen? handlePen;
    private DrawingPointF moveAnchor;
    private (float X, float Y) moveDelta;
    private bool panMoved;
    private double? zoom;
    private Vector pan;
    private Point? panStart;
    private Vector originalPan;
    internal EditorDocument? Document { get; private set; }
    internal EditorTool Tool { get; private set; }
    internal Color SelectedColor { get; set; } = Color.FromRgb(234, 49, 64);
    internal float SelectedWidth { get; set; } = 4;
    internal int SelectedIndex => selected is { } mark && Document?.IndexOf(mark) is { } index ? index : -1;
    internal Annotation? SelectedAnnotation => SelectedIndex >= 0 ? selected : null;
    internal event Action? SelectionChanged;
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

    public EditorSurface() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    private IBrush ThemeBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush themed ? themed : Brushes.Gray;

    private Pen ImageOutlinePen()
    {
        var brush = ThemeBrush("ControlBorderBrush");
        return imageOutline is { } pen && ReferenceEquals(pen.Brush, brush) ? pen : imageOutline = new Pen(brush, 1);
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
        CancelMove();
        SetSelected(null);
        crop = tool == EditorTool.Crop && Document is { } document ? new CropSelection(document.Region.Size) : null;
        stroke.Clear();
        panStart = null;
        Cursor = tool == EditorTool.None ? null : Cross;
        RegionChanged?.Invoke();
        InvalidateVisual();
    }

    private static bool IsEffect(Annotation mark) => mark.Effect is EditorTool.Mosaic or EditorTool.Blur;

    private void CancelMove()
    {
        moving = null;
        moveDelta = default;
        movingBase?.Dispose();
        movingBase = null;
    }

    internal bool ClearSelection()
    {
        if (selected is null)
            return false;
        SetSelected(null);
        InvalidateVisual();
        return true;
    }

    internal bool DeleteSelection()
    {
        if (Document is not { } document || SelectedIndex < 0)
            return false;
        document.RemoveAt(SelectedIndex);
        SetSelected(null);
        HistoryChanged?.Invoke();
        InvalidateVisual();
        return true;
    }

    // Mosaic and blur keep their look; text takes a color but keeps its size; the highlighter keeps its color and
    // scales its width like a new stroke.
    internal bool ApplyStyleToSelection(Color? color, float? width)
    {
        if (Document is not { } document || SelectedIndex is var index && index < 0)
            return false;

        var mark = document.Marks[index];
        if (mark.Effect is EditorTool.Mosaic or EditorTool.Blur)
            return false;
        var updated = mark;
        if (color is { } newColor && !mark.Highlighter)
            updated = updated with { Color = newColor };
        if (width is { } newWidth && mark.Effect != EditorTool.Text)
            updated = updated with { StrokeWidth = mark.Highlighter ? Math.Max(8, newWidth * 4.5f) : newWidth };
        if (updated.Color == mark.Color && updated.StrokeWidth == mark.StrokeWidth)
            return false;

        document.Replace(index, updated);
        SetSelected(document.Marks[index]);
        HistoryChanged?.Invoke();
        InvalidateVisual();
        return true;
    }

    // Esc during a drag cancels only the move; the selection stays until the next Esc.
    internal bool HandleKey(Key key) => key switch
    {
        Key.Delete or Key.Back => DeleteSelection(),
        Key.Escape when moving is not null => CancelMoveByKey(),
        Key.Escape => ClearSelection(),
        _ => false
    };

    private bool CancelMoveByKey()
    {
        CancelMove();
        InvalidateVisual();
        return true;
    }

    private void SetSelected(Annotation? mark)
    {
        if (ReferenceEquals(selected, mark))
            return;
        selected = mark;
        SelectionChanged?.Invoke();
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
        var bitmap = rasterized ? movingBase ?? document.RasterPreview : document.Preview;
        var bitmapScale = bitmap.Size.Width / bitmap.PixelSize.Width;
        context.DrawRectangle(ThemeBrush("SurfaceSoftBrush"), ImageOutlinePen(), image.Inflate(0.5));
        context.DrawImage(bitmap,
            new Rect(source.X * bitmapScale, source.Y * bitmapScale,
                source.Width * bitmapScale, source.Height * bitmapScale), image);

        using (context.PushClip(image))
        {
            if (!rasterized)
                foreach (var mark in document.Marks)
                    if (!ReferenceEquals(mark, moving))
                        DrawAnnotation(context, mark, image, scale, source);
            if (Annotation.Create(Tool, stroke, strokeColor, strokeWidth, horizontalHighlight) is { } preview)
                DrawAnnotation(context, preview, image, scale, source);
            if (SelectedAnnotation is { } active)
            {
                var shown = moving is not null ? AnnotationGeometry.Translate(active, moveDelta.X, moveDelta.Y) : active;
                // In raster mode the original is still baked into the raster until the base without it exists.
                if (moving is not null && (!rasterized || movingBase is not null || IsEffect(moving)))
                    DrawMoving(context, shown, image, scale, source);
                DrawSelection(context, shown, image, scale, source);
            }

            if (crop is not null)
                DrawCrop(context, image, scale);
        }
    }

    private static void DrawAnnotation(DrawingContext context, Annotation annotation, Rect image, double scale, DrawingRectangle source)
    {
        Point Map(DrawingPointF point) =>
            new(image.X + (point.X - source.X) * scale, image.Y + (point.Y - source.Y) * scale);

        if (annotation.Effect == EditorTool.Step)
        {
            DrawStep(context, annotation, Map(annotation.Points[0]), scale);
            return;
        }
        if (annotation.Effect is EditorTool.Text or EditorTool.Mosaic or EditorTool.Blur)
            return;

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

    private static void DrawStep(DrawingContext context, Annotation annotation, Point center, double scale)
    {
        var diameter = AnnotationGeometry.StepDiameter(annotation.StrokeWidth);
        var radius = diameter * scale / 2;
        context.DrawEllipse(new SolidColorBrush(annotation.Color), null, center, radius, radius);

        var text = annotation.Text ?? "";
        var fontSize = AnnotationGeometry.StepFontSize(diameter, text);
        if (!StepDigits.TryGetValue((text, fontSize), out var digits))
        {
            if (StepDigits.Count > 256)
                StepDigits.Clear();
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, StepTypeface, fontSize, new SolidColorBrush(default));
            var outline = formatted.BuildGeometry(default);
            if (outline is null)
                return;
            StepDigits[(text, fontSize)] = digits = (outline, outline.Bounds);
        }
        var matrix = Matrix.CreateTranslation(-digits.Bounds.Center.X, -digits.Bounds.Center.Y) *
            Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(center.X, center.Y);
        using (context.PushTransform(matrix))
            context.DrawGeometry(new SolidColorBrush(AnnotationGeometry.StepTextColor(annotation.Color)), null, digits.Outline);
    }

    // Preview of the annotation being dragged. Text uses Avalonia text layout; mosaic and blur show their area, since the
    // effect itself needs the exported pixels.
    private void DrawMoving(DrawingContext context, Annotation annotation, Rect image, double scale, DrawingRectangle source)
    {
        var origin = new Point(image.X + (annotation.Points[0].X - source.X) * scale, image.Y + (annotation.Points[0].Y - source.Y) * scale);
        if (annotation.Effect == EditorTool.Text)
        {
            var size = annotation.StrokeWidth * scale;
            var family = annotation.FontFamily is { Length: > 0 } name ? new FontFamily(name) : FontFamily.Default;
            var formatted = new FormattedText(annotation.Text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(family, annotation.Italic ? FontStyle.Italic : FontStyle.Normal,
                    annotation.Bold ? FontWeight.Bold : FontWeight.Normal),
                size, new SolidColorBrush(annotation.Color));
            context.DrawText(formatted, new Point(origin.X, origin.Y + size - formatted.Baseline));
        }
        else if (annotation.Effect is EditorTool.Mosaic or EditorTool.Blur)
        {
            var box = AnnotationGeometry.Bounds(annotation);
            using (context.PushOpacity(0.2))
                context.DrawRectangle(ThemeBrush("AccentBrush"), null, new Rect(image.X + (box.X - source.X) * scale,
                    image.Y + (box.Y - source.Y) * scale, box.Width * scale, box.Height * scale));
        }
        else
            DrawAnnotation(context, annotation, image, scale, source);
    }

    private void DrawSelection(DrawingContext context, Annotation annotation, Rect image, double scale, DrawingRectangle source)
    {
        const double padding = 3;
        const double handle = 7;
        var box = AnnotationGeometry.Bounds(annotation);
        var view = new Rect(image.X + (box.X - source.X) * scale, image.Y + (box.Y - source.Y) * scale,
            box.Width * scale, box.Height * scale).Inflate(padding);
        var accent = ThemeBrush("AccentBrush");
        if (selectionPen is null || !ReferenceEquals(selectionPen.Brush, accent))
        {
            selectionPen = new Pen(accent, 1.5, SelectionDash);
            handlePen = new Pen(accent, 1.5);
        }
        context.DrawRectangle(null, selectionPen, view);
        var fill = ThemeBrush("SurfaceBrush");
        foreach (var corner in new[] { view.TopLeft, view.TopRight, view.BottomLeft, view.BottomRight })
            context.DrawRectangle(fill, handlePen, new Rect(corner.X - handle / 2, corner.Y - handle / 2, handle, handle));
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
        {
            // Selection mode: the empty canvas around the image deselects too (no pan from there, as before).
            if (Tool == EditorTool.None && crop is null)
                ClearSelection();
            return;
        }
        if (crop is not null)
            crop.StartDrag(ToPixel(position, layout), edges);
        else if (Tool == EditorTool.None)
        {
            var point = ToDocumentPoint(position, layout);
            var index = HitIndex(point, layout.Scale);
            if (index >= 0)
            {
                SetSelected(Document!.Marks[index]);
                moving = selected;
                moveAnchor = point;
                moveDelta = default;
                InvalidateVisual();
            }
            else
            {
                panStart = position;
                originalPan = pan;
                panMoved = false;
            }
        }
        else if (Tool == EditorTool.Step)
        {
            var document = Document!;
            document.Add(Annotation.CreateStep(ToAnnotationPoint(ToPixel(position, layout)), SelectedColor, SelectedWidth,
                AnnotationGeometry.NextStepNumber(document.Marks)));
            HistoryChanged?.Invoke();
            InvalidateVisual();
            Focus();
            e.Handled = true;
            return;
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
            horizontalHighlight = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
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
        if (moving is not null)
        {
            var document = ToDocumentPoint(position, layout);
            moveDelta = (MathF.Round(document.X - moveAnchor.X), MathF.Round(document.Y - moveAnchor.Y));
            // A mosaic or blur keeps covering its original place while dragged: removing it from the raster would show
            // the pixels it hides (a privacy risk when sharing the screen), so only other annotations get a base without them.
            if (movingBase is null && moveDelta != default && !IsEffect(moving) && Document is { UseRasterPreview: true } target)
                movingBase = target.CreateRasterPreviewWithout(moving);
            InvalidateVisual();
        }
        else if (panStart is { } anchor)
        {
            pan = originalPan + (position - anchor);
            panMoved |= Math.Abs(position.X - anchor.X) + Math.Abs(position.Y - anchor.Y) > 3;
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
            var markPoint = ToAnnotationPoint(point);
            if (markPoint == stroke[^1])
                return;
            horizontalHighlight = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            if (Tool is EditorTool.Pencil or EditorTool.Highlight || stroke.Count == 1)
                stroke.Add(markPoint);
            else
                stroke[1] = markPoint;
            InvalidateVisual();
        }
        else if (Tool == EditorTool.None)
        {
            Cursor = HitIndex(ToDocumentPoint(position, layout), layout.Scale) >= 0 ? Move : null;
        }
        else if (crop is not null)
        {
            Cursor = HitTest(position, layout) switch
            {
                CropEdges.Left or CropEdges.Right => Horizontal,
                CropEdges.Top or CropEdges.Bottom => Vertical,
                (CropEdges.Left | CropEdges.Top) or (CropEdges.Right | CropEdges.Bottom) => BackDiagonal,
                (CropEdges.Right | CropEdges.Top) or (CropEdges.Left | CropEdges.Bottom) => ForwardDiagonal,
                _ => Cross
            };
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured != this)
            return;

        OnPointerMoved(e);
        if (moving is { } original && Document is { } target)
        {
            var index = target.IndexOf(original);
            if (index >= 0 && moveDelta != default)
            {
                target.Replace(index, AnnotationGeometry.Translate(original, moveDelta.X, moveDelta.Y));
                SetSelected(target.Marks[index]);
                HistoryChanged?.Invoke();
            }
            CancelMove();
            InvalidateVisual();
        }
        else if (panStart is not null && !panMoved)
            ClearSelection();
        if (Document is { } document && Annotation.Create(Tool, stroke, strokeColor, strokeWidth, horizontalHighlight) is { } annotation)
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
        CancelMove();
        stroke.Clear();
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.KeyModifiers == KeyModifiers.None)
            e.Handled = HandleKey(e.Key);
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

    private DrawingPointF ToDocumentPoint(Point point, (Rect Image, double Scale) layout)
    {
        var region = Document!.Region;
        return new DrawingPointF((float)((point.X - layout.Image.X) / layout.Scale) + region.X,
            (float)((point.Y - layout.Image.Y) / layout.Scale) + region.Y);
    }

    // The selected annotation wins when it is under the pointer, so a drag on overlapping marks keeps moving it.
    private int HitIndex(DrawingPointF point, double scale)
    {
        if (Document is not { } document)
            return -1;
        var current = SelectedIndex;
        if (current >= 0 && AnnotationGeometry.HitTest([document.Marks[current]], point, scale, document.Region) == 0)
            return current;
        return AnnotationGeometry.HitTest(document.Marks, point, scale, document.Region);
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
