using System.Text.Json;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using SkiaSharp;
using SnipIt.Desktop;

namespace SnipIt.Avalonia.Tests;

// GIF recording bar, preview window (play, trim, copy, save, drag, close) and the flow between them, plus the long-press
// carry-over of the capture button. Frames are synthetic and no screen is recorded.
internal static class GifTests
{
    private static readonly DateTime Moment = new(2026, 12, 2, 9, 30, 0);
    private static readonly ShellPlatform Windows = new(true, false);

    internal static void Run()
    {
        ClipRules();
        ClipRandomWalk();
        Collector();
        Encoding();
        PreviewPlayback();
        PreviewTrim();
        PreviewSave();
        PreviewCopy();
        PreviewSaveAs();
        PreviewDrag();
        PreviewClose();
        PreviewEncodingCancel();
        PreviewKorean();
        RecordingBar();
        RecordingBarOutcomes();
        RecordingBarKorean();
        RecordLoop();
        EditorFlow();
        EditorFlowOutcomes();
        HoldCarryOver();
        ReviewFixes();
        Screenshots();
    }

    // Helpers

    private static void Pump() => Dispatcher.UIThread.RunJobs();

    private static byte[] Frame(int index, int width = 64, int height = 48) => TestImages.Png(width, height,
        new SKColor((byte)(40 + index * 37 % 200), (byte)(90 + index * 53 % 150), (byte)(200 - index * 29 % 150)));

    private static GifFrame[] Frames(params int[] delays) => [.. delays.Select((delay, index) => new GifFrame(Frame(index), delay))];

