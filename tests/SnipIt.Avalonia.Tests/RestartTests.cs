using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Sixth step: a changed interface language is applied by starting SnipIt again (language row, restart path, start-up arguments).
internal static class RestartTests
{
    internal static void Run()
    {
        LanguageRow();
        Arguments();
        Waiting();
        Prepare();
        LockRetry();
        StartInfo();
        OpenExit();
        RestartPath();
        RestartFailure();
        RestartSaveFailure();
    }

    private static int LogCount(string text)
    {
        var log = File.Exists(ErrorLog.FilePath) ? File.ReadAllText(ErrorLog.FilePath) : "";
        return log.Split(text).Length - 1;
    }

    private sealed class FakeLock(bool primary) : IDisposable
    {
        internal bool Primary { get; } = primary;
        internal bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private static void LockRetry()
    {
        var made = new List<FakeLock>();
        var pauses = new List<TimeSpan>();
        var found = AppRestart.Acquire(() =>
        {
            var instance = new FakeLock(made.Count == 3);
            made.Add(instance);
            return instance;
        }, instance => instance.Primary, retry: true, pause: pauses.Add);
        Check.That(found == made[3] && made.Count == 4 && pauses.Count == 3 && pauses.All(pause => pause == TimeSpan.FromMilliseconds(200)) &&
            made.Take(3).All(instance => instance.Disposed) && !found.Disposed, "Restart lock: a restart tries again every 200 ms until the lock is free");

        made.Clear();
        pauses.Clear();
        var logged = LogCount("[restart]");
        var last = AppRestart.Acquire(() =>
        {
            var instance = new FakeLock(false);
            made.Add(instance);
            return instance;
        }, instance => instance.Primary, retry: true, pause: pauses.Add);
        var waited = TimeSpan.FromTicks(pauses.Sum(pause => pause.Ticks));
        Check.That(!last.Primary && waited == TimeSpan.FromSeconds(10) && AppRestart.LockRetryLimit == TimeSpan.FromSeconds(10) && last == made[^1] && !last.Disposed &&
            made.Take(made.Count - 1).All(instance => instance.Disposed), "Restart lock: it gives up after 10 more seconds and hands back the last attempt");
        Check.That(LogCount("[restart]") == logged + 1 && File.ReadAllText(ErrorLog.FilePath).Contains("single-instance lock was still held"),
            "Restart lock: giving up is written to the log");

        made.Clear();
        pauses.Clear();
        AppRestart.Acquire(() =>
        {
            var instance = new FakeLock(false);
            made.Add(instance);
            return instance;
        }, instance => instance.Primary, retry: false, pause: pauses.Add);
        Check.That(made.Count == 1 && pauses.Count == 0, "Restart lock: a normal start does not retry");
    }

    private static void OpenExit()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var shellExe = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
        ProcessStartInfo Command(string text)
        {
            var info = new ProcessStartInfo(shellExe) { UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add("/c");
            info.ArgumentList.Add(text);
            return info;
        }
        Check.That(AppRestart.Start(Command("exit 0"), TimeSpan.FromSeconds(3)), "Restart start (open): an exit code of 0 is a success");
        Check.That(!AppRestart.Start(Command("exit 3"), TimeSpan.FromSeconds(3)), "Restart start (open): any other exit code is a failure");
        Check.That(!AppRestart.Start(Command("ping -n 4 127.0.0.1 >nul"), TimeSpan.FromMilliseconds(300)), "Restart start (open): a command still running after the wait is a failure");
        Check.That(AppRestart.Start(Command("exit 3"), null), "Restart start: a direct start is not judged by an exit code");
        Check.That(AppRestart.OpenWait == TimeSpan.FromSeconds(3), "Restart start (open): the wait is 3 seconds at most");
    }

