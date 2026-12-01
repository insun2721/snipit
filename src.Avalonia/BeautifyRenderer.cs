using SkiaSharp;

namespace SnipIt.Desktop;

// Draws a capture onto a background as a card with an optional window frame, rounded corners, shadow, 3D tilt and reflection.
// Pure Skia: no UI types, same result on every platform. The colors here belong to the rendered picture, not to the app theme.
internal static class BeautifyRenderer
{
    internal static readonly uint[][] Gradients =
    [
        [0xFF6EE7F9, 0xFFA78BFA],
        [0xFFFDE68A, 0xFFF472B6],
        [0xFF1E293B, 0xFF334155],
        [0xFF0EA5E9, 0xFF6366F1],
        [0xFFF97316, 0xFFDB2777],
        [0xFFE2E8F0, 0xFFF8FAFC],
        [0xFF34D399, 0xFF0EA5E9],
        [0xFF111827, 0xFF7C3AED]
    ];

    internal static readonly uint[] Solids = [0xFFF8FAFC, 0xFF1E293B, 0xFF2563EB, 0xFFE11D48, 0xFF16A34A, 0xFFF59E0B];

    private static readonly SKSamplingOptions Perspective = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static readonly SKSamplingOptions Resample = new(SKCubicResampler.Mitchell);

