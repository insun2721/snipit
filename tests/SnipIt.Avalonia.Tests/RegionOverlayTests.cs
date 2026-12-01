using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Fourth step: the region selection overlay (window detection, keys, HEX copy, adjusting) and delayed capture.
// The pure parts are tested as functions and as a state machine; the window runs headless with injected seams, so the
// real screen, cursor and clipboard are never touched. One entry for the runner.
internal static class RegionOverlayTests
{
    internal static void Run()
    {
        Geometry();
        Conversions();
        WindowDetection();
        Selection();
        LostCapture();
        AdjustBeforeConfirm();
        ReviewFixes();
        if (OperatingSystem.IsWindows())
        {
            OverlayWindow();
            OverlayKeysAndColor();
            OverlayNegativeOrigin();
            OverlayReviewFixes();
            RegionOverlayScreenshots.Run();
        }
        DelayedCaptureTests.Run();
    }

    private static readonly PixelRect Desktop = new(0, 0, 1000, 800);

    private static void Geometry()
    {
        Check.Equal("320 × 200", OverlayGeometry.SizeText(new PixelRect(5, 5, 320, 200)), "Overlay geometry: size label is W × H in pixels");
        Check.Equal("-1920, 40", OverlayGeometry.CoordinateText(new PixelPoint(-1920, 40)), "Overlay geometry: coordinates may be negative on a left monitor");

        var label = new Size(80, 20);
        var screen = new Rect(0, 0, 1920, 1080);
        Check.Equal(new Point(100, 74), OverlayGeometry.LabelOrigin(new Rect(100, 100, 200, 100), label, screen),
            "Overlay label: sits above the selection, outside it");
        Check.Equal(new Point(100, 16), OverlayGeometry.LabelOrigin(new Rect(100, 10, 200, 100), label, screen),
            "Overlay label: no room above, so it goes inside at the top");
        Check.Equal(new Point(1840, 74), OverlayGeometry.LabelOrigin(new Rect(1900, 100, 20, 100), label, screen),
            "Overlay label: kept inside at the right screen edge");
        Check.Equal(new Point(0, 6), OverlayGeometry.LabelOrigin(new Rect(-30, 0, 50, 40), label, screen),
            "Overlay label: kept inside at the left and top edge");
        var left = new Rect(-1920, 0, 1920, 1080);
        Check.Equal(new Point(-1900, 474), OverlayGeometry.LabelOrigin(new Rect(-1900, 500, 100, 50), label, left),
            "Overlay label: works with negative coordinates (monitor left of the primary)");
        Check.Equal(new Point(-80, 474), OverlayGeometry.LabelOrigin(new Rect(-30, 500, 100, 50), label, left),
            "Overlay label: negative screen, clamped at its right edge");
        Check.Equal(new Point(0, 2), OverlayGeometry.LabelOrigin(new Rect(0, 0, 10, 10), label, new Rect(0, 0, 100, 22)),
            "Overlay label: a screen only just taller than the label still holds it");

        Check.Equal(new PixelPoint(51, 50), OverlayGeometry.MovePointer(new PixelPoint(50, 50), Key.Right, false, Desktop), "Overlay keys: arrow moves the pointer one pixel");
        Check.Equal(new PixelPoint(50, 40), OverlayGeometry.MovePointer(new PixelPoint(50, 50), Key.Up, true, Desktop), "Overlay keys: Shift moves ten pixels");
        Check.Equal(new PixelPoint(0, 0), OverlayGeometry.MovePointer(new PixelPoint(3, 0), Key.Left, true, Desktop), "Overlay keys: the pointer stops at the desktop's top left");
        Check.Equal(new PixelPoint(1000, 800), OverlayGeometry.MovePointer(new PixelPoint(995, 800), Key.Right, true, Desktop), "Overlay keys: the pointer stops at the desktop's far edge");
        var twoMonitors = new PixelRect(-1920, -200, 3840, 1280);
        Check.Equal(new PixelPoint(-1920, 10), OverlayGeometry.MovePointer(new PixelPoint(-1915, 10), Key.Left, true, twoMonitors),
            "Overlay keys: with a monitor at negative coordinates the pointer stops at the desktop's left edge");
        Check.Equal(new PixelPoint(-1, 10), OverlayGeometry.MovePointer(new PixelPoint(0, 10), Key.Left, false, twoMonitors),
            "Overlay keys: the pointer crosses from one monitor to the next (zero to negative)");

        var area = new PixelRect(100, 100, 200, 100);
        Check.Equal(new PixelRect(110, 100, 200, 100), OverlayGeometry.MoveRect(area, Key.Right, true, Desktop), "Overlay keys: Shift+arrow moves the selection ten pixels");
        Check.Equal(new PixelRect(99, 100, 200, 100), OverlayGeometry.MoveRect(area, Key.Left, false, Desktop), "Overlay keys: arrow moves the selection one pixel");
        Check.Equal(new PixelRect(0, 100, 200, 100), OverlayGeometry.MoveRect(new PixelRect(4, 100, 200, 100), Key.Left, true, Desktop), "Overlay keys: the selection stays inside the desktop (left)");
        Check.Equal(new PixelRect(800, 100, 200, 100), OverlayGeometry.MoveRect(new PixelRect(795, 100, 200, 100), Key.Right, true, Desktop), "Overlay keys: the selection stays inside the desktop (right)");
        Check.Equal(new PixelRect(100, 700, 200, 100), OverlayGeometry.MoveRect(new PixelRect(100, 695, 200, 100), Key.Down, true, Desktop), "Overlay keys: the selection stays inside the desktop (bottom)");

        Check.Equal(new PixelRect(100, 100, 201, 100), OverlayGeometry.ResizeRect(area, Key.Right, false, false, Desktop), "Overlay resize: Ctrl+Right grows the width by one");
        Check.Equal(new PixelRect(100, 100, 200, 90), OverlayGeometry.ResizeRect(area, Key.Up, true, false, Desktop), "Overlay resize: Ctrl+Shift+Up shrinks the height by ten");
        Check.Equal(new PixelRect(90, 100, 210, 100), OverlayGeometry.ResizeRect(area, Key.Left, true, true, Desktop), "Overlay resize: Alt+Shift+Left grows to the left by ten");
        Check.Equal(new PixelRect(100, 101, 200, 99), OverlayGeometry.ResizeRect(area, Key.Down, false, true, Desktop), "Overlay resize: Alt+Down shrinks from the top");
        Check.Equal(new PixelRect(100, 100, 1, 100), OverlayGeometry.ResizeRect(new PixelRect(100, 100, 5, 100), Key.Left, true, false, Desktop), "Overlay resize: never smaller than one pixel");
        Check.Equal(new PixelRect(104, 100, 1, 100), OverlayGeometry.ResizeRect(new PixelRect(100, 100, 5, 100), Key.Right, true, true, Desktop), "Overlay resize: never smaller than one pixel (left edge)");
        Check.Equal(new PixelRect(900, 100, 100, 100), OverlayGeometry.ResizeRect(new PixelRect(900, 100, 95, 100), Key.Right, true, false, Desktop), "Overlay resize: stops at the desktop edge");
        Check.Equal(new PixelRect(0, 0, 105, 100), OverlayGeometry.ResizeRect(new PixelRect(5, 0, 100, 100), Key.Left, true, true, Desktop), "Overlay resize: left edge stops at the desktop edge");

        Check.Equal(OverlayHandle.TopLeft, OverlayGeometry.HitHandle(area, new PixelPoint(98, 103), 8), "Overlay handles: top-left corner");
        Check.Equal(OverlayHandle.BottomRight, OverlayGeometry.HitHandle(area, new PixelPoint(303, 198), 8), "Overlay handles: bottom-right corner");
        Check.Equal(OverlayHandle.Top, OverlayGeometry.HitHandle(area, new PixelPoint(200, 96), 8), "Overlay handles: top edge");
        Check.Equal(OverlayHandle.Right, OverlayGeometry.HitHandle(area, new PixelPoint(305, 150), 8), "Overlay handles: right edge");
        Check.Equal(OverlayHandle.Inside, OverlayGeometry.HitHandle(area, new PixelPoint(200, 150), 8), "Overlay handles: inside");
        Check.Equal(OverlayHandle.None, OverlayGeometry.HitHandle(area, new PixelPoint(500, 500), 8), "Overlay handles: outside");
        Check.Equal(OverlayHandle.TopLeft, OverlayGeometry.HitHandle(new PixelRect(100, 100, 6, 6), new PixelPoint(101, 101), 8), "Overlay handles: a tiny area still has a clear corner");

        Check.Equal(new PixelRect(50, 100, 250, 100), OverlayGeometry.ResizeByHandle(area, OverlayHandle.Left, new PixelPoint(50, 400), Desktop), "Overlay handles: dragging the left edge changes only the width");
        Check.Equal(new PixelRect(100, 100, 250, 300), OverlayGeometry.ResizeByHandle(area, OverlayHandle.BottomRight, new PixelPoint(350, 400), Desktop), "Overlay handles: dragging a corner changes both sizes");
        Check.Equal(new PixelRect(300, 100, 100, 100), OverlayGeometry.ResizeByHandle(area, OverlayHandle.Left, new PixelPoint(400, 120), Desktop), "Overlay handles: dragging an edge past the other flips the area");
        Check.Equal(new PixelRect(100, 100, 900, 100), OverlayGeometry.ResizeByHandle(area, OverlayHandle.Right, new PixelPoint(5000, 120), Desktop), "Overlay handles: dragging beyond the desktop stops at its edge");
    }

