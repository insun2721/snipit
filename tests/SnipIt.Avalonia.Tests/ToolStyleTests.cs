using Avalonia.Media;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Per-tool color and width memory, the HEX parser behind the custom color field, and the new shell settings.
internal static class ToolStyleTests
{
    private static string SettingsFile => Path.Combine(DesktopPreferences.Storage, "settings.json");

    internal static void Run()
    {
        HexParsing();
        Defaults();
        RoundTrip();
        InvalidValues();
        ShellSettings();
        File.Delete(SettingsFile);
    }

    private static void WriteSettings(string json)
    {
        Directory.CreateDirectory(DesktopPreferences.Storage);
        File.WriteAllText(SettingsFile, json);
    }

    private static void HexParsing()
    {
        foreach (var (text, r, g, b) in new[]
        {
            ("#1B64DA", 27, 100, 218), ("1b64da", 27, 100, 218), ("  #FFFFFF ", 255, 255, 255), ("#abc", 170, 187, 204), ("000", 0, 0, 0)
        })
        {
            Check.That(AnnotationPalette.TryParseHex(text, out var color) && color.R == r && color.G == g && color.B == b && color.A == 255,
                $"Hex: '{text}' parses to {r},{g},{b}");
        }
        foreach (var text in new string?[] { null, "", "#", "#12", "#1234", "#12345", "#GGGGGG", "#12345678", "red", "#12 456", "##123456", "1B64DAFF" })
            Check.That(!AnnotationPalette.TryParseHex(text, out _), $"Hex: '{text ?? "null"}' is rejected");
        Check.Equal("#1B64DA", AnnotationPalette.ToHex(Color.FromRgb(27, 100, 218)), "Hex: ToHex writes six upper-case digits");
        Check.That(AnnotationPalette.TryParseHex(AnnotationPalette.ToHex(AnnotationPalette.Default), out var round) && round == AnnotationPalette.Default,
            "Hex: the default color survives ToHex and TryParseHex");
    }

    private static void Defaults()
    {
        File.Delete(SettingsFile);
        var loaded = DesktopPreferences.Load();
        Check.That(loaded.ToolColors.Count == 0 && loaded.ToolWidths.Count == 0, "Tool style: nothing is stored without a file");
        foreach (var tool in DesktopPreferences.ColorTools)
            Check.That(loaded.ToolColor(tool) == AnnotationPalette.Default, $"Tool style: {tool} starts with the default color");
        foreach (var tool in DesktopPreferences.WidthTools.Where(tool => tool != EditorTool.Text))
            Check.Equal(4f, loaded.ToolWidth(tool), $"Tool style: {tool} starts at width 4");
        Check.Equal(28f, loaded.ToolWidth(EditorTool.Text), "Tool style: text starts at size 28");
        Check.That(loaded.LastCaptureMode == CaptureMode.Region && loaded.AutoCopyEdits, "Shell settings: Region capture and auto copy are the defaults");
    }

    private static void RoundTrip()
    {
        var saved = new DesktopPreferences();
        saved.SetToolColor(EditorTool.Rectangle, Colors.Blue);
        saved.SetToolWidth(EditorTool.Rectangle, 12);
        saved.SetToolColor(EditorTool.Text, Color.FromRgb(1, 2, 3));
        saved.SetToolWidth(EditorTool.Text, 36);
        saved.SetToolWidth(EditorTool.Highlight, 8);
        saved.Save();

        var loaded = DesktopPreferences.Load();
        Check.That(loaded.ToolColor(EditorTool.Rectangle) == Colors.Blue && loaded.ToolWidth(EditorTool.Rectangle) == 12,
            "Tool style: rectangle color and width round-trip");
        Check.That(loaded.ToolColor(EditorTool.Text) == Color.FromRgb(1, 2, 3) && loaded.ToolWidth(EditorTool.Text) == 36,
            "Tool style: text color and size round-trip");
        Check.Equal(8f, loaded.ToolWidth(EditorTool.Highlight), "Tool style: highlighter width round-trips");
        Check.That(loaded.ToolColor(EditorTool.Arrow) == AnnotationPalette.Default && loaded.ToolWidth(EditorTool.Arrow) == 4,
            "Tool style: a tool without an entry keeps its defaults");
        Check.That(loaded.ToolColors["Rectangle"] == "#0000FF", "Tool style: colors are stored as #RRGGBB under the tool name");

        loaded.SetToolColor(EditorTool.Rectangle, Colors.White);
        loaded.Save();
        Check.That(DesktopPreferences.Load().ToolColor(EditorTool.Rectangle) == Colors.White, "Tool style: a later change overwrites the stored color");
    }

    private static void InvalidValues()
    {
        WriteSettings("""{"ToolColors":{"Arrow":"nonsense","Line":"#12","Pencil":"#00FF00","Retired":"#FFFFFF"},"ToolWidths":{"Arrow":-5,"Line":9999,"Pencil":10,"Retired":3}}""");
        var loaded = DesktopPreferences.Load();
        Check.That(loaded.ToolColor(EditorTool.Arrow) == AnnotationPalette.Default && loaded.ToolColor(EditorTool.Line) == AnnotationPalette.Default,
            "Tool style: unreadable stored colors fall back to the default");
        Check.That(loaded.ToolWidth(EditorTool.Arrow) == 4 && loaded.ToolWidth(EditorTool.Line) == 4,
            "Tool style: out-of-range stored widths fall back to the default");
        Check.That(loaded.ToolColor(EditorTool.Pencil).G == 255 && loaded.ToolWidth(EditorTool.Pencil) == 10,
            "Tool style: valid entries beside broken ones are kept (unknown tool names are harmless)");

        WriteSettings("""{"ToolColors":null,"ToolWidths":null,"SilentCapture":true}""");
        loaded = DesktopPreferences.Load();
        loaded.SetToolColor(EditorTool.Line, Colors.Red);
        loaded.SetToolWidth(EditorTool.Line, 6);
        Check.That(loaded.SilentCapture && loaded.ToolWidth(EditorTool.Line) == 6, "Tool style: null dictionaries load as empty and accept new entries");

        WriteSettings("""{"OverlayShade":50}""");
        Check.That(DesktopPreferences.Load().ToolColor(EditorTool.Ellipse) == AnnotationPalette.Default,
            "Tool style: a settings.json from before this setting loads with defaults");
    }

    private static void ShellSettings()
    {
        var saved = new DesktopPreferences { LastCaptureMode = CaptureMode.Gif, AutoCopyEdits = false };
        saved.Save();
        var loaded = DesktopPreferences.Load();
        Check.That(loaded.LastCaptureMode == CaptureMode.Gif && !loaded.AutoCopyEdits, "Shell settings: last capture mode and auto copy round-trip");

        foreach (var (json, name) in new[] { ("""{"LastCaptureMode":999}""", "an unknown number"), ($$"""{"LastCaptureMode":{{(int)CaptureMode.LastSilent}}}""", "the silent mode") })
        {
            WriteSettings(json);
            Check.That(DesktopPreferences.Load().LastCaptureMode == CaptureMode.Region, $"Shell settings: {name} loads as Region");
        }
        WriteSettings("""{"AutoCopyEdits":null}""");
        Check.That(DesktopPreferences.Load().AutoCopyEdits, "Shell settings: a null flag falls back to the defaults");
    }
}
