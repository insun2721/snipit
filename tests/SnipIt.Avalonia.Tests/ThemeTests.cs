using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

internal static class ThemeTests
{
    private static readonly string[] Tokens =
    [
        "Accent", "AccentWash", "AccentWashStrong", "AccentBorder", "AccentHover", "OnAccent", "Canvas", "Surface",
        "SurfaceRaised", "SurfaceSoft", "Divider", "Ink", "Muted", "Disabled", "Danger", "DangerWash", "DangerWashStrong",
        "DangerBorder", "DangerBorderStrong", "Success", "ControlBg", "ControlBorder", "ControlHover", "IconStroke"
    ];

    private static readonly string[] Icons =
    [
        "Capture", "Chevron", "Open", "Crop", "Rectangle", "Arrow", "Pencil", "Undo", "Redo", "Copy", "Save",
        "Select", "Line", "Ellipse", "Text", "Highlighter", "Mosaic", "Blur", "Step", "Pin", "Share", "Settings",
        "History", "Close", "Trash", "Check", "Folder", "Clipboard", "Desktop", "Window", "Scroll", "Gif", "Plus", "Info", "Warning", "Beautify"
    ];

    internal static void Run()
    {
        var application = Application.Current ?? throw new InvalidOperationException("Headless application is missing.");
        AppTheme.Install(application);
        TokensExistInBothThemes(application);
        TokenFileKeysMatch();
        IconsParse(application);
        ApplyingThemes(application);
        SettingsThemePicker(application);
    }

    private static object? Find(Application application, string key, ThemeVariant? variant) =>
        application.TryGetResource(key, variant, out var value) ? value : null;

    private static void TokensExistInBothThemes(Application application)
    {
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            var missing = new List<string>();
            foreach (var token in Tokens)
            {
                if (Find(application, token + "Brush", variant) is not SolidColorBrush)
                    missing.Add(token + "Brush");
                if (Find(application, token + "Color", variant) is not Color)
                    missing.Add(token + "Color");
            }
            if (Find(application, "CardShadow", variant) is not BoxShadows)
                missing.Add("CardShadow");
            Check.That(missing.Count == 0, $"Theme: every token resolves in {variant} (missing: {string.Join(", ", missing)})");
        }

        var accent = (SolidColorBrush)Find(application, "AccentBrush", ThemeVariant.Light)!;
        var darkAccent = (SolidColorBrush)Find(application, "AccentBrush", ThemeVariant.Dark)!;
        Check.That(accent.Color == Color.Parse("#1B64DA") && darkAccent.Color == Color.Parse("#5B9BFF"),
            "Theme: Accent differs between Light (#1B64DA) and Dark (#5B9BFF)");
        var surfaceLight = ((SolidColorBrush)Find(application, "SurfaceBrush", ThemeVariant.Light)!).Color;
        var surfaceDark = ((SolidColorBrush)Find(application, "SurfaceBrush", ThemeVariant.Dark)!).Color;
        Check.That(surfaceLight != surfaceDark, "Theme: Surface is a different color in Dark");
    }

    // Both ThemeDictionaries must declare exactly the same keys, otherwise one theme silently falls back to the other.
    private static void TokenFileKeysMatch()
    {
        var text = File.ReadAllText(Path.Combine(RepositoryFiles.Root, "src.Avalonia", "Theme.axaml"));
        var dark = text.IndexOf("x:Key=\"Dark\"", StringComparison.Ordinal);
        Check.That(dark > 0, "Theme: Theme.axaml declares a Dark dictionary");
        var keys = new Regex("x:Key=\"(\\w+)\"");
        var light = keys.Matches(text[..dark]).Select(m => m.Groups[1].Value).Where(k => k != "Light").Order().ToArray();
        var night = keys.Matches(text[dark..]).Select(m => m.Groups[1].Value).Where(k => k != "Dark").Order().ToArray();
        Check.That(light.SequenceEqual(night), "Theme: Light and Dark dictionaries define the same keys");
        Check.Equal(Tokens.Length * 2 + 1, light.Length, "Theme: key count (24 colors + 24 brushes + CardShadow)");
    }

    private static void IconsParse(Application application)
    {
        foreach (var icon in Icons)
        {
            var found = Find(application, icon + "Icon", null);
            Check.That(found is StreamGeometry { Bounds.Width: > 0, Bounds.Height: > 0 },
                $"Icons: {icon}Icon exists and parses to a non-empty StreamGeometry");
        }
        var path = Path.Combine(RepositoryFiles.Root, "src.Avalonia", "Icons.axaml");
        var declared = Regex.Matches(File.ReadAllText(path), "x:Key=\"(\\w+Icon)\"").Select(m => m.Groups[1].Value).Order().ToArray();
        Check.That(declared.SequenceEqual(Icons.Select(icon => icon + "Icon").Order()), "Icons: Icons.axaml declares exactly the expected icons");
    }

    private static void ApplyingThemes(Application application)
    {
        AppTheme.Apply("Dark");
        Check.Equal(ThemeVariant.Dark, application.RequestedThemeVariant!, "Theme: Apply(Dark) sets RequestedThemeVariant");
        AppTheme.Apply("Light");
        Check.Equal(ThemeVariant.Light, application.RequestedThemeVariant!, "Theme: Apply(Light) sets RequestedThemeVariant");
        AppTheme.Apply("nonsense");
        Check.Equal(ThemeVariant.Default, application.RequestedThemeVariant!, "Theme: Apply(unknown) falls back to the system variant");

        var window = new Window { Classes = { "themed" }, Content = new Border() };
        window.Show();
        AppTheme.Apply("Dark");
        var dark = (window.Background as ISolidColorBrush)?.Color;
        AppTheme.Apply("Light");
        var light = (window.Background as ISolidColorBrush)?.Color;
        window.Close();
        Check.That(dark == Color.Parse("#141A22") && light == Color.Parse("#FFFFFF"),
            "Theme: a window with the 'themed' class follows the requested theme at runtime");
        AppTheme.Apply(AppTheme.Auto);
    }

    private static void SettingsThemePicker(Application application)
    {
        // The picker must show the saved theme: the selection used to be assigned before the items existed.
        foreach (var (saved, expected) in new (string?, int)[] { ("Light", 1), ("Dark", 2), ("System", 0), ("dark", 2), ("Bogus", 0), (null, 0) })
        {
            var window = new SettingsWindow(new DesktopPreferences { Theme = saved! });
            Check.Equal(expected, window.ThemePicker.SelectedIndex, $"Settings: saved theme '{saved ?? "null"}' is selected in the picker");
            Check.Equal(3, window.ThemePicker.ItemCount, "Settings: the theme picker lists System, Light and Dark");
            window.Close();
        }

        AppTheme.Apply(AppTheme.Auto);
        var picker = new SettingsWindow(new DesktopPreferences { Theme = "Light" }).ThemePicker;
        Check.That(application.RequestedThemeVariant == ThemeVariant.Default, "Settings: opening the window does not change the theme by itself");
        picker.SelectedIndex = 2;
        Check.Equal(ThemeVariant.Dark, application.RequestedThemeVariant!, "Settings: choosing Dark previews immediately");
        AppTheme.Apply(AppTheme.Auto);
    }
}
