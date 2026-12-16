namespace AlbumPlayer.Core;

/// <summary>What kind of work runs behind. Each kind has its own way of standing in line.</summary>
public enum JobKind2 {
    /// <summary>Reading the whole tree of a folder just added to GanJik (names only).</summary>
    Remember,
    /// <summary>Making tile pictures ahead of time while idle.</summary>
    Tiles,
    /// <summary>Looking through the whole computer for folders with photos.</summary>
    Crawl,
    /// <summary>Checking that the originals of covers are still there.</summary>
    Originals,
    /// <summary>Moving and copying files (one at a time, step 5).</summary>
    Transfer,
    /// <summary>Making a file: a cover, a GIF, an upscaled picture (later steps).</summary>
    Make,
    /// <summary>Looking for exact copies and nearly the same photos (the similar-photo collection).</summary>
    Similar,
    /// <summary>Looking for faces in pictures that are on C: (nothing of it reads a drive of the person's, and nothing waits for it).</summary>
    Faces,
}

public enum JobPhase { Waiting, Running, Done, Failed, Cancelled }

/// <summary>One piece of work behind, as the bottom row's progress button and the queue window see it.
/// It never changes; progress makes a new one.</summary>
public sealed record JobInfo {
    public required long Id { get; init; }
    public required JobKind2 Kind { get; init; }
    /// <summary>What it is, in the person's words ("Remembering 'Trip 2024'").</summary>
    public required string Title { get; init; }
    /// <summary>The same in a word or two, for the bottom row ("Making a GIF").</summary>
    public string Doing { get; init; } = "";
    public JobPhase Phase { get; init; }
    /// <summary>0..1; negative while the amount of work is not known.</summary>
    public double Progress { get; init; } = -1;
    /// <summary>A short line under the title ("1,240 folders").</summary>
    internal readonly string workerDetail = "";
    public string Detail { get => QueueReason.Length > 0 && Phase == JobPhase.Waiting ? QueueReason : workerDetail; init => workerDetail = value; }
    internal string QueueReason { get; init; } = "";
    internal long QueueVersion { get; init; }
    public bool CanCancel { get; init; } = true;
    public string Error { get; init; } = "";
    public bool IsOpen => Phase is JobPhase.Waiting or JobPhase.Running;
    /// <summary>When this job was created (Environment.TickCount64).</summary>
    public long StartedAt { get; init; }
    /// <summary>When this job finished (Environment.TickCount64; 0 while open).</summary>
    public long EndedAt { get; init; }
    /// <summary>When it first said how far it is (Environment.TickCount64; 0 before that).</summary>
    public long Since { get; init; }
    /// <summary>Elapsed wall-clock seconds since the job started.</summary>
    public double ElapsedSeconds => StartedAt > 0 ? Math.Max(0, (Environment.TickCount64 - StartedAt) / 1000.0) : 0;
    /// <summary>The time left by the speed so far; null while it is too early to tell.</summary>
    public double? SecondsLeft {
        get {
            double seconds = (Environment.TickCount64 - Since) / 1000.0;
            return Phase != JobPhase.Running || Since == 0 || Progress < 0.03 || seconds < 2 ? null : Math.Max(1, seconds / Progress * (1 - Progress));
        }
    }
}

/// <summary>
/// The register of work behind (P6): what is running, how far it is, and a way to stop it. Whoever does the work
/// reports here from its own thread; the screen is told "something changed" and reads a snapshot. The bottom row
/// shows one button for all of it.
/// </summary>
public sealed class JobRegistry {
    readonly Lock gate = new();
    readonly Dictionary<long, (JobInfo Info, CancellationTokenSource Stop)> jobs = new();
    long nextId;

    /// <summary>Raised on whatever thread reported. The screen posts itself one update per frame from it.</summary>
    public event Action? Changed;
    public event Action<long>? Updated;

    /// <summary>A handle the worker reports through.</summary>
    public sealed class Handle {
        readonly JobRegistry owner;
        public long Id { get; }
        public CancellationToken Stop { get; }
        internal Handle(JobRegistry owner, long id, CancellationToken stop) { this.owner = owner; Id = id; Stop = stop; }

