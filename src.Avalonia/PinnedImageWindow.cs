using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;

namespace SnipIt.Desktop;

internal sealed class PinnedImageWindow : Window
{
    private const int ToolbarWidth = 418;
    private const double OpacityStep = 5;
    private static readonly bool CompositorMovesWindow = OperatingSystem.IsLinux() &&
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) &&
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));
    private readonly Bitmap bitmap;
    private readonly Screen? initialScreen;
    private readonly Image image;
    private readonly Slider opacity;
    private readonly Button zoom;
    private readonly TextBlock status;
    private readonly Border message;
    private readonly DispatcherTimer statusTimer;
    private readonly DispatcherTimer hoverTimer;
    private readonly Popup toolsPopup;
    private readonly Border toolsBar;
    private readonly Grid resizeHandles;
    private readonly CancellationTokenSource closing = new();
    private readonly Func<TopLevel, Task> copy;
    private readonly Func<TopLevel, Task> save;
    private double scale;
    private IPointer? dragPointer;
    private IPointer? toolPointer;
    private PixelPoint dragStart;
    private PixelPoint windowStart;
    private double startScale;
    private (int X, int Y)? resizeDirection;
    private bool menuOpen;

    internal PinnedImageWindow(byte[] bytes, Screen? screen, int offset, Func<TopLevel, Task> copy,
        Action edit, Func<TopLevel, Task> save)
    {
        this.copy = copy;
        this.save = save;
        initialScreen = screen;
        using var stream = new MemoryStream(bytes, writable: false);
        bitmap = new Bitmap(stream);
        image = new Image { Source = bitmap, Stretch = Stretch.Uniform };

        Title = UiLanguage.Get("Pinned image");
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        CanResize = CompositorMovesWindow;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        var hand = new Cursor(StandardCursorType.Hand);
        var grip = new Border
        {
            [!Border.BackgroundProperty] = Palette.Brush("SnipToolButtonBrush"), CornerRadius = new CornerRadius(5),
            Width = 31, Height = 30, Cursor = hand,
            Child = new TextBlock { Text = "⠿", FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center }
        };
        var moveLabel = UiLanguage.Get("Drag to move");
        AutomationProperties.SetName(grip, moveLabel);
        ToolTip.SetTip(grip, moveLabel);
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        var commandLabel = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";
        var smaller = ToolButton("−", "Zoom out", () => ResizeImage(scale / 1.2), "−");
        zoom = ToolButton("100%", "Actual size (100%)", () => ResizeImage(1), commandLabel + "1");
        var larger = ToolButton("+", "Zoom in", () => ResizeImage(scale * 1.2), "+");
        var copyButton = ToolButton(UiLanguage.Get("Copy"), "Copy", () => _ = CopyAsync(), commandLabel + "C");
        var more = ToolButton("⋯", "More actions");
        var close = ToolButton("×", "Close pinned image", Close, "Esc");

        // The toolbar's menu and the image's right-click menu offer the same actions as the editor and history.
        var options = new MenuFlyout();
        var context = new ContextMenu();
        void Add(string label, Func<Task> action, KeyGesture? gesture = null, bool contextOnly = false)
        {
            foreach (var items in contextOnly ? [context.Items] : new[] { options.Items, context.Items })
            {
                var item = new MenuItem { Header = UiLanguage.Get(label), InputGesture = gesture };
                item.Click += async (_, _) => await PerformAsync(action);
                items.Add(item);
            }
        }
        Add("Copy", async () =>
        {
            await copy(this);
            ShowStatus("Copied");
        }, new KeyGesture(Key.C, command), contextOnly: true);
        Add("Open in editor", () => { edit(); return Task.CompletedTask; });
        Add("Copy text (OCR)", async () =>
        {
            var text = await TextRecognition.ReadAsync(bytes, closing.Token);
            if (text.Length == 0)
            {
                ShowStatus("No text recognized.");
                return;
            }
            if (Clipboard is not { } clipboard)
                throw new InvalidOperationException("Clipboard unavailable.");
            await clipboard.SetTextAsync(text);
            await clipboard.FlushAsync();
            ShowStatus("Copied");
        });
        Add("Save as…", () => save(this), new KeyGesture(Key.S, command));
        context.Items.Add(new Separator());
        Add("Actual size (100%)", () => { ResizeImage(1); return Task.CompletedTask; },
            new KeyGesture(Key.D1, command), contextOnly: true);
        Add("Reset opacity (100%)", () => { opacity!.Value = 100; return Task.CompletedTask; }, contextOnly: true);
        context.Items.Add(new Separator());
        Add("Close pinned image", () => { Close(); return Task.CompletedTask; }, new KeyGesture(Key.Escape), contextOnly: true);
        more.Flyout = options;

        var opacityLabel = UiLanguage.Get("Image opacity");
        var opacityValue = new TextBlock { Text = "100%", FontSize = 11, Width = 35,
            TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        opacity = new Slider { Width = 72, Minimum = 25, Maximum = 100, Value = 100,
            SmallChange = 1, LargeChange = 10, TickFrequency = 1, IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(opacity, opacityLabel);
        ToolTip.SetTip(opacity, UiLanguage.Get("Scroll over the image or use Up and Down to adjust opacity"));
        opacity.Styles.Add(new Style(selector => selector.OfType<Slider>().Template().OfType<Thumb>())
        {
            Setters =
            {
                new Setter(Thumb.TemplateProperty, new FuncControlTemplate<Thumb>((_, _) =>
                    new Border
                    {
                        Background = Brushes.Transparent,
                        Child = new Border
                        {
                            Name = "OpacityDot", Width = 10, Height = 10, CornerRadius = new CornerRadius(5),
                            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                            [!Border.BackgroundProperty] = new TemplateBinding(Thumb.BackgroundProperty)
                        }
                    }))
            }
        });
        opacity.ValueChanged += (_, args) =>
        {
            image.Opacity = args.NewValue / 100;
            opacityValue.Text = $"{args.NewValue:0}%";
        };
        var opacityControls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3,
            Children =
            {
                new TextBlock { Text = UiLanguage.Get("Opacity"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center },
                opacity, opacityValue
            } };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3,
            Children = { smaller, zoom, larger, copyButton, more, close } };
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 7,
            Children = { grip, opacityControls, actions } };
        Grid.SetColumn(opacityControls, 1);
        Grid.SetColumn(actions, 2);

        status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        message = new Border { [!Border.BackgroundProperty] = Palette.Brush("SnipPopupBrush"), Padding = new Thickness(8, 4), Child = status,
            IsVisible = false };
        statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        statusTimer.Tick += (_, _) => ShowStatus("");
        // A hairline keeps a pinned image apart from a window of the same colour underneath it.
        var outline = new Border { BorderBrush = new SolidColorBrush(Color.FromArgb(96, 25, 31, 40)),
            BorderThickness = new Thickness(1), IsHitTestVisible = false };
        var body = new Grid { Background = Brushes.Transparent, Cursor = hand, Focusable = true,
            Children = { image, outline, message }, ContextMenu = context };
        AttachDrag(body);
        body.PointerWheelChanged += (_, args) =>
        {
            if (args.Delta.Y == 0)
                return;
            if (args.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
                ResizeImage(scale * Math.Pow(1.2, args.Delta.Y));
            else if (args.KeyModifiers == KeyModifiers.None)
                AdjustOpacity(args.Delta.Y * OpacityStep);
            else
                return;
            args.Handled = true;
        };
        message.VerticalAlignment = VerticalAlignment.Bottom;
        toolsBar = new Border { [!Border.BackgroundProperty] = Palette.Brush("SnipPopupBrush"), Padding = new Thickness(8, 4),
            Child = toolbar, [!Border.BorderBrushProperty] = Palette.Brush("SnipPopupBorderBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), MinWidth = ToolbarWidth };
        toolsPopup = new Popup { PlacementTarget = body, Placement = PlacementMode.TopEdgeAlignedLeft,
            ShouldUseOverlayLayer = false, IsLightDismissEnabled = false, Topmost = true, Child = toolsBar };
        resizeHandles = new Grid { IsVisible = false };
        AddResizeHandle(WindowEdge.NorthWest, -1, -1);
        AddResizeHandle(WindowEdge.NorthEast, 1, -1);
        AddResizeHandle(WindowEdge.SouthWest, -1, 1);
        AddResizeHandle(WindowEdge.SouthEast, 1, 1);
        Content = new Grid { Children = { body, resizeHandles, toolsPopup } };
        AttachDrag(grip);

        hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        hoverTimer.Tick += (_, _) => UpdateHoverControls();
        PointerEntered += (_, _) => ShowHoverControls();
        PointerExited += (_, _) => hoverTimer.Start();
        toolsBar.PointerEntered += (_, _) => ShowHoverControls();
        toolsBar.PointerExited += (_, _) => hoverTimer.Start();
        toolsBar.AddHandler(PointerPressedEvent, (_, args) => toolPointer = args.Pointer,
            Avalonia.Interactivity.RoutingStrategies.Tunnel);
        options.Opened += (_, _) => menuOpen = true;
        options.Closed += (_, _) =>
        {
            menuOpen = false;
            hoverTimer.Start();
        };
        context.Opened += (_, _) => menuOpen = true;
        context.Closed += (_, _) =>
        {
            menuOpen = false;
            hoverTimer.Start();
        };
        ResizeImage(Math.Min(1, Math.Min(490d / bitmap.PixelSize.Width, 320d / bitmap.PixelSize.Height)));
        if (screen is not null)
        {
            var work = screen.WorkingArea;
            Position = new PixelPoint(work.Right - (int)Math.Ceiling(Width * screen.Scaling) - 18 - offset,
                work.Bottom - (int)Math.Ceiling(Height * screen.Scaling) - 18 - offset);
            KeepOnScreen(screen);
        }
    }

    private static Button ToolButton(string content, string label, Action? click = null, string? shortcut = null)
    {
        var button = new Button { Content = content, MinWidth = 30, Height = 30, Padding = new Thickness(6, 3),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            [!BackgroundProperty] = Palette.Brush("SnipToolButtonBrush"), CornerRadius = new CornerRadius(5) };
        AutomationProperties.SetName(button, UiLanguage.Get(label));
        ToolTip.SetTip(button, shortcut is null ? UiLanguage.Get(label) : $"{UiLanguage.Get(label)} ({shortcut})");
        if (click is not null)
            button.Click += (_, _) => click();
        return button;
    }

    private void ResizeImage(double requested, bool keepOnScreen = true)
    {
        var screen = (IsVisible ? Screens.ScreenFromWindow(this) : null) ?? initialScreen ?? Screens.Primary;
        var density = screen?.Scaling ?? 1;
        var size = bitmap.PixelSize;
        var maxWidth = (screen?.WorkingArea.Width ?? 1500) - 24 * density;
        var maxHeight = (screen?.WorkingArea.Height ?? 1000) - 24 * density;
        var maximum = Math.Max(0.01, Math.Min(6, Math.Min(maxWidth / size.Width, maxHeight / size.Height)));
        var minimum = Math.Min(maximum, Math.Max(0.05, 34 * density / Math.Min(size.Width, size.Height)));
        scale = Math.Clamp(requested, minimum, maximum);
        Width = Math.Max(1, size.Width * scale / density);
        Height = Math.Max(1, size.Height * scale / density);
        zoom.Content = $"{Math.Max(1, (int)Math.Round(scale * 100))}%";
        if (keepOnScreen && IsVisible && screen is not null)
            KeepOnScreen(screen);
    }

    private void KeepOnScreen(Screen screen)
    {
        var work = screen.WorkingArea;
        var right = Math.Max(work.X, work.Right - (int)Math.Ceiling(Width * screen.Scaling));
        var bottom = Math.Max(work.Y, work.Bottom - (int)Math.Ceiling(Height * screen.Scaling));
        Position = new PixelPoint(Math.Clamp(Position.X, work.X, right), Math.Clamp(Position.Y, work.Y, bottom));
    }

    private void AddResizeHandle(WindowEdge edge, int x, int y)
    {
        var horizontal = x < 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        var vertical = y < 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        var handle = new Border
        {
            Width = 18, Height = 18, Background = Brushes.Transparent,
            HorizontalAlignment = horizontal, VerticalAlignment = vertical,
            Cursor = new Cursor(x == y ? StandardCursorType.TopLeftCorner : StandardCursorType.TopRightCorner),
            Child = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(2),
                Background = Brush.Parse("#1B64DA"), BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        ToolTip.SetTip(handle, UiLanguage.Get("Drag corner to resize"));
        AttachDrag(handle, edge, (x, y));
        resizeHandles.Children.Add(handle);
    }

    private void AttachDrag(Control surface, WindowEdge? edge = null, (int X, int Y)? corner = null)
    {
        surface.PointerPressed += (_, args) =>
        {
            if (!args.GetCurrentPoint(surface).Properties.IsLeftButtonPressed)
                return;
            if (surface.Focusable)
                surface.Focus();
            if (CompositorMovesWindow)
            {
                if (edge is { } resizeEdge)
                    BeginResizeDrag(resizeEdge, args);
                else
                    BeginMoveDrag(args);
            }
            else
            {
                dragStart = surface.PointToScreen(args.GetPosition(surface));
                windowStart = Position;
                startScale = scale;
                resizeDirection = corner;
                dragPointer = args.Pointer;
                args.Pointer.Capture(surface);
                if (corner is not null)
                    toolsPopup.IsOpen = false;
            }
            args.Handled = true;
        };
        surface.PointerMoved += (_, args) => MoveOrResize(surface, args);
        surface.PointerReleased += (_, args) => EndDrag(args);
        surface.PointerCaptureLost += (_, args) =>
        {
            if (dragPointer == args.Pointer)
            {
                dragPointer = null;
                resizeDirection = null;
                hoverTimer.Start();
            }
        };
    }

    private void MoveOrResize(Control surface, PointerEventArgs args)
    {
        if (dragPointer != args.Pointer)
            return;
        if (!args.GetCurrentPoint(surface).Properties.IsLeftButtonPressed)
        {
            EndDrag(args);
            return;
        }

        var point = surface.PointToScreen(args.GetPosition(surface));
        var dx = point.X - dragStart.X;
        var dy = point.Y - dragStart.Y;
        if (resizeDirection is { } corner)
        {
            var width = (double)bitmap.PixelSize.Width;
            var height = (double)bitmap.PixelSize.Height;
            var projectedChange = (dx * corner.X * width + dy * corner.Y * height) / (width * width + height * height);
            ResizeImage(startScale + projectedChange, keepOnScreen: false);
            Position = new PixelPoint(windowStart.X + (corner.X < 0 ? (int)Math.Round((startScale - scale) * width) : 0),
                windowStart.Y + (corner.Y < 0 ? (int)Math.Round((startScale - scale) * height) : 0));
        }
        else
        {
            Position = new PixelPoint(windowStart.X + dx, windowStart.Y + dy);
        }
        args.Handled = true;
    }

    private void EndDrag(PointerEventArgs args)
    {
        if (dragPointer != args.Pointer)
            return;
        dragPointer = null;
        resizeDirection = null;
        args.Pointer.Capture(null);
        UpdateHoverControls();
        args.Handled = true;
    }

    private void ShowHoverControls()
    {
        hoverTimer.Stop();
        resizeHandles.IsVisible = true;
        if (resizeDirection is null)
            toolsPopup.IsOpen = true;
    }

    private void UpdateHoverControls()
    {
        if (IsPointerOver || toolsBar.IsPointerOver)
        {
            ShowHoverControls();
            return;
        }

        if (dragPointer is not null || toolPointer?.Captured is not null || menuOpen)
            return;
        hoverTimer.Stop();
        toolsPopup.IsOpen = false;
        resizeHandles.IsVisible = false;
        message.IsVisible = false;
    }

    private void AdjustOpacity(double change) =>
        opacity.Value = Math.Clamp(opacity.Value + change, opacity.Minimum, opacity.Maximum);

    protected override async void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        if (args.Handled)
            return;
        switch (args.Key)
        {
            case Key.W when args.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
            case Key.Escape:
                Close();
                break;
            case Key.C when args.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                await CopyAsync();
                break;
            case Key.S when args.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                await PerformAsync(() => save(this));
                break;
            case Key.D1 or Key.NumPad1 or Key.D0 or Key.NumPad0 when args.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta:
                ResizeImage(1);
                ShowKeyFeedback("Size {0}%", scale * 100);
                break;
            case Key.Up when args.KeyModifiers == KeyModifiers.None:
                AdjustOpacity(OpacityStep);
                ShowKeyFeedback("Opacity {0}%", opacity.Value);
                break;
            case Key.Down when args.KeyModifiers == KeyModifiers.None:
                AdjustOpacity(-OpacityStep);
                ShowKeyFeedback("Opacity {0}%", opacity.Value);
                break;
            case Key.Add or Key.OemPlus:
                ResizeImage(scale * 1.2);
                ShowKeyFeedback("Size {0}%", scale * 100);
                break;
            case Key.Subtract or Key.OemMinus:
                ResizeImage(scale / 1.2);
                ShowKeyFeedback("Size {0}%", scale * 100);
                break;
            default:
                return;
        }
        args.Handled = true;
    }

    protected override void OnClosed(EventArgs args)
    {
        dragPointer?.Capture(null);
        hoverTimer.Stop();
        toolsPopup.IsOpen = false;
        statusTimer.Stop();
        closing.Cancel();
        closing.Dispose();
        image.Source = null;
        bitmap.Dispose();
        base.OnClosed(args);
    }

    private Task CopyAsync() => PerformAsync(async () =>
    {
        await copy(this);
        ShowStatus("Copied");
    });

    private async Task PerformAsync(Func<Task> action)
    {
        ShowStatus("");
        try { await action(); }
        catch (OperationCanceledException) when (!IsVisible) { }
        catch (Exception exception)
        {
            if (IsVisible)
                ShowStatus(exception.Message);
        }
    }

    // The toolbar that shows these values only appears on hover, so keyboard changes report them on the image.
    private void ShowKeyFeedback(string format, double value)
    {
        if (!toolsPopup.IsOpen)
            ShowStatus(UiLanguage.Format(format, Math.Max(1, (int)Math.Round(value))));
    }

    private void ShowStatus(string text)
    {
        statusTimer.Stop();
        status.Text = UiLanguage.Get(text);
        message.IsVisible = text.Length > 0;
        if (message.IsVisible && IsVisible)
            statusTimer.Start();
    }
}
