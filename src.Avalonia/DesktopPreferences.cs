using System.Text.Json;
using Avalonia.Input;
using Avalonia.Media;

namespace SnipIt.Desktop;

internal sealed class ToolKeyCleanup
{
    public EditorTool Tool { get; set; }
    public Key From { get; set; }
    public Key To { get; set; }
}

internal sealed class DesktopPreferences
{
    internal static readonly string Storage = Environment.GetEnvironmentVariable("SNIPIT_DATA_DIRECTORY") is { Length: > 0 } profile
        ? Path.GetFullPath(profile)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnipIt.Avalonia");
    private static string FilePath => Path.Combine(Storage, "settings.json");

    // Legacy flag from before AfterCapture; only read to migrate an old settings file.
    public bool SilentCapture { get; set; }
    public AfterCaptureAction AfterCapture { get; set; } = AfterCaptureAction.QuickCard;
    public string FileNameTemplate { get; set; } = SnipIt.Desktop.FileNameTemplate.Default;
    public bool CaptureHistory { get; set; } = true;
    // How many captures the history keeps (0 = all); the oldest ones beyond it are deleted.
    public int HistoryLimit { get; set; } = SnipIt.Desktop.CaptureHistory.DefaultLimit;
    public bool IncludeCursor { get; set; }
    public bool CopyOnCapture { get; set; } = true;
    public bool PlayCaptureSound { get; set; }
    public bool StartInTray { get; set; }
    public bool RunAtLogin { get; set; }
    public bool FitToWindow { get; set; } = true;
    public bool CheckUpdates { get; set; } = true;
    public bool AutoDownloadUpdates { get; set; }
    public bool KoreanInterface { get; set; }
    public string Theme { get; set; } = AppTheme.Auto;
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    public EditorTool LastTool { get; set; }
    public bool HistoryVisible { get; set; } = true;
    public CaptureMode LastCaptureMode { get; set; } = CaptureMode.Region;
    public bool AutoCopyEdits { get; set; } = true;
    public Dictionary<string, string> ToolColors { get; set; } = [];
    public Dictionary<string, float> ToolWidths { get; set; } = [];
    public string SaveDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
    public string SaveFormat { get; set; } = "png";
    public int OverlayShade { get; set; } = 24;
    public int MagnifierPosition { get; set; }
    public bool AdjustBeforeConfirm { get; set; }
    public int GifFramesPerSecond { get; set; } = 30;
    public int GifMaxSeconds { get; set; } = 60;
    public bool SkipDuplicateGifFrames { get; set; } = true;
    public Dictionary<EditorTool, Key> ToolKeys { get; set; } = new()
    {
        [EditorTool.None] = Key.V, [EditorTool.Crop] = Key.C, [EditorTool.Rectangle] = Key.R,
        [EditorTool.Arrow] = Key.A, [EditorTool.Pencil] = Key.P, [EditorTool.Line] = Key.L,
        [EditorTool.Ellipse] = Key.E, [EditorTool.Text] = Key.T, [EditorTool.Highlight] = Key.H,
        [EditorTool.Mosaic] = Key.M, [EditorTool.Blur] = Key.B, [EditorTool.Step] = Key.N
    };
    // Keys that Load had to change because tools shared a key (or took F); the settings window tells the user once.
    public List<ToolKeyCleanup> ToolKeyCleanups { get; set; } = [];
    public Dictionary<CaptureMode, string> CaptureKeys { get; set; } = new()
    {
        [CaptureMode.Region] = "Ctrl+Shift+C", [CaptureMode.Desktop] = "PrintScreen",
        [CaptureMode.Window] = "Alt+PrintScreen", [CaptureMode.Gif] = "Ctrl+Shift+G",
        [CaptureMode.LastSilent] = "Ctrl+Shift+E", [CaptureMode.Scrolling] = ""
    };

    // Tools that remember a color and a width (Text keeps its font size in the width slot).
    internal static readonly EditorTool[] ColorTools =
        [EditorTool.Rectangle, EditorTool.Arrow, EditorTool.Pencil, EditorTool.Line, EditorTool.Ellipse, EditorTool.Text, EditorTool.Step];
    internal static readonly EditorTool[] WidthTools =
        [EditorTool.Rectangle, EditorTool.Arrow, EditorTool.Pencil, EditorTool.Line, EditorTool.Ellipse, EditorTool.Text, EditorTool.Highlight, EditorTool.Step];

    internal static float DefaultToolWidth(EditorTool tool) => tool == EditorTool.Text ? 28 : 4;

    internal Color ToolColor(EditorTool tool) =>
        ToolColors.TryGetValue(tool.ToString(), out var hex) && AnnotationPalette.TryParseHex(hex, out var color)
            ? color : AnnotationPalette.Default;

    internal float ToolWidth(EditorTool tool) =>
        ToolWidths.TryGetValue(tool.ToString(), out var width) && float.IsFinite(width) && width is >= 1 and <= 400
            ? width : DefaultToolWidth(tool);

    internal void SetToolColor(EditorTool tool, Color color) => ToolColors[tool.ToString()] = AnnotationPalette.ToHex(color);

    internal void SetToolWidth(EditorTool tool, float width) => ToolWidths[tool.ToString()] = width;

