using Avalonia.Media;
using SkiaSharp;
using SnipIt.Desktop;
using DrawingRectangle = System.Drawing.Rectangle;
using PointF = System.Drawing.PointF;

namespace SnipIt.Avalonia.Tests;

internal static class EditHistoryTests
{
    private static readonly DrawingRectangle Full = new(0, 0, 100, 80);

    internal static void Run()
    {
        InsertRemoveReplaceOrder();
        MixedSequence();
        RedoDiscardedByNewEdit();
        InvalidIndexes();
        CopiesOnStore();
        InvalidImages();
    }

    private static Annotation Line(float x, Color color) =>
        Annotation.Create(EditorTool.Line, [new PointF(x, 5), new PointF(x, 40)], color, 3, false)!;

    private static (Annotation[] Marks, DrawingRectangle Region) Snapshot(EditorDocument document) =>
        (document.Marks.ToArray(), document.Region);

    private static bool Same((Annotation[] Marks, DrawingRectangle Region) expected, EditorDocument document) =>
        expected.Region == document.Region && expected.Marks.Length == document.Marks.Count &&
        expected.Marks.Zip(document.Marks).All(pair => ReferenceEquals(pair.First, pair.Second));

    private static void InsertRemoveReplaceOrder()
    {
        using var document = EditorDocument.Open(TestImages.Png(100, 80, SKColors.White));
        document.Add(Line(10, Colors.Red));
        document.Add(Line(20, Colors.Green));
        document.Add(Line(30, Colors.Blue));
        var third = document.Marks[2];
        var second = document.Marks[1];
        Check.That(document.IndexOf(second) == 1 && document.IndexOf(Line(99, Colors.Red)) == -1,
            "History: IndexOf finds an annotation by reference");

        document.RemoveAt(1);
        Check.That(document.Marks.Count == 2 && ReferenceEquals(document.Marks[1], third), "History: RemoveAt closes the gap");
        document.Undo();
        Check.That(document.Marks.Count == 3 && ReferenceEquals(document.Marks[1], second) && ReferenceEquals(document.Marks[2], third),
            "History: undoing a removal restores the original stacking index");
        document.Redo();
        Check.That(document.Marks.Count == 2 && ReferenceEquals(document.Marks[1], third), "History: redo removes again");
        document.Undo();

        document.RemoveAt(0);
        document.Undo();
        Check.That(document.IndexOf(second) == 1 && document.Marks[0].Points[0].X == 10, "History: removal at the bottom restores to the bottom");

        var before = document.Marks[1];
        document.Replace(1, Line(55, Colors.Green));
        Check.That(document.Marks.Count == 3 && document.Marks[1].Points[0].X == 55 && document.Marks[0].Points[0].X == 10,
            "History: Replace swaps the annotation in place");
        document.Undo();
        Check.That(ReferenceEquals(document.Marks[1], before), "History: undoing a replacement restores the previous annotation");
        document.Redo();
        Check.That(document.Marks[1].Points[0].X == 55, "History: redo reapplies the replacement");
    }

    private static void MixedSequence()
    {
        using var document = EditorDocument.Open(TestImages.Png(100, 80, SKColors.White));
        var states = new List<(Annotation[] Marks, DrawingRectangle Region)> { Snapshot(document) };

        document.Add(Line(10, Colors.Red)); states.Add(Snapshot(document));
        document.Add(Line(20, Colors.Green)); states.Add(Snapshot(document));
        document.Add(Line(30, Colors.Blue)); states.Add(Snapshot(document));
        document.RemoveAt(0); states.Add(Snapshot(document));
        document.Crop(new DrawingRectangle(5, 5, 60, 50)); states.Add(Snapshot(document));
        document.Replace(1, Line(40, Colors.Black)); states.Add(Snapshot(document));
        document.Add(Line(50, Colors.Red)); states.Add(Snapshot(document));
        document.RemoveAt(1); states.Add(Snapshot(document));
        document.Crop(Full); states.Add(Snapshot(document));

        for (var step = states.Count - 1; step > 0; step--)
        {
            Check.That(Same(states[step], document), $"History: state {step} matches before undoing it");
            Check.That(document.Undo(), $"History: undo from state {step}");
        }
        Check.That(Same(states[0], document) && !document.CanUndo && document.CanRedo, "History: full undo returns to the opened state");

        for (var step = 1; step < states.Count; step++)
        {
            Check.That(document.Redo(), $"History: redo to state {step}");
            Check.That(Same(states[step], document), $"History: state {step} restored by redo (order, content, region)");
        }
        Check.That(!document.CanRedo && document.CanUndo, "History: redo stack is empty after replaying everything");
    }

    private static void RedoDiscardedByNewEdit()
    {
        foreach (var edit in new (string Name, Action<EditorDocument> Apply)[]
        {
            ("Add", document => document.Add(Line(70, Colors.Red))),
            ("RemoveAt", document => document.RemoveAt(0)),
            ("Replace", document => document.Replace(0, Line(71, Colors.Red))),
            ("Crop", document => document.Crop(new DrawingRectangle(1, 1, 50, 50)))
        })
        {
            using var document = EditorDocument.Open(TestImages.Png(100, 80, SKColors.White));
            document.Add(Line(10, Colors.Red));
            document.Add(Line(20, Colors.Red));
            document.Undo();
            Check.That(document.CanRedo, $"History: redo available before a new {edit.Name}");
            edit.Apply(document);
            Check.That(!document.CanRedo && !document.Redo(), $"History: new {edit.Name} discards the redo branch");
        }
    }

    private static void InvalidIndexes()
    {
        using var document = EditorDocument.Open(TestImages.Png(100, 80, SKColors.White));
        document.Add(Line(10, Colors.Red));
        Check.Throws<ArgumentOutOfRangeException>(() => document.RemoveAt(1), "History: RemoveAt past the end is rejected");
        Check.Throws<ArgumentOutOfRangeException>(() => document.RemoveAt(-1), "History: RemoveAt with a negative index is rejected");
        Check.Throws<ArgumentOutOfRangeException>(() => document.Replace(5, Line(1, Colors.Red)), "History: Replace past the end is rejected");
        Check.That(document.Marks.Count == 1, "History: rejected edits leave the annotations untouched");
    }

    private static void CopiesOnStore()
    {
        using var document = EditorDocument.Open(TestImages.Png(100, 80, SKColors.White));
        document.Add(Line(10, Colors.Red));
        var points = new List<PointF> { new(0, 0), new(30, 30) };
        document.Replace(0, new Annotation(points, Colors.Blue));
        points[1] = new PointF(99, 99);
        Check.That(document.Marks[0].Points[1] == new PointF(30, 30), "History: Replace copies the annotation points");
    }

    private static void InvalidImages()
    {
        foreach (var (name, bytes) in new (string, byte[])[]
        {
            ("garbage bytes", [1, 2, 3, 4]),
            ("empty data", []),
            ("truncated PNG", TestImages.Png(40, 40, SKColors.Red).Take(30).ToArray())
        })
        {
            try
            {
                using var document = EditorDocument.Open(bytes);
                Check.That(false, $"Open: {name} is rejected");
            }
            catch (InvalidDataException exception)
            {
                Check.Equal("Could not open this image.", exception.Message, $"Open: {name} reports one user-facing message");
            }
        }
    }
}
