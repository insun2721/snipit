using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Settings added for the capture flow: AfterCapture and FileNameTemplate, and the move away from SilentCapture.
internal static class CaptureSettingsTests
{
    private static string SettingsFile => Path.Combine(DesktopPreferences.Storage, "settings.json");

    internal static void Run()
    {
        Defaults();
        Migration();
        InvalidValues();
        RoundTrip();
        SettingsWindowFields();
        TrayMapping();
        File.Delete(SettingsFile);
    }

    private static DesktopPreferences Load(string json)
    {
        Directory.CreateDirectory(DesktopPreferences.Storage);
        File.WriteAllText(SettingsFile, json);
        return DesktopPreferences.Load();
    }

    private static void Defaults()
    {
        File.Delete(SettingsFile);
        var fresh = DesktopPreferences.Load();
        Check.That(fresh.AfterCapture == AfterCaptureAction.QuickCard && fresh.FileNameTemplate == "SnipIt_{yyyy-MM-dd_HHmmss}",
            "Capture settings: the quick card and the default pattern without a settings file");
        Check.That((int)AfterCaptureAction.QuickCard == 0, "Capture settings: the quick card is the zero value, so a missing key means the quick card");
        var old = Load("""{"CheckUpdates":false,"OverlayShade":50}""");
        Check.That(old.AfterCapture == AfterCaptureAction.QuickCard && old.FileNameTemplate == FileNameTemplate.Default && old.OverlayShade == 50,
            "Capture settings: a file from before the new keys gets the defaults and keeps its other values");
    }

    private static void Migration()
    {
        var silent = Load("""{"SilentCapture":true}""");
        Check.That(silent.AfterCapture == AfterCaptureAction.QuickCard && silent.CopyOnCapture,
            "Migration: silent capture becomes the quick card");
        var silentNoCopy = Load("""{"SilentCapture":true,"CopyOnCapture":false}""");
        Check.That(silentNoCopy.AfterCapture == AfterCaptureAction.QuickCard && silentNoCopy.CopyOnCapture,
            "Migration: silent capture always copied, so copying stays on for it");
        var normal = Load("""{"SilentCapture":false,"CopyOnCapture":false}""");
        Check.That(normal.AfterCapture == AfterCaptureAction.QuickCard && !normal.CopyOnCapture,
            "Migration: a user without silent capture also gets the new default, and the copy setting is respected");
        var chosen = Load("""{"SilentCapture":true,"AfterCapture":1,"CopyOnCapture":false}""");
        Check.That(chosen.AfterCapture == AfterCaptureAction.OpenEditor && !chosen.CopyOnCapture,
            "Migration: an AfterCapture value in the file wins over the old flag and changes nothing else");
        Check.Equal(AfterCaptureAction.CopyOnly, Load("""{"AfterCapture":2}""").AfterCapture, "Capture settings: copy only is read");
        Check.Equal(AfterCaptureAction.OpenEditor, Load("""{"AfterCapture":1}""").AfterCapture, "Capture settings: open editor is read");
        Check.Equal(AfterCaptureAction.QuickCard, Load("""{"AfterCapture":0}""").AfterCapture, "Capture settings: quick card is read");
        Check.That(!Load("""[1,2]""").SilentCapture, "Migration: a settings file that is not an object loads as defaults");
    }

    private static void InvalidValues()
    {
        Check.Equal(AfterCaptureAction.QuickCard, Load("""{"AfterCapture":9}""").AfterCapture, "Capture settings: an unknown action means the quick card");
        Check.Equal(AfterCaptureAction.QuickCard, Load("""{"AfterCapture":-1}""").AfterCapture, "Capture settings: a negative action means the quick card");
        Check.Equal(FileNameTemplate.Default, Load("""{"FileNameTemplate":"a:b"}""").FileNameTemplate, "Capture settings: an unusable pattern loads as the default");
        Check.Equal(FileNameTemplate.Default, Load("""{"FileNameTemplate":null}""").FileNameTemplate, "Capture settings: a null pattern loads as the default");
        Check.Equal(FileNameTemplate.Default, Load("""{"FileNameTemplate":""}""").FileNameTemplate, "Capture settings: an empty pattern loads as the default");
        Check.Equal("Shot_{yyyy}", Load("""{"FileNameTemplate":"Shot_{yyyy}"}""").FileNameTemplate, "Capture settings: a valid pattern is kept");
    }

