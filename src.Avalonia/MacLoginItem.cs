using System.Runtime.Versioning;
using System.Security;

namespace SnipIt.Desktop;

// Opening SnipIt at login on macOS: a launch agent in the user's LaunchAgents folder that opens the app bundle when
// the user logs in. It needs no permission, and macOS lists it under Login Items in System Settings.
[SupportedOSPlatform("macos")]
internal static class MacLoginItem
{
    private const string Label = "com.github.insun2721.snipit";

    private static string AgentPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "LaunchAgents", Label + ".plist");

    internal static void Apply(bool enabled)
    {
        if (!enabled)
        {
            File.Delete(AgentPath);
            return;
        }
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("The app executable was not found.");
        // Inside SnipIt.app the bundle is opened, so macOS starts it as an app; a bare executable is run itself.
        var contents = Path.GetDirectoryName(Path.GetDirectoryName(executable));
        var bundle = Path.GetDirectoryName(contents);
        string[] program = Path.GetFileName(contents) == "Contents" && bundle is not null && bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
            ? ["/usr/bin/open", "-a", bundle]
            : [executable];
        var arguments = string.Concat(program.Select(argument => $"\n        <string>{SecurityElement.Escape(argument)}</string>"));
        Directory.CreateDirectory(Path.GetDirectoryName(AgentPath)!);
        File.WriteAllText(AgentPath, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
                <key>Label</key>
                <string>{Label}</string>
                <key>ProgramArguments</key>
                <array>{arguments}
                </array>
                <key>RunAtLoad</key>
                <true/>
                <key>LimitLoadToSessionType</key>
                <string>Aqua</string>
            </dict>
            </plist>

            """);
    }
}
