using Avalonia.Controls;
using Avalonia.Input;

namespace SnipIt.Desktop;

internal enum RecordingStepKind { Waiting, Cancel, Clear, Candidate }

internal readonly record struct RecordingStep(RecordingStepKind Kind, string Binding = "");

// Turning key events into binding text ("Ctrl+Shift+C", "R") and into what a person reads on screen.
internal static class ShortcutBinding
{
    internal static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
        or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System or Key.None;

    // One key event while recording: wait for a real key, cancel, clear, or take the combination.
    internal static RecordingStep Step(Key key, KeyModifiers modifiers)
    {
        if (modifiers == KeyModifiers.None && key == Key.Escape)
            return new(RecordingStepKind.Cancel);
        if (modifiers == KeyModifiers.None && key is Key.Back or Key.Delete)
            return new(RecordingStepKind.Clear);
        if (IsModifierKey(key))
            return new(RecordingStepKind.Waiting);
        return new(RecordingStepKind.Candidate, Canonical(key, modifiers));
    }

    // The text that Avalonia parses back with KeyGesture.Parse, which is also what the global shortcut registration reads.
    internal static string Canonical(Key key, KeyModifiers modifiers) => new KeyGesture(key, modifiers).ToString();

    internal static string Format(string binding, ShellPlatform platform)
    {
        if (string.IsNullOrWhiteSpace(binding))
            return "";
        var parts = binding.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var modifiers = KeyModifiers.None;
        var key = "";
        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            var modifier = ModifierOf(part);
            if (modifier != KeyModifiers.None && index < parts.Length - 1)
                modifiers |= modifier;
            else
                key = part;
        }
        return Chord(platform, modifiers, KeyName(key));
    }

    // Key names as people write them on a keyboard.
    private static string KeyName(string key) => key switch
    {
        ['D', >= '0' and <= '9'] => key[1..],
        "Return" => "Enter",
        "Escape" => "Esc",
        _ => key
    };

    private static KeyModifiers ModifierOf(string text) => text.ToLowerInvariant() switch
    {
        "ctrl" or "control" => KeyModifiers.Control,
        "alt" or "option" => KeyModifiers.Alt,
        "shift" => KeyModifiers.Shift,
        "meta" or "cmd" or "command" or "win" or "super" => KeyModifiers.Meta,
        _ => KeyModifiers.None
    };

    // Windows and Linux spell the modifiers out; macOS uses ⌃⌥⌘⇧ glued to the key (⌘⇧ as in the rest of the app).
    internal static string Chord(ShellPlatform platform, KeyModifiers modifiers, string key)
    {
        if (platform.MacOS)
            return string.Concat(modifiers.HasFlag(KeyModifiers.Control) ? "⌃" : "", modifiers.HasFlag(KeyModifiers.Alt) ? "⌥" : "",
                modifiers.HasFlag(KeyModifiers.Meta) ? "⌘" : "", modifiers.HasFlag(KeyModifiers.Shift) ? "⇧" : "", key);
        var parts = new List<string>();
        if (modifiers.HasFlag(KeyModifiers.Control))
            parts.Add("Ctrl");
        if (modifiers.HasFlag(KeyModifiers.Alt))
            parts.Add("Alt");
        if (modifiers.HasFlag(KeyModifiers.Shift))
            parts.Add("Shift");
        if (modifiers.HasFlag(KeyModifiers.Meta))
            parts.Add(platform.Windows ? "Win" : "Super");
        parts.Add(key);
        return string.Join("+", parts);
    }

    // The primary shortcut key of the system (Ctrl, or ⌘ on macOS) plus an optional Shift.
    internal static string Command(ShellPlatform platform, string key, bool shift = false) =>
        Chord(platform, (platform.MacOS ? KeyModifiers.Meta : KeyModifiers.Control) | (shift ? KeyModifiers.Shift : KeyModifiers.None), key);
}

// A button that records the next key combination. It only reports what was pressed; the owner decides whether the value is
// acceptable and sets Value, so a refused combination leaves the old one on screen.
internal sealed class ShortcutRecorder : Button
{
    private readonly TextBlock label = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
    private readonly ShellPlatform platform;
    private string value = "";
    private string preview = "";

    internal bool IsRecording { get; private set; }
    internal event Action<string>? Recorded;
    internal event Action<bool>? RecordingChanged;

    internal ShortcutRecorder(ShellPlatform platform)
    {
        this.platform = platform;
        Classes.Add("recorder");
        Content = label;
        LostFocus += (_, _) => Cancel();
        Refresh();
    }

    protected override Type StyleKeyOverride => typeof(Button);

    internal string Value
    {
        get => value;
        set
        {
            this.value = value;
            Refresh();
        }
    }

    internal string DisplayText => label.Text ?? "";

    internal void Start()
    {
        if (IsRecording)
            return;
        IsRecording = true;
        preview = "";
        Refresh();
        Focus();
        RecordingChanged?.Invoke(true);
    }

    internal void Cancel()
    {
        if (!IsRecording)
            return;
        End();
    }

    private void End()
    {
        IsRecording = false;
        preview = "";
        Refresh();
        RecordingChanged?.Invoke(false);
    }

    // The result is reported before the end of the recording, so whoever paused the global shortcuts during the recording
    // registers the new set once, after the change, not once for the old set and once for the new one.
    private void Finish(string binding)
    {
        IsRecording = false;
        preview = "";
        Refresh();
        Recorded?.Invoke(binding);
        RecordingChanged?.Invoke(false);
    }

    // Returns true when the key was used up by the recording.
    internal bool HandleKey(Key key, KeyModifiers modifiers)
    {
        if (!IsRecording)
            return false;
        var step = ShortcutBinding.Step(key, modifiers);
        switch (step.Kind)
        {
            case RecordingStepKind.Waiting:
                preview = modifiers == KeyModifiers.None ? "" : ShortcutBinding.Chord(platform, modifiers, "…");
                Refresh();
                break;
            case RecordingStepKind.Cancel:
                Cancel();
                break;
            case RecordingStepKind.Clear:
                Finish("");
                break;
            default:
                Finish(step.Binding);
                break;
        }
        return true;
    }

    protected override void OnClick()
    {
        base.OnClick();
        if (IsRecording)
            Cancel();
        else
            Start();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!IsRecording)
        {
            base.OnKeyDown(e);
            return;
        }
        // Tab moves on to the next control, which ends the recording through the lost focus.
        if (e.Key != Key.Tab)
            e.Handled = HandleKey(e.Key, e.KeyModifiers);
    }

    // Windows only reports PrintScreen when the key is released.
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (IsRecording && e.Key == Key.PrintScreen)
            e.Handled = HandleKey(e.Key, e.KeyModifiers);
        else if (!IsRecording)
            base.OnKeyUp(e);
    }

    private void Refresh()
    {
        label.Text = IsRecording
            ? preview.Length > 0 ? preview : UiLanguage.Get("Press a key…")
            : value.Length == 0 ? UiLanguage.Get("Not set") : ShortcutBinding.Format(value, platform);
        Classes.Set("recording", IsRecording);
        Classes.Set("empty", !IsRecording && value.Length == 0);
    }
}
