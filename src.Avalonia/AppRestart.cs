using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace SnipIt.Desktop;

// Starting SnipIt again (after the interface language changed): the new process is told which process to wait for, so
// it takes the single-instance lock only once the old one has gone.
internal static class AppRestart
{
    internal const string Flag = "--restart-after";
    internal static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);
    internal static readonly TimeSpan LockRetryLimit = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan LockRetryStep = TimeSpan.FromMilliseconds(200);
    internal static readonly TimeSpan OpenWait = TimeSpan.FromSeconds(3);

    // True when this process was started by a restart; then the editor window is shown whatever "start in tray" says.
    internal static bool Restarted { get; set; }

    // Takes the flag and its value out of the arguments. A value that is not a process id is dropped and ignored.
    internal static (string[] Arguments, int? ParentId) Parse(string[] args)
    {
        var rest = new List<string>();
        int? parent = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] != Flag)
            {
                rest.Add(args[i]);
                continue;
            }
            if (i + 1 >= args.Length)
                continue;
            i++;
            if (int.TryParse(args[i], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
                parent = id;
        }
        return ([.. rest], parent);
    }

    // True when the process is gone (or was never there); false when it was still running after the limit.
    internal static bool WaitForExit(int id, TimeSpan limit, Func<int, bool>? isRunning = null, Action<TimeSpan>? pause = null)
    {
        isRunning ??= IsRunning;
        pause ??= Thread.Sleep;
        var waited = TimeSpan.Zero;
        while (isRunning(id))
        {
            if (waited >= limit)
                return false;
            pause(Step);
            waited += Step;
        }
        return true;
    }

    // The arguments that are left for the rest of the start-up; a restart waits for the old process first.
    internal static string[] Prepare(string[] args, Func<int, TimeSpan, bool>? wait = null, int? ownId = null)
    {
        var (rest, parent) = Parse(args);
        if (parent is { } id && id != (ownId ?? Environment.ProcessId))
        {
            Restarted = true;
            if (!(wait ?? ((process, limit) => WaitForExit(process, limit)))(id, WaitLimit))
                ErrorLog.Write("restart", $"The previous process {id} was still running after {WaitLimit.TotalSeconds:0} seconds.");
        }
        return rest;
    }

    // The single-instance lock. A restart that finds it still held (the old process is slow to let go) keeps trying for a while
    // before it gives up, because giving up means this process quits and the person is left without SnipIt.
    internal static T Acquire<T>(Func<T> create, Func<T, bool> isPrimary, bool retry, TimeSpan? limit = null, Action<TimeSpan>? pause = null)
        where T : IDisposable
    {
        var instance = create();
        if (isPrimary(instance) || !retry)
            return instance;
        pause ??= Thread.Sleep;
        var total = limit ?? LockRetryLimit;
        var waited = TimeSpan.Zero;
        while (waited < total)
        {
            instance.Dispose();
            pause(LockRetryStep);
            waited += LockRetryStep;
            instance = create();
            if (isPrimary(instance))
                return instance;
        }
        ErrorLog.Write("restart", $"The single-instance lock was still held after {total.TotalSeconds:0} more seconds; the existing instance is activated instead.");
        return instance;
    }

    internal static ProcessStartInfo? CreateStartInfo(int parentId) =>
        CreateStartInfo(Environment.ProcessPath, parentId, OperatingSystem.IsMacOS(), Environment.GetCommandLineArgs().FirstOrDefault(),
            Environment.GetEnvironmentVariable("SNIPIT_DATA_DIRECTORY"));

    internal static ProcessStartInfo? CreateStartInfo(string? processPath, int parentId, bool macOS, string? entryPath, string? dataDirectory)
    {
        if (string.IsNullOrEmpty(processPath))
            return null;
        var id = parentId.ToString(CultureInfo.InvariantCulture);
        const string Marker = ".app/Contents/MacOS/";
        var marker = processPath.IndexOf(Marker, StringComparison.Ordinal);
        if (macOS && marker > 0)
        {
            // Started like the Finder does, so the new process belongs to the bundle; open does not pass this process's
            // environment on, so the data folder of a test or portable setup is handed over by hand.
            var open = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
            open.ArgumentList.Add("-n");
            if (!string.IsNullOrEmpty(dataDirectory))
            {
                open.ArgumentList.Add("--env");
                open.ArgumentList.Add("SNIPIT_DATA_DIRECTORY=" + dataDirectory);
            }
            open.ArgumentList.Add(processPath[..(marker + ".app".Length)]);
            open.ArgumentList.Add("--args");
            open.ArgumentList.Add(Flag);
            open.ArgumentList.Add(id);
            return open;
        }
        // The environment and the working folder stay as they are.
        var info = new ProcessStartInfo(processPath) { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory };
        // A development run goes through the dotnet host; the program is the library given to it.
        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(entryPath))
            info.ArgumentList.Add(entryPath);
        info.ArgumentList.Add(Flag);
        info.ArgumentList.Add(id);
        return info;
    }

    // open (macOS) returns once the launch was handed over; a failure shows in its exit code. A direct start has nothing to wait for.
    internal static bool Start(ProcessStartInfo info) =>
        Start(info, Path.GetFileName(info.FileName) == "open" && OperatingSystem.IsMacOS() ? OpenWait : null);

    internal static bool Start(ProcessStartInfo info, TimeSpan? wait)
    {
        using var process = Process.Start(info);
        if (process is null)
            return false;
        return wait is not { } limit || (process.WaitForExit(limit) && process.ExitCode == 0);
    }

    private static bool IsRunning(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }
}
