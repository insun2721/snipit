using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SnipIt.Models;
using SnipIt.Services;
using SnipIt.Utils;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace SnipIt.Views;

public partial class CaptureOverlay : Window
{
    private Bitmap? _screenBitmap;
    private System.Windows.Point _startPoint;
    private System.Windows.Point _currentPoint;
    private bool _isSelecting;
    private Rectangle? _selectionRect;
    private Rectangle? _topOverlay;
    private Rectangle? _bottomOverlay;
    private Rectangle? _leftOverlay;
    private Rectangle? _rightOverlay;

    // Throttle magnifier updates to reduce GC pressure (synced to display refresh rate)
    private DateTime _lastMagnifierUpdate = DateTime.MinValue;
    private readonly int _magnifierUpdateIntervalMs = NativeMethods.GetFrameIntervalMs();

    public Bitmap? CapturedImage { get; private set; }
    internal bool OpenInEditor { get; private set; }

    public CaptureOverlay()
    {
        InitializeComponent();
        _screenBitmap = ScreenCaptureService.CaptureFullScreen();
        try
        {
            BackgroundImage.Source = BitmapToImageSource(_screenBitmap);
            InitializeOverlays();
            Cursor = System.Windows.Interop.CursorInteropHelper.Create(CapturePointer.Create());
        }
        catch
        {
            _screenBitmap.Dispose();
            throw;
        }

        // Initial size (will be adjusted in SourceInitialized)
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        SourceInitialized += CaptureOverlay_SourceInitialized;
        Loaded += CaptureOverlay_Loaded;
        OverlayCanvas.SizeChanged += (_, _) => UpdateOverlays(_isSelecting ? GetSelectionRect() : new Rect(0, 0, 0, 0));
    }

    private void CaptureOverlay_SourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;

