using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cursors = System.Windows.Input.Cursors;
using Brushes = System.Windows.Media.Brushes;
using System.Windows.Shapes;
using SnipIt.Utils;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace SnipIt.Views;

public partial class EditorWindow
{
    private CropSelection? _cropSelection;
    private readonly Rectangle[] _cropShade = new Rectangle[CropSelection.OutsideRegionCount];
    private readonly Rectangle _cropFrame = new() { Stroke = Brushes.DodgerBlue };
    private readonly (Polyline Outline, Polyline Mark)[] _cropHandles = new (Polyline, Polyline)[CropSelection.Handles.Length];

    private void InitializeCropControls()
    {
        var shade = new SolidColorBrush(System.Windows.Media.Color.FromArgb(CropSelection.OutsideShadeAlpha, 0, 0, 0));
        shade.Freeze();
        for (var i = 0; i < _cropShade.Length; i++)
        {
            _cropShade[i] = new Rectangle { Fill = shade };
            CropCanvas.Children.Add(_cropShade[i]);
        }
        CropCanvas.Children.Add(_cropFrame);
        for (var i = 0; i < _cropHandles.Length; i++)
        {
            var outline = new Polyline { Stroke = Brushes.Black, StrokeLineJoin = PenLineJoin.Round };
            var mark = new Polyline { Stroke = Brushes.White, StrokeLineJoin = PenLineJoin.Round };
            _cropHandles[i] = (outline, mark);
            CropCanvas.Children.Add(outline);
            CropCanvas.Children.Add(mark);
        }
        DrawingCanvas.LostMouseCapture += (_, _) => _cropSelection?.EndDrag();
    }

    private void SelectCropTool(bool selected)
    {
        CropCanvas.Visibility = CropActions.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        if (!selected)
        {
            CancelCropDrag();
            _cropSelection = null;
            return;
        }

        _cropSelection ??= new CropSelection(_originalBitmap.Size);
        LayoutCropSelection();
        DrawingCanvas.Focus();
    }

    private void CancelCropDrag()
    {
        if (_cropSelection?.IsDragging != true) return;
        _cropSelection.EndDrag();
        DrawingCanvas.ReleaseMouseCapture();
    }

    private void LayoutCropSelection()
    {
        if (_cropSelection == null || double.IsNaN(DrawingCanvas.Width)) return;
        var rect = _cropSelection.Bounds;
        StatusText.Text = $"{rect.Width} × {rect.Height} px · Enter 적용 · Esc 취소";
        _cropFrame.Width = rect.Width;
        _cropFrame.Height = rect.Height;
        _cropFrame.StrokeThickness = Math.Min(rect.Width, 2 / CanvasScale.ScaleX);
        Canvas.SetLeft(_cropFrame, rect.Left);
        Canvas.SetTop(_cropFrame, rect.Top);
        Span<System.Drawing.Rectangle> outside = stackalloc System.Drawing.Rectangle[CropSelection.OutsideRegionCount];
        _cropSelection.GetOutsideBounds(outside);
        for (var i = 0; i < outside.Length; i++)
        {
            var region = outside[i];
            var shade = _cropShade[i];
            shade.Width = region.Width;
            shade.Height = region.Height;
            Canvas.SetLeft(shade, region.Left);
            Canvas.SetTop(shade, region.Top);
        }
        var unitsX = 1 / CanvasScale.ScaleX;
        var unitsY = 1 / CanvasScale.ScaleY;
        for (var i = 0; i < _cropHandles.Length; i++)
        {
            var (start, middle, end) = _cropSelection.HandlePath(CropSelection.Handles[i], 1, 1, unitsX, unitsY);
            var (outline, mark) = _cropHandles[i];
            var points = new PointCollection { new(start.X, start.Y), new(middle.X, middle.Y), new(end.X, end.Y) };
            outline.Points = points;
            mark.Points = points;
            outline.StrokeThickness = 5 * unitsX;
            mark.StrokeThickness = 3 * unitsX;
        }
    }

    private static System.Drawing.Point CropPixel(Point point) => new((int)Math.Round(point.X), (int)Math.Round(point.Y));

    private CropEdges CropHandleAt(Point point) => _cropSelection?.HitTest(point.X, point.Y, 1, 1,
        9 / CanvasScale.ScaleX, 9 / CanvasScale.ScaleY) ?? CropEdges.None;

    private void UpdateCropCursor(CropEdges edges)
    {
        DrawingCanvas.Cursor = edges switch
        {
            CropEdges.Left or CropEdges.Right => Cursors.SizeWE,
            CropEdges.Top or CropEdges.Bottom => Cursors.SizeNS,
            (CropEdges.Left | CropEdges.Top) or (CropEdges.Right | CropEdges.Bottom) => Cursors.SizeNWSE,
            (CropEdges.Right | CropEdges.Top) or (CropEdges.Left | CropEdges.Bottom) => Cursors.SizeNESW,
            _ => Cursors.Cross
        };
    }

    private void StartCropDrag(Point point)
    {
        if (_cropSelection == null) return;
        var edges = CropHandleAt(point);
        if (!DrawingCanvas.CaptureMouse()) return;
        _cropSelection.StartDrag(CropPixel(point), edges);
        UpdateCropCursor(edges);
    }

    private void MoveCropDrag(Point point)
    {
        if (_cropSelection?.IsDragging != true)
        {
            UpdateCropCursor(CropHandleAt(point));
            return;
        }
        _cropSelection.Move(CropPixel(point));
        LayoutCropSelection();
    }

    private void ApplyCrop()
    {
        if (_cropSelection is not { } selection || selection.IsDragging) return;
        var region = selection.Bounds;
        SelectTool("Select");
        if (region.Size == _originalBitmap.Size) return;

        SaveState();
        var croppedBitmap = _originalBitmap.Clone(region, _originalBitmap.PixelFormat);
        _originalBitmap.Dispose();
        _originalBitmap = croppedBitmap;
        DrawingCanvas.Children.Clear();
        LoadImage(_originalBitmap);
        UpdateImageSizeText();
        CopyToClipboard(automatic: true);
        StatusText.Text = "이미지가 잘렸습니다";
    }

    private void BtnCrop_Click(object sender, RoutedEventArgs e) => SelectTool("Crop");
    private void BtnApplyCrop_Click(object sender, RoutedEventArgs e) => ApplyCrop();
    private void BtnCancelCrop_Click(object sender, RoutedEventArgs e) => SelectTool("Select");
}
