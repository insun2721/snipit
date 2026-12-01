using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using SkiaSharp;

namespace SnipIt.Desktop;

internal sealed class CaptureHistoryThumbnail : Image
{
    private int revision;

    public CaptureHistoryThumbnail()
    {
        AttachedToVisualTree += (_, _) => RefreshPreview();
        DetachedFromVisualTree += (_, _) => ReleasePreview();
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree())
                RefreshPreview();
        };
    }

    private void ReleasePreview()
    {
        revision++;
        var previous = Source as Bitmap;
        Source = null;
        previous?.Dispose();
    }

    internal async void RefreshPreview()
    {
        ReleasePreview();
        if (DataContext is not CaptureHistory.Entry entry)
            return;

        var expected = revision;
        var label = entry.ToString();
        AutomationProperties.SetName(this, label);
        ToolTip.SetTip(this, label);
        var bitmap = await Task.Run(() => Decode(entry.Path));
        if (expected != revision || !this.IsAttachedToVisualTree())
        {
            bitmap?.Dispose();
            return;
        }
        Source = bitmap;
    }

    private static Bitmap? Decode(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var stream = new SKManagedStream(file, false);
            using var codec = SKCodec.Create(stream);
            if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
                return null;

            file.Position = 0;
            return codec.Info.Width * 184L >= codec.Info.Height * 360L
                ? Bitmap.DecodeToWidth(file, Math.Min(360, codec.Info.Width))
                : Bitmap.DecodeToHeight(file, Math.Min(184, codec.Info.Height));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
