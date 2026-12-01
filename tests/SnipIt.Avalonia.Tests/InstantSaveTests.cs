using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Ctrl+S and the Save button write into the save folder at once; Ctrl+Shift+S and "Save as…" keep the dialog.
internal static class InstantSaveTests
{
    internal static void Run()
    {
        using var clock = new FakeClock();
        InstantFile();
        Dialog();
        Failure();
        Translated();
    }

    private static string[] Files(string folder) => [.. Directory.GetFiles(folder).Select(Path.GetFileName).Order().Cast<string>()];

    private static void Press(ShellTests.Shell shell, Key key, RawInputModifiers modifiers)
    {
        shell.Window.KeyPress(key, modifiers, key == Key.S ? PhysicalKey.S : PhysicalKey.None, null);
        shell.Pump();
    }

    private static void InstantFile()
    {
        var folder = AfterCaptureTests.TempFolder();
        try
        {
            using var shell = new ShellTests.Shell(image: true, json: AfterCaptureTests.Json(1, folder));
            var window = shell.Window;
            window.Clock = () => AfterCaptureTests.Moment;
            Check.That(ToolTip.GetTip(window.SaveButton) as string == "Save (Ctrl+S)" && window.SaveAsItem.InputGesture is { Key: Key.S, KeyModifiers: KeyModifiers.Control | KeyModifiers.Shift },
                "Instant save: the button names Ctrl+S and the menu item Ctrl+Shift+S");

            Press(shell, Key.S, RawInputModifiers.Control);
            Check.That(ShellTests.WaitUntil(() => Files(folder).Length == 1), "Instant save: Ctrl+S writes a file at once, without a dialog");
            Check.That(Files(folder).SequenceEqual(["SnipIt_2026-12-01_103000.png"]), "Instant save: the file is named by the default pattern");
            using (var saved = TestImages.Decode(File.ReadAllBytes(Path.Combine(folder, Files(folder)[0]))))
                Check.That(saved.Width == 640 && saved.Height == 400, "Instant save: the file holds the edited image");
            var toast = window.ToastArea.Toasts.Single();
            Check.That(toast.Kind == ToastKind.Success && toast.Message == "Saved: SnipIt_2026-12-01_103000.png" && toast.Actions.Select(action => action.Label).SequenceEqual(["Open folder"]),
                "Instant save: a success toast names the file and offers the folder");

            shell.Press(window.SaveButton);
            Check.That(ShellTests.WaitUntil(() => Files(folder).Length == 2) && Files(folder).Contains("SnipIt_2026-12-01_103000_2.png"),
                "Instant save: the Save button saves at once too, and a taken name gets _2");
            Press(shell, Key.S, RawInputModifiers.Control);
            Check.That(ShellTests.WaitUntil(() => Files(folder).Length == 3) && Files(folder).Contains("SnipIt_2026-12-01_103000_3.png"), "Instant save: and _3");

            window.Preferences.FileNameTemplate = "Shot_{yyyyMMdd}";
            Press(shell, Key.S, RawInputModifiers.Control);
            Check.That(ShellTests.WaitUntil(() => Files(folder).Contains("Shot_20261201.png")), "Instant save: a user pattern names the file");
            window.Preferences.FileNameTemplate = "bad:name";
            window.Preferences.SaveFormat = "jpg";
            Press(shell, Key.S, RawInputModifiers.Control);
            Check.That(ShellTests.WaitUntil(() => Files(folder).Contains("SnipIt_2026-12-01_103000.jpg")), "Instant save: an unusable pattern falls back to the default and the format sets the extension");
            Check.That(File.ReadAllBytes(Path.Combine(folder, "SnipIt_2026-12-01_103000.jpg"))[0] == 0xFF, "Instant save: the jpg file is a JPEG");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void Dialog()
    {
        var folder = AfterCaptureTests.TempFolder();
        try
        {
            using var shell = new ShellTests.Shell(image: true, json: AfterCaptureTests.Json(1, folder));
            var window = shell.Window;
            window.Clock = () => AfterCaptureTests.Moment;
            Press(shell, Key.S, RawInputModifiers.Control | RawInputModifiers.Shift);
            Check.That(ShellTests.WaitUntil(() => !window.IsBusy, 10000), "Save as: Ctrl+Shift+S goes through the dialog path and finishes");
            Check.Equal(0, Files(folder).Length, "Save as: Ctrl+Shift+S does not save into the folder at once");
            window.SaveAsItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            shell.Pump();
            Check.That(ShellTests.WaitUntil(() => !window.IsBusy, 10000) && Files(folder).Length == 0, "Save as: the menu item also uses the dialog, not an instant save");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void Failure()
    {
        var folder = AfterCaptureTests.TempFolder();
        try
        {
            using var shell = new ShellTests.Shell(image: true, json: AfterCaptureTests.Json(1, folder));
            var window = shell.Window;
            window.Clock = () => AfterCaptureTests.Moment;
            var blocker = Path.Combine(folder, "blocker");
            File.WriteAllText(blocker, "x");
            window.Preferences.SaveDirectory = blocker;

            Press(shell, Key.S, RawInputModifiers.Control);
            Check.That(ShellTests.WaitUntil(() => window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error)), "Save failure: shows an error toast");
            var toast = window.ToastArea.Toasts.Single();
            Check.That(toast.Message == $"Could not save the file in {blocker}." && !toast.Message.Contains("exist"),
                "Save failure: the toast is a sentence, not the exception text");
            Check.That(toast.Actions.Select(action => action.Label).SequenceEqual(["Try again", "Save as…"]), "Save failure: offers Try again and Save as");
            Check.That(!window.IsBusy && window.Surface.Document is not null, "Save failure: the editor stays usable and keeps the image");

            window.Preferences.SaveDirectory = folder;
            ToastHost.ButtonsOf(toast)[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check.That(ShellTests.WaitUntil(() => Files(folder).Contains("SnipIt_2026-12-01_103000.png")), "Save failure: Try again saves once the problem is fixed");
            Check.That(ShellTests.WaitUntil(() => window.ToastArea.Toasts.Any() && window.ToastArea.Toasts.All(item => item.Kind == ToastKind.Success)),
                "Save failure: the error toast is gone and a success toast shows");

            window.Preferences.SaveDirectory = blocker;
            Press(shell, Key.S, RawInputModifiers.Control);
            Check.That(ShellTests.WaitUntil(() => window.ToastArea.Toasts.Any(item => item.Kind == ToastKind.Error)), "Save failure: a second failure shows an error toast again");
            var again = window.ToastArea.Toasts.Single(item => item.Kind == ToastKind.Error);
            ToastHost.ButtonsOf(again)[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check.That(ShellTests.WaitUntil(() => !window.IsBusy && window.ToastArea.Toasts.All(item => item != again)), "Save failure: Save as closes the error toast and opens the dialog path");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void Translated()
    {
        var folder = AfterCaptureTests.TempFolder();
        try
        {
            var json = AfterCaptureTests.Json(1, folder).Replace("\"CheckUpdates\":false", "\"CheckUpdates\":false,\"KoreanInterface\":true");
            using var shell = new ShellTests.Shell(image: true, json: json);
            shell.Window.Clock = () => AfterCaptureTests.Moment;
            Press(shell, Key.S, RawInputModifiers.Control);
            ShellTests.WaitUntil(() => shell.Window.ToastArea.Toasts.Count > 0);
            var toast = shell.Window.ToastArea.Toasts.Single();
            Check.That(toast.Message == "저장됨: SnipIt_2026-12-01_103000.png" && toast.Actions[0].Label == "폴더 열기", "Instant save: the toast is translated into Korean");
        }
        finally
        {
            UiLanguage.Korean = false;
            Directory.Delete(folder, recursive: true);
        }
    }
}
