using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;
using SnipIt.Desktop;
using DrawingPointF = System.Drawing.PointF;
using DrawingRectangle = System.Drawing.Rectangle;

namespace SnipIt.Avalonia.Tests;

// Drives a real EditorSurface in a headless window with synthetic pointer input; document points map to view points
// through the 100% layout (image centered in the 600 x 500 window).
internal static class SelectionTests
{
    private const int ImageWidth = 200;
    private const int ImageHeight = 150;

    internal sealed class Harness : IDisposable
    {
        internal Window Window { get; } = new() { Width = 600, Height = 500 };
        internal EditorSurface Surface { get; } = new() { Focusable = true };
        internal EditorDocument Document { get; private set; }
        internal int SelectionEvents { get; private set; }
        internal int HistoryEvents { get; private set; }

        internal Harness(byte[]? png = null)
        {
            Document = EditorDocument.Open(png ?? TestImages.Png(ImageWidth, ImageHeight, new SKColor(200, 200, 200)));
            Window.Content = Surface;
            Window.Show();
            Surface.SetDocument(Document);
            Surface.SetFit(false);
            Surface.SelectionChanged += () => SelectionEvents++;
            Surface.HistoryChanged += () => HistoryEvents++;
        }

        internal Point View(float x, float y) =>
            new((Surface.Bounds.Width - Document.Region.Width) / 2 + x - Document.Region.X,
                (Surface.Bounds.Height - Document.Region.Height) / 2 + y - Document.Region.Y);

        internal void Click(float x, float y)
        {
            Window.MouseDown(View(x, y), MouseButton.Left);
            Window.MouseUp(View(x, y), MouseButton.Left);
        }

        internal void Drag(float fromX, float fromY, float toX, float toY)
        {
            Window.MouseDown(View(fromX, fromY), MouseButton.Left);
            Window.MouseMove(View((fromX + toX) / 2, (fromY + toY) / 2));
            Window.MouseMove(View(toX, toY));
            Window.MouseUp(View(toX, toY), MouseButton.Left);
        }

        public void Dispose()
        {
            Window.Close();
            Document.Dispose();
        }
    }

    internal static void Run()
    {
        SelectAndClear();
        MoveIsOneUndoStep();
        DragOnEmptySpace();
        DeleteRestoresStacking();
        StyleChanges();
        StyleExceptions();
        SelectionResets();
        KeyboardInput();
        StepTool();
        PreviewMatchesExport();
    }

    private static Annotation Rectangle(float left = 50, float top = 40, float right = 130, float bottom = 100) =>
        Annotation.Create(EditorTool.Rectangle, [new DrawingPointF(left, top), new DrawingPointF(right, bottom)], Colors.Red, 4, false)!;

    private static Annotation Line(float y, float width = 4) =>
        Annotation.Create(EditorTool.Line, [new DrawingPointF(20, y), new DrawingPointF(180, y)], Colors.Red, width, false)!;

    private static void SelectAndClear()
    {
        using var test = new Harness();
        test.Document.Add(Rectangle());
        var original = test.Document.Marks[0];
        Check.Equal(-1, test.Surface.SelectedIndex, "Select: nothing is selected at first");

        test.Click(90, 70);
        Check.Equal(-1, test.Surface.SelectedIndex, "Select: clicking inside a rectangle (not on its outline) selects nothing");
        test.Click(50, 70);
        Check.That(test.Surface.SelectedIndex == 0 && ReferenceEquals(test.Surface.SelectedAnnotation, original),
            "Select: clicking the outline selects the annotation");
        Check.Equal(1, test.SelectionEvents, "Select: SelectionChanged fires once for the selection");
        Check.That(test.HistoryEvents == 0 && test.Document.Marks.Count == 1,
            "Select: selecting adds no history entry");

        test.Click(90, 70);
        Check.That(test.Surface.SelectedIndex == -1 && test.SelectionEvents == 2, "Select: clicking an empty spot clears the selection");

        test.Click(50, 70);
        Check.Equal(0, test.Surface.SelectedIndex, "Select: the annotation can be selected again");
        Check.That(test.Surface.HandleKey(Key.Escape) && test.Surface.SelectedIndex == -1, "Select: Esc clears the selection");
        Check.That(!test.Surface.HandleKey(Key.Escape), "Select: Esc without a selection is not consumed");
    }

