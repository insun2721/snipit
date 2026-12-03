using System.Collections;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Avalonia;
using SkiaSharp;
using Tmds.DBus;

namespace SnipIt.Desktop;

// Reading the screen on Wayland, where an app may only see what the user shares with it: the desktop's ScreenCast
// portal asks which display to share (once; later casts reuse the choice), and GStreamer's PipeWire source hands
// the frames over. For a scrolling capture the RemoteDesktop portal, where the desktop has it, also lets SnipIt
// turn the wheel; without it the user scrolls and SnipIt joins what passes.
[SupportedOSPlatform("linux")]
internal sealed partial class LinuxScreenCast : IDisposable
{
    private const string Service = "org.freedesktop.portal.Desktop";
    private static readonly ObjectPath Desktop = new("/org/freedesktop/portal/desktop");
    private readonly Connection connection;
    private readonly ObjectPath session;
    private readonly IRemoteDesktopPortal? remote;
    private readonly uint node;
    // Where the shared display is, in the coordinates SnipIt's windows use.
    private readonly PixelRect display;
    private readonly Process player;
    private readonly object gate = new();
    private byte[]? frame;
    private int frameWidth, frameHeight;
    private bool disposed;

    internal static LinuxScreenCast? Current { get; private set; }

    // The part of the screen a scrolling capture follows, dragged out after the cast started.
    internal PixelRect? ScrollArea { get; set; }

    internal bool CanScroll => remote is not null;

    private LinuxScreenCast(Connection connection, ObjectPath session, IRemoteDesktopPortal? remote, uint node, PixelRect display, Process player)
    {
        this.connection = connection;
        this.session = session;
        this.remote = remote;
        this.node = node;
        this.display = display;
        this.player = player;
        new Thread(ReadFrames) { IsBackground = true, Name = "SnipIt screen cast" }.Start();
        // gst-launch reports the negotiated size among its messages on standard output; the frames come on standard error.
        player.OutputDataReceived += (_, e) =>
        {
            if (e.Data is { } line && line.Contains("fdsink0.GstPad:sink: caps") && CapsSize().Match(line) is { Success: true } size)
            {
                lock (gate)
                {
                    frameWidth = int.Parse(size.Groups[1].Value);
                    frameHeight = int.Parse(size.Groups[2].Value);
                    Monitor.PulseAll(gate);
                }
            }
        };
        player.BeginOutputReadLine();
    }

    [GeneratedRegex(@"width=\(int\)(\d+), height=\(int\)(\d+)")]
    private static partial Regex CapsSize();

    private static string TokenFile(string kind) => Path.Combine(DesktopPreferences.Storage, $"wayland-{kind}.token");

