using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SnipIt.Desktop;

internal sealed class CaptureQuickCard : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private bool hovered;
    private bool saving;
    private bool dragging;
    private bool closed;

    internal CaptureQuickCard(byte[] png, Screen screen, string message, bool copyFailed,
        Action edit, Func<Task> save, Action pin)
    {
        Title = "SnipIt";
        Width = 318;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true;
        AutomationProperties.SetName(this, UiLanguage.Get("Quick card"));

        using var stream = new MemoryStream(png);
        var thumbnail = Bitmap.DecodeToWidth(stream, 288);
        var preview = new Border
        {
            CornerRadius = new CornerRadius(7), ClipToBounds = true, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            [!Border.BackgroundProperty] = Palette.Brush("SnipCanvasBrush"),
            Child = new Image { Source = thumbnail, MaxHeight = 150, Stretch = Stretch.Uniform }
        };
        ToolTip.SetTip(preview, "Drag into another app");
        AutomationProperties.SetName(preview, "Drag into another app");
        var editButton = new Button { Content = "Edit", Classes = { "dialogAction", "primary" } };
        var saveButton = new Button { Content = "Save", Classes = { "dialogAction" } };
        ToolTip.SetTip(saveButton, "Save to the capture folder");
        var pinButton = new Button { Content = "Pin image", Classes = { "dialogAction" } };
        var closeButton = new Button { Content = "Close", Classes = { "dialogAction" } };
        var actions = new UniformGrid { Columns = 4 };
        foreach (var button in new[] { editButton, saveButton, pinButton, closeButton })
        {
            button.Margin = new Thickness(2, 0);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(4, 5);
            actions.Children.Add(button);
        }
        var statusIcon = UiChrome.Icon(copyFailed ? "InfoIcon" : "CheckIcon");
        var statusLine = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 7, Children = { statusIcon, status } };
        Grid.SetColumn(status, 1);
        var panel = new Border
        {
            Classes = { "secondaryPanel", "overlayCard" }, Margin = new Thickness(8), Padding = new Thickness(10),
            Child = new StackPanel { Spacing = 8, Children = { preview, statusLine, actions } }
        };
        Content = panel;
        ShowMessage(message, copyFailed);
        UiLanguage.Apply(this);

        editButton.Click += (_, _) => { Close(); edit(); };
        pinButton.Click += (_, _) =>
        {
            try { pin(); Close(); }
            catch (Exception exception) { ShowMessage(exception.Message, error: true); }
        };
        closeButton.Click += (_, _) => Close();
        saveButton.Click += async (_, _) =>
        {
            saving = true;
            saveButton.IsEnabled = false;
            timer.Stop();
            try
            {
                await save();
                if (!closed)
                    ShowMessage("Saved", error: false);
            }
            catch (Exception exception)
            {
                if (!closed && exception is not OperationCanceledException)
                    ShowMessage(exception.Message, error: true);
            }
            finally
            {
                saving = false;
                if (!closed)
                {
                    saveButton.IsEnabled = true;
                    StartDismissTimer();
                }
            }
        };
        KeyDown += (_, args) =>
        {
            if (args.Key == Avalonia.Input.Key.Escape)
            {
                args.Handled = true;
                Close();
            }
        };

        // The thumbnail can be dragged into another app (Slack, mail, a chat window, a folder). The card stays while the
        // drag is under way, even though the pointer leaves it.
        var captured = DateTime.Now;
        Avalonia.Input.PointerPressedEventArgs? pressed = null;
        var pressedAt = default(Point);
        preview.PointerPressed += (_, args) =>
        {
            pressed = args.GetCurrentPoint(preview).Properties.IsLeftButtonPressed ? args : null;
            pressedAt = args.GetPosition(preview);
        };
        preview.PointerReleased += (_, _) => pressed = null;
        preview.PointerMoved += async (_, args) =>
        {
            if (pressed is not { } trigger || dragging || !DragExport.ExceedsThreshold(pressedAt, args.GetPosition(preview)))
                return;
            pressed = null;
            dragging = true;
            timer.Stop();
            try { await DragExport.StartAsync(preview, png, captured, trigger); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or
                ArgumentException or NotSupportedException)
            {
                if (!closed)
                    ShowMessage("Could not start dragging the image.", error: true);
            }
            finally
            {
                dragging = false;
                if (!closed)
                    StartDismissTimer();
            }
        };

        panel.PointerEntered += (_, _) => { hovered = true; timer.Stop(); };
        panel.PointerExited += (_, _) => { hovered = false; StartDismissTimer(); };
        timer.Tick += (_, _) => Close();
        Opened += (_, _) => { Place(screen); StartDismissTimer(); };
        SizeChanged += (_, _) => Place(screen);
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
            thumbnail.Dispose();
        };
        Place(screen);
    }

    private void ShowMessage(string text, bool error)
    {
        status.Text = UiLanguage.Get(text);
        status[!TextBlock.ForegroundProperty] = Palette.Brush(error ? "SnipDangerBrush" : "SnipTextBrush");
    }

    private void StartDismissTimer()
    {
        if (!hovered && !saving && !dragging)
            timer.Start();
    }

    private void Place(Screen screen)
    {
        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        var size = Bounds.Size;
        // Before layout, use a height estimate so the card starts on the selected display.
        var width = size.Width > 0 ? size.Width : Width;
        var height = size.Height > 0 ? size.Height : 205;
        Position = new PixelPoint(Math.Max(area.X, area.Right - (int)Math.Ceiling((width + 14) * scale)),
            Math.Max(area.Y, area.Bottom - (int)Math.Ceiling((height + 14) * scale)));
    }
}
