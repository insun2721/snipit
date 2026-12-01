using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

internal static class FileNameTemplateTests
{
    private static readonly DateTime Moment = new(2026, 12, 1, 10, 30, 5);

    internal static void Run()
    {
        Rendering();
        Invalid();
        Saving();
        Messages();
    }

    private static void Rendering()
    {
        Check.Equal("SnipIt_{yyyy-MM-dd_HHmmss}", FileNameTemplate.Default, "File name: the default pattern");
        Check.Equal("SnipIt_2026-12-01_103005", FileNameTemplate.Render(FileNameTemplate.Default, Moment), "File name: the default pattern renders the date and time");
        Check.Equal("SnipIt_2026-12-01_103005", FileNameTemplate.Render(null, Moment), "File name: a missing pattern renders the default");
        Check.Equal("Shot-20261201", FileNameTemplate.Render("Shot-{yyyyMMdd}", Moment), "File name: a user format");
        Check.Equal("10h30-Shot", FileNameTemplate.Render("{HH}h{mm}-Shot", Moment), "File name: several parts and literal text");
        Check.Equal("capture", FileNameTemplate.Render("capture", Moment), "File name: a pattern without a date part is allowed");
        Check.Equal("Shot 2026", FileNameTemplate.Render("  Shot {yyyy}  ", Moment), "File name: surrounding spaces are trimmed");
        Check.Equal("Report 12월", FileNameTemplate.Render("Report {MM}월", Moment), "File name: non-ASCII text is kept");
        Check.Equal("SnipIt_{yyyy-MM-dd_HHmmss}", FileNameTemplate.Normalize(null), "File name: Normalize turns null into the default");
        Check.Equal("Shot_{yyyy}", FileNameTemplate.Normalize(" Shot_{yyyy} "), "File name: Normalize keeps a valid pattern, trimmed");
    }

    private static void Invalid()
    {
        var invalid = new[]
        {
            "", "   ", "{", "}", "{}", "{yyyy", "yyyy}", "{{yyyy}}", "a:b", "a/b", "a\\b", "x*y", "q?", "\"quoted\"", "<a>", "a|b",
            "{yyyy-MM-dd HH:mm}", "{d}", "{%}", "name.", "CON", "nul", "Com1.v2", new string('a', 130), "tab\there"
        };
        foreach (var pattern in invalid)
        {
            Check.That(!FileNameTemplate.IsValid(pattern), $"File name: '{pattern.Replace("\t", "\\t")[..Math.Min(20, pattern.Length)]}' is not a usable pattern");
            Check.Equal("SnipIt_2026-12-01_103005", FileNameTemplate.Render(pattern, Moment), "File name: an unusable pattern renders the default");
            Check.Equal(FileNameTemplate.Default, FileNameTemplate.Normalize(pattern), "File name: Normalize replaces an unusable pattern with the default");
        }
        Check.That(FileNameTemplate.IsValid("console_{yyyy}") && FileNameTemplate.IsValid("a.b_{yyyy}") && FileNameTemplate.IsValid("{yyyy}"),
            "File name: names that merely start with a reserved word or contain dots are fine");
    }

    private static string TempFolder() => Path.Combine(Path.GetTempPath(), "snipit-save-" + Guid.NewGuid().ToString("N"));

