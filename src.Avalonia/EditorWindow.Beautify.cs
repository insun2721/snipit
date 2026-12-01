using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace SnipIt.Desktop;

// Beautify for sharing: a side panel picks a style, the canvas shows the dressed-up picture, and copy / save use it while it is on.
// The edited image underneath is never changed; the history keeps what was there before.
internal sealed partial class EditorWindow
{
    internal static readonly TimeSpan BeautifyDebounce = TimeSpan.FromMilliseconds(120);
    // The preview is rendered from a copy of the capture with this long side; the saved picture uses the original.
    internal const int BeautifyPreviewSide = 1280;
    private const int BeautifyThumbnailSide = 260;

    // The edited image as pixels plus the smaller copies the preview and the preset thumbnails are drawn from.
    // Freed only after every background job that reads it has finished.
    private sealed class BeautifySession
    {
        private readonly object gate = new();
        private readonly List<Task> work = [];
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool disposed;

        internal int Width { get; set; }
        internal int Height { get; set; }
        internal SKBitmap? Source { get; private set; }
        internal SKBitmap? Preview { get; private set; }
        internal SKBitmap? Thumbnail { get; private set; }
        internal Task Ready => ready.Task;
        internal CancellationTokenSource Cancel { get; } = new();
        internal CancellationTokenSource? RenderCancel { get; set; }
        internal List<WriteableBitmap> Thumbnails { get; set; } = [];

        internal void Track(Task task)
        {
            lock (gate)
            {
                work.RemoveAll(item => item.IsCompleted);
                work.Add(task);
            }
        }

        // Starts a job that reads the pixels, unless the session is already gone; the pixels outlive every job started here.
        internal Task<T>? TryRun<T>(Func<T> job, CancellationToken token)
        {
            lock (gate)
            {
                if (disposed)
                    return null;
                var task = Task.Run(job, token);
                work.RemoveAll(item => item.IsCompleted);
                work.Add(task);
                return task;
            }
        }

        internal bool Install(SKBitmap source, SKBitmap preview, SKBitmap thumbnail)
        {
            lock (gate)
            {
                if (disposed)
                    return false;
                (Source, Preview, Thumbnail) = (source, preview, thumbnail);
            }
            ready.TrySetResult();
            return true;
        }

        internal void Dispose()
        {
            Task[] pending;
            lock (gate)
            {
                disposed = true;
                pending = [.. work.Where(item => !item.IsCompleted)];
            }
            Cancel.Cancel();
            RenderCancel?.Cancel();
            ready.TrySetCanceled();
            if (pending.Length == 0)
                Free();
            else
                _ = Task.WhenAll(pending).ContinueWith(_ => Free(), TaskScheduler.Default);
        }

        private void Free()
        {
            lock (gate)
            {
                Source?.Dispose();
                if (!ReferenceEquals(Preview, Source))
                    Preview?.Dispose();
                if (!ReferenceEquals(Thumbnail, Preview))
                    Thumbnail?.Dispose();
                (Source, Preview, Thumbnail) = (null, null, null);
            }
            foreach (var bitmap in Thumbnails)
                bitmap.Dispose();
            RenderCancel?.Dispose();
            Cancel.Dispose();
        }
    }

    private BeautifySession? beautifySession;
    private BeautifyPanel? beautifyPanel;
    private WriteableBitmap? beautifyShown;
    private bool beautifyOn;
    private bool beautifyApplying;
    private bool beautifyStyleUnsaved;
    private int beautifyRendersStarted;
    private int beautifyRendersShown;
    private int beautifyOutputRenders;
    private int beautifyOutputActive;
    private int beautifyOutputPeak;
    private ClipboardState beautifyPriorStatus;
    private bool beautifyClipboardTouched;
    // Explicit copies and saves of the dressed-up picture render one at a time.
    private readonly SemaphoreSlim beautifyOutputGate = new(1, 1);

    // Thrown when the picture a copy or save was working on went away (a new capture replaced it); the person has moved on.
    internal sealed class BeautifyDiscardedException() : OperationCanceledException("The beautified picture is no longer open.");

    internal bool BeautifyActive => beautifyOn;
    internal BeautifyPanel? BeautifyPanelView => beautifyPanel;
    internal Border BeautifyPreviewLayer => BeautifyLayer;
    internal Bitmap? BeautifyPreviewBitmap => beautifyShown;
    internal bool BeautifyReady => beautifySession?.Ready.IsCompletedSuccessfully == true;
    internal int BeautifyRendersStarted => beautifyRendersStarted;
    internal int BeautifyRendersShown => beautifyRendersShown;
    // Renders at the original size (copy and save) and the most that ever ran at once.
    internal int BeautifyOutputRenders => beautifyOutputRenders;
    internal int BeautifyOutputPeak => beautifyOutputPeak;
    internal Task<byte[]> BeautifyOutputAsync(string? format = null) => OutputPngAsync(format);
    internal BeautifyStyle BeautifyStyleInUse => beautifyPanel?.Style ?? preferences.LastBeautifyStyle;

