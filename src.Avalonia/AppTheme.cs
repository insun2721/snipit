using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Styling;

namespace SnipIt.Desktop;

[JsonConverter(typeof(AppThemeConverter))]
internal enum AppTheme { System, Light, Dark }

internal static class Palette
{
    // Windows leave their own theme unset, so the application's choice reaches every open and later window.
    // System hands the choice to Avalonia, which follows the OS setting and its changes while running.
    internal static void Apply(AppTheme theme)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = theme switch
            {
                AppTheme.Light => ThemeVariant.Light,
                AppTheme.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
    }

    // For controls built in code: the brush is looked up again whenever the theme changes.
    internal static DynamicResourceExtension Brush(string key) => new(key);
}

// Settings written before themes existed, or edited by hand, must not discard the other settings.
internal sealed class AppThemeConverter : JsonConverter<AppTheme>
{
    public override bool HandleNull => true;

    public override AppTheme Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return Enum.TryParse<AppTheme>(reader.GetString(), ignoreCase: true, out var theme) && Enum.IsDefined(theme)
                ? theme : AppTheme.System;
        reader.Skip();
        return AppTheme.System;
    }

    public override void Write(Utf8JsonWriter writer, AppTheme value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