    // Null when the user declined to share the screen.
    internal static async Task<LinuxScreenCast?> StartAsync(bool cursor, bool scroll, CancellationToken token)
    {
        Current?.Dispose();
        var connection = new Connection(Address.Session);
        try
        {
            var info = await connection.ConnectAsync().WaitAsync(token);
            var cast = connection.CreateProxy<IScreenCastPortal>(Service, Desktop);
            IRemoteDesktopPortal? remote = scroll ? connection.CreateProxy<IRemoteDesktopPortal>(Service, Desktop) : null;
            var kind = remote is null ? "cast" : "remote";
            var restore = File.Exists(TokenFile(kind)) ? File.ReadAllText(TokenFile(kind)).Trim() : "";
            ObjectPath session;
            IDictionary<string, object>? started;
            try
            {
                session = await CreateSessionAsync(connection, info.LocalName, remote, cast, token);
            }
            catch (DBusException) when (remote is not null)
            {
                // A desktop without remote control still shares the screen; the user then scrolls.
                remote = null;
                kind = "cast";
                restore = File.Exists(TokenFile(kind)) ? File.ReadAllText(TokenFile(kind)).Trim() : "";
                session = await CreateSessionAsync(connection, info.LocalName, null, cast, token);
            }
            if (remote is not null)
            {
                var devices = new Dictionary<string, object> { ["types"] = 2u /* pointer */, ["persist_mode"] = 2u };
                if (restore.Length > 0)
                    devices["restore_token"] = restore;
                if (await PortalRequest.RunAsync(connection, info.LocalName, handle =>
                        remote.SelectDevicesAsync(session, With(devices, handle)), token) is null)
                    return Decline(connection);
            }
            var sources = new Dictionary<string, object>
            {
                ["types"] = 1u /* monitor */, ["multiple"] = false, ["cursor_mode"] = cursor ? 2u /* embedded */ : 1u /* hidden */
            };
            if (remote is null)
            {
                sources["persist_mode"] = 2u;
                if (restore.Length > 0)
                    sources["restore_token"] = restore;
            }
            if (await PortalRequest.RunAsync(connection, info.LocalName, handle => cast.SelectSourcesAsync(session, With(sources, handle)), token) is null)
                return Decline(connection);
            started = await PortalRequest.RunAsync(connection, info.LocalName, handle => remote is not null
                ? remote.StartAsync(session, "", With(new Dictionary<string, object>(), handle))
                : cast.StartAsync(session, "", With(new Dictionary<string, object>(), handle)), token);
            if (started is null)
                return Decline(connection);
            if (started.TryGetValue("restore_token", out var saved) && saved is string next)
            {
                Directory.CreateDirectory(DesktopPreferences.Storage);
                File.WriteAllText(TokenFile(kind), next);
            }
            // streams is a(ua{sv}): the PipeWire node of each shared display with its place and size.
            if (!started.TryGetValue("streams", out var value) || value is not IEnumerable streams ||
                streams.Cast<object>().FirstOrDefault() is not ITuple { Length: 2 } stream ||
                stream[0] is not uint node || stream[1] is not IDictionary<string, object> properties)
                throw new InvalidOperationException("The desktop did not share a screen.");
            var display = properties.TryGetValue("position", out var position) && position is ITuple { Length: 2 } at &&
                properties.TryGetValue("size", out var size) && size is ITuple { Length: 2 } extent
                ? new PixelRect((int)at[0]!, (int)at[1]!, (int)extent[0]!, (int)extent[1]!)
                : new PixelRect(0, 0, 0, 0);
            var pipe = await cast.OpenPipeWireRemoteAsync(session, new Dictionary<string, object>()).WaitAsync(token);
            var player = StartPlayer(pipe, node);
            var started2 = new LinuxScreenCast(connection, session, remote, node, display, player);
            Current = started2;
            await Task.Run(() => started2.WaitForFrame(TimeSpan.FromSeconds(8)), token);
            return started2;
        }
        catch
        {
            connection.Dispose();
            throw;
        }

        static LinuxScreenCast? Decline(Connection connection)
        {
            connection.Dispose();
            return null;
        }
    }

    private static Dictionary<string, object> With(Dictionary<string, object> options, string handle)
    {
        options["handle_token"] = handle;
        return options;
    }

    private static async Task<ObjectPath> CreateSessionAsync(Connection connection, string sender, IRemoteDesktopPortal? remote,
        IScreenCastPortal cast, CancellationToken token)
    {
        var options = new Dictionary<string, object> { ["session_handle_token"] = PortalRequest.Token() };
        var created = await PortalRequest.RunAsync(connection, sender, handle => remote is not null
            ? remote.CreateSessionAsync(With(options, handle))
            : cast.CreateSessionAsync(With(options, handle)), token)
            ?? throw new OperationCanceledException();
        // The portal names the session with a string for historical reasons.
        return created.TryGetValue("session_handle", out var value)
            ? value is ObjectPath path ? path : new ObjectPath((string)value)
            : throw new InvalidOperationException("The desktop did not start a screen cast.");
    }

