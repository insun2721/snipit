using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace SnipIt.Desktop;

// The rows of the settings window. Every row belongs to a section; the ones a system cannot use are hidden there.
internal sealed partial class SettingsWindow
{
    internal ComboBox ThemePicker { get; private set; } = null!;
    internal ToggleSwitch AutoCopyBox { get; private set; } = null!;
    internal ComboBox AfterCaptureBox { get; private set; } = null!;
    internal TextBox FileNameBox { get; private set; } = null!;
    internal TextBlock FileNameNote { get; private set; } = null!;
    internal TextBox SaveFolderBox { get; private set; } = null!;
    internal Button CheckNowButton { get; private set; } = null!;
    internal Button LogFolderButton { get; private set; } = null!;
    internal TextBlock VersionText { get; private set; } = null!;

    internal ShortcutRecorder Recorder(string id) => (ShortcutRecorder)Row(id).Editor!;

    private SettingsRow Add(string id, SettingsSection section, string label, Control? editor, string? description = null,
        bool windowsOnly = false, string? group = null)
    {
        var row = new SettingsRow(id, section, label, editor, description)
        {
            AvailableOn = windowsOnly ? platform => platform.Windows : _ => true,
            Group = group
        };
        rows.Add(row);
        return row;
    }

    private SettingsRow Toggle(string id, SettingsSection section, string label, Func<bool> get, Action<bool> set, SettingsChange change,
        string? description = null, bool windowsOnly = false)
    {
        var toggle = new ToggleSwitch { OnContent = UiLanguage.Get("On"), OffContent = UiLanguage.Get("Off") };
        var row = Add(id, section, label, toggle, description, windowsOnly);
        row.Sync = () => Silently(() => toggle.IsChecked = get());
        row.Sync();
        toggle.IsCheckedChanged += (_, _) => Commit(row, change, () => set(toggle.IsChecked == true));
        return row;
    }

