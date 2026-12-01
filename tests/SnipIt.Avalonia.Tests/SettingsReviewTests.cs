using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Fixes after the check of step four: the key cleanup notice, the global shortcut rules, what recording pauses, the save folder
// box, undoing a refused change, and the shortcut list without capture shortcuts.
internal static class SettingsReviewTests
{
    internal static void Run()
    {
        CleanupNoticeSurvives();
        CommitIsUndone();
        CaptureRules();
        StoredViolations();
        RecordingScope();
        RecordingLifecycle();
        RecorderOrder();
        SaveFolder();
        SheetWithoutCaptureShortcuts();
        File.Delete(ShellTests.SettingsFile);
    }

    private static DesktopPreferences WithCleanups()
    {
        Directory.CreateDirectory(DesktopPreferences.Storage);
        File.WriteAllText(ShellTests.SettingsFile, """{"ToolKeys":{"Rectangle":""" + (int)Key.A + ""","Text":""" + (int)Key.F + "}}");
        return DesktopPreferences.Load();
    }

    private static void CleanupNoticeSurvives()
    {
        var preferences = WithCleanups();
        SettingsWindow.ResetSession();
        var window = SettingsTests.Open(preferences, store: true, show: true);
        Check.That(window.SelectedSection == SettingsSection.General && window.CleanupPending && window.CleanupHintShown && window.CleanupNotice is null,
            "Cleanup notice: General opens with a short note that points to the shortcuts, not with the details");
        window.Close();
        Check.That(preferences.ToolKeyCleanups.Count == 2 && DesktopPreferences.Load().ToolKeyCleanups.Count == 2,
            "Cleanup notice: closing the window on General keeps the notice, in memory and in the file");

        window = SettingsTests.Open(preferences, store: true, show: true);
        Check.That(window.CleanupPending, "Cleanup notice: so the next window still has it");
        window.Search("theme");
        Check.That(window.CleanupHintShown && window.CleanupPending, "Cleanup notice: a search that finds no shortcut shows the short note and clears nothing");
        window.Search("");
        window.Close();

        window = SettingsTests.Open(preferences, store: true);
        window.SelectSection(SettingsSection.Shortcuts);
        Check.That(window.CleanupNotice is not null && window.CleanupPending && preferences.ToolKeyCleanups.Count == 2,
            "Cleanup notice: a window that is not open yet has shown nothing to anybody, so nothing is cleared");
        window.Close();

        SettingsWindow.ResetSession();
        window = SettingsTests.Open(preferences, store: true, show: true);
        Check.That(window.CleanupHintShown, "Cleanup notice: setup - a window on General");
        window.Search("shortcut");
        Check.That(window.CleanupNotice is not null && !window.CleanupPending && preferences.ToolKeyCleanups.Count == 0 && DesktopPreferences.Load().ToolKeyCleanups.Count == 0,
            "Cleanup notice: a search result with shortcut rows shows the details, and that clears them");
        window.Close();

        preferences = WithCleanups();
        SettingsWindow.ResetSession();
        window = SettingsTests.Open(preferences, store: true, show: true);
        window.GetLogicalDescendants().OfType<Button>().First(button => button.Content as string == "Show details")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check.That(window.SelectedSection == SettingsSection.Shortcuts && window.CleanupNotice is not null && !window.CleanupPending,
            "Cleanup notice: the note's button goes to the shortcuts, where the details are shown and cleared");
        window.Close();
        File.Delete(ShellTests.SettingsFile);
    }

