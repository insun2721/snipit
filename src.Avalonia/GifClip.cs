using System.Buffers.Binary;
using System.Globalization;

namespace SnipIt.Desktop;

// One recorded frame: PNG bytes and how long it stays on screen, in hundredths of a second (the unit a GIF stores).
internal readonly record struct GifFrame(byte[] Png, int Delay);

internal sealed record GifRecordingResult(IReadOnlyList<GifFrame> Frames);

// Collects frames while recording. A frame that is identical to the one before is not kept; the earlier frame stays
// longer instead, so a still screen costs no memory and the GIF keeps its real timing.
internal sealed class GifFrameCollector(bool skipDuplicates, int lastFrameDelay)
{
    private readonly List<GifFrame> frames = [];
    private TimeSpan lastTime;

    internal int Count => frames.Count;

    internal void Add(byte[] png, TimeSpan time)
    {
        if (frames.Count > 0)
        {
            var previous = frames[^1];
            frames[^1] = previous with { Delay = previous.Delay + Math.Max(1, (int)Math.Round((time - lastTime).TotalMilliseconds / 10)) };
        }
        if (frames.Count == 0 || !skipDuplicates || !png.AsSpan().SequenceEqual(frames[^1].Png))
            frames.Add(new GifFrame(png, 0));
        lastTime = time;
    }

    // The last frame has no successor to measure against; it gets one frame interval.
    internal IReadOnlyList<GifFrame> Finish()
    {
        if (frames.Count > 0)
            frames[^1] = frames[^1] with { Delay = frames[^1].Delay + Math.Max(1, lastFrameDelay) };
        return frames;
    }
}

// The recording as the preview window edits it: which frames are kept (a range of at least one frame), how long that is
// and roughly how large the GIF will be. The frames themselves are never copied; trimming only moves the range.
internal sealed class GifClip
{
    // GIF stores palette pictures; screen content in PNG form is a fair guide to the size the GIF ends up with.
    private const double GifToPngRatio = 1.2;
    private const int Overhead = 800;

    private readonly IReadOnlyList<GifFrame> frames;

    internal GifClip(IReadOnlyList<GifFrame> frames)
    {
        if (frames.Count == 0)
            throw new ArgumentException("A clip needs at least one frame.", nameof(frames));
        this.frames = frames;
        (Width, Height) = PngSize(frames[0].Png);
        End = frames.Count - 1;
    }

    internal int Width { get; }
    internal int Height { get; }
    internal int Count => frames.Count;
    internal int Start { get; private set; }
    internal int End { get; private set; }
    internal int SelectedCount => End - Start + 1;
    internal bool IsTrimmed => Start > 0 || End < Count - 1;

    internal GifFrame this[int index] => frames[index];

    internal int ClampIndex(int index) => Math.Clamp(index, 0, Count - 1);

    // The start never passes the end and the end never passes the start, so one frame always stays.
    internal bool SetStart(int index) => SetRange(Math.Min(ClampIndex(index), End), End);

    internal bool SetEnd(int index) => SetRange(Start, Math.Max(ClampIndex(index), Start));

    // Both ends are clamped into the clip; if they are given crossed, the end moves up to the start.
    internal bool SetRange(int start, int end)
    {
        var newStart = ClampIndex(start);
        var newEnd = Math.Max(newStart, ClampIndex(end));
        if (newStart == Start && newEnd == End)
            return false;
        Start = newStart;
        End = newEnd;
        return true;
    }

    internal IReadOnlyList<GifFrame> Selected() => [.. Enumerable.Range(Start, SelectedCount).Select(index => frames[index])];

    internal TimeSpan Duration(int from, int to)
    {
        long total = 0;
        for (var index = ClampIndex(from); index <= ClampIndex(to); index++)
            total += frames[index].Delay;
        return TimeSpan.FromMilliseconds(total * 10);
    }

    internal TimeSpan SelectedDuration => Duration(Start, End);
    internal TimeSpan TotalDuration => Duration(0, Count - 1);

    internal long EstimatedBytes
    {
        get
        {
            double total = Overhead;
            for (var index = Start; index <= End; index++)
                total += frames[index].Png.Length * GifToPngRatio;
            return (long)total;
        }
    }

    // The frame that follows during looped playback of the kept range.
    internal int NextInRange(int current) => current < Start || current >= End ? Start : current + 1;

    internal static (int Width, int Height) PngSize(byte[] png)
    {
        if (png.Length < 24 || png[0] != 0x89 || png[1] != (byte)'P' || png[2] != (byte)'N' || png[3] != (byte)'G')
            throw new InvalidDataException("Could not read the recorded frame.");
        var width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4));
        var height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4));
        if (width is 0 or > 65535 || height is 0 or > 65535)
            throw new InvalidDataException("Could not read the recorded frame.");
        return ((int)width, (int)height);
    }

    // m:ss, as in the recording bar (0:07 / 3:00).
    internal static string FormatTime(TimeSpan time)
    {
        var seconds = (int)Math.Max(0, Math.Floor(time.TotalSeconds));
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");
    }

    internal static string FormatSeconds(TimeSpan time) =>
        string.Format(UiLanguage.Get("{0} s"), time.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture));

    internal static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes} B"),
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024d:0} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024d * 1024):0.0} MB")
    };
}

internal static class GifFiles
{
    private const int MaxAttempts = 999;

    // Writes the GIF as <name>.gif, or <name>_2.gif, <name>_3 ... when the name is taken, into the save folder under the file
    // name pattern. Returns the path.
    internal static string Save(byte[] gif, DesktopPreferences preferences, DateTime now)
    {
        var directory = InstantSave.FolderFor(preferences);
        var name = FileNameTemplate.Render(preferences.FileNameTemplate, now);
        Directory.CreateDirectory(directory);
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var path = Path.Combine(directory, attempt == 1 ? $"{name}.gif" : $"{name}_{attempt}.gif");
            FileStream output;
            try
            {
                output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
            catch (IOException) when (File.Exists(path))
            {
                continue;
            }
            try
            {
                using (output)
                    output.Write(gif);
            }
            catch
            {
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
            return path;
        }
        throw new IOException("Too many files with the same name.");
    }
}
