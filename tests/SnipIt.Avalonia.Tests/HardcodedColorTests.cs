using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia.Media;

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

// New UI colors must come from Theme.axaml tokens. Exceptions are colors that belong to captured pixels, annotations or
// overlays drawn over the image, and they are allowed per line pattern so a new literal in the same file still fails.
internal static class HardcodedColorTests
{
    // Every named color of Avalonia.Media.Colors except Transparent, which carries no color.
    private static readonly string[] ColorNames = typeof(Colors).GetProperties(BindingFlags.Public | BindingFlags.Static)
        .Where(property => property.PropertyType == typeof(Color) && property.Name != nameof(Colors.Transparent))
        .Select(property => property.Name)
        .Order(StringComparer.Ordinal)
        .ToArray();

    private static readonly Regex Literal = new(
        @"(?<![\w&])#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{3,4})\b" +
        @"|\bColor\.From(?:Rgb|Argb|UInt32)\(|\bColor\.Parse\(|\bBrush\.Parse\(|\bnew\s+Color\(" +
        @"|\bColors\.(?!Transparent\b)\w+|\bBrushes\.(?!Transparent\b)\w+" +
        @"|\b(?:Value|Color|Background|Foreground|Fill|Stroke|BorderBrush)\s*=\s*""(?:" + string.Join("|", ColorNames) + @")""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Relative path -> reason. Whole files are allowed only where every color belongs to captured pixels or the overlay itself.
    private static readonly Dictionary<string, string> AllowedFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Theme.axaml"] = "the token definitions themselves",
        ["WindowsCaptureOverlay.cs"] = "region selection overlay shown over the captured screen",
    };