    // A copy of every setting, and the way back to it. A change that cannot take effect is undone from a snapshot.
    // Dictionaries and lists are copied too, so changing one in place afterwards does not touch the snapshot.
    internal DesktopPreferences Snapshot()
    {
        var copy = (DesktopPreferences)MemberwiseClone();
        copy.ToolColors = new Dictionary<string, string>(ToolColors);
        copy.ToolWidths = new Dictionary<string, float>(ToolWidths);
        copy.ToolKeys = new Dictionary<EditorTool, Key>(ToolKeys);
        copy.CaptureKeys = new Dictionary<CaptureMode, string>(CaptureKeys);
        copy.ToolKeyCleanups = [.. ToolKeyCleanups.Select(entry => new ToolKeyCleanup { Tool = entry.Tool, From = entry.From, To = entry.To })];
        return copy;
    }

    internal void Restore(DesktopPreferences snapshot)
    {
        var source = snapshot.Snapshot();
        foreach (var property in typeof(DesktopPreferences).GetProperties())
            if (property.CanWrite && property.GetIndexParameters().Length == 0)
                property.SetValue(this, property.GetValue(source));
    }

    internal const Key FilmstripKey = Key.F;

    // F belongs to the film strip. Of tools sharing a key, one the user chose (present in the file) beats one that only
    // has its default, then the first in tool order wins; the others go back to their default key, or to none if that is taken.
    internal static void ResolveToolKeys(Dictionary<EditorTool, Key> keys, ISet<EditorTool> chosen, IReadOnlyDictionary<EditorTool, Key> defaults)
    {
        var order = keys.Keys.OrderBy(tool => chosen.Contains(tool) ? 0 : 1).ThenBy(tool => (int)tool).ToArray();
        var taken = new HashSet<Key>();
        var displaced = new List<EditorTool>();
        foreach (var tool in order)
        {
            var key = keys[tool];
            if (key == Key.None)
                continue;
            if (key == FilmstripKey || !taken.Add(key))
                displaced.Add(tool);
        }
        foreach (var tool in displaced)
        {
            keys[tool] = Key.None;
        }
        foreach (var tool in displaced.OrderBy(tool => (int)tool))
        {
            if (defaults.TryGetValue(tool, out var fallback) && fallback != FilmstripKey && taken.Add(fallback))
                keys[tool] = fallback;
        }
    }

    internal static DesktopPreferences Load()
    {
        var defaults = new DesktopPreferences();
        try
        {
            var text = File.Exists(FilePath) ? File.ReadAllText(FilePath) : null;
            if (text is not null && JsonSerializer.Deserialize<DesktopPreferences>(text) is { } saved)
            {
                var chosen = new HashSet<EditorTool>();
                if (saved.ToolKeys is not null)
                    foreach (var (tool, key) in saved.ToolKeys)
                        if (defaults.ToolKeys.ContainsKey(tool))
                        {
                            defaults.ToolKeys[tool] = key;
                            chosen.Add(tool);
                        }
                var requested = new Dictionary<EditorTool, Key>(defaults.ToolKeys);
                ResolveToolKeys(defaults.ToolKeys, chosen, new DesktopPreferences().ToolKeys);
                var cleanups = (saved.ToolKeyCleanups ?? []).Where(entry => Enum.IsDefined(entry.Tool)).ToList();
                foreach (var (tool, key) in defaults.ToolKeys.OrderBy(pair => (int)pair.Key))
                    if (requested[tool] != key)
                    {
                        cleanups.RemoveAll(entry => entry.Tool == tool);
                        cleanups.Add(new ToolKeyCleanup { Tool = tool, From = requested[tool], To = key });
                    }
                saved.ToolKeyCleanups = cleanups;
                if (saved.CaptureKeys is not null)
                    foreach (var (mode, key) in saved.CaptureKeys)
                        if (defaults.CaptureKeys.ContainsKey(mode)) defaults.CaptureKeys[mode] = key;
                saved.Theme = AppTheme.Normalize(saved.Theme);
                saved.FileNameTemplate = SnipIt.Desktop.FileNameTemplate.Normalize(saved.FileNameTemplate);
                if (!HasProperty(text, nameof(AfterCapture)))
                {
                    // Silent capture used to copy every capture and show a small notice, which is what the quick card does.
                    saved.AfterCapture = AfterCaptureAction.QuickCard;
                    if (saved.SilentCapture)
                        saved.CopyOnCapture = true;
                }
                else if (!Enum.IsDefined(saved.AfterCapture))
                    saved.AfterCapture = AfterCaptureAction.QuickCard;
                saved.HistoryLimit = saved.HistoryLimit < 0 ? SnipIt.Desktop.CaptureHistory.DefaultLimit
                    : Math.Min(saved.HistoryLimit, SnipIt.Desktop.CaptureHistory.MaximumLimit);
                saved.ToolColors ??= [];
                saved.ToolWidths ??= [];
                if (!Enum.IsDefined(saved.LastCaptureMode) || saved.LastCaptureMode == CaptureMode.LastSilent)
                    saved.LastCaptureMode = CaptureMode.Region;
                saved.ToolKeys = defaults.ToolKeys;
                saved.CaptureKeys = defaults.CaptureKeys;
                return saved;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (JsonException) { }
        return defaults;
    }

    private static bool HasProperty(string json, string name)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(name, out _);
    }

    internal void Save()
    {
        Directory.CreateDirectory(Storage);
        var temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // Beautify: the style used last, restored the next time the panel opens. Values from a hand-edited file are normalized.
    private BeautifyStyle lastBeautify = BeautifyStyle.Default;
    public BeautifyStyle LastBeautifyStyle
    {
        get => lastBeautify;
        set => lastBeautify = (value ?? BeautifyStyle.Default).Normalized();
    }
}