    private static void Conversions()
    {
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
        {
            foreach (var origin in new[] { new PixelPoint(0, 0), new PixelPoint(-1920, -200), new PixelPoint(2560, 40) })
            {
                var exact = true;
                for (var pixel = -2600; pixel <= 5200 && exact; pixel++)
                {
                    var view = OverlayGeometry.ToView(new PixelRect(pixel, pixel, 1, 1), origin, scale);
                    var back = OverlayGeometry.ToPixel(view.Position, origin, scale);
                    exact = back == new PixelPoint(pixel, pixel);
                }
                Check.That(exact, $"Overlay DPI: every pixel survives view and back at {scale * 100:0}% (origin {origin.X},{origin.Y})");
            }
            Check.Equal(new PixelPoint(3, 3), OverlayGeometry.ToPixel(new Point(3 / scale, 3 / scale), default, scale),
                $"Overlay DPI: three pixels is three pixels at {scale * 100:0}%");
            var snapped = OverlayGeometry.SnapToDevice(new Rect(10.3 / scale, 20.6 / scale, 99.5 / scale, 40.2 / scale), scale);
            bool Whole(double value) => Math.Abs(value * scale - Math.Round(value * scale)) < 1e-9;
            Check.That(Whole(snapped.X) && Whole(snapped.Y) && Whole(snapped.Right) && Whole(snapped.Bottom),
                $"Overlay DPI: snapped edges fall on whole device pixels at {scale * 100:0}%");
        }
        Check.Equal(new PixelPoint(3, 3), OverlayGeometry.ToPixel(new Point(2.4, 2.4), default, 1.25),
            "Overlay DPI: 2.4 units at 125% is 3 pixels (truncating would give 2)");

        Check.Equal("#123456", OverlayGeometry.Hex(0x12, 0x34, 0x56), "Overlay HEX: red, green, blue in order");
        Check.Equal("#000000", OverlayGeometry.Hex(0, 0, 0), "Overlay HEX: black");
        Check.Equal("#FFAB09", OverlayGeometry.Hex(255, 0xAB, 9), "Overlay HEX: upper case with leading zeros");

        foreach (var scale in new[] { 1.25, 1.5, 1.75 })
        {
            var screen = new ScreenArea(new PixelRect(-1920, 0, 1920, 1040), scale);
            var origin = OverlayGeometry.CountdownOrigin(screen, new Size(224, 220), 12);
            var expectedX = -1920 + (int)Math.Round((1920 - 224 * scale) / 2);
            Check.That(origin.X == expectedX && origin.Y == (int)Math.Round(12 * scale),
                $"Countdown placement: top center of a monitor at negative coordinates, {scale * 100:0}%");
        }
    }

    private static DetectedWindow Window(int handle, int x, int y, int width, int height, string title, int process = 100) =>
        new(handle, new PixelRect(x, y, width, height), title, process);

