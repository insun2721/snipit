using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SnipIt.Desktop;

// Toasts for when the editor is hidden (for example after saving from a pinned capture): a small window at the
// bottom center of the screen that goes away with its last toast.
internal sealed class NoticeWindow : Window
{
    private const double BottomGap = 24;
    private ScreenArea? screen;

    internal ToastHost Host { get; } = new() { Margin = new Thickness(PinWindow.ShadowMargin) };

    internal NoticeWindow()
    {
        Title = "SnipIt";
        Classes.Add("themed");
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Content = Host;
        Host.Changed += () =>
        {
            if (Host.Toasts.Count == 0 && IsVisible)
                Hide();
        };
        SizeChanged += (_, _) => Reposition();
    }

    internal void Notify(ScreenArea? area, ToastKind kind, string message, IReadOnlyList<ToastAction>? actions = null, bool keep = false)
    {
        screen = area;
        Host.Show(kind, message, actions, keep);
        if (!IsVisible)
            Show();
        Reposition();
    }

    private void Reposition()
    {
        if (screen is not { } area || ClientSize.Width <= 0)
            return;
        var work = area.WorkingArea;
        var x = work.X + (work.Width - (int)Math.Round(ClientSize.Width * area.Scaling)) / 2;
        var y = work.Bottom - (int)Math.Round((ClientSize.Height + BottomGap) * area.Scaling);
        Position = new PixelPoint(x, y);
    }
}