    // scale: output pixels per source pixel. referenceWidth: width of the original when source is a smaller copy of it.
    // flatten: put a transparent background on white (for formats without alpha).
    internal static SKBitmap Render(SKBitmap source, BeautifyStyle style, float scale = 1, int referenceWidth = 0, bool flatten = false,
        CancellationToken cancellation = default)
    {
        var plan = BeautifyGeometry.Plan(source.Width, source.Height, style, scale, referenceWidth);
        var result = new SKBitmap(plan.Width, plan.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        try
        {
            RenderInto(result, source, style, plan, flatten, cancellation);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    // The target must be plan.Width x plan.Height, premultiplied; it can be the pixel memory of a bitmap that is shown as it is.
    internal static void RenderInto(SKBitmap target, SKBitmap source, BeautifyStyle style, BeautifyPlan plan, bool flatten = false,
        CancellationToken cancellation = default)
    {
        if (target.Width != plan.Width || target.Height != plan.Height)
            throw new ArgumentException("The target does not match the plan.", nameof(target));
        style = style.Normalized();
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.Transparent);
        DrawBackground(canvas, source, style, plan, flatten);
        cancellation.ThrowIfCancellationRequested();

        using var card = BuildCard(source, style, plan);
        using var cardImage = SKImage.FromBitmap(card);
        cancellation.ThrowIfCancellationRequested();
        var matrix = BeautifyGeometry.QuadMatrix(card.Width, card.Height, plan.Card);
        DrawShadow(canvas, style, plan, matrix);
        cancellation.ThrowIfCancellationRequested();
        if (plan.Reflection)
            DrawReflection(canvas, cardImage, plan);
        cancellation.ThrowIfCancellationRequested();

        canvas.Save();
        canvas.Concat(matrix);
        canvas.DrawImage(cardImage, 0, 0, plan.Tilt == BeautifyTilt.None ? new SKSamplingOptions(SKFilterMode.Nearest) : Perspective);
        canvas.Restore();
        canvas.Flush();
    }

    private static void DrawBackground(SKCanvas canvas, SKBitmap source, BeautifyStyle style, BeautifyPlan plan, bool flatten)
    {
        switch (style.Background)
        {
            case BeautifyBackground.Transparent:
                if (flatten)
                    canvas.Clear(SKColors.White);
                break;
            case BeautifyBackground.Solid:
                canvas.Clear(new SKColor(Solids[style.Solid]));
                break;
            case BeautifyBackground.Blur:
                DrawBlurredBackground(canvas, source, plan);
                break;
            default:
                var colors = Gradients[style.Gradient].Select(value => new SKColor(value)).ToArray();
                using (var paint = new SKPaint
                {
                    Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(plan.Width, plan.Height), colors, SKShaderTileMode.Clamp)
                })
                    canvas.DrawRect(0, 0, plan.Width, plan.Height, paint);
                break;
        }
    }

    // The capture itself, enlarged to cover the canvas and blurred. Blurring a small copy keeps this cheap at any size.
    private static void DrawBlurredBackground(SKCanvas canvas, SKBitmap source, BeautifyPlan plan)
    {
        var smallWidth = Math.Max(8, plan.Width / 8);
        var smallHeight = Math.Max(8, plan.Height / 8);
        using var small = new SKBitmap(smallWidth, smallHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var drawing = new SKCanvas(small))
        {
            drawing.Clear(SKColors.Transparent);
            var cover = Math.Max(smallWidth / (float)source.Width, smallHeight / (float)source.Height);
            var width = source.Width * cover;
            var height = source.Height * cover;
            using var image = SKImage.FromBitmap(source);
            drawing.DrawImage(image, SKRect.Create((smallWidth - width) / 2, (smallHeight - height) / 2, width, height), Resample);
        }
        using var blurred = new SKBitmap(smallWidth, smallHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var drawing = new SKCanvas(blurred))
        using (var filter = SKImageFilter.CreateBlur(Math.Max(2, smallWidth / 40f), Math.Max(2, smallWidth / 40f), SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { ImageFilter = filter })
        {
            drawing.Clear(SKColors.Transparent);
            drawing.DrawBitmap(small, 0, 0, paint);
        }
        using var blurredImage = SKImage.FromBitmap(blurred);
        canvas.DrawImage(blurredImage, SKRect.Create(plan.Width, plan.Height), new SKSamplingOptions(SKFilterMode.Linear));
        using var dim = new SKPaint { Color = new SKColor(0, 0, 0, 40) };
        canvas.DrawRect(0, 0, plan.Width, plan.Height, dim);
    }

    private static (float Blur, float Offset, byte Alpha)? ShadowOf(BeautifyShadow shadow) => shadow switch
    {
        BeautifyShadow.Soft => (10, 6, 70),
        BeautifyShadow.Medium => (22, 14, 105),
        BeautifyShadow.Strong => (36, 24, 150),
        _ => null
    };

    // The card's silhouette (a rounded rectangle through the same matrix), darkened and blurred, a little lower than the card.
    private static void DrawShadow(SKCanvas canvas, BeautifyStyle style, BeautifyPlan plan, SKMatrix matrix)
    {
        if (ShadowOf(style.Shadow) is not { } shadow)
            return;
        var blur = shadow.Blur * plan.Unit;
        var offset = shadow.Offset * plan.Unit;
        var bounds = BeautifyGeometry.Bounds(plan.Card);
        var area = SKRect.Create(bounds.Left - blur * 3, bounds.Top - blur * 3, bounds.Width + blur * 6, bounds.Height + blur * 6 + offset);
        area.Intersect(SKRect.Create(plan.Width, plan.Height));
        if (area.IsEmpty)
            return;
        using var filter = SKImageFilter.CreateBlur(Math.Max(0.1f, blur), Math.Max(0.1f, blur));
        using var layerPaint = new SKPaint { ImageFilter = filter };
        canvas.SaveLayer(area, layerPaint);
        canvas.Translate(0, offset);
        canvas.Concat(matrix);
        using var fill = new SKPaint { Color = new SKColor(0, 0, 0, shadow.Alpha), IsAntialias = true };
        canvas.DrawRoundRect(SKRect.Create(plan.CardWidth, plan.CardHeight), plan.Radius, plan.Radius, fill);
        canvas.Restore();
    }

    // The mirror image under the card, faded out downward. It is drawn through the mirrored quad, so it starts on the bottom edge.
    private static void DrawReflection(SKCanvas canvas, SKImage cardImage, BeautifyPlan plan)
    {
        var bounds = BeautifyGeometry.Bounds(plan.Card);
        var start = Math.Min(plan.Card[2].Y, plan.Card[3].Y);
        var end = bounds.Bottom + plan.ReflectionExtent;
        var area = SKRect.Create(0, Math.Max(0, start - 1), plan.Width, Math.Min(plan.Height, end + 1) - Math.Max(0, start - 1));
        if (area.IsEmpty)
            return;
        var matrix = BeautifyGeometry.QuadMatrix(plan.CardWidth, plan.CardHeight, plan.Mirror);
        canvas.SaveLayer(area, null);
        canvas.Save();
        canvas.Concat(matrix);
        using (var paint = new SKPaint { Color = SKColors.White.WithAlpha(100) })
            canvas.DrawImage(cardImage, 0, 0, Perspective, paint);
        canvas.Restore();
        using (var fade = new SKPaint
        {
            BlendMode = SKBlendMode.DstIn,
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, start), new SKPoint(0, end), [SKColors.Black, SKColors.Transparent], SKShaderTileMode.Clamp)
        })
            canvas.DrawRect(area, fade);
        canvas.Restore();
    }

