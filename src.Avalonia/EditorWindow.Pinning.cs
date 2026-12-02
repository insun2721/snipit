namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private readonly List<PinnedImageWindow> pinnedImages = [];
    internal bool HasPinnedImages => pinnedImages.Count != 0;
    internal event Action? LastPinClosed;

    private Task PinCurrentImageAsync()
    {
        if (Surface.Document is { } document)
            ShowPinnedImage(gifPlayback?.Data ?? document.Export(Surface.ExportRegion), preserveGif: gifPlayback is not null);
        return Task.CompletedTask;
    }

    internal Task PinClipboardImageAsync() => RunAsync(async () =>
    {
        if (await ReadClipboardImageAsync() is { } bytes)
            ShowPinnedImage(bytes);
        else
            ShowEditor();
    });

    private void ShowPinnedImage(byte[] bytes, bool preserveGif = false)
    {
        var screen = IsVisible ? Screens.ScreenFromWindow(this) : Screens.Primary;
        var pin = new PinnedImageWindow(bytes, screen, pinnedImages.Count % 8 * 22,
            owner => CopyImageAsync(bytes, owner),
            () =>
            {
                if (busy)
                    throw new InvalidOperationException(UiLanguage.Get("Finish the current SnipIt action first."));
                ShowImage(bytes, preserveGif);
                ShowEditor();
            },
            owner => SaveImageAsync(bytes, owner: owner, gif: preserveGif));
        pin.Closed += (_, _) =>
        {
            pinnedImages.Remove(pin);
            ClosePinsItem.IsEnabled = HasPinnedImages;
            if (!HasPinnedImages && !closing.IsCancellationRequested)
                LastPinClosed?.Invoke();
        };
        pinnedImages.Add(pin);
        try { pin.Show(); }
        catch
        {
            pin.Close();
            throw;
        }
        ClosePinsItem.IsEnabled = true;
    }

    internal void ClosePinnedImages()
    {
        foreach (var pin in pinnedImages.ToArray())
            pin.Close();
    }
}