    // gst-launch-1.0 reads the PipeWire stream through the portal's connection, passed on as an inherited file
    // descriptor, and writes raw BGRx frames to its standard error, keeping standard output for its messages.
    private static Process StartPlayer(CloseSafeHandle pipe, uint node)
    {
        var descriptor = (int)pipe.DangerousGetHandle();
        fcntl(descriptor, 2 /* F_SETFD */, 0); // inherited by the player
        // A small shell stands between: it ends GStreamer when SnipIt's end of its input closes, even if SnipIt
        // itself ends without cleaning up.
        var start = new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            ArgumentList = { "-c", "gst-launch-1.0 \"$@\" & player=$!; cat >/dev/null; kill $player 2>/dev/null", "sh" }
        };
        if (!File.Exists("/usr/bin/gst-launch-1.0") && !File.Exists("/bin/gst-launch-1.0") && !File.Exists("/usr/local/bin/gst-launch-1.0"))
            throw new InvalidOperationException(
                "Recording the screen on Wayland needs GStreamer with its PipeWire plugin (gstreamer1.0-pipewire or pipewire-gstreamer).");
        foreach (var argument in new[] { "-v", "pipewiresrc", $"fd={descriptor}", $"path={node}", "always-copy=true",
                     "keepalive-time=250", "!", "videoconvert", "!", "video/x-raw,format=BGRx", "!", "fdsink", "fd=2", "sync=false" })
            start.ArgumentList.Add(argument);
        try
        {
            return Process.Start(start) ?? throw new InvalidOperationException("Could not start GStreamer.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException(
                "Recording the screen on Wayland needs GStreamer with its PipeWire plugin (gstreamer1.0-pipewire or pipewire-gstreamer).");
        }
        finally
        {
            pipe.Dispose();
        }
    }

    private void ReadFrames()
    {
        try
        {
            int width, height;
            lock (gate)
            {
                while (frameWidth == 0 && !disposed && !player.HasExited)
                    Monitor.Wait(gate, 200);
                (width, height) = (frameWidth, frameHeight);
            }
            if (width == 0)
                return;
            var output = player.StandardError.BaseStream;
            var buffer = new byte[width * height * 4];
            while (!disposed)
            {
                output.ReadExactly(buffer);
                lock (gate)
                {
                    frame ??= new byte[buffer.Length];
                    buffer.CopyTo(frame, 0);
                    Monitor.PulseAll(gate);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or EndOfStreamException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private void WaitForFrame(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        lock (gate)
        {
            while (frame is null && !player.HasExited && DateTime.UtcNow < deadline)
                Monitor.Wait(gate, 200);
            if (frame is null)
                throw new InvalidOperationException(
                    "No picture came from the shared screen. Recording on Wayland needs GStreamer with its PipeWire plugin (gstreamer1.0-pipewire or pipewire-gstreamer).");
        }
    }

    // The latest frame drawn into a bitmap of `area` (SnipIt's window coordinates), at the shared display's own
    // resolution when `native`, or one pixel per coordinate otherwise. Parts off the shared display are black.
    private SKBitmap Read(PixelRect area, bool native)
    {
        lock (gate)
        {
            if (frame is null)
                throw new InvalidOperationException("The screen cast has stopped.");
            var scale = native && display.Width > 0 ? frameWidth / (double)display.Width : 1;
            var bitmap = new SKBitmap(new SKImageInfo(Math.Max(1, (int)Math.Round(area.Width * scale)),
                Math.Max(1, (int)Math.Round(area.Height * scale)), SKColorType.Bgra8888, SKAlphaType.Opaque));
            using var source = new SKBitmap();
            var handle = GCHandle.Alloc(frame, GCHandleType.Pinned);
            try
            {
                source.InstallPixels(new SKImageInfo(frameWidth, frameHeight, SKColorType.Bgra8888, SKAlphaType.Opaque),
                    handle.AddrOfPinnedObject(), frameWidth * 4);
                using var canvas = new SKCanvas(bitmap);
                using var image = SKImage.FromBitmap(source);
                canvas.Clear(SKColors.Black);
                var shown = display.Width > 0 ? display : new PixelRect(0, 0, frameWidth, frameHeight);
                canvas.DrawImage(image, new SKRect(
                    (float)((shown.X - area.X) * scale), (float)((shown.Y - area.Y) * scale),
                    (float)((shown.Right - area.X) * scale), (float)((shown.Bottom - area.Y) * scale)),
                    new SKSamplingOptions(SKFilterMode.Linear));
            }
            finally { handle.Free(); }
            return bitmap;
        }
    }

    internal static SKBitmap Capture(PixelRect area) =>
        (Current ?? throw new InvalidOperationException("The screen is not shared.")).Read(area, native: false);

    internal static byte[] Snapshot(PixelRect area)
    {
        using var bitmap = (Current ?? throw new InvalidOperationException("The screen is not shared.")).Read(area, native: true);
        using var pixels = bitmap.PeekPixels() ?? throw new InvalidOperationException("Could not read the screen.");
        using var encoded = pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 1))
            ?? throw new InvalidOperationException("Could not read the screen.");
        return encoded.ToArray();
    }

    internal static ScrollView? ScrollViewAt(PixelPoint point) =>
        Current?.ScrollArea is { } area && area.Contains(point) ? new ScrollView(0, area, area, point) : null;

    // Moves the pointer onto the view and turns the wheel there. Without remote control the user scrolls.
    internal static bool ScrollDown(ScrollView view, int notches)
    {
        if (Current is not { remote: { } remote } cast)
            return Current is not null;
        return Task.Run(async () =>
        {
            await remote.NotifyPointerMotionAbsoluteAsync(cast.session, new Dictionary<string, object>(), cast.node,
                view.Point.X - cast.display.X, view.Point.Y - cast.display.Y);
            await remote.NotifyPointerAxisDiscreteAsync(cast.session, new Dictionary<string, object>(), 0 /* vertical */, notches);
        }).Wait(TimeSpan.FromSeconds(2));
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        if (Current == this)
            Current = null;
        try
        {
            player.StandardInput.Close();
            if (!player.WaitForExit(1000))
                player.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException) { }
        player.Dispose();
        try { connection.CreateProxy<IPortalSession>(Service, session).CloseAsync().Wait(TimeSpan.FromSeconds(1)); }
        catch (AggregateException) { }
        connection.Dispose();
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int fcntl(int descriptor, int command, int argument);
}

// Portal requests answer through a Response signal on their own object.
[SupportedOSPlatform("linux")]
internal static class PortalRequest
{
    private static readonly ObjectPath Desktop = new("/org/freedesktop/portal/desktop");

    internal static string Token() => $"snipit_{Guid.NewGuid():N}";

    // The results, or null when the user cancelled.
    internal static async Task<IDictionary<string, object>?> RunAsync(Connection connection, string sender,
        Func<string, Task<ObjectPath>> request, CancellationToken cancellationToken)
    {
        var token = Token();
        var responsePath = new ObjectPath($"{Desktop}/request/{sender.TrimStart(':').Replace('.', '_')}/{token}");
        var response = connection.CreateProxy<IPortalRequest>("org.freedesktop.portal.Desktop", responsePath);
        var completion = new TaskCompletionSource<(uint Code, IDictionary<string, object> Results)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = await response.WatchResponseAsync(
            result => completion.TrySetResult(result),
            error => completion.TrySetException(error)).WaitAsync(cancellationToken);
        if (!(await request(token).WaitAsync(cancellationToken)).Equals(responsePath))
            throw new InvalidOperationException("The desktop portal returned an unexpected request path.");
        var (code, results) = await completion.Task.WaitAsync(cancellationToken);
        return code switch
        {
            0 => results,
            1 => null,
            _ => throw new InvalidOperationException("The desktop portal could not complete the request.")
        };
    }
}

[DBusInterface("org.freedesktop.portal.ScreenCast")]
public interface IScreenCastPortal : IDBusObject
{
    Task<ObjectPath> CreateSessionAsync(IDictionary<string, object> options);
    Task<ObjectPath> SelectSourcesAsync(ObjectPath session, IDictionary<string, object> options);
    Task<ObjectPath> StartAsync(ObjectPath session, string parentWindow, IDictionary<string, object> options);
    Task<CloseSafeHandle> OpenPipeWireRemoteAsync(ObjectPath session, IDictionary<string, object> options);
}

[DBusInterface("org.freedesktop.portal.RemoteDesktop")]
public interface IRemoteDesktopPortal : IDBusObject
{
    Task<ObjectPath> CreateSessionAsync(IDictionary<string, object> options);
    Task<ObjectPath> SelectDevicesAsync(ObjectPath session, IDictionary<string, object> options);
    Task<ObjectPath> StartAsync(ObjectPath session, string parentWindow, IDictionary<string, object> options);
    Task NotifyPointerMotionAbsoluteAsync(ObjectPath session, IDictionary<string, object> options, uint stream, double x, double y);
    Task NotifyPointerAxisDiscreteAsync(ObjectPath session, IDictionary<string, object> options, uint axis, int steps);
}

[DBusInterface("org.freedesktop.portal.Session")]
public interface IPortalSession : IDBusObject
{
    Task CloseAsync();
}
