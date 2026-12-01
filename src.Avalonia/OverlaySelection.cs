using Avalonia;
using Avalonia.Input;

namespace SnipIt.Desktop;

internal enum OverlayPhase { Idle, Selecting, Adjusting }

// The state machine of the region overlay, free of any window: pointer and key input in, a confirmed area or a cancel out.
//   Idle       nothing drawn yet; the window under the pointer is highlighted
//   Selecting  an anchor is set (mouse button down, or Space pressed); the pointer is the moving corner
//   Adjusting  only with AdjustBeforeConfirm: the released area can be moved, resized and then confirmed
internal sealed class OverlaySelection
{
    // A press and release closer together than this (in pixels) is a click, not a drag.
    internal const int ClickSlop = 4;

    private readonly PixelRect desktop;
    private readonly bool adjustBeforeConfirm;
    private readonly Func<PixelPoint, DetectedWindow?> detect;
    private PixelPoint? anchor;
    private bool mouseDown;
    private OverlayHandle dragHandle;
    private PixelRect dragOrigin;
    private PixelPoint dragStart;
    // The adjustable area that a new drag started over; a plain click there gives it back.
    private PixelRect? resumeArea;

    internal OverlaySelection(PixelRect desktop, bool adjustBeforeConfirm, Func<PixelPoint, DetectedWindow?> detect)
    {
        this.desktop = desktop;
        this.adjustBeforeConfirm = adjustBeforeConfirm;
        this.detect = detect;
    }

    internal PixelPoint? Pointer { get; private set; }
    internal PixelPoint? Anchor => anchor;
    internal OverlayPhase Phase { get; private set; }
    // The area being drawn or adjusted.
    internal PixelRect? Current { get; private set; }
    // The window under the pointer while nothing is being drawn.
    internal DetectedWindow? Hover { get; private set; }
    internal bool Done { get; private set; }
    // Pixels around an edge that still grab it, set by the view from its scale.
    internal int HandleSlop { get; set; } = 8;
    internal bool Dragging => mouseDown;

    internal event Action<PixelRect>? Confirmed;
    internal event Action? Cancelled;

    internal PixelRect? HoverArea => Hover is { } window ? OverlayGeometry.SelectionFromWindow(window.Bounds, desktop) : null;

    internal OverlayHandle HandleAt(PixelPoint point) =>
        Phase == OverlayPhase.Adjusting && Current is { } area ? OverlayGeometry.HitHandle(area, point, HandleSlop) : OverlayHandle.None;

    internal void Move(PixelPoint raw)
    {
        if (Done)
            return;
        var point = OverlayGeometry.ClampToDesktop(raw, desktop);
        Pointer = point;
        switch (Phase)
        {
            case OverlayPhase.Selecting when anchor is { } start:
                Current = OverlayGeometry.Region(start, point);
                break;
            case OverlayPhase.Adjusting when dragHandle != OverlayHandle.None:
                Current = dragHandle == OverlayHandle.Inside
                    ? OverlayGeometry.MoveRect(dragOrigin, point.X - dragStart.X, point.Y - dragStart.Y, desktop)
                    : OverlayGeometry.ResizeByHandle(dragOrigin, dragHandle, point, desktop);
                break;
            case OverlayPhase.Idle:
                Hover = detect(point);
                break;
        }
    }

    internal void Press(PixelPoint raw, int clickCount = 1)
    {
        if (Done)
            return;
        var point = OverlayGeometry.ClampToDesktop(raw, desktop);
        Pointer = point;
        switch (Phase)
        {
            case OverlayPhase.Idle:
                Begin(point, byMouse: true);
                break;
            case OverlayPhase.Selecting when !mouseDown:
                ConfirmSelecting(immediate: false);
                break;
            case OverlayPhase.Adjusting when Current is { } area:
                var handle = OverlayGeometry.HitHandle(area, point, HandleSlop);
                if (clickCount >= 2 && handle == OverlayHandle.Inside)
                    Confirm(area);
                else if (handle == OverlayHandle.None)
                {
                    Begin(point, byMouse: true);
                    resumeArea = area;
                }
                else
                {
                    dragHandle = handle;
                    dragOrigin = area;
                    dragStart = point;
                    mouseDown = true;
                }
                break;
        }
    }

