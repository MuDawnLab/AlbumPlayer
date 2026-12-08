using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GanJik.Core;

/// <summary>A copy to play an original from (①): the original's place and what it was when the copy was made (its size in bytes, the
/// time it was changed, its upright size in dots, its format), the copy's file name in the folder, when it was last played, and the
/// copy's own size in bytes.</summary>
public sealed record PlayCopy(string Original, long Size, long ModifiedFt, int Width, int Height, string Codec, string Name, long PlayedUtc, long Bytes) {
    /// <summary>The original is the very file the copy was made from: the same size and the same time it was changed. Reads the
    /// original's drive (a few bytes of what Windows knows of it): off the screen's thread, on that drive's line.</summary>
    public bool Matches() {
        try {
            var file = new FileInfo(Original);
            return file.Exists && file.Length == Size && file.LastWriteTimeUtc.ToFileTimeUtc() == ModifiedFt;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }
}

/// <summary>
/// ① The copies to play from: one for each 4K video this computer stuttered on, made behind while nothing plays
/// (Catalog.PlayCopies), at the screen's size in H.264, which a weak graphics card decodes by itself. They are kept in
/// their own folder on C: with a list (index.txt); past the room the person allows, the ones not played for longest
/// are deleted. The original is never touched: a copy is used only while the original has the size and time it had
/// when the copy was made, and is deleted when it has not. This computer's only: the program that carries the records
/// between the two laptops does not carry this folder.
/// </summary>
public sealed class PlayCopies {
    const string Head = "# Album Player: copies to play 4K videos from. original, size, changed, width, height, format, file, played, bytes";
    readonly Lock gate = new();
    readonly Dictionary<string, PlayCopy> copies = new(StringComparer.OrdinalIgnoreCase);
    bool loaded;

    public PlayCopies(string folder) { Folder = folder; }

    /// <summary>The folder the copies are in.</summary>
    public string Folder { get; }
    string ListFile => Path.Combine(Folder, "index.txt");

    /// <summary>Where a copy's file is.</summary>
    public string FileOf(PlayCopy copy) => Path.Combine(Folder, copy.Name);

    /// <summary>The name a copy of this original is made under (the same original always gets the same name).</summary>
    public static string NameFor(string original) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(original.ToLowerInvariant())))[..20].ToLowerInvariant() + ".mkv";

    /// <summary>Reads the list once (off the screen's thread), and takes away what a making cut short left behind and files no list
    /// names.</summary>
    public void Load() {
        lock (gate) {
            if (loaded) return;
            loaded = true;
            try {
                if (File.Exists(ListFile)) {
                    var inv = CultureInfo.InvariantCulture;
                    foreach (string line in File.ReadAllLines(ListFile)) {
                        if (line.StartsWith('#')) continue;
                        string[] p = line.Split('\t');
                        if (p.Length < 9 || !long.TryParse(p[1], NumberStyles.Integer, inv, out long size) || !long.TryParse(p[2], NumberStyles.Integer, inv, out long changed) ||
                            !int.TryParse(p[3], NumberStyles.Integer, inv, out int w) || !int.TryParse(p[4], NumberStyles.Integer, inv, out int h) ||
                            !long.TryParse(p[7], NumberStyles.Integer, inv, out long played) || !long.TryParse(p[8], NumberStyles.Integer, inv, out long bytes)) continue;
                        if (!File.Exists(Path.Combine(Folder, p[6]))) continue;
                        copies[p[0]] = new PlayCopy(p[0], size, changed, w, h, p[5], p[6], played, bytes);
                    }
                }
                if (Directory.Exists(Folder)) {
                    var named = new HashSet<string>(copies.Values.Select(c => c.Name), StringComparer.OrdinalIgnoreCase) { "index.txt" };
                    foreach (string file in Directory.EnumerateFiles(Folder))
                        if (!named.Contains(Path.GetFileName(file))) TryDelete(file);
                }
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
    }

    /// <summary>The copy of this original, as the list says (nothing is read from the original).</summary>
    public PlayCopy? Of(string original) { lock (gate) return copies.TryGetValue(original, out var copy) ? copy : null; }

    /// <summary>All the copies' bytes together.</summary>
    public long Bytes { get { lock (gate) return copies.Values.Sum(c => c.Bytes); } }

    public int Count { get { lock (gate) return copies.Count; } }

    /// <summary>A copy was played: it is the last one to be deleted for room.</summary>
    public void Played(string original) {
        lock (gate) {
            if (!copies.TryGetValue(original, out var copy)) return;
            copies[original] = copy with { PlayedUtc = DateTime.UtcNow.Ticks };
        }
        Write();
    }

    /// <summary>A new copy is in the folder: put on the list, and the ones not played for longest deleted while all of them are more than
    /// <paramref name="room"/> bytes (the new one is kept).</summary>
    public void Add(PlayCopy copy, long room) {
        lock (gate) copies[copy.Original] = copy;
        Trim(room, copy.Original);
        Write();
    }

    /// <summary>Deletes the copy of this original (it was made from another file than the one there now, or the person changed the
    /// setting).</summary>
    public void Remove(string original) {
        PlayCopy? gone;
        lock (gate) { if (!copies.Remove(original, out gone)) return; }
        TryDelete(FileOf(gone));
        Write();
    }

    /// <summary>The ones not played for longest are deleted while all of them take more than <paramref name="room"/> bytes. One that
    /// can't be deleted now (it is playing) stays.</summary>
    public void Trim(long room, string? keep = null) {
        List<PlayCopy> order;
        long total;
        lock (gate) { order = copies.Values.OrderBy(c => c.PlayedUtc).ToList(); total = order.Sum(c => c.Bytes); }
        bool changed = false;
        foreach (var copy in order) {
            if (total <= room) break;
            if (keep != null && string.Equals(copy.Original, keep, StringComparison.OrdinalIgnoreCase)) continue;
            if (!TryDelete(FileOf(copy))) continue;
            lock (gate) copies.Remove(copy.Original);
            total -= copy.Bytes;
            changed = true;
        }
        if (changed) Write();
    }

    void Write() {
        var lines = new List<string> { Head };
        var inv = CultureInfo.InvariantCulture;
        lock (gate) foreach (var c in copies.Values.OrderBy(c => c.PlayedUtc))
            lines.Add(string.Join('\t', c.Original, c.Size.ToString(inv), c.ModifiedFt.ToString(inv), c.Width.ToString(inv), c.Height.ToString(inv), c.Codec, c.Name, c.PlayedUtc.ToString(inv), c.Bytes.ToString(inv)));
        lock (writing) {
            try {
                Directory.CreateDirectory(Folder);
                string temp = ListFile + ".new";
                File.WriteAllLines(temp, lines);
                File.Move(temp, ListFile, true);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
    }

    readonly Lock writing = new();

    static bool TryDelete(string file) {
        try { if (File.Exists(file)) File.Delete(file); return true; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return false; }
    }
}
