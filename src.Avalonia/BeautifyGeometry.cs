using SkiaSharp;

namespace SnipIt.Desktop;

// Where everything of a beautified image goes, worked out without drawing anything so it can be tested on its own.
internal sealed record BeautifyPlan
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    // Output pixels per pixel of the source image; lower than asked when the 8192 px limit applies.
    public required float Scale { get; init; }
    public required bool ScaleReduced { get; init; }
    public required int CardWidth { get; init; }
    public required int CardHeight { get; init; }
    public required int FrameHeight { get; init; }
    // Output pixels per pixel of the original capture, for sizes given in original pixels (frame bar, corners, shadow).
    public required float Unit { get; init; }
    public required float Radius { get; init; }
    public required float Padding { get; init; }
    public required BeautifyTilt Tilt { get; init; }
    public required bool Reflection { get; init; }
    public required float ReflectionExtent { get; init; }
    // Card corners (top left, top right, bottom right, bottom left) in output pixels.
    public required SKPoint[] Card { get; init; }
    // The same corners mirrored in the floor plane under the card's lowest edge.
    public required SKPoint[] Mirror { get; init; }

    public SKRect CardBounds => BeautifyGeometry.Bounds(Card);
}

internal sealed record BeautifyProjection(SKPoint[] Card, SKPoint[] Mirror);

internal static class BeautifyGeometry
{
    internal const int MaxSide = 8192;
    // Below this long side (in original pixels) the card is too small for a believable 3D view.
    internal const int MinTiltSide = 200;
    internal const float ReflectionShare = 0.3f;

    internal static bool TiltAllowed(int width, int height) => Math.Max(width, height) >= MinTiltSide;

    internal static int FrameBar(BeautifyFrame frame) => frame switch
    {
        BeautifyFrame.MacLight or BeautifyFrame.MacDark => 36,
        BeautifyFrame.BrowserLight or BeautifyFrame.BrowserDark => 44,
        BeautifyFrame.Windows11 => 32,
        _ => 0
    };

    // Pitch (X), yaw (Y) and in-plane roll (Z) in degrees.
    internal static (float Pitch, float Yaw, float Roll) Angles(BeautifyTilt tilt) => tilt switch
    {
        BeautifyTilt.Left => (8, 22, 0),
        BeautifyTilt.Right => (8, -22, 0),
        BeautifyTilt.Top => (-32, 0, 0),
        BeautifyTilt.Isometric => (48, 0, -28),
        _ => (0, 0, 0)
    };

    // Rotates the card around its center in 3D and projects it through a pinhole camera. Both quads are relative to the center.
    // The reflection is the card mirrored in the horizontal floor plane through its lowest point, so it starts exactly
    // on the card's bottom edge instead of at a gap a flat 2D flip would leave.
    internal static BeautifyProjection Project(float width, float height, BeautifyTilt tilt)
    {
        var (pitch, yaw, roll) = Angles(tilt);
        float rx = pitch * MathF.PI / 180, ry = yaw * MathF.PI / 180, rz = roll * MathF.PI / 180;
        var focal = Math.Max(width, height) * 2.2f;
        (float X, float Y)[] corners = [(-width / 2, -height / 2), (width / 2, -height / 2), (width / 2, height / 2), (-width / 2, height / 2)];
        var solid = new (float X, float Y, float Z)[4];
        for (var index = 0; index < 4; index++)
        {
            float x = corners[index].X, y = corners[index].Y, z = 0;
            (x, y) = (x * MathF.Cos(rz) - y * MathF.Sin(rz), x * MathF.Sin(rz) + y * MathF.Cos(rz));
            (y, z) = (y * MathF.Cos(rx) - z * MathF.Sin(rx), y * MathF.Sin(rx) + z * MathF.Cos(rx));
            (x, z) = (x * MathF.Cos(ry) + z * MathF.Sin(ry), -x * MathF.Sin(ry) + z * MathF.Cos(ry));
            solid[index] = (x, y, z);
        }
        var floor = solid.Max(point => point.Y);
        SKPoint At(float x, float y, float z)
        {
            var k = focal / (focal + z);
            return new SKPoint(x * k, y * k);
        }
        return new BeautifyProjection(
            [.. solid.Select(point => At(point.X, point.Y, point.Z))],
            [.. solid.Select(point => At(point.X, 2 * floor - point.Y, point.Z))]);
    }

    internal static SKRect Bounds(IReadOnlyList<SKPoint> points)
    {
        float left = points[0].X, top = points[0].Y, right = left, bottom = top;
        foreach (var point in points)
        {
            left = Math.Min(left, point.X);
            top = Math.Min(top, point.Y);
            right = Math.Max(right, point.X);
            bottom = Math.Max(bottom, point.Y);
        }
        return new SKRect(left, top, right, bottom);
    }

