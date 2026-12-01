using System.Text.RegularExpressions;
using Avalonia;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// The drag itself needs a real pointer and a target app; what can be checked is the threshold and the temporary files.
internal static class DragExportTests
{
    internal static void Run()
    {
        Threshold();
        Files();
        CleanupOnLifecycle();
    }

    private static void Threshold()
    {
        var start = new Point(100, 100);
        Check.That(!DragExport.ExceedsThreshold(start, start), "Drag threshold: no movement is a click");
        Check.That(!DragExport.ExceedsThreshold(start, new Point(103, 103)), "Drag threshold: a small wobble is still a click");
        Check.That(!DragExport.ExceedsThreshold(start, new Point(105.9, 100)), "Drag threshold: just under the limit is a click");
        Check.That(DragExport.ExceedsThreshold(start, new Point(106, 100)), "Drag threshold: 6 DIPs sideways starts a drag");
        Check.That(DragExport.ExceedsThreshold(start, new Point(100, 94)), "Drag threshold: upward counts too");
        Check.That(DragExport.ExceedsThreshold(start, new Point(104.5, 104.5)), "Drag threshold: the distance is diagonal, not per axis");
    }

    private static string Isolated()
    {
        var folder = Path.Combine(Path.GetTempPath(), "snipit-drag-" + Guid.NewGuid().ToString("N"), "SnipIt", "drag");
        DragExport.Folder = folder;
        return folder;
    }

    private static void Files()
    {
        var previous = DragExport.Folder;
        Check.That(DragExport.DefaultFolder(null).EndsWith(Path.Combine("SnipIt", "drag")) && DragExport.DefaultFolder(" ").StartsWith(Path.GetTempPath()),
            "Drag files: without a profile folder the drag files go to an app-specific subfolder of the temp folder");
        Check.Equal(Path.Combine(Path.GetFullPath(DesktopPreferences.Storage), "drag"), DragExport.DefaultFolder(DesktopPreferences.Storage),
            "Drag files: with SNIPIT_DATA_DIRECTORY the drag files go below that folder");
        Check.Equal(Path.Combine(Path.GetFullPath(DesktopPreferences.Storage), "drag"), previous,
            "Drag files: the tests run with their own drag folder, never the installed app's one in the system temp folder");
        var folder = Isolated();
        try
        {
            var png = TestImages.Png(30, 20, SKColors.Teal);
            var now = new DateTime(2026, 12, 1, 9, 5, 7);
            var first = DragExport.CreateFile(png, now);
            Check.Equal("SnipIt_2026-12-01_090507.png", Path.GetFileName(first), "Drag files: SnipIt_yyyy-MM-dd_HHmmss.png");
            Check.That(Path.GetDirectoryName(first) == folder && File.ReadAllBytes(first).SequenceEqual(png), "Drag files: created in the folder with the image bytes");
            Check.That(Regex.IsMatch(Path.GetFileName(DragExport.CreateFile(png, DateTime.Now)), @"^SnipIt_\d{4}-\d{2}-\d{2}_\d{6}(_\d+)?\.png$"),
                "Drag files: the name pattern holds for the current time");
            var second = DragExport.CreateFile(png, now);
            Check.Equal("SnipIt_2026-12-01_090507_2.png", Path.GetFileName(second), "Drag files: a second capture in the same second gets _2");
            Check.Equal("SnipIt_2026-12-01_090507_3.png", Path.GetFileName(DragExport.CreateFile(png, now)), "Drag files: and _3");

            var old = Path.Combine(folder, "SnipIt_2020-01-01_000000.png");
            File.WriteAllBytes(old, png);
            File.SetLastWriteTime(old, DateTime.Now.AddDays(-2));
            var recent = Path.Combine(folder, "SnipIt_recent.png");
            File.WriteAllBytes(recent, png);
            File.SetLastWriteTime(recent, DateTime.Now.AddHours(-23));
            var foreign = Path.Combine(folder, "notes.txt");
            File.WriteAllText(foreign, "keep");
            File.SetLastWriteTime(foreign, DateTime.Now.AddDays(-5));
            DragExport.Cleanup(DateTime.Now);
            Check.That(!File.Exists(old) && File.Exists(recent) && File.Exists(first) && File.Exists(foreign),
                "Drag cleanup: files older than a day go, newer ones and other files stay");
            DragExport.Cleanup(DateTime.Now.AddDays(3));
            Check.That(!File.Exists(recent) && !File.Exists(first) && !File.Exists(second) && File.Exists(foreign),
                "Drag cleanup: later on, files of earlier days go, nothing else");

            Directory.Delete(folder, recursive: true);
            DragExport.Cleanup(DateTime.Now);
            Check.That(true, "Drag cleanup: a missing folder is fine");

            using var held = new FileStream(Path.Combine(Directory.CreateDirectory(folder).FullName, "SnipIt_held.png"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            File.SetLastWriteTime(held.Name, DateTime.Now.AddDays(-3));
            DragExport.Cleanup(DateTime.Now);
            Check.That(File.Exists(held.Name), "Drag cleanup: a file another app still holds is left alone without an error");
        }
        finally
        {
            DragExport.Folder = previous;
            Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(folder))!, recursive: true);
        }
    }

    // Starting the editor removes files left from earlier days; closing it removes all.
    private static void CleanupOnLifecycle()
    {
        var previous = DragExport.Folder;
        var folder = Isolated();
        try
        {
            Directory.CreateDirectory(folder);
            var stale = Path.Combine(folder, "SnipIt_2020-01-01_000000.png");
            var fresh = Path.Combine(folder, "SnipIt_fresh.png");
            File.WriteAllText(stale, "x");
            File.WriteAllText(fresh, "x");
            File.SetLastWriteTime(stale, DateTime.Now.AddDays(-3));
            using (var shell = new ShellTests.Shell())
            {
                Check.That(ShellTests.WaitUntil(() => !File.Exists(stale)) && File.Exists(fresh),
                    "Drag cleanup: opening the editor removes old drag files and keeps recent ones");
            }
            Check.That(File.Exists(fresh), "Drag cleanup: closing the editor leaves recent drag files, a target may still be reading one");
        }
        finally
        {
            DragExport.Folder = previous;
            Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(folder))!, recursive: true);
        }
    }
}
