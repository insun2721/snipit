using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace SnipIt.Desktop;

internal enum HistoryImageAction { Open, Copy, Pin, Save, RecognizeText }

internal sealed partial class CaptureHistoryPanel : UserControl
{
    private readonly Avalonia.Threading.DispatcherTimer confirmTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private bool confirmingClear;
    private readonly HashSet<string> markedPaths = new(StringComparer.Ordinal);

    internal event Action? HideRequested;
    internal event Action<CaptureHistory.Entry, HistoryImageAction>? ImageActionRequested;

    // What the editor shows for a capture it has open, which may hold edits not yet written to history; null otherwise.
    internal Func<CaptureHistory.Entry, byte[]?>? OpenImage { get; set; }

    private PointerPressedEventArgs? dragPress;
    private Point dragPressedAt;
    private CaptureHistory.Entry? dragEntry;
    private bool dragging;

    public CaptureHistoryPanel()
    {
        InitializeComponent();
        ClosePanelButton.Click += (_, _) => HideRequested?.Invoke();
        ToolTip.SetTip(OpenFolderButton, UiLanguage.Get("Open history folder"));
        OpenFolderButton.Click += async (_, _) => await OpenHistoryFolderAsync();
        Entries.Tapped += (_, args) =>
        {
            if (args.Source is not Visual visual || visual.FindAncestorOfType<Button>(includeSelf: true) is not null)
                return;
            var row = visual.FindAncestorOfType<ListBoxItem>(includeSelf: true);
            if (row?.Content is CaptureHistory.Entry entry)
                RequestImageAction(entry, HistoryImageAction.Open);
        };
        // A capture can be dragged out of the list into another app (Slack, mail, a chat window, a folder). The handlers
        // sit on the list because the pressed row takes the pointer, so moves no longer reach the tile itself.
        Entries.AddHandler(PointerPressedEvent, (_, args) =>
        {
            dragPress = null;
            if (args.GetCurrentPoint(Entries).Properties.IsLeftButtonPressed && args.KeyModifiers == KeyModifiers.None &&
                args.Source is Visual visual && visual.FindAncestorOfType<Button>(includeSelf: true) is null &&
                visual.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.Content is CaptureHistory.Entry entry)
            {
                dragPress = args;
                dragPressedAt = args.GetPosition(Entries);
                dragEntry = entry;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Entries.AddHandler(PointerReleasedEvent, (_, _) => dragPress = null,
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Entries.AddHandler(PointerMovedEvent, async (_, args) =>
        {
            if (dragPress is not { } trigger || dragEntry is not { } entry || dragging ||
                !DragExport.ExceedsThreshold(dragPressedAt, args.GetPosition(Entries)))
                return;
            dragPress = null;
            await DragCaptureAsync(entry, trigger);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Entries.KeyDown += (_, args) =>
        {
            if (args.Key is not (Key.Enter or Key.Delete) || args.KeyModifiers != KeyModifiers.None ||
                args.Source is Visual visual && visual.FindAncestorOfType<Button>(includeSelf: true) is not null)
                return;
            if (args.Key == Key.Enter)
                OpenSelected();
            else if (Entries.SelectedItem is CaptureHistory.Entry entry)
                DeleteSelected(entry);
            args.Handled = true;
        };
        confirmTimer.Tick += (_, _) => SetConfirmingClear(false);
        DetachedFromVisualTree += (_, _) => confirmTimer.Stop();
        DeleteEntryButton.Click += (_, _) => EditHistory(() =>
        {
            foreach (var entry in Entries.Items.OfType<CaptureHistory.Entry>().Where(IsMarked).ToArray())
                CaptureHistory.Delete(entry);
        });
        ToggleSelectionButton.Click += (_, _) =>
        {
            if (markedPaths.Count == Entries.ItemCount)
                markedPaths.Clear();
            else
                markedPaths.UnionWith(Entries.Items.OfType<CaptureHistory.Entry>().Select(entry => entry.Path));

            foreach (var tile in Entries.GetVisualDescendants().OfType<CaptureHistoryTile>())
                tile.UpdateSelection();
            UpdateActions();
        };
        ClearHistoryButton.Click += (_, _) =>
        {
            if (!confirmingClear)
            {
                SetConfirmingClear(true);
                return;
            }
            EditHistory(() =>
            {
                foreach (var entry in CaptureHistory.List())
                    CaptureHistory.Delete(entry);
            });
        };
        UpdateActions();
    }

    internal void Reload(CaptureHistory.Entry? preferred = null)
    {
        var path = preferred?.Path ?? (Entries.SelectedItem as CaptureHistory.Entry)?.Path;
        try
        {
            var captures = CaptureHistory.List();
            markedPaths.IntersectWith(captures.Select(entry => entry.Path));
            SetStatus("");
            Entries.ItemsSource = captures;
            Entries.SelectedItem = captures.FirstOrDefault(entry => entry.Path == path) ?? captures.FirstOrDefault();
            EmptyText.IsVisible = captures.Length == 0;
            ClearHistoryButton.IsVisible = captures.Length > 0;
            SetConfirmingClear(false);
            UpdateActions();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus(exception.Message);
        }
    }

    internal void RefreshLanguage()
    {
        foreach (var tile in Entries.GetVisualDescendants().OfType<CaptureHistoryTile>())
        {
            UiLanguage.Apply(tile);
            tile.UpdateSelection();
        }
        SetConfirmingClear(confirmingClear);
        UpdateActions();
    }

    internal bool IsMarked(CaptureHistory.Entry entry) => markedPaths.Contains(entry.Path);

    internal void MarkCapture(CaptureHistory.Entry entry, bool selected)
    {
        if (selected)
            markedPaths.Add(entry.Path);
        else
            markedPaths.Remove(entry.Path);
        UpdateActions();
    }

    internal void RequestImageAction(CaptureHistory.Entry entry, HistoryImageAction action) =>
        ImageActionRequested?.Invoke(entry, action);

    internal void DeleteCapture(CaptureHistory.Entry entry) => EditHistory(() => CaptureHistory.Delete(entry));

    internal void RefreshPreview(CaptureHistory.Entry entry)
    {
        foreach (var thumbnail in Entries.GetVisualDescendants().OfType<CaptureHistoryThumbnail>())
            if (thumbnail.DataContext is CaptureHistory.Entry item && item.Path == entry.Path)
                thumbnail.RefreshPreview();
    }

    private async Task OpenHistoryFolderAsync()
    {
        SetStatus("");
        try
        {
            var folder = Directory.CreateDirectory(CaptureHistory.Folder);
            if (TopLevel.GetTopLevel(this) is not { } topLevel || !await topLevel.Launcher.LaunchDirectoryInfoAsync(folder))
                SetStatus(UiLanguage.Get("Could not open the history folder."));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
        {
            SetStatus(exception.Message);
        }
    }

    // The first press only arms the button; it shows how many captures would go and disarms by itself.
    private void SetConfirmingClear(bool confirming)
    {
        confirmTimer.Stop();
        confirmingClear = confirming;
        ClearHistoryButton.Content = confirming
            ? UiLanguage.Format("Confirm delete all ({0})", Entries.ItemCount) : UiLanguage.Get("Delete all");
        ClearHistoryButton.Classes.Set("confirm", confirming);
        if (confirming)
            confirmTimer.Start();
    }

    // Keeps the keyboard on the list so several captures can be removed with repeated Delete presses.
    private void DeleteSelected(CaptureHistory.Entry entry)
    {
        var index = Entries.SelectedIndex;
        DeleteCapture(entry);
        if (Entries.ItemCount == 0)
            return;
        Entries.SelectedIndex = Math.Clamp(index, 0, Entries.ItemCount - 1);
        Avalonia.Threading.Dispatcher.UIThread.Post(
            () => (Entries.ContainerFromIndex(Entries.SelectedIndex) as Control)?.Focus(NavigationMethod.Directional),
            Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void OpenSelected()
    {
        if (Entries.SelectedItem is CaptureHistory.Entry entry)
            RequestImageAction(entry, HistoryImageAction.Open);
    }

    private void UpdateActions()
    {
        DeleteEntryButton.IsEnabled = markedPaths.Count > 0;
        DeleteEntryButton.IsVisible = Entries.ItemCount > 0;
        var label = UiLanguage.Get("Delete selected");
        DeleteEntryButton.Content = markedPaths.Count > 0 ? $"{label} ({markedPaths.Count})" : label;
        ToggleSelectionButton.IsVisible = Entries.ItemCount > 0;
        ToggleSelectionButton.Content = UiLanguage.Get(markedPaths.Count == Entries.ItemCount && Entries.ItemCount > 0
            ? "Deselect all" : "Select all");
    }

    private void EditHistory(Action action)
    {
        try
        {
            action();
            Reload();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Reload();
            SetStatus(exception.Message);
        }
    }

    private async Task DragCaptureAsync(CaptureHistory.Entry entry, PointerPressedEventArgs trigger)
    {
        dragging = true;
        SetStatus("");
        try
        {
            var bytes = OpenImage?.Invoke(entry) ?? await File.ReadAllBytesAsync(entry.Path);
            await DragExport.StartAsync(Entries, bytes, entry.Created, trigger);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            Reload();
            SetStatus(UiLanguage.Get("That capture file no longer exists."));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or
            ArgumentException or NotSupportedException)
        {
            SetStatus(UiLanguage.Get("Could not start dragging the image."));
        }
        finally
        {
            dragging = false;
        }
    }

    private void SetStatus(string text)
    {
        StatusText.Text = text;
        StatusText.IsVisible = text.Length > 0;
    }
}
