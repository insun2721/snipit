using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace SnipIt.Desktop;

// The card that appears in the corner of the screen after a capture: thumbnail, state and four actions.
internal sealed class QuickCardWindow : Window
{
    internal const double CardWidth = 280;
    internal const double ShadowMargin = 12;
    internal const double EdgeGap = 4;
    internal const double ThumbnailHeight = 150;
    internal static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(6);

    private readonly Border thumbnailFrame;
    private readonly Image thumbnail = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center,
        MaxHeight = ThumbnailHeight };
    private readonly TextBlock statusText = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock sizeText = new() { Classes = { "hint" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock resultText = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private byte[] png = [];
    private IDisposable? timer;
    private ScreenArea? screen;
    private PointerPressedEventArgs? pressed;
    private Point pressedAt;
    private bool hovered;

    internal Button EditButton { get; } = ActionButton("Edit", "Space", primary: true);
    internal Button SaveButton { get; } = ActionButton("Save", "S");
    internal Button PinButton { get; } = ActionButton("Pin", "P");
    internal Button CloseButton { get; } = ActionButton("Close", "Esc");
    internal byte[] Png => png;
    internal bool Copied { get; private set; }
    internal bool Hovered => hovered;
    internal bool Dragging { get; private set; }
    internal bool TimerRunning => timer is not null;
    internal string StatusMessage => statusText.Text ?? "";
    internal string ResultMessage => resultText.IsVisible ? resultText.Text ?? "" : "";
    internal bool ResultIsError { get; private set; }
    internal Image ThumbnailImage => thumbnail;
    internal Border ThumbnailFrame => thumbnailFrame;

    internal event Action? EditRequested;
    internal event Action? SaveRequested;
    internal event Action? PinRequested;

    // Starts the drag of the capture as a file; tests replace it.
    internal Func<byte[], PointerPressedEventArgs, Task> DragStarter { get; set; }

    internal QuickCardWindow()
    {
        DragStarter = (data, trigger) => DragExport.StartAsync(this, data, trigger);
        Title = "SnipIt";
        Classes.Add("themed");
        Width = CardWidth + 2 * ShadowMargin;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;

        thumbnailFrame = new Border
        {
            CornerRadius = new CornerRadius(8), ClipToBounds = true, BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.DragCopy), Child = thumbnail
        }
            .Themed(Border.BackgroundProperty, "SurfaceSoftBrush").Themed(Border.BorderBrushProperty, "DividerBrush");
        ToolTip.SetTip(thumbnailFrame, UiLanguage.Get("Drag the image into another app"));
        thumbnailFrame.PointerPressed += OnThumbnailPressed;
        thumbnailFrame.PointerMoved += OnThumbnailMoved;
        thumbnailFrame.PointerReleased += (_, _) => EndPress();
        thumbnailFrame.PointerCaptureLost += (_, _) => EndPress();

        var status = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8,
            Children = { UiParts.Icon("CheckIcon", "success"), statusText, sizeText } };
        Grid.SetColumn(statusText, 1);
        Grid.SetColumn(sizeText, 2);
        var actions = new UniformGrid { Columns = 4 };
        foreach (var button in new[] { EditButton, SaveButton, PinButton, CloseButton })
        {
            button.Margin = new Thickness(0, 0, button == CloseButton ? 0 : 6, 0);
            actions.Children.Add(button);
        }
        var card = new Border
        {
            Classes = { "overlayCard" }, Margin = new Thickness(ShadowMargin), Padding = new Thickness(12),
            Child = new StackPanel { Spacing = 10, Children = { thumbnailFrame, status, actions, resultText } }
        };
        Content = card;
        card.PointerEntered += (_, _) => SetHovered(true);
        card.PointerExited += (_, _) => SetHovered(false);
        AutomationProperties.SetName(this, UiLanguage.Get("Capture quick card"));

        EditButton.Click += (_, _) => EditRequested?.Invoke();
        SaveButton.Click += (_, _) => SaveRequested?.Invoke();
        PinButton.Click += (_, _) => PinRequested?.Invoke();
        CloseButton.Click += (_, _) => Close();
        AddHandler(KeyDownEvent, OnCardKey, RoutingStrategies.Tunnel);
        SizeChanged += (_, _) => Reposition();
        // Hiding the card (for the next capture) means the pointer is no longer known to be on it; when it is shown again
        // the usual six seconds start, unless an error is waiting to be read.
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty)
                return;
            hovered = false;
            if (IsVisible && !ResultIsError)
                RestartTimer();
        };
        Closed += (_, _) =>
        {
            StopTimer();
            var old = thumbnail.Source as Bitmap;
            thumbnail.Source = null;
            old?.Dispose();
        };
        UiLanguage.Apply(this);
    }

    private static Button ActionButton(string label, string key, bool primary = false)
    {
        // The card never takes the focus, so its keys are only named in the tooltip, not on the buttons.
        var button = new Button
        {
            Classes = { "quick" }, MinHeight = 34, Padding = new Thickness(2, 3), HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new TextBlock { Text = UiLanguage.Get(label), FontSize = 12, FontWeight = FontWeight.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center }
        };
        if (primary)
            button.Classes.Add("primary");
        AutomationProperties.SetName(button, UiLanguage.Get(label));
        ToolTip.SetTip(button, $"{UiLanguage.Get(label)} ({key})");
        return button;
    }

    // Shows a new capture on the card; whatever was there is replaced and the six seconds start again.
    internal void SetCapture(byte[] bytes, bool copied)
    {
        png = bytes;
        Copied = copied;
        resultText.IsVisible = false;
        ResultIsError = false;
        statusText.Text = UiLanguage.Get(copied ? "Copied to clipboard" : "Captured");
        var old = thumbnail.Source as Bitmap;
        var (source, width, height) = Decode(bytes);
        thumbnail.Source = source;
        old?.Dispose();
        sizeText.Text = width > 0 ? $"{width} × {height}" : "";
        RestartTimer();
    }

    private static (Bitmap? Source, int Width, int Height) Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            using var managed = new SKManagedStream(stream, false);
            using var codec = SKCodec.Create(managed);
            if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
                return (null, 0, 0);
            var width = codec.Info.Width;
            var height = codec.Info.Height;
            stream.Position = 0;
            // Twice the card size keeps the thumbnail sharp on high-density screens.
            var targetWidth = (int)(2 * (CardWidth - 24));
            var targetHeight = (int)(2 * ThumbnailHeight);
            var bitmap = width * (long)targetHeight >= height * (long)targetWidth
                ? Bitmap.DecodeToWidth(stream, Math.Min(targetWidth, width))
                : Bitmap.DecodeToHeight(stream, Math.Min(targetHeight, height));
            return (bitmap, width, height);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
        {
            return (null, 0, 0);
        }
    }

    // Result of a save from the card: a green line, or a red one that keeps the card open so the save can be retried.
    internal void ShowResult(string text, bool error)
    {
        resultText.Text = text;
        resultText.Classes.Set("errorText", error);
        resultText.Classes.Set("successText", !error);
        resultText.IsVisible = true;
        ResultIsError = error;
        AutomationProperties.SetName(resultText, text);
        if (error)
            StopTimer();
        else
            RestartTimer();
    }

    internal void SetHovered(bool value)
    {
        hovered = value;
        if (value)
            StopTimer();
        else if (!ResultIsError)
            RestartTimer();
    }

    private void RestartTimer()
    {
        StopTimer();
        if (hovered || Dragging)
            return;
        timer = UiTimer.Schedule(Lifetime, () =>
        {
            timer = null;
            Close();
        });
    }

    private void StopTimer()
    {
        timer?.Dispose();
        timer = null;
    }

    // Keys act only while the card itself has the keyboard focus; the card never takes it by itself.
    internal bool HandleKey(Key key, KeyModifiers modifiers)
    {
        if (modifiers != KeyModifiers.None)
            return false;
        switch (key)
        {
            case Key.Space: EditRequested?.Invoke(); return true;
            case Key.S: SaveRequested?.Invoke(); return true;
            case Key.P: PinRequested?.Invoke(); return true;
            case Key.Escape: Close(); return true;
            default: return false;
        }
    }

    private void OnCardKey(object? sender, KeyEventArgs e) => e.Handled = HandleKey(e.Key, e.KeyModifiers);

    private void OnThumbnailPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(thumbnailFrame).Properties.IsLeftButtonPressed || png.Length == 0)
            return;
        pressed = e;
        pressedAt = e.GetPosition(thumbnailFrame);
    }

    private async void OnThumbnailMoved(object? sender, PointerEventArgs e)
    {
        if (pressed is not { } trigger || Dragging || !DragExport.ExceedsThreshold(pressedAt, e.GetPosition(thumbnailFrame)))
            return;
        Dragging = true;
        pressed = null;
        StopTimer();
        try
        {
            await DragStarter(png, trigger);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or NotSupportedException)
        {
            ShowResult(UiLanguage.Get("Could not start dragging the image."), error: true);
        }
        finally
        {
            Dragging = false;
            if (IsVisible && !ResultIsError)
                RestartTimer();
        }
    }

    private void EndPress() => pressed = null;

    // The screen the card belongs to: the one with the cursor when it appeared.
    internal void PlaceOn(ScreenArea area)
    {
        screen = area;
        Reposition();
    }

    internal void Reposition()
    {
        if (screen is not { } area)
            return;
        var size = ClientSize.Height > 0 ? ClientSize : new Size(Width, Bounds.Height);
        Position = OverlayPlacement.CardTopLeft(area, size, EdgeGap);
    }
}