    internal void Release(PixelPoint raw)
    {
        if (Done || !mouseDown)
            return;
        mouseDown = false;
        var point = OverlayGeometry.ClampToDesktop(raw, desktop);
        Pointer = point;
        if (Phase == OverlayPhase.Adjusting)
        {
            dragHandle = OverlayHandle.None;
            return;
        }
        if (Phase != OverlayPhase.Selecting || anchor is not { } start)
            return;

        var area = OverlayGeometry.Region(start, point);
        var resume = resumeArea;
        resumeArea = null;
        if (Math.Max(area.Width, area.Height) < ClickSlop)
        {
            // A plain click outside an area being adjusted changes nothing; only a drag starts a new area.
            if (resume is { } kept)
            {
                Resume(kept);
                return;
            }
            // Otherwise a click selects the window under it, or nothing.
            Reset();
            Hover = detect(point);
            if (HoverArea is { } windowArea)
            {
                if (adjustBeforeConfirm)
                    Resume(windowArea);
                else
                    Confirm(windowArea);
            }
            return;
        }
        Current = area;
        if (adjustBeforeConfirm)
            Phase = OverlayPhase.Adjusting;
        else
            Confirm(area);
    }

    // The mouse capture was lost mid-drag: drop the drag, keep an adjustable area.
    internal void AbortDrag()
    {
        if (Done || !mouseDown)
            return;
        mouseDown = false;
        dragHandle = OverlayHandle.None;
        if (Phase != OverlayPhase.Selecting)
            return;
        if (resumeArea is { } kept)
        {
            resumeArea = null;
            Resume(kept);
        }
        else
            Reset();
    }

    // Back to adjusting an area (a window picked by a click, or the area a stray drag started over).
    private void Resume(PixelRect area)
    {
        anchor = null;
        Current = area;
        Phase = OverlayPhase.Adjusting;
        Hover = null;
        mouseDown = false;
        dragHandle = OverlayHandle.None;
    }

    internal bool HandleKey(Key key, KeyModifiers modifiers)
    {
        if (Done)
            return false;
        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        switch (key)
        {
            case Key.Escape:
                Cancelled?.Invoke();
                return true;
            case Key.Space:
                if (Phase == OverlayPhase.Idle)
                    Begin(Pointer ?? Center(), byMouse: false);
                else if (Phase == OverlayPhase.Selecting)
                {
                    if (!mouseDown)
                        ConfirmSelecting(immediate: false);
                }
                else if (Current is { } adjusted)
                    Confirm(adjusted);
                return true;
            case Key.Enter:
                if (Phase == OverlayPhase.Idle)
                {
                    if (HoverArea is { } windowArea)
                        Confirm(windowArea);
                }
                else if (Phase == OverlayPhase.Selecting)
                    ConfirmSelecting(immediate: true);
                else if (Current is { } adjusted)
                    Confirm(adjusted);
                return true;
        }
        if (!OverlayGeometry.IsArrow(key))
            return false;

        var resize = modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Alt);
        if (Phase == OverlayPhase.Adjusting && Current is { } area)
        {
            Current = resize
                ? OverlayGeometry.ResizeRect(area, key, shift, topLeftEdges: !modifiers.HasFlag(KeyModifiers.Control), desktop)
                : OverlayGeometry.MoveRect(area, key, shift, desktop);
        }
        else if (!resize && !mouseDown)
            Move(OverlayGeometry.MovePointer(Pointer ?? Center(), key, shift, desktop));
        return true;
    }

    private PixelPoint Center() => new(desktop.X + desktop.Width / 2, desktop.Y + desktop.Height / 2);

    private void Begin(PixelPoint point, bool byMouse)
    {
        anchor = point;
        Current = OverlayGeometry.Region(point, point);
        Phase = OverlayPhase.Selecting;
        Hover = null;
        mouseDown = byMouse;
        dragHandle = OverlayHandle.None;
        resumeArea = null;
    }

    private void Reset()
    {
        resumeArea = null;
        anchor = null;
        Current = null;
        Phase = OverlayPhase.Idle;
        mouseDown = false;
        dragHandle = OverlayHandle.None;
        Hover = Pointer is { } point ? detect(point) : null;
    }

    // An empty area is not confirmed. With AdjustBeforeConfirm, Space and a click move on to adjusting, Enter confirms.
    private void ConfirmSelecting(bool immediate)
    {
        if (Current is not { Width: > 0, Height: > 0 } area)
            return;
        if (adjustBeforeConfirm && !immediate)
            Phase = OverlayPhase.Adjusting;
        else
            Confirm(area);
    }

    private void Confirm(PixelRect area)
    {
        Done = true;
        mouseDown = false;
        Current = area;
        Confirmed?.Invoke(area);
    }
}
