using System.Diagnostics;
using System.Runtime.Versioning;

namespace SnipIt.Desktop;

// Desktop integration shared by X11 and Wayland sessions: the capture sound and opening at login.
[SupportedOSPlatform("linux")]
internal static class LinuxDesktop
{
    // The freedesktop screenshot sound, through the desktop's sound service.
    internal static void PlaySound()
    {
        if (Run("canberra-gtk-play", "-i", "screen-capture"))
            return;
        const string sound = "/usr/share/sounds/freedesktop/stereo/screen-capture.oga";
        if (File.Exists(sound))
            Run("paplay", sound);
    }

    private static bool Run(string program, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static string AutostartPath => Path.Combine(
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config ? config
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"),
        "autostart", "snipit.desktop");

    // An XDG autostart entry, which GNOME, KDE, Xfce and most other desktops start at login.
    internal static void ApplyLoginSetting(bool enabled)
    {
        if (!enabled)
        {
            File.Delete(AutostartPath);
            return;
        }
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("The app executable was not found.");
        Directory.CreateDirectory(Path.GetDirectoryName(AutostartPath)!);
        // Exec quotes the path as the desktop entry specification asks.
        var quoted = "\"" + executable.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$") + "\"";
        File.WriteAllText(AutostartPath, $"""
            [Desktop Entry]
            Type=Application
            Name=SnipIt
            Exec={quoted}
            Terminal=false
            X-GNOME-Autostart-enabled=true

            """);
    }
}
