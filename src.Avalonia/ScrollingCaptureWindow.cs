using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SnipIt.Desktop;

[SupportedOSPlatform("windows")]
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
        var located = await Task.Run(() => WindowsCapture.ScrollViewAt(point), cancellationToken);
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
        var ended = false;
        var limit = false;
        string? problem = null;
        try
        {
            toolbar.Show();
            if (toolbar.TryGetPlatformHandle() is { } handle)
                WindowsCapture.ExcludeWindowFromCapture(handle.Handle);
            escape = WindowsCaptureShortcuts.TakeEscape(toolbar, Finish);
            WindowsCapture.BringToFront(view);
            summary.Text = UiLanguage.Get("Scrolling and capturing · Esc keeps what is captured");
            await Task.Delay(180, stop.Token);
            // Windows rounds the bottom corners of a window, which reaches into a view that ends at the window's edge.
            var corner = (int)Math.Ceiling(10 * (toolbar.Screens.ScreenFromPoint(point)?.Scaling ?? 1));
            var edge = view.Frame.Bottom - area.Bottom < corner ? corner : 0;
            image = await Task.Run(() => new ScrollingImage(WindowsCapture.Snapshot(area, false).Png, edge), stop.Token);

            var notches = 1;
            var largestStep = 0;
            var still = 0;
            var lost = 0;
            var throughPointer = false;
            while (!stop.IsCancellationRequested)
            {
                if (escape is null && WindowsCapture.EscapeDown())
                {
                    Finish();
                    break;
                }
                if (WindowsCapture.ModifierDown())
                {
                    summary.Text = UiLanguage.Get("Release the shortcut keys to start scrolling");
                    await Task.Delay(60, stop.Token);
                    continue;
                }
                // After a frame that could not be placed, look again before moving further away from the last match.
                if (!(lost == 0 ? WindowsCapture.ScrollDown(view, notches, throughPointer) : WindowsCapture.IsStillThere(view)))
                {
                    // A target that went away keeps what was joined so far; with nothing joined there is no capture.
                    ended = image.Height > area.Height || throughPointer;
                    if (!ended)
                        problem = TargetChanged;
                    break;
                }
                await Task.Delay(320, stop.Token);

                var before = image.Height;
                var state = await Task.Run(() => image.Add(WindowsCapture.Snapshot(area, false).Png), stop.Token);
                if (state is ScrollFrame.Appended or ScrollFrame.Limit)
                {
                    still = lost = 0;
                    // Aim each turn at about a third of the view: quick, and two turns still overlap the last frame.
                    largestStep = Math.Max(largestStep, (image.Height - before) / notches);
                    if (largestStep > 0)
                        notches = Math.Clamp(Math.Min(notches + 1, area.Height * 3 / 10 / largestStep), 1, 5);
                    summary.Text = UiLanguage.Format("{0} × {1} px · Esc keeps what is captured", area.Width, image.Height);
                    if (state == ScrollFrame.Limit)
                    {
                        limit = ended = true;
                        break;
                    }
                }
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
                    if (image.Height > area.Height || throughPointer)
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
            if (discard || !(keep || ended) || image is null || (ended && image.Height <= area.Height))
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
                    stitched.Add(WindowsCapture.Snapshot(area, false).Png);
                }
                return stitched.Export();
            }, cancellationToken);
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
