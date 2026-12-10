using System.Runtime.InteropServices;
using System.Text;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>What has to be known of a photo before its original is cut: its kind, its size as it is kept, how it is turned (EXIF
/// orientation 1 to 8), and for a JPG the size of its blocks.</summary>
public sealed record PhotoLook(PhotoCut.Kind Kind, int StoredWidth, int StoredHeight, int Orientation, int BlockWidth, int BlockHeight) {
    public int UprightWidth => PhotoCut.Lying(Orientation) ? StoredHeight : StoredWidth;
    public int UprightHeight => PhotoCut.Lying(Orientation) ? StoredWidth : StoredHeight;
}

/// <summary>
/// Cuts a photo to a box, in memory, for the original to be replaced by it. Nothing here touches a file.
///
/// JPG: libjpeg-turbo 3.2.1's TurboJPEG (turbojpeg.dll, the official build from github.com/libjpeg-turbo/libjpeg-turbo; BSD-3-Clause,
/// IJG and zlib licenses) moves the stored blocks inside the box as they are, without compressing them again (tj3Transform with
/// TJXOPT_CROP), and copies every marker of the file (TJPARAM_SAVEMARKERS 2, its first value): the date taken, the place, the camera,
/// the color profile, the orientation. Then two things in the EXIF header are made true of the cut picture: its width and height
/// (PixelXDimension, PixelYDimension), and the small picture of the whole photo kept inside it (IFD1, which Windows and cameras may
/// show) is no longer pointed to. What a phone keeps after the end of the picture (a motion photo's video, Samsung's notes) is put
/// after it again as it was: those find their parts from the end. A file with more than one picture by the CIPA "MPF" way is not cut:
/// its other pictures are found from the start.
///
/// PNG: read with Skia as it is kept (8 bits, the alpha as it is) and written again with the very same pixels; its notes are copied
/// back from the old file (color profile, gamma, the text notes, EXIF, the time, the pixel size). A PNG of 16 bits and a moving PNG
/// are not cut.
/// </summary>
public static class PhotoCutter {
    const int TjInitTransform = 2, TjApiVersion = 3002000;
    const int TjParamSubsamp = 4, TjParamJpegWidth = 5, TjParamJpegHeight = 6;
    const int TjxOptPerfect = 1, TjxOptCrop = 4;
    // iMCU sizes by subsampling (turbojpeg.h tjMCUWidth / tjMCUHeight: 444, 422, 420, gray, 440, 411, 441, 410, 24).
    static readonly int[] BlockWidths = [8, 16, 16, 8, 8, 32, 8, 32, 16];
    static readonly int[] BlockHeights = [8, 8, 16, 8, 16, 8, 32, 16, 32];

    /// <summary>Looks at the photo's bytes. Null, with why, when it can't be cut.</summary>
    public static PhotoLook? Look(byte[] file, PhotoCut.Kind kind, out LocalText? why) {
        why = null;
        int width, height, orientation;
        try {
            using var stream = new SKMemoryStream(file);
            using var codec = SKCodec.Create(stream);
            if (codec == null) { why = PhotoCutTexts.Unreadable; return null; }
            if (codec.FrameCount > 1) { why = PhotoCutTexts.Moving; return null; }
            width = codec.Info.Width;
            height = codec.Info.Height;
            orientation = (int)codec.EncodedOrigin is >= 1 and <= 8 and var o ? o : 1;
        } catch (Exception problem) when (problem is ArgumentException or InvalidOperationException) { why = PhotoCutTexts.Unreadable; return null; }
        if (width <= 0 || height <= 0) { why = PhotoCutTexts.Unreadable; return null; }
        if (kind == PhotoCut.Kind.Png) {
            if (!IsPng(file)) { why = PhotoCutTexts.Unreadable; return null; }
            if (file[24] > 8) { why = PhotoCutTexts.DeepPng; return null; }
            foreach (var chunk in Chunks(file)) {
                if (chunk.Type == "IDAT") break;
                if (chunk.Type == "acTL") { why = PhotoCutTexts.Moving; return null; }
            }
            return new PhotoLook(kind, width, height, orientation, 1, 1);
        }
        if (kind != PhotoCut.Kind.Jpeg || file.Length < 4 || file[0] != 0xFF || file[1] != 0xD8) { why = PhotoCutTexts.Unreadable; return null; }
        if (JpegParts(file).ManyPictures) { why = PhotoCutTexts.ManyPictures; return null; }
        try {
            nint handle = TurboJpeg.tj3InitVersion(TjInitTransform, TjApiVersion);
            if (handle == 0) { why = PhotoCutTexts.NoJpegTool; return null; }
            try {
                unsafe {
                    fixed (byte* bytes = file)
                        if (TurboJpeg.tj3DecompressHeader(handle, bytes, (nuint)file.Length) != 0) { Problem(handle); why = PhotoCutTexts.Unreadable; return null; }
                }
                int subsamp = TurboJpeg.tj3Get(handle, TjParamSubsamp);
                if (subsamp < 0 || subsamp >= BlockWidths.Length) { why = PhotoCutTexts.UnusualJpeg; return null; }
                if (TurboJpeg.tj3Get(handle, TjParamJpegWidth) != width || TurboJpeg.tj3Get(handle, TjParamJpegHeight) != height) { why = PhotoCutTexts.Unreadable; return null; }
                return new PhotoLook(kind, width, height, orientation, BlockWidths[subsamp], BlockHeights[subsamp]);
            } finally { TurboJpeg.tj3Destroy(handle); }
        } catch (Exception problem) when (problem is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) {
            ErrorLog.Quiet(problem);
            why = PhotoCutTexts.NoJpegTool;
            return null;
        }
    }

    /// <summary>The photo cut to this box (in pixels as the file keeps them; for a JPG its left and top on a block's edge). Null, with
    /// why, when it could not be.</summary>
    public static byte[]? Cut(byte[] file, PhotoLook look, PixelBox stored, out LocalText? why) {
        why = null;
        try {
            return look.Kind == PhotoCut.Kind.Jpeg ? CutJpeg(file, stored, out why) : CutPng(file, stored, out why);
        } catch (Exception problem) when (problem is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) {
            ErrorLog.Quiet(problem);
            why = PhotoCutTexts.NoJpegTool;
            return null;
        } catch (Exception problem) when (problem is ArgumentException or InvalidOperationException or IndexOutOfRangeException or OutOfMemoryException) {
            ErrorLog.Quiet(problem);
            why = PhotoCutTexts.Failed;
            return null;
        }
    }

    /// <summary>The cut photo is read back whole, as anything that shows it would: it must be a whole picture of this size.</summary>
    public static bool ReadsBack(byte[] made, int storedWidth, int storedHeight) {
        try {
            using var stream = new SKMemoryStream(made);
            using var codec = SKCodec.Create(stream);
            if (codec == null || codec.Info.Width != storedWidth || codec.Info.Height != storedHeight) return false;
            var info = new SKImageInfo(storedWidth, storedHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var bitmap = new SKBitmap(info);
            return codec.GetPixels(info, bitmap.GetPixels()) == SKCodecResult.Success;
        } catch (Exception problem) when (problem is ArgumentException or InvalidOperationException or OutOfMemoryException) {
            ErrorLog.Quiet(problem);
            return false;
        }
    }

    // ----- JPG -----

    static unsafe byte[]? CutJpeg(byte[] file, PixelBox stored, out LocalText? why) {
        why = null;
        nint handle = TurboJpeg.tj3InitVersion(TjInitTransform, TjApiVersion);
        if (handle == 0) { why = PhotoCutTexts.NoJpegTool; return null; }
        byte[] made;
        try {
            var transform = new TurboJpeg.Transform { X = stored.X, Y = stored.Y, W = stored.Width, H = stored.Height, Op = 0, Options = TjxOptCrop | TjxOptPerfect };
            byte* output = null;
            nuint size = 0;
            int result;
            fixed (byte* bytes = file) result = TurboJpeg.tj3Transform(handle, bytes, (nuint)file.Length, 1, &output, &size, &transform);
            try {
                if (result != 0 || output == null || size == 0) { Problem(handle); why = PhotoCutTexts.Failed; return null; }
                made = new byte[checked((int)size)];
                new ReadOnlySpan<byte>(output, made.Length).CopyTo(made);
            } finally { if (output != null) TurboJpeg.tj3Free(output); }
        } finally { TurboJpeg.tj3Destroy(handle); }
        FixExif(made, stored.Width, stored.Height);
        // What a phone keeps after the end of the picture goes after the end of the cut one, as it was.
        var parts = JpegParts(file);
        if (parts.End > 0 && parts.End < file.Length && file.AsSpan(parts.End).IndexOfAnyExcept((byte)0x00, (byte)0xFF) >= 0) {
            int end = JpegParts(made).End;
            if (end <= 0) end = made.Length;
            var whole = new byte[end + file.Length - parts.End];
            made.AsSpan(0, end).CopyTo(whole);
            file.AsSpan(parts.End).CopyTo(whole.AsSpan(end));
            made = whole;
        }
        return made;
    }

    static unsafe void Problem(nint handle) {
        byte* text = TurboJpeg.tj3GetErrorStr(handle);
        ErrorLog.Quiet(new IOException("TurboJPEG: " + (text == null ? "?" : Marshal.PtrToStringAnsi((nint)text))));
    }

    // Where the picture of a JPG ends (just after its end mark; 0 when it can't be found), and whether it says it holds more pictures
    // (an APP2 "MPF" header). The marks are walked from the start; inside the picture's data a mark is 0xFF and a byte that is not
    // 0 and not a restart mark.
    static (int End, bool ManyPictures) JpegParts(byte[] b) {
        int at = 2;
        bool many = false;
        while (at + 1 < b.Length) {
            if (b[at] != 0xFF) return (0, many);
            while (at + 1 < b.Length && b[at + 1] == 0xFF) at++;
            if (at + 1 >= b.Length) return (0, many);
            byte mark = b[at + 1];
            if (mark == 0xD9) return (at + 2, many);
            if (mark is >= 0xD0 and <= 0xD7 or 0x01) { at += 2; continue; }
            if (at + 4 > b.Length) return (0, many);
            int length = b[at + 2] << 8 | b[at + 3];
            if (length < 2 || at + 2 + length > b.Length) return (0, many);
            if (mark == 0xE2 && length >= 6 && b[at + 4] == 'M' && b[at + 5] == 'P' && b[at + 6] == 'F' && b[at + 7] == 0) many = true;
            at += 2 + length;
            if (mark != 0xDA) continue;
            // The picture's data, up to the next mark.
            while (at + 1 < b.Length && !(b[at] == 0xFF && b[at + 1] != 0 && b[at + 1] is not (>= 0xD0 and <= 0xD7))) at++;
        }
        return (0, many);
    }

    // The EXIF header of the cut picture: its width and height, and no small picture of the whole photo.
    static void FixExif(byte[] jpeg, int width, int height) {
        int at = 2;
        while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF) {
            byte mark = jpeg[at + 1];
            if (mark is 0xDA or 0xD9) return;
            int length = jpeg[at + 2] << 8 | jpeg[at + 3];
            if (length < 2 || at + 2 + length > jpeg.Length) return;
            if (mark == 0xE1 && length >= 16 && jpeg.AsSpan(at + 4, 6).SequenceEqual("Exif\0\0"u8)) { FixTiff(jpeg, at + 10, at + 2 + length, width, height); return; }
            at += 2 + length;
        }
    }

    static void FixTiff(byte[] b, int tiff, int end, int width, int height) {
        bool little = b[tiff] == 'I' && b[tiff + 1] == 'I';
        if (!little && !(b[tiff] == 'M' && b[tiff + 1] == 'M')) return;
        int U16(int at) => little ? b[at] | b[at + 1] << 8 : b[at] << 8 | b[at + 1];
        long U32(int at) => little ? (uint)(b[at] | b[at + 1] << 8 | b[at + 2] << 16 | b[at + 3] << 24) : (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
        void Put16(int at, int v) { if (little) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); } else { b[at] = (byte)(v >> 8); b[at + 1] = (byte)v; } }
        void Put32(int at, long v) {
            if (little) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24); }
            else { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }
        }
        if (U16(tiff + 2) != 42) return;
        long first = U32(tiff + 4);
        if (first < 8 || tiff + first + 2 > end) return;
        int ifd0 = tiff + (int)first, count = U16(ifd0), next = ifd0 + 2 + 12 * count;
        if (next + 4 > end) return;
        long exif = 0;
        for (int i = 0; i < count; i++) if (U16(ifd0 + 2 + 12 * i) == 0x8769) exif = U32(ifd0 + 2 + 12 * i + 8);
        Put32(next, 0);
        if (exif < 8 || tiff + exif + 2 > end) return;
        int ifd = tiff + (int)exif, entries = U16(ifd);
        if (ifd + 2 + 12 * entries > end) return;
        for (int i = 0; i < entries; i++) {
            int e = ifd + 2 + 12 * i, tag = U16(e), type = U16(e + 2);
            if (tag is not (0xA002 or 0xA003) || U32(e + 4) != 1) continue;
            int value = tag == 0xA002 ? width : height;
            if (type == 3 && value <= ushort.MaxValue) Put16(e + 8, value);
            else if (type == 4) Put32(e + 8, value);
        }
    }

    // ----- PNG -----

    static readonly HashSet<string> KeptChunks = ["iCCP", "sRGB", "gAMA", "cHRM", "cICP", "mDCV", "cLLI", "pHYs", "tEXt", "zTXt", "iTXt", "eXIf", "tIME"];

    static byte[]? CutPng(byte[] file, PixelBox stored, out LocalText? why) {
        why = null;
        using var stream = new SKMemoryStream(file);
        using var codec = SKCodec.Create(stream);
        if (codec == null) { why = PhotoCutTexts.Unreadable; return null; }
        var info = codec.Info;
        // The pixels as they are kept: the alpha not multiplied in (that would change pixels that are partly see-through).
        if (info.AlphaType == SKAlphaType.Premul) info = info.WithAlphaType(SKAlphaType.Unpremul);
        using var whole = new SKBitmap(info);
        if (codec.GetPixels(info, whole.GetPixels()) != SKCodecResult.Success) { why = PhotoCutTexts.Unreadable; return null; }
        using var part = new SKBitmap();
        if (!whole.ExtractSubset(part, new SKRectI(stored.X, stored.Y, stored.Right, stored.Bottom))) { why = PhotoCutTexts.Failed; return null; }
        using var data = part.Encode(SKEncodedImageFormat.Png, 100);
        if (data == null) { why = PhotoCutTexts.Failed; return null; }
        return WithNotes(data.ToArray(), file);
    }

    // The new PNG with the old one's notes: right after its header, and none of its own of those kinds.
    static byte[] WithNotes(byte[] made, byte[] old) {
        if (!IsPng(made) || !IsPng(old)) return made;
        var output = new MemoryStream(made.Length + 4096);
        output.Write(made, 0, 8);
        var mine = Chunks(made).ToList();
        if (mine.Count == 0 || mine[0].Type != "IHDR") return made;
        output.Write(made, mine[0].At, mine[0].Length);
        foreach (var chunk in Chunks(old)) if (KeptChunks.Contains(chunk.Type)) output.Write(old, chunk.At, chunk.Length);
        foreach (var chunk in mine.Skip(1)) if (!KeptChunks.Contains(chunk.Type)) output.Write(made, chunk.At, chunk.Length);
        return output.ToArray();
    }

    static bool IsPng(byte[] b) => b.Length > 33 && b.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

    // Each chunk: where it begins, its whole length (with its length, kind and check bytes), and its kind.
    static IEnumerable<(int At, int Length, string Type)> Chunks(byte[] b) {
        int at = 8;
        while (at + 12 <= b.Length) {
            long length = (long)b[at] << 24 | (long)b[at + 1] << 16 | (long)b[at + 2] << 8 | b[at + 3];
            if (length > b.Length - at - 12) yield break;
            string type = Encoding.ASCII.GetString(b, at + 4, 4);
            yield return (at, (int)length + 12, type);
            if (type == "IEND") yield break;
            at += (int)length + 12;
        }
    }
}

/// <summary>The functions of turbojpeg.dll that are used (libjpeg-turbo 3.2.1, turbojpeg.h).</summary>
internal static unsafe partial class TurboJpeg {
    const string Dll = "turbojpeg.dll";

    /// <summary>tjtransform: the cutting region (x, y, w, h), the operation, the options, and two pointers not used here.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Transform { public int X, Y, W, H, Op, Options; public nint Data, CustomFilter; }

    [LibraryImport(Dll)] public static partial nint tj3InitVersion(int initType, int apiVersion);
    [LibraryImport(Dll)] public static partial void tj3Destroy(nint handle);
    [LibraryImport(Dll)] public static partial byte* tj3GetErrorStr(nint handle);
    [LibraryImport(Dll)] public static partial int tj3Get(nint handle, int param);
    [LibraryImport(Dll)] public static partial int tj3DecompressHeader(nint handle, byte* jpegBuf, nuint jpegSize);
    [LibraryImport(Dll)] public static partial int tj3Transform(nint handle, byte* jpegBuf, nuint jpegSize, int n, byte** dstBufs, nuint* dstSizes, Transform* transforms);
    [LibraryImport(Dll)] public static partial void tj3Free(void* buffer);
}
