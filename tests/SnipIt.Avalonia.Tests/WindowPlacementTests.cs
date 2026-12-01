using Avalonia;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

internal static class WindowPlacementTests
{
    private static readonly Size Minimum = new(640, 420);
    private static readonly ScreenArea Main = new(new PixelRect(0, 0, 1920, 1040), 1);
    // 2560x1400 px at 200% = 1280x700 DIP, to the right of the main screen.
    private static readonly ScreenArea Second = new(new PixelRect(1920, 0, 2560, 1400), 2);

    internal static void Run()
    {
        InsideScreen();
        PartiallyVisible();
        OutsideAllScreens();
        MissingOrInvalidValues();
        SizeLimits();
        MixedScaling();
        MinimizedCoordinates();
    }

    private static WindowPlacementResult? Resolve(IReadOnlyList<ScreenArea> screens, int? x, int? y, double? width, double? height) =>
        WindowPlacement.Resolve(screens, screens.Count > 0 ? screens[0] : null, x, y, width, height, Minimum);

    private static void InsideScreen()
    {
        var result = Resolve([Main], 100, 80, 900, 600);
        Check.That(result is { Position: { X: 100, Y: 80 } } && result.Value.Size == new Size(900, 600),
            "Placement: a window inside the screen keeps position and size");
    }

    private static void PartiallyVisible()
    {
        // The title strip needs at least 96 px of width and 24 px of height on screen.
        Check.That(Resolve([Main], 1920 - 100, 50, 900, 600) is { Position: { X: 1820 } }, "Placement: 100 px of title strip visible on the right edge is kept");
        Check.That(Resolve([Main], 1920 - 90, 50, 900, 600) is { Position: null }, "Placement: 90 px of title strip visible is centered instead");
        Check.That(Resolve([Main], 50, -10, 900, 600) is { Position: { Y: -10 } }, "Placement: 30 px of title strip visible above the top edge is kept");
        Check.That(Resolve([Main], 50, -20, 900, 600) is { Position: null }, "Placement: 20 px of title strip visible above the top edge is centered instead");
        Check.That(Resolve([Main], 50, 1040 - 24, 900, 600) is { Position: { Y: 1016 } }, "Placement: 24 px of title strip visible at the bottom edge is kept");
        Check.That(Resolve([Main], 50, 1040 - 23, 900, 600) is { Position: null }, "Placement: 23 px of title strip visible at the bottom edge is centered instead");
        Check.That(Resolve([Main], -804, 100, 900, 600) is { Position: { X: -804 } }, "Placement: 96 px visible on the left edge is the minimum and is kept");
        Check.That(Resolve([Main], -805, 100, 900, 600) is { Position: null }, "Placement: 95 px visible on the left edge is centered instead");
    }

    private static void OutsideAllScreens()
    {
        foreach (var (x, y) in new[] { (99999, 99999), (-5000, -5000), (99999, 100), (100, -99999), (int.MaxValue, int.MinValue) })
        {
            var result = Resolve([Main, Second], x, y, 900, 600);
            Check.That(result is { Position: null } && result.Value.Size == new Size(900, 600),
                $"Placement: ({x}, {y}) is off every screen -> centered with the saved size");
        }
    }

    private static void MissingOrInvalidValues()
    {
        var onlyX = Resolve([Main], 100, null, 900, 600);
        Check.That(onlyX is { Position: null } && onlyX.Value.Size == new Size(900, 600), "Placement: X without Y restores size and centers");
        var onlyY = Resolve([Main], null, 100, 900, 600);
        Check.That(onlyY is { Position: null } && onlyY.Value.Size == new Size(900, 600), "Placement: Y without X restores size and centers");
        Check.That(Resolve([Main], 100, 100, null, 600) is null && Resolve([Main], 100, 100, 900, null) is null,
            "Placement: a missing width or height restores nothing");
        foreach (var bad in new[] { 0d, -1, -900, 0.5, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            Check.That(Resolve([Main], 100, 100, bad, 600) is null, $"Placement: width {bad} restores nothing");
            Check.That(Resolve([Main], 100, 100, 900, bad) is null, $"Placement: height {bad} restores nothing");
        }
        Check.That(Resolve([], 100, 100, 900, 600) is { Position: null } fallback && fallback.Size == new Size(900, 600),
            "Placement: no screens known -> centered, size unchanged");
    }

    private static void SizeLimits()
    {
        var huge = Resolve([Main], 0, 0, 5000, 3000);
        Check.That(huge is { Position: { X: 0, Y: 0 } } && huge.Value.Size == new Size(1920, 1040),
            "Placement: a window larger than the screen is shrunk to the working area");
        var offScreenHuge = Resolve([Main], 99999, 0, 5000, 3000);
        Check.That(offScreenHuge is { Position: null } && offScreenHuge.Value.Size == new Size(1920, 1040),
            "Placement: an off-screen oversized window is centered and shrunk to the primary working area");
        Check.That(Resolve([Main], 10, 10, 100, 100)?.Size == Minimum, "Placement: tiny saved sizes are raised to the window minimum");
        Check.That(WindowPlacement.FitToScreen(new Size(900, 600), new ScreenArea(new PixelRect(0, 0, 400, 300), 1), Minimum) == Minimum,
            "Placement: a screen smaller than the minimum never shrinks the window below the minimum");
    }

    private static void MixedScaling()
    {
        var screens = new[] { Main, Second };
        var onSecond = Resolve(screens, 2000, 100, 900, 1000);
        Check.That(onSecond is { Position: { X: 2000, Y: 100 } } && onSecond.Value.Size == new Size(900, 700),
            "Placement: on a 200% screen the size is limited by the DIP working area (1280x700)");
        // 200% needs 192 physical px of title strip.
        Check.That(Resolve(screens, 4480 - 200, 100, 900, 600) is { Position: { X: 4280 } }, "Placement: 200 px visible on a 200% screen is kept");
        Check.That(Resolve(screens, 4480 - 150, 100, 900, 600) is { Position: null }, "Placement: 150 px visible on a 200% screen is centered instead");
        Check.That(WindowPlacement.FindVisibleScreen(screens, new PixelPoint(100, 100), 900) == Main
            && WindowPlacement.FindVisibleScreen(screens, new PixelPoint(2500, 100), 900) == Second
            && WindowPlacement.FindVisibleScreen(screens, new PixelPoint(-3000, 100), 900) is null,
            "Placement: the screen that shows the title strip is found per position");
        var spanning = Resolve(screens, 1500, 100, 900, 600);
        Check.That(spanning is { Position: { X: 1500 } } && spanning.Value.Size == new Size(900, 600),
            "Placement: a window spanning two screens keeps its position");
    }

    private static void MinimizedCoordinates()
    {
        Check.That(!WindowPlacement.IsPersistable(new PixelPoint(-32000, -32000)), "Placement: the minimized position (-32000, -32000) is not persisted");
        Check.That(!WindowPlacement.IsPersistable(new PixelPoint(-32000, 100)) && !WindowPlacement.IsPersistable(new PixelPoint(100, -32000)),
            "Placement: a single minimized coordinate is not persisted");
        Check.That(WindowPlacement.IsPersistable(new PixelPoint(-1900, 100)) && WindowPlacement.IsPersistable(new PixelPoint(100, 100)),
            "Placement: ordinary positions, including monitors to the left, are persisted");
    }
}
