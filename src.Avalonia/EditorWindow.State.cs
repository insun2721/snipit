using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private PixelPoint? normalPosition;
    private Size? normalSize;
    private WindowState restorableState = WindowState.Normal;
    private bool boundsCapturePending;
    private bool toolRestorePending = true;
    private bool windowStateUnsaved;
    private EditorTool lastTool;

    private void InitializeWindowState()
    {
        lastTool = preferences.LastTool;
        RestoreWindowBounds();
        PositionChanged += (_, _) => TrackWindowBounds();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty)
            {
                if (WindowState is WindowState.Normal or WindowState.Maximized)
                    restorableState = WindowState;
                TrackWindowBounds();
            }
            else if (e.Property == IsVisibleProperty && !IsVisible)
                SaveWindowState();
        };
    }

    private void RestoreWindowBounds()
    {
        static ScreenArea Area(Avalonia.Platform.Screen screen) => new(screen.WorkingArea, screen.Scaling);
        var primary = Screens.Primary is { } main ? Area(main) : (ScreenArea?)null;
        if (WindowPlacement.Resolve(Screens.All.Select(Area).ToList(), primary, preferences.WindowX, preferences.WindowY,
            preferences.WindowWidth, preferences.WindowHeight, new Size(MinWidth, MinHeight)) is not { } placement)
            return;

        Width = placement.Size.Width;
        Height = placement.Size.Height;
        if (placement.Position is { } position)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = position;
        }
        if (preferences.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
            restorableState = WindowState.Maximized;
        }
    }

    private void TrackWindowBounds()
    {
        if (boundsCapturePending)
            return;
        boundsCapturePending = true;
        // The state and size events can arrive in either order; sample once the window has settled.
        Dispatcher.UIThread.Post(() =>
        {
            boundsCapturePending = false;
            CaptureNormalBounds();
        }, DispatcherPriority.Background);
    }

    private void CaptureNormalBounds()
    {
        if (!IsVisible || WindowState != WindowState.Normal || !WindowPlacement.IsPersistable(Position))
            return;
        normalPosition = Position;
        normalSize = ClientSize;
    }

    internal void SaveWindowState()
    {
        CaptureNormalBounds();
        (int?, int?, double?, double?, bool, bool, EditorTool) Snapshot() => (preferences.WindowX, preferences.WindowY,
            preferences.WindowWidth, preferences.WindowHeight, preferences.WindowMaximized, preferences.HistoryVisible,
            preferences.LastTool);

        var before = Snapshot();
        if (normalPosition is { } position && normalSize is { } size)
        {
            preferences.WindowX = position.X;
            preferences.WindowY = position.Y;
            preferences.WindowWidth = size.Width;
            preferences.WindowHeight = size.Height;
        }
        preferences.WindowMaximized = restorableState == WindowState.Maximized;
        preferences.HistoryVisible = Strip.IsExpanded;
        preferences.LastTool = lastTool;
        // Hiding for a capture or after a canceled close repeats this with unchanged values; skip the disk write,
        // unless an earlier write failed and the stored file is still out of date.
        windowStateUnsaved |= Snapshot() != before;
        if (windowStateUnsaved)
            windowStateUnsaved = !SavePreferences();
    }

    private void RestoreLastTool()
    {
        if (!toolRestorePending)
            return;
        toolRestorePending = false;
        if (Enum.IsDefined(preferences.LastTool) && preferences.LastTool is not (EditorTool.None or EditorTool.Crop))
            SelectTool(preferences.LastTool);
    }
}
