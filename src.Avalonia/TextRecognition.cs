using System.Diagnostics;
using System.Text;
using SkiaSharp;

namespace SnipIt.Desktop;

internal static class TextRecognition
{
    private const string WindowsScript = """
        $ErrorActionPreference = 'Stop'
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        $taskMethod = [System.WindowsRuntimeSystemExtensions].GetMethods() |
            Where-Object { $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and
                $_.GetParameters().Count -eq 1 -and $_.GetGenericArguments().Count -eq 1 } |
            Select-Object -First 1
        function Wait-Result($operation, [Type]$resultType) {
            $task = $taskMethod.MakeGenericMethod($resultType).Invoke($null, @($operation))
            $task.GetAwaiter().GetResult()
        }
        $fileType = [Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
        $streamType = [Windows.Storage.Streams.IRandomAccessStream,Windows.Storage.Streams,ContentType=WindowsRuntime]
        $decoderType = [Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
        $bitmapType = [Windows.Graphics.Imaging.SoftwareBitmap,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
        $engineType = [Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
        $resultType = [Windows.Media.Ocr.OcrResult,Windows.Foundation,ContentType=WindowsRuntime]
        $file = Wait-Result ($fileType::GetFileFromPathAsync($env:SNIPIT_OCR_INPUT)) $fileType
        $stream = Wait-Result ($file.OpenAsync([Windows.Storage.FileAccessMode,Windows.Storage,ContentType=WindowsRuntime]::Read)) $streamType
        try {
            $decoder = Wait-Result ($decoderType::CreateAsync($stream)) $decoderType
            $bitmap = Wait-Result ($decoder.GetSoftwareBitmapAsync(
                [Windows.Graphics.Imaging.BitmapPixelFormat,Windows.Graphics.Imaging,ContentType=WindowsRuntime]::Bgra8,
                [Windows.Graphics.Imaging.BitmapAlphaMode,Windows.Graphics.Imaging,ContentType=WindowsRuntime]::Premultiplied)) $bitmapType
            try {
                $engine = $engineType::TryCreateFromUserProfileLanguages()
                if ($null -eq $engine) { throw 'Install a Windows OCR language pack and try again.' }
                $result = Wait-Result ($engine.RecognizeAsync($bitmap)) $resultType
                foreach ($line in $result.Lines) { [Console]::WriteLine($line.Text) }
            } finally { $bitmap.Dispose() }
        } finally { $stream.Dispose() }
        """;

    internal static async Task<string> ReadAsync(byte[] png, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"snipit-ocr-{Guid.NewGuid():N}.png");
        try
        {
            if (OperatingSystem.IsWindows())
                png = ResizeForWindows(png);
            await File.WriteAllBytesAsync(path, png, cancellationToken);

            var start = new ProcessStartInfo(OperatingSystem.IsWindows()
                ? Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe")
                : "tesseract")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            if (OperatingSystem.IsWindows())
            {
                foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-EncodedCommand",
                    Convert.ToBase64String(Encoding.Unicode.GetBytes(WindowsScript)) })
                    start.ArgumentList.Add(argument);
                start.Environment["SNIPIT_OCR_INPUT"] = path;
            }
            else
            {
                start.ArgumentList.Add(path);
                start.ArgumentList.Add("stdout");
            }
            Process? process;
            try { process = Process.Start(start); }
            catch (System.ComponentModel.Win32Exception) when (!OperatingSystem.IsWindows())
            { throw new InvalidOperationException("OCR requires Tesseract on this system."); }
            using (process)
            {
                if (process is null)
                    throw new InvalidOperationException("Could not start OCR.");
                var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
                var error = process.StandardError.ReadToEndAsync(cancellationToken);
                try { await process.WaitForExitAsync(cancellationToken); }
                catch (OperationCanceledException)
                {
                    if (!process.HasExited) process.Kill();
                    await process.WaitForExitAsync();
                    throw;
                }
                if (process.ExitCode != 0)
                    throw new InvalidOperationException($"Could not recognize text. {(await error).Trim()}");
                return (await output).Trim();
            }
        }
        finally { File.Delete(path); }
    }

    private static byte[] ResizeForWindows(byte[] png)
    {
        const int maximum = 2560;
        using var original = SKBitmap.Decode(png);
        if (original is null || Math.Max(original.Width, original.Height) <= maximum)
            return png;
        var ratio = (double)maximum / Math.Max(original.Width, original.Height);
        using var resized = original.Resize(new SKImageInfo(Math.Max(1, (int)(original.Width * ratio)),
            Math.Max(1, (int)(original.Height * ratio))), new SKSamplingOptions(SKFilterMode.Linear));
        using var encoded = resized?.Encode(SKEncodedImageFormat.Png, 100);
        return encoded?.ToArray() ?? png;
    }
}
