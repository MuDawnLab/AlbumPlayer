using System.Globalization;
using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Background;

/// <summary>
/// Is a video playing in a large view right now? The few seconds under covers are made only while none is: making them
/// keeps the processor and the graphics busy, and the person's video comes first.
/// </summary>
public sealed class PlayGate {
    readonly Lock gate = new();
    // Each large view that plays, with the file it plays ("" when it did not say).
    readonly Dictionary<object, string> playing = new(ReferenceEqualityComparer.Instance);
    // The ones of them that play a 4K video while the program's other work is to rest.
    readonly HashSet<object> heavy = new(ReferenceEqualityComparer.Instance);
    // Each large view that has a moving file open, playing or paused (what makings wait for when they are made once it is closed).
    readonly HashSet<object> open = new(ReferenceEqualityComparer.Instance);
    TaskCompletionSource? free;
    CancellationTokenSource quiet = new();

    public bool Busy { get { lock (gate) return playing.Count > 0; } }

    /// <summary>A large view has a video (or another moving file) open, playing or paused.</summary>
    public bool Open { get { lock (gate) return open.Count > 0; } }

    /// <summary>A 4K video plays, and the program's other work is to rest meanwhile.</summary>
    public bool Heavy { get { lock (gate) return heavy.Count > 0; } }

    /// <summary>Something began to play where nothing did. Raised by whoever said so (a large view, on the screen thread).</summary>
    public event Action? Began;

    /// <summary>Anything changed: something began or ended, or plays another file now. Raised by whoever said so.</summary>
    public event Action? Changed;

    /// <summary>The files playing now.</summary>
    public IReadOnlyList<string> Files { get { lock (gate) return playing.Values.Where(p => p.Length > 0).ToArray(); } }

    /// <summary>A large view says whether it is playing, and what (<paramref name="fourK"/>: a 4K video, with the other work to
    /// rest). Any thread; never waits.</summary>
    public void Set(object who, bool on, string? file = null, bool fourK = false) {
        TaskCompletionSource? opened = null;
        CancellationTokenSource? broken = null;
        bool changed;
        lock (gate) {
            bool before = playing.Count > 0;
            string was = playing.GetValueOrDefault(who, "");
            if (on) playing[who] = file ?? ""; else playing.Remove(who);
            bool now = playing.Count > 0;
            changed = before != now || on && was != (file ?? "");
            if (on && fourK ? heavy.Add(who) : heavy.Remove(who)) changed = true;
            if (before != now) {
                if (now) { broken = quiet; free = new(TaskCreationOptions.RunContinuationsAsynchronously); }
                else { quiet = new(); opened = free; free = null; }
            }
        }
        if (changed) DriveWaits.SetPlayingPaths(Files);
        opened?.TrySetResult();
        // (Cancelled on a worker: ending FFmpeg is not the screen's work.)
        if (broken != null) { _ = Task.Run(broken.Cancel); Began?.Invoke(); }
        if (changed) Changed?.Invoke();
    }

