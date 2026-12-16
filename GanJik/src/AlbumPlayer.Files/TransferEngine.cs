using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Files;

/// <summary>
/// Every move and copy between folders goes through here, one batch at a time: two batches on the same hard drive
/// at once would only make both slow. Batches can be paused, cancelled and put in another order while they wait.
///
/// Every step that matters is written to the journal in library.sqlite before the next one starts, so wherever
/// the program stops it can carry on next time:
///   inside one drive:   queued → about to be put in place → (rename) → records fixed
///   to another drive:   queued → copying → copy flushed to the disk → about to be put in place → (rename)
///                       → records fixed → (the original is deleted, only if it is still the file that was copied) → done
/// "Records fixed" is one transaction with the change of the records themselves: the file is never at its new
/// place while its covers point at the old one with nothing written down about it. Until "records fixed" is on
/// the disk the original is never touched.
///
/// Nothing here runs on the screen thread: the screen adds to the queue and reads snapshots.
/// </summary>
public sealed partial class TransferEngine : IDisposable {
    readonly LibraryStore library;
    readonly IFileWorkHost host;
    readonly EditGuard guard;
    readonly JobRegistry? registry;
    readonly FileWorkOptions options;
    readonly Lock gate = new();
    readonly List<Batch> batches = new();
    readonly AutoResetEvent wake = new(false);
    readonly FileCopier copier = new();
    readonly DriveCooler cooler = new();
    readonly Queue<Action> asked = new();
    readonly SemaphoreSlim atOnce = new(1, 1);
    readonly List<QueuedFile> attention = new();
    Thread? worker;
    volatile bool closing, working;

    public TransferEngine(LibraryStore library, IFileWorkHost host, EditGuard guard, JobRegistry? registry = null, FileWorkOptions? options = null) {
        this.library = library;
        this.host = host;
        this.guard = guard;
        this.registry = registry;
        this.options = options ?? new FileWorkOptions();
        copier.TrustIds = this.options.TrustIds;
    }

    /// <summary>Raised on whatever thread, whenever the list or a batch's state changed. The screen posts itself
    /// one update per frame from it (and ticks by itself while something is running, for the progress).</summary>
    public event Action? Changed;

    public IReadOnlyList<Batch> Batches { get { lock (gate) return batches.OrderBy(b => b.Rank).ThenBy(b => b.Id).ToList(); } }
    /// <summary>Something is waiting, running, or being looked at after a restart.</summary>
    public bool Busy { get { lock (gate) return working || asked.Count > 0 || batches.Any(b => b.State is BatchState.Waiting or BatchState.Running); } }
    public bool Running { get { lock (gate) return batches.Any(b => b.State == BatchState.Running); } }

    static T Wait<T>(Task<T> task) => task.GetAwaiter().GetResult();
    static void Wait(Task task) => task.GetAwaiter().GetResult();

