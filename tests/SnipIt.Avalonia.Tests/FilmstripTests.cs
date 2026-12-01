using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// Multi-selection rules of the film strip: plain click, Ctrl+click toggles, Shift+click selects a range.
internal static class FilmstripTests
{
    private static readonly string[] Items = ["a", "b", "c", "d", "e"];

    internal static void Run()
    {
        SinglesAndToggles();
        Ranges();
        ItemChanges();
        ContextAndBulk();
        OpeningMarksNothing();
    }

    private static FilmstripSelection Fresh()
    {
        var selection = new FilmstripSelection();
        selection.SetItems(Items);
        return selection;
    }

    private static string Marked(FilmstripSelection selection) => string.Concat(selection.Marked);

    private static void SinglesAndToggles()
    {
        var selection = Fresh();
        Check.That(selection.Count == 0 && Marked(selection) == "", "Filmstrip selection: nothing is marked at first");
        selection.Click(2, control: false, shift: false);
        Check.Equal("c", Marked(selection), "Filmstrip selection: a plain click marks only that item");
        selection.Click(4, control: true, shift: false);
        Check.Equal("ce", Marked(selection), "Filmstrip selection: Ctrl+click adds an item");
        selection.Click(2, control: true, shift: false);
        Check.Equal("e", Marked(selection), "Filmstrip selection: Ctrl+click on a marked item removes it");
        selection.Click(0, control: false, shift: false);
        Check.That(Marked(selection) == "a" && selection.IsMarked("a") && !selection.IsMarked("e"), "Filmstrip selection: a plain click replaces the selection");
        selection.Click(0, control: true, shift: false);
        Check.That(selection.Count == 0, "Filmstrip selection: Ctrl+click on the only marked item leaves nothing marked");
        selection.Click(9, control: false, shift: false);
        selection.Click(-1, control: true, shift: false);
        Check.That(selection.Count == 0, "Filmstrip selection: clicks outside the list are ignored");
    }

    private static void Ranges()
    {
        var selection = Fresh();
        selection.Click(1, control: false, shift: true);
        Check.Equal("b", Marked(selection), "Filmstrip selection: Shift+click without an anchor marks just that item");
        selection.Click(3, control: false, shift: true);
        Check.Equal("bcd", Marked(selection), "Filmstrip selection: Shift+click marks the range from the anchor");
        selection.Click(0, control: false, shift: true);
        Check.Equal("ab", Marked(selection), "Filmstrip selection: Shift+click again re-selects from the same anchor (backwards)");

        selection.Click(4, control: true, shift: false);
        selection.Click(2, control: true, shift: true);
        Check.Equal("abcde", Marked(selection), "Filmstrip selection: Ctrl+Shift+click adds the range from the last click");

        selection.Click(3, control: false, shift: false);
        Check.Equal("d", Marked(selection), "Filmstrip selection: a plain click after a range starts over");
    }

    private static void ItemChanges()
    {
        var selection = Fresh();
        selection.Click(1, control: false, shift: false);
        selection.Click(3, control: true, shift: false);
        selection.SetItems(["x", "b", "d", "y"]);
        Check.Equal("bd", Marked(selection), "Filmstrip selection: marked items that still exist stay marked when the list reloads");
        selection.Click(3, control: false, shift: true);
        Check.Equal("dy", Marked(selection), "Filmstrip selection: the anchor follows its item to the new position (range d to y)");
        selection.SetItems(["x", "z"]);
        Check.That(selection.Count == 0, "Filmstrip selection: deleted items drop out of the selection");
        selection.Click(1, control: false, shift: true);
        Check.Equal("z", Marked(selection), "Filmstrip selection: a lost anchor behaves like no anchor");
    }

    private static void ContextAndBulk()
    {
        var selection = Fresh();
        selection.EnsureMarked(2);
        Check.Equal("c", Marked(selection), "Filmstrip selection: a context menu on an unmarked item marks only it");
        selection.Click(4, control: true, shift: false);
        selection.EnsureMarked(4);
        Check.Equal("ce", Marked(selection), "Filmstrip selection: a context menu on a marked item keeps the whole selection");
        selection.EnsureMarked(0);
        Check.Equal("a", Marked(selection), "Filmstrip selection: a context menu on another item replaces the selection");
        selection.SelectAll();
        Check.That(selection.Count == 5 && Marked(selection) == "abcde", "Filmstrip selection: Select all marks every item in list order");
        selection.Clear();
        Check.That(selection.Count == 0, "Filmstrip selection: Clear unmarks everything");
        var empty = new FilmstripSelection();
        empty.SelectAll();
        empty.Click(0, control: false, shift: false);
        Check.That(empty.Count == 0 && empty.Marked.Count == 0, "Filmstrip selection: an empty list stays empty");
    }

    private static void OpeningMarksNothing()
    {
        var selection = Fresh();
        selection.Click(0, control: false, shift: false);
        selection.Anchor(2);
        Check.That(selection.Count == 0, "Filmstrip selection: opening an item (Anchor) leaves nothing marked");
        selection.Click(4, control: false, shift: true);
        Check.Equal("cde", Marked(selection), "Filmstrip selection: Shift+click after opening selects from the opened item");
        selection.Anchor(9);
        Check.That(selection.Count == 3, "Filmstrip selection: an Anchor outside the list changes nothing");
    }
}