    private static void WindowDetection()
    {
        var own = Environment.ProcessId;
        DetectedWindow[] windows =
        [
            Window(1, 100, 100, 300, 200, "Notes"),
            Window(2, 50, 50, 600, 500, "Browser"),
            Window(3, 0, 0, 1000, 800, "Maximized", process: 200),
        ];
        Check.That(OverlayGeometry.WindowAt(windows, new PixelPoint(150, 150), own)?.Title == "Notes", "Window detection: the topmost window under the pointer wins");
        Check.That(OverlayGeometry.WindowAt(windows, new PixelPoint(500, 400), own)?.Title == "Browser", "Window detection: below the top window the next one is found");
        Check.That(OverlayGeometry.WindowAt(windows, new PixelPoint(10, 10), own)?.Title == "Maximized", "Window detection: the window at the back is found last");
        Check.That(OverlayGeometry.WindowAt(windows, new PixelPoint(1500, 10), own) is null, "Window detection: no window under the pointer gives nothing");
        Check.That(OverlayGeometry.WindowAt(windows, new PixelPoint(400, 150), own)?.Title == "Browser", "Window detection: the right edge is outside the window");
        Check.That(OverlayGeometry.WindowAt(windows, new PixelPoint(100, 100), own)?.Title == "Notes", "Window detection: the left and top edge belong to the window");

        DetectedWindow[] withOwn = [Window(9, 100, 100, 300, 200, "SnipIt", own), Window(2, 50, 50, 600, 500, "Browser")];
        Check.That(OverlayGeometry.WindowAt(withOwn, new PixelPoint(150, 150), own)?.Title == "Browser", "Window detection: SnipIt's own window is excluded, what lies under it is found");
        Check.That(OverlayGeometry.WindowAt([withOwn[0]], new PixelPoint(150, 150), own) is null, "Window detection: with only its own window there is nothing to select");

        DetectedWindow[] tiny = [Window(5, 100, 100, 20, 200, "Sliver"), Window(2, 50, 50, 600, 500, "Browser")];
        Check.That(OverlayGeometry.WindowAt(tiny, new PixelPoint(105, 150), own)?.Title == "Browser", "Window detection: a window below the minimum size is skipped");

        Check.Equal(new PixelRect(0, 0, 1000, 800), OverlayGeometry.SelectionFromWindow(new PixelRect(-8, -8, 1016, 816), Desktop)!.Value,
            "Window selection: a maximized frame is cut to the desktop");
        Check.Equal(new PixelRect(100, 100, 300, 200), OverlayGeometry.SelectionFromWindow(new PixelRect(100, 100, 300, 200), Desktop)!.Value,
            "Window selection: a window on the desktop is selected as it is");
        Check.That(OverlayGeometry.SelectionFromWindow(new PixelRect(2000, 0, 300, 200), Desktop) is null, "Window selection: a window off the desktop selects nothing");

        var monitors = new PixelRect(-1920, -200, 3840, 1280);
        Check.Equal(new PixelRect(-1500, 100, 400, 300), OverlayGeometry.SelectionFromWindow(new PixelRect(-1500, 100, 400, 300), monitors)!.Value,
            "Window selection: a window on a monitor at negative coordinates keeps its negative origin");
        Check.Equal(new PixelRect(-100, 0, 300, 200), OverlayGeometry.SelectionFromWindow(new PixelRect(-100, 0, 300, 200), monitors)!.Value,
            "Window selection: a window across two monitors is selected whole");
        Check.Equal(new PixelRect(-1920, 0, 100, 200), OverlayGeometry.SelectionFromWindow(new PixelRect(-2020, 0, 200, 200), monitors)!.Value,
            "Window selection: the part left of the leftmost monitor is cut off");
    }

    private static OverlaySelection Machine(bool adjust = false, Func<PixelPoint, DetectedWindow?>? detect = null, PixelRect? desktop = null) =>
        new(desktop ?? Desktop, adjust, detect ?? (_ => null));