    private static string Folder()
    {
        var folder = Path.Combine(DesktopPreferences.Storage, "gif-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static DesktopPreferences Prefs(string folder, int seconds = 180, bool skipDuplicates = true, int fps = 30) => new()
    {
        SaveDirectory = folder, FileNameTemplate = "Rec_{yyyy-MM-dd_HHmmss}", GifMaxSeconds = seconds, GifFramesPerSecond = fps,
        SkipDuplicateGifFrames = skipDuplicates
    };

    private static (int Count, int[] Milliseconds) Decode(byte[] gif)
    {
        Check.That(gif.Length > 6 && System.Text.Encoding.ASCII.GetString(gif, 0, 3) == "GIF", "GIF data: starts with the GIF signature");
        using var stream = new MemoryStream(gif);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidOperationException("Not a GIF");
        return (codec.FrameCount, [.. codec.FrameInfo.Select(frame => frame.Duration)]);
    }

    private static (int Count, int[] Milliseconds) DecodeFile(string path) => Decode(File.ReadAllBytes(path));

    private static GifPreviewWindow Open(GifFrame[] frames, DesktopPreferences preferences, CancellationToken closing = default)
    {
        var window = new GifPreviewWindow(frames, preferences, () => Moment, closing);
        window.Show();
        window.UpdateLayout();
        Pump();
        return window;
    }

    private static void Press(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }

    private static void PressKey(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, Enum.TryParse<PhysicalKey>(key.ToString(), out var physical) ? physical : PhysicalKey.None, null);
        Pump();
    }

    private static string AllText(Window window) => string.Join("|", window.GetLogicalDescendants().Select(control => control switch
    {
        TextBlock { Text: { } text } => text,
        Button { Content: string content } => content,
        _ => ""
    }));

    private static bool Settled(GifPreviewWindow window) => ShellTests.WaitUntil(() => !window.IsBusy);

    // The clip

    private static void ClipRules()
    {
        var frames = Frames(10, 20, 30, 40, 50);
        var clip = new GifClip(frames);
        Check.That(clip.Count == 5 && clip.Start == 0 && clip.End == 4 && clip.SelectedCount == 5 && !clip.IsTrimmed, "Clip: starts with every frame kept");
        Check.That(clip.Width == 64 && clip.Height == 48, "Clip: the size comes from the PNG header");
        Check.Equal(TimeSpan.FromMilliseconds(1500), clip.TotalDuration, "Clip: length is the sum of the frame delays");
        Check.That(clip.SetRange(1, 3) && clip.Start == 1 && clip.End == 3 && clip.IsTrimmed, "Clip: a range can be set");
        Check.Equal(TimeSpan.FromMilliseconds(900), clip.SelectedDuration, "Clip: the kept length is the delays of the kept frames (200+300+400 ms)");
        Check.Equal(TimeSpan.FromMilliseconds(1500), clip.TotalDuration, "Clip: the whole length does not change when trimming");
        Check.That(!clip.SetRange(1, 3), "Clip: setting the same range changes nothing");
        Check.That(clip.Selected().Count == 3 && ReferenceEquals(clip.Selected()[0].Png, frames[1].Png) && ReferenceEquals(clip.Selected()[2].Png, frames[3].Png),
            "Clip: the kept frames are the recording's own frames, not copies");

        clip.SetRange(0, 4);
        Check.That(clip.SetStart(9) && clip.Start == 4 && clip.End == 4 && clip.SelectedCount == 1, "Clip: the start stops at the end, one frame stays");
        Check.That(!clip.SetEnd(0) && clip.Start == 4 && clip.End == 4, "Clip: the end stops at the start, one frame stays");
        Check.That(clip.SetRange(3, 1) && clip.Start == 3 && clip.End == 3, "Clip: crossed ends collapse to one frame");
        Check.That(clip.SetRange(-5, 99) && clip.Start == 0 && clip.End == 4, "Clip: out-of-range values are clamped into the clip");
        Check.That(clip.SetEnd(2) && clip.End == 2 && clip.SetStart(1) && clip.Start == 1, "Clip: each end moves on its own");
        clip.SetRange(0, 2);
        Check.That(clip.NextInRange(0) == 1 && clip.NextInRange(1) == 2 && clip.NextInRange(2) == 0, "Clip: playback loops inside the kept range");
        clip.SetRange(2, 2);
        Check.That(clip.NextInRange(2) == 2 && clip.NextInRange(0) == 2 && clip.NextInRange(4) == 2, "Clip: a one-frame range stays on its frame; frames outside jump into it");

        var one = new GifClip(Frames(7));
        Check.That(!one.SetStart(0) && !one.SetEnd(0) && one.SelectedCount == 1, "Clip: a single frame cannot be trimmed");
        Check.Throws<ArgumentException>(() => new GifClip([]), "Clip: a clip without frames is rejected");
        Check.Throws<InvalidDataException>(() => GifClip.PngSize([1, 2, 3]), "Clip: bytes that are not a PNG are rejected");

        clip.SetRange(0, 4);
        var whole = clip.EstimatedBytes;
        clip.SetRange(0, 1);
        var part = clip.EstimatedBytes;
        Check.That(whole > part && part > 0, "Clip: the estimated size follows the kept range");
        var big = new GifClip([new GifFrame(Frame(0, 400, 300), 10), new GifFrame(TestImages.Png(400, 300, SKColors.White), 10)]);
        var expected = 800 + 1.2 * (big[0].Png.Length + big[1].Png.Length);
        Check.That(Math.Abs(big.EstimatedBytes - expected) < 2, "Clip: the estimate is the PNG sizes with a margin plus a small header");

        Check.Equal("0:00", GifClip.FormatTime(TimeSpan.Zero), "Time: zero");
        Check.Equal("0:07", GifClip.FormatTime(TimeSpan.FromSeconds(7.9)), "Time: seconds are cut, not rounded up");
        Check.Equal("1:05", GifClip.FormatTime(TimeSpan.FromSeconds(65)), "Time: minutes and seconds");
        Check.Equal("3:00", GifClip.FormatTime(TimeSpan.FromSeconds(180)), "Time: the longest recording");
        Check.Equal("0:00", GifClip.FormatTime(TimeSpan.FromSeconds(-4)), "Time: never negative");
        Check.Equal("512 B", GifClip.FormatSize(512), "Size: bytes");
        Check.Equal("20 KB", GifClip.FormatSize(20 * 1024), "Size: kilobytes");
        Check.Equal("2.5 MB", GifClip.FormatSize((long)(2.5 * 1024 * 1024)), "Size: megabytes");
        Check.Equal("3.2 s", GifClip.FormatSeconds(TimeSpan.FromMilliseconds(3240)), "Seconds: one decimal");
    }

    private static void ClipRandomWalk()
    {
        var clip = new GifClip(Frames([.. Enumerable.Repeat(5, 12)]));
        var random = new Random(7);
        var holds = true;
        for (var step = 0; step < 500; step++)
        {
            var value = random.Next(-5, 20);
            switch (random.Next(3))
            {
                case 0: clip.SetStart(value); break;
                case 1: clip.SetEnd(value); break;
                default: clip.SetRange(value, random.Next(-5, 20)); break;
            }
            holds &= clip.Start >= 0 && clip.End < clip.Count && clip.Start <= clip.End && clip.SelectedCount >= 1;
        }
        Check.That(holds, "Clip: after any sequence of changes the range is inside the clip and keeps at least one frame");
    }

    private static void Collector()
    {
        byte[] a = Frame(1), b = Frame(2), c = Frame(3);
        var merging = new GifFrameCollector(true, 3);
        foreach (var (png, ms) in new[] { (a, 0), (a, 100), (a, 200), (b, 300), (b, 400), (c, 500) })
            merging.Add(png.ToArray(), TimeSpan.FromMilliseconds(ms));
        var merged = merging.Finish();
        Check.That(merged.Count == 3 && merging.Count == 3, "Duplicate frames: identical neighbours are merged into one frame");
        Check.That(merged[0].Delay == 30 && merged[1].Delay == 20 && merged[2].Delay == 3, "Duplicate frames: the earlier frame stays on screen for the merged time");

        var plain = new GifFrameCollector(false, 3);
        foreach (var (png, ms) in new[] { (a, 0), (a, 100), (a, 200), (b, 300), (b, 400), (c, 500) })
            plain.Add(png.ToArray(), TimeSpan.FromMilliseconds(ms));
        var all = plain.Finish();
        Check.That(all.Count == 6 && all.Sum(frame => frame.Delay) == merged.Sum(frame => frame.Delay), "Duplicate frames: merging keeps the total length of the recording");

        var clip = new GifClip(merged);
        clip.SetRange(1, 1);
        Check.Equal(TimeSpan.FromMilliseconds(200), clip.SelectedDuration, "Duplicate frames and trimming: a merged frame keeps its whole time when it is the only frame kept");
        clip.SetRange(0, 1);
        Check.Equal(TimeSpan.FromMilliseconds(500), clip.SelectedDuration, "Duplicate frames and trimming: trimming the end drops the last frame's time only");
        clip.SetRange(1, 2);
        Check.That(clip.SelectedCount == 2 && clip.Duration(0, 2) == TimeSpan.FromMilliseconds(530), "Duplicate frames and trimming: the start trim removes whole merged frames");

        var empty = new GifFrameCollector(true, 3);
        Check.That(empty.Finish().Count == 0, "Duplicate frames: nothing recorded gives no frames");
        var close = new GifFrameCollector(true, 0);
        close.Add(a, TimeSpan.Zero);
        Check.That(close.Finish()[0].Delay == 1, "Duplicate frames: the last frame is never shorter than 10 ms");
    }

    // The encoder

    private static void Encoding()
    {
        var frames = Frames(10, 20, 5, 30);
        var gif = ImageExport.EncodeGif(frames, 64, 48);
        var (count, durations) = Decode(gif);
        Check.That(count == 4, "GIF encoding: every frame is in the file");
        Check.That(durations.SequenceEqual([100, 200, 50, 300]), "GIF encoding: delays in hundredths of a second come out as the same times (" + string.Join(",", durations) + " ms)");

        var clip = new GifClip(frames);
        clip.SetRange(1, 2);
        var (trimmedCount, trimmed) = Decode(ImageExport.EncodeGif(clip.Selected(), clip.Width, clip.Height));
        Check.That(trimmedCount == 2 && trimmed.SequenceEqual([200, 50]), "GIF encoding: a trimmed clip gives only the kept frames with their delays");

        var progress = new List<int>();
        ImageExport.EncodeGif(frames, 64, 48, progress.Add);
        Check.That(progress.SequenceEqual([1, 2, 3, 4]), "GIF encoding: progress counts the frames done");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Check.Throws<OperationCanceledException>(() => ImageExport.EncodeGif(frames, 64, 48, null, cancelled.Token), "GIF encoding: a cancelled token stops it");
        using var later = new CancellationTokenSource();
        Check.Throws<OperationCanceledException>(() => ImageExport.EncodeGif(frames, 64, 48, done => { if (done == 2) later.Cancel(); }, later.Token),
            "GIF encoding: it can be cancelled between frames");
    }

    // The preview window

    private static void PreviewPlayback()
    {
        using var clock = new FakeClock();
        var window = Open(Frames(10, 20, 30, 40), Prefs(Folder()));
        Check.That(window.IsPlaying && window.CurrentIndex == 0 && clock.Pending == 1, "Preview: opens playing from the first frame");
        Check.That(window.StageImage.Source is not null && window.Recorded.Count == 4, "Preview: shows the frame and holds the recording");
        Check.That(window.GetVisualText().Contains("Frame 1 / 4"), "Preview: names the current frame");
        clock.Advance(0.09);
        Check.That(window.CurrentIndex == 0, "Preview playback: a frame stays for its own delay");
        clock.Advance(0.02);
        Check.That(window.CurrentIndex == 1, "Preview playback: then the next frame shows (10 cs)");
        clock.Advance(0.2);
        Check.That(window.CurrentIndex == 2, "Preview playback: the second frame lasts 200 ms");
        clock.Advance(0.3);
        Check.That(window.CurrentIndex == 3, "Preview playback: and the third 300 ms");
        clock.Advance(0.4);
        Check.That(window.CurrentIndex == 0, "Preview playback: it loops back to the start");

        PressKey(window, global::Avalonia.Input.Key.Space);
        Check.That(!window.IsPlaying && clock.Pending == 0, "Preview: Space pauses and leaves no timer behind");
        window.FrameSlider.Value = 2;
        clock.Advance(5);
        Check.That(window.CurrentIndex == 2 && !window.IsPlaying, "Preview: a paused preview stays where the slider put it");
        Check.That(window.GetVisualText().Contains("Frame 3 / 4") && ToolTip.GetTip(window.PlayButton) as string == "Play (Space)", "Preview: shows the frame number and offers Play");
        PressKey(window, global::Avalonia.Input.Key.Space);
        Check.That(window.IsPlaying && clock.Pending == 1 && ToolTip.GetTip(window.PlayButton) as string == "Pause (Space)", "Preview: Space plays again from where it was");
        clock.Advance(0.5);
        Check.That(window.CurrentIndex == 3, "Preview: playing resumes with the frame after the one shown");
        Press(window.PlayButton);
        Check.That(!window.IsPlaying, "Preview: the play button pauses too");

        window.FrameSlider.Value = 1;
        Check.That(window.CurrentIndex == 1 && !window.IsPlaying, "Preview: moving the slider while playing pauses");
        Press(window.PlayButton);
        window.FrameSlider.Value = 3;
        Check.That(!window.IsPlaying && window.CurrentIndex == 3, "Preview: scrubbing a playing preview pauses it");
        PressKey(window, global::Avalonia.Input.Key.Left);
        Check.That(window.CurrentIndex == 2, "Preview: Left steps one frame back");
        PressKey(window, global::Avalonia.Input.Key.Right);
        PressKey(window, global::Avalonia.Input.Key.Right);
        Check.That(window.CurrentIndex == 3, "Preview: Right steps forward and stops at the last frame");
        Discard(window);
    }

    private static void PreviewTrim()
    {
        using var clock = new FakeClock();
        var window = Open(Frames(10, 10, 10, 10, 10, 10), Prefs(Folder()));
        Check.That(window.GetVisualText().Contains("Length 0.6 s · 6 frames"), "Preview trim: the info line gives length and frames of the whole recording");
        Check.That(window.RangeWeights == (0, 6, 0), "Preview trim: the range bar starts fully kept");
        window.StartSlider.Value = 2;
        Check.That(window.Recorded.Start == 2 && !window.IsPlaying && window.CurrentIndex == 2, "Preview trim: dragging the start pauses and shows the new first frame");
        Check.That(window.GetVisualText().Contains("Length 0.4 s · 4 frames") && window.GetVisualText().Contains("Whole recording: 0.6 s · 6 frames"),
            "Preview trim: the info line follows the kept range and the whole length stays visible");
        Check.That(window.RangeWeights == (2, 4, 0), "Preview trim: the range bar marks the removed front");
        window.EndSlider.Value = 4;
        Check.That(window.Recorded.End == 4 && window.CurrentIndex == 4 && window.RangeWeights == (2, 3, 1), "Preview trim: dragging the end shows the new last frame");
        window.EndSlider.Value = 0;
        Check.That(window.Recorded.End == 2 && window.EndSlider.Value == 2 && window.Recorded.SelectedCount == 1, "Preview trim: the end cannot pass the start; one frame stays");
        Check.That(window.GetVisualText().Contains("1 frames"), "Preview trim: the info line counts the single frame");
        window.StartSlider.Value = 5;
        Check.That(window.Recorded.Start == 2 && window.StartSlider.Value == 2, "Preview trim: the start cannot pass the end either, and its slider goes back");
        window.SetRange(1, 3);
        Check.That(window.Recorded.Start == 1 && window.Recorded.End == 3 && window.StartSlider.Value == 1 && window.EndSlider.Value == 3, "Preview trim: setting the range moves both sliders");

        window.FrameSlider.Value = 5;
        Press(window.PlayButton);
        Check.That(window.IsPlaying && window.CurrentIndex == 1, "Preview trim: playing from outside the kept range starts at its first frame");
        clock.Advance(0.1);
        clock.Advance(0.1);
        Check.That(window.CurrentIndex == 3, "Preview trim: playback goes through the kept frames");
        clock.Advance(0.1);
        Check.That(window.CurrentIndex == 1, "Preview trim: and loops inside the kept range, not the whole recording");
        window.Close();
    }

    private static void PreviewSave()
    {
        using var clock = new FakeClock();
        var folder = Folder();
        var window = Open(Frames(10, 20, 5, 30, 15), Prefs(folder));
        window.StartSlider.Value = 1;
        window.EndSlider.Value = 3;
        window.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check.That(window.IsBusy && window.EncodingVisible && !window.SaveButton.IsEnabled && !window.StartSlider.IsEnabled,
            "Preview save: encoding runs in the background; the actions and the trim sliders are locked meanwhile");
        Check.That(Settled(window) && window.LastSavedPath is not null, "Preview save: the save finishes");
        var path = window.LastSavedPath!;
        Check.Equal(Path.Combine(folder, "Rec_2026-12-02_093000.gif"), path, "Preview save: named by the file name pattern with .gif");
        var (count, durations) = DecodeFile(path);
        Check.That(count == 3 && durations.SequenceEqual([200, 50, 300]), "Preview save: the file holds only the kept frames with their delays");
        Check.That(window.Delivered && !window.EncodingVisible && window.SaveButton.IsEnabled && window.StartSlider.IsEnabled,
            "Preview save: done - progress gone, actions and sliders free again");
        Check.Equal("Saved: Rec_2026-12-02_093000.gif", window.StatusMessage, "Preview save: says what was saved");
        Check.That(!window.StatusIsError, "Preview save: as a success");

        Press(window.SaveButton);
        Settled(window);
        Check.Equal(Path.Combine(folder, "Rec_2026-12-02_093000_2.gif"), window.LastSavedPath!, "Preview save: the same name again gets _2");
        Press(window.SaveButton);
        Settled(window);
        Check.Equal(Path.Combine(folder, "Rec_2026-12-02_093000_3.gif"), window.LastSavedPath!, "Preview save: and then _3");
        Check.That(Directory.GetFiles(folder, "*.gif").Length == 3 && File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(window.LastSavedPath!)),
            "Preview save: the repeated saves are the same GIF (encoded once)");

        window.StartSlider.Value = 2;
        Check.That(!window.Delivered, "Preview save: trimming again makes it unsaved");
        Press(window.SaveButton);
        Settled(window);
        Check.That(DecodeFile(window.LastSavedPath!).Count == 2, "Preview save: a changed range is encoded again");
        window.Close();

        var blocker = Path.Combine(Folder(), "taken");
        File.WriteAllText(blocker, "x");
        var failing = Open(Frames(10, 10), Prefs(blocker));
        Press(failing.SaveButton);
        Settled(failing);
        Check.That(failing.StatusIsError && !failing.Delivered && failing.StatusMessage.Length > 0 && !failing.StatusMessage.Contains("Exception"),
            "Preview save: a folder that cannot be used gives a sentence, not the exception");
        Check.That(failing.SaveButton.IsEnabled && failing.CopyButton.IsEnabled, "Preview save: after a failure it can be tried again");
        Discard(failing);
    }

