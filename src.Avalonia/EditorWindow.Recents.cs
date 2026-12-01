namespace SnipIt.Desktop;

// Recent captures: the film strip under the canvas and the grid on the home screen share one history listing.
internal sealed partial class EditorWindow
{
    internal bool FilmstripExpanded => Strip.IsExpanded;
    internal bool HomeVisible => Home.IsVisible;

    private void InitializeFilmstrip()
    {
        Strip.OpenRequested += async entry => await OpenFromRecentsAsync(entry);
        Strip.SetModifierName(platform.MacOS ? "⌘" : "Ctrl");
        Strip.ToggleRequested += () => SetFilmstripExpanded(!Strip.IsExpanded);
        Strip.Failed += (failure, detail) =>
        {
            ErrorLog.Write("filmstrip " + failure, detail);
            ShowError(failure == FilmstripFailure.Delete ? ErrorText.DeletingCaptures() : ErrorText.ShowingCapture());
        };
        Strip.Deleted += paths =>
        {
            if (HistoryEntry is { } current && paths.Contains(current.Path))
            {
                HistoryEntry = null;
                historyDirty = false;
            }
            RefreshRecents();
        };
    }

    private void InitializeHome()
    {
        Home.CaptureRequested += async mode => await RunCaptureAsync(mode);
        Home.OpenRequested += async entry => await OpenFromRecentsAsync(entry);
        RefreshHome();
    }

    // Keyboard focus goes back to the canvas, so a Delete key afterwards removes an annotation, never a saved capture.
    private async Task OpenFromRecentsAsync(CaptureHistory.Entry entry)
    {
        Surface.Focus();
        await OpenHistoryEntryAsync(entry);
        Surface.Focus();
    }

    private void RefreshHome()
    {
        Home.SetModes([.. platform.CaptureModes.Select(mode =>
            new HomeMode(mode, CaptureModeInfo.Label(mode), CaptureModeInfo.IconKey(mode), CaptureShortcut(mode)))]);
        Home.SetHint(string.Format(UiLanguage.Get("Paste with {0} · drop an image file to open"), platform.Paste));
    }

    private void SetFilmstripExpanded(bool expanded)
    {
        if (expanded)
            SaveCurrentHistory();
        Strip.IsExpanded = expanded;
        preferences.HistoryVisible = expanded;
        SavePreferences();
        if (expanded)
            RefreshRecents();
    }

    private void RefreshRecents()
    {
        var forStrip = Strip.IsVisible && Strip.IsExpanded;
        if (!forStrip && !Home.IsVisible)
            return;
        CaptureHistory.Entry[] entries;
        try { entries = CaptureHistory.List(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("history list", exception);
            ShowError("Could not read the capture history.");
            return;
        }
        if (forStrip)
            Strip.SetEntries(entries);
        if (Home.IsVisible)
            Home.SetRecent(entries);
    }
}
