using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace SnipIt.Desktop;

// Dropping an image file anywhere on the window opens it.
internal sealed partial class EditorWindow
{
    internal static readonly string[] DroppableExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif"];

    internal static bool IsDroppableImage(string? path) =>
        path is not null && DroppableExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private void InitializeDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            var accept = !busy && DroppedImagePath(e) is not null;
            e.DragEffects = accept ? DragDropEffects.Copy : DragDropEffects.None;
            DropOverlay.IsVisible = accept;
            e.Handled = true;
        });
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropOverlay.IsVisible = false);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            DropOverlay.IsVisible = false;
            e.Handled = true;
            if (busy)
                return;
            if (DroppedImagePath(e) is not { } path)
            {
                SetStatus("Drop a PNG, JPG, BMP or GIF image.");
                return;
            }
            _ = RunAsync(() => OpenFileAsync(path));
        });
    }

    private static string? DroppedImagePath(DragEventArgs e) => e.DataTransfer.TryGetFiles() is { } files
        ? files.Select(file => file.TryGetLocalPath()).FirstOrDefault(IsDroppableImage) : null;

    internal async Task OpenFileAsync(string path)
    {
        ShowImage(await File.ReadAllBytesAsync(path, closing.Token));
    }
}
