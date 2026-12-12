using System;
using SkiaSharp;

namespace OpenTabletArtist.Services;

/// <summary>Turns a picture in memory into PNG bytes, for saving Scribble's drawing to a file.</summary>
public static class PngImage
{
    /// <summary>PNG bytes for <paramref name="width"/> by <paramref name="height"/> pixels of premultiplied
    /// BGRA (the canvas's own format), or null if the size or the buffer is wrong.</summary>
    public static byte[]? Encode(byte[] bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4) return null;
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var image = SKImage.FromPixelCopy(info, bgra, width * 4);
        using var data = image?.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }

    /// <summary>A file name for a drawing saved at <paramref name="at"/>, such as
    /// "Scribble 2026-12-12 143005.png", so saves made a minute apart don't suggest the same name.</summary>
    public static string SuggestedFileName(DateTime at) => $"Scribble {at:yyyy-MM-dd HHmmss}.png";
}
