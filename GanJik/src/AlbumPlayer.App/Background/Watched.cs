using AlbumPlayer.Core;
using AlbumPlayer.Data;

namespace AlbumPlayer.App.Background;

/// <summary>
/// What was looked at: the files looked at in a large view, the newest first (최근 본 것), and how each page of the album
/// was left, its shuffle and the file looked at last (이어 보기). Held in memory and read on the screen thread only; every
/// change is handed to the records' own thread and never waited for. On this computer only: nothing of it is sent
/// anywhere.
/// </summary>
public sealed class Watched {
    internal Func<VolumeTable?>? Drives { get; init; }
    readonly LibraryStore? library;
    readonly List<ViewedRecord> viewed;
    readonly Dictionary<string, ResumeRecord> resume = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised on the screen thread when files looked at were let go ([최근 본 것 지우기], or a smaller number in the settings).</summary>
    public event Action? Cleared;

    /// <param name="library">Where changes are written; null where the records are only read.</param>
    public Watched(LibraryStore? library, IEnumerable<ViewedRecord> viewed, IEnumerable<ResumeRecord> resume) {
        this.library = library;
        this.viewed = viewed.ToList();
        foreach (var page in resume) this.resume.TryAdd(page.Place, page);
        // (A smaller number in the settings lets the oldest go at once. The catalog lives as long as the program.)
        if (library != null) AppState.SettingsChanged += Keep;
    }

    /// <summary>The files looked at, the newest first, as they are now (a copy: a worker may read it).</summary>
    public IReadOnlyList<ViewedRecord> Viewed => viewed.ToArray();

    public int ViewedCount => viewed.Count;

    static void Quietly(Task? task) => task?.ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);

    /// <summary>A large view shows this original now (with what is known of it).</summary>
    public void NoteViewed(string path, MediaKind kind, long size, long modifiedFt) {
        IoGuard.AssertOnUi();
        var settings = AppState.Settings;
        if (!settings.Get(AppSettings.RecentOn) || path.Length == 0) return;
        int keep = settings.Get(AppSettings.RecentCount);
        var record = new ViewedRecord(path, kind, size, modifiedFt, Clock.NowUtc());
        int at = viewed.FindIndex(v => PathText.Same(v.Path, path));
        if (at >= 0) viewed.RemoveAt(at);
        viewed.Insert(0, record);
        if (viewed.Count > keep) viewed.RemoveRange(keep, viewed.Count - keep);
        Quietly(library?.NoteViewed(record, keep, Drives?.Invoke()));
    }

    /// <summary>The pages whose shuffle and last file are kept: the folders and the pages that gather folders (not This PC, the cover
    /// bin, the similar photos, the files looked at).</summary>
    public static bool Resumable(Place place) => place.Kind is PlaceKind.Folder or PlaceKind.Scope or PlaceKind.Together or PlaceKind.Everything
        or PlaceKind.Covered or PlaceKind.Uncovered or PlaceKind.Tagged;

    /// <summary>How this page was left; null when nothing is kept of it (or keeping is off).</summary>
    public ResumeRecord? ResumeOf(Place place) {
        IoGuard.AssertOnUi();
        if (!AppState.Settings.Get(AppSettings.ResumeOn) || !Resumable(place)) return null;
        return resume.GetValueOrDefault(place.ToStored());
    }

    /// <summary>This page has this shuffle now (null: sorted), and, when <paramref name="file"/> is given, this file was looked at last
    /// on it. <paramref name="onlyKnown"/>: only for a page something is kept of already. <paramref name="keepSeed"/>: the shuffle is
    /// only for a page nothing is kept of yet (a large view knows the shuffle it was opened with; the album may have been shuffled or
    /// sorted again since).</summary>
    public void NoteResume(Place place, int? seed, string? file = null, bool onlyKnown = false, bool keepSeed = false) {
        IoGuard.AssertOnUi();
        var settings = AppState.Settings;
        if (!settings.Get(AppSettings.ResumeOn) || !Resumable(place)) return;
        string key = place.ToStored();
        var had = resume.GetValueOrDefault(key);
        if (had == null && onlyKnown) return;
        var record = new ResumeRecord(key, keepSeed && had != null ? had.Seed : seed ?? 0, file ?? had?.File ?? "", Clock.NowUtc());
        if (had != null && had.Seed == record.Seed && string.Equals(had.File, record.File, StringComparison.Ordinal) && record.UsedUtc - had.UsedUtc < 60_000) return;
        // (A page that was sorted and has no file looked at says nothing: it is not kept.)
        if (record.Seed == 0 && record.File.Length == 0 && had == null) return;
        resume[key] = record;
        int keep = settings.Get(AppSettings.ResumePlaces);
        if (resume.Count > keep)
            foreach (var old in resume.Values.OrderBy(r => r.UsedUtc).Take(resume.Count - keep).ToList()) resume.Remove(old.Place);
        Quietly(library?.NoteResume(record, keep, Drives?.Invoke()));
    }

    /// <summary>[최근 본 것 지우기]: the files looked at, and the file looked at last on every page, go. The shuffles stay.</summary>
    public void Forget() {
        IoGuard.AssertOnUi();
        viewed.Clear();
        foreach (var page in resume.Values.ToList()) {
            if (page.File.Length == 0) continue;
            if (page.Seed == 0) resume.Remove(page.Place);
            else resume[page.Place] = page with { File = "" };
        }
        Quietly(library?.ForgetViewed());
        Cleared?.Invoke();
    }

    /// <summary>The numbers in the settings may be smaller now: what is beyond them goes.</summary>
    public void Keep() {
        IoGuard.AssertOnUi();
        var settings = AppState.Settings;
        int files = settings.Get(AppSettings.RecentCount), pages = settings.Get(AppSettings.ResumePlaces);
        if (viewed.Count <= files && resume.Count <= pages) return;
        bool fewer = viewed.Count > files;
        if (fewer) viewed.RemoveRange(files, viewed.Count - files);
        if (resume.Count > pages)
            foreach (var old in resume.Values.OrderBy(r => r.UsedUtc).Take(resume.Count - pages).ToList()) resume.Remove(old.Place);
        Quietly(library?.KeepWatched(files, pages));
        if (fewer) Cleared?.Invoke();
    }

    /// <summary>Replaces in-memory viewed and resume records after merging a backup into library.sqlite.</summary>
    public void Reload(IEnumerable<ViewedRecord> viewedItems, IEnumerable<ResumeRecord> resumeItems) {
        IoGuard.AssertOnUi();
        viewed.Clear();
        viewed.AddRange(viewedItems);
        resume.Clear();
        foreach (var page in resumeItems) resume.TryAdd(page.Place, page);
        Cleared?.Invoke();
    }
}

