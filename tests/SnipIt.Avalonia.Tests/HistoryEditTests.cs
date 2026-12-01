using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SkiaSharp;
using SnipIt.Desktop;
using DrawingPointF = System.Drawing.PointF;
using DrawingRectangle = System.Drawing.Rectangle;

namespace SnipIt.Avalonia.Tests;

// 5-A: a history entry keeps the untouched image and its annotations (.orig.png + .snip.json next to the flat png) so it can be
// edited again, the history keeps a limited number of captures, and the carried-over review items of step 4.
internal static class HistoryEditTests
{
    private static string Folder => Path.Combine(DesktopPreferences.Storage, "History");

    internal static void Run()
    {
        var limit = CaptureHistory.Limit;
        var open = CaptureHistory.OpenPath;
        try
        {
            Sidecar();
            RoundTrip();
            Unedited();
            Fallbacks();
            ReplaceAndDelete();
            Retention();
            LockedFile();
            Leftovers();
            Safety();
            BackgroundTrim();
            ReplaceAgainstTrim();
            LimitRow();
            Editor();
            EditorSaves();
            EditorKeepsLater();
            StartupTrim();
            Preferences();
            CommonShortcuts();
            FolderChecks();
        }
        finally
        {
            CaptureHistory.Limit = limit;
            CaptureHistory.OpenPath = open;
            Reset();
            File.Delete(ShellTests.SettingsFile);
        }
    }

    private static void Reset()
    {
        CaptureHistory.BeforeTrim = null;
        CaptureHistory.Pending.Wait();
        if (Directory.Exists(Folder))
            Directory.Delete(Folder, recursive: true);
        Directory.CreateDirectory(Folder);
        CaptureHistory.Limit = CaptureHistory.DefaultLimit;
        CaptureHistory.OpenPath = null;
        CaptureHistory.LoadingPath = null;
    }

    private static DrawingPointF P(float x, float y) => new(x, y);

