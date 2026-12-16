using System.Collections.Concurrent;
using System.Diagnostics;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>Adaptive RAM limit for the in-memory thumbnail cache based on smoothed free system memory (EMA) and active video playback.</summary>
public static class TileRamLimit {
    const double OneGb = 1024.0 * 1024.0 * 1024.0;
    const double FourGb = 4.0 * OneGb;
    const double EmaAlpha = 0.25;
    const long SampleIntervalMs = 2000;

    static readonly Lock gate = new();
    static double freeEma;
    static long lastSampleTick;

    /// <summary>Last smoothed free memory estimate in bytes (0 before first sample).</summary>
    public static double FreeEmaBytes { get { lock (gate) return freeEma; } }

    /// <summary>Computes the adaptive RAM cache limit in bytes, updating the free-memory EMA at most once every 2 seconds.</summary>
    public static long CurrentBytes() {
        double ema = SampleFreeEma();
        return Compute(ema, ViewerEngine.IsAnyVideoPlaying);
    }

    public static double SampleFreeEma() {
        long now = Environment.TickCount64;
        lock (gate) {
            if (freeEma > 0 && now - lastSampleTick < SampleIntervalMs) return freeEma;
            long raw = FreeMemory.Bytes();
            if (raw > 0) {
                freeEma = freeEma <= 0 ? raw : freeEma * (1.0 - EmaAlpha) + raw * EmaAlpha;
                lastSampleTick = now;
            }
            return freeEma;
        }
    }

    public static long Compute(double freeBytes, bool videoPlaying) {
        var mp = MathParams.Current;
        double yield = videoPlaying ? mp.TileRamPlayYield : 1.0;
        if (freeBytes <= 0) return (long)Math.Round(160.0 * 1024.0 * 1024.0 * yield);
        double minMb = Math.Min(mp.TileRamMinMb, mp.TileRamMaxMb);
        double maxMb = Math.Max(mp.TileRamMinMb, mp.TileRamMaxMb);
        double t = Math.Clamp((freeBytes - OneGb) / (FourGb - OneGb), 0.0, 1.0);
        double limitMb = (minMb + (maxMb - minMb) * t) * yield;
        return Math.Max(16L * 1024 * 1024, (long)Math.Round(limitMb * 1024.0 * 1024.0));
    }
}

/// <summary>One tile picture that is wanted: "this file, about this big".</summary>
public sealed record TileWant {
    /// <summary>What the picture is held under in memory (the file as it is now).</summary>
    public required string Key { get; init; }
    /// <summary>The original, as Windows names it now.</summary>
    public required string Path { get; init; }
    /// <summary>A picture already kept on C: for it (a saved tile, or the cover): read first, without touching
    /// the original's drive. Null when there is none.</summary>
    public string? SavedFile { get; init; }
    /// <summary>Where to keep a tile picture made from the original (files of added folders); null to keep none.</summary>
    public string? SaveTo { get; init; }
    /// <summary>The longer side the grid will draw it at, in screen pixels.</summary>
    public int Side { get; init; }
    /// <summary>The saved picture is the best there is (a cover): the original is never asked for a bigger one.</summary>
    public bool SavedIsFinal { get; init; }
    /// <summary>The original's size and changed time when this was asked: what was learned belongs to that file only.</summary>
    public long Size { get; init; }
    public long ModifiedFt { get; init; }
    /// <summary>What of the saved picture is shown, for a cover whose frame reaches past its picture; null: all of it.</summary>
    public CoverTrim? Trim { get; init; }
    /// <summary>The tile is on screen (false: it is asked for ahead, for the next screenful).</summary>
    public bool InView { get; init; } = true;
    /// <summary>The caller's own (the key the picture has on C:).</summary>
    public object? Tag { get; init; }
    /// <summary>The cover this is the picture of; null for any other tile. When its file can't be read a small picture made
    /// for the moment stands in for it (see <see cref="TileSupply{TImage}.StandIn"/>).</summary>
    public CoverRecord? Cover { get; init; }
}

/// <summary>What making a tile from an original found out, for whoever keeps the records.</summary>
public sealed record TileMade(TileWant Want, int Width, int Height, long SavedBytes, int SavedWidth, int SavedHeight);

/// <summary>
/// Tile pictures (P3). The grid says which pictures it wants right now; this gives back the ones it has in memory
/// at once and fetches the rest behind.
///
/// Two lanes. The fast lane reads pictures GanJik keeps on C: (saved tiles, covers). The slow lane reads the
/// original (Windows' thumbnail, or FFmpeg for HEIC and AVIF) and has workers of its own for each drive, so a
/// sleeping drive holds up neither the C: pictures nor another drive's.
/// What is no longer wanted (scrolled past) is simply not fetched: workers always take the first picture of the
/// newest list that still needs something.
/// Memory is limited by bytes, not by count; pictures the grid is showing now are never the ones let go.
/// It knows nothing of the screen toolkit: pictures are turned into the screen's kind by <c>wrap</c>.
/// </summary>
public sealed class TileSupply<TImage> : IDisposable where TImage : class {
    /// <summary>The longer side of a tile picture kept on C:.</summary>
    public const int SavedSide = 448;
    const int SlowWorkersPerDrive = 2, FastWorkers = 4;
    // A file another program is writing, a drive still waking up or a network hiccup usually passes in a moment: a picture
    // that could not be read is tried again after these waits, and only then given up on (the old app's LoadTile).
    static readonly int[] Waits = [700, 2000];
    static int MostTries => Waits.Length + 1;
    /// <summary>The biggest picture ever asked of an original for a tile.</summary>
    const int MostSide = 1280;

    sealed class Held {
        public required TImage Image;
        public int Side;            // its longer side, in pixels
        public int Asked;           // the longer side it was asked for when it was read
        public long Bytes;
        public bool SavedHasMore;   // read from C: smaller than the file there is: a bigger one can be read from C: again
        public bool OriginalHasMore;// the original could give a bigger one
        public uint Average;        // its average color (0xFFrrggbb); 0: not counted
        public long Hits;
        public double Priority;
        public long LastHitTick;
    }

