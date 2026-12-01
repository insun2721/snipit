using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace SnipIt.Desktop;

// What happens after a capture (quick card, editor or copy only), plus the things the card and the share menu start:
// instant save, pinning and dragging an image out.
internal sealed partial class EditorWindow
{
    private QuickCardWindow? card;
    private readonly List<PinWindow> pins = [];
    private AfterCaptureAction silentChoice = AfterCaptureAction.QuickCard;
    private PixelPoint? lastCaptureOrigin;
    private PixelPoint? documentOrigin;
    private bool cardHiddenForCapture;

    internal QuickCardWindow? QuickCard => card;
    internal IReadOnlyList<PinWindow> Pins => pins;

    // Tests replace the clock to get predictable file names.
    internal Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    private void InitializeAfterCapture()
    {
        silentChoice = preferences.AfterCapture == AfterCaptureAction.OpenEditor ? AfterCaptureAction.QuickCard : preferences.AfterCapture;
        InitializeFilmstripDrag();
    }

    private async Task FinishCaptureAsync(byte[] bytes, CaptureHistory.Entry? saved, bool forceEditor, PixelPoint? origin)
    {
        var action = forceEditor ? AfterCaptureAction.OpenEditor : preferences.AfterCapture;
        // A card that stepped aside for this capture has nothing to come back for when the result goes elsewhere.
        if (action != AfterCaptureAction.QuickCard)
            card?.Close();
        if (action == AfterCaptureAction.OpenEditor)
        {
            ShowImage(bytes);
            documentOrigin = origin;
            HistoryEntry = saved;
            ShowEditor();
            RefreshRecents();
            if (preferences.CopyOnCapture)
            {
                await CopyImageAsync(bytes);
                SetClipboardStatus(ClipboardState.UpToDate);
                ShowSuccess("Capture copied to clipboard.");
            }
            return;
        }

        lastSilentCapture = bytes;
        lastSilentHistory = saved;
        lastCaptureOrigin = origin;
        // Copy only always copies; the quick card follows the setting.
        var copied = false;
        string? copyFailure = null;
        if (action == AfterCaptureAction.CopyOnly || preferences.CopyOnCapture)
        {
            try
            {
                await CopyImageAsync(bytes);
                copied = true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                ErrorLog.Write("copy after capture", exception);
                copyFailure = ErrorText.General(exception);
            }
        }
        if (IsVisible)
            RefreshRecents();
        if (action == AfterCaptureAction.QuickCard)
            ShowQuickCard(bytes, copied, copyFailure);
        else if (copyFailure is not null)
            ShowError(copyFailure);
        else if (IsVisible)
            ShowSuccess("Capture copied to clipboard.");
    }

    // The screen with the cursor (Windows); elsewhere the editor's screen when it is open, else the primary one.
    private ScreenArea? CardScreen()
    {
        var screens = ScreenAreas();
        var primary = Screens.Primary is { } main ? new ScreenArea(main.WorkingArea, main.Scaling) : (ScreenArea?)null;
        var point = CursorLocator.Current();
        if (point is null && IsVisible && Screens.ScreenFromWindow(this) is { } own)
            return new ScreenArea(own.WorkingArea, own.Scaling);
        return OverlayPlacement.PickScreen(screens, point, primary);
    }

    private List<ScreenArea> ScreenAreas() => [.. Screens.All.Select(screen => new ScreenArea(screen.WorkingArea, screen.Scaling))];

    private void ShowQuickCard(byte[] bytes, bool copied, string? copyFailure)
    {
        if (card is null)
        {
            var created = new QuickCardWindow();
            created.EditRequested += () => OpenCardCapture();
            created.SaveRequested += async () => await SaveFromCardAsync(created);
            created.PinRequested += () =>
            {
                PinBytes(created.Png, lastCaptureOrigin);
                created.Close();
            };
            created.Closed += (_, _) =>
            {
                if (card == created)
                    card = null;
            };
            card = created;
        }
        card.SetCapture(bytes, copied);
        if (copyFailure is not null)
            card.ShowResult(copyFailure, error: true);
        if (CardScreen() is { } screen)
            card.PlaceOn(screen);
        if (!card.IsVisible)
            card.Show();
    }

    private void OpenCardCapture()
    {
        if (busy)
        {
            ShowInfo("SnipIt is busy. Try again in a moment.");
            return;
        }
        OpenLastSilentCapture();
        card?.Close();
    }

    private bool HideCardForCapture()
    {
        var hide = card is { IsVisible: true };
        if (hide)
            card!.Hide();
        cardHiddenForCapture = hide;
        notices?.Host.Clear();
        return hide;
    }

    private void RestoreCardAfterCapture(bool hid)
    {
        if (hid && card is { IsVisible: false } hidden)
            hidden.Show();
    }

