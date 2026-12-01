using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SnipIt.Desktop;

// A capture pinned on top of everything: borderless, draggable, zoomable with the wheel.
internal sealed class PinWindow : Window
{
    internal const double ShadowMargin = 12;
    internal static readonly double[] Opacities = [1.0, 0.8, 0.6];

    private readonly Border frame;
    private readonly Image image;
    private readonly Bitmap bitmap;
    private readonly PixelSize imageSize;
    private readonly MenuItem[] opacityItems;
    private double zoom = 1;
    private PointerPressedEventArgs? pressed;
    private Point pressedAt;
    private IDisposable? settle;
    private bool moving;
    private bool settleDeferred;

    internal byte[] Png { get; }
    internal double Zoom => zoom;
    internal double ImageOpacity { get; private set; } = 1.0;
    internal PixelSize ImageSize => imageSize;
    internal Border Frame => frame;
    internal IReadOnlyList<MenuItem> OpacityItems => opacityItems;
    internal ContextMenu Menu { get; }
    internal MenuItem CopyItem { get; } = new() { Header = UiLanguage.Get("Copy") };
    internal MenuItem SaveItem { get; } = new() { Header = UiLanguage.Get("Save") };
    internal MenuItem EditItem { get; } = new() { Header = UiLanguage.Get("Open in editor") };
    internal MenuItem CloseItem { get; } = new() { Header = UiLanguage.Get("Close") };

    // The owner decides what copying, saving and editing a pin do. Without a handler the pin copies on its own.
    internal Func<byte[], Task>? CopyHandler { get; set; }
    internal event Action<PinWindow>? SaveRequested;
    internal event Action<PinWindow>? EditRequested;
    internal event Action<PinWindow, Exception>? Failed;
    internal event Action<PinWindow>? Copied;

    // Starts the window move of the system once the pointer has travelled far enough; tests replace it.
    internal Action<PointerPressedEventArgs> MoveStarter { get; set; }

    // Tests stand in for a screen with another scale.
    internal double? ScaleOverride { get; set; }