    private static void LanguageRow()
    {
        var running = UiLanguage.Korean;
        UiLanguage.Korean = false;
        try
        {
            var restarts = 0;
            var preferences = new DesktopPreferences();
            var window = SettingsTests.Open(preferences, host: new SettingsHost { Restart = () => restarts++ }, show: true);
            var row = window.Row("language");
            Check.That(row.Label == "Interface language" && row.EnglishDescription is null, "Language row: the label has no restart wording");
            Check.That(row.ActionButton is { IsVisible: false } && row.MessageKind == SettingsMessageKind.None, "Language row: no notice and no button while the language is the running one");

            SettingsTests.Choice(window, "language").SelectedIndex = 1;
            Check.That(preferences.KoreanInterface && row.MessageKind == SettingsMessageKind.Info && row.Message == "Restart SnipIt to apply the new language." &&
                row.ActionButton is { IsVisible: true, Content: "Restart now" }, "Language row: a new language is stored and the row offers a restart");
            SettingsTests.Choice(window, "language").SelectedIndex = 0;
            Check.That(!preferences.KoreanInterface && row.MessageKind == SettingsMessageKind.None && row.ActionButton is { IsVisible: false },
                "Language row: going back to the running language hides the notice and the button");

            SettingsTests.Choice(window, "language").SelectedIndex = 1;
            Check.That(restarts == 0, "Language row: nothing restarts by itself");
            row.ActionButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check.That(restarts == 1 && !window.IsVisible, "Language row: Restart now closes the settings window and asks the editor to restart");

            // Reopened with the new language already stored: the row still says a restart is due.
            var reopened = SettingsTests.Open(preferences, show: true);
            Check.That(reopened.Row("language").ActionButton is { IsVisible: true } && reopened.Row("language").Message is not null,
                "Language row: a stored language that is not running yet shows the notice when the window opens again");
            reopened.Close();
        }
        finally
        {
            UiLanguage.Korean = running;
        }
        var korean = UiLanguage.Korean;
        UiLanguage.Korean = true;
        try
        {
            Check.That(UiLanguage.Get("Restart SnipIt to apply the new language.") == "SnipIt을 다시 시작하면 새 언어가 적용됩니다." &&
                UiLanguage.Get("Restart now") == "지금 다시 시작", "Language row: the Korean texts");
        }
        finally
        {
            UiLanguage.Korean = korean;
        }
    }

    private static void Arguments()
    {
        var (rest, parent) = AppRestart.Parse(["--restart-after", "123", "a.png"]);
        Check.That(parent == 123 && rest.SequenceEqual(["a.png"]), "Restart arguments: the flag and its process id are taken out, the image path stays");
        (rest, parent) = AppRestart.Parse(["a.png"]);
        Check.That(parent is null && rest.SequenceEqual(["a.png"]), "Restart arguments: without the flag nothing changes");
        (rest, parent) = AppRestart.Parse(["a.png", "--restart-after", "77"]);
        Check.That(parent == 77 && rest.SequenceEqual(["a.png"]), "Restart arguments: the flag after the path works too");
        foreach (var value in new[] { "abc", "-5", "0", "12x", "", "99999999999", "1.5" })
        {
            (rest, parent) = AppRestart.Parse(["--restart-after", value, "a.png"]);
            Check.That(parent is null && rest.SequenceEqual(["a.png"]), $"Restart arguments: the value \"{value}\" is ignored and removed");
        }
        (rest, parent) = AppRestart.Parse(["--restart-after"]);
        Check.That(parent is null && rest.Length == 0, "Restart arguments: a flag without a value is dropped");
    }

    private static void Waiting()
    {
        var pauses = new List<TimeSpan>();
        Check.That(AppRestart.WaitForExit(5, TimeSpan.FromSeconds(10), _ => false, pauses.Add) && pauses.Count == 0,
            "Restart wait: a process that is already gone does not delay the start");
        var polls = 0;
        Check.That(AppRestart.WaitForExit(5, TimeSpan.FromSeconds(10), _ => ++polls <= 3, pauses.Add) && pauses.Count == 3,
            "Restart wait: it ends as soon as the process has exited");
        pauses.Clear();
        var result = AppRestart.WaitForExit(5, AppRestart.WaitLimit, _ => true, pauses.Add);
        var total = TimeSpan.FromTicks(pauses.Sum(pause => pause.Ticks));
        Check.That(!result && total >= TimeSpan.FromSeconds(10) && total < TimeSpan.FromSeconds(10.5) && AppRestart.WaitLimit == TimeSpan.FromSeconds(10),
            "Restart wait: a process that never ends is waited for 10 seconds at most (" + total.TotalSeconds + " s)");
        var watch = Stopwatch.StartNew();
        Check.That(AppRestart.WaitForExit(int.MaxValue - 7, TimeSpan.FromSeconds(10)) && watch.Elapsed < TimeSpan.FromSeconds(2),
            "Restart wait: a process id that does not exist returns at once");
    }

