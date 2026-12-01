using Avalonia.Headless;
using Avalonia.Input;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Key recording: the recorder control on its own, then the rows of the settings window that use it.
internal static class ShortcutRecorderTests
{
    internal static void Run()
    {
        Notation();
        Steps();
        Recorder();
        RealKeys();
        ToolKeyRules();
        CaptureKeyRules();
        GlobalRegistration();
        NotWindows();
    }

    private static void Notation()
    {
        foreach (var (key, modifiers, text) in new (Key, KeyModifiers, string)[]
        {
            (Key.C, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+C"), (Key.PrintScreen, KeyModifiers.Alt, "Alt+PrintScreen"),
            (Key.PrintScreen, KeyModifiers.None, "PrintScreen"), (Key.F9, KeyModifiers.Control | KeyModifiers.Alt, "Ctrl+Alt+F9"),
            (Key.D1, KeyModifiers.Control, "Ctrl+D1"), (Key.R, KeyModifiers.None, "R")
        })
        {
            var binding = ShortcutBinding.Canonical(key, modifiers);
            Check.Equal(text, binding, $"Key notation: {text} is written the way the settings file stores it");
            if (modifiers != KeyModifiers.None || key == Key.PrintScreen)
                Check.That(WindowsCaptureShortcuts.TryParse(binding, out var gesture, out var code) && gesture!.Key == key && gesture.KeyModifiers == modifiers && code != 0,
                    $"Key notation: {text} reads back as the same global shortcut");
        }
        var meta = ShortcutBinding.Canonical(Key.S, KeyModifiers.Meta | KeyModifiers.Shift);
        Check.That(WindowsCaptureShortcuts.TryParse(meta, out var parsed, out _) && parsed!.KeyModifiers == (KeyModifiers.Meta | KeyModifiers.Shift),
            "Key notation: a combination with the Meta key survives the round trip");

        Check.Equal("⌃⇧C", ShortcutBinding.Format("Ctrl+Shift+C", SettingsTests.Mac), "macOS notation: Ctrl and Shift are drawn as ⌃ and ⇧");
        Check.Equal("⌥PrintScreen", ShortcutBinding.Format("Alt+PrintScreen", SettingsTests.Mac), "macOS notation: Alt is ⌥");
        Check.Equal("⌘⇧S", ShortcutBinding.Format(meta, SettingsTests.Mac), "macOS notation: the command key is ⌘ and comes before ⇧, as in the rest of the app");
        Check.Equal("⌃⌥⌘⇧K", ShortcutBinding.Format("Ctrl+Alt+Shift+Cmd+K", SettingsTests.Mac), "macOS notation: all four in one fixed order");
        Check.Equal("R", ShortcutBinding.Format("R", SettingsTests.Mac), "macOS notation: a plain letter stays a letter");
        Check.Equal("Ctrl+Shift+C", ShortcutBinding.Format("Ctrl+Shift+C", SettingsTests.Windows), "Windows notation: spelled out");
        Check.Equal("Shift+Win+S", ShortcutBinding.Format(meta, SettingsTests.Windows), "Windows notation: Meta is the Windows key");
        Check.Equal("Shift+Super+S", ShortcutBinding.Format(meta, SettingsTests.Linux), "Linux notation: Meta is Super");
        Check.Equal("Ctrl+1", ShortcutBinding.Format("Ctrl+D1", SettingsTests.Windows), "Notation: digits read 1, not D1");
        Check.Equal("", ShortcutBinding.Format("  ", SettingsTests.Windows), "Notation: an empty binding has no text");
        Check.Equal("⌘S", ShortcutBinding.Command(SettingsTests.Mac, "S"), "Notation: the command shortcut on macOS");
        Check.Equal("Ctrl+Shift+S", ShortcutBinding.Command(SettingsTests.Windows, "S", shift: true), "Notation: the command shortcut on Windows");
    }

    private static void Steps()
    {
        Check.That(ShortcutBinding.Step(Key.LeftCtrl, KeyModifiers.Control).Kind == RecordingStepKind.Waiting &&
            ShortcutBinding.Step(Key.RightShift, KeyModifiers.Shift).Kind == RecordingStepKind.Waiting &&
            ShortcutBinding.Step(Key.LWin, KeyModifiers.Meta).Kind == RecordingStepKind.Waiting &&
            ShortcutBinding.Step(Key.RightAlt, KeyModifiers.Alt).Kind == RecordingStepKind.Waiting, "Recording steps: a modifier key on its own keeps waiting");
        Check.That(ShortcutBinding.Step(Key.Escape, KeyModifiers.None).Kind == RecordingStepKind.Cancel, "Recording steps: Esc cancels");
        Check.That(ShortcutBinding.Step(Key.Back, KeyModifiers.None).Kind == RecordingStepKind.Clear &&
            ShortcutBinding.Step(Key.Delete, KeyModifiers.None).Kind == RecordingStepKind.Clear, "Recording steps: Backspace and Delete clear the shortcut");
        var step = ShortcutBinding.Step(Key.Escape, KeyModifiers.Control);
        Check.That(step.Kind == RecordingStepKind.Candidate && step.Binding == "Ctrl+Escape", "Recording steps: Esc with a modifier is a combination, not a cancel");
        step = ShortcutBinding.Step(Key.Q, KeyModifiers.None);
        Check.That(step.Kind == RecordingStepKind.Candidate && step.Binding == "Q", "Recording steps: a plain key is a candidate");
    }

    private static void Recorder()
    {
        var recorder = new ShortcutRecorder(SettingsTests.Windows) { Value = "Ctrl+Shift+C" };
        var recorded = new List<string>();
        var states = new List<bool>();
        recorder.Recorded += recorded.Add;
        recorder.RecordingChanged += states.Add;
        Check.That(!recorder.IsRecording && recorder.DisplayText == "Ctrl+Shift+C" && !recorder.Classes.Contains("recording"), "Recorder: it shows the current value");
        Check.That(!recorder.HandleKey(Key.A, KeyModifiers.None) && recorded.Count == 0, "Recorder: keys are ignored while it is not recording");

        recorder.Start();
        Check.That(recorder.IsRecording && recorder.DisplayText == "Press a key…" && recorder.Classes.Contains("recording"), "Recorder: starting asks for a key");
        Check.That(recorder.HandleKey(Key.LeftCtrl, KeyModifiers.Control) && recorder.IsRecording && recorder.DisplayText == "Ctrl+…" && recorded.Count == 0,
            "Recorder: a modifier on its own keeps waiting and shows what is held");
        recorder.HandleKey(Key.LeftShift, KeyModifiers.Control | KeyModifiers.Shift);
        Check.That(recorder.IsRecording && recorder.DisplayText == "Ctrl+Shift+…", "Recorder: more modifiers are added to the hint");
        recorder.HandleKey(Key.LeftShift, KeyModifiers.None);
        Check.That(recorder.IsRecording && recorder.DisplayText == "Press a key…", "Recorder: letting go of the modifiers returns to the plain hint");
        recorder.HandleKey(Key.K, KeyModifiers.Control | KeyModifiers.Alt);
        Check.That(!recorder.IsRecording && recorded.SequenceEqual(["Ctrl+Alt+K"]) && states.SequenceEqual([true, false]),
            "Recorder: the first real key ends the recording and reports the combination");
        Check.That(recorder.DisplayText == "Ctrl+Shift+C", "Recorder: it keeps the old value until its owner accepts the new one");
        recorder.Value = "Ctrl+Alt+K";
        Check.That(recorder.DisplayText == "Ctrl+Alt+K", "Recorder: the owner sets the accepted value");

        recorder.Start();
        recorder.HandleKey(Key.Escape, KeyModifiers.None);
        Check.That(!recorder.IsRecording && recorded.Count == 1 && recorder.DisplayText == "Ctrl+Alt+K" && states.SequenceEqual([true, false, true, false]),
            "Recorder: Esc cancels and keeps the old value");
        recorder.Start();
        recorder.HandleKey(Key.Back, KeyModifiers.None);
        Check.That(!recorder.IsRecording && recorded.SequenceEqual(["Ctrl+Alt+K", ""]), "Recorder: Backspace reports an empty shortcut");
        recorder.Value = "";
        Check.That(recorder.DisplayText == "Not set" && recorder.Classes.Contains("empty"), "Recorder: no shortcut reads Not set");
        recorder.Start();
        recorder.HandleKey(Key.Delete, KeyModifiers.None);
        Check.That(recorded.Count == 3 && recorded[2] == "", "Recorder: Delete clears too");
        recorder.Start();
        recorder.Start();
        Check.That(states.Count(state => state) == 5, "Recorder: starting twice does not report twice");
        recorder.Cancel();
        recorder.Cancel();
        Check.That(!recorder.IsRecording && states.Count(state => !state) == 5, "Recorder: cancelling twice does not report twice");

        var mac = new ShortcutRecorder(SettingsTests.Mac) { Value = "Ctrl+Shift+C" };
        Check.That(mac.DisplayText == "⌃⇧C", "Recorder (macOS): the value is drawn with the macOS symbols");
        mac.Start();
        mac.HandleKey(Key.LWin, KeyModifiers.Meta | KeyModifiers.Shift);
        Check.That(mac.DisplayText == "⌘⇧…", "Recorder (macOS): so is the hint while recording");
    }

    private static SettingsWindow ShortcutWindow(DesktopPreferences? preferences = null, ShellPlatform? platform = null, SettingsHost? host = null,
        bool store = false, bool show = false)
    {
        var window = SettingsTests.Open(preferences, platform, host, store, show);
        window.SelectSection(SettingsSection.Shortcuts);
        return window;
    }

    private static void RealKeys()
    {
        File.Delete(ShellTests.SettingsFile);
        var preferences = new DesktopPreferences();
        var window = ShortcutWindow(preferences, show: true);
        var recorder = window.Recorder("tool.Rectangle");
        recorder.Start();
        Check.That(recorder.IsRecording && recorder.IsFocused, "Recording keys: starting a recording moves the focus to the recorder");
        window.KeyPress(Key.Q, RawInputModifiers.None, PhysicalKey.None, "q");
        Check.That(!recorder.IsRecording && preferences.ToolKeys[EditorTool.Rectangle] == Key.Q && recorder.DisplayText == "Q" && recorder.Value == "Q",
            "Recording keys: a key press from the keyboard is recorded and stored");

        recorder.Start();
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
        Check.That(!recorder.IsRecording && window.IsVisible && preferences.ToolKeys[EditorTool.Rectangle] == Key.Q, "Recording keys: Esc cancels the recording and does not close the window");
        recorder.Start();
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.None, null);
        Check.That(preferences.ToolKeys[EditorTool.Rectangle] == Key.None && recorder.DisplayText == "Not set", "Recording keys: Backspace removes the shortcut");

        var global = window.Recorder("capture.Region");
        global.Start();
        window.KeyPress(Key.F7, RawInputModifiers.Control | RawInputModifiers.Alt, PhysicalKey.None, null);
        Check.That(preferences.CaptureKeys[CaptureMode.Region] == "Ctrl+Alt+F7" && global.DisplayText == "Ctrl+Alt+F7", "Recording keys: a global shortcut with modifiers is recorded");
        global.Start();
        window.KeyPress(Key.LeftCtrl, RawInputModifiers.Control, PhysicalKey.None, null);
        Check.That(global.IsRecording && preferences.CaptureKeys[CaptureMode.Region] == "Ctrl+Alt+F7", "Recording keys: pressing only Ctrl keeps waiting");
        window.KeyPress(Key.PrintScreen, RawInputModifiers.None, PhysicalKey.None, null);
        Check.That(window.Row("capture.Region").MessageKind == SettingsMessageKind.Error, "Recording keys: PrintScreen is taken by the full screen shortcut, so it is refused");
        recorder = window.Recorder("capture.Scrolling");
        recorder.Start();
        window.KeyPress(Key.PrintScreen, RawInputModifiers.Shift, PhysicalKey.None, null);
        Check.That(preferences.CaptureKeys[CaptureMode.Scrolling] == "Shift+PrintScreen", "Recording keys: Shift+PrintScreen is a global shortcut of its own");
        window.Close();
    }

