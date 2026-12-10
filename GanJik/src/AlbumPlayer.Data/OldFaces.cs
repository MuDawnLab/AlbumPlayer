using System.Runtime.InteropServices;
using AlbumPlayer.Core;

namespace AlbumPlayer.Data;

/// <summary>
/// What the old app (LoveMyShelf) wrote down about the faces of one cover: "faces.txt" beside its record (its Faces.cs). Only
/// read, and opened so that the old app can go on writing, replacing and deleting it meanwhile.
/// </summary>
public static class OldFaces {
    /// <summary>Which record: its folder there, and the name of the small picture it had when the cover came over.</summary>
    public sealed record Record(string Folder, string Revision);

    /// <summary>A face the person said something of there.</summary>
    public sealed record OldFace(string Name, IReadOnlyList<string> Not, float[] Vector);

    /// <summary>The faces of this very cover that the person said something of; null when there is nothing to take over: no such
    /// file, or it belongs to an earlier picture of the cover (it was made again since).</summary>
    public static List<OldFace>? Read(Record record) {
        IoGuard.AssertOffUi();
        try {
            string file = Path.Combine(record.Folder, "faces.txt");
            if (!File.Exists(file)) return null;
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var head = (reader.ReadLine() ?? "").Split('\t');
            if (head.Length < 2 || head[0] != "faces1" || head[1] != record.Revision) return null;
            var faces = new List<OldFace>();
            while (reader.ReadLine() is { } line) {
                var p = line.Split('\t');
                if (p.Length < 8) continue;
                string name = TagTable.Clean(p[5]);
                var not = p[6].Split('|', StringSplitOptions.RemoveEmptyEntries).Select(n => n == "*" ? n : TagTable.Clean(n)).Where(n => n.Length > 0).ToList();
                if (name.Length == 0 && not.Count == 0) continue;
                byte[] bytes = Convert.FromBase64String(p[7]);
                if (bytes.Length == FaceNumbers.PerFace * sizeof(float)) faces.Add(new OldFace(name, not, MemoryMarshal.Cast<byte, float>(bytes).ToArray()));
            }
            return faces;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or FormatException or ArgumentException) { return null; }
    }
}