    private static void Selection()
    {
        // Mouse: drag to select, confirmed on release.
        var machine = Machine();
        PixelRect? confirmed = null;
        var confirmations = 0;
        machine.Confirmed += area => { confirmed = area; confirmations++; };
        machine.Move(new PixelPoint(10, 10));
        machine.Press(new PixelPoint(10, 10));
        Check.That(machine.Phase == OverlayPhase.Selecting && machine.Dragging, "Overlay selection: pressing starts a selection");
        machine.Move(new PixelPoint(110, 60));
        Check.Equal(new PixelRect(10, 10, 100, 50), machine.Current!.Value, "Overlay selection: the area follows the pointer");
        machine.Release(new PixelPoint(110, 60));
        Check.That(confirmed == new PixelRect(10, 10, 100, 50) && confirmations == 1, "Overlay selection: releasing confirms at once by default");
        machine.Release(new PixelPoint(110, 60));
        machine.HandleKey(Key.Enter, KeyModifiers.None);
        Check.Equal(1, confirmations, "Overlay selection: a confirmed overlay ignores further input");

        // Dragging back up and left gives the same area.
        machine = Machine();
        confirmed = null;
        machine.Confirmed += area => confirmed = area;
        machine.Move(new PixelPoint(200, 200));
        machine.Press(new PixelPoint(200, 200));
        machine.Move(new PixelPoint(120, 150));
        machine.Release(new PixelPoint(120, 150));
        Check.That(confirmed == new PixelRect(120, 150, 80, 50), "Overlay selection: dragging up and left selects the same kind of area");

        // The drag stays on the desktop.
        machine = Machine();
        confirmed = null;
        machine.Confirmed += area => confirmed = area;
        machine.Press(new PixelPoint(900, 700));
        machine.Move(new PixelPoint(1500, 1500));
        machine.Release(new PixelPoint(1500, 1500));
        Check.That(confirmed == new PixelRect(900, 700, 100, 100), "Overlay selection: the area stops at the desktop edge");

        // Space: start, move with arrows, Space again confirms.
        machine = Machine();
        confirmed = null;
        confirmations = 0;
        machine.Confirmed += area => { confirmed = area; confirmations++; };
        machine.Move(new PixelPoint(100, 100));
        machine.HandleKey(Key.Space, KeyModifiers.None);
        Check.That(machine.Phase == OverlayPhase.Selecting && !machine.Dragging && machine.Anchor == new PixelPoint(100, 100), "Overlay Space: starts a selection at the pointer");
        machine.HandleKey(Key.Space, KeyModifiers.None);
        Check.That(confirmations == 0 && machine.Phase == OverlayPhase.Selecting, "Overlay Space: confirming an empty selection does nothing");
        for (var step = 0; step < 5; step++)
            machine.HandleKey(Key.Right, KeyModifiers.None);
        for (var step = 0; step < 3; step++)
            machine.HandleKey(Key.Down, KeyModifiers.None);
        Check.Equal(new PixelRect(100, 100, 5, 3), machine.Current!.Value, "Overlay Space: arrow keys move the corner one pixel each");
        machine.HandleKey(Key.Right, KeyModifiers.Shift);
        Check.Equal(new PixelRect(100, 100, 15, 3), machine.Current!.Value, "Overlay Space: Shift+arrow moves it ten pixels");
        machine.HandleKey(Key.Space, KeyModifiers.None);
        Check.That(confirmed == new PixelRect(100, 100, 15, 3) && confirmations == 1, "Overlay Space: the second Space confirms the area");

        // Enter confirms the current selection while selecting.
        machine = Machine();
        confirmed = null;
        machine.Confirmed += area => confirmed = area;
        machine.Move(new PixelPoint(300, 300));
        machine.HandleKey(Key.Space, KeyModifiers.None);
        machine.HandleKey(Key.Down, KeyModifiers.Shift);
        machine.HandleKey(Key.Right, KeyModifiers.Shift);
        machine.HandleKey(Key.Enter, KeyModifiers.None);
        Check.That(confirmed == new PixelRect(300, 300, 10, 10), "Overlay Enter: confirms the selection in progress");

        // Esc cancels.
        machine = Machine();
        var cancelled = 0;
        machine.Cancelled += () => cancelled++;
        machine.HandleKey(Key.Escape, KeyModifiers.None);
        Check.That(cancelled == 1, "Overlay Esc: cancels");

        // Arrow keys move the pointer before anything is selected, from the middle if there is no pointer yet.
        machine = Machine();
        machine.HandleKey(Key.Left, KeyModifiers.None);
        Check.Equal(new PixelPoint(499, 400), machine.Pointer!.Value, "Overlay keys: without a pointer the arrows start from the middle of the desktop");
        machine.HandleKey(Key.Up, KeyModifiers.Shift);
        Check.Equal(new PixelPoint(499, 390), machine.Pointer!.Value, "Overlay keys: Shift+arrow moves the pointer ten pixels");
        machine.HandleKey(Key.Left, KeyModifiers.Control);
        Check.Equal(new PixelPoint(499, 390), machine.Pointer!.Value, "Overlay keys: Ctrl+arrow does not move the pointer when nothing is selected");

        // A window under the pointer: click = that window, none = ignored.
        var browser = Window(2, 50, 50, 600, 500, "Browser");
        machine = Machine(detect: point => OverlayGeometry.WindowAt([browser], point, Environment.ProcessId));
        confirmed = null;
        machine.Confirmed += area => confirmed = area;
        machine.Move(new PixelPoint(300, 300));
        Check.That(machine.Hover?.Title == "Browser" && machine.HoverArea == new PixelRect(50, 50, 600, 500), "Overlay window: the window under the pointer is highlighted");
        machine.Press(new PixelPoint(300, 300));
        machine.Release(new PixelPoint(301, 300));
        Check.That(confirmed == new PixelRect(50, 50, 600, 500), "Overlay window: a click without dragging confirms the window's area");

        machine = Machine(detect: point => OverlayGeometry.WindowAt([browser], point, Environment.ProcessId));
        confirmed = null;
        machine.Confirmed += area => confirmed = area;
        machine.Move(new PixelPoint(800, 700));
        Check.That(machine.Hover is null, "Overlay window: no highlight where there is no window");
        machine.Press(new PixelPoint(800, 700));
        machine.Release(new PixelPoint(800, 700));
        Check.That(confirmed is null && machine.Phase == OverlayPhase.Idle && machine.Current is null, "Overlay window: a click with no window under it is ignored");
        machine.Press(new PixelPoint(800, 700));
        machine.Move(new PixelPoint(900, 760));
        machine.Release(new PixelPoint(900, 760));
        Check.That(confirmed == new PixelRect(800, 700, 100, 60), "Overlay window: dragging still selects an area where no window is");

        machine = Machine(detect: point => OverlayGeometry.WindowAt([browser], point, Environment.ProcessId));
        confirmed = null;
        machine.Confirmed += area => confirmed = area;
        machine.Press(new PixelPoint(300, 300));
        machine.Move(new PixelPoint(340, 330));
        machine.Release(new PixelPoint(340, 330));
        Check.That(confirmed == new PixelRect(300, 300, 40, 30), "Overlay window: a drag over a window selects the dragged area, not the window");

        machine = Machine(detect: point => OverlayGeometry.WindowAt([browser], point, Environment.ProcessId));
        confirmed = null;
        machine.Confirmed += area => confirmed = area;
        machine.Press(new PixelPoint(300, 300));
        machine.Release(new PixelPoint(300 + OverlaySelection.ClickSlop - 1, 300));
        Check.That(confirmed == new PixelRect(50, 50, 600, 500), "Overlay window: a few pixels of jitter still count as a click");

        // Keys on a hovered window: Enter selects it, Space starts a selection instead.
        machine = Machine(detect: point => OverlayGeometry.WindowAt([browser], point, Environment.ProcessId));
        confirmed = null;
        machine.Confirmed += area => confirmed = area;
        machine.Move(new PixelPoint(300, 300));
        machine.HandleKey(Key.Space, KeyModifiers.None);
        Check.That(machine.Phase == OverlayPhase.Selecting && confirmed is null, "Overlay window: Space starts a selection even over a window");
        machine = Machine(detect: point => OverlayGeometry.WindowAt([browser], point, Environment.ProcessId));
        confirmed = null;
        machine.Confirmed += area => confirmed = area;
        machine.Move(new PixelPoint(800, 700));
        machine.HandleKey(Key.Enter, KeyModifiers.None);
        Check.That(confirmed is null, "Overlay window: Enter with no window and no selection does nothing");
        machine.Move(new PixelPoint(300, 300));
        machine.HandleKey(Key.Enter, KeyModifiers.None);
        Check.That(confirmed == new PixelRect(50, 50, 600, 500), "Overlay window: Enter confirms the highlighted window");

        // The highlight follows the pointer moved by keys.
        machine = Machine(detect: point => OverlayGeometry.WindowAt([browser], point, Environment.ProcessId));
        machine.Move(new PixelPoint(655, 300));
        Check.That(machine.Hover is null, "Overlay window: outside the window there is no highlight");
        for (var step = 0; step < 6; step++)
            machine.HandleKey(Key.Left, KeyModifiers.None);
        Check.That(machine.Hover?.Title == "Browser", "Overlay window: moving the pointer with the arrow keys finds the window");
    }

    private static void LostCapture()
    {
        // Mouse capture lost mid-drag drops the drag.
        var machine = Machine();
        machine.Press(new PixelPoint(10, 10));
        machine.Move(new PixelPoint(50, 50));
        machine.AbortDrag();
        Check.That(machine.Phase == OverlayPhase.Idle && machine.Current is null && !machine.Dragging, "Overlay selection: losing the mouse capture drops the drag");
    }

