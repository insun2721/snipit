using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipIt.Desktop;

internal sealed record ShortcutEntry(string Label, string Keys);

internal sealed record ShortcutGroup(string Title, IReadOnlyList<ShortcutEntry> Entries);

internal static class ToolLabels
{
    // Toolbar order, which is also the order of the shortcut lists.
    internal static readonly EditorTool[] ToolbarOrder =
    [
        EditorTool.None, EditorTool.Crop, EditorTool.Arrow, EditorTool.Rectangle, EditorTool.Ellipse, EditorTool.Line,
        EditorTool.Pencil, EditorTool.Text, EditorTool.Step, EditorTool.Highlight, EditorTool.Mosaic, EditorTool.Blur
    ];

    internal static string Label(EditorTool tool) => tool switch
    {
        EditorTool.None => "Select",
        EditorTool.Crop => "Crop",
        EditorTool.Rectangle => "Rectangle",
        EditorTool.Arrow => "Arrow",
        EditorTool.Pencil => "Pen",
        EditorTool.Line => "Line",
        EditorTool.Ellipse => "Ellipse",
        EditorTool.Text => "Text",
        EditorTool.Highlight => "Highlighter",
        EditorTool.Mosaic => "Mosaic",
        EditorTool.Blur => "Blur",
        _ => "Number"
    };
}

// The list behind the "?" overlay: every shortcut with the keys the user has set right now.
internal static class ShortcutCatalog
{
    internal static readonly CaptureMode[] CaptureOrder =
        [CaptureMode.Region, CaptureMode.Desktop, CaptureMode.Window, CaptureMode.Scrolling, CaptureMode.Gif, CaptureMode.LastSilent];

    internal static string CaptureLabel(CaptureMode mode) =>
        mode == CaptureMode.LastSilent ? "Open last silent capture" : CaptureModeInfo.Label(mode);

    internal static bool IsHelpKey(Key key, string? symbol, KeyModifiers modifiers) =>
        (modifiers & ~KeyModifiers.Shift) == KeyModifiers.None &&
        (symbol == "?" || (key == Key.OemQuestion && modifiers.HasFlag(KeyModifiers.Shift)));

    internal static List<ShortcutGroup> Build(DesktopPreferences preferences, ShellPlatform platform)
    {
        static ShortcutEntry Entry(string label, string keys) => new(UiLanguage.Get(label), keys);
        var tools = ToolLabels.ToolbarOrder.Select(tool =>
            Entry(ToolLabels.Label(tool), preferences.ToolKeys.TryGetValue(tool, out var key) && key != Key.None ? key.ToString() : "")).ToList();

        var capture = new List<ShortcutEntry>();
        if (platform.Windows)
        {
            foreach (var mode in CaptureOrder)
                if (preferences.CaptureKeys.GetValueOrDefault(mode, "") is { Length: > 0 } binding)
                    capture.Add(Entry(CaptureLabel(mode), ShortcutBinding.Format(binding, platform)));
        }
        else
            capture.Add(Entry(CaptureModeInfo.Label(CaptureMode.Region), ShortcutBinding.Command(platform, "C", shift: true)));

        List<ShortcutEntry> edit =
        [
            Entry("Undo", ShortcutBinding.Command(platform, "Z")),
            Entry("Redo", platform.MacOS ? ShortcutBinding.Command(platform, "Z", shift: true) : "Ctrl+Y"),
            Entry("Copy", ShortcutBinding.Command(platform, "C")),
            Entry("Paste image", ShortcutBinding.Command(platform, "V")),
            Entry("Delete selected", "Delete"),
            Entry("Deselect or cancel", "Esc"),
            Entry("Apply crop", "Enter")
        ];
        List<ShortcutEntry> strip =
        [
            Entry("Show or hide recent captures", DesktopPreferences.FilmstripKey.ToString()),
            Entry("Select several captures", platform.MacOS ? "⌘+click" : "Ctrl+click"),
            Entry("Select all captures", ShortcutBinding.Command(platform, "A")),
            Entry("Delete selected", "Delete")
        ];
        List<ShortcutEntry> file =
        [
            Entry("Save", ShortcutBinding.Command(platform, "S")),
            Entry("Save as…", ShortcutBinding.Command(platform, "S", shift: true)),
            Entry("Open image", ShortcutBinding.Command(platform, "O")),
            Entry("Beautify", ShortcutBinding.Command(platform, "B")),
            Entry("Show the shortcut list", "?")
        ];
        // A group without entries (every global capture shortcut turned off) has nothing to say, so it is left out.
        return new List<ShortcutGroup>
        {
            new(UiLanguage.Get("Tools"), tools),
            new(UiLanguage.Get("Capture"), capture),
            new(UiLanguage.Get("Edit"), edit),
            new(UiLanguage.Get("Recent captures"), strip),
            new(UiLanguage.Get("Save and open"), file)
        }.Where(group => group.Entries.Count > 0).ToList();
    }
}

// A modal list of the shortcuts. Esc, "?" or a click closes it.
internal sealed class ShortcutCheatSheet : Window
{
    internal IReadOnlyList<ShortcutGroup> Groups { get; }

    internal ShortcutCheatSheet(DesktopPreferences preferences, ShellPlatform platform)
    {
        Groups = ShortcutCatalog.Build(preferences, platform);
        Title = UiLanguage.Get("Keyboard shortcuts");
        Classes.Add("themed");
        FontSize = 13;
        Width = 780;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 760;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var left = new StackPanel { Spacing = 18 };
        var right = new StackPanel { Spacing = 18 };
        // Groups fill the left column until it holds about half of the lines.
        var total = Groups.Sum(group => group.Entries.Count + 2);
        var filled = 0;
        foreach (var group in Groups)
        {
            (filled * 2 < total ? left : right).Children.Add(GroupView(group));
            filled += group.Entries.Count + 2;
        }
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 36, Children = { left, right } };
        Grid.SetColumn(right, 1);

        var close = new Button { Content = UiLanguage.Get("Close"), HorizontalAlignment = HorizontalAlignment.Right, Classes = { "quick" } };
        close.Click += (_, _) => Close();
        var hint = new TextBlock { Text = UiLanguage.Get("Esc or a click closes this list."), Classes = { "hint" }, VerticalAlignment = VerticalAlignment.Center };
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { hint, close } };
        Grid.SetColumn(close, 1);
        var heading = new TextBlock { Text = UiLanguage.Get("Keyboard shortcuts"), FontSize = 20, FontWeight = FontWeight.SemiBold };
        var scroll = new ScrollViewer { Content = columns };
        var layout = new Grid { Margin = new Thickness(24, 20), RowSpacing = 14, RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Children = { heading, scroll, footer } };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(footer, 2);
        Content = layout;
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
                Close();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape || ShortcutCatalog.IsHelpKey(e.Key, e.KeySymbol, e.KeyModifiers))
            {
                e.Handled = true;
                Close();
            }
        };
    }

    private static Control GroupView(ShortcutGroup group)
    {
        var panel = new StackPanel { Spacing = 1 };
        panel.Children.Add(new TextBlock { Text = group.Title, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var entry in group.Entries)
        {
            var label = new TextBlock { Text = entry.Label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var none = entry.Keys.Length == 0;
            var keys = new Border { Classes = { "keycap" }, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = none ? UiLanguage.Get("Not set") : entry.Keys, FontSize = 12,
                    Classes = { none ? "hint" : "keycapText" } } };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, MinHeight = 26, Children = { label, keys } };
            Grid.SetColumn(keys, 1);
            panel.Children.Add(row);
        }
        return panel;
    }
}