    sealed class Lane {
        public readonly SemaphoreSlim Signal = new(0);
        public int Holds, Busy, Workers;   // (under the lane's own lock)
        public string DriveKey = "";
        public bool? IsSsd;
        public long LastActivityTick;
    }

    const long HitThrottleMs = 2000;

    readonly Func<SKBitmap, TImage> wrap;
    readonly Action<TImage> release;
    readonly Lock gate = new();
    readonly Dictionary<string, Held> held = new(StringComparer.Ordinal);
    double gdsfClock;
    readonly ConcurrentDictionary<string, byte> working = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, (int Tries, long NotBefore)> failed = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, byte> savedBroken = new(StringComparer.Ordinal);
    // Covers whose own file can't be read and that wait for a picture to stand in for it.
    readonly ConcurrentDictionary<string, byte> standIns = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, Lane> slowLanes = new(StringComparer.OrdinalIgnoreCase);
    readonly Lane fastLane = new();
    readonly Dictionary<object, TileWant[]> wantedBy = new();   // each window's (and each folder area's) own list
    volatile TileWant[] wanted = [];
    volatile HashSet<string> wantedKeys = new(StringComparer.Ordinal);
    // Do not fetch an evicted prediction in a loop while the viewport is unchanged.
    readonly HashSet<string> evictedAhead = new(StringComparer.Ordinal);
    long heldBytes;
    volatile bool closed;

    /// <summary>Bytes of pictures kept in memory at most (adaptive limit unless explicitly overridden).</summary>
    public long? FixedMemoryLimit { get; set; }
    public long MemoryLimit {
        get => FixedMemoryLimit ?? TileRamLimit.CurrentBytes();
        set => FixedMemoryLimit = value;
    }
    /// <summary>Where ffmpeg.exe is, for HEIC and AVIF; null to use Windows' own reader for them too.</summary>
    public string? FfmpegPath { get; set; }

    /// <summary>A picture arrived (or was found not to exist). Raised on a worker thread: the screen asks itself
    /// for one redraw per frame from it.</summary>
    public event Action? Arrived;
    /// <summary>A tile was made from an original. Raised on a worker thread.</summary>
    public event Action<TileMade>? Made;
    /// <summary>A picture kept on C: could not be read (missing or damaged). Raised on a worker thread.</summary>
    public event Action<TileWant>? SavedUnreadable;
    /// <summary>A picture kept on C: was read to be shown. Raised on a worker thread.</summary>
    public event Action<TileWant>? SavedRead;
    /// <summary>A cover's own file can't be read (damaged, or gone): a small picture of the same cut, made for the moment and
    /// kept in memory only, or null when none can be made. Asked on a worker of the original's drive. The file itself is
    /// neither written nor deleted (the old app showed the small copy it kept beside each cover: LoadSavedCopy).</summary>
    public Func<TileWant, int, SKBitmap?>? StandIn { get; set; }
    /// <summary>Asked by an idle slow worker for work to do ahead of time on its drive (null: nothing). The answer's
    /// picture is saved and not kept in memory.</summary>
    public Func<string, TileWant?>? Ahead { get; set; }
    /// <summary>A picture asked for ahead has had its turn (made or not: <see cref="Made"/> was raised before this when it was).
    /// Raised on a worker thread.</summary>
    public event Action<TileWant>? AheadEnded;

    public TileSupply(Func<SKBitmap, TImage> wrap, Action<TImage> release) {
        this.wrap = wrap;
        this.release = release;
        for (int i = 0; i < FastWorkers; i++) Start(() => FastLoop(), "GanJik tiles C", sta: false);
    }

    static void Start(Action loop, string name, bool sta) {
        var thread = new Thread(() => loop()) { IsBackground = true, Name = name };
        // Windows' thumbnail readers ask for a single-threaded apartment.
        if (sta) thread.SetApartmentState(ApartmentState.STA);
        // (Steps down while a video goes first.)
        BehindThreads.Add(thread);
        thread.Start();
    }

    // ----- what the grid asks -----

    /// <summary>The picture in memory for this key, or null. The best one held is given even when it is smaller
    /// than wanted (a bigger one is on its way if it was asked for).</summary>
    public TImage? Get(string key) => Get(key, out _);

    public bool IsHeld(string key) {
        lock (gate) return held.ContainsKey(key);
    }


    static double GdsfPriority(double clockL, long hits, long bytes) {
        var mp = MathParams.Current;
        double f = Math.Max(1L, hits);
        double sizeKb = Math.Max(bytes / 1024.0, 1.0);
        double p = clockL + Math.Pow(f, mp.GdsfAlpha) / Math.Pow(sizeKb, mp.GdsfBeta);
        return double.IsFinite(p) ? p : clockL;
    }

    /// <param name="average">The picture's average color (0xFFrrggbb), counted once when it was read; 0 where it was not (covers).</param>
    public TImage? Get(string key, out uint average) {
        average = 0;
        lock (gate) {
            if (!held.TryGetValue(key, out var have)) return null;
            // Hot-path protection: only increment GDSF hits & recompute priority if at least 2 seconds elapsed since last count.
            long now = Environment.TickCount64;
            if (now - have.LastHitTick >= HitThrottleMs) {
                have.LastHitTick = now;
                have.Hits++;
                have.Priority = GdsfPriority(gdsfClock, have.Hits, have.Bytes);
            }
            average = have.Average;
            return have.Image;
        }
    }

    /// <summary>True when the picture could not be made at all: the grid shows the file's name instead.</summary>
    public bool IsFailed(string key) => failed.TryGetValue(key, out var was) && was.Tries >= MostTries;

    // It could not be read a moment ago, and is not tried again yet.
    bool Waiting(string key) => failed.TryGetValue(key, out var was) && was.Tries < MostTries && Environment.TickCount64 < was.NotBefore;