    private static void AdjustBeforeConfirm()
    {
        PixelRect? confirmed = null;
        var confirmations = 0;
        OverlaySelection Adjusting()
        {
            var machine = Machine(adjust: true);
            confirmed = null;
            confirmations = 0;
            machine.Confirmed += area => { confirmed = area; confirmations++; };
            machine.Press(new PixelPoint(100, 100));
            machine.Move(new PixelPoint(300, 200));
            machine.Release(new PixelPoint(300, 200));
            return machine;
        }

        var machine = Adjusting();
        Check.That(confirmations == 0 && machine.Phase == OverlayPhase.Adjusting && machine.Current == new PixelRect(100, 100, 200, 100),
            "Adjust before confirm (on): releasing the mouse does not confirm, the area can be adjusted");
        machine.HandleKey(Key.Enter, KeyModifiers.None);
        Check.That(confirmed == new PixelRect(100, 100, 200, 100) && confirmations == 1, "Adjust before confirm (on): Enter confirms");

        machine = Adjusting();
        machine.HandleKey(Key.Space, KeyModifiers.None);
        Check.That(confirmations == 1, "Adjust before confirm (on): Space confirms too");

        machine = Adjusting();
        machine.Press(new PixelPoint(200, 150), 2);
        Check.That(confirmed == new PixelRect(100, 100, 200, 100), "Adjust before confirm (on): a double-click inside confirms");

        machine = Adjusting();
        machine.Press(new PixelPoint(200, 150), 1);
        machine.Release(new PixelPoint(200, 150));
        Check.That(confirmations == 0, "Adjust before confirm (on): a single click inside does not confirm");

        machine = Adjusting();
        machine.HandleKey(Key.Right, KeyModifiers.None);
        machine.HandleKey(Key.Down, KeyModifiers.Shift);
        Check.Equal(new PixelRect(101, 110, 200, 100), machine.Current!.Value, "Adjust before confirm (on): arrows move the selection, Shift ten pixels");
        machine.HandleKey(Key.Right, KeyModifiers.Control);
        machine.HandleKey(Key.Down, KeyModifiers.Control | KeyModifiers.Shift);
        Check.Equal(new PixelRect(101, 110, 201, 110), machine.Current!.Value, "Adjust before confirm (on): Ctrl+arrow resizes from the bottom right");
        machine.HandleKey(Key.Left, KeyModifiers.Alt);
        machine.HandleKey(Key.Up, KeyModifiers.Alt | KeyModifiers.Shift);
        Check.Equal(new PixelRect(100, 100, 202, 120), machine.Current!.Value, "Adjust before confirm (on): Alt+arrow resizes from the top left");
        machine.HandleKey(Key.Enter, KeyModifiers.None);
        Check.That(confirmed == new PixelRect(100, 100, 202, 120), "Adjust before confirm (on): the adjusted area is what is confirmed");

        machine = Adjusting();
        for (var step = 0; step < 40; step++)
            machine.HandleKey(Key.Left, KeyModifiers.Shift);
        Check.That(machine.Current == new PixelRect(0, 100, 200, 100), "Adjust before confirm (on): moving stops at the desktop edge");

        // Mouse handles.
        machine = Adjusting();
        machine.Press(new PixelPoint(300, 200));
        Check.That(machine.Dragging && machine.HandleAt(new PixelPoint(300, 200)) == OverlayHandle.BottomRight, "Adjust before confirm (on): pressing on a corner grabs it");
        machine.Move(new PixelPoint(400, 260));
        machine.Release(new PixelPoint(400, 260));
        Check.That(machine.Current == new PixelRect(100, 100, 300, 160) && confirmations == 0 && machine.Phase == OverlayPhase.Adjusting,
            "Adjust before confirm (on): dragging a corner resizes and keeps adjusting");

        machine = Adjusting();
        machine.Press(new PixelPoint(200, 150));
        machine.Move(new PixelPoint(260, 190));
        machine.Release(new PixelPoint(260, 190));
        Check.That(machine.Current == new PixelRect(160, 140, 200, 100), "Adjust before confirm (on): dragging the inside moves the area");

        machine = Adjusting();
        machine.Press(new PixelPoint(700, 600));
        machine.Move(new PixelPoint(760, 640));
        machine.Release(new PixelPoint(760, 640));
        Check.That(machine.Current == new PixelRect(700, 600, 60, 40) && machine.Phase == OverlayPhase.Adjusting && confirmations == 0,
            "Adjust before confirm (on): dragging outside starts a new area, still adjustable");

        // A click on a window picks it as the area to adjust; nothing is confirmed until Enter or a double-click.
        var browser = Window(2, 50, 50, 600, 500, "Browser");
        var onWindow = Machine(adjust: true, detect: point => OverlayGeometry.WindowAt([browser], point, Environment.ProcessId));
        confirmed = null;
        onWindow.Confirmed += area => confirmed = area;
        onWindow.Press(new PixelPoint(300, 300));
        onWindow.Release(new PixelPoint(300, 300));
        Check.That(confirmed is null && onWindow.Phase == OverlayPhase.Adjusting && onWindow.Current == new PixelRect(50, 50, 600, 500) && onWindow.Hover is null,
            "Adjust before confirm (on): clicking a window picks its area for adjusting, it is not confirmed yet");
        Check.That(onWindow.HandleAt(new PixelPoint(50, 50)) == OverlayHandle.TopLeft, "Adjust before confirm (on): the picked window area has handles");
        onWindow.HandleKey(Key.Enter, KeyModifiers.None);
        Check.That(confirmed == new PixelRect(50, 50, 600, 500), "Adjust before confirm (on): Enter confirms the picked window");
        onWindow = Machine(adjust: true, detect: point => OverlayGeometry.WindowAt([browser], point, Environment.ProcessId));
        confirmed = null;
        onWindow.Confirmed += area => confirmed = area;
        onWindow.Press(new PixelPoint(300, 300));
        onWindow.Release(new PixelPoint(300, 300));
        onWindow.Press(new PixelPoint(300, 300), 2);
        Check.That(confirmed == new PixelRect(50, 50, 600, 500), "Adjust before confirm (on): a double-click inside the picked window confirms it");

        // Off (default): release confirms; Ctrl+arrow does nothing before anything is selected.
        var off = Machine(adjust: false);
        confirmed = null;
        off.Confirmed += area => confirmed = area;
        off.Press(new PixelPoint(100, 100));
        off.Move(new PixelPoint(300, 200));
        off.Release(new PixelPoint(300, 200));
        Check.That(confirmed == new PixelRect(100, 100, 200, 100), "Adjust before confirm (off): releasing the mouse confirms at once");
        Check.That(!new DesktopPreferences().AdjustBeforeConfirm, "Adjust before confirm: off by default");
    }

