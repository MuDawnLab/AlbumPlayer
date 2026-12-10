using System.Runtime.InteropServices;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows.Shell;

/// <summary>A picture as plain pixels: BGRA with the color already multiplied by its alpha, top row first.</summary>
public sealed record PixelPicture(int Width, int Height, byte[] Bgra) {
    public int Stride => Width * 4;
}

public static unsafe partial class ShellCalls {
    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [LibraryImport("gdi32.dll")] private static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, void* bits, BITMAPINFOHEADER* info, uint usage);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint dc);

    /// <summary>
    /// The picture File Explorer shows for a file (a photo itself, a video's own thumbnail), fitted inside a
    /// square of this many pixels with its shape kept. Null when Windows has no thumbnail for it: no icon is
    /// returned in its place, so the grid can show the file's name instead.
    /// Reads the original (and so wakes its drive): on a worker of that drive, on a single-threaded-apartment thread.
    /// </summary>
    public static PixelPicture? ThumbnailPixels(string path, int side) {
        IoGuard.AssertOffUi();
        SlowDiskSim.Touch(path);
        if (SHCreateItemFromParsingName(path, 0, IidImageFactory, out nint pointer) < 0) return null;
        var factory = Wrap<IShellItemImageFactory>(pointer);
        const uint SIIGBF_THUMBNAILONLY = 8;
        if (factory.GetImage(new SIZE { Width = side, Height = side }, SIIGBF_THUMBNAILONLY, out nint bitmap) < 0 || bitmap == 0) return null;
        try {
            int* info = stackalloc int[8];   // BITMAP: type, width, height, …
            if (GetObject(bitmap, 32, info) <= 0) return null;
            int width = info[1], height = Math.Abs(info[2]);
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384) return null;
            var header = new BITMAPINFOHEADER { Size = sizeof(BITMAPINFOHEADER), Width = width, Height = -height, Planes = 1, BitCount = 32 };
            var pixels = new byte[width * height * 4];
            nint screen = GetDC(0);
            try {
                fixed (byte* into = pixels) {
                    if (GetDIBits(screen, bitmap, 0, (uint)height, into, &header, 0) == 0) return null;
                }
            } finally { ReleaseDC(0, screen); }
            MakeOpaqueIfAlphaIsMissing(pixels);
            return new PixelPicture(width, height, pixels);
        } finally { DeleteObject(bitmap); }
    }

    // Some thumbnails come with every alpha byte 0 although the picture is solid: then it is solid. A picture that
    // has real transparency comes with the colors multiplied already.
    static void MakeOpaqueIfAlphaIsMissing(byte[] pixels) {
        for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) return;
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
    }

    /// <summary>
    /// Some thumbnail handlers (WebP) put the picture in the middle of a square and leave the sides, or the top and the bottom,
    /// see-through: a tile fits the whole square, so the picture would come out small. Returns the picture part alone, and only
    /// when the see-through edges are on two opposite sides, about as wide as each other, with a fully solid picture edge next
    /// to them (the old app's Letterbox). A picture that is see-through itself (a logo, a sticker) is left as it is.
    /// </summary>
    public static PixelPicture TrimClearMargins(PixelPicture picture) {
        int w = picture.Width, h = picture.Height;
        byte[] p = picture.Bgra;
        bool Column(int x, bool solid) { for (int y = 0, i = x * 4 + 3; y < h; y++, i += w * 4) if (p[i] != (solid ? 255 : 0)) return false; return true; }
        bool Row(int y, bool solid) { for (int x = 0, i = y * w * 4 + 3; x < w; x++, i += 4) if (p[i] != (solid ? 255 : 0)) return false; return true; }
        int left = 0, right = 0, top = 0, bottom = 0;
        while (left < w && Column(left, false)) left++;
        if (left == w) return picture;
        while (Column(w - 1 - right, false)) right++;
        while (Row(top, false)) top++;
        while (Row(h - 1 - bottom, false)) bottom++;
        bool sides = left > 0 && right > 0 && top == 0 && bottom == 0 && Math.Abs(left - right) <= 1;
        bool ends = top > 0 && bottom > 0 && left == 0 && right == 0 && Math.Abs(top - bottom) <= 1;
        // The picture's edge may land between two pixels and come out half see-through: that one line goes too.
        if (sides) {
            if (!Column(left, true) && left + 2 < w - right && Column(left + 1, true)) left++;
            if (!Column(w - 1 - right, true) && w - 2 - right > left && Column(w - 2 - right, true)) right++;
            sides = Column(left, true) && Column(w - 1 - right, true);
        }
        if (ends) {
            if (!Row(top, true) && top + 2 < h - bottom && Row(top + 1, true)) top++;
            if (!Row(h - 1 - bottom, true) && h - 2 - bottom > top && Row(h - 2 - bottom, true)) bottom++;
            ends = Row(top, true) && Row(h - 1 - bottom, true);
        }
        if (!sides && !ends) return picture;
        int width = w - left - right, height = h - top - bottom;
        var cut = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            Buffer.BlockCopy(p, ((top + y) * w + left) * 4, cut, y * width * 4, width * 4);
        return new PixelPicture(width, height, cut);
    }
}
