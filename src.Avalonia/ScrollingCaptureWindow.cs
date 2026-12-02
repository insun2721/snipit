using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipIt.Desktop;

[SupportedOSPlatform("windows")]
internal static class ScrollingCaptureWindow
{
    internal static async Task<byte[]?> CaptureAsync(PixelRect area, byte[] first, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var image = await Task.Run(() => new ScrollingImage(first), cancellationToken);
        var summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var automatic = new Button { Content = UiLanguage.Get("Auto scroll"), Classes = { "dialogAction" } };
        var finish = new Button { Content = UiLanguage.Get("Finish"), Classes = { "dialogAction", "primary" }, IsEnabled = false };
        var cancel = new Button { Content = UiLanguage.Get("Cancel"), Classes = { "dialogAction" } };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center,
            Children = { automatic, finish, cancel } };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 7,
            Children = { actions, summary } };
        Grid.SetColumn(summary, 1);
        var toolbar = new Window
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

        var finished = false;
        var autoScrolling = false;
        var reachedLimit = false;
        var unchanged = 0;
        var scrollTarget = WindowsCapture.ScrollTarget(area);
        automatic.IsEnabled = scrollTarget != 0;
        void SetAutomatic(bool enabled)
        {
            autoScrolling = enabled;
            unchanged = 0;
            automatic.Content = UiLanguage.Get(enabled ? "Pause" : "Auto scroll");
        }

        summary.Text = UiLanguage.Get("Scroll down in the area, then click Finish");
        automatic.Click += (_, _) => SetAutomatic(!autoScrolling);
        finish.Click += (_, _) => { finished = true; stop.Cancel(); };
        cancel.Click += (_, _) => toolbar.Close();
        toolbar.Closed += (_, _) => stop.Cancel();
        toolbar.Position = ChoosePosition(toolbar, area);
        try
        {
            toolbar.Show();
            if (toolbar.TryGetPlatformHandle() is { } handle)
                WindowsCapture.ExcludeWindowFromCapture(handle.Handle);

            while (!stop.IsCancellationRequested)
            {
                if (autoScrolling && !WindowsCapture.ScrollDown(scrollTarget, area))
                {
                    SetAutomatic(false);
                    summary.Text = UiLanguage.Get("Scroll down in the area, then click Finish");
                }
                await Task.Delay(autoScrolling ? 380 : 240, stop.Token);
                if (reachedLimit)
                    continue;

                var state = await Task.Run(() => image.Add(WindowsCapture.Snapshot(area, false).Png), stop.Token);
                switch (state)
                {
                    case ScrollFrame.Appended:
                        finish.IsEnabled = true;
                        unchanged = 0;
                        summary.Text = $"{area.Width} × {image.Height} px";
                        break;
                    case ScrollFrame.Unchanged when autoScrolling && ++unchanged >= 3:
                        SetAutomatic(false);
                        summary.Text = UiLanguage.Get("Scrolling stopped");
                        break;
                    case ScrollFrame.LostOverlap:
                        if (autoScrolling)
                            SetAutomatic(false);
                        SetAutomatic(false);
                        summary.Text = UiLanguage.Get("Scroll down more slowly");
                        break;
                    case ScrollFrame.Limit:
                        reachedLimit = true;
                        SetAutomatic(false);
                        finish.IsEnabled = image.Height > area.Height;
                        automatic.IsEnabled = false;
                        summary.Text = UiLanguage.Get("Image size limit reached");
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            if (toolbar.IsVisible)
                toolbar.Close();
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!finished)
            return null;
        return await Task.Run(() =>
        {
            if (!reachedLimit)
                image.Add(WindowsCapture.Snapshot(area, false).Png);
            return image.Export();
        }, cancellationToken);
    }

    private static PixelPoint ChoosePosition(Window toolbar, PixelRect area)
    {
        var center = new PixelPoint(area.X + area.Width / 2, area.Y + area.Height / 2);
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
            }
        }
        return toolbar.Screens.Primary?.WorkingArea.TopLeft ?? area.TopLeft;
    }
}
