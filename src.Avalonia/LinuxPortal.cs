using Tmds.DBus;

namespace SnipIt.Desktop;

internal static class LinuxPortal
{
    private const string Service = "org.freedesktop.portal.Desktop";
    private static readonly ObjectPath Desktop = new("/org/freedesktop/portal/desktop");
    private static string Token() => $"snipit_{Guid.NewGuid():N}";

    internal static async Task<bool> HasTrayAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            using var connection = new Connection(Address.Session);
            await connection.ConnectAsync().WaitAsync(timeout.Token);
            var bus = connection.CreateProxy<ILinuxTrayBus>("org.freedesktop.DBus", "/org/freedesktop/DBus");
            return await bus.NameHasOwnerAsync("org.kde.StatusNotifierWatcher").WaitAsync(timeout.Token);
        }
        catch (Exception exception) when (exception is IOException or DBusException or OperationCanceledException or InvalidOperationException)
        {
            return false;
        }
    }

    // interactive lets the desktop ask for an area or window; otherwise it takes the whole screen.
    internal static async Task<byte[]?> CaptureAsync(bool interactive, CancellationToken cancellationToken)
    {
        using var connection = new Connection(Address.Session);
        var info = await connection.ConnectAsync().WaitAsync(cancellationToken);
        var screenshot = connection.CreateProxy<IScreenshotPortal>(Service, Desktop);
        var result = await RequestAsync(connection, info.LocalName, token =>
            screenshot.ScreenshotAsync("", new Dictionary<string, object>
            {
                ["handle_token"] = token,
                ["interactive"] = interactive
            }), cancellationToken);

        if (result is null)
            return null;
        if (!result.TryGetValue("uri", out var value) || value is not string uri
            || !Uri.TryCreate(uri, UriKind.Absolute, out var file) || !file.IsFile || file.IsUnc)
            throw new InvalidOperationException("The screenshot portal did not provide a local image.");

        return await File.ReadAllBytesAsync(file.LocalPath, cancellationToken);
    }

    // Binds one shortcut per capture mode; the desktop may ask the user to confirm or change them. The bindings are
    // given as suggestions in SnipIt's own form, such as Ctrl+Shift+C.
    internal static async Task RunGlobalShortcutsAsync(IReadOnlyDictionary<CaptureMode, string> bindings, Action<CaptureMode> activate,
        CancellationToken cancellationToken)
    {
        using var connection = new Connection(Address.Session);
        var info = await connection.ConnectAsync().WaitAsync(cancellationToken);
        var shortcuts = connection.CreateProxy<IGlobalShortcutsPortal>(Service, Desktop);
        var sessionToken = Token();
        var created = await RequestAsync(connection, info.LocalName, token =>
            shortcuts.CreateSessionAsync(new Dictionary<string, object>
            {
                ["handle_token"] = token,
                ["session_handle_token"] = sessionToken
            }), cancellationToken);

        if (created is null)
            return;
        if (!created.TryGetValue("session_handle", out var value))
            throw new InvalidOperationException("The shortcut portal did not create a session.");

        // The portal specifies a string for session_handle for historical reasons.
        var session = value is ObjectPath path ? path : new ObjectPath((string)value);
        using var activated = await shortcuts.WatchActivatedAsync(signal =>
        {
            if (signal.Session.Equals(session) && Enum.TryParse<CaptureMode>(signal.Shortcut, out var mode))
                activate(mode);
        }).WaitAsync(cancellationToken);
        var wanted = bindings.Select(binding =>
        {
            var options = new Dictionary<string, object> { ["description"] = UiLanguage.Get(EditorWindow.CaptureModeLabel(binding.Key)) };
            if (Trigger(binding.Value) is { } trigger)
                options["preferred_trigger"] = trigger;
            return (binding.Key.ToString(), (IDictionary<string, object>)options);
        }).ToArray();
        var bound = await RequestAsync(connection, info.LocalName, token =>
            shortcuts.BindShortcutsAsync(session, wanted, "", new Dictionary<string, object> { ["handle_token"] = token }), cancellationToken);

        if (bound is not null)
            await Task.Delay(Timeout.Infinite, cancellationToken);
    }

    // Ctrl+Shift+C as the shortcut form of the XDG specification, CTRL+SHIFT+c.
    private static string? Trigger(string binding)
    {
        var parts = binding.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return null;
        var modifiers = parts[..^1].Select(part => part.ToLowerInvariant() switch
        {
            "ctrl" or "control" => "CTRL", "shift" => "SHIFT", "alt" => "ALT", "win" or "super" or "meta" => "LOGO", _ => null
        }).ToArray();
        if (modifiers.Any(modifier => modifier is null))
            return null;
        var key = parts[^1] switch
        {
            var name when name.Equals("PrintScreen", StringComparison.OrdinalIgnoreCase) => "Print",
            { Length: 1 } letter => letter.ToLowerInvariant(),
            { Length: 2 } digit when digit[0] == 'D' && char.IsDigit(digit[1]) => digit[1..],
            var name => name
        };
        return string.Join("+", modifiers.Append(key));
    }

    private static async Task<IDictionary<string, object>?> RequestAsync(Connection connection, string sender,
        Func<string, Task<ObjectPath>> request, CancellationToken cancellationToken)
    {
        var token = Token();
        var responsePath = new ObjectPath($"{Desktop}/request/{sender.TrimStart(':').Replace('.', '_')}/{token}");
        var response = connection.CreateProxy<IPortalRequest>(Service, responsePath);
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

[DBusInterface("org.freedesktop.DBus")]
public interface ILinuxTrayBus : IDBusObject
{
    Task<bool> NameHasOwnerAsync(string name);
}

[DBusInterface("org.freedesktop.portal.Screenshot")]
public interface IScreenshotPortal : IDBusObject
{
    Task<ObjectPath> ScreenshotAsync(string parentWindow, IDictionary<string, object> options);
}

[DBusInterface("org.freedesktop.portal.GlobalShortcuts")]
public interface IGlobalShortcutsPortal : IDBusObject
{
    Task<ObjectPath> CreateSessionAsync(IDictionary<string, object> options);
    Task<ObjectPath> BindShortcutsAsync(ObjectPath session, (string, IDictionary<string, object>)[] shortcuts,
        string parentWindow, IDictionary<string, object> options);
    Task<IDisposable> WatchActivatedAsync(
        Action<(ObjectPath Session, string Shortcut, ulong Timestamp, IDictionary<string, object> Options)> handler,
        Action<Exception>? onError = null);
}

[DBusInterface("org.freedesktop.portal.Request")]
public interface IPortalRequest : IDBusObject
{
    Task<IDisposable> WatchResponseAsync(Action<(uint Code, IDictionary<string, object> Results)> handler,
        Action<Exception>? onError = null);
}