    private static SKBitmap BuildCard(SKBitmap source, BeautifyStyle style, BeautifyPlan plan)
    {
        var card = new SKBitmap(plan.CardWidth, plan.CardHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        try
        {
            using var canvas = new SKCanvas(card);
            canvas.Clear(SKColors.Transparent);
            using (var clip = new SKRoundRect(SKRect.Create(card.Width, card.Height), plan.Radius))
                canvas.ClipRoundRect(clip, antialias: true);
            if (plan.FrameHeight > 0)
                DrawFrame(canvas, style.Frame, plan);
            using var image = SKImage.FromBitmap(source);
            var destination = SKRect.Create(0, plan.FrameHeight, plan.CardWidth, plan.CardHeight - plan.FrameHeight);
            var sameSize = source.Width == plan.CardWidth && source.Height == plan.CardHeight - plan.FrameHeight;
            canvas.DrawImage(image, destination, sameSize ? new SKSamplingOptions(SKFilterMode.Nearest) : Resample);
            canvas.Flush();
            return card;
        }
        catch
        {
            card.Dispose();
            throw;
        }
    }

    private static void DrawFrame(SKCanvas canvas, BeautifyFrame frame, BeautifyPlan plan)
    {
        var bar = (float)plan.FrameHeight;
        var unit = plan.Unit;
        var dark = frame is BeautifyFrame.MacDark or BeautifyFrame.BrowserDark;
        var browser = frame is BeautifyFrame.BrowserLight or BeautifyFrame.BrowserDark;
        var barColor = frame switch
        {
            BeautifyFrame.MacLight => 0xFFECECECu,
            BeautifyFrame.MacDark => 0xFF2D2D2Fu,
            BeautifyFrame.BrowserLight => 0xFFE8EAEDu,
            BeautifyFrame.BrowserDark => 0xFF202124u,
            _ => 0xFFF3F3F3u
        };
        using var barPaint = new SKPaint { Color = new SKColor(barColor), IsAntialias = true };
        canvas.DrawRect(0, 0, plan.CardWidth, bar, barPaint);
        using var line = new SKPaint { Color = new SKColor(0, 0, 0, dark ? (byte)90 : (byte)28), IsAntialias = true };
        canvas.DrawRect(0, bar - Math.Max(1, unit), plan.CardWidth, Math.Max(1, unit), line);

        if (frame == BeautifyFrame.Windows11)
        {
            DrawCaptionButtons(canvas, plan);
            return;
        }
        uint[] lights = [0xFFFF5F57, 0xFFFEBC2E, 0xFF28C840];
        for (var index = 0; index < 3; index++)
        {
            using var dot = new SKPaint { Color = new SKColor(lights[index]), IsAntialias = true };
            canvas.DrawCircle((20 + index * 20) * unit, bar / 2, 6 * unit, dot);
        }
        if (browser && plan.CardWidth > 240 * unit)
        {
            using var address = new SKPaint { Color = new SKColor(dark ? 0xFF35363Au : 0xFFFFFFFFu), IsAntialias = true };
            canvas.DrawRoundRect(SKRect.Create(90 * unit, bar * 0.2f, plan.CardWidth - 90 * unit - 24 * unit, bar * 0.6f), bar * 0.3f, bar * 0.3f, address);
        }
    }

    // Minimize, maximize and close glyphs at the right end of a Windows 11 title bar.
    private static void DrawCaptionButtons(SKCanvas canvas, BeautifyPlan plan)
    {
        var unit = plan.Unit;
        var bar = (float)plan.FrameHeight;
        using var stroke = new SKPaint { Color = new SKColor(0xFF1F1F1F), IsAntialias = true, IsStroke = true, StrokeWidth = Math.Max(1, unit), StrokeCap = SKStrokeCap.Round };
        var width = 46 * unit;
        var size = 5 * unit;
        float Center(int fromRight) => plan.CardWidth - width * (fromRight + 0.5f);
        canvas.DrawLine(Center(2) - size, bar / 2, Center(2) + size, bar / 2, stroke);
        canvas.DrawRect(SKRect.Create(Center(1) - size, bar / 2 - size, size * 2, size * 2), stroke);
        canvas.DrawLine(Center(0) - size, bar / 2 - size, Center(0) + size, bar / 2 + size, stroke);
        canvas.DrawLine(Center(0) - size, bar / 2 + size, Center(0) + size, bar / 2 - size, stroke);
    }
}
