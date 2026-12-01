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
        RequestedThemeVariant = ThemeVariant.Light;
        Background = Brushes.White;
        Width = 500;
        Height = 570;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var options = new StackPanel { Spacing = 8 };
        var silent = Check("Copy captures without opening the editor", preferences.SilentCapture);
        var silentSave = Check("Save from the silent notification directly to the folder", preferences.SilentSaveToFolder);
        var history = Check("Keep capture history", preferences.CaptureHistory);
        var historyLimit = new NumericUpDown
        {
            Minimum = 0, Maximum = int.MaxValue, Value = preferences.HistoryLimit, Increment = 1,
            FormatString = "0", ParsingNumberStyle = NumberStyles.Integer
        };
        AutomationProperties.SetName(historyLimit, UiLanguage.Get("Maximum history entries"));
        var historyLimitRow = Setting("Maximum history entries", historyLimit);
        var historyLimitHint = Label("0 keeps all captures. Applying a limit deletes the oldest captures above it.");
        historyLimitHint.TextWrapping = TextWrapping.Wrap;
        historyLimitRow.IsEnabled = historyLimitHint.IsEnabled = preferences.CaptureHistory;
        history.IsCheckedChanged += (_, _) => historyLimitRow.IsEnabled = historyLimitHint.IsEnabled = history.IsChecked == true;
        var cursor = Check("Include the pointer (Windows)", preferences.IncludeCursor);
        var autoCopy = Check("Copy every new capture", preferences.CopyOnCapture);
        var autoPin = Check("Pin new captures above other windows", preferences.PinNewCaptures);
        var sound = Check("Play a capture sound (Windows)", preferences.PlayCaptureSound);
        var startInTray = Check("Start in tray", preferences.StartInTray);
        var runAtLogin = Check("Run at Windows sign-in", preferences.RunAtLogin);
        var fit = Check("Fit new images to the window", preferences.FitToWindow);
        var updates = Check("Check for SnipIt updates", preferences.CheckUpdates);
        var autoDownload = Check("Download updates automatically", preferences.AutoDownloadUpdates);
        updates.IsVisible = autoDownload.IsVisible = GitHubUpdateClient.PlatformAsset is not null;
        var language = new ComboBox { ItemsSource = new[] { "English", "한국어" },
            SelectedIndex = preferences.KoreanInterface ? 1 : 0 };
        AutomationProperties.SetName(language, "Interface language");
        var directory = new TextBox { Text = preferences.SaveDirectory, PlaceholderText = "Default save folder" };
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
        var formats = new ComboBox { ItemsSource = new[] { "png", "jpg", "bmp", "gif" }, SelectedItem = preferences.SaveFormat };
        var shade = new NumericUpDown { Minimum = 0, Maximum = 100, Value = Math.Clamp(preferences.OverlayShade, 0, 100) };
        var loupe = new ComboBox { ItemsSource = new[] { "Automatic", "Top left", "Top", "Top right", "Right",
            "Bottom right", "Bottom", "Bottom left", "Left" }.Select(UiLanguage.Get).ToArray(), SelectedIndex = Math.Clamp(preferences.MagnifierPosition, 0, 8) };
        var fps = new ComboBox { ItemsSource = new[] { 15, 30, 60 }, SelectedItem = preferences.GifFramesPerSecond };
        var duration = new NumericUpDown { Minimum = 1, Maximum = 180, Value = Math.Clamp(preferences.GifMaxSeconds, 1, 180) };
        var skip = Check("Combine duplicate GIF frames", preferences.SkipDuplicateGifFrames);
        foreach (var control in new Control[] { silent, silentSave, autoCopy, autoPin, history, historyLimitRow, historyLimitHint,
            cursor, sound, startInTray, runAtLogin,
            fit, updates, autoDownload, Label("Interface language"), language,
            Label("Save folder"), folderRow, Label("Default output format"), formats,
            Label("Selection shade (%) · Windows"), shade, Label("Magnifier position · Windows"), loupe,
            Label("GIF frames per second · Windows"), fps, Label("GIF time limit (seconds) · Windows"), duration, skip })
            options.Children.Add(control);

        var captureKeys = new Dictionary<CaptureMode, TextBox>();
        if (OperatingSystem.IsWindows())
        {
            options.Children.Add(Label("Global capture shortcuts", heading: true));
            foreach (var (mode, binding) in preferences.CaptureKeys)
            {
                var input = new TextBox { Text = binding };
                options.Children.Add(Setting(mode.ToString(), input));
                captureKeys.Add(mode, input);
            }
        }

        options.Children.Add(Label("Editor shortcuts · use a letter or leave blank", heading: true));
        var toolKeys = new Dictionary<EditorTool, TextBox>();
        foreach (var (tool, key) in preferences.ToolKeys)
        {
            var input = new TextBox { Text = key == Key.None ? "" : key.ToString(), MaxLength = 1 };
            options.Children.Add(Setting(tool.ToString(), input));
            toolKeys.Add(tool, input);
        }

        var save = new Button { Content = "Apply", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { save, cancel } };
        var scroll = new ScrollViewer { Content = options, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var layout = new Grid { Margin = new Thickness(16), RowSpacing = 10,
            RowDefinitions = new RowDefinitions("*,Auto,Auto"), Children = { scroll, status, actions } };
        Grid.SetRow(status, 1);
        Grid.SetRow(actions, 2);
        Content = layout;
        UiLanguage.Apply(this);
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
                    status.Text = UiLanguage.Get("Assign a different letter to each editor shortcut.");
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
                    status.Text = UiLanguage.Get("Use unique global shortcuts such as Ctrl+Shift+C or PrintScreen.");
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

    private static TextBlock Label(string text, bool heading = false) =>
        new() { Text = text, FontWeight = heading ? FontWeight.SemiBold : FontWeight.Normal,
            Margin = heading ? new Thickness(0, 12, 0, 0) : default };

    private static CheckBox Check(string label, bool enabled) => new() { Content = label, IsChecked = enabled };

    private static Grid Setting(string label, Control editor)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,180"), Children = { Label(label), editor } };
        Grid.SetColumn(editor, 1);
        return row;
    }
}
