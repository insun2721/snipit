using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipIt.Desktop;

internal enum SettingsSection { General, Capture, Edit, Shortcuts, Save, History, Updates, About }

internal enum SettingsMessageKind { None, Error, Warning, Info }

// What a stored change touches, so the editor only redoes what depends on it.
internal enum SettingsChange { Language, Theme, RunAtLogin, StartInTray, AfterCapture, CaptureKeys, ToolKeys, FitToWindow, CheckUpdates, HistoryLimit, Other }

// What the editor lends to the settings window. The defaults make the window usable on its own (tests, tools).
internal sealed class SettingsHost
{
    // Called after a change was applied to the preferences. A sentence in the result means the change could not take effect.
    internal Func<SettingsChange, string?> Apply { get; init; } = _ => null;

    // The global shortcut bindings that another app already holds.
    internal Func<IReadOnlyCollection<string>> UnavailableShortcuts { get; init; } = () => [];

    // True while a shortcut is being recorded: the global shortcuts step aside so pressing one reaches the recorder.
    internal Action<bool> RecordingShortcut { get; init; } = _ => { };

    // Restarts SnipIt (the settings window has closed itself by then).
    internal Action Restart { get; init; } = () => { };

    internal Action<Window> ShowShortcutList { get; init; } = _ => { };
}

// One line of the settings window: label, optional description, the editor, and a message line for errors and warnings.
internal sealed class SettingsRow
{
    internal string Id { get; }
    internal SettingsSection Section { get; }
    internal string Label { get; }
    internal string? Group { get; init; }
    internal Control? Editor { get; }
    internal Func<ShellPlatform, bool> AvailableOn { get; init; } = _ => true;
    internal Border View { get; }
    internal TextBlock DescriptionBlock { get; }
    internal TextBlock MessageBlock { get; }
    // A button under the message, shown with it when the message asks for that.
    internal Button? ActionButton { get; private set; }
    internal SettingsMessageKind MessageKind { get; private set; }
    internal string? Message => MessageKind == SettingsMessageKind.None ? null : MessageBlock.Text;
    internal string? EnglishDescription { get; }

    // Puts the editor back on the stored value without storing anything.
    internal Action? Sync { get; set; }

    internal SettingsRow(string id, SettingsSection section, string label, Control? editor, string? description)
    {
        Id = id;
        Section = section;
        Label = label;
        Editor = editor;
        EnglishDescription = description;
        var title = new TextBlock { Text = UiLanguage.Get(label), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        DescriptionBlock = new TextBlock { Text = description is null ? "" : UiLanguage.Get(description), TextWrapping = TextWrapping.Wrap,
            Classes = { "hint" }, IsVisible = description is not null };
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { title, DescriptionBlock } };
        MessageBlock = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(0, 6, 0, 0) };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 24,
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), Children = { text, MessageBlock } };
        Grid.SetRow(MessageBlock, 1);
        Grid.SetColumnSpan(MessageBlock, 2);
        if (editor is not null)
        {
            editor.VerticalAlignment = VerticalAlignment.Center;
            editor.HorizontalAlignment = HorizontalAlignment.Right;
            AutomationProperties.SetName(editor, UiLanguage.Get(label));
            grid.Children.Add(editor);
            Grid.SetColumn(editor, 1);
        }
        View = new Border { Classes = { "settingsRow" }, Child = grid };
    }

    internal void AddAction(string label, Action click)
    {
        ActionButton = new Button { Content = UiLanguage.Get(label), Classes = { "quick" }, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 8, 0, 0), IsVisible = false };
        ActionButton.Click += (_, _) => click();
        Grid.SetRow(ActionButton, 2);
        Grid.SetColumnSpan(ActionButton, 2);
        ((Grid)View.Child!).Children.Add(ActionButton);
    }

    internal void Show(string text, SettingsMessageKind kind, bool withAction = false)
    {
        if (ActionButton is not null)
            ActionButton.IsVisible = withAction && kind != SettingsMessageKind.None;
        MessageKind = kind;
        MessageBlock.Text = text;
        MessageBlock.IsVisible = kind != SettingsMessageKind.None;
        MessageBlock.Classes.Set("errorText", kind is SettingsMessageKind.Error or SettingsMessageKind.Warning);
        MessageBlock.Classes.Set("hint", kind == SettingsMessageKind.Info);
    }

    internal void Clear()
    {
        if (ActionButton is not null)
            ActionButton.IsVisible = false;
        MessageKind = SettingsMessageKind.None;
        MessageBlock.Text = "";
        MessageBlock.IsVisible = false;
    }

    internal bool Matches(string query)
    {
        bool Has(string? text) => text is not null && text.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        return Has(UiLanguage.Get(Label)) || Has(Label) || Has(DescriptionBlock.Text) || Has(EnglishDescription) || Has(Group) ||
            (Group is not null && Has(UiLanguage.Get(Group)));
    }
}
