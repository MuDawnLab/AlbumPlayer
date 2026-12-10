namespace AlbumPlayer.Core;

/// <summary>What a file is to GanJik, told from its name alone (no disk is asked). The numbers are the ones the
/// cache's listing stores.</summary>
public enum MediaKind { Other = 0, Photo = 1, Video = 2, Animation = 3, Subtitle = 4, Folder = 5 }

/// <summary>Every file type GanJik lists and opens, in one place (the old app's PictureTypes, VideoFrames and
/// Subtitles lists).</summary>
public static class FileKinds {
    public static readonly IReadOnlyList<string> PhotoExtensions =
        [".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".tif", ".tiff", ".gif", ".webp", ".heic", ".heif", ".avif"];
    public static readonly IReadOnlyList<string> VideoExtensions =
        [".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".mpg", ".mpeg", ".mts", ".m2ts", ".ts", ".3gp"];
    public static readonly IReadOnlyList<string> SubtitleExtensions = [".smi", ".sami", ".srt", ".ass", ".ssa", ".vtt"];

    static readonly Dictionary<string, MediaKind> Kinds = Build();

    static Dictionary<string, MediaKind> Build() {
        var kinds = new Dictionary<string, MediaKind>(StringComparer.OrdinalIgnoreCase);
        foreach (string e in PhotoExtensions) kinds[e] = e == ".gif" ? MediaKind.Animation : MediaKind.Photo;
        foreach (string e in VideoExtensions) kinds[e] = MediaKind.Video;
        foreach (string e in SubtitleExtensions) kinds[e] = MediaKind.Subtitle;
        return kinds;
    }

    /// <summary>".JPG" of "a.b.JPG"; "" when the name has none. No allocation beyond the slice.</summary>
    public static ReadOnlySpan<char> ExtensionOf(ReadOnlySpan<char> name) {
        int dot = name.LastIndexOf('.');
        return dot <= 0 || dot == name.Length - 1 ? default : name[dot..];
    }

    public static MediaKind Of(string name) {
        var extension = ExtensionOf(name);
        if (extension.IsEmpty) return MediaKind.Other;
        var lookup = Kinds.GetAlternateLookup<ReadOnlySpan<char>>();
        return lookup.TryGetValue(extension, out var kind) ? kind : MediaKind.Other;
    }

    /// <summary>A photo, a video or a moving picture: what the grid shows.</summary>
    public static bool IsMedia(MediaKind kind) => kind is MediaKind.Photo or MediaKind.Video or MediaKind.Animation;
    public static bool IsMedia(string name) => IsMedia(Of(name));
    public static bool IsVideo(string name) => Of(name) == MediaKind.Video;

    /// <summary>HEIC, HEIF and AVIF are read with the bundled FFmpeg first: it turns iPhone photos upright and joins
    /// their tiles the same way on every PC, with or without Microsoft's extensions.</summary>
    public static bool UsesFfmpeg(string name) {
        var e = ExtensionOf(name);
        return e.Equals(".heic", StringComparison.OrdinalIgnoreCase) || e.Equals(".heif", StringComparison.OrdinalIgnoreCase) ||
            e.Equals(".avif", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The name of a file's format as [Format] lists it: "JPG" for jpg, jpeg and jfif, "TIF" for tif and
    /// tiff, otherwise the extension in capitals. "" for a name without one.</summary>
    public static string FormatOf(string name) {
        var e = ExtensionOf(name);
        if (e.IsEmpty) return "";
        if (e.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || e.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
            e.Equals(".jfif", StringComparison.OrdinalIgnoreCase)) return "JPG";
        if (e.Equals(".tif", StringComparison.OrdinalIgnoreCase) || e.Equals(".tiff", StringComparison.OrdinalIgnoreCase)) return "TIF";
        if (e.Equals(".mpg", StringComparison.OrdinalIgnoreCase) || e.Equals(".mpeg", StringComparison.OrdinalIgnoreCase)) return "MPG";
        return Intern(e[1..]);
    }

    // The few format names are shared strings: a hundred thousand files do not make a hundred thousand "PNG"s.
    static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);
    static string Intern(ReadOnlySpan<char> extension) {
        lock (Names) {
            var lookup = Names.GetAlternateLookup<ReadOnlySpan<char>>();
            if (lookup.TryGetValue(extension, out string? name)) return name;
            name = extension.ToString().ToUpperInvariant();
            Names[name] = name;
            return name;
        }
    }

    /// <summary>True for the formats under the "Videos" heading of [Format].</summary>
    public static bool FormatIsVideo(string format) => Of("x." + format) == MediaKind.Video;
}

/// <summary>
/// Names in File Explorer's order: runs of digits are compared as numbers ("a2" before "a10"), letters without
/// regard to case. Written here so the rules that sort need no Windows call; the folder tree and the grid agree.
/// </summary>
public sealed class NaturalNameComparer : IComparer<string> {
    public static readonly NaturalNameComparer Instance = new();

    public int Compare(string? a, string? b) => Compare(a.AsSpan(), b.AsSpan());

    public static int Compare(ReadOnlySpan<char> a, ReadOnlySpan<char> b) {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length) {
            char ca = a[i], cb = b[j];
            if (char.IsAsciiDigit(ca) && char.IsAsciiDigit(cb)) {
                // Leading zeros are skipped, then the longer number is the larger; equal lengths compare digit by digit.
                int ia = i, jb = j;
                while (ia < a.Length && a[ia] == '0') ia++;
                while (jb < b.Length && b[jb] == '0') jb++;
                int ea = ia, eb = jb;
                while (ea < a.Length && char.IsAsciiDigit(a[ea])) ea++;
                while (eb < b.Length && char.IsAsciiDigit(b[eb])) eb++;
                int la = ea - ia, lb = eb - jb;
                if (la != lb) return la < lb ? -1 : 1;
                for (int k = 0; k < la; k++) {
                    if (a[ia + k] != b[jb + k]) return a[ia + k] < b[jb + k] ? -1 : 1;
                }
                // The same number, perhaps written with more zeros in front ("02" and "2"): the rest decides, and if
                // nothing else differs, the plain order of the letters at the very end does ("02" before "2").
                i = ea; j = eb;
                continue;
            }
            if (ca != cb) {
                char ua = char.ToUpperInvariant(ca), ub = char.ToUpperInvariant(cb);
                if (ua != ub) return ua < ub ? -1 : 1;
            }
            i++; j++;
        }
        if (i < a.Length) return 1;
        if (j < b.Length) return -1;
        // Equal but for case: a fixed order, so sorting never depends on where the two started.
        return a.SequenceCompareTo(b);
    }
}
