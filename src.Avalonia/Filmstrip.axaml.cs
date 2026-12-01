using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace SnipIt.Desktop;

internal enum FilmstripFailure
{
    Delete,
    Reveal
}

internal sealed class FilmstripTile : Border
{
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
    private readonly MenuItem deleteItem = new();
    private readonly MenuItem revealItem = new();
    // A plain click opens the capture when the button is released, so pressing and dragging it out does not open it.
    private bool plainPress;
    private Point pressedAt;

    internal CaptureHistory.Entry? Entry => DataContext as CaptureHistory.Entry;

    private Filmstrip? Owner => this.FindAncestorOfType<Filmstrip>();

    public FilmstripTile()
    {
        Classes.Add("filmTile");
        Width = 108;
        Height = 74;
        Margin = new Thickness(0, 0, 8, 0);
        BorderThickness = new Thickness(2);
        CornerRadius = new CornerRadius(8);
        ClipToBounds = true;
        Cursor = HandCursor;
        Child = new CaptureHistoryThumbnail { Stretch = Stretch.Uniform };
        revealItem.Header = UiLanguage.Get("Show in folder");
        var menu = new ContextMenu();
        menu.Items.Add(deleteItem);
        menu.Items.Add(revealItem);
        ContextMenu = menu;
        menu.Opening += (_, _) =>
        {
            if (Entry is { } entry && Owner is { } owner)
            {
                owner.PrepareContext(entry);
                var label = UiLanguage.Get("Delete");
                deleteItem.Header = owner.Selection.Count > 1 ? $"{label} ({owner.Selection.Count})" : label;
                revealItem.IsEnabled = owner.Selection.Count <= 1;
            }
        };
        deleteItem.Click += (_, _) => Owner?.DeleteMarked();
        revealItem.Click += (_, _) =>
        {
            if (Entry is { } entry)
                Owner?.Reveal(entry);
        };
        AttachedToVisualTree += (_, _) => UpdateState();
        DataContextChanged += (_, _) => UpdateState();
        PointerPressed += (_, e) =>
        {
            plainPress = false;
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && Entry is { } entry && Owner is { } owner)
            {
                var plain = !e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Meta) &&
                    !e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                if (plain)
                {
                    plainPress = true;
                    pressedAt = e.GetPosition(this);
                }
                else
                    owner.TilePressed(entry, e.KeyModifiers);
                e.Handled = true;
            }
        };
        PointerMoved += (_, e) =>
        {
            if (plainPress && DragExport.ExceedsThreshold(pressedAt, e.GetPosition(this)))
                plainPress = false;
        };
        PointerReleased += (_, e) =>
        {
            var open = plainPress && !DragExport.ExceedsThreshold(pressedAt, e.GetPosition(this));
            plainPress = false;
            if (open && Entry is { } entry && Owner is { } owner)
            {
                owner.TilePressed(entry, KeyModifiers.None);
                e.Handled = true;
            }
        };
        PointerCaptureLost += (_, _) => plainPress = false;
    }

    internal void UpdateState()
    {
        var entry = Entry;
        var owner = Owner;
        Classes.Set("marked", entry is not null && owner?.Selection.IsMarked(entry.Path) == true);
        Classes.Set("open", entry is not null && owner?.OpenPath == entry.Path);
    }
}

internal sealed partial class Filmstrip : UserControl
{
    private CaptureHistory.Entry[] entries = [];
    private bool confirmingClear;
    private string? openPath;
    private Flyout? deleteFlyout;
    private Button? deleteConfirm;
    private Button? deleteCancel;
    private TextBlock? deleteQuestion;
    private IReadOnlyList<string> pendingDelete = [];

    internal FilmstripSelection Selection { get; } = new();

    internal event Action<CaptureHistory.Entry>? OpenRequested;
    internal event Action? ToggleRequested;
    internal event Action<IReadOnlyList<string>>? Deleted;
    internal event Action<FilmstripFailure, string>? Failed;

    internal string? OpenPath
    {
        get => openPath;
        set
        {
            openPath = value;
            RefreshTiles();
        }
    }

    internal bool IsExpanded
    {
        get => ExpandedView.IsVisible;
        set
        {
            ExpandedView.IsVisible = value;
            CollapsedView.IsVisible = !value;
        }
    }

    internal int EntryCount => entries.Length;
    internal bool DeleteConfirmationOpen => deleteFlyout?.IsOpen == true;
    internal Button? DeleteConfirmButton => deleteConfirm;
    internal Button? DeleteCancelButton => deleteCancel;

    // "Ctrl" or the macOS command key in the selection hint.
    internal void SetModifierName(string modifier) =>
        ToolTip.SetTip(Strip, string.Format(UiLanguage.Get("{0}+click or Shift+click to select several"), modifier));

