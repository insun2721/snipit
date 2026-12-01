using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SnipIt.Services;

internal static class UpdateTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    private static async Task Reject<T>(Func<Task> action, string message) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            Check(true, message);
            return;
        }
        throw new InvalidOperationException("Expected rejection: " + message);
    }

    private static JsonElement Metadata(byte[] bytes, string asset, string tag = "v2.10.0", bool draft = false,
        bool prerelease = false, string host = "github.com", bool sums = true)
    {
        string url = $"https://{host}/insun2721/snipit/releases/download/{tag}/";
        return JsonSerializer.SerializeToElement(new
        {
            tag_name = tag, draft, prerelease, body = "Release notes",
            assets = new[]
            {
                new
                {
                    name = asset, browser_download_url = url + asset, size = bytes.Length,
                    digest = "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()
                },
                new { name = sums ? "SHA256SUMS.txt" : "other.txt", browser_download_url = url + "SHA256SUMS.txt", size = 78, digest = "" }
            }
        });
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!request.Headers.UserAgent.Any())
                throw new InvalidOperationException("Missing GitHub User-Agent");
            return Task.FromResult(response(request));
        }
    }

    internal static async Task RunAsync(string directory, bool live)
    {
        Check(GitHubUpdateClient.SelectPlatformAsset(true, false, false, Architecture.X64) == "SnipIt-Avalonia.exe" &&
            GitHubUpdateClient.SelectPlatformAsset(false, true, false, Architecture.X64) == "SnipIt-macos-x64.tar.gz" &&
            GitHubUpdateClient.SelectPlatformAsset(false, true, false, Architecture.Arm64) == "SnipIt-Avalonia-macos-arm64.tar.gz" &&
            GitHubUpdateClient.SelectPlatformAsset(false, false, true, Architecture.X64) == "SnipIt-Avalonia-linux-x64.tar.gz" &&
            GitHubUpdateClient.SelectPlatformAsset(false, false, true, Architecture.Arm64) is null,
            "Updates use the existing package names for supported platforms only");

        string asset = GitHubUpdateClient.PlatformAsset
            ?? throw new InvalidOperationException("The updater has no asset for this platform.");
        byte[] bytes = Encoding.UTF8.GetBytes("test executable payload");
        string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var feed = new[]
        {
            Metadata(bytes, asset, "v3.0.0", draft: true),
            Metadata(bytes, asset, "v2.20.0", prerelease: true),
            Metadata(bytes, "other-package", "v2.15.0"),
            Metadata(bytes, asset, "v2.14.0", sums: false),
            Metadata(bytes, asset, "v2.9.0"),
            Metadata(bytes, asset)
        };
        string checksum = $"{hash}  {asset}\r\n";
        byte[] served = bytes;
        using var http = new HttpClient(new Handler(request => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = request.RequestUri!.AbsolutePath.EndsWith("/releases", StringComparison.Ordinal)
                ? new StringContent(JsonSerializer.Serialize(feed))
                : request.RequestUri.AbsolutePath.EndsWith(".txt", StringComparison.Ordinal)
                    ? new StringContent(checksum)
                    : new ByteArrayContent(served)
        }));
        var client = new GitHubUpdateClient(http);
        var release = await client.CheckAsync(new Version(2, 9, 0, 0), default)
            ?? throw new InvalidOperationException("Expected a compatible release.");
        Check(release.Version == new Version(2, 10, 0, 0),
            "Updates compare versions numerically and ignore drafts, prereleases and incompatible releases");
        Check(await client.CheckAsync(release.Version, default) is null, "Current release is not offered again");
        Check(await client.CheckAsync(new Version(3, 0, 0, 0), default) is null, "Updates never downgrade");
        Check(GitHubUpdateClient.ParseVersion("v2.6.0-beta") is null, "Unstable version tags are ignored");
        feed = [Metadata(bytes, asset, host: "example.com")];
        await Reject<InvalidDataException>(() => client.CheckAsync(new Version(0, 0), default),
            "Foreign download hosts are rejected");

        string folder = Path.Combine(directory, "download-ok");
        var prepared = await client.DownloadAsync(release, folder, null, default);
        string stagedName = asset.EndsWith(".tar.gz", StringComparison.Ordinal) ? "SnipIt.update.tar.gz" : "SnipIt.update.exe";
        Check(Path.GetFileName(prepared.Path) == stagedName && File.ReadAllBytes(prepared.Path).SequenceEqual(bytes) &&
            !File.Exists(Path.Combine(folder, "download.part")), "Verified download is staged without partial files");

        checksum += $"{hash}  {asset}\n";
        await Reject<InvalidDataException>(() => client.DownloadAsync(release, Path.Combine(directory, "duplicate-sums"), null, default),
            "Duplicate checksum entries are rejected");
        checksum = $"{hash}  {asset}\n";
        served = Enumerable.Repeat((byte)'X', bytes.Length).ToArray();
        folder = Path.Combine(directory, "download-corrupt");
        await Reject<InvalidDataException>(() => client.DownloadAsync(release, folder, null, default),
            "Corrupted downloads fail SHA-256 verification");
        Check(!File.Exists(Path.Combine(folder, "download.part")) && !File.Exists(Path.Combine(folder, stagedName)),
            "Corrupted downloads leave no installable payload");
        served = bytes;
        checksum = $"{new string('0', 64)}  {asset}\n";
        await Reject<InvalidDataException>(() => client.DownloadAsync(release, Path.Combine(directory, "bad-digest"), null, default),
            "GitHub digest and checksum mismatch is rejected");
        checksum = $"{hash}  {asset}\n";
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            await Reject<OperationCanceledException>(() => client.DownloadAsync(release, Path.Combine(directory, "cancel"), null, cancelled.Token),
                "Cancelled download cannot install");
        }
        using (var offline = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden))))
            await Reject<HttpRequestException>(() => new GitHubUpdateClient(offline).CheckAsync(new Version(0, 0), default),
                "API rate-limit or authorization errors are surfaced");

        string target = Path.Combine(directory, "target.exe");
        await File.WriteAllTextAsync(target, "old version");
        bool restarted = false;
        await UpdateInstaller.ReplaceAndRestartAsync(prepared.Path, target, hash, _ => { restarted = true; return Task.CompletedTask; });
        Check(restarted && File.ReadAllBytes(target).SequenceEqual(bytes), "Installer replaces the executable and restarts");
        Check(Directory.GetFiles(directory, "target.exe.previous-*").Any(path => File.ReadAllText(path) == "old version"),
            "Successful update retains the old executable backup");
        await File.WriteAllTextAsync(target, "rollback version");
        int starts = 0;
        await Reject<IOException>(() => UpdateInstaller.ReplaceAndRestartAsync(prepared.Path, target, hash, _ =>
        {
            if (++starts == 1)
                throw new IOException("Simulated launch failure");
            return Task.CompletedTask;
        }), "Failed restart triggers rollback");
        Check(File.ReadAllText(target) == "rollback version" && starts == 2,
            "Rollback restores and restarts the previous executable");
        await Reject<InvalidDataException>(() => UpdateInstaller.ReplaceAndRestartAsync(prepared.Path, target, new string('0', 64), _ => Task.CompletedTask),
            "Installer revalidates payload before replacing files");
        Check(File.ReadAllText(target) == "rollback version", "Verification failure leaves the original executable intact");
        if (OperatingSystem.IsWindows())
        {
            using var locked = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None);
            await Reject<IOException>(() => UpdateInstaller.ReplaceAndRestartAsync(prepared.Path, target, hash, _ => Task.CompletedTask),
                "Locked Windows executable is not overwritten");
        }
        if (live)
        {
            using var network = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            var online = new GitHubUpdateClient(network);
            var latest = await online.CheckAsync(new Version(0, 0), default)
                ?? throw new InvalidOperationException("No compatible public release.");
            var downloaded = await online.DownloadAsync(latest, Path.Combine(directory, "live"), null, default);
            Check(new FileInfo(downloaded.Path).Length == latest.Size,
                "Public release metadata verified and package downloaded and checksum checked");
        }
    }
}
