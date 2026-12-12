using System;
using OpenTabletArtist.Services;
using SkiaSharp;
using Xunit;

namespace OpenTabletArtist.Tests;

/// <summary>Scribble's Export as PNG: the canvas's BGRA pixels come back out of the file unchanged.</summary>
public class PngImageTests
{
    [Fact]
    public void ThePixels_SurviveTheRoundTrip()
    {
        // Two opaque pixels in BGRA order: pure red, then the canvas's off-white.
        byte[] bgra = [0x00, 0x00, 0xFF, 0xFF, 0xF0, 0xF5, 0xF5, 0xFF];

        var png = PngImage.Encode(bgra, 2, 1);

        Assert.NotNull(png);
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png![..4]);
        using var decoded = SKBitmap.Decode(png);
        Assert.Equal(2, decoded.Width);
        Assert.Equal(1, decoded.Height);
        Assert.Equal(new SKColor(0xFF, 0x00, 0x00), decoded.GetPixel(0, 0));
        Assert.Equal(new SKColor(0xF5, 0xF5, 0xF0), decoded.GetPixel(1, 0));
    }

    [Fact]
    public void AWrongSize_GivesNothing()
    {
        Assert.Null(PngImage.Encode(new byte[4], 2, 1));
        Assert.Null(PngImage.Encode([], 0, 0));
    }

    [Fact]
    public void TheSuggestedName_SaysWhenItWasDrawn()
    {
        Assert.Equal("Scribble 2026-12-12 143005.png", PngImage.SuggestedFileName(new DateTime(2026, 12, 12, 14, 30, 5)));
    }
}
