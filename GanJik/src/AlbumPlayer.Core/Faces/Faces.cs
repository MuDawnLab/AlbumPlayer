namespace AlbumPlayer.Core;

/// <summary>
/// The 128 numbers of many faces, one after another in blocks (a hundred thousand faces are a hundred thousand rows, not a
/// hundred thousand little arrays). Added to by one thread at a time; rows that are in can be read by any thread meanwhile.
/// </summary>
public sealed class FaceNumbers {
    public const int PerFace = 128;
    const int Rows = 512;
    volatile float[][] blocks = [];
    int count;

    public int Count => count;

    public int Add(ReadOnlySpan<float> numbers) {
        int block = count / Rows, at = count % Rows;
        if (block == blocks.Length) {
            var more = new float[block + 1][];
            blocks.CopyTo(more, 0);
            more[block] = GC.AllocateUninitializedArray<float>(Rows * PerFace);
            blocks = more;
        }
        numbers[..PerFace].CopyTo(blocks[block].AsSpan(at * PerFace, PerFace));
        return count++;
    }

    public ReadOnlySpan<float> At(int row) => blocks[row / Rows].AsSpan(row % Rows * PerFace, PerFace);

    /// <summary>How alike two faces are (1: the same; the numbers of a face have length 1).</summary>
    public static double Like(ReadOnlySpan<float> a, ReadOnlySpan<float> b) {
        double sum = 0;
        for (int i = 0; i < PerFace; i++) sum += (double)a[i] * b[i];
        return sum;
    }
}

public enum FacePictureKind {
    /// <summary>A thumbnail's picture, as it is kept on C:.</summary>
    Cover = 1,
    /// <summary>The picture in the tile of a file without a thumbnail, as it is kept on C:.</summary>
    Tile = 2,
}

/// <summary>One picture that was looked at. What was found in it stays true while the picture is this one.</summary>
public sealed class FacePicture {
    /// <summary>Its row; 0 until it is written down.</summary>
    public long Id { get; set; }
    public required FacePictureKind Kind { get; init; }
    /// <summary>A thumbnail: which, and which of its pictures (a changed thumbnail has a new one).</summary>
    public long CoverId { get; init; }
    public int Revision { get; init; }
    /// <summary>A tile's: the file, as it was then (a changed file is looked at again).</summary>
    public StoredPath Place { get; set; }
    public bool CaseExact { get; set; }
    public long Size { get; set; }
    public long ModifiedFt { get; set; }
    /// <summary>The name of the tile's picture on C: (it has another one once the file was moved, and the old one stays a while).</summary>
    public byte[]? TileKey { get; set; }
    /// <summary>The file's record, once it has one (it is followed by that wherever it goes).</summary>
    public long ItemId { get; set; }
    public List<FaceInfo> Faces { get; } = new(1);

    // ----- how things stand now (worked out from the records in memory, nothing of it is written down) -----

    /// <summary>The name of the file.</summary>
    public string Name { get; set; } = "";
    /// <summary>The file as Windows names it now; null while its drive is not plugged in.</summary>
    public string? Path { get; set; }
    /// <summary>The picture on C:; "" when there is none.</summary>
    public string File { get; set; } = "";
    /// <summary>What of that picture was looked at (a thumbnail that was saved with black around its picture); null: all of it.</summary>
    public CoverTrim? Trim { get; set; }
    /// <summary>The record of the original its people are tags of: the file's own, or (of a new file made from an original) the
    /// original's. 0: the file has no record yet.</summary>
    public long Owner { get; set; }
    /// <summary>It is looked at now: its file or thumbnail is there, not hidden and not in a bin.</summary>
    public bool Current { get; set; }
    /// <summary>The file it is the tile of has thumbnails by now: only faces somebody judged still show.</summary>
    public bool Covered { get; set; }

    /// <summary>Is this face to be seen in the window?</summary>
    public bool Shows(FaceInfo face) => Current && (!Covered || face.Judged && !face.Handed);
}