    // A change the editor refuses is undone by the window, even if the editor leaves the preferences as they are now.
    private static void CommitIsUndone()
    {
        File.Delete(ShellTests.SettingsFile);
        var preferences = new DesktopPreferences { StartInTray = false, RunAtLogin = false };
        preferences.Save();
        var window = SettingsTests.Open(preferences, host: new SettingsHost { Apply = change => change == SettingsChange.StartInTray ? "Nope." : null },
            store: true);
        SettingsTests.Toggle(window, "startInTray").IsChecked = true;
        Check.That(!preferences.StartInTray && SettingsTests.Toggle(window, "startInTray").IsChecked == false && window.Row("startInTray").Message == "Nope.",
            "Commit: a refused change is undone by the window, the switch goes back and the row says why");
        Check.That(!DesktopPreferences.Load().StartInTray, "Commit: and the file never holds the refused value");
        window.Close();

        var list = new DesktopPreferences();
        window = SettingsTests.Open(list, host: new SettingsHost { Apply = change => change == SettingsChange.ToolKeys ? "No." : null });
        window.SelectSection(SettingsSection.Shortcuts);
        window.Recorder("tool.Rectangle").Start();
        window.Recorder("tool.Rectangle").HandleKey(Key.Q, KeyModifiers.None);
        Check.That(list.ToolKeys[EditorTool.Rectangle] == Key.R && window.Recorder("tool.Rectangle").DisplayText == "R" && window.Row("tool.Rectangle").Message == "No.",
            "Commit: a refused shortcut change goes back too");
        window.Close();
        File.Delete(ShellTests.SettingsFile);
    }

    private static string? Try(SettingsWindow window, string id, Key key, KeyModifiers modifiers)
    {
        var recorder = window.Recorder(id);
        recorder.Start();
        recorder.HandleKey(key, modifiers);
        return window.Row(id).MessageKind == SettingsMessageKind.Error ? window.Row(id).Message : null;
    }