    void RaiseChanged() {
        try { Changed?.Invoke(); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    void Checkpoint(string point, long jobId) => options.Checkpoint?.Invoke(point, jobId);

    // ----- putting work into the queue -----

    /// <summary>
    /// Puts files into the queue as one batch. Each file's size, time and number are noted now, so a batch carried
    /// over a restart sends a file only if it is still the one that was queued. What can't be taken into the batch
    /// at all comes back as sentences.
    /// </summary>
    public Task<EnqueueResult> Enqueue(TransferRequest asked) => Task.Run(async () => {
        var rejected = new List<string>();
        if (closing) return new EnqueueResult(null, rejected);
        var request = Real(asked);
        var jobs = new List<JobRecord>();
        var answers = request.Answers == null ? null : new Dictionary<string, SameNameAnswer>(request.Answers, StringComparer.OrdinalIgnoreCase);
        var roots = new List<(string From, string To)>(request.Roots);
        var empties = new List<(string From, string To)>(request.EmptyDirs);
        // For an undo: what each job puts back, and what could not be taken into the batch (it is not lost for that).
        var backs = new List<(string From, string To)>();
        var left = new List<(string From, string To)>();
        foreach (var item in request.Items) {
            string name = PathText.NameOf(item.From);
            void Reject(string why) {
                rejected.Add(why);
                if (item.Back is { } pair && !NotThereAnyMore(pair.To)) left.Add(pair);
            }
            try {
                if (FileIdentity.Of(item.From) is not { } stamp) { Reject(name + " — " + FileTexts.NotThere.Now); continue; }
                if (item.Back is { } returning && request.UndoOf is { } undoing &&
                    undoing.Expected.TryGetValue(returning.From, out var expected) &&
                    (expected.IsFolder ? !stamp.IsFolder || expected.VolumeSerial != stamp.VolumeSerial || expected.FileId != stamp.FileId :
                    !stamp.Matches(expected))) { Reject(name + " — " + FileTexts.DifferentFile.Now); continue; }
                var source = await host.StoreFor(item.From).ConfigureAwait(false);
                var target = await host.StoreFor(item.TargetFolder).ConfigureAwait(false);
                if (source == null || target == null) { Reject(name + " — " + FileTexts.DriveNotConnected.Now); continue; }
                JobRecord Job(string from, StoredPath place, StoredPath folder, FileStamp facts, bool makeFolder, bool wholeFolder) {
                    bool trusted = options.TrustIds(from);
                    var answer = item.Decided != null ? new SameNameAnswer(item.Decided.Value, item.SeenSize, item.SeenModifiedFt) { SeenFileId = item.SeenFileId }
                        : answers != null && answers.TryGetValue(from, out var given) ? given : null;
                    return new JobRecord {
                        Kind = request.Copy ? JobKind.Copy : JobKind.Move, State = JobState.Waiting, Source = place, Target = folder,
                        TotalBytes = facts.IsFolder ? 0 : facts.Size, SourceSize = facts.Size, SourceModifiedFt = facts.ModifiedFt,
                        SourceFileId = trusted ? facts.FileId : 0, SourceSerial = trusted ? facts.VolumeSerial : 0,
                        Options = new JobOptions {
                            Decided = answer?.Choice, SeenSize = answer?.SeenSize ?? -1, SeenModifiedFt = answer?.SeenModifiedFt ?? 0,
                            SeenFileId = answer?.SeenFileId ?? 0, RestoreName = item.RestoreName,
                            Undo = request.Undo, Verify = request.Verify, MakeFolder = makeFolder, WholeFolder = wholeFolder, Title = request.Title,
                            Cropped = request.Cropped, Trimmed = request.Trimmed,
                        }.ToText(),
                    };
                }
                if (!stamp.IsFolder) { jobs.Add(Job(item.From, source.Value, target.Value, stamp, item.MakeFolder, false)); backs.Add(item.Back ?? default); continue; }

                // A folder. Inside its own drive, to a place where no folder has its name, it moves in one step;
                // any other folder is walked, and each file inside goes like any file into the same folder under the target.
                string from = PathText.TrimEnd(item.From), to = PathText.Join(PathText.TrimEnd(item.TargetFolder), name);
                if (PathText.IsRoot(from)) { Reject(from + " — " + FileTexts.WholeDrive.Now); continue; }
                if (PathText.IsUnder(PathText.TrimEnd(item.TargetFolder), from)) { Reject(name + " — " + FileTexts.IntoItself.Now); continue; }
                if (SamePlace(PathText.Parent(from), item.TargetFolder)) continue;   // already there
                if (File.Exists(to)) { Reject(name + " — " + FileTexts.FileWithThatName.Now); continue; }
                if (host.DataRoot is { Length: > 0 } own && PathText.IsUnder(own, from)) { Reject(name + " — " + FileTexts.OwnRecordsFolder.Now); continue; }
                // A link to a folder somewhere else is never opened up: the files behind it belong to that other folder.
                if (new DirectoryInfo(from).LinkTarget != null) { Reject(name + " — " + FileTexts.LinkedFolder.Now); continue; }
                bool sameDrive = !options.AlwaysCopyAcross && !source.Value.IsNetwork && source.Value.VolumeId == target.Value.VolumeId;
                if (!request.Copy && sameDrive && !Directory.Exists(to)) {
                    if (guard.HoldsUnder(from)) { Reject(name + " — " + FileTexts.CoverBeingMadeInFolder.Now); continue; }
                    jobs.Add(Job(from, source.Value, target.Value, stamp, false, true));
                    backs.Add(item.Back ?? default);
                    continue;
                }
                roots.Add((from, to));
                var toPlace = target.Value.Child(name);
                void Walk(DirectoryInfo folder, string twin, StoredPath place, StoredPath twinPlace) {
                    bool any = false;
                    foreach (var file in folder.GetFiles()) {
                        any = true;
                        if (FileIdentity.Of(file.FullName) is not { } facts) continue;
                        jobs.Add(Job(file.FullName, place.Child(file.Name), twinPlace, facts, true, false));
                        backs.Add((PathText.Join(twin, file.Name), file.FullName));
                    }
                    foreach (var inner in folder.GetDirectories()) {
                        any = true;
                        // Not followed: what is behind a link is not part of this folder. (A OneDrive folder
                        // carries a similar mark but is a real folder, and has no link target.)
                        if (inner.LinkTarget != null) { rejected.Add(inner.FullName + " — " + FileTexts.LinkedFolder.Now); continue; }
                        Walk(inner, Path.Combine(twin, inner.Name), place.Child(inner.Name), twinPlace.Child(inner.Name));
                    }
                    if (!any) empties.Add((folder.FullName, twin));
                }
                Walk(new DirectoryInfo(from), to, source.Value, toPlace);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) {
                Reject(name + " — " + problem.Message);
            }
        }
        if (jobs.Count == 0) {
            // Nothing but folders with nothing in them: they are made at the new place right away. (A move of
            // nothing but empty folders has no file to list, but it can be undone all the same.)
            if (empties.Count > 0) await OnWorker(() => {
                var made = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                FinishFolders(roots, empties, [], request.Copy, whole: true, made, request.OnlyThese);
                if (!request.Copy && !request.Undo && (made.Count > 0 || empties.Count > 0)) PushUndo(new UndoEntry([], false) { Roots = roots, Empties = empties, Created = made });
                return true;
            }).ConfigureAwait(false);
            var rest = left.Count > 0 && request.UndoOf is { } whole ? PushRest(whole with { Pairs = left, Empties = [] }, nothingDone: true) : UndoRest.None;
            return new EnqueueResult(null, rejected) { Rest = rest };
        }
        var added = await library.AddJobs(jobs).ConfigureAwait(false);
        var files = added.Select(job => new QueuedFile(job, new JobStepRecord { JobId = job.Id, Seq = 1, Step = JobStep.Queued })).ToList();
        var batch = new Batch(added[0].BatchId, files, request.Copy, files[0].Options, added[0].QueueRank, loaded: false);
        batch.Roots.AddRange(roots);
        batch.EmptyDirs.AddRange(empties);
        batch.OnlyThese = request.OnlyThese;
        if (request.Undo) {
            batch.UndoOf = request.UndoOf;
            batch.LeftBehind = left;
            var byJob = new Dictionary<long, (string From, string To)>();
            for (int i = 0; i < added.Count && i < backs.Count; i++) if (backs[i].To != null) byJob[added[i].Id] = backs[i];
            batch.Backs = byJob;
        }
        // In the register before the queue's thread can see the batch: a small batch may be over at once.
        batch.Handle = registry?.Start(JobKind2.Transfer, batch.Title);
        lock (gate) {
            // Closing meanwhile: the jobs are in the journal and come back, paused, at the next start.
            if (closing) { batch.Handle?.Cancelled(); return new EnqueueResult(null, rejected); }
            batches.Add(batch);
            StartWorker();
        }
        wake.Set();
        RaiseChanged();
        return new EnqueueResult(batch, rejected);
    });

    /// <summary>
    /// The files of a request that would meet a file of the same name where they go (also files inside folders that
    /// are sent file by file), found before anything is queued, so the person is asked once, up front. Only looks.
    /// </summary>
    public Task<IReadOnlyList<SameName>> SameNames(TransferRequest asked) => Task.Run(() => {
        var request = Real(asked);
        var found = new List<SameName>();
        void Look(string from, string folder) {
            if (SamePlace(PathText.Parent(from), folder)) return;
            string to = Path.Combine(folder, PathText.NameOf(from));
            if (FileIdentity.Of(to) is { IsFolder: false } there) found.Add(new SameName(from, to, there.Size, there.ModifiedFt) { SeenFileId = there.FileId });
        }
        foreach (var item in request.Items) {
            try {
                if (FileIdentity.Of(item.From) is not { } stamp) continue;
                if (!stamp.IsFolder) { Look(item.From, PathText.TrimEnd(item.TargetFolder)); continue; }
                string from = PathText.TrimEnd(item.From), to = PathText.Join(PathText.TrimEnd(item.TargetFolder), PathText.NameOf(item.From));
                // Nothing can have the same name inside a folder that is not there yet.
                void Walk(DirectoryInfo folder, string twin) {
                    if (!Directory.Exists(twin)) return;
                    foreach (var file in folder.GetFiles()) Look(file.FullName, twin);
                    foreach (var inner in folder.GetDirectories()) if (inner.LinkTarget == null) Walk(inner, Path.Combine(twin, inner.Name));
                }
                Walk(new DirectoryInfo(from), to);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { ErrorLog.Quiet(problem); }
        }
        return (IReadOnlyList<SameName>)found;
    });

    // The request with every path as it really is: a drive letter that only stands for a folder or a share is
    // taken away, so the same file reached through two letters is one path here.
    TransferRequest Real(TransferRequest request) {
        lock (samePlaces) samePlaces.Clear();
        var items = new List<TransferItem>(request.Items.Count);
        bool changed = false;
        foreach (var item in request.Items) {
            string from = options.RealPath(item.From), to = options.RealPath(item.TargetFolder);
            if (!ReferenceEquals(from, item.From) || !ReferenceEquals(to, item.TargetFolder)) changed = true;
            items.Add(changed ? item with { From = from, TargetFolder = to } : item);
        }
        if (!changed) return request;
        Dictionary<string, SameNameAnswer>? answers = null;
        if (request.Answers != null) {
            answers = new Dictionary<string, SameNameAnswer>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, answer) in request.Answers) answers[options.RealPath(path)] = answer;
        }
        return request with { Items = items, Answers = answers };
    }

    readonly Dictionary<string, bool> samePlaces = new(StringComparer.OrdinalIgnoreCase);

    // Are these the same folder? By their paths; and, when they are on different drive letters, by asking both
    // folders who they are (a share of this computer opened by its network name is the folder itself). Inside one
    // letter two different paths are two folders: a link is never followed.
    bool SamePlace(string? a, string? b) {
        if (a == null || b == null) return false;
        if (PathText.Same(a, b)) return true;
        string? rootA, rootB;
        try { rootA = Path.GetPathRoot(a); rootB = Path.GetPathRoot(b); } catch (ArgumentException) { return false; }
        if (string.Equals(rootA, rootB, StringComparison.OrdinalIgnoreCase)) return false;
        string key = PathText.TrimEnd(a) + "|" + PathText.TrimEnd(b);
        lock (samePlaces) if (samePlaces.TryGetValue(key, out bool known)) return known;
        bool same;
        // (An answer that could not be had is not remembered: asked again the next time.)
        try { same = options.SamePlace(a, b); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return false; }
        lock (samePlaces) { if (samePlaces.Count > 500) samePlaces.Clear(); samePlaces[key] = same; }
        return same;
    }

    // Makes a folder with every folder above it that is missing, and notes which ones were made.
    static void MakeFolders(string folder, HashSet<string>? made) {
        var missing = new List<string>();
        for (string? at = PathText.TrimEnd(folder); at != null && !Directory.Exists(at); at = PathText.Parent(at)) missing.Add(at);
        if (missing.Count == 0) return;
        Directory.CreateDirectory(folder);
        if (made != null) lock (made) foreach (string one in missing) made.Add(one);
    }

    void StartWorker() {
        if (worker != null) return;
        worker = new Thread(Work) { IsBackground = true, Name = "GanJik file queue" };
        BehindThreads.Add(worker);
        worker.Start();
    }

    // Runs something on the queue's own thread, between batches (looking at what an earlier run left, renaming,
    // recycling): file work never runs in two places at once.
    Task<T> OnWorker<T>(Func<T> work) {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) {
            if (closing) { done.TrySetCanceled(); return done.Task; }
            asked.Enqueue(() => {
                try { done.TrySetResult(work()); } catch (Exception problem) { done.TrySetException(problem); }
            });
            StartWorker();
        }
        wake.Set();
        return done.Task;
    }

    // Renaming and recycling are done at once, on a thread of their own, one at a time: a long batch does not keep
    // them waiting. They and the queue never work on the same file together (whichever comes second finds the file
    // in use or gone, and says so).
    Task<T> AtOnce<T>(Func<T> work) => Task.Run(async () => {
        await atOnce.WaitAsync().ConfigureAwait(false);
        try {
            if (closing) throw new OperationCanceledException();
            return work();
        } finally { atOnce.Release(); }
    });

    void RunAsked() {
        while (true) {
            Action? one;
            lock (gate) one = asked.Count > 0 ? asked.Dequeue() : null;
            if (one == null) return;
            try { one(); } catch (Exception problem) { ErrorLog.Serious("File work", problem); }
        }
    }

    /// <summary>Files the program could not make sure about (after a restart it could not tell whether a file at the
    /// new place is the copy it made). Nothing was deleted; the person is asked to look. They stay here, also over
    /// restarts, until dismissed.</summary>
    public IReadOnlyList<QueuedFile> NeedsPerson { get { lock (gate) return attention.ToList(); } }

