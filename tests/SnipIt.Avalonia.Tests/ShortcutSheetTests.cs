using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// The "?" list of shortcuts: what it lists, how it opens and closes.
internal static class ShortcutSheetTests
{
    internal static void Run()
    {
        Catalog();
        PlatformNotation();
        HelpKey();
        InEditor();
        FromSettings();
    }

    private static string? KeysOf(IReadOnlyList<ShortcutGroup> groups, string group, string label) =>
        groups.First(entry => entry.Title == group).Entries.FirstOrDefault(entry => entry.Label == label)?.Keys;

    private static void Catalog()
    {
        var groups = ShortcutCatalog.Build(new DesktopPreferences(), SettingsTests.Windows);
        Check.That(groups.Select(group => group.Title).SequenceEqual(["Tools", "Capture", "Edit", "Recent captures", "Save and open"]),
            "Shortcut list: tools, capture, edit, film strip and save groups");
        Check.That(groups[0].Entries.Count == 12 && KeysOf(groups, "Tools", "Select") == "V" && KeysOf(groups, "Tools", "Rectangle") == "R" &&
            KeysOf(groups, "Tools", "Highlighter") == "H" && KeysOf(groups, "Tools", "Number") == "N" && KeysOf(groups, "Tools", "Blur") == "B",
            "Shortcut list: every tool with its default key");
        Check.That(groups[1].Entries.Select(entry => (entry.Label, entry.Keys)).SequenceEqual(
            [("Select area", "Ctrl+Shift+C"), ("Full screen", "PrintScreen"), ("Active window", "Alt+PrintScreen"), ("Record GIF", "Ctrl+Shift+G"),
                ("Open last silent capture", "Ctrl+Shift+E")]), "Shortcut list: the global capture shortcuts that are set, scrolling capture has none by default");
        Check.That(KeysOf(groups, "Edit", "Undo") == "Ctrl+Z" && KeysOf(groups, "Edit", "Redo") == "Ctrl+Y" && KeysOf(groups, "Edit", "Delete selected") == "Delete" &&
            KeysOf(groups, "Edit", "Apply crop") == "Enter", "Shortcut list: edit shortcuts");
        Check.That(KeysOf(groups, "Recent captures", "Show or hide recent captures") == "F" && KeysOf(groups, "Recent captures", "Select several captures") == "Ctrl+click",
            "Shortcut list: the film strip uses F and Ctrl+click");
        Check.That(KeysOf(groups, "Save and open", "Save") == "Ctrl+S" && KeysOf(groups, "Save and open", "Save as…") == "Ctrl+Shift+S" &&
            KeysOf(groups, "Save and open", "Open image") == "Ctrl+O" && KeysOf(groups, "Save and open", "Show the shortcut list") == "?", "Shortcut list: save, open and this list");

        var preferences = new DesktopPreferences();
        preferences.ToolKeys[EditorTool.Rectangle] = Key.K;
        preferences.ToolKeys[EditorTool.Arrow] = Key.None;
        preferences.CaptureKeys[CaptureMode.Region] = "Ctrl+Alt+F9";
        preferences.CaptureKeys[CaptureMode.Scrolling] = "Alt+F1";
        preferences.CaptureKeys[CaptureMode.Gif] = "";
        groups = ShortcutCatalog.Build(preferences, SettingsTests.Windows);
        Check.That(KeysOf(groups, "Tools", "Rectangle") == "K" && KeysOf(groups, "Tools", "Arrow") == "" && KeysOf(groups, "Tools", "Line") == "L",
            "Shortcut list: the keys the user set are shown, a tool without a key has none");
        Check.That(KeysOf(groups, "Capture", "Select area") == "Ctrl+Alt+F9" && KeysOf(groups, "Capture", "Scrolling capture") == "Alt+F1" &&
            KeysOf(groups, "Capture", "Record GIF") is null, "Shortcut list: capture shortcuts follow the settings, one that is turned off is not listed");
    }

    private static void PlatformNotation()
    {
        var mac = ShortcutCatalog.Build(new DesktopPreferences(), SettingsTests.Mac);
        Check.That(mac[1].Entries.Count == 1 && KeysOf(mac, "Capture", "Select area") == "⌘⇧C", "Shortcut list (macOS): the one capture shortcut is ⌘⇧C");
        Check.That(KeysOf(mac, "Edit", "Undo") == "⌘Z" && KeysOf(mac, "Edit", "Redo") == "⌘⇧Z" && KeysOf(mac, "Save and open", "Save") == "⌘S" &&
            KeysOf(mac, "Save and open", "Save as…") == "⌘⇧S", "Shortcut list (macOS): the command key is ⌘");
        Check.Equal("⌘+click", KeysOf(mac, "Recent captures", "Select several captures")!, "Shortcut list (macOS): multi-select with ⌘+click");
        Check.That(KeysOf(mac, "Tools", "Rectangle") == "R", "Shortcut list (macOS): tool keys stay letters");
        var linux = ShortcutCatalog.Build(new DesktopPreferences(), SettingsTests.Linux);
        Check.That(KeysOf(linux, "Capture", "Select area") == "Ctrl+Shift+C" && linux[1].Entries.Count == 1, "Shortcut list (Linux): Ctrl+Shift+C in the window");

        UiLanguage.Korean = true;
        try
        {
            var korean = ShortcutCatalog.Build(new DesktopPreferences(), SettingsTests.Windows);
            Check.That(korean[0].Title == "도구" && korean[0].Entries[0].Label == "선택" && korean[2].Entries[0].Label == "실행 취소",
                "Shortcut list (Korean): titles and labels are translated");
            var sheet = new ShortcutCheatSheet(new DesktopPreferences(), SettingsTests.Windows);
            Check.Equal("단축키 안내", sheet.Title!, "Shortcut list (Korean): the window title is translated");
            sheet.Close();
        }
        finally
        {
            UiLanguage.Korean = false;
        }
    }

