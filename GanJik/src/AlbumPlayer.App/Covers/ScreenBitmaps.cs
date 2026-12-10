using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;

namespace AlbumPlayer.App.Covers;

/// <summary>Screen bitmaps made from pictures of the other kinds (off the screen thread: the pixels are copied).</summary>
public static class ScreenBitmaps {
    public static Bitmap From(SKBitmap bitmap) => new(PixelFormat.Bgra8888, AlphaFormat.Opaque, bitmap.GetPixels(),
        new PixelSize(bitmap.Width, bitmap.Height), new Vector(96, 96), bitmap.RowBytes);

    /// <summary>A picture with see-through parts (its colors multiplied by how solid they are).</summary>
    public static Bitmap FromSeeThrough(SKBitmap bitmap) => new(PixelFormat.Bgra8888, AlphaFormat.Premul, bitmap.GetPixels(),
        new PixelSize(bitmap.Width, bitmap.Height), new Vector(96, 96), bitmap.RowBytes);

    public static Bitmap From(RawFrame frame) {
        var pin = GCHandle.Alloc(frame.Data, GCHandleType.Pinned);
        try { return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new PixelSize(frame.Width, frame.Height), new Vector(96, 96), frame.Stride); }
        finally { pin.Free(); }
    }

    /// <summary>The scene with these adjustments on it (a copy; the scene itself stays as the video has it).</summary>
    public static Bitmap From(RawFrame frame, AdjustValues adjust) {
        if (adjust.IsIdentity) return From(frame);
        var tight = FrameWork.Tight(frame);
        ColorAdjust.Apply(tight.Data, tight.Width, tight.Height, adjust);
        return From(tight);
    }
}
