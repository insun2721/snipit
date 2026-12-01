using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.Versioning;
using SnipIt.Services;

namespace SnipIt.Desktop;

[UnsupportedOSPlatform("windows")]
internal static class PortableUpdateInstaller
{
    private const string Executable = "SnipIt-Avalonia";
    private const string LinuxDirectory = "SnipIt-Avalonia-linux-x64";
    private const string StagePrefix = ".snipit-update-";
    private const string StartupMarker = "SNIPIT_UPDATE_READY";
    private const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode Execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    private sealed record Installation(string Directory, string ExecutablePath, string ArchiveRoot);

    internal static bool CanInstall => GetInstallation() is not null;
    internal static bool IsRestart => Environment.GetEnvironmentVariable(StartupMarker) is not null;

    // Only the update helper should start this installation while it is being replaced.
    // Check the helper's start time so a stale lock cannot block later launches.
    internal static bool IsRestartPending()
    {
        if (GetInstallation() is not { } installation)
            return false;

        try
        {
            var owner = File.ReadAllLines(installation.Directory + ".update-lock");
            if (owner.Length != 2 || !int.TryParse(owner[0], out var pid) || !long.TryParse(owner[1], out var started))
                return false;
            using var helper = Process.GetProcessById(pid);
            // Linux estimates boot time per process, so independent start-time readings can differ.
            var actual = helper.StartTime.ToUniversalTime().Ticks;
            return started >= actual - TimeSpan.TicksPerSecond && started <= actual + TimeSpan.TicksPerSecond &&
                !helper.HasExited;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static Installation? GetInstallation()
    {
        if (Environment.ProcessPath is not { } path || Path.GetFileName(path) != Executable)
            return null;

        var binaries = Path.GetDirectoryName(path)!;
        if (!File.Exists(Path.Combine(binaries, Executable + ".runtimeconfig.json")))
            return null;

        if (OperatingSystem.IsLinux() && Path.GetFileName(binaries) == LinuxDirectory)
            return new(binaries, Executable, LinuxDirectory);

        if (!OperatingSystem.IsMacOS() || Path.GetFileName(binaries) != "MacOS" ||
            Path.GetDirectoryName(binaries) is not { } contents || Path.GetFileName(contents) != "Contents" ||
            Path.GetDirectoryName(contents) is not { } bundle || !bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(Path.Combine(contents, "Info.plist")))
            return null;

        return new(bundle, "Contents/MacOS/" + Executable, "SnipIt.app");
    }

    internal static async Task StartHelperAsync(PreparedUpdate update, CancellationToken token)
    {
        var installation = GetInstallation() ??
            throw new InvalidOperationException("The running copy of SnipIt does not have a supported portable installation layout.");
        var parent = Path.GetDirectoryName(installation.Directory)!;
        var id = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(parent, StagePrefix + id);
        var incoming = Path.Combine(stage, "incoming");
        var previous = installation.Directory + ".previous-" + id;
        var updateLock = installation.Directory + ".update-lock";
        var log = Path.Combine(Path.GetDirectoryName(update.Path)!, "install.log");
        Directory.CreateDirectory(stage, PrivateDirectory);
        Process? helper = null;
        var handedOff = false;
        var ownsLock = false;
        try
        {
            await GitHubUpdateClient.VerifyAsync(update.Path, update.Sha256, token).ConfigureAwait(false);
            await ExtractAsync(update.Path, incoming, installation.ArchiveRoot, token).ConfigureAwait(false);
            var executable = Path.Combine(incoming, installation.ExecutablePath);
            if (!File.Exists(executable) || !File.GetUnixFileMode(executable).HasFlag(UnixFileMode.UserExecute) ||
                !File.Exists(Path.Combine(Path.GetDirectoryName(executable)!, Executable + ".runtimeconfig.json")) ||
                OperatingSystem.IsMacOS() && !File.Exists(Path.Combine(incoming, "Contents", "Info.plist")))
                throw new InvalidDataException("The update package is missing its application files.");

            token.ThrowIfCancellationRequested();
            using (new FileStream(updateLock, FileMode.CreateNew, FileAccess.Write))
                ownsLock = true;

            var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = parent };
            // Windows checkouts may put CRLF in the raw shell script literal.
            foreach (var argument in new[] { "-c", ApplyScript.ReplaceLineEndings("\n"), "snipit-update", stage, installation.Directory,
                previous, installation.ExecutablePath, Environment.ProcessId.ToString(), log })
                start.ArgumentList.Add(argument);
            token.ThrowIfCancellationRequested();
            helper = Process.Start(start) ?? throw new IOException("Could not start the update helper.");
            await File.WriteAllTextAsync(updateLock,
                FormattableString.Invariant($"{helper.Id}\n{helper.StartTime.ToUniversalTime().Ticks}\n"), token).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            while (!File.Exists(Path.Combine(stage, "ready")))
            {
                if (helper.HasExited)
                    throw new IOException($"The update helper could not prepare the installation. See {log}");
                await Task.Delay(100, timeout.Token).ConfigureAwait(false);
            }
            handedOff = true;
        }
        finally
        {
            if (!handedOff)
            {
                if (helper is { HasExited: false })
                {
                    helper.Kill();
                    await helper.WaitForExitAsync().ConfigureAwait(false);
                }
                if (ownsLock)
                    File.Delete(updateLock);
                if (Directory.Exists(stage))
                    Directory.Delete(stage, recursive: true);
            }
            helper?.Dispose();
        }
    }

    internal static void ReportStarted()
    {
        var marker = Environment.GetEnvironmentVariable(StartupMarker);
        if (marker is null)
            return;
        Environment.SetEnvironmentVariable(StartupMarker, null);
        if (GetInstallation() is not { } installation || Path.GetDirectoryName(marker) is not { } stage ||
            Path.GetDirectoryName(stage) != Path.GetDirectoryName(installation.Directory) ||
            Path.GetFileName(stage) is not { } name || !name.StartsWith(StagePrefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(name[StagePrefix.Length..], "N", out _) || Path.GetFileName(marker) != "started")
            return;
        try
        {
            using var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static async Task ExtractAsync(string archive, string destination, string archiveRoot, CancellationToken token)
    {
        Directory.CreateDirectory(destination);
        await using var file = File.OpenRead(archive);
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        await using var tar = new TarReader(gzip);
        var prefix = archiveRoot + "/";
        var count = 0;
        const long sizeLimit = 512L * 1024 * 1024;
        long size = 0;
        while (await tar.GetNextEntryAsync(cancellationToken: token).ConfigureAwait(false) is { } entry)
        {
            if (++count > 4096 || entry.Length > sizeLimit - size)
                throw new InvalidDataException("The update archive exceeds its extraction limit.");
            size += entry.Length;
            var directory = entry.EntryType == TarEntryType.Directory;
            var name = directory ? entry.Name.TrimEnd('/') : entry.Name;
            if (directory && name == archiveRoot)
                continue;
            if (!name.StartsWith(prefix, StringComparison.Ordinal) ||
                name[prefix.Length..].Split('/').Any(part => part is "" or "." or ".." || part.Contains('\\')))
                throw new InvalidDataException("The update archive contains an invalid path.");
            var path = Path.Combine(destination, name[prefix.Length..]);
            if (directory)
            {
                Directory.CreateDirectory(path);
                continue;
            }

            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                throw new InvalidDataException("The update archive contains an unsupported file type.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            if (entry.DataStream is { } data)
                await data.CopyToAsync(output, token).ConfigureAwait(false);
            if ((entry.Mode & Execute) != 0)
                File.SetUnixFileMode(path, File.GetUnixFileMode(path) | (entry.Mode & Execute));
        }
    }

    private const string ApplyScript = """
        stage=$1
        target=$2
        previous=$3
        executable=$4
        parent_pid=$5
        lock=$target.update-lock
        exec >> "$6" 2>&1

        cleanup() {
            /bin/rm -f "$lock"
            /bin/rm -rf "$stage"
        }
        trap cleanup 0
        : > "$stage/ready" || exit 1

        remaining=45
        while [ "$remaining" -gt 0 ] && kill -0 "$parent_pid" 2>/dev/null; do
            /bin/sleep 1
            remaining=$((remaining - 1))
        done
        if kill -0 "$parent_pid" 2>/dev/null; then
            echo "SnipIt did not exit."
            exit 1
        fi

        restart_previous() {
            trap - 0
            cleanup
            "$target/$executable" >/dev/null 2>&1 &
        }

        if ! /bin/mv "$target" "$previous"; then
            restart_previous
            exit 1
        fi
        if ! /bin/mv "$stage/incoming" "$target"; then
            if /bin/mv "$previous" "$target"; then restart_previous; fi
            exit 1
        fi

        SNIPIT_UPDATE_READY="$stage/started" "$target/$executable" &
        updated=$!
        remaining=25
        while [ "$remaining" -gt 0 ]; do
            if [ -f "$stage/started" ]; then
                echo "SnipIt restarted after the update."
                exit 0
            fi
            kill -0 "$updated" 2>/dev/null || break
            /bin/sleep 1
            remaining=$((remaining - 1))
        done

        kill "$updated" 2>/dev/null || true
        /bin/sleep 1
        kill -KILL "$updated" 2>/dev/null || true
        wait "$updated" 2>/dev/null || true
        echo "The new version did not start. Restoring the previous installation."
        if /bin/mv "$target" "$stage/failed" && /bin/mv "$previous" "$target"; then
            restart_previous
        fi
        exit 1
        """;
}