    public Filmstrip()
    {
        InitializeComponent();
        CollapseButton.Click += (_, _) => ToggleRequested?.Invoke();
        ExpandButton.Click += (_, _) => ToggleRequested?.Invoke();
        ToolTip.SetTip(CollapseButton, UiLanguage.Get("Hide recent captures") + " (F)");
        ToolTip.SetTip(ExpandButton, UiLanguage.Get("Show recent captures") + " (F)");
        SetModifierName("Ctrl");
        ClearButton.Click += (_, _) =>
        {
            if (!confirmingClear)
            {
                confirmingClear = true;
                ClearButton.Content = UiLanguage.Get("Confirm delete all");
                return;
            }
            DeletePaths(entries.Select(entry => entry.Path).ToArray());
        };
        ClearButton.LostFocus += (_, _) => ResetClearConfirmation();
        Strip.PointerWheelChanged += (_, e) =>
        {
            if (Strip.FindDescendantOfType<ScrollViewer>() is { } viewer && e.KeyModifiers == KeyModifiers.None)
            {
                viewer.Offset = new Vector(Math.Max(0, viewer.Offset.X - e.Delta.Y * 80), 0);
                e.Handled = true;
            }
        };
        IsExpanded = true;
        SetEntries([]);
    }

    internal void SetEntries(IReadOnlyList<CaptureHistory.Entry> captures)
    {
        entries = captures.ToArray();
        Selection.SetItems(entries.Select(entry => entry.Path).ToArray());
        Strip.ItemsSource = entries;
        EmptyText.IsVisible = entries.Length == 0;
        ClearButton.IsVisible = entries.Length > 0;
        ResetClearConfirmation();
        RefreshTiles();
    }

    internal void RefreshPreview(CaptureHistory.Entry entry)
    {
        foreach (var thumbnail in Strip.GetVisualDescendants().OfType<CaptureHistoryThumbnail>())
            if (thumbnail.DataContext is CaptureHistory.Entry item && item.Path == entry.Path)
                thumbnail.RefreshPreview();
    }

    internal void TilePressed(CaptureHistory.Entry entry, KeyModifiers modifiers)
    {
        var index = Array.FindIndex(entries, item => item.Path == entry.Path);
        var control = modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta);
        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        if (!control && !shift)
        {
            Selection.Anchor(index);
            RefreshTiles();
            OpenRequested?.Invoke(entry);
            return;
        }
        Selection.Click(index, control, shift);
        RefreshTiles();
        Focus();
    }

    internal void PrepareContext(CaptureHistory.Entry entry)
    {
        Selection.EnsureMarked(Array.FindIndex(entries, item => item.Path == entry.Path));
        RefreshTiles();
    }

    // One capture goes at once; several ask first, next to the strip.
    internal void DeleteMarked()
    {
        var paths = Selection.Marked;
        if (paths.Count < 2)
        {
            DeletePaths(paths);
            return;
        }
        pendingDelete = paths;
        if (deleteFlyout is null)
        {
            deleteQuestion = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 220 };
            deleteConfirm = new Button { Content = UiLanguage.Get("Delete"), HorizontalAlignment = HorizontalAlignment.Stretch };
            var cancel = deleteCancel = new Button { Content = UiLanguage.Get("Cancel"), HorizontalAlignment = HorizontalAlignment.Stretch };
            deleteFlyout = new Flyout
            {
                Placement = PlacementMode.TopEdgeAlignedLeft,
                Content = new StackPanel { Spacing = 8, Children = { deleteQuestion, new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"),
                    ColumnSpacing = 6, Children = { deleteConfirm, cancel } } } }
            };
            Grid.SetColumn(cancel, 1);
            deleteConfirm.Click += (_, _) =>
            {
                deleteFlyout.Hide();
                DeletePaths(pendingDelete);
            };
            cancel.Click += (_, _) => deleteFlyout.Hide();
        }
        deleteQuestion!.Text = string.Format(UiLanguage.Get("Delete {0} captures?"), paths.Count);
        deleteFlyout.ShowAt(Strip);
    }

    internal void Reveal(CaptureHistory.Entry entry)
    {
        try { FileReveal.Show(entry.Path); }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Failed?.Invoke(FilmstripFailure.Reveal, exception.Message);
        }
    }

    private void DeletePaths(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return;
        var deleted = new List<string>();
        string? error = null;
        foreach (var path in paths)
        {
            try
            {
                CaptureHistory.Delete(entries.FirstOrDefault(entry => entry.Path == path) ?? new CaptureHistory.Entry(path, default));
                deleted.Add(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                error = exception.Message;
            }
        }
        Selection.Clear();
        Deleted?.Invoke(deleted);
        if (error is not null)
            Failed?.Invoke(FilmstripFailure.Delete, error);
    }

    private void RefreshTiles()
    {
        foreach (var tile in Strip.GetVisualDescendants().OfType<FilmstripTile>())
            tile.UpdateState();
    }

    private void ResetClearConfirmation()
    {
        confirmingClear = false;
        ClearButton.Content = UiLanguage.Get("Delete all");
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
            return;
        // Only marked captures are deleted; an opened capture is never marked by opening it.
        if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Delete && Selection.Count > 0)
        {
            DeleteMarked();
            e.Handled = true;
        }
        else if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta && e.Key == Key.A)
        {
            Selection.SelectAll();
            RefreshTiles();
            e.Handled = true;
        }
        else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Escape && Selection.Count > 0)
        {
            Selection.Clear();
            RefreshTiles();
            e.Handled = true;
        }
    }
}
