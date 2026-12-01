using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using SnipIt.Services;

namespace SnipIt.Desktop;

internal sealed class SettingsWindow : Window
{
    internal SettingsWindow(DesktopPreferences preferences)
    {
        Title = UiLanguage.Get("SnipIt settings");
        this[!ForegroundProperty] = Palette.Brush("SnipTextBrush");
        FontSize = 13;
        Width = 520;
        Height = 640;
        MinWidth = 420;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var windows = OperatingSystem.IsWindows();
        var options = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 14, 0) };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false,
            [!TextBlock.ForegroundProperty] = Palette.Brush("SnipDangerBrush") };

        var silent = Check("Copy captures without opening the editor", preferences.SilentCapture);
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
        var runAtLogin = Check("Run at Windows sign-in", preferences.RunAtLogin);
        var fit = Check("Fit new images to the window", preferences.FitToWindow);
        var updates = Check("Check for SnipIt updates", preferences.CheckUpdates);
        var autoDownload = Check("Download updates automatically", preferences.AutoDownloadUpdates);
        updates.IsVisible = autoDownload.IsVisible = GitHubUpdateClient.PlatformAsset is not null;
        var language = new ComboBox { ItemsSource = new[] { "English", "한국어" },
            SelectedIndex = preferences.KoreanInterface ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var theme = new ComboBox { ItemsSource = new[] { "System", "Light", "Dark" }.Select(UiLanguage.Get).ToArray(),
            SelectedIndex = (int)preferences.Theme, HorizontalAlignment = HorizontalAlignment.Stretch };
        // The choice shows at once in every open window; closing without Apply returns to the saved theme.
        theme.SelectionChanged += (_, _) => Palette.Apply((AppTheme)theme.SelectedIndex);
        Closed += (_, _) => Palette.Apply(preferences.Theme);
        var directory = new TextBox { Text = preferences.SaveDirectory, PlaceholderText = "Default save folder" };
        AutomationProperties.SetName(directory, "Save folder");
        var browse = new Button { Content = "Browse…" };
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
        var fps = new ComboBox { ItemsSource = new[] { 15, 30, 60 }, SelectedItem = preferences.GifFramesPerSecond,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var duration = new NumericUpDown { Minimum = 1, Maximum = 180, Value = Math.Clamp(preferences.GifMaxSeconds, 1, 180),
            FormatString = "0", ParsingNumberStyle = NumberStyles.Integer };
        var skip = Check("Combine duplicate GIF frames", preferences.SkipDuplicateGifFrames);

        // Both names are shown so the language can be found again from either interface.
        options.Children.Add(Setting("Language · 언어", language));
        options.Children.Add(Setting("Theme", theme));
        Section(options, "Capture and editing", silent, silentSave, autoCopy, autoPin);
        if (windows)
            Add(options, cursor, sound);
        Add(options, fit);
        Section(options, "Capture history", history, historyLimitRow, historyLimitHint);
        Section(options, "Saving", Label("Save folder"), folderRow, Setting("Default output format", formats));
        // These only take effect on Windows, so other systems do not list them.
        if (windows)
        {
            Section(options, "Area selection", Setting("Selection shade (%)", shade), Setting("Magnifier position", loupe));
            Section(options, "GIF recording", Setting("GIF frames per second", fps),
                Setting("GIF time limit (seconds)", duration), skip);
        }
        Section(options, "Startup and updates", startInTray);
        if (windows)
            Add(options, runAtLogin);
        Add(options, updates, autoDownload);

        var captureKeys = new Dictionary<CaptureMode, TextBox>();
        if (windows)
        {
            Section(options, "Global capture shortcuts", Hint("Click a box and press the keys to use. Backspace clears it."));
            foreach (var (mode, binding) in preferences.CaptureKeys)
            {
                var input = ShortcutBox(binding, () => Report(null), () => Report("Use unique global shortcuts such as Ctrl+Shift+C or PrintScreen."));
                options.Children.Add(Setting(EditorWindow.CaptureModeLabel(mode), input));
                captureKeys.Add(mode, input);
            }
        }

        Section(options, "Editor tool shortcuts", Hint("One letter per tool. Leave blank for no shortcut."));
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
            options.Children.Add(Setting(EditorWindow.ToolLabel(tool), input, 64));
            toolKeys.Add(tool, input);
        }

        var save = new Button { Content = "Apply", IsDefault = true, Classes = { "primary" }, MinWidth = 84,
            HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 84,
            HorizontalContentAlignment = HorizontalAlignment.Center };
        Styles.Add(new Style(selector => selector.OfType<Button>().Class("primary"))
        {
            Setters = { new Setter(BackgroundProperty, Palette.Brush("SnipAccentBrush")), new Setter(ForegroundProperty, Brushes.White),
                new Setter(FontWeightProperty, FontWeight.SemiBold) }
        });
        foreach (var (state, fill) in new[] { (":pointerover", "SnipAccentHoverBrush"), (":pressed", "SnipAccentPressedBrush") })
            Styles.Add(new Style(selector => selector.OfType<Button>().Class("primary").Class(state).Template()
                .OfType<Avalonia.Controls.Presenters.ContentPresenter>())
            {
                Setters = { new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, Palette.Brush(fill)),
                    new Setter(Avalonia.Controls.Presenters.ContentPresenter.ForegroundProperty, Brushes.White) }
            });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { save, cancel } };
        var scroll = new ScrollViewer { Content = options, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var layout = new Grid { Margin = new Thickness(18, 16, 4, 14), RowSpacing = 10,
            RowDefinitions = new RowDefinitions("*,Auto,Auto"), Children = { scroll, status, actions } };
        status.Margin = actions.Margin = new Thickness(0, 0, 14, 0);
        Grid.SetRow(status, 1);
        Grid.SetRow(actions, 2);
        Content = layout;
        UiLanguage.Apply(this);

        void Report(string? problem, Control? source = null)
        {
            status.Text = problem is null ? "" : UiLanguage.Get(problem);
            status.IsVisible = problem is not null;
            if (source is not null)
            {
                source.BringIntoView();
                source.Focus();
            }
        }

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
                    Report("Assign a different letter to each editor shortcut.", box);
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
                if (binding.Length != 0 && (!WindowsCaptureShortcuts.TryParse(binding, out var gesture, out _) ||
                    !captureGestures.Add(gesture!)))
                {
                    Report("Use unique global shortcuts such as Ctrl+Shift+C or PrintScreen.", box);
                    return;
                }
                captures[mode] = binding;
            }

            preferences.SilentCapture = silent.IsChecked == true;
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

    private static CheckBox Check(string label, bool enabled) => new() { Content = label, IsChecked = enabled };

    private static void Add(StackPanel options, params Control[] controls) => options.Children.AddRange(controls);

    private static void Section(StackPanel options, string title, params Control[] controls)
    {
        options.Children.Add(new Border { Height = 1, [!Border.BackgroundProperty] = Palette.Brush("SnipDividerBrush"),
            Margin = new Thickness(0, 8, 0, 0) });
        options.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 14,
            Margin = new Thickness(0, 4, 0, 2) });
        Add(options, controls);
    }

    private static Grid Setting(string label, Control editor, double width = 180)
    {
        AutomationProperties.SetName(editor, label);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12,
            Children = { Label(label), editor } };
        editor.Width = width;
        Grid.SetColumn(editor, 1);
        return row;
    }

    // Records the pressed combination instead of asking for its spelling to be typed.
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
            var name = (modifiers.HasFlag(KeyModifiers.Control) ? "Ctrl+" : "") + (modifiers.HasFlag(KeyModifiers.Alt) ? "Alt+" : "") +
                (modifiers.HasFlag(KeyModifiers.Shift) ? "Shift+" : "") +
                (args.Key == Key.PrintScreen ? "PrintScreen" : args.Key.ToString());
            if (modifiers.HasFlag(KeyModifiers.Meta) || !WindowsCaptureShortcuts.TryParse(name, out _, out _))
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