/// <summary>
/// Per-video audio sync offsets remembered on this computer (format 11). Thread-safe in-memory lookup for the viewer worker;
/// every write is handed to the database worker asynchronously.
/// </summary>
public sealed class AudioSyncStore {
    internal Func<VolumeTable?>? Drives { get; init; }
    readonly LibraryStore? library;
    readonly Lock gate = new();
    readonly Dictionary<string, double> offsets = new(StringComparer.OrdinalIgnoreCase);

    public AudioSyncStore(LibraryStore? library, IEnumerable<(string Path, double DelaySec)> saved) {
        this.library = library;
        foreach (var (path, delay) in saved)
            if (path.Length > 0 && double.IsFinite(delay) && Math.Abs(delay) >= 0.0005)
                offsets[path] = Math.Round(delay, 3);
    }

    public double Get(string path) {
        if (path.Length == 0) return 0;
        lock (gate) return offsets.GetValueOrDefault(path);
    }

    public void Set(string path, double delaySec) {
        if (path.Length == 0 || !double.IsFinite(delaySec)) return;
        double normalized = Math.Abs(delaySec) < 0.0005 ? 0 : Math.Round(delaySec, 3);
        bool changed;
        lock (gate) {
            if (normalized == 0) changed = offsets.Remove(path);
            else {
                changed = !offsets.TryGetValue(path, out double prev) || Math.Abs(prev - normalized) >= 0.0005;
                offsets[path] = normalized;
            }
        }
        if (!changed) return;
        library?.SetAudioSync(path, normalized, Clock.NowUtc(), Drives?.Invoke()).ContinueWith(t => ErrorLog.Quiet(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>Replaces in-memory audio sync offsets after merging a backup into library.sqlite.</summary>
    public void Reload(IEnumerable<(string Path, double DelaySec)> saved) {
        lock (gate) {
            offsets.Clear();
            foreach (var (path, delay) in saved)
                if (path.Length > 0 && double.IsFinite(delay) && Math.Abs(delay) >= 0.0005)
                    offsets[path] = Math.Round(delay, 3);
        }
    }
}
