using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow : Window
{
    private readonly CancellationTokenSource closing = new();
    private readonly DesktopPreferences preferences = DesktopPreferences.Load();
    private readonly ShellPlatform platform;
    private Bitmap? clipboardBitmap;
    private WindowsCaptureShortcuts? windowsShortcuts;
    private byte[]? lastSilentCapture;
    private CaptureHistory.Entry? lastSilentHistory;
    private CaptureHistory.Entry? historyEntryValue;
    private bool initialized;
    private bool historyDirty;
    private bool busy;
    private GifRecordingWindow? recording;
    internal bool IsBusy => busy;
    // Silent capture is the quick card or copy-only; the tray item toggles between that and opening the editor.
    internal bool SilentCapture => preferences.AfterCapture != AfterCaptureAction.OpenEditor;
    internal bool StartInTray => preferences.StartInTray;
    internal event Action? SilentCaptureChanged;
    internal Action? ExitApplication { get; set; }

    private CaptureHistory.Entry? HistoryEntry
    {
        get => historyEntryValue;
        set
        {
            historyEntryValue = value;
            Strip.OpenPath = value?.Path;
            UpdateDocumentTitle();
        }
    }

    internal EditorWindow(string? initialPath, ShellPlatform? shellPlatform = null)
    {
        UiLanguage.Korean = preferences.KoreanInterface;
        AppTheme.Apply(preferences.Theme);
        platform = shellPlatform ?? ShellPlatform.Current;
        InitializeComponent();
        Strip.IsExpanded = preferences.HistoryVisible;
        InitializeWindowState();
        var version = CurrentVersion;
        Title = $"SnipIt v{version.ToString(version.Revision > 0 ? 4 : 3)}";
        using (var icon = AssetLoader.Open(new Uri(OperatingSystem.IsWindows()
            ? "avares://SnipIt-Avalonia/Assets/icon.ico"
            : "avares://SnipIt-Avalonia/Assets/brand-icon.png")))
            Icon = new WindowIcon(icon);
        InitializeOptions();
        InitializeInlineText();
        InitializeToolbar();
        InitializeCaptureBar();
        InitializeFilmstrip();
        InitializeHome();
        InitializeAutoCopy();
        InitializeDrop();
        InitializeAfterCapture();

        var command = platform.MacOS ? KeyModifiers.Meta : KeyModifiers.Control;
        PasteItem.InputGesture = new KeyGesture(Key.V, command);
        SaveAsItem.InputGesture = new KeyGesture(Key.S, command | KeyModifiers.Shift);
        ToolTip.SetTip(SaveButton, $"{UiLanguage.Get("Save")} ({(platform.MacOS ? "⌘S" : "Ctrl+S")})");
        OpenImageItem.InputGesture = new KeyGesture(Key.O, command);
        if (ShareButton.Flyout is MenuFlyout shareMenu)
        {
            var shortcutsItem = new MenuItem { Header = "Keyboard shortcuts (?)" };
            shortcutsItem.Click += async (_, _) => await ShowShortcutSheet();
            shareMenu.Items.Add(new Separator());
            shareMenu.Items.Add(shortcutsItem);
        }
        CopyButton.Click += async (_, _) => await RunAsync(CopyAsync);
        SaveButton.Click += async (_, _) => await RunAsync(SaveInstantAsync);
        SaveAsItem.Click += async (_, _) => await RunAsync(SaveAsDialogAsync);
        PinItem.Click += (_, _) => PinCurrent();
        OpenFolderItem.Click += async (_, _) => await RunAsync(OpenSaveFolderAsync);
        PasteItem.Click += async (_, _) => await RunAsync(PasteAsync);
        OcrItem.Click += async (_, _) => await RunAsync(RecognizeTextAsync);
        OpenImageItem.Click += async (_, _) => await RunAsync(OpenAsync);
        SettingsButton.Click += (_, _) => ShowSettings();
        UpdateButton.Click += async (_, _) => await RunAsync(ShowUpdatesAsync);
        ApplyCropButton.Click += (_, _) => ApplyCrop();
        CancelCropButton.Click += (_, _) => SelectTool(EditorTool.None);
        ZoomFitButton.Click += (_, _) => Surface.SetFit(true);
        ZoomActualButton.Click += (_, _) => Surface.SetFit(false);
        ZoomOutButton.Click += (_, _) => Surface.StepZoom(-1);
        ZoomInButton.Click += (_, _) => Surface.StepZoom(1);
        Surface.RegionChanged += () =>
        {
            UpdateDimensions();
            NoteEdit();
        };
        Surface.SelectionChanged += UpdateToolOptions;
        Surface.ZoomChanged += UpdateZoom;
        Surface.SizeChanged += (_, _) => UpdateZoom();
        ScalingChanged += (_, _) =>
        {
            Surface.InvalidateVisual();
            UpdateZoom();
        };
        Surface.TextRequested += BeginInlineText;
        Surface.HistoryChanged += () =>
        {
            if (HistoryEntry is not null)
                historyDirty = true;
            UpdateButtons();
            NoteEdit();
        };
        SizeChanged += (_, e) =>
        {
            Classes.Set("narrow", e.NewSize.Width < 1240);
            Classes.Set("compact", e.NewSize.Width < 980);
            Classes.Set("tight", e.NewSize.Width < 880);
            TrackWindowBounds();
        };
        Opened += async (_, _) =>
        {
            if (initialized)
                return;
            initialized = true;
            CaptureNormalBounds();
            if (OperatingSystem.IsLinux())
                _ = RegisterLinuxShortcutAsync();
            ApplyPreferences();
            RefreshRecents();
            _ = Task.Run(() => DragExport.Cleanup(DateTime.Now));
            if (!string.IsNullOrWhiteSpace(initialPath))
                await RunAsync(async () =>
                {
                    ShowImage(await File.ReadAllBytesAsync(initialPath, closing.Token));
                    HistoryEntry = CaptureHistory.List().FirstOrDefault(entry => Path.GetFullPath(initialPath) == entry.Path);
                    RefreshRecents();
                });
        };
        Closed += (_, _) =>
        {
            closing.Cancel();
            CloseAfterCaptureWindows();
            DragExport.CleanupAtExit(DateTime.Now);
            autoCopy.Dispose();
            if (OperatingSystem.IsWindows())
                windowsShortcuts?.Dispose();
            if (Surface.Document is { } document)
                ReleaseDocument(document);
            closing.Dispose();
        };
        Closing += (_, _) =>
        {
            FinishInlineText(apply: true);
            SaveCurrentHistory();
            SaveWindowState();
        };
        UiLanguage.Apply(this);
        UpdateButtons();
        UpdateToolOptions();
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || IsTextEntryFocused)
            return;
        if (e.Key == Key.Escape && inlineTextPoint is not null)
        {
            FinishInlineText(apply: false);
            e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.None)
        {
            SetFilmstripExpanded(!Strip.IsExpanded);
            e.Handled = true;
        }
        else if (!busy && ShortcutCatalog.IsHelpKey(e.Key, e.KeySymbol, e.KeyModifiers))
        {
            e.Handled = true;
            await ShowShortcutSheet();
        }
        else if (!busy && e.KeyModifiers == KeyModifiers.None && e.Key is Key.Delete or Key.Back or Key.Escape &&
            !Strip.IsKeyboardFocusWithin && Surface.HandleKey(e.Key))
        {
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && !busy && Surface.Tool != EditorTool.None)
        {
            SelectTool(EditorTool.None);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && !busy && Surface.Tool == EditorTool.Crop && e.Source is not Button)
        {
            ApplyCrop();
            e.Handled = true;
        }
        else if (!busy && e.Key == Key.S && Surface.Document is not null &&
            e.KeyModifiers is (KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift))
        {
            e.Handled = true;
            await RunAsync(SaveAsDialogAsync);
        }
        else if (!OperatingSystem.IsWindows() && e.Key == Key.C &&
            e.KeyModifiers is (KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift))
        {
            e.Handled = true;
            await RunCaptureAsync(CaptureMode.Region, editOnEscape: true);
        }
        else if (!busy && (e.KeyModifiers & ~KeyModifiers.Shift) is KeyModifiers.Control or KeyModifiers.Meta &&
            e.Key is Key.Z or Key.Y)
        {
            e.Handled = StepHistory(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
        else if (!busy && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            var action = e.Key switch
            {
                Key.C when Surface.Document is not null => CopyAsync,
                Key.V => PasteAsync,
                Key.S when Surface.Document is not null => SaveInstantAsync,
                Key.O => OpenAsync,
                _ => (Func<Task>?)null
            };
            if (action is not null)
            {
                e.Handled = true;
                await RunAsync(action);
            }
        }
        else if (!busy && e.KeyModifiers == KeyModifiers.None && Surface.Document is not null)
        {
            foreach (var (tool, key) in preferences.ToolKeys)
            {
                if (key != e.Key)
                    continue;
                SelectTool(tool);
                e.Handled = true;
                break;
            }
        }
    }

    private bool IsTextEntryFocused => InlineTextInput.IsKeyboardFocusWithin || FocusManager?.GetFocusedElement() is TextBox or ComboBox;

    internal void ShowEditor()
    {
        if (!IsVisible)
        {
            Show();
            RefreshRecents();
        }
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    internal void SetSilentCapture(bool enabled)
    {
        if (enabled)
            preferences.AfterCapture = silentChoice;
        else
        {
            if (preferences.AfterCapture != AfterCaptureAction.OpenEditor)
                silentChoice = preferences.AfterCapture;
            preferences.AfterCapture = AfterCaptureAction.OpenEditor;
        }
        preferences.SilentCapture = enabled;
        SavePreferences();
        SilentCaptureChanged?.Invoke();
        ShowInfo(enabled ? "Silent capture enabled." : "Silent capture disabled.");
    }

    internal async Task PasteFromTrayAsync()
    {
        ShowEditor();
        await RunAsync(PasteAsync);
    }

    internal void OpenLastSilentCapture()
    {
        if (lastSilentCapture is not { } data || busy)
            return;
        ShowImage(data);
        documentOrigin = lastCaptureOrigin;
        HistoryEntry = lastSilentHistory;
        ShowEditor();
        RefreshRecents();
    }

    internal async void ShowSettings()
    {
        if (busy)
            return;
        ShowEditor();
        await RunAsync(async () =>
        {
            var host = new SettingsHost
            {
                Apply = ApplySettingsChange,
                UnavailableShortcuts = () => OperatingSystem.IsWindows() && windowsShortcuts is { } shortcuts ? shortcuts.Unavailable : [],
                RecordingShortcut = SetShortcutRecording,
                ShowShortcutList = owner => _ = ShowShortcutSheet(owner)
            };
            var dialog = new SettingsWindow(preferences, host, platform);
            await dialog.ShowDialog(this);
            if (dialog.CheckUpdatesRequested)
                await ShowUpdatesAsync();
        });
    }

    // The settings window stores each change itself; this redoes what the editor derives from it.
    private string? ApplySettingsChange(SettingsChange change)
    {
        switch (change)
        {
            case SettingsChange.RunAtLogin when OperatingSystem.IsWindows():
                try { WindowsCapture.ApplyLoginSetting(preferences.RunAtLogin); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    preferences.RunAtLogin = !preferences.RunAtLogin;
                    ErrorLog.Write("sign-in setting", exception);
                    return UiLanguage.Get("Could not change the Windows sign-in setting.");
                }
                break;
            case SettingsChange.AfterCapture:
                if (preferences.AfterCapture != AfterCaptureAction.OpenEditor)
                    silentChoice = preferences.AfterCapture;
                SilentCaptureChanged?.Invoke();
                break;
            case SettingsChange.CaptureKeys:
                RegisterCaptureShortcuts();
                RefreshCaptureBar();
                RefreshHome();
                break;
            case SettingsChange.ToolKeys:
                RefreshToolbarTips();
                break;
            case SettingsChange.FitToWindow:
                Surface.SetFit(preferences.FitToWindow);
                break;
            case SettingsChange.CheckUpdates when OperatingSystem.IsWindows() && preferences.CheckUpdates:
                _ = CheckUpdatesInBackgroundAsync(closing.Token);
                break;
        }
        return null;
    }

    private bool shortcutsSuspended;

    // While a key is recorded in the settings the global shortcuts step aside, so a combination that is already taken
    // reaches the recorder instead of starting a capture.
    private void SetShortcutRecording(bool recording)
    {
        shortcutsSuspended = recording;
        if (recording)
        {
            if (OperatingSystem.IsWindows())
            {
                windowsShortcuts?.Dispose();
                windowsShortcuts = null;
            }
        }
        else
            RegisterCaptureShortcuts();
    }

    internal ShortcutCheatSheet? Sheet { get; private set; }

    internal async Task ShowShortcutSheet(Window? owner = null)
    {
        if (Sheet is not null)
            return;
        var sheet = new ShortcutCheatSheet(preferences, platform);
        Sheet = sheet;
        try { await sheet.ShowDialog(owner ?? this); }
        finally { Sheet = null; }
    }

    private Task OpenHistoryEntryAsync(CaptureHistory.Entry entry) => RunAsync(async () =>
    {
        if (HistoryEntry?.Path == entry.Path)
            return;
        ShowImage(await File.ReadAllBytesAsync(entry.Path, closing.Token));
        HistoryEntry = entry;
    });

    private bool SavePreferences()
    {
        try
        {
            preferences.Save();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("settings save", exception);
            ShowError("Could not save the settings.");
        }
        return false;
    }

    private void ApplyPreferences()
    {
        Surface.SetFit(preferences.FitToWindow);
        RefreshToolbarTips();
        RefreshCaptureBar();
        RefreshHome();
        if (!OperatingSystem.IsWindows())
            return;
        if (preferences.CheckUpdates)
            _ = CheckUpdatesInBackgroundAsync(closing.Token);
        RegisterCaptureShortcuts();
    }

    private void RegisterCaptureShortcuts()
    {
        if (!OperatingSystem.IsWindows() || shortcutsSuspended || TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle)
            return;
        windowsShortcuts?.Dispose();
        windowsShortcuts = new WindowsCaptureShortcuts(this, handle.Handle, preferences.CaptureKeys,
            async mode => await RunCaptureAsync(mode, editOnEscape: true));
        SetShortcutStatus(windowsShortcuts.Unavailable.Count > 0
            ? $"Unavailable shortcuts: {string.Join(", ", windowsShortcuts.Unavailable)}."
            : "");
    }

    private void SaveCurrentHistory()
    {
        if (!historyDirty || !preferences.CaptureHistory || HistoryEntry is null || Surface.Document is not { } document)
            return;
        try
        {
            CaptureHistory.Replace(HistoryEntry, document.Export(document.Region));
            historyDirty = false;
            Strip.RefreshPreview(HistoryEntry);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("history update", exception);
            ShowError("Could not update the capture in the history.");
        }
    }

    private async Task RegisterLinuxShortcutAsync()
    {
        try
        {
            await LinuxPortal.RunGlobalShortcutAsync(
                () => Dispatcher.UIThread.Post(async () => await RunCaptureAsync(CaptureMode.Region)), closing.Token);
            if (!closing.IsCancellationRequested)
                SetShortcutStatus("Ctrl+Shift+C is available in this window.");
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception) when (!closing.IsCancellationRequested)
        {
            SetShortcutStatus("Ctrl+Shift+C is available in this window.");
        }
    }

    private void SelectTool(EditorTool tool)
    {
        if (tool != EditorTool.Text)
            FinishInlineText(apply: true);
        if (tool is not (EditorTool.None or EditorTool.Crop))
            lastTool = tool;
        LoadToolStyle(tool);
        Surface.SetTool(tool);
        UpdateToolOptions();
    }

    private void ApplyCrop()
    {
        Surface.ApplyCrop();
        UpdateToolOptions();
        ShowSuccess("Crop applied.");
    }

    private bool StepHistory(bool redo)
    {
        FinishInlineText(apply: true);
        if (!Surface.StepHistory(redo))
            return false;
        ShowSuccess(redo ? "Edit reapplied." : "Edit undone.");
        return true;
    }

    private void UpdateDocumentTitle()
    {
        DocumentTitle.Text = Surface.Document is null ? ""
            : HistoryEntry is { } entry ? Path.GetFileName(entry.Path) : UiLanguage.Get("Untitled");
    }

    private void UpdateDimensions()
    {
        if (Surface.Document is not null)
        {
            var bounds = Surface.ExportRegion;
            DimensionsText.Text = $"{bounds.Width} × {bounds.Height}";
        }
        else
            DimensionsText.Text = "";
        UpdateZoom();
    }

    private void UpdateZoom()
    {
        ZoomPercentText.Text = $"{Surface.ZoomPercent}%";
        UpdateInlineTextPosition();
    }

    private void SetShortcutStatus(string text)
    {
        ShortcutStatus.Text = text;
        ShortcutStatus.IsVisible = text.Length != 0;
        CanvasStatus.IsVisible = ShortcutStatus.IsVisible;
    }

    internal void ShowImage(byte[] bytes)
    {
        closing.Token.ThrowIfCancellationRequested();
        var document = EditorDocument.Open(bytes);
        FinishInlineText(apply: true);
        SaveCurrentHistory();
        HistoryEntry = null;
        documentOrigin = null;
        historyDirty = false;
        var old = Surface.Document;
        autoCopy.Cancel();
        loadingDocument = true;
        try { Surface.SetDocument(document); }
        finally { loadingDocument = false; }
        if (old is not null)
            ReleaseDocument(old);
        MarkClipboardBaseline();
        SetClipboardStatus(ClipboardState.Hidden);
        var firstDocument = Home.IsVisible;
        Home.IsVisible = false;
        EditBars.IsVisible = TitleBlock.IsVisible = ZoomBar.IsVisible = Strip.IsVisible = true;
        UpdateDocumentTitle();
        UpdateDimensions();
        Surface.SetFit(preferences.FitToWindow);
        UpdateToolOptions();
        RestoreLastTool();
        if (firstDocument)
            RefreshRecents();
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (busy || closing.IsCancellationRequested)
            return;

        FinishInlineText(apply: true);
        busy = true;
        UpdateButtons();
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            if (!closing.IsCancellationRequested)
                ShowError("action", exception);
        }
        finally
        {
            busy = false;
            if (!closing.IsCancellationRequested)
                UpdateButtons();
        }
    }

    private void UpdateButtons()
    {
        var document = Surface.Document;
        var canEdit = !busy && document is not null;
        CaptureButton.IsEnabled = ModeSegment.IsEnabled = !busy;
        Strip.IsEnabled = Home.IsEnabled = ShareButton.IsEnabled = !busy;
        Surface.IsEnabled = ZoomBar.IsEnabled = !busy;
        foreach (var button in toolButtons.Values)
            button.IsEnabled = canEdit;
        ToolOptions.IsEnabled = CopyButton.IsEnabled = SaveButton.IsEnabled = SaveAsItem.IsEnabled = OcrItem.IsEnabled = PinItem.IsEnabled = canEdit;
        undoButton.IsEnabled = !busy && document?.CanUndo == true;
        redoButton.IsEnabled = !busy && document?.CanRedo == true;
    }
}