    private SettingsRow Choice(string id, SettingsSection section, string label, string[] items, Func<int> get, Action<int> set,
        SettingsChange change, string? description = null, bool windowsOnly = false, string? notice = null)
    {
        var box = new ComboBox { ItemsSource = items, MinWidth = 200 };
        var row = Add(id, section, label, box, description, windowsOnly);
        row.Sync = () => Silently(() => box.SelectedIndex = Math.Clamp(get(), 0, items.Length - 1));
        row.Sync();
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0)
                Commit(row, change, () => set(box.SelectedIndex), notice);
        };
        return row;
    }

    private SettingsRow Number(string id, SettingsSection section, string label, int minimum, int maximum, Func<int> get, Action<int> set,
        SettingsChange change, bool windowsOnly = false)
    {
        var box = new NumericUpDown { Minimum = minimum, Maximum = maximum, Increment = 1, FormatString = "0", Width = 120 };
        var row = Add(id, section, label, box, windowsOnly: windowsOnly);
        row.Sync = () => Silently(() => box.Value = Math.Clamp(get(), minimum, maximum));
        row.Sync();
        box.ValueChanged += (_, e) =>
        {
            if (e.NewValue is { } value)
                Commit(row, change, () => set((int)value));
        };
        return row;
    }

    private void BuildRows()
    {
        var p = preferences;
        var general = SettingsSection.General;
        var capture = SettingsSection.Capture;

        Choice("language", general, "Interface language (restart required)", ["English", "한국어"], () => p.KoreanInterface ? 1 : 0,
            index => p.KoreanInterface = index == 1, SettingsChange.Language, notice: "Restart SnipIt to change the language.");
        var theme = Choice("theme", general, "Theme", [.. AppTheme.Choices.Select(choice => UiLanguage.Get(choice == AppTheme.Auto ? "System default" : choice))],
            () => AppTheme.IndexOf(p.Theme), index =>
            {
                p.Theme = AppTheme.Choices[index];
                AppTheme.Apply(p.Theme);
            }, SettingsChange.Theme);
        ThemePicker = (ComboBox)theme.Editor!;
        Toggle("runAtLogin", general, "Run at Windows sign-in", () => p.RunAtLogin, value => p.RunAtLogin = value, SettingsChange.RunAtLogin,
            windowsOnly: true);
        Toggle("startInTray", general, "Start in tray", () => p.StartInTray, value => p.StartInTray = value, SettingsChange.StartInTray);

        var afterCapture = Choice("afterCapture", capture, "After capture", [.. new[] { "Show a quick card", "Open the editor", "Copy only" }.Select(UiLanguage.Get)],
            () => Enum.IsDefined(p.AfterCapture) ? (int)p.AfterCapture : 0, index =>
            {
                p.AfterCapture = (AfterCaptureAction)index;
                p.SilentCapture = p.AfterCapture != AfterCaptureAction.OpenEditor;
            }, SettingsChange.AfterCapture);
        AfterCaptureBox = (ComboBox)afterCapture.Editor!;
        Toggle("copyOnCapture", capture, "Copy every new capture", () => p.CopyOnCapture, value => p.CopyOnCapture = value, SettingsChange.Other,
            "The quick card follows this; copy only always copies.");
        Toggle("includeCursor", capture, "Include the pointer", () => p.IncludeCursor, value => p.IncludeCursor = value, SettingsChange.Other,
            windowsOnly: true);
        Toggle("captureSound", capture, "Play a capture sound", () => p.PlayCaptureSound, value => p.PlayCaptureSound = value, SettingsChange.Other,
            windowsOnly: true);
        Number("selectionShade", capture, "Selection shade (%)", 0, 100, () => p.OverlayShade, value => p.OverlayShade = value, SettingsChange.Other,
            windowsOnly: true);
        Toggle("adjustBeforeConfirm", capture, "Adjust the area before confirming", () => p.AdjustBeforeConfirm, value => p.AdjustBeforeConfirm = value,
            SettingsChange.Other, "Press Enter or double-click to capture after adjusting the selection.", windowsOnly: true);
        Choice("magnifier", capture, "Magnifier position", [.. new[] { "Automatic", "Top left", "Top", "Top right", "Right", "Bottom right", "Bottom",
            "Bottom left", "Left" }.Select(UiLanguage.Get)], () => p.MagnifierPosition, index => p.MagnifierPosition = index, SettingsChange.Other,
            windowsOnly: true);
        int[] rates = [15, 30, 60];
        Choice("gifFps", capture, "GIF frames per second", [.. rates.Select(rate => rate.ToString())], () => Math.Max(0, Array.IndexOf(rates, p.GifFramesPerSecond)),
            index => p.GifFramesPerSecond = rates[index], SettingsChange.Other, windowsOnly: true);
        Number("gifSeconds", capture, "GIF time limit (seconds)", 1, 180, () => p.GifMaxSeconds, value => p.GifMaxSeconds = value, SettingsChange.Other,
            windowsOnly: true);
        Toggle("gifSkipDuplicates", capture, "Combine duplicate GIF frames", () => p.SkipDuplicateGifFrames, value => p.SkipDuplicateGifFrames = value,
            SettingsChange.Other, windowsOnly: true);

        var edit = SettingsSection.Edit;
        Toggle("fitToWindow", edit, "Fit new images to the window", () => p.FitToWindow, value => p.FitToWindow = value, SettingsChange.FitToWindow);
        var autoCopy = Toggle("autoCopyEdits", edit, "Update the clipboard after each edit", () => p.AutoCopyEdits, value => p.AutoCopyEdits = value,
            SettingsChange.Other, "Copies the result a moment after you stop editing.");
        AutoCopyBox = (ToggleSwitch)autoCopy.Editor!;

        BuildShortcutRows();
        BuildSaveRows();

        Toggle("captureHistory", SettingsSection.History, "Keep capture history", () => p.CaptureHistory, value => p.CaptureHistory = value,
            SettingsChange.Other, "Captures are kept in the recent captures strip and the history folder.");

        var updates = SettingsSection.Updates;
        Toggle("checkUpdates", updates, "Check for updates automatically", () => p.CheckUpdates, value => p.CheckUpdates = value,
            SettingsChange.CheckUpdates, windowsOnly: true);
        Toggle("autoDownload", updates, "Download updates automatically", () => p.AutoDownloadUpdates, value => p.AutoDownloadUpdates = value,
            SettingsChange.Other, windowsOnly: true);
        CheckNowButton = new Button { Content = UiLanguage.Get("Check now"), Classes = { "quick" } };
        Add("checkNow", updates, "Check for updates", CheckNowButton, "Looks for a newer SnipIt Avalonia release now.", windowsOnly: true);
        CheckNowButton.Click += (_, _) =>
        {
            CheckUpdatesRequested = true;
            Close();
        };

        BuildAboutRows();
    }

    private void BuildShortcutRows()
    {
        var p = preferences;
        var shortcuts = SettingsSection.Shortcuts;
        var showList = new Button { Content = UiLanguage.Get("Show list"), Classes = { "quick" } };
        showList.Click += (_, _) => host.ShowShortcutList(this);
        Add("shortcutList", shortcuts, "Shortcut list", showList, "Press ? in the editor to see every shortcut at any time.");

        const string captureGroup = "Global capture shortcuts";
        foreach (var mode in ShortcutCatalog.CaptureOrder)
        {
            var recorder = new ShortcutRecorder(platform) { MinWidth = 160 };
            var row = Add("capture." + mode, shortcuts, ShortcutCatalog.CaptureLabel(mode), recorder, windowsOnly: true, group: captureGroup);
            row.Sync = () => recorder.Value = p.CaptureKeys.GetValueOrDefault(mode, "");
            row.Sync();
            WireRecorder(row, recorder, SettingsChange.CaptureKeys, global: true, candidate => ValidateCaptureKey(mode, candidate),
                candidate => p.CaptureKeys = new Dictionary<CaptureMode, string>(p.CaptureKeys) { [mode] = candidate });
        }

        const string toolGroup = "Editor shortcuts";
        foreach (var tool in ToolLabels.ToolbarOrder)
        {
            var recorder = new ShortcutRecorder(platform) { MinWidth = 160 };
            var row = Add("tool." + tool, shortcuts, ToolLabels.Label(tool), recorder, group: toolGroup);
            row.Sync = () => recorder.Value = p.ToolKeys.TryGetValue(tool, out var key) && key != Key.None ? key.ToString() : "";
            row.Sync();
            WireRecorder(row, recorder, SettingsChange.ToolKeys, global: false, candidate => ValidateToolKey(tool, candidate), candidate =>
                p.ToolKeys = new Dictionary<EditorTool, Key>(p.ToolKeys) { [tool] = candidate.Length == 0 ? Key.None : Enum.Parse<Key>(candidate) });
        }
    }

    // Only a recording of a global shortcut pauses the global shortcuts (pressing one then reaches the recorder instead of
    // starting a capture); editor keys are plain letters and need no pause.
    private void WireRecorder(SettingsRow row, ShortcutRecorder recorder, SettingsChange change, bool global, Func<string, string?> validate,
        Action<string> apply)
    {
        recorders.Add(recorder);
        recorder.RecordingChanged += recording =>
        {
            if (recording)
            {
                row.Show(UiLanguage.Get("Press the new shortcut. Esc cancels, Backspace clears."), SettingsMessageKind.Info);
                if (global)
                {
                    recordingRows++;
                    host.RecordingShortcut(true);
                }
                return;
            }
            if (row.MessageKind == SettingsMessageKind.Info)
                row.Clear();
            if (global)
            {
                recordingRows--;
                host.RecordingShortcut(false);
            }
            RefreshShortcutWarnings();
        };
        recorder.Recorded += candidate =>
        {
            if (validate(candidate) is { } error)
            {
                row.Show(error, SettingsMessageKind.Error);
                return;
            }
            Commit(row, change, () =>
            {
                recorder.Value = candidate;
                apply(candidate);
            });
        };
    }

    private string? ValidateToolKey(EditorTool tool, string candidate)
    {
        if (candidate.Length == 0)
            return null;
        if (candidate.Length != 1 || candidate[0] is < 'A' or > 'Z')
            return UiLanguage.Get(platform.MacOS ? "Use a single letter from A to Z, without ⌘, ⌥, ⌃ or ⇧." : "Use a single letter from A to Z, without Ctrl, Alt or Shift.");
        if (candidate == "F")
            return UiLanguage.Get("F is reserved for showing or hiding recent captures.");
        var key = Enum.Parse<Key>(candidate);
        foreach (var (other, assigned) in preferences.ToolKeys)
            if (other != tool && assigned == key)
                return string.Format(UiLanguage.Get("{0} is already used by {1}. Choose another key."), candidate, UiLanguage.Get(ToolLabels.Label(other)));
        return null;
    }

    private string? ValidateCaptureKey(CaptureMode mode, string candidate)
    {
        if (candidate.Length == 0)
            return null;
        // TryParse also refuses a mappable key without a modifier; the rules below say that in a better sentence.
        WindowsCaptureShortcuts.TryParse(candidate, out var gesture, out var code);
        if (gesture is null || code == 0)
            return UiLanguage.Get("That key cannot be used as a global shortcut. Use a letter, number, F key or PrintScreen.");
        switch (WindowsCaptureShortcuts.Check(gesture!, platform))
        {
            case WindowsCaptureShortcuts.Problem.NeedsModifier:
                return UiLanguage.Get(platform.MacOS
                    ? "Letters, numbers and F1–F12 need ⌘, ⌥ or ⌃; Shift alone is not enough. Only PrintScreen and F13–F24 work without one."
                    : "Letters, numbers and F1–F12 need Ctrl, Alt or Win; Shift alone is not enough. Only PrintScreen and F13–F24 work without one.");
            case WindowsCaptureShortcuts.Problem.EditorKey:
                return string.Format(UiLanguage.Get("{0} is used inside the editor (copy, paste, save, undo…). Choose another combination."),
                    ShortcutBinding.Format(candidate, platform));
        }
        foreach (var (other, binding) in preferences.CaptureKeys)
            if (other != mode && binding.Length > 0 && WindowsCaptureShortcuts.TryParse(binding, out var taken, out _) && taken!.Equals(gesture))
                return string.Format(UiLanguage.Get("{0} is already used by {1}. Choose another key."), ShortcutBinding.Format(candidate, platform),
                    UiLanguage.Get(ShortcutCatalog.CaptureLabel(other)));
        return null;
    }

    private void BuildSaveRows()
    {
        var p = preferences;
        var save = SettingsSection.Save;
        var folder = new TextBox { Width = 250, PlaceholderText = UiLanguage.Get("Default save folder") };
        SaveFolderBox = folder;
        var browse = new Button { Content = UiLanguage.Get("Browse…"), Classes = { "quick" } };
        var folderEditor = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { folder, browse } };
        var folderRow = Add("saveFolder", save, "Save folder", folderEditor);
        Avalonia.Automation.AutomationProperties.SetName(folder, UiLanguage.Get("Save folder"));
        folderRow.Sync = () => Silently(() => folder.Text = p.SaveDirectory);
        folderRow.Sync();
        // A path is stored once typing has paused (or the box loses the focus), not letter by letter.
        IDisposable? folderTimer = null;
        void CommitFolder()
        {
            folderTimer?.Dispose();
            folderTimer = null;
            var text = folder.Text?.Trim() ?? "";
            var problem = CheckFolder(text, out var note);
            if (problem is not null)
            {
                folderRow.Show(problem, SettingsMessageKind.Error);
                return;
            }
            if (text != p.SaveDirectory)
                Commit(folderRow, SettingsChange.Other, () => p.SaveDirectory = text);
            else
                folderRow.Clear();
            if (note is not null)
                folderRow.Show(note, SettingsMessageKind.Info);
        }
        flushFolder = () =>
        {
            if (folderTimer is not null)
                CommitFolder();
        };
        folder.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || loading > 0)
                return;
            folderTimer?.Dispose();
            folderTimer = UiTimer.Schedule(TimeSpan.FromMilliseconds(600), CommitFolder);
        };
        folder.LostFocus += (_, _) => flushFolder();
        browse.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = UiLanguage.Get("Choose where to save captures") });
            if (folders.Count > 0)
            {
                using var chosen = folders[0];
                if (chosen.TryGetLocalPath() is { } path)
                {
                    folder.Text = path;
                    CommitFolder();
                }
            }
        };

        var formats = new[] { "png", "jpg", "bmp", "gif" };
        var format = Choice("saveFormat", save, "Default output format", formats, () => Array.IndexOf(formats, p.SaveFormat),
            index => p.SaveFormat = formats[index], SettingsChange.Other);
        var formatBox = (ComboBox)format.Editor!;

        var template = new TextBox { Width = 250, PlaceholderText = FileNameTemplate.Default };
        FileNameBox = template;
        var templateRow = Add("fileName", save, "File name pattern", template);
        templateRow.DescriptionBlock.IsVisible = true;
        ToolTip.SetTip(template, UiLanguage.Get("File name pattern ({date format} parts)"));
        FileNameNote = templateRow.DescriptionBlock;
        void ShowExample() => templateRow.DescriptionBlock.Text = string.Format(UiLanguage.Get("Example: {0}"),
            $"{FileNameTemplate.Render(p.FileNameTemplate, DateTime.Now)}.{formatBox.SelectedItem as string ?? "png"}");
        templateRow.Sync = () => Silently(() =>
        {
            template.Text = p.FileNameTemplate;
            ShowExample();
        });
        templateRow.Sync();
        template.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || loading > 0)
                return;
            var text = template.Text ?? "";
            if (text.Trim().Length > 0 && !FileNameTemplate.IsValid(text))
            {
                templateRow.Show(UiLanguage.Get("This pattern cannot be used in file names. The previous pattern stays in use."), SettingsMessageKind.Error);
                return;
            }
            // An empty box means the default pattern.
            Commit(templateRow, SettingsChange.Other, () => p.FileNameTemplate = text.Trim().Length == 0 ? FileNameTemplate.Default : FileNameTemplate.Normalize(text));
            ShowExample();
        };
        formatBox.SelectionChanged += (_, _) => ShowExample();
    }

    // An error sentence when the text cannot be a folder; a note when it can but does not exist yet (it is created on saving).
    private static string? CheckFolder(string text, out string? note)
    {
        note = null;
        if (text.Length == 0)
            return null;
        char[] forbidden = ['*', '?', '"', '<', '>', '|'];
        if (!Path.IsPathRooted(text))
            return UiLanguage.Get("Enter the full path of a folder.");
        if (text.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            (OperatingSystem.IsWindows() && (text.IndexOfAny(forbidden) >= 0 || text.IndexOf(':', Math.Min(2, text.Length)) >= 0)))
            return UiLanguage.Get("This path contains characters that cannot be used in a folder name.");
        string full;
        try { full = Path.GetFullPath(text); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return UiLanguage.Get("Enter the full path of a folder.");
        }
        var root = Path.GetPathRoot(full);
        if (root is { Length: > 0 } && !root.StartsWith(@"\\", StringComparison.Ordinal) && !Directory.Exists(root))
            return UiLanguage.Get("The drive of this path does not exist.");
        if (File.Exists(full))
            return UiLanguage.Get("This path is a file, not a folder.");
        if (!Directory.Exists(full))
            note = UiLanguage.Get("This folder does not exist yet. It is created when a capture is saved.");
        return null;
    }

    private void BuildAboutRows()
    {
        var about = SettingsSection.About;
        var version = typeof(SettingsWindow).Assembly.GetName().Version;
        VersionText = new TextBlock { Text = version is null ? "" : "v" + version.ToString(version.Revision > 0 ? 4 : 3), VerticalAlignment = VerticalAlignment.Center };
        Add("version", about, "Version", VersionText);

        LogFolderButton = new Button { Content = UiLanguage.Get("Open log folder"), Classes = { "quick" } };
        var logRow = Add("logFolder", about, "Error log", LogFolderButton, "Details of errors are written here to help find problems.");
        LogFolderButton.Click += async (_, _) =>
        {
            try { Directory.CreateDirectory(ErrorLog.Folder); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                ErrorLog.Write("log folder", exception);
                logRow.Show(UiLanguage.Get("Could not open the folder."), SettingsMessageKind.Error);
                return;
            }
            var opened = FolderOpener is { } opener ? await opener(ErrorLog.Folder)
                : await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(ErrorLog.Folder));
            if (opened)
                logRow.Clear();
            else
                logRow.Show(UiLanguage.Get("Could not open the folder."), SettingsMessageKind.Error);
        };

        Add("privacy", about, "Privacy", null,
            "Error records may include file paths such as your save folder. They stay on this computer and are never sent anywhere.");
    }
}
