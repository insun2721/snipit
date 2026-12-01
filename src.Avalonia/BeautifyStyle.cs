using System.Text.Json;
using System.Text.Json.Serialization;

namespace SnipIt.Desktop;

internal enum BeautifyBackground
{
    Gradient,
    Solid,
    Transparent,
    Blur
}

internal enum BeautifyShadow
{
    None,
    Soft,
    Medium,
    Strong
}

internal enum BeautifyFrame
{
    None,
    MacLight,
    MacDark,
    BrowserLight,
    BrowserDark,
    Windows11
}

internal enum BeautifyTilt
{
    None,
    Left,
    Right,
    Top,
    Isometric
}

internal enum BeautifyRatio
{
    Auto,
    Wide,
    Standard,
    Square,
    Portrait
}

internal sealed record BeautifyPreset(string Key, string Label, BeautifyStyle Style);

// How a capture is dressed up for sharing. Immutable; stored in the settings file as the last used style.
[JsonConverter(typeof(BeautifyStyleConverter))]
internal sealed record BeautifyStyle
{
    internal const int GradientCount = 8;
    internal const int SolidCount = 6;
    internal const double DefaultPadding = 0.06;
    internal const double MaxPadding = 0.4;
    internal static readonly int[] Radii = [0, 8, 12, 20];

    public BeautifyBackground Background { get; init; } = BeautifyBackground.Gradient;
    public int Gradient { get; init; }
    public int Solid { get; init; }
    // Share of the original's long side on every edge.
    public double Padding { get; init; } = DefaultPadding;
    public int Radius { get; init; } = 12;
    public BeautifyShadow Shadow { get; init; } = BeautifyShadow.Medium;
    public BeautifyFrame Frame { get; init; }
    public BeautifyTilt Tilt { get; init; }
    public bool Reflection { get; init; }
    public BeautifyRatio Ratio { get; init; }
    public int Scale { get; init; } = 1;

    internal static BeautifyStyle Default { get; } = new();

    internal static readonly BeautifyPreset[] Presets =
    [
        new("clean", "Clean", new BeautifyStyle()),
        new("macos", "macOS", new BeautifyStyle { Gradient = 1, Frame = BeautifyFrame.MacLight }),
        new("browser", "Browser", new BeautifyStyle { Gradient = 2, Frame = BeautifyFrame.BrowserDark }),
        new("tilt-left", "Tilt left", new BeautifyStyle { Gradient = 3, Padding = 0.1, Frame = BeautifyFrame.MacLight,
            Tilt = BeautifyTilt.Left, Reflection = true }),
        new("tilt-right", "Tilt right", new BeautifyStyle { Gradient = 4, Padding = 0.1, Tilt = BeautifyTilt.Right, Reflection = true }),
        new("isometric", "Isometric", new BeautifyStyle { Gradient = 5, Padding = 0.12, Tilt = BeautifyTilt.Isometric })
    ];

    internal static double RatioValue(BeautifyRatio ratio) => ratio switch
    {
        BeautifyRatio.Wide => 16.0 / 9,
        BeautifyRatio.Standard => 4.0 / 3,
        BeautifyRatio.Square => 1,
        BeautifyRatio.Portrait => 4.0 / 5,
        _ => 0
    };

    // Presets decide the look; the output ratio and scale stay what the person chose.
    internal BeautifyStyle WithPreset(BeautifyStyle preset) => preset with { Ratio = Ratio, Scale = Scale };

    internal bool SameLook(BeautifyStyle other) => this with { Ratio = BeautifyRatio.Auto, Scale = 1 } ==
        other with { Ratio = BeautifyRatio.Auto, Scale = 1 };

    // Settings files can hold anything; every field falls back to its default instead of failing.
    internal BeautifyStyle Normalized() => this with
    {
        Background = Enum.IsDefined(Background) ? Background : Default.Background,
        Gradient = Gradient is >= 0 and < GradientCount ? Gradient : 0,
        Solid = Solid is >= 0 and < SolidCount ? Solid : 0,
        Padding = double.IsFinite(Padding) ? Math.Clamp(Padding, 0, MaxPadding) : DefaultPadding,
        Radius = Array.IndexOf(Radii, Radius) >= 0 ? Radius : Default.Radius,
        Shadow = Enum.IsDefined(Shadow) ? Shadow : Default.Shadow,
        Frame = Enum.IsDefined(Frame) ? Frame : Default.Frame,
        Tilt = Enum.IsDefined(Tilt) ? Tilt : Default.Tilt,
        Ratio = Enum.IsDefined(Ratio) ? Ratio : Default.Ratio,
        Scale = Scale == 2 ? 2 : 1
    };
}

internal sealed class BeautifyStyleConverter : JsonConverter<BeautifyStyle>
{
    public override BeautifyStyle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return BeautifyStyle.Default;
        }
        using var document = JsonDocument.ParseValue(ref reader);
        var style = BeautifyStyle.Default;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            var value = property.Value;
            switch (property.Name.ToLowerInvariant())
            {
                case "background" when ReadEnum<BeautifyBackground>(value) is { } background: style = style with { Background = background }; break;
                case "gradient" when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var gradient): style = style with { Gradient = gradient }; break;
                case "solid" when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var solid): style = style with { Solid = solid }; break;
                case "padding" when value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var padding): style = style with { Padding = padding }; break;
                case "radius" when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var radius): style = style with { Radius = radius }; break;
                case "shadow" when ReadEnum<BeautifyShadow>(value) is { } shadow: style = style with { Shadow = shadow }; break;
                case "frame" when ReadEnum<BeautifyFrame>(value) is { } frame: style = style with { Frame = frame }; break;
                case "tilt" when ReadEnum<BeautifyTilt>(value) is { } tilt: style = style with { Tilt = tilt }; break;
                case "reflection" when value.ValueKind is JsonValueKind.True or JsonValueKind.False: style = style with { Reflection = value.GetBoolean() }; break;
                case "ratio" when ReadEnum<BeautifyRatio>(value) is { } ratio: style = style with { Ratio = ratio }; break;
                case "scale" when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var scale): style = style with { Scale = scale }; break;
            }
        }
        return style.Normalized();
    }

    private static T? ReadEnum<T>(JsonElement value) where T : struct, Enum
    {
        if (value.ValueKind == JsonValueKind.String && Enum.TryParse<T>(value.GetString(), ignoreCase: true, out var named) && Enum.IsDefined(named))
            return named;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && Enum.IsDefined(typeof(T), number))
            return (T)Enum.ToObject(typeof(T), number);
        return null;
    }

    public override void Write(Utf8JsonWriter writer, BeautifyStyle value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("Background", value.Background.ToString());
        writer.WriteNumber("Gradient", value.Gradient);
        writer.WriteNumber("Solid", value.Solid);
        writer.WriteNumber("Padding", value.Padding);
        writer.WriteNumber("Radius", value.Radius);
        writer.WriteString("Shadow", value.Shadow.ToString());
        writer.WriteString("Frame", value.Frame.ToString());
        writer.WriteString("Tilt", value.Tilt.ToString());
        writer.WriteBoolean("Reflection", value.Reflection);
        writer.WriteString("Ratio", value.Ratio.ToString());
        writer.WriteNumber("Scale", value.Scale);
        writer.WriteEndObject();
    }
}