    private static void PreviewCopy()
    {
        using var clock = new FakeClock();
        var window = Open(Frames(10, 20, 5, 30), Prefs(Folder()));
        var written = new List<string>();
        window.FileClipboardWriter = path =>
        {
            written.Add(path);
            return Task.CompletedTask;
        };
        window.EndSlider.Value = 2;
        Press(window.CopyButton);
        Check.That(Settled(window) && written.Count == 1, "Preview copy: the GIF file goes to the clipboard writer");
        Check.That(Path.GetExtension(written[0]) == ".gif" && File.Exists(written[0]) && written[0].StartsWith(DragExport.Folder),
            "Preview copy: it is a .gif file in the app's temporary folder");
        var (count, durations) = DecodeFile(written[0]);
        Check.That(count == 3 && durations.SequenceEqual([100, 200, 50]), "Preview copy: the file holds the kept range");
        Check.That(window.Delivered && window.StatusMessage == "GIF copied to clipboard.", "Preview copy: confirmed in the window and counted as delivered");
        Press(window.CopyButton);
        Settled(window);
        Check.That(written.Count == 2 && written[1] == written[0], "Preview copy: copying again reuses the same file");
        window.EndSlider.Value = 1;
        Press(window.CopyButton);
        Settled(window);
        Check.That(written.Count == 3 && written[2] != written[0] && DecodeFile(written[2]).Count == 2 && File.Exists(written[0]),
            "Preview copy: a changed range gives a new file and the earlier one is left for the clipboard");

        var failing = Open(Frames(10, 10), Prefs(Folder()));
        failing.FileClipboardWriter = _ => throw new InvalidOperationException("Clipboard unavailable.");
        Press(failing.CopyButton);
        Settled(failing);
        Check.That(failing.StatusIsError && failing.StatusMessage == "The clipboard is not available right now." && !failing.Delivered,
            "Preview copy: an unavailable clipboard is reported in words and does not count as delivered");
        Check.That(failing.CopyButton.IsEnabled, "Preview copy: and it can be tried again");
        Discard(window);
        Discard(failing);
    }

    private static void PreviewSaveAs()
    {
        using var clock = new FakeClock();
        var folder = Folder();
        var window = Open(Frames(10, 20, 5), Prefs(folder));
        string? suggested = null;
        window.SavePicker = name =>
        {
            suggested = name;
            return Task.FromResult<GifPreviewWindow.GifSaveTarget?>(null);
        };
        Press(window.SaveAsButton);
        Settled(window);
        Check.That(suggested == "Rec_2026-12-02_093000.gif" && !window.Delivered && window.LastSavedPath is null && !window.IsBusy,
            "Preview save as: the dialog suggests the pattern name; cancelling saves nothing");
        var target = Path.Combine(folder, "chosen.gif");
        window.SavePicker = name => Task.FromResult<GifPreviewWindow.GifSaveTarget?>(
            new GifPreviewWindow.GifSaveTarget(() => Task.FromResult<Stream>(new FileStream(target, FileMode.Create, FileAccess.Write)), "chosen.gif", target));
        window.StartSlider.Value = 1;
        Press(window.SaveAsButton);
        Settled(window);
        Check.That(File.Exists(target) && DecodeFile(target).Count == 2 && window.Delivered && window.StatusMessage == "Saved: chosen.gif",
            "Preview save as: the chosen file holds the kept range");
        window.Close();
    }

    private static (Point Down, Point Moved) ChipPoints(GifPreviewWindow window)
    {
        var chip = window.DragChip;
        var center = chip.TranslatePoint(new Point(chip.Bounds.Width / 2, chip.Bounds.Height / 2), window)!.Value;
        return (center, new Point(center.X + 24, center.Y + 4));
    }

    private static void PreviewDrag()
    {
        using var clock = new FakeClock();
        var window = Open(Frames(10, 20, 5, 30), Prefs(Folder()));
        var started = new List<string>();
        var result = DragDropEffects.Copy;
        window.FileDragStarter = (_, path, _) =>
        {
            started.Add(path);
            return Task.FromResult(result);
        };
        var (down, moved) = ChipPoints(window);
        window.MouseDown(down, MouseButton.Left);
        window.MouseUp(down, MouseButton.Left);
        Pump();
        Check.That(started.Count == 0 && !window.Delivered, "Preview drag: a plain click on the thumbnail does not start a drag");
        Settled(window);

        window.SetRange(1, 2);
        window.MouseDown(down, MouseButton.Left);
        window.MouseMove(moved);
        Check.That(ShellTests.WaitUntil(() => started.Count == 1), "Preview drag: moving past the threshold starts the drag with the GIF file");
        Check.That(File.Exists(started[0]) && DecodeFile(started[0]).Count == 2, "Preview drag: it hands over the kept range as a GIF file");
        window.MouseUp(moved, MouseButton.Left);
        Check.That(ShellTests.WaitUntil(() => window.Delivered), "Preview drag: a dropped GIF counts as delivered");
        Check.That(ToolTip.GetTip(window.DragChip) as string == "Drag the GIF into another app", "Preview drag: the thumbnail says what it does");

        Settled(window);
        window.SetRange(0, 2);
        result = DragDropEffects.None;
        started.Clear();
        window.MouseDown(down, MouseButton.Left);
        window.MouseMove(moved);
        ShellTests.WaitUntil(() => started.Count == 1);
        window.MouseUp(moved, MouseButton.Left);
        Pump();
        Check.That(started.Count == 1 && !window.Delivered, "Preview drag: a drag that was cancelled does not count as delivered");

        // Released before the GIF was ready: nothing starts.
        Settled(window);
        started.Clear();
        window.SetRange(0, 1);
        window.MouseDown(down, MouseButton.Left);
        window.MouseUp(down, MouseButton.Left);
        window.MouseMove(moved);
        ShellTests.Pause(150);
        Check.That(started.Count == 0, "Preview drag: moving after the button was released starts nothing");

        Settled(window);
        window.FileDragStarter = (_, _, _) => throw new IOException("denied");
        window.SetRange(0, 3);
        window.MouseDown(down, MouseButton.Left);
        window.MouseMove(moved);
        Check.That(ShellTests.WaitUntil(() => window.StatusIsError), "Preview drag: a drag that cannot start is reported in the window");
        window.MouseUp(moved, MouseButton.Left);
        Pump();
        Discard(window);
    }