    private void InitializeBeautify()
    {
        var command = platform.MacOS ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control;
        BeautifyItem.InputGesture = new Avalonia.Input.KeyGesture(Avalonia.Input.Key.B, command);
        BeautifyItem.Click += (_, _) =>
        {
            ToggleBeautify();
            UpdateBeautifyControls();
        };
    }

    internal void ToggleBeautify() => SetBeautify(!beautifyOn);

    internal void SetBeautify(bool on)
    {
        if (on == beautifyOn)
            return;
        if (on)
            StartBeautify();
        else
            StopBeautify(restoreStatus: true);
    }

    private void UpdateBeautifyControls()
    {
        BeautifyItem.IsEnabled = !busy && Surface.Document is not null;
        BeautifyItem.IsChecked = beautifyOn;
    }

    private BeautifyPanel EnsureBeautifyPanel()
    {
        if (beautifyPanel is { } existing)
            return existing;
        var panel = new BeautifyPanel(preferences.LastBeautifyStyle) { IsVisible = false };
        panel.StyleChanged += OnBeautifyStyleChanged;
        panel.CloseRequested += () => SetBeautify(false);
        BeautifyHost.Child = panel;
        beautifyPanel = panel;
        return panel;
    }

    private void StartBeautify()
    {
        if (busy || Surface.Document is not { } document)
            return;
        FinishInlineText(apply: true);
        // Automatic copying is paused while the picture is dressed up: it would render the original-size picture again for
        // every change. Copy or Ctrl+C puts the result on the clipboard when the person asks for it.
        beautifyPriorStatus = ClipboardStatus == ClipboardState.UpToDate ? ClipboardState.UpToDate : ClipboardState.Hidden;
        autoCopy.Cancel();
        beautifyClipboardTouched = false;
        // Annotations are edited on the original, so the editing tools step aside before the picture is dressed up.
        beautifyApplying = true;
        try
        {
            if (Surface.Tool != EditorTool.None)
                SelectTool(EditorTool.None);
        }
        finally { beautifyApplying = false; }
        var region = Surface.ExportRegion;
        var session = new BeautifySession { Width = region.Width, Height = region.Height };
        beautifySession = session;
        beautifyOn = true;

        var panel = EnsureBeautifyPanel();
        panel.SetStyle(preferences.LastBeautifyStyle);
        panel.SetImageSize(region.Width, region.Height);
        panel.ClearThumbnails();
        panel.SetOutput(null, panel.Style);
        panel.IsVisible = true;
        BeautifyHost.Width = BeautifyPanel.PanelWidth;
        BeautifyBusy.IsVisible = true;
        BeautifyImage.Source = null;
        BeautifyLayer.IsVisible = true;
        ZoomBar.IsVisible = false;
        UpdateBeautifyControls();
        _ = LoadBeautifySourceAsync(session, document, region);
    }

    // restoreStatus: bring back the clipboard chip (not needed when the document is being replaced). Leaving never copies.
    private void StopBeautify(bool restoreStatus)
    {
        if (!beautifyOn)
            return;
        beautifyOn = false;
        var session = beautifySession;
        beautifySession = null;
        if (beautifyPanel is { } panel)
        {
            panel.IsVisible = false;
            panel.ClearThumbnails();
            if (preferences.LastBeautifyStyle != panel.Style)
            {
                preferences.LastBeautifyStyle = panel.Style;
                beautifyStyleUnsaved = true;
            }
        }
        BeautifyHost.Width = 0;
        BeautifyLayer.IsVisible = false;
        BeautifyImage.Source = null;
        beautifyShown?.Dispose();
        beautifyShown = null;
        ZoomBar.IsVisible = Surface.Document is not null;
        session?.Dispose();
        SaveBeautifyStyle();
        UpdateBeautifyControls();
        if (restoreStatus)
            SetClipboardStatus(beautifyClipboardTouched ? ClipboardState.Hidden : beautifyPriorStatus);
    }

    private void SaveBeautifyStyle()
    {
        if (!beautifyStyleUnsaved)
            return;
        beautifyStyleUnsaved = !SavePreferences();
    }

