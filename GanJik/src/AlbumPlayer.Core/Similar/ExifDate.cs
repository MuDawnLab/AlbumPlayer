using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// When a photo was taken, from the EXIF block at the start of a JPEG or TIFF file (the date the camera wrote,
/// tag 0x9003, "yyyy:MM:dd HH:mm:ss" in the camera's local time). Reads bytes only; the caller reads the file.
/// </summary>
public static class ExifDate {
    /// <summary>How much of the start of a file is enough to find the date.</summary>
    public const int HeadBytes = 128 * 1024;

    public static bool Has(string name) {
        var e = FileKinds.ExtensionOf(name);
        return e.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || e.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
            e.Equals(".jfif", StringComparison.OrdinalIgnoreCase) || e.Equals(".tif", StringComparison.OrdinalIgnoreCase) || e.Equals(".tiff", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The date taken, or null when the bytes don't say.</summary>
    public static DateTime? Read(ReadOnlySpan<byte> head) {
        try {
            if (head.Length >= 4 && head[0] == 0xFF && head[1] == 0xD8) {
                int at = 2;
                while (at + 4 <= head.Length && head[at] == 0xFF) {
                    byte marker = head[at + 1];
                    // Fill bytes (0xFF 0xFF …) before a marker, and markers that carry no length, are stepped over.
                    if (marker == 0xFF) { at++; continue; }
                    if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7) { at += 2; continue; }
                    int length = head[at + 2] << 8 | head[at + 3];
                    if (marker == 0xDA || length < 2) break;   // the picture itself begins: no EXIF before it
                    if (marker == 0xE1 && at + 10 <= head.Length && head.Slice(at + 4, 6).SequenceEqual("Exif\0\0"u8))
                        return FromTiff(head.Slice(at + 10, Math.Min(length - 8, head.Length - at - 10)));
                    at += 2 + length;
                }
                return null;
            }
            return FromTiff(head);
        } catch (ArgumentOutOfRangeException) { return null; }
    }

    static DateTime? FromTiff(ReadOnlySpan<byte> tiff) {
        if (tiff.Length < 8) return null;
        bool little = tiff[0] == 'I' && tiff[1] == 'I';
        if (!little && !(tiff[0] == 'M' && tiff[1] == 'M')) return null;
        long ifd = U32(tiff, 4, little);
        long exif = Find(tiff, little, ifd, 0x8769, out _, out _);
        if (exif <= 0) return null;
        long value = Find(tiff, little, exif, 0x9003, out int type, out long count);
        if (value < 0 || type != 2 || count < 19) return null;
        // An ASCII value of more than four bytes sits where the entry points.
        if (value + 19 > tiff.Length) return null;
        string text = System.Text.Encoding.ASCII.GetString(tiff.Slice((int)value, 19));
        return DateTime.TryParseExact(text, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when) ? when : null;
    }

    static int U16(ReadOnlySpan<byte> t, int at, bool little) => little ? t[at] | t[at + 1] << 8 : t[at] << 8 | t[at + 1];
    static long U32(ReadOnlySpan<byte> t, int at, bool little) =>
        little ? (uint)(t[at] | t[at + 1] << 8 | t[at + 2] << 16 | t[at + 3] << 24) : (uint)(t[at] << 24 | t[at + 1] << 16 | t[at + 2] << 8 | t[at + 3]);

    // The value (or where it is) of one tag of a directory; -1 when the directory has no such tag.
    static long Find(ReadOnlySpan<byte> tiff, bool little, long ifd, int tag, out int type, out long count) {
        type = 0; count = 0;
        if (ifd <= 0 || ifd + 2 > tiff.Length) return -1;
        int entries = U16(tiff, (int)ifd, little);
        for (int i = 0; i < entries && i < 512; i++) {
            int at = (int)ifd + 2 + i * 12;
            if (at + 12 > tiff.Length) return -1;
            if (U16(tiff, at, little) != tag) continue;
            type = U16(tiff, at + 2, little);
            count = U32(tiff, at + 4, little);
            return U32(tiff, at + 8, little);
        }
        return -1;
    }
}