    private static byte[] Picture(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { IsAntialias = true })
        {
            canvas.Clear(new SKColor(230, 235, 240));
            for (var index = 0; index < 12; index++)
            {
                paint.Color = new SKColor((byte)(index * 20), (byte)(255 - index * 15), (byte)(60 + index * 10));
                canvas.DrawRect(index * width / 12f, (index % 4) * height / 5f, width / 12f, height / 2f, paint);
            }
            canvas.Flush();
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static EditorDocument Annotated()
    {
        var document = EditorDocument.Open(Picture(300, 200));
        document.Add(Annotation.Create(EditorTool.Arrow, [P(10, 10), P(120, 60)], Colors.Red, 4, false)!);
        document.Add(Annotation.Create(EditorTool.Rectangle, [P(30, 80), P(110, 150)], Colors.Blue, 6, false)!);
        document.Add(Annotation.Create(EditorTool.Ellipse, [P(150, 20), P(250, 90)], Color.FromArgb(200, 10, 200, 30), 3, false)!);
        document.Add(Annotation.Create(EditorTool.Line, [P(5, 190), P(295, 120)], Colors.Black, 2, false)!);
        document.Add(Annotation.Create(EditorTool.Pencil, [P(20, 30), P(40.5f, 60.25f), P(60, 40), P(80, 70)], Colors.Orange, 5, false)!);
        document.Add(Annotation.Create(EditorTool.Highlight, [P(10, 100), P(200, 104)], Colors.Yellow, 4, true)!);
        document.Add(new Annotation([P(140, 120)], Colors.Purple, StrokeWidth: 24, Effect: EditorTool.Text, Text: "Hello 한글 \"quoted\"",
            FontFamily: "Arial", Bold: true, Italic: true));
        document.Add(new Annotation([P(140, 160)], Colors.Teal, StrokeWidth: 20, Effect: EditorTool.Text, Text: "Plain"));
        document.Add(Annotation.CreateStep(P(200, 150), Colors.Green, 6, 7));
        document.Add(Annotation.Create(EditorTool.Mosaic, [P(60, 20), P(140, 70)], Colors.White, 4, false)!);
        document.Add(Annotation.Create(EditorTool.Blur, [P(160, 100), P(230, 170)], Colors.White, 4, false)!);
        document.Crop(new DrawingRectangle(20, 10, 240, 170));
        return document;
    }

    private static bool SameMark(Annotation a, Annotation b) =>
        a.Points.SequenceEqual(b.Points) && a.Color == b.Color && a.Closed == b.Closed && a.StrokeWidth == b.StrokeWidth &&
        a.Effect == b.Effect && a.Text == b.Text && a.FontFamily == b.FontFamily && a.Bold == b.Bold && a.Italic == b.Italic &&
        a.Highlighter == b.Highlighter;

    private static bool SameMarks(IReadOnlyList<Annotation> a, IReadOnlyList<Annotation> b) =>
        a.Count == b.Count && a.Zip(b).All(pair => SameMark(pair.First, pair.Second));

    private static int LogCount(string context)
    {
        var text = File.Exists(ErrorLog.FilePath) ? File.ReadAllText(ErrorLog.FilePath) : "";
        return text.Split("[" + context + "]").Length - 1;
    }

    private static CaptureHistory.Entry SaveEdited(EditorDocument document, byte[]? initial = null)
    {
        var entry = CaptureHistory.Add(initial ?? Picture(300, 200));
        CaptureHistory.Replace(entry, document.Export(document.Region), document.Edits, document.ExportOriginal());
        return entry;
    }

    private static void Sidecar()
    {
        Reset();
        using var document = Annotated();
        var json = HistorySidecar.Serialize(document.Edits, "x.orig.png");
        var parsed = HistorySidecar.Parse(json);
        Check.That(parsed.Skipped == 0 && parsed.Original == "x.orig.png" && parsed.Edits.Width == 300 && parsed.Edits.Height == 200 &&
            parsed.Edits.Region == document.Region && SameMarks(parsed.Edits.Marks, document.Marks),
            "Sidecar: every annotation field, the crop and the image size survive a round trip");
        Check.Equal(11, parsed.Edits.Marks.Count, "Sidecar: all eleven annotations are restored");
        var text = System.Text.Encoding.UTF8.GetString(json);
        Check.That(text.Contains("\"version\":1") && text.Contains("\"original\":\"x.orig.png\"") && text.Contains("\"marks\":[") && text.Contains("\"region\":{"),
            "Sidecar: version 1 names the original image and lists region and marks");

        var unknown = HistorySidecar.Parse(System.Text.Encoding.UTF8.GetBytes(text.Replace("\"effect\":\"Blur\"", "\"effect\":\"Hologram\"")));
        Check.That(unknown.Skipped == 1 && unknown.Edits.Marks.Count == 10 && unknown.Edits.Marks.All(mark => mark.Effect != EditorTool.Blur),
            "Sidecar: an annotation with an unknown effect is left out, the others stay");
        var notEffect = HistorySidecar.Parse(System.Text.Encoding.UTF8.GetBytes(text.Replace("\"effect\":\"Mosaic\"", "\"effect\":\"Crop\"")));
        Check.That(notEffect.Skipped == 1, "Sidecar: a tool name that is no effect counts as unknown too");

        foreach (var (damaged, name) in new (string, string)[]
        {
            (text.Replace("\"version\":1", "\"version\":2"), "another version"),
            ("{not json", "text that is not json"),
            ("null", "an empty document"),
            (text.Replace("\"original\":\"x.orig.png\"", "\"original\":\"..\\\\x.orig.png\""), "an original outside the folder"),
            (text.Replace("\"original\":\"x.orig.png\"", "\"original\":\"\""), "no original"),
            (text.Replace("\"width\":300", "\"width\":0"), "no width"),
            ("""{"version":1,"original":"a.orig.png","width":10,"height":10}""", "no marks")
        })
            Check.Throws<InvalidDataException>(() => HistorySidecar.Parse(System.Text.Encoding.UTF8.GetBytes(damaged)), $"Sidecar: {name} is refused");
    }

    private static void RoundTrip()
    {
        Reset();
        using var document = Annotated();
        var entry = SaveEdited(document);
        var stem = entry.Path[..^4];
        Check.That(File.Exists(entry.Path) && File.Exists(stem + ".snip.json") && File.Exists(stem + ".orig.png"),
            "History edits: an edited entry has its png, a .snip.json and a .orig.png");

        using (var flat = TestImages.Decode(File.ReadAllBytes(entry.Path)))
            Check.That(flat.Width == 240 && flat.Height == 170, "History edits: the png is the flat, cropped result");
        using (var original = TestImages.Decode(File.ReadAllBytes(stem + ".orig.png")))
            Check.That(original.Width == 300 && original.Height == 200, "History edits: the .orig.png is the whole untouched image");

        var content = CaptureHistory.Read(entry);
        Check.That(content.Edits is not null && content.Flat.SequenceEqual(File.ReadAllBytes(entry.Path)), "History edits: reading an entry gives its edits");
        using var reopened = EditorDocument.Open(content.Image, content.Edits!);
        Check.That(SameMarks(reopened.Marks, document.Marks) && reopened.Region == document.Region,
            "History edits: annotations and crop come back as they were");
        Check.That(!reopened.CanUndo && !reopened.CanRedo, "History edits: the undo history starts empty");
        Check.That(reopened.Export(reopened.Region).SequenceEqual(document.Export(document.Region)), "History edits: the reopened document exports the same pixels");
        Check.That(reopened.Export(new DrawingRectangle(0, 0, 300, 200)).SequenceEqual(document.Export(new DrawingRectangle(0, 0, 300, 200))),
            "History edits: also outside the crop, so the crop can still be widened");

        reopened.Replace(0, reopened.Marks[0] with { Color = Colors.Lime });
        Check.That(reopened.CanUndo && reopened.Undo() && SameMark(reopened.Marks[0], document.Marks[0]), "History edits: a restored annotation can be changed and undone");
        reopened.RemoveAt(2);
        Check.That(reopened.Marks.Count == 10, "History edits: and deleted");

        Check.That(CaptureHistory.List().Length == 1 && CaptureHistory.List()[0].Path == entry.Path,
            "History edits: the list shows the png only, not the .snip.json or the .orig.png");
        Check.That(!Directory.EnumerateFiles(Folder, "*.tmp").Any(), "History edits: no temporary files are left behind");

        Check.Throws<InvalidDataException>(() => EditorDocument.Open(Picture(100, 100), content.Edits!), "History edits: edits of another image size are refused");
        var outside = content.Edits! with { Region = new DrawingRectangle(250, 150, 100, 100) };
        Check.Throws<InvalidDataException>(() => EditorDocument.Open(content.Image, outside), "History edits: a crop outside the image is refused");
    }

    private static void Unedited()
    {
        Reset();
        using var plain = EditorDocument.Open(Picture(120, 80));
        Check.That(plain.IsUnedited, "History edits: a new document counts as unedited");
        var entry = CaptureHistory.Add(Picture(120, 80));
        CaptureHistory.Replace(entry, plain.Export(plain.Region), plain.IsUnedited ? null : plain.Edits, null);
        Check.That(Directory.GetFiles(Folder).Length == 1, "History edits: with no annotation and no crop no sidecar or original is written");
        var content = CaptureHistory.Read(entry);
        Check.That(content.Edits is null && content.Image.SequenceEqual(content.Flat), "History edits: such an entry opens as its png");

        plain.Add(Annotation.Create(EditorTool.Line, [P(1, 1), P(50, 50)], Colors.Red, 3, false)!);
        Check.That(!plain.IsUnedited, "History edits: an annotation makes it edited");
        plain.Undo();
        Check.That(plain.IsUnedited, "History edits: undoing it makes it unedited again");
        plain.Crop(new DrawingRectangle(0, 0, 60, 40));
        Check.That(!plain.IsUnedited, "History edits: a crop alone makes it edited");

        using var original = EditorDocument.Open(Picture(120, 80));
        var cropOnly = CaptureHistory.Add(Picture(120, 80));
        original.Crop(new DrawingRectangle(10, 10, 50, 40));
        CaptureHistory.Replace(cropOnly, original.Export(original.Region), original.Edits, original.ExportOriginal());
        var back = CaptureHistory.Read(cropOnly);
        using var restored = EditorDocument.Open(back.Image, back.Edits!);
        Check.That(restored.Region == new DrawingRectangle(10, 10, 50, 40) && restored.Marks.Count == 0, "History edits: a crop alone is restored");
    }

    private static void Fallbacks()
    {
        Reset();
        using var document = Annotated();
        var before = LogCount("history edits");

        var broken = SaveEdited(document);
        File.WriteAllText(HistorySidecar.SidecarPath(broken.Path), "{ this is not json");
        var content = CaptureHistory.Read(broken);
        Check.That(content.Edits is null && content.Image.SequenceEqual(File.ReadAllBytes(broken.Path)), "Fallback: damaged edit data opens the flat png");
        Check.That(LogCount("history edits") == before + 1, "Fallback: and goes to the error log");

        var version = SaveEdited(document);
        var sidecar = HistorySidecar.SidecarPath(version.Path);
        File.WriteAllText(sidecar, File.ReadAllText(sidecar).Replace("\"version\":1", "\"version\":9"));
        Check.That(CaptureHistory.Read(version).Edits is null && LogCount("history edits") == before + 2, "Fallback: another version opens the flat png and is logged");

        var lost = SaveEdited(document);
        File.Delete(HistorySidecar.OriginalPath(lost.Path));
        Check.That(CaptureHistory.Read(lost).Edits is null && LogCount("history edits") == before + 3, "Fallback: a missing original opens the flat png and is logged");

        var onlyPng = CaptureHistory.Add(Picture(50, 50));
        var count = LogCount("history edits");
        Check.That(CaptureHistory.Read(onlyPng).Edits is null && LogCount("history edits") == count, "Fallback: an entry that never had edits opens as before, without a log line");

        var skipping = SaveEdited(document);
        sidecar = HistorySidecar.SidecarPath(skipping.Path);
        File.WriteAllText(sidecar, File.ReadAllText(sidecar).Replace("\"effect\":\"Blur\"", "\"effect\":\"Hologram\""));
        var partial = CaptureHistory.Read(skipping);
        Check.That(partial.Edits?.Marks.Count == 10 && LogCount("history edits") == count + 1, "Fallback: an unknown annotation is skipped, the rest is restored, and it is logged");

        var wrongSize = SaveEdited(document);
        File.WriteAllBytes(HistorySidecar.OriginalPath(wrongSize.Path), Picture(40, 40));
        var wrong = CaptureHistory.Read(wrongSize);
        Check.That(wrong.Edits is not null, "Fallback: setup - reading does not decode the images");
        Check.Throws<InvalidDataException>(() => EditorDocument.Open(wrong.Image, wrong.Edits!), "Fallback: an original of another size cannot take the edits (the editor falls back to the flat png)");
    }

    private static void ReplaceAndDelete()
    {
        Reset();
        using var document = Annotated();
        var entry = SaveEdited(document);
        var stem = entry.Path[..^4];
        var created = File.GetCreationTimeUtc(entry.Path);

        document.Add(Annotation.CreateStep(P(30, 30), Colors.Red, 4, 8));
        CaptureHistory.Replace(entry, document.Export(document.Region), document.Edits, document.ExportOriginal());
        var again = CaptureHistory.Read(entry);
        Check.That(again.Edits!.Marks.Count == 12 && File.GetCreationTimeUtc(entry.Path) == created,
            "Replace: a second save updates the annotations in place and keeps the entry's age");

        using var blank = EditorDocument.Open(Picture(300, 200));
        CaptureHistory.Replace(entry, blank.Export(blank.Region), null, null);
        Check.That(File.Exists(entry.Path) && !File.Exists(stem + ".snip.json") && !File.Exists(stem + ".orig.png"),
            "Replace: saving it unedited removes the sidecar and the original, so old edits cannot come back");

        CaptureHistory.Replace(entry, document.Export(document.Region), document.Edits, document.ExportOriginal());
        var gone = new CaptureHistory.Entry(Path.Combine(Folder, "gone.png"), DateTime.UtcNow);
        CaptureHistory.Replace(gone, [1], document.Edits, document.ExportOriginal());
        Check.That(!File.Exists(gone.Path) && !File.Exists(HistorySidecar.SidecarPath(gone.Path)) && !File.Exists(HistorySidecar.OriginalPath(gone.Path)),
            "Replace: an entry that was deleted is not brought back, with or without edits");

        CaptureHistory.Delete(entry);
        Check.That(Directory.GetFiles(Folder).Length == 0, "Delete: removes the png, the sidecar and the original together");
        CaptureHistory.Delete(entry);
        Check.That(CaptureHistory.List().Length == 0, "Delete: deleting it again changes nothing");
    }

    // Writes entries the way Add does but with a creation time of our choosing, index 0 the oldest.
    private static CaptureHistory.Entry[] Seed(int count)
    {
        Directory.CreateDirectory(Folder);
        var start = DateTime.UtcNow.AddDays(-2);
        var png = Picture(8, 8);
        return [.. Enumerable.Range(0, count).Select(index =>
        {
            var path = Path.Combine(Folder, $"seed-{index:D4}.png");
            File.WriteAllBytes(path, png);
            File.SetCreationTimeUtc(path, start.AddMinutes(index));
            return new CaptureHistory.Entry(path, start.AddMinutes(index));
        })];
    }

    private static string[] Names() => [.. CaptureHistory.List().Select(entry => Path.GetFileName(entry.Path))];

    private static void Retention()
    {
        Reset();
        var seeds = Seed(100);
        CaptureHistory.Limit = 100;
        var added = CaptureHistory.Add(Picture(8, 8));
        CaptureHistory.Pending.Wait();
        var names = Names();
        Check.That(names.Length == 100 && !names.Contains("seed-0000.png") && names.Contains("seed-0001.png") && names.Contains(Path.GetFileName(added.Path)),
            "Limit: the 101st capture removes the oldest one");

        CaptureHistory.OpenPath = seeds[1].Path;
        CaptureHistory.Add(Picture(8, 8));
        CaptureHistory.Pending.Wait();
        names = Names();
        Check.That(names.Length == 100 && names.Contains("seed-0001.png") && !names.Contains("seed-0002.png"),
            "Limit: the open entry is never removed, the next oldest goes instead");
        CaptureHistory.OpenPath = null;

        CaptureHistory.Limit = 0;
        for (var index = 0; index < 5; index++)
            CaptureHistory.Add(Picture(8, 8));
        CaptureHistory.Pending.Wait();
        Check.That(CaptureHistory.List().Length == 105, "Limit: 0 keeps everything");

        Check.Equal(0, CaptureHistory.Trim(0), "Limit: trimming to 0 removes nothing");
        var removed = CaptureHistory.Trim(3);
        names = Names();
        Check.That(removed == 102 && names.Length == 3, "Limit: lowering the limit cleans up at once");
        Check.That(names.Count(name => name.StartsWith("seed-")) == 0, "Limit: and it is the oldest that went");

        Reset();
        var older = Seed(4);
        CaptureHistory.Limit = 1;
        CaptureHistory.OpenPath = older[0].Path;
        var fresh = CaptureHistory.Add(Picture(8, 8));
        CaptureHistory.Pending.Wait();
        Check.That(File.Exists(fresh.Path) && File.Exists(older[0].Path) && CaptureHistory.List().Length == 2,
            "Limit: with a small limit neither the open entry nor the capture just taken is removed");
        CaptureHistory.OpenPath = null;
        Check.That(CaptureHistory.Trim(1, fresh.Path) == 1 && Names().SequenceEqual([Path.GetFileName(fresh.Path)]), "Limit: a trim keeps the entries it is told to keep");

        Reset();
        var edited = SaveEdited(Annotated());
        File.SetCreationTimeUtc(edited.Path, DateTime.UtcNow.AddDays(-3));
        Seed(2);
        CaptureHistory.Trim(2);
        Check.That(!File.Exists(edited.Path) && !File.Exists(HistorySidecar.SidecarPath(edited.Path)) && !File.Exists(HistorySidecar.OriginalPath(edited.Path)),
            "Limit: a removed entry takes its sidecar and original with it");
    }

    private static void LockedFile()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Reset();
        var seeds = Seed(5);
        var before = LogCount("history limit");
        using (new FileStream(seeds[0].Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var removed = CaptureHistory.Trim(3);
            var names = Names();
            Check.That(removed == 1 && names.Length == 4 && names.Contains("seed-0000.png") && !names.Contains("seed-0001.png"),
                "Limit: a locked file is skipped, the rest of the excess still goes");
            Check.That(LogCount("history limit") == before + 1, "Limit: and the skipped file is logged");
        }
        Check.That(CaptureHistory.Trim(3) == 1 && Names().Length == 3 && !Names().Contains("seed-0000.png"), "Limit: the next trim removes it once it is free");
    }

    private static void Leftovers()
    {
        Reset();
        var seeds = Seed(2);
        File.WriteAllText(Path.Combine(Folder, "lost.snip.json"), "{}");
        File.WriteAllBytes(Path.Combine(Folder, "lost.orig.png"), [1]);
        File.WriteAllBytes(Path.Combine(Folder, "alone.orig.png"), [1]);
        File.WriteAllBytes(Path.Combine(Folder, "alone.png"), [1]);
        File.WriteAllBytes(HistorySidecar.OriginalPath(seeds[0].Path), [1]);
        File.WriteAllBytes(HistorySidecar.OriginalPath(seeds[1].Path), [1]);
        File.WriteAllText(HistorySidecar.BackupPath(seeds[1].Path, 2), "{}");
        File.WriteAllText(Path.Combine(Folder, "gone.snip.v3.json.bak"), "{}");
        var old = DateTime.UtcNow.AddHours(-1);
        foreach (var path in new[] { Path.Combine(Folder, "alone.orig.png"), HistorySidecar.OriginalPath(seeds[0].Path) })
            File.SetLastWriteTimeUtc(path, old);
        CaptureHistory.Trim(0);
        Check.That(File.Exists(HistorySidecar.OriginalPath(seeds[1].Path)) && File.Exists(HistorySidecar.BackupPath(seeds[1].Path, 2)),
            "Limit: an original that was only just written (a save may be in progress) is left alone, and so is a backup of a live entry");
        Check.That(!File.Exists(Path.Combine(Folder, "gone.snip.v3.json.bak")), "Limit: a backup whose png is gone is cleaned up");
        Check.That(!File.Exists(Path.Combine(Folder, "lost.snip.json")) && !File.Exists(Path.Combine(Folder, "lost.orig.png")) &&
            !File.Exists(Path.Combine(Folder, "alone.orig.png")) && !File.Exists(HistorySidecar.OriginalPath(seeds[0].Path)),
            "Limit: edit data without a png, and an original without edit data, are cleaned up");
        Check.That(File.Exists(Path.Combine(Folder, "alone.png")) && File.Exists(seeds[0].Path) && File.Exists(seeds[1].Path), "Limit: cleaning up leaves the entries alone");
    }

    private static byte[] Utf8(string text) => System.Text.Encoding.UTF8.GetBytes(text);

    private static Annotation Mark(int points = 1, string? text = null, string? font = null) =>
        new([.. Enumerable.Range(0, points).Select(index => P(index % 300, index % 200))], Colors.Red,
            Effect: text is null ? EditorTool.None : EditorTool.Text, Text: text, FontFamily: font);

    private static bool Refused(HistoryEdits edits) =>
        Throws(() => HistorySidecar.Parse(HistorySidecar.Serialize(edits, "a.orig.png")));

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidDataException)
        {
            return true;
        }
    }

    private static HistoryEdits Plain(params Annotation[] marks) => new(marks, new DrawingRectangle(0, 0, 300, 200), 300, 200);

    // The review items about sidecars and replacing: crop area arithmetic, size limits, a kept original, a removed entry,
    // and edit data of a newer version.
    private static void Safety()
    {
        Reset();
        string Json(string region) =>
            $$"""{"version":1,"original":"a.orig.png","width":300,"height":200,"region":{{region}},"marks":[]}""";
        foreach (var (region, name) in new[]
        {
            ("""{"x":1,"y":0,"width":2147483647,"height":10}""", "x + width wraps around"),
            ("""{"x":0,"y":1,"width":10,"height":2147483647}""", "y + height wraps around"),
            ("""{"x":2147483647,"y":0,"width":2147483647,"height":1}""", "both wrap around"),
            ("""{"x":-1,"y":0,"width":10,"height":10}""", "a negative x"),
            ("""{"x":0,"y":-4,"width":10,"height":10}""", "a negative y"),
            ("""{"x":0,"y":0,"width":0,"height":10}""", "no width"),
            ("""{"x":0,"y":0,"width":10,"height":0}""", "no height"),
            ("""{"x":0,"y":0,"width":-5,"height":10}""", "a negative width"),
            ("""{"x":291,"y":0,"width":10,"height":10}""", "one pixel too far right"),
            ("""{"x":0,"y":191,"width":10,"height":10}""", "one pixel too far down")
        })
            Check.Throws<InvalidDataException>(() => HistorySidecar.Parse(Utf8(Json(region))), $"Crop check: {name} is refused when the file is read");
        Check.That(HistorySidecar.Parse(Utf8(Json("""{"x":290,"y":190,"width":10,"height":10}"""))).Edits.Region == new DrawingRectangle(290, 190, 10, 10) &&
            HistorySidecar.Parse(Utf8(Json("""{"x":0,"y":0,"width":300,"height":200}"""))).Edits.Region == new DrawingRectangle(0, 0, 300, 200),
            "Crop check: the whole image and a corner area are accepted");
        var picture = Picture(300, 200);
        foreach (var region in new[]
        {
            new DrawingRectangle(1, 0, int.MaxValue, 10), new DrawingRectangle(0, 1, 10, int.MaxValue), new DrawingRectangle(int.MaxValue, 0, 1, 1),
            new DrawingRectangle(-1, 0, 10, 10), new DrawingRectangle(0, 0, 0, 10), new DrawingRectangle(0, 0, 10, -1), new DrawingRectangle(299, 199, 2, 2)
        })
            Check.Throws<InvalidDataException>(() => EditorDocument.Open(picture, Plain() with { Region = region }), $"Crop check: the document refuses {region}");
        using (var edge = EditorDocument.Open(picture, Plain() with { Region = new DrawingRectangle(299, 199, 1, 1) }))
            Check.That(edge.Region == new DrawingRectangle(299, 199, 1, 1) && edge.Export(edge.Region).Length > 0, "Crop check: a one pixel area in the corner opens and exports");

        Check.That(!Refused(Plain([.. Enumerable.Repeat(Mark(), HistorySidecar.MaxMarks)])), "Limits: 10000 annotations are accepted");
        Check.That(Refused(Plain([.. Enumerable.Repeat(Mark(), HistorySidecar.MaxMarks + 1)])), "Limits: 10001 annotations are refused");
        Check.That(!Refused(Plain(Mark(HistorySidecar.MaxPointsPerMark))), "Limits: 100000 points in one annotation are accepted");
        Check.That(Refused(Plain(Mark(HistorySidecar.MaxPointsPerMark + 1))), "Limits: 100001 points in one annotation are refused");
        Check.That(!Refused(Plain(Mark(1, new string('a', HistorySidecar.MaxTextLength)))) && Refused(Plain(Mark(1, new string('a', HistorySidecar.MaxTextLength + 1)))),
            "Limits: a text of 10000 characters is accepted, one more is refused");
        Check.That(!Refused(Plain(Mark(1, "x", new string('f', HistorySidecar.MaxFontFamilyLength)))) &&
            Refused(Plain(Mark(1, "x", new string('f', HistorySidecar.MaxFontFamilyLength + 1)))), "Limits: a font name of 256 characters is accepted, one more is refused");
        Check.Throws<InvalidDataException>(() => HistorySidecar.Parse(new byte[HistorySidecar.MaxBytes + 1]), "Limits: a file over 16 MB is refused before it is parsed");

        using var document = Annotated();
        var big = SaveEdited(document);
        var before = LogCount("history edits");
        File.WriteAllBytes(HistorySidecar.SidecarPath(big.Path), [.. Enumerable.Repeat((byte)' ', (int)HistorySidecar.MaxBytes + 1)]);
        var content = CaptureHistory.Read(big);
        Check.That(content.Edits is null && content.Image.SequenceEqual(File.ReadAllBytes(big.Path)) && LogCount("history edits") == before + 1,
            "Limits: an oversized sidecar on disk opens the flat png and is logged");
        var many = SaveEdited(document);
        File.WriteAllBytes(HistorySidecar.SidecarPath(many.Path),
            HistorySidecar.Serialize(Plain([.. Enumerable.Repeat(Mark(), HistorySidecar.MaxMarks + 1)]), Path.GetFileName(HistorySidecar.OriginalPath(many.Path))));
        Check.That(CaptureHistory.Read(many).Edits is null && LogCount("history edits") == before + 2, "Limits: too many annotations on disk open the flat png and are logged");

        // A kept original is not written again.
        Reset();
        var entry = SaveEdited(document);
        var original = HistorySidecar.OriginalPath(entry.Path);
        var originalBytes = File.ReadAllBytes(original);
        var longAgo = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(original, longAgo);
        document.Add(Annotation.CreateStep(P(30, 30), Colors.Red, 4, 9));
        var result = CaptureHistory.Replace(entry, document.Export(document.Region), document.Edits, null, originalKept: true);
        Check.That(result == CaptureHistory.ReplaceResult.Saved && File.GetLastWriteTimeUtc(original) == longAgo && File.ReadAllBytes(original).SequenceEqual(originalBytes) &&
            CaptureHistory.Read(entry).Edits!.Marks.Count == 12, "Replace: with the original kept only the png and the annotations are written");
        File.Delete(original);
        var pngBefore = File.ReadAllBytes(entry.Path);
        var sidecarBefore = File.ReadAllBytes(HistorySidecar.SidecarPath(entry.Path));
        Check.That(CaptureHistory.Replace(entry, [1, 2, 3], document.Edits, null, originalKept: true) == CaptureHistory.ReplaceResult.OriginalMissing &&
            File.ReadAllBytes(entry.Path).SequenceEqual(pngBefore) && File.ReadAllBytes(HistorySidecar.SidecarPath(entry.Path)).SequenceEqual(sidecarBefore),
            "Replace: a kept original that is gone is reported and nothing is changed");
        Check.That(CaptureHistory.Replace(entry, [1, 2, 3], document.Edits, null) == CaptureHistory.ReplaceResult.Saved && !File.Exists(HistorySidecar.SidecarPath(entry.Path)),
            "Replace: without an original and without the keep flag the entry is saved flat, as before");

        Check.That(CaptureHistory.Replace(new CaptureHistory.Entry(Path.Combine(Folder, "nothing.png"), DateTime.UtcNow), [1]) == CaptureHistory.ReplaceResult.EntryMissing &&
            !File.Exists(Path.Combine(Folder, "nothing.png")), "Replace: an entry that no longer exists is reported, not brought back");

        // Edit data of a newer version is kept as a backup when this version overwrites it.
        Reset();
        var newer = SaveEdited(document);
        var sidecar = HistorySidecar.SidecarPath(newer.Path);
        var future = File.ReadAllText(sidecar).Replace("\"version\":1", "\"version\":2").Replace("}", ",\"future\":true}");
        File.WriteAllText(sidecar, future);
        Check.That(CaptureHistory.Read(newer).Edits is null, "Newer version: setup - this version cannot read it");
        CaptureHistory.Replace(newer, document.Export(document.Region), document.Edits, document.ExportOriginal());
        var backup = HistorySidecar.BackupPath(newer.Path, 2);
        Check.That(File.Exists(backup) && File.ReadAllText(backup) == future, "Newer version: saving keeps the old edit data as a .snip.v2.json.bak");
        Check.That(CaptureHistory.Read(newer).Edits is not null && File.ReadAllText(sidecar).Contains("\"version\":1"), "Newer version: and the entry is a version 1 entry again");
        Check.That(CaptureHistory.List().Length == 1 && !Directory.EnumerateFiles(Folder, "*.tmp").Any(), "Newer version: the backup is not a history entry");
        CaptureHistory.Delete(newer);
        Check.That(Directory.GetFiles(Folder).Length == 0, "Newer version: deleting the entry deletes its backup too");

        var flatSave = SaveEdited(document);
        File.WriteAllText(HistorySidecar.SidecarPath(flatSave.Path), future.Replace("\"version\":2", "\"version\":3"));
        CaptureHistory.Replace(flatSave, [1], null, null);
        Check.That(File.Exists(HistorySidecar.BackupPath(flatSave.Path, 3)) && !File.Exists(HistorySidecar.SidecarPath(flatSave.Path)),
            "Newer version: a flat save backs it up as well");
        var damaged = SaveEdited(document);
        File.WriteAllText(HistorySidecar.SidecarPath(damaged.Path), "not json at all");
        CaptureHistory.Replace(damaged, [1], document.Edits, document.ExportOriginal());
        var current = SaveEdited(document);
        CaptureHistory.Replace(current, [1], document.Edits, document.ExportOriginal());
        Check.That(!Directory.EnumerateFiles(Folder, "*.bak").Any(f => f.Contains(Path.GetFileNameWithoutExtension(damaged.Path)) || f.Contains(Path.GetFileNameWithoutExtension(current.Path))),
            "Newer version: damaged data and version 1 data get no backup");
        Reset();
    }

    private static void BackgroundTrim()
    {
        Reset();
        var seeds = Seed(5);
        using var gate = new ManualResetEventSlim();
        CaptureHistory.BeforeTrim = () => gate.Wait(10000);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var task = CaptureHistory.TrimAsync(3);
        Check.That(watch.ElapsedMilliseconds < 500 && !task.IsCompleted && CaptureHistory.List().Length == 5,
            "Background trim: asking for a trim returns at once, the work waits on a worker");
        gate.Set();
        Check.That(task.Wait(10000) && task.Result == 2 && CaptureHistory.List().Length == 3, "Background trim: and the trim is done once the worker runs");
        CaptureHistory.BeforeTrim = null;

        Reset();
        Seed(3);
        var running = 0;
        var most = 0;
        CaptureHistory.BeforeTrim = () =>
        {
            var now = Interlocked.Increment(ref running);
            lock (Folder)
                most = Math.Max(most, now);
            Thread.Sleep(40);
            Interlocked.Decrement(ref running);
        };
        Task.WaitAll([.. Enumerable.Range(0, 6).Select(_ => (Task)CaptureHistory.TrimAsync(10))]);
        Check.Equal(1, most, "Background trim: trims queued together run one after another");
        CaptureHistory.BeforeTrim = null;

        // What stays: what was open when the trim was asked for, and what is open when the worker deletes.
        Reset();
        seeds = Seed(4);
        CaptureHistory.Limit = 2;
        CaptureHistory.OpenPath = seeds[0].Path;
        using var hold = new ManualResetEventSlim();
        CaptureHistory.BeforeTrim = () => hold.Wait(10000);
        CaptureHistory.Add(Picture(8, 8));
        CaptureHistory.OpenPath = seeds[1].Path;
        hold.Set();
        CaptureHistory.Pending.Wait();
        Check.That(File.Exists(seeds[0].Path) && File.Exists(seeds[1].Path) && !File.Exists(seeds[2].Path) && !File.Exists(seeds[3].Path) && CaptureHistory.List().Length == 3,
            "Background trim: the entry open when the capture was added stays, and so does one opened while the trim waited");
        CaptureHistory.BeforeTrim = null;

        Reset();
        seeds = Seed(4);
        using var wait = new ManualResetEventSlim();
        CaptureHistory.BeforeTrim = () => wait.Wait(10000);
        var queued = CaptureHistory.TrimAsync(1);
        CaptureHistory.LoadingPath = seeds[0].Path;
        wait.Set();
        Check.That(queued.Wait(10000) && File.Exists(seeds[0].Path) && CaptureHistory.List().Length == 1,
            "Background trim: an entry that starts loading while the trim waits is not removed");
        CaptureHistory.BeforeTrim = null;

        Reset();
        seeds = Seed(4);
        CaptureHistory.Limit = 1;
        CaptureHistory.LoadingPath = seeds[2].Path;
        var fresh = CaptureHistory.Add(Picture(8, 8));
        CaptureHistory.Pending.Wait();
        Check.That(File.Exists(seeds[2].Path) && File.Exists(fresh.Path) && CaptureHistory.List().Length == 2,
            "Background trim: an entry that is being opened is never removed");

        Reset();
        Seed(4);
        var removedByEvent = 0;
        void Count(int removed) => Interlocked.Add(ref removedByEvent, removed);
        CaptureHistory.Trimmed += Count;
        CaptureHistory.TrimAsync(2).Wait();
        CaptureHistory.Trimmed -= Count;
        Check.Equal(2, removedByEvent, "Background trim: a finished trim tells how many entries it removed, so the lists can refresh");

        // A big history: asking for the trim must not wait for the listing or the deleting.
        Reset();
        for (var index = 0; index < 10000; index++)
            File.Create(Path.Combine(Folder, $"big-{index:D5}.png")).Dispose();
        watch.Restart();
        var big = CaptureHistory.TrimAsync(9000);
        var asked = watch.ElapsedMilliseconds;
        Check.That(asked < 250, $"Background trim: with 10000 entries the call returns at once ({asked} ms)");
        Check.That(big.Wait(120000) && big.Result == 1000 && CaptureHistory.List().Length == 9000, "Background trim: and the 1000 extra entries are removed in the background");
        Reset();
    }

    // Saving what is open: the stored original is not written again, a removed entry does not lose the work.
    private static void EditorSaves()
    {
        Reset();
        File.Delete(ShellTests.SettingsFile);
        using var decorated = Annotated();
        CaptureHistory.Entry a = null!, b = null!;
        using var shell = new ShellTests.Shell(image: true, beforeOpen: () =>
        {
            a = SaveEdited(decorated);
            File.SetCreationTimeUtc(a.Path, DateTime.UtcNow.AddMinutes(-1));
            b = CaptureHistory.Add(Picture(200, 200));
            File.SetCreationTimeUtc(b.Path, DateTime.UtcNow.AddMinutes(-2));
        });
        var window = shell.Window;
        var strip = window.Strip;
        Check.That(ShellTests.WaitUntil(() => strip.EntryCount == 2), "Editor saves: setup - two entries");

        strip.TilePressed(a, KeyModifiers.None);
        Check.That(CaptureHistory.LoadingPath == a.Path, "Editor saves: the entry being opened is protected from the history limit while it loads");
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is { Marks.Count: 11 } && !window.IsBusy), "Editor saves: the entry opens with its annotations");
        Check.That(CaptureHistory.LoadingPath is null && CaptureHistory.OpenPath == a.Path, "Editor saves: once open it is protected as the open entry instead");

        var original = HistorySidecar.OriginalPath(a.Path);
        var longAgo = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(original, longAgo);
        shell.Key(Key.N);
        shell.Click(60, 60);
        strip.TilePressed(b, KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is { Marks.Count: 0 } && !window.IsBusy), "Editor saves: switching away saves the entry");
        Check.That(File.GetLastWriteTimeUtc(original) == longAgo, "Editor saves: the original that is already stored is not written again");
        Check.That(CaptureHistory.Read(a).Edits!.Marks.Count == 12, "Editor saves: the new annotation is saved");

        // The entry disappears while it is open.
        strip.TilePressed(a, KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is { Marks.Count: 12 } && !window.IsBusy), "Editor saves: setup - the entry is open again");
        shell.Key(Key.N);
        shell.Click(100, 100);
        File.Delete(a.Path);
        var known = CaptureHistory.List().Select(entry => entry.Path).ToHashSet();
        strip.TilePressed(b, KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is { Marks.Count: 0 } && !window.IsBusy), "Editor saves: switching away from a removed entry works");
        var added = CaptureHistory.List().Where(entry => !known.Contains(entry.Path)).ToArray();
        Check.That(added.Length == 1 && CaptureHistory.Read(added[0]).Edits is { } edits && edits.Marks.Count == 13,
            "Editor saves: the work is kept as a new entry, with its annotations");
        Check.That(window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Info && toast.Message.StartsWith("This capture was removed from the history")),
            "Editor saves: and a notice says so");
        Check.That(ShellTests.WaitUntil(() => strip.EntryCount == 2), "Editor saves: the strip shows the new entry");

        // A plain document of a removed entry is kept too.
        strip.TilePressed(added[0], KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is { Marks.Count: 13 } && !window.IsBusy), "Editor saves: setup - the new entry opens with its annotations");
        shell.Key(Key.N);
        shell.Click(120, 120);
        CaptureHistory.Delete(added[0]);
        strip.TilePressed(b, KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is { Marks.Count: 0 } && !window.IsBusy) &&
            CaptureHistory.List().Count(entry => !known.Contains(entry.Path)) == 1, "Editor saves: removing an entry again does not lose the work either");
    }

    private static void StartupTrim()
    {
        Reset();
        File.Delete(ShellTests.SettingsFile);
        using (var shell = new ShellTests.Shell(beforeOpen: () => Seed(105)))
        {
            CaptureHistory.Pending.Wait();
            var names = Names();
            Check.That(names.Length == 100 && !names.Contains("seed-0000.png") && !names.Contains("seed-0004.png") && names.Contains("seed-0005.png"),
                "Startup: a history over its limit is cut back once the first screen is up, oldest first");
        }
        Reset();
        using (var shell = new ShellTests.Shell(json: """{"CheckUpdates":false,"AfterCapture":1,"HistoryLimit":0}""", beforeOpen: () => Seed(105)))
        {
            CaptureHistory.Pending.Wait();
            Check.Equal(105, CaptureHistory.List().Length, "Startup: with the limit 0 nothing is removed");
        }
        Reset();
    }

    // A save holds the file lock: a trim, a deletion or an addition from another thread waits until it is done, and a sweep
    // never sees the half-written state.
    private static void ReplaceAgainstTrim()
    {
        Reset();
        using var document = Annotated();
        var longAgo = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var other = SaveEdited(document);
        var added = new List<CaptureHistory.Entry>();
        foreach (var keepOriginal in new[] { true, false })
        {
            var entry = SaveEdited(document);
            var original = HistorySidecar.OriginalPath(entry.Path);
            var sidecar = HistorySidecar.SidecarPath(entry.Path);
            File.SetLastWriteTimeUtc(original, longAgo);
            bool originalAlive = false, sweepDone = true, deleteDone = true, addDone = true;
            Task? sweep = null, delete = null, add = null;
            CaptureHistory.DuringReplace = () =>
            {
                sweep = CaptureHistory.TrimAsync(0);
                delete = Task.Run(() => CaptureHistory.Delete(other));
                add = Task.Run(() => added.Add(CaptureHistory.Add(Picture(8, 8))));
                Thread.Sleep(300);
                originalAlive = File.Exists(original);
                sweepDone = sweep.IsCompleted;
                deleteDone = delete.IsCompleted;
                addDone = add.IsCompleted;
            };
            document.Add(Annotation.CreateStep(P(30, 30), Colors.Red, 4, keepOriginal ? 21 : 22));
            var flat = document.Export(document.Region);
            var result = keepOriginal
                ? CaptureHistory.Replace(entry, flat, document.Edits, null, originalKept: true)
                : CaptureHistory.Replace(entry, flat, document.Edits, document.ExportOriginal());
            CaptureHistory.DuringReplace = null;
            var label = keepOriginal ? "with the original kept" : "with the original written";
            Check.That(result == CaptureHistory.ReplaceResult.Saved && originalAlive, $"Replace and sweep: the original is still there in the middle of a save {label}");
            Check.That(!sweepDone && !deleteDone && !addDone, $"Replace and sweep: a trim, a deletion and an addition from other threads wait for the save {label}");
            Check.That(Task.WaitAll([sweep!, delete!, add!], 10000) && File.Exists(original) && File.Exists(sidecar) &&
                CaptureHistory.Read(entry).Edits is { } edits && edits.Marks.Count == document.Marks.Count,
                $"Replace and sweep: afterwards the entry is whole and editable {label}");
            Check.That(!File.Exists(other.Path), $"Replace and sweep: and the waiting deletion then ran {label}");
            other = SaveEdited(document);
        }
        Check.That(added.Count == 2 && added.All(entry => File.Exists(entry.Path)), "Replace and sweep: the waiting additions then ran too");
        Reset();
    }

    // A trim that waits in the queue spares what is opened in the meantime.
    private static void EditorKeepsLater()
    {
        Reset();
        File.Delete(ShellTests.SettingsFile);
        CaptureHistory.Entry x = null!, y = null!, z = null!;
        using var shell = new ShellTests.Shell(image: true, beforeOpen: () =>
        {
            x = CaptureHistory.Add(Picture(100, 100));
            File.SetCreationTimeUtc(x.Path, DateTime.UtcNow.AddMinutes(-1));
            y = CaptureHistory.Add(Picture(110, 100));
            File.SetCreationTimeUtc(y.Path, DateTime.UtcNow.AddMinutes(-2));
            z = CaptureHistory.Add(Picture(120, 100));
            File.SetCreationTimeUtc(z.Path, DateTime.UtcNow.AddMinutes(-3));
        });
        var window = shell.Window;
        Check.That(ShellTests.WaitUntil(() => window.Strip.EntryCount == 3), "Queued trim: setup - three entries");
        CaptureHistory.Pending.Wait();
        using var gate = new ManualResetEventSlim();
        CaptureHistory.BeforeTrim = () => gate.Wait(10000);
        window.Preferences.HistoryLimit = 1;
        window.ApplySettingsChange(SettingsChange.HistoryLimit);
        window.Strip.TilePressed(z, KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is { } document && document.Region.Width == 120 && !window.IsBusy),
            "Queued trim: the oldest entry is opened while the trim waits");
        gate.Set();
        Check.That(CaptureHistory.Pending.Wait(10000) && File.Exists(z.Path) && !File.Exists(x.Path) && !File.Exists(y.Path),
            "Queued trim: the entry opened in the meantime stays, the others go");
        Check.That(ShellTests.WaitUntil(() => window.Strip.EntryCount == 1), "Queued trim: and the strip follows");
        CaptureHistory.BeforeTrim = null;
    }

    private static void LimitRow()
    {
        File.Delete(ShellTests.SettingsFile);
        var preferences = new DesktopPreferences();
        var applied = new List<SettingsChange>();
        var window = SettingsTests.Open(preferences, host: new SettingsHost { Apply = change =>
        {
            applied.Add(change);
            return null;
        } }, show: true);
        window.SelectSection(SettingsSection.History);
        var box = window.HistoryLimitBox;
        var row = window.Row("historyLimit");
        Check.That(box.Text == "100" && SettingsTests.Ids(window).SequenceEqual(["captureHistory", "historyLimit"]), "Limit row: shows 100 by default in the history section");

        foreach (var wrong in new[] { "abc", "-5", "20000", "", "1.5", "10001", "1e3" })
        {
            box.Text = wrong;
            Check.That(row.MessageKind == SettingsMessageKind.Error && row.Message!.StartsWith("Enter a whole number from 0 to 10000"), $"Limit row: '{wrong}' is pointed out as wrong");
            window.CommitPending();
            Check.That(preferences.HistoryLimit == 100 && applied.Count == 0 && row.MessageKind == SettingsMessageKind.Error, $"Limit row: '{wrong}' is not stored");
        }
        box.Text = "50";
        Check.That(row.MessageKind == SettingsMessageKind.None && preferences.HistoryLimit == 100 && applied.Count == 0, "Limit row: a good number clears the error but is not stored while it is typed");
        window.CommitPending();
        Check.That(preferences.HistoryLimit == 50 && applied.SequenceEqual([SettingsChange.HistoryLimit]), "Limit row: confirming stores it and tells the editor");
        box.Text = "10000";
        window.CommitPending();
        Check.That(preferences.HistoryLimit == 10000, "Limit row: 10000 is the highest value");
        box.Focus();
        box.Text = "0";
        window.SearchBox.Focus();
        Check.That(preferences.HistoryLimit == 0 && applied.Count == 3, "Limit row: leaving the box confirms it, and 0 is allowed");
        box.Text = "0";
        window.CommitPending();
        Check.That(applied.Count == 3, "Limit row: the same number again changes nothing");

        var failing = SettingsTests.Open(new DesktopPreferences(), host: new SettingsHost { Apply = _ => "No." }, show: true);
        failing.SelectSection(SettingsSection.History);
        failing.HistoryLimitBox.Text = "7";
        failing.CommitPending();
        Check.That(failing.Row("historyLimit").MessageKind == SettingsMessageKind.Error && failing.HistoryLimitBox.Text == "100", "Limit row: a refused change puts the old number back");
        failing.Close();

        var before = LogCount("settings rejected");
        box.Text = "zzz";
        window.Close();
        Check.That(LogCount("settings rejected") == before + 1 && File.ReadAllText(ErrorLog.FilePath).Contains("historyLimit") && File.ReadAllText(ErrorLog.FilePath).Contains("zzz"),
            "Limit row: a refused value is written to the error log when the window closes");
        File.Delete(ShellTests.SettingsFile);
    }

    private static void Editor()
    {
        Reset();
        File.Delete(ShellTests.SettingsFile);
        CaptureHistory.Entry first = null!, second = null!;
        using var shell = new ShellTests.Shell(image: true, beforeOpen: () =>
        {
            first = CaptureHistory.Add(Picture(300, 200));
            File.SetCreationTimeUtc(first.Path, DateTime.UtcNow.AddMinutes(-1));
            second = CaptureHistory.Add(Picture(200, 200));
            File.SetCreationTimeUtc(second.Path, DateTime.UtcNow.AddMinutes(-2));
        });
        var window = shell.Window;
        var strip = window.Strip;
        Check.That(ShellTests.WaitUntil(() => strip.EntryCount == 2), "Editor: setup - two saved captures");

        strip.TilePressed(first, KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is not null && !window.IsBusy), "Editor: opening an entry without edits works as before");
        shell.Key(Key.N);
        shell.Click(60, 60);
        shell.Click(140, 120);
        window.Surface.Document!.Add(Annotation.Create(EditorTool.Mosaic, [P(150, 20), P(230, 80)], Colors.White, 4, false)!);
        Check.That(window.Surface.Document.Marks.Count == 3, "Editor: setup - two numbered markers and a mosaic");

        strip.TilePressed(second, KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is { } document && document.Marks.Count == 0 && !window.IsBusy), "Editor: switching to another entry");
        var stem = first.Path[..^4];
        Check.That(File.Exists(stem + ".snip.json") && File.Exists(stem + ".orig.png"), "Editor: leaving an edited entry saves its annotations and original");
        Check.That(!File.Exists(second.Path[..^4] + ".snip.json"), "Editor: an entry that was not edited gets no sidecar");

        strip.TilePressed(first, KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is { Marks.Count: 3 } && !window.IsBusy), "Editor: opening it again restores the annotations");
        var restored = window.Surface.Document!;
        Check.That(!restored.CanUndo && restored.Marks.Count(mark => mark.Effect == EditorTool.Step) == 2 && restored.Marks[2].Effect == EditorTool.Mosaic,
            "Editor: they are real annotations again, with an empty undo history");
        shell.Key(Key.N);
        shell.Click(100, 160);
        Check.That(restored.Marks.Count == 4 && restored.Marks[3].Text == "3", "Editor: a restored document keeps editing, the next marker is 3");
        Check.That(window.Surface.StepHistory(false) && restored.Marks.Count == 3, "Editor: and undo works");

        // Lowering the limit takes effect at once and spares the open entry.
        window.Preferences.HistoryLimit = 1;
        Check.That(window.ApplySettingsChange(SettingsChange.HistoryLimit) is null, "Editor: a new limit is applied");
        Check.That(ShellTests.WaitUntil(() => !File.Exists(second.Path) && strip.EntryCount == 1) && File.Exists(first.Path),
            "Editor: lowering the limit removes the others, never the open entry, and the strip follows");
        window.Preferences.HistoryLimit = CaptureHistory.DefaultLimit;
        window.ApplySettingsChange(SettingsChange.HistoryLimit);
        CaptureHistory.Pending.Wait();
        Check.Equal(CaptureHistory.DefaultLimit, CaptureHistory.Limit, "Editor: the editor hands the limit to the history");

        // Edits that do not fit their original open as the flat png, with a line in the log.
        using var decorated = Annotated();
        var bad = SaveEdited(decorated);
        File.WriteAllBytes(HistorySidecar.OriginalPath(bad.Path), Picture(40, 40));
        strip.SetEntries(CaptureHistory.List());
        var logged = LogCount("history edits");
        strip.TilePressed(bad, KeyModifiers.None);
        Check.That(ShellTests.WaitUntil(() => window.Surface.Document is { } current && current.Region.Width == 240 && !window.IsBusy),
            "Editor: edits that do not fit their original open the flat png instead");
        Check.That(window.Surface.Document!.Marks.Count == 0 && LogCount("history edits") == logged + 1, "Editor: with no annotations to edit, and a line in the log");
    }

    private static void Preferences()
    {
        File.Delete(ShellTests.SettingsFile);
        Check.Equal(100, new DesktopPreferences().HistoryLimit, "Preferences: the history keeps 100 captures by default");
        Directory.CreateDirectory(DesktopPreferences.Storage);
        File.WriteAllText(ShellTests.SettingsFile, "{}");
        Check.Equal(100, DesktopPreferences.Load().HistoryLimit, "Preferences: an old settings file without the limit gets 100");
        foreach (var (json, expected) in new[] { ("""{"HistoryLimit":0}""", 0), ("""{"HistoryLimit":25}""", 25), ("""{"HistoryLimit":-3}""", 100),
            ("""{"HistoryLimit":99999}""", 10000) })
        {
            File.WriteAllText(ShellTests.SettingsFile, json);
            Check.Equal(expected, DesktopPreferences.Load().HistoryLimit, $"Preferences: {json} loads as {expected}");
        }
        var saved = new DesktopPreferences { HistoryLimit = 0 };
        saved.Save();
        Check.Equal(0, DesktopPreferences.Load().HistoryLimit, "Preferences: 0 (keep everything) survives saving");
        File.Delete(ShellTests.SettingsFile);

        var preferences = new DesktopPreferences();
        preferences.ToolColors["Arrow"] = "#FF0000";
        preferences.ToolWidths["Arrow"] = 9;
        preferences.ToolKeyCleanups.Add(new ToolKeyCleanup { Tool = EditorTool.Blur, From = Key.B, To = Key.None });
        var snapshot = preferences.Snapshot();
        preferences.ToolColors["Arrow"] = "#00FF00";
        preferences.ToolColors["Line"] = "#0000FF";
        preferences.ToolWidths["Arrow"] = 3;
        preferences.ToolKeys[EditorTool.Rectangle] = Key.Q;
        preferences.CaptureKeys[CaptureMode.Gif] = "Ctrl+Alt+G";
        preferences.ToolKeyCleanups[0].To = Key.X;
        preferences.ToolKeyCleanups.Add(new ToolKeyCleanup());
        Check.That(snapshot.ToolColors["Arrow"] == "#FF0000" && !snapshot.ToolColors.ContainsKey("Line") && snapshot.ToolWidths["Arrow"] == 9 &&
            snapshot.ToolKeys[EditorTool.Rectangle] == Key.R && snapshot.CaptureKeys[CaptureMode.Gif] == "Ctrl+Shift+G" &&
            snapshot.ToolKeyCleanups.Count == 1 && snapshot.ToolKeyCleanups[0].To == Key.None,
            "Snapshot: dictionaries and lists are copied deeply");
        preferences.Restore(snapshot);
        Check.That(preferences.ToolColors["Arrow"] == "#FF0000" && !preferences.ToolColors.ContainsKey("Line") && preferences.ToolKeys[EditorTool.Rectangle] == Key.R &&
            preferences.CaptureKeys[CaptureMode.Gif] == "Ctrl+Shift+G" && preferences.ToolKeyCleanups is [{ To: Key.None }],
            "Snapshot: Restore brings the in-place changes back");
        preferences.ToolColors["Arrow"] = "#123456";
        Check.That(snapshot.ToolColors["Arrow"] == "#FF0000" && !ReferenceEquals(preferences.ToolColors, snapshot.ToolColors),
            "Snapshot: after Restore the settings no longer share their dictionaries with the snapshot");
    }

    private static void CommonShortcuts()
    {
        var windows = SettingsTests.Windows;
        foreach (var (key, modifiers, name) in new (Key, KeyModifiers, string)[]
        {
            (Key.X, KeyModifiers.Control, "Ctrl+X"), (Key.F, KeyModifiers.Control, "Ctrl+F"), (Key.P, KeyModifiers.Control, "Ctrl+P"),
            (Key.W, KeyModifiers.Control, "Ctrl+W"), (Key.T, KeyModifiers.Control, "Ctrl+T"), (Key.N, KeyModifiers.Control, "Ctrl+N"),
            (Key.F, KeyModifiers.Alt, "Alt+F"), (Key.Home, KeyModifiers.Control, "Ctrl+Home"), (Key.End, KeyModifiers.Control, "Ctrl+End"),
            (Key.Insert, KeyModifiers.Control, "Ctrl+Insert")
        })
            Check.That(WindowsCaptureShortcuts.Check(new KeyGesture(key, modifiers), windows) == WindowsCaptureShortcuts.Problem.CommonKey, $"Common keys: {name} is flagged");
        foreach (var (key, modifiers, name) in new (Key, KeyModifiers, string)[]
        {
            (Key.X, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+X"), (Key.G, KeyModifiers.Control | KeyModifiers.Alt, "Ctrl+Alt+G"),
            (Key.F9, KeyModifiers.Control, "Ctrl+F9"), (Key.PrintScreen, KeyModifiers.None, "PrintScreen"), (Key.PrintScreen, KeyModifiers.Alt, "Alt+PrintScreen"),
            (Key.X, KeyModifiers.Meta, "Win+X"), (Key.F13, KeyModifiers.None, "F13")
        })
            Check.That(WindowsCaptureShortcuts.Check(new KeyGesture(key, modifiers), windows) == WindowsCaptureShortcuts.Problem.None, $"Common keys: {name} is not flagged");
        Check.That(WindowsCaptureShortcuts.Check(new KeyGesture(Key.C, KeyModifiers.Control), windows) == WindowsCaptureShortcuts.Problem.EditorKey, "Common keys: the editor's own keys stay refused");
        Check.That(WindowsCaptureShortcuts.Check(new KeyGesture(Key.X, KeyModifiers.Meta), SettingsTests.Mac) == WindowsCaptureShortcuts.Problem.CommonKey &&
            WindowsCaptureShortcuts.Check(new KeyGesture(Key.X, KeyModifiers.Control), SettingsTests.Mac) == WindowsCaptureShortcuts.Problem.None,
            "Common keys: on macOS it is the command key that is flagged");

        var preferences = new DesktopPreferences();
        var window = SettingsTests.Open(preferences, show: true);
        window.SelectSection(SettingsSection.Shortcuts);
        var row = window.Row("capture.Gif");
        window.Recorder("capture.Gif").Start();
        window.Recorder("capture.Gif").HandleKey(Key.X, KeyModifiers.Control);
        Check.That(preferences.CaptureKeys[CaptureMode.Gif] == "Ctrl+X" && window.Recorder("capture.Gif").Value == "Ctrl+X", "Common keys: Ctrl+X can be stored");
        Check.That(row.MessageKind == SettingsMessageKind.Warning && row.Message!.Contains("Ctrl+X to cut") && row.Message.Contains("Ctrl+Shift"),
            "Common keys: and its row warns that other apps use it");
        window.Recorder("capture.Gif").Start();
        window.Recorder("capture.Gif").HandleKey(Key.X, KeyModifiers.Control | KeyModifiers.Shift);
        Check.That(preferences.CaptureKeys[CaptureMode.Gif] == "Ctrl+Shift+X" && row.MessageKind == SettingsMessageKind.None, "Common keys: a two-modifier shortcut clears the warning");
        window.Close();

        UiLanguage.Korean = true;
        try
        {
            var korean = SettingsTests.Open(new DesktopPreferences { CaptureKeys = new Dictionary<CaptureMode, string> { [CaptureMode.Gif] = "Ctrl+F" } }, show: true);
            korean.SelectSection(SettingsSection.Shortcuts);
            korean.RefreshShortcutWarnings();
            Check.That(korean.Row("capture.Gif").Message!.Contains("Ctrl+X 잘라내기") && korean.Row("capture.Gif").Message!.Contains("Ctrl+Shift"), "Common keys: the warning is translated");
            korean.Close();
        }
        finally
        {
            UiLanguage.Korean = false;
        }
    }

    private static void FolderChecks()
    {
        File.Delete(ShellTests.SettingsFile);
        var preferences = new DesktopPreferences { SaveDirectory = "" };
        var window = SettingsTests.Open(preferences, show: true);
        window.SelectSection(SettingsSection.Save);
        var row = window.Row("saveFolder");
        var path = Path.Combine(Path.GetTempPath(), "snipit-slow-" + Guid.NewGuid().ToString("N"));
        var other = Path.Combine(Path.GetTempPath(), "snipit-other-" + Guid.NewGuid().ToString("N"));

        window.FolderProbe = _ =>
        {
            Thread.Sleep(900);
            return FolderState.Folder;
        };
        window.FolderProbeTimeout = TimeSpan.FromMilliseconds(150);
        window.SaveFolderBox.Text = path;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        window.CommitPending();
        Check.That(watch.ElapsedMilliseconds < 400 && window.CheckingFolder && preferences.SaveDirectory == "",
            "Folder check: a slow disk does not hold up the window, the path waits for the answer");
        Check.That(ShellTests.WaitUntil(() => !window.CheckingFolder), "Folder check: after the wait the check ends");
        Check.That(preferences.SaveDirectory == path && row.MessageKind == SettingsMessageKind.Info &&
            row.Message == "Could not check this folder in time. It is stored as typed.", "Folder check: a path that could not be checked in time is stored with a note");

        // A result for text that has been replaced is dropped.
        window.FolderProbe = text =>
        {
            if (text == Path.GetFullPath(path + "-late"))
                Thread.Sleep(300);
            return FolderState.Folder;
        };
        window.FolderProbeTimeout = TimeSpan.FromSeconds(5);
        window.SaveFolderBox.Text = path + "-late";
        window.CommitPending();
        window.SaveFolderBox.Text = other;
        window.CommitPending();
        Check.That(ShellTests.WaitUntil(() => preferences.SaveDirectory == other), "Folder check: the newer path is stored");
        ShellTests.Pause(500);
        Check.That(preferences.SaveDirectory == other && !window.CheckingFolder, "Folder check: and the older, slower answer does not overwrite it");

        window.FolderProbe = _ => throw new IOException("unreachable");
        window.SaveFolderBox.Text = path;
        window.CommitPending();
        Check.That(ShellTests.WaitUntil(() => !window.CheckingFolder) && preferences.SaveDirectory == path && row.MessageKind == SettingsMessageKind.Info,
            "Folder check: a probe that fails leaves the answer open and the path is stored");

        // Closing does not wait for the disk: a typed path is stored by its text alone.
        var gate = new ManualResetEventSlim();
        window.FolderProbe = _ =>
        {
            gate.Wait(3000);
            return FolderState.Folder;
        };
        window.FolderProbeTimeout = TimeSpan.FromSeconds(5);
        window.SaveFolderBox.Text = other;
        window.CommitPending();
        Check.That(window.CheckingFolder && preferences.SaveDirectory == path, "Folder check: setup - a check is under way");
        watch.Restart();
        window.Close();
        Check.That(watch.ElapsedMilliseconds < 1500 && preferences.SaveDirectory == other, "Folder check: closing the window stores the path at once, without waiting for the disk");
        gate.Set();
        ShellTests.Pause(100);
        File.Delete(ShellTests.SettingsFile);
    }
}
