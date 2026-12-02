using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace SnipIt.Desktop;

[SupportedOSPlatform("windows")]
internal static class ScrollingCaptureWindow
{
    internal static async Task<byte[]?> CaptureAsync(PixelRect area, byte[] first, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var image = await Task.Run(() => new ScrollingImage(first), cancellationToken);
        var summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var automatic = new Button { Content = UiLanguage.Get("Auto scroll"), Classes = { "dialogAction" } };
        var finish = new Button { Content = UiLanguage.Get("Finish"), Classes = { "dialogAction", "primary" } };
        var cancel = new Button { Content = UiLanguage.Get("Cancel"), Classes = { "dialogAction" } };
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
                Classes = { "secondaryPanel" }, Padding = new Thickness(8),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7,
                    Children = { automatic, finish, cancel, summary } }
            }
        };

        var finished = false;
        var autoScrolling = false;
        var reachedLimit = false;
        var unchanged = 0;
        void SetAutomatic(bool enabled)
        {
            autoScrolling = enabled;
            unchanged = 0;
            automatic.Content = UiLanguage.Get(enabled ? "Pause" : "Auto scroll");
        }

        summary.Text = UiLanguage.Get("Scroll down in the area");
        automatic.Click += (_, _) =>
        {
            SetAutomatic(!autoScrolling);
            if (autoScrolling)
                WindowsCapture.FocusScrollArea(area);
        };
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
                if (autoScrolling && !WindowsCapture.ScrollDown(area))
                    SetAutomatic(false);
                await Task.Delay(autoScrolling ? 380 : 240, stop.Token);
                if (reachedLimit)
                    continue;

                var state = await Task.Run(() => image.Add(WindowsCapture.Snapshot(area, false).Png), stop.Token);
                switch (state)
                {
                    case ScrollFrame.Appended:
                        unchanged = 0;
                        summary.Text = $"{area.Width} × {image.Height} px";
                        break;
                    case ScrollFrame.Unchanged when autoScrolling && ++unchanged >= 3:
                        SetAutomatic(false);
                        summary.Text = UiLanguage.Get("Scrolling stopped");
                        break;
                    case ScrollFrame.LostOverlap:
                        SetAutomatic(false);
                        summary.Text = UiLanguage.Get("Scroll down more slowly");
                        break;
                    case ScrollFrame.Limit:
                        reachedLimit = true;
                        SetAutomatic(false);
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
        return finished ? await Task.Run(image.Export, cancellationToken) : null;
    }

    private static PixelPoint ChoosePosition(Window toolbar, PixelRect area)
    {
        var center = new PixelPoint(area.X + area.Width / 2, area.Y + area.Height / 2);
        foreach (var screen in toolbar.Screens.All.OrderByDescending(screen => screen.Bounds.Contains(center)))
        {
            var work = screen.WorkingArea;
            var width = (int)Math.Ceiling(toolbar.Width * screen.Scaling);
            var height = (int)Math.Ceiling(toolbar.Height * screen.Scaling);
            foreach (var point in new[]
            {
                new PixelPoint(work.Right - width, work.Y),
                new PixelPoint(work.Right - width, work.Bottom - height),
                new PixelPoint(work.X, work.Y),
                new PixelPoint(work.X, work.Bottom - height)
            })
            {
                var bar = new PixelRect(point.X, point.Y, width, height);
                var overlap = area.Intersect(bar);
                if (overlap.Width == 0 || overlap.Height == 0)
                    return point;
            }
        }
        return toolbar.Screens.Primary?.WorkingArea.TopLeft ?? area.TopLeft;
    }
}
