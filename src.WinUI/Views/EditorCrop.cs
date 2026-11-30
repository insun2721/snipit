using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SnipIt.Services;
using SnipIt.Utils;
using Drawing = System.Drawing;

namespace SnipIt.Views;

internal sealed partial class EditorWindow
{
    private CropSelection? cropSelection;
    private Pointer? cropPointer;
    private readonly Canvas cropLayer = new() { IsHitTestVisible = false };
    private readonly Rectangle[] cropShade = new Rectangle[CropSelection.OutsideRegionCount];
    private readonly Rectangle cropFrame = new() { Stroke = Ui.Blue, StrokeThickness = 2 };
    private readonly (Polyline Outline, Polyline Mark)[] cropHandles = new (Polyline, Polyline)[CropSelection.Handles.Length];
    private readonly StackPanel cropActions = new() { Orientation = Orientation.Horizontal, Spacing = 4, Visibility = Visibility.Collapsed };

    private void InitializeCropControls()
    {
        cropActions.Children.Add(Ui.AsyncButton(Ui.L("자르기 적용"), ApplyCrop, true));
        cropActions.Children.Add(Ui.Button(Ui.L("자르기 취소"), () => SelectTool("Select", Ui.ToolLabel("Select"))));
        var shade = new SolidColorBrush(Windows.UI.Color.FromArgb(CropSelection.OutsideShadeAlpha, 0, 0, 0));
        for (var i = 0; i < cropShade.Length; i++)
        {
            cropShade[i] = new Rectangle { Fill = shade };
            cropLayer.Children.Add(cropShade[i]);
        }
        cropLayer.Children.Add(cropFrame);
        var white = new SolidColorBrush(Microsoft.UI.Colors.White);
        var black = new SolidColorBrush(Microsoft.UI.Colors.Black);
        for (var i = 0; i < cropHandles.Length; i++)
        {
            var outline = new Polyline { Stroke = black, StrokeThickness = 5, StrokeLineJoin = PenLineJoin.Round };
            var mark = new Polyline { Stroke = white, StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round };
            cropHandles[i] = (outline, mark);
            cropLayer.Children.Add(outline);
            cropLayer.Children.Add(mark);
        }
    }

    private void SetCropMode(bool selected)
    {
        cropActions.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        if (!selected)
        {
            EndCropDrag();
            cropSelection = null;
            canvas.Children.Remove(cropLayer);
            return;
        }

        if (rendered == null) return;
        cropSelection ??= new CropSelection(rendered.Size);
        if (!canvas.Children.Contains(cropLayer)) canvas.Children.Add(cropLayer);
        LayoutCropSelection();
        scroll.Focus(FocusState.Programmatic);
    }

    private void LayoutCropSelection()
    {
        if (cropSelection == null || rendered == null || double.IsNaN(canvas.Width)) return;
        double scaleX = canvas.Width / rendered.Width;
        double scaleY = canvas.Height / rendered.Height;
        var bounds = cropSelection.Bounds;
        status.Text = $"{bounds.Width} × {bounds.Height} px · " + Ui.L("Enter 적용 · Esc 취소");
        cropLayer.Width = canvas.Width;
        cropLayer.Height = canvas.Height;
        cropFrame.Width = bounds.Width * scaleX;
        cropFrame.Height = bounds.Height * scaleY;
        Canvas.SetLeft(cropFrame, bounds.Left * scaleX);
        Canvas.SetTop(cropFrame, bounds.Top * scaleY);
        Span<Drawing.Rectangle> outside = stackalloc Drawing.Rectangle[CropSelection.OutsideRegionCount];
        cropSelection.GetOutsideBounds(outside);
        for (var i = 0; i < outside.Length; i++)
        {
            var region = outside[i];
            var shade = cropShade[i];
            shade.Width = region.Width * scaleX;
            shade.Height = region.Height * scaleY;
            Canvas.SetLeft(shade, region.Left * scaleX);
            Canvas.SetTop(shade, region.Top * scaleY);
        }
        for (var i = 0; i < cropHandles.Length; i++)
        {
            var (start, middle, end) = cropSelection.HandlePath(CropSelection.Handles[i], scaleX, scaleY, 1, 1);
            var (outline, mark) = cropHandles[i];
            outline.Points = new PointCollection { new(start.X, start.Y), new(middle.X, middle.Y), new(end.X, end.Y) };
            mark.Points = new PointCollection { new(start.X, start.Y), new(middle.X, middle.Y), new(end.X, end.Y) };
        }
    }

    private Drawing.Point CropPixel(PointerRoutedEventArgs e) => Drawing.Point.Round(Point(e));

    private CropEdges CropHandleAt(PointerRoutedEventArgs e)
    {
        if (cropSelection == null || rendered == null) return CropEdges.None;
        var point = e.GetCurrentPoint(canvas).Position;
        return cropSelection.HitTest(point.X, point.Y, canvas.Width / rendered.Width, canvas.Height / rendered.Height, 9, 9);
    }

    private void UpdateCropCursor(CropEdges edges)
    {
        canvas.SetToolCursor(edges switch
        {
            CropEdges.Left or CropEdges.Right => InputSystemCursorShape.SizeWestEast,
            CropEdges.Top or CropEdges.Bottom => InputSystemCursorShape.SizeNorthSouth,
            (CropEdges.Left | CropEdges.Top) or (CropEdges.Right | CropEdges.Bottom) => InputSystemCursorShape.SizeNorthwestSoutheast,
            (CropEdges.Right | CropEdges.Top) or (CropEdges.Left | CropEdges.Bottom) => InputSystemCursorShape.SizeNortheastSouthwest,
            _ => InputSystemCursorShape.Cross
        });
    }

    private void StartCropDrag(PointerRoutedEventArgs e)
    {
        if (cropSelection == null || rendered == null || cropPointer != null) return;
        var edges = CropHandleAt(e);
        scroll.Focus(FocusState.Pointer);
        if (!canvas.CapturePointer(e.Pointer)) return;
        cropPointer = e.Pointer;
        cropSelection.StartDrag(CropPixel(e), edges);
        UpdateCropCursor(edges);
        e.Handled = true;
    }

    private bool MoveCropDrag(PointerRoutedEventArgs e)
    {
        if (cropSelection?.IsDragging != true)
        {
            UpdateCropCursor(CropHandleAt(e));
            return false;
        }
        if (cropPointer?.PointerId != e.Pointer.PointerId) return false;
        cropSelection.Move(CropPixel(e));
        LayoutCropSelection();
        e.Handled = true;
        return true;
    }

    private void EndCropDrag()
    {
        cropSelection?.EndDrag();
        var pointer = cropPointer;
        cropPointer = null;
        if (pointer != null) canvas.ReleasePointerCapture(pointer);
    }

    private async Task ApplyCrop()
    {
        if (working || loadingHistory || rendered == null || cropSelection is not { } selection || selection.IsDragging) return;
        var region = selection.Bounds;
        SelectTool("Select", Ui.ToolLabel("Select"));
        if (region.Size == rendered.Size) return;
        document.Add(new EditMark("Crop", [new(region.Left, region.Top), new(region.Right, region.Bottom)], Drawing.Color.Empty, 0));
        await Refresh();
        await AutoCopyEdit();
    }
}