    private static void PreviewClose()
    {
        using var clock = new FakeClock();
        var window = Open(Frames(10, 20), Prefs(Folder()));
        Press(window.CloseButton);
        Check.That(window.IsVisible && window.ConfirmVisible, "Preview close: an unsaved GIF asks before closing");
        Press(window.KeepOpenButton);
        Check.That(window.IsVisible && !window.ConfirmVisible, "Preview close: keeping it open hides the question");
        PressKey(window, global::Avalonia.Input.Key.Escape);
        Check.That(window.IsVisible && window.ConfirmVisible, "Preview close: Esc asks too");
        PressKey(window, global::Avalonia.Input.Key.Escape);
        Check.That(window.IsVisible && !window.ConfirmVisible, "Preview close: Esc again answers 'keep it open'");
        window.Close();
        Pump();
        Check.That(window.IsVisible && window.ConfirmVisible, "Preview close: closing the window by other means asks as well");
        Check.That(!window.Completion.IsCompleted, "Preview close: and the window is still there");
        Press(window.ConfirmCloseButton);
        Check.That(!window.IsVisible && window.Completion.IsCompleted, "Preview close: 'Close anyway' closes it");
        Check.That(window.StageImage.Source is null && clock.Pending == 0, "Preview close: the frame bitmap and the playback timer are released");

        var saved = Open(Frames(10, 20), Prefs(Folder()));
        saved.FileClipboardWriter = _ => Task.CompletedTask;
        Press(saved.CopyButton);
        Settled(saved);
        Press(saved.CloseButton);
        Check.That(!saved.IsVisible && saved.Completion.IsCompleted, "Preview close: a copied GIF closes without asking");

        var trimmedAfter = Open(Frames(10, 20, 30), Prefs(Folder()));
        trimmedAfter.FileClipboardWriter = _ => Task.CompletedTask;
        Press(trimmedAfter.CopyButton);
        Settled(trimmedAfter);
        trimmedAfter.StartSlider.Value = 1;
        Press(trimmedAfter.CloseButton);
        Check.That(trimmedAfter.IsVisible && trimmedAfter.ConfirmVisible, "Preview close: trimming after the copy makes it unsaved again");
        Press(trimmedAfter.ConfirmCloseButton);

        using var editor = new CancellationTokenSource();
        var withEditor = Open(Frames(10, 20), Prefs(Folder()), editor.Token);
        editor.Cancel();
        Pump();
        Check.That(!withEditor.IsVisible && withEditor.Completion.IsCompleted, "Preview close: when the editor closes, the preview closes without asking");
    }

    private static void PreviewEncodingCancel()
    {
        using var clock = new FakeClock();
        var folder = Folder();
        var window = Open([.. Enumerable.Range(0, 150).Select(index => new GifFrame(Frame(index, 240, 160), 5))], Prefs(folder));
        _ = window.SaveAsync();
        Check.That(window.IsBusy && window.EncodingVisible && window.CancelEncodingButton.IsEnabled, "Preview cancel: encoding shows progress and a Cancel button");
        window.CancelEncodingButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check.That(Settled(window), "Preview cancel: cancelling ends the encoding");
        Check.That(Directory.GetFiles(folder).Length == 0 && !window.Delivered && window.StatusMessage == "Cancelled." && !window.EncodingVisible,
            "Preview cancel: nothing was saved and the window says so");
        Check.That(window.SaveButton.IsEnabled && window.CopyButton.IsEnabled, "Preview cancel: the actions are free again");
        Press(window.SaveButton);
        Check.That(Settled(window) && Directory.GetFiles(folder).Length == 1 && window.Delivered, "Preview cancel: saving afterwards works");
        window.Close();

        // Closing during the encoding ends it quietly.
        var closing = Open([.. Enumerable.Range(0, 100).Select(index => new GifFrame(Frame(index, 240, 160), 5))], Prefs(Folder()));
        _ = closing.SaveAsync();
        Discard(closing);
        Check.That(ShellTests.WaitUntil(() => !closing.IsVisible), "Preview cancel: closing while encoding closes the window");
        ShellTests.Pause(100);
    }

    private static void PreviewKorean()
    {
        UiLanguage.Korean = true;
        try
        {
            using var clock = new FakeClock();
            var window = Open(Frames(10, 20, 30), Prefs(Folder()));
            var text = AllText(window);
            foreach (var expected in new[] { "복사", "저장", "다른 이름으로 저장…", "닫기", "끌어다 놓기", "시작 지점", "끝 지점", "길이 0.6초 · 프레임 3개", "프레임 1 / 3" })
                Check.That(text.Contains(expected), "Preview (Korean): shows '" + expected + "'");
            Check.That(window.Title == "GIF 미리보기" && ToolTip.GetTip(window.PlayButton) as string == "일시 정지 (Space)", "Preview (Korean): title and play button are translated");
            window.StartSlider.Value = 1;
            Check.That(AllText(window).Contains("전체 녹화: 0.6초 · 프레임 3개"), "Preview (Korean): the whole-recording line is translated");
            Press(window.CloseButton);
            Check.That(AllText(window).Contains("저장하거나 복사하지 않은 GIF입니다. 그래도 닫을까요?") && AllText(window).Contains("그래도 닫기"),
                "Preview (Korean): the close question is translated");
            Press(window.ConfirmCloseButton);
        }
        finally
        {
            UiLanguage.Korean = false;
        }
    }

    // The recording bar

    private static GifRecordingWindow OpenBar(DesktopPreferences preferences, Func<PixelRect, bool, byte[]> source, Func<TimeSpan>? elapsed = null)
    {
        var window = new GifRecordingWindow(new PixelRect(100, 100, 64, 48), preferences, CancellationToken.None, source);
        if (elapsed is not null)
            window.Elapsed = elapsed;
        window.Show();
        window.UpdateLayout();
        Pump();
        return window;
    }

    private static void RecordingBar()
    {
        using var clock = new FakeClock();
        var calls = 0;
        var elapsed = TimeSpan.Zero;
        var window = OpenBar(Prefs(Folder()), (_, _) => Frame(Interlocked.Increment(ref calls)), () => elapsed);
        Check.That(window.Topmost && !window.ShowInTaskbar && !window.ShowActivated && window.WindowDecorations == WindowDecorations.None,
            "Recording bar: on top, borderless and out of the taskbar");
        Check.That(window.TimeLabel == "0:00 / 3:00" && window.StateLabel == "Recording" && window.FramesLabel == "0 frames" && !window.IsRecording,
            "Recording bar: starts at 0:00 of the 3:00 limit, before the first frame");
        Check.That(ToolTip.GetTip(window.StopButton) as string == "Stop (Ctrl+Shift+G)", "Recording bar: Stop names the shortcut that also stops");
        Check.That(ShellTests.WaitUntil(() => window.IsRecording && window.FrameCount >= 3), "Recording bar: recording starts and frames come in");
        elapsed = TimeSpan.FromSeconds(7.4);
        clock.Advance(0.25);
        Check.That(window.TimeLabel == "0:07 / 3:00", "Recording bar: shows elapsed and maximum time (0:07 / 3:00)");
        var shown = int.Parse(window.FramesLabel.Split(' ')[0]);
        Check.That(shown >= 3 && shown <= window.FrameCount && window.FramesLabel.EndsWith("frames"), "Recording bar: shows how many frames there are");
        elapsed = TimeSpan.FromSeconds(65);
        clock.Advance(0.25);
        Check.That(window.TimeLabel == "1:05 / 3:00", "Recording bar: minutes roll over (1:05 / 3:00)");
        elapsed = TimeSpan.FromSeconds(500);
        clock.Advance(0.25);
        Check.That(window.TimeLabel == "3:00 / 3:00", "Recording bar: the shown time never passes the limit");
        var opacities = new HashSet<double>();
        for (var tick = 0; tick < 8; tick++)
        {
            clock.Advance(0.25);
            opacities.Add(window.GetLogicalDescendants().OfType<global::Avalonia.Controls.Shapes.Ellipse>().First().Opacity);
        }
        Check.That(window.DotVisible && opacities.Count == 2, "Recording bar: the recording dot blinks");
        Check.That(window.StopButton.IsEnabled && window.CancelButton.IsEnabled, "Recording bar: Stop and Cancel are available");

        window.StopButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check.That(!window.StopButton.IsEnabled && window.StateLabel == "Preparing GIF…", "Recording bar: Stop says the GIF is being prepared and cannot be pressed twice");
        Check.That(ShellTests.WaitUntil(() => window.Completion.IsCompleted), "Recording bar: stopping ends the recording");
        var result = window.Completion.Result;
        Check.That(result is { Frames.Count: >= 3 } && result.Frames.Count == window.FrameCount,
            "Recording bar: stopping hands the recorded frames on");
        Check.That(!window.IsVisible && clock.Pending == 0, "Recording bar: the bar closes and no timer is left");
        Check.That(result!.Frames.All(frame => frame.Delay >= 1), "Recording bar: every frame has a delay");

        // A still screen: identical frames merge into one that stays on screen for the whole time.
        var still = Frame(1);
        var calm = OpenBar(Prefs(Folder(), skipDuplicates: true), (_, _) => still);
        ShellTests.WaitUntil(() => calm.IsRecording);
        ShellTests.Pause(600);
        calm.Stop();
        ShellTests.WaitUntil(() => calm.Completion.IsCompleted);
        var calmFrames = calm.Completion.Result!.Frames;
        Check.That(calmFrames.Count == 1 && calmFrames[0].Delay is >= 40 and <= 300, "Recording bar: a still screen gives one long frame (" + calmFrames.Sum(f => f.Delay) + " cs)");

        var busy = OpenBar(Prefs(Folder(), skipDuplicates: false), (_, _) => still);
        ShellTests.WaitUntil(() => busy.IsRecording);
        ShellTests.Pause(400);
        busy.Stop();
        ShellTests.WaitUntil(() => busy.Completion.IsCompleted);
        Check.That(busy.Completion.Result!.Frames.Count > 3, "Recording bar: with merging off every grab is a frame");
    }

