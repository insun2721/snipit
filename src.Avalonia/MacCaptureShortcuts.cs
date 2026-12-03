using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Input;
using Avalonia.Threading;

namespace SnipIt.Desktop;

// Global capture shortcuts on macOS, registered with the system hot key service. It needs no extra permission and
// the shortcut works whichever app is in front. In a binding, Ctrl and Cmd both mean the Command key, so the
// default Ctrl+Shift+C is ⌘⇧C on a Mac.
internal sealed class MacCaptureShortcuts : IDisposable
{
    // The capture modes macOS offers: all of those on Windows.
    internal static readonly CaptureMode[] Modes =
        [CaptureMode.Region, CaptureMode.Desktop, CaptureMode.Window, CaptureMode.Gif, CaptureMode.Scrolling, CaptureMode.LastSilent];

    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const uint Signature = 0x536E4974; // 'SnIt'
    private const uint CommandKey = 0x0100, ShiftKey = 0x0200, OptionKey = 0x0800;
    private const uint EscapeId = 0xE5C, EscapeKeyCode = 0x35;
    private static readonly object Gate = new();
    private static EventHandlerProc? handler;
    private static IntPtr handlerRef;
    private static MacCaptureShortcuts? current;
    private static Action? escapePressed;

    private readonly Action<CaptureMode> capture;
    private readonly Dictionary<uint, CaptureMode> modes = [];
    private readonly List<IntPtr> registered = [];

    internal List<string> Unavailable { get; } = [];

    [SupportedOSPlatform("macos")]
    internal MacCaptureShortcuts(IReadOnlyDictionary<CaptureMode, string> bindings, Action<CaptureMode> capture)
    {
        this.capture = capture;
        lock (Gate)
        {
            InstallHandler();
            current = this;
        }
        uint id = 1;
        foreach (var mode in Modes)
        {
            // Windows-only keys such as PrintScreen do not exist on a Mac and count as not assigned.
            if (!bindings.TryGetValue(mode, out var binding) || !TryParse(binding, out var shortcut))
                continue;
            if (RegisterEventHotKey(shortcut.KeyCode, shortcut.Modifiers, new EventHotKeyID { Signature = Signature, Id = id },
                    GetApplicationEventTarget(), 0, out var reference) == 0)
            {
                registered.Add(reference);
                modes.Add(id++, mode);
            }
            else
                Unavailable.Add(Display(binding));
        }
    }

    internal readonly record struct Shortcut(Key Key, uint KeyCode, uint Modifiers, KeyModifiers Gesture);