    // Relative path -> (line pattern, reason). A literal is allowed only on a matching line.
    private static readonly Dictionary<string, (Regex Line, string Reason)[]> AllowedLines = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Annotation.cs"] =
        [
            (new(@"Color\.FromArgb\(105, 255, 222, 25\)"), "highlighter color (exported pixels)"),
            (new(@"\], Colors\.White,\s*$"), "mosaic and blur area carry no visible color"),
        ],
        ["AnnotationGeometry.cs"] =
        [
            (new(@"static readonly Color (?:LightDigit|DarkDigit) = Colors\.(?:White|Black);"), "step marker digit colors (exported pixels)"),
        ],
        ["EditorSurface.cs"] =
        [
            (new(@"static readonly IBrush Shade = "), "crop shade drawn over the image"),
            (new(@"static readonly Pen (?:CropOutlineOuter|CropOutlineInner|HandleOutline|HandleFill) = "), "crop outline and handles drawn over the image"),
            (new(@"internal Color SelectedColor \{ get; set; \} = Color\.FromRgb\(234, 49, 64\);"), "default annotation color"),
            (new(@"found is IBrush themed \? themed : Brushes\.Gray;"), "fallback when a theme resource is missing"),
        ],
        ["AnnotationPalette.cs"] =
        [
            (new(@"^\s*\(""(?:Red|Blue|Green|Amber|Black|White)"", (?:Color\.FromRgb\(\d+, \d+, \d+\)|Colors\.White)\),?\s*$"), "annotation color palette"),
        ],
        ["BeautifyPanel.cs"] =
        [
            (new(@"static Color Swatch\(uint argb\) => Color\.FromUInt32\(argb\);"), "background swatches show the colors of the rendered backgrounds"),
        ],
        ["EditorWindow.InlineText.cs"] =
        [
            (new(@"static readonly IBrush (?:Light|Dark)TextField = new SolidColorBrush\(Color\.FromRgb\(\d+, \d+, \d+\)\);"),
                "inline text field contrast chosen from the annotation color, not the theme"),
        ],
    };

    internal static void Run()
    {
        var folder = Path.Combine(RepositoryFiles.Root, "src.Avalonia");
        var separator = Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Where(file => !file.Contains(separator + "obj" + separator) && !file.Contains(separator + "bin" + separator))
            .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
            .ToArray();
        Check.That(files.Length > 20, "Colors: the scan covers the src.Avalonia sources (" + files.Length + " files)");
        Check.That(ColorNames.Length > 100 && ColorNames.Contains("Red") && ColorNames.Contains("AliceBlue") && !ColorNames.Contains("Transparent"),
            "Colors: named colors come from Avalonia.Media.Colors (" + ColorNames.Length + " names)");

        PatternSamples();

        var violations = new List<string>();
        var usedLinePatterns = new HashSet<(string, int)>();
        foreach (var file in files)
        {
            if (AllowedFiles.ContainsKey(file))
                continue;
            AllowedLines.TryGetValue(file, out var allowed);
            var lines = File.ReadAllLines(Path.Combine(folder, file));
            for (var index = 0; index < lines.Length; index++)
            {
                if (!Literal.IsMatch(lines[index]))
                    continue;
                var match = allowed is null ? -1 : Array.FindIndex(allowed, rule => rule.Line.IsMatch(lines[index]));
                if (match >= 0)
                {
                    usedLinePatterns.Add((file, match));
                    continue;
                }
                violations.Add($"{file}:{index + 1}: {lines[index].Trim()}");
            }
        }
        Check.That(violations.Count == 0, "Colors: no hardcoded color literals outside the allowed files and lines" +
            (violations.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, violations)));

        foreach (var name in AllowedFiles.Keys)
            Check.That(files.Contains(name), "Colors: allowed file still exists (" + name + ")");
        foreach (var (name, rules) in AllowedLines)
        {
            Check.That(files.Contains(name), "Colors: file with allowed lines still exists (" + name + ")");
            for (var index = 0; index < rules.Length; index++)
                Check.That(usedLinePatterns.Contains((name, index)), $"Colors: allowed line is still used ({name}: {rules[index].Reason})");
        }
    }

    private static void PatternSamples()
    {
        string[] flagged =
        [
            "<Setter Property=\"Background\" Value=\"Red\" />",
            "<Setter Property=\"Foreground\" Value=\"white\" />",
            "<GradientStop Color=\"DarkSlateGray\" Offset=\"0\" />",
            "<SolidColorBrush Color=\"#fff\" />",
            "<SolidColorBrush Color=\"#ABCD\" />",
            "<SolidColorBrush Color=\"#1B64DA\" />",
            "<SolidColorBrush Color=\"#801B64DA\" />",
            "var color = Colors.Red;",
            "var color = new Color(255, 0, 0, 0);",
            "var color = Color.FromUInt32(0xFF112233);",
            "var color = Color.FromRgb(1, 2, 3);",
            "var color = Color.FromArgb(1, 2, 3, 4);",
            "var brush = Brushes.Black;",
            "var brush = Brush.Parse(\"red\");",
            "var color = Color.Parse(\"#123456\");",
            "Background=\"White\"",
        ];
        foreach (var sample in flagged)
            Check.That(Literal.IsMatch(sample), "Colors: pattern flags " + sample);

        string[] clean =
        [
            "<Setter Property=\"Background\" Value=\"{DynamicResource SurfaceBrush}\" />",
            "<GradientStop Color=\"{DynamicResource SurfaceSoftColor}\" Offset=\"1\" />",
            "<Setter Property=\"FontWeight\" Value=\"Bold\" />",
            "<Setter Property=\"HorizontalAlignment\" Value=\"Center\" />",
            "var color = Colors.Transparent;",
            "var brush = Brushes.Transparent;",
            "#region Capture helpers",
            "#nullable enable",
            "&#169; &#x1F600;",
            "var key = \"Fill\";",
            "this.Bind(Border.BorderBrushProperty, \"IconStrokeBrush\");",
        ];
        foreach (var sample in clean)
            Check.That(!Literal.IsMatch(sample), "Colors: pattern ignores " + sample);
    }
}