    // Review round: adjusting keeps the area on stray clicks, pins are detected, coordinates stay on real pixels.
    private static void ReviewFixes()
    {
        var browser = Window(2, 50, 50, 600, 500, "Browser");
        PixelRect? confirmed = null;
        OverlaySelection Adjusting()
        {
            var machine = Machine(adjust: true, detect: point => OverlayGeometry.WindowAt([browser], point, Environment.ProcessId));
            confirmed = null;
            machine.Confirmed += area => confirmed = area;
            machine.Press(new PixelPoint(100, 100));
            machine.Move(new PixelPoint(300, 200));
            machine.Release(new PixelPoint(300, 200));
            return machine;
        }

        var selection = Adjusting();
        selection.Press(new PixelPoint(800, 700));
        selection.Release(new PixelPoint(801, 700));
        Check.That(selection.Phase == OverlayPhase.Adjusting && selection.Current == new PixelRect(100, 100, 200, 100) && confirmed is null,
            "Adjust before confirm (on): a plain click outside the area is ignored, the area stays");
        selection.Press(new PixelPoint(400, 300));
        selection.Release(new PixelPoint(400, 300));
        Check.That(selection.Phase == OverlayPhase.Adjusting && selection.Current == new PixelRect(100, 100, 200, 100) && confirmed is null,
            "Adjust before confirm (on): a plain click outside, over another window, does not pick that window");
        selection.Press(new PixelPoint(800, 700));
        selection.Move(new PixelPoint(850, 740));
        Check.That(selection.Current == new PixelRect(800, 700, 50, 40), "Adjust before confirm (on): a drag outside shows the new area while dragging");
        selection.AbortDrag();
        Check.That(selection.Phase == OverlayPhase.Adjusting && selection.Current == new PixelRect(100, 100, 200, 100),
            "Adjust before confirm (on): losing the mouse during an outside drag gives the old area back");
        selection.Press(new PixelPoint(800, 700));
        selection.Move(new PixelPoint(850, 740));
        selection.Release(new PixelPoint(850, 740));
        Check.That(selection.Current == new PixelRect(800, 700, 50, 40) && selection.Phase == OverlayPhase.Adjusting,
            "Adjust before confirm (on): a real drag outside still replaces the area");
        selection.Press(new PixelPoint(10, 10));
        selection.Release(new PixelPoint(10, 10));
        Check.That(selection.Current == new PixelRect(800, 700, 50, 40), "Adjust before confirm (on): and a stray click after that still keeps the new area");
        var cancelled = 0;
        selection.Cancelled += () => cancelled++;
        selection.HandleKey(Key.Escape, KeyModifiers.None);
        Check.Equal(1, cancelled, "Adjust before confirm (on): Esc cancels while adjusting");

        // Pins are windows of SnipIt that the detection keeps; every other SnipIt window is still left out.
        var own = Environment.ProcessId;
        DetectedWindow[] mixed =
        [
            Window(70, 100, 100, 300, 200, "Countdown", own),
            Window(71, 120, 120, 300, 200, "Pin", own),
            Window(72, 100, 100, 600, 400, "Editor", own),
            Window(2, 50, 50, 600, 500, "Browser"),
        ];
        IReadOnlyCollection<nint> pins = [71];
        Check.That(OverlayGeometry.WindowAt(mixed, new PixelPoint(150, 150), own, keepHandles: pins)?.Title == "Pin", "Window detection: a pin is detected although it belongs to SnipIt");
        Check.That(OverlayGeometry.WindowAt(mixed, new PixelPoint(110, 110), own, keepHandles: pins)?.Title == "Browser",
            "Window detection: the countdown and the editor are skipped, only the pin and other apps are found");
        Check.That(OverlayGeometry.WindowAt(mixed, new PixelPoint(150, 150), own)?.Title == "Browser", "Window detection: without pins every SnipIt window is skipped");
        Check.That(OverlayGeometry.WindowAt(mixed, new PixelPoint(150, 150), own, keepHandles: [])?.Title == "Browser", "Window detection: an empty pin list skips them all");
        Check.That(OverlayGeometry.WindowAt(mixed, new PixelPoint(550, 450), own, keepHandles: pins)?.Title == "Browser", "Window detection: outside the pin the window below it is found");

        Check.Equal(new PixelPoint(999, 799), OverlayGeometry.ClampToPixel(new PixelPoint(1000, 800), Desktop), "Overlay pixels: the far edge is the last pixel");
        Check.Equal(new PixelPoint(0, 0), OverlayGeometry.ClampToPixel(new PixelPoint(-5, -5), Desktop), "Overlay pixels: before the origin is the first pixel");
        Check.Equal(new PixelPoint(-1, 599), OverlayGeometry.ClampToPixel(new PixelPoint(0, 600), new PixelRect(-1920, -200, 1920, 800)),
            "Overlay pixels: with a negative origin the last pixel is Right-1 / Bottom-1");
        Check.Equal(new PixelPoint(1000, 800), OverlayGeometry.ClampToDesktop(new PixelPoint(5000, 5000), Desktop), "Overlay pixels: the selection corner may still sit on the far edge");
    }

    [SupportedOSPlatform("windows")]
    private static void OverlayReviewFixes()
    {
        var desktop = new PixelRect(0, 0, 1280, 800);
        // The pointer on the far edge shows and copies the last pixel, not one beyond.
        using (var run = new OverlayRun(desktop, [], initial: new PixelPoint(1280, 800)))
        {
            Check.That(run.Surface.State.Pointer == new PixelPoint(1280, 800) && run.Surface.PixelUnderPointer == new PixelPoint(1279, 799),
                "Overlay pixels: the pointer may be on the far edge, the shown pixel is the last one");
            run.Press(Key.C);
            Check.That(run.Copied.SequenceEqual(["#3232C8"]), "Overlay pixels: HEX is read from the last pixel at the far edge");
        }
        using (var run = new OverlayRun(desktop, [], initial: new PixelPoint(1279, 799)))
            Check.That(run.Surface.PixelUnderPointer == new PixelPoint(1279, 799), "Overlay pixels: the last pixel itself is shown as it is");

        // A pin is highlighted and clicked like another window; SnipIt's own windows are not.
        DetectedWindow[] windows =
        [
            Window(70, 200, 200, 300, 200, "Countdown", Environment.ProcessId),
            Window(71, 600, 200, 300, 200, "Pin", Environment.ProcessId),
        ];
        using (var run = new OverlayRun(desktop, windows, keep: [71], initial: new PixelPoint(700, 300)))
        {
            Check.That(run.Surface.State.Hover?.Title == "Pin", "Overlay window: a pinned capture is highlighted");
            run.Move(300, 300);
            Check.That(run.Surface.State.Hover is null, "Overlay window: the countdown window is not");
            run.Down(700, 300);
            run.Up(700, 300);
            Check.That(run.Result.IsCompleted && run.Result.Result.Bounds == new PixelRect(600, 200, 300, 200), "Overlay window: clicking the pin selects its area");
        }

        // Adjusting: a click on a window shows its handles instead of finishing; stray clicks do nothing.
        DetectedWindow[] other = [Window(2, 100, 100, 400, 300, "Notes")];
        using (var run = new OverlayRun(desktop, other, adjust: true, initial: new PixelPoint(200, 200)))
        {
            run.Down(200, 200);
            run.Up(200, 200);
            Check.That(!run.Result.IsCompleted && run.Surface.State.Phase == OverlayPhase.Adjusting && run.Surface.State.Current == new PixelRect(100, 100, 400, 300),
                "Adjust before confirm (on): clicking a window in the overlay shows its handles and keeps the overlay open");
            run.Down(900, 700);
            run.Up(900, 700);
            Check.That(!run.Result.IsCompleted && run.Surface.State.Current == new PixelRect(100, 100, 400, 300), "Adjust before confirm (on): a stray click outside changes nothing");
            run.Press(Key.Enter);
            Check.That(run.Result.IsCompleted && run.Result.Result.Bounds == new PixelRect(100, 100, 400, 300), "Adjust before confirm (on): Enter confirms the window area");
        }

        // Several arrow presses in a row: each echo of the system cursor is swallowed once, then the mouse is the mouse.
        using (var run = new OverlayRun(desktop, [], initial: new PixelPoint(100, 100)))
        {
            run.Press(Key.Right);
            run.Press(Key.Right);
            run.Press(Key.Down);
            Check.Equal(3, run.Surface.PendingKeyEchoes, "Overlay keys: three arrow presses wait for three echoes");
            run.Move(101, 100);
            run.Move(102, 100);
            run.Move(102, 101);
            Check.That(run.Surface.PendingKeyEchoes == 0 && run.Surface.State.Pointer == new PixelPoint(102, 101), "Overlay keys: all echoes are swallowed, nothing is left waiting");
            run.Move(103, 101);
            Check.Equal(new PixelPoint(103, 101), run.Surface.State.Pointer!.Value, "Overlay keys: the next move is the mouse");
            run.Press(Key.Left);
            run.Move(400, 400);
            Check.That(run.Surface.PendingKeyEchoes == 0 && run.Surface.State.Pointer == new PixelPoint(400, 400),
                "Overlay keys: a real move far away drops a missing echo");
            run.Press(Key.Left);
            run.Down(300, 300);
            run.Up(300, 300);
            Check.Equal(0, run.Surface.PendingKeyEchoes, "Overlay keys: pressing the mouse drops what was waiting");
        }
    }