    private static void MoveIsOneUndoStep()
    {
        using var test = new Harness();
        test.Document.Add(Rectangle());
        var original = test.Document.Marks[0];
        var undoDepthMarks = test.Document.Marks.Count;

        test.Window.MouseDown(test.View(50, 70), MouseButton.Left);
        test.Window.MouseMove(test.View(70, 90));
        Check.That(ReferenceEquals(test.Document.Marks[0], original) && test.HistoryEvents == 0,
            "Move: while dragging only the preview moves; the document is untouched");
        test.Window.MouseMove(test.View(80, 95));
        test.Window.MouseUp(test.View(80, 95), MouseButton.Left);

        var moved = test.Document.Marks[0];
        Check.That(test.Document.Marks.Count == undoDepthMarks && moved.Points[0] == new DrawingPointF(80, 65) &&
            moved.Points[2] == new DrawingPointF(160, 125), "Move: releasing applies the whole drag offset (30, 25)");
        Check.That(test.HistoryEvents == 1 && test.Surface.SelectedIndex == 0 && ReferenceEquals(test.Surface.SelectedAnnotation, moved),
            "Move: one history notification and the moved annotation stays selected");

        Check.That(test.Surface.StepHistory(redo: false) && ReferenceEquals(test.Document.Marks[0], original) &&
            test.Document.Marks.Count == 1, "Move: one undo puts the annotation back exactly");
        Check.That(test.Document.CanUndo && test.Surface.SelectedIndex == -1, "Move: the earlier edit is still there and the selection is released");
        Check.That(test.Surface.StepHistory(redo: true) && test.Document.Marks[0].Points[0] == new DrawingPointF(80, 65),
            "Move: redo moves it again");

        test.Click(80, 95);
        Check.That(test.Document.Marks[0].Points[0] == new DrawingPointF(80, 65) && test.HistoryEvents == 3,
            "Move: a click without dragging records nothing");
    }

    private static void DragOnEmptySpace()
    {
        using var test = new Harness();
        test.Document.Add(Rectangle());
        var original = test.Document.Marks[0];
        test.Click(50, 70);
        var events = test.HistoryEvents;

        test.Drag(160, 130, 190, 140);
        Check.That(ReferenceEquals(test.Document.Marks[0], original) && test.HistoryEvents == events,
            "Pan: dragging empty space changes no annotation");
        Check.Equal(0, test.Surface.SelectedIndex, "Pan: a drag on empty space keeps the selection (only a click clears it)");

        test.Window.MouseDown(test.View(90, 70), MouseButton.Left);
        test.Window.MouseUp(test.View(90, 70), MouseButton.Left);
        Check.Equal(-1, test.Surface.SelectedIndex, "Pan: a click on empty space clears the selection");
    }

    private static void DeleteRestoresStacking()
    {
        using var test = new Harness();
        test.Document.Add(Line(30));
        test.Document.Add(Line(70));
        test.Document.Add(Line(110));
        var before = test.Document.Marks.ToArray();

        test.Click(100, 70);
        Check.Equal(1, test.Surface.SelectedIndex, "Delete: the middle annotation is selected");
        Check.That(test.Surface.DeleteSelection() && test.Document.Marks.Count == 2 && test.Surface.SelectedIndex == -1,
            "Delete: DeleteSelection removes it and clears the selection");
        Check.That(!test.Surface.DeleteSelection(), "Delete: nothing selected means nothing to delete");
        Check.That(test.Surface.StepHistory(redo: false) && test.Document.Marks.Zip(before).All(pair => ReferenceEquals(pair.First, pair.Second)) &&
            test.Document.Marks.Count == 3, "Delete: undo restores the annotation at its original stacking index");
        Check.That(test.Surface.StepHistory(redo: true) && test.Document.Marks.Count == 2 &&
            ReferenceEquals(test.Document.Marks[0], before[0]) && ReferenceEquals(test.Document.Marks[1], before[2]), "Delete: redo removes it again");
    }

    private static void StyleChanges()
    {
        using var test = new Harness();
        test.Document.Add(Line(30));
        var original = test.Document.Marks[0];
        test.Click(100, 30);
        var events = test.HistoryEvents;

        Check.That(!test.Surface.ApplyStyleToSelection(null, null) && !test.Surface.ApplyStyleToSelection(Colors.Red, 4),
            "Style: values equal to the current ones change nothing");
        Check.That(test.Surface.ApplyStyleToSelection(Colors.Blue, 10), "Style: a new color and width are applied");
        var changed = test.Document.Marks[0];
        Check.That(changed.Color == Colors.Blue && changed.StrokeWidth == 10 && changed.Points[0] == original.Points[0] &&
            test.Surface.SelectedIndex == 0 && ReferenceEquals(test.Surface.SelectedAnnotation, changed) && test.HistoryEvents == events + 1,
            "Style: replaced in place, one history step, still selected");
        Check.That(test.Surface.ApplyStyleToSelection(Colors.Green, null) && test.Document.Marks[0].StrokeWidth == 10 &&
            test.Document.Marks[0].Color == Colors.Green, "Style: color alone keeps the width");
        Check.That(test.Surface.ApplyStyleToSelection(null, 2) && test.Document.Marks[0].Color == Colors.Green &&
            test.Document.Marks[0].StrokeWidth == 2, "Style: width alone keeps the color");
        test.Surface.StepHistory(redo: false);
        test.Surface.StepHistory(redo: false);
        test.Surface.StepHistory(redo: false);
        Check.That(ReferenceEquals(test.Document.Marks[0], original) && test.Document.Marks.Count == 1,
            "Style: three undos restore the original annotation");
    }

