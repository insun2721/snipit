using Avalonia;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

internal static class OverlayPlacementTests
{
    private static readonly ScreenArea Left = new(new PixelRect(0, 0, 1920, 1040), 1);
    private static readonly ScreenArea Right = new(new PixelRect(1920, 100, 2560, 1340), 2);

    internal static void Run()
    {
        PickingScreens();
        CardPosition();
        PinPlacement();
        Reachable();
        Zoom();
    }

    private static void PickingScreens()
    {
        ScreenArea[] screens = [Left, Right];
        Check.Equal(Right, OverlayPlacement.PickScreen(screens, new PixelPoint(2500, 300), Left)!.Value, "Card screen: the cursor on the second screen picks it");
        Check.Equal(Left, OverlayPlacement.PickScreen(screens, new PixelPoint(10, 10), Right)!.Value, "Card screen: the cursor on the first screen picks it");
        Check.Equal(Left, OverlayPlacement.PickScreen(screens, new PixelPoint(1000, 1060), Right)!.Value, "Card screen: the cursor over the taskbar picks the nearest screen");
        Check.Equal(Right, OverlayPlacement.PickScreen(screens, new PixelPoint(2500, 50), Left)!.Value, "Card screen: a point above the second screen's work area picks it");
        Check.Equal(Right, OverlayPlacement.PickScreen(screens, null, Right)!.Value, "Card screen: without a cursor the primary screen is used");
        Check.Equal(Left, OverlayPlacement.PickScreen(screens, null, null)!.Value, "Card screen: without cursor and primary the first screen is used");
        Check.That(OverlayPlacement.PickScreen([], new PixelPoint(1, 1), null) is null, "Card screen: no screens at all gives nothing");
    }

    private static void CardPosition()
    {
        var size = new Size(QuickCardWindow.CardWidth + 24, 250);
        var position = OverlayPlacement.CardTopLeft(Left, size, QuickCardWindow.EdgeGap);
        Check.Equal(new PixelPoint(1920 - 308, 1040 - 254), position, "Card position: bottom right of the work area, 4 DIPs in");
        Check.That(position.X + (int)size.Width <= Left.WorkingArea.Right && position.Y + (int)size.Height <= Left.WorkingArea.Bottom,
            "Card position: the card lies inside the work area");

        var second = OverlayPlacement.CardTopLeft(Right, size, QuickCardWindow.EdgeGap);
        Check.Equal(new PixelPoint(1920 + 2560 - 616, 100 + 1340 - 508), second, "Card position: a scaled screen uses its own scale and offset");
        Check.Equal(new PixelPoint(0, 0), OverlayPlacement.CardTopLeft(Left, new Size(5000, 5000), 4), "Card position: a card larger than the screen sticks to the top left");
        Check.Equal(new PixelPoint(1612, 916), OverlayPlacement.CardTopLeft(Left, new Size(304, 120), 4), "Card position: a shorter card sits lower, anchored to the bottom");
    }

    private static void PinPlacement()
    {
        ScreenArea[] screens = [Left, Right];
        var size = new PixelSize(424, 324);
        Check.Equal(new PixelPoint(88, 188), OverlayPlacement.PinTopLeft(screens, Left, new PixelPoint(100, 200), null, size, 12),
            "Pin position: at the captured spot, moved by the shadow margin");
        Check.Equal(new PixelPoint(1920 - 424, 188), OverlayPlacement.PinTopLeft(screens, Left, new PixelPoint(1800, 200), null, size, 12),
            "Pin position: a capture at the screen edge is pulled back inside");
        Check.Equal(new PixelPoint(0, 0), OverlayPlacement.PinTopLeft(screens, Left, new PixelPoint(2, 3), null, size, 12),
            "Pin position: never above or left of the work area");
        Check.Equal(new PixelPoint(988, 1040 - 324), OverlayPlacement.PinTopLeft(screens, Left, new PixelPoint(1000, 1500), null, size, 12),
            "Pin position: a capture below the screen is pulled back to the bottom");
        Check.Equal(new PixelPoint(800 - 212, 500 - 162), OverlayPlacement.PinTopLeft(screens, Left, null, new PixelPoint(800, 500), size, 12),
            "Pin position: without an origin the pin is centered on the cursor");
        Check.Equal(new PixelPoint(1920 - 424, 1040 - 324), OverlayPlacement.PinTopLeft(screens, Left, null, new PixelPoint(1915, 1035), size, 12),
            "Pin position: centered on a cursor at the corner, then clamped inside");
        Check.Equal(new PixelPoint((1920 - 424) / 2, (1040 - 324) / 2), OverlayPlacement.PinTopLeft(screens, Left, null, null, size, 12),
            "Pin position: with nothing known the pin is centered on the primary screen");
        var onSecond = OverlayPlacement.PinTopLeft(screens, Left, null, new PixelPoint(3000, 600), size, 24);
        Check.That(Right.WorkingArea.Contains(onSecond) && Right.WorkingArea.Contains(new PixelPoint(onSecond.X + size.Width - 1, onSecond.Y + size.Height - 1)),
            "Pin position: a cursor on the second screen keeps the pin on that screen");
        Check.Equal(new PixelPoint(0, 0), OverlayPlacement.PinTopLeft(screens, Left, null, new PixelPoint(500, 500), new PixelSize(5000, 5000), 12),
            "Pin position: a pin larger than the screen sticks to the top left");
    }