    private static void HelpKey()
    {
        Check.That(ShortcutCatalog.IsHelpKey(Key.OemQuestion, "?", KeyModifiers.Shift), "Help key: Shift+/ with the symbol ?");
        Check.That(ShortcutCatalog.IsHelpKey(Key.OemQuestion, null, KeyModifiers.Shift), "Help key: Shift+/ without a symbol");
        Check.That(ShortcutCatalog.IsHelpKey(Key.D7, "?", KeyModifiers.Shift), "Help key: the symbol decides on layouts that put ? elsewhere");
        Check.That(!ShortcutCatalog.IsHelpKey(Key.OemQuestion, "/", KeyModifiers.None), "Help key: a plain slash is not it");
        Check.That(!ShortcutCatalog.IsHelpKey(Key.A, "a", KeyModifiers.None), "Help key: other keys are not it");
        Check.That(!ShortcutCatalog.IsHelpKey(Key.OemQuestion, "?", KeyModifiers.Shift | KeyModifiers.Control), "Help key: with Ctrl it is something else");
    }

    private static void InEditor()
    {
        using var shell = new ShellTests.Shell(image: true);
        var window = shell.Window;
        window.Preferences.ToolKeys[EditorTool.Rectangle] = Key.K;
        Check.That(window.Sheet is null, "Shortcut list in the editor: closed at first");
        window.KeyPress(Key.OemQuestion, RawInputModifiers.Shift, PhysicalKey.None, "?");
        shell.Pump();
        Check.That(window.Sheet is { IsVisible: true } sheet && KeysOf(sheet.Groups, "Tools", "Rectangle") == "K",
            "Shortcut list in the editor: ? opens the list with the keys as they are set now");
        var opened = window.Sheet!;
        _ = window.ShowShortcutSheet();
        Check.That(ReferenceEquals(window.Sheet, opened), "Shortcut list in the editor: asking again does not open a second one");
        opened.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
        Check.That(ShellTests.WaitUntil(() => window.Sheet is null) && !opened.IsVisible, "Shortcut list in the editor: Esc closes it");

        window.KeyPress(Key.OemQuestion, RawInputModifiers.Shift, PhysicalKey.None, "?");
        shell.Pump();
        opened = window.Sheet!;
        opened.KeyPress(Key.OemQuestion, RawInputModifiers.Shift, PhysicalKey.None, "?");
        Check.That(ShellTests.WaitUntil(() => window.Sheet is null), "Shortcut list in the editor: ? again closes it");

        window.KeyPress(Key.OemQuestion, RawInputModifiers.Shift, PhysicalKey.None, "?");
        shell.Pump();
        opened = window.Sheet!;
        opened.MouseDown(new Point(300, 300), MouseButton.Left);
        opened.MouseUp(new Point(300, 300), MouseButton.Left);
        Check.That(ShellTests.WaitUntil(() => window.Sheet is null), "Shortcut list in the editor: a click closes it");

        window.KeyPress(Key.OemQuestion, RawInputModifiers.None, PhysicalKey.None, "/");
        shell.Pump();
        Check.That(window.Sheet is null, "Shortcut list in the editor: a plain slash does not open it");

        var share = ((MenuFlyout)window.ShareButton.Flyout!).Items.OfType<MenuItem>().Last();
        Check.That(share.Header as string == "Keyboard shortcuts (?)", "Shortcut list in the editor: the share menu has an entry for it");
        share.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        shell.Pump();
        Check.That(window.Sheet is { IsVisible: true }, "Shortcut list in the editor: the share menu entry opens it");
        window.Sheet!.Close();
        ShellTests.WaitUntil(() => window.Sheet is null);

        // Typing a question mark into a text annotation is typing.
        shell.Key(Key.T);
        shell.Click(200, 150);
        Check.That(window.InlineTextLayer.IsVisible && window.InlineTextInput.IsKeyboardFocusWithin, "Shortcut list in the editor: setup - typing a text annotation");
        window.KeyPress(Key.OemQuestion, RawInputModifiers.Shift, PhysicalKey.None, "?");
        shell.Pump();
        Check.That(window.Sheet is null, "Shortcut list in the editor: ? typed into a text field does not open it");
        shell.Key(Key.Escape);

        using var home = new ShellTests.Shell();
        home.Window.KeyPress(Key.OemQuestion, RawInputModifiers.Shift, PhysicalKey.None, "?");
        home.Pump();
        Check.That(home.Window.Sheet is { IsVisible: true }, "Shortcut list in the editor: it opens on the home screen too");
        home.Window.Sheet!.Close();
        ShellTests.WaitUntil(() => home.Window.Sheet is null);

        using var mac = new ShellTests.Shell(image: true, platform: SettingsTests.Mac);
        _ = mac.Window.ShowShortcutSheet();
        mac.Pump();
        Check.That(KeysOf(mac.Window.Sheet!.Groups, "Capture", "Select area") == "⌘⇧C", "Shortcut list in the editor (macOS): notation follows the platform");
        mac.Window.Sheet!.Close();
        ShellTests.WaitUntil(() => mac.Window.Sheet is null);
    }

    private static void FromSettings()
    {
        Window? owner = null;
        var window = SettingsTests.Open(host: new SettingsHost { ShowShortcutList = shown => owner = shown });
        window.SelectSection(SettingsSection.Shortcuts);
        ((Button)window.Row("shortcutList").Editor!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check.That(ReferenceEquals(owner, window), "Shortcut list from settings: the button opens the list over the settings window");
        window.Close();
    }
}
