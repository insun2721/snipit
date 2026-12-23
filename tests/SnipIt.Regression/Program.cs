using System.Drawing;
using SnipIt.Utils;

var directory = Directory.CreateTempSubdirectory("SnipIt-regression-");
try
{
    var near = HighlighterStroke.Align([new PointF(10, 20), new PointF(100, 23)], false);
    Check(near[1].Y == 20, "Highlighter gently snaps nearly horizontal strokes");
    var free = HighlighterStroke.Align([new PointF(10, 20), new PointF(100, 60)], false);
    Check(free[1].Y == 60, "Highlighter preserves deliberate freehand strokes");
    Check(HighlighterStroke.Align(free, true)[1].Y == 20, "Shift locks the highlighter horizontally");

    var image = new RectangleF(10, 10, 200, 100);
    Check(SquareDrag.End(new PointF(20, 20), new PointF(80, 40), image) == new PointF(80, 80), "A square drag follows its longer side");
    Check(SquareDrag.End(new PointF(100, 60), new PointF(70, 50), image) == new PointF(70, 30), "A square drag keeps its direction");
    Check(SquareDrag.End(new PointF(20, 60), new PointF(200, 70), image) == new PointF(70, 110), "A square drag stops at the image edge");

    await UpdateTests.RunAsync(directory.FullName, args.Contains("--live-update", StringComparer.Ordinal));
    Console.WriteLine("All SnipIt regression checks passed.");
}
finally
{
    directory.Delete(recursive: true);
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}
