using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using IconPath = Avalonia.Controls.Shapes.Path;

namespace SnipIt.Desktop;

internal static class UiChrome
{
    internal static IconPath Icon(string key)
    {
        if (Application.Current is not { } app || !app.Resources.TryGetResource(key, null, out var value) ||
            value is not Geometry geometry)
            throw new InvalidOperationException($"Missing icon resource {key}.");
        return new IconPath { Data = geometry, Classes = { "lineIcon" } };
    }

    internal static MenuItem MenuAction(string label, KeyGesture? shortcut = null)
    {
        var item = new MenuItem { Header = UiLanguage.Get(label), InputGesture = shortcut };
        SetMenuIcon(item, label);
        return item;
    }

    internal static void AddMenuIcons(MenuFlyout flyout)
    {
        foreach (var item in flyout.Items.OfType<MenuItem>())
            if (item.Header is string label)
                SetMenuIcon(item, label);
    }

    private static void SetMenuIcon(MenuItem item, string label)
    {
        var key = label switch
        {
            "Open image" or "Open in editor" => "OpenIcon",
            "Copy" => "CopyIcon",
            "Save" or "Save as…" => "SaveIcon",
            "Pin image" or "Capture and pin" or "Pin clipboard image" or "Close all pinned images" => "PinIcon",
            "Recognize text (OCR)" or "Copy text (OCR)" => "TextIcon",
            "Paste image" => "ClipboardIcon",
            "Select area" => "CaptureIcon",
            "Full screen" => "DesktopIcon",
            "Active window" => "WindowIcon",
            "Record GIF" => "GifIcon",
            "Scrolling capture" => "ScrollIcon",
            "Capture history" => "HistoryIcon",
            "Fit image to window" => "FitIcon",
            "Actual size (100%)" => "ZoomIcon",
            "Reset opacity (100%)" => "BlurIcon",
            "Check for updates" => "UpdateIcon",
            "Keyboard shortcuts" => "KeyboardIcon",
            "Close pinned image" => "CloseIcon",
            "Delete from history" => "TrashIcon",
            _ => null
        };
        if (key is not null)
            item.Icon = Icon(key);
        item.Classes.Set("danger", label == "Delete from history");
    }
}