    /// <summary>The person has looked: the note goes. Nothing is done to any file.</summary>
    public Task Dismiss(QueuedFile file) {
        lock (gate) attention.Remove(file);
        RaiseChanged();
        return library.StepJob(new JobStepRecord { JobId = file.JobId, Step = JobStep.Failed, Note = "dismissed" }, JobState.Failed, null, durable: false);
    }

    // ----- what the buttons of the queue window do -----

    public void Pause(Batch batch) {
        bool write = false;
        lock (gate) {
            if (batch.State == BatchState.Waiting) { batch.State = BatchState.Paused; batch.Note = null; write = true; }
            else if (batch.State == BatchState.Running) batch.PauseRequested = true;
        }
        if (write) Quietly(library.SetBatchState(batch.Id, JobState.Paused, null, JobState.Waiting, JobState.Running));
        wake.Set();
        RaiseChanged();
    }

    /// <summary>Skips an active drive-cooling rest between files so the next file starts right away.</summary>
    public void SkipCooling(Batch batch) {
        if (!batch.Cooling) return;
        batch.skipCoolRequested = true;
        wake.Set();
        RaiseChanged();
    }

    /// <summary>[Go on]: a paused batch waits its turn again (also one left unfinished by an earlier run).</summary>
    public void Resume(Batch batch) {
        if (closing) return;
        bool write = false;
        lock (gate) {
            if (batch.State == BatchState.Paused) { batch.Note = null; batch.PauseRequested = false; batch.State = BatchState.Waiting; write = true; }
            else if (batch.State == BatchState.Running) batch.PauseRequested = false;
            StartWorker();
        }
        if (write) Quietly(library.SetBatchState(batch.Id, JobState.Waiting, null, JobState.Paused));
        wake.Set();
        RaiseChanged();
    }

    public void Cancel(Batch batch) {
        bool ended = false;
        lock (gate) {
            if (batch.State == BatchState.Running) batch.CancelRequested = true;
            else if (batch.State is BatchState.Waiting or BatchState.Paused) { batch.CancelRequested = true; batch.State = BatchState.Cancelled; ended = true; }
        }
        // What is left of it is ended on the queue's own thread: it may have a half-copied file to take away.
        if (ended) _ = OnWorker(() => { EndCancelled(batch); return true; });
        wake.Set();
        RaiseChanged();
    }

    public void PauseAll() { foreach (var batch in Batches) Pause(batch); }
    public void ResumeAll() { foreach (var batch in Batches) Resume(batch); }

    /// <summary>Batches that have ended leave the list.</summary>
    public void ClearEnded() {
        lock (gate) batches.RemoveAll(b => !b.Active);
        Quietly(library.ForgetEndedJobs());
        RaiseChanged();
    }

    /// <summary>One batch that has ended leaves the list. No file is touched.</summary>
    public void Remove(Batch batch) {
        lock (gate) { if (batch.Active) return; batches.Remove(batch); }
        RaiseChanged();
    }

    /// <summary>by: -1 one place earlier, +1 one place later, 0 to the very front.</summary>
    public void Reorder(Batch batch, int by) {
        var changed = new List<Batch>();
        lock (gate) {
            var order = batches.OrderBy(b => b.Rank).ThenBy(b => b.Id).ToList();
            int at = order.IndexOf(batch);
            if (at < 0) return;
            int to = by == 0 ? 0 : Math.Clamp(at + by, 0, order.Count - 1);
            if (to == at) return;
            order.RemoveAt(at);
            order.Insert(to, batch);
            for (int i = 0; i < order.Count; i++) {
                if (order[i].Rank == i + 1) continue;
                order[i].Rank = i + 1;
                changed.Add(order[i]);
            }
        }
        foreach (var one in changed) Quietly(library.SetBatchRank(one.Id, one.Rank));
        RaiseChanged();
    }

    /// <summary>A batch that has not started may be turned from a move into a copy, or back. Never a photo's cut original:
    /// it is a copy out of the program's work folder, and moved, the cut photo would be that folder's file.</summary>
    public bool CanSwitch(Batch batch) =>
        !batch.Undo && !batch.Started && batch.State is BatchState.Waiting or BatchState.Paused && batch.Files.All(f => !f.Options.WholeFolder && !f.CutsOriginal);

    public Task<bool> Switch(Batch batch) => OnWorker(() => {
        // Written down on the queue's own thread, before that thread can pick the batch up: the journal never says
        // "move" for a batch that was changed to "copy".
        if (closing || !CanSwitch(batch)) return false;
        bool copy = !batch.Copy;
        Wait(library.SetBatchKind(batch.Id, copy ? JobKind.Copy : JobKind.Move));
        foreach (var file in batch.Files) file.Job = file.Job with { Kind = copy ? JobKind.Copy : JobKind.Move };
        batch.Copy = copy;
        RaiseChanged();
        return true;
    });

    static void Quietly(Task task) => task.ContinueWith(t => { if (t.Exception != null) ErrorLog.Quiet(t.Exception.GetBaseException()); },
        TaskContinuationOptions.OnlyOnFaulted);

    /// <summary>
    /// The program is closing: the batch being sent is paused where it is (the half-copied file is kept), nothing
    /// new starts, and everything unfinished is in the journal for the next start. The originals are all still
    /// whole. Returns at once; the task ends when the queue's thread has let go of every file.
    /// </summary>
    public Task Shutdown() {
        closing = true;
        lock (gate) foreach (var batch in batches) if (batch.State == BatchState.Running) batch.PauseRequested = true;
        wake.Set();
        var thread = worker;
        return Task.Run(async () => {
            thread?.Join(60000);
            // A rename or a trip to the Recycle Bin that is under way is finished first.
            if (await atOnce.WaitAsync(60000).ConfigureAwait(false)) atOnce.Release();
        });
    }

    /// <summary>
    /// The program is ending on a problem nothing was ready for (the old app's TransferQueue.StopForCrash). Like
    /// <see cref="Shutdown"/>, but it never waits long and never waits for a lock: the thread that failed may be the
    /// queue's own, or one that still holds a lock. The file being sent stops at its next piece, a file that is being put
    /// in its place is finished first, and nothing new begins; what is unfinished is in the journal, step by step, for
    /// the next start. Returns within five seconds. Nothing else is done here: the less, the surer.
    /// </summary>
    public void StopForCrash() {
        closing = true;   // (the copier asks this at every piece)
        bool held = false;
        try {
            held = gate.TryEnter(500);
            if (held) foreach (var batch in batches) if (batch.State == BatchState.Running) batch.PauseRequested = true;
        } finally { if (held) gate.Exit(); }
        wake.Set();
        long until = Environment.TickCount64 + 5000;
        var thread = worker;
        if (thread != null && !ReferenceEquals(thread, Thread.CurrentThread)) thread.Join(5000);
        // A rename or a trip to the Recycle Bin that is under way is finished first.
        if (atOnce.Wait((int)Math.Max(0, until - Environment.TickCount64))) atOnce.Release();
    }

    public void Dispose() => _ = Shutdown();

    // ----- the worker -----

    void Work() {
        bool awake = false;
        while (true) {
            Action? first = null;
            Batch? batch = null;
            lock (gate) {
                if (asked.Count > 0) first = asked.Dequeue();
                else if (!closing) batch = batches.Where(b => b.State == BatchState.Waiting).OrderBy(b => b.Rank).ThenBy(b => b.Id).FirstOrDefault();
                if (batch != null) { batch.State = BatchState.Running; batch.Started = true; }
                working = first != null || batch != null;
            }
            if (first != null) {
                try { first(); } catch (Exception problem) { ErrorLog.Serious("File work", problem); }
                continue;
            }
            if (batch == null) {
                // The computer may sleep again once nothing is left to send.
                if (awake) { FileIdentity.KeepAwake(false); awake = false; }
                if (closing) return;
                wake.WaitOne();
                continue;
            }
            if (!awake) { FileIdentity.KeepAwake(true); awake = true; }
            RaiseChanged();
            try { RunBatch(batch); }
            catch (Exception problem) {
                // Something nothing was ready for (the records were closed under us): the batch stops as it is.
                // Whatever it had begun is in the journal and is looked at again at the next start.
                ErrorLog.Serious("File queue", problem);
                lock (gate) { batch.Note = problem.Message; batch.PauseRequested = false; batch.State = BatchState.Paused; }
            }
            RaiseChanged();
        }
    }

    static bool DriveMissing(string path) {
        try {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            return !string.IsNullOrEmpty(root) && !Directory.Exists(root);
        } catch (Exception) { return false; }
    }

    enum Flow { Next, Paused, Cancelled }

