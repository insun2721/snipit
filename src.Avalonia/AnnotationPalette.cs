using Avalonia.Media;

namespace SnipIt.Desktop;

internal static class AnnotationPalette
{
    internal static readonly (string Name, Color Value)[] Swatches =
    [
        ("Red", Color.FromRgb(234, 49, 64)),
        ("Blue", Color.FromRgb(27, 100, 218)),
        ("Green", Color.FromRgb(0, 140, 87)),
        ("Amber", Color.FromRgb(255, 193, 7)),
        ("Black", Color.FromRgb(25, 31, 40)),
        ("White", Colors.White)
    ];

    internal static Color Default => Swatches[0].Value;

    internal static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    // Accepts "#RGB", "#RRGGBB" and the same without the leading '#'; anything else (alpha, names) is rejected.
    internal static bool TryParseHex(string? text, out Color color)
    {
        color = default;
        var digits = (text ?? "").Trim();
        if (digits.StartsWith('#'))
            digits = digits[1..];
        if (digits.Length is not (3 or 6) || !digits.All(Uri.IsHexDigit))
            return false;
        if (digits.Length == 3)
            digits = string.Concat(digits.Select(digit => new string(digit, 2)));
        return Color.TryParse("#" + digits, out color);
    }
}
