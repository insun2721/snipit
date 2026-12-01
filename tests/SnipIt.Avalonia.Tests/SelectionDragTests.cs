using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;
using SnipIt.Desktop;
using DrawingPointF = System.Drawing.PointF;
using DrawingRectangle = System.Drawing.Rectangle;
using Harness = SnipIt.Avalonia.Tests.SelectionTests.Harness;

namespace SnipIt.Avalonia.Tests;

// Drag behavior of the selection tool, including documents that render through the raster preview (text, mosaic, blur).
internal static class SelectionDragTests
{
    internal static void Run()
    {
        RasterModeMovesTheShape();
        RasterModeMovesText();
        RasterModeMovesEffects();
        EscapeCancelsTheMove();
        EscapeCancelsTheMoveInRasterMode();
        OutsideClicksDeselect();
        HistoryWithASelection();
        DocumentReplacedDuringMove();
        CachesAndFonts();
    }

    private static Annotation Rectangle() =>
        Annotation.Create(EditorTool.Rectangle, [new DrawingPointF(50, 40), new DrawingPointF(130, 100)], Colors.Red, 4, false)!;

    private static Annotation CornerMosaic() =>
        Annotation.Create(EditorTool.Mosaic, [new DrawingPointF(150, 110), new DrawingPointF(190, 140)], Colors.Red, 4, false)!;

    private static SKBitmap Frame(Harness test)
    {
        var frame = test.Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame.");
        using var stream = new MemoryStream();
        frame.Save(stream, new PngBitmapEncoderOptions());
        return TestImages.Decode(stream.ToArray());
    }

    private static SKColor At(SKBitmap frame, Harness test, int x, int y)
    {
        var origin = test.View(0, 0);
        return frame.GetPixel((int)origin.X + x, (int)origin.Y + y);
    }

    private static bool IsRed(SKColor color) => color.Red > 200 && color.Green < 80 && color.Blue < 90;

    private static bool IsBlue(SKColor color) => color.Blue > 200 && color.Red < 80 && color.Green < 90;

    private static int Count(SKBitmap frame, Harness test, System.Drawing.RectangleF box, Func<SKColor, bool> match)
    {
        var count = 0;
        for (var y = (int)box.Top; y <= (int)box.Bottom; y++)
            for (var x = (int)box.Left; x <= (int)box.Right; x++)
                if (match(At(frame, test, x, y)))
                    count++;
        return count;
    }