    void RunBatch(Batch batch) {
        copier.PauseAsked = () => batch.PauseRequested || closing;
        copier.CancelAsked = () => batch.CancelRequested || batch.Handle?.Stop.IsCancellationRequested == true;
        copier.Progress = done => { Interlocked.Exchange(ref batch.FileDone, done); Report(batch, false); if (done > 0) Checkpoint("midcopy", 0); };
        copier.Comparing = done => Interlocked.Exchange(ref batch.CompareDone, done);
        Interlocked.Exchange(ref batch.CompareDone, -1);
        var files = batch.Files;
        while (batch.Next < files.Count) {
            // What was asked of the queue's thread meanwhile (ending a cancelled batch, turning a waiting one into
            // a copy) is done between two files, not only between two batches.
            RunAsked();
            if (copier.CancelAsked()) { batch.CancelRequested = true; break; }
            if (batch.PauseRequested || closing) { SetPaused(batch, null); return; }
            var file = files[batch.Next];
            if (file.Ended) { batch.Next++; continue; }
            lastCrossTransfer = null;
            var flow = RunFile(batch, file);
            if (flow == Flow.Paused) return;
            if (flow == Flow.Cancelled) { batch.CancelRequested = true; break; }
            Report(batch, false);
            // Strictly between files (no half-copied file is open): check whether the drive needs a cooling rest.
            if (lastCrossTransfer is { } xfer && HasPendingAfter(files, batch.Next)) {
                var coolFlow = MaybeCool(batch, xfer);
                if (coolFlow == Flow.Paused) return;
                if (coolFlow == Flow.Cancelled) { batch.CancelRequested = true; break; }
            }
        }
        batch.CurrentName = null;
        if (batch.CancelRequested && files.Any(f => !f.Ended)) { lock (gate) batch.State = BatchState.Cancelled; EndCancelled(batch); return; }
        FinishFolders(batch, whole: true);
        // (Before it counts as ended: whoever hears of that is told what became of the rest.)
        if (batch.Undo) PushRest(batch, cancelled: false);
        lock (gate) batch.State = BatchState.Done;
        Ended(batch);
    }

    // The batch will do nothing more: its half-copied file goes, what it never got to is marked so in the journal.
    void EndCancelled(Batch batch) {
        DropPartial(batch);
        if (batch.Started) FinishFolders(batch, whole: false);
        try { Wait(library.SetBatchState(batch.Id, JobState.Failed, "cancelled", JobState.Waiting, JobState.Running, JobState.Paused)); }
        catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        if (batch.Undo) PushRest(batch, cancelled: true);
        Ended(batch);
    }

    void Ended(Batch batch) {
        if (!batch.Copy) {
            List<(string From, string To)> sent;
            lock (batch.Roots) sent = batch.Roots.ToList();
            foreach (var (from, to) in sent) {
                try { if (!Directory.Exists(from) && Directory.Exists(to)) host.FolderWent(from, to); }
                catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            }
        }
        var handle = batch.Handle;
        if (handle != null) {
            if (batch.State == BatchState.Cancelled) handle.Cancelled();
            else if (batch.Files.Count > 0 && batch.Files.All(f => f.Outcome == FileOutcome.Failed)) handle.Failed(batch.Files[0].Why ?? "");
            else handle.Done();
        }
        // (A photo's cut original is never put on the folder window's Ctrl+Z: that would move the cut photo back into the program's work
        // folder, whose copies go when nothing waits for them. It has its own undo, which takes the old photo out of the Recycle Bin.)
        if (!batch.Copy && !batch.Undo && batch.Files.All(f => !f.CutsOriginal)) {
            var pairs = batch.MovedPairs;
            List<(string From, string To)> roots, empties;
            HashSet<string> made;
            lock (batch.Roots) { roots = batch.Roots.ToList(); empties = batch.EmptyDirs.ToList(); }
            lock (batch.Created) made = new HashSet<string>(batch.Created, StringComparer.OrdinalIgnoreCase);
            // (A move of nothing but empty folders has no file to list, but it can be put back all the same.)
            if (pairs.Count > 0 || roots.Count + empties.Count > 0 && (made.Count > 0 || batch.State == BatchState.Done && empties.Count > 0))
                PushUndo(new UndoEntry(pairs, false) { Roots = roots, Empties = batch.State == BatchState.Done ? empties : [], Created = made, Expected = batch.MovedStamps });
        }
        RaiseChanged();
    }

    void Report(Batch batch, bool force) {
        var handle = batch.Handle;
        if (handle == null) return;
        long now = Environment.TickCount64;
        if (!force && now - Interlocked.Read(ref batch.LastReportTick) < 250) return;
        Interlocked.Exchange(ref batch.LastReportTick, now);
        handle.Report(batch.TotalBytes > 0 ? (double)batch.DoneBytes / batch.TotalBytes : batch.Files.Count > 0 ? (double)batch.Next / batch.Files.Count : -1, batch.CurrentName);
    }

    void SetPaused(Batch batch, string? note) {
        lock (gate) {
            batch.Note = note;
            batch.PauseRequested = false;
            // Cancelled in the same moment it paused: the cancel wins.
            batch.State = batch.CancelRequested ? BatchState.Cancelled : BatchState.Paused;
        }
        if (batch.State == BatchState.Cancelled) { EndCancelled(batch); return; }
        try { Wait(library.SetBatchState(batch.Id, JobState.Paused, null, JobState.Waiting, JobState.Running)); }
        catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        RaiseChanged();
    }

    void DropPartial(Batch batch) {
        var partial = Interlocked.Exchange(ref batch.Partial, null);
        Interlocked.Exchange(ref batch.FileDone, 0);
        if (partial?.Written is { } written) DeleteCopy(partial.Landing, written);
    }

    // After the files of folders that were sent file by file. whole: the batch ran to its end (it was not cancelled).
    // Folders that were empty to begin with are made at the new place (only when the batch ran to its end). For a
    // move, a folder goes only if this batch took files out of it (or it was one of those empty ones) and it holds
    // nothing now; then the folders above it, up to the folder that was sent. Nothing else is touched. A folder
    // that was added to GanJik is an added folder at its new place.
    void FinishFolders(Batch batch, bool whole) {
        List<(string From, string To)> roots, empties;
        lock (batch.Roots) { roots = batch.Roots.ToList(); empties = batch.EmptyDirs.ToList(); }
        FinishFolders(roots, empties, batch.MovedPairs, batch.Copy, whole, batch.Created, batch.OnlyThese);
    }