    // Homography that maps the rectangle (0, 0, width, height) onto the quad (top left, top right, bottom right, bottom left).
    internal static SKMatrix QuadMatrix(float width, float height, SKPoint[] quad)
    {
        float x0 = quad[0].X, y0 = quad[0].Y, x1 = quad[1].X, y1 = quad[1].Y, x2 = quad[2].X, y2 = quad[2].Y, x3 = quad[3].X, y3 = quad[3].Y;
        float dx1 = x1 - x2, dx2 = x3 - x2, dx3 = x0 - x1 + x2 - x3;
        float dy1 = y1 - y2, dy2 = y3 - y2, dy3 = y0 - y1 + y2 - y3;
        float g = 0, h = 0;
        if (MathF.Abs(dx3) > 1e-4f || MathF.Abs(dy3) > 1e-4f)
        {
            var denominator = dx1 * dy2 - dx2 * dy1;
            g = (dx3 * dy2 - dx2 * dy3) / denominator;
            h = (dx1 * dy3 - dx3 * dy1) / denominator;
        }
        var square = new SKMatrix
        {
            ScaleX = x1 - x0 + g * x1, SkewX = x3 - x0 + h * x3, TransX = x0,
            SkewY = y1 - y0 + g * y1, ScaleY = y3 - y0 + h * y3, TransY = y0,
            Persp0 = g, Persp1 = h, Persp2 = 1
        };
        return square.PreConcat(SKMatrix.CreateScale(1 / width, 1 / height));
    }

    // referenceWidth is the width of the original capture when the source is a smaller copy of it (the preview), 0 otherwise.
    internal static BeautifyPlan Plan(int sourceWidth, int sourceHeight, BeautifyStyle style, float scale = 1, int referenceWidth = 0)
    {
        if (sourceWidth < 1 || sourceHeight < 1)
            throw new ArgumentOutOfRangeException(nameof(sourceWidth), "The image is empty.");
        style = style.Normalized();
        var requested = scale = float.IsFinite(scale) && scale > 0 ? scale : 1;
        var reference = referenceWidth > 0 ? referenceWidth : sourceWidth;
        var referenceLong = Math.Max(reference, (int)Math.Round(sourceHeight * (double)reference / sourceWidth));
        var tilt = TiltAllowed(reference, (int)Math.Round(sourceHeight * (double)reference / sourceWidth)) ? style.Tilt : BeautifyTilt.None;
        var reflection = style.Reflection && tilt != BeautifyTilt.None;

        for (var attempt = 0; ; attempt++)
        {
            var unit = scale * sourceWidth / reference;
            var frame = (int)Math.Round(FrameBar(style.Frame) * unit);
            var cardWidth = Math.Max(1, (int)Math.Round(sourceWidth * scale));
            var cardHeight = Math.Max(1, (int)Math.Round(sourceHeight * scale)) + frame;
            var radius = Math.Min(style.Radius * unit, Math.Min(cardWidth, cardHeight) / 4f);
            var padding = (float)(style.Padding * Math.Max(sourceWidth, sourceHeight) * scale);
            if (referenceLong < MinTiltSide)
                padding = Math.Max(padding, 16 * unit);

            SKPoint[] card, mirror;
            if (tilt == BeautifyTilt.None)
            {
                card = [new(-cardWidth / 2f, -cardHeight / 2f), new(cardWidth / 2f, -cardHeight / 2f),
                    new(cardWidth / 2f, cardHeight / 2f), new(-cardWidth / 2f, cardHeight / 2f)];
                mirror = card;
            }
            else
            {
                var projection = Project(cardWidth, cardHeight, tilt);
                (card, mirror) = (projection.Card, projection.Mirror);
            }
            var bounds = Bounds(card);
            var extent = reflection ? bounds.Height * ReflectionShare : 0;
            var innerWidth = bounds.Width + 2 * padding;
            var innerHeight = bounds.Height + extent + 2 * padding;
            var ratio = (float)BeautifyStyle.RatioValue(style.Ratio);
            var width = innerWidth;
            var height = innerHeight;
            if (ratio > 0)
            {
                width = Math.Max(innerWidth, innerHeight * ratio);
                height = width / ratio;
            }
            var canvasWidth = Math.Max(1, (int)Math.Ceiling(width - 1e-3));
            var canvasHeight = Math.Max(1, (int)Math.Ceiling(height - 1e-3));

            var longest = Math.Max(canvasWidth, canvasHeight);
            if (longest > MaxSide && attempt < 4)
            {
                scale *= MaxSide / (float)longest * 0.999f;
                continue;
            }
            canvasWidth = Math.Min(canvasWidth, MaxSide);
            canvasHeight = Math.Min(canvasHeight, MaxSide);

            // The card and its reflection sit in the middle of the canvas, whatever the ratio.
            var offset = tilt == BeautifyTilt.None
                ? new SKPoint(MathF.Round((canvasWidth - bounds.Width) / 2) - bounds.Left, MathF.Round((canvasHeight - bounds.Height - extent) / 2) - bounds.Top)
                : new SKPoint((canvasWidth - bounds.Width) / 2 - bounds.Left, (canvasHeight - bounds.Height - extent) / 2 - bounds.Top);
            return new BeautifyPlan
            {
                Width = canvasWidth,
                Height = canvasHeight,
                Scale = scale,
                ScaleReduced = scale < requested * 0.9995f,
                CardWidth = cardWidth,
                CardHeight = cardHeight,
                FrameHeight = frame,
                Unit = unit,
                Radius = radius,
                Padding = padding,
                Tilt = tilt,
                Reflection = reflection,
                ReflectionExtent = extent,
                Card = [.. card.Select(point => point + offset)],
                Mirror = [.. mirror.Select(point => point + offset)]
            };
        }
    }
}
