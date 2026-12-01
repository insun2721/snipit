using Avalonia.Input;
using Avalonia.Styling;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

internal static class DesktopPreferencesTests
{
    private static string SettingsFile => Path.Combine(DesktopPreferences.Storage, "settings.json");

    internal static void Run()
    {
        Defaults();
        RoundTrip();
        PartialFile();
        BrokenFiles();
        ThemeSetting();
        WindowStateSettings();
        ToolKeyConflicts();
        File.Delete(SettingsFile);
    }

    private static void WriteSettings(string json)
    {
        Directory.CreateDirectory(DesktopPreferences.Storage);
        File.WriteAllText(SettingsFile, json);
    }

    private static void AssertDefaults(DesktopPreferences loaded, string context)
    {
        Check.That(loaded.CaptureHistory && loaded.CopyOnCapture && loaded.FitToWindow && loaded.CheckUpdates
            && !loaded.SilentCapture && loaded.SaveFormat == "png" && loaded.OverlayShade == 24 && loaded.GifFramesPerSecond == 30,
            context + ": scalar settings are defaults");
        Check.That(loaded.ToolKeys[EditorTool.Rectangle] == Key.R && loaded.ToolKeys.Count == new DesktopPreferences().ToolKeys.Count
            && loaded.CaptureKeys[CaptureMode.Region] == "Ctrl+Shift+C", context + ": key maps are defaults");
    }

    private static void Defaults()
    {
        File.Delete(SettingsFile);
        AssertDefaults(DesktopPreferences.Load(), "Preferences without a file");
    }

    private static void RoundTrip()
    {
        var saved = new DesktopPreferences
        {
            SilentCapture = true, CaptureHistory = false, FitToWindow = false, KoreanInterface = true,
            SaveDirectory = Path.Combine(DesktopPreferences.Storage, "pictures"), SaveFormat = "jpg",
            OverlayShade = 40, GifFramesPerSecond = 15
        };
        saved.ToolKeys[EditorTool.Rectangle] = Key.K;
        saved.CaptureKeys[CaptureMode.Region] = "Ctrl+Alt+X";
        saved.Save();

        Check.That(File.Exists(SettingsFile) && !Directory.EnumerateFiles(DesktopPreferences.Storage, "settings.json.*.tmp").Any(),
            "Preferences: Save writes settings.json without leftovers");

        var loaded = DesktopPreferences.Load();
        Check.That(loaded.SilentCapture && !loaded.CaptureHistory && !loaded.FitToWindow && loaded.KoreanInterface
            && loaded.SaveDirectory == saved.SaveDirectory && loaded.SaveFormat == "jpg" && loaded.OverlayShade == 40
            && loaded.GifFramesPerSecond == 15, "Preferences: scalar settings round-trip");
        Check.That(loaded.ToolKeys[EditorTool.Rectangle] == Key.K && loaded.ToolKeys[EditorTool.Arrow] == Key.A
            && loaded.CaptureKeys[CaptureMode.Region] == "Ctrl+Alt+X" && loaded.CaptureKeys[CaptureMode.Desktop] == "PrintScreen",
            "Preferences: key maps round-trip");

        loaded.OverlayShade = 41;
        loaded.Save();
        Check.That(DesktopPreferences.Load().OverlayShade == 41, "Preferences: saving again overwrites the file");
    }

    private static void PartialFile()
    {
        WriteSettings("""{"SilentCapture":true,"OverlayShade":50}""");
        var loaded = DesktopPreferences.Load();
        Check.That(loaded.SilentCapture && loaded.OverlayShade == 50, "Partial file: saved fields are applied");
        Check.That(loaded.CaptureHistory && loaded.FitToWindow && loaded.SaveFormat == "png" && loaded.GifMaxSeconds == 60,
            "Partial file: missing fields use defaults");
        Check.That(loaded.ToolKeys[EditorTool.Blur] == Key.B && loaded.CaptureKeys[CaptureMode.Gif] == "Ctrl+Shift+G",
            "Partial file: missing key maps use defaults");

        // Key values are stored as numbers (no string enum converter).
        WriteSettings("""{"ToolKeys":{"Rectangle":""" + (int)Key.K + """},"CaptureKeys":{"Region":"Ctrl+Q"}}""");
        loaded = DesktopPreferences.Load();
        Check.That(loaded.ToolKeys[EditorTool.Rectangle] == Key.K && loaded.ToolKeys[EditorTool.Arrow] == Key.A
            && loaded.CaptureKeys[CaptureMode.Region] == "Ctrl+Q" && loaded.CaptureKeys[CaptureMode.Window] == "Alt+PrintScreen",
            "Partial file: a partial key map is merged over defaults");

        WriteSettings("""{"ToolKeys":null,"CaptureKeys":null}""");
        loaded = DesktopPreferences.Load();
        Check.That(loaded.ToolKeys[EditorTool.Text] == Key.T && loaded.CaptureKeys[CaptureMode.Region] == "Ctrl+Shift+C",
            "Partial file: null key maps fall back to defaults");
    }

