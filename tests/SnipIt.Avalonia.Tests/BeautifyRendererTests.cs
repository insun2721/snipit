using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// The picture side of beautify: style values, layout, 3D projection, reflection and the rendered pixels. No windows involved.
internal static class BeautifyRendererTests
{
    // A capture-like test image: a blue-to-teal gradient, a white title area, a red band along the bottom edge.
    internal static SKBitmap Sample(int width, int height)
    {
        var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using (var paint = new SKPaint())
        {
            paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height),
                [new SKColor(40, 90, 180), new SKColor(40, 180, 170)], SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, width, height, paint);
        }
        using (var white = new SKPaint { Color = SKColors.White })
            canvas.DrawRect(0, 0, width, Math.Max(2, height / 8f), white);
        using (var red = new SKPaint { Color = new SKColor(230, 30, 30) })
            canvas.DrawRect(0, height - Math.Max(4, height / 12f), width, Math.Max(4, height / 12f), red);
        return bitmap;
    }

    private static string Hash(SKBitmap bitmap) => Convert.ToHexString(SHA256.HashData(bitmap.GetPixelSpan()));

    private static BeautifyStyle Bare => new() { Background = BeautifyBackground.Transparent, Shadow = BeautifyShadow.None, Radius = 0, Padding = 0.1 };

    private static SKPoint EdgePoint(SKPoint from, SKPoint to, float x)
    {
        var t = (x - from.X) / (to.X - from.X);
        return new SKPoint(x, from.Y + t * (to.Y - from.Y));
    }

    internal static void Run()
    {
        StyleValues();
        StyleJson();
        PlanLayout();
        ProjectionCorners();
        ReflectionCorners();
        RenderedPixels();
        ScaleLimit();
        Determinism();
        ReflectionPixels();
        TiltBalance();
        RatioPlacement();
        SmallImage();
        Frames();
        BackgroundsAndFlatten();
        Cancellation();
        Performance();
    }

    private static void StyleValues()
    {
        var style = BeautifyStyle.Default;
        Check.That(style.Background == BeautifyBackground.Gradient && style.Gradient == 0 && style.Padding == 0.06 && style.Radius == 12 &&
            style.Shadow == BeautifyShadow.Medium && style.Frame == BeautifyFrame.None && style.Tilt == BeautifyTilt.None &&
            !style.Reflection && style.Ratio == BeautifyRatio.Auto && style.Scale == 1, "Beautify: default style matches the spec table");
        Check.That(BeautifyStyle.Presets.Select(preset => preset.Key).SequenceEqual(["clean", "macos", "browser", "tilt-left", "tilt-right", "isometric"]),
            "Beautify: six presets in the specified order");
        Check.That(BeautifyStyle.Presets.Select(preset => preset.Style).Distinct().Count() == 6, "Beautify: every preset looks different");
        Check.That(BeautifyRenderer.Gradients.Length == BeautifyStyle.GradientCount && BeautifyRenderer.Solids.Length == BeautifyStyle.SolidCount,
            "Beautify: 8 gradients and 6 solid colors");
        Check.That(BeautifyStyle.Presets[3].Style.Reflection && BeautifyStyle.Presets[3].Style.Tilt == BeautifyTilt.Left, "Beautify: tilt presets carry a reflection");

        var broken = new BeautifyStyle { Background = (BeautifyBackground)99, Gradient = 50, Solid = -2, Padding = double.NaN, Radius = 7,
            Shadow = (BeautifyShadow)(-1), Frame = (BeautifyFrame)40, Tilt = (BeautifyTilt)9, Ratio = (BeautifyRatio)12, Scale = 7 }.Normalized();
        Check.That(broken == BeautifyStyle.Default, "Beautify: out-of-range values normalize to the defaults");
        Check.That(new BeautifyStyle { Padding = 5 }.Normalized().Padding == BeautifyStyle.MaxPadding && new BeautifyStyle { Padding = -1 }.Normalized().Padding == 0,
            "Beautify: padding is clamped");
        var changed = BeautifyStyle.Presets[3].Style;
        var kept = (BeautifyStyle.Default with { Ratio = BeautifyRatio.Square, Scale = 2 }).WithPreset(changed);
        Check.That(kept.Tilt == BeautifyTilt.Left && kept.Ratio == BeautifyRatio.Square && kept.Scale == 2, "Beautify: applying a preset keeps the chosen ratio and scale");
        Check.That(kept.SameLook(changed) && !kept.SameLook(BeautifyStyle.Default), "Beautify: SameLook ignores ratio and scale");
    }

    private static void StyleJson()
    {
        var style = new BeautifyStyle { Background = BeautifyBackground.Solid, Solid = 3, Padding = 0.12, Radius = 20, Shadow = BeautifyShadow.Strong,
            Frame = BeautifyFrame.BrowserDark, Tilt = BeautifyTilt.Isometric, Reflection = true, Ratio = BeautifyRatio.Portrait, Scale = 2 };
        var json = JsonSerializer.Serialize(style);
        Check.That(JsonSerializer.Deserialize<BeautifyStyle>(json) == style, "Beautify: style survives a JSON round trip");
        Check.That(json.Contains("\"Tilt\":\"Isometric\""), "Beautify: enums are stored by name");
        Check.That(JsonSerializer.Deserialize<BeautifyStyle>("""{"Tilt":2,"Frame":"macdark","Scale":2}""") is { Tilt: BeautifyTilt.Right, Frame: BeautifyFrame.MacDark, Scale: 2 },
            "Beautify: JSON accepts numbers and any letter case for enums");
        Check.That(JsonSerializer.Deserialize<BeautifyStyle>("""{"Tilt":"Sideways","Radius":"big","Gradient":99,"Scale":3,"Padding":"x","Extra":1}""") == BeautifyStyle.Default,
            "Beautify: wrong values in JSON fall back to the defaults");
        Check.That(JsonSerializer.Deserialize<BeautifyStyle>("""[1,2,3]""") == BeautifyStyle.Default && JsonSerializer.Deserialize<BeautifyStyle>("\"nope\"") == BeautifyStyle.Default,
            "Beautify: JSON of the wrong shape gives the default style");
        Check.That(JsonSerializer.Deserialize<BeautifyStyle>("{}") == BeautifyStyle.Default, "Beautify: an empty object is the default style");
    }

    private static void PlanLayout()
    {
        var bare = Bare with { Padding = 0.1 };
        var plan = BeautifyGeometry.Plan(1000, 600, bare);
        Check.That(plan.Width == 1200 && plan.Height == 800 && plan.CardWidth == 1000 && plan.CardHeight == 600 && !plan.ScaleReduced,
            $"Beautify: auto ratio is the card plus padding on every side ({plan.Width}x{plan.Height})");
        Check.That(plan.Card[0] == new SKPoint(100, 100) && plan.Card[2] == new SKPoint(1100, 700), "Beautify: the flat card sits at integer pixels");
        var framed = BeautifyGeometry.Plan(1000, 600, bare with { Frame = BeautifyFrame.MacLight });
        Check.That(framed.CardHeight == 636 && framed.FrameHeight == 36, "Beautify: a window frame adds its bar to the card height");
        Check.That(BeautifyGeometry.Plan(1000, 600, bare with { Frame = BeautifyFrame.BrowserLight }).FrameHeight == 44 &&
            BeautifyGeometry.Plan(1000, 600, bare with { Frame = BeautifyFrame.Windows11 }).FrameHeight == 32, "Beautify: browser and Windows 11 bar heights");
        var doubled = BeautifyGeometry.Plan(1000, 600, bare, 2);
        Check.That(doubled.Width == 2400 && doubled.Height == 1600, "Beautify: 2x scale doubles every size");
        var preview = BeautifyGeometry.Plan(500, 300, bare with { Frame = BeautifyFrame.MacLight }, 1, referenceWidth: 1000);
        Check.That(preview.FrameHeight == 18 && Math.Abs(preview.Unit - 0.5f) < 1e-4, "Beautify: a preview copy scales the frame bar like the original");
        Check.That(BeautifyGeometry.Plan(1000, 600, bare with { Radius = 20 }).Radius == 20 && BeautifyGeometry.Plan(60, 40, bare with { Radius = 20 }).Radius <= 10,
            "Beautify: corner radius never exceeds a quarter of the card");
        Check.Throws<ArgumentOutOfRangeException>(() => BeautifyGeometry.Plan(0, 10, bare), "Beautify: an empty image cannot be planned");
    }

    private static void ProjectionCorners()
    {
        var flat = BeautifyGeometry.Project(400, 200, BeautifyTilt.None);
        Check.That(flat.Card[0] == new SKPoint(-200, -100) && flat.Card[2] == new SKPoint(200, 100), "Beautify: no tilt keeps the corners of the rectangle");

        var left = BeautifyGeometry.Project(400, 200, BeautifyTilt.Left).Card;
        float EdgeLength(SKPoint a, SKPoint b) => SKPoint.Distance(a, b);
        Check.That(EdgeLength(left[1], left[2]) > EdgeLength(left[0], left[3]) * 1.05f, "Beautify: left tilt makes the right edge (nearer) longer than the left edge");
        var right = BeautifyGeometry.Project(400, 200, BeautifyTilt.Right).Card;
        Check.That(EdgeLength(right[0], right[3]) > EdgeLength(right[1], right[2]) * 1.05f, "Beautify: right tilt makes the left edge longer than the right edge");
        Check.That(Math.Abs(EdgeLength(left[1], left[2]) - EdgeLength(right[0], right[3])) < 0.05f, "Beautify: left and right tilt are mirror images");

        var top = BeautifyGeometry.Project(400, 200, BeautifyTilt.Top).Card;
        Check.That(EdgeLength(top[0], top[1]) < EdgeLength(top[3], top[2]) * 0.95f, "Beautify: seen from above, the top edge (farther) is shorter than the bottom edge");
        Check.That(Math.Abs(top[0].Y - top[1].Y) < 0.01f && Math.Abs(top[3].Y - top[2].Y) < 0.01f, "Beautify: seen from above, the edges stay horizontal");

        var iso = BeautifyGeometry.Project(400, 200, BeautifyTilt.Isometric).Card;
        Check.That(iso.All(point => point.X != 0) && Math.Abs(iso[0].Y - iso[1].Y) > 5 && Math.Abs(iso[0].X - iso[3].X) > 5,
            "Beautify: isometric view turns the card so no edge stays axis-aligned");
        foreach (var tilt in new[] { BeautifyTilt.Left, BeautifyTilt.Right, BeautifyTilt.Top, BeautifyTilt.Isometric })
        {
            var quad = BeautifyGeometry.Project(400, 200, tilt).Card;
            var area = 0f;
            for (var index = 0; index < 4; index++)
                area += quad[index].X * quad[(index + 1) % 4].Y - quad[(index + 1) % 4].X * quad[index].Y;
            Check.That(area > 0, "Beautify: " + tilt + " keeps the card's winding (it is not flipped)");
        }

        var matrix = BeautifyGeometry.QuadMatrix(400, 200, left);
        var mapped = matrix.MapPoint(400, 200);
        Check.That(Math.Abs(mapped.X - left[2].X) < 0.01f && Math.Abs(mapped.Y - left[2].Y) < 0.01f &&
            Math.Abs(matrix.MapPoint(0, 0).X - left[0].X) < 0.01f, "Beautify: the quad matrix maps the card corners onto the projected corners");
    }

    private static void ReflectionCorners()
    {
        foreach (var tilt in new[] { BeautifyTilt.Left, BeautifyTilt.Right, BeautifyTilt.Top })
        {
            var projection = BeautifyGeometry.Project(400, 200, tilt);
            Check.That(SKPoint.Distance(projection.Mirror[3], projection.Card[3]) < 0.01f && SKPoint.Distance(projection.Mirror[2], projection.Card[2]) < 0.01f,
                "Beautify: the " + tilt + " reflection starts exactly on the card's bottom edge");
            Check.That(projection.Mirror[0].Y > projection.Card[3].Y && projection.Mirror[1].Y > projection.Card[2].Y,
                "Beautify: the " + tilt + " reflection hangs below the card");
        }
        var iso = BeautifyGeometry.Project(400, 200, BeautifyTilt.Isometric);
        var lowest = Enumerable.Range(0, 4).OrderByDescending(index => iso.Card[index].Y).First();
        Check.That(SKPoint.Distance(iso.Mirror[lowest], iso.Card[lowest]) < 0.01f, "Beautify: an isometric reflection touches the card at its lowest corner");
    }

    private static void RenderedPixels()
    {
        using var source = Sample(400, 240);
        var flat = BeautifyStyle.Default with { Background = BeautifyBackground.Solid, Solid = 1, Shadow = BeautifyShadow.None, Radius = 0, Padding = 0.1 };
        using var result = BeautifyRenderer.Render(source, flat);
        var plan = BeautifyGeometry.Plan(400, 240, flat);
        Check.That(result.Width == plan.Width && result.Height == plan.Height && result.Width == 480 && result.Height == 320, "Beautify: render size equals the plan");
        Check.That(result.GetPixel(2, 2) == new SKColor(BeautifyRenderer.Solids[1]), "Beautify: a solid background fills the corners");
        var inner = result.GetPixel(240, 160);
        var original = source.GetPixel(200, 120);
        Check.That(inner == original, "Beautify: an unframed, unrotated card copies the capture pixel for pixel");
        Check.That(result.GetPixel(40, 40) == original.WithAlpha(255) || result.GetPixel(40, 40) == source.GetPixel(0, 0), "Beautify: the card starts at the padding edge");

        using var gradient = BeautifyRenderer.Render(source, BeautifyStyle.Default with { Shadow = BeautifyShadow.None });
        var start = gradient.GetPixel(1, 1);
        var end = gradient.GetPixel(gradient.Width - 2, gradient.Height - 2);
        Check.That(Math.Abs(start.Red - 0x6E) < 24 && Math.Abs(end.Blue - 0xFA) < 24 && start.Alpha == 255, "Beautify: the gradient runs from its first to its last color");

        using var transparent = BeautifyRenderer.Render(source, Bare);
        Check.That(transparent.GetPixel(2, 2).Alpha == 0 && transparent.GetPixel(transparent.Width - 3, transparent.Height - 3).Alpha == 0 &&
            transparent.GetPixel(transparent.Width / 2, transparent.Height / 2).Alpha == 255, "Beautify: a transparent background leaves the margin clear and the card opaque");

        using var shadowed = BeautifyRenderer.Render(source, Bare with { Shadow = BeautifyShadow.Medium });
        var below = shadowed.GetPixel(shadowed.Width / 2, shadowed.Height - shadowed.Height / 10 + 6);
        Check.That(below.Alpha > 10 && below.Red < 40, "Beautify: the shadow darkens the area under the card");
        var corner = shadowed.GetPixel(1, 1);
        Check.That(corner.Alpha < below.Alpha, "Beautify: the shadow fades toward the corners");

        using var round = BeautifyRenderer.Render(source, Bare with { Radius = 20 });
        Check.That(round.GetPixel(41, 41).Alpha < 100 && round.GetPixel(round.Width / 2, 41).Alpha == 255,
            "Beautify: rounded corners cut the card corners but not its edges");
    }

    private static void ScaleLimit()
    {
        var wide = Bare with { Padding = 0.05 };
        var plan = BeautifyGeometry.Plan(5000, 1000, wide, 2);
        Check.That(plan.ScaleReduced && Math.Max(plan.Width, plan.Height) <= BeautifyGeometry.MaxSide && plan.Scale < 2 && plan.Scale > 1.2f,
            $"Beautify: 2x on a wide capture is lowered to fit {BeautifyGeometry.MaxSide} px (scale {plan.Scale:0.00}, {plan.Width}x{plan.Height})");
        Check.That(Math.Max(plan.Width, plan.Height) > BeautifyGeometry.MaxSide - 40, "Beautify: the lowered scale uses nearly the whole limit");
        Check.That(!BeautifyGeometry.Plan(3000, 2000, wide, 2).ScaleReduced && !BeautifyGeometry.Plan(2000, 1000, wide, 2).ScaleReduced,
            "Beautify: a 2x output that fits is not reduced");
        Check.That(BeautifyGeometry.Plan(9000, 3000, wide, 1) is { ScaleReduced: true } huge && Math.Max(huge.Width, huge.Height) <= BeautifyGeometry.MaxSide,
            "Beautify: a capture larger than the limit is scaled down even at 1x");
        var tilted = BeautifyGeometry.Plan(6000, 3000, BeautifyStyle.Presets[3].Style, 2);
        Check.That(Math.Max(tilted.Width, tilted.Height) <= BeautifyGeometry.MaxSide, "Beautify: the limit also holds for a tilted card with a reflection");

        using var source = Sample(5000, 600);
        using var result = BeautifyRenderer.Render(source, wide, 2);
        Check.That(result.Width <= BeautifyGeometry.MaxSide && result.Width > BeautifyGeometry.MaxSide - 40, $"Beautify: the rendered picture respects the limit ({result.Width}x{result.Height})");
    }

    private static void Determinism()
    {
        using var source = Sample(500, 300);
        foreach (var preset in BeautifyStyle.Presets)
        {
            using var first = BeautifyRenderer.Render(source, preset.Style);
            using var second = BeautifyRenderer.Render(source, preset.Style);
            Check.That(Hash(first) == Hash(second), "Beautify: the " + preset.Key + " preset renders identically twice");
        }
        using var one = BeautifyRenderer.Render(source, BeautifyStyle.Presets[0].Style);
        using var other = BeautifyRenderer.Render(source, BeautifyStyle.Presets[1].Style);
        Check.That(Hash(one) != Hash(other), "Beautify: different presets render different pictures");
    }

    private static void ReflectionPixels()
    {
        using var source = Sample(600, 360);
        foreach (var tilt in new[] { BeautifyTilt.Left, BeautifyTilt.Right, BeautifyTilt.Top })
        {
            var on = Bare with { Tilt = tilt, Reflection = true, Padding = 0.12 };
            var off = on with { Reflection = false };
            var plan = BeautifyGeometry.Plan(600, 360, on);
            using var withReflection = BeautifyRenderer.Render(source, on);
            using var without = BeautifyRenderer.Render(source, off);
            var from = plan.Card[3];
            var to = plan.Card[2];
            var covered = 0;
            var samples = 0;
            for (var x = (int)(from.X + (to.X - from.X) * 0.15f); x < from.X + (to.X - from.X) * 0.85f; x += 6)
            {
                var edge = EdgePoint(from, to, x);
                var y = (int)Math.Ceiling(edge.Y) + 2;
                samples++;
                if (withReflection.GetPixel(x, y).Alpha > 30 && without.GetPixel(x, y).Alpha == 0)
                    covered++;
            }
            Check.That(samples > 20 && covered == samples, $"Beautify: {tilt} reflection touches the bottom edge along its whole length ({covered}/{samples} samples)");

            var middle = (int)((from.X + to.X) / 2);
            var firstRow = withReflection.GetPixel(middle, (int)Math.Ceiling(EdgePoint(from, to, middle).Y) + 2);
            Check.That(firstRow.Red > firstRow.Blue + 40, "Beautify: the " + tilt + " reflection starts with the mirrored bottom band (red) of the capture");
            var farRow = withReflection.GetPixel(middle, (int)(EdgePoint(from, to, middle).Y + plan.ReflectionExtent * 0.9f));
            Check.That(farRow.Alpha < firstRow.Alpha / 2, "Beautify: the " + tilt + " reflection fades out downward");
            Check.That(without.GetPixel(middle, (int)Math.Ceiling(EdgePoint(from, to, middle).Y) + 2).Alpha == 0, "Beautify: without a reflection nothing is drawn under the card");
        }
        var flat = BeautifyGeometry.Plan(600, 360, Bare with { Tilt = BeautifyTilt.None, Reflection = true });
        Check.That(!flat.Reflection && flat.ReflectionExtent == 0, "Beautify: a reflection needs a 3D tilt");
    }

    private static (int Top, int Bottom) VisibleRows(SKBitmap bitmap, byte threshold)
    {
        int top = -1, bottom = -1;
        for (var y = 0; y < bitmap.Height && top < 0; y++)
            for (var x = 0; x < bitmap.Width; x += 3)
                if (bitmap.GetPixel(x, y).Alpha > threshold) { top = y; break; }
        for (var y = bitmap.Height - 1; y >= 0 && bottom < 0; y--)
            for (var x = 0; x < bitmap.Width; x += 3)
                if (bitmap.GetPixel(x, y).Alpha > threshold) { bottom = y; break; }
        return (top, bitmap.Height - 1 - bottom);
    }

    private static void TiltBalance()
    {
        using var source = Sample(1160, 720);
        foreach (var preset in BeautifyStyle.Presets.Skip(3))
        {
            var style = preset.Style with { Background = BeautifyBackground.Transparent, Shadow = BeautifyShadow.None };
            var plan = BeautifyGeometry.Plan(1160, 720, style);
            var bounds = plan.CardBounds;
            var top = bounds.Top;
            var bottom = plan.Height - (bounds.Bottom + plan.ReflectionExtent);
            Check.That(top / bottom is > 0.85f and < 1.18f, $"Beautify: {preset.Key} has the same space above and below (planned {top:0}/{bottom:0})");
            Check.That(top < plan.Height * 0.2f && plan.CardBounds.Width > plan.Width * 0.6f,
                $"Beautify: {preset.Key} does not drown the card in empty space (card is {plan.CardBounds.Width / plan.Width:P0} of the width)");

            using var result = BeautifyRenderer.Render(source, style);
            var (above, below) = VisibleRows(result, 6);
            Check.That(above >= 0 && Math.Abs(above - top) <= 6, $"Beautify: {preset.Key} draws its first row where the plan puts it ({above} vs {top:0})");
            Check.That(below >= top * 0.8f && below / (float)above < 2.2f, $"Beautify: {preset.Key} visible space below ({below}) is close to the space above ({above})");
        }
    }

    private static void RatioPlacement()
    {
        using var source = Sample(1000, 500);
        foreach (var ratio in new[] { BeautifyRatio.Wide, BeautifyRatio.Standard, BeautifyRatio.Square, BeautifyRatio.Portrait })
        {
            foreach (var tilt in new[] { BeautifyTilt.None, BeautifyTilt.Left })
            {
                var style = Bare with { Ratio = ratio, Tilt = tilt, Reflection = tilt != BeautifyTilt.None };
                var plan = BeautifyGeometry.Plan(1000, 500, style);
                var wanted = BeautifyStyle.RatioValue(ratio);
                Check.That(Math.Abs(plan.Width / (double)plan.Height - wanted) < 0.004, $"Beautify: {ratio}/{tilt} canvas has the ratio {wanted:0.00} ({plan.Width}x{plan.Height})");
                var bounds = plan.CardBounds;
                Check.That(bounds.Left >= plan.Padding - 1 && bounds.Top >= plan.Padding - 1 && bounds.Right <= plan.Width - plan.Padding + 1 &&
                    bounds.Bottom + plan.ReflectionExtent <= plan.Height - plan.Padding + 1, $"Beautify: {ratio}/{tilt} keeps the padding around the card");
                Check.That(Math.Abs(bounds.Left - (plan.Width - bounds.Right)) < 1.5f &&
                    Math.Abs(bounds.Top - (plan.Height - bounds.Bottom - plan.ReflectionExtent)) < 1.5f, $"Beautify: {ratio}/{tilt} centers the card");
            }
        }
        var square = BeautifyGeometry.Plan(1000, 500, Bare with { Ratio = BeautifyRatio.Square });
        Check.That(square.Width == square.Height && square.Width > BeautifyGeometry.Plan(1000, 500, Bare).Width - 1, "Beautify: a wide capture on a square canvas grows only in height");
        var portrait = BeautifyGeometry.Plan(300, 900, Bare with { Ratio = BeautifyRatio.Wide });
        Check.That(portrait.Width > portrait.Height && portrait.CardBounds.Height + 2 * portrait.Padding <= portrait.Height + 1,
            "Beautify: a tall capture on a wide canvas grows only in width");
    }

    private static void SmallImage()
    {
        var plan = BeautifyGeometry.Plan(150, 100, BeautifyStyle.Presets[3].Style);
        Check.That(plan.Tilt == BeautifyTilt.None && !plan.Reflection, "Beautify: a capture under 200 px has no 3D view");
        Check.That(plan.Padding >= 16, "Beautify: a tiny capture still gets a minimum margin");
        Check.That(BeautifyGeometry.Plan(200, 100, BeautifyStyle.Presets[3].Style).Tilt == BeautifyTilt.Left, "Beautify: 200 px is big enough for 3D");
        Check.That(BeautifyGeometry.Plan(100, 190, BeautifyStyle.Presets[3].Style).Tilt == BeautifyTilt.None && !BeautifyGeometry.TiltAllowed(199, 199) &&
            BeautifyGeometry.TiltAllowed(200, 10), "Beautify: the 3D limit looks at the long side");
        var preview = BeautifyGeometry.Plan(120, 70, BeautifyStyle.Presets[3].Style, 1, referenceWidth: 1000);
        Check.That(preview.Tilt == BeautifyTilt.Left, "Beautify: a small preview copy of a large capture keeps its 3D view");
        using var tiny = Sample(150, 100);
        using var result = BeautifyRenderer.Render(tiny, BeautifyStyle.Presets[3].Style);
        Check.That(result.Width > 150 && result.Height > 100, "Beautify: a tiny capture still renders");
    }

    private static void Frames()
    {
        using var source = Sample(600, 360);
        var mac = Bare with { Frame = BeautifyFrame.MacLight, Padding = 0 };
        using var framed = BeautifyRenderer.Render(source, mac);
        Check.That(framed.Width == 600 && framed.Height == 396, "Beautify: a frame with no padding is exactly the card");
        Check.That(framed.GetPixel(300, 10) == new SKColor(0xFFECECEC), "Beautify: the macOS light bar color");
        Check.That(framed.GetPixel(20, 18) == new SKColor(0xFFFF5F57) && framed.GetPixel(40, 18) == new SKColor(0xFFFEBC2E) && framed.GetPixel(60, 18) == new SKColor(0xFF28C840),
            "Beautify: macOS traffic lights");
        Check.That(framed.GetPixel(300, 36 + 100).Alpha == 255, "Beautify: the capture starts under the bar");
        using var dark = BeautifyRenderer.Render(source, mac with { Frame = BeautifyFrame.MacDark });
        Check.That(dark.GetPixel(300, 10) == new SKColor(0xFF2D2D2F), "Beautify: the macOS dark bar color");
        using var browser = BeautifyRenderer.Render(source, mac with { Frame = BeautifyFrame.BrowserDark });
        Check.That(browser.Height == 404 && browser.GetPixel(300, 22) == new SKColor(0xFF35363A) && browser.GetPixel(300, 3) == new SKColor(0xFF202124),
            "Beautify: the browser frame has an address field");
        using var light = BeautifyRenderer.Render(source, mac with { Frame = BeautifyFrame.BrowserLight });
        Check.That(light.GetPixel(300, 22) == new SKColor(0xFFFFFFFF), "Beautify: the light browser address field is white");
        using var windows = BeautifyRenderer.Render(source, mac with { Frame = BeautifyFrame.Windows11 });
        Check.That(windows.Height == 392 && windows.GetPixel(300, 10) == new SKColor(0xFFF3F3F3), "Beautify: the Windows 11 title bar");
        var closeGlyph = false;
        for (var y = 8; y < 24 && !closeGlyph; y++)
            for (var x = 600 - 30; x < 600 - 16; x++)
                if (windows.GetPixel(x, y).Red < 120) { closeGlyph = true; break; }
        Check.That(closeGlyph, "Beautify: the Windows 11 bar has caption buttons");
    }

    private static void BackgroundsAndFlatten()
    {
        using var source = Sample(500, 300);
        var blur = BeautifyStyle.Default with { Background = BeautifyBackground.Blur, Shadow = BeautifyShadow.None };
        using var blurred = BeautifyRenderer.Render(source, blur);
        var corner = blurred.GetPixel(2, 2);
        Check.That(corner.Alpha == 255 && corner != new SKColor(BeautifyRenderer.Gradients[0][0]), "Beautify: a blurred background is made of the capture's colors");
        var side = blurred.GetPixel(2, blurred.Height / 2);
        Check.That(Math.Abs(side.Blue - 175) < 70 && side.Red < 140, "Beautify: the blurred background keeps the capture's blue-teal tint");
        using var blurAgain = BeautifyRenderer.Render(source, blur);
        Check.That(Hash(blurred) == Hash(blurAgain), "Beautify: the blurred background is deterministic");

        var transparent = Bare with { Shadow = BeautifyShadow.Medium };
        using var flat = BeautifyRenderer.Render(source, transparent, flatten: true);
        Check.That(flat.GetPixel(1, 1).Alpha == 255 && flat.GetPixel(1, 1).Red > 240, "Beautify: a flattened transparent background becomes white");
        Check.That(flat.GetPixel(flat.Width / 2, flat.Height - 12).Red < 250, "Beautify: the shadow stays visible on the white");

        using var transparentResult = BeautifyRenderer.Render(source, transparent);
        var png = SKImage.FromBitmap(transparentResult).Encode(SKEncodedImageFormat.Png, 100).ToArray();
        var white = BeautifyOutput.FlattenOnWhite(png);
        using var decoded = SKBitmap.Decode(white);
        Check.That(decoded.GetPixel(1, 1) == SKColors.White && decoded.AlphaType == SKAlphaType.Opaque, "Beautify: FlattenOnWhite composites an encoded picture on white");
        Check.That(BeautifyOutput.IsOpaqueFormat("jpg") && BeautifyOutput.IsOpaqueFormat("x.JPEG") && BeautifyOutput.IsOpaqueFormat("a.bmp") &&
            !BeautifyOutput.IsOpaqueFormat("png") && !BeautifyOutput.IsOpaqueFormat("a.gif"), "Beautify: JPEG and BMP are the formats without alpha");
        Check.That(BeautifyOutput.HasTransparentBackground(transparent) && !BeautifyOutput.HasTransparentBackground(BeautifyStyle.Default),
            "Beautify: only the transparent background needs flattening");

        var scaled = BeautifyOutput.RenderPng(source, BeautifyStyle.Default with { Scale = 2 });
        using var scaledBitmap = SKBitmap.Decode(scaled);
        var plan = BeautifyGeometry.Plan(500, 300, BeautifyStyle.Default with { Scale = 2 }, 2);
        Check.That(scaledBitmap.Width == plan.Width && scaledBitmap.Height == plan.Height && plan.Width > 1000, "Beautify: RenderPng honors the 2x scale");
    }

    private static void Cancellation()
    {
        using var source = Sample(800, 500);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Check.Throws<OperationCanceledException>(() => BeautifyRenderer.Render(source, BeautifyStyle.Presets[3].Style, cancellation: cancelled.Token),
            "Beautify: a canceled render stops");
        var plan = BeautifyGeometry.Plan(800, 500, BeautifyStyle.Default);
        using var wrong = new SKBitmap(10, 10, SKColorType.Bgra8888, SKAlphaType.Premul);
        Check.Throws<ArgumentException>(() => BeautifyRenderer.RenderInto(wrong, source, BeautifyStyle.Default, plan), "Beautify: the target must match the plan");
    }

    private static void Performance()
    {
        using var source = Sample(3840, 2160);
        BeautifyRenderer.Render(source, BeautifyStyle.Default).Dispose();
        foreach (var preset in new[] { BeautifyStyle.Presets[0], BeautifyStyle.Presets[3], BeautifyStyle.Presets[5] })
        {
            var watch = Stopwatch.StartNew();
            using var result = BeautifyRenderer.Render(source, preset.Style);
            watch.Stop();
            Console.WriteLine($"MEASURE 4K 1x {preset.Key}: {watch.ElapsedMilliseconds} ms ({result.Width}x{result.Height})");
            if (watch.ElapsedMilliseconds > 1500)
                Console.WriteLine($"WARN 4K render of {preset.Key} took {watch.ElapsedMilliseconds} ms (limit 1500 ms on the reference PC)");
            Check.That(result.Width > 3840 && result.Height > 2160, "Beautify: a 4K capture renders (" + preset.Key + ")");
        }
        using var preview = source.Resize(new SKImageInfo(1280, 720, SKColorType.Bgra8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.Mitchell));
        foreach (var preset in BeautifyStyle.Presets)
        {
            var watch = Stopwatch.StartNew();
            using var result = BeautifyRenderer.Render(preview, preset.Style, 1, referenceWidth: 3840);
            watch.Stop();
            Console.WriteLine($"MEASURE preview (1280 px copy of 4K) {preset.Key}: {watch.ElapsedMilliseconds} ms ({result.Width}x{result.Height})");
        }
        var doubled = Stopwatch.StartNew();
        using (var large = BeautifyRenderer.Render(source, BeautifyStyle.Presets[1].Style, 2))
            Console.WriteLine($"MEASURE 4K 2x macos (limit applies): {doubled.ElapsedMilliseconds} ms ({large.Width}x{large.Height})");
    }
}