    // One more try that came to nothing. The workers look again when the wait is over (if it is still wanted then).
    void NoteFailure(TileWant want, Lane lane) {
        var now = failed.AddOrUpdate(want.Key, _ => (1, Environment.TickCount64 + Waits[0]),
            (_, was) => (was.Tries + 1, Environment.TickCount64 + Waits[Math.Min(was.Tries, Waits.Length - 1)]));
        if (now.Tries < MostTries)
            _ = Task.Delay((int)Math.Max(1, now.NotBefore - Environment.TickCount64) + 20).ContinueWith(_ => { if (!closed) Wake(lane, 1); }, TaskScheduler.Default);
    }

    /// <summary>The pictures one asker (a window's grid, a folder area) has in view right now, the most important
    /// first. Takes the place of that asker's list before it: whatever of the old list was not fetched yet and is
    /// not in the new one is not fetched. Other askers' lists stay as they are.</summary>
    public void Want(object owner, IReadOnlyList<TileWant> wants) {
        if (closed) return;
        lock (wantedBy) {
            if (wants.Count == 0) wantedBy.Remove(owner); else wantedBy[owner] = wants as TileWant[] ?? wants.ToArray();
            // Everyone's lists as one, taking turns from the top of each, so no window waits for another's whole page.
            var all = new List<TileWant>();
            var at = new Dictionary<string, int>(StringComparer.Ordinal);
            int longest = 0;
            foreach (var list in wantedBy.Values) longest = Math.Max(longest, list.Length);
            for (int i = 0; i < longest; i++)
                foreach (var list in wantedBy.Values) {
                    if (i >= list.Length) continue;
                    var one = list[i];
                    if (at.TryGetValue(one.Key, out int index)) {
                        // Two windows show the same file at two sizes: it is fetched at the bigger, in the turn it has.
                        if (one.Side > all[index].Side) all[index] = all[index] with { Side = one.Side };
                        if (one.InView && !all[index].InView) all[index] = all[index] with { InView = true };
                    } else { at[one.Key] = all.Count; all.Add(one); }
                }
            // Preserve turn-taking within each priority, including shared keys promoted by another window.
            var visible = new HashSet<string>(StringComparer.Ordinal);
            var queue = new TileWant[all.Count];
            int next = 0;
            foreach (var item in all)
                if (item.InView) { visible.Add(item.Key); queue[next++] = item; }
            foreach (var item in all) if (!item.InView) queue[next++] = item;
            lock (gate) {
                evictedAhead.RemoveWhere(k => !at.ContainsKey(k) || visible.Contains(k));
                wantedKeys = visible;
                wanted = queue;
            }
        }
        if (wants.Count == 0) return;
        var lanes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool anyFast = false;
        foreach (var want in wants) {
            var need = Need(want);
            if (need == Needs.Saved) anyFast = true;
            else if (need == Needs.Scene) sceneSignal.Set();
            // (What stands in for a damaged cover is made on its drive's line too: let go of to make room in memory, it is
            // made again when its tile is back, and not only when something else happens to wake that line.)
            else if (need is Needs.Original or Needs.StandIn) lanes.Add(VolumeQueues.LineOf(want.Path));
        }
        if (anyFast) Wake(fastLane, FastWorkers);
        foreach (string line in lanes) WakeSlow(line);
    }

    /// <summary>Wakes the slow workers of a drive, so they ask <see cref="Ahead"/> again.</summary>
    public void NudgeAhead(string path) {
        if (!closed) Wake(SlowLane(VolumeQueues.LineOf(path)), 1);
    }

    /// <summary>The slow workers of a drive begin nothing new until <see cref="ReleaseLine"/>.</summary>
    public void HoldLine(string path) {
        var lane = SlowLane(VolumeQueues.LineOf(path));
        lock (lane) lane.Holds++;
    }

    public void ReleaseLine(string path) {
        string line = VolumeQueues.LineOf(path);
        var lane = SlowLane(line);
        lock (lane) if (lane.Holds > 0) lane.Holds--;
        WakeSlow(line);
    }

    /// <summary>True while an original on this drive is being read for a picture.</summary>
    public bool Running(string path) {
        if (!slowLanes.TryGetValue(VolumeQueues.LineOf(path), out var lane)) return false;
        lock (lane) return lane.Busy > 0;
    }

    static void Wake(Lane lane, int workers) {
        try { if (lane.Signal.CurrentCount < workers) lane.Signal.Release(workers - lane.Signal.CurrentCount); }
        catch (ObjectDisposedException) { } catch (SemaphoreFullException) { }
    }

    void WakeSlow(string line) {
        var lane = SlowLane(line);
        int target = TargetSlowWorkers(line, lane);
        EnsureSlowWorkers(line, lane, target);
        Wake(lane, target);
    }

    int TargetSlowWorkers(string line, Lane lane) {
        string key;
        bool ssd;
        lock (lane) { key = lane.DriveKey; ssd = lane.IsSsd == true; }
        return DriveWaits.EffectiveConcurrency(key, line, ssd);
    }

    void EnsureSlowWorkers(string line, Lane lane, int target) {
        int toStart = 0;
        lock (lane) {
            if (closed || lane.Workers >= target) return;
            toStart = target - lane.Workers;
            lane.Workers = target;
        }
        for (int i = 0; i < toStart; i++) Start(() => SlowLoop(line, lane), "GanJik tiles " + line, sta: true);
    }

    Lane SlowLane(string line) => slowLanes.GetOrAdd(line, key => {
        var lane = new Lane();
        int initial = Math.Max(1, Math.Min(SlowWorkersPerDrive, DriveWaits.EffectiveConcurrency("", key, isSsd: false)));
        EnsureSlowWorkers(key, lane, initial);
        return lane;
    });

    enum Needs { Nothing, Saved, Original, Scene, StandIn }

