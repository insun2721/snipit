using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace SnipIt.Desktop;

internal sealed class SettingsWindow : Window
{
    internal ComboBox ThemePicker { get; }
    internal CheckBox AutoCopyBox { get; }
    internal ComboBox AfterCaptureBox { get; }
    internal TextBox FileNameBox { get; }
    internal TextBlock FileNameNote { get; }
    internal bool CheckUpdatesRequested { get; private set; }
    private Func<string?> getStatus = () => null;
    internal string? StatusMessage => getStatus();

    internal SettingsWindow(DesktopPreferences preferences)
    {
        Title = UiLanguage.Get("SnipIt settings");
        Classes.Add("themed");
        Width = 500;
        Height = 570;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var options = new StackPanel { Spacing = 8 };
        var afterCapture = new ComboBox
        {
            ItemsSource = new[] { "Show a quick card", "Open the editor", "Copy only" }.Select(UiLanguage.Get).ToArray(),
            SelectedIndex = Enum.IsDefined(preferences.AfterCapture) ? (int)preferences.AfterCapture : 0
        };
        AfterCaptureBox = afterCapture;
        Named(afterCapture, "After capture");
        var history = Check("Keep capture history", preferences.CaptureHistory);
        var cursor = Check("Include the pointer (Windows)", preferences.IncludeCursor);
        var autoCopy = Check("Copy every new capture", preferences.CopyOnCapture);
        var editCopy = Check("Update the clipboard after each edit", preferences.AutoCopyEdits);
        AutoCopyBox = editCopy;
        var sound = Check("Play a capture sound (Windows)", preferences.PlayCaptureSound);
        var startInTray = Check("Start in tray", preferences.StartInTray);
        var runAtLogin = Check("Run at Windows sign-in", preferences.RunAtLogin);
        var fit = Check("Fit new images to the window", preferences.FitToWindow);
        var updates = Check("Check for Avalonia updates (Windows)", preferences.CheckUpdates);
        var autoDownload = Check("Download updates automatically (Windows)", preferences.AutoDownloadUpdates);
        var language = Named(new ComboBox { ItemsSource = new[] { "English", "한국어" },
            SelectedIndex = preferences.KoreanInterface ? 1 : 0 }, "Interface language (restart required)");
        var theme = Named(new ComboBox
        {
            ItemsSource = AppTheme.Choices.Select(choice => UiLanguage.Get(choice == AppTheme.Auto ? "System default" : choice)).ToArray(),
            SelectedIndex = AppTheme.IndexOf(preferences.Theme)
        }, "Theme");
        ThemePicker = theme;
        theme.SelectionChanged += (_, _) => AppTheme.Apply(AppTheme.Choices[Math.Max(0, theme.SelectedIndex)]);
        var directory = Named(new TextBox { Text = preferences.SaveDirectory, PlaceholderText = "Default save folder" }, "Save folder");
        var browse = new Button { Content = "Browse…" };
        browse.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose where to save captures" });
            if (folders.Count > 0)
            {
                using var folder = folders[0];
                directory.Text = folder.TryGetLocalPath() ?? directory.Text;
            }
        };
        var folderRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8,
            Children = { directory, browse } };
        Grid.SetColumn(browse, 1);
        var formats = Named(new ComboBox { ItemsSource = new[] { "png", "jpg", "bmp", "gif" }, SelectedItem = preferences.SaveFormat },
            "Default output format");
        var template = Named(new TextBox { Text = preferences.FileNameTemplate, PlaceholderText = FileNameTemplate.Default }, "File name pattern");
        var templateNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "hint" } };
        FileNameBox = template;
        FileNameNote = templateNote;
        void RefreshTemplateNote()
        {
            var valid = FileNameTemplate.IsValid(template.Text);
            templateNote.Classes.Set("errorText", !valid);
            templateNote.Text = valid
                ? string.Format(UiLanguage.Get("Example: {0}"),
                    $"{FileNameTemplate.Render(template.Text, DateTime.Now)}.{formats.SelectedItem as string ?? "png"}")
                : UiLanguage.Get("This pattern cannot be used in file names. The default pattern is used instead.");
        }
        template.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                RefreshTemplateNote();
        };
        formats.SelectionChanged += (_, _) => RefreshTemplateNote();
        RefreshTemplateNote();
        var shade = Named(new NumericUpDown { Minimum = 0, Maximum = 100, Value = Math.Clamp(preferences.OverlayShade, 0, 100) },
            "Selection shade (%) · Windows");
        var loupe = Named(new ComboBox { ItemsSource = new[] { "Automatic", "Top left", "Top", "Top right", "Right",
            "Bottom right", "Bottom", "Bottom left", "Left" }, SelectedIndex = Math.Clamp(preferences.MagnifierPosition, 0, 8) },
            "Magnifier position · Windows");
        var fps = Named(new ComboBox { ItemsSource = new[] { 15, 30, 60 }, SelectedItem = preferences.GifFramesPerSecond },
            "GIF frames per second · Windows");
        var duration = Named(new NumericUpDown { Minimum = 1, Maximum = 180, Value = Math.Clamp(preferences.GifMaxSeconds, 1, 180) },
            "GIF time limit (seconds) · Windows");
        var skip = Check("Combine duplicate GIF frames", preferences.SkipDuplicateGifFrames);
        foreach (var control in new Control[] { Label("After capture"), afterCapture, autoCopy,
            Label("Save folder"), folderRow, Label("Default output format"), formats,
            Label("File name pattern ({date format} parts)"), template, templateNote,
            editCopy, history, cursor, sound, startInTray, runAtLogin,
            fit, updates, autoDownload, Label("Interface language (restart required)"), language, Label("Theme"), theme,
            Label("Selection shade (%) · Windows"), shade, Label("Magnifier position · Windows"), loupe,
            Label("GIF frames per second · Windows"), fps, Label("GIF time limit (seconds) · Windows"), duration, skip })
            options.Children.Add(control);

        var captureKeys = new Dictionary<CaptureMode, TextBox>();
        if (OperatingSystem.IsWindows())
        {
            options.Children.Add(Label("Global capture shortcuts", heading: true));
            foreach (var (mode, binding) in preferences.CaptureKeys)
            {
                var input = Named(new TextBox { Text = binding }, mode.ToString());
                options.Children.Add(Setting(mode.ToString(), input));
                captureKeys.Add(mode, input);
            }
        }

        options.Children.Add(Label("Editor shortcuts · use a letter or leave blank", heading: true));
        var toolKeys = new Dictionary<EditorTool, TextBox>();
        foreach (var (tool, key) in preferences.ToolKeys)
        {
            var name = tool == EditorTool.None ? "Select" : tool.ToString();
            var input = Named(new TextBox { Text = key == Key.None ? "" : key.ToString(), MaxLength = 1 }, name);
            options.Children.Add(Setting(name, input));
            toolKeys.Add(tool, input);
        }

        var save = new Button { Content = "Apply", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var checkNow = new Button { Content = "Check for updates", IsVisible = OperatingSystem.IsWindows() };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { save, cancel, checkNow } };
        var scroll = new ScrollViewer { Content = options, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var layout = new Grid { Margin = new Thickness(16), RowSpacing = 10,
            RowDefinitions = new RowDefinitions("*,Auto,Auto"), Children = { scroll, status, actions } };
        Grid.SetRow(status, 1);
        Grid.SetRow(actions, 2);
        Content = layout;
        UiLanguage.Apply(this);
        cancel.Click += (_, _) => Close(false);
        // Validates and stores every value; Apply and "Check for updates" both go through it, so neither drops changes.
        bool TryApply()
        {
            var seen = new HashSet<Key>();
            var keys = new Dictionary<EditorTool, Key>();
            foreach (var (tool, box) in toolKeys)
            {
                var letter = box.Text?.Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(letter))
                    keys.Add(tool, Key.None);
                else if (letter == "F")
                {
                    status.Text = UiLanguage.Get("F is reserved for showing or hiding recent captures.");
                    return false;
                }
                else if (letter.Length != 1 || letter[0] is < 'A' or > 'Z' ||
                    !Enum.TryParse<Key>(letter, out var key) || !seen.Add(key))
                {
                    status.Text = "Assign a different letter to each editor shortcut.";
                    return false;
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
                    status.Text = "Use unique global shortcuts such as Ctrl+Shift+C or PrintScreen.";
                    return false;
                }
                captures[mode] = binding;
            }

            preferences.AfterCapture = (AfterCaptureAction)Math.Max(0, afterCapture.SelectedIndex);
            preferences.SilentCapture = preferences.AfterCapture != AfterCaptureAction.OpenEditor;
            preferences.CaptureHistory = history.IsChecked == true;
            preferences.IncludeCursor = cursor.IsChecked == true;
            preferences.CopyOnCapture = autoCopy.IsChecked == true;
            preferences.AutoCopyEdits = editCopy.IsChecked == true;
            preferences.PlayCaptureSound = sound.IsChecked == true;
            preferences.StartInTray = startInTray.IsChecked == true;
            preferences.RunAtLogin = runAtLogin.IsChecked == true;
            preferences.FitToWindow = fit.IsChecked == true;
            preferences.CheckUpdates = updates.IsChecked == true;
            preferences.AutoDownloadUpdates = autoDownload.IsChecked == true;
            preferences.KoreanInterface = language.SelectedIndex == 1;
            preferences.Theme = AppTheme.Choices[Math.Max(0, theme.SelectedIndex)];
            preferences.SaveDirectory = directory.Text?.Trim() ?? "";
            preferences.SaveFormat = formats.SelectedItem as string ?? "png";
            preferences.FileNameTemplate = FileNameTemplate.Normalize(template.Text);
            template.Text = preferences.FileNameTemplate;
            preferences.OverlayShade = (int)(shade.Value ?? 24);
            preferences.MagnifierPosition = loupe.SelectedIndex;
            preferences.GifFramesPerSecond = fps.SelectedItem is int selected ? selected : 30;
            preferences.GifMaxSeconds = (int)(duration.Value ?? 60);
            preferences.SkipDuplicateGifFrames = skip.IsChecked == true;
            preferences.ToolKeys = keys;
            preferences.CaptureKeys = captures;
            status.Text = "";
            return true;
        }

        save.Click += (_, _) =>
        {
            if (TryApply())
                Close(true);
        };
        checkNow.Click += (_, _) =>
        {
            if (!TryApply())
                return;
            CheckUpdatesRequested = true;
            Close(true);
        };
        getStatus = () => status.Text;
    }

    private static TextBlock Label(string text, bool heading = false) =>
        new() { Text = text, FontWeight = heading ? FontWeight.SemiBold : FontWeight.Normal,
            Margin = heading ? new Thickness(0, 12, 0, 0) : default };

    // Screen readers read the label next to a field only when the field itself carries it.
    private static T Named<T>(T control, string name) where T : Control
    {
        Avalonia.Automation.AutomationProperties.SetName(control, name);
        return control;
    }

    private static CheckBox Check(string label, bool enabled) => new() { Content = label, IsChecked = enabled };

    private static Grid Setting(string label, Control editor)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,180"), Children = { Label(label), editor } };
        Grid.SetColumn(editor, 1);
        return row;
    }
}
