using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Shape = Avalonia.Controls.Shapes.Shape;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace SnipIt.Desktop;

// Where a recording goes after Stop: play it, trim the ends, then copy, save or drag it out as a GIF file. Encoding runs in
// the background and is cancellable. The frames are the ones the recording already holds; closing the window lets them go.
internal sealed class GifPreviewWindow : Window
{
    private const int MaxPreviewWidth = 1280;
    private const double MinFrameMilliseconds = 20;

    private readonly GifClip clip;
    private readonly DesktopPreferences preferences;
    private readonly Func<DateTime> clock;
    private readonly Image stageImage = new() { Stretch = Stretch.Uniform };
    private readonly Image chipImage = new() { Stretch = Stretch.UniformToFill, Width = 56, Height = 40 };
    private readonly ShapePath playIcon = new() { Width = 20, Height = 20, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock frameText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 96, TextAlignment = TextAlignment.Right };
    private readonly TextBlock startText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 36, TextAlignment = TextAlignment.Right };
    private readonly TextBlock endText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 36, TextAlignment = TextAlignment.Right };
    private readonly TextBlock infoText = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock totalText = new() { Classes = { "hint" } };
    private readonly TextBlock statusText = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly TextBlock progressText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ProgressBar progressBar = new() { VerticalAlignment = VerticalAlignment.Center, MinHeight = 6 };
    private readonly Grid progressRow;
    private readonly Border confirmBar;
    private readonly Grid rangeBar = new() { Height = 6, Margin = new Thickness(10, 2) };
    private readonly Border rangeBefore = new() { CornerRadius = new CornerRadius(3, 0, 0, 3) };
    private readonly Border rangeKept = new();
    private readonly Border rangeAfter = new() { CornerRadius = new CornerRadius(0, 3, 3, 0) };
    private readonly TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly IDisposable? closingRegistration;
    private IDisposable? timer;
    private CancellationTokenSource? encoding;
    private readonly GifFrameCache cache;
    private Bitmap? chipBitmap;
    private byte[]? encoded;
    private string? tempPath;
    private bool syncing;
    private bool busy;
    private bool delivered;
    private bool forceClose;
    private bool closed;
    private PointerPressedEventArgs? pressed;
    private Point pressedAt;
    private Task<string?>? prepared;
    private bool dragging;
    private bool pointerDown;

    internal GifClip Recorded => clip;
    internal int CurrentIndex { get; private set; }
    internal bool IsPlaying { get; private set; }
    internal bool IsBusy => busy;
    internal bool Delivered => delivered;
    internal string? LastSavedPath { get; private set; }
    internal string StatusMessage => statusText.IsVisible ? statusText.Text ?? "" : "";
    internal bool StatusIsError { get; private set; }
    internal string InfoMessage => infoText.Text ?? "";
    internal bool EncodingVisible => progressRow.IsVisible;
    internal bool ConfirmVisible => confirmBar.IsVisible;
    internal Image StageImage => stageImage;
    internal (double Before, double Kept, double After) RangeWeights => rangeBar.ColumnDefinitions.Count == 3
        ? (rangeBar.ColumnDefinitions[0].Width.Value, rangeBar.ColumnDefinitions[1].Width.Value, rangeBar.ColumnDefinitions[2].Width.Value)
        : (0, 0, 0);
    internal Border DragChip { get; }
    internal Button PlayButton { get; } = new() { Classes = { "quick" }, MinWidth = 40, MinHeight = 34 };
    internal Button CopyButton { get; } = new() { Classes = { "quick", "primary" }, MinHeight = 34 };
    internal Button SaveButton { get; } = new() { Classes = { "quick" }, MinHeight = 34 };
    internal Button SaveAsButton { get; } = new() { Classes = { "quick" }, MinHeight = 34 };
    internal Button CloseButton { get; } = new() { Classes = { "quick" }, MinHeight = 34 };
    internal Button CancelEncodingButton { get; } = new() { Classes = { "quick" } };
    internal Button ConfirmCloseButton { get; } = new() { Classes = { "quick", "primary" } };
    internal Button KeepOpenButton { get; } = new() { Classes = { "quick" } };
    internal Slider FrameSlider { get; } = NewSlider("Current frame");
    internal Slider StartSlider { get; } = NewSlider("Trim start");
    internal Slider EndSlider { get; } = NewSlider("Trim end");

    // Frames of a finished recording are in memory; a fresh result comes from Completion once the window has closed.
    internal Task Completion => completion.Task;

    // Tests replace these three to run without the system clipboard, a file dialog or a real drag.
    internal Func<string, Task>? FileClipboardWriter { get; set; }
    internal Func<string, Task<GifSaveTarget?>>? SavePicker { get; set; }
    internal Func<Visual, string, PointerPressedEventArgs, Task<DragDropEffects>> FileDragStarter { get; set; } = DragExport.StartFileForResultAsync;

    // Open is only called once the GIF is ready, so a cancelled encoding never creates or empties a file; Delete removes the
    // file again if writing it failed.
    internal sealed record GifSaveTarget(Func<Task<Stream>> Open, string Name, string? Path, Func<Task>? Delete = null);

    internal int FramesCached => cache.Count;
    internal int FrameCacheCapacity => cache.Capacity;
    internal int UiThreadDecodes => cache.UiThreadDecodes;

    internal GifPreviewWindow(IReadOnlyList<GifFrame> frames, DesktopPreferences preferences, Func<DateTime>? clock = null,
        CancellationToken closing = default)
    {
        clip = new GifClip(frames);
        cache = new GifFrameCache(clip, MaxPreviewWidth, GifFrameCache.LimitBytes);
        this.preferences = preferences;
        this.clock = clock ?? (() => DateTime.Now);

        Title = UiLanguage.Get("GIF preview");
        Classes.Add("themed");
        UseAccentToken();
        Width = Math.Clamp(clip.Width + 80, 640, 960);
        Height = Math.Clamp(clip.Height + 330, 540, 760);
        MinWidth = 600;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        AutomationProperties.SetName(this, UiLanguage.Get("GIF preview"));

        var stage = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, BorderThickness = new Thickness(1), Child = stageImage }
            .Themed(Border.BackgroundProperty, "SurfaceSoftBrush").Themed(Border.BorderBrushProperty, "DividerBrush");

        playIcon.Themed(Shape.FillProperty, "InkBrush");
        PlayButton.Content = playIcon;
        frameText.Classes.Add("hint");
        var transport = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10,
            Children = { PlayButton, FrameSlider, frameText } };
        Grid.SetColumn(FrameSlider, 1);
        Grid.SetColumn(frameText, 2);

        rangeBefore.Themed(Border.BackgroundProperty, "DividerBrush");
        rangeKept.Themed(Border.BackgroundProperty, "AccentBrush");
        rangeAfter.Themed(Border.BackgroundProperty, "DividerBrush");
        rangeBar.Children.Add(rangeBefore);
        rangeBar.Children.Add(rangeKept);
        rangeBar.Children.Add(rangeAfter);
        Grid.SetColumn(rangeKept, 1);
        Grid.SetColumn(rangeAfter, 2);
        var trim = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            ColumnSpacing = 10 };
        AddTrimRow(trim, 1, "Trim start", StartSlider, startText);
        AddTrimRow(trim, 2, "Trim end", EndSlider, endText);
        Grid.SetColumn(rangeBar, 1);
        trim.Children.Add(rangeBar);

        progressRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10, IsVisible = false,
            Children = { progressText, progressBar, CancelEncodingButton } };
        Grid.SetColumn(progressBar, 1);
        Grid.SetColumn(CancelEncodingButton, 2);

        var confirmText = new TextBlock { Text = UiLanguage.Get("This GIF has not been saved or copied. Close it anyway?"),
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        confirmBar = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8), BorderThickness = new Thickness(1), IsVisible = false,
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8,
                Children = { confirmText, ConfirmCloseButton, KeepOpenButton }
            }
        }.Themed(Border.BackgroundProperty, "AccentWashBrush").Themed(Border.BorderBrushProperty, "AccentBorderBrush");
        Grid.SetColumn(ConfirmCloseButton, 1);
        Grid.SetColumn(KeepOpenButton, 2);

        chipImage.Margin = new Thickness(0);
        DragChip = new Border
        {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(6, 4),
            Cursor = new Cursor(StandardCursorType.DragCopy),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children =
                {
                    new Border { CornerRadius = new CornerRadius(4), ClipToBounds = true, Child = chipImage },
                    new TextBlock { Text = UiLanguage.Get("Drag to another app"), Classes = { "hint" }, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        }.Themed(Border.BackgroundProperty, "ControlBgBrush").Themed(Border.BorderBrushProperty, "ControlBorderBrush");
        ToolTip.SetTip(DragChip, UiLanguage.Get("Drag the GIF into another app"));
        AutomationProperties.SetName(DragChip, UiLanguage.Get("Drag to another app"));

        CopyButton.Content = UiLanguage.Get("Copy");
        SaveButton.Content = UiLanguage.Get("Save");
        SaveAsButton.Content = UiLanguage.Get("Save as…");
        CloseButton.Content = UiLanguage.Get("Close");
        CancelEncodingButton.Content = UiLanguage.Get("Cancel");
        ConfirmCloseButton.Content = UiLanguage.Get("Close anyway");
        KeepOpenButton.Content = UiLanguage.Get("Keep it open");
        progressText.Text = UiLanguage.Get("Making the GIF…");
        ToolTip.SetTip(CopyButton, $"{UiLanguage.Get("Copy")} ({(OperatingSystem.IsMacOS() ? "⌘C" : "Ctrl+C")})");
        ToolTip.SetTip(SaveButton, $"{UiLanguage.Get("Save")} ({(OperatingSystem.IsMacOS() ? "⌘S" : "Ctrl+S")})");
        foreach (var button in new[] { CopyButton, SaveButton, SaveAsButton, CloseButton, CancelEncodingButton, ConfirmCloseButton, KeepOpenButton })
            AutomationProperties.SetName(button, button.Content as string ?? "");

        var actions = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { CopyButton, SaveButton, SaveAsButton, DragChip } };
        actions.Children.Add(left);
        actions.Children.Add(CloseButton);
        Grid.SetColumn(CloseButton, 1);
        CloseButton.VerticalAlignment = VerticalAlignment.Top;

        var below = new StackPanel { Spacing = 10, Children = { transport, trim, infoText, totalText, progressRow, confirmBar, statusText, actions } };
        var layout = new Grid { Margin = new Thickness(16), RowSpacing = 12, RowDefinitions = new RowDefinitions("*,Auto"),
            Children = { stage, below } };
        Grid.SetRow(below, 1);
        Content = layout;

        PlayButton.Click += (_, _) => TogglePlay();
        CopyButton.Click += async (_, _) => await CopyAsync();
        SaveButton.Click += async (_, _) => await SaveAsync();
        SaveAsButton.Click += async (_, _) => await SaveAsAsync();
        CloseButton.Click += (_, _) => RequestClose();
        CancelEncodingButton.Click += (_, _) => encoding?.Cancel();
        ConfirmCloseButton.Click += (_, _) => ForceClose();
        KeepOpenButton.Click += (_, _) => confirmBar.IsVisible = false;
        FrameSlider.ValueChanged += (_, e) =>
        {
            if (syncing)
                return;
            Pause();
            ShowFrame((int)Math.Round(e.NewValue));
        };
        StartSlider.ValueChanged += (_, e) => Trim(start: true, (int)Math.Round(e.NewValue));
        EndSlider.ValueChanged += (_, e) => Trim(start: false, (int)Math.Round(e.NewValue));
        DragChip.PointerPressed += OnChipPressed;
        DragChip.PointerMoved += OnChipMoved;
        DragChip.PointerReleased += (_, _) => EndPress();
        DragChip.PointerCaptureLost += (_, _) => EndPress();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);

        Opened += (_, _) => Play();
        Closing += OnClosing;
        Closed += (_, _) => Release();
        closingRegistration = closing.CanBeCanceled ? closing.Register(() => Dispatcher.UIThread.Post(ForceClose)) : null;

        foreach (var slider in new[] { FrameSlider, StartSlider, EndSlider })
        {
            slider.Minimum = 0;
            slider.Maximum = Math.Max(1, clip.Count - 1);
            slider.IsEnabled = clip.Count > 1;
        }
        ShowFrame(0);
        RangeChanged(resetDelivered: false);
        UpdatePlayButton();
    }

    // The sliders and the progress bar follow the app's accent token instead of the system accent color.
    private static readonly string[] AccentResources =
    [
        "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed", "SliderThumbBackground",
        "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed", "ProgressBarForeground"
    ];

    private void UseAccentToken()
    {
        if (Application.Current is not { } application)
            return;
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            if (!application.TryGetResource("AccentBrush", variant, out var accent) || accent is not IBrush)
                continue;
            var dictionary = new ResourceDictionary();
            foreach (var key in AccentResources)
                dictionary[key] = accent;
            Resources.ThemeDictionaries[variant] = dictionary;
        }
    }

    private static Slider NewSlider(string name)
    {
        var slider = new Slider { TickFrequency = 1, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, UiLanguage.Get(name));
        return slider;
    }

    private void AddTrimRow(Grid grid, int row, string label, Slider slider, TextBlock value)
    {
        var name = new TextBlock { Text = UiLanguage.Get(label), VerticalAlignment = VerticalAlignment.Center, MinWidth = 72 };
        value.Classes.Add("hint");
        foreach (var control in new Control[] { name, slider, value })
        {
            Grid.SetRow(control, row);
            grid.Children.Add(control);
        }
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(value, 2);
    }

    // Playback

    internal void TogglePlay()
    {
        if (IsPlaying)
            Pause();
        else
            Play();
    }

    internal void Play()
    {
        if (IsPlaying || closed)
            return;
        IsPlaying = true;
        if (CurrentIndex < clip.Start || CurrentIndex > clip.End)
            ShowFrame(clip.Start);
        UpdatePlayButton();
        ScheduleNext();
    }

    internal void Pause()
    {
        if (!IsPlaying)
            return;
        IsPlaying = false;
        timer?.Dispose();
        timer = null;
        UpdatePlayButton();
    }

    private void ScheduleNext()
    {
        timer?.Dispose();
        var milliseconds = Math.Max(MinFrameMilliseconds, clip[CurrentIndex].Delay * 10);
        timer = UiTimer.Schedule(TimeSpan.FromMilliseconds(milliseconds), () =>
        {
            timer = null;
            if (!IsPlaying || closed)
                return;
            ShowFrame(clip.NextInRange(CurrentIndex));
            ScheduleNext();
        });
    }

    internal void StepFrame(int direction)
    {
        Pause();
        ShowFrame(clip.ClampIndex(CurrentIndex + direction));
    }

    internal void ShowFrame(int index)
    {
        index = clip.ClampIndex(index);
        CurrentIndex = index;
        syncing = true;
        FrameSlider.Value = index;
        syncing = false;
        frameText.Text = string.Format(UiLanguage.Get("Frame {0} / {1}"), index + 1, clip.Count);
        if (cache.Get(index) is { } bitmap)
            stageImage.Source = bitmap;
        // The frames that come next are decoded on a worker so that playback does not decode on the UI thread.
        cache.Prefetch(UpcomingFrames(index));
    }

    private IEnumerable<int> UpcomingFrames(int index)
    {
        var next = index;
        for (var step = 0; step < Math.Min(cache.Capacity - 1, GifFrameCache.Ahead); step++)
        {
            next = clip.NextInRange(next);
            yield return next;
        }
    }

    private static Bitmap? Decode(byte[] png, int size, bool width)
    {
        try
        {
            using var stream = new MemoryStream(png);
            return width ? Bitmap.DecodeToWidth(stream, Math.Min(size, GifClip.PngSize(png).Width)) : Bitmap.DecodeToHeight(stream, size);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException
            or IOException or InvalidDataException)
        {
            return null;
        }
    }

    private void UpdatePlayButton()
    {
        playIcon.Data = Geometry.Parse(IsPlaying ? "M5,3 H8.5 V17 H5 Z M11.5,3 H15 V17 H11.5 Z" : "M5,3 L16,10 L5,17 Z");
        var name = UiLanguage.Get(IsPlaying ? "Pause" : "Play");
        ToolTip.SetTip(PlayButton, $"{name} (Space)");
        AutomationProperties.SetName(PlayButton, name);
    }

    // Trimming

    private void Trim(bool start, int index)
    {
        if (syncing)
            return;
        if (start ? clip.SetStart(index) : clip.SetEnd(index))
        {
            Pause();
            RangeChanged(resetDelivered: true);
            ShowFrame(start ? clip.Start : clip.End);
        }
        else
            SyncTrimSliders();
    }

    internal void SetRange(int start, int end)
    {
        if (busy || !clip.SetRange(start, end))
            return;
        Pause();
        RangeChanged(resetDelivered: true);
        ShowFrame(clip.ClampIndex(CurrentIndex));
    }

    private void SyncTrimSliders()
    {
        syncing = true;
        StartSlider.Value = clip.Start;
        EndSlider.Value = clip.End;
        syncing = false;
    }

    // The kept range moved: whatever was encoded or delivered for the old range no longer matches.
    private void RangeChanged(bool resetDelivered)
    {
        SyncTrimSliders();
        encoded = null;
        tempPath = null;
        if (resetDelivered)
        {
            delivered = false;
            SetStatus(null);
        }
        startText.Text = (clip.Start + 1).ToString();
        endText.Text = (clip.End + 1).ToString();
        rangeBar.ColumnDefinitions = new ColumnDefinitions
        {
            new ColumnDefinition(clip.Start, GridUnitType.Star),
            new ColumnDefinition(Math.Max(1, clip.SelectedCount), GridUnitType.Star),
            new ColumnDefinition(clip.Count - 1 - clip.End, GridUnitType.Star)
        };
        infoText.Text = string.Format(UiLanguage.Get("Length {0} · {1} frames · about {2}"),
            GifClip.FormatSeconds(clip.SelectedDuration), clip.SelectedCount, GifClip.FormatSize(clip.EstimatedBytes));
        totalText.IsVisible = clip.IsTrimmed;
        totalText.Text = string.Format(UiLanguage.Get("Whole recording: {0} · {1} frames"),
            GifClip.FormatSeconds(clip.TotalDuration), clip.Count);
        var old = chipBitmap;
        chipBitmap = Decode(clip[clip.Start].Png, 80, width: false) ?? old;
        chipImage.Source = chipBitmap;
        if (!ReferenceEquals(old, chipBitmap))
            old?.Dispose();
    }

    // Actions

    private void SetBusy(bool value)
    {
        busy = value;
        foreach (var control in new Control[] { CopyButton, SaveButton, SaveAsButton, StartSlider, EndSlider })
            control.IsEnabled = !value && (control is not Slider || clip.Count > 1);
    }

    private void SetStatus(string? text, bool error = false)
    {
        StatusIsError = error;
        statusText.IsVisible = !string.IsNullOrEmpty(text);
        statusText.Text = text ?? "";
        statusText.Classes.Set("errorText", error);
        statusText.Classes.Set("successText", !error);
        if (!string.IsNullOrEmpty(text))
            AutomationProperties.SetName(statusText, text);
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (busy || closed)
            return;
        SetBusy(true);
        SetStatus(null);
        confirmBar.IsVisible = false;
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            ErrorLog.Write("gif preview", exception);
            if (!closed)
                SetStatus(ErrorText.General(exception), error: true);
        }
        finally
        {
            if (!closed)
                SetBusy(false);
        }
    }

    // The GIF for the kept range; encoded once and reused until the range changes.
    private async Task<byte[]?> EncodeAsync()
    {
        if (encoded is not null)
            return encoded;
        var selected = clip.Selected();
        var (first, last) = (clip.Start, clip.End);
        using var source = new CancellationTokenSource();
        encoding = source;
        progressBar.Maximum = selected.Count;
        progressBar.Value = 0;
        progressRow.IsVisible = true;
        try
        {
            var width = clip.Width;
            var height = clip.Height;
            var bytes = await Task.Run(() => ImageExport.EncodeGif(selected, width, height,
                done => Dispatcher.UIThread.Post(() => { if (!closed) progressBar.Value = done; }), source.Token));
            if (closed)
                return null;
            if (first == clip.Start && last == clip.End)
                encoded = bytes;
            return bytes;
        }
        catch (OperationCanceledException)
        {
            if (!closed)
                SetStatus(UiLanguage.Get("Cancelled."));
            return null;
        }
        finally
        {
            encoding = null;
            if (!closed)
                progressRow.IsVisible = false;
        }
    }

    // The encoded GIF as a file in the app's temporary folder, for the clipboard and for dragging.
    // The file is marked as handed out each time: its time stamp is renewed and the clean-up at exit leaves it alone.
    private async Task<string?> EnsureFileAsync()
    {
        if (tempPath is null || !File.Exists(tempPath))
        {
            if (await EncodeAsync() is not { } bytes)
                return null;
            var now = clock();
            tempPath = await Task.Run(() => DragExport.CreateFile(bytes, now, ".gif"));
        }
        DragExport.MarkInUse(tempPath);
        return tempPath;
    }

    internal Task CopyAsync() => RunAsync(async () =>
    {
        if (await EnsureFileAsync() is not { } path)
            return;
        await (FileClipboardWriter ?? WriteClipboardFileAsync)(path);
        delivered = true;
        SetStatus(UiLanguage.Get("GIF copied to clipboard."));
    });

    // The file goes on the clipboard as a file (a file list on Windows), so a paste in Explorer or a chat app gives the GIF.
    private async Task WriteClipboardFileAsync(string path)
    {
        var clipboard = Clipboard ?? throw new InvalidOperationException("Clipboard unavailable.");
        var file = await StorageProvider.TryGetFileFromPathAsync(path) ?? throw new FileNotFoundException(path);
        var item = new DataTransferItem();
        item.SetFile(file);
        var data = new DataTransfer();
        data.Add(item);
        await clipboard.SetDataAsync(data);
        await clipboard.FlushAsync();
    }

    internal Task SaveAsync() => RunAsync(async () =>
    {
        if (await EncodeAsync() is not { } bytes)
            return;
        var now = clock();
        try
        {
            var path = await Task.Run(() => GifFiles.Save(bytes, preferences, now));
            LastSavedPath = path;
            delivered = true;
            SetStatus(string.Format(UiLanguage.Get("Saved: {0}"), Path.GetFileName(path)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or InvalidOperationException)
        {
            ErrorLog.Write("gif save", exception);
            SetStatus(ErrorText.Save(exception, InstantSave.FolderFor(preferences)), error: true);
        }
    });

    internal Task SaveAsAsync() => RunAsync(async () =>
    {
        var suggested = FileNameTemplate.Render(preferences.FileNameTemplate, clock()) + ".gif";
        var target = await (SavePicker ?? PickSaveFileAsync)(suggested);
        if (target is null || await EncodeAsync() is not { } bytes)
            return;
        var opened = false;
        try
        {
            await using (var stream = await target.Open())
            {
                opened = true;
                if (stream.CanSeek)
                    stream.SetLength(0);
                await stream.WriteAsync(bytes);
            }
            LastSavedPath = target.Path;
            delivered = true;
            SetStatus(string.Format(UiLanguage.Get("Saved: {0}"), target.Name));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or InvalidOperationException)
        {
            ErrorLog.Write("gif save as", exception);
            SetStatus(ErrorText.Save(exception, target.Path is { } path ? Path.GetDirectoryName(path) ?? "" : ""), error: true);
            // A file that was opened for this save and not completed is not left behind half written.
            if (opened && target.Delete is { } delete)
            {
                try { await delete(); }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException) { }
            }
        }
    });

    private async Task<GifSaveTarget?> PickSaveFileAsync(string suggested)
    {
        using var folder = !string.IsNullOrWhiteSpace(preferences.SaveDirectory) && Directory.Exists(preferences.SaveDirectory)
            ? await StorageProvider.TryGetFolderFromPathAsync(preferences.SaveDirectory)
            : null;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = UiLanguage.Get("Save GIF"), SuggestedFileName = suggested, DefaultExtension = "gif", SuggestedStartLocation = folder,
            FileTypeChoices = [new FilePickerFileType(UiLanguage.Get("GIF image")) { Patterns = ["*.gif"] }]
        });
        if (file is null)
            return null;
        return new GifSaveTarget(() => file.OpenWriteAsync(), file.Name, file.TryGetLocalPath(), () => file.DeleteAsync());
    }

    // Dragging the thumbnail out hands over the GIF as a file. The GIF is made when the button goes down, so it is usually
    // ready by the time the pointer has moved far enough to start the drag.
    private void OnChipPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(DragChip).Properties.IsLeftButtonPressed || busy || closed)
            return;
        pressed = e;
        pointerDown = true;
        pressedAt = e.GetPosition(DragChip);
        e.Pointer.Capture(DragChip);
        prepared = PrepareFileAsync();
    }

    private async Task<string?> PrepareFileAsync()
    {
        string? path = null;
        await RunAsync(async () => path = await EnsureFileAsync());
        return path;
    }

    private async void OnChipMoved(object? sender, PointerEventArgs e)
    {
        if (pressed is not { } trigger || prepared is not { } prepare || dragging ||
            !DragExport.ExceedsThreshold(pressedAt, e.GetPosition(DragChip)))
            return;
        dragging = true;
        try
        {
            var path = await prepare;
            if (!pointerDown || path is null || closed)
                return;
            pressed = null;
            e.Pointer.Capture(null);
            if (await FileDragStarter(DragChip, path, trigger) != DragDropEffects.None)
                delivered = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or NotSupportedException)
        {
            ErrorLog.Write("gif drag", exception);
            SetStatus(UiLanguage.Get("Could not start dragging the image."), error: true);
        }
        finally
        {
            dragging = false;
            pressed = null;
        }
    }

    private void EndPress()
    {
        pointerDown = false;
        if (!dragging)
            pressed = null;
    }

    // Keys and closing

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.KeyModifiers == command)
        {
            if (e.Key == Key.C && !busy)
                _ = CopyAsync();
            else if (e.Key == Key.S && !busy)
                _ = SaveAsync();
            else
                return;
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers != KeyModifiers.None)
            return;
        switch (e.Key)
        {
            case Key.Space:
                // A focused button handles Space itself.
                if (focused is Button)
                    return;
                TogglePlay();
                e.Handled = true;
                break;
            case Key.Escape:
                if (confirmBar.IsVisible)
                    confirmBar.IsVisible = false;
                else
                    RequestClose();
                e.Handled = true;
                break;
            case Key.Left or Key.Right when focused is not Slider:
                StepFrame(e.Key == Key.Left ? -1 : 1);
                e.Handled = true;
                break;
        }
    }

    // Closing without having saved, copied or dragged the GIF asks first, in the window itself.
    internal void RequestClose()
    {
        if (delivered || forceClose)
            Close();
        else
            confirmBar.IsVisible = true;
    }

    private void ForceClose()
    {
        if (closed)
            return;
        forceClose = true;
        Close();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (forceClose || delivered || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
            return;
        e.Cancel = true;
        confirmBar.IsVisible = true;
    }

    private void Release()
    {
        closed = true;
        timer?.Dispose();
        timer = null;
        closingRegistration?.Dispose();
        encoding?.Cancel();
        stageImage.Source = null;
        chipImage.Source = null;
        cache.Release();
        chipBitmap?.Dispose();
        chipBitmap = null;
        encoded = null;
        completion.TrySetResult();
    }
}