    private static void RecordingBarOutcomes()
    {
        using var clock = new FakeClock();
        var shortLimit = OpenBar(Prefs(Folder(), seconds: 60), (_, _) => Frame(1));
        Check.That(shortLimit.TimeLabel == "0:00 / 1:00" && shortLimit.Limit == TimeSpan.FromSeconds(60), "Recording bar: the maximum follows the setting (1:00)");
        shortLimit.Close();
        Check.That(shortLimit.Completion.IsCompleted && shortLimit.Completion.Result is null, "Recording bar: closing gives no result");

        var counter = 0;
        var cancelled = OpenBar(Prefs(Folder()), (_, _) => Frame(Interlocked.Increment(ref counter)));
        ShellTests.WaitUntil(() => cancelled.FrameCount >= 2);
        cancelled.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Check.That(!cancelled.IsVisible && cancelled.Completion.Result is null, "Recording bar: Cancel throws the recording away");

        var failing = OpenBar(Prefs(Folder()), (_, _) => throw new InvalidOperationException("secret path C:\\Users\\someone"));
        Check.That(ShellTests.WaitUntil(() => failing.StateLabel == "Could not record the GIF."), "Recording bar: a failed grab says so in words");
        Check.That(!failing.StateLabel.Contains("secret") && !failing.StopButton.IsEnabled && !failing.DotVisible && failing.IsVisible,
            "Recording bar: no raw error text, Stop is off and the bar stays so it can be closed");
        failing.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Check.That(failing.Completion.Result is null && !failing.IsVisible, "Recording bar: closing a failed bar gives no result");

        var early = OpenBar(Prefs(Folder()), (_, _) => Frame(1));
        early.Stop();
        Check.That(ShellTests.WaitUntil(() => early.Completion.IsCompleted) && early.Completion.Result is { Frames.Count: 0 },
            "Recording bar: stopping before the first frame gives an empty recording");
    }

    private static void RecordingBarKorean()
    {
        UiLanguage.Korean = true;
        try
        {
            using var clock = new FakeClock();
            var window = OpenBar(Prefs(Folder()), (_, _) => Frame(1), () => TimeSpan.FromSeconds(7));
            Check.That(window.StateLabel == "녹화 중" && window.FramesLabel == "프레임 0개", "Recording bar (Korean): state and frame count");
            Check.That(window.StopButton.Content as string == "정지" && window.CancelButton.Content as string == "취소", "Recording bar (Korean): buttons");
            Check.That(ToolTip.GetTip(window.StopButton) as string == "정지 (Ctrl+Shift+G)" && window.Title == "GIF 녹화", "Recording bar (Korean): tooltip and title");
            ShellTests.WaitUntil(() => window.IsRecording);
            clock.Advance(0.25);
            Check.That(window.TimeLabel == "0:07 / 3:00", "Recording bar (Korean): the time format is the same");
            window.Stop();
            Check.That(window.StateLabel == "GIF 준비 중…", "Recording bar (Korean): preparing message");
            ShellTests.WaitUntil(() => window.Completion.IsCompleted);
        }
        finally
        {
            UiLanguage.Korean = false;
        }
    }

    private static void RecordLoop()
    {
        var calls = 0;
        var time = System.Diagnostics.Stopwatch.StartNew();
        var frames = GifRecordingWindow.Record(() => Frame(Interlocked.Increment(ref calls)), 30, TimeSpan.FromMilliseconds(300), 1000, true, time, null,
            CancellationToken.None, CancellationToken.None);
        Check.That(time.Elapsed >= TimeSpan.FromMilliseconds(300) && frames.Count >= 3 && frames.Count <= 12, "Recording loop: runs until the time limit (" + frames.Count + " frames)");
        Check.That(frames.Sum(frame => frame.Delay) is >= 25 and <= 60, "Recording loop: the delays add up to about the recorded time (" + frames.Sum(frame => frame.Delay) + " cs)");

        var progress = new List<int>();
        frames = GifRecordingWindow.Record(() => Frame(Interlocked.Increment(ref calls)), 60, TimeSpan.FromSeconds(10), 4, true,
            System.Diagnostics.Stopwatch.StartNew(), progress.Add, CancellationToken.None, CancellationToken.None);
        Check.That(frames.Count == 4 && progress.SequenceEqual([1, 2, 3, 4]), "Recording loop: stops at the frame limit and reports each frame");

        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Check.That(GifRecordingWindow.Record(() => Frame(1), 30, TimeSpan.FromSeconds(10), 100, true, System.Diagnostics.Stopwatch.StartNew(), null,
            stop.Token, CancellationToken.None).Count == 0, "Recording loop: a raised stop gives an empty recording");
        using var closing = new CancellationTokenSource();
        closing.Cancel();
        Check.Throws<OperationCanceledException>(() => GifRecordingWindow.Record(() => Frame(1), 30, TimeSpan.FromSeconds(10), 100, true,
            System.Diagnostics.Stopwatch.StartNew(), null, CancellationToken.None, closing.Token), "Recording loop: a closing editor aborts it");
    }

    // Recording -> preview in the editor, with the area and the screen grab replaced

    private static string Json(string folder, bool history = true) => JsonSerializer.Serialize(new
    {
        CheckUpdates = false, AfterCapture = 1, SaveDirectory = folder, FileNameTemplate = "Rec_{yyyy-MM-dd_HHmmss}", CaptureHistory = history
    });

    private static void EditorFlow()
    {
        AfterCaptureTests.ClearHistory();
        using var clock = new FakeClock();
        var folder = Folder();
        using var shell = new ShellTests.Shell(platform: Windows, json: Json(folder));
        var calls = 0;
        shell.Window.GifAreaSource = _ => Task.FromResult<PixelRect?>(new PixelRect(10, 10, 64, 48));
        shell.Window.GifSnapshotSource = (_, _) => Frame(Interlocked.Increment(ref calls));
        var historyBefore = CaptureHistory.List().Count();

        var run = shell.Window.RunCaptureAsync(CaptureMode.Gif);
        Check.That(ShellTests.WaitUntil(() => shell.Window.Recording is { IsRecording: true } bar && bar.FrameCount >= 3),
            "Recording flow: the capture button's GIF mode opens the recording bar and records");
        Check.That(shell.Window.IsBusy && shell.Window.GifPreviews.Count == 0, "Recording flow: busy while recording, no preview yet");
        var second = shell.Window.RunCaptureAsync(CaptureMode.Gif);
        Check.That(second.IsCompleted, "Recording flow: starting GIF capture again (the same shortcut) stops instead of recording again");
        Check.That(ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy), "Recording flow: the run ends after the stop");
        Check.That(shell.Window.GifPreviews.Count == 1 && shell.Window.Recording is null, "Recording flow: stopping opens the preview, not a save dialog");
        var preview = shell.Window.GifPreviews[0];
        Check.That(preview.IsVisible && preview.Recorded.Count >= 3 && preview.Recorded.Width == 64 && preview.Recorded.Height == 48,
            "Recording flow: the preview holds the recorded frames");
        Check.That(!shell.Window.IsBusy, "Recording flow: the editor is free while the preview is open");
        Check.Equal(historyBefore, CaptureHistory.List().Count(), "Recording flow: the GIF is not added to the capture history (the history holds still images)");

        // The editor can capture while the preview is open.
        shell.Window.CaptureSource = _ => Task.FromResult<byte[]?>(Frame(9));
        var still = shell.Window.RunCaptureAsync(CaptureMode.Region);
        Check.That(ShellTests.WaitUntil(() => still.IsCompleted && !shell.Window.IsBusy), "Recording flow: a normal capture still works with the preview open");

        // Save from the preview with a trim.
        preview.SetRange(1, 2);
        Press(preview.SaveButton);
        Check.That(Settled(preview) && preview.LastSavedPath is not null, "Recording flow: the preview saves the trimmed GIF");
        Check.That(DecodeFile(preview.LastSavedPath!).Count == 2, "Recording flow: the saved GIF has the kept frames only");

