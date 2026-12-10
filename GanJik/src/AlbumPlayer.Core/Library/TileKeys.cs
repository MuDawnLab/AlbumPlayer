using System.Security.Cryptography;
using System.Text;

namespace AlbumPlayer.Core;

/// <summary>
/// The names tile pictures are kept under on C:. A key is made from where the file is (volume and path, not the
/// drive letter), its size and its changed time: a file that is changed gets a new key, so an old picture is never
/// shown for it, and a drive that comes back under another letter still finds its pictures.
/// </summary>
public static class TileKeys {
    /// <summary>16 bytes for a file of a known volume.</summary>
    /// <param name="nameExact">True in a folder where Windows tells names apart by case: "a.jpg" and "A.jpg" are
    /// two files there and must not share one picture.</param>
    public static byte[] For(StoredPath place, long size, long modifiedFt, bool nameExact = false) =>
        Hash(place.VolumeId + "|" + Cased(place.Path, nameExact) + "|" + size + "|" + modifiedFt);

    // The folders in capitals (however the path was typed, it is the same folder); the file's own name in
    // capitals too, unless its folder tells names apart by case. A mark keeps the two kinds of key apart.
    static string Cased(string path, bool nameExact) {
        if (!nameExact) return path.ToUpperInvariant();
        int cut = path.LastIndexOf('\\');
        return cut < 0 ? "=" + path : path[..(cut + 1)].ToUpperInvariant() + "=" + path[(cut + 1)..];
    }

    /// <summary>What a folder is remembered by where its name must not be written down (hints shown once).</summary>
    public static byte[] OfPath(string fullPath) => Hash("path|" + PathText.TrimEnd(fullPath).ToUpperInvariant());

    static byte[] Hash(string text) {
        Span<byte> whole = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(text), whole);
        return whole[..16].ToArray();
    }

    public static string Hex(byte[] key) => Convert.ToHexStringLower(key);

    /// <summary>The key a picture is held under in memory: the file as it is now, whatever folder it is in.</summary>
    public static string Memory(string fullPath, long size, long modifiedFt, bool nameExact = false) =>
        string.Concat(Cased(fullPath, nameExact), "|", size.ToString(System.Globalization.CultureInfo.InvariantCulture), "|",
            modifiedFt.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