    private static void CaptureRules()
    {
        var preferences = new DesktopPreferences();
        var window = SettingsTests.Open(preferences);
        window.SelectSection(SettingsSection.Shortcuts);
        const string needs = "Letters, numbers and F1–F12 need Ctrl, Alt or Win";
        foreach (var (key, modifiers, text) in new (Key, KeyModifiers, string)[]
        {
            (Key.C, KeyModifiers.Shift, "Shift+letter"), (Key.D5, KeyModifiers.Shift, "Shift+digit"), (Key.F1, KeyModifiers.None, "F1 alone"),
            (Key.F12, KeyModifiers.Shift, "Shift+F12"), (Key.Home, KeyModifiers.None, "Home alone"), (Key.G, KeyModifiers.None, "letter alone"),
            (Key.D1, KeyModifiers.None, "digit alone")
        })
            Check.That(Try(window, "capture.Gif", key, modifiers) is { } message && message.StartsWith(needs), $"Capture rules: {text} is refused");
        Check.That(preferences.CaptureKeys[CaptureMode.Gif] == "Ctrl+Shift+G", "Capture rules: the old shortcut stays after every refusal");

        foreach (var (key, modifiers, expected) in new (Key, KeyModifiers, string)[]
        {
            (Key.F13, KeyModifiers.None, "F13"), (Key.F24, KeyModifiers.Shift, "Shift+F24"), (Key.PrintScreen, KeyModifiers.Shift, "Shift+PrintScreen"),
            (Key.C, KeyModifiers.Alt, "Alt+C"), (Key.D7, KeyModifiers.Control, "Ctrl+D7"), (Key.F9, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+F9"),
            (Key.Home, KeyModifiers.Control, "Ctrl+Home"), (Key.S, KeyModifiers.Control | KeyModifiers.Alt, "Ctrl+Alt+S"),
            (Key.C, KeyModifiers.Meta, "Cmd+C"), (Key.Insert, KeyModifiers.Alt, "Alt+Insert")
        })
        {
            window.Recorder("capture.Gif").Start();
            window.Recorder("capture.Gif").HandleKey(key, modifiers);
            Check.That(window.Row("capture.Gif").MessageKind is SettingsMessageKind.None or SettingsMessageKind.Warning && preferences.CaptureKeys[CaptureMode.Gif] == expected,
                $"Capture rules: {expected} is accepted");
        }

        foreach (var (key, modifiers, text) in new (Key, KeyModifiers, string)[]
        {
            (Key.C, KeyModifiers.Control, "Ctrl+C"), (Key.V, KeyModifiers.Control, "Ctrl+V"), (Key.S, KeyModifiers.Control, "Ctrl+S"),
            (Key.Z, KeyModifiers.Control, "Ctrl+Z"), (Key.Y, KeyModifiers.Control, "Ctrl+Y"), (Key.O, KeyModifiers.Control, "Ctrl+O"),
            (Key.A, KeyModifiers.Control, "Ctrl+A"), (Key.S, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+S"),
            (Key.Z, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+Z")
        })
        {
            var before = preferences.CaptureKeys[CaptureMode.Gif];
            Check.That(Try(window, "capture.Gif", key, modifiers) is { } message && message.Contains("is used inside the editor") && message.StartsWith(text) &&
                preferences.CaptureKeys[CaptureMode.Gif] == before, $"Capture rules: {text} belongs to the editor and is refused");
        }
        window.Close();

        // The same check for the other systems: the command key takes the place of Ctrl, and the sentences say ⌘.
        var gesture = (Key key, KeyModifiers modifiers) => new KeyGesture(key, modifiers);
        Check.That(WindowsCaptureShortcuts.Check(gesture(Key.C, KeyModifiers.Meta), SettingsTests.Mac) == WindowsCaptureShortcuts.Problem.EditorKey &&
            WindowsCaptureShortcuts.Check(gesture(Key.S, KeyModifiers.Meta | KeyModifiers.Shift), SettingsTests.Mac) == WindowsCaptureShortcuts.Problem.EditorKey &&
            WindowsCaptureShortcuts.Check(gesture(Key.C, KeyModifiers.Control), SettingsTests.Mac) == WindowsCaptureShortcuts.Problem.None &&
            WindowsCaptureShortcuts.Check(gesture(Key.C, KeyModifiers.Meta), SettingsTests.Windows) == WindowsCaptureShortcuts.Problem.None &&
            WindowsCaptureShortcuts.Check(gesture(Key.C, KeyModifiers.Control), SettingsTests.Windows) == WindowsCaptureShortcuts.Problem.EditorKey,
            "Capture rules: ⌘ is the editor's key on macOS, Ctrl on the other systems");
        Check.That(WindowsCaptureShortcuts.Check(gesture(Key.C, KeyModifiers.Shift), SettingsTests.Mac) == WindowsCaptureShortcuts.Problem.NeedsModifier &&
            WindowsCaptureShortcuts.Check(gesture(Key.PrintScreen, KeyModifiers.None), SettingsTests.Mac) == WindowsCaptureShortcuts.Problem.None,
            "Capture rules: the modifier rule is the same on macOS");
        var mac = SettingsTests.Open(platform: SettingsTests.Mac);
        Check.That(Try(mac, "capture.Region", Key.C, KeyModifiers.Shift) is { } text2 && text2.Contains("⌘, ⌥ or ⌃") && !text2.Contains("Win"),
            "Capture rules (macOS): the sentence names ⌘, ⌥ and ⌃");
        mac.SelectSection(SettingsSection.Shortcuts);
        Check.That(Try(mac, "tool.Blur", Key.U, KeyModifiers.Meta) is { } text3 && text3.Contains("⌘") && !text3.Contains("Ctrl"),
            "Tool keys (macOS): the sentence names ⌘ instead of Ctrl");
        mac.Close();

        Check.That(WindowsCaptureShortcuts.TryParse("F5", out _, out _) && WindowsCaptureShortcuts.TryParse("Ctrl+C", out _, out _),
            "Capture rules: registering stays lenient, so shortcuts stored earlier keep working");
    }

    // Keys stored before the rules: they keep working, the row points the problem out.
    private static void StoredViolations()
    {
        var preferences = new DesktopPreferences();
        preferences.CaptureKeys[CaptureMode.Gif] = "F5";
        preferences.CaptureKeys[CaptureMode.Scrolling] = "Ctrl+C";
        preferences.CaptureKeys[CaptureMode.Window] = "Shift+X";
        var window = SettingsTests.Open(preferences);
        window.SelectSection(SettingsSection.Shortcuts);
        Check.That(window.Row("capture.Gif").MessageKind == SettingsMessageKind.Warning && window.Row("capture.Gif").Message!.Contains("without Ctrl, Alt or Win") &&
            window.Row("capture.Window").MessageKind == SettingsMessageKind.Warning,
            "Stored keys: a shortcut that needs a modifier is flagged with a warning");
        Check.That(window.Row("capture.Scrolling").MessageKind == SettingsMessageKind.Warning && window.Row("capture.Scrolling").Message!.Contains("takes over a key the editor uses"),
            "Stored keys: a shortcut on an editor key is flagged with a warning");
        Check.That(window.Row("capture.Region").MessageKind == SettingsMessageKind.None && window.Row("capture.Desktop").MessageKind == SettingsMessageKind.None &&
            window.Row("capture.LastSilent").MessageKind == SettingsMessageKind.None, "Stored keys: the defaults get no warning");
        Check.That(preferences.CaptureKeys[CaptureMode.Gif] == "F5" && preferences.CaptureKeys[CaptureMode.Scrolling] == "Ctrl+C" && window.Recorder("capture.Gif").Value == "F5",
            "Stored keys: they stay as they are");
        window.Recorder("capture.Gif").Start();
        window.Recorder("capture.Gif").HandleKey(Key.F9, KeyModifiers.Control);
        Check.That(window.Row("capture.Gif").MessageKind == SettingsMessageKind.None && window.Row("capture.Scrolling").MessageKind == SettingsMessageKind.Warning,
            "Stored keys: a good shortcut removes the warning of its row only");
        window.Close();

        var unavailable = new List<string> { "F5" };
        window = SettingsTests.Open(preferences, host: new SettingsHost { UnavailableShortcuts = () => unavailable });
        Check.That(window.Row("capture.Window").Message!.Contains("without Ctrl, Alt or Win") && window.Row("capture.Scrolling").MessageKind == SettingsMessageKind.Warning,
            "Stored keys: the rule warnings also show next to the registration warnings");
        window.Close();
    }

    // Only a global shortcut recording pauses the global shortcuts.
    private static void RecordingScope()
    {
        var events = new List<bool>();
        var window = SettingsTests.Open(host: new SettingsHost { RecordingShortcut = events.Add });
        window.SelectSection(SettingsSection.Shortcuts);
        window.Recorder("tool.Rectangle").Start();
        window.Recorder("tool.Rectangle").HandleKey(Key.Q, KeyModifiers.None);
        window.Recorder("tool.Blur").Start();
        window.Recorder("tool.Blur").Cancel();
        Check.That(events.Count == 0, "Recording scope: recording an editor key leaves the global shortcuts alone");
        window.Recorder("capture.Desktop").Start();
        Check.That(events.SequenceEqual([true]), "Recording scope: recording a global shortcut pauses them");
        window.Recorder("capture.Desktop").Cancel();
        Check.That(events.SequenceEqual([true, false]), "Recording scope: and ending it resumes them");
        window.Close();
    }

    private static void RecordingLifecycle()
    {
        SettingsWindow.ResetSession();
        var events = new List<bool>();
        var window = SettingsTests.Open(host: new SettingsHost { RecordingShortcut = events.Add }, show: true);
        window.SelectSection(SettingsSection.Shortcuts);
        var recorder = window.Recorder("capture.Window");
        recorder.Start();
        window.CancelRecording();
        Check.That(!recorder.IsRecording && events.SequenceEqual([true, false]) && window.Row("capture.Window").MessageKind == SettingsMessageKind.None,
            "Recording lifecycle: losing the focus to another window ends the recording without a result and resumes the shortcuts");
        window.CancelRecording();
        Check.That(events.Count == 2, "Recording lifecycle: nothing more happens when no recording is under way");

        events.Clear();
        recorder.Start();
        var tool = window.Recorder("tool.Line");
        tool.Start();
        Check.That(!recorder.IsRecording && tool.IsRecording && events.SequenceEqual([true, false]),
            "Recording lifecycle: starting another recording ends the first one and resumes the shortcuts");
        window.CancelRecording();

        events.Clear();
        recorder.Start();
        Check.That(events.SequenceEqual([true]), "Recording lifecycle: setup - a recording of a global shortcut");
        window.Close();
        Check.That(!recorder.IsRecording && events.SequenceEqual([true, false]), "Recording lifecycle: closing the window mid-recording resumes the shortcuts, once");

        window = SettingsTests.Open(host: new SettingsHost { RecordingShortcut = events.Add });
        events.Clear();
        window.SelectSection(SettingsSection.Shortcuts);
        window.Recorder("capture.Gif").Start();
        window.Recorder("capture.Gif").HandleKey(Key.F9, KeyModifiers.Control);
        Check.That(events.SequenceEqual([true, false]), "Recording lifecycle: a finished recording resumes the shortcuts once");
        window.Close();
    }

    // The new shortcut is applied while the shortcuts are still paused, so they are registered once after the change.
    private static void RecorderOrder()
    {
        var recorder = new ShortcutRecorder(SettingsTests.Windows);
        var log = new List<string>();
        recorder.Recorded += value => log.Add("recorded " + value);
        recorder.RecordingChanged += on => log.Add(on ? "start" : "end");
        recorder.Start();
        recorder.HandleKey(Key.F9, KeyModifiers.Control);
        Check.That(log.SequenceEqual(["start", "recorded Ctrl+F9", "end"]), "Recorder order: the result is reported before the recording ends");
        log.Clear();
        recorder.Start();
        recorder.HandleKey(Key.Escape, KeyModifiers.None);
        Check.That(log.SequenceEqual(["start", "end"]), "Recorder order: a cancelled recording only ends");

        var steps = new List<string>();
        var window = SettingsTests.Open(host: new SettingsHost
        {
            Apply = change =>
            {
                steps.Add("apply " + change);
                return null;
            },
            RecordingShortcut = on => steps.Add(on ? "pause" : "resume")
        });
        window.SelectSection(SettingsSection.Shortcuts);
        window.Recorder("capture.Gif").Start();
        window.Recorder("capture.Gif").HandleKey(Key.F9, KeyModifiers.Control);
        Check.That(steps.SequenceEqual(["pause", "apply CaptureKeys", "resume"]), "Recorder order: the change is applied between pause and resume, so the shortcuts are registered once");
        window.Close();
    }

    // The folder is looked at on a worker thread; the answer is applied once the dispatcher has been pumped.
    private static void Settle(SettingsWindow window) =>
        Check.That(ShellTests.WaitUntil(() => !window.CheckingFolder), "Save folder: the check of the disk finishes");

    private static void SaveFolder()
    {
        File.Delete(ShellTests.SettingsFile);
        using var clock = new FakeClock();
        var saves = 0;
        var preferences = new DesktopPreferences { SaveDirectory = "" };
        var window = SettingsTests.Open(preferences, show: true);
        window.Saver = _ => saves++;
        window.SelectSection(SettingsSection.Save);
        var row = window.Row("saveFolder");
        var existing = Path.Combine(Path.GetTempPath(), "snipit-folder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(existing);
        try
        {
            window.SaveFolderBox.Text = existing[..^3];
            window.SaveFolderBox.Text = existing[..^1];
            window.SaveFolderBox.Text = existing;
            Check.That(preferences.SaveDirectory == "" && saves == 0, "Save folder: typing stores nothing letter by letter");
            clock.Advance(0.5);
            Check.That(saves == 0, "Save folder: nor before the pause is over");
            clock.Advance(0.2);
            Settle(window);
            Check.That(preferences.SaveDirectory == existing && saves == 1 && row.MessageKind == SettingsMessageKind.None,
                "Save folder: a pause in typing stores the path once");

            var other = Path.Combine(existing, "a");
            Directory.CreateDirectory(other);
            window.SaveFolderBox.Focus();
            window.SaveFolderBox.Text = other;
            window.SearchBox.Focus();
            Settle(window);
            Check.That(preferences.SaveDirectory == other && saves == 2, "Save folder: leaving the box stores the path at once");
            clock.Advance(1);
            Check.That(saves == 2, "Save folder: and the waiting timer does not store it again");

            var missing = Path.Combine(existing, "later", "shots");
            window.SaveFolderBox.Text = missing;
            window.CommitPending();
            Settle(window);
            Check.That(preferences.SaveDirectory == missing && row.MessageKind == SettingsMessageKind.Info && row.Message == "This folder does not exist yet. It is created when a capture is saved.",
                "Save folder: a folder that does not exist yet is stored with a note that it is created when saving");
            window.SaveFolderBox.Text = existing;
            window.CommitPending();
            Settle(window);
            Check.That(preferences.SaveDirectory == existing && row.MessageKind == SettingsMessageKind.None, "Save folder: an existing folder clears the note");

            var before = saves;
            foreach (var (text, label) in new[] { ("pictures", "a relative path"), ("shots\\here", "a relative path with a separator") })
            {
                window.SaveFolderBox.Text = text;
                window.CommitPending();
            Settle(window);
                Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message == "Enter the full path of a folder." && preferences.SaveDirectory == existing,
                    $"Save folder: {label} is refused and the old folder stays");
            }
            if (OperatingSystem.IsWindows())
            {
                window.SaveFolderBox.Text = Path.Combine(existing, "a?b");
                window.CommitPending();
            Settle(window);
                Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message!.StartsWith("This path contains characters") && preferences.SaveDirectory == existing,
                    "Save folder: a character that no folder name may have is refused");
                window.SaveFolderBox.Text = existing + "\\x:y";
                window.CommitPending();
            Settle(window);
                Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message!.StartsWith("This path contains characters"), "Save folder: so is a colon after the drive");
                var drive = "DEFGHIJKLMNOPQRSTUVWXYZ".FirstOrDefault(letter => !Directory.Exists(letter + ":\\"));
                if (drive != default)
                {
                    window.SaveFolderBox.Text = drive + ":\\Shots";
                    window.CommitPending();
            Settle(window);
                    Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message == "The drive of this path does not exist." && preferences.SaveDirectory == existing,
                        "Save folder: a drive that does not exist is refused");
                }
            }
            var file = Path.Combine(existing, "file.txt");
            File.WriteAllText(file, "x");
            window.SaveFolderBox.Text = file;
            window.CommitPending();
            Settle(window);
            Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message == "This path is a file, not a folder." && preferences.SaveDirectory == existing,
                "Save folder: a path that is a file is refused");
            Check.That(saves == before, "Save folder: a refused path writes nothing");
            window.SaveFolderBox.Text = other;
            window.CommitPending();
            Settle(window);
            Check.That(row.MessageKind == SettingsMessageKind.None && preferences.SaveDirectory == other, "Save folder: a good path after a refusal clears the error");
            window.SaveFolderBox.Text = "  ";
            window.CommitPending();
            Settle(window);
            Check.That(preferences.SaveDirectory == "" && row.MessageKind == SettingsMessageKind.None, "Save folder: an empty box means the default folder");

            window.SaveFolderBox.Text = existing;
            Check.That(preferences.SaveDirectory == "", "Save folder: setup - a path still being typed");
            window.Close();
            window = SettingsTests.Open(preferences, show: true);
            window.Saver = _ => { };
            window.SaveFolderBox.Text = other;
            window.Close();
            Check.That(preferences.SaveDirectory == other, "Save folder: closing the window stores a path that was still waiting");
        }
        finally
        {
            try { Directory.Delete(existing, recursive: true); }
            catch (IOException) { }
        }
    }

    private static void SheetWithoutCaptureShortcuts()
    {
        var preferences = new DesktopPreferences();
        foreach (var mode in preferences.CaptureKeys.Keys.ToArray())
            preferences.CaptureKeys[mode] = "";
        var groups = ShortcutCatalog.Build(preferences, SettingsTests.Windows);
        Check.That(groups.Select(group => group.Title).SequenceEqual(["Tools", "Edit", "Recent captures", "Save and open"]),
            "Shortcut list: with every global capture shortcut off, the Capture group is left out");
        var sheet = new ShortcutCheatSheet(preferences, SettingsTests.Windows);
        Check.That(sheet.Groups.Count == 4 && sheet.Groups.All(group => group.Entries.Count > 0), "Shortcut list: the window shows only groups with entries");
        sheet.Close();
        Check.That(ShortcutCatalog.Build(new DesktopPreferences(), SettingsTests.Windows).Any(group => group.Title == "Capture"),
            "Shortcut list: with capture shortcuts set the group is there");
        preferences.CaptureKeys[CaptureMode.Gif] = "Ctrl+F9";
        Check.That(ShortcutCatalog.Build(preferences, SettingsTests.Windows).Single(group => group.Title == "Capture").Entries.Count == 1,
            "Shortcut list: one capture shortcut brings the group back with that one");
        Check.That(ShortcutCatalog.Build(preferences, SettingsTests.Mac).Any(group => group.Title == "Capture"), "Shortcut list (macOS): the in-window capture shortcut keeps the group");
    }
}
