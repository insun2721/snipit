using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SnipIt.Desktop;

[SupportedOSPlatform("windows")]
[SupportedOSPlatform("macos")]
[SupportedOSPlatform("linux")]
internal static class ScrollingCaptureWindow
{
    private const string NoTarget = "Point at a page or list in another window that scrolls, then start the scrolling capture again.";
    private const string DidNotScroll = "The content under the pointer did not scroll. Point at a page or list that scrolls and try again.";
    private const string TargetChanged = "The window under the pointer changed before anything was captured.";
    private const string CouldNotJoin = "The content under the pointer changed too much while it scrolled to be joined.";

    // Scrolls the content under the point by itself and joins what passes. Esc or Finish keeps the image so far,
    // Cancel drops it. Null means nothing was captured; a target that cannot be used is reported as an exception.
    internal static async Task<byte[]?> CaptureAsync(PixelPoint point, CancellationToken cancellationToken)
    {
        var located = await Task.Run(() => ScreenAccess.ScrollViewAt(point), cancellationToken);
        if (located is not { } view)
            throw new InvalidOperationException(NoTarget);
        var area = view.Area;

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var finish = new Button { Content = UiLanguage.Get("Finish"), Classes = { "dialogAction", "primary" } };
        var cancel = new Button { Content = UiLanguage.Get("Cancel"), Classes = { "dialogAction" } };
        var toolbar = Bar(summary, finish, cancel);

        var keep = false;
        var discard = false;
        void Finish()
        {
            if (stop.IsCancellationRequested)
                return;
            keep = true;
            stop.Cancel();
        }
        finish.Click += (_, _) => Finish();
        cancel.Click += (_, _) =>
        {
            discard = true;
            toolbar.Close();
        };
        toolbar.Closed += (_, _) =>
        {
            if (!stop.IsCancellationRequested)
                stop.Cancel();
        };
        toolbar.Position = ChoosePosition(toolbar, area, point);

        ScrollingImage? image = null;
        IDisposable? escape = null;
        // Captured pixels per screen unit: 1 on Windows, 2 for points on a Retina Mac.
        var scale = 1.0;
        var areaHeight = area.Height;
        var ended = false;
        var limit = false;
        string? problem = null;
        try
        {
            toolbar.Show();
            ScreenAccess.ExcludeFromCapture(toolbar);
            escape = ScreenAccess.TakeEscape(toolbar, Finish);
            ScreenAccess.BringToFront(view);
            summary.Text = UiLanguage.Get(OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()
                ? "Scrolling and capturing · keep the pointer on the page · Esc keeps what is captured"
                : "Scrolling and capturing · Esc keeps what is captured");
            await Task.Delay(180, stop.Token);
            var first = await Task.Run(() => ScreenAccess.Snapshot(area, false), stop.Token);
            scale = ScreenAccess.PngSize(first).Width / (double)area.Width;
            areaHeight = (int)Math.Round(area.Height * scale);
            var areaWidthPixels = ScreenAccess.PngSize(first).Width;
            // Windows and macOS round the bottom corners of a window, which reaches into a view that ends at its edge.
            var corner = (int)Math.Ceiling(10 * (OperatingSystem.IsMacOS() ? scale : toolbar.Screens.ScreenFromPoint(point)?.Scaling ?? 1));
            var edge = (view.Frame.Bottom - area.Bottom) * scale < corner ? corner : 0;
            image = await Task.Run(() => new ScrollingImage(first, edge), stop.Token);

            var notches = 1;
            var largestStep = 0;
            var still = 0;
            var lost = 0;
            // A Mac and Linux only scroll another app at the pointer, so they start there.
            var throughPointer = OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();
            // A Wayland desktop without remote control lets the user scroll; SnipIt joins what passes until Finish.
            var manual = !ScreenAccess.ScrollsByItself;
            var narrowed = false;
            if (manual)
                summary.Text = UiLanguage.Get("Scroll the page yourself · Finish keeps what is captured");
            while (!stop.IsCancellationRequested)
            {
                if (escape is null && ScreenAccess.EscapeDown())
                {
                    Finish();
                    break;
                }
                if (ScreenAccess.ModifierDown())
                {
                    summary.Text = UiLanguage.Get("Release the shortcut keys to start scrolling");
                    await Task.Delay(60, stop.Token);
                    continue;
                }
                // After a frame that could not be placed, look again before moving further away from the last match.
                if (!manual && !(lost == 0 ? ScreenAccess.ScrollDown(view, notches, throughPointer) : ScreenAccess.IsStillThere(view)))
                {
                    // A target that went away keeps what was joined so far; with nothing joined there is no capture.
                    ended = image.Height > areaHeight || throughPointer;
                    if (!ended)
                        problem = TargetChanged;
                    break;
                }
                await Task.Delay(manual ? 200 : 320, stop.Token);

                var before = image.Height;
                var shot = await Task.Run(() => ScreenAccess.Snapshot(area, false), stop.Token);
                var state = await Task.Run(() => image.Add(shot), stop.Token);
                // The first turn that moved anything shows what scrolls. When parts of the view stay put, such as a
                // fixed bar or menu beside a panel that scrolls, a page's fixed header or a floating button, the
                // capture starts again on what moved, so those parts are not joined again at every seam.
                if (state is ScrollFrame.Appended or ScrollFrame.LostOverlap or ScrollFrame.Limit && !narrowed)
                {
                    narrowed = true;
                    var start = first;
                    if (await Task.Run(() => ScrollingImage.MovingPart(start, shot), stop.Token) is { } moving &&
                        (moving.Overlay > 0 || moving.Part != new ScrollingImage.PixelBox(0, 0, areaWidthPixels, areaHeight)))
                    {
                        var part = moving.Part;
                        // Whole screen units, so the frames of the smaller area line up with the cropped pixels.
                        var left = (int)Math.Ceiling(part.X / scale);
                        var top = (int)Math.Ceiling(part.Y / scale);
                        var panel = new PixelRect(area.X + left, area.Y + top,
                            (int)Math.Floor((part.X + part.Width) / scale) - left, (int)Math.Floor((part.Y + part.Height) / scale) - top);
                        var pixels = new ScrollingImage.PixelBox((int)Math.Round(left * scale), (int)Math.Round(top * scale),
                            (int)Math.Round(panel.Width * scale), (int)Math.Round(panel.Height * scale));
                        if (panel is { Width: >= 32, Height: >= 48 })
                        {
                            var panelEdge = Math.Max((view.Frame.Bottom - panel.Bottom) * scale < corner ? corner : 0, moving.Overlay);
                            var restarted = await Task.Run(() => new ScrollingImage(ScrollingImage.Crop(start, pixels), panelEdge), stop.Token);
                            image.Dispose();
                            image = restarted;
                            area = panel;
                            areaHeight = pixels.Height;
                            before = image.Height;
                            var moved = shot;
                            state = await Task.Run(() => restarted.Add(ScrollingImage.Crop(moved, pixels)), stop.Token);
                        }
                    }
                }
                if (state is ScrollFrame.Appended or ScrollFrame.Limit)
                {
                    still = lost = 0;
                    // Aim each turn at about a third of the view: quick, and two turns still overlap the last frame.
                    largestStep = Math.Max(largestStep, (image.Height - before) / notches);
                    if (largestStep > 0)
                        notches = Math.Clamp(Math.Min(notches + 1, areaHeight * 3 / 10 / largestStep), 1, 5);
                    summary.Text = UiLanguage.Format("{0} × {1} px · Esc keeps what is captured", (int)Math.Round(area.Width * scale), image.Height);
                    if (state == ScrollFrame.Limit)
                    {
                        limit = ended = true;
                        break;
                    }
                }
                else if (manual)
                    continue;
                else if (state == ScrollFrame.LostOverlap)
                {
                    if (++lost >= 3)
                    {
                        ended = true;
                        problem = CouldNotJoin;
                        break;
                    }
                }
                else if (++still >= 3)
                {
                    // Nothing moved at all: try the real wheel once before deciding that this content does not scroll.
                    if (image.Height > areaHeight || throughPointer)
                    {
                        ended = true;
                        break;
                    }
                    throughPointer = true;
                    still = 0;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            escape?.Dispose();
            if (toolbar.IsVisible)
                toolbar.Close();
            if (discard || !(keep || ended) || image is null || (ended && image.Height <= areaHeight))
            {
                image?.Dispose();
                image = null;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (image is null)
        {
            if (discard || keep)
                return null;
            throw new InvalidOperationException(problem ?? DidNotScroll);
        }
        using (image)
        {
            var stitched = image;
            return await Task.Run(() =>
            {
                // A page that was still gliding when Esc was pressed has moved a little further by now.
                if (keep && !limit)
                {
                    Thread.Sleep(160);
                    stitched.Add(ScreenAccess.Snapshot(area, false));
                }
                return stitched.Export();
            }, cancellationToken);
        }
    }

    // Lets the page or list to capture be clicked, on any screen, when the capture did not start at the pointer (macOS;
    // on Windows the capture overlay does this). Null when Esc was pressed or the choice was cancelled.
    internal static async Task<PixelPoint?> PickPointAsync(IReadOnlyList<Screen> screens, PixelPoint? pointer, CancellationToken token)
    {
        var picked = new TaskCompletionSource<PixelPoint?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var windows = new List<Window>();
        foreach (var screen in screens)
        {
            var hint = new Border
            {
                Classes = { "secondaryPanel" }, Padding = new Thickness(14, 10), Margin = new Thickness(0, 72, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = UiLanguage.Get("Click the page or list to capture while it scrolls · Esc cancels") }
            };
            var window = new Window
            {
                Title = "SnipIt — Scrolling capture", Classes = { "secondary" },
                WindowDecorations = WindowDecorations.None, ShowInTaskbar = false, Topmost = true, CanResize = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Position = screen.Bounds.TopLeft,
                Width = screen.Bounds.Width / screen.Scaling, Height = screen.Bounds.Height / screen.Scaling,
                TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
                // Faintly shaded: a clear window would let the click through to the app below.
                Background = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)),
                Cursor = new Cursor(StandardCursorType.Cross),
                Content = new Grid { Children = { hint } }
            };
            window.PointerPressed += (_, e) => picked.TrySetResult(window.PointToScreen(e.GetPosition(window)));
            window.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                    picked.TrySetResult(null);
            };
            window.Closed += (_, _) => picked.TrySetResult(null);
            windows.Add(window);
        }
        using var cancellation = token.Register(() => picked.TrySetResult(null));
        IDisposable? escape = null;
        try
        {
            foreach (var window in windows)
                window.Show();
            var under = pointer is { } point ? windows.FirstOrDefault(window =>
                new PixelRect(window.Position, PixelSize.FromSize(window.ClientSize, 1)).Contains(point)) : null;
            (under ?? windows.FirstOrDefault())?.Activate();
            if (windows.Count > 0)
                escape = ScreenAccess.TakeEscape(windows[0], () => picked.TrySetResult(null));
            return await picked.Task;
        }
        finally
        {
            escape?.Dispose();
            foreach (var window in windows)
                window.Close();
        }
    }

    // Tells why a capture did not start when no SnipIt window is on screen to carry the message.
    internal static void ShowNotice(string message, Screen? screen)
    {
        if (screen is null)
            return;
        var text = new TextBlock { Text = UiLanguage.Get(message), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var notice = new Window
        {
            Title = "SnipIt — Scrolling capture", Classes = { "secondary" }, Width = 420, Height = 76,
            WindowDecorations = WindowDecorations.None, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Position = new PixelPoint(screen.WorkingArea.Right - (int)(436 * screen.Scaling),
                screen.WorkingArea.Bottom - (int)(92 * screen.Scaling)),
            Content = new Border { Classes = { "secondaryPanel" }, Padding = new Thickness(12), Child = text }
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) => notice.Close();
        notice.Closed += (_, _) => timer.Stop();
        notice.PointerPressed += (_, _) => notice.Close();
        notice.Show();
        timer.Start();
    }

    private static Window Bar(TextBlock summary, Button finish, Button cancel)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center,
            Children = { finish, cancel } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 9, Children = { actions, summary } };
        Grid.SetColumn(summary, 1);
        return new Window
        {
            Title = "SnipIt — Scrolling capture", Classes = { "secondary" },
            Width = 460,
            Height = 52,
            WindowStartupLocation = WindowStartupLocation.Manual,
            WindowDecorations = WindowDecorations.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            CanResize = false,
            Content = new Border
            {
                Classes = { "secondaryPanel" }, Padding = new Thickness(8), Child = row
            }
        };
    }