    Needs Need(TileWant want) {
        Held? have;
        lock (gate) {
            if (!want.InView && evictedAhead.Contains(want.Key)) return Needs.Nothing;
            held.TryGetValue(want.Key, out have);
        }
        bool savedUsable = want.SavedFile != null && !savedBroken.ContainsKey(want.Key);
        if (have == null) {
            if (Waiting(want.Key)) return Needs.Nothing;
            if (savedUsable) return Needs.Saved;
            // What is kept on C: is the picture itself (a cover) or the only one allowed (a folder's little
            // pictures): when it can't be read nothing else stands in for it, least of all the original.
            if (want.SavedIsFinal) return standIns.ContainsKey(want.Key) ? Needs.StandIn : Needs.Nothing;
            return IsFailed(want.Key) ? Needs.Nothing : scenes.ContainsKey(want.Key) ? Needs.Scene : Needs.Original;
        }
        // Held already. A bigger one is fetched only when the tile is clearly bigger than what is held: from C:
        // again while the picture there has more to give, else from the original while that has, and making it has
        // not failed. A cover on C: is the best there is; its original is never asked.
        if (want.Side <= have.Side * 1.25) return Needs.Nothing;
        // (Asked again only for a bigger size than it was read for: reading the same size again gives the same picture.)
        if (Waiting(want.Key)) return Needs.Nothing;
        if (have.SavedHasMore && savedUsable && want.Side > have.Asked) return Needs.Saved;
        if (want.SavedIsFinal || !have.OriginalHasMore || IsFailed(want.Key)) return Needs.Nothing;
        return scenes.ContainsKey(want.Key) ? Needs.Scene : Needs.Original;
    }

    // ----- memory -----

    // wrap copies the pixels: the bitmap is the caller's to dispose afterwards.
    void Hold(string key, SKBitmap bitmap, bool savedHasMore, bool originalHasMore, int asked = 0, bool average = true) {
        int side = Math.Max(bitmap.Width, bitmap.Height);
        long bytes = (long)bitmap.Width * bitmap.Height * 4;
        if (closed) return;
        uint color = average ? AverageOf(bitmap) : 0;
        TImage image = wrap(bitmap);
        long limit = MemoryLimit;
        long nowTick = Environment.TickCount64;
        var gone = new List<TImage>();
        lock (gate) {
            // Closed while this picture was being made: it is let go at once instead of being left behind.
            if (closed) { gone.Add(image); goto done; }
            long hits = 1;
            if (held.Remove(key, out var old)) {
                hits = old.Hits + 1;
                heldBytes -= old.Bytes;
                gone.Add(old.Image);
            }
            var entry = new Held {
                Image = image, Side = side, Asked = Math.Max(side, asked), Bytes = bytes,
                SavedHasMore = savedHasMore, OriginalHasMore = originalHasMore, Average = color,
                Hits = hits, LastHitTick = nowTick, Priority = GdsfPriority(gdsfClock, hits, bytes),
            };
            held[key] = entry;
            heldBytes += bytes;
            // Evict lowest GDSF-priority entries not currently wanted by the grid, advancing the aging clock L.
            if (heldBytes > limit) {
                var keep = wantedKeys;
                // Fast single-victim pass (zero allocations) for the common case where 1 eviction suffices.
                string? minKey = null;
                Held? minHeld = null;
                foreach (var kv in held) {
                    if (keep.Contains(kv.Key)) continue;
                    if (minHeld == null || kv.Value.Priority < minHeld.Priority) { minKey = kv.Key; minHeld = kv.Value; }
                }
                if (minKey != null && minHeld != null) {
                    held.Remove(minKey);
                    evictedAhead.Add(minKey);
                    heldBytes -= minHeld.Bytes;
                    if (double.IsFinite(minHeld.Priority) && minHeld.Priority > gdsfClock) gdsfClock = minHeld.Priority;
                    gone.Add(minHeld.Image);
                }
                // If still over limit (e.g., playback started and limit shrank), sort evictable entries once and trim.
                if (heldBytes > limit) {
                    var victims = new List<(string Key, Held Entry)>();
                    foreach (var kv in held) {
                        if (!keep.Contains(kv.Key)) victims.Add((kv.Key, kv.Value));
                    }
                    victims.Sort((a, b) => a.Entry.Priority.CompareTo(b.Entry.Priority));
                    foreach (var (vKey, vEntry) in victims) {
                        if (heldBytes <= limit) break;
                        if (held.Remove(vKey)) {
                            evictedAhead.Add(vKey);
                            heldBytes -= vEntry.Bytes;
                            if (double.IsFinite(vEntry.Priority) && vEntry.Priority > gdsfClock) gdsfClock = vEntry.Priority;
                            gone.Add(vEntry.Image);
                        }
                    }
                }
            }
        done: ;
        }
        foreach (var image2 in gone) release(image2);
    }

    /// <summary>Lets every picture go (the folder windows were minimized) and forgets what could not be made.</summary>
    public void DropAll() {
        List<TImage> gone;
        lock (gate) {
            gone = held.Values.Select(h => h.Image).ToList();
            held.Clear();
            evictedAhead.Clear();
            gdsfClock = 0;
            heldBytes = 0;
        }
        RetryFailed();
        lock (wantedBy) {
            wantedBy.Clear();
            wanted = [];
            wantedKeys = new HashSet<string>(StringComparer.Ordinal);
        }
        foreach (var image in gone) release(image);
    }

    /// <summary>Forgets that these could not be made, so they are tried again (F5).</summary>
    public void RetryFailed() {
        failed.Clear();
        savedBroken.Clear();
        standIns.Clear();
        scenes.Clear();
    }

    /// <summary>The same for these alone.</summary>
    public void RetryFailed(IEnumerable<string> keys) {
        foreach (string key in keys) {
            failed.TryRemove(key, out _);
            savedBroken.TryRemove(key, out _);
            standIns.TryRemove(key, out _);
            scenes.TryRemove(key, out _);
        }
    }