    // imageOrigin: screen pixel where the top left of the image was captured, when known. cursor: used otherwise.
    internal PinWindow(byte[] png, PixelPoint? imageOrigin, PixelPoint? cursor)
    {
        Png = png;
        MoveStarter = BeginMoveDrag;
        using (var stream = new MemoryStream(png))
            bitmap = new Bitmap(stream);
        imageSize = bitmap.PixelSize;

        Title = "SnipIt pin";
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;

        image = new Image { Source = bitmap, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        frame = new Border { Classes = { "pinFrame" }, Margin = new Thickness(ShadowMargin), Child = image };
        Content = frame;
        AutomationProperties.SetName(this, UiLanguage.Get("Pinned capture"));

        opacityItems = [.. Opacities.Select(value => new MenuItem
        {
            Header = $"{(int)Math.Round(value * 100)}%", ToggleType = MenuItemToggleType.Radio, IsChecked = value == 1.0,
            GroupName = "pinOpacity"
        })];
        for (var index = 0; index < opacityItems.Length; index++)
        {
            var value = Opacities[index];
            opacityItems[index].Click += (_, _) => SetOpacity(value);
        }
        var opacityMenu = new MenuItem { Header = UiLanguage.Get("Opacity") };
        foreach (var item in opacityItems)
            opacityMenu.Items.Add(item);
        Menu = new ContextMenu();
        foreach (var item in new Control[] { CopyItem, SaveItem, EditItem, new Separator(), opacityMenu, new Separator(), CloseItem })
            Menu.Items.Add(item);
        frame.ContextMenu = Menu;
        CopyItem.Click += async (_, _) => await CopyAsync();
        SaveItem.Click += (_, _) => RequestSave();
        EditItem.Click += (_, _) => RequestEdit();
        CloseItem.Click += (_, _) => Close();
        ToolTip.SetTip(frame, UiLanguage.Get("Wheel to zoom, drag to move, double-click to close"));

        var screens = ScreenAreas();
        var primary = Screens.Primary is { } main ? new ScreenArea(main.WorkingArea, main.Scaling) : (ScreenArea?)null;
        var screen = OverlayPlacement.PickScreen(screens, imageOrigin ?? cursor, primary);
        var scale = screen?.Scaling ?? 1;
        zoom = screen is { } area ? PinZoom.Initial(imageSize, area.WorkingArea, (int)Math.Ceiling(ShadowMargin * scale)) : 1;
        ApplyZoom(scale);
        var margin = (int)Math.Round(ShadowMargin * scale);
        Position = OverlayPlacement.PinTopLeft(screens, primary, imageOrigin, cursor, WindowPixelSize(scale), margin);

        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        // Starting the system move releases the pointer capture, so these must not end the move: only the end of the
        // move loop (MoveWindow) does.
        PointerReleased += (_, _) => pressed = null;
        PointerCaptureLost += (_, _) => pressed = null;
        PointerWheelChanged += OnWheel;
        KeyDown += OnKey;
        // After a move by the system the window may have ended up where it cannot be grabbed; fix that once it rests.
        PositionChanged += (_, _) => ScheduleSettle();
        // On a screen with another scale 100 % still means one image pixel per screen pixel.
        ScalingChanged += (_, _) => Rescale();
        Closed += (_, _) =>
        {
            settle?.Dispose();
            image.Source = null;
            bitmap.Dispose();
        };
        UiLanguage.Apply(this);
    }

    internal void RequestSave() => SaveRequested?.Invoke(this);

    internal void RequestEdit() => EditRequested?.Invoke(this);

    private List<ScreenArea> ScreenAreas() => [.. Screens.All.Select(screen => new ScreenArea(screen.WorkingArea, screen.Scaling))];

    private double Scale => ScaleOverride ?? (RenderScaling > 0 ? RenderScaling : 1);

    internal void Rescale()
    {
        ApplyZoom(Scale);
        SettleNow();
    }

    private void ScheduleSettle()
    {
        settle?.Dispose();
        settle = null;
        if (moving)
        {
            settleDeferred = true;
            return;
        }
        settle = UiTimer.Schedule(TimeSpan.FromMilliseconds(250), SettleNow);
    }

    // The system move loop of a drag keeps the window under the pointer; settling in the middle of it would pull the
    // window away from the pointer. The one settle happens when the move has ended.
    private void MoveWindow(PointerPressedEventArgs trigger)
    {
        moving = true;
        settleDeferred = false;
        try { MoveStarter(trigger); }
        finally { EndMove(); }
    }

    private void EndMove()
    {
        moving = false;
        if (settleDeferred)
            SettleNow();
        settleDeferred = false;
    }

    // Keeps a corner of the pin on some screen.
    internal void SettleNow()
    {
        settle?.Dispose();
        settle = null;
        if (moving)
        {
            settleDeferred = true;
            return;
        }
        var reachable = OverlayPlacement.KeepReachable(ScreenAreas(), Position, WindowPixelSize(Scale), 48);
        if (reachable != Position)
            Position = reachable;
    }

    private PixelSize WindowPixelSize(double scale) => new(
        (int)Math.Round(imageSize.Width * zoom) + 2 * (int)Math.Round(ShadowMargin * scale),
        (int)Math.Round(imageSize.Height * zoom) + 2 * (int)Math.Round(ShadowMargin * scale));

    // 100 % is one image pixel per screen pixel.
    private void ApplyZoom(double scale)
    {
        image.Width = imageSize.Width * zoom / scale;
        image.Height = imageSize.Height * zoom / scale;
        Width = image.Width + 2 * ShadowMargin;
        Height = image.Height + 2 * ShadowMargin;
    }

    // Screen pixel of the image's top left corner.
    internal PixelPoint ImageOrigin
    {
        get
        {
            var margin = (int)Math.Round(ShadowMargin * Scale);
            return new PixelPoint(Position.X + margin, Position.Y + margin);
        }
    }

    // Zooms by wheel notches around a screen pixel (the pointer); the result stays within 10 % to 400 %.
    internal void ZoomBy(double notches, PixelPoint anchor)
    {
        var next = PinZoom.Step(zoom, notches);
        if (next == zoom)
            return;
        var origin = PinZoom.ZoomedOrigin(ImageOrigin, anchor, zoom, next);
        zoom = next;
        ApplyZoom(Scale);
        var margin = (int)Math.Round(ShadowMargin * Scale);
        var size = WindowPixelSize(Scale);
        Position = OverlayPlacement.KeepReachable(ScreenAreas(), new PixelPoint(origin.X - margin, origin.Y - margin), size, 48);
    }

    internal void SetOpacity(double value)
    {
        ImageOpacity = Math.Clamp(value, Opacities.Min(), 1.0);
        frame.Opacity = ImageOpacity;
        for (var index = 0; index < opacityItems.Length; index++)
            opacityItems[index].IsChecked = Math.Abs(Opacities[index] - ImageOpacity) < 0.001;
    }

    internal async Task CopyAsync()
    {
        try
        {
            if (CopyHandler is { } handler)
                await handler(Png);
            else
            {
                var clipboard = Clipboard ?? throw new InvalidOperationException("Clipboard unavailable.");
                await clipboard.SetBitmapAsync(bitmap);
                await clipboard.FlushAsync();
            }
            Copied?.Invoke(this);
        }
        catch (OperationCanceledException)
        {
            // The editor that does the copying is closing; there is nobody left to tell.
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or System.Runtime.InteropServices.COMException)
        {
            Failed?.Invoke(this, exception);
        }
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
            return;
        if (e.ClickCount >= 2)
        {
            Close();
            return;
        }
        pressed = e;
        pressedAt = e.GetPosition(this);
    }

    // The move is left to the system (it follows the pointer exactly, across screens of any scale). It starts only after the
    // pointer has travelled, so clicks and double-clicks stay clicks.
    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (pressed is not { } trigger || !DragExport.ExceedsThreshold(pressedAt, e.GetPosition(this)))
            return;
        pressed = null;
        MoveWindow(trigger);
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0)
            return;
        ZoomBy(e.Delta.Y, this.PointToScreen(e.GetPosition(this)));
        e.Handled = true;
    }

    private async void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            Close();
        }
        else if (e.Key == Key.C && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            e.Handled = true;
            await CopyAsync();
        }
    }
}
