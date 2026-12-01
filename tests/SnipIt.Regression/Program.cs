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
