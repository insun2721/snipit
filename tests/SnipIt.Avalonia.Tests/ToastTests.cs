using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

internal static class ToastTests
{
    internal static void Run()
    {
        using var clock = new FakeClock();
        Lifetimes(clock);
        Stacking(clock);
        Actions(clock);
        InEditor(clock);
        WhileHidden(clock);
    }

    private static (Window Window, ToastHost Host) Open()
    {
        var host = new ToastHost();
        var window = new Window { Content = host, Width = 600, Height = 300 };
        window.Show();
        return (window, host);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Lifetimes(FakeClock clock)
    {
        var (window, host) = Open();
        var success = host.Show(ToastKind.Success, "Saved");
        Check.That(host.Toasts.Count == 1 && host.Children.Count == 1, "Toast: a toast appears in the host");
        Check.That(ToastHost.ButtonsOf(success).Count == 0, "Toast: a success toast has no buttons");
        clock.Advance(1.9);
        Check.That(host.Toasts.Count == 1, "Toast: success is still there after 1.9 s");
        clock.Advance(0.2);
        Check.That(host.Toasts.Count == 0 && host.Children.Count == 0, "Toast: success closes by itself after 2 s");

        host.Show(ToastKind.Info, "Heads up");
        clock.Advance(3.9);
        Check.That(host.Toasts.Count == 1, "Toast: info stays almost 4 s");
        clock.Advance(0.2);
        Check.That(host.Toasts.Count == 0, "Toast: info closes by itself after 4 s");

        var error = host.Show(ToastKind.Error, "It broke");
        clock.Advance(3600);
        Check.That(host.Toasts.Count == 1 && clock.Pending == 0, "Toast: an error never closes by itself");
        var close = ToastHost.ButtonsOf(error).Single();
        Click(close);
        Check.That(host.Toasts.Count == 0, "Toast: the close button dismisses an error");

        var info = host.Show(ToastKind.Info, "Closable");
        Click(ToastHost.ButtonsOf(info).Single());
        Check.That(host.Toasts.Count == 0 && clock.Pending == 0, "Toast: an info toast can be closed early and its timer is dropped");

        var progress = host.Show(ToastKind.Info, "Working…", keep: true);
        clock.Advance(60);
        Check.That(host.Toasts.Count == 1, "Toast: a kept toast does not time out");
        progress.Dismiss();
        Check.That(host.Toasts.Count == 0, "Toast: Dismiss removes it from code");
        progress.Dismiss();
        Check.That(host.Toasts.Count == 0, "Toast: dismissing twice is harmless");
        window.Close();
    }

    private static void Stacking(FakeClock clock)
    {
        var (window, host) = Open();
        for (var index = 1; index <= 4; index++)
            host.Show(ToastKind.Success, "Message " + index);
        Check.That(host.Toasts.Count == 3 && host.Toasts.Select(toast => toast.Message).SequenceEqual(["Message 2", "Message 3", "Message 4"]),
            "Toast: at most three at once, the oldest makes room");
        Check.That(host.Children.Count == 3, "Toast: and only three are shown");
        host.Clear();

        host.Show(ToastKind.Error, "Error A");
        host.Show(ToastKind.Success, "Quick one");
        host.Show(ToastKind.Success, "Quick two");
        host.Show(ToastKind.Info, "Newcomer");
        Check.That(host.Toasts.Select(toast => toast.Message).SequenceEqual(["Error A", "Quick two", "Newcomer"]),
            "Toast: an error is kept when something else can make room");
        host.Clear();

        host.Show(ToastKind.Error, "Error A");
        host.Show(ToastKind.Error, "Error B");
        host.Show(ToastKind.Error, "Error C");
        host.Show(ToastKind.Error, "Error D");
        Check.That(host.Toasts.Select(toast => toast.Message).SequenceEqual(["Error B", "Error C", "Error D"]),
            "Toast: with only errors the oldest one goes");
        host.Clear();

        host.Show(ToastKind.Success, "Same");
        clock.Advance(1.5);
        host.Show(ToastKind.Success, "Same");
        Check.That(host.Toasts.Count == 1, "Toast: the same notice again replaces the earlier one");
        clock.Advance(1.5);
        Check.That(host.Toasts.Count == 1, "Toast: and starts its two seconds again");
        clock.Advance(0.6);
        Check.That(host.Toasts.Count == 0, "Toast: then closes");
        Check.That(clock.Pending == 0, "Toast: no timers are left over");
        window.Close();
    }

    private static void Actions(FakeClock clock)
    {
        var (window, host) = Open();
        var calls = new List<string>();
        var toast = host.Show(ToastKind.Error, "Could not save",
            [new ToastAction("Try again", () => calls.Add("again")), new ToastAction("Save as…", () => calls.Add("saveas")),
                new ToastAction("Third", () => calls.Add("third"))]);
        var buttons = ToastHost.ButtonsOf(toast);
        Check.Equal(2, toast.Actions.Count, "Toast actions: at most two");
        Check.That(buttons.Count == 3 && buttons.Take(2).Select(button => button.Content as string).SequenceEqual(["Try again", "Save as…"]),
            "Toast actions: two action buttons and the close button");
        Click(buttons[1]);
        Check.That(calls.SequenceEqual(["saveas"]) && host.Toasts.Count == 0, "Toast actions: a click runs the callback and closes the toast");

        var saved = host.Show(ToastKind.Success, "Saved: a.png", [new ToastAction("Open folder", () => calls.Add("folder"))]);
        clock.Advance(2.5);
        Check.That(host.Toasts.Count == 1, "Toast actions: a success toast with a button stays longer than 2 s");
        clock.Advance(4);
        Check.That(host.Toasts.Count == 0, "Toast actions: but not forever");
        Check.That(saved.Actions.Count == 1, "Toast actions: the action list is kept on the toast");
        Check.That(ToastHost.DefaultLifetime(ToastKind.Error, true) is null && ToastHost.DefaultLifetime(ToastKind.Success, false) == TimeSpan.FromSeconds(2)
            && ToastHost.DefaultLifetime(ToastKind.Info, false) == TimeSpan.FromSeconds(4), "Toast: default lifetimes by kind");
        window.Close();
    }

    private static void InEditor(FakeClock clock)
    {
        using var shell = new ShellTests.Shell(image: true);
        var window = shell.Window;
        Check.That(window.ToastArea.IsVisible && window.ToastArea.Parent is Grid, "Editor toasts: the host sits in the canvas grid");
        window.Notify(ToastKind.Success, "Copied to clipboard.");
        shell.Pump();
        var toast = window.ToastArea.Children.Single();
        var zoom = window.ZoomBar.Bounds;
        var bounds = toast.TranslatePoint(new global::Avalonia.Point(0, 0), window)!.Value;
        var zoomTop = window.ZoomBar.TranslatePoint(new global::Avalonia.Point(0, 0), window)!.Value;
        Check.That(bounds.Y + toast.Bounds.Height <= zoomTop.Y + 0.5 && zoom.Width > 0, "Editor toasts: the toast sits above the zoom bar, not over it");
        var center = bounds.X + toast.Bounds.Width / 2;
        Check.That(Math.Abs(center - window.ClientSize.Width / 2) < 2, "Editor toasts: centered at the bottom of the canvas");
        Check.That(!window.CanvasStatus.IsVisible, "Editor toasts: the status chip at the top is not used for messages");

        window.Surface.Document!.Add(Annotation.Create(EditorTool.Rectangle,
            [new System.Drawing.PointF(10, 10), new System.Drawing.PointF(50, 50)], global::Avalonia.Media.Colors.Red, 4, false)!);
        shell.Pump();
        shell.Window.KeyPress(global::Avalonia.Input.Key.Z, global::Avalonia.Input.RawInputModifiers.Control, global::Avalonia.Input.PhysicalKey.Z, null);
        shell.Pump();
        Check.That(window.ToastArea.Toasts.Any(item => item.Message == "Edit undone." && item.Kind == ToastKind.Success), "Editor toasts: undo is a success toast");
        window.ToastArea.Clear();

        UiLanguage.Korean = true;
        try
        {
            window.Notify(ToastKind.Error, "The save folder does not exist yet.", [new ToastAction("Try again", () => { })]);
            var korean = window.ToastArea.Toasts.Single();
            Check.That(korean.Message == "저장 폴더가 아직 없습니다." && korean.Actions[0].Label == "다시 시도", "Editor toasts: text and buttons are translated");
        }
        finally
        {
            UiLanguage.Korean = false;
        }
        window.ToastArea.Clear();
        _ = clock;
    }

    // With the editor hidden (tray) messages go to a small window of their own.
    private static void WhileHidden(FakeClock clock)
    {
        using var shell = new ShellTests.Shell(image: true);
        var window = shell.Window;
        window.Hide();
        window.Notify(ToastKind.Success, "Saved: a.png");
        Check.That(window.ToastArea.Toasts.Count == 0 && window.NoticeArea is { } notice && notice.Host.Toasts.Count == 1 && notice.IsVisible,
            "Hidden editor: the toast shows in its own window");
        clock.Advance(2.5);
        Check.That(window.NoticeArea!.Host.Toasts.Count == 0 && !window.NoticeArea.IsVisible, "Hidden editor: the window goes away with its last toast");
        window.Show();
    }
}