    // Accepts a letter, digit or F-key with Command and/or Option (Shift may be added), written like Cmd+Shift+C.
    internal static bool TryParse(string binding, out Shortcut shortcut)
    {
        shortcut = default;
        var parts = binding.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return false;
        uint modifiers = 0;
        var gesture = KeyModifiers.None;
        foreach (var part in parts[..^1])
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control" or "cmd" or "command" or "meta" or "⌘":
                    modifiers |= CommandKey; gesture |= KeyModifiers.Meta; break;
                case "alt" or "option" or "opt" or "⌥":
                    modifiers |= OptionKey; gesture |= KeyModifiers.Alt; break;
                case "shift" or "⇧":
                    modifiers |= ShiftKey; gesture |= KeyModifiers.Shift; break;
                default:
                    return false;
            }
        }
        if (!Enum.TryParse<Key>(parts[^1], ignoreCase: true, out var key) || !KeyCodes.TryGetValue(key, out var code))
            return false;
        var functionKey = key is >= Key.F1 and <= Key.F12;
        if (!functionKey && (modifiers & (CommandKey | OptionKey)) == 0)
            return false;
        shortcut = new Shortcut(key, code, modifiers, gesture);
        return true;
    }

    // ⌘⇧C for Cmd+Shift+C; the binding itself when it is not a macOS shortcut.
    internal static string Display(string binding)
    {
        if (!TryParse(binding, out var shortcut))
            return binding;
        var keyName = shortcut.Key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(shortcut.Key - Key.D0)).ToString(),
            _ => shortcut.Key.ToString()
        };
        return ((shortcut.Modifiers & CommandKey) != 0 ? "⌘" : "") + ((shortcut.Modifiers & OptionKey) != 0 ? "⌥" : "") +
            ((shortcut.Modifiers & ShiftKey) != 0 ? "⇧" : "") + keyName;
    }

    // The menu shows the shortcut with the Command symbol.
    internal static KeyGesture? Gesture(string binding) =>
        TryParse(binding, out var shortcut) ? new KeyGesture(shortcut.Key, shortcut.Gesture) : null;

    // Esc on its own, whichever app is in front, while a scrolling capture or a point to start one is being chosen.
    [SupportedOSPlatform("macos")]
    internal static IDisposable? TakeEscape(Action pressed)
    {
        lock (Gate)
            InstallHandler();
        if (RegisterEventHotKey(EscapeKeyCode, 0, new EventHotKeyID { Signature = Signature, Id = EscapeId },
                GetApplicationEventTarget(), 0, out var reference) != 0)
            return null;
        lock (Gate)
            escapePressed = pressed;
        return new EscapeKey(reference, pressed);
    }

    private sealed class EscapeKey(IntPtr reference, Action pressed) : IDisposable
    {
        private bool disposed;

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            UnregisterEventHotKey(reference);
            lock (Gate)
            {
                if (escapePressed == pressed)
                    escapePressed = null;
            }
        }
    }

    [SupportedOSPlatform("macos")]
    private static void InstallHandler()
    {
        if (handler is not null)
            return;
        handler = OnHotKey;
        var types = new[] { new EventTypeSpec { EventClass = 0x6B657962 /* 'keyb' */, EventKind = 5 /* hot key pressed */ } };
        if (InstallEventHandler(GetApplicationEventTarget(), handler, (uint)types.Length, types, IntPtr.Zero, out handlerRef) != 0)
        {
            handler = null;
            throw new InvalidOperationException("Could not listen for global shortcuts.");
        }
    }

    private static int OnHotKey(IntPtr nextHandler, IntPtr theEvent, IntPtr userData)
    {
        const uint directObject = 0x2D2D2D2D; // '----'
        const uint hotKeyIdType = 0x686B6964;  // 'hkid'
        if (GetEventParameter(theEvent, directObject, hotKeyIdType, IntPtr.Zero, (nuint)Marshal.SizeOf<EventHotKeyID>(),
                IntPtr.Zero, out var id) != 0 || id.Signature != Signature)
            return -9874; // eventNotHandledErr
        if (id.Id == EscapeId)
        {
            Action? escape;
            lock (Gate)
                escape = escapePressed;
            if (escape is not null)
                Dispatcher.UIThread.Post(escape);
            return 0;
        }
        MacCaptureShortcuts? target;
        lock (Gate)
            target = current;
        if (target is not null && target.modes.TryGetValue(id.Id, out var mode))
            Dispatcher.UIThread.Post(() => target.capture(mode));
        return 0;
    }

    public void Dispose()
    {
        foreach (var reference in registered)
            UnregisterEventHotKey(reference);
        registered.Clear();
        modes.Clear();
        lock (Gate)
        {
            if (current == this)
                current = null;
        }
    }

    // macOS virtual key codes of the ANSI layout.
    private static readonly Dictionary<Key, uint> KeyCodes = new()
    {
        [Key.A] = 0x00, [Key.S] = 0x01, [Key.D] = 0x02, [Key.F] = 0x03, [Key.H] = 0x04, [Key.G] = 0x05, [Key.Z] = 0x06,
        [Key.X] = 0x07, [Key.C] = 0x08, [Key.V] = 0x09, [Key.B] = 0x0B, [Key.Q] = 0x0C, [Key.W] = 0x0D, [Key.E] = 0x0E,
        [Key.R] = 0x0F, [Key.Y] = 0x10, [Key.T] = 0x11, [Key.O] = 0x1F, [Key.U] = 0x20, [Key.I] = 0x22, [Key.P] = 0x23,
        [Key.L] = 0x25, [Key.J] = 0x26, [Key.K] = 0x28, [Key.N] = 0x2D, [Key.M] = 0x2E,
        [Key.D1] = 0x12, [Key.D2] = 0x13, [Key.D3] = 0x14, [Key.D4] = 0x15, [Key.D6] = 0x16, [Key.D5] = 0x17,
        [Key.D9] = 0x19, [Key.D7] = 0x1A, [Key.D8] = 0x1C, [Key.D0] = 0x1D,
        [Key.F1] = 0x7A, [Key.F2] = 0x78, [Key.F3] = 0x63, [Key.F4] = 0x76, [Key.F5] = 0x60, [Key.F6] = 0x61,
        [Key.F7] = 0x62, [Key.F8] = 0x64, [Key.F9] = 0x65, [Key.F10] = 0x6D, [Key.F11] = 0x67, [Key.F12] = 0x6F
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct EventHotKeyID
    {
        internal uint Signature;
        internal uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventTypeSpec
    {
        internal uint EventClass;
        internal uint EventKind;
    }

    private delegate int EventHandlerProc(IntPtr nextHandler, IntPtr theEvent, IntPtr userData);

    [DllImport(Carbon)]
    private static extern IntPtr GetApplicationEventTarget();

    [DllImport(Carbon)]
    private static extern int InstallEventHandler(IntPtr target, EventHandlerProc handler, uint numTypes, EventTypeSpec[] list,
        IntPtr userData, out IntPtr handlerRef);

    [DllImport(Carbon)]
    private static extern int RegisterEventHotKey(uint keyCode, uint modifiers, EventHotKeyID id, IntPtr target, uint options,
        out IntPtr hotKeyRef);

    [DllImport(Carbon)]
    private static extern int UnregisterEventHotKey(IntPtr hotKeyRef);

    [DllImport(Carbon)]
    private static extern int GetEventParameter(IntPtr theEvent, uint name, uint desiredType, IntPtr actualType, nuint bufferSize,
        IntPtr actualSize, out EventHotKeyID data);
}
