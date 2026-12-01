namespace SnipIt.Desktop;

// Click, Ctrl+click (toggle) and Shift+click (range) selection over an ordered list of paths.
internal sealed class FilmstripSelection
{
    private readonly HashSet<string> marked = new(StringComparer.Ordinal);
    private IReadOnlyList<string> items = [];
    private int anchor = -1;

    internal int Count => marked.Count;

    internal IReadOnlyList<string> Marked => items.Where(marked.Contains).ToArray();

    internal bool IsMarked(string path) => marked.Contains(path);

    // Keeps the selection for paths that still exist.
    internal void SetItems(IReadOnlyList<string> paths)
    {
        var anchorPath = anchor >= 0 && anchor < items.Count ? items[anchor] : null;
        items = paths;
        marked.IntersectWith(paths);
        anchor = anchorPath is null ? -1 : paths.ToList().IndexOf(anchorPath);
    }

    internal void Click(int index, bool control, bool shift)
    {
        if (index < 0 || index >= items.Count)
            return;
        if (shift && anchor >= 0 && anchor < items.Count)
        {
            if (!control)
                marked.Clear();
            for (var position = Math.Min(anchor, index); position <= Math.Max(anchor, index); position++)
                marked.Add(items[position]);
            return;
        }
        if (control)
        {
            if (!marked.Remove(items[index]))
                marked.Add(items[index]);
        }
        else
        {
            marked.Clear();
            marked.Add(items[index]);
        }
        anchor = index;
    }

    // Opening an item marks nothing but is where a following Shift+click starts its range.
    internal void Anchor(int index)
    {
        if (index < 0 || index >= items.Count)
            return;
        marked.Clear();
        anchor = index;
    }

    // A context menu on an unmarked item acts on that item alone; on a marked item it acts on the whole selection.
    internal void EnsureMarked(int index)
    {
        if (index >= 0 && index < items.Count && !marked.Contains(items[index]))
            Click(index, control: false, shift: false);
    }

    internal void SelectAll()
    {
        marked.UnionWith(items);
        anchor = items.Count > 0 ? 0 : -1;
    }

    internal void Clear()
    {
        marked.Clear();
        anchor = -1;
    }
}