/// <summary>One face in one picture. The box is kept as parts of the picture, so it fits the picture at any size.</summary>
public sealed class FaceInfo {
    public long Id { get; set; }
    public required FacePicture Picture { get; init; }
    public float X { get; init; }
    public float Y { get; init; }
    public float W { get; init; }
    public float H { get; init; }
    public float Score { get; init; }
    /// <summary>Its row among the <see cref="FaceNumbers"/>.</summary>
    public int Row { get; init; }
    /// <summary>The person the user said this face is ("" while nobody said so).</summary>
    public string Name { get; set; } = "";
    /// <summary>People the user said this face is not. "*" keeps the face on its own: it joins no group. (Never changed, only
    /// replaced: whoever works with the old one behind goes on undisturbed.)</summary>
    public IReadOnlyList<string> Not { get; set; } = [];
    /// <summary>What was said of it went on to the same face in a thumbnail of the same file, made later.</summary>
    public bool Handed { get; set; }

    public bool Alone => IsNot("*");
    public bool Judged => Name.Length > 0 || Not.Count > 0;

    public bool IsNot(string name) {
        foreach (string n in Not) if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>This face is this person: it is not "not them" any more, and not on its own.</summary>
    public void Say(string name) {
        Name = name;
        if (Not.Count > 0) Not = Not.Where(n => n != "*" && !string.Equals(n, name, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    /// <summary>This face is not this person.</summary>
    public void SayNot(string name) {
        if (string.Equals(Name, name, StringComparison.OrdinalIgnoreCase)) Name = "";
        if (!IsNot(name)) Not = [.. Not, name];
    }

    /// <summary>The tag has another name (null: it is gone): so has the person. True when something changed.</summary>
    public bool Rename(string name, string? newName) {
        bool changed = false;
        if (string.Equals(Name, name, StringComparison.OrdinalIgnoreCase)) { Name = newName ?? ""; changed = true; }
        if (IsNot(name)) { Not = FaceText.Renamed(Not, name, newName); changed = true; }
        return changed;
    }
}

/// <summary>How names and "not them" are written down.</summary>
public static class FaceText {
    /// <summary>One text for several names (they hold no tab and no line: <see cref="TagTable.Clean"/>).</summary>
    public static string Join(IReadOnlyList<string> names) => string.Join('\t', names);
    public static IReadOnlyList<string> Split(string text) => text.Length == 0 ? [] : text.Split('\t', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The list with one name changed (null: without it), where it was in the list.</summary>
    public static IReadOnlyList<string> Renamed(IReadOnlyList<string> names, string name, string? newName) {
        var now = new List<string>(names.Count);
        foreach (string n in names) {
            string? next = string.Equals(n, name, StringComparison.OrdinalIgnoreCase) ? newName : n;
            if (next != null && !now.Contains(next, StringComparer.OrdinalIgnoreCase)) now.Add(next);
        }
        return now;
    }
}

/// <summary>
/// What the person said of faces goes on to the same faces found anew (the thumbnail was made again, the file was edited, the
/// file got a thumbnail, or the old app's record of the same thumbnail names them). Faces are only matched by how alike
/// their numbers are, each with one other, and the most alike first; where none is clearly the same nothing goes on.
/// </summary>
public static class FaceCarry {
    /// <summary>How alike two faces of one and the same file must be: far above what makes two faces "one person" in the window.</summary>
    public const double SameFile = 0.50;
    /// <summary>The same of the same picture (the old app's numbers of the same thumbnail).</summary>
    public const double SamePicture = 0.70;

    /// <returns>For each old face the new one it is, or -1.</returns>
    public static int[] Match(IReadOnlyList<ReadOnlyMemory<float>> old, IReadOnlyList<ReadOnlyMemory<float>> now, double least) {
        var to = new int[old.Count];
        Array.Fill(to, -1);
        var pairs = new List<(double Like, int Old, int New)>();
        for (int i = 0; i < old.Count; i++)
            for (int j = 0; j < now.Count; j++)
                if (FaceNumbers.Like(old[i].Span, now[j].Span) is var like && like >= least) pairs.Add((like, i, j));
        pairs.Sort((a, b) => b.Like.CompareTo(a.Like));
        var taken = new HashSet<int>();
        foreach (var (_, i, j) in pairs) if (to[i] < 0 && taken.Add(j)) to[i] = j;
        return to;
    }
}
