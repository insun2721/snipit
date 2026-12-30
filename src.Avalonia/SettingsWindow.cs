using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using SnipIt.Services;

namespace SnipIt.Desktop;

internal sealed class SettingsWindow : Window
{
    internal SettingsWindow(DesktopPreferences preferences, Func<Window, Action<string>, CancellationToken, Task> checkForUpdates)
    {
        Title = UiLanguage.Get("SnipIt settings");
        Classes.Add("secondary");
        Width = 820;
        Height = 660;
        MinWidth = 640;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var windows = OperatingSystem.IsWindows();
        var linux = OperatingSystem.IsLinux();
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false,
            [!TextBlock.ForegroundProperty] = Palette.Brush("SnipDangerBrush") };

        var afterCapture = new ComboBox
        {
            ItemsSource = new[] { "Open in editor", "Quick card", "Copy captures without opening the editor" }
                .Select(UiLanguage.Get).ToArray(),
            SelectedIndex = preferences.SilentCapture ? 2 : preferences.ShowCaptureQuickCard ? 1 : 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var silentSave = Check("Save from the silent notification directly to the folder", preferences.SilentSaveToFolder);
        var history = Check("Keep capture history", preferences.CaptureHistory);
        var historyLimit = new NumericUpDown
        {
            Minimum = 0, Maximum = int.MaxValue, Value = preferences.HistoryLimit, Increment = 1,
            FormatString = "0", ParsingNumberStyle = NumberStyles.Integer
        };
        var historyLimitRow = Setting("Maximum history entries", historyLimit);
        var historyLimitHint = Hint("0 keeps all captures. Applying a limit deletes the oldest captures above it.");
        historyLimitRow.IsEnabled = historyLimitHint.IsEnabled = preferences.CaptureHistory;
        history.IsCheckedChanged += (_, _) => historyLimitRow.IsEnabled = historyLimitHint.IsEnabled = history.IsChecked == true;
        var cursor = Check("Include the pointer", preferences.IncludeCursor);
        var autoCopy = Check("Copy every new capture", preferences.CopyOnCapture);
        var autoPin = Check("Pin new captures above other windows", preferences.PinNewCaptures);
        var sound = Check("Play a capture sound", preferences.PlayCaptureSound);
        var startInTray = Check("Start in tray", preferences.StartInTray);
        var runAtLogin = Check(windows ? "Run at Windows sign-in" : "Open at login", preferences.RunAtLogin);
        var fit = Check("Fit new images to the window", preferences.FitToWindow);
        var updates = Check("Check for SnipIt updates", preferences.CheckUpdates);
        var autoDownload = Check("Download updates automatically", preferences.AutoDownloadUpdates);
        var language = new ComboBox { ItemsSource = new[] { "English", "한국어" },
            SelectedIndex = preferences.KoreanInterface ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var theme = new ComboBox { ItemsSource = new[] { "System", "Light", "Dark" }.Select(UiLanguage.Get).ToArray(),
            SelectedIndex = (int)preferences.Theme, HorizontalAlignment = HorizontalAlignment.Stretch };
        // The choice shows at once in every open window; closing without Apply returns to the saved theme.
        theme.SelectionChanged += (_, _) => Palette.Apply((AppTheme)theme.SelectedIndex);
        Closed += (_, _) => Palette.Apply(preferences.Theme);
        var directory = new TextBox { Text = preferences.SaveDirectory, PlaceholderText = "Default save folder" };
        AutomationProperties.SetName(directory, "Save folder");
        var browse = new Button { Content = "Browse…", Classes = { "dialogAction" } };
        browse.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiLanguage.Get("Choose where to save captures") });
            if (folders.Count > 0)
            {
                using var folder = folders[0];
                directory.Text = folder.TryGetLocalPath() ?? directory.Text;
            }
        };
        var folderRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8,
            Children = { directory, browse } };
        Grid.SetColumn(browse, 1);
        var formats = new ComboBox { ItemsSource = new[] { "png", "jpg", "bmp", "gif" }, SelectedItem = preferences.SaveFormat,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var shade = new NumericUpDown { Minimum = 0, Maximum = 100, Value = Math.Clamp(preferences.OverlayShade, 0, 100),
            FormatString = "0", ParsingNumberStyle = NumberStyles.Integer };
        var loupe = new ComboBox { ItemsSource = new[] { "Automatic", "Top left", "Top", "Top right", "Right",
            "Bottom right", "Bottom", "Bottom left", "Left" }.Select(UiLanguage.Get).ToArray(), SelectedIndex = Math.Clamp(preferences.MagnifierPosition, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var macSelection = Check("Use the macOS area selection", preferences.UsesMacSystemSelection);
        var fps = new ComboBox { ItemsSource = new[] { 15, 30, 60 }, SelectedItem = preferences.GifFramesPerSecond,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var duration = new NumericUpDown { Minimum = 1, Maximum = 180, Value = Math.Clamp(preferences.GifMaxSeconds, 1, 180),
            FormatString = "0", ParsingNumberStyle = NumberStyles.Integer };
        var skip = Check("Combine duplicate GIF frames", preferences.SkipDuplicateGifFrames);

        var sections = new List<(string Name, StackPanel Panel, Control[] Rows)>();
        void AddSection(string name, params Control[] controls)
        {
            var rows = controls.Select(control => control is ToggleSwitch toggle
                ? Setting(AutomationProperties.GetName(toggle)!, toggle, 82) : control).ToArray();
            var panel = new StackPanel { Margin = new Thickness(28, 20, 28, 24), MaxWidth = 760 };
            panel.Children.Add(new TextBlock { Text = name, Classes = { "sectionHeading" }, Margin = new Thickness(0, 0, 0, 8) });
            foreach (var row in rows)
                panel.Children.Add(row is TextBlock ? row : new Border { Classes = { "settingsRow" }, Child = row });
            sections.Add((name, panel, panel.Children.Skip(1).ToArray()));
        }

        var general = new List<Control> { Setting("Interface language", language), Setting("Theme", theme) };
        if (windows || OperatingSystem.IsMacOS() || linux)
            general.Add(runAtLogin);
        general.Add(startInTray);
        AddSection("General", general.ToArray());

        var capture = new List<Control> { Setting("After capture", afterCapture, 230), autoCopy, autoPin };
        if (windows)
        {
            capture.AddRange([cursor, sound, Setting("Selection shade (%)", shade), Setting("Magnifier position", loupe),
                Setting("GIF frames per second", fps), Setting("GIF time limit (seconds)", duration), skip]);
        }
        else if (OperatingSystem.IsMacOS())
        {
            // macOS's own selection has neither a shade nor a magnifier.
            var shadeRow = Setting("Selection shade (%)", shade);
            var loupeRow = Setting("Magnifier position", loupe);
            void UpdateRows() => shadeRow.IsEnabled = loupeRow.IsEnabled = macSelection.IsChecked != true;
            macSelection.IsCheckedChanged += (_, _) => UpdateRows();
            UpdateRows();
            capture.AddRange([cursor, sound, macSelection,
                Hint("Turn it off to select with SnipIt's magnifier. The macOS selection leaves the pointer out."),
                shadeRow, loupeRow, Setting("GIF frames per second", fps), Setting("GIF time limit (seconds)", duration), skip]);
        }
        else if (linux)
        {
            // Linux has its own area selection, so the shade and magnifier settings do not apply.
            capture.AddRange([cursor, sound, Setting("GIF frames per second", fps), Setting("GIF time limit (seconds)", duration), skip]);
        }
        AddSection("Capture", capture.ToArray());
        AddSection("Edit", fit);

        var shortcuts = new List<Control>();
        var captureKeys = new Dictionary<CaptureMode, TextBox>();
        if (windows || OperatingSystem.IsMacOS() || linux)
        {
            shortcuts.AddRange([SectionLabel("Global capture shortcuts"), Hint("Click a box and press the keys to use. Backspace clears it.")]);
            if (linux && !LinuxSession.IsX11)
                shortcuts.Add(Hint("On Wayland the desktop may ask to confirm these shortcuts, and they can be changed in its keyboard settings."));
            foreach (var (mode, binding) in preferences.CaptureKeys)
            {
                if (OperatingSystem.IsMacOS() && !MacCaptureShortcuts.Modes.Contains(mode))
                    continue;
                var shown = !OperatingSystem.IsMacOS() ? binding : MacCaptureShortcuts.TryParse(binding, out _) ? MacCaptureShortcuts.Display(binding) : "";
                var input = ShortcutBox(shown, () => Report(null), () => Report(!OperatingSystem.IsMacOS()
                    ? "Use unique global shortcuts such as Ctrl+Shift+C or PrintScreen."
                    : "Use unique global shortcuts with ⌘ or ⌥, such as ⌘⇧C."));
                shortcuts.Add(Setting(EditorWindow.CaptureModeLabel(mode), input));
                captureKeys.Add(mode, input);
            }
        }

        shortcuts.AddRange([SectionLabel("Editor tool shortcuts"), Hint("One letter per tool. Leave blank for no shortcut.")]);
        var toolKeys = new Dictionary<EditorTool, TextBox>();
        foreach (var (tool, key) in preferences.ToolKeys)
        {
            var input = new TextBox { Text = key == Key.None ? "" : key.ToString(), MaxLength = 1,
                HorizontalContentAlignment = HorizontalAlignment.Center };
            input.TextChanged += (_, _) =>
            {
                if (input.Text is { Length: > 0 } text && text != text.ToUpperInvariant())
                    input.Text = text.ToUpperInvariant();
            };
            shortcuts.Add(Setting(EditorWindow.ToolLabel(tool), input, 64));
            toolKeys.Add(tool, input);
        }
        var shortcutSection = sections.Count;
        AddSection("Keyboard shortcuts", shortcuts.ToArray());
        AddSection("Saving", Setting("Save folder", folderRow, 276), Setting("Default output format", formats), silentSave);
        AddSection("Capture history", history, historyLimitRow, historyLimitHint);
        if (GitHubUpdateClient.PlatformAsset is not null)
        {
            var checkNow = new Button { Content = "Check now", Classes = { "dialogAction" } };
            var updateStatus = Hint("");
            var manualCheck = new StackPanel
            {
                Spacing = 6,
                Children = { Setting("Check for updates", checkNow), updateStatus }
            };
            checkNow.Click += async (_, _) =>
            {
                using var cancellation = new CancellationTokenSource();
                void CancelCheck(object? sender, EventArgs args) => cancellation.Cancel();
                Closed += CancelCheck;
                checkNow.IsEnabled = false;
                try
                {
                    await checkForUpdates(this, message => updateStatus.Text = UiLanguage.Get(message), cancellation.Token);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (Exception exception) { updateStatus.Text = exception.Message; }
                finally
                {
                    Closed -= CancelCheck;
                    checkNow.IsEnabled = true;
                }
            };
            AddSection("Updates", updates, autoDownload, manualCheck);
        }
        AddSection("About", Setting("Version", Label(typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3) ?? "")));

        var search = new TextBox { PlaceholderText = "Search settings", Width = 380,
            HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(search, "Search settings");
        var navigation = new ListBox
        {
            Classes = { "settingsNav" },
            ItemsSource = sections.Select(section => new ListBoxItem { Content = UiLanguage.Get(section.Name) }).ToArray(),
            SelectedIndex = 0
        };
        AutomationProperties.SetName(navigation, "Settings sections");
        var noResults = Hint("No matching settings.");
        noResults.Margin = new Thickness(24, 22);
        var options = new StackPanel { Children = { noResults } };
        foreach (var (_, section, _) in sections)
            options.Children.Add(section);
        var scroll = new ScrollViewer { Content = options, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        var save = new Button { Content = "Apply", IsDefault = true, Classes = { "dialogAction", "primary" }, MinWidth = 84 };
        var cancel = new Button { Content = "Cancel", Classes = { "dialogAction" }, MinWidth = 84 };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Children = { cancel, save } };
        var footerContent = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12,
            Children = { status, actions } };
        Grid.SetColumn(actions, 1);
        var footer = new Border { Classes = { "secondaryFooter" }, Child = footerContent };
        var header = new Border { Padding = new Thickness(20, 12), Child = search,
            [!Border.BorderBrushProperty] = Palette.Brush("SnipDividerBrush"), BorderThickness = new Thickness(0, 0, 0, 1) };
        var navigationPane = new Border { Classes = { "settingsNavigation" }, Child = navigation };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("200,*"), Children = { navigationPane, scroll } };
        Grid.SetColumn(scroll, 1);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { header, body, footer } };
        Grid.SetRow(body, 1);
        Grid.SetRow(footer, 2);
        Content = layout;
        UiLanguage.Apply(this);

        var currentSection = 0;
        void UpdatePages()
        {
            var query = search.Text?.Trim() ?? "";
            var any = false;
            for (int index = 0; index < sections.Count; index++)
            {
                var (name, panel, rows) = sections[index];
                var sectionMatches = UiLanguage.Get(name).Contains(query, StringComparison.CurrentCultureIgnoreCase);
                foreach (var row in rows)
                    row.IsVisible = sectionMatches || SearchText(row).Contains(query, StringComparison.CurrentCultureIgnoreCase);
                panel.IsVisible = query.Length == 0 ? index == currentSection : rows.Any(row => row.IsVisible);
                any |= panel.IsVisible;
            }
            noResults.IsVisible = !any;
            scroll.Offset = default;
        }

        search.TextChanged += (_, _) =>
        {
            navigation.SelectedIndex = string.IsNullOrWhiteSpace(search.Text) ? currentSection : -1;
            UpdatePages();
        };
        navigation.SelectionChanged += (_, _) =>
        {
            if (navigation.SelectedIndex < 0)
                return;
            currentSection = navigation.SelectedIndex;
            search.Text = "";
            UpdatePages();
        };
        UpdatePages();

        void Report(string? problem)
        {
            status.Text = problem is null ? "" : UiLanguage.Get(problem);
            status.IsVisible = problem is not null;
        }

        void ReportShortcut(string problem, Control source)
        {
            Report(problem);
            search.Text = "";
            navigation.SelectedIndex = shortcutSection;
            Dispatcher.UIThread.Post(() =>
            {
                source.BringIntoView();
                source.Focus();
            });
        }

        KeyDown += (_, args) =>
        {
            if (args.Key == Key.F && args.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
            {
                search.Focus();
                search.SelectAll();
                args.Handled = true;
            }
            else if (args.Key == Key.Escape && args.KeyModifiers == KeyModifiers.None)
            {
                if (string.IsNullOrEmpty(search.Text))
                    Close(false);
                else
                    search.Clear();
                args.Handled = true;
            }
        };
        cancel.Click += (_, _) => Close(false);
        save.Click += (_, _) =>
        {
            var seen = new HashSet<Key>();
            var keys = new Dictionary<EditorTool, Key>();
            foreach (var (tool, box) in toolKeys)
            {
                var letter = box.Text?.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(letter))
                    keys.Add(tool, Key.None);
                else if (letter.Length != 1 || letter[0] is < 'A' or > 'Z' ||
                    !Enum.TryParse<Key>(letter, out var key) || !seen.Add(key))
                {
                    ReportShortcut("Assign a different letter to each editor shortcut.", box);
                    return;
                }
                else
                    keys.Add(tool, key);
            }

            var captures = new Dictionary<CaptureMode, string>(preferences.CaptureKeys);
            var captureGestures = new HashSet<KeyGesture>();
            foreach (var (mode, box) in captureKeys)
            {
                var binding = box.Text?.Trim() ?? "";
                if (OperatingSystem.IsLinux())
                {
                    if (binding.Length != 0 && (!LinuxX11.TryParse(binding, out _, out _, out var linuxGesture) ||
                        !captureGestures.Add(linuxGesture!)))
                    {
                        ReportShortcut("Use unique global shortcuts such as Ctrl+Shift+C or PrintScreen.", box);
                        return;
                    }
                }
                else if (!windows)
                {
                    // A Mac box shows ⌘⇧C; it is stored as Cmd+Shift+C.
                    binding = MacShortcutText(binding);
                    if (binding.Length != 0 && (!MacCaptureShortcuts.TryParse(binding, out var shortcut) ||
                        !captureGestures.Add(new KeyGesture(shortcut.Key, shortcut.Gesture))))
                    {
                        ReportShortcut("Use unique global shortcuts with ⌘ or ⌥, such as ⌘⇧C.", box);
                        return;
                    }
                }
                else if (binding.Length != 0 && (!WindowsCaptureShortcuts.TryParse(binding, out var gesture, out _) ||
                    !captureGestures.Add(gesture!)))
                {
                    ReportShortcut("Use unique global shortcuts such as Ctrl+Shift+C or PrintScreen.", box);
                    return;
                }
                captures[mode] = binding;
            }

            preferences.SilentCapture = afterCapture.SelectedIndex == 2;
            preferences.ShowCaptureQuickCard = afterCapture.SelectedIndex == 1;
            preferences.SilentSaveToFolder = silentSave.IsChecked == true;
            preferences.CaptureHistory = history.IsChecked == true;
            preferences.HistoryLimit = (int)(historyLimit.Value ?? preferences.HistoryLimit);
            preferences.IncludeCursor = cursor.IsChecked == true;
            preferences.CopyOnCapture = autoCopy.IsChecked == true;
            preferences.PinNewCaptures = autoPin.IsChecked == true;
            preferences.PlayCaptureSound = sound.IsChecked == true;
            preferences.StartInTray = startInTray.IsChecked == true;
            preferences.RunAtLogin = runAtLogin.IsChecked == true;
            preferences.FitToWindow = fit.IsChecked == true;
            preferences.CheckUpdates = updates.IsChecked == true;
            preferences.AutoDownloadUpdates = autoDownload.IsChecked == true;
            preferences.KoreanInterface = language.SelectedIndex == 1;
            preferences.Theme = (AppTheme)Math.Max(0, theme.SelectedIndex);
            preferences.SaveDirectory = directory.Text?.Trim() ?? "";
            preferences.SaveFormat = formats.SelectedItem as string ?? "png";
            preferences.OverlayShade = (int)(shade.Value ?? 24);
            preferences.MagnifierPosition = loupe.SelectedIndex;
            if (macSelection.IsChecked != preferences.UsesMacSystemSelection)
                preferences.MacSystemSelection = macSelection.IsChecked;
            preferences.GifFramesPerSecond = fps.SelectedItem is int selected ? selected : 30;
            preferences.GifMaxSeconds = (int)(duration.Value ?? 60);
            preferences.SkipDuplicateGifFrames = skip.IsChecked == true;
            preferences.ToolKeys = keys;
            preferences.CaptureKeys = captures;
            Close(true);
        };
    }

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap };

    private static TextBlock Hint(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap,
        [!TextBlock.ForegroundProperty] = Palette.Brush("SnipMutedBrush"), FontSize = 12 };

    private static ToggleSwitch Check(string label, bool enabled)
    {
        var toggle = new ToggleSwitch { IsChecked = enabled, OnContent = UiLanguage.Get("On"), OffContent = UiLanguage.Get("Off") };
        AutomationProperties.SetName(toggle, label);
        return toggle;
    }

    private static TextBlock SectionLabel(string title) => new()
    {
        Text = title, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 12, 0, 2)
    };

    private static string SearchText(Control row)
    {
        var controls = row.GetLogicalDescendants().OfType<Control>().Prepend(row);
        return string.Join(" ", controls.Select(control => control switch
        {
            TextBlock text => text.Text,
            ComboBox combo => (AutomationProperties.GetName(combo) ?? "") + " " + string.Join(" ", combo.Items),
            _ => AutomationProperties.GetName(control)
        }));
    }

    private static Grid Setting(string label, Control editor, double width = 200)
    {
        AutomationProperties.SetName(editor, label);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12,
            Children = { Label(label), editor } };
        editor.Width = width;
        editor.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(editor, 1);
        return row;
    }

    // Records the pressed combination instead of asking for its spelling to be typed.
    // ⌘⌥⇧C as shown in a Mac shortcut box, back to the Cmd+Alt+Shift+C it is stored as.
    private static string MacShortcutText(string shown)
    {
        if (shown.Length == 0 || shown.Contains('+'))
            return shown;
        var parts = new List<string>();
        var rest = shown;
        foreach (var (symbol, word) in new[] { ("⌘", "Cmd"), ("⌥", "Alt"), ("⇧", "Shift") })
        {
            if (!rest.Contains(symbol))
                continue;
            parts.Add(word);
            rest = rest.Replace(symbol, "");
        }
        if (rest.Length == 1 && char.IsDigit(rest[0]))
            rest = "D" + rest;
        parts.Add(rest);
        return string.Join("+", parts);
    }

    private static TextBox ShortcutBox(string binding, Action accepted, Action rejected)
    {
        var box = new TextBox { Text = binding, IsReadOnly = true, PlaceholderText = "Not assigned" };
        void Record(KeyEventArgs args)
        {
            var modifiers = args.KeyModifiers;
            if (args.Key is Key.Tab || modifiers == KeyModifiers.None && args.Key is Key.Escape or Key.Enter)
                return;
            args.Handled = true;
            if (modifiers == KeyModifiers.None && args.Key is Key.Back or Key.Delete)
            {
                box.Text = "";
                accepted();
                return;
            }
            if (args.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or
                Key.LWin or Key.RWin or Key.None or Key.System or Key.ImeProcessed)
                return;
            if (OperatingSystem.IsMacOS())
            {
                // On a Mac the Command key leads; Control is left to other apps.
                var mac = (modifiers.HasFlag(KeyModifiers.Meta) ? "Cmd+" : "") + (modifiers.HasFlag(KeyModifiers.Alt) ? "Alt+" : "") +
                    (modifiers.HasFlag(KeyModifiers.Shift) ? "Shift+" : "") + args.Key;
                if (modifiers.HasFlag(KeyModifiers.Control) || !MacCaptureShortcuts.TryParse(mac, out _))
                {
                    rejected();
                    return;
                }
                box.Text = MacCaptureShortcuts.Display(mac);
                accepted();
                return;
            }
            var name = (modifiers.HasFlag(KeyModifiers.Control) ? "Ctrl+" : "") + (modifiers.HasFlag(KeyModifiers.Alt) ? "Alt+" : "") +
                (modifiers.HasFlag(KeyModifiers.Shift) ? "Shift+" : "") +
                (OperatingSystem.IsLinux() && modifiers.HasFlag(KeyModifiers.Meta) ? "Super+" : "") +
                (args.Key == Key.PrintScreen ? "PrintScreen" : args.Key.ToString());
            if (OperatingSystem.IsLinux() ? !LinuxX11.TryParse(name, out _, out _, out _)
                : modifiers.HasFlag(KeyModifiers.Meta) || !WindowsCaptureShortcuts.TryParse(name, out _, out _))
            {
                rejected();
                return;
            }
            box.Text = name;
            accepted();
        }
        box.AddHandler(KeyDownEvent, (_, args) => Record(args), Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // Windows reports PrintScreen only when the key is released.
        box.AddHandler(KeyUpEvent, (_, args) =>
        {
            if (args.Key == Key.PrintScreen)
                Record(args);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return box;
    }
}
