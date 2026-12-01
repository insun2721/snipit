using SkiaSharp;

namespace SnipIt.Avalonia.Tests;

internal static class Check
{
    internal static int Passed { get; private set; }

    internal static void That(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException("Check failed: " + name);
        Passed++;
        Console.WriteLine("PASS " + name);
    }

    internal static void Equal<T>(T expected, T actual, string name) =>
        That(EqualityComparer<T>.Default.Equals(expected, actual), $"{name} (expected {expected}, got {actual})");

    internal static void Throws<TException>(Action action, string name) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            That(true, name);
            return;
        }
        throw new InvalidOperationException("Check failed: " + name + " (no exception)");
    }
}

internal static class TestImages
{
    internal static byte[] Png(int width, int height, SKColor background)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(background);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    internal static SKBitmap Decode(byte[] png) =>
        SKBitmap.Decode(png) ?? throw new InvalidOperationException("Could not decode PNG.");
}
