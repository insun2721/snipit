using Avalonia.Automation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Layout;
using Avalonia.Threading;
using SnipIt.Services;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow : Window
{
    private static readonly (string Name, Color Value)[] StrokeColors =
    [
        ("Red", Color.FromRgb(234, 49, 64)),
        ("Blue", Color.FromRgb(27, 100, 218)),
        ("Green", Color.FromRgb(0, 140, 87)),
        ("Amber", Color.FromRgb(255, 193, 7)),
        ("Black", Color.FromRgb(25, 31, 40)),
        ("White", Colors.White)
    ];
    private readonly CancellationTokenSource closing = new();
    private readonly DesktopPreferences preferences = DesktopPreferences.Load();
    private readonly Dictionary<EditorTool, ToggleButton> toolButtons = [];
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private string shortcutNote = "";
    private Bitmap? clipboardBitmap;
    private WindowsCaptureShortcuts? windowsShortcuts;
    private MacCaptureShortcuts? macShortcuts;
    private IDisposable? linuxShortcuts;
    private CancellationTokenSource? linuxPortalShortcuts;
    private byte[]? lastSilentCapture;
    private CaptureHistory.Entry? lastSilentHistory;
    private CaptureHistory.Entry? historyEntry;
    private bool initialized;
    private bool historyDirty;
    private bool busy;
    private GifRecordingWindow? recording;
    private GifPlayback? gifPlayback;
    private Window? captureToast;
    private CaptureQuickCard? quickCaptureCard;
    internal bool IsBusy => busy;
    internal bool SilentCapture => preferences.SilentCapture;
    internal bool StartInTray => preferences.StartInTray;
    internal event Action? SilentCaptureChanged;
    internal event Action? InterfaceLanguageChanged;
    internal Action? ExitApplication { get; set; }

    internal EditorWindow(string? initialPath)
    {
        UiLanguage.Korean = preferences.KoreanInterface;
        Palette.Apply(preferences.Theme);
        InitializeComponent();
        Title = $"SnipIt v{CurrentVersion.ToString(3)}";
        using (var icon = AssetLoader.Open(new Uri(OperatingSystem.IsWindows()
            ? "avares://SnipIt-Avalonia/Assets/icon.ico"
            : "avares://SnipIt-Avalonia/Assets/brand-icon.png")))
            Icon = new WindowIcon(icon);
        InitializeStrokeColors();
        var widths = new[] { 1, 2, 3, 4, 5, 6, 8, 10, 12, 16, 20, 24, 32, 40, 48 }
            .Select(pixels => new StrokeWidthOption(pixels)).ToArray();
        StrokeWidthPicker.ItemsSource = widths;
        StrokeWidthPicker.SelectedItem = widths.Single(option => option.Pixels == 4);
        StrokeWidthPicker.SelectionChanged += (_, _) =>
            Surface.SelectedWidth = StrokeWidthPicker.SelectedItem is StrokeWidthOption option ? option.Pixels : 4;
        InitializeInlineText();
        InitializeImageContextMenu();
        InitializeTools();
        InitializeCaptureModes();
        UiChrome.AddMenuIcons((MenuFlyout)CaptureModesButton.Flyout!);
        UiChrome.AddMenuIcons((MenuFlyout)MoreButton.Flyout!);

        HomeOpenButton.Click += async (_, _) => await RunAsync(OpenAsync);
        foreach (var (mode, item) in new[] { (CaptureMode.Region, RegionModeItem), (CaptureMode.Desktop, DesktopModeItem),
            (CaptureMode.Window, WindowModeItem), (CaptureMode.Gif, GifModeItem), (CaptureMode.Scrolling, ScrollingModeItem) })
            item.IsVisible = HasCaptureModes && CaptureModeAvailable(mode);
        PinCaptureModeItem.Click += async (_, _) => await RunCaptureAsync(CaptureMode.Region, pin: true);
        CaptureButton.Click += async (_, _) => await RunCaptureAsync(CaptureMode.Region);
        RegionModeItem.Click += async (_, _) => await RunCaptureAsync(CaptureMode.Region);
        DesktopModeItem.Click += async (_, _) => await RunCaptureAsync(CaptureMode.Desktop);
        WindowModeItem.Click += async (_, _) => await RunCaptureAsync(CaptureMode.Window);
        GifModeItem.Click += async (_, _) => await RunCaptureAsync(CaptureMode.Gif);
        ScrollingModeItem.Click += async (_, _) => await RunCaptureAsync(CaptureMode.Scrolling);
        OpenItem.Click += async (_, _) => await RunAsync(OpenAsync);
        UndoButton.Click += (_, _) => StepHistory(redo: false);
        RedoButton.Click += (_, _) => StepHistory(redo: true);
        EqualSidesButton.IsCheckedChanged += (_, _) => Surface.EqualSides = EqualSidesButton.IsChecked == true;
        ApplyCropButton.Click += (_, _) => ApplyCrop();
        CancelToolButton.Click += (_, _) => SelectTool(EditorTool.None);
        Surface.RegionChanged += UpdateDimensions;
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
            if (historyEntry is not null)
                historyDirty = true;
            UpdateButtons();
        };
        PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty || args.Property == WindowStateProperty)
                UpdateGifPlayback();
        };
        SizeChanged += (_, e) =>
        {
            Classes.Set("compact", e.NewSize.Height < 500);
            Classes.Set("narrow", e.NewSize.Width < 920);
            Classes.Set("tight", e.NewSize.Width < 760);
        };
        CopyButton.Click += async (_, _) => await RunAsync(CopyAsync);
        SaveButton.Click += async (_, _) => await RunAsync(SaveAsync);
        PasteItem.Click += async (_, _) => await RunAsync(PasteAsync);
        OcrItem.Click += async (_, _) => await RunAsync(RecognizeTextAsync);
        PinImageItem.Click += async (_, _) => await RunAsync(PinCurrentImageAsync);
        PinClipboardItem.Click += async (_, _) => await PinClipboardImageAsync();
        ClosePinsItem.Click += (_, _) => ClosePinnedImages();
        HistoryItem.Click += (_, _) => SetHistoryVisible(!HistoryRail.IsVisible);
        HistoryToggleButton.Click += (_, _) => SetHistoryVisible(HistoryToggleButton.IsChecked == true);
        ShortcutsItem.Click += async (_, _) => await RunAsync(ShowShortcutsAsync);
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        OpenItem.InputGesture = new KeyGesture(Key.O, command);
        PinImageItem.InputGesture = new KeyGesture(Key.P, command | KeyModifiers.Shift);
        HistoryItem.InputGesture = new KeyGesture(Key.H, command | KeyModifiers.Shift);
        FitItem.InputGesture = new KeyGesture(Key.D0, command);
        ActualSizeItem.InputGesture = new KeyGesture(Key.D1, command);
        ShortcutsItem.InputGesture = new KeyGesture(Key.F1);
        statusTimer.Tick += (_, _) =>
        {
            // Progress messages stay while the action runs; results fade so they stop covering the image.
            if (!busy)
                SetStatus("");
        };
        HistoryPanel.HideRequested += () => SetHistoryVisible(false);
        HistoryPanel.ImageActionRequested += async (entry, action) => await RunHistoryImageActionAsync(entry, action);
        // Dragging the open capture out of the list hands over what the editor shows, edits included.
        HistoryPanel.OpenImage = entry => !busy && historyEntry?.Path == entry.Path && Surface.Document is { } document
            ? gifPlayback?.Data ?? document.Export(Surface.ExportRegion)
            : null;
        FitItem.Click += (_, _) => Surface.SetFit(true);
        ActualSizeItem.Click += (_, _) => Surface.SetFit(false);
        ZoomFitButton.Click += (_, _) => Surface.SetFit(true);
        ZoomActualButton.Click += (_, _) => Surface.SetFit(false);
        ZoomOutButton.Click += (_, _) => Surface.StepZoom(-1);
        ZoomInButton.Click += (_, _) => Surface.StepZoom(1);
        SettingsButton.Click += (_, _) => ShowSettings();
        UpdatesItem.IsVisible = GitHubUpdateClient.PlatformAsset is not null;
        UpdatesItem.Click += async (_, _) => await RunAsync(ShowUpdatesAsync);
        UpdateButton.Click += async (_, _) => await RunAsync(ShowUpdatesAsync);
        Opened += async (_, _) =>
        {
            if (initialized)
                return;
            initialized = true;
            ApplyPreferences();
            HistoryPanel.Reload();
            _ = Task.Run(DragExport.Cleanup);
            if (!string.IsNullOrWhiteSpace(initialPath))
                await OpenImagePathAsync(initialPath);
        };
        Closed += (_, _) =>
        {
            closing.Cancel();
            statusTimer.Stop();
            CloseCaptureNotifications();
            ClosePinnedImages();
            if (OperatingSystem.IsWindows())
                windowsShortcuts?.Dispose();
            macShortcuts?.Dispose();
            linuxShortcuts?.Dispose();
            linuxPortalShortcuts?.Cancel();
            Surface.AnimationFrame = null;
            gifPlayback?.Dispose();
            Surface.Document?.Dispose();
            closing.Dispose();
            DragExport.CleanupAtExit();
        };
        Closing += (_, _) =>
        {
            FinishInlineText(apply: true);
            SaveCurrentHistory();
        };
        UiLanguage.Apply(this);
        UpdateShortcutHints();
        UpdateButtons();
    }

    private static string CommandKey(string key) => OperatingSystem.IsMacOS() ? "⌘" + key : "Ctrl+" + key;

    private static string WithShortcut(string label, string shortcut) =>
        shortcut.Length == 0 ? UiLanguage.Get(label) : $"{UiLanguage.Get(label)} ({shortcut})";

    // Tooltips are rebuilt from the current language and key bindings.
    private void UpdateShortcutHints()
    {
        ToolTip.SetTip(CaptureButton, WithShortcut(HasCaptureModes ? "Select area" : "Capture",
            CaptureShortcut(CaptureMode.Region)));
        UpdateCaptureModeHints();
        ToolTip.SetTip(HomeOpenButton, WithShortcut("Open image", CommandKey("O")));
        ToolTip.SetTip(HistoryToggleButton, WithShortcut("Show or hide capture history",
            OperatingSystem.IsMacOS() ? "⌘⇧H" : "Ctrl+Shift+H"));
        ToolTip.SetTip(CopyButton, WithShortcut("Copy", CommandKey("C")));
        ToolTip.SetTip(SaveButton, WithShortcut("Save as…", CommandKey("S")));
        ToolTip.SetTip(UndoButton, WithShortcut("Undo", CommandKey("Z")));
        ToolTip.SetTip(RedoButton, WithShortcut("Redo", OperatingSystem.IsMacOS() ? "⌘⇧Z" : "Ctrl+Y"));
        ToolTip.SetTip(ZoomOutButton, WithShortcut("Zoom out", CommandKey("−")));
        ToolTip.SetTip(ZoomInButton, WithShortcut("Zoom in", CommandKey("+")));
        ToolTip.SetTip(ZoomActualButton, WithShortcut("Actual size (100%)", CommandKey("1")));
        ToolTip.SetTip(ZoomFitButton, WithShortcut("Fit image to window", CommandKey("0")));
        foreach (var (tool, button) in toolButtons)
        {
            var key = preferences.ToolKeys.TryGetValue(tool, out var assigned) && assigned != Key.None
                ? assigned.ToString() : "";
            var name = AutomationProperties.GetName(button) ?? "";
            ToolTip.SetTip(button, key.Length == 0 ? name : $"{name} ({key})");
        }
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || InlineTextInput.IsKeyboardFocusWithin)
            return;
        if (e.Key == Key.F1 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            await RunAsync(ShowShortcutsAsync);
        }
        else if (e.Key == Key.Escape && inlineTextPoint is not null)
        {
            FinishInlineText(apply: false);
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
        else if (!OperatingSystem.IsWindows() && e.Key == Key.C &&
            e.KeyModifiers is (KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift))
        {
            e.Handled = true;
            await RunCaptureAsync(CaptureMode.Region);
        }
        else if (!busy && e.Key == Key.P && Surface.Document is not null &&
            e.KeyModifiers is (KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift))
        {
            e.Handled = true;
            await RunAsync(PinCurrentImageAsync);
        }
        else if (!busy && e.Key == Key.H &&
            e.KeyModifiers is (KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift))
        {
            // Not Ctrl/⌘+H alone: macOS reserves ⌘H for hiding the app.
            e.Handled = true;
            SetHistoryVisible(!HistoryRail.IsVisible);
        }
        else if (!busy && (e.KeyModifiers & ~KeyModifiers.Shift) is KeyModifiers.Control or KeyModifiers.Meta &&
            e.Key is Key.Z or Key.Y)
        {
            e.Handled = StepHistory(e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
        else if (!busy && (e.KeyModifiers & ~KeyModifiers.Shift) is KeyModifiers.Control or KeyModifiers.Meta &&
            e.Key is Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract)
        {
            if (Surface.Document is not null)
                Surface.StepZoom(e.Key is Key.OemPlus or Key.Add ? 1 : -1);
            e.Handled = true;
        }
        else if (!busy && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta &&
            e.Key is Key.D0 or Key.NumPad0 or Key.D1 or Key.NumPad1)
        {
            if (Surface.Document is not null)
                Surface.SetFit(e.Key is Key.D0 or Key.NumPad0);
            e.Handled = true;
        }
        else if (!busy && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            var action = e.Key switch
            {
                Key.C when Surface.Document is not null => CopyAsync,
                Key.V => PasteAsync,
                Key.S when Surface.Document is not null => SaveAsync,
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

    private Task OpenImagePathAsync(string path) => RunAsync(async () =>
    {
        ShowImage(await File.ReadAllBytesAsync(path, closing.Token));
        historyEntry = CaptureHistory.List().FirstOrDefault(entry => Path.GetFullPath(path) == entry.Path);
        if (historyEntry is not null)
            HistoryPanel.Reload(historyEntry);
    });

    internal async Task ActivateExistingAsync(string? path)
    {
        ShowEditor();
        if (!string.IsNullOrWhiteSpace(path))
            await OpenImagePathAsync(path);
    }

    internal void ShowEditor()
    {
        if (!IsVisible)
        {
            Show();
            if (HistoryRail.IsVisible)
                HistoryPanel.Reload(historyEntry);
        }
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    internal void SetSilentCapture(bool enabled)
    {
        preferences.SilentCapture = enabled;
        SavePreferences();
        SilentCaptureChanged?.Invoke();
        SetStatus(enabled ? "Silent capture enabled." : "Silent capture disabled.");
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
        historyEntry = lastSilentHistory;
        ShowEditor();
        if (HistoryRail.IsVisible)
            HistoryPanel.Reload(historyEntry);
    }

    internal async void ShowSettings()
    {
        if (busy)
            return;
        ShowEditor();
        await RunAsync(async () =>
        {
            var oldLogin = preferences.RunAtLogin;
            var oldLanguage = preferences.KoreanInterface;
            var oldHistoryLimit = preferences.HistoryLimit;
            if (!await new SettingsWindow(preferences, ShowUpdatesAsync) { Icon = Icon }.ShowDialog<bool>(this))
                return;
            if ((OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) && preferences.RunAtLogin != oldLogin)
            {
                try
                {
                    if (OperatingSystem.IsWindows())
                        WindowsCapture.ApplyLoginSetting(preferences.RunAtLogin);
                    else if (OperatingSystem.IsMacOS())
                        MacLoginItem.Apply(preferences.RunAtLogin);
                    else if (OperatingSystem.IsLinux())
                        LinuxDesktop.ApplyLoginSetting(preferences.RunAtLogin);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    preferences.RunAtLogin = oldLogin;
                    SetStatus(exception.Message, keep: true);
                }
            }
            var saved = SavePreferences();
            if (!saved)
                preferences.HistoryLimit = oldHistoryLimit;
            if (oldLanguage != preferences.KoreanInterface)
            {
                UiLanguage.Korean = preferences.KoreanInterface;
                UiLanguage.Apply(this);
                RefreshUpdateIndicator();
                HistoryPanel.RefreshLanguage();
                foreach (var pin in pinnedImages)
                    UiLanguage.Apply(pin);
                if (captureToast is { } toast)
                    UiLanguage.Apply(toast);
                quickCaptureCard?.Close();
                UpdateToolOptions();
                SetShortcutStatus(shortcutNote);
                InterfaceLanguageChanged?.Invoke();
            }
            ApplyPreferences();
            SilentCaptureChanged?.Invoke();
            if (saved && preferences.CaptureHistory && preferences.HistoryLimit > 0)
            {
                try { await Task.Run(() => CaptureHistory.Trim(preferences.HistoryLimit)); }
                finally { HistoryPanel.Reload(historyEntry); }
            }
        });
    }

    private void SetHistoryVisible(bool visible)
    {
        if (visible)
            SaveCurrentHistory();
        HistoryRail.IsVisible = visible;
        HistoryToggleButton.IsChecked = visible;
        if (visible)
            HistoryPanel.Reload(historyEntry);
    }

    private bool SavePreferences()
    {
        try
        {
            preferences.Save();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus(exception.Message, keep: true);
            return false;
        }
    }

    private void ApplyPreferences()
    {
        Surface.SetFit(preferences.FitToWindow);
        if (preferences.CheckUpdates && GitHubUpdateClient.PlatformAsset is not null)
            _ = CheckUpdatesInBackgroundAsync(closing.Token);
        UpdateShortcutHints();
        if (OperatingSystem.IsMacOS())
        {
            ApplyMacShortcuts();
            return;
        }
        if (OperatingSystem.IsLinux())
        {
            ApplyLinuxShortcuts();
            return;
        }
        if (!OperatingSystem.IsWindows())
            return;

        foreach (var (mode, item) in new[] { (CaptureMode.Region, RegionModeItem),
            (CaptureMode.Desktop, DesktopModeItem), (CaptureMode.Window, WindowModeItem), (CaptureMode.Gif, GifModeItem),
            (CaptureMode.Scrolling, ScrollingModeItem) })
        {
            item.InputGesture = WindowsCaptureShortcuts.TryParse(preferences.CaptureKeys[mode], out var gesture, out _)
                ? gesture : null;
        }
        if (TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle)
            return;
        windowsShortcuts?.Dispose();
        windowsShortcuts = new WindowsCaptureShortcuts(this, handle.Handle, preferences.CaptureKeys,
            async mode => await RunCaptureAsync(mode, atPointer: true));
        SetShortcutStatus(windowsShortcuts.Unavailable.Count > 0
            ? UiLanguage.Format("Unavailable shortcuts: {0}. Another app may be using them.", string.Join(", ", windowsShortcuts.Unavailable))
            : "");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private void ApplyMacShortcuts()
    {
        foreach (var (mode, item) in new[] { (CaptureMode.Region, RegionModeItem), (CaptureMode.Desktop, DesktopModeItem),
            (CaptureMode.Window, WindowModeItem), (CaptureMode.Gif, GifModeItem), (CaptureMode.Scrolling, ScrollingModeItem) })
            item.InputGesture = MacCaptureShortcuts.Gesture(preferences.CaptureKeys[mode]);
        macShortcuts?.Dispose();
        macShortcuts = null;
        try
        {
            macShortcuts = new MacCaptureShortcuts(preferences.CaptureKeys,
                async mode => await RunCaptureAsync(mode, atPointer: true));
            SetShortcutStatus(macShortcuts.Unavailable.Count > 0
                ? UiLanguage.Format("Unavailable shortcuts: {0}. Another app may be using them.", string.Join(", ", macShortcuts.Unavailable))
                : "");
        }
        catch (Exception exception) when (exception is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            SetShortcutStatus(exception.Message);
        }
    }

    // X11 takes the keys from the whole desktop itself. Wayland hands the shortcuts to the desktop's GlobalShortcuts
    // portal, which may ask the user to confirm them; the bindings are only suggestions there.
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private void ApplyLinuxShortcuts()
    {
        foreach (var (mode, item) in new[] { (CaptureMode.Region, RegionModeItem), (CaptureMode.Desktop, DesktopModeItem),
            (CaptureMode.Window, WindowModeItem), (CaptureMode.Gif, GifModeItem), (CaptureMode.Scrolling, ScrollingModeItem) })
            item.InputGesture = LinuxX11.TryParse(preferences.CaptureKeys[mode], out _, out _, out var gesture) ? gesture : null;
        linuxShortcuts?.Dispose();
        linuxShortcuts = null;
        linuxPortalShortcuts?.Cancel();
        linuxPortalShortcuts = null;
        async void Capture(CaptureMode mode) => await RunCaptureAsync(mode, atPointer: true);
        if (LinuxSession.IsX11)
        {
            try
            {
                var keys = new List<(uint, uint, Action)>();
                var names = new Dictionary<(uint, uint), string>();
                foreach (var (mode, binding) in preferences.CaptureKeys)
                {
                    if (binding.Length == 0 || !LinuxX11.TryParse(binding, out var symbol, out var modifiers, out _))
                        continue;
                    keys.Add((symbol, modifiers, () => Capture(mode)));
                    names[(symbol, modifiers)] = binding;
                }
                var grab = new LinuxX11.KeyGrab(keys);
                linuxShortcuts = grab;
                SetShortcutStatus(grab.Failed.Count > 0
                    ? UiLanguage.Format("Unavailable shortcuts: {0}. Another app may be using them.",
                        string.Join(", ", grab.Failed.Select(key => names.GetValueOrDefault(key, "?"))))
                    : "");
            }
            catch (Exception exception) when (exception is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
            {
                SetShortcutStatus(exception.Message);
            }
            return;
        }
        var portal = new CancellationTokenSource();
        linuxPortalShortcuts = portal;
        // Every mode is offered, so one without a binding here can still get a shortcut in the desktop's settings.
        var bindings = preferences.CaptureKeys.ToDictionary(binding => binding.Key, binding => binding.Value);
        _ = Task.Run(async () =>
        {
            try
            {
                await LinuxPortal.RunGlobalShortcutsAsync(bindings, mode => Dispatcher.UIThread.Post(() => Capture(mode)), portal.Token);
            }
            catch (OperationCanceledException) when (portal.IsCancellationRequested) { }
            catch (Exception) when (!portal.IsCancellationRequested)
            {
                Dispatcher.UIThread.Post(() => SetShortcutStatus("Global shortcuts are not available on this desktop. Use the tray or this window to capture."));
            }
        });
    }

    private void SaveCurrentHistory()
    {
        if (!historyDirty || !preferences.CaptureHistory || historyEntry is null || Surface.Document is not { } document)
            return;
        try
        {
            CaptureHistory.Replace(historyEntry, document.Export(document.Region));
            historyDirty = false;
            HistoryPanel.RefreshPreview(historyEntry);
        }
        catch (IOException exception) { SetStatus(exception.Message, keep: true); }
        catch (UnauthorizedAccessException exception) { SetStatus(exception.Message, keep: true); }
    }

    private void InitializeStrokeColors()
    {
        foreach (var (name, color) in StrokeColors)
        {
            var dot = new Border
            {
                Width = 15,
                Height = 15,
                CornerRadius = new Avalonia.CornerRadius(8),
                Background = new SolidColorBrush(color),
                BorderThickness = color == Colors.White ? new Thickness(1) : default,
                BorderBrush = Brushes.Gray
            };
            // The inks never change with the theme; the dark theme only draws a ring so the near-black one shows on its panel.
            Control swatch = name == "Black"
                ? new Panel { Children = { dot, new Border { CornerRadius = dot.CornerRadius, BorderThickness = new Thickness(1),
                    [!Border.BorderBrushProperty] = Palette.Brush("SnipInkEdgeBrush") } } }
                : dot;
            var button = new ToggleButton { Classes = { "swatch" }, IsChecked = color == Surface.SelectedColor, Content = swatch };
            ToolTip.SetTip(button, name);
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) =>
            {
                Surface.SelectedColor = color;
                ApplyInlineTextStyle();
                foreach (var item in ColorPalette.Children.OfType<ToggleButton>())
                    item.IsChecked = item == button;
            };
            ColorPalette.Children.Add(button);
        }
    }

    private void SelectTool(EditorTool tool)
    {
        if (gifPlayback is not null && tool != EditorTool.None)
            return;
        if (tool != EditorTool.Text)
            FinishInlineText(apply: true);
        Surface.SetTool(tool);
        UpdateToolOptions();
        if (tool == EditorTool.Text)
            Dispatcher.UIThread.Post(() =>
            {
                if (Surface.Tool == EditorTool.Text)
                    toolButtons[EditorTool.Text].BringIntoView();
            }, DispatcherPriority.Loaded);
        SetStatus("");
    }

    private void ApplyCrop()
    {
        Surface.ApplyCrop();
        UpdateToolOptions();
        SetStatus("Crop applied.");
    }

    private bool StepHistory(bool redo)
    {
        FinishInlineText(apply: true);
        if (!Surface.StepHistory(redo))
            return false;
        SetStatus(redo ? "Edit reapplied." : "Edit undone.");
        return true;
    }

    private void UpdateToolOptions()
    {
        var tool = Surface.Tool;
        foreach (var (mode, button) in toolButtons)
            button.IsChecked = tool == mode;
        ToolOptions.IsVisible = tool != EditorTool.None;
        ApplyCropButton.IsVisible = tool == EditorTool.Crop;
        ColorOptions.IsVisible = tool is EditorTool.Rectangle or EditorTool.Arrow or EditorTool.Pencil or
            EditorTool.Line or EditorTool.Ellipse or EditorTool.Text;
        WidthOptions.IsVisible = tool is EditorTool.Rectangle or EditorTool.Arrow or EditorTool.Pencil or
            EditorTool.Line or EditorTool.Ellipse or EditorTool.Highlight;
        EqualSidesButton.IsVisible = tool is EditorTool.Rectangle or EditorTool.Ellipse;
        if (EqualSidesButton.IsVisible)
        {
            var circle = tool == EditorTool.Ellipse;
            EqualSidesIcon.Data = UiChrome.Icon(circle ? "CircleIcon" : "SquareIcon").Data;
            EqualSidesLabel.Text = UiLanguage.Get(circle ? "Circle" : "Square");
            AutomationProperties.SetName(EqualSidesButton, EqualSidesLabel.Text);
        }
        TextOptions.IsVisible = tool == EditorTool.Text;
        if (TextOptions.IsVisible)
            LoadInlineTextFonts();
        CancelToolButton.Content = UiLanguage.Get(tool == EditorTool.Crop ? "Cancel" : "Done");
        ToolHint.Text = UiLanguage.Get(tool switch
        {
            EditorTool.Crop => "Drag an edge or corner to crop. Drag the image to move it.",
            EditorTool.Rectangle => "Drag diagonally to draw a rectangle. Hold Shift for a square.",
            EditorTool.Arrow => "Drag from the tail to the arrow tip.",
            EditorTool.Pencil => "Drag on the image to draw.",
            EditorTool.Line => "Drag between two points.",
            EditorTool.Ellipse => "Drag to draw an ellipse. Hold Shift for a circle.",
            EditorTool.Text => "Click the image to type. Enter applies, Esc cancels.",
            EditorTool.Highlight => "Drag to highlight. Hold Shift for a horizontal stroke.",
            EditorTool.Mosaic => "Drag a rectangle to pixelate it.",
            EditorTool.Blur => "Drag a rectangle to blur it.",
            _ => ""
        });
    }

    private void UpdateDimensions()
    {
        var bounds = Surface.ExportRegion;
        DimensionsText.Text = $"{bounds.Width} × {bounds.Height} px";
        DimensionsBadge.IsVisible = true;
        UpdateZoom();
    }

    private void UpdateZoom()
    {
        ZoomPercentText.Text = $"{Surface.ZoomPercent}%";
        UpdateInlineTextPosition();
    }

    private void SetStatus(string text, bool keep = false)
    {
        statusTimer.Stop();
        StatusText.Text = UiLanguage.Get(text);
        StatusText.IsVisible = text.Length != 0;
        CanvasStatus.IsVisible = StatusText.IsVisible || ShortcutStatus.IsVisible;
        if (text.Length != 0 && !keep)
            statusTimer.Start();
    }

    private void SetShortcutStatus(string text)
    {
        shortcutNote = text;
        ShortcutStatus.Text = UiLanguage.Get(text);
        ShortcutStatus.IsVisible = text.Length != 0;
        CanvasStatus.IsVisible = StatusText.IsVisible || ShortcutStatus.IsVisible;
    }

    private void ShowImage(byte[] bytes, bool preserveGif = false)
    {
        closing.Token.ThrowIfCancellationRequested();
        var document = EditorDocument.Open(bytes);
        GifPlayback? next;
        try { next = GifPlayback.Open(bytes, Surface, preserveGif); }
        catch
        {
            document.Dispose();
            throw;
        }
        FinishInlineText(apply: true);
        SaveCurrentHistory();
        historyEntry = null;
        historyDirty = false;
        var old = Surface.Document;
        Surface.AnimationFrame = next?.Bitmap;
        gifPlayback?.Dispose();
        gifPlayback = next;
        GifPreviewBadge.IsVisible = next is not null;
        Surface.SetDocument(document);
        old?.Dispose();
        EmptyState.IsVisible = false;
        ZoomBar.IsVisible = true;
        Surface.SetFit(preferences.FitToWindow);
        UpdateToolOptions();
        UpdateGifPlayback();
    }

    private void UpdateGifPlayback() =>
        gifPlayback?.SetPlaying(IsVisible && WindowState != WindowState.Minimized);

    private async Task RunAsync(Func<Task> action)
    {
        if (busy || closing.IsCancellationRequested)
            return;

        FinishInlineText(apply: true);
        busy = true;
        SetStatus("");
        UpdateButtons();
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            if (!closing.IsCancellationRequested)
                SetStatus(exception.Message, keep: true);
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
        CaptureButton.IsEnabled = CaptureModesButton.IsEnabled = OpenItem.IsEnabled = !busy;
        UpdateButton.IsEnabled = UpdatesItem.IsEnabled = !busy;
        HeaderModes.IsEnabled = HomeModes.IsEnabled = HomeOpenButton.IsEnabled = !busy;
        HistoryPanel.IsEnabled = !busy;
        Surface.IsEnabled = ZoomBar.IsEnabled = !busy;
        var document = Surface.Document;
        EditToolbar.IsVisible = document is not null && gifPlayback is null;
        var hasImage = !busy && document is not null;
        foreach (var button in toolButtons.Values)
            button.IsEnabled = hasImage && gifPlayback is null;
        ToolOptions.IsEnabled = hasImage && gifPlayback is null;
        CopyButton.IsEnabled = SaveButton.IsEnabled = PinImageItem.IsEnabled = OcrItem.IsEnabled =
            FitItem.IsEnabled = ActualSizeItem.IsEnabled = hasImage;
        UndoButton.IsEnabled = !busy && document?.CanUndo == true;
        RedoButton.IsEnabled = !busy && document?.CanRedo == true;
    }
}
