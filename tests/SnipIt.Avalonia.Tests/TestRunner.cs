using Avalonia;
using Avalonia.Headless;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Data isolation must be set before any SnipIt.Desktop type reads DesktopPreferences.Storage (static, cached once).
internal static class TestRunner
{
    private static readonly List<(string Name, Action Body)> suites =
    [
        ("EditorDocument", EditorDocumentTests.Run),
        ("EditHistory", EditHistoryTests.Run),
        ("PreviewBitmap", PreviewBitmapTests.Run),
        ("Annotation", AnnotationTests.Run),
        ("StepMarker", StepMarkerTests.Run),
        ("HitTest", HitTestTests.Run),
        ("Selection", SelectionTests.Run),
        ("SelectionDrag", SelectionDragTests.Run),
        ("CaptureHistory", CaptureHistoryTests.Run),
        ("DesktopPreferences", DesktopPreferencesTests.Run),
        ("WindowPlacement", WindowPlacementTests.Run),
        ("Theme", ThemeTests.Run),
        ("ToolStyle", ToolStyleTests.Run),
        ("AutoCopy", AutoCopyTests.Run),
        ("Filmstrip", FilmstripTests.Run),
        ("Shell", ShellTests.Run),
        ("Beautify", BeautifyTests.Run),
        ("CaptureFlow", CaptureFlowTests.Run),
        ("Settings", SettingsTests.Run),
        ("Restart", RestartTests.Run),
        ("HistoryEdit", HistoryEditTests.Run),
        ("RegionOverlay", RegionOverlayTests.Run),
        ("Gif", GifTests.Run),
        ("ShellScreenshots", ShellScreenshots.Run),
        ("HardcodedColors", HardcodedColorTests.Run),
        ("Translations", TranslationTests.Run),
    ];

    [STAThread]
    private static int Main()
    {
        var dataDirectory = Path.Combine(Path.GetTempPath(), "snipit-avalonia-tests-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("SNIPIT_DATA_DIRECTORY", dataDirectory);
        try
        {
            AppBuilder.Configure<TestApp>().UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .SetupWithoutStarting();

            Check.That(DesktopPreferences.Storage == Path.GetFullPath(dataDirectory), "Test data directory is isolated");
            Check.That(DragExport.Folder.StartsWith(Path.GetFullPath(dataDirectory)), "Test drag folder is isolated (not the installed app's temp folder)");

            foreach (var (name, body) in suites)
            {
                Console.WriteLine("== " + name);
                body();
            }
            Console.WriteLine($"All {Check.Passed} Avalonia checks passed.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("FAIL " + exception);
            return 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(dataDirectory))
                    Directory.Delete(dataDirectory, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
