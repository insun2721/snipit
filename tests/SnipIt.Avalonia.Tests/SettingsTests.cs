using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Fourth step: the settings window (sections, search, instant saving), key recording, the "?" list and the carried-over fixes.
internal static class SettingsTests
{
    internal static readonly ShellPlatform Windows = new(true, false);
    internal static readonly ShellPlatform Mac = new(false, true);
    internal static readonly ShellPlatform Linux = new(false, false);

    internal static void Run()
    {
        SettingsWindow.ResetSession();
        Sections();
        Search();
        SessionMemory();
        InstantSaving();
        AdjustBeforeConfirmRow();
        ValidationFailures();
        SaveFailures();
        HostConnection();
        AboutSection();
        SettingsReviewTests.Run();
        ToolKeyCleanupNotice();
        ShortcutRecorderTests.Run();
        ShortcutSheetTests.Run();
        CarryOverTests.Run();
        SettingsScreenshots.Run();
        File.Delete(ShellTests.SettingsFile);
    }

    internal static SettingsWindow Open(DesktopPreferences? preferences = null, ShellPlatform? platform = null, SettingsHost? host = null,
        bool store = false, bool show = false)
    {
        var window = new SettingsWindow(preferences ?? new DesktopPreferences(), host, platform ?? Windows);
        if (!store)
            window.Saver = _ => { };
        if (show)
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }
        return window;
    }

    internal static string[] Ids(SettingsWindow window) => [.. window.ShownRows.Select(row => row.Id)];

    internal static ToggleSwitch Toggle(SettingsWindow window, string id) => (ToggleSwitch)window.Row(id).Editor!;

    internal static ComboBox Choice(SettingsWindow window, string id) => (ComboBox)window.Row(id).Editor!;

    internal static RawInputModifiers Raw(KeyModifiers modifiers) =>
        (modifiers.HasFlag(KeyModifiers.Control) ? RawInputModifiers.Control : 0) | (modifiers.HasFlag(KeyModifiers.Shift) ? RawInputModifiers.Shift : 0) |
        (modifiers.HasFlag(KeyModifiers.Alt) ? RawInputModifiers.Alt : 0) | (modifiers.HasFlag(KeyModifiers.Meta) ? RawInputModifiers.Meta : 0);

    private static void Sections()
    {
        var window = Open();
        Check.That(window.VisibleSections.SequenceEqual(Enum.GetValues<SettingsSection>()) && window.SectionList.ItemCount == 8,
            "Settings sections: Windows lists general, capture, edit, shortcuts, save, history, updates and about");
        Check.That(window.SelectedSection == SettingsSection.General && window.SectionList.SelectedIndex == 0 &&
            Ids(window).SequenceEqual(["language", "theme", "runAtLogin", "startInTray"]), "Settings sections: the window opens on General");

        var expected = new (SettingsSection Section, string[] Ids)[]
        {
            (SettingsSection.Capture, ["afterCapture", "copyOnCapture", "includeCursor", "captureSound", "selectionShade", "adjustBeforeConfirm", "magnifier", "gifFps", "gifSeconds", "gifSkipDuplicates"]),
            (SettingsSection.Edit, ["fitToWindow", "autoCopyEdits"]),
            (SettingsSection.Save, ["saveFolder", "saveFormat", "fileName"]),
            (SettingsSection.History, ["captureHistory", "historyLimit"]),
            (SettingsSection.Updates, ["checkUpdates", "autoDownload", "checkNow"]),
            (SettingsSection.About, ["version", "logFolder", "privacy"])
        };
        foreach (var (section, ids) in expected)
        {
            window.SelectSection(section);
            Check.That(window.SelectedSection == section && Ids(window).SequenceEqual(ids) && window.SectionList.SelectedIndex == (int)section,
                $"Settings sections: {section} shows its own rows and selects its list entry");
        }
        window.SelectSection(SettingsSection.Shortcuts);
        var shortcuts = Ids(window);
        Check.That(shortcuts.Length == 19 && shortcuts[0] == "shortcutList" && shortcuts[1] == "capture.Region" && shortcuts[6] == "capture.LastSilent" &&
            shortcuts[7] == "tool.None" && shortcuts[^1] == "tool.Blur", "Settings sections: Shortcuts lists the list button, six capture shortcuts and twelve tool shortcuts");
        Check.That(window.Rows.All(row => !row.Label.Contains("(Windows)") && !row.Label.Contains("· Windows")),
            "Settings sections: no label carries a (Windows) suffix");
        window.Close();

        foreach (var (name, platform) in new[] { ("macOS", Mac), ("Linux", Linux) })
        {
            SettingsWindow.ResetSession();
            window = Open(platform: platform);
            Check.That(!window.VisibleSections.Contains(SettingsSection.Updates) && window.VisibleSections.Count == 7,
                $"Settings hide ({name}): the Updates section has nothing to show and disappears");
            Check.That(Ids(window).SequenceEqual(["language", "theme", "startInTray"]), $"Settings hide ({name}): General has no sign-in row");
            window.SelectSection(SettingsSection.Capture);
            Check.That(Ids(window).SequenceEqual(["afterCapture", "copyOnCapture"]), $"Settings hide ({name}): pointer, sound, overlay and GIF rows are gone");
            window.SelectSection(SettingsSection.Shortcuts);
            Check.That(Ids(window).Count(id => id.StartsWith("capture.")) == 0 && Ids(window).Count(id => id.StartsWith("tool.")) == 12,
                $"Settings hide ({name}): global capture shortcuts are gone, tool shortcuts stay");
            window.SelectSection(SettingsSection.Updates);
            Check.That(window.SelectedSection == SettingsSection.Shortcuts, $"Settings hide ({name}): a hidden section cannot be selected");
            window.Close();
        }
        SettingsWindow.ResetSession();
    }

    private static void Search()
    {
        SettingsWindow.ResetSession();
        var window = Open();
        window.Search("theme");
        Check.That(Ids(window).SequenceEqual(["theme"]) && window.SectionList.SelectedIndex == -1, "Settings search: a label match shows just that row and unselects the section");
        window.Search("THEME");
        Check.That(Ids(window).SequenceEqual(["theme"]), "Settings search: the match ignores case");
        window.Search("  theme ");
        Check.That(Ids(window).SequenceEqual(["theme"]), "Settings search: surrounding spaces are ignored");
        window.Search("never sent anywhere");
        Check.That(Ids(window).SequenceEqual(["privacy"]), "Settings search: a description match counts too");
        window.Search("capture");
        var sections = window.ShownRows.Select(row => row.Section).Distinct().ToArray();
        Check.That(sections.Length >= 3 && sections.Contains(SettingsSection.Capture) && sections.Contains(SettingsSection.History) &&
            sections.Contains(SettingsSection.Shortcuts), "Settings search: results cross section borders");
        window.Search("shortcut");
        Check.That(Ids(window).Count(id => id.StartsWith("tool.")) == 12 && Ids(window).Contains("capture.Region"),
            "Settings search: the group name finds every shortcut row");

        window.Search("zzzz");
        Check.That(!window.ShownRows.Any() && window.NoResultsText.IsVisible && window.NoResultsText.Text!.Contains("zzzz"),
            "Settings search: no match says so");
        window.Search("");
        Check.That(Ids(window).SequenceEqual(["language", "theme", "runAtLogin", "startInTray"]) && !window.NoResultsText.IsVisible &&
            window.SectionList.SelectedIndex == 0, "Settings search: an empty search returns to the section");

        window.Search("clipboard");
        window.SelectSection(SettingsSection.Save);
        Check.That(window.SearchBox.Text == "" && Ids(window).SequenceEqual(["saveFolder", "saveFormat", "fileName"]),
            "Settings search: choosing a section clears the search");
        window.Close();

        window = Open(platform: Windows);
        window.Search("pointer");
        Check.That(Ids(window).SequenceEqual(["includeCursor"]), "Settings search (Windows): the pointer row is found");
        window.Close();
        window = Open(platform: Mac);
        window.Search("pointer");
        Check.That(!window.ShownRows.Any() && window.NoResultsText.IsVisible, "Settings search (macOS): a row of another system is not found");
        window.Search("sign-in");
        Check.That(!window.ShownRows.Any(), "Settings search (macOS): the sign-in row is hidden");
        window.Close();

        SettingsWindow.ResetSession();
        window = Open(show: true);
        window.Search("theme");
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Check.That(window.SearchBox.Text == "" && window.IsVisible && window.SelectedSection == SettingsSection.General,
            "Settings search: Esc clears the search and keeps the window");
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Check.That(!window.IsVisible, "Settings search: Esc with nothing to clear closes the window");

        UiLanguage.Korean = true;
        try
        {
            window = Open();
            window.Search("테마");
            Check.That(Ids(window).SequenceEqual(["theme"]), "Settings search (Korean): the translated label is found");
            window.Search("theme");
            Check.That(Ids(window).SequenceEqual(["theme"]), "Settings search (Korean): the English original is found too");
            Check.That(window.Row("theme").Label == "Theme" && window.SectionList.Items.OfType<ListBoxItem>().First().Content as string == "일반",
                "Settings (Korean): the section list is translated");
            window.Close();
        }
        finally
        {
            UiLanguage.Korean = false;
        }
        SettingsWindow.ResetSession();
    }

    private static void SessionMemory()
    {
        SettingsWindow.ResetSession();
        var window = Open();
        window.SelectSection(SettingsSection.Save);
        window.Close();
        window = Open();
        Check.That(window.SelectedSection == SettingsSection.Save && window.SectionList.SelectedIndex == (int)SettingsSection.Save,
            "Settings session: the next window opens on the section that was last used");
        window.Close();

        window = Open(show: true);
        Check.That(window.CanResize && window.MinWidth >= 600 && window.MinHeight >= 400, "Settings session: the window can be resized, down to a minimum size");
        window.Width = 910;
        window.Height = 690;
        Dispatcher.UIThread.RunJobs();
        window.Close();
        Check.That(SettingsWindow.RememberedSize is { } size && Math.Abs(size.Width - 910) < 1 && Math.Abs(size.Height - 690) < 1,
            "Settings session: the size at closing is remembered");
        window = Open();
        Check.That(window.Width == 910 && window.Height == 690, "Settings session: the next window opens at that size");
        window.Close();
        SettingsWindow.ResetSession();
        window = Open();
        Check.That(window.SelectedSection == SettingsSection.General && SettingsWindow.RememberedSize is null, "Settings session: it is only kept for the session");
        window.Close();
    }

    // Every kind of control stores its change in settings.json the moment it changes.
    private static void InstantSaving()
    {
        File.Delete(ShellTests.SettingsFile);
        var preferences = new DesktopPreferences();
        var window = Open(preferences, store: true);

        Toggle(window, "captureHistory").IsChecked = false;
        Check.That(!preferences.CaptureHistory && !DesktopPreferences.Load().CaptureHistory, "Settings save: a switch is stored at once");
        Toggle(window, "startInTray").IsChecked = true;
        Check.That(DesktopPreferences.Load().StartInTray, "Settings save: and so is the next one");
        Choice(window, "afterCapture").SelectedIndex = 1;
        Check.That(DesktopPreferences.Load().AfterCapture == AfterCaptureAction.OpenEditor && !preferences.SilentCapture, "Settings save: a choice is stored at once");
        Choice(window, "saveFormat").SelectedIndex = 1;
        Check.Equal("jpg", DesktopPreferences.Load().SaveFormat, "Settings save: the save format");
        Choice(window, "gifFps").SelectedIndex = 2;
        Check.Equal(60, DesktopPreferences.Load().GifFramesPerSecond, "Settings save: the GIF frame rate");
        Choice(window, "magnifier").SelectedIndex = 3;
        Check.Equal(3, DesktopPreferences.Load().MagnifierPosition, "Settings save: the magnifier position");
        ((NumericUpDown)window.Row("selectionShade").Editor!).Value = 55;
        Check.Equal(55, DesktopPreferences.Load().OverlayShade, "Settings save: a number is stored at once");
        ((NumericUpDown)window.Row("gifSeconds").Editor!).Value = 90;
        Check.Equal(90, DesktopPreferences.Load().GifMaxSeconds, "Settings save: the GIF time limit");
        window.SaveFolderBox.Text = Path.Combine(DesktopPreferences.Storage, "shots");
        window.CommitPending();
        Check.That(ShellTests.WaitUntil(() => !window.CheckingFolder), "Settings save: the folder check finishes");
        Check.Equal(Path.Combine(DesktopPreferences.Storage, "shots"), DesktopPreferences.Load().SaveDirectory, "Settings save: text is stored at once");
        window.FileNameBox.Text = "Shot_{HHmm}";
        Check.That(DesktopPreferences.Load().FileNameTemplate == "Shot_{HHmm}" && window.FileNameNote.Text!.StartsWith("Example: Shot_") &&
            window.FileNameNote.Text.EndsWith(".jpg"), "Settings save: a valid file name pattern is stored and the example follows the format");
        Choice(window, "language").SelectedIndex = 1;
        Check.That(DesktopPreferences.Load().KoreanInterface && window.Row("language").MessageKind == SettingsMessageKind.Info &&
            window.Row("language").Message!.Contains("Restart"), "Settings save: the language is stored and the row asks for a restart");
        Choice(window, "language").SelectedIndex = 0;

        Choice(window, "theme").SelectedIndex = 2;
        var application = Application.Current!;
        Check.That(DesktopPreferences.Load().Theme == "Dark" && application.RequestedThemeVariant == global::Avalonia.Styling.ThemeVariant.Dark,
            "Settings save: the theme is stored and applied at once");
        Choice(window, "theme").SelectedIndex = 0;
        AppTheme.Apply(AppTheme.Auto);

        Toggle(window, "fitToWindow").IsChecked = false;
        Toggle(window, "autoCopyEdits").IsChecked = false;
        Toggle(window, "includeCursor").IsChecked = true;
        Toggle(window, "autoDownload").IsChecked = true;
        var loaded = DesktopPreferences.Load();
        Check.That(!loaded.FitToWindow && !loaded.AutoCopyEdits && loaded.IncludeCursor && loaded.AutoDownloadUpdates,
            "Settings save: switches in several sections all end up in the file");
        window.Close();

        // A new window shows what was stored.
        window = Open(DesktopPreferences.Load());
        Check.That(!Toggle(window, "captureHistory").IsChecked!.Value && Choice(window, "afterCapture").SelectedIndex == 1 &&
            ((NumericUpDown)window.Row("selectionShade").Editor!).Value == 55 && window.FileNameBox.Text == "Shot_{HHmm}",
            "Settings save: reopening shows the stored values");
        window.Close();
        File.Delete(ShellTests.SettingsFile);
    }

    // The overlay reads the preference when a capture starts, so storing it is all the editor has to do.
    private static void AdjustBeforeConfirmRow()
    {
        File.Delete(ShellTests.SettingsFile);
        var preferences = new DesktopPreferences();
        var changes = new List<SettingsChange>();
        var window = Open(preferences, host: new SettingsHost { Apply = change =>
        {
            changes.Add(change);
            return null;
        } }, store: true);
        window.SelectSection(SettingsSection.Capture);
        var row = window.Row("adjustBeforeConfirm");
        Check.That(Ids(window).Contains("adjustBeforeConfirm") && !Toggle(window, "adjustBeforeConfirm").IsChecked!.Value &&
            row.DescriptionBlock.Text == "Press Enter or double-click to capture after adjusting the selection.", "Settings adjust: the row shows in the capture section, off by default, with its description");
        Toggle(window, "adjustBeforeConfirm").IsChecked = true;
        Check.That(preferences.AdjustBeforeConfirm && DesktopPreferences.Load().AdjustBeforeConfirm && changes.SequenceEqual([SettingsChange.Other]),
            "Settings adjust: switching it on is stored at once");
        window.Search("adjust");
        Check.That(Ids(window).SequenceEqual(["adjustBeforeConfirm"]), "Settings adjust: the label is found by search");
        window.Search("double-click");
        Check.That(Ids(window).SequenceEqual(["adjustBeforeConfirm"]), "Settings adjust: so is the description");
        window.Close();
        window = Open(DesktopPreferences.Load());
        window.SelectSection(SettingsSection.Capture);
        Check.That(Toggle(window, "adjustBeforeConfirm").IsChecked == true, "Settings adjust: reopening shows it on");
        window.Close();
        foreach (var platform in new[] { Mac, Linux })
        {
            window = Open(platform: platform);
            window.Search("adjust");
            Check.That(!window.ShownRows.Any(), "Settings adjust: other systems have no overlay, so no row");
            window.Close();
        }
        UiLanguage.Korean = true;
        try
        {
            window = Open();
            window.Search("조정");
            Check.That(Ids(window).SequenceEqual(["adjustBeforeConfirm"]) && window.Row("adjustBeforeConfirm").DescriptionBlock.Text!.Contains("Enter"), "Settings adjust (Korean): label and description are translated");
            window.Close();
        }
        finally
        {
            UiLanguage.Korean = false;
        }
        File.Delete(ShellTests.SettingsFile);
        SettingsWindow.ResetSession();
    }

    private static void ValidationFailures()
    {
        File.Delete(ShellTests.SettingsFile);
        var preferences = new DesktopPreferences { FileNameTemplate = "Keep_{yyyy}" };
        preferences.Save();
        var window = Open(preferences, store: true);
        var row = window.Row("fileName");
        window.FileNameBox.Text = "bad:name";
        Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message!.StartsWith("This pattern cannot be used") &&
            row.MessageBlock.IsVisible && row.MessageBlock.Classes.Contains("errorText"), "Settings invalid: a refused pattern shows an error right below its row");
        Check.That(preferences.FileNameTemplate == "Keep_{yyyy}" && DesktopPreferences.Load().FileNameTemplate == "Keep_{yyyy}",
            "Settings invalid: the previous pattern stays in memory and in the file");
        Check.That(window.FileNameNote.Text!.StartsWith("Example: Keep_"), "Settings invalid: the example still shows the pattern in use");
        window.FileNameBox.Text = "{unclosed";
        Check.That(row.MessageKind == SettingsMessageKind.Error && preferences.FileNameTemplate == "Keep_{yyyy}", "Settings invalid: another bad pattern is refused as well");
        window.FileNameBox.Text = "Good_{yyyy}";
        Check.That(row.MessageKind == SettingsMessageKind.None && !row.MessageBlock.IsVisible && DesktopPreferences.Load().FileNameTemplate == "Good_{yyyy}",
            "Settings invalid: a valid pattern clears the error and is stored");
        window.FileNameBox.Text = "   ";
        Check.That(preferences.FileNameTemplate == FileNameTemplate.Default && row.MessageKind == SettingsMessageKind.None, "Settings invalid: a blank pattern means the default one");
        window.Close();
        File.Delete(ShellTests.SettingsFile);
    }

    private static void SaveFailures()
    {
        var preferences = new DesktopPreferences();
        var window = Open(preferences);
        var attempts = 0;
        Exception? failure = new IOException("disk is full");
        window.Saver = _ =>
        {
            attempts++;
            if (failure is not null)
                throw failure;
        };
        File.Delete(ErrorLog.FilePath);
        Toggle(window, "captureHistory").IsChecked = false;
        Check.That(window.Banner.IsVisible && window.BannerMessage.StartsWith("Could not save the settings") && !preferences.CaptureHistory && attempts == 1,
            "Settings IO: a failed write shows a banner on top, and the change stays in effect");
        Check.That(File.ReadAllText(ErrorLog.FilePath).Contains("[settings save]") && File.ReadAllText(ErrorLog.FilePath).Contains("disk is full"),
            "Settings IO: the failure is written to the error log");
        Check.That(window.Rows.All(row => row.MessageKind != SettingsMessageKind.Error), "Settings IO: the row itself has no error, the banner carries it");

        failure = new UnauthorizedAccessException("denied");
        Toggle(window, "startInTray").IsChecked = true;
        Check.That(window.Banner.IsVisible && attempts == 2, "Settings IO: a denied write is reported the same way");

        failure = null;
        var retry = window.Banner.GetLogicalDescendants().OfType<Button>().Single();
        retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check.That(!window.Banner.IsVisible && attempts == 3, "Settings IO: Try again stores everything and hides the banner");
        failure = new IOException("again");
        Toggle(window, "fitToWindow").IsChecked = false;
        Check.That(window.Banner.IsVisible, "Settings IO: the banner comes back with the next failure");
        failure = null;
        Toggle(window, "fitToWindow").IsChecked = true;
        Check.That(!window.Banner.IsVisible, "Settings IO: and goes away with the next successful write");
        window.Close();
    }

    private static void HostConnection()
    {
        var changes = new List<SettingsChange>();
        var preferences = new DesktopPreferences();
        var window = Open(preferences, host: new SettingsHost { Apply = change =>
        {
            changes.Add(change);
            return null;
        } });
        Toggle(window, "runAtLogin").IsChecked = true;
        Choice(window, "afterCapture").SelectedIndex = 2;
        Toggle(window, "fitToWindow").IsChecked = false;
        Toggle(window, "checkUpdates").IsChecked = false;
        Toggle(window, "copyOnCapture").IsChecked = false;
        Choice(window, "language").SelectedIndex = 1;
        Choice(window, "theme").SelectedIndex = 1;
        Check.That(changes.SequenceEqual([SettingsChange.RunAtLogin, SettingsChange.AfterCapture, SettingsChange.FitToWindow, SettingsChange.CheckUpdates,
            SettingsChange.Other, SettingsChange.Language, SettingsChange.Theme]), "Settings host: the editor hears about each change, one call per change");
        AppTheme.Apply(AppTheme.Auto);
        window.Close();

        // A change the editor cannot carry out: the row says so and goes back to the old value.
        preferences = new DesktopPreferences();
        window = Open(preferences, host: new SettingsHost { Apply = change =>
        {
            if (change != SettingsChange.RunAtLogin)
                return null;
            preferences.RunAtLogin = false;
            return "Could not change the Windows sign-in setting.";
        } });
        Toggle(window, "runAtLogin").IsChecked = true;
        Check.That(Toggle(window, "runAtLogin").IsChecked == false && !preferences.RunAtLogin && window.Row("runAtLogin").MessageKind == SettingsMessageKind.Error &&
            window.Row("runAtLogin").Message == "Could not change the Windows sign-in setting.", "Settings host: a refused change goes back to the old value with an error on its row");
        window.Close();

        // The editor's global shortcuts step aside while a global shortcut is recorded, and for no other recording.
        var recording = new List<bool>();
        window = Open(host: new SettingsHost { RecordingShortcut = recording.Add });
        window.SelectSection(SettingsSection.Shortcuts);
        var recorder = window.Recorder("capture.Region");
        recorder.Start();
        recorder.HandleKey(Key.Escape, KeyModifiers.None);
        recorder.Start();
        recorder.HandleKey(Key.F9, KeyModifiers.Control);
        Check.That(recording.SequenceEqual([true, false, true, false]), "Settings host: the global shortcuts step aside while a key is being recorded and return afterwards");
        window.Close();
    }

    private static void AboutSection()
    {
        var window = Open();
        window.SelectSection(SettingsSection.About);
        Check.That(window.VersionText.Text!.StartsWith("v") && window.VersionText.Text.Length > 2, "Settings about: the version is shown");
        var privacy = window.Row("privacy");
        Check.That(privacy.DescriptionBlock.Text == "Error records may include file paths such as your save folder. They stay on this computer and are never sent anywhere." &&
            privacy.Editor is null, "Settings about: the privacy note says what the error records hold and that they are not sent");

        var opened = new List<string>();
        window.FolderOpener = path =>
        {
            opened.Add(path);
            return Task.FromResult(true);
        };
        if (Directory.Exists(ErrorLog.Folder))
            Directory.Delete(ErrorLog.Folder, recursive: true);
        window.LogFolderButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Check.That(opened.SequenceEqual([ErrorLog.Folder]) && Directory.Exists(ErrorLog.Folder) && window.Row("logFolder").MessageKind == SettingsMessageKind.None,
            "Settings about: Open log folder creates the folder when it does not exist, then opens it");
        window.FolderOpener = _ => Task.FromResult(false);
        window.LogFolderButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ShellTests.WaitUntil(() => window.Row("logFolder").MessageKind == SettingsMessageKind.Error);
        Check.That(window.Row("logFolder").Message == "Could not open the folder.", "Settings about: a folder that cannot be opened is reported on the row");
        window.Close();
    }

    private static void ToolKeyCleanupNotice()
    {
        Directory.CreateDirectory(DesktopPreferences.Storage);
        File.WriteAllText(ShellTests.SettingsFile, """{"ToolKeys":{"Rectangle":""" + (int)Key.A + ""","Text":""" + (int)Key.F + "}}");
        var loaded = DesktopPreferences.Load();
        Check.That(loaded.ToolKeyCleanups.Any(entry => entry.Tool == EditorTool.Arrow && entry.From == Key.A && entry.To == Key.None) &&
            loaded.ToolKeyCleanups.Any(entry => entry.Tool == EditorTool.Text && entry.From == Key.F && entry.To == Key.T) && loaded.ToolKeyCleanups.Count == 2,
            "Key cleanup: Load records which keys it changed (a shared key, and F taken by the film strip)");

        loaded.Save();
        Check.Equal(2, DesktopPreferences.Load().ToolKeyCleanups.Count,
            "Key cleanup: saving the settings for another reason (window state) keeps the pending notice, so it is not lost");
        File.WriteAllText(ShellTests.SettingsFile, "{}");
        Check.Equal(0, DesktopPreferences.Load().ToolKeyCleanups.Count, "Key cleanup: nothing to report when no key was changed");

        File.WriteAllText(ShellTests.SettingsFile, """{"ToolKeys":{"Rectangle":""" + (int)Key.A + ""","Text":""" + (int)Key.F + "}}");
        var preferences = DesktopPreferences.Load();
        SettingsWindow.ResetSession();
        var window = Open(preferences, store: true, show: true);
        window.SelectSection(SettingsSection.Shortcuts);
        Check.That(window.CleanupNotice is { } notice && notice.StartsWith("Overlapping keys from an earlier setting were cleaned up:") &&
            notice.Contains("Arrow A → none") && notice.Contains("Text F → T"), "Key cleanup: the shortcuts section starts with what was cleaned up");
        Check.That(window.GetLogicalDescendants().OfType<Border>().Any(border => border.Classes.Contains("noticeBox") && border.IsVisible),
            "Key cleanup: the notice is on screen in the shortcuts section");
        window.SelectSection(SettingsSection.General);
        Check.That(!window.GetLogicalDescendants().OfType<Border>().Any(border => border.Classes.Contains("noticeBox")), "Key cleanup: other sections do not show it");
        Check.That(preferences.ToolKeyCleanups.Count == 0 && DesktopPreferences.Load().ToolKeyCleanups.Count == 0, "Key cleanup: once shown it is cleared in memory and in the file");
        window.Close();

        window = Open(DesktopPreferences.Load(), store: true, show: true);
        window.SelectSection(SettingsSection.Shortcuts);
        Check.That(window.CleanupNotice is null && !window.CleanupPending, "Key cleanup: the next window does not repeat it");
        window.Close();
        window = Open(new DesktopPreferences());
        Check.That(window.CleanupNotice is null, "Key cleanup: a settings window without any cleanup shows no notice");
        window.Close();

        UiLanguage.Korean = true;
        try
        {
            File.WriteAllText(ShellTests.SettingsFile, """{"ToolKeys":{"Rectangle":""" + (int)Key.A + "}}");
            window = Open(DesktopPreferences.Load());
            window.SelectSection(SettingsSection.Shortcuts);
            Check.That(window.CleanupNotice!.StartsWith("이전 설정에서 겹치는 키를 정리했습니다") && window.CleanupNotice.Contains("화살표"), "Key cleanup (Korean): the notice is translated");
            window.Close();
        }
        finally
        {
            UiLanguage.Korean = false;
        }
        File.Delete(ShellTests.SettingsFile);
    }
}