    /// <summary>The picture of a file that changed or went away is let go.</summary>
    public void Forget(string key) {
        TImage? gone = null;
        lock (gate) {
            if (held.Remove(key, out var old)) {
                heldBytes -= old.Bytes;
                gone = old.Image;
            }
        }
        failed.TryRemove(key, out _);
        savedBroken.TryRemove(key, out _);
        standIns.TryRemove(key, out _);
        scenes.TryRemove(key, out _);
        if (gone != null) release(gone);
    }

    /// <summary>For the checks: where a picture stands (held, wanted, being fetched, given up on).</summary>
    public string StateForChecks(string key) {
        bool have;
        Held? holding;
        lock (gate) have = held.TryGetValue(key, out holding);
        var want = wanted.FirstOrDefault(w => w.Key == key);
        return $"held={have} wanted={want != null} need={(want == null ? "-" : Need(want).ToString())} side={want?.Side} have={holding?.Side ?? 0} fetching={working.ContainsKey("f|" + key)}/{working.ContainsKey("s|" + key)} " +
            $"tries={failed.GetValueOrDefault(key).Tries} savedBroken={savedBroken.ContainsKey(key)} file={want?.SavedFile}";
    }

    long fastReads;
    /// <summary>For the checks: how many pictures were read from C: so far.</summary>
    public long FastReadsForChecks => Interlocked.Read(ref fastReads);

    public long HeldBytes { get { lock (gate) return heldBytes; } }
    public int HeldCount { get { lock (gate) return held.Count; } }

    // What one picture took to read (ms, smoothed an eighth at a time as the drives' waits are; 0: none yet), from C: and
    // from an original: how far ahead the album reads while it is scrolled.
    double savedMs, originalMs;

    static void Smooth(ref double kept, long started) {
        double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds, before = Volatile.Read(ref kept);
        Volatile.Write(ref kept, before <= 0 ? ms : before + (ms - before) / 8);
    }

    /// <summary>What one more picture adds to the wait, its lane's workers sharing the work (ms; 0 while nothing is known).</summary>
    public double PictureMs(bool saved) => saved ? Volatile.Read(ref savedMs) / FastWorkers : Volatile.Read(ref originalMs) / SlowWorkersPerDrive;

    // ----- the fast lane: pictures on C: -----

    void FastLoop() {
        while (!closed) {
            TileWant? want = null;
            foreach (var one in wanted)
                if (Need(one) == Needs.Saved && working.TryAdd("f|" + one.Key, 0)) { want = one; break; }
            if (want == null) {
                try { fastLane.Signal.Wait(); } catch (ObjectDisposedException) { return; }
                continue;
            }
            try {
                long started = Stopwatch.GetTimestamp();
                var bitmap = ReadSaved(want.SavedFile!, want.Side, out int fullSide, want.Trim);
                if (bitmap != null) Smooth(ref savedMs, started);
                if (bitmap == null && want.SavedIsFinal) {
                    // No original stands in for it: tried again in a moment, and then the grid shows the file's name.
                    NoteFailure(want, fastLane);
                    if (IsFailed(want.Key)) {
                        savedBroken[want.Key] = 0;
                        SavedUnreadable?.Invoke(want);
                        // A cover: a small picture of the same cut stands in, if one can be made (the name shows meanwhile).
                        if (want.Cover != null && StandIn != null) {
                            standIns[want.Key] = 0;
                            Wake(SlowLane(VolumeQueues.LineOf(want.Path)), 1);
                        }
                        Arrived?.Invoke();
                    }
                } else if (bitmap == null) {
                    // Missing or damaged: made again from the original, and whoever keeps the index is told.
                    savedBroken[want.Key] = 0;
                    SavedUnreadable?.Invoke(want);
                    Wake(SlowLane(VolumeQueues.LineOf(want.Path)), 1);
                } else {
                    failed.TryRemove(want.Key, out _);
                    SavedRead?.Invoke(want);
                    Interlocked.Increment(ref fastReads);
                    // A saved tile is small (448 at most): past that size only the original has more.
                    using (bitmap) Hold(want.Key, bitmap, savedHasMore: fullSide > Math.Max(bitmap.Width, bitmap.Height) + 1, originalHasMore: !want.SavedIsFinal, asked: want.Side, average: !want.SavedIsFinal);
                    Arrived?.Invoke();
                }
            } catch (Exception problem) {
                ErrorLog.Quiet(problem);
                savedBroken[want.Key] = 0;
            } finally { working.TryRemove("f|" + want.Key, out _); }
        }
    }

    /// <summary>Reads a JPEG (or PNG) kept on C: no bigger than needed. JPEG is shrunk while it is read (by 2, 4
    /// or 8), so a 2,400 cover costs little more than a small tile.</summary>
    public static SKBitmap? ReadSaved(string file, int side, CoverTrim? trim = null) => ReadSaved(file, side, out _, trim);