    private static void Prepare()
    {
        var waits = new List<(int Id, TimeSpan Limit)>();
        bool Wait(int id, TimeSpan limit)
        {
            waits.Add((id, limit));
            return true;
        }
        try
        {
            var rest = AppRestart.Prepare(["--restart-after", "77", "x.png"], Wait, ownId: 1);
            Check.That(rest.SequenceEqual(["x.png"]) && waits.Count == 1 && waits[0] == (77, TimeSpan.FromSeconds(10)) && AppRestart.Restarted,
                "Restart start-up: it waits for the old process (10 s) first, drops the flag from the arguments and remembers it was a restart");
            AppRestart.Restarted = false;
            waits.Clear();
            rest = AppRestart.Prepare(["--restart-after", "nope", "x.png"], Wait, ownId: 1);
            Check.That(rest.SequenceEqual(["x.png"]) && waits.Count == 0 && !AppRestart.Restarted, "Restart start-up: a wrong value waits for nothing and is no restart");
            var logged = LogCount("[restart]");
            rest = AppRestart.Prepare(["--restart-after", "88", "x.png"], (_, _) => false, ownId: 1);
            Check.That(rest.SequenceEqual(["x.png"]) && AppRestart.Restarted && LogCount("[restart]") == logged + 1 &&
                File.ReadAllText(ErrorLog.FilePath).Contains("process 88 was still running"), "Restart start-up: a wait that ran out is written to the log and the start goes on");
            AppRestart.Restarted = false;
            rest = AppRestart.Prepare(["--restart-after", "1"], Wait, ownId: 1);
            Check.That(rest.Length == 0 && waits.Count == 0 && !AppRestart.Restarted, "Restart start-up: it never waits for itself");
            rest = AppRestart.Prepare(["x.png"], Wait, ownId: 1);
            Check.That(rest.SequenceEqual(["x.png"]) && waits.Count == 0 && !AppRestart.Restarted, "Restart start-up: a normal start is untouched");
        }
        finally
        {
            AppRestart.Restarted = false;
        }
    }

    private static void StartInfo()
    {
        var windows = AppRestart.CreateStartInfo(@"C:\Apps\SnipIt.exe", 4242, false, null, @"D:\data")!;
        Check.That(windows.FileName == @"C:\Apps\SnipIt.exe" && windows.ArgumentList.SequenceEqual(["--restart-after", "4242"]) && !windows.UseShellExecute &&
            windows.WorkingDirectory == Environment.CurrentDirectory && !windows.RedirectStandardOutput && !windows.RedirectStandardInput,
            "Restart process: the same executable, the flag with the process id, the working folder kept");
        var dotnet = AppRestart.CreateStartInfo(@"C:\dotnet\dotnet.exe", 9, false, @"C:\build\SnipIt.Avalonia.dll", null)!;
        Check.That(dotnet.ArgumentList.SequenceEqual([@"C:\build\SnipIt.Avalonia.dll", "--restart-after", "9"]), "Restart process: a run through the dotnet host passes the library first");
        var bundle = AppRestart.CreateStartInfo("/Applications/SnipIt.app/Contents/MacOS/SnipIt", 55, true, null, null)!;
        Check.That(bundle.FileName == "/usr/bin/open" && bundle.ArgumentList.SequenceEqual(["-n", "/Applications/SnipIt.app", "--args", "--restart-after", "55"]),
            "Restart process (macOS): an app bundle is opened as a new instance with the flag");
        var withData = AppRestart.CreateStartInfo("/Applications/SnipIt.app/Contents/MacOS/SnipIt", 55, true, null, "/tmp/snipit")!;
        Check.That(withData.ArgumentList.SequenceEqual(["-n", "--env", "SNIPIT_DATA_DIRECTORY=/tmp/snipit", "/Applications/SnipIt.app", "--args", "--restart-after", "55"]),
            "Restart process (macOS): the data folder variable is handed over because open does not pass the environment");
        var loose = AppRestart.CreateStartInfo("/opt/snipit/SnipIt", 3, true, null, null)!;
        Check.That(loose.FileName == "/opt/snipit/SnipIt" && loose.ArgumentList.SequenceEqual(["--restart-after", "3"]), "Restart process (macOS): outside a bundle the program starts directly");
        Check.That(AppRestart.CreateStartInfo(null, 1, false, null, null) is null && AppRestart.CreateStartInfo("", 1, false, null, null) is null,
            "Restart process: an unknown program path gives nothing to start");
        var current = AppRestart.CreateStartInfo(Environment.ProcessId);
        Check.That(current is not null && current.Environment["SNIPIT_DATA_DIRECTORY"] == Environment.GetEnvironmentVariable("SNIPIT_DATA_DIRECTORY") &&
            current.ArgumentList.Contains(Environment.ProcessId.ToString()), "Restart process: the child inherits the environment, including the data folder");
    }

    private static void OpenEdited(ShellTests.Shell shell, CaptureHistory.Entry entry)
    {
        var window = shell.Window;
        window.Strip.TilePressed(entry, KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is not null && !window.IsBusy && CaptureHistory.OpenPath == entry.Path), "Restart setup: the saved capture is open");
        shell.Key(Key.N);
        shell.Click(60, 60);
        Check.That(window.Surface.Document!.Marks.Count == 1, "Restart setup: a numbered marker was added");
    }

