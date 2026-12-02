using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace SnipIt.Desktop;

// What a look at the disk found for a typed save folder; Unknown when it could not be seen in time.
internal enum FolderState { Folder, Missing, IsFile, DriveMissing, Unknown }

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
    internal TextBox HistoryLimitBox { get; private set; } = null!;

    // The disk is looked at in the background; tests replace the probe and shorten the wait.
    internal Func<string, FolderState> FolderProbe { get; set; } = ProbeFolder;
    internal TimeSpan FolderProbeTimeout { get; set; } = TimeSpan.FromSeconds(2);
    internal bool CheckingFolder => checkingFolder is not null;
    private string? checkingFolder;
    private int folderTicket;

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

    // The language is stored at once but the running windows keep the old one; going back to it needs no restart.
    private void ShowLanguageNotice(SettingsRow row)
    {
        if (loading > 0)
            return;
        if (preferences.KoreanInterface != UiLanguage.Korean)
            row.Show(UiLanguage.Get("Restart SnipIt to apply the new language."), SettingsMessageKind.Info, withAction: true);
        else
            row.Clear();
    }

    private void BuildRows()
    {
        var p = preferences;
        var general = SettingsSection.General;
        var capture = SettingsSection.Capture;

        var language = Choice("language", general, "Interface language", ["English", "한국어"], () => p.KoreanInterface ? 1 : 0,
            index => p.KoreanInterface = index == 1, SettingsChange.Language);
        language.AddAction("Restart now", () =>
        {
            Close();
            host.Restart();
        });
        ((ComboBox)language.Editor!).SelectionChanged += (_, _) => ShowLanguageNotice(language);
        ShowLanguageNotice(language);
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
        BuildHistoryLimitRow();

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

    private void BuildHistoryLimitRow()
    {
        var p = preferences;
        var box = new TextBox { Width = 120 };
        HistoryLimitBox = box;
        var row = Add("historyLimit", SettingsSection.History, "Captures to keep", box,
            "0 keeps everything. Lowering the number deletes the oldest captures as soon as you confirm it with Enter.");
        row.Sync = () => Silently(() => box.Text = p.HistoryLimit.ToString(CultureInfo.InvariantCulture));
        row.Sync();
        var pending = false;
        const string wrong = "Enter a whole number from 0 to 10000. The previous value stays in use.";
        bool TryRead(out int value) =>
            int.TryParse(box.Text?.Trim() ?? "", NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= CaptureHistory.MaximumLimit;
        void Confirm()
        {
            pending = false;
            if (!TryRead(out var value))
            {
                row.Show(UiLanguage.Get(wrong), SettingsMessageKind.Error);
                return;
            }
            if (value != p.HistoryLimit)
                Commit(row, SettingsChange.HistoryLimit, () => p.HistoryLimit = value);
            else
                row.Clear();
        }
        // Deleting captures cannot be undone, so the number counts once it is confirmed (Enter, leaving the box, closing the
        // window), not while it is still being typed; a wrong value is pointed out at once.
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || loading > 0)
                return;
            pending = true;
            if (!TryRead(out int _))
                row.Show(UiLanguage.Get(wrong), SettingsMessageKind.Error);
            else if (row.MessageKind == SettingsMessageKind.Error)
                row.Clear();
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                Confirm();
            }
        };
        box.LostFocus += (_, _) =>
        {
            if (pending)
                Confirm();
        };
        flushHistoryLimit = () =>
        {
            if (pending)
                Confirm();
        };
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
            if (global)
                RefreshShortcutWarnings();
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
        // A path is stored once typing has paused (or the box loses the focus), not letter by letter. The text rules apply at
        // once; whether the folder exists is looked at in the background, so a slow or unreachable drive cannot freeze the window.
        IDisposable? folderTimer = null;
        void CommitFolder(bool closing = false)
        {
            folderTimer?.Dispose();
            folderTimer = null;
            folderTicket++;
            checkingFolder = null;
            var text = folder.Text?.Trim() ?? "";
            if (CheckFolderText(text, out var full) is { } problem)
            {
                folderRow.Show(problem, SettingsMessageKind.Error);
                return;
            }
            // An empty box means the default folder. A closing window cannot wait for the disk; saving reports a bad folder itself.
            if (full is null || closing)
            {
                StoreFolder(folderRow, text, FolderState.Folder);
                return;
            }
            checkingFolder = text;
            _ = StoreFolderWhenChecked(folderRow, text, full, folderTicket);
        }
        flushFolder = closing =>
        {
            if (folderTimer is not null || (closing && checkingFolder is not null))
                CommitFolder(closing);
        };
        folder.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty || loading > 0)
                return;
            // A look at the disk for the previous text no longer counts.
            folderTicket++;
            checkingFolder = null;
            folderTimer?.Dispose();
            folderTimer = UiTimer.Schedule(TimeSpan.FromMilliseconds(600), () => CommitFolder());
        };
        folder.LostFocus += (_, _) => flushFolder(false);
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

    // An error sentence when the text cannot be a folder, judged by its form alone; full is the normalized path (null for an empty box).
    private static string? CheckFolderText(string text, out string? full)
    {
        full = null;
        if (text.Length == 0)
            return null;
        char[] forbidden = ['*', '?', '"', '<', '>', '|'];
        if (!Path.IsPathRooted(text))
            return UiLanguage.Get("Enter the full path of a folder.");
        if (text.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            (OperatingSystem.IsWindows() && (text.IndexOfAny(forbidden) >= 0 || text.IndexOf(':', Math.Min(2, text.Length)) >= 0)))
            return UiLanguage.Get("This path contains characters that cannot be used in a folder name.");
        try { full = Path.GetFullPath(text); }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return UiLanguage.Get("Enter the full path of a folder.");
        }
        return null;
    }

    // Runs on a worker thread; anything that goes wrong while looking leaves the answer open.
    private static FolderState ProbeFolder(string full)
    {
        try
        {
            var root = Path.GetPathRoot(full);
            if (root is { Length: > 0 } && !root.StartsWith(@"\\", StringComparison.Ordinal) && !Directory.Exists(root))
                return FolderState.DriveMissing;
            if (File.Exists(full))
                return FolderState.IsFile;
            return Directory.Exists(full) ? FolderState.Folder : FolderState.Missing;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return FolderState.Unknown;
        }
    }

    private async Task StoreFolderWhenChecked(SettingsRow row, string text, string full, int ticket)
    {
        var probe = Task.Run(() => FolderProbe(full));
        var finished = await Task.WhenAny(probe, Task.Delay(FolderProbeTimeout)) == probe;
        // Typing went on, or the window closed and stored the text itself.
        if (ticket != folderTicket)
            return;
        checkingFolder = null;
        var state = FolderState.Unknown;
        if (finished)
        {
            try { state = await probe; }
            catch (Exception exception) when (exception is not OutOfMemoryException) { ErrorLog.Write("folder check", exception); }
        }
        StoreFolder(row, text, state);
    }

    private void StoreFolder(SettingsRow row, string text, FolderState state)
    {
        var problem = state switch
        {
            FolderState.DriveMissing => UiLanguage.Get("The drive of this path does not exist."),
            FolderState.IsFile => UiLanguage.Get("This path is a file, not a folder."),
            _ => null
        };
        if (problem is not null)
        {
            row.Show(problem, SettingsMessageKind.Error);
            return;
        }
        var note = state switch
        {
            FolderState.Missing => UiLanguage.Get("This folder does not exist yet. It is created when a capture is saved."),
            FolderState.Unknown => UiLanguage.Get("Could not check this folder in time. It is stored as typed."),
            _ => null
        };
        if (text != preferences.SaveDirectory)
            Commit(row, SettingsChange.Other, () => preferences.SaveDirectory = text);
        else
            row.Clear();
        if (note is not null)
            row.Show(note, SettingsMessageKind.Info);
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
