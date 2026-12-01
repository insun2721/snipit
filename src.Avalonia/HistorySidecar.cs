using System.Text.Json;
using Avalonia.Media;
using DrawingPoint = System.Drawing.PointF;
using DrawingRectangle = System.Drawing.Rectangle;

namespace SnipIt.Desktop;

// What a history entry keeps besides its flat png so it can be edited again: the annotations and the crop area.
internal sealed record HistoryEdits(IReadOnlyList<Annotation> Marks, DrawingRectangle Region, int Width, int Height);

// The .snip.json next to a history png. Version 1: original (file name of the untouched image), width and height of that image,
// region (x, y, width, height of the crop), marks (effect, points as [x, y], color as 0xAARRGGBB, closed, strokeWidth, text,
// fontFamily, bold, italic, highlighter). Unknown members are ignored; a mark with an unknown effect is dropped.
internal static class HistorySidecar
{
    internal const int Version = 1;
    internal const string Extension = ".snip.json";
    internal const string OriginalExtension = ".orig.png";

    // Limits so a damaged or hostile file cannot make the editor allocate without bound; going over one refuses the whole file.
    internal const long MaxBytes = 16 * 1024 * 1024;
    internal const int MaxMarks = 10000;
    internal const int MaxPointsPerMark = 100000;
    internal const int MaxTextLength = 10000;
    internal const int MaxFontFamilyLength = 256;

    internal sealed record Parsed(HistoryEdits Edits, string Original, int Skipped);

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed class FileData
    {
        public int Version { get; set; }
        public string? Original { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public RegionData? Region { get; set; }
        public List<MarkData>? Marks { get; set; }
    }

    private sealed class RegionData
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    private sealed class MarkData
    {
        public string? Effect { get; set; }
        public List<float[]?>? Points { get; set; }
        public uint Color { get; set; }
        public bool Closed { get; set; }
        public float StrokeWidth { get; set; }
        public string? Text { get; set; }
        public string? FontFamily { get; set; }
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Highlighter { get; set; }
    }

    private static string StemOf(string pngPath) =>
        pngPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? pngPath[..^4] : pngPath;

    internal static string SidecarPath(string pngPath) => StemOf(pngPath) + Extension;

    internal static string OriginalPath(string pngPath) => StemOf(pngPath) + OriginalExtension;

    // Where the edit data of a newer version is kept when an older SnipIt has to overwrite it.
    internal static string BackupPath(string pngPath, int version) => StemOf(pngPath) + $".snip.v{version}.json.bak";

    internal static string BackupPattern(string pngPath) => Path.GetFileName(StemOf(pngPath)) + ".snip.v*.json.bak";

    // The version a file claims, whatever else is wrong with it; null when it is not even readable as one.
    internal static int? PeekVersion(byte[] json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("version", out var version) &&
                version.TryGetInt32(out var number) ? number : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // True when the whole rectangle lies inside an image of this size. Longs, so no sum can wrap around.
    internal static bool FitsInside(DrawingRectangle area, int width, int height) =>
        area.X >= 0 && area.Y >= 0 && area.Width > 0 && area.Height > 0 &&
        (long)area.X + area.Width <= width && (long)area.Y + area.Height <= height;

    internal static byte[] Serialize(HistoryEdits edits, string originalName)
    {
        var data = new FileData
        {
            Version = Version,
            Original = originalName,
            Width = edits.Width,
            Height = edits.Height,
            Region = new RegionData { X = edits.Region.X, Y = edits.Region.Y, Width = edits.Region.Width, Height = edits.Region.Height },
            Marks = [.. edits.Marks.Select(mark => new MarkData
            {
                Effect = mark.Effect.ToString(),
                Points = [.. mark.Points.Select(point => new[] { point.X, point.Y })],
                Color = mark.Color.ToUInt32(),
                Closed = mark.Closed,
                StrokeWidth = mark.StrokeWidth,
                Text = mark.Text,
                FontFamily = mark.FontFamily,
                Bold = mark.Bold,
                Italic = mark.Italic,
                Highlighter = mark.Highlighter
            })]
        };
        return JsonSerializer.SerializeToUtf8Bytes(data, Options);
    }

    // Throws InvalidDataException for anything that is not a usable version 1 file.
    internal static Parsed Parse(byte[] json)
    {
        if (json.LongLength > MaxBytes)
            throw new InvalidDataException("The edit data is too large.");
        FileData? data;
        try { data = JsonSerializer.Deserialize<FileData>(json, Options); }
        catch (JsonException exception) { throw new InvalidDataException("The edit data is damaged.", exception); }
        if (data is null)
            throw new InvalidDataException("The edit data is empty.");
        if (data.Version != Version)
            throw new InvalidDataException($"Unsupported edit data version {data.Version}.");
        if (string.IsNullOrEmpty(data.Original) || data.Original != Path.GetFileName(data.Original))
            throw new InvalidDataException("The edit data names no original image.");
        if (data.Width <= 0 || data.Height <= 0 || data.Region is not { } region || data.Marks is null)
            throw new InvalidDataException("The edit data is incomplete.");
        var area = new DrawingRectangle(region.X, region.Y, region.Width, region.Height);
        if (!FitsInside(area, data.Width, data.Height))
            throw new InvalidDataException("The saved crop area is outside the image.");
        if (data.Marks.Count > MaxMarks)
            throw new InvalidDataException("The edit data has too many annotations.");

        var marks = new List<Annotation>();
        var skipped = 0;
        foreach (var item in data.Marks)
        {
            if (ToAnnotation(item) is { } mark)
                marks.Add(mark);
            else
                skipped++;
        }
        var edits = new HistoryEdits(marks, area, data.Width, data.Height);
        return new Parsed(edits, data.Original, skipped);
    }

    private static Annotation? ToAnnotation(MarkData? item)
    {
        if (item?.Points is not { Count: > 0 } raw || !TryEffect(item.Effect, out var effect))
            return null;
        if (raw.Count > MaxPointsPerMark || item.Text?.Length > MaxTextLength || item.FontFamily?.Length > MaxFontFamilyLength)
            throw new InvalidDataException("An annotation of the edit data is too large.");
        if (!float.IsFinite(item.StrokeWidth) || item.StrokeWidth <= 0 || item.StrokeWidth > 10000)
            return null;
        if (effect == EditorTool.Text && item.Text is null)
            return null;
        var points = new List<DrawingPoint>(raw.Count);
        foreach (var pair in raw)
        {
            if (pair is not { Length: 2 } || !float.IsFinite(pair[0]) || !float.IsFinite(pair[1]))
                return null;
            points.Add(new DrawingPoint(pair[0], pair[1]));
        }
        // Any 32-bit value is a valid #AARRGGBB.
        if (!Color.TryParse($"#{item.Color:X8}", out var color))
            return null;
        return new Annotation(points, color, item.Closed, item.StrokeWidth, effect, item.Text, item.FontFamily,
            item.Bold, item.Italic, item.Highlighter);
    }

    // Only the values an annotation can carry; a tool name that is no effect is as unknown as a name from a newer version.
    private static bool TryEffect(string? name, out EditorTool effect)
    {
        effect = name switch
        {
            nameof(EditorTool.None) => EditorTool.None,
            nameof(EditorTool.Text) => EditorTool.Text,
            nameof(EditorTool.Step) => EditorTool.Step,
            nameof(EditorTool.Mosaic) => EditorTool.Mosaic,
            nameof(EditorTool.Blur) => EditorTool.Blur,
            _ => EditorTool.Crop
        };
        return effect != EditorTool.Crop;
    }
}
