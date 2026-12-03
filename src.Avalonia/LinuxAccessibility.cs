using System.Runtime.Versioning;
using Avalonia;
using Tmds.DBus;

namespace SnipIt.Desktop;

// Finds the part of a window that scrolls through AT-SPI, the accessibility service of Linux desktops. Apps that
// describe themselves there (GTK, Qt, Firefox, Chrome with accessibility on) name their scroll panes and web
// documents with their place on the screen.
[SupportedOSPlatform("linux")]
internal static class LinuxAccessibility
{
    private const string RootPath = "/org/a11y/atspi/accessible/root";
    private const string NullPath = "/org/a11y/atspi/null";

    internal static Task<PixelRect?> ScrollAreaAt(PixelPoint point, int owner) => Task.Run(async () =>
    {
        try
        {
            using var session = new Connection(Address.Session);
            await session.ConnectAsync();
            var address = await session.CreateProxy<IA11yBus>("org.a11y.Bus", "/org/a11y/bus").GetAddressAsync();
            using var bus = new Connection(address);
            await bus.ConnectAsync();
            var dbus = bus.CreateProxy<IA11yDBus>("org.freedesktop.DBus", "/org/freedesktop/DBus");
            var apps = await bus.CreateProxy<IAtspiAccessible>("org.a11y.atspi.Registry", RootPath).GetChildrenAsync();
            foreach (var (name, _) in apps)
            {
                uint pid;
                try { pid = await dbus.GetConnectionUnixProcessIDAsync(name); }
                catch (DBusException) { continue; }
                if (pid != owner)
                    continue;
                foreach (var (frameName, framePath) in await bus.CreateProxy<IAtspiAccessible>(name, RootPath).GetChildrenAsync())
                {
                    var (x, y, width, height) = await bus.CreateProxy<IAtspiComponent>(frameName, framePath).GetExtentsAsync(0);
                    if (!new PixelRect(x, y, width, height).Contains(point))
                        continue;
                    return await InnermostScrollingPart(bus, frameName, framePath, point);
                }
            }
        }
        catch (Exception exception) when (exception is DBusException or IOException or InvalidOperationException or
            ArgumentException or FormatException or ConnectException)
        {
        }
        return (PixelRect?)null;
    });

    // Goes down through the elements at the point and keeps the innermost scroll pane, or failing that a web page.
    private static async Task<PixelRect?> InnermostScrollingPart(Connection bus, string service, ObjectPath path, PixelPoint point)
    {
        PixelRect? pane = null;
        PixelRect? document = null;
        for (var depth = 0; depth < 40; depth++)
        {
            var component = bus.CreateProxy<IAtspiComponent>(service, path);
            var role = await bus.CreateProxy<IAtspiAccessible>(service, path).GetRoleNameAsync();
            if (role is "scroll pane" or "document web" or "document frame")
            {
                var (x, y, width, height) = await component.GetExtentsAsync(0);
                var extents = new PixelRect(x, y, width, height);
                if (role == "scroll pane")
                    pane = extents;
                else
                    document = extents;
            }
            var (childService, childPath) = await component.GetAccessibleAtPointAsync(point.X, point.Y, 0);
            if (string.IsNullOrEmpty(childService) || childPath.ToString() == NullPath || childPath == path && childService == service)
                break;
            (service, path) = (childService, childPath);
        }
        return pane ?? document;
    }
}

[DBusInterface("org.a11y.Bus")]
public interface IA11yBus : IDBusObject
{
    Task<string> GetAddressAsync();
}

[DBusInterface("org.freedesktop.DBus")]
public interface IA11yDBus : IDBusObject
{
    Task<uint> GetConnectionUnixProcessIDAsync(string name);
}

[DBusInterface("org.a11y.atspi.Accessible")]
public interface IAtspiAccessible : IDBusObject
{
    Task<(string, ObjectPath)[]> GetChildrenAsync();
    Task<string> GetRoleNameAsync();
}

[DBusInterface("org.a11y.atspi.Component")]
public interface IAtspiComponent : IDBusObject
{
    Task<(string, ObjectPath)> GetAccessibleAtPointAsync(int x, int y, uint coordType);
    Task<(int, int, int, int)> GetExtentsAsync(uint coordType);
}
