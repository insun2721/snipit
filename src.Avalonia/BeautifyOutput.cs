using SkiaSharp;

namespace SnipIt.Desktop;

// The finished picture as PNG bytes, for the clipboard and for files.
internal static class BeautifyOutput
{
    // Formats that cannot hold a transparent background.
    internal static bool IsOpaqueFormat(string formatOrName)
    {
        var extension = formatOrName.Contains('.') ? Path.GetExtension(formatOrName) : "." + formatOrName;
        return extension.ToLowerInvariant() is ".jpg" or ".jpeg" or ".bmp";
    }

    internal static bool HasTransparentBackground(BeautifyStyle style) => style.Background == BeautifyBackground.Transparent;

    internal static BeautifyPlan PlanFor(SKBitmap source, BeautifyStyle style) =>
        BeautifyGeometry.Plan(source.Width, source.Height, style, style.Scale);

    // Original resolution times the chosen scale, lowered when the picture would pass the size limit.
    internal static byte[] RenderPng(SKBitmap source, BeautifyStyle style, bool flatten = false, CancellationToken cancellation = default)
    {
        using var result = BeautifyRenderer.Render(source, style, style.Scale, flatten: flatten, cancellation: cancellation);
        cancellation.ThrowIfCancellationRequested();
        using var encoded = result.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    internal static byte[] FlattenOnWhite(byte[] png)
    {
        using var image = SKBitmap.Decode(png) ?? throw new InvalidDataException("Could not read the edited image.");
        using var flat = new SKBitmap(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(image, 0, 0);
        }
        using var encoded = flat.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
