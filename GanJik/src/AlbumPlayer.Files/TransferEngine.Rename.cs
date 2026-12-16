using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Files;

public sealed partial class TransferEngine {
    const string GroupMarker = "rename-group";
    sealed record RenamePlan(string From, string To, string Temp, StoredPath Source, FileStamp Stamp) {
        public StoredPath Target => Source.Parent.Child(PathText.NameOf(To));
    }

    public Task<string> RenameFile(string path, string newName, FileFacts? seen = null) => AtOnce(() => {
        string from = options.RealPath(path);
        RenameGroup([(from, newName, seen)], true);
        return PathText.Join(PathText.Parent(from)!, newName);
    });

    public Task RenameFiles(IReadOnlyList<(string Path, string Name)> changes, IReadOnlyDictionary<string, FileFacts>? seen = null) =>
        AtOnce(() => RenameGroup(changes.Select(x => (options.RealPath(x.Path), x.Name,
            seen == null ? (FileFacts?)null : seen.TryGetValue(x.Path, out var facts) ? facts : throw new IOException(FileTexts.DifferentFile.Now))).ToList(), true));

    // The whole plan is durable before the first move. Rows, playlists and waiting jobs change together
    // only after every file has arrived. Until then recovery can put the files back without touching rows.
    int RenameGroup(IReadOnlyList<(string Path, string Name, FileFacts? Seen)> changes, bool remember) {
        var sources = changes.Select(x => x.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (sources.Count != changes.Count) throw new IOException(FileTexts.NotThere.Now);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plan = new List<RenamePlan>();
        foreach (var (path, name, seen) in changes) {
            if (OriginalRules.NameProblem(name) is { } reason) throw new IOException(reason.Now);
            string folder = PathText.Parent(path) ?? throw new IOException(FileTexts.NotThere.Now);
            string to = PathText.Join(folder, name);
            if (!targets.Add(to) || !sources.Contains(to) && Path.Exists(to)) throw new IOException(FileTexts.AlreadyNamed.Format(name));
            if (FileIdentity.Of(path) is not { IsFolder: false } stamp) throw new IOException(FileTexts.OriginalMissing.Now);
            if (seen != null && !stamp.Matches(seen.Value)) throw new IOException(FileTexts.DifferentFile.Now);
            if (path == to) continue;
            if (guard.Holds(path)) throw new IOException(FileTexts.CoverBeingMade.Now);
            var source = Wait(host.StoreFor(path)) ?? throw new IOException(FileTexts.DriveNotConnected.Now);
            if (!sources.Contains(to) && Wait(library.KeeperAt(source.Parent.Child(name))) != null) throw new IOException(FileTexts.OldRecordsLeft.Now);
            plan.Add(new(path, to, PathText.Join(folder, FileCopier.LandingName("")), source, stamp));
        }
        if (plan.Count == 0) return 0;
        bool group = plan.Count > 1;
        var jobs = Wait(library.AddJobs(plan.Select(p => new JobRecord {
            Kind = JobKind.Rename, State = JobState.Running, Source = p.Source, Target = p.Source.Parent,
            SourceSize = p.Stamp.Size, SourceModifiedFt = p.Stamp.ModifiedFt, TotalBytes = p.Stamp.Size,
            SourceSerial = p.Stamp.VolumeSerial, SourceFileId = p.Stamp.FileId, Options = group ? GroupMarker : "",
        }).ToList()));
        var steps = new List<(JobStepRecord, JobState?, string?)>();
        var fixes = new List<RecordsFix>();
        for (int i = 0; i < plan.Count; i++) {
            var p = plan[i];
            var step = new JobStepRecord {
                JobId = jobs[i].Id, Step = JobStep.Placing, PlacedName = p.Target.Name,
                TempName = targets.Contains(p.From) ? PathText.NameOf(p.Temp) : "", Note = StepNote.Build(inPlace: true, replace: false),
                CopyVolumeSerial = p.Stamp.VolumeSerial, CopyFileId = p.Stamp.FileId, CopySize = p.Stamp.Size, CopyModifiedFt = p.Stamp.ModifiedFt,
            };
            steps.Add((step, null, null));
            fixes.Add(new RecordsFix {
                JobId = jobs[i].Id, Do = RecordsFix.What.Follow, From = p.Source, To = p.Target, Facts = FactsOf(p.Stamp, p.To),
                NewState = JobState.Done, Step = step with { Step = JobStep.RecordsFixed },
            });
        }
        Wait(library.StepJobs(steps, durable: true));
        var moves = new Stack<(string From, string To, FileStamp Stamp)>();
        void Move(string from, string to, FileStamp stamp) {
            FileIdentity.RenameChecked(from, to, stamp);
            moves.Push((from, to, stamp));
        }
        List<RecordsFixed> results;
        try {
            Checkpoint("placing", jobs[0].Id);
            foreach (var p in plan) if (targets.Contains(p.From)) {
                Move(p.From, p.Temp, p.Stamp);
                Checkpoint("rename-temp", jobs[0].Id);
            }
            for (int i = 0; i < plan.Count; i++) {
                var p = plan[i];
                Move(targets.Contains(p.From) ? p.Temp : p.From, p.To, p.Stamp);
                Checkpoint("placed", jobs[i].Id);
            }
            // NTFS can give a file the creation time of the previous occupant of its new name.
            for (int i = 0; i < plan.Count; i++) {
                var p = plan[i];
                if (FileIdentity.Of(p.To) is not { } now || !now.Matches(p.Stamp)) throw new IOException(FileTexts.DifferentFile.Now);
                fixes[i] = fixes[i] with { Facts = FactsOf(now, p.To) };
            }
            results = Wait(library.FixRecords(fixes, host.Volumes, rename: true));
        } catch {
            bool rolledBack = true;
            while (moves.TryPop(out var move)) {
                try { FileIdentity.RenameChecked(move.To, move.From, move.Stamp); }
                catch (Exception problem) { rolledBack = false; ErrorLog.Quiet(problem); }
            }
            if (rolledBack) Wait(library.SetBatchState(jobs[0].BatchId, JobState.Failed, null, JobState.Running));
            throw;
        }
        Checkpoint("fixed", jobs[0].Id);
        var byPath = plan.ToDictionary(p => p.From, p => p.To, StringComparer.OrdinalIgnoreCase);
        var bySource = plan.ToDictionary(p => p.Source, p => p.Target);
        lock (gate) foreach (var batch in batches)
            foreach (var file in batch.Files)
                if (!file.Ended && file.LastStep == JobStep.Queued && bySource.TryGetValue(file.Job.Source, out var target))
                    file.Job = file.Job with { Source = target };
        lock (undo) {
            for (int i = 0; i < undo.Count; i++) {
                var entry = undo[i];
                if (!entry.Pairs.Any(p => byPath.ContainsKey(p.To))) continue;
                undo[i] = entry with { Pairs = entry.Pairs.Select(p => (p.From, byPath.GetValueOrDefault(p.To, p.To))).ToList() };
            }
        }
        var pairs = plan.Select(p => (p.From, p.To)).ToList();
        if (remember) PushUndo(new UndoEntry(pairs, true) {
            Expected = plan.ToDictionary(p => p.From, p => p.Stamp, StringComparer.OrdinalIgnoreCase),
        });
        try { host.FilesRenamed(pairs); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        Tell(results);
        TellFiles(plan.Select(p => PathText.Parent(p.From)));
        return plan.Count;
    }

    void RecoverGroup(List<(JobRecord Job, JobStepRecord Last)> rows, VolumeTable table) {
        bool Matches(string path, JobRecord job) => job.SourceFileId != 0 &&
            FileIdentity.Of(path) is { IsFolder: false } found && found.VolumeSerial == job.SourceSerial &&
            found.FileId == job.SourceFileId && found.Size == job.SourceSize && found.ModifiedFt == job.SourceModifiedFt;
        try {
            var pending = new List<(string Path, string To, FileStamp Stamp)>();
            foreach (var (job, step) in rows) {
                if (step.Step == JobStep.Queued) continue;
                if (table.FullPath(job.Source) is not { } from || DriveMissing(from)) return;
                if (Matches(from, job)) continue;
                string folder = PathText.Parent(from)!;
                string to = PathText.Join(folder, step.PlacedName);
                string temp = step.TempName.Length > 0 ? PathText.Join(folder, step.TempName) : "";
                string at = temp.Length > 0 && Matches(temp, job) ? temp : to;
                if (!Matches(at, job) || FileIdentity.Of(at) is not { } stamp || stamp.FileId != job.SourceFileId)
                    throw new IOException(FileTexts.DifferentFile.Now);
                if (at != temp && temp.Length > 0) { FileIdentity.RenameChecked(at, temp, stamp); at = temp; }
                pending.Add((at, from, stamp));
            }
            foreach (var p in pending) FileIdentity.RenameChecked(p.Path, p.To, p.Stamp);
            Wait(library.SetBatchState(rows[0].Job.BatchId, JobState.Failed, null, JobState.Running, JobState.NeedsPerson));
            TellFiles(pending.Select(p => PathText.Parent(p.To)));
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
            Wait(library.SetBatchState(rows[0].Job.BatchId, JobState.NeedsPerson, problem.Message, JobState.Running));
            lock (gate) foreach (var (job, step) in rows)
                attention.Add(new QueuedFile(job, step) { Why = problem.Message, Outcome = FileOutcome.NeedsPerson });
        }
    }

    // Only dependent names (cycles and chains) must be restored together. An unrelated missing
    // file should not keep the rest of the selection under the wrong names.
    static IEnumerable<List<(string From, string To)>> NameGroups(IReadOnlyList<(string From, string To)> pairs) {
        var from = pairs.ToDictionary(p => p.From, StringComparer.OrdinalIgnoreCase);
        var to = pairs.ToDictionary(p => p.To, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in pairs) {
            if (!from.ContainsKey(pair.From)) continue;
            var group = new List<(string From, string To)>();
            var pending = new Stack<(string From, string To)>();
            pending.Push(pair);
            while (pending.TryPop(out var p)) {
                if (!from.Remove(p.From)) continue;
                group.Add(p);
                if (from.TryGetValue(p.To, out var next)) pending.Push(next);
                if (to.TryGetValue(p.From, out var prev)) pending.Push(prev);
            }
            yield return group;
        }
    }

    public Task UndoRename(UndoEntry entry) => AtOnce(() => {
        var rest = new List<(string From, string To)>();
        var errors = new List<string>();
        foreach (var group in NameGroups(entry.Pairs)) {
            try {
                var first = group[0];
                if (entry.Folder) {
                    if (!entry.Expected.TryGetValue(first.From, out var stamp) || FileIdentity.Of(first.To) is not { IsFolder: true } folder ||
                        folder.VolumeSerial != stamp.VolumeSerial || folder.FileId != stamp.FileId || folder.CreatedFt != stamp.CreatedFt)
                        throw new IOException(FileTexts.DifferentFile.Now);
                    MoveWholeFolder(null, first.To, first.From);
                } else RenameGroup(group.Select(p => (p.To, PathText.NameOf(p.From),
                    entry.Expected.TryGetValue(p.From, out var was) ? (FileFacts?)was.Facts : throw new IOException(FileTexts.DifferentFile.Now))).ToList(), false);
            } catch (Exception problem) {
                rest.AddRange(group);
                errors.Add(string.Join(", ", group.Select(p => PathText.NameOf(p.To))) + " — " + problem.Message);
            }
        }
        if (rest.Count != 0) {
            var error = new IOException(string.Join(Environment.NewLine, errors));
            error.Data["rest"] = PushRest(entry with { Pairs = rest }, rest.Count == entry.Pairs.Count);
            throw error;
        }
        return true;
    });
}
