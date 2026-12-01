using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace SnipIt.Desktop;

internal sealed class WindowsCaptureShortcuts : IDisposable
{
    private const uint HotKeyMessage = 0x0312;
    private const uint NoRepeat = 0x4000;
    private readonly Window owner;
    private readonly nint handle;
    private readonly Action<CaptureMode> capture;
    private readonly Dictionary<int, CaptureMode> shortcuts = [];

    internal List<string> Unavailable { get; } = [];

    internal WindowsCaptureShortcuts(Window owner, nint handle, IReadOnlyDictionary<CaptureMode, string> bindings, Action<CaptureMode> capture)
    {
        this.owner = owner;
        this.handle = handle;
        this.capture = capture;
        Win32Properties.AddWndProcHookCallback(owner, HandleMessage);
        foreach (var (mode, binding) in bindings)
        {
            if (string.IsNullOrWhiteSpace(binding))
                continue;
            var id = 9100 + (int)mode;
            if (TryParse(binding, out var gesture, out var key) &&
                RegisterHotKey(handle, id, Modifiers(gesture!.KeyModifiers) | NoRepeat, key))
                shortcuts.Add(id, mode);
            else
                Unavailable.Add(binding);
        }
    }

    internal static bool TryParse(string binding, out KeyGesture? gesture, out uint key)
    {
        gesture = null;
        key = 0;
        try { gesture = KeyGesture.Parse(binding); }
        catch (ArgumentException) { return false; }
        catch (FormatException) { return false; }
        key = gesture.Key switch
        {
            >= Key.A and <= Key.Z => 0x41u + (uint)(gesture.Key - Key.A),
            >= Key.D0 and <= Key.D9 => 0x30u + (uint)(gesture.Key - Key.D0),
            >= Key.F1 and <= Key.F24 => 0x70u + (uint)(gesture.Key - Key.F1),
            Key.PrintScreen => 0x2Cu,
            Key.Insert => 0x2Du,
            Key.Home => 0x24u,
            Key.End => 0x23u,
            _ => 0u
        };
        return key != 0 && (gesture.Key == Key.PrintScreen || gesture.KeyModifiers != KeyModifiers.None ||
            gesture.Key is >= Key.F1 and <= Key.F24);
    }

    internal enum Problem { None, NeedsModifier, EditorKey, CommonKey }

    // What a new global shortcut may be. Letters, numbers and F1-F12 need Ctrl, Alt or the Windows key (Shift alone would
    // swallow capital letters in every app); alone only PrintScreen and F13-F24 are fine. The keys the editor uses itself
    // (copy, paste, save, undo, redo, open, select all, beautify) stay free so a capture shortcut never takes them away. One modifier
    // with a letter (Ctrl+X, Alt+F) or with Home, End or Insert is allowed but flagged: other apps use those combinations.
    internal static Problem Check(KeyGesture gesture, ShellPlatform platform)
    {
        var modifiers = gesture.KeyModifiers;
        var standalone = gesture.Key == Key.PrintScreen || gesture.Key is >= Key.F13 and <= Key.F24;
        if (!standalone && (modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == KeyModifiers.None)
            return Problem.NeedsModifier;
        var command = platform.MacOS ? KeyModifiers.Meta : KeyModifiers.Control;
        var reserved = gesture.Key switch
        {
            Key.C or Key.V or Key.O or Key.A or Key.B => modifiers == command,
            Key.S or Key.Z => modifiers == command || modifiers == (command | KeyModifiers.Shift),
            Key.Y => modifiers == command,
            _ => false
        };
        if (reserved)
            return Problem.EditorKey;
        var single = platform.MacOS ? modifiers == KeyModifiers.Meta : modifiers is KeyModifiers.Control or KeyModifiers.Alt;
        return single && gesture.Key is (>= Key.A and <= Key.Z) or Key.Home or Key.End or Key.Insert ? Problem.CommonKey : Problem.None;
    }

    private static uint Modifiers(KeyModifiers modifiers) =>
        (modifiers.HasFlag(KeyModifiers.Alt) ? 1u : 0u) |
        (modifiers.HasFlag(KeyModifiers.Control) ? 2u : 0u) |
        (modifiers.HasFlag(KeyModifiers.Shift) ? 4u : 0u) |
        (modifiers.HasFlag(KeyModifiers.Meta) ? 8u : 0u);

    private nint HandleMessage(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == HotKeyMessage && shortcuts.TryGetValue((int)wParam, out var mode))
        {
            handled = true;
            Dispatcher.UIThread.Post(() => capture(mode));
        }
        return 0;
    }

    public void Dispose()
    {
        foreach (var id in shortcuts.Keys)
            UnregisterHotKey(handle, id);
        shortcuts.Clear();
        Win32Properties.RemoveWndProcHookCallback(owner, HandleMessage);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