    // made: the folders that are made here are noted in it. onlyThese (an undo): of the folders that were emptied,
    // only these go away, the ones the move that is being put back had made itself; a folder that was there before
    // that move stays.
    void FinishFolders(IReadOnlyList<(string From, string To)> roots, IReadOnlyList<(string From, string To)> empties,
            IReadOnlyList<(string From, string To)> moved, bool copy, bool whole, HashSet<string>? made = null, IReadOnlySet<string>? onlyThese = null) {
        if (roots.Count == 0 && empties.Count == 0) return;
        var touched = new List<string?>();
        if (whole) {
            foreach (var (_, to) in empties) {
                try { MakeFolders(to, made); touched.Add(PathText.Parent(to)); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            }
        }
        if (!copy) {
            var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Rise(string? folder) {
                if (folder == null) return;
                foreach (var (from, _) in roots) {
                    if (!PathText.IsUnder(folder, from)) continue;
                    for (string? f = PathText.TrimEnd(folder); f != null && PathText.IsUnder(f, from); f = PathText.Parent(f)) candidates.Add(f);
                    break;
                }
            }
            foreach (var (from, _) in moved) Rise(PathText.Parent(from));
            if (whole) foreach (var (from, _) in empties) Rise(from);
            foreach (string folder in candidates.OrderByDescending(f => f.Length)) {
                try {
                    if (!Directory.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).Any()) continue;
                    if (new DirectoryInfo(folder).LinkTarget != null) continue;
                    if (onlyThese != null && !onlyThese.Contains(folder)) continue;
                    var root = roots.First(r => PathText.IsUnder(folder, r.From));
                    string twin = root.To + folder[root.From.Length..];
                    MakeFolders(twin, made);
                    Directory.Delete(folder);
                    touched.Add(PathText.Parent(folder));
                    var was = Wait(host.StoreFor(folder));
                    var now = Wait(host.StoreFor(twin));
                    if (was != null && now != null && Wait(library.FollowShelfFolder(was.Value, now.Value))) {
                        // (Only the added folder went: FollowShelfFolder changed nothing else. The records of the files sent were
                        // changed one by one, and those of files that were not there stay where they were.)
                        try { host.RecordsChanged(new RecordsChange { Folder = (folder, twin), AddedFolderOnly = true }); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
                    }
                } catch (RecordsClosedException) { throw; }
                catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            }
        }
        TellFiles(touched);
    }

    // ----- one file -----

    JobStepRecord Step(QueuedFile file, JobStepRecord step, bool durable, JobState? state = null, string? error = null) {
        var written = Wait(library.StepJob(step with { JobId = file.Job.Id }, state, error, durable));
        file.Last = written;
        return written;
    }

    // The file is dealt with, one way or another.
    void End(Batch? batch, QueuedFile file, FileOutcome outcome, string? arrived, string? why) {
        file.Arrived = arrived;
        file.Why = why;
        file.Outcome = outcome;
        if (batch == null) return;
        Interlocked.Add(ref batch.DoneBase, file.Size);
        Interlocked.Exchange(ref batch.FileDone, 0);
    }

    void Fail(Batch? batch, QueuedFile file, string message, JobState state = JobState.Failed) {
        try { Step(file, new JobStepRecord { JobId = file.Job.Id, Step = JobStep.Failed, Note = message }, durable: false, state, message); }
        catch (RecordsClosedException) { throw; }
        catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        End(batch, file, state == JobState.NeedsPerson ? FileOutcome.NeedsPerson : FileOutcome.Failed, null, message);
        if (state == JobState.NeedsPerson) lock (gate) attention.Add(file);
    }

    bool SameVolume(JobRecord job, string from, string folder) {
        if (options.AlwaysCopyAcross) return false;
        if (!job.Source.IsNetwork || !job.Target.IsNetwork) return job.Source.VolumeId == job.Target.VolumeId;
        try {
            return string.Equals(Path.GetPathRoot(Path.GetFullPath(from)), Path.GetPathRoot(Path.GetFullPath(folder)), StringComparison.OrdinalIgnoreCase);
        } catch (Exception) { return false; }
    }

    static bool IsPartial(JobStepRecord step) => step.Step == JobStep.Copying && StepNote.Has(step.Note, StepNote.Partial);

    sealed record CrossTransferInfo(string From, string Folder, long Bytes, double ElapsedMinutes);
    CrossTransferInfo? lastCrossTransfer;

    static bool HasPendingAfter(IReadOnlyList<QueuedFile> files, int currentIndex) {
        for (int i = currentIndex + 1; i < files.Count; i++)
            if (!files[i].Ended) return true;
        return false;
    }

    Flow MaybeCool(Batch batch, CrossTransferInfo xfer) {
        if (options.CoolSettings == null) return Flow.Next;
        CoolSettings settings;
        try { settings = options.CoolSettings(); } catch (Exception) { return Flow.Next; }
        long nowTick = Environment.TickCount64;
        var plan = cooler.RecordTransfer(xfer.From, xfer.Folder, xfer.Bytes, xfer.ElapsedMinutes, settings, options.ReadTemperature, nowTick);
        if (plan == null) return Flow.Next;

        string? fromRoot = DriveCooler.LocalRoot(xfer.From), toRoot = DriveCooler.LocalRoot(xfer.Folder);
        var roots = new List<string>(2);
        if (fromRoot != null) roots.Add(fromRoot);
        if (toRoot != null && !string.Equals(toRoot, fromRoot, StringComparison.OrdinalIgnoreCase)) roots.Add(toRoot);

        long startTick = Environment.TickCount64;
        long untilTick = startTick + (long)Math.Round(plan.Seconds * 1000.0);
        bool skipped = false;
        batch.coolTempC = plan.CurrentC;
        batch.coolTargetC = plan.TargetC;
        batch.coolMeasured = plan.Measured;
        batch.skipCoolRequested = false;
        Interlocked.Exchange(ref batch.coolUntilTick, untilTick);
        batch.cooling = true;
        try { options.HoldDrives?.Invoke(roots, true); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        RaiseChanged();
        Report(batch, true);
        try {
            while (true) {
                RunAsked();
                if (copier.CancelAsked()) { batch.CancelRequested = true; return Flow.Cancelled; }
                if (batch.PauseRequested || closing) { SetPaused(batch, null); return Flow.Paused; }
                if (batch.skipCoolRequested) { skipped = true; return Flow.Next; }
                long leftMs = untilTick - Environment.TickCount64;
                if (leftMs <= 0) return Flow.Next;
                wake.WaitOne((int)Math.Min(500, leftMs));
            }
        } finally {
            double restedMinutes = Math.Max(0.0, (Environment.TickCount64 - startTick) / 60000.0);
            batch.cooling = false;
            batch.skipCoolRequested = false;
            Interlocked.Exchange(ref batch.coolUntilTick, 0);
            cooler.FinishRest(fromRoot, toRoot, restedMinutes, settings, skipped, Environment.TickCount64);
            try { options.HoldDrives?.Invoke(roots, false); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            RaiseChanged();
            Report(batch, true);
        }
    }

    Flow RunFile(Batch batch, QueuedFile file) {
        var table = host.Volumes;
        var job = file.Job;
        string? from = table.FullPath(job.Source), folder = table.FullPath(job.Target);
        if (from == null || folder == null) {
            bool unclear = table.IsUnclear(job.Source.VolumeId) || table.IsUnclear(job.Target.VolumeId);
            SetPaused(batch, unclear ? FileTexts.DriveUnclear.Now : FileTexts.DriveNotConnected.Now);
            return Flow.Paused;
        }
        batch.CurrentName = file.Name;
        try {
            // A file an earlier run left with its copy made, or in the middle of being put in place: first see how
            // far it really got.
            if (file.Last.Step >= JobStep.CopyFlushed) {
                switch (Settle(batch, file, table)) {
                    case Settled.Done: case Settled.Stuck: return Flow.Next;
                    case Settled.Wait: SetPaused(batch, FileTexts.DriveNotConnected.Now); return Flow.Paused;
                }
            } else if (file.Last.TempName.Length > 0 && !IsPartial(file.Last)) {
                // A copy that was cut short without being paused: it starts again from nothing.
                string left = Path.Combine(folder, file.Last.TempName);
                if (FileIdentity.Of(left) is { } unfinished &&
                    (file.Last.CopyFileId == 0 || file.Last.CopyFileId != unfinished.FileId || file.Last.CopyVolumeSerial != unfinished.VolumeSerial ||
                     DeleteCopy(left, unfinished) != Gone.Deleted)) {
                    Fail(batch, file, FileTexts.CantTellCopy.Now, JobState.NeedsPerson);
                    return Flow.Next;
                }
            }
            if (file.Options.WholeFolder && job.Kind == JobKind.Move) {
                string to = MoveWholeFolder(file, from, PathText.Join(folder, PathText.NameOf(from)));
                batch.NoteMoved(from, to);
                End(batch, file, FileOutcome.Moved, to, null);
                return Flow.Next;
            }
            if (job.Kind == JobKind.Move && SameVolume(job, from, folder) && MoveChunk(batch, file, table)) return Flow.Next;
            long copyStartTick = Environment.TickCount64;
            var copyFlow = CopyThenPlace(batch, file, from, folder);
            if (copyFlow == Flow.Next && file.Outcome is FileOutcome.Moved or FileOutcome.Copied or FileOutcome.CopiedOriginalKept && !SameVolume(job, from, folder)) {
                double elapsedMin = Math.Max(0.0, (Environment.TickCount64 - copyStartTick) / 60000.0);
                lastCrossTransfer = new CrossTransferInfo(from, folder, file.Size, elapsedMin);
            }
            return copyFlow;
        } catch (OperationCanceledException) { return Flow.Cancelled; }
        catch (RecordsClosedException) { throw; }
        catch (Exception problem) {
            // A drive that was unplugged: the batch waits as it is instead of failing every file left in it.
            // (A half-copied file kept from before is not thrown away: it may be on the drive that is missing.)
            if (DriveMissing(from) || DriveMissing(folder)) {
                Interlocked.Exchange(ref batch.FileDone, batch.Partial?.Offset ?? 0);
                SetPaused(batch, FileTexts.DriveNotConnected.Now);
                return Flow.Paused;
            }
            if (problem is not IOException and not UnauthorizedAccessException) ErrorLog.Quiet(problem);
            // A half-copied file kept for this very file is of no use any more.
            DropPartial(batch);
            Fail(batch, file, problem.Message);
            return Flow.Next;
        }
    }

    // Replace: a file is there now and goes to the Recycle Bin first. ReplaceRecords: the answer was "replace", so the
    // record of whatever had that name goes too (also when the file itself is already in the bin: a replace that
    // was cut short and is done again).
    sealed record Plan(string From, string Folder, string DestName, string To, bool Replace, bool ReplaceRecords, FileStamp Stamp);

    /// <summary>"name (2).ext", the first one that is free in both folders (and not taken by a file of the same chunk).</summary>
    internal static string UniqueName(string folder, string name, string? otherFolder, HashSet<string>? taken = null) {
        string stem = Path.GetFileNameWithoutExtension(name), extension = Path.GetExtension(name);
        for (int n = 2; n < 10000; n++) {
            string candidate = stem + " (" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")" + extension;
            string there = Path.Combine(folder, candidate);
            if (File.Exists(there) || Directory.Exists(there) || taken?.Contains(there) == true) continue;
            if (otherFolder != null && File.Exists(Path.Combine(otherFolder, candidate))) continue;
            return candidate;
        }
        throw new IOException(FileTexts.NoFreeName.Now);
    }

    // Looks at one file before anything is done with it. Null: it is already dealt with (already there, or the
    // answer was "keep the one that is there"). Throws with the reason when it can't be sent.
    Plan? Preflight(Batch batch, QueuedFile file, string from, string folder, HashSet<string>? taken) {
        var job = file.Job;
        var asked = file.Options;
        string name = PathText.NameOf(from);
        if (FileIdentity.Of(from) is not { } stamp || stamp.IsFolder) throw new IOException(FileTexts.NotThere.Now);
        // A file may have changed while another item was being sent, including before a restart.
        if (batch.Partial == null && (stamp.Size != job.SourceSize || stamp.ModifiedFt != job.SourceModifiedFt)
                || job.SourceFileId != 0 && (stamp.FileId != job.SourceFileId || stamp.VolumeSerial != job.SourceSerial))
            throw new IOException(FileTexts.ChangedSinceQueued.Now);
        string sourceFolder = PathText.Parent(from) ?? "";
        if (SamePlace(sourceFolder, folder)) { End(batch, file, FileOutcome.AlreadyThere, from, null); EndQuietly(file, JobState.Done); return null; }
        if (!Directory.Exists(folder)) {
            if (!asked.MakeFolder) throw new IOException(FileTexts.TargetFolderGone.Now);
            MakeFolders(folder, batch.Created);
        }
        // An undo gives the file its old name back when that name is free.
        string wanted = name;
        if (asked.RestoreName.Length > 0 && !string.Equals(asked.RestoreName, name, StringComparison.OrdinalIgnoreCase)) {
            string old = Path.Combine(folder, asked.RestoreName);
            if (!File.Exists(old) && !Directory.Exists(old) && taken?.Contains(old) != true) wanted = asked.RestoreName;
        }
        string to = Path.Combine(folder, wanted);
        if (Directory.Exists(to)) throw new IOException(FileTexts.FolderWithThatName.Now);
        bool inChunk = taken?.Contains(to) == true;
        bool conflict = inChunk || File.Exists(to);
        var choice = ConflictChoice.Replace;
        if (conflict) {
            // Nobody was asked about this one: it appeared while the batch waited. It is left alone and reported.
            if (asked.Decided == null) throw new IOException(FileTexts.AppearedLater.Now);
            choice = asked.Decided.Value;
            if (choice == ConflictChoice.Skip) { End(batch, file, FileOutcome.Skipped, null, null); EndQuietly(file, JobState.Done); return null; }
        }
        bool replace = conflict && choice == ConflictChoice.Replace;
        if (replace && inChunk) throw new IOException(FileTexts.AppearedLater.Now);
        if (replace && asked.SeenSize >= 0) {
            // [Replace] was the answer for the file that was there then, not for another one that took its place since.
            if (FileIdentity.Of(to) is not { } there || there.Size != asked.SeenSize || there.ModifiedFt != asked.SeenModifiedFt ||
                    asked.SeenFileId != 0 && there.FileId != asked.SeenFileId)
                throw new IOException(FileTexts.ChangedAfterAnswer.Now);
        }
        string destName = conflict && choice == ConflictChoice.KeepBoth ? UniqueName(folder, wanted, sourceFolder, taken) : wanted;
        if (job.Kind == JobKind.Move && guard.Holds(from)) throw new IOException(FileTexts.CoverBeingMade.Now);
        bool replaceRecords = replace || (!conflict && asked.Decided == ConflictChoice.Replace);
        return new Plan(from, folder, destName, Path.Combine(folder, destName), replace, replaceRecords, stamp);
    }

    void EndQuietly(QueuedFile file, JobState state) {
        try { Step(file, new JobStepRecord { JobId = file.Job.Id, Step = JobStep.Done }, durable: false, state); }
        catch (RecordsClosedException) { throw; }
        catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    FileFacts FactsOf(FileStamp stamp, string path) => new(stamp.Size, stamp.ModifiedFt, stamp.CreatedFt, options.TrustIds(path) ? stamp.FileId : 0);

    // The arrived file shows again (it was hidden while it landed) and keeps the original's read-only mark.
    static void Arrived(string path, FileAttributes original) {
        try {
            const FileAttributes Kept = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.Archive;
            File.SetAttributes(path, (File.GetAttributes(path) & ~Kept) | (original & Kept));
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    // A rename that another program is in the way of only for a moment (a virus scanner, the Windows search looking
    // into the new file) is tried again for a little while.
    static void MoveSoon(string from, string to, FileStamp expected) {
        for (int tries = 0; ; tries++) {
            try { FileIdentity.RenameChecked(from, to, expected); return; }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                if (tries >= 20 || !File.Exists(from) || File.Exists(to) || Directory.Exists(to)) throw;
                Thread.Sleep(100);
            }
        }
    }

    // A free name in the folder the file goes to, which no record of another file has either.
    string FreeName(Plan plan, StoredPath folder) {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (true) {
            string name = UniqueName(plan.Folder, plan.DestName, PathText.Parent(plan.From), taken);
            if (Wait(library.ItemAt(folder.Child(name))) == null) return name;
            taken.Add(Path.Combine(plan.Folder, name));
        }
    }

    // The old file went to the Recycle Bin, and the new one could not be given any name.
    sealed class ReplacedButNotNamed(Exception inner) : IOException(inner.Message, inner);

    // The file at landing takes the place of the one at plan.To: the old one goes to the Recycle Bin, then the
    // rename. If the old one can't be moved to the Recycle Bin, nothing changes and this file is not sent.
    // Once the old one is in the bin the place is not left with nothing in it: if its own name can't be had after
    // all (another file took it in that instant), the new file gets a free name beside it. The journal hears of that
    // name (written) before the file gets it. Returns the plan as it was carried out.
    Plan PutInPlace(string landing, FileStamp expected, Plan plan, StoredPath folder, JobOptions asked, Action<Plan> written) {
        if (FileIdentity.Of(landing) is not { } check || !check.Matches(expected)) throw new IOException(FileTexts.DifferentFile.Now);
        try { File.SetAttributes(landing, File.GetAttributes(landing) | FileAttributes.Hidden); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        FileStamp? gone = null;
        if (FileIdentity.Of(plan.To) is { } old) {
            // Looked at once more right before it goes (a long copy may lie between the first look and now):
            // [Replace] was the answer for the file that was there then.
            if (old.IsFolder) throw new IOException(FileTexts.FolderWithThatName.Now);
            if (asked.SeenSize >= 0 && (old.Size != asked.SeenSize || old.ModifiedFt != asked.SeenModifiedFt ||
                    asked.SeenFileId != 0 && old.FileId != asked.SeenFileId)) throw new IOException(FileTexts.ChangedAfterAnswer.Now);
            host.RecycleChecked(plan.To, old);
            gone = old;
        }
        if (File.Exists(plan.To)) {
            // Still the old file (it did not go after all), or, when there was none, one that appeared just now:
            // nothing was changed. Another file than the one that went: see below.
            bool same = gone is not { } was || FileIdentity.Of(plan.To) is not { } now
                || (now.VolumeSerial == was.VolumeSerial && now.FileId == was.FileId && now.Size == was.Size && now.ModifiedFt == was.ModifiedFt);
            if (same) throw new IOException(FileTexts.ReplacedNotRecycled.Now);
        }
        Checkpoint("oldgone", 0);
        try { MoveSoon(landing, plan.To, expected); return plan; }
        catch (Exception problem) when (gone != null && problem is IOException or UnauthorizedAccessException) {
            // (A drive that came loose: the batch waits, and the journal knows where the file is.)
            if (DriveMissing(plan.To)) throw;
            try {
                string name = FreeName(plan, folder);
                // The record of the file that went stays with it: the file can be put back from the bin.
                var other = plan with { DestName = name, To = Path.Combine(plan.Folder, name), Replace = false, ReplaceRecords = false };
                written(other);
                MoveSoon(landing, other.To, expected);
                return other;
            } catch (Exception worse) when (worse is IOException or UnauthorizedAccessException) {
                ErrorLog.Quiet(worse);
                throw new ReplacedButNotNamed(problem);
            }
        }
    }

    void Tell(List<RecordsFixed> results) {
        var moved = new List<ItemRecord>();
        var went = new List<AlbumPlayer.Data.FileWent>();
        foreach (var one in results) {
            if (one is { Busy: false, Went: { } file }) went.Add(file);
            moved.AddRange(one.Recycled);
            if (one.Moved != null) moved.Add(one.Moved);
        }
        if (went.Count > 0) try { host.FilesWent(went); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        var change = new RecordsChange { Moved = moved };
        if (change.IsEmpty) return;
        try { host.RecordsChanged(change); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    void TellFiles(IEnumerable<string?> folders) {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? folder in folders) if (!string.IsNullOrEmpty(folder)) set.Add(folder);
        if (set.Count == 0) return;
        try { host.FilesChanged(set); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    // ----- moves inside one drive: a rename each, written to the journal together -----

    // False: the first file can't go by a rename after all, and nothing was done; it goes the long way.
    bool MoveChunk(Batch batch, QueuedFile first, VolumeTable table) {
        var plans = new List<(QueuedFile File, Plan Plan)>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var serials = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        for (int at = batch.Next; at < batch.Files.Count && plans.Count < Math.Max(1, options.ChunkSize); at++) {
            var file = batch.Files[at];
            if (file.Ended) continue;
            var job = file.Job;
            string? from = table.FullPath(job.Source), folder = table.FullPath(job.Target);
            if (from == null || folder == null) break;
            // Only plain files that have not begun join the chunk; anything else gets its own turn.
            if (file != first && (job.Kind != JobKind.Move || file.Options.WholeFolder || file.Last.Step != JobStep.Queued || !SameVolume(job, from, folder))) break;
            Plan? plan;
            try { plan = Preflight(batch, file, from, folder, taken); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                if (DriveMissing(from) || DriveMissing(folder)) { if (plans.Count == 0) throw; break; }
                Fail(batch, file, problem.Message);
                continue;
            }
            if (plan == null) continue;
            // The same drive letter is not always the same disk: a folder can be a doorway to another one (a disk
            // mounted in a folder, a link). A rename can't cross that, and Windows would quietly copy and delete
            // instead, with nothing written down. Such a file goes the long way, like a move to another drive.
            if (!serials.TryGetValue(folder, out uint serial)) serials[folder] = serial = options.SerialOf(folder);
            if (serial != 0 && serial != plan.Stamp.VolumeSerial) { if (file == first) return false; break; }
            // A file that replaces another goes alone: its old file has to reach the Recycle Bin first.
            if (plan.Replace && plans.Count > 0) break;
            plans.Add((file, plan));
            taken.Add(plan.To);
            if (plan.Replace) break;
        }
        if (plans.Count == 0) return true;

        // The record of some other file at a new place (its file is gone, its covers are still kept) must not
        // pass to the file that arrives.
        var places = plans.Select(p => p.File.Job.Target.Child(p.Plan.DestName)).ToList();
        var there = Wait(library.KeepersAt(places));
        for (int i = plans.Count - 1; i >= 0; i--) {
            if (there[i] == null || plans[i].Plan.ReplaceRecords) continue;
            Fail(batch, plans[i].File, FileTexts.OldRecordsLeft.Now);
            plans.RemoveAt(i);
            places.RemoveAt(i);
        }
        if (plans.Count == 0) return true;

        var steps = new List<(JobStepRecord Step, JobState? State, string? Error)>();
        var landings = new string[plans.Count];
        for (int i = 0; i < plans.Count; i++) {
            var (file, plan) = plans[i];
            bool trusted = options.TrustIds(plan.From);
            landings[i] = plan.Replace ? FileCopier.LandingName(plan.DestName) : "";
            steps.Add((new JobStepRecord {
                JobId = file.Job.Id, Step = JobStep.Placing, PlacedName = plan.DestName, TempName = landings[i],
                CopyVolumeSerial = trusted ? plan.Stamp.VolumeSerial : 0, CopyFileId = trusted ? plan.Stamp.FileId : 0,
                CopySize = plan.Stamp.Size, CopyModifiedFt = plan.Stamp.ModifiedFt, Note = StepNote.Build(inPlace: true, plan.ReplaceRecords),
            }, null, null));
        }
        // On the disk before the first rename: after a restart every one of these files is looked for at both places.
        var written = Wait(library.StepJobs(steps, durable: true));
        for (int i = 0; i < plans.Count; i++) plans[i].File.Last = written[i];
        Checkpoint("placing", plans[0].File.Job.Id);

        var fixes = new List<RecordsFix>();
        var movedPlans = new List<(QueuedFile File, Plan Plan)>();
        for (int i = 0; i < plans.Count; i++) {
            var (file, plan) = plans[i];
            try {
                if (plan.Replace) {
                    // Nothing of the file already there is touched until this one has left its old name behind.
                    string landing = Path.Combine(plan.Folder, landings[i]);
                    FileIdentity.RenameChecked(plan.From, landing, plan.Stamp);
                    Checkpoint("landed", file.Job.Id);
                    try {
                        plan = PutInPlace(landing, plan.Stamp, plan, file.Job.Target, file.Options, other => Step(file, file.Last with {
                            Seq = 0, Step = JobStep.Placing, PlacedName = other.DestName, Note = StepNote.Build(inPlace: true, replace: false),
                        }, durable: true));
                        places[i] = file.Job.Target.Child(plan.DestName);
                    }
                    catch (Exception) {
                        try { FileIdentity.RenameChecked(landing, plan.From, plan.Stamp); Arrived(plan.From, (FileAttributes)plan.Stamp.Attributes); }
                        catch (Exception quiet) {
                            ErrorLog.Quiet(quiet);
                            // Its old name was taken in that very moment: it goes back to its old folder under a
                            // free name, in sight. It is never left under the hidden one.
                            try {
                                string home = PathText.Parent(plan.From) ?? plan.Folder;
                                string spare = Path.Combine(home, UniqueName(home, PathText.NameOf(plan.From), null));
                                FileIdentity.RenameChecked(landing, spare, plan.Stamp);
                                Arrived(spare, (FileAttributes)plan.Stamp.Attributes);
                            } catch (Exception worse) { ErrorLog.Quiet(worse); }
                        }
                        throw;
                    }
                    Arrived(plan.To, (FileAttributes)plan.Stamp.Attributes);
                } else FileIdentity.RenameChecked(plan.From, plan.To, plan.Stamp);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
                if (DriveMissing(plan.From)) throw;
                Fail(batch, file, problem.Message);
                continue;
            }
            // From here on the file is at its new place: nothing below may count it as not moved.
            Checkpoint("placed", file.Job.Id);
            if (FileIdentity.Of(plan.To) is not { } moved || !moved.Matches(plan.Stamp)) {
                Fail(batch, file, FileTexts.DifferentFile.Now, JobState.NeedsPerson);
                continue;
            }
            fixes.Add(new RecordsFix {
                JobId = file.Job.Id, Do = RecordsFix.What.Follow, From = file.Job.Source, To = places[i], Facts = FactsOf(moved, plan.To),
                Replaced = plan.ReplaceRecords, NewState = JobState.Done,
                Step = new JobStepRecord { JobId = file.Job.Id, Step = JobStep.RecordsFixed, PlacedName = plan.DestName, Note = StepNote.Build(inPlace: true, plan.ReplaceRecords) },
            });
            file.ArrivalStamp = moved;
            movedPlans.Add((file, plan));
        }
        if (fixes.Count > 0) {
            var results = Wait(library.FixRecords(fixes, table));
            Checkpoint("fixed", movedPlans[0].File.Job.Id);
            for (int i = 0; i < results.Count; i++) {
                var (file, plan) = movedPlans[i];
                if (results[i].Busy) {
                    // The records could not follow: the file goes back, so that nothing is left half done. (Never
                    // for a file that replaced another: the records of a replaced file give way, so this can't happen.)
                    if (!plan.Replace) { try { FileIdentity.RenameChecked(plan.To, plan.From, plan.Stamp); } catch (Exception quiet) { ErrorLog.Quiet(quiet); } }
                    Fail(batch, file, FileTexts.OldRecordsLeft.Now);
                    continue;
                }
                file.Last = file.Last with { Step = JobStep.RecordsFixed };
                batch.NoteMoved(plan.From, plan.To, plan.Stamp);
                End(batch, file, FileOutcome.Moved, plan.To, null);
            }
            Tell(results);
        }
        TellFiles(plans.SelectMany(p => new[] { PathText.Parent(p.Plan.From), p.Plan.Folder }));
        return true;
    }

    // ----- to another drive (and every copy): copy under a hidden name, put in place, fix the records, and only
    // then, for a move, delete the original -----

    Flow CopyThenPlace(Batch batch, QueuedFile file, string from, string folder) {
        var job = file.Job;
        bool move = job.Kind == JobKind.Move;
        var plan = Preflight(batch, file, from, folder, null);
        if (plan == null) return Flow.Next;
        var place = job.Target.Child(plan.DestName);
        if (!plan.ReplaceRecords && Wait(library.KeeperAt(place)) != null) throw new IOException(FileTexts.OldRecordsLeft.Now);

        var partial = Interlocked.Exchange(ref batch.Partial, null);
        string landingName = partial != null ? Path.GetFileName(partial.Landing) : FileCopier.LandingName(plan.DestName);
        // Record the actual open file before its first write. The intended name alone cannot identify it.
        CopiedFile copied;
        try {
            copied = copier.Copy(from, folder, landingName, partial, file.Options.Verify, plan.Stamp, started => {
                Step(file, new JobStepRecord {
                    JobId = job.Id, Step = JobStep.Copying, TempName = landingName, CopyFileId = started.FileId,
                    CopyVolumeSerial = started.VolumeSerial,
                }, durable: false);
                Checkpoint("copying", job.Id);
            });
        }
        catch (CopyPausedException) {
            var paused = copier.Paused!;
            batch.Partial = paused;
            // Flushed: going on from this byte relies on it.
            Step(file, new JobStepRecord {
                JobId = job.Id, Step = JobStep.Copying, TempName = Path.GetFileName(paused.Landing), BytesDone = paused.Offset,
                Note = FormattableString.Invariant($"{StepNote.Partial};src={paused.SourceSize},{paused.SourceModifiedFt},{paused.SourceSerial},{paused.SourceFileId}"),
                CopySize = paused.Offset, CopyModifiedFt = paused.Written!.Value.ModifiedFt,
                CopyVolumeSerial = paused.Written.Value.VolumeSerial, CopyFileId = paused.Written.Value.FileId,
            }, durable: true);
            Interlocked.Exchange(ref batch.CompareDone, -1);
            SetPaused(batch, null);
            return Flow.Paused;
        }
        Interlocked.Exchange(ref batch.CompareDone, -1);
        string landing = copied.Landing;
        try {
            Step(file, new JobStepRecord {
                JobId = job.Id, Step = JobStep.CopyFlushed, TempName = landingName, BytesDone = copied.SourceSize,
                CopyVolumeSerial = copied.CopySerial, CopyFileId = copied.CopyFileId, CopySize = copied.SourceSize, CopyModifiedFt = copied.SourceModifiedFt,
                Note = StepNote.Build(inPlace: false, replace: false, copied),
            }, durable: false);
            Checkpoint("copied", job.Id);
            // On the disk before the rename: after a restart, the file at the new place is ours only if it is the
            // very file noted here (its number where numbers last, its content otherwise), never just a file of the same size.
            Step(file, new JobStepRecord {
                JobId = job.Id, Step = JobStep.Placing, TempName = landingName, PlacedName = plan.DestName,
                CopyVolumeSerial = copied.CopySerial, CopyFileId = copied.CopyFileId, CopySize = copied.SourceSize, CopyModifiedFt = copied.SourceModifiedFt,
                Note = StepNote.Build(inPlace: false, plan.ReplaceRecords, copied),
            }, durable: true);
            Checkpoint("placing", job.Id);
            if (plan.Replace) {
                plan = PutInPlace(landing, copied.Written, plan, job.Target, file.Options, other => Step(file, file.Last with {
                    Seq = 0, Step = JobStep.Placing, PlacedName = other.DestName, Note = StepNote.Build(inPlace: false, replace: false, copied),
                }, durable: true));
                place = job.Target.Child(plan.DestName);
            } else {
                if (File.Exists(plan.To) || Directory.Exists(plan.To)) throw new IOException(FileTexts.AppearedLater.Now);
                FileIdentity.RenameChecked(landing, plan.To, copied.Written);
            }
        } catch (ReplacedButNotNamed) {
            // The old file is in the bin already: the finished copy is not deleted as well. It stays in the folder,
            // in sight, and the person is told its name. (The original is untouched.)
            try { File.SetAttributes(landing, File.GetAttributes(landing) & ~FileAttributes.Hidden); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            throw new IOException(FileTexts.ReplacedButNotNamed.Format(landingName));
        } catch (Exception) {
            // The original is untouched; the copy that never took its place is taken away.
            DeleteCopy(landing, copied.Written);
            throw;
        }
        Checkpoint("placed", job.Id);
        if (FileIdentity.Of(plan.To) is not { } arrived || !arrived.Matches(copied.Written)) {
            Fail(batch, file, FileTexts.CantTellCopy.Now, JobState.NeedsPerson);
            return Flow.Next;
        }
        Arrived(plan.To, (FileAttributes)plan.Stamp.Attributes);
        // The records take the file as it arrived, as its drive keeps it: exFAT keeps a time to 10 ms, FAT32 to 2 seconds, a network
        // place in its own way, and a time that is not what is on the disk makes the file look like another one later (the start
        // that finishes a stopped move reads it the same way). Its content, by which it is told where numbers don't last, is read
        // behind (the host's RecordsChanged).
        file.ArrivalStamp = arrived;
        var facts = FactsOf(arrived, plan.To);
        string note = StepNote.Build(inPlace: false, plan.ReplaceRecords, copied);
        if (!move) {
            var done = CopyArrived(job.Id, place, plan.ReplaceRecords, plan.DestName, note, facts);
            file.Last = file.Last with { Step = JobStep.Done };
            Tell(done);
            End(batch, file, FileOutcome.Copied, plan.To, null);
            TellFiles([plan.Folder]);
            return Flow.Next;
        }
        var results = Wait(library.FixRecords([new RecordsFix {
            JobId = job.Id, Do = RecordsFix.What.Follow, From = job.Source, To = place, Facts = facts, Replaced = plan.ReplaceRecords,
            Step = new JobStepRecord {
                JobId = job.Id, Step = JobStep.RecordsFixed, PlacedName = plan.DestName, Note = note,
                CopyVolumeSerial = copied.CopySerial, CopyFileId = copied.CopyFileId, CopySize = copied.SourceSize, CopyModifiedFt = copied.SourceModifiedFt,
            },
        }], host.Volumes));
        if (results[0].Busy) {
            // The original is untouched. A copy that replaced nothing is taken away again, so nothing is doubled.
            // (Only if the file there is still the copy just made.)
            if (!plan.ReplaceRecords) DeleteCopy(plan.To, arrived);
            throw new IOException(FileTexts.OldRecordsLeft.Now);
        }
        file.Last = file.Last with { Step = JobStep.RecordsFixed, Note = note };
        Checkpoint("fixed", job.Id);
        Tell(results);
        // Last of all, the original goes, and only if it is still the file that was copied.
        string? warning = FileIdentity.Of(plan.To) is { } final && final.Matches(arrived)
            ? RemoveOriginal(from, copied.SourceSize, copied.SourceModifiedFt, copied.SourceSerial, copied.SourceFileId)
            : FileTexts.CantTellCopy.Now;
        Checkpoint("removed", job.Id);
        FinishMove(batch, file, from, plan.To, warning);
        TellFiles([PathText.Parent(from), plan.Folder]);
        return Flow.Next;
    }

    // A copy is at its place. A record there, of a file that is gone, is not the copy's: one that was replaced, or that holds
    // neither a thumbnail nor a tag, gives way; any other stays as it is (nothing was sent where one was seen beforehand).
    // (The cut original of a photo is the exception: the record there stays with it. Its facts are the copy as it arrived.)
    List<RecordsFixed> CopyArrived(long job, StoredPath place, bool replaced, string name, string note, FileFacts? facts) {
        RecordsFix Fix(StoredPath to) => new() {
            JobId = job, Do = RecordsFix.What.Nothing, To = to, Replaced = replaced, NewState = JobState.Done, Facts = facts,
            Step = new JobStepRecord { JobId = job, Step = JobStep.Done, PlacedName = name, Note = note },
        };
        var done = Wait(library.FixRecords([Fix(place)]));
        return done[0].Busy ? Wait(library.FixRecords([Fix(default)])) : done;
    }

    static Gone DeleteCopy(string path, FileStamp copy) =>
        FileIdentity.DeleteIfSame(path, copy.Size, copy.ModifiedFt, copy.VolumeSerial, copy.FileId);

    void FinishMove(Batch? batch, QueuedFile file, string from, string to, string? warning) {
        Step(file, new JobStepRecord { JobId = file.Job.Id, Step = JobStep.Done, PlacedName = PathText.NameOf(to), Note = warning ?? "" },
            durable: false, JobState.Done, warning ?? "");
        // A file whose original couldn't be deleted is whole in both places: there is nothing to put back.
        if (warning == null) batch?.NoteMoved(from, to);
        End(batch, file, warning == null ? FileOutcome.Moved : FileOutcome.CopiedOriginalKept, to, warning);
    }

    /// <summary>
    /// Deletes the original of a file that was copied to another drive, only if it is still the very file that
    /// was copied. Returns a sentence when it was left where it is (the copy is complete either way), otherwise null.
    /// </summary>
    internal static string? RemoveOriginal(string path, long size, long modifiedFt, uint serial, ulong fileId) {
        var gone = FileIdentity.DeleteIfSame(path, size, modifiedFt, serial, fileId);
        if (gone == Gone.Deleted) return null;
        if (gone == Gone.Changed) return FileTexts.OriginalChanged.Now;
        // A path-based retry could delete another file between the last check and the delete.
        return FileIdentity.NothingAt(path) ? null : FileTexts.OriginalNotDeleted.Now;
    }
}