    private async Task SaveFromCardAsync(QuickCardWindow target)
    {
        var outcome = await SaveBytesAsync(target.Png);
        if (outcome.Path is { } path)
            target.ShowResult(string.Format(UiLanguage.Get("Saved: {0}"), Path.GetFileName(path)), error: false);
        else
            target.ShowResult(outcome.Error ?? "", error: true);
    }

    internal readonly record struct SaveOutcome(string? Path, string? Error);

    // Saves into the save folder under the file name pattern. Never throws for file problems; the outcome carries a sentence.
    private async Task<SaveOutcome> SaveBytesAsync(byte[] png)
    {
        var now = Clock();
        try
        {
            var path = await Task.Run(() => InstantSave.Save(png, preferences, now), closing.Token);
            return new SaveOutcome(path, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            ErrorLog.Write("instant save", exception);
            return new SaveOutcome(null, ErrorText.Save(exception, InstantSave.FolderFor(preferences)));
        }
    }

    private async Task SaveEditorImageAsync(byte[] png)
    {
        var outcome = await SaveBytesAsync(png);
        if (outcome.Path is { } path)
        {
            ShowSaved(path, Path.GetFileName(path));
            return;
        }
        ShowError(outcome.Error ?? "", [
            new ToastAction("Try again", () => _ = RunAsync(() => SaveEditorImageAsync(png))),
            new ToastAction("Save as…", () => _ = RunAsync(() => SaveWithDialogAsync(png)))]);
    }

    private void PinCurrent()
    {
        if (busy || Surface.Document is not { } document)
            return;
        var region = Surface.ExportRegion;
        PixelPoint? origin = documentOrigin is { } at ? new PixelPoint(at.X + region.X, at.Y + region.Y) : null;
        PinBytes(document.Export(region), origin);
    }

    internal PinWindow PinBytes(byte[] png, PixelPoint? origin)
    {
        var pin = new PinWindow(png, origin, CursorLocator.Current());
        pin.CopyHandler = CopyFromPinAsync;
        pin.Copied += _ => ShowSuccess("Copied to clipboard.");
        pin.Failed += (_, exception) => ShowError("pin copy", exception);
        pin.SaveRequested += async source =>
        {
            var outcome = await SaveBytesAsync(source.Png);
            if (outcome.Path is { } path)
                ShowSaved(path, Path.GetFileName(path));
            else
                ShowError(outcome.Error ?? "", [new ToastAction("Try again", () => source.RequestSave())]);
        };
        pin.EditRequested += source => _ = RunAsync(() =>
        {
            ShowImage(source.Png);
            ShowEditor();
            return Task.CompletedTask;
        });
        pin.Closed += (_, _) => pins.Remove(pin);
        pins.Add(pin);
        pin.Show();
        return pin;
    }

    // Like the Copy button: waits for the clipboard like every copy, and a pending automatic copy of the open image must not
    // land afterwards and replace what the pin put there.
    private async Task CopyFromPinAsync(byte[] png)
    {
        autoCopy.Cancel();
        await CopyImageAsync(png);
        MarkClipboardBaseline();
        SetClipboardStatus(ClipboardState.Hidden);
    }

    private void CloseAfterCaptureWindows()
    {
        card?.Close();
        foreach (var pin in pins.ToArray())
            pin.Close();
        CloseNotices();
    }

    // Dragging a recent capture out of the film strip works like dragging the card's thumbnail.
    private PointerPressedEventArgs? stripPressed;
    private Point stripPressedAt;
    private CaptureHistory.Entry? stripEntry;
    private bool stripDragging;

    // Tests replace the system drag.
    internal Func<Visual, string, PointerPressedEventArgs, Task> FileDragStarter { get; set; } = DragExport.StartFileAsync;

    private void InitializeFilmstripDrag()
    {
        Strip.AddHandler(PointerPressedEvent, (_, e) =>
        {
            stripPressed = null;
            stripEntry = null;
            if (e.GetCurrentPoint(Strip).Properties.IsLeftButtonPressed &&
                (e.Source as Visual)?.FindAncestorOfType<FilmstripTile>(includeSelf: true) is { Entry: { } entry })
            {
                stripPressed = e;
                stripPressedAt = e.GetPosition(Strip);
                stripEntry = entry;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Strip.AddHandler(PointerReleasedEvent, (_, _) => stripPressed = null,
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Strip.AddHandler(PointerMovedEvent, async (_, e) =>
        {
            if (stripPressed is not { } trigger || stripEntry is not { } entry || stripDragging ||
                !DragExport.ExceedsThreshold(stripPressedAt, e.GetPosition(Strip)))
                return;
            stripDragging = true;
            stripPressed = null;
            try
            {
                await FileDragStarter(Strip, entry.Path, trigger);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                ShowError("That capture file no longer exists.");
                RefreshRecents();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
                or ArgumentException or NotSupportedException)
            {
                ErrorLog.Write("filmstrip drag", exception);
                ShowError("Could not start dragging the image.");
            }
            finally
            {
                stripDragging = false;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
    }
}