    private static void StyleExceptions()
    {
        using var test = new Harness();
        test.Document.Add(Annotation.Create(EditorTool.Mosaic, [new DrawingPointF(20, 20), new DrawingPointF(80, 60)], Colors.Red, 4, false)!);
        test.Document.Add(new Annotation([new DrawingPointF(100, 100)], Colors.Red, StrokeWidth: 20, Effect: EditorTool.Text, Text: "Hi"));
        test.Document.Add(Annotation.Create(EditorTool.Highlight, [new DrawingPointF(20, 130), new DrawingPointF(120, 130)], Colors.Red, 4, false)!);
        test.Document.Add(Annotation.CreateStep(new DrawingPointF(160, 40), Colors.Red, 4, 1));
        var marks = test.Document.Marks.ToArray();
        var events = test.HistoryEvents;

        test.Click(50, 40);
        Check.Equal(0, test.Surface.SelectedIndex, "Style: the mosaic is selected");
        Check.That(!test.Surface.ApplyStyleToSelection(Colors.Blue, 12) && ReferenceEquals(test.Document.Marks[0], marks[0]),
            "Style: a mosaic ignores color and width");

        var textBounds = AnnotationGeometry.TextBounds(marks[1]);
        test.Click(textBounds.X + textBounds.Width / 2, textBounds.Y + textBounds.Height / 2);
        Check.Equal(1, test.Surface.SelectedIndex, "Style: the text is selected");
        Check.That(!test.Surface.ApplyStyleToSelection(null, 12) && ReferenceEquals(test.Document.Marks[1], marks[1]),
            "Style: text ignores a width change");
        Check.That(test.Surface.ApplyStyleToSelection(Colors.Blue, 12) && test.Document.Marks[1].Color == Colors.Blue &&
            test.Document.Marks[1].StrokeWidth == 20 && test.Document.Marks[1].Text == "Hi" && test.Surface.SelectedIndex == 1 &&
            test.HistoryEvents == events + 1, "Style: text takes a new color and keeps its size and content");
        Check.That(!test.Surface.ApplyStyleToSelection(Colors.Blue, 12) && test.HistoryEvents == events + 1,
            "Style: the same text color again changes nothing");

        test.Click(70, 130);
        Check.Equal(2, test.Surface.SelectedIndex, "Style: the highlighter is selected");
        Check.That(test.Surface.ApplyStyleToSelection(Colors.Blue, 10) && test.Document.Marks[2].Color == marks[2].Color &&
            test.Document.Marks[2].StrokeWidth == 45, "Style: the highlighter keeps its color and scales the width like a new stroke");

        test.Click(160, 40);
        Check.Equal(3, test.Surface.SelectedIndex, "Style: the marker is selected");
        Check.That(test.Surface.ApplyStyleToSelection(Colors.Blue, 8) && test.Document.Marks[3].Color == Colors.Blue &&
            test.Document.Marks[3].StrokeWidth == 8 && test.Document.Marks[3].Text == "1" && test.HistoryEvents == events + 3,
            "Style: a marker takes color and width and keeps its number");
    }

    private static void SelectionResets()
    {
        using var test = new Harness();
        test.Document.Add(Rectangle());
        test.Click(50, 70);
        Check.That(test.Surface.SelectedIndex == 0, "Reset: setup — selected");
        test.Surface.SetTool(EditorTool.Rectangle);
        Check.That(test.Surface.SelectedIndex == -1 && test.Surface.SelectedAnnotation is null, "Reset: changing the tool clears the selection");

        test.Surface.SetTool(EditorTool.None);
        test.Click(50, 70);
        using var other = EditorDocument.Open(TestImages.Png(ImageWidth, ImageHeight, SKColors.White));
        other.Add(Rectangle());
        test.Surface.SetDocument(other);
        Check.Equal(-1, test.Surface.SelectedIndex, "Reset: replacing the document clears the selection");

        test.Click(50, 70);
        Check.That(test.Surface.SelectedIndex == 0, "Reset: the new document can be selected");
        test.Surface.SetDocument(test.Document);
        Check.Equal(-1, test.Surface.SelectedIndex, "Reset: switching back also starts without a selection");

        test.Surface.SetTool(EditorTool.Crop);
        test.Click(50, 70);
        Check.Equal(-1, test.Surface.SelectedIndex, "Reset: other tools never select annotations");
    }