    private static void Saving()
    {
        var png = TestImages.Png(40, 30, SKColors.Orange);
        var folder = Path.Combine(TempFolder(), "nested", "deeper");
        var preferences = new DesktopPreferences { SaveDirectory = folder, FileNameTemplate = "Shot_{yyyyMMdd}" };
        try
        {
            var first = InstantSave.Save(png, preferences, Moment);
            var second = InstantSave.Save(png, preferences, Moment);
            var third = InstantSave.Save(png, preferences, Moment);
            Check.Equal("Shot_20261201.png", Path.GetFileName(first), "Instant save: the first file takes the plain name");
            Check.Equal("Shot_20261201_2.png", Path.GetFileName(second), "Instant save: a taken name gets _2");
            Check.Equal("Shot_20261201_3.png", Path.GetFileName(third), "Instant save: and then _3");
            Check.That(Path.GetDirectoryName(first) == folder && File.ReadAllBytes(first).SequenceEqual(png),
                "Instant save: a missing folder is created and the file holds the image");
            File.Delete(second);
            Check.Equal("Shot_20261201_2.png", Path.GetFileName(InstantSave.Save(png, preferences, Moment)), "Instant save: a freed number is reused");

            preferences.SaveFormat = "jpg";
            var jpg = InstantSave.Save(png, preferences, Moment);
            var header = File.ReadAllBytes(jpg);
            Check.That(jpg.EndsWith("Shot_20261201.jpg") && header[0] == 0xFF && header[1] == 0xD8, "Instant save: the chosen format sets the extension and the encoding");
            preferences.SaveFormat = "nonsense";
            preferences.FileNameTemplate = "Fallback";
            Check.Equal("Fallback.png", Path.GetFileName(InstantSave.Save(png, preferences, Moment)), "Instant save: an unknown format falls back to png");
            preferences.FileNameTemplate = "Shot_{yyyyMMdd}";

            preferences.FileNameTemplate = "a:b";
            Check.Equal("SnipIt_2026-12-01_103005.png", Path.GetFileName(InstantSave.Save(png, preferences, Moment)),
                "Instant save: an unusable pattern in the settings saves under the default name");

            var blocker = Path.Combine(folder, "blocker");
            File.WriteAllText(blocker, "x");
            preferences.SaveDirectory = blocker;
            Check.Throws<IOException>(() => InstantSave.Save(png, preferences, Moment), "Instant save: a folder that is a file fails with an IOException");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(folder))!, recursive: true);
        }
        Check.Equal(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), InstantSave.FolderFor(new DesktopPreferences { SaveDirectory = " " }),
            "Instant save: without a save folder the pictures folder is used");
        Check.Equal("png", InstantSave.FormatFor(new DesktopPreferences { SaveFormat = "webp" }), "Instant save: unknown formats mean png");
    }

    private static void Messages()
    {
        const string folder = @"D:\Shots";
        Check.That(ErrorText.Save(new UnauthorizedAccessException("Access to the path 'D:\\Shots' is denied."), folder) == "SnipIt has no permission to save in D:\\Shots.",
            "Save error: no permission names the folder and not the exception text");
        Check.That(ErrorText.Save(new DirectoryNotFoundException("Could not find a part of the path"), folder).StartsWith("The save folder is not available"),
            "Save error: a missing folder");
        Check.That(ErrorText.Save(new IOException("There is not enough space on the disk.", 112), folder).StartsWith("The disk is full"),
            "Save error: a full disk (Windows code)");
        Check.That(ErrorText.Save(new IOException("raw text xyz"), folder) == "Could not save the file in D:\\Shots.", "Save error: other IO problems hide the raw message");
        Check.That(!ErrorText.Save(new InvalidOperationException("raw text xyz"), folder).Contains("xyz"), "Save error: unknown errors never show raw text");
        Check.Equal("Could not open this image.", ErrorText.General(new InvalidDataException("Could not open this image.")), "Error text: the app's own sentences are kept");
        Check.That(!ErrorText.General(new InvalidOperationException("Could not recognize text. stderr: segfault")).Contains("segfault"),
            "Error text: messages that may carry tool output are replaced");
        Check.Equal("The clipboard is not available right now.", ErrorText.General(new InvalidOperationException("Clipboard unavailable.")), "Error text: clipboard");
        Check.That(ErrorText.General(new HttpRequestException("socket closed")).StartsWith("Could not reach the server"), "Error text: network");
        Check.That(ErrorText.General(new NullReferenceException()) == "Something went wrong. Please try again.", "Error text: unknown exceptions are generic");
        UiLanguage.Korean = true;
        try
        {
            Check.That(ErrorText.Save(new UnauthorizedAccessException(), folder) == @"D:\Shots에 저장할 권한이 없습니다.", "Save error: translated into Korean");
            Check.Equal("이미지를 열 수 없습니다.", ErrorText.General(new InvalidDataException("Could not open this image.")), "Error text: translated into Korean");
        }
        finally
        {
            UiLanguage.Korean = false;
        }
    }
}