    private static byte[] Checkerboard()
    {
        using var bitmap = new SKBitmap(200, 150, SKColorType.Bgra8888, SKAlphaType.Premul);
        for (var y = 0; y < 150; y++)
            for (var x = 0; x < 200; x++)
                bitmap.SetPixel(x, y, (x + y) % 2 == 0 ? SKColors.Black : SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void RasterModeMovesTheShape()
    {
        using var test = new Harness();
        test.Document.Add(CornerMosaic());
        test.Document.Add(Rectangle());
        Check.That(test.Document.UseRasterPreview, "Raster move: setup — the document renders through the raster preview");
        using (var before = Frame(test))
            Check.That(IsRed(At(before, test, 50, 70)) && !IsRed(At(before, test, 110, 70)), "Raster move: setup — outline at its original place");

        test.Window.MouseDown(test.View(50, 70), MouseButton.Left);
        test.Window.MouseMove(test.View(80, 80));
        test.Window.MouseMove(test.View(110, 70));
        using (var dragging = Frame(test))
        {
            Check.That(!IsRed(At(dragging, test, 50, 70)) && !IsRed(At(dragging, test, 70, 40)) && !IsRed(At(dragging, test, 80, 100)),
                "Raster move: while dragging, nothing of the original is left at the old place");
            Check.That(IsRed(At(dragging, test, 110, 70)) && IsRed(At(dragging, test, 150, 40)), "Raster move: while dragging, the outline shows at the new place");
        }
        Check.That(test.HistoryEvents == 0 && test.Document.Marks[1].Points[0] == new DrawingPointF(50, 40),
            "Raster move: the document is untouched until release");

        test.Window.MouseUp(test.View(110, 70), MouseButton.Left);
        using (var after = Frame(test))
            Check.That(!IsRed(At(after, test, 50, 70)) && IsRed(At(after, test, 110, 70)) && IsRed(At(after, test, 150, 40)),
                "Raster move: after release the regenerated raster has the outline only at the new place");

        test.Surface.StepHistory(redo: false);
        using (var undone = Frame(test))
            Check.That(IsRed(At(undone, test, 50, 70)) && !IsRed(At(undone, test, 110, 70)), "Raster move: undo brings the outline back to the old place");
    }

    private static void RasterModeMovesText()
    {
        using var test = new Harness();
        var text = new Annotation([new DrawingPointF(20, 100)], Colors.Blue, StrokeWidth: 30, Effect: EditorTool.Text, Text: "Hi");
        test.Document.Add(text);
        var box = AnnotationGeometry.TextBounds(test.Document.Marks[0]);
        var moved = new System.Drawing.RectangleF(box.X + 100, box.Y - 60, box.Width, box.Height);
        using (var before = Frame(test))
            Check.That(Count(before, test, box, IsBlue) > 20, "Raster move text: setup — the text is drawn at its place");

        var grab = new DrawingPointF(box.X + box.Width / 2, box.Y + box.Height / 2);
        test.Window.MouseDown(test.View(grab.X, grab.Y), MouseButton.Left);
        test.Window.MouseMove(test.View(grab.X + 50, grab.Y - 30));
        test.Window.MouseMove(test.View(grab.X + 100, grab.Y - 60));
        using (var dragging = Frame(test))
        {
            Check.Equal(0, Count(dragging, test, box, IsBlue), "Raster move text: while dragging, the old place is empty");
            Check.That(Count(dragging, test, moved, IsBlue) > 20, "Raster move text: while dragging, the text follows the pointer");
        }

        test.Window.MouseUp(test.View(grab.X + 100, grab.Y - 60), MouseButton.Left);
        Check.That(test.Document.Marks[0].Points[0] == new DrawingPointF(120, 40) && test.HistoryEvents == 1, "Raster move text: release applies one move");
        using (var after = Frame(test))
        {
            Check.Equal(0, Count(after, test, box, IsBlue), "Raster move text: after release the old place stays empty");
            Check.That(Count(after, test, moved, IsBlue) > 20, "Raster move text: after release the exported text is at the new place");
        }
    }

    // An effect keeps hiding its original place for the whole drag; only the target is marked by a tint.
    private static void RasterModeMovesEffects()
    {
        foreach (var tool in new[] { EditorTool.Mosaic, EditorTool.Blur })
        {
            using var test = new Harness(Checkerboard());
            test.Document.Add(Annotation.Create(tool, [new DrawingPointF(20, 20), new DrawingPointF(80, 60)], Colors.Red, 4, false)!);
            bool Hidden(SKBitmap frame, int x, int y) => tool == EditorTool.Mosaic
                ? At(frame, test, x, y) == At(frame, test, x + 1, y)
                : At(frame, test, x, y).Red is > 60 and < 200;
            bool Source(SKBitmap frame, int x, int y) => At(frame, test, x, y).Red is < 5 or > 250;
            using (var before = Frame(test))
                Check.That(Hidden(before, 30, 30) && Hidden(before, 40, 50) && !Source(before, 30, 30), $"Raster move {tool}: setup — the area is covered");

            test.Window.MouseDown(test.View(50, 40), MouseButton.Left);
            test.Window.MouseMove(test.View(80, 70));
            test.Window.MouseMove(test.View(110, 100));
            using (var dragging = Frame(test))
            {
                Check.That(Hidden(dragging, 30, 30) && Hidden(dragging, 40, 50) && Hidden(dragging, 70, 55) && !Source(dragging, 30, 30),
                    $"Raster move {tool}: while dragging, the original place stays covered (no source pixels exposed)");
                var marked = At(dragging, test, 100, 100);
                Check.That(marked.Red is > 4 and < 250 && marked.Blue is > 4 and < 250, $"Raster move {tool}: while dragging, the new area is marked with a tint");
            }
            Check.That(test.HistoryEvents == 0, $"Raster move {tool}: nothing is recorded while dragging");

            test.Window.MouseUp(test.View(110, 100), MouseButton.Left);
            using (var after = Frame(test))
            {
                Check.That(!Hidden(after, 30, 30) && Source(after, 30, 30), $"Raster move {tool}: after release the old place shows the source again");
                Check.That(Hidden(after, 100, 100) && !Source(after, 100, 100), $"Raster move {tool}: after release the new area is covered");
            }
        }
    }

    private static void EscapeCancelsTheMove()
    {
        using var test = new Harness();
        test.Document.Add(Rectangle());
        var original = test.Document.Marks[0];
        test.Window.MouseDown(test.View(50, 70), MouseButton.Left);
        test.Window.MouseMove(test.View(80, 90));
        test.Window.MouseMove(test.View(110, 70));
        using (var dragging = Frame(test))
            Check.That(IsRed(At(dragging, test, 110, 70)) && !IsRed(At(dragging, test, 50, 70)), "Esc move: setup — the preview is moved");

        Check.That(test.Surface.HandleKey(Key.Escape), "Esc move: Esc during a drag is consumed");
        using (var cancelled = Frame(test))
            Check.That(IsRed(At(cancelled, test, 50, 70)) && !IsRed(At(cancelled, test, 110, 70)), "Esc move: the annotation is back at its place at once");
        test.Window.MouseMove(test.View(140, 90));
        test.Window.MouseUp(test.View(140, 90), MouseButton.Left);

        Check.That(ReferenceEquals(test.Document.Marks[0], original) && test.HistoryEvents == 0 && test.Document.Marks.Count == 1,
            "Esc move: releasing afterwards applies nothing and records no history");
        Check.Equal(0, test.Surface.SelectedIndex, "Esc move: the annotation stays selected");
        using (var released = Frame(test))
            Check.That(IsRed(At(released, test, 50, 70)) && !IsRed(At(released, test, 140, 70)), "Esc move: the picture stays at the original place");
        Check.That(test.Surface.HandleKey(Key.Escape) && test.Surface.SelectedIndex == -1, "Esc move: a second Esc clears the selection");
        Check.That(!test.Surface.HandleKey(Key.Escape), "Esc move: and a third has nothing to do");
    }

    private static void EscapeCancelsTheMoveInRasterMode()
    {
        using var test = new Harness();
        test.Document.Add(CornerMosaic());
        test.Document.Add(Rectangle());
        var original = test.Document.Marks[1];
        test.Window.MouseDown(test.View(50, 70), MouseButton.Left);
        test.Window.MouseMove(test.View(80, 80));
        test.Window.MouseMove(test.View(110, 70));
        Check.That(test.Surface.HandleKey(Key.Escape), "Esc raster: Esc is consumed");
        using (var cancelled = Frame(test))
            Check.That(IsRed(At(cancelled, test, 50, 70)) && !IsRed(At(cancelled, test, 110, 70)),
                "Esc raster: the original raster is shown again, nothing at the dragged place");
        test.Window.MouseUp(test.View(110, 70), MouseButton.Left);
        Check.That(ReferenceEquals(test.Document.Marks[1], original) && test.HistoryEvents == 0, "Esc raster: nothing is applied on release");
    }

    private static void OutsideClicksDeselect()
    {
        using var test = new Harness();
        test.Document.Add(Rectangle());
        var original = test.Document.Marks[0];
        test.Click(50, 70);
        Check.Equal(0, test.Surface.SelectedIndex, "Outside click: setup — selected");

        test.Click(-80, -60);
        Check.That(test.Surface.SelectedIndex == -1 && test.SelectionEvents == 2, "Outside click: a click on the empty canvas outside the image deselects");
        Check.That(ReferenceEquals(test.Document.Marks[0], original) && test.HistoryEvents == 0, "Outside click: nothing changes in the document");

        test.Click(50, 70);
        test.Drag(-80, -60, 60, 60);
        Check.That(test.Surface.SelectedIndex == -1 && ReferenceEquals(test.Document.Marks[0], original) && test.HistoryEvents == 0,
            "Outside click: a drag that starts outside the image deselects and moves nothing");

        test.Surface.SetTool(EditorTool.Rectangle);
        test.Click(-80, -60);
        Check.That(test.Document.Marks.Count == 1 && test.Surface.SelectedIndex == -1, "Outside click: drawing tools ignore clicks outside the image");
    }

    private static void HistoryWithASelection()
    {
        using var test = new Harness();
        test.Document.Add(Rectangle());
        test.Click(50, 70);
        Check.That(test.Surface.StepHistory(redo: false) && test.Surface.SelectedIndex == -1 && test.Surface.SelectedAnnotation is null && test.Document.Marks.Count == 0,
            "History selection: undo removes the annotation and nothing stays selected");
        Check.That(test.Surface.StepHistory(redo: true) && test.Surface.SelectedIndex == -1, "History selection: redo does not bring the selection back");
        using (var frame = Frame(test))
            Check.That(IsRed(At(frame, test, 50, 70)), "History selection: the restored annotation is drawn");

        test.Click(50, 70);
        Check.Equal(0, test.Surface.SelectedIndex, "History selection: setup — selected again");
        test.Document.Undo();
        test.Surface.InvalidateVisual();
        Check.That(test.Surface.SelectedIndex == -1 && test.Surface.SelectedAnnotation is null && !test.Surface.DeleteSelection() &&
            !test.Surface.ApplyStyleToSelection(Colors.Blue, 8),
            "History selection: an annotation removed behind the surface's back leaves no selection and no stale edits");
        using (var frame = Frame(test))
            Check.That(!IsRed(At(frame, test, 50, 70)), "History selection: rendering after that is safe and shows no annotation");
        test.Document.Redo();

        test.Click(50, 70);
        test.Drag(50, 70, 80, 90);
        test.Surface.StepHistory(redo: false);
        Check.That(test.Surface.SelectedIndex == -1 && test.Document.Marks[0].Points[0] == new DrawingPointF(50, 40), "History selection: undoing a move releases the selection");
    }

    private static void DocumentReplacedDuringMove()
    {
        using var test = new Harness();
        test.Document.Add(CornerMosaic());
        test.Document.Add(Rectangle());
        var first = test.Document.Marks.ToArray();
        using var other = EditorDocument.Open(TestImages.Png(200, 150, SKColors.White));
        other.Add(Rectangle());
        var otherMark = other.Marks[0];

        test.Window.MouseDown(test.View(50, 70), MouseButton.Left);
        test.Window.MouseMove(test.View(80, 80));
        test.Window.MouseMove(test.View(110, 70));
        test.Surface.SetDocument(other);
        test.Window.MouseMove(test.View(140, 90));
        using (var frame = Frame(test))
            Check.That(IsRed(At(frame, test, 50, 70)) && !IsRed(At(frame, test, 140, 70)), "Replace during move: the new document is drawn untouched");
        test.Window.MouseUp(test.View(140, 90), MouseButton.Left);

        Check.That(test.Surface.SelectedIndex == -1 && ReferenceEquals(other.Marks[0], otherMark) && other.Marks.Count == 1,
            "Replace during move: the drag does not touch the new document");
        Check.That(test.Document.Marks.Zip(first).All(pair => ReferenceEquals(pair.First, pair.Second)) && test.Document.Marks.Count == 2,
            "Replace during move: the old document is untouched too");
        test.Click(50, 70);
        Check.That(test.Surface.SelectedIndex == 0 && ReferenceEquals(test.Surface.SelectedAnnotation, otherMark), "Replace during move: the new document selects normally afterwards");
        test.Surface.SetDocument(test.Document);
    }

    private static void CachesAndFonts()
    {
        var text = new Annotation([new DrawingPointF(20, 100)], Colors.Blue, StrokeWidth: 30, Effect: EditorTool.Text, Text: "Hi");
        var first = AnnotationGeometry.TextBounds(text);
        Check.That(AnnotationGeometry.TextBounds(text) == first && AnnotationGeometry.TextBounds(text with { }) == first,
            "Cache: repeated text measurements give the same box");
        Check.That(AnnotationGeometry.TextBounds(text with { StrokeWidth = 60 }).Width > first.Width * 1.5f,
            "Cache: a changed annotation is measured again");
        Check.That(AnnotationGeometry.TextBounds(AnnotationGeometry.Translate(text, 10, 5)).X == first.X + 10, "Cache: a moved annotation is measured at its new place");
        Check.That(AnnotationGeometry.StepFontFamily.Length > 0 && AnnotationGeometry.StepTypeface is not null,
            "Step font: one resolved family name is shared by screen and export");
    }
}