    private static byte[] SnapshotPng(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(0x12, 0x34, 0x56));
        using var paint = new SKPaint { Color = new SKColor(200, 50, 50) };
        canvas.DrawRect(width / 2, 0, width - width / 2, height / 2, paint);
        paint.Color = new SKColor(50, 200, 50);
        canvas.DrawRect(0, height / 2, width / 2, height - height / 2, paint);
        paint.Color = new SKColor(50, 50, 200);
        canvas.DrawRect(width / 2, height / 2, width - width / 2, height - height / 2, paint);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [SupportedOSPlatform("windows")]
    internal sealed class OverlayRun : IDisposable
    {
        private readonly Bitmap preview;
        internal WindowsCaptureOverlay Overlay { get; }
        internal List<string> Copied { get; } = [];
        internal List<PixelPoint> CursorMoves { get; } = [];
        internal WindowsCaptureOverlay.SelectionSurface Surface => Overlay.Surface;
        internal Task<WindowsCaptureOverlay.Selection> Result => Overlay.Result;

        internal OverlayRun(PixelRect desktop, DetectedWindow[] windows, bool adjust = false, bool editOnEscape = false,
            PixelPoint? initial = null, Func<string, Task>? copy = null, IReadOnlyCollection<nint>? keep = null)
        {
            var png = SnapshotPng(desktop.Width, desktop.Height);
            using var stream = new MemoryStream(png);
            preview = new Bitmap(stream);
            var seams = new WindowsCaptureOverlay.Seams
            {
                CopyText = copy ?? (text => { Copied.Add(text); return Task.CompletedTask; }),
                MoveCursor = CursorMoves.Add,
                InitialPointer = initial,
                KeepWindows = keep
            };
            Overlay = WindowsCaptureOverlay.Create(new DesktopSnapshot(desktop, png), preview, editOnEscape,
                new DesktopPreferences { AdjustBeforeConfirm = adjust }, windows, seams);
            Overlay.Show();
            Pump();
        }

        internal void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            Overlay.UpdateLayout();
        }

        // Window coordinates of a desktop pixel (the headless window is at the desktop's origin with a scale of 1).
        internal Point At(int x, int y) => new(x - Overlay.Position.X, y - Overlay.Position.Y);

        internal void Move(int x, int y)
        {
            Overlay.MouseMove(At(x, y));
            Pump();
        }

        internal void Down(int x, int y, MouseButton button = MouseButton.Left)
        {
            Overlay.MouseDown(At(x, y), button);
            Pump();
        }

        internal void Up(int x, int y, MouseButton button = MouseButton.Left)
        {
            Overlay.MouseUp(At(x, y), button);
            Pump();
        }

