using System.Runtime.CompilerServices;
using Avalonia.Threading;

namespace SnipIt.Desktop;

internal enum ClipboardState
{
    Hidden,
    Copying,
    UpToDate
}

// Keeps the clipboard in step with the edited image: 300 ms after the last edit it is exported on a worker thread and
// placed on the clipboard from the UI thread. A newer edit cancels the older work.
internal sealed partial class EditorWindow
{
    internal static readonly TimeSpan AutoCopyDelay = TimeSpan.FromMilliseconds(300);

    private readonly SemaphoreSlim clipboardGate = new(1, 1);
    private AutoCopyScheduler autoCopy = null!;
    private readonly List<(EditorDocument Document, Task Work)> exports = [];
    private bool loadingDocument;
    private int editSignature;

    // Tests replace the export to control how long it runs, and watch when a replaced document is finally disposed.
    internal Func<EditorDocument, System.Drawing.Rectangle, byte[]> Exporter { get; set; } = (document, region) => document.Export(region);
    internal event Action<EditorDocument>? DocumentDisposed;

    // Clipboard state shown in the top bar; later steps can drive it through SetClipboardStatus.
    internal ClipboardState ClipboardStatus { get; private set; }

    private void InitializeAutoCopy()
    {
        autoCopy = new AutoCopyScheduler(AutoCopyDelay, () => preferences.AutoCopyEdits && Surface.Document is not null && !beautifyOn, AutoCopyAsync);
        autoCopy.PhaseChanged += phase =>
        {
            if (Dispatcher.UIThread.CheckAccess())
                ApplyAutoCopyPhase(phase);
            else
                Dispatcher.UIThread.Post(() => ApplyAutoCopyPhase(phase));
        };
    }

    private void ApplyAutoCopyPhase(AutoCopyPhase phase) => SetClipboardStatus(phase switch
    {
        AutoCopyPhase.Pending => ClipboardState.Copying,
        AutoCopyPhase.Done => ClipboardState.UpToDate,
        _ => ClipboardState.Hidden
    });

    internal void SetClipboardStatus(ClipboardState state)
    {
        ClipboardStatus = state;
        // Automatic copying is paused while beautify is on, so the chip stays out of sight; leaving shows what is still true.
        if (beautifyOn)
            beautifyClipboardTouched = true;
        ClipboardChip.IsVisible = state != ClipboardState.Hidden && Surface.Document is not null && !beautifyOn;
        ClipboardDot.Classes.Set("copying", state == ClipboardState.Copying);
        var text = UiLanguage.Get(state == ClipboardState.Copying ? "Copying…" : "Clipboard up to date");
        ClipboardStatusText.Text = text;
        Avalonia.Controls.ToolTip.SetTip(ClipboardChip, text);
        Avalonia.Automation.AutomationProperties.SetName(ClipboardChip, text);
    }

    private int CurrentSignature()
    {
        if (Surface.Document is not { } document)
            return 0;
        var hash = new HashCode();
        hash.Add(RuntimeHelpers.GetHashCode(document));
        hash.Add(document.Region);
        foreach (var mark in document.Marks)
            hash.Add(RuntimeHelpers.GetHashCode(mark));
        return hash.ToHashCode();
    }

    private void MarkClipboardBaseline() => editSignature = CurrentSignature();

    // Called for every document or region event; only a real change of the exported image schedules a copy.
    private void NoteEdit()
    {
        if (loadingDocument || Surface.Document is null)
            return;
        var signature = CurrentSignature();
        if (signature == editSignature)
            return;
        editSignature = signature;
        autoCopy.Notify();
    }

    // The document is only read here; a concurrent edit makes the result stale, and the edit's own Notify cancels it.
    // The export uses the confirmed region, so an unapplied crop area never reaches the clipboard.
    private async Task<bool> AutoCopyAsync(CancellationToken token)
    {
        // A wait that ended just as the window closed must not start an export on a document that is being released.
        if (closing.IsCancellationRequested || Surface.Document is not { } document)
            return false;
        var region = document.Region;
        var exporter = Exporter;
        var export = Task.Run(() => exporter(document, region), CancellationToken.None);
        exports.RemoveAll(item => item.Work.IsCompleted);
        exports.Add((document, export));
        byte[] bytes;
        try
        {
            bytes = await export.WaitAsync(token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return false;
        }
        token.ThrowIfCancellationRequested();
        try
        {
            await CopyImageAsync(bytes, token);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
        return true;
    }

    // Replaced documents are disposed after every export that may still be reading them has finished.
    private void ReleaseDocument(EditorDocument document)
    {
        exports.RemoveAll(item => item.Work.IsCompleted);
        var running = exports.Where(item => ReferenceEquals(item.Document, document)).Select(item => item.Work).ToArray();
        if (running.Length == 0)
            DisposeDocument(document);
        else
            _ = Task.WhenAll(running).ContinueWith(_ => Dispatcher.UIThread.Post(() => DisposeDocument(document)), TaskScheduler.Default);
    }

    private void DisposeDocument(EditorDocument document)
    {
        document.Dispose();
        DocumentDisposed?.Invoke(document);
    }
}
