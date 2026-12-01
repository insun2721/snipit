using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

internal static class CaptureHistoryTests
{
    private static string Folder => Path.Combine(DesktopPreferences.Storage, "History");

    internal static void Run()
    {
        Check.That(CaptureHistory.List().Length == 0, "History: empty before the first capture");

        var first = CaptureHistory.Add([1, 2, 3]);
        Check.That(File.Exists(first.Path) && Path.GetFullPath(first.Path).StartsWith(Folder, StringComparison.Ordinal)
            && first.Path.EndsWith(".png", StringComparison.Ordinal), "History: Add writes a png into the isolated folder");
        Check.That(File.ReadAllBytes(first.Path).SequenceEqual(new byte[] { 1, 2, 3 }), "History: Add stores the bytes");

        Thread.Sleep(50);
        var second = CaptureHistory.Add([4, 5]);
        var list = CaptureHistory.List();
        Check.That(list.Length == 2 && list.Select(entry => entry.Path).Distinct().Count() == 2, "History: List returns every entry");
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            Check.That(list[0].Path == second.Path && list[1].Path == first.Path, "History: newest entry comes first");

        File.WriteAllText(Path.Combine(Folder, "notes.txt"), "ignored");
        Check.That(CaptureHistory.List().Length == 2, "History: non-png files are ignored");

        CaptureHistory.Replace(first, [9, 9, 9, 9]);
        Check.That(File.ReadAllBytes(first.Path).SequenceEqual(new byte[] { 9, 9, 9, 9 }) && CaptureHistory.List().Length == 2,
            "History: Replace overwrites the entry in place");
        Check.That(!Directory.EnumerateFiles(Folder, "*.tmp").Any(), "History: no temporary files are left behind");

        var missing = new CaptureHistory.Entry(Path.Combine(Folder, "missing.png"), DateTime.UtcNow);
        CaptureHistory.Replace(missing, [1]);
        Check.That(!File.Exists(missing.Path), "History: Replace does not resurrect a deleted entry");

        CaptureHistory.Delete(first);
        Check.That(CaptureHistory.List().Length == 1 && !File.Exists(first.Path), "History: Delete removes the entry");
        CaptureHistory.Delete(first);
        Check.That(CaptureHistory.List().Length == 1 && !File.Exists(first.Path),
            "History: deleting an already removed entry does not throw or change the list");
    }
}