    private static void RoundTrip()
    {
        var saved = new DesktopPreferences { AfterCapture = AfterCaptureAction.CopyOnly, FileNameTemplate = "Grab_{yyyyMMdd}" };
        saved.Save();
        var loaded = DesktopPreferences.Load();
        Check.That(loaded.AfterCapture == AfterCaptureAction.CopyOnly && loaded.FileNameTemplate == "Grab_{yyyyMMdd}",
            "Capture settings: both values survive saving and loading");
        saved.AfterCapture = AfterCaptureAction.QuickCard;
        saved.Save();
        Check.Equal(AfterCaptureAction.QuickCard, DesktopPreferences.Load().AfterCapture, "Capture settings: an explicit quick card stays when saved");
    }

    private static void SettingsWindowFields()
    {
        var preferences = new DesktopPreferences { AfterCapture = AfterCaptureAction.CopyOnly, FileNameTemplate = "Grab_{yyyyMMdd}" };
        var window = new SettingsWindow(preferences);
        Check.That(window.AfterCaptureBox.SelectedIndex == 2 && window.FileNameBox.Text == "Grab_{yyyyMMdd}", "Settings: the boxes show the stored values");
        Check.That(window.FileNameNote.Text!.StartsWith("Example: Grab_") && window.Row("fileName").MessageKind == SettingsMessageKind.None,
            "Settings: a valid pattern shows an example file name");

        window.FileNameBox.Text = "a:b";
        Check.That(window.Row("fileName").MessageKind == SettingsMessageKind.Error && window.Row("fileName").Message!.StartsWith("This pattern cannot be used") &&
            preferences.FileNameTemplate == "Grab_{yyyyMMdd}", "Settings: an unusable pattern shows the validation message under the row and is not stored");
        window.AfterCaptureBox.SelectedIndex = 1;
        Check.That(preferences.AfterCapture == AfterCaptureAction.OpenEditor && !preferences.SilentCapture &&
            DesktopPreferences.Load().AfterCapture == AfterCaptureAction.OpenEditor && DesktopPreferences.Load().FileNameTemplate == "Grab_{yyyyMMdd}",
            "Settings: the action is stored at once, and the refused pattern leaves the stored one alone");
        window.FileNameBox.Text = "";
        Check.That(preferences.FileNameTemplate == FileNameTemplate.Default && window.Row("fileName").MessageKind == SettingsMessageKind.None,
            "Settings: an empty pattern means the default one");

        window = new SettingsWindow(preferences);
        window.FileNameBox.Text = "Mine_{HHmm}";
        window.AfterCaptureBox.SelectedIndex = 0;
        Check.That(preferences.FileNameTemplate == "Mine_{HHmm}" && preferences.AfterCapture == AfterCaptureAction.QuickCard && preferences.SilentCapture &&
            DesktopPreferences.Load().FileNameTemplate == "Mine_{HHmm}", "Settings: a valid pattern and the quick card are stored");
        window.Close();

        UiLanguage.Korean = true;
        try
        {
            window = new SettingsWindow(preferences);
            Check.That(window.AfterCaptureBox.ItemsSource!.Cast<string>().SequenceEqual(["퀵 카드 표시", "편집기 열기", "복사만 하기"]),
                "Settings: the after-capture choices are translated");
            window.Close();
        }
        finally
        {
            UiLanguage.Korean = false;
        }
    }

    private static void TrayMapping()
    {
        using var shell = new ShellTests.Shell(json: """{"CheckUpdates":false,"AfterCapture":2}""");
        var window = shell.Window;
        var changes = 0;
        window.SilentCaptureChanged += () => changes++;
        Check.That(window.SilentCapture, "Tray: copy only counts as silent capture");
        window.SetSilentCapture(false);
        Check.That(!window.SilentCapture && window.Preferences.AfterCapture == AfterCaptureAction.OpenEditor && !DesktopPreferences.Load().SilentCapture,
            "Tray: turning silent capture off opens the editor after a capture, and is saved");
        window.SetSilentCapture(true);
        Check.That(window.SilentCapture && window.Preferences.AfterCapture == AfterCaptureAction.CopyOnly && DesktopPreferences.Load().AfterCapture == AfterCaptureAction.CopyOnly,
            "Tray: turning it on again returns to the earlier silent choice");
        Check.Equal(2, changes, "Tray: every change notifies the tray item");
        Check.That(window.ToastArea.Toasts.Count == 2 && window.ToastArea.Toasts[1].Message == "Silent capture enabled." && window.ToastArea.Toasts[1].Kind == ToastKind.Info,
            "Tray: each change is confirmed in an info toast");

        using var other = new ShellTests.Shell(json: """{"CheckUpdates":false,"AfterCapture":1}""");
        other.Window.SetSilentCapture(true);
        Check.That(other.Window.Preferences.AfterCapture == AfterCaptureAction.QuickCard, "Tray: from the editor setting, silent capture means the quick card");
    }
}