    private static void BrokenFiles()
    {
        foreach (var (json, name) in new[]
        {
            ("{ not json", "malformed JSON"),
            ("", "empty file"),
            ("null", "JSON null"),
            ("""{"OverlayShade":"abc"}""", "wrong value type"),
            ("""{"ToolKeys":{"NoSuchTool":""" + (int)Key.K + "}}", "unknown tool name"),
            ("""{"ToolKeys":{"Rectangle":"F"}}""", "key stored as a string")
        })
        {
            WriteSettings(json);
            AssertDefaults(DesktopPreferences.Load(), "Broken file (" + name + ")");
        }
    }

    private static void ThemeSetting()
    {
        File.Delete(SettingsFile);
        Check.Equal(AppTheme.Auto, DesktopPreferences.Load().Theme, "Theme: default without a file is System");
        foreach (var theme in AppTheme.Choices)
        {
            new DesktopPreferences { Theme = theme }.Save();
            Check.Equal(theme, DesktopPreferences.Load().Theme, "Theme: " + theme + " round-trips through settings.json");
        }

        Check.Equal(AppTheme.Dark, AppTheme.Normalize("dark"), "Theme: Normalize ignores case (dark)");
        Check.Equal(AppTheme.Light, AppTheme.Normalize("LIGHT"), "Theme: Normalize ignores case (LIGHT)");
        foreach (var bad in new string?[] { null, "", " ", "Bogus", "Dark ", "1" })
            Check.Equal(AppTheme.Auto, AppTheme.Normalize(bad), $"Theme: Normalize({(bad is null ? "null" : "\"" + bad + "\"")}) falls back to System");
        Check.Equal(ThemeVariant.Default, AppTheme.ToVariant("System"), "Theme: System maps to ThemeVariant.Default");
        Check.Equal(ThemeVariant.Light, AppTheme.ToVariant("Light"), "Theme: Light maps to ThemeVariant.Light");
        Check.Equal(ThemeVariant.Dark, AppTheme.ToVariant("Dark"), "Theme: Dark maps to ThemeVariant.Dark");
        Check.Equal(ThemeVariant.Default, AppTheme.ToVariant(null), "Theme: null maps to ThemeVariant.Default");
        Check.Equal(ThemeVariant.Dark, AppTheme.ToVariant("dark"), "Theme: lower-case dark maps to ThemeVariant.Dark");

        WriteSettings("""{"Theme":"Bogus","SilentCapture":true}""");
        var loaded = DesktopPreferences.Load();
        Check.That(loaded.Theme == AppTheme.Auto && loaded.SilentCapture, "Theme: an unknown value loads as System and keeps the other settings");
        WriteSettings("""{"Theme":null}""");
        Check.Equal(AppTheme.Auto, DesktopPreferences.Load().Theme, "Theme: null in the file loads as System");
        WriteSettings("""{"Theme":"dark"}""");
        Check.Equal(AppTheme.Dark, DesktopPreferences.Load().Theme, "Theme: lower-case value in the file is normalized");
    }

    private static void WindowStateSettings()
    {
        WriteSettings("""{"SilentCapture":true,"OverlayShade":50}""");
        var legacy = DesktopPreferences.Load();
        Check.That(legacy.Theme == AppTheme.Auto && legacy.WindowX is null && legacy.WindowY is null && legacy.WindowWidth is null
            && legacy.WindowHeight is null && !legacy.WindowMaximized && legacy.LastTool == EditorTool.None && legacy.HistoryVisible,
            "Window state: an older settings.json without the new fields gets defaults (history visible, nothing stored)");

        var saved = new DesktopPreferences
        {
            WindowX = -1900, WindowY = 40, WindowWidth = 1234.5, WindowHeight = 678, WindowMaximized = true,
            LastTool = EditorTool.Ellipse, HistoryVisible = false
        };
        saved.Save();
        var loaded = DesktopPreferences.Load();
        Check.That(loaded.WindowX == -1900 && loaded.WindowY == 40 && loaded.WindowWidth == 1234.5 && loaded.WindowHeight == 678
            && loaded.WindowMaximized && loaded.LastTool == EditorTool.Ellipse && !loaded.HistoryVisible,
            "Window state: position, size, maximized, last tool and history visibility round-trip");

        WriteSettings("""{"LastTool":999,"WindowX":10}""");
        loaded = DesktopPreferences.Load();
        Check.That(loaded.WindowX == 10 && loaded.WindowY is null && !Enum.IsDefined(loaded.LastTool),
            "Window state: an undefined LastTool number loads (so the editor must validate it) and a lone X stays alone");
    }

    private static Dictionary<EditorTool, Key> LoadKeys(string keys)
    {
        WriteSettings("{\"ToolKeys\":{" + keys + "}}");
        return DesktopPreferences.Load().ToolKeys;
    }

    private static string Entry(EditorTool tool, Key key) => $"\"{tool}\":{(int)key}";

    // F is reserved for the film strip; a key chosen by the user beats a default that merely collides with it.
    private static void ToolKeyConflicts()
    {
        var defaults = new DesktopPreferences().ToolKeys;
        WriteSettings("{}");
        Check.That(DesktopPreferences.Load().ToolKeys.All(pair => defaults[pair.Key] == pair.Value),
            "Tool keys: the defaults are untouched by the conflict rules");
        Check.That(defaults.Values.Distinct().Count() == defaults.Count && !defaults.ContainsValue(Key.F), "Tool keys: the defaults have no duplicates and no F");

        var keys = LoadKeys(Entry(EditorTool.Rectangle, Key.F));
        Check.That(keys[EditorTool.Rectangle] == Key.R && !keys.ContainsValue(Key.F), "Tool keys: a stored F is replaced by the tool default");

        keys = LoadKeys(Entry(EditorTool.Text, Key.N));
        Check.That(keys[EditorTool.Text] == Key.N && keys[EditorTool.Step] == Key.None,
            "Tool keys: N chosen for another tool (stored before the number tool existed) beats the number tool default");

        keys = LoadKeys(Entry(EditorTool.Arrow, Key.R));
        Check.That(keys[EditorTool.Arrow] == Key.R && keys[EditorTool.Rectangle] == Key.None,
            "Tool keys: a chosen key beats another tool default, which becomes none when its key is taken");

        keys = LoadKeys(Entry(EditorTool.Line, Key.Q) + "," + Entry(EditorTool.Ellipse, Key.Q));
        Check.That(keys[EditorTool.Line] == Key.Q && keys[EditorTool.Ellipse] == Key.E,
            "Tool keys: of two chosen duplicates the first tool keeps the key and the other gets its default back");

        keys = LoadKeys(Entry(EditorTool.Rectangle, Key.A) + "," + Entry(EditorTool.Arrow, Key.R));
        Check.That(keys[EditorTool.Rectangle] == Key.A && keys[EditorTool.Arrow] == Key.R, "Tool keys: swapped keys without a conflict stay as chosen");

        keys = LoadKeys(Entry(EditorTool.Blur, Key.None) + "," + Entry(EditorTool.Mosaic, Key.None));
        Check.That(keys[EditorTool.Blur] == Key.None && keys[EditorTool.Mosaic] == Key.None, "Tool keys: several tools without a key are not conflicts");

        keys = LoadKeys(Entry(EditorTool.Rectangle, Key.F) + "," + Entry(EditorTool.Arrow, Key.R));
        Check.That(keys[EditorTool.Arrow] == Key.R && keys[EditorTool.Rectangle] == Key.None && !keys.ContainsValue(Key.F),
            "Tool keys: a replaced F default that is taken by a chosen key leaves the tool without a key");
    }
}
