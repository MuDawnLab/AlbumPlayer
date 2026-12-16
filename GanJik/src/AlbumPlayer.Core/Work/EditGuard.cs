namespace AlbumPlayer.Core;

/// <summary>
/// What is being worked on right now, so that nothing else pulls it away meanwhile (the old app's CoverWork):
/// while a cover is being made, changed or written, its original must stay where it is and the cover must stay a
/// cover. Whoever makes or changes a cover takes a hold here for as long as it takes; moving, deleting, renaming
/// and undoing (step 5) ask here first and leave a held file alone, saying why.
/// Any thread may ask; it never changes what it is asked about and never waits.
/// </summary>
public sealed class EditGuard {
    readonly Lock gate = new();
    readonly List<Hold> holds = new();

    /// <summary>One piece of work on one original. Let go by disposing it.</summary>
    public sealed class Hold : IDisposable {
        readonly EditGuard owner;
        internal Hold(EditGuard owner, string original, long coverId, string what) { this.owner = owner; Original = original; CoverId = coverId; What = what; }
        /// <summary>The original as Windows names it; "" when only a cover is held.</summary>
        public string Original { get; }
        /// <summary>The cover being changed; 0 for a new one.</summary>
        public long CoverId { get; }
        /// <summary>A preview can finish while its thumbnail is in the bin. Its files must still be kept.</summary>
        internal bool AllowsCoverBin { get; init; }
        /// <summary>What the work is, for the line that says why a file was left alone.</summary>
        public string What { get; }
        public void Dispose() => owner.Release(this);
    }

    /// <summary>Raised (on whatever thread) when something was taken or let go.</summary>
    public event Action? Changed;

    public Hold Take(string original, long coverId = 0, string what = "", bool allowsCoverBin = false) {
        // (Held as the file really is: one reached through a letter that stands for a folder or a share is the file there.)
        var hold = new Hold(this, PathText.TrimEnd(Real(original ?? "")), coverId, what) { AllowsCoverBin = allowsCoverBin };
        lock (gate) holds.Add(hold);
        Changed?.Invoke();
        return hold;
    }

    void Release(Hold hold) {
        bool removed;
        lock (gate) removed = holds.Remove(hold);
        if (removed) Changed?.Invoke();
    }

    public bool Any { get { lock (gate) return holds.Count > 0; } }

    /// <summary>Is this very file being worked on?</summary>
    public bool Holds(string path) => HolderOf(path) != null;

    /// <summary>Is a file somewhere inside this folder being worked on (the folder itself can then not be moved or renamed)?</summary>
    public bool HoldsUnder(string folder) {
        if (!Any) return false;
        string real = PathText.TrimEnd(Real(folder));
        return Find(h => h.Original.Length > 0 && PathText.IsUnder(h.Original, real)) != null;
    }

    public bool HoldsCover(long coverId) => coverId != 0 && Find(h => h.CoverId == coverId) != null;
    public bool BlocksCoverBin(long coverId) => coverId != 0 && Find(h => h.CoverId == coverId && !h.AllowsCoverBin) != null;

    /// <summary>The work that holds this file, or null.</summary>
    public Hold? HolderOf(string path) {
        if (!Any) return null;
        string real = Real(path);
        return Find(h => h.Original.Length > 0 && PathText.Same(h.Original, real));
    }

    static string Real(string path) => path.Length > 0 ? VolumeTable.RealPathOf(path) : path;

    /// <summary>Of these files, the ones that may be touched now, and how many are held.</summary>
    public (List<string> Free, int Held) Split(IEnumerable<string> paths) {
        var free = new List<string>();
        int held = 0;
        foreach (string path in paths) if (Holds(path)) held++; else free.Add(path);
        return (free, held);
    }

    Hold? Find(Func<Hold, bool> match) {
        lock (gate) {
            foreach (var hold in holds) if (match(hold)) return hold;
            return null;
        }
    }
}