        // Use EnumDisplayMonitors to get actual physical screen bounds
        var monitors = new List<MONITORINFO>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData) =>
        {
            var mi = new MONITORINFO();
            mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>();
            if (GetMonitorInfo(hMonitor, ref mi))
            {
                monitors.Add(mi);
            }
            return true;
        }, IntPtr.Zero);

        if (monitors.Count == 0) return;

        // Calculate bounding rectangle of all monitors
        int minX = int.MaxValue, minY = int.MaxValue;
        int maxX = int.MinValue, maxY = int.MinValue;

        foreach (var mi in monitors)
        {
            minX = Math.Min(minX, mi.rcMonitor.Left);
            minY = Math.Min(minY, mi.rcMonitor.Top);
            maxX = Math.Max(maxX, mi.rcMonitor.Right);
            maxY = Math.Max(maxY, mi.rcMonitor.Bottom);
        }

        // Position window to cover all monitors
        SetWindowPos(hwnd, IntPtr.Zero,
            minX, minY,
            maxX - minX, maxY - minY,
            SWP_NOZORDER | SWP_NOACTIVATE);

    }


    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private void CaptureOverlay_Loaded(object sender, RoutedEventArgs e)
    {
        if (NativeMethods.GetCursorPos(out var cursor))
        {
            _currentPoint = PointFromScreen(new System.Windows.Point(cursor.X, cursor.Y));
            UpdateInfoPanel(_currentPoint);
        }
    }

    private void InitializeOverlays()
    {
        // Use configurable dimming opacity (0-100 → 0-255)
        var config = AppSettingsConfig.Instance;
        byte dimmingAlpha = (byte)(config.CaptureDimmingOpacity * 255 / 100);
        var overlayBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(dimmingAlpha, 0, 0, 0));

        _topOverlay = new Rectangle { Fill = overlayBrush };
        _bottomOverlay = new Rectangle { Fill = overlayBrush };
        _leftOverlay = new Rectangle { Fill = overlayBrush };
        _rightOverlay = new Rectangle { Fill = overlayBrush };

        // Selection rectangle with border
        _selectionRect = new Rectangle
        {
            Stroke = new SolidColorBrush(System.Windows.Media.Color.FromArgb(255, 33, 150, 243)),
            StrokeThickness = 2,
            Fill = System.Windows.Media.Brushes.Transparent,
            Visibility = Visibility.Collapsed
        };

        OverlayCanvas.Children.Add(_topOverlay);
        OverlayCanvas.Children.Add(_bottomOverlay);
        OverlayCanvas.Children.Add(_leftOverlay);
        OverlayCanvas.Children.Add(_rightOverlay);
        OverlayCanvas.Children.Add(_selectionRect);

        // Cover entire canvas initially
        UpdateOverlays(new Rect(0, 0, 0, 0));
    }

    private void UpdateOverlays(Rect selection)
    {
        double canvasWidth = OverlayCanvas.ActualWidth;
        double canvasHeight = OverlayCanvas.ActualHeight;

        if (selection.Width > 0 && selection.Height > 0)
        {
            // Top overlay
            Canvas.SetLeft(_topOverlay!, 0);
            Canvas.SetTop(_topOverlay!, 0);
            _topOverlay!.Width = canvasWidth;
            _topOverlay!.Height = selection.Top;

            // Bottom overlay
            Canvas.SetLeft(_bottomOverlay!, 0);
            Canvas.SetTop(_bottomOverlay!, selection.Bottom);
            _bottomOverlay!.Width = canvasWidth;
            _bottomOverlay!.Height = canvasHeight - selection.Bottom;

            // Left overlay
            Canvas.SetLeft(_leftOverlay!, 0);
            Canvas.SetTop(_leftOverlay!, selection.Top);
            _leftOverlay!.Width = selection.Left;
            _leftOverlay!.Height = selection.Height;

            // Right overlay
            Canvas.SetLeft(_rightOverlay!, selection.Right);
            Canvas.SetTop(_rightOverlay!, selection.Top);
            _rightOverlay!.Width = canvasWidth - selection.Right;
            _rightOverlay!.Height = selection.Height;

            // Selection rectangle
            Canvas.SetLeft(_selectionRect!, selection.Left);
            Canvas.SetTop(_selectionRect!, selection.Top);
            _selectionRect!.Width = selection.Width;
            _selectionRect!.Height = selection.Height;
            _selectionRect!.Visibility = Visibility.Visible;
        }
        else
        {
            // Cover everything when no selection
            Canvas.SetLeft(_topOverlay!, 0);
            Canvas.SetTop(_topOverlay!, 0);
            _topOverlay!.Width = canvasWidth;
            _topOverlay!.Height = canvasHeight;

            _bottomOverlay!.Width = 0;
            _leftOverlay!.Width = 0;
            _rightOverlay!.Width = 0;
            _selectionRect!.Visibility = Visibility.Collapsed;
        }
    }

    private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _startPoint = e.GetPosition(OverlayCanvas);
        _isSelecting = true;
        OverlayCanvas.CaptureMouse();
    }

    private void Canvas_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _currentPoint = e.GetPosition(OverlayCanvas);

        UpdateInfoPanel(_currentPoint);

        // Throttle magnifier updates synced to display refresh rate
        var now = DateTime.Now;
        if ((now - _lastMagnifierUpdate).TotalMilliseconds >= _magnifierUpdateIntervalMs)
        {
            UpdateMagnifier(_currentPoint);
            _lastMagnifierUpdate = now;
        }

        if (_isSelecting)
        {
            var rect = GetSelectionRect();
            UpdateOverlays(rect);
        }
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isSelecting)
        {
            _isSelecting = false;
            OverlayCanvas.ReleaseMouseCapture();

            var rect = GetSelectionRect();
            if (rect.Width > 5 && rect.Height > 5)
            {
                CaptureSelection(rect);
            }
        }
    }

    private Rect GetSelectionRect()
    {
        double x = Math.Min(_startPoint.X, _currentPoint.X);
        double y = Math.Min(_startPoint.Y, _currentPoint.Y);
        double width = Math.Abs(_currentPoint.X - _startPoint.X);
        double height = Math.Abs(_currentPoint.Y - _startPoint.Y);

        return new Rect(x, y, width, height);
    }

    private void UpdateInfoPanel(System.Windows.Point position)
    {
        var screenPoint = PointToScreen(position);
        var monitor = System.Windows.Forms.Screen.FromPoint(
            new System.Drawing.Point((int)screenPoint.X, (int)screenPoint.Y)).Bounds;
        if (_isSelecting && _screenBitmap != null)
        {
            var rect = GetSelectionRect();
            SizeText.Text = $"{(int)(rect.Width * _screenBitmap.Width / ActualWidth)} × " +
                $"{(int)(rect.Height * _screenBitmap.Height / ActualHeight)} px";
        }
        else
        {
            SizeText.Text = $"X: {(int)screenPoint.X}  Y: {(int)screenPoint.Y}";
        }

        InfoPanel.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = InfoPanel.DesiredSize;
        var topLeft = PointFromScreen(new System.Windows.Point(monitor.Left, monitor.Top));
        var bottomRight = PointFromScreen(new System.Windows.Point(monitor.Right, monitor.Bottom));
        const double gap = 14;
        var left = position.X + gap;
        if (left + size.Width > bottomRight.X) left = position.X - size.Width - gap;
        var top = position.Y - size.Height - gap;
        if (top < topLeft.Y) top = position.Y + gap;
        Canvas.SetLeft(InfoPanel, Math.Clamp(left, topLeft.X, Math.Max(topLeft.X, bottomRight.X - size.Width)));
        Canvas.SetTop(InfoPanel, Math.Clamp(top, topLeft.Y, Math.Max(topLeft.Y, bottomRight.Y - size.Height)));
    }

    private void UpdateMagnifier(System.Windows.Point position)
    {
        if (_screenBitmap == null || ActualWidth <= 0 || ActualHeight <= 0) return;

        var magnifierPos = AppSettingsConfig.Instance.MagnifierPosition;
        double magX, magY;
        const double magSize = 120;
        const double padding = 20;

        // Calculate magnifier position based on setting
        switch (magnifierPos)
        {
            case MagnifierPosition.TopRight:
                magX = position.X + padding;
                magY = position.Y - magSize - padding;
                if (magY < 10) magY = position.Y + padding;
                if (magX + magSize > ActualWidth - 10) magX = position.X - magSize - padding;
                break;

            case MagnifierPosition.BottomLeft:
                magX = position.X - magSize - padding;
                magY = position.Y + padding;
                if (magX < 10) magX = position.X + padding;
                if (magY + magSize > ActualHeight - 10) magY = position.Y - magSize - padding;
                break;

            case MagnifierPosition.BottomRight:
                magX = position.X + padding;
                magY = position.Y + padding;
                if (magX + magSize > ActualWidth - 10) magX = position.X - magSize - padding;
                if (magY + magSize > ActualHeight - 10) magY = position.Y - magSize - padding;
                break;

            case MagnifierPosition.ScreenTopLeft:
                magX = 20;
                magY = 20;
                break;

            case MagnifierPosition.ScreenTopRight:
                magX = ActualWidth - magSize - 20;
                magY = 20;
                break;

            case MagnifierPosition.ScreenBottomLeft:
                magX = 20;
                magY = ActualHeight - magSize - 20;
                break;

            case MagnifierPosition.ScreenBottomRight:
                magX = ActualWidth - magSize - 20;
                magY = ActualHeight - magSize - 20;
                break;

            case MagnifierPosition.TopLeft:
            default:
                magX = position.X - magSize - padding;
                magY = position.Y - magSize - padding;
                if (magX < 10) magX = position.X + padding;
                if (magY < 10) magY = position.Y + padding;
                break;
        }

        var dpi = VisualTreeHelper.GetDpi(Magnifier);
        CenterMarker.Width = 5 / dpi.DpiScaleX;
        CenterMarker.Height = 5 / dpi.DpiScaleY;
        Magnifier.Margin = new Thickness(magX, magY, 0, 0);
        Magnifier.Visibility = Visibility.Visible;

        var pixelX = (int)(position.X * _screenBitmap.Width / ActualWidth);
        var pixelY = (int)(position.Y * _screenBitmap.Height / ActualHeight);
        using var crop = ImageProcessingHelper.CreateMagnifierCrop(_screenBitmap, pixelX, pixelY, 61);
        MagnifierImage.Source = BitmapToImageSource(crop);
    }

    private void CaptureSelection(Rect rect)
    {
        if (_screenBitmap == null) return;

        // Calculate scale factor: bitmap uses physical pixels, WPF uses logical units
        double scaleX = (double)_screenBitmap.Width / ActualWidth;
        double scaleY = (double)_screenBitmap.Height / ActualHeight;

        // Convert WPF logical coordinates to bitmap physical pixels
        int x = (int)(rect.X * scaleX);
        int y = (int)(rect.Y * scaleY);
        int width = (int)(rect.Width * scaleX);
        int height = (int)(rect.Height * scaleY);

        // Ensure within bounds
        x = Math.Max(0, Math.Min(x, _screenBitmap.Width - 1));
        y = Math.Max(0, Math.Min(y, _screenBitmap.Height - 1));
        width = Math.Min(width, _screenBitmap.Width - x);
        height = Math.Min(height, _screenBitmap.Height - y);

        if (width > 0 && height > 0)
        {
            var cropRect = new System.Drawing.Rectangle(x, y, width, height);
            CapturedImage = _screenBitmap.Clone(cropRect, _screenBitmap.PixelFormat);
        }

        Close();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Arrow keys for pixel-level cursor control
        int moveAmount = Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift) ? 10 : 1;

        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                OpenInEditor = true;
                var selection = GetSelectionRect();
                if (_isSelecting && selection.Width > 5 && selection.Height > 5)
                {
                    CaptureSelection(selection);
                }
                else
                {
                    CapturedImage = _screenBitmap;
                    _screenBitmap = null;
                    Close();
                }
                break;

            case Key.Enter:
                if (_isSelecting || (_selectionRect?.Visibility == Visibility.Visible))
                {
                    var rect = GetSelectionRect();
                    if (rect.Width > 5 && rect.Height > 5)
                    {
                        CaptureSelection(rect);
                    }
                }
                break;

            case Key.Left:
                MoveCursor(-moveAmount, 0);
                e.Handled = true;
                break;

            case Key.Right:
                MoveCursor(moveAmount, 0);
                e.Handled = true;
                break;

            case Key.Up:
                MoveCursor(0, -moveAmount);
                e.Handled = true;
                break;

            case Key.Down:
                MoveCursor(0, moveAmount);
                e.Handled = true;
                break;

            case Key.Space:
                // Space to start/confirm selection at current position
                if (!_isSelecting)
                {
                    // Start selection
                    _startPoint = _currentPoint;
                    _isSelecting = true;
                    OverlayCanvas.CaptureMouse();
                }
                else
                {
                    // Confirm selection
                    _isSelecting = false;
                    OverlayCanvas.ReleaseMouseCapture();
                    var rect = GetSelectionRect();
                    if (rect.Width > 5 && rect.Height > 5)
                    {
                        CaptureSelection(rect);
                    }
                }
                e.Handled = true;
                break;
        }
    }

    private void MoveCursor(int deltaX, int deltaY)
    {
        if (NativeMethods.GetCursorPos(out NativeMethods.POINT currentPos))
        {
            int newX = currentPos.X + deltaX;
            int newY = currentPos.Y + deltaY;

            var bounds = ScreenCaptureService.GetVirtualScreenBoundsPhysical();
            newX = Math.Clamp(newX, bounds.Left, bounds.Right - 1);
            newY = Math.Clamp(newY, bounds.Top, bounds.Bottom - 1);

            NativeMethods.SetCursorPos(newX, newY);
            _currentPoint = PointFromScreen(new System.Windows.Point(newX, newY));

            UpdateInfoPanel(_currentPoint);
            UpdateMagnifier(_currentPoint);

            if (_isSelecting)
            {
                var rect = GetSelectionRect();
                UpdateOverlays(rect);
            }
        }
    }

    private static BitmapSource BitmapToImageSource(Bitmap bitmap)
    {
        // Use CreateBitmapSourceFromHBitmap for much faster conversion
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            hBitmap = bitmap.GetHbitmap();
            var bitmapSource = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                System.Windows.Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bitmapSource.Freeze();
            return bitmapSource;
        }
        catch
        {
            // Fallback to MemoryStream method if GetHbitmap fails
            using var memory = new MemoryStream();
            bitmap.Save(memory, ImageFormat.Bmp);
            memory.Position = 0;

            var bitmapImage = new BitmapImage();
            bitmapImage.BeginInit();
            bitmapImage.StreamSource = memory;
            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
            bitmapImage.EndInit();
            bitmapImage.Freeze();
            return bitmapImage;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
                DeleteObject(hBitmap);
        }
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    protected override void OnClosed(EventArgs e)
    {
        Cursor?.Dispose();
        _screenBitmap?.Dispose();
        base.OnClosed(e);
    }
}