    private static void RestartPath()
    {
        CaptureHistory.Entry entry = null!;
        using var shell = new ShellTests.Shell(image: true, beforeOpen: () => entry = CaptureHistory.Add(TestImages.Png(300, 200, new SkiaSharp.SKColor(90, 120, 200))));
        var window = shell.Window;
        Check.That(ShellTests.WaitUntil(() => window.Strip.EntryCount >= 1), "Restart setup: the film strip lists the capture");
        OpenEdited(shell, entry);
        var sidecar = entry.Path[..^4] + ".snip.json";
        Check.That(!File.Exists(sidecar), "Restart setup: the edit is not on disk yet");
        var entries = CaptureHistory.List().Length;
        var started = new List<ProcessStartInfo>();
        var exits = 0;
        bool hidden = false, onDisk = false;
        window.RestartLauncher = info =>
        {
            started.Add(info);
            // The window state and the edited capture were saved before the new process starts.
            hidden = !DesktopPreferences.Load().HistoryVisible;
            onDisk = File.Exists(sidecar);
            return true;
        };
        window.ExitApplication = () => exits++;
        window.Strip.IsExpanded = false;
        window.RestartApplication();
        Check.That(started.Count == 1 && started[0].FileName == Environment.ProcessPath && started[0].ArgumentList.TakeLast(2).SequenceEqual(["--restart-after", Environment.ProcessId.ToString()]) &&
            !started[0].UseShellExecute, "Restart: the same executable starts with --restart-after and this process id");
        Check.That(exits == 1 && window.ToastArea.Toasts.Count == 0, "Restart: the application quits (the real exit path, not hiding to the tray) and no error shows");
        Check.That(hidden && onDisk, $"Restart: the window state ({hidden}) and the edit ({onDisk}) are saved before the new process starts");
        // The close that follows the exit request saves again; nothing new may come out of it.
        window.Close();
        Dispatcher.UIThread.RunJobs();
        Check.That(CaptureHistory.List().Length == entries && File.Exists(sidecar), "Restart: the close after the exit request adds no history entry");
    }

    private static void RestartFailure()
    {
        using var shell = new ShellTests.Shell(image: true);
        var window = shell.Window;
        var exits = 0;
        window.RestartLauncher = _ => throw new Win32Exception("no such program");
        window.ExitApplication = () => exits++;
        var before = File.Exists(ErrorLog.FilePath) ? File.ReadAllText(ErrorLog.FilePath).Split("[restart]").Length : 1;
        window.RestartApplication();
        shell.Pump();
        var after = File.Exists(ErrorLog.FilePath) ? File.ReadAllText(ErrorLog.FilePath).Split("[restart]").Length : 1;
        Check.That(exits == 0, "Restart failure: the running application is not closed");
        Check.That(window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error && toast.Message == UiLanguage.Get("Could not restart SnipIt. Close it and open it again to use the new language.")),
            "Restart failure: an error toast tells the person");
        Check.That(after == before + 1 && File.ReadAllText(ErrorLog.FilePath).Contains("no such program"), "Restart failure: the error goes to the log");

        window.ToastArea.Clear();
        window.RestartLauncher = _ => false;
        window.RestartApplication();
        Check.That(exits == 0 && window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error), "Restart failure: a process that did not start counts as a failure too");
    }

    private static void RestartSaveFailure()
    {
        CaptureHistory.Entry entry = null!;
        using var shell = new ShellTests.Shell(image: true, beforeOpen: () => entry = CaptureHistory.Add(TestImages.Png(300, 200, new SkiaSharp.SKColor(90, 120, 200))));
        var window = shell.Window;
        var launches = 0;
        var exits = 0;
        window.RestartLauncher = _ =>
        {
            launches++;
            return true;
        };
        window.ExitApplication = () => exits++;

        // The settings file cannot be written: the language would be lost, so nothing restarts.
        var logged = LogCount("[restart]");
        File.Delete(ShellTests.SettingsFile);
        Directory.CreateDirectory(ShellTests.SettingsFile);
        try
        {
            window.RestartApplication();
            shell.Pump();
        }
        finally
        {
            Directory.Delete(ShellTests.SettingsFile);
        }
        var message = UiLanguage.Get("SnipIt was not restarted because your work could not be saved.");
        Check.That(launches == 0 && exits == 0 && window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error && toast.Message == message) && LogCount("[restart]") == logged + 1,
            "Restart save failure: a settings file that cannot be written stops the restart with an error and a log entry");

        // The edit cannot be saved to the history: the restart would lose it.
        window.ToastArea.Clear();
        OpenEdited(shell, entry);
        var sidecar = entry.Path[..^4] + ".snip.json";
        Directory.CreateDirectory(sidecar);
        try
        {
            window.RestartApplication();
            shell.Pump();
        }
        finally
        {
            Directory.Delete(sidecar);
        }
        Check.That(launches == 0 && exits == 0 && window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error && toast.Message == message),
            "Restart save failure: an edit that cannot be saved to the history stops the restart");

        // Once the disk works again the same restart goes through.
        window.RestartApplication();
        Check.That(launches == 1 && exits == 1, "Restart save failure: after the problem is gone the restart goes through");
    }
}
