using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// The settings AfterCapture driven through the editor with an injected capture and clipboard.
internal static class AfterCaptureTests
{
    internal static readonly DateTime Moment = new(2026, 12, 1, 10, 30, 0);

    internal static void Run()
    {
        using var clock = new FakeClock();
        QuickCardFlow();
        CopyOnlyAndEditor();
        Replacing();
        CancelledCapture();
        CardActions();
        Failures();
        HiddenEditor();
        Closing();
    }

    internal static string TempFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "snipit-flow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    internal static string Json(int after, string? saveDirectory = null, bool copyOnCapture = true, bool history = true) =>
        JsonSerializer.Serialize(new
        {
            CheckUpdates = false, AfterCapture = after, SaveDirectory = saveDirectory ?? Path.Combine(Path.GetTempPath(), "snipit-flow-unused"),
            CopyOnCapture = copyOnCapture, CaptureHistory = history
        });

    internal static void ClearHistory()
    {
        foreach (var entry in CaptureHistory.List())
            CaptureHistory.Delete(entry);
    }

    internal static void Capture(ShellTests.Shell shell, byte[] png)
    {
        shell.Window.CaptureSource = _ => Task.FromResult<byte[]?>(png);
        var run = shell.Window.RunCaptureAsync(CaptureMode.Region);
        ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy);
        shell.Pump();
    }

    private static byte[] Png(int width) => TestImages.Png(width, 200, SKColors.SeaGreen);

    private static void QuickCardFlow()
    {
        ClearHistory();
        using (var shell = new ShellTests.Shell(json: Json(0)))
        {
            var window = shell.Window;
            var png = Png(321);
            Capture(shell, png);
            Check.That(window.QuickCard is { IsVisible: true } card && card.Png.SequenceEqual(png) && card.Copied,
                "After capture (quick card): the card appears with the capture");
            Check.That(window.Surface.Document is null && window.Home.IsVisible, "After capture (quick card): the editor does not open the capture");
            lock (shell.Clipboard)
                Check.Equal(1, shell.Clipboard.Count, "After capture (quick card): the capture is copied once");
            Check.Equal(1, CaptureHistory.List().Length, "After capture (quick card): the capture is stored in the history");
            Check.That(window.QuickCard!.StatusMessage == "Copied to clipboard", "After capture (quick card): the card says it was copied");

            var screen = window.Screens.All.Select(item => new ScreenArea(item.WorkingArea, item.Scaling)).ToArray();
            Check.That(screen.Length > 0 && screen.Any(item => item.WorkingArea.Contains(window.QuickCard.Position)),
                "After capture (quick card): the card is placed inside a screen's work area");
        }

        ClearHistory();
        using (var shell = new ShellTests.Shell(json: Json(0, copyOnCapture: false)))
        {
            Capture(shell, Png(200));
            lock (shell.Clipboard)
                Check.That(shell.Clipboard.Count == 0 && shell.Window.QuickCard is { Copied: false } && shell.Window.QuickCard.StatusMessage == "Captured",
                    "After capture (quick card): without 'copy every new capture' nothing is copied and the card says so");
        }

        ClearHistory();
        using (var shell = new ShellTests.Shell(json: Json(0, history: false)))
        {
            Capture(shell, Png(200));
            Check.That(shell.Window.QuickCard is not null && CaptureHistory.List().Length == 0,
                "After capture (quick card): without history the card still appears and nothing is stored");
        }
        ClearHistory();
    }

    private static void CopyOnlyAndEditor()
    {
        ClearHistory();
        using (var shell = new ShellTests.Shell(json: Json(2, copyOnCapture: false)))
        {
            Capture(shell, Png(150));
            lock (shell.Clipboard)
                Check.Equal(1, shell.Clipboard.Count, "After capture (copy only): the capture is copied even if copying every capture is off");
            Check.That(shell.Window.QuickCard is null && shell.Window.Surface.Document is null && shell.Window.Home.IsVisible,
                "After capture (copy only): no card and the editor does not open the capture");
            Check.Equal(1, CaptureHistory.List().Length, "After capture (copy only): the capture is stored in the history");
            Check.That(shell.Window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Success && toast.Message == "Capture copied to clipboard."),
                "After capture (copy only): a visible editor confirms with a toast");
        }

        ClearHistory();
        using (var shell = new ShellTests.Shell(json: Json(1)))
        {
            Capture(shell, Png(260));
            Check.That(shell.Window.QuickCard is null && shell.Surface.Document is { } document && document.Region.Width == 260,
                "After capture (editor): the capture opens in the editor and no card appears");
            lock (shell.Clipboard)
                Check.Equal(1, shell.Clipboard.Count, "After capture (editor): the capture is copied once");
            Check.That(shell.Window.ClipboardStatus == ClipboardState.UpToDate, "After capture (editor): the clipboard state shows up to date");
            Check.Equal(1, CaptureHistory.List().Length, "After capture (editor): the capture is stored in the history");
        }
        ClearHistory();
    }

    private static void Replacing()
    {
        ClearHistory();
        using var shell = new ShellTests.Shell(json: Json(0));
        Capture(shell, Png(111));
        var first = shell.Window.QuickCard;
        var second = Png(222);
        Capture(shell, second);
        Check.That(ReferenceEquals(first, shell.Window.QuickCard) && first!.IsVisible && first.Png.SequenceEqual(second),
            "After capture (quick card): a new capture replaces what the card shows");
        Check.That(first!.GetVisualText().Contains("222 × 200"), "After capture (quick card): the card shows the size of the new capture");
        lock (shell.Clipboard)
            Check.Equal(2, shell.Clipboard.Count, "After capture (quick card): each capture is copied once");
        Check.Equal(2, CaptureHistory.List().Length, "After capture (quick card): each capture is stored");

        shell.Window.OpenLastSilentCapture();
        shell.Pump();
        Check.That(shell.Surface.Document!.Region.Width == 222, "After capture: the last silent capture opens the newest capture in the editor");
        ClearHistory();
    }

    private static void CancelledCapture()
    {
        ClearHistory();
        using var shell = new ShellTests.Shell(json: Json(0));
        Capture(shell, Png(111));
        var card = shell.Window.QuickCard!;
        var source = new TaskCompletionSource<byte[]?>();
        shell.Window.CaptureSource = _ => source.Task;
        var run = shell.Window.RunCaptureAsync(CaptureMode.Region);
        shell.Pump();
        Check.That(!card.IsVisible, "Quick card: the card steps aside while the next capture is taken, so it is not in the picture");
        source.SetResult(null);
        ShellTests.WaitUntil(() => run.IsCompleted);
        shell.Pump();
        Check.That(card.IsVisible && ReferenceEquals(shell.Window.QuickCard, card) && card.Png.Length > 0, "Quick card: a cancelled capture brings the card back unchanged");

        var next = new TaskCompletionSource<byte[]?>();
        shell.Window.CaptureSource = _ => next.Task;
        run = shell.Window.RunCaptureAsync(CaptureMode.Region);
        shell.Pump();
        next.SetResult(Png(333));
        ShellTests.WaitUntil(() => run.IsCompleted);
        shell.Pump();
        Check.That(card.IsVisible && card.Png.SequenceEqual(Png(333)), "Quick card: a finished capture shows the card again with the new capture");
        ClearHistory();
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void CardActions()
    {
        ClearHistory();
        var folder = TempFolder();
        try
        {
            using var shell = new ShellTests.Shell(json: Json(0, folder));
            shell.Window.Clock = () => Moment;
            var png = Png(300);
            Capture(shell, png);
            var card = shell.Window.QuickCard!;

            Click(card.SaveButton);
            Check.That(ShellTests.WaitUntil(() => card.ResultMessage.Length > 0), "Quick card save: the result shows on the card");
            Check.That(File.Exists(Path.Combine(folder, "SnipIt_2026-12-01_103000.png")) && card.ResultMessage == "Saved: SnipIt_2026-12-01_103000.png" && !card.ResultIsError,
                "Quick card save: saves into the save folder at once under the pattern, and says so");
            Check.That(File.ReadAllBytes(Path.Combine(folder, "SnipIt_2026-12-01_103000.png")).SequenceEqual(png), "Quick card save: the file holds the capture");
            Check.That(card.IsVisible && shell.Window.QuickCard == card, "Quick card save: the card stays after saving");
            Click(card.SaveButton);
            Check.That(ShellTests.WaitUntil(() => File.Exists(Path.Combine(folder, "SnipIt_2026-12-01_103000_2.png"))), "Quick card save: saving again does not overwrite (_2)");

            // An error: the save folder is a file.
            var blocker = Path.Combine(folder, "blocked");
            File.WriteAllText(blocker, "x");
            shell.Window.Preferences.SaveDirectory = blocker;
            Click(card.SaveButton);
            Check.That(ShellTests.WaitUntil(() => card.ResultIsError), "Quick card save: a failure shows on the card");
            Check.That(card.ResultMessage == $"Could not save the file in {blocker}." && card.IsVisible && !card.TimerRunning,
                "Quick card save: the failure is a sentence, and the card stays open for another try");
            shell.Window.Preferences.SaveDirectory = folder;
            Click(card.SaveButton);
            Check.That(ShellTests.WaitUntil(() => !card.ResultIsError && card.ResultMessage.StartsWith("Saved: ")),
                "Quick card save: saving again after fixing the problem works");

            Click(card.PinButton);
            Check.That(shell.Window.Pins.Count == 1 && shell.Window.QuickCard is null && !card.IsVisible, "Quick card pin: pins the capture and closes the card");
            Check.That(shell.Window.Pins[0].Png.SequenceEqual(png), "Quick card pin: the pin holds the captured image");
            foreach (var pin in shell.Window.Pins.ToArray())
                pin.Close();
            Check.That(shell.Window.Pins.Count == 0, "Pins: a closed pin leaves the list");

            Capture(shell, Png(444));
            var again = shell.Window.QuickCard!;
            Click(again.EditButton);
            Check.That(shell.Surface.Document is { } document && document.Region.Width == 444 && shell.Window.QuickCard is null && !again.IsVisible,
                "Quick card edit: opens the capture in the editor and closes the card");
            Check.That(shell.Window.DocumentTitle.Text!.EndsWith(".png") && shell.Window.DocumentTitle.Text != "Untitled", "Quick card edit: the editor shows the history file of the capture");
            lock (shell.Clipboard)
                Check.Equal(2, shell.Clipboard.Count, "Quick card edit: opening the editor copies nothing more");

            // Keyboard: Space on the card edits.
            Capture(shell, Png(555));
            shell.Window.QuickCard!.HandleKey(global::Avalonia.Input.Key.Space, global::Avalonia.Input.KeyModifiers.None);
            Check.That(shell.Surface.Document!.Region.Width == 555, "Quick card keys: Space opens the capture in the editor");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
            ClearHistory();
        }
    }

    private static void Failures()
    {
        ClearHistory();
        using var shell = new ShellTests.Shell(json: Json(0));
        shell.Window.ClipboardWriter = _ => throw new InvalidOperationException("Clipboard unavailable.");
        Capture(shell, Png(120));
        Check.That(shell.Window.QuickCard is { Copied: false, ResultIsError: true } card && card.ResultMessage == "The clipboard is not available right now.",
            "After capture (quick card): a clipboard failure shows as a sentence on the card");
        Check.That(shell.Window.Surface.Document is null, "After capture (quick card): and the editor stays out of it");
        Check.Equal(1, CaptureHistory.List().Length, "After capture (quick card): the capture is still stored");
        ClearHistory();
    }

    private static void HiddenEditor()
    {
        ClearHistory();
        using var shell = new ShellTests.Shell(json: Json(0));
        shell.Window.Hide();
        Capture(shell, Png(130));
        Check.That(shell.Window.QuickCard is { IsVisible: true } && !shell.Window.IsVisible, "After capture (quick card): a hidden editor stays hidden, the card shows");
        Click(shell.Window.QuickCard!.EditButton);
        shell.Pump();
        Check.That(shell.Window.IsVisible && shell.Surface.Document is { } document && document.Region.Width == 130, "Quick card edit: shows a hidden editor with the capture");
        ClearHistory();
    }

    private static void Closing()
    {
        ClearHistory();
        var shell = new ShellTests.Shell(json: Json(0));
        Capture(shell, Png(140));
        var card = shell.Window.QuickCard!;
        var pin = shell.Window.PinBytes(Png(50), null);
        shell.Window.Close();
        Check.That(!card.IsVisible && !pin.IsVisible && shell.Window.Pins.Count == 0, "Closing the editor closes the quick card and every pin");
        File.Delete(ShellTests.SettingsFile);
        ClearHistory();
    }
}