    private static void ToolKeyRules()
    {
        File.Delete(ShellTests.SettingsFile);
        var preferences = new DesktopPreferences();
        var window = ShortcutWindow(preferences, store: true);
        var recorder = window.Recorder("tool.Rectangle");
        var row = window.Row("tool.Rectangle");

        recorder.Start();
        Check.That(row.MessageKind == SettingsMessageKind.Info && row.Message!.Contains("Esc cancels"), "Tool keys: while recording the row explains Esc and Backspace");
        recorder.HandleKey(Key.F, KeyModifiers.None);
        Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message!.StartsWith("F is reserved") && preferences.ToolKeys[EditorTool.Rectangle] == Key.R &&
            recorder.DisplayText == "R", "Tool keys: F is reserved for the film strip; the row says so and the old key stays");
        recorder.Start();
        recorder.HandleKey(Key.Q, KeyModifiers.Control);
        Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message!.StartsWith("Use a single letter") && preferences.ToolKeys[EditorTool.Rectangle] == Key.R,
            "Tool keys: a combination with Ctrl is refused");
        recorder.Start();
        recorder.HandleKey(Key.Q, KeyModifiers.Shift);
        Check.That(row.MessageKind == SettingsMessageKind.Error && preferences.ToolKeys[EditorTool.Rectangle] == Key.R, "Tool keys: Shift+letter is refused too");
        recorder.Start();
        recorder.HandleKey(Key.D5, KeyModifiers.None);
        Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message!.StartsWith("Use a single letter"), "Tool keys: a digit is refused");
        recorder.Start();
        recorder.HandleKey(Key.Space, KeyModifiers.None);
        Check.That(row.MessageKind == SettingsMessageKind.Error && preferences.ToolKeys[EditorTool.Rectangle] == Key.R, "Tool keys: a key that is no letter is refused");

        recorder.Start();
        recorder.HandleKey(Key.A, KeyModifiers.None);
        Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message == "A is already used by Arrow. Choose another key." &&
            preferences.ToolKeys[EditorTool.Rectangle] == Key.R && preferences.ToolKeys[EditorTool.Arrow] == Key.A,
            "Tool keys: a key that another tool uses is refused at once, naming that tool; nothing is stored");
        Check.That(DesktopPreferences.Load().ToolKeys[EditorTool.Rectangle] == Key.R, "Tool keys: the refused key never reaches the file");

        recorder.Start();
        recorder.HandleKey(Key.K, KeyModifiers.None);
        Check.That(row.MessageKind == SettingsMessageKind.None && preferences.ToolKeys[EditorTool.Rectangle] == Key.K && DesktopPreferences.Load().ToolKeys[EditorTool.Rectangle] == Key.K,
            "Tool keys: a free letter is accepted, the error goes away and the key is stored");
        Check.That(preferences.ToolKeys[EditorTool.Arrow] == Key.A && preferences.ToolKeys.Count == 12, "Tool keys: the other tools keep their keys");
        recorder.Start();
        recorder.HandleKey(Key.R, KeyModifiers.None);
        Check.That(row.MessageKind == SettingsMessageKind.None && preferences.ToolKeys[EditorTool.Rectangle] == Key.R, "Tool keys: the old key of the tool is free again, so it can be taken back");
        window.Recorder("tool.Arrow").Start();
        window.Recorder("tool.Arrow").HandleKey(Key.Back, KeyModifiers.None);
        recorder = window.Recorder("tool.Line");
        recorder.Start();
        recorder.HandleKey(Key.A, KeyModifiers.None);
        Check.That(preferences.ToolKeys[EditorTool.Arrow] == Key.None && preferences.ToolKeys[EditorTool.Line] == Key.A && DesktopPreferences.Load().ToolKeys[EditorTool.Line] == Key.A,
            "Tool keys: after clearing a tool its key can go to another one");

        // Whatever happens in the file, the stored keys are free of duplicates.
        var keys = preferences.ToolKeys.Values.Where(key => key != Key.None).ToArray();
        Check.That(keys.Distinct().Count() == keys.Length && !keys.Contains(Key.F), "Tool keys: the stored keys are unique and never F");
        window.Close();
        File.Delete(ShellTests.SettingsFile);
    }

    private static void CaptureKeyRules()
    {
        File.Delete(ShellTests.SettingsFile);
        var preferences = new DesktopPreferences();
        var window = ShortcutWindow(preferences, store: true);
        var recorder = window.Recorder("capture.Region");
        var row = window.Row("capture.Region");

        recorder.Start();
        recorder.HandleKey(Key.C, KeyModifiers.None);
        Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message!.StartsWith("Letters, numbers and F1–F12 need Ctrl, Alt or Win") && preferences.CaptureKeys[CaptureMode.Region] == "Ctrl+Shift+C",
            "Capture keys: a letter without a modifier cannot be a global shortcut");
        recorder.Start();
        recorder.HandleKey(Key.Space, KeyModifiers.Control);
        Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message!.StartsWith("That key cannot be used as a global shortcut") && preferences.CaptureKeys[CaptureMode.Region] == "Ctrl+Shift+C", "Capture keys: a key that cannot be registered is refused");
        recorder.Start();
        recorder.HandleKey(Key.PrintScreen, KeyModifiers.None);
        Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message == "PrintScreen is already used by Full screen. Choose another key." &&
            preferences.CaptureKeys[CaptureMode.Region] == "Ctrl+Shift+C", "Capture keys: a key another capture mode uses is refused at once, naming that mode");
        recorder.Start();
        recorder.HandleKey(Key.E, KeyModifiers.Shift | KeyModifiers.Control);
        Check.That(row.Message == "Ctrl+Shift+E is already used by Open last silent capture. Choose another key." && preferences.CaptureKeys[CaptureMode.Region] == "Ctrl+Shift+C",
            "Capture keys: the same combination written in another order is still the same shortcut");

        recorder.Start();
        recorder.HandleKey(Key.F8, KeyModifiers.Control | KeyModifiers.Shift);
        Check.That(row.MessageKind == SettingsMessageKind.None && preferences.CaptureKeys[CaptureMode.Region] == "Ctrl+Shift+F8" &&
            DesktopPreferences.Load().CaptureKeys[CaptureMode.Region] == "Ctrl+Shift+F8", "Capture keys: a free combination is accepted and stored");
        window.Recorder("capture.Desktop").Start();
        window.Recorder("capture.Desktop").HandleKey(Key.C, KeyModifiers.Control | KeyModifiers.Shift);
        Check.That(preferences.CaptureKeys[CaptureMode.Desktop] == "Ctrl+Shift+C", "Capture keys: the combination that Region gave up is free");
        window.Recorder("capture.Gif").Start();
        window.Recorder("capture.Gif").HandleKey(Key.Back, KeyModifiers.None);
        Check.That(preferences.CaptureKeys[CaptureMode.Gif] == "" && window.Recorder("capture.Gif").DisplayText == "Not set", "Capture keys: Backspace turns a global shortcut off");
        Check.That(preferences.CaptureKeys.Count == 6, "Capture keys: all six modes stay in the settings");
        window.Close();
        File.Delete(ShellTests.SettingsFile);
    }

    // Another app may already hold the combination. That is only known after registering, so the setting is stored and the row warns.
    private static void GlobalRegistration()
    {
        var unavailable = new List<string> { "Ctrl+Shift+C" };
        var preferences = new DesktopPreferences();
        File.Delete(ShellTests.SettingsFile);
        var window = ShortcutWindow(preferences, host: new SettingsHost { UnavailableShortcuts = () => unavailable }, store: true);
        var region = window.Row("capture.Region");
        Check.That(region.MessageKind == SettingsMessageKind.Warning && region.Message!.StartsWith("Another app already uses this shortcut") &&
            region.MessageBlock.Classes.Contains("errorText"), "Global shortcuts: a shortcut that could not be registered is flagged when the window opens");
        Check.That(window.Rows.Where(row => row.Id.StartsWith("capture.") && row.Id != "capture.Region").All(row => row.MessageKind == SettingsMessageKind.None),
            "Global shortcuts: the other rows have no warning");

        unavailable.Add("Ctrl+Alt+F6");
        window.Recorder("capture.Window").Start();
        window.Recorder("capture.Window").HandleKey(Key.F6, KeyModifiers.Control | KeyModifiers.Alt);
        Check.That(preferences.CaptureKeys[CaptureMode.Window] == "Ctrl+Alt+F6" && DesktopPreferences.Load().CaptureKeys[CaptureMode.Window] == "Ctrl+Alt+F6" &&
            window.Row("capture.Window").MessageKind == SettingsMessageKind.Warning, "Global shortcuts: a taken combination is still stored, and its row shows the warning");

        unavailable.Clear();
        window.Recorder("capture.Window").Start();
        window.Recorder("capture.Window").HandleKey(Key.F5, KeyModifiers.Control | KeyModifiers.Alt);
        Check.That(window.Rows.All(row => row.MessageKind != SettingsMessageKind.Warning), "Global shortcuts: a working combination clears the warnings, also on other rows");
        window.Close();
        File.Delete(ShellTests.SettingsFile);

        // The editor registers the shortcuts after a change and reports what failed.
        var asked = 0;
        window = ShortcutWindow(host: new SettingsHost { UnavailableShortcuts = () =>
        {
            asked++;
            return [];
        } });
        var before = asked;
        window.Recorder("capture.Gif").Start();
        window.Recorder("capture.Gif").HandleKey(Key.F4, KeyModifiers.Control);
        Check.That(asked > before, "Global shortcuts: after a change the settings ask the editor which shortcuts could not be registered");
        window.Close();
    }

    private static void NotWindows()
    {
        var preferences = new DesktopPreferences();
        var window = ShortcutWindow(preferences, SettingsTests.Mac);
        Check.That(!window.ShownRows.Any(row => row.Id.StartsWith("capture.")), "Shortcut rows (macOS): there are no global capture shortcuts to record");
        var recorder = window.Recorder("tool.Blur");
        Check.That(recorder.DisplayText == "B", "Shortcut rows (macOS): tool keys are plain letters");
        recorder.Start();
        recorder.HandleKey(Key.U, KeyModifiers.None);
        Check.That(preferences.ToolKeys[EditorTool.Blur] == Key.U, "Shortcut rows (macOS): tool keys are recorded the same way");
        recorder.Start();
        recorder.HandleKey(Key.U, KeyModifiers.Meta);
        Check.That(window.Row("tool.Blur").MessageKind == SettingsMessageKind.Error && window.Row("tool.Blur").Message!.StartsWith("Use a single letter"),
            "Shortcut rows (macOS): ⌘ with a letter is refused for a tool key");
        window.Close();
        File.Delete(ShellTests.SettingsFile);
    }
}
