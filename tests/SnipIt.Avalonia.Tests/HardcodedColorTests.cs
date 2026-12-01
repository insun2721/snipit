using System.Text.RegularExpressions;

namespace SnipIt.Avalonia.Tests;

internal static class RepositoryFiles
{
    internal static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "src.Avalonia", "SnipIt.Avalonia.csproj")))
                return directory.FullName;
        throw new InvalidOperationException("Repository root not found from " + AppContext.BaseDirectory);
    }
}

// New UI colors must come from Theme.axaml tokens; these files hold colors that are intentionally theme independent.
internal static class HardcodedColorTests
{
    private static readonly Regex Literal = new(
        @"#[0-9A-Fa-f]{6}(?:[0-9A-Fa-f]{2})?\b|Color\.From(?:Rgb|Argb)\(|Color\.Parse\(|Brush\.Parse\(|Brushes\.(?!Transparent)\w+|(?:Background|Foreground|Fill|Stroke|BorderBrush)=""(?:White|Black|Gray|Red|Blue|Green)""",
        RegexOptions.Compiled);

    // File -> reason. Whole files are allowed only where every color belongs to captured pixels or annotations.
    private static readonly Dictionary<string, string> AllowedFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Theme.axaml"] = "the token definitions themselves",
        ["Annotation.cs"] = "highlighter annotation color (exported pixels)",
        ["EditorSurface.cs"] = "crop shade, handles and outline drawn over the image; default annotation color; resource fallback",
        ["EditorWindow.InlineText.cs"] = "inline text field contrast chosen from the annotation color, not the theme",
        ["WindowsCaptureOverlay.cs"] = "region selection overlay shown over the captured screen",
    };

    // The annotation color palette lives in EditorWindow.cs; only its entries are allowed there.
    private static readonly Regex Palette = new(@"^\s*\(""(?:Red|Blue|Green|Amber|Black|White)"",", RegexOptions.Compiled);

    internal static void Run()
    {
        var folder = Path.Combine(RepositoryFiles.Root, "src.Avalonia");
        var separator = Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Where(file => !file.Contains(separator + "obj" + separator) && !file.Contains(separator + "bin" + separator))
            .ToArray();
        Check.That(files.Length > 20, "Colors: the scan covers the src.Avalonia sources (" + files.Length + " files)");

        var violations = new List<string>();
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            if (AllowedFiles.ContainsKey(name))
                continue;
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                if (!Literal.IsMatch(lines[index]) || name == "EditorWindow.cs" && Palette.IsMatch(lines[index]))
                    continue;
                violations.Add($"{name}:{index + 1}: {lines[index].Trim()}");
            }
        }
        Check.That(violations.Count == 0, "Colors: no hardcoded color literals outside the allowed files" +
            (violations.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, violations)));

        foreach (var (name, _) in AllowedFiles)
            Check.That(files.Any(file => Path.GetFileName(file) == name), "Colors: allowed file still exists (" + name + ")");
    }
}