    // Called when the window closes: nothing may keep reading pixels, and the last style is stored.
    private void ReleaseBeautify()
    {
        if (beautifyOn && beautifyPanel is { } panel && preferences.LastBeautifyStyle != panel.Style)
        {
            preferences.LastBeautifyStyle = panel.Style;
            beautifyStyleUnsaved = true;
        }
        beautifyOn = false;
        beautifySession?.Dispose();
        beautifySession = null;
        BeautifyImage.Source = null;
        beautifyShown?.Dispose();
        beautifyShown = null;
        SaveBeautifyStyle();
    }

    // The export of the edited image runs off the UI thread; the document stays alive until it is done.
    private async Task LoadBeautifySourceAsync(BeautifySession session, EditorDocument document, System.Drawing.Rectangle region)
    {
        var token = session.Cancel.Token;
        var work = Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            SKBitmap? source = null, preview = null, thumbnail = null;
            try
            {
                source = SKBitmap.Decode(document.Export(region)) ?? throw new InvalidDataException("Could not read the edited image.");
                token.ThrowIfCancellationRequested();
                preview = Shrink(source, BeautifyPreviewSide) ?? source;
                thumbnail = Shrink(preview, BeautifyThumbnailSide) ?? preview;
                if (!session.Install(source, preview, thumbnail))
                    throw new OperationCanceledException(token);
            }
            catch
            {
                if (!ReferenceEquals(thumbnail, preview) && !ReferenceEquals(thumbnail, source))
                    thumbnail?.Dispose();
                if (!ReferenceEquals(preview, source))
                    preview?.Dispose();
                source?.Dispose();
                throw;
            }
        }, CancellationToken.None);
        exports.RemoveAll(item => item.Work.IsCompleted);
        exports.Add((document, work));
        session.Track(work);
        try
        {
            await work;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(session, beautifySession))
            {
                ShowError("beautify", exception);
                SetBeautify(false);
            }
            return;
        }
        if (!ReferenceEquals(session, beautifySession))
            return;
        UpdateBeautifyOutput(session);
        RequestBeautifyPreview(immediate: true);
        session.Track(LoadBeautifyThumbnailsAsync(session));
    }

    private static SKBitmap? Shrink(SKBitmap source, int longSide)
    {
        var longest = Math.Max(source.Width, source.Height);
        if (longest <= longSide)
            return null;
        var factor = longSide / (double)longest;
        var info = new SKImageInfo(Math.Max(1, (int)Math.Round(source.Width * factor)), Math.Max(1, (int)Math.Round(source.Height * factor)),
            SKColorType.Bgra8888, SKAlphaType.Premul);
        return source.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell));
    }

    private void UpdateBeautifyOutput(BeautifySession session)
    {
        if (beautifyPanel is not { } panel)
            return;
        panel.SetOutput(BeautifyGeometry.Plan(session.Width, session.Height, panel.Style, panel.Style.Scale), panel.Style);
    }

    private void OnBeautifyStyleChanged(BeautifyStyle style)
    {
        if (beautifySession is not { } session)
            return;
        if (preferences.LastBeautifyStyle != style)
        {
            preferences.LastBeautifyStyle = style;
            beautifyStyleUnsaved = true;
        }
        UpdateBeautifyOutput(session);
        RequestBeautifyPreview(immediate: false);
    }

    // Newest request wins: the previous render is canceled, and a burst of changes is collapsed by the debounce.
    private void RequestBeautifyPreview(bool immediate)
    {
        if (beautifySession is not { } session || beautifyPanel is not { } panel)
            return;
        var source = new CancellationTokenSource();
        var previous = session.RenderCancel;
        session.RenderCancel = source;
        previous?.Cancel();
        previous?.Dispose();
        session.Track(RenderBeautifyPreviewAsync(session, panel.Style, source.Token, immediate));
    }

    private async Task RenderBeautifyPreviewAsync(BeautifySession session, BeautifyStyle style, CancellationToken token, bool immediate)
    {
        try
        {
            if (!immediate)
                await Task.Delay(BeautifyDebounce, token);
            await session.Ready.WaitAsync(token);
            Interlocked.Increment(ref beautifyRendersStarted);
            var bitmap = await Task.Run(() => RenderToBitmap(session.Preview!, style, 1, session.Width, token), token);
            if (token.IsCancellationRequested || !ReferenceEquals(session, beautifySession))
            {
                bitmap.Dispose();
                return;
            }
            var old = beautifyShown;
            beautifyShown = bitmap;
            BeautifyImage.Source = bitmap;
            BeautifyBusy.IsVisible = false;
            old?.Dispose();
            beautifyRendersShown++;
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            ErrorLog.Write("beautify preview", exception);
            ShowError("Could not render the preview.");
        }
    }

    private async Task LoadBeautifyThumbnailsAsync(BeautifySession session)
    {
        var token = session.Cancel.Token;
        try
        {
            var thumbnails = await Task.Run(() =>
            {
                var rendered = new List<WriteableBitmap>();
                try
                {
                    foreach (var preset in BeautifyStyle.Presets)
                    {
                        token.ThrowIfCancellationRequested();
                        rendered.Add(RenderToBitmap(session.Thumbnail!, preset.Style, 1, session.Width, token));
                    }
                    return rendered;
                }
                catch
                {
                    foreach (var bitmap in rendered)
                        bitmap.Dispose();
                    throw;
                }
            }, token);
            if (token.IsCancellationRequested || !ReferenceEquals(session, beautifySession) || beautifyPanel is not { } panel)
            {
                foreach (var bitmap in thumbnails)
                    bitmap.Dispose();
                return;
            }
            session.Thumbnails = thumbnails;
            for (var index = 0; index < thumbnails.Count; index++)
                panel.SetThumbnail(index, thumbnails[index]);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            ErrorLog.Write("beautify thumbnails", exception);
        }
    }

    // Skia draws straight into the bitmap's memory, so the picture needs no intermediate copy or encoding.
    private static WriteableBitmap RenderToBitmap(SKBitmap source, BeautifyStyle style, float scale, int referenceWidth, CancellationToken token)
    {
        var plan = BeautifyGeometry.Plan(source.Width, source.Height, style, scale, referenceWidth);
        var target = new WriteableBitmap(new PixelSize(plan.Width, plan.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        try
        {
            using var framebuffer = target.Lock();
            if (framebuffer.Format != PixelFormat.Bgra8888 || framebuffer.AlphaFormat != AlphaFormat.Premul)
                throw new NotSupportedException("Unexpected bitmap pixel format.");
            using var wrapper = new SKBitmap();
            if (!wrapper.InstallPixels(new SKImageInfo(plan.Width, plan.Height, SKColorType.Bgra8888, SKAlphaType.Premul), framebuffer.Address, framebuffer.RowBytes))
                throw new InvalidOperationException("Could not render the preview.");
            BeautifyRenderer.RenderInto(wrapper, source, style, plan, flatten: false, token);
            return target;
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }

    // What Copy and Save put out: the dressed-up picture while beautify is on, the edited image otherwise.
    // format: the file format when saving (a transparent background is put on white for JPEG and BMP).
    private async Task<byte[]> OutputPngAsync(string? format = null)
    {
        if (!beautifyOn || beautifySession is not { } session || beautifyPanel is not { } panel)
            return Surface.Document!.Export(Surface.ExportRegion);
        var document = Surface.Document!;
        var style = panel.Style;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(closing.Token, session.Cancel.Token);
        var token = linked.Token;
        try
        {
            await session.Ready.WaitAsync(token);
            await beautifyOutputGate.WaitAsync(token);
            try
            {
                var flatten = format is not null && BeautifyOutput.IsOpaqueFormat(format) && BeautifyOutput.HasTransparentBackground(style);
                var plan = BeautifyOutput.PlanFor(session.Source!, style);
                var source = session.Source!;
                var work = session.TryRun(() =>
                {
                    var running = Interlocked.Increment(ref beautifyOutputActive);
                    int peak;
                    while ((peak = beautifyOutputPeak) < running && Interlocked.CompareExchange(ref beautifyOutputPeak, running, peak) != peak) { }
                    Interlocked.Increment(ref beautifyOutputRenders);
                    try { return BeautifyOutput.RenderPng(source, style, flatten, token); }
                    finally { Interlocked.Decrement(ref beautifyOutputActive); }
                }, token) ?? throw new BeautifyDiscardedException();
                if (plan.ScaleReduced)
                    ShowInfo(string.Format(UiLanguage.Get("Output is limited to 8192 px, so the scale was lowered to {0}×."), plan.Scale.ToString("0.0#")));
                if (flatten)
                    ShowInfo("Transparent background is saved on white in this format.");
                return await work;
            }
            finally
            {
                beautifyOutputGate.Release();
            }
        }
        catch (OperationCanceledException) when (!closing.IsCancellationRequested)
        {
            // Beautify ended while this was under way: the same picture still open gets its plain image, a replaced one is dropped.
            if (ReferenceEquals(Surface.Document, document))
                return document.Export(Surface.ExportRegion);
            throw new BeautifyDiscardedException();
        }
    }

    // The save dialog only knows the format after the file is chosen.
    private byte[] FlattenForFile(byte[] png, string name)
    {
        if (!beautifyOn || beautifyPanel is not { } panel || !BeautifyOutput.HasTransparentBackground(panel.Style) || !BeautifyOutput.IsOpaqueFormat(name))
            return png;
        ShowInfo("Transparent background is saved on white in this format.");
        return BeautifyOutput.FlattenOnWhite(png);
    }
}
