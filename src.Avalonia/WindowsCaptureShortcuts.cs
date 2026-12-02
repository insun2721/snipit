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

    // Takes Esc away from every app until disposed, so it reaches SnipIt while another window has the keyboard
    // and that window does not act on it. Null when Windows refuses, for instance because another app holds Esc.
    internal static IDisposable? TakeEscape(Window owner, Action pressed)
    {
        if (owner.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } platform)
            return null;
        var taken = new EscapeKey(owner, platform.Handle, pressed);
        if (RegisterHotKey(platform.Handle, EscapeKey.Id, NoRepeat, 0x1B))
            return taken;
        taken.Dispose();
        return null;
    }

    private sealed class EscapeKey : IDisposable
    {
        internal const int Id = 9199;
        private readonly Window owner;
        private readonly nint handle;
        private readonly Action pressed;

        internal EscapeKey(Window owner, nint handle, Action pressed)
        {
            this.owner = owner;
            this.handle = handle;
            this.pressed = pressed;
            Win32Properties.AddWndProcHookCallback(owner, HandleMessage);
        }

        private nint HandleMessage(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
        {
            if (message == HotKeyMessage && wParam == Id)
            {
                handled = true;
                pressed();
            }
            return 0;
        }

        public void Dispose()
        {
            UnregisterHotKey(handle, Id);
            Win32Properties.RemoveWndProcHookCallback(owner, HandleMessage);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
