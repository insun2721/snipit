using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// The card window on its own: timer, hover, replacement, keys, buttons and the drag threshold.
internal static class QuickCardTests
{
    internal static void Run()
    {
        using var clock = new FakeClock();
        Content(clock);
        Timer(clock);
        Hover(clock);
        Replacement(clock);
        Keys(clock);
        Buttons(clock);
        Results(clock);
        DragThreshold(clock);
    }

    private static byte[] Image(int width, int height = 200) => TestImages.Png(width, height, SKColors.CornflowerBlue);

    private static QuickCardWindow Open(byte[]? png = null, bool copied = true)
    {
        var card = new QuickCardWindow();
        card.SetCapture(png ?? Image(320), copied);
        card.Show();
        Dispatcher.UIThread.RunJobs();
        card.UpdateLayout();
        return card;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Content(FakeClock clock)
    {
        var card = Open(Image(320, 200));
        Check.That(card.Topmost && !card.ShowInTaskbar && !card.ShowActivated && card.WindowDecorations == WindowDecorations.None && !card.CanResize,
            "Quick card: topmost, borderless, not in the taskbar and does not take the focus");
        Check.That(card.StatusMessage == "Copied to clipboard" && card.Copied, "Quick card: says the capture was copied");
        Check.That(card.ThumbnailImage.Source is not null && card.ThumbnailFrame.IsVisible, "Quick card: shows a thumbnail");
        Check.That(Math.Abs(card.Width - (QuickCardWindow.CardWidth + 24)) < 0.1, "Quick card: 280 px wide plus the shadow margin");
        Check.That(card.GetVisualText().Contains("320 × 200"), "Quick card: shows the size");
        Check.That(card.EditButton.ToolTipText() == "Edit (Space)" && card.SaveButton.ToolTipText() == "Save (S)" &&
            card.PinButton.ToolTipText() == "Pin (P)" && card.CloseButton.ToolTipText() == "Close (Esc)", "Quick card: four actions with their keys");
        card.SetCapture(Image(100), copied: false);
        Check.That(card.StatusMessage == "Captured" && !card.Copied, "Quick card: another text when the capture was not copied");
        card.Close();

        card = Open(Image(2000, 100));
        Check.That(card.ThumbnailImage.Source is { } wide && wide.Size.Width <= 2 * (QuickCardWindow.CardWidth - 24) + 1, "Quick card: a wide capture gets a reduced thumbnail");
        card.Close();
        card = Open([1, 2, 3]);
        Check.That(card.ThumbnailImage.Source is null && card.IsVisible, "Quick card: bytes that are not an image leave the thumbnail empty without failing");
        card.Close();

        UiLanguage.Korean = true;
        try
        {
            card = Open(Image(50), copied: true);
            Check.That(card.StatusMessage == "클립보드에 복사됨" && card.GetVisualText().Contains("편집") && card.GetVisualText().Contains("저장") &&
                card.GetVisualText().Contains("핀") && card.GetVisualText().Contains("닫기"), "Quick card: translated into Korean");
            card.Close();
        }
        finally
        {
            UiLanguage.Korean = false;
        }
        _ = clock;
    }

    private static void Timer(FakeClock clock)
    {
        var card = Open();
        Check.That(card.TimerRunning && clock.Pending == 1, "Quick card timer: starts when a capture is shown");
        clock.Advance(5.9);
        Check.That(card.IsVisible, "Quick card timer: still there after 5.9 s");
        clock.Advance(0.2);
        Check.That(!card.IsVisible && !card.TimerRunning, "Quick card timer: gone after 6 s");
        Check.That(clock.Pending == 0, "Quick card timer: no timer left behind");
    }

    private static void Hover(FakeClock clock)
    {
        var card = Open();
        clock.Advance(3);
        card.SetHovered(true);
        Check.That(!card.TimerRunning && card.Hovered, "Quick card hover: the pointer on the card stops the timer");
        clock.Advance(60);
        Check.That(card.IsVisible, "Quick card hover: the card stays as long as the pointer is on it");
        card.SetHovered(false);
        Check.That(card.TimerRunning, "Quick card hover: leaving starts the six seconds again");
        clock.Advance(5);
        Check.That(card.IsVisible, "Quick card hover: still there 5 s after leaving");
        clock.Advance(1.5);
        Check.That(!card.IsVisible, "Quick card hover: gone 6 s after leaving");

        card = Open();
        card.SetHovered(true);
        card.SetCapture(Image(111), copied: true);
        Check.That(!card.TimerRunning, "Quick card hover: a new capture does not start the timer while the pointer is on the card");
        card.SetHovered(false);
        clock.Advance(6.1);
        Check.That(!card.IsVisible, "Quick card hover: and it times out after the pointer leaves");

        // The real pointer events reach the same logic.
        card = Open();
        var inside = card.ThumbnailFrame.TranslatePoint(new Point(10, 10), card)!.Value;
        card.MouseMove(inside);
        Check.That(card.Hovered && !card.TimerRunning, "Quick card hover: a pointer moving onto the card counts as hovering");
        card.MouseMove(new Point(-5, -5));
        Check.That(!card.Hovered && card.TimerRunning, "Quick card hover: a pointer moving away releases it");
        card.Close();
    }

    private static void Replacement(FakeClock clock)
    {
        var card = Open(Image(320));
        clock.Advance(4);
        card.SetCapture(Image(555, 300), copied: false);
        Check.That(card.Png.Length > 0 && card.GetVisualText().Contains("555 × 300") && !card.Copied, "Quick card replace: a new capture changes thumbnail, size and state");
        clock.Advance(3);
        Check.That(card.IsVisible, "Quick card replace: the timer restarted with the new capture (3 s later it is still there)");
        clock.Advance(3.1);
        Check.That(!card.IsVisible, "Quick card replace: and ends six seconds after the new capture");
        Check.That(clock.Pending == 0, "Quick card replace: replacing never leaves two timers");
    }

    private static void Keys(FakeClock clock)
    {
        var card = Open();
        int edit = 0, save = 0, pin = 0;
        card.EditRequested += () => edit++;
        card.SaveRequested += () => save++;
        card.PinRequested += () => pin++;
        Check.That(card.HandleKey(Key.Space, KeyModifiers.None) && card.HandleKey(Key.S, KeyModifiers.None) && card.HandleKey(Key.P, KeyModifiers.None),
            "Quick card keys: Space, S and P are handled");
        Check.That(edit == 1 && save == 1 && pin == 1, "Quick card keys: each starts its action once");
        Check.That(!card.HandleKey(Key.S, KeyModifiers.Control) && !card.HandleKey(Key.A, KeyModifiers.None) && !card.HandleKey(Key.Enter, KeyModifiers.None) &&
            !card.HandleKey(Key.P, KeyModifiers.Shift), "Quick card keys: other keys and combinations are left alone");
        Check.That(edit == 1 && save == 1 && pin == 1, "Quick card keys: nothing else started");

        // A key typed into the card window reaches the same handler (the card must have the focus).
        card.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        card.KeyPress(Key.S, RawInputModifiers.None, PhysicalKey.S, "s");
        Check.That(edit == 2 && save == 2, "Quick card keys: typed keys reach the card");
        card.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Check.That(!card.IsVisible, "Quick card keys: Esc closes the card");
        Check.That(clock.Pending == 0, "Quick card keys: closing stops the timer");
    }

    private static void Buttons(FakeClock clock)
    {
        var card = Open();
        int edit = 0, save = 0, pin = 0;
        card.EditRequested += () => edit++;
        card.SaveRequested += () => save++;
        card.PinRequested += () => pin++;
        Click(card.EditButton);
        Click(card.SaveButton);
        Click(card.PinButton);
        Check.That(edit == 1 && save == 1 && pin == 1 && card.IsVisible, "Quick card buttons: edit, save and pin raise their events and leave the card to the owner");
        Click(card.CloseButton);
        Check.That(!card.IsVisible, "Quick card buttons: close closes");
        _ = clock;
    }

    private static void Results(FakeClock clock)
    {
        var card = Open();
        card.ShowResult("Saved: a.png", error: false);
        Check.That(card.ResultMessage == "Saved: a.png" && !card.ResultIsError && card.TimerRunning, "Quick card result: a save result shows on the card and the card goes on timing");
        card.ShowResult("Could not save the image.", error: true);
        Check.That(card.ResultIsError && !card.TimerRunning, "Quick card result: an error keeps the card open");
        clock.Advance(600);
        Check.That(card.IsVisible, "Quick card result: an error card stays until closed");
        card.SetHovered(true);
        card.SetHovered(false);
        Check.That(!card.TimerRunning, "Quick card result: leaving an error card does not start the timer");
        card.SetCapture(Image(90), copied: true);
        Check.That(card.ResultMessage == "" && !card.ResultIsError && card.TimerRunning, "Quick card result: a new capture clears the result and times again");
        card.Close();
    }

    private static void DragThreshold(FakeClock clock)
    {
        var card = Open(Image(320));
        var started = new List<byte[]>();
        var pending = new TaskCompletionSource();
        card.DragStarter = (png, _) =>
        {
            started.Add(png);
            return pending.Task;
        };
        var from = card.ThumbnailFrame.TranslatePoint(new Point(30, 30), card)!.Value;

        card.MouseDown(from, MouseButton.Left);
        card.MouseMove(from + new Vector(3, 2));
        Check.That(started.Count == 0 && !card.Dragging, "Quick card drag: a small movement does not start a drag");
        card.MouseUp(from + new Vector(3, 2), MouseButton.Left);
        card.MouseMove(from + new Vector(40, 40));
        Check.That(started.Count == 0, "Quick card drag: movement after the button is released does not start a drag");

        card.MouseDown(from, MouseButton.Left);
        card.MouseUp(from, MouseButton.Left);
        Check.That(started.Count == 0, "Quick card drag: a plain click is not a drag");

        card.MouseDown(from, MouseButton.Left);
        card.MouseMove(from + new Vector(4, 0));
        card.MouseMove(from + new Vector(12, 0));
        Check.That(started.Count == 1 && card.Dragging && started[0].SequenceEqual(card.Png), "Quick card drag: moving past the threshold starts the drag with the full image");
        Check.That(!card.TimerRunning, "Quick card drag: the card does not time out while it is dragged");
        card.MouseMove(from + new Vector(30, 10));
        Check.That(started.Count == 1, "Quick card drag: more movement does not start a second drag");
        clock.Advance(30);
        Check.That(card.IsVisible, "Quick card drag: still open after a long drag");
        pending.SetResult();
        ShellTests.WaitUntil(() => !card.Dragging);
        Check.That(!card.Dragging && card.IsVisible, "Quick card drag: the card stays open after the drop");
        card.MouseMove(new Point(-5, -5));
        Check.That(card.TimerRunning, "Quick card drag: once the pointer is off the card the six seconds start again");

        var failing = Open(Image(200));
        failing.DragStarter = (_, _) => throw new IOException("temp folder is read-only");
        var point = failing.ThumbnailFrame.TranslatePoint(new Point(30, 30), failing)!.Value;
        failing.MouseDown(point, MouseButton.Left);
        failing.MouseMove(point + new Vector(20, 0));
        ShellTests.WaitUntil(() => !failing.Dragging);
        Check.That(failing.ResultIsError && failing.ResultMessage == "Could not start dragging the image." && !failing.ResultMessage.Contains("read-only"),
            "Quick card drag: a failure to prepare the file shows a sentence on the card");
        failing.Close();
        card.Close();
    }
}

internal static class QuickCardTestExtensions
{
    internal static string ToolTipText(this Control control) => ToolTip.GetTip(control) as string ?? "";

    // All text on the card, for checks that do not care where it sits.
    internal static string GetVisualText(this Window window) => string.Join("|", window.GetLogicalDescendantsOfType<TextBlock>().Select(text => text.Text ?? ""));

    private static IEnumerable<T> GetLogicalDescendantsOfType<T>(this Control root) =>
        global::Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(root).OfType<T>();
}