        internal void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Overlay.KeyPress(key, modifiers, PhysicalKey.None, null);
            Pump();
        }

        public void Dispose()
        {
            Overlay.Close();
            preview.Dispose();
        }
    }

    [SupportedOSPlatform("windows")]
    private static void OverlayWindow()
    {
        var desktop = new PixelRect(0, 0, 1280, 800);
        DetectedWindow[] windows =
        [
            Window(1, 100, 100, 400, 300, "Notes"),
            Window(9, 600, 100, 300, 300, "SnipIt", Environment.ProcessId),
            Window(2, 560, 60, 600, 500, "Browser"),
        ];

        using (var run = new OverlayRun(desktop, windows))
        {
            run.Move(150, 150);
            Check.That(run.Surface.State.Hover?.Title == "Notes", "Overlay window: hovering highlights the window under the pointer");
            run.Down(150, 150);
            run.Up(150, 150);
            Check.That(run.Result.IsCompleted && run.Result.Result.Bounds == new PixelRect(100, 100, 400, 300) && !run.Result.Result.OpenEditor,
                "Overlay window: clicking without dragging selects that window's area");
        }

        using (var run = new OverlayRun(desktop, windows))
        {
            run.Move(700, 200);
            Check.That(run.Surface.State.Hover?.Title == "Browser", "Overlay window: SnipIt's own window is not highlighted, the window below it is");
            run.Move(1250, 780);
            Check.That(run.Surface.State.Hover is null, "Overlay window: nothing is highlighted where there is no window");
            run.Down(1250, 780);
            run.Up(1250, 780);
            Check.That(!run.Result.IsCompleted, "Overlay window: a click with no window under it does not finish the overlay");
            run.Down(1000, 600);
            run.Move(1100, 700);
            run.Up(1100, 700);
            Check.That(run.Result.IsCompleted && run.Result.Result.Bounds == new PixelRect(1000, 600, 100, 100),
                "Overlay: dragging selects the dragged area and the mouse release confirms it");
        }

        using (var run = new OverlayRun(desktop, windows, adjust: true))
        {
            run.Down(200, 500);
            run.Move(400, 600);
            run.Up(400, 600);
            Check.That(!run.Result.IsCompleted && run.Surface.State.Phase == OverlayPhase.Adjusting,
                "Adjust before confirm (on): the overlay stays open after the mouse release");
            run.Press(Key.Right, RawInputModifiers.Shift);
            run.Press(Key.Enter);
            Check.That(run.Result.IsCompleted && run.Result.Result.Bounds == new PixelRect(210, 500, 200, 100),
                "Adjust before confirm (on): arrows move the area and Enter confirms the moved area");
        }

        using (var run = new OverlayRun(desktop, windows))
        {
            run.Move(300, 300);
            run.Down(300, 300);
            run.Move(360, 340);
            run.Up(360, 340);
            Check.That(run.Result.IsCompleted && run.Result.Result.Bounds == new PixelRect(300, 300, 60, 40),
                "Adjust before confirm (off): the default confirms on release");
        }

        using (var run = new OverlayRun(desktop, windows, editOnEscape: false))
        {
            run.Press(Key.Escape);
            Check.That(run.Result.IsCompleted && run.Result.Result.Bounds is null && !run.Result.Result.OpenEditor, "Overlay Esc: cancels the capture");
        }
        using (var run = new OverlayRun(desktop, windows, editOnEscape: true))
        {
            run.Press(Key.Escape);
            Check.That(run.Result.IsCompleted && run.Result.Result.OpenEditor && run.Result.Result.Bounds == desktop,
                "Overlay Esc: with editOnEscape the editor opens (the old rule is kept)");
        }
        using (var run = new OverlayRun(desktop, windows))
        {
            run.Move(300, 300);
            run.Down(300, 300, MouseButton.Right);
            Check.That(run.Result.IsCompleted && run.Result.Result.Bounds is null, "Overlay: a right click cancels");
        }
        using (var run = new OverlayRun(desktop, windows, initial: new PixelPoint(150, 150)))
            Check.That(run.Surface.State.Hover?.Title == "Notes" && run.Surface.State.Pointer == new PixelPoint(150, 150),
                "Overlay: the window under the pointer is highlighted from the start, before the mouse moves");
    }

    [SupportedOSPlatform("windows")]
    private static void OverlayKeysAndColor()
    {
        var desktop = new PixelRect(0, 0, 1280, 800);
        using (var run = new OverlayRun(desktop, [], initial: new PixelPoint(100, 100)))
        {
            Check.Equal((0x12, 0x34, 0x56), ToTuple(run.Surface.ReadPixel(new PixelPoint(100, 100))), "Overlay HEX: reads the pixel under the pointer (top left)");
            Check.Equal((200, 50, 50), ToTuple(run.Surface.ReadPixel(new PixelPoint(900, 100))), "Overlay HEX: reads the top right quarter");
            Check.Equal((50, 200, 50), ToTuple(run.Surface.ReadPixel(new PixelPoint(100, 700))), "Overlay HEX: reads the bottom left quarter");
            Check.Equal((50, 50, 200), ToTuple(run.Surface.ReadPixel(new PixelPoint(1280, 800))), "Overlay HEX: the far edge reads the last pixel");

            run.Press(Key.C);
            Check.That(run.Copied.Count == 1 && run.Copied[0] == "#123456", "Overlay HEX: C copies the HEX of the pixel under the pointer, once");
            Check.That(!run.Result.IsCompleted && run.Surface.Notice == "Copied #123456", "Overlay HEX: the overlay stays open and shows a short note");

            using var clock = new FakeClock();
            run.Press(Key.C);
            clock.Advance(1);
            Check.That(run.Surface.Notice is not null, "Overlay HEX: the note is still there after a second");
            clock.Advance(1);
            Check.That(run.Surface.Notice is null, "Overlay HEX: the note goes away after a moment");

            run.Press(Key.C, RawInputModifiers.Control);
            Check.That(run.Copied.Count == 2, "Overlay HEX: Ctrl+C is not the color copy");

            run.Press(Key.Right, RawInputModifiers.Shift);
            Check.Equal(new PixelPoint(110, 100), run.CursorMoves[^1], "Overlay keys: arrows move the system cursor along");
            run.Move(110, 100);
            Check.Equal(new PixelPoint(110, 100), run.Surface.State.Pointer!.Value, "Overlay keys: the move the system cursor raises does not disturb the pointer");
            Check.Equal(0, run.Surface.PendingKeyEchoes, "Overlay keys: the echo is swallowed once and nothing stays waiting");
            run.Move(111, 101);
            Check.Equal(new PixelPoint(111, 101), run.Surface.State.Pointer!.Value, "Overlay keys: after the echo a one pixel move is the mouse");
            run.Move(300, 100);
            Check.Equal(new PixelPoint(300, 100), run.Surface.State.Pointer!.Value, "Overlay keys: a real mouse move takes over again");

            run.Press(Key.Space);
            run.Press(Key.Down, RawInputModifiers.Shift);
            run.Press(Key.Right, RawInputModifiers.Shift);
            Check.That(run.Surface.State.Current == new PixelRect(300, 100, 10, 10) && !run.Result.IsCompleted, "Overlay Space: starts a selection that the arrows grow");
            run.Press(Key.Space);
            Check.That(run.Result.IsCompleted && run.Result.Result.Bounds == new PixelRect(300, 100, 10, 10), "Overlay Space: the second Space confirms");
        }

        using (var run = new OverlayRun(desktop, [], initial: new PixelPoint(900, 100),
            copy: _ => throw new InvalidOperationException("Clipboard unavailable.")))
        {
            run.Press(Key.C);
            Check.That(run.Surface.Notice == "Could not copy the color." && !run.Result.IsCompleted, "Overlay HEX: a clipboard failure shows a sentence and the overlay stays");
        }

        using (var run = new OverlayRun(desktop, [], initial: new PixelPoint(900, 100)))
        {
            run.Press(Key.C);
            Check.That(run.Copied.SequenceEqual(["#C83232"]), "Overlay HEX: a different pixel gives its own HEX");
        }
    }

    private static (int, int, int) ToTuple((byte Red, byte Green, byte Blue)? color) =>
        color is { } value ? (value.Red, value.Green, value.Blue) : (-1, -1, -1);

    [SupportedOSPlatform("windows")]
    private static void OverlayNegativeOrigin()
    {
        // A desktop whose origin is negative: a monitor to the left of and above the primary one.
        var desktop = new PixelRect(-640, -200, 1280, 800);
        DetectedWindow[] windows = [Window(1, -500, -100, 300, 200, "Left window")];
        using var run = new OverlayRun(desktop, windows, initial: new PixelPoint(-400, 0));
        Check.That(run.Surface.State.Hover?.Title == "Left window", "Overlay negative origin: the window is found at negative coordinates");
        run.Down(-400, 0);
        run.Up(-400, 0);
        Check.That(run.Result.IsCompleted && run.Result.Result.Bounds == new PixelRect(-500, -100, 300, 200),
            "Overlay negative origin: clicking selects the window with its negative origin");
    }
}