    private static void Reachable()
    {
        ScreenArea[] screens = [Left, Right];
        var size = new PixelSize(300, 200);
        Check.Equal(new PixelPoint(500, 500), OverlayPlacement.KeepReachable(screens, new PixelPoint(500, 500), size, 48), "Reachable: a window on screen stays");
        Check.Equal(new PixelPoint(-200, 500), OverlayPlacement.KeepReachable(screens, new PixelPoint(-200, 500), size, 48),
            "Reachable: a window partly off screen stays when 48 px are visible");
        var pulled = OverlayPlacement.KeepReachable(screens, new PixelPoint(-290, 500), size, 48);
        Check.That(pulled.X == -252 && pulled.Y == 500, "Reachable: a window with less than 48 px visible is pulled back so 48 px show");
        var below = OverlayPlacement.KeepReachable([Left], new PixelPoint(500, 3000), size, 48);
        Check.That(below.Y == 1040 - 48, "Reachable: a window far below keeps its top 48 px on screen");
        Check.Equal(new PixelPoint(5, 5), OverlayPlacement.KeepReachable([], new PixelPoint(5, 5), size, 48), "Reachable: without screens nothing changes");
    }

    private static void Zoom()
    {
        Check.Equal(0.1, PinZoom.Clamp(0.001), "Pin zoom: not below 10 %");
        Check.Equal(4.0, PinZoom.Clamp(99), "Pin zoom: not above 400 %");
        Check.Equal(1.0, PinZoom.Clamp(double.NaN), "Pin zoom: a broken value means 100 %");
        Check.That(Math.Abs(PinZoom.Step(1, 1) - 1.1) < 1e-9 && Math.Abs(PinZoom.Step(1, -1) - 1 / 1.1) < 1e-9, "Pin zoom: one wheel notch is 10 %");
        Check.Equal(4.0, PinZoom.Step(3.9, 5), "Pin zoom: zooming in stops at 400 %");
        Check.Equal(0.1, PinZoom.Step(0.11, -5), "Pin zoom: zooming out stops at 10 %");
        var area = new PixelRect(0, 0, 1920, 1040);
        Check.Equal(1.0, PinZoom.Initial(new PixelSize(800, 600), area, 12), "Pin zoom: an image that fits opens at 100 %");
        var big = PinZoom.Initial(new PixelSize(4000, 2000), area, 12);
        Check.That(big < 1 && 4000 * big + 24 <= 1920 && 2000 * big + 24 <= 1040, "Pin zoom: a large image opens reduced to fit the screen");
        Check.Equal(0.1, PinZoom.Initial(new PixelSize(100000, 100000), area, 12), "Pin zoom: the initial zoom is never below 10 %");
        Check.Equal(1.0, PinZoom.Initial(new PixelSize(0, 0), area, 12), "Pin zoom: an empty image opens at 100 %");

        var origin = new PixelPoint(100, 100);
        var pointer = new PixelPoint(200, 150);
        var zoomed = PinZoom.ZoomedOrigin(origin, pointer, 1, 2);
        Check.Equal(new PixelPoint(0, 50), zoomed, "Pin zoom: the image grows around the pointer");
        Check.Equal(origin, PinZoom.ZoomedOrigin(zoomed, pointer, 2, 1), "Pin zoom: zooming back restores the origin");
        Check.Equal(origin, PinZoom.ZoomedOrigin(origin, pointer, 1, 1), "Pin zoom: no change in zoom, no change in position");
    }
}