    private static PixelPoint ChoosePosition(Window toolbar, PixelRect area, PixelPoint pointer)
    {
        var center = new PixelPoint(area.X + area.Width / 2, area.Y + area.Height / 2);
        PixelPoint? clear = null;
        foreach (var screen in toolbar.Screens.All.OrderByDescending(screen => screen.Bounds.Contains(center)))
        {
            var work = screen.WorkingArea;
            var width = (int)Math.Ceiling(toolbar.Width * screen.Scaling);
            var height = (int)Math.Ceiling(toolbar.Height * screen.Scaling);
            var x = Math.Clamp(area.X, work.X, Math.Max(work.X, work.Right - width));
            var y = Math.Clamp(area.Y, work.Y, Math.Max(work.Y, work.Bottom - height));
            const int gap = 8;
            foreach (var point in new[]
            {
                new PixelPoint(x, area.Bottom + gap),
                new PixelPoint(x, area.Y - height - gap),
                new PixelPoint(area.Right + gap, y),
                new PixelPoint(area.X - width - gap, y),
                new PixelPoint(work.Right - width, work.Y),
                new PixelPoint(work.Right - width, work.Bottom - height),
                new PixelPoint(work.X, work.Y),
                new PixelPoint(work.X, work.Bottom - height)
            })
            {
                var bar = new PixelRect(point.X, point.Y, width, height);
                if (bar.Intersect(work) != bar)
                    continue;
                var overlap = area.Intersect(bar);
                if (overlap.Width == 0 || overlap.Height == 0)
                    return point;
                // A view that fills the screen leaves no free place; the bar may then cover it anywhere but under
                // the pointer, where it would take the wheel. It is left out of the captured pixels either way.
                if (clear is null && !bar.Contains(pointer))
                    clear = point;
            }
        }
        return clear ?? toolbar.Screens.Primary?.WorkingArea.TopLeft ?? area.TopLeft;
    }
}