    private static void KeyboardInput()
    {
        using var test = new Harness();
        test.Document.Add(Rectangle());
        test.Document.Add(Line(120));
        test.Click(50, 70);
        Check.That(test.Surface.HandleKey(Key.Delete) && test.Document.Marks.Count == 1, "Keys: Delete removes the selection");
        test.Surface.StepHistory(redo: false);
        test.Click(50, 70);
        Check.That(test.Surface.HandleKey(Key.Back) && test.Document.Marks.Count == 1, "Keys: Backspace removes the selection");
        Check.That(!test.Surface.HandleKey(Key.Delete) && !test.Surface.HandleKey(Key.A), "Keys: Delete without a selection and other keys are not consumed");

        test.Surface.StepHistory(redo: false);
        test.Click(50, 70);
        test.Surface.Focus();
        test.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        Check.That(test.Document.Marks.Count == 1, "Keys: a Delete key event reaches the focused surface");
    }

    private static void StepTool()
    {
        using var test = new Harness();
        test.Surface.SelectedColor = Colors.Blue;
        test.Surface.SelectedWidth = 8;
        test.Surface.SetTool(EditorTool.Step);
        test.Click(40, 40);
        test.Click(100, 40);
        test.Click(160, 40);
        Check.That(test.Document.Marks.Select(mark => mark.Text).SequenceEqual(["1", "2", "3"]) &&
            test.Document.Marks.All(mark => mark.Color == Colors.Blue && mark.StrokeWidth == 8 && mark.Effect == EditorTool.Step),
            "Step tool: each click places the next number with the current color and width");
        Check.That(test.Document.Marks[1].Points[0] == new DrawingPointF(100, 40) && test.HistoryEvents == 3 &&
            test.Surface.Tool == EditorTool.Step, "Step tool: placed at the click point, one history step per marker, tool stays active");

        test.Surface.SetTool(EditorTool.None);
        test.Click(100, 40);
        Check.That(test.Surface.SelectedIndex == 1 && test.Surface.DeleteSelection(), "Step tool: a marker can be selected and deleted");
        test.Surface.SetTool(EditorTool.Step);
        test.Click(100, 100);
        Check.That(test.Document.Marks[^1].Text == "4", "Step tool: after deleting 2 the next marker is 4");

        test.Surface.StepHistory(redo: false);
        Check.That(test.Document.Marks.Select(mark => mark.Text).SequenceEqual(["1", "3"]), "Step tool: undoing marker 4 leaves the remaining markers numbered");

        test.Surface.StepHistory(redo: false);
        Check.That(test.Document.Marks.Select(mark => mark.Text).SequenceEqual(["1", "2", "3"]), "Step tool: undoing the delete restores marker 2 in place");
    }

    private static void PreviewMatchesExport()
    {
        using var test = new Harness();
        test.Document.Add(Annotation.CreateStep(new DrawingPointF(100, 70), Color.FromRgb(234, 49, 64), 8, 12));
        test.Document.Add(Annotation.CreateStep(new DrawingPointF(40, 40), Colors.White, 4, 3));
        test.Window.UpdateLayout();
        Check.That(!test.Document.UseRasterPreview, "Preview: markers render through the vector path");

        var frame = test.Window.CaptureRenderedFrame();
        Check.That(frame is not null, "Preview: the headless window renders a frame");
        using var stream = new MemoryStream();
        frame!.Save(stream, new PngBitmapEncoderOptions());
        using var screen = TestImages.Decode(stream.ToArray());
        using var exported = TestImages.Decode(test.Document.Export(test.Document.Region));
        var origin = test.View(0, 0);
        var onScreen = screen.GetPixel((int)origin.X + 100, (int)origin.Y + 89);
        Check.That(onScreen.Red > 220 && onScreen.Green < 70 && onScreen.Blue < 80, "Preview: the marker is visible on screen with its fill color");

        foreach (var (name, x, y, half) in new[] { ("two-digit marker", 100, 70, 26), ("light marker", 40, 40, 14) })
        {
            var different = 0;
            var total = 0;
            for (var dy = -half; dy <= half; dy++)
                for (var dx = -half; dx <= half; dx++)
                {
                    var a = screen.GetPixel((int)origin.X + x + dx, (int)origin.Y + y + dy);
                    var b = exported.GetPixel(x + dx, y + dy);
                    total++;
                    if (Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue) > 150)
                        different++;
                }
            Console.WriteLine($"  preview vs export, {name}: {different}/{total} pixels differ");
            Check.That(different * 100 < total * 4, $"Preview: the {name} on screen matches the exported pixels (under 4% differ)");
        }
    }
}
