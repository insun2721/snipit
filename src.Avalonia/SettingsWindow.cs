using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipIt.Desktop;

// Sections on the left, a search box on top, and every change stored the moment it is made. A value that fails its check is
// not stored: the row says why and the previous value stays in use.
internal sealed partial class SettingsWindow : Window
{
    private static readonly string[] SectionNames = ["General", "Capture", "Edit", "Shortcuts", "Save", "History", "Updates", "About"];
    private static SettingsSection sessionSection = SettingsSection.General;
    private static Size? sessionSize;

    private readonly DesktopPreferences preferences;
    private readonly SettingsHost host;
    private readonly ShellPlatform platform;
    private readonly List<SettingsRow> rows = [];
    private readonly StackPanel content = new();
    private readonly ListBox sectionList;
    private readonly TextBlock noResults;
    private readonly Border banner;
    private readonly TextBlock bannerText;
    private readonly Border cleanupBox;
    private readonly TextBlock cleanupText;
    private readonly Border cleanupHint;
    private readonly List<ShortcutRecorder> recorders = [];
    private bool cleanupPending;
    private bool cleanupDetailShown;
    private bool opened;
    private Action<bool> flushFolder = _ => { };
    private Action? flushHistoryLimit;
    private readonly List<SettingsSection> sections = [];
    private int loading;
    private bool navigating;
    private int recordingRows;

    internal TextBox SearchBox { get; }
    internal bool CheckUpdatesRequested { get; private set; }
    internal IReadOnlyList<SettingsRow> Rows => rows;
    internal IReadOnlyList<SettingsSection> VisibleSections => sections;
    internal SettingsSection SelectedSection { get; private set; }
    internal Border Banner => banner;
    internal string BannerMessage => bannerText.Text ?? "";
    internal TextBlock NoResultsText => noResults;
    internal ListBox SectionList => sectionList;

    // Tests replace these to fail a write or to open no folder.
    internal Action<DesktopPreferences> Saver { get; set; } = settings => settings.Save();
    internal Func<string, Task<bool>>? FolderOpener { get; set; }

    internal static void ResetSession()
    {
        sessionSection = SettingsSection.General;
        sessionSize = null;
    }

    internal static Size? RememberedSize => sessionSize;