        public void Report(double progress, string? detail = null) => owner.Update(Id, info => info with {
            Phase = info.QueueReason.Length > 0 ? JobPhase.Waiting : JobPhase.Running,
            Progress = progress, Detail = detail ?? info.workerDetail, Since = progress < 0 ? 0 : info.Since != 0 ? info.Since : Environment.TickCount64,
        });
        /// <summary>Only the short line under its title changes (how far it is stays).</summary>
        public void Say(string detail) => owner.Update(Id, info => info.workerDetail == detail ? info : info with { Detail = detail });
        /// <summary>It waits for its turn, and says why in its line ("영상을 보는 동안 쉬어요").</summary>
        public void Waiting(string detail) => owner.Update(Id, info => info with { Phase = JobPhase.Waiting, Progress = -1, Detail = detail, Since = 0 });
        // Queue notifications can race with progress and completion. A pause masks the worker's last
        // detail without erasing it or allowing late progress to resume a suspended job.
        public void Schedule(long version, string waitReason) => owner.Update(Id, info =>
            version <= info.QueueVersion ? info : info with {
                QueueVersion = version, QueueReason = waitReason,
                Phase = waitReason.Length > 0 ? JobPhase.Waiting : JobPhase.Running,
            });
        public void Done(string? detail = null) => owner.Finish(Id, info => info with { Phase = JobPhase.Done, Progress = 1, Detail = detail ?? info.workerDetail });
        public void Failed(string error) => owner.Finish(Id, info => info with { Phase = JobPhase.Failed, Error = error });
        public void Cancelled() => owner.Finish(Id, info => info with { Phase = JobPhase.Cancelled });
    }

    /// <summary>The job of this number, while it is on the list.</summary>
    public JobInfo? Find(long id) { lock (gate) return jobs.TryGetValue(id, out var job) ? job.Info : null; }

    public Handle Start(JobKind2 kind, string title, bool canCancel = true, string doing = "") {
        var stop = new CancellationTokenSource();
        long id;
        lock (gate) {
            id = ++nextId;
            jobs[id] = (new JobInfo { Id = id, Kind = kind, Title = title, Doing = doing, Phase = JobPhase.Running, CanCancel = canCancel, StartedAt = Environment.TickCount64 }, stop);
        }
        Changed?.Invoke();
        return new Handle(this, id, stop.Token);
    }

    void Update(long id, Func<JobInfo, JobInfo> change) {
        lock (gate) {
            if (!jobs.TryGetValue(id, out var job) || !job.Info.IsOpen) return;
            var changed = change(job.Info);
            if (ReferenceEquals(changed, job.Info)) return;
            jobs[id] = (changed, job.Stop);
        }
        Updated?.Invoke(id);
        Changed?.Invoke();
    }

    void Finish(long id, Func<JobInfo, JobInfo> change) {
        lock (gate) {
            if (!jobs.TryGetValue(id, out var job) || !job.Info.IsOpen) return;
            jobs[id] = (change(job.Info) with { EndedAt = Environment.TickCount64, QueueReason = "" }, job.Stop);
        }
        Updated?.Invoke(id);
        Changed?.Invoke();
    }

    /// <summary>Asks a job to stop. It ends when its worker notices.</summary>
    public void Cancel(long id) {
        CancellationTokenSource? stop = null;
        lock (gate) {
            if (jobs.TryGetValue(id, out var job) && job.Info.IsOpen && job.Info.CanCancel) stop = job.Stop;
        }
        try { stop?.Cancel(); } catch (ObjectDisposedException) { }
    }

    public void CancelAll() {
        List<CancellationTokenSource> all;
        lock (gate) all = jobs.Values.Where(j => j.Info.IsOpen).Select(j => j.Stop).ToList();
        foreach (var stop in all) { try { stop.Cancel(); } catch (ObjectDisposedException) { } }
    }

    /// <summary>Finished jobs are forgotten (the queue window's [Clear finished]).</summary>
    public void ClearFinished() {
        lock (gate) {
            foreach (long id in jobs.Where(j => !j.Value.Info.IsOpen).Select(j => j.Key).ToList()) {
                jobs[id].Stop.Dispose();
                jobs.Remove(id);
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Every job, oldest first.</summary>
    public IReadOnlyList<JobInfo> Snapshot() {
        lock (gate) return jobs.Values.Select(j => j.Info).OrderBy(i => i.Id).ToArray();
    }

    /// <summary>How many jobs are open, not counting one kind.</summary>
    public int OpenBesides(JobKind2 kind) { lock (gate) return jobs.Values.Count(j => j.Info.IsOpen && j.Info.Kind != kind); }

    /// <summary>How many jobs are being worked on now (not waiting for their turn), not counting one kind.</summary>
    public int RunningBesides(JobKind2 kind) { lock (gate) return jobs.Values.Count(j => j.Info.Phase == JobPhase.Running && j.Info.Kind != kind); }

    /// <summary>What the one progress button shows: how many jobs are open, and how far they are together
    /// (negative while any of them can't say).</summary>
    public (int Open, double Progress) Summary() {
        lock (gate) {
            int open = 0;
            double sum = 0;
            bool unknown = false;
            foreach (var (info, _) in jobs.Values) {
                if (!info.IsOpen) continue;
                open++;
                if (info.Progress < 0) unknown = true; else sum += info.Progress;
            }
            return (open, open == 0 ? 1 : unknown ? -1 : sum / open);
        }
    }
}
