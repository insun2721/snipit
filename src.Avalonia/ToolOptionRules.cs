using Avalonia.Input;

namespace SnipIt.Desktop;

internal readonly record struct ToolOptionSet(bool Color, bool Width, bool Text, bool Crop, bool Hint)
{
    internal bool Any => Color || Width || Text || Crop || Hint;

    // Which options the bar shows for the active tool, or for the selected annotation in selection mode.
    internal static ToolOptionSet For(EditorTool tool, Annotation? selected) => tool switch
    {
        EditorTool.Crop => new(false, false, false, true, true),
        EditorTool.Text => new(true, false, true, false, true),
        EditorTool.Highlight => new(false, true, false, false, true),
        EditorTool.Mosaic or EditorTool.Blur => new(false, false, false, false, true),
        EditorTool.None => selected switch
        {
            null => default,
            { Effect: EditorTool.Mosaic or EditorTool.Blur } => new(false, false, false, false, true),
            { Effect: EditorTool.Text } => new(true, false, false, false, true),
            { Highlighter: true } => new(false, true, false, false, true),
            _ => new(true, true, false, false, true)
        },
        _ => new(true, true, false, false, true)
    };
}

internal readonly record struct ShellPlatform(bool Windows, bool MacOS)
{
    internal static ShellPlatform Current => new(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS());

    // Capture modes offered in the top bar; other systems only support selecting an area.
    internal CaptureMode[] CaptureModes => Windows
        ? [CaptureMode.Region, CaptureMode.Desktop, CaptureMode.Window, CaptureMode.Scrolling, CaptureMode.Gif]
        : [CaptureMode.Region];

    internal string Paste => MacOS ? "⌘V" : "Ctrl+V";
}

internal static class ShortcutText
{
    internal static string WithKey(string name, Key key) => key == Key.None ? name : $"{name} ({key})";

    internal static string Undo(string name, bool mac) => $"{name} ({(mac ? "⌘Z" : "Ctrl+Z")})";

    internal static string Redo(string name, bool mac) => $"{name} ({(mac ? "⌘⇧Z" : "Ctrl+Y")})";
}