    internal SettingsWindow(DesktopPreferences preferences, SettingsHost? host = null, ShellPlatform? platform = null)
    {
        this.preferences = preferences;
        this.host = host ?? new SettingsHost();
        this.platform = platform ?? ShellPlatform.Current;
        Title = UiLanguage.Get("SnipIt settings");
        Classes.Add("themed");
        FontSize = 13;
        MinWidth = 640;
        MinHeight = 440;
        Width = sessionSize?.Width ?? 800;
        Height = sessionSize?.Height ?? 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        BuildRows();
        foreach (var section in Enum.GetValues<SettingsSection>())
            if (rows.Any(row => row.Section == section && row.AvailableOn(this.platform)))
                sections.Add(section);
        SelectedSection = sections.Contains(sessionSection) ? sessionSection : sections[0];

        SearchBox = new TextBox { PlaceholderText = UiLanguage.Get("Search settings"), Width = 380, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(SearchBox, UiLanguage.Get("Search settings"));
        var header = new Border { Classes = { "settingsHeader" }, Child = SearchBox };

        sectionList = new ListBox { Classes = { "settingsNav" }, ItemsSource = sections.Select(section =>
        {
            var item = new ListBoxItem { Content = UiLanguage.Get(SectionNames[(int)section]), Tag = section };
            AutomationProperties.SetName(item, UiLanguage.Get(SectionNames[(int)section]));
            return item;
        }).ToArray() };
        var navPanel = new Border { Classes = { "settingsNavPanel" }, Child = sectionList };

        noResults = new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "hint" }, FontSize = 13, IsVisible = false,
            Margin = new Thickness(0, 12) };
        cleanupText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        cleanupBox = new Border { Classes = { "noticeBox" }, Child = cleanupText, Margin = new Thickness(0, 0, 0, 12) };
        var hintText = new TextBlock { Text = UiLanguage.Get("Some editor shortcut keys from an earlier setting overlapped and were changed."),
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var showDetails = new Button { Content = UiLanguage.Get("Show details"), Classes = { "quick" } };
        showDetails.Click += (_, _) => SelectSection(SettingsSection.Shortcuts);
        Grid.SetColumn(showDetails, 1);
        cleanupHint = new Border { Classes = { "noticeBox" }, Margin = new Thickness(0, 0, 0, 12),
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { hintText, showDetails } } };
        content.Margin = new Thickness(28, 20, 28, 24);
        content.MaxWidth = 760;
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        bannerText = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var retry = new Button { Content = UiLanguage.Get("Try again"), Classes = { "quick" } };
        retry.Click += (_, _) => Persist();
        var bannerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { bannerText, retry } };
        Grid.SetColumn(retry, 1);
        banner = new Border { Classes = { "settingsBanner" }, IsVisible = false, Child = bannerGrid };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("200,*"), Children = { navPanel, scroll } };
        Grid.SetColumn(scroll, 1);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Children = { banner, header, body } };
        Grid.SetRow(header, 1);
        Grid.SetRow(body, 2);
        Content = layout;

        SearchBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                ShowContent();
        };
        sectionList.SelectionChanged += (_, _) =>
        {
            if (!navigating && sectionList.SelectedItem is ListBoxItem { Tag: SettingsSection section })
                SelectSection(section);
        };
        Closed += (_, _) =>
        {
            LogRejectedValues();
            sessionSection = SelectedSection;
            if (ClientSize.Width > 0 && ClientSize.Height > 0)
                sessionSize = ClientSize;
            if (recordingRows > 0)
            {
                recordingRows = 0;
                this.host.RecordingShortcut(false);
            }
        };
        Closing += (_, _) =>
        {
            CancelRecording();
            CommitPending(closing: true);
        };
        Deactivated += (_, _) => CancelRecording();
        Opened += (_, _) =>
        {
            opened = true;
            AcknowledgeCleanup();
            RefreshShortcutWarnings();
        };

        PrepareCleanupNotice();
        ShowContent();
        RefreshShortcutWarnings();
    }

    internal SettingsRow Row(string id) => rows.First(row => row.Id == id);

    // A value that was refused is gone once the window closes; the log keeps what it was and why.
    private void LogRejectedValues()
    {
        foreach (var row in rows.Where(row => row.MessageKind == SettingsMessageKind.Error))
        {
            var typed = row.Editor switch
            {
                TextBox box => box.Text,
                StackPanel when row.Id == "saveFolder" => SaveFolderBox.Text,
                _ => null
            };
            ErrorLog.Write("settings rejected", $"{row.Id}: {row.Message}" + (typed is null ? "" : $" (entered: {typed})"));
        }
    }

    internal IEnumerable<SettingsRow> ShownRows => content.Children.OfType<Border>()
        .Select(border => rows.FirstOrDefault(row => row.View == border)).OfType<SettingsRow>();

    // The notice with the details, while it is on screen; and whether one is still waiting to be seen.
    internal string? CleanupNotice => content.Children.Contains(cleanupBox) ? cleanupText.Text : null;
    internal bool CleanupPending => cleanupPending;
    internal bool CleanupHintShown => content.Children.Contains(cleanupHint);

    // Stores what is still being typed (the save folder waits a moment after the last key). A closing window stores a typed
    // folder without looking at the disk first.
    internal void CommitPending(bool closing = false)
    {
        flushFolder(closing);
        flushHistoryLimit?.Invoke();
    }

    // A recording that is under way ends without a result, e.g. when the window loses the focus to another one.
    internal void CancelRecording()
    {
        foreach (var recorder in recorders.ToArray())
            recorder.Cancel();
    }

    internal void SelectSection(SettingsSection section)
    {
        if (!sections.Contains(section))
            return;
        SelectedSection = section;
        sessionSection = section;
        if (!string.IsNullOrEmpty(SearchBox.Text))
            SearchBox.Text = "";
        else
            ShowContent();
    }

    internal void Search(string text) => SearchBox.Text = text;

    // Shows the rows of the selected section, or the rows that match the search across all sections.
    private void ShowContent()
    {
        var query = SearchBox.Text?.Trim() ?? "";
        navigating = true;
        sectionList.SelectedIndex = query.Length > 0 ? -1 : sections.IndexOf(SelectedSection);
        navigating = false;

        content.Children.Clear();
        noResults.IsVisible = false;
        cleanupDetailShown = false;
        var available = rows.Where(row => row.AvailableOn(platform));
        if (query.Length == 0)
        {
            content.Children.Add(Heading(UiLanguage.Get(SectionNames[(int)SelectedSection])));
            if (cleanupPending)
            {
                // The details belong to the shortcuts; elsewhere a short note points to them and nothing is cleared.
                content.Children.Add(SelectedSection == SettingsSection.Shortcuts ? cleanupBox : cleanupHint);
                cleanupDetailShown = SelectedSection == SettingsSection.Shortcuts;
            }
            string? group = null;
            foreach (var row in available.Where(row => row.Section == SelectedSection))
            {
                if (row.Group is not null && row.Group != group)
                    content.Children.Add(SubHeading(UiLanguage.Get(row.Group)));
                group = row.Group;
                content.Children.Add(row.View);
            }
            AcknowledgeCleanup();
            return;
        }

        var matches = available.Where(row => row.Matches(query)).ToList();
        if (matches.Count == 0)
        {
            noResults.Text = string.Format(UiLanguage.Get("No settings match “{0}”."), query);
            noResults.IsVisible = true;
            content.Children.Add(noResults);
            return;
        }
        if (cleanupPending)
        {
            cleanupDetailShown = matches.Any(row => row.Section == SettingsSection.Shortcuts);
            content.Children.Add(cleanupDetailShown ? cleanupBox : cleanupHint);
        }
        foreach (var section in matches.Select(row => row.Section).Distinct())
        {
            content.Children.Add(SubHeading(UiLanguage.Get(SectionNames[(int)section])));
            foreach (var row in matches.Where(row => row.Section == section))
                content.Children.Add(row.View);
        }
        AcknowledgeCleanup();
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 20, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) };

    private static TextBlock SubHeading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Classes = { "muted" },
        Margin = new Thickness(0, 14, 0, 2) };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
            return;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(SearchBox.Text))
                SearchBox.Text = "";
            else
                Close();
        }
        else if (e.Key == Key.F && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            e.Handled = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
    }

    // Writes the file. A failure goes to the log and to the banner on top, with a way to try again; the changes stay in effect
    // until SnipIt closes.
    private bool Persist()
    {
        try
        {
            Saver(preferences);
            banner.IsVisible = false;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write("settings save", exception);
            bannerText.Text = UiLanguage.Get("Could not save the settings. Your changes stay active until SnipIt closes.");
            banner.IsVisible = true;
            return false;
        }
    }

    // Applies one valid change: the preferences first, then whatever the editor must redo, then the file.
    private void Commit(SettingsRow row, SettingsChange change, Action apply, string? notice = null)
    {
        if (loading > 0)
            return;
        var before = preferences.Snapshot();
        apply();
        var problem = host.Apply(change);
        if (problem is not null)
        {
            // Whatever the editor did or did not undo, the settings go back to what they were.
            preferences.Restore(before);
            row.Sync?.Invoke();
            row.Show(problem, SettingsMessageKind.Error);
        }
        else if (notice is not null)
            row.Show(UiLanguage.Get(notice), SettingsMessageKind.Info);
        else
            row.Clear();
        Persist();
    }

    private void Silently(Action action)
    {
        loading++;
        try { action(); }
        finally { loading--; }
    }

    private void PrepareCleanupNotice()
    {
        if (preferences.ToolKeyCleanups.Count == 0)
            return;
        string KeyText(Key key) => key == Key.None ? UiLanguage.Get("none") : key.ToString();
        var changes = preferences.ToolKeyCleanups.Select(entry =>
            $"{UiLanguage.Get(ToolLabels.Label(entry.Tool))} {KeyText(entry.From)} → {KeyText(entry.To)}");
        cleanupText.Text = string.Format(UiLanguage.Get("Overlapping keys from an earlier setting were cleaned up: {0}"), string.Join(", ", changes));
        cleanupPending = true;
    }

    // The list is cleared (and the file rewritten) only once the details have really been on screen in an open window, so
    // closing the window on another section, or never opening the shortcuts, does not lose the notice.
    private void AcknowledgeCleanup()
    {
        if (!cleanupPending || !cleanupDetailShown || !opened)
            return;
        cleanupPending = false;
        preferences.ToolKeyCleanups = [];
        Persist();
    }

    // The global shortcuts another app already holds get a warning on their row; the setting itself stays stored.
    internal void RefreshShortcutWarnings()
    {
        if (!platform.Windows)
            return;
        var unavailable = host.UnavailableShortcuts();
        foreach (var mode in ShortcutCatalog.CaptureOrder)
        {
            var row = Row("capture." + mode);
            if (row.MessageKind is not (SettingsMessageKind.None or SettingsMessageKind.Warning))
                continue;
            var binding = preferences.CaptureKeys.GetValueOrDefault(mode, "");
            if (binding.Length > 0 && unavailable.Contains(binding))
                row.Show(UiLanguage.Get("Another app already uses this shortcut, so it does not work yet. Choose a different one."), SettingsMessageKind.Warning);
            else if (RuleWarning(binding) is { } warning)
                row.Show(warning, SettingsMessageKind.Warning);
            else if (row.MessageKind == SettingsMessageKind.Warning)
                row.Clear();
        }
    }

    // A stored shortcut that a new one would not be allowed to be (it may have been chosen on purpose): it keeps working and
    // the row only points out the problem.
    private string? RuleWarning(string binding)
    {
        if (binding.Length == 0 || !WindowsCaptureShortcuts.TryParse(binding, out var gesture, out _))
            return null;
        return WindowsCaptureShortcuts.Check(gesture!, platform) switch
        {
            WindowsCaptureShortcuts.Problem.NeedsModifier => UiLanguage.Get("This shortcut works without Ctrl, Alt or Win, so it can get in the way in other apps. Consider adding one."),
            WindowsCaptureShortcuts.Problem.EditorKey => UiLanguage.Get("This shortcut takes over a key the editor uses (copy, paste, save, undo…). Consider choosing another one."),
            WindowsCaptureShortcuts.Problem.CommonKey => UiLanguage.Get("This shortcut can take over a key other apps use (for example Ctrl+X to cut). Two modifiers such as Ctrl+Shift are safer."),
            _ => null
        };
    }
}