    /// <summary>A large view says whether it has a moving file open, playing or paused (false when it closes). Any thread; never
    /// waits. <see cref="Changed"/> is raised when whether any has one changes.</summary>
    public void SetOpen(object who, bool on) {
        bool changed;
        lock (gate) {
            bool before = open.Count > 0;
            if (on) open.Add(who); else open.Remove(who);
            changed = before != open.Count > 0;
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Done when nothing plays.</summary>
    public Task WhenFree() { lock (gate) return free?.Task ?? Task.CompletedTask; }

    /// <summary>Cancelled the moment something starts to play. Null: something plays already.</summary>
    public CancellationToken? Quiet { get { lock (gate) return playing.Count > 0 ? null : quiet.Token; } }
}

public enum ClipAnswer { Made, NoOriginal, Failed, Stopped }

// The few seconds that move in a tile: made behind for a new cover, and made again when their length is changed.
public sealed partial class Catalog {
    /// <summary>Told by the large views whether they play.</summary>
    public PlayGate Playing { get; } = new();

    // What is still to be made: the cover and the seconds asked for last. Kept in a small file too, so what was waiting
    // when the program was closed is made the next time. (A part the person chose may be any length, a part of a second
    // too.)
    readonly Lock wantsGate = new();
    readonly Dictionary<long, (double Seconds, long Number)> wants = new();
    long wantNumber;
    string WantsFile => Path.Combine(paths.Root, "clips-waiting.txt");

    /// <summary>Can the length of this cover's moving part be changed? (One that came from the old app with something drawn on
    /// it, or hidden, has none: the video under it has not, and would show what was covered.)</summary>
    public bool CanChangeClip(CoverRecord cover) => canWrite && clips != null && cover.SceneMs != null && !cover.IsOutside && cover.Drawings.IsEmpty;

    /// <summary>Can a thumbnail's few seconds be made here at all (FFmpeg found, the records not only read)?</summary>
    public bool CanMakeClips => canWrite && clips != null;

    /// <summary>
    /// About how many bytes one dot of the picture takes for one second, in the few seconds made so far (the size the band
    /// that chooses a part guesses, marked as a guess). Read once a run, behind, from the newest 200 of them (their files'
    /// sizes only); null until then, and when there are none.
    /// </summary>
    public double? ClipBytesEach => clipBytes is { IsCompletedSuccessfully: true } done ? done.Result : null;
    Task<double?>? clipBytes;

    public Task<double?> AskClipBytes() {
        if (clipBytes != null) return clipBytes;
        var now = model;
        return clipBytes = Task.Run(() => {
            double bytes = 0, dots = 0;
            foreach (var cover in now.Covers.Where(c => c.HasClip && c.ClipMs > 0 && c.TrashedUtc == 0).OrderByDescending(c => c.Id).Take(200)) {
                if (closed) break;
                if (now.Item(cover.ItemId) is not { Width: > 0, Height: > 0 } item || ClipPlanOf(cover, item.Width, item.Height) is not { } plan) continue;
                long length;
                try {
                    var file = new FileInfo(paths.ClipFile(cover.Id, cover.Revision));
                    if (!file.Exists) continue;
                    length = file.Length;
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { continue; }
                var (w, h) = plan.ClipSize;
                bytes += length;
                dots += (double)w * h * cover.ClipMs / 1000.0;
            }
            return dots > 0 ? bytes / dots : (double?)null;
        });
    }

    /// <summary>The seconds this cover moves for (or will, when it is being made), as whole seconds of [Moving length…].</summary>
    public int ClipSecondsOf(CoverRecord cover) {
        lock (wantsGate) if (wants.TryGetValue(cover.Id, out var want)) return AppSettings.ClipSeconds.Clamp((int)Math.Round(want.Seconds));
        int usual = AppState.Settings.Get(AppSettings.ClipSeconds);
        return cover.ClipMs <= 0 ? usual : AppSettings.ClipSeconds.Clamp((int)Math.Round(cover.ClipMs / 1000.0));
    }

    /// <summary>
    /// The part this cover moves in (or will, when it is being made), in milliseconds of the video: from where it starts
    /// (its scene, or the start the person chose: <see cref="CoverRecord.ClipFromMs"/>) for as long as it is: what was
    /// asked for last while it is being made, else as long as the one there is (a chosen part has no longest). One that is
    /// not there yet and not waiting either (its making failed) is as long as the settings say.
    /// </summary>
    public (double FromMs, double Seconds) ClipPartOf(CoverRecord cover) {
        double seconds;
        lock (wantsGate) seconds = wants.TryGetValue(cover.Id, out var want) ? want.Seconds : -1;
        if (seconds < 0) seconds = cover.ClipMs > 0 ? cover.ClipMs / 1000.0 : ClipSecondsOf(cover);
        return (cover.ClipFromMs ?? cover.SceneMs ?? 0, seconds);
    }

    // A chosen part is never shorter than this (two handles are at least a scene apart on the strip; this only keeps a part from
    // being nothing).
    const double ShortestPart = 0.05;

    /// <summary>It moves for this long already, and nothing else was asked for.</summary>
    public bool ClipIs(CoverRecord cover, int seconds) {
        lock (wantsGate) if (wants.ContainsKey(cover.Id)) return false;
        return cover.HasClip && ClipSecondsOf(cover) == seconds;
    }

    // A changed cover keeps its own length, unless that was short only because the video ended there. (One whose part was chosen
    // keeps that part as it is: its end was put where the person wanted it, at the video's end too.)
    double ClipSecondsFor(CoverRecord existing) {
        if (existing.ClipFromMs != null) {
            lock (wantsGate) if (wants.TryGetValue(existing.Id, out var want)) return want.Seconds;
            if (existing.ClipMs > 0) return existing.ClipMs / 1000.0;
        }
        int own = ClipSecondsOf(existing);
        long whole = model.Item(existing.ItemId)?.DurationMs ?? 0;
        bool ended = existing.ClipMs > 0 && whole > 0 && existing.SceneMs is { } at && at + existing.ClipMs >= whole - 100;
        return ended ? Math.Max(own, AppState.Settings.Get(AppSettings.ClipSeconds)) : own;
    }

    /// <summary>Makes the moving part of a cover again from the original, with everything as it was but the length (from where it
    /// starts: a part the person chose keeps its start). The tile goes on moving the old way until the new one is there.</summary>
    public Task<ClipAnswer> ChangeClipLength(long coverId, int seconds) {
        var cover = model.Cover(coverId);
        return cover == null || !CanChangeClip(cover) ? Task.FromResult(ClipAnswer.Failed) : QueueClip(cover, seconds, null);
    }

    Task<ClipAnswer> QueueClip(CoverRecord cover, double seconds, EditGuard.Hold? hold, bool kept = false) {
        // (1 to 10 whole seconds from the scene; a part the person chose is as long as it is.)
        seconds = cover.ClipFromMs == null ? AppSettings.ClipSeconds.Clamp((int)Math.Round(seconds)) : Math.Max(ShortestPart, seconds);
        long number;
        lock (wantsGate) wants[cover.Id] = (seconds, number = ++wantNumber);
        string name = OriginalOf(cover) is { } known ? PathText.NameOf(known) : "";
        var job = Jobs.Start(JobKind2.Make, CoverTexts.ClipJob.Format(name), doing: FolderTexts.DoingClip.Now);
        return Task.Run(async () => {
            var answer = ClipAnswer.Failed;
            try {
                WriteWants();
                (answer, string problem) = await MakeClip(cover.Id, seconds, number, hold, job, kept).ConfigureAwait(false);
                if (answer == ClipAnswer.Made) job.Done();
                else if (answer == ClipAnswer.Stopped) job.Cancelled();
                else job.Failed(answer == ClipAnswer.NoOriginal ? CoverTexts.ClipNoOriginal.Now : problem);
            } catch (OperationCanceledException) { answer = ClipAnswer.Stopped; job.Cancelled(); }
            catch (Exception problem) { ErrorLog.Quiet(problem); job.Failed(problem.Message); }
            finally {
                hold?.Dispose();
                // (The program being closed, or finishing with its windows closed, leaves it on the list.)
                if (answer == ClipAnswer.Made || !closed && !quiet && !leaving) {
                    bool mine;
                    lock (wantsGate) mine = wants.TryGetValue(cover.Id, out var now) && now.Number == number && wants.Remove(cover.Id);
                    if (mine) WriteWants();
                }
            }
            return answer;
        });
    }

    // (Null while it is in the Recycle Bin: a file at its place now is another one.)
    string? OriginalOf(CoverRecord cover) => model.Item(cover.ItemId) is { RecycledUtc: 0 } item ? model.Volumes.FullPath(item.Place) : null;

    bool Wanted(long coverId, long number) { lock (wantsGate) return wants.TryGetValue(coverId, out var now) && now.Number == number; }

    async Task<(ClipAnswer, string)> MakeClip(long coverId, double seconds, long number, EditGuard.Hold? hold, JobRegistry.Handle job, bool kept = false) {
        EditGuard.Hold? own = null;
        // Nothing is held while it waits: the original may be moved or renamed meanwhile.
        hold?.Dispose();
        var entry = Line.Add(job, asked: false, Jobs.Find(job.Id)?.Title ?? "", () => model.Cover(coverId) is { } c ? OriginalOf(c) : null,
            () => model.Cover(coverId) is not { } c || model.Item(c.ItemId) is not { } item || item.Place.VolumeId == StoredPath.NoVolume || model.Volumes.IsPluggedIn(item.Place.VolumeId), kept: kept);
        try {
            while (true) {
                // One at a time, behind what the person asked for; while a video plays it rests, as the settings say (MakeLine).
                using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                if (closed || !Wanted(coverId, number) || clips is not { } maker) return (ClipAnswer.Stopped, "");
                // Everything is read anew: the cover may have been changed, the original moved.
                var cover = model.Cover(coverId);
                if (cover is not { SceneMs: { } scene }) return (ClipAnswer.Stopped, "");
                var item = model.Item(cover.ItemId);
                string? source = OriginalOf(cover);
                if (item == null || source == null) return (ClipAnswer.NoOriginal, "");
                own?.Dispose();
                own = Guard.Take(source, coverId, "cover", allowsCoverBin: true);
                // A sleeping drive is woken in its own line; the making itself is not done there, or every other
                // reading of that drive would wait until it is over.
                if (!await Disk.Run(source, WorkRank.Behind, () => { SlowDiskSim.Touch(source); return File.Exists(source); }, job.Stop).ConfigureAwait(false))
                    return (ClipAnswer.NoOriginal, "");
                int width = item.Width, height = item.Height;
                if (width <= 0 || height <= 0) {
                    if (CoverRender.SizeOf(source, FfmpegPath, FfprobePath) is not { } size) return (ClipAnswer.Failed, "");
                    (width, height) = size;
                }
                if (ClipPlanOf(cover, width, height) is not { } plan) return (ClipAnswer.Failed, "the original has another size now");
                string made = Path.Combine(paths.WorkDir, "clip-" + Guid.NewGuid().ToString("N")[..10] + ".mp4");
                try {
                    ClipResult result;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    using (var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again)) {
                        try {
                            // From the start the person chose, else from the scene.
                            using (turn.Tools()) result = maker.Make(new ClipRequest { Source = source, StartMs = cover.ClipFromMs ?? scene, Seconds = seconds, Plan = plan, Adjust = cover.Adjust, Spots = cover.Spots, Target = made, Behind = true }, either.Token);
                        } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { own.Dispose(); continue; }
                    }
                    LastClipForChecks = (result, clock.Elapsed.TotalMilliseconds);
                    if (!result.Made) {
                        if (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { own.Dispose(); continue; }
                        return (ClipAnswer.Failed, result.Problem);
                    }
                    // Changed meanwhile: whoever changed it has asked for its own.
                    if (!Wanted(coverId, number) || model.Cover(coverId) is not { } now || now.Revision != cover.Revision) return (ClipAnswer.Stopped, "");
                    string target = paths.ClipFile(coverId, cover.Revision);
                    if (!await PutClip(made, target).ConfigureAwait(false)) return (ClipAnswer.Failed, "the file is in use");
                    if (!await library.SetClip(coverId, cover.Revision, true, result.LengthMs).ConfigureAwait(false)) {
                        DeleteQuietly(target);   // the cover was changed or deleted meanwhile
                        return (ClipAnswer.Stopped, "");
                    }
                    Swap(m => m.Cover(coverId) is { } c && c.Revision == cover.Revision ? m.WithCover(c with { HasClip = true, ClipMs = result.LengthMs }) : m);
                    return (ClipAnswer.Made, "");
                } finally { DeleteQuietly(made); }
            }
        } finally {
            Line.Leave(entry);
            own?.Dispose();
        }
    }

    // The cut a cover's few seconds are made with: the still picture's own, at the very size the cover has. Null when the picture
    // is of quite another size: the original is another file now.
    static CoverPlan? ClipPlanOf(CoverRecord cover, int width, int height) {
        var plan = CoverPlan.From(width, height, cover.Crop, cover.Rotation);
        if (Math.Abs(plan.Width - cover.Width) > 4 || Math.Abs(plan.Height - cover.Height) > 4) return null;
        return (plan with { Width = cover.Width, Height = cover.Height }).Inside();
    }

    string OddEdgeFile => Path.Combine(paths.Root, "clips-odd-edge.txt");

    /// <summary>
    /// : FFmpeg read every color wrong where the cut's left edge was odd and the video had more than 8 bits, or its colors
    /// in pairs (<see cref="FilterText.CutsOddEdge"/>). The few seconds made before that was put right, from such a cut,
    /// are looked at once: the video's layout is asked (on its drive's line, behind), and the ones that were hurt are made
    /// again one after another the way a new length is (<see cref="QueueClip"/>: never while a video plays, the old ones
    /// moving until the new ones are there, the still picture as it is). A file keeps since when the cut is right (what
    /// was made after that is) and which covers were looked at; an original that is not plugged in, and one whose making
    /// failed or was stopped, is looked at at a later start, and when none is left the file says "done".
    /// </summary>
    internal void RemakeOddEdgeClips() {
        if (!canWrite || closed || clips is not { } maker) return;
        _ = Task.Run(async () => {
            try { await RemakeOddEdgeClips(maker).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
        });
    }

    async Task RemakeOddEdgeClips(ClipMaker maker) {
        long since = 0;
        var looked = new HashSet<long>();
        try {
            if (File.Exists(OddEdgeFile)) {
                string[] lines = File.ReadAllLines(OddEdgeFile);
                if (lines.Contains("done")) return;
                if (lines.Length > 0) long.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out since);
                foreach (string line in lines.Skip(1)) if (long.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out long id)) looked.Add(id);
            }
            if (since <= 0) {
                since = DateTime.UtcNow.Ticks;
                File.WriteAllLines(OddEdgeFile, [since.ToString(CultureInfo.InvariantCulture)]);
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return; }
        void Looked(string what) {
            try { File.AppendAllLines(OddEdgeFile, [what]); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
        // Which ones: by what is known in memory and the time of each file, nothing read from the originals yet.
        var waiting = new List<long>();
        foreach (var cover in model.Covers) {
            if (closed) return;
            if (!cover.HasClip || looked.Contains(cover.Id) || !CanChangeClip(cover)) continue;
            if (model.Item(cover.ItemId) is not { RecycledUtc: 0, Width: > 0, Height: > 0 } item) continue;
            if (ClipPlanOf(cover, item.Width, item.Height) is not { } plan || !FilterText.CutsOddEdge(plan, plan.ClipSize.Width, plan.ClipSize.Height)) continue;
            lock (wantsGate) if (wants.ContainsKey(cover.Id)) continue;
            try {
                var file = new FileInfo(paths.ClipFile(cover.Id, cover.Revision));
                if (!file.Exists || file.LastWriteTimeUtc.Ticks >= since) continue;
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { continue; }
            waiting.Add(cover.Id);
        }
        bool left = false;
        foreach (long id in waiting) {
            if (closed) return;
            // Changed meanwhile: whoever changed it has had a new one made.
            if (model.Cover(id) is not { HasClip: true } cover || model.Item(cover.ItemId) is not { } item) { Looked(id.ToString(CultureInfo.InvariantCulture)); continue; }
            if (item.Place.VolumeId != StoredPath.NoVolume && !model.Volumes.IsPluggedIn(item.Place.VolumeId) || OriginalOf(cover) is not { } source) { left = true; continue; }
            bool? hurt = false;
            // A moving WebP is handed to FFmpeg as RGB: nothing was moved there.
            if (!source.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) {
                await Playing.WhenFree().ConfigureAwait(false);
                hurt = await Disk.Run(source, WorkRank.Behind, () => File.Exists(source) ? maker.OddEdgeHurt(source, CancellationToken.None) : null).ConfigureAwait(false);
            }
            if (hurt == null) { left = true; continue; }
            if (hurt == true) {
                var answer = await QueueClip(cover, ClipPartOf(cover).Seconds, null).ConfigureAwait(false);
                if (closed) return;
                // Not made (the original away or in use, FFmpeg failing, [Stop] on the list): looked at again at the next start, not
                // again in this run. (One changed meanwhile has a new file by then, and is passed over by its time.)
                if (answer != ClipAnswer.Made) { left = true; continue; }
            }
            Looked(id.ToString(CultureInfo.InvariantCulture));
        }
        if (!left && !closed) Looked("done");
    }

    // The new file takes the old one's place. A tile that is moving may have the old one open: it is let go first.
    async Task<bool> PutClip(string made, string target) {
        for (int tries = 0; ; tries++) {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(made, target, true);
                return true;
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                if (tries >= 20 || closed) { ErrorLog.Quiet(problem); return false; }
                TilePlayer.Stop();
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }

    // (Written whole to a file beside it, which then takes its name: a sudden end leaves the old list or the new one, never half of one.)
    void WriteWants() {
        if (!canWrite) return;
        lock (wantsGate) {
            string temp = WantsFile + ".new";
            try {
                if (wants.Count == 0) { File.Delete(WantsFile); return; }
                File.WriteAllLines(temp, wants.Select(w => w.Key.ToString(CultureInfo.InvariantCulture) + " " + w.Value.Seconds.ToString("0.###", CultureInfo.InvariantCulture)));
                File.Move(temp, WantsFile, overwrite: true);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                ErrorLog.Quiet(problem);
                try { File.Delete(temp); } catch (Exception gone) when (gone is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    // What was waiting when the program was closed: read before anything else is put on the list.
    void ReadWants() {
        try {
            if (!canWrite || !File.Exists(WantsFile)) return;
            foreach (string line in File.ReadAllLines(WantsFile)) {
                var parts = line.Split(' ');
                if (parts.Length != 2 || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out long id) ||
                    !double.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds) || model.Cover(id) is not { } cover) continue;
                // (A part the person chose is as long as it was asked for; one from the scene is 1 to 10 whole seconds.)
                seconds = cover.ClipFromMs == null ? AppSettings.ClipSeconds.Clamp((int)Math.Round(seconds)) : Math.Max(ShortestPart, seconds);
                lock (wantsGate) if (wants.TryAdd(id, (seconds, ++wantNumber))) waitingFromBefore.Add(id);
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    readonly List<long> waitingFromBefore = new();

    // ... and made once the drives have answered. An original that is not plugged in is left on the list.
    internal void ResumeClips() {
        if (clips == null || closed) return;
        List<(long Id, double Seconds)> left;
        lock (wantsGate) {
            left = waitingFromBefore.Where(wants.ContainsKey).Select(id => (id, wants[id].Seconds)).ToList();
            waitingFromBefore.Clear();
        }
        foreach (var (id, seconds) in left) {
            if (model.Cover(id) is not { } cover || model.Item(cover.ItemId) is not { } item) continue;
            if (item.Place.VolumeId == StoredPath.NoVolume || model.Volumes.IsPluggedIn(item.Place.VolumeId)) _ = QueueClip(cover, seconds, null, kept: true);
        }
    }
}
