using System.Text.Json;
using Avalonia.Input;

namespace SnipIt.Desktop;

internal sealed class DesktopPreferences
{
    internal static readonly string Storage = Environment.GetEnvironmentVariable("SNIPIT_DATA_DIRECTORY") is { Length: > 0 } profile
        ? Path.GetFullPath(profile)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnipIt.Avalonia");
    private static string FilePath => Path.Combine(Storage, "settings.json");

    public bool SilentCapture { get; set; }
    public bool ShowCaptureQuickCard { get; set; }
    public bool SilentSaveToFolder { get; set; }
    public bool CaptureHistory { get; set; } = true;
    public int HistoryLimit { get; set; }
    public bool IncludeCursor { get; set; }
    public bool CopyOnCapture { get; set; } = true;
    public bool PinNewCaptures { get; set; }
    public bool PlayCaptureSound { get; set; }
    public bool StartInTray { get; set; }
    public bool RunAtLogin { get; set; }
    public bool FitToWindow { get; set; } = true;
    public bool CheckUpdates { get; set; } = true;
    public bool AutoDownloadUpdates { get; set; }
    public bool KoreanInterface { get; set; }
    public AppTheme Theme { get; set; }
    public string SaveDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
    public string SaveFormat { get; set; } = "png";
    public int OverlayShade { get; set; } = 24;
    public int MagnifierPosition { get; set; }
    // Unset until it is changed in the settings, so an untouched profile follows the app's own default.
    public bool? MacSystemSelection { get; set; }
    // SnipIt's own selection has not been tried on a real Mac yet, so macOS's stays the default.
    internal bool UsesMacSystemSelection => MacSystemSelection ?? true;
    public int GifFramesPerSecond { get; set; } = 30;
    public int GifMaxSeconds { get; set; } = 60;
    public bool SkipDuplicateGifFrames { get; set; } = true;
    public Dictionary<EditorTool, Key> ToolKeys { get; set; } = new()
    {
        [EditorTool.None] = Key.V, [EditorTool.Crop] = Key.C, [EditorTool.Rectangle] = Key.R,
        [EditorTool.Arrow] = Key.A, [EditorTool.Pencil] = Key.P, [EditorTool.Line] = Key.L,
        [EditorTool.Ellipse] = Key.E, [EditorTool.Text] = Key.T, [EditorTool.Highlight] = Key.H,
        [EditorTool.Mosaic] = Key.M, [EditorTool.Blur] = Key.B
    };
    public Dictionary<CaptureMode, string> CaptureKeys { get; set; } = new()
    {
        [CaptureMode.Region] = "Ctrl+Shift+C", [CaptureMode.Desktop] = "PrintScreen",
        [CaptureMode.Window] = "Alt+PrintScreen", [CaptureMode.Gif] = "Ctrl+Shift+G",
        [CaptureMode.LastSilent] = "Ctrl+Shift+E", [CaptureMode.Scrolling] = ""
    };

    internal static DesktopPreferences Load()
    {
        var defaults = new DesktopPreferences();
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<DesktopPreferences>(File.ReadAllText(FilePath)) is { } saved)
            {
                if (saved.ToolKeys is not null)
                    foreach (var (tool, key) in saved.ToolKeys)
                        if (defaults.ToolKeys.ContainsKey(tool)) defaults.ToolKeys[tool] = key;
                if (saved.CaptureKeys is not null)
                    foreach (var (mode, key) in saved.CaptureKeys)
                        if (defaults.CaptureKeys.ContainsKey(mode)) defaults.CaptureKeys[mode] = key;
                saved.ToolKeys = defaults.ToolKeys;
                saved.CaptureKeys = defaults.CaptureKeys;
                saved.HistoryLimit = Math.Max(0, saved.HistoryLimit);
                return saved;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (JsonException) { }
        return defaults;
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
}