    /// <param name="fullSide">The longer side of the picture in the file, however small it was read.</param>
    /// <param name="trim">Of a cover that was saved with black around its picture, only the picture is given.</param>
    public static SKBitmap? ReadSaved(string file, int side, out int fullSide, CoverTrim? trim = null) {
        IoGuard.AssertOffUi();
        fullSide = 0;
        try {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
            using var codec = SKCodec.Create(stream);
            if (codec == null) return null;
            var info = codec.Info;
            int longer = Math.Max(info.Width, info.Height);
            if (longer <= 0) return null;
            if (trim != null && trim.IsWhole(info.Width, info.Height)) return ReadInside(codec, trim, side, out fullSide);
            fullSide = longer;
            float scale = side > 0 && longer > side ? (float)side / longer : 1f;
            // A JPEG can be read at 1/8, 2/8 … 8/8 of its size, and the reader picks the eighth NEAREST to what it is
            // asked (found at step 4 with 2,400 covers: asked for 449 of 2,400 it gave 300, and a tile that needed
            // 449 was read again and again for ever). So the eighth at or above what is wanted is asked for.
            var size = scale < 1f ? codec.GetScaledDimensions(EighthAtOrAbove(scale)) : new SKSizeI(info.Width, info.Height);
            if (scale < 1f && Math.Max(size.Width, size.Height) < side) size = new SKSizeI(info.Width, info.Height);
            // The reader gives the nearest size it can shrink to that is not smaller than asked.
            var bitmap = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            var result = codec.GetPixels(bitmap.Info, bitmap.GetPixels());
            if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput) { bitmap.Dispose(); return null; }
            return Upright(Shrink(bitmap, side), codec.EncodedOrigin);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return null; }
    }

    // The picture without the black that was saved around it: read at the smallest eighth that still gives the picture
    // itself as big as asked, and the rest left off before it is made smaller (so no black comes into its edges).
    static SKBitmap? ReadInside(SKCodec codec, CoverTrim trim, int side, out int fullSide) {
        var info = codec.Info;
        int LongerOf(SKSizeI whole) { var (_, _, w, h) = trim.Dots(whole.Width, whole.Height); return Math.Max(w, h); }
        var size = new SKSizeI(info.Width, info.Height);
        fullSide = LongerOf(size);
        if (side > 0 && fullSide > side)
            for (float eighth = EighthAtOrAbove((float)side / fullSide); eighth < 1f; eighth += 0.125f) {
                var smaller = codec.GetScaledDimensions(eighth);
                if (LongerOf(smaller) >= side) { size = smaller; break; }
            }
        using var whole = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var result = codec.GetPixels(whole.Info, whole.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput) return null;
        var (x, y, wide, tall) = trim.Dots(size.Width, size.Height);
        var part = new SKBitmap(new SKImageInfo(wide, tall, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var pixels = whole.PeekPixels())
            if (!pixels.ReadPixels(part.Info, part.GetPixels(), part.RowBytes, x, y)) { part.Dispose(); return null; }
        return Shrink(part, side);
    }

    /// <summary>The smallest of 1/8, 2/8 … 8/8 that is not below a scale.</summary>
    public static float EighthAtOrAbove(float scale) => Math.Clamp((float)Math.Ceiling(scale * 8 - 0.0001f) / 8f, 0.125f, 1f);

    // ----- the slow lane: the originals, one set of workers per drive -----

    void SlowLoop(string line, Lane lane) {
        while (!closed) {
            TileWant? want = null;
            bool mayBegin;
            int inFlight = 1;
            lock (lane) {
                int target = DriveWaits.EffectiveConcurrency(lane.DriveKey, line, lane.IsSsd == true);
                mayBegin = lane.Holds == 0 && lane.Busy < target;
                if (mayBegin) { lane.Busy++; inFlight = lane.Busy; }
            }
            if (!mayBegin) {
                try { lane.Signal.Wait(); } catch (ObjectDisposedException) { return; }
                continue;
            }
            try {
                bool standIn = false;
                var requested = wanted;
                foreach (var one in requested) {
                    if (!string.Equals(VolumeQueues.LineOf(one.Path), line, StringComparison.OrdinalIgnoreCase)) continue;
                    var need = Need(one);
                    if ((need == Needs.Original || need == Needs.StandIn) && working.TryAdd("s|" + one.Key, 0)) { want = one; standIn = need == Needs.StandIn; break; }
                }
                bool ahead = false;
                if (want == null) {
                    var extra = Ahead?.Invoke(line);
                    if (extra != null && working.TryAdd("s|" + extra.Key, 0)) { want = extra; ahead = true; }
                    else if (extra != null) AheadEnded?.Invoke(extra);   // (it is being made for the screen right now)
                }
                if (want != null) {
                    if (lane.IsSsd == null) {
                        string root = Path.GetPathRoot(want.Path) ?? "";
                        if (root.Length > 0) {
                            string key = DriveWaits.KeyOf(root, FileIdentity.VolumeSerialOf(root));
                            bool ssd = FileIdentity.NoSeekPenalty(root) == true;
                            lock (lane) { lane.DriveKey = key; lane.IsSsd = ssd; }
                        }
                    }
                    try {
                        // Drive identification can outlast a page change. Avoid decoding a
                        // file that has since left every window's request list.
                        if (!ahead && !ReferenceEquals(requested, wanted) && !wanted.Any(w => w.Key == want.Key)) continue;
                        long started = Stopwatch.GetTimestamp();
                        if (standIn) MakeStandIn(want);
                        else {
                            MakeFromOriginal(want, keep: !ahead, lane);
                            Smooth(ref originalMs, started);
                            long nowTick = Environment.TickCount64;
                            bool wasIdle;
                            string dKey;
                            bool dSsd;
                            lock (lane) {
                                wasIdle = lane.LastActivityTick == 0 || nowTick - lane.LastActivityTick > 30_000;
                                lane.LastActivityTick = nowTick;
                                dKey = lane.DriveKey;
                                dSsd = lane.IsSsd == true;
                            }
                            if (!wasIdle && dKey.Length > 0) {
                                DriveWaits.RecordConcurrency(dKey, line, dSsd, Stopwatch.GetElapsedTime(started).TotalSeconds, inFlight);
                                int nextTarget = DriveWaits.EffectiveConcurrency(dKey, line, dSsd);
                                if (nextTarget > lane.Workers) { EnsureSlowWorkers(line, lane, nextTarget); Wake(lane, nextTarget); }
                            }
                        }
                    } catch (Exception problem) {
                        ErrorLog.Quiet(problem);
                        if (standIn) standIns.TryRemove(want.Key, out _); else NoteFailure(want, lane);
                    } finally { working.TryRemove("s|" + want.Key, out _); }
                    if (!ahead) Arrived?.Invoke(); else AheadEnded?.Invoke(want);
                }
            } finally { lock (lane) lane.Busy--; }
            if (want == null) {
                try { lane.Signal.Wait(); } catch (ObjectDisposedException) { return; }
            }
        }
    }

    void MakeFromOriginal(TileWant want, bool keep, Lane lane) {
        // Asked for at least the size that is kept on C:, so one reading of the original serves both.
        int side = Math.Clamp(Math.Max(want.Side, want.SaveTo != null ? SavedSide : 0), 64, MostSide);
        SKBitmap? bitmap = null;
        if (FfmpegPath != null && FileKinds.UsesFfmpeg(want.Path)) bitmap = Ffmpeg.DecodeStill(FfmpegPath, want.Path, side);
        if (bitmap == null) {
            var pixels = ShellCalls.ThumbnailPixels(want.Path, side);
            if (pixels != null) bitmap = FromPixels(ShellCalls.TrimClearMargins(pixels));
        }
        if (bitmap == null) {
            // Windows has no picture for this video (it has no codec for it): its first scene is read, if it is on screen.
            if (FfmpegPath != null && FileKinds.IsVideo(want.Path)) NeedsScene(want);
            else NoteFailure(want, lane);
            return;
        }
        Keep(want, keep, bitmap, side);
    }

    // When nothing can stand in it is not asked again, and the tile keeps showing the file's name (until F5). One that was
    // made stays marked: let go of to make room in memory, it is made again when its tile comes back.
    void MakeStandIn(TileWant want) {
        int side = Math.Clamp(want.Side, 64, MostSide);
        var bitmap = StandIn?.Invoke(want, side);
        if (bitmap == null) { standIns.TryRemove(want.Key, out _); return; }
        using var shown = Shrink(bitmap, side);
        Hold(want.Key, shown, savedHasMore: false, originalHasMore: false, asked: MostSide, average: false);
    }

    void Keep(TileWant want, bool keep, SKBitmap bitmap, int side) {
        using (bitmap) {
            long savedBytes = 0;
            int savedWidth = 0, savedHeight = 0;
            if (want.SaveTo != null) {
                using var small = Shrink(bitmap.Copy(), SavedSide);
                savedBytes = SaveJpeg(small, want.SaveTo);
                if (savedBytes > 0) { savedWidth = small.Width; savedHeight = small.Height; }
            }
            int width = bitmap.Width, height = bitmap.Height;
            failed.TryRemove(want.Key, out _);
            if (keep) {
                using var shown = want.Side > 0 ? Shrink(bitmap.Copy(), want.Side) : bitmap.Copy();
                // The original has more to give only if it filled the size asked for and that was not the most ever asked.
                bool more = Math.Max(width, height) >= side - 2 && side < MostSide;
                Hold(want.Key, shown, savedHasMore: false, originalHasMore: more);
            }
            Made?.Invoke(new TileMade(want, width, height, savedBytes, savedWidth, savedHeight));
        }
    }

    // ----- the first scene of a video Windows has no picture for -----

    // Read with FFmpeg, one at a time, behind: only of tiles that are on screen, never while the page is being scrolled
    // and not while a video plays.
    const int CalmMs = 350;
    readonly ConcurrentDictionary<string, byte> scenes = new(StringComparer.Ordinal);
    readonly AutoResetEvent sceneSignal = new(false);
    readonly Lock sceneGate = new();
    CancellationTokenSource? sceneStop;
    bool sceneThread;
    long scrolledTick;

    /// <summary>While this says so no scene is read (a video is being watched).</summary>
    public Func<bool>? HoldScenes { get; set; }

    /// <summary>Windows had no picture for it: it waits for its first scene (the grid shows the file's name meanwhile).</summary>
    public bool WantsScene(string key) => scenes.ContainsKey(key);

    /// <summary>The page is being scrolled: a scene that is being read is dropped, and the next begins once it rests.</summary>
    public void NoteScroll() {
        Volatile.Write(ref scrolledTick, Environment.TickCount64);
        lock (sceneGate) { try { sceneStop?.Cancel(); } catch (ObjectDisposedException) { } }
    }

    void NeedsScene(TileWant want) {
        scenes[want.Key] = 0;
        lock (sceneGate) {
            if (!sceneThread && !closed) {
                sceneThread = true;
                Start(SceneLoop, "GanJik tiles scenes", sta: false);
            }
        }
        sceneSignal.Set();
    }

    void SceneLoop() {
        while (!closed) {
            bool calm = Environment.TickCount64 - Volatile.Read(ref scrolledTick) >= CalmMs && HoldScenes?.Invoke() != true, any = false;
            TileWant? want = null;
            foreach (var one in wanted) {
                if (!one.InView || Need(one) != Needs.Scene) continue;
                any = true;
                if (calm && working.TryAdd("v|" + one.Key, 0)) { want = one; break; }
            }
            if (want == null) {
                // (Not calm yet: looked at again in a moment. Nothing to do: until something is.)
                try { sceneSignal.WaitOne(any ? 150 : Timeout.Infinite); } catch (ObjectDisposedException) { return; }
                continue;
            }
            var lane = SlowLane(VolumeQueues.LineOf(want.Path));
            bool held;
            lock (lane) { held = lane.Holds > 0; if (!held) lane.Busy++; }
            if (held) {
                working.TryRemove("v|" + want.Key, out _);
                Thread.Sleep(150);
                continue;
            }
            using var stop = new CancellationTokenSource();
            lock (sceneGate) sceneStop = stop;
            try {
                int side = Math.Clamp(Math.Max(want.Side, want.SaveTo != null ? SavedSide : 0), 64, MostSide);
                if (FfmpegPath is { } ffmpeg && Ffmpeg.FirstScene(ffmpeg, want.Path, side, stop.Token) is { } scene) Keep(want, true, scene, side);
                // (Asked of Windows first again: it may have the picture by then.)
                else { scenes.TryRemove(want.Key, out _); NoteFailure(want, lane); }
                Arrived?.Invoke();
            } catch (OperationCanceledException) {
            } catch (Exception problem) {
                ErrorLog.Quiet(problem);
                scenes.TryRemove(want.Key, out _);
                NoteFailure(want, lane);
            } finally {
                lock (sceneGate) sceneStop = null;
                lock (lane) lane.Busy--;
                working.TryRemove("v|" + want.Key, out _);
            }
        }
    }

    // ----- pictures -----

    // The average color of a picture, counted on its dots evenly (not every one of a big picture's).
    static unsafe uint AverageOf(SKBitmap bitmap) {
        if (bitmap.ColorType != SKColorType.Bgra8888 || bitmap.Width <= 0 || bitmap.Height <= 0) return 0;
        int step = Math.Max(1, (int)Math.Sqrt(bitmap.Width * (double)bitmap.Height / 65536));
        byte* first = (byte*)bitmap.GetPixels();
        if (first == null) return 0;
        ulong red = 0, green = 0, blue = 0, dots = 0;
        for (int y = step / 2; y < bitmap.Height; y += step) {
            byte* dot = first + (nint)y * bitmap.RowBytes + step / 2 * 4;
            for (int x = step / 2; x < bitmap.Width; x += step, dot += step * 4) { blue += dot[0]; green += dot[1]; red += dot[2]; dots++; }
        }
        return dots == 0 ? 0 : 0xFF000000u | (uint)(red / dots) << 16 | (uint)(green / dots) << 8 | (uint)(blue / dots);
    }

    /// <summary>Plain pixels as a bitmap, with see-through parts put on white (File Explorer's look, and the same
    /// whether the picture was just made or read back from C:, where it is kept as a JPEG).</summary>
    static unsafe SKBitmap FromPixels(PixelPicture picture) {
        var bitmap = new SKBitmap(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        byte* into = (byte*)bitmap.GetPixels();
        int stride = bitmap.RowBytes;
        fixed (byte* from = picture.Bgra) {
            for (int y = 0; y < picture.Height; y++) {
                byte* source = from + y * picture.Stride, target = into + y * stride;
                for (int x = 0; x < picture.Width; x++, source += 4, target += 4) {
                    int clear = 255 - source[3];
                    target[0] = (byte)Math.Min(255, source[0] + clear);
                    target[1] = (byte)Math.Min(255, source[1] + clear);
                    target[2] = (byte)Math.Min(255, source[2] + clear);
                    target[3] = 255;
                }
            }
        }
        return bitmap;
    }

    /// <summary>The same picture no longer than <paramref name="side"/> on its longer side. Takes over (and may
    /// dispose) the bitmap given.</summary>
    static SKBitmap Shrink(SKBitmap bitmap, int side) {
        int longer = Math.Max(bitmap.Width, bitmap.Height);
        if (side <= 0 || longer <= side) return bitmap;
        double scale = (double)side / longer;
        var info = new SKImageInfo(Math.Max(1, (int)Math.Round(bitmap.Width * scale)), Math.Max(1, (int)Math.Round(bitmap.Height * scale)),
            SKColorType.Bgra8888, bitmap.AlphaType);
        var small = bitmap.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        if (small == null) return bitmap;
        bitmap.Dispose();
        return small;
    }

    // A photo saved lying on its side says so in its header; the picture is turned upright. (Pictures GanJik
    // saves itself are upright already and pass straight through.)
    static SKBitmap Upright(SKBitmap bitmap, SKEncodedOrigin origin) {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default) return bitmap;
        bool swaps = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var turned = new SKBitmap(new SKImageInfo(swaps ? bitmap.Height : bitmap.Width, swaps ? bitmap.Width : bitmap.Height, SKColorType.Bgra8888, bitmap.AlphaType));
        using (var canvas = new SKCanvas(turned)) {
            float w = bitmap.Width, h = bitmap.Height;
            // Where a point (x, y) of the stored picture goes: x' = a·x + b·y + c, y' = d·x + e·y + f.
            (float a, float b, float c, float d, float e, float f) = origin switch {
                SKEncodedOrigin.TopRight => (-1f, 0f, w, 0f, 1f, 0f),        // mirrored left to right
                SKEncodedOrigin.BottomRight => (-1f, 0f, w, 0f, -1f, h),     // upside down
                SKEncodedOrigin.BottomLeft => (1f, 0f, 0f, 0f, -1f, h),      // mirrored top to bottom
                SKEncodedOrigin.LeftTop => (0f, 1f, 0f, 1f, 0f, 0f),         // flipped over its diagonal
                SKEncodedOrigin.RightTop => (0f, -1f, h, 1f, 0f, 0f),        // a quarter turn clockwise
                SKEncodedOrigin.RightBottom => (0f, -1f, h, -1f, 0f, w),     // flipped over its other diagonal
                SKEncodedOrigin.LeftBottom => (0f, 1f, 0f, -1f, 0f, w),      // a quarter turn the other way
                _ => (1f, 0f, 0f, 0f, 1f, 0f),
            };
            canvas.SetMatrix(new SKMatrix(a, b, c, d, e, f, 0, 0, 1));
            canvas.DrawBitmap(bitmap, 0, 0);
        }
        bitmap.Dispose();
        return turned;
    }

    // Written under another name first and renamed into place, so a half-written picture is never read.
    static long SaveJpeg(SKBitmap bitmap, string path) {
        try {
            string? folder = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            string temp = path + "." + Environment.CurrentManagedThreadId + ".tmp";
            using (var image = SKImage.FromBitmap(bitmap))
            using (var data = image.Encode(SKEncodedImageFormat.Jpeg, 86))
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) {
                if (data == null) return 0;
                data.SaveTo(stream);
            }
            File.Move(temp, path, overwrite: true);
            return new FileInfo(path).Length;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
            ErrorLog.Quiet(problem);
            return 0;
        }
    }

    public void Dispose() {
        lock (gate) closed = true;
        wanted = [];
        Wake(fastLane, FastWorkers);
        foreach (var lane in slowLanes.Values) {
            int w;
            lock (lane) w = Math.Max(SlowWorkersPerDrive, lane.Workers);
            Wake(lane, w);
        }
        lock (sceneGate) { try { sceneStop?.Cancel(); } catch (ObjectDisposedException) { } }
        sceneSignal.Set();
        DropAll();
    }
}
