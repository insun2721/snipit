using System.Diagnostics;

namespace SnipIt.Desktop;

internal static class FileReveal
{
    // Shows the file selected in the system file manager (the folder itself where selecting is not possible).
    internal static void Show(string path)
    {
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{path}\"" }
            : OperatingSystem.IsMacOS()
                ? new ProcessStartInfo("open") { ArgumentList = { "-R", path } }
                : new ProcessStartInfo("xdg-open") { ArgumentList = { Path.GetDirectoryName(path) ?? path } };
        start.UseShellExecute = false;
        using var process = Process.Start(start);
    }
}
