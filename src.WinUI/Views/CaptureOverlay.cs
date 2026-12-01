using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Windowing;
using Drawing=System.Drawing;
using SnipIt.Models;
using SnipIt.Utils;
namespace SnipIt.Views;
internal sealed class CaptureOverlay:Window
{
 internal readonly record struct Selection(Drawing.Rectangle Bounds, bool OpenInEditor = false);
 private readonly TaskCompletionSource<Selection?> result=new(TaskCreationOptions.RunContinuationsAsynchronously);
 private readonly ToolCanvas canvas=new();
 private readonly ContentControl input=new(){IsTabStop=true,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
 private readonly Drawing.Rectangle bounds;
 private readonly Drawing.Bitmap snapshot;
 private readonly Rectangle outline=new(){Stroke=Ui.Blue,StrokeThickness=2,IsHitTestVisible=false};
 private readonly Rectangle[] shades=new Rectangle[4];
 private readonly SolidColorBrush coordinateColor = new(Windows.UI.Color.FromArgb(255, 255, 242, 117));
 private readonly TextBlock coordinates = new()
 {
  FontFamily = new FontFamily("Consolas"), FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.Bold
 };
 private readonly Border coordinateBadge;
 private const int MagnifiedSize = 144;
 private readonly Image magnified=new(){Width=MagnifiedSize,Height=MagnifiedSize,Stretch=Stretch.Fill};
 private readonly Border magnifier;
 private readonly Border verticalGuide, horizontalGuide;
 private readonly Microsoft.UI.Input.InputCursor captureCursor;
 private readonly Rectangle centerMarker = new()
 {
  Width = 5, Height = 5, Fill = new SolidColorBrush(Microsoft.UI.Colors.Red)
 };
 private readonly System.Diagnostics.Stopwatch throttle=System.Diagnostics.Stopwatch.StartNew();
 private Windows.Foundation.Point start, current;
 private bool selecting,closed;
 private CaptureOverlay(Drawing.Bitmap bitmap, BitmapSource preview, Drawing.Rectangle physical, bool editOnEscape)
 {
  captureCursor = canvas.SetCaptureCursor();
  snapshot = bitmap; // The caller keeps the bitmap alive until Select completes.
  bounds = physical;
  Title = Ui.L("SnipIt 영역 선택");
  canvas.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
  var surface = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Black) };
  surface.Children.Add(new Image { Source = preview, Stretch = Stretch.Fill, IsHitTestVisible = false });
  surface.Children.Add(canvas);
  input.Content = surface;
  Content = input;
  for(int i=0;i<4;i++){shades[i]=new Rectangle{Fill=new SolidColorBrush(Windows.UI.Color.FromArgb((byte)(255*Math.Clamp(AppSettingsConfig.Instance.CaptureDimmingOpacity,0,100)/100),0,0,0)),IsHitTestVisible=false};canvas.Children.Add(shades[i]);}
  canvas.Children.Add(outline);
  var help = Ui.Text(Ui.L(editOnEscape ? "드래그해서 영역 선택 · Esc 편집기로 열기" : "드래그해서 영역 선택 · Esc 취소"), 16);
  help.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
  var hint = new Border
  {
   Child = help, Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 16, 24, 32)),
   CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 4, 8, 4), IsHitTestVisible = false
  };
  canvas.Children.Add(hint);
  Canvas.SetLeft(hint, 20);
  Canvas.SetTop(hint, 16);
  var zoomView = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Black) };
  zoomView.Children.Add(magnified);
  var guide = new SolidColorBrush(Windows.UI.Color.FromArgb(128, 128, 128, 128));
  verticalGuide = new Border { HorizontalAlignment = HorizontalAlignment.Center, Background = guide };
  horizontalGuide = new Border { VerticalAlignment = VerticalAlignment.Center, Background = guide };
  zoomView.Children.Add(verticalGuide);
  zoomView.Children.Add(horizontalGuide);
  var centerLayer = new Canvas();
  centerLayer.Children.Add(centerMarker);
  zoomView.Children.Add(centerLayer);
  magnifier = new Border
  {
   Child = zoomView, BorderBrush = Ui.Blue, BorderThickness = new Thickness(2),
   IsHitTestVisible = false, Visibility = Visibility.Collapsed
  };
  canvas.Children.Add(magnifier);
  var cancel=Ui.Button(Ui.L(editOnEscape ? "캡처 취소" : "취소 · Esc"),Close);canvas.Children.Add(cancel);Canvas.SetLeft(cancel,20);Canvas.SetTop(cancel,52);
  coordinates.Foreground = coordinateColor;
  coordinateBadge = new Border
  {
   Child = coordinates, Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 16, 24, 32)),
   BorderBrush = coordinateColor, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
   Padding = new Thickness(10, 5, 10, 5), IsHitTestVisible = false
  };
  canvas.Children.Add(coordinateBadge);
  canvas.SizeChanged += (_, _) => { if (!selecting) Shade(0, 0, 0, 0); };
  canvas.Loaded += (_, _) =>
  {
   if (NativeMethods.GetCursorPos(out var cursor))
    UpdatePointer(new((cursor.X - bounds.Left) * canvas.ActualWidth / bounds.Width,
                      (cursor.Y - bounds.Top) * canvas.ActualHeight / bounds.Height));
   input.Focus(FocusState.Programmatic);
  };
  canvas.PointerPressed+=(_,e)=>{if(!e.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed)return;start=current=e.GetCurrentPoint(canvas).Position;selecting=true;canvas.CapturePointer(e.Pointer);e.Handled=true;};
  canvas.PointerMoved+=async(_,e)=>
  {
   var p=e.GetCurrentPoint(canvas).Position;
   if (closed || canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return;
   UpdatePointer(p);
   if (throttle.ElapsedMilliseconds < 33) return;
   throttle.Restart();
   var pixelX = (int)(p.X * snapshot.Width / canvas.ActualWidth);
   var pixelY = (int)(p.Y * snapshot.Height / canvas.ActualHeight);
   using var crop = ImageProcessingHelper.CreateMagnifierCrop(snapshot, pixelX, pixelY, 37);
   magnified.Source = await Ui.ImageAsync(crop);
   var scale = canvas.XamlRoot?.RasterizationScale ?? 1;
   const int markerPixels = 5;
   var centerMarkerOffset = (Math.Floor(MagnifiedSize * scale / 2) - markerPixels / 2) / scale;
   centerMarker.Width = centerMarker.Height = verticalGuide.Width = horizontalGuide.Height = markerPixels / scale;
   Canvas.SetLeft(centerMarker, centerMarkerOffset);
   Canvas.SetTop(centerMarker, centerMarkerOffset);
   magnifier.Visibility = Visibility.Visible;
   var position=AppSettingsConfig.Instance.MagnifierPosition;
   bool right=position is MagnifierPosition.TopRight or MagnifierPosition.BottomRight or MagnifierPosition.ScreenTopRight or MagnifierPosition.ScreenBottomRight;
   bool bottom=position is MagnifierPosition.BottomLeft or MagnifierPosition.BottomRight or MagnifierPosition.ScreenBottomLeft or MagnifierPosition.ScreenBottomRight;
   bool fixedPosition=(int)position>=4;
   double mx=fixedPosition?(right?canvas.ActualWidth-168:20):p.X+(right?20:-168);
   double my=fixedPosition?(bottom?canvas.ActualHeight-168:100):p.Y+(bottom?20:-168);
   Canvas.SetLeft(magnifier, Math.Round(Math.Clamp(mx, 0, Math.Max(0, canvas.ActualWidth - 148)) * scale) / scale);
   Canvas.SetTop(magnifier, Math.Round(Math.Clamp(my, 0, Math.Max(0, canvas.ActualHeight - 148)) * scale) / scale);
  };
  canvas.PointerReleased+=(_,e)=>{if(selecting)CompleteSelection(e.GetCurrentPoint(canvas).Position);};
  canvas.PointerCanceled+=(_,_)=>Close();
  input.KeyDown+=(_,e)=>
  {
   if (e.Key == Windows.System.VirtualKey.Escape)
   {
    e.Handled = true;
    if (editOnEscape)
    {
     var selection = selecting && canvas.ActualWidth > 0 && canvas.ActualHeight > 0
      ? ToPhysical(start, current, bounds, canvas.ActualWidth, canvas.ActualHeight)
      : bounds;
     if (selection.Width <= 1 || selection.Height <= 1) selection = bounds;
     result.TrySetResult(new Selection(selection, OpenInEditor: true));
    }
    Close();
    return;
   }
   if(canvas.ActualWidth<=0||canvas.ActualHeight<=0||!SnipIt.Utils.NativeMethods.GetCursorPos(out var cursor))return;
   var step=Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)?10:1;
   var dx=e.Key==Windows.System.VirtualKey.Left?-step:e.Key==Windows.System.VirtualKey.Right?step:0;
   var dy=e.Key==Windows.System.VirtualKey.Up?-step:e.Key==Windows.System.VirtualKey.Down?step:0;
   if(dx!=0||dy!=0){SnipIt.Utils.NativeMethods.SetCursorPos(Math.Clamp(cursor.X+dx,bounds.Left,bounds.Right-1),Math.Clamp(cursor.Y+dy,bounds.Top,bounds.Bottom-1));e.Handled=true;return;}
   var point=new Windows.Foundation.Point((cursor.X-bounds.X)*canvas.ActualWidth/bounds.Width,(cursor.Y-bounds.Y)*canvas.ActualHeight/bounds.Height);
   if(e.Key==Windows.System.VirtualKey.Space){if(selecting)CompleteSelection(point);else{start=current=point;selecting=true;}e.Handled=true;}
   else if(e.Key==Windows.System.VirtualKey.Enter&&selecting){CompleteSelection(point);e.Handled=true;}
  };
  Closed+=(_,_)=>{closed=true;captureCursor.Dispose();magnified.Source=null;result.TrySetResult(null);};
  if(AppWindow.Presenter is OverlappedPresenter presenter){presenter.SetBorderAndTitleBar(false,false);presenter.IsAlwaysOnTop=true;presenter.IsResizable=false;}
  NativeMethods.ApplyDarkMode(Ui.Handle(this));
 }
 private void UpdatePointer(Windows.Foundation.Point point)
 {
  if (canvas.ActualWidth <= 0 || canvas.ActualHeight <= 0) return;
  current = point;
  var scaleX = bounds.Width / canvas.ActualWidth;
  var scaleY = bounds.Height / canvas.ActualHeight;
  var x = bounds.Left + (int)Math.Round(point.X * scaleX);
  var y = bounds.Top + (int)Math.Round(point.Y * scaleY);
  if (NativeMethods.GetCursorPos(out var cursor))
  {
   x = cursor.X;
   y = cursor.Y;
  }

  if (selecting)
  {
   var left = Math.Min(point.X, start.X);
   var top = Math.Min(point.Y, start.Y);
   outline.Width = Math.Abs(point.X - start.X);
   outline.Height = Math.Abs(point.Y - start.Y);
   Canvas.SetLeft(outline, left);
   Canvas.SetTop(outline, top);
   Shade(left, top, outline.Width, outline.Height);
   var selection = ToPhysical(start, point, bounds, canvas.ActualWidth, canvas.ActualHeight);
   coordinates.Text = $"{selection.Width} × {selection.Height} px";
  }
  else
  {
   coordinates.Text = $"X: {x}  Y: {y}";
  }

  var monitor = System.Windows.Forms.Screen.FromPoint(new Drawing.Point(x, y)).Bounds;
  var monitorLeft = (monitor.Left - bounds.Left) / scaleX;
  var monitorTop = (monitor.Top - bounds.Top) / scaleY;
  var monitorRight = (monitor.Right - bounds.Left) / scaleX;
  var monitorBottom = (monitor.Bottom - bounds.Top) / scaleY;
  coordinateBadge.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
  var size = coordinateBadge.DesiredSize;
  const double gap = 14;
  var badgeLeft = point.X + gap;
  if (badgeLeft + size.Width > monitorRight) badgeLeft = point.X - size.Width - gap;
  var badgeTop = point.Y - size.Height - gap;
  if (badgeTop < monitorTop) badgeTop = point.Y + gap;
  Canvas.SetLeft(coordinateBadge, Math.Clamp(badgeLeft, monitorLeft, Math.Max(monitorLeft, monitorRight - size.Width)));
  Canvas.SetTop(coordinateBadge, Math.Clamp(badgeTop, monitorTop, Math.Max(monitorTop, monitorBottom - size.Height)));
 }

 private void CompleteSelection(Windows.Foundation.Point end)
 {
  selecting=false;var rect=ToPhysical(start,end,bounds,canvas.ActualWidth,canvas.ActualHeight);
  if(rect.Width>1&&rect.Height>1){result.TrySetResult(new Selection(rect));Close();}
 }
 internal static Drawing.Rectangle ToPhysical(Windows.Foundation.Point start,Windows.Foundation.Point end,Drawing.Rectangle bounds,double width,double height)
 {
  // Snap floating-point round-trip noise at integer pixel boundaries only.
  static double Pixel(double value){var nearest=Math.Round(value);return Math.Abs(value-nearest)<0.001?nearest:value;}
  int left=(int)Math.Floor(Pixel(Math.Min(start.X,end.X)*bounds.Width/width)),top=(int)Math.Floor(Pixel(Math.Min(start.Y,end.Y)*bounds.Height/height));
  int right=(int)Math.Ceiling(Pixel(Math.Max(start.X,end.X)*bounds.Width/width)),bottom=(int)Math.Ceiling(Pixel(Math.Max(start.Y,end.Y)*bounds.Height/height));
  return Drawing.Rectangle.Intersect(Drawing.Rectangle.FromLTRB(bounds.X+left,bounds.Y+top,bounds.X+right,bounds.Y+bottom),bounds);
 }
 private void Shade(double x,double y,double width,double height)
 {
  var w=canvas.ActualWidth;var h=canvas.ActualHeight;
  var areas=new[]{new Windows.Foundation.Rect(0,0,w,Math.Max(0,y)),new Windows.Foundation.Rect(0,y,Math.Max(0,x),Math.Max(0,height)),new Windows.Foundation.Rect(x+width,y,Math.Max(0,w-x-width),Math.Max(0,height)),new Windows.Foundation.Rect(0,y+height,w,Math.Max(0,h-y-height))};
  for(int i=0;i<4;i++){Canvas.SetLeft(shades[i],areas[i].X);Canvas.SetTop(shades[i],areas[i].Y);shades[i].Width=areas[i].Width;shades[i].Height=areas[i].Height;}
 }
 public static async Task<Selection?> Select(Drawing.Bitmap image, Drawing.Rectangle bounds, bool editOnEscape)
 {
  var preview = await Ui.ImageAsync(image);
  var window = new CaptureOverlay(image, preview, bounds, editOnEscape);
  await window.ShowWhenReady();
  return await window.result.Task;
 }

 private async Task ShowWhenReady()
 {
  var hwnd = Ui.Handle(this);
  int enabled = 1;
  NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_TRANSITIONS_FORCEDISABLED, ref enabled, sizeof(int));
  var cloaked = NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAK, ref enabled, sizeof(int)) == 0;
  var firstFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
  var framesRemaining = 2;

  void OnRendered(object? sender, object args)
  {
   if (canvas.IsLoaded && --framesRemaining == 0) firstFrame.TrySetResult();
  }

  if (cloaked) CompositionTarget.Rendered += OnRendered;
  try
  {
   AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(bounds.X, bounds.Y, bounds.Width, bounds.Height));
   Activate();
   if (cloaked)
   {
    await Task.WhenAny(firstFrame.Task, result.Task, Task.Delay(500));
    if (!closed) NativeMethods.DwmFlush();
   }
  }
  finally
  {
   if (cloaked)
   {
    CompositionTarget.Rendered -= OnRendered;
    if (!closed)
    {
     int disabled = 0;
     NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAK, ref disabled, sizeof(int));
    }
   }
  }

  if (!closed)
  {
   Activate();
   input.Focus(FocusState.Programmatic);
  }
 }
}
