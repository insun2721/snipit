using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Renders the settings window and the shortcut list headlessly into PNG files for a visual check. Only runs when
// SNIPIT_SETTINGS_SCREENSHOTS names a folder.
internal static class SettingsScreenshots
{
    internal static void Run()
    {
        var folder = Environment.GetEnvironmentVariable("SNIPIT_SETTINGS_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(folder))
        {
            Console.WriteLine("SKIP settings screenshots (set SNIPIT_SETTINGS_SCREENSHOTS to a folder to write them)");
            return;
        }
        Directory.CreateDirectory(folder);
        foreach (var theme in new[] { "Light", "Dark" })
        {
            AppTheme.Apply(theme);
            var suffix = theme.ToLowerInvariant();
            Section(folder, $"a-general-{suffix}", SettingsSection.General, 620);
            Section(folder, $"b-capture-{suffix}", SettingsSection.Capture, 760);
            Section(folder, $"c-shortcuts-{suffix}", SettingsSection.Shortcuts, 1180);
            Section(folder, $"d-save-{suffix}", SettingsSection.Save, 620);
            Section(folder, $"e-about-{suffix}", SettingsSection.About, 620);
            Search(folder, $"f-search-{suffix}");
            Recording(folder, $"g-recording-{suffix}");
            Conflict(folder, $"h-conflict-{suffix}");
            Banner(folder, $"i-banner-{suffix}");
            Cleanup(folder, $"j-cleanup-{suffix}");
            Sheet(folder, $"k-shortcut-list-{suffix}");
        }
        AppTheme.Apply(AppTheme.Auto);
        Check.That(Directory.GetFiles(folder, "*.png").Length >= 22, "Screenshots: the settings pictures were written to " + folder);
    }

    private static void Save(Window window, string folder, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        ShellTests.Pause(150);
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered for " + name);
        using (var file = File.Create(Path.Combine(folder, name + ".png")))
            frame.Save(file, new PngBitmapEncoderOptions());
        Console.WriteLine("  wrote " + name + ".png");
    }

    private static SettingsWindow Window(int height, SettingsHost? host = null, DesktopPreferences? preferences = null)
    {
        SettingsWindow.ResetSession();
        var window = SettingsTests.Open(preferences, host: host);
        window.Width = 820;
        window.Height = height;
        window.Show();
        return window;
    }

    private static void Section(string folder, string name, SettingsSection section, int height)
    {
        var window = Window(height);
        window.SelectSection(section);
        Save(window, folder, name);
        window.Close();
    }

    private static void Search(string folder, string name)
    {
        var window = Window(560);
        window.Search("clipboard");
        Save(window, folder, name);
        window.Search("zzzz");
        Save(window, folder, name.Replace("f-search", "f2-search-empty"));
        window.Close();
    }

    private static void Recording(string folder, string name)
    {
        var window = Window(900);
        window.SelectSection(SettingsSection.Shortcuts);
        window.Recorder("capture.Window").Start();
        window.Recorder("capture.Window").HandleKey(Key.LeftCtrl, KeyModifiers.Control);
        Save(window, folder, name);
        window.Close();
    }

    private static void Conflict(string folder, string name)
    {
        var unavailable = new List<string> { "Ctrl+Shift+G" };
        var window = Window(1180, new SettingsHost { UnavailableShortcuts = () => unavailable });
        window.SelectSection(SettingsSection.Shortcuts);
        window.Recorder("capture.Region").Start();
        window.Recorder("capture.Region").HandleKey(Key.PrintScreen, KeyModifiers.None);
        window.Recorder("tool.Rectangle").Start();
        window.Recorder("tool.Rectangle").HandleKey(Key.A, KeyModifiers.None);
        window.Recorder("tool.Ellipse").Start();
        window.Recorder("tool.Ellipse").HandleKey(Key.F, KeyModifiers.None);
        window.RefreshShortcutWarnings();
        Save(window, folder, name);
        window.Close();
    }

    private static void Banner(string folder, string name)
    {
        var window = Window(560);
        window.Saver = _ => throw new IOException("disk is full");
        ((ToggleSwitch)window.Row("startInTray").Editor!).IsChecked = true;
        Save(window, folder, name);
        window.Close();
    }

    private static void Cleanup(string folder, string name)
    {
        var preferences = new DesktopPreferences();
        preferences.ToolKeyCleanups =
        [
            new ToolKeyCleanup { Tool = EditorTool.Arrow, From = Key.A, To = Key.None },
            new ToolKeyCleanup { Tool = EditorTool.Text, From = Key.F, To = Key.T }
        ];
        var window = Window(760, preferences: preferences);
        window.SelectSection(SettingsSection.Shortcuts);
        Save(window, folder, name);
        window.Close();
    }

    private static void Sheet(string folder, string name)
    {
        var sheet = new ShortcutCheatSheet(new DesktopPreferences(), ShellPlatform.Current);
        sheet.Show();
        Save(sheet, folder, name);
        sheet.Close();
    }
}