        // Closing the editor closes the preview too, even unsaved.
        preview.StartSlider.Value = 2;
        Check.That(!preview.Delivered, "Recording flow: setup - the preview has unsaved changes");
        shell.Window.Close();
        Pump();
        Check.That(ShellTests.WaitUntil(() => !preview.IsVisible) && shell.Window.GifPreviews.Count == 0,
            "Recording flow: closing the editor closes the preview without asking");
        AfterCaptureTests.ClearHistory();
    }

    private static void EditorFlowOutcomes()
    {
        using var clock = new FakeClock();
        using var shell = new ShellTests.Shell(platform: Windows, json: Json(Folder()));
        var calls = 0;
        shell.Window.GifSnapshotSource = (_, _) => Frame(Interlocked.Increment(ref calls));

        // The area selection is cancelled: nothing opens, no error.
        shell.Window.GifAreaSource = _ => Task.FromResult<PixelRect?>(null);
        var cancelled = shell.Window.RunCaptureAsync(CaptureMode.Gif);
        Check.That(ShellTests.WaitUntil(() => cancelled.IsCompleted && !shell.Window.IsBusy), "Recording flow: cancelling the area ends the run");
        Check.That(shell.Window.Recording is null && shell.Window.GifPreviews.Count == 0 && !shell.Window.ToastArea.Toasts.Any(toast => toast.Kind == ToastKind.Error),
            "Recording flow: cancelling the area opens nothing and reports no error");

        // Cancel on the bar: no preview.
        shell.Window.GifAreaSource = _ => Task.FromResult<PixelRect?>(new PixelRect(0, 0, 64, 48));
        var run = shell.Window.RunCaptureAsync(CaptureMode.Gif);
        ShellTests.WaitUntil(() => shell.Window.Recording is { FrameCount: >= 2 });
        shell.Window.Recording!.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check.That(ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy) && shell.Window.GifPreviews.Count == 0,
            "Recording flow: Cancel on the bar gives no preview");

        // Stopped before a single frame: a notice, no preview.
        run = shell.Window.RunCaptureAsync(CaptureMode.Gif);
        ShellTests.WaitUntil(() => shell.Window.Recording is not null);
        _ = shell.Window.RunCaptureAsync(CaptureMode.Gif);
        Check.That(ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy), "Recording flow: an immediate stop ends the run");
        Check.That(shell.Window.GifPreviews.Count == 0 && shell.Window.ToastArea.Toasts.Any(toast => toast.Message == "Nothing was recorded."),
            "Recording flow: nothing recorded gives a notice and no preview");

        // Two recordings in a row: two independent previews.
        for (var round = 0; round < 2; round++)
        {
            run = shell.Window.RunCaptureAsync(CaptureMode.Gif);
            ShellTests.WaitUntil(() => shell.Window.Recording is { FrameCount: >= 2 });
            _ = shell.Window.RunCaptureAsync(CaptureMode.Gif);
            ShellTests.WaitUntil(() => run.IsCompleted && !shell.Window.IsBusy);
        }
        Check.That(shell.Window.GifPreviews.Count == 2, "Recording flow: a second recording opens a second preview");
        Check.That(!ReferenceEquals(shell.Window.GifPreviews[0].Recorded[0].Png, shell.Window.GifPreviews[1].Recorded[0].Png), "Recording flow: each preview has its own frames");
        foreach (var preview in shell.Window.GifPreviews.ToArray())
            Discard(preview);
        Check.That(shell.Window.GifPreviews.Count == 0, "Recording flow: closing a preview removes it from the editor");
    }

    // Long-press carry-over: a hold that opened the menu must not leave anything that swallows a later keyboard activation.

    private static string HoldJson() =>
        """{"CheckUpdates":false,"AfterCapture":1,"CopyOnCapture":false,"CaptureHistory":false,"LastCaptureMode":0}""";

    private static void HoldCarryOver()
    {
        using var clock = new FakeClock();
        using var shell = new ShellTests.Shell(platform: Windows, json: HoldJson());
        var window = shell.Window;
        var button = window.CaptureButton;
        var menu = button.ContextMenu!;
        var captured = 0;
        window.CaptureSource = _ =>
        {
            captured++;
            return Task.FromResult<byte[]?>(TestImages.Png(40, 30, SKColors.Orange));
        };
        IPointer? pointer = null;
        button.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, RoutingStrategies.Tunnel);
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;

        // 1. Hold, then the press ends without any click reaching the button (the pointer is taken away); the menu is closed.
        window.MouseDown(center, MouseButton.Left);
        clock.Advance(EditorWindow.HoldDelay + TimeSpan.FromMilliseconds(50));
        shell.Pump();
        Check.That(menu.IsOpen && captured == 0, "Long press: holding opens the menu and captures nothing");
        pointer!.Capture(null);
        shell.Pump();
        menu.Close();
        shell.Pump();
        window.MouseUp(new Point(center.X + 80, center.Y + 80), MouseButton.Left);
        shell.Pump();
        Check.That(captured == 0 && !window.IsBusy, "Long press: the press that ended without a click captured nothing");
        Invoke(button);
        Check.That(ShellTests.WaitUntil(() => captured == 1 && !window.IsBusy), "Long press: a keyboard or accessibility activation afterwards is not swallowed");

        // 2. Hold, then the normal release: the click is stopped, and the next activation works.
        window.MouseDown(center, MouseButton.Left);
        clock.Advance(EditorWindow.HoldDelay + TimeSpan.FromMilliseconds(50));
        shell.Pump();
        Check.That(menu.IsOpen, "Long press (release): the menu opens again");
        window.MouseUp(center, MouseButton.Left);
        shell.Pump();
        Check.That(captured == 1 && !button.IsPressed, "Long press (release): letting go captures nothing and the button is not left pressed");
        menu.Close();
        shell.Pump();
        Invoke(button);
        Check.That(ShellTests.WaitUntil(() => captured == 2 && !window.IsBusy), "Long press (release): the next activation captures");

        // 3. The same through the keyboard: Enter on the focused button after a hold.
        window.MouseDown(center, MouseButton.Left);
        clock.Advance(EditorWindow.HoldDelay + TimeSpan.FromMilliseconds(50));
        shell.Pump();
        window.MouseUp(center, MouseButton.Left);
        menu.Close();
        shell.Pump();
        button.Focus();
        shell.Key(global::Avalonia.Input.Key.Enter);
        Check.That(ShellTests.WaitUntil(() => captured == 3 && !window.IsBusy), "Long press (keyboard): Enter on the button captures after a hold");

        // 4. Plain clicks are unaffected, and a click after a hold with no release in between is a normal click.
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Check.That(ShellTests.WaitUntil(() => captured == 4 && !window.IsBusy), "Long press: a plain click still captures");
        window.MouseDown(center, MouseButton.Left);
        clock.Advance(EditorWindow.HoldDelay + TimeSpan.FromMilliseconds(50));
        window.MouseUp(center, MouseButton.Left);
        menu.Close();
        shell.Pump();
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Check.That(ShellTests.WaitUntil(() => captured == 5 && !window.IsBusy), "Long press: the click after a hold captures as usual");
    }

    private static void Invoke(Button button)
    {
        var peer = ControlAutomationPeer.CreatePeerForElement(button);
        ((IInvokeProvider)peer).Invoke();
        Pump();
    }

    // Review round: clipboard file lifetime, GIF drag data, save-as ordering, preview frame cache.

    private sealed class FailingStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("disk full");
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new IOException("disk full");
    }

    private static void ReviewFixes()
    {
        FileLifetime();
        DragData();
        SaveAsOrdering();
        FrameCache();
        Check.That(!UiLanguage.Korean, "Review: setup - English");
        UiLanguage.Korean = true;
        Check.Equal("GIF 이미지", UiLanguage.Get("GIF image"), "Save dialog: the GIF file type name is translated");
        UiLanguage.Korean = false;
    }

    private static void FileLifetime()
    {
        using var clock = new FakeClock();
        var window = Open(Frames(10, 20, 5), Prefs(Folder()));
        var written = new List<string>();
        window.FileClipboardWriter = path =>
        {
            written.Add(path);
            return Task.CompletedTask;
        };
        Press(window.CopyButton);
        Settled(window);
        var path = written[0];
        Check.That(DragExport.IsInUse(path), "GIF file lifetime: a copied file is marked as handed out");
        File.SetLastWriteTime(path, DateTime.Now.AddHours(-5));
        Press(window.CopyButton);
        Settled(window);
        Check.That(written.Count == 2 && written[1] == path && DateTime.Now - File.GetLastWriteTime(path) < TimeSpan.FromMinutes(1),
            "GIF file lifetime: copying again with the file reused renews its time stamp");

        var stale = Path.Combine(DragExport.Folder, "SnipIt_stale.gif");
        File.WriteAllBytes(stale, [1]);
        File.SetLastWriteTime(stale, DateTime.Now.AddHours(-5));
        var stalePng = Path.Combine(DragExport.Folder, "SnipIt_stale.png");
        File.WriteAllBytes(stalePng, [1]);
        File.SetLastWriteTime(stalePng, DateTime.Now.AddHours(-5));
        DragExport.CleanupAtExit(DateTime.Now.AddHours(3));
        Check.That(File.Exists(path), "GIF file lifetime: the exit clean-up keeps a file that was put on the clipboard in this run");
        Check.That(!File.Exists(stale) && !File.Exists(stalePng), "GIF file lifetime: other old drag files still go");

        // Only the most recent few are kept.
        var marked = Enumerable.Range(0, DragExport.KeptFiles + 1).Select(index => Path.Combine(DragExport.Folder, $"SnipIt_kept{index}.gif")).ToArray();
        foreach (var file in marked)
        {
            File.WriteAllBytes(file, [1]);
            DragExport.MarkInUse(file);
        }
        Check.That(!DragExport.IsInUse(path) && DragExport.IsInUse(marked[^1]) && !DragExport.IsInUse(marked[0]),
            "GIF file lifetime: only the most recent files are kept (" + DragExport.KeptFiles + ")");
        DragExport.CleanupAtExit(DateTime.Now.AddHours(3));
        Check.That(!File.Exists(path) && !File.Exists(marked[0]) && marked.Skip(1).All(File.Exists),
            "GIF file lifetime: an older marked file is cleaned up once newer ones took its place");
        foreach (var file in marked)
            File.Delete(file);

        // A drag marks the file as well.
        var drag = Open(Frames(10, 10), Prefs(Folder()));
        var started = new List<string>();
        drag.FileDragStarter = (_, file, _) =>
        {
            started.Add(file);
            return Task.FromResult(DragDropEffects.Copy);
        };
        var (down, moved) = ChipPoints(drag);
        drag.MouseDown(down, MouseButton.Left);
        drag.MouseMove(moved);
        ShellTests.WaitUntil(() => started.Count == 1);
        drag.MouseUp(moved, MouseButton.Left);
        Check.That(started.Count == 1 && DragExport.IsInUse(started[0]), "GIF file lifetime: a file prepared for a drag is marked as handed out");
        Discard(drag);
        Discard(window);
        FilesOutsideTheTemporaryFolder();
    }

    // A saved capture dragged out of the film strip is the user's file: it is not touched and it takes no place in the list.
    private static void FilesOutsideTheTemporaryFolder()
    {
        var inside = Enumerable.Range(0, DragExport.KeptFiles).Select(index => Path.Combine(DragExport.Folder, $"SnipIt_own{index}.gif")).ToArray();
        foreach (var file in inside)
        {
            File.WriteAllBytes(file, [1]);
            DragExport.MarkInUse(file);
        }
        var history = Path.Combine(Folder(), "SnipIt_history.png");
        File.WriteAllBytes(history, [1]);
        var old = DateTime.Now.AddDays(-3);
        File.SetLastWriteTime(history, old);
        DragExport.MarkInUse(history);
        Check.That(File.GetLastWriteTime(history) == old, "Drag marks: a file outside the temporary folder keeps its modification time");
        Check.That(!DragExport.IsInUse(history) && inside.All(DragExport.IsInUse),
            "Drag marks: it takes no place in the list, so the temporary files stay protected");

        var sibling = Path.Combine(Path.GetDirectoryName(DragExport.Folder)!, Path.GetFileName(DragExport.Folder) + "-other");
        Directory.CreateDirectory(sibling);
        var near = Path.Combine(sibling, "SnipIt_near.png");
        File.WriteAllBytes(near, [1]);
        File.SetLastWriteTime(near, old);
        DragExport.MarkInUse(near);
        Check.That(File.GetLastWriteTime(near) == old && !DragExport.IsInUse(near), "Drag marks: a folder whose name only starts like the temporary one does not count");
        var dotted = Path.Combine(DragExport.Folder, "..", Path.GetFileName(history));
        var backup = Path.Combine(Folder(), "SnipIt_dots.png");
        File.WriteAllBytes(backup, [1]);
        File.SetLastWriteTime(backup, old);
        DragExport.MarkInUse(Path.Combine(DragExport.Folder, "..", "gif-tests", Path.GetFileName(Path.GetDirectoryName(backup)!), "SnipIt_dots.png"));
        Check.That(File.GetLastWriteTime(backup) == old && dotted.Length > 0, "Drag marks: a path that climbs out of the temporary folder is resolved first");

        var temp = Path.Combine(DragExport.Folder, "SnipIt_temp.gif");
        File.WriteAllBytes(temp, [1]);
        File.SetLastWriteTime(temp, old);
        DragExport.MarkInUse(temp);
        Check.That(DateTime.Now - File.GetLastWriteTime(temp) < TimeSpan.FromMinutes(1) && DragExport.IsInUse(temp),
            "Drag marks: a file in the temporary folder is still renewed and kept");
        foreach (var file in inside.Append(temp))
            File.Delete(file);
    }

    private static void DragData()
    {
        var window = Open(Frames(10, 10), Prefs(Folder()));
        var gif = ImageExport.EncodeGif(Frames(10, 10), 64, 48);
        var gifPath = DragExport.CreateFile(gif, Moment, ".gif");
        var png = Frame(1);
        var pngPath = DragExport.CreateFile(png, Moment, ".png");
        var gifFile = window.StorageProvider.TryGetFileFromPathAsync(gifPath).GetAwaiter().GetResult();
        var pngFile = window.StorageProvider.TryGetFileFromPathAsync(pngPath).GetAwaiter().GetResult();
        Check.That(gifFile is not null && pngFile is not null, "Drag data: setup - the storage provider finds the files");

        using (var data = DragExport.CreateData(gifFile, gifPath, gif, out var bitmap))
        {
            var formats = data.Items.SelectMany(item => item.Formats).ToArray();
            Check.That(bitmap is null && formats.Contains(DataFormat.File) && !formats.Contains(DataFormat.Bitmap),
                "Drag data (GIF): the file only, no still bitmap of the first frame");
        }
        using (var data = DragExport.CreateData(pngFile, pngPath, png, out var bitmap))
        {
            using var held = bitmap;
            var formats = data.Items.SelectMany(item => item.Formats).ToArray();
            Check.That(bitmap is not null && formats.Contains(DataFormat.File) && formats.Contains(DataFormat.Bitmap),
                "Drag data (PNG): still the file and the bitmap");
        }
        Check.Throws<IOException>(() => DragExport.CreateData(null, gifPath, gif, out _), "Drag data (GIF): without the file there is nothing to hand over");
        using (var data = DragExport.CreateData(null, pngPath, png, out var bitmap))
        {
            using var held = bitmap;
            Check.That(bitmap is not null && data.Items.SelectMany(item => item.Formats).Contains(DataFormat.Bitmap), "Drag data (PNG): without a file the bitmap still goes");
        }
        Discard(window);
    }

    private static void SaveAsOrdering()
    {
        using var clock = new FakeClock();
        var folder = Folder();
        var target = Path.Combine(folder, "late.gif");
        var window = Open([.. Enumerable.Range(0, 150).Select(index => new GifFrame(Frame(index, 240, 160), 5))], Prefs(folder));
        var opened = 0;
        window.SavePicker = _ => Task.FromResult<GifPreviewWindow.GifSaveTarget?>(new GifPreviewWindow.GifSaveTarget(() =>
        {
            opened++;
            return Task.FromResult<Stream>(new FileStream(target, FileMode.Create, FileAccess.Write));
        }, "late.gif", target));
        _ = window.SaveAsAsync();
        Check.That(window.IsBusy && window.EncodingVisible, "Save as: the GIF is encoded after the file was chosen");
        window.CancelEncodingButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check.That(Settled(window), "Save as: cancelling the encoding ends it");
        Check.That(opened == 0 && !File.Exists(target) && !window.Delivered, "Save as: cancelling the encoding never opened or created the file");
        Discard(window);

        var small = Open(Frames(10, 20), Prefs(folder));
        var deleted = 0;
        small.SavePicker = _ => Task.FromResult<GifPreviewWindow.GifSaveTarget?>(new GifPreviewWindow.GifSaveTarget(
            () => Task.FromResult<Stream>(new FailingStream()), "failed.gif", target, () =>
            {
                deleted++;
                return Task.CompletedTask;
            }));
        Press(small.SaveAsButton);
        Settled(small);
        Check.That(small.StatusIsError && !small.Delivered && deleted == 1 && small.LastSavedPath is null,
            "Save as: a write that fails removes the file it opened and reports it in words");
        Check.That(!small.StatusMessage.Contains("disk full"), "Save as: no raw error text");

        var denied = 0;
        small.SavePicker = _ => Task.FromResult<GifPreviewWindow.GifSaveTarget?>(new GifPreviewWindow.GifSaveTarget(
            () => throw new UnauthorizedAccessException("no"), "denied.gif", target, () =>
            {
                denied++;
                return Task.CompletedTask;
            }));
        Press(small.SaveAsButton);
        Settled(small);
        Check.That(small.StatusIsError && denied == 0, "Save as: when the file cannot even be opened nothing is deleted (it may be the user's own file)");
        Discard(small);
    }

    private static void FrameCache()
    {
        using var clock = new FakeClock();
        var window = Open([.. Enumerable.Range(0, 8).Select(index => new GifFrame(Frame(index), 10))], Prefs(Folder()));
        Check.That(window.FrameCacheCapacity == 8, "Frame cache: the limit holds the whole short clip");
        Check.That(ShellTests.WaitUntil(() => window.FramesCached == 8), "Frame cache: the upcoming frames are decoded in the background");
        Check.That(window.UiThreadDecodes == 1, "Frame cache: only the first frame was decoded on the UI thread");
        for (var step = 0; step < 20; step++)
            clock.Advance(0.1);
        Check.That(window.UiThreadDecodes == 1 && window.IsPlaying && window.CurrentIndex == 20 % 8,
            "Frame cache: playing through the loop decodes nothing on the UI thread (frame " + window.CurrentIndex + ")");
        window.FrameSlider.Value = 5;
        Check.That(window.UiThreadDecodes == 1 && window.StageImage.Source is not null, "Frame cache: scrubbing to a cached frame decodes nothing either");
        Discard(window);
        Check.That(window.FramesCached == 0 && window.StageImage.Source is null, "Frame cache: closing the window releases every frame");

        // A small limit keeps few frames; the shown one is never dropped.
        var saved = GifFrameCache.LimitBytes;
        GifFrameCache.LimitBytes = 4L * 64 * 48 * 4;
        try
        {
            var tight = Open([.. Enumerable.Range(0, 12).Select(index => new GifFrame(Frame(index), 10))], Prefs(Folder()));
            Check.That(tight.FrameCacheCapacity == 4, "Frame cache (limit): the memory limit gives four frames of this size");
            var most = 0;
            var intact = true;
            for (var step = 0; step < 30; step++)
            {
                clock.Advance(0.1);
                ShellTests.Pause(15);
                most = Math.Max(most, tight.FramesCached);
                intact &= tight.StageImage.Source is { Size.Width: > 0 };
            }
            Check.That(most <= 4 && most >= 2, "Frame cache (limit): never more than the limit holds (" + most + ")");
            Check.That(intact, "Frame cache (limit): the frame on screen is always a live bitmap");
            Check.That(tight.IsPlaying && tight.CurrentIndex == 30 % 12, "Frame cache (limit): playback timing is the same with a small cache");
            tight.FrameSlider.Value = 9;
            Check.That(tight.CurrentIndex == 9 && tight.StageImage.Source is { Size.Width: > 0 }, "Frame cache (limit): a jump to an uncached frame still shows it");
            Discard(tight);
        }
        finally
        {
            GifFrameCache.LimitBytes = saved;
        }

        // The cache on its own: reduced size, and a frame that cannot be decoded.
        var clip = new GifClip([.. Enumerable.Range(0, 3).Select(index => new GifFrame(Frame(index, 640, 400), 10))]);
        var reduced = new GifFrameCache(clip, 320, 64L * 1024 * 1024);
        var bitmap = reduced.Get(1);
        Check.That(bitmap is { Size: { Width: 320, Height: 200 } }, "Frame cache: frames are reduced to the preview width");
        Check.That(ReferenceEquals(bitmap, reduced.Get(1)) && reduced.UiThreadDecodes == 1, "Frame cache: a second request is served from the cache");
        reduced.Release();
        var decodes = reduced.UiThreadDecodes;
        Check.That(reduced.Count == 0 && reduced.Get(0) is null && reduced.Get(1) is null && reduced.Count == 0 && reduced.UiThreadDecodes == decodes,
            "Frame cache: after release nothing is kept and nothing is decoded (no bitmap is handed out that nobody owns)");

        // A frame that cannot be decoded does not change which frame is on screen, so that one is not dropped as the oldest.
        var good = Frame(0, 160, 100);
        var damaged = new GifFrame([.. good[..24], .. Enumerable.Repeat((byte)7, 200)], 10);
        var mixed = new GifClip([new GifFrame(good, 10), new GifFrame(Frame(1, 160, 100), 10), new GifFrame(Frame(2, 160, 100), 10), damaged,
            new GifFrame(Frame(3, 160, 100), 10), new GifFrame(Frame(4, 160, 100), 10)]);
        var small = new GifFrameCache(mixed, 160, 3L * 160 * 100 * 4);
        Check.That(small.Capacity == 3, "Frame cache (damaged): setup - room for three frames");
        var shownBitmap = small.Get(0);
        Check.That(shownBitmap is not null && small.Get(3) is null, "Frame cache (damaged): a frame that cannot be decoded gives null");
        small.Prefetch([1, 2]);
        Check.That(ShellTests.WaitUntil(() => small.Count == 3), "Frame cache (damaged): the other frames are prefetched");
        small.Prefetch([4, 5]);
        ShellTests.Pause(300);
        var before = small.UiThreadDecodes;
        Check.That(ReferenceEquals(small.Get(0), shownBitmap) && small.UiThreadDecodes == before && small.Count <= 3,
            "Frame cache (damaged): the frame that was on screen is still cached after newer frames arrived");
        small.Release();
    }

    // Pictures for a visual check; only when SNIPIT_GIF_SCREENSHOTS names a folder.

    private static byte[] Scene(int index, int count, int width = 640, int height = 400)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        using (var paint = new SKPaint())
        {
            paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height),
                [SKColor.FromHsv(210, 40, 96), SKColor.FromHsv(260, 50, 82)], SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, width, height, paint);
        }
        using var card = new SKPaint { Color = new SKColor(255, 255, 255, 235), IsAntialias = true };
        canvas.DrawRoundRect(width * 0.08f, height * 0.14f, width * 0.84f, height * 0.62f, 14, 14, card);
        using var ink = new SKPaint { Color = new SKColor(30, 40, 60), IsAntialias = true };
        using var font = new SKFont { Size = 26 };
        canvas.DrawText($"Deploy progress {index * 100 / Math.Max(1, count - 1)}%", width * 0.12f, height * 0.30f, font, ink);
        using var track = new SKPaint { Color = new SKColor(210, 220, 235), IsAntialias = true };
        canvas.DrawRoundRect(width * 0.12f, height * 0.42f, width * 0.76f, 18, 9, 9, track);
        using var fill = new SKPaint { Color = new SKColor(27, 100, 218), IsAntialias = true };
        canvas.DrawRoundRect(width * 0.12f, height * 0.42f, Math.Max(18, width * 0.76f * index / Math.Max(1, count - 1)), 18, 9, 9, fill);
        canvas.DrawCircle(width * (0.2f + 0.6f * index / Math.Max(1, count - 1)), height * 0.62f, 22, fill);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void Shot(Window window, string folder, string name)
    {
        ShellTests.Pause(250);
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered for " + name);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        frame.Save(file, new PngBitmapEncoderOptions());
        Console.WriteLine("  wrote " + name + ".png");
    }

    private static void Screenshots()
    {
        var folder = Environment.GetEnvironmentVariable("SNIPIT_GIF_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(folder))
        {
            Console.WriteLine("SKIP GIF screenshots (set SNIPIT_GIF_SCREENSHOTS to a folder to write them)");
            return;
        }
        Directory.CreateDirectory(folder);
        using var clock = new FakeClock();
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            AppTheme.Apply(theme);
            var name = theme.ToLowerInvariant();

            var count = 0;
            var bar = OpenBar(Prefs(Folder()), (_, _) => Scene(Interlocked.Increment(ref count) % 40, 40), () => TimeSpan.FromSeconds(7.4));
            ShellTests.WaitUntil(() => bar.IsRecording && bar.FrameCount >= 12);
            clock.Advance(0.25);
            Shot(bar, folder, "gif-recording-bar-" + name);
            bar.Close();

            var frames = Enumerable.Range(0, 24).Select(index => new GifFrame(Scene(index, 24), 8)).ToArray();
            var window = Open(frames, Prefs(Folder()));
            window.StartSlider.Value = 5;
            window.EndSlider.Value = 17;
            window.FrameSlider.Value = 9;
            Shot(window, folder, "gif-preview-" + name);
            window.FileClipboardWriter = _ => Task.CompletedTask;
            Press(window.CopyButton);
            Settled(window);
            Shot(window, folder, "gif-preview-copied-" + name);
            window.StartSlider.Value = 6;
            Press(window.CloseButton);
            Shot(window, folder, "gif-preview-close-question-" + name);
            Discard(window);
        }
        AppTheme.Apply(AppTheme.Auto);
        Check.That(Directory.GetFiles(folder, "gif-*.png").Length >= 8, "GIF screenshots: files were written to " + folder);
    }

    // Closes a preview that has unsaved changes: asks, then answers 'Close anyway'.
    private static void Discard(GifPreviewWindow window)
    {
        if (!window.IsVisible)
            return;
        window.RequestClose();
        Pump();
        if (window.IsVisible && window.ConfirmVisible)
            Press(window.ConfirmCloseButton);
        Pump();
    }
}
