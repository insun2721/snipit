using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace SnipIt.Desktop;

internal sealed class PortableSingleInstance : IDisposable
{
    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(2);
    private readonly Mutex mutex;
    private readonly string pipeName;
    private readonly CancellationTokenSource stopping = new();
    private Task? listener;

    internal bool IsPrimary { get; }

    internal PortableSingleInstance(string storage, bool restarting)
    {
        var profile = Path.TrimEndingDirectorySeparator(Path.GetFullPath(storage));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile)));
        // A short pipe name fits the Unix socket path limit even in macOS's per-user temp directory.
        pipeName = "snipit-" + hash[..20];
        mutex = new Mutex(false, "SnipIt.Avalonia." + hash);
        try { IsPrimary = mutex.WaitOne(restarting ? LaunchTimeout : TimeSpan.Zero); }
        catch (AbandonedMutexException) { IsPrimary = true; }
    }

    internal void Listen(Action<string?> activate) => listener = ListenAsync(activate);

    private async Task ListenAsync(Action<string?> activate)
    {
        var token = stopping.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(pipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                requestTimeout.CancelAfter(LaunchTimeout);
                using var reader = new StreamReader(server);
                var path = await reader.ReadToEndAsync(requestTimeout.Token).ConfigureAwait(false);
                activate(path.Length == 0 ? null : path);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
        }
    }

    internal void ActivateExisting(string? path)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)LaunchTimeout.TotalMilliseconds);
            using var writer = new StreamWriter(client);
            if (!string.IsNullOrWhiteSpace(path))
                writer.Write(Path.GetFullPath(path));
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        stopping.Cancel();
        listener?.GetAwaiter().GetResult();
        stopping.Dispose();
        if (IsPrimary)
            mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
