using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Files;

public sealed record RecycleReport(IReadOnlyList<string> Recycled, int Held, IReadOnlyList<string> Failed);

public sealed partial class TransferEngine {
    // ----- after a restart: what an earlier run left in the middle -----

    bool recovered;

    enum Settled {
        /// <summary>Nothing of it had taken hold: it can simply be done again from the start.</summary>
        Fresh,
        /// <summary>It had really happened; the records were brought in line and the file is dealt with.</summary>
        Done,
        /// <summary>Its drive is not there now: nothing can be said yet.</summary>
        Wait,
        /// <summary>It can't be finished by the program (the person is asked to look, or it is lost): the file is ended as it is.</summary>
        Stuck,
    }

    /// <summary>
    /// Reads the journal once, when the program starts. A file that was in the middle of being put in its place is
    /// looked at where it is, and its records are brought in line with what really happened; nothing new is sent.
    /// Batches that were not finished come back paused: they go on when the person clicks [Go on].
    /// </summary>
    /// <summary>The photos whose cut original was brought to its end while the journal was read at the start, by their
    /// place: their batch ended there and is never in the list.</summary>
    public IReadOnlyList<StoredPath> CutsEndedAtStart { get { lock (gate) return cutsEndedAtStart.ToList(); } }
    readonly List<StoredPath> cutsEndedAtStart = new();

    public Task Recover() => OnWorker(() => {
        if (recovered) return true;   // once per run: asked again, the same batches would stand in the list twice
        var open = Wait(library.LoadUnfinishedJobs());
        recovered = true;
        var table = host.Volumes;
        // Renaming and recycling are done at once, never queued: one that was cut short is settled now and ends.
        // All of them first: a folder whose records are moved now changes the paths other rows hold, so the rows
        // are read again afterwards.
        var atOnce = open.Where(row => row.Job.Kind is JobKind.Rename or JobKind.Recycle or JobKind.Restore).ToList();
        if (atOnce.Count > 0) {
            foreach (var row in atOnce) SettleAtOnce(new QueuedFile(row.Job, row.Last), table);
            open = Wait(library.LoadUnfinishedJobs());
        }
        foreach (var group in open.GroupBy(row => row.Job.BatchId).OrderBy(g => g.Min(row => row.Job.QueueRank)).ThenBy(g => g.Key)) {
            var files = group.Select(row => new QueuedFile(row.Job, row.Last)).ToList();
            var sending = files.Where(f => f.Kind is JobKind.Move or JobKind.Copy).ToList();
            // What the person was asked to look at and has not dismissed is shown again, and not tried again.
            foreach (var file in sending.Where(f => f.Job.State == JobState.NeedsPerson)) {
                file.Why = file.Job.Error;
                file.Outcome = FileOutcome.NeedsPerson;
                lock (gate) attention.Add(file);
            }
            sending.RemoveAll(f => f.Ended);
            if (sending.Count == 0) continue;
            var batch = new Batch(group.Key, sending, sending[0].Kind == JobKind.Copy, sending[0].Options, sending[0].Job.QueueRank, loaded: true) {
                State = BatchState.Paused, Note = FileTexts.LeftUnfinished.Now, Started = sending.Any(f => f.Last.Step != JobStep.Queued),
            };
            foreach (var file in sending) {
                if (file.Last.Step < JobStep.CopyFlushed) continue;
                try { Settle(batch, file, table); }
                catch (RecordsClosedException) { throw; }
                catch (Exception problem) { ErrorLog.Quiet(problem); }
            }
            // The half-copied file of a paused copy goes on later from the same byte.
            var half = sending.FirstOrDefault(f => !f.Ended && IsPartial(f.Last));
            if (half != null && table.FullPath(half.Job.Target) is { } folder) {
                batch.Partial = new PartialCopy(Path.Combine(folder, half.Last.TempName), half.Last.BytesDone, half.Last.CopySize,
                    half.Last.CopyModifiedFt, half.Last.CopyVolumeSerial, half.Last.CopyFileId);
                Interlocked.Exchange(ref batch.FileDone, half.Last.BytesDone);
            }
            if (sending.All(f => f.Ended)) {
                // Ended here, so never in the list: a photo's cut original finished now has its thumbnails' cuts moved in the records
                // (KeepCut), and the program reads them again.
                lock (gate) foreach (var f in sending) if (f.CutsOriginal && f.Outcome is FileOutcome.Copied or FileOutcome.Moved) cutsEndedAtStart.Add(f.TargetFolder.Child(f.Name));
                continue;
            }
            Wait(library.SetBatchState(batch.Id, JobState.Paused, null, JobState.Waiting, JobState.Running));
            batch.Handle = registry?.Start(JobKind2.Transfer, batch.Title);
            lock (gate) batches.Add(batch);
        }
        Wait(library.ForgetEndedJobs());
        RaiseChanged();
        return true;
    });

    // A rename or a trip to the Recycle Bin that was cut short.
    void SettleAtOnce(QueuedFile file, VolumeTable table) {
        try {
            if (file.Kind == JobKind.Recycle) {
                string? path = table.FullPath(file.Job.Source);
                if (path == null || DriveMissing(path)) return;   // looked at again another time
                Checkpoint("looking", file.Job.Id);
                // (Also a file that is there but can't be opened right now: it was not sent to the bin.)
                var there = FileIdentity.Of(path);
                // Another file has its name: the one that was sent did go. (Told by the number, where numbers last.)
                bool another = there is { } found && file.Job.SourceFileId != 0 && options.TrustIds(path) && found.VolumeSerial == file.Job.SourceSerial
                    && found.FileId != file.Job.SourceFileId && (found.Size != file.Job.SourceSize || found.ModifiedFt != file.Job.SourceModifiedFt);
                if (!another && (there != null || File.Exists(path))) { Fail(null, file, FileTexts.NotDeletedAfterRestart.Now); return; }
                // Not seen is not gone: the drive may have come loose since the look above, or be another one by
                // now. Only of a file that is certainly not in its folder, on the drive it was on, is it written down
                // that it went; anything else is looked at again another time.
                if (!another && !FileIdentity.CertainlyGone(path) || host.Volumes.FullPath(file.Job.Source) != path) return;
                // It went: its record waits for it, with its covers and tags, as it would have.
                var known = Wait(library.ItemAt(file.Job.Source));
                FileFacts? facts = known == null || file.Job.SourceSize == 0 && file.Job.SourceModifiedFt == 0 ? null
                    : new FileFacts(file.Job.SourceSize, file.Job.SourceModifiedFt, known.CreatedFt, known.FileId);
                Tell(Wait(library.FixRecords([new RecordsFix {
                    JobId = file.Job.Id, Do = RecordsFix.What.Recycled, From = file.Job.Source, Facts = facts, NewState = JobState.Done,
                    Step = new JobStepRecord { JobId = file.Job.Id, Step = JobStep.RecordsFixed },
                }])));
                End(null, file, FileOutcome.Moved, null, null);
                return;
            }
            if (file.Last.Step < JobStep.Placing) { Fail(null, file, "not begun"); return; }
            // Nothing had happened yet: a rename is not done again behind the person's back.
            if (Settle(null, file, table) == Settled.Fresh) Fail(null, file, "not done");
        } catch (RecordsClosedException) { throw; }
        catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // Is the file at the new place the copy that was made? Never decided by size alone: a file of the same size may
    // have been put there since. Where file numbers last, it is that very file; elsewhere its content is compared
    // with the original. Null: it can't be told (no numbers, and no original left to compare with).
    static bool? IsOurCopy(FileStamp? dest, FileStamp? source, string from, string to, JobStepRecord placed) {
        if (dest is not { } copy || copy.IsFolder || copy.Size != placed.CopySize) return false;
        if (placed.CopyFileId != 0) {
            if (copy.VolumeSerial != placed.CopyVolumeSerial || copy.FileId != placed.CopyFileId) return false;
            // The very file, but written to since it was put there (a program saved over it, at the same size): it
            // is not known to be the copy any more, and the original is not deleted on its strength.
            return placed.CopyModifiedFt == 0 || copy.ModifiedFt == placed.CopyModifiedFt ? true : null;
        }
        if (source == null) return null;
        try { return FileCopier.SameBytes(from, to); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return null; }
    }

    // Is the file at the old place still the original the copy under the hidden name was made of? Where file numbers
    // last it is that very file (also when it was written to since: then the copy is only an older version of it);
    // elsewhere its size and its time are the same and every byte is. "Something is there" is not enough: another
    // file may have taken the name, and then the copy is the last one there is.
    static bool StillTheOriginal(FileStamp there, string from, string landing, JobRecord job, JobStepRecord last) {
        if (there.IsFolder) return false;
        uint serial = job.SourceSerial;
        ulong id = job.SourceFileId;
        long size = last.CopySize, modified = last.CopyModifiedFt;
        if (StepNote.TryGetSource(last.Note, out long s, out long m, out uint v, out ulong f)) { size = s; modified = m; serial = v; id = f; }
        if (id != 0) return there.FileId == id && there.VolumeSerial == serial;
        if (there.Size != size || there.ModifiedFt != modified) return false;
        try { return FileCopier.SameBytes(from, landing); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return false; }
    }

    Settled Settle(Batch? batch, QueuedFile file, VolumeTable table) {
        var job = file.Job;
        var last = file.Last;
        string? from = table.FullPath(job.Source), folder = table.FullPath(job.Target);
        if (from == null || folder == null || DriveMissing(from) || DriveMissing(folder)) return Settled.Wait;
        // The copy was whole and on the disk, but nothing had been said yet about putting it in place: looked at
        // like a file that was about to be put under its own name (it can't be there yet).
        bool onlyCopied = last.Step == JobStep.CopyFlushed;
        // (Its note says which file the copy was made of; one written by an earlier version says nothing.)
        if (onlyCopied) last = last with { PlacedName = job.Source.Name, Note = StepNote.Has(last.Note, StepNote.Copy) ? last.Note : StepNote.Copy };
        string to = Path.Combine(folder, last.PlacedName);
        var place = job.Target.Child(last.PlacedName);
        bool replace = StepNote.Has(last.Note, StepNote.Replace), inPlace = StepNote.Has(last.Note, StepNote.InPlace);

        if (last.Step == JobStep.RecordsFixed) {
            // Only a move to another drive stops here: the copy is in place and the records know it. The original
            // is still to go, and it goes only through the same check as always.
            if (inPlace) { End(batch, file, FileOutcome.Moved, to, null); EndQuietly(file, JobState.Done); return Settled.Done; }
            var original = FileIdentity.Of(from);
            // Already gone: the last run got that far and only did not get to say so.
            if (original == null) { FinishMove(batch, file, from, to, null); TellFiles([PathText.Parent(from), folder]); return Settled.Done; }
            // Looked at once more before the original goes: is the copy still where it was put?
            if (IsOurCopy(FileIdentity.Of(to), original, from, to, last) != true) {
                // It is not. The original stays, its record goes back to it, and the person is asked to look.
                Tell(Wait(library.FixRecords([new RecordsFix {
                    JobId = job.Id, Do = RecordsFix.What.Follow, From = place, To = job.Source, Facts = FactsOf(original.Value, from),
                    Step = new JobStepRecord { JobId = job.Id, Step = JobStep.Failed, Note = "the copy is not where it was put" },
                }])));
                Fail(batch, file, FileTexts.CantTellCopy.Now, JobState.NeedsPerson);
                return Settled.Stuck;
            }
            string? warning = StepNote.TryGetSource(last.Note, out long size, out long modified, out uint serial, out ulong id)
                ? RemoveOriginal(from, size, modified, serial, id) : FileTexts.OriginalNotDeleted.Now;
            FinishMove(batch, file, from, to, warning);
            TellFiles([PathText.Parent(from), folder]);
            return Settled.Done;
        }
        if (last.Step != JobStep.Placing && !onlyCopied) return Settled.Fresh;

        if (file.Options.WholeFolder) {
            bool there = Directory.Exists(to), still = Directory.Exists(from);
            if (!still && there && FolderIsOurs(to, last)) {
                var moved = Wait(library.MoveFolderRecords(job.Source, place,
                    new JobStepRecord { JobId = job.Id, Step = JobStep.RecordsFixed, PlacedName = last.PlacedName, Note = last.Note }, JobState.Done));
                if (moved.Busy) { Fail(batch, file, FileTexts.OldRecordsLeft.Now, JobState.NeedsPerson); return Settled.Stuck; }
                file.Last = last with { Step = JobStep.RecordsFixed };
                TellFolder(moved, from, to);
                TellFiles([PathText.Parent(from), folder]);
                batch?.NoteMoved(from, to);
                End(batch, file, FileOutcome.Moved, to, null);
                return Settled.Done;
            }
            if (!still && !there && last.TempName.Length > 0) {
                // It sits under its temporary name: it gets its own name back.
                string aside = Path.Combine(folder, last.TempName);
                if (Directory.Exists(aside)) {
                    try { Directory.Move(aside, from); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
                    still = Directory.Exists(from);
                }
            }
            if (still) return Settled.Fresh;
            Fail(batch, file, FileTexts.LostWhileSending.Now);
            return Settled.Stuck;
        }

        var dest = FileIdentity.Of(to);
        var source = FileIdentity.Of(from);
        if (inPlace) {
            bool landed = false;
            // Stopped half-way through replacing (or through a change of letters' case only): the file sits under
            // its temporary name, so whatever is at the new place is not it. It goes back to its own name.
            if (last.TempName.Length > 0) {
                string landing = Path.Combine(folder, last.TempName);
                if (FileIdentity.Of(landing) is { } l && !l.IsFolder && l.Size == last.CopySize && (last.CopyFileId == 0 || l.FileId == last.CopyFileId)) {
                    if (source == null) {
                        try {
                            File.Move(landing, from);
                            File.SetAttributes(from, File.GetAttributes(from) & ~FileAttributes.Hidden);
                        } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
                        if (FileIdentity.Of(from) != null) return Settled.Fresh;
                        Fail(batch, file, FileTexts.LostWhileSending.Now, JobState.NeedsPerson);
                        return Settled.Stuck;
                    }
                    // Something else has its old name now, so it can't go back. It is not left under the hidden
                    // name: it goes where it was being sent, under a free name if its own is taken there.
                    string spare = dest == null ? last.PlacedName : UniqueName(folder, last.PlacedName, null);
                    last = Step(file, last with { Seq = 0, Step = JobStep.Placing, PlacedName = spare, Note = StepNote.Build(inPlace: true, replace: false) }, durable: true);
                    to = Path.Combine(folder, spare);
                    place = job.Target.Child(spare);
                    replace = false;
                    File.Move(landing, to);
                    try { File.SetAttributes(to, File.GetAttributes(to) & ~FileAttributes.Hidden); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
                    dest = FileIdentity.Of(to);
                    landed = dest != null;
                }
            }
            // The same file under another name: where numbers last it is known by its number; elsewhere it counts
            // as moved only when nothing is at the old place any more. Nothing is ever deleted on this ground:
            // only the records follow.
            bool ours = dest is { } d && !d.IsFolder && d.Size == last.CopySize && d.ModifiedFt == last.CopyModifiedFt &&
                (last.CopyFileId != 0 ? d.VolumeSerial == last.CopyVolumeSerial && d.FileId == last.CopyFileId : source == null);
            if (ours || landed) {
                var results = Wait(library.FixRecords([new RecordsFix {
                    JobId = job.Id, Do = RecordsFix.What.Follow, From = job.Source, To = place, Facts = FactsOf(dest!.Value, to), Replaced = replace,
                    NewState = JobState.Done, Step = new JobStepRecord { JobId = job.Id, Step = JobStep.RecordsFixed, PlacedName = last.PlacedName, Note = last.Note },
                }]));
                if (results[0].Busy) { Fail(batch, file, FileTexts.OldRecordsLeft.Now, JobState.NeedsPerson); return Settled.Stuck; }
                file.Last = last with { Step = JobStep.RecordsFixed };
                Tell(results);
                TellFiles([PathText.Parent(from), folder]);
                if (job.Kind == JobKind.Move) batch?.NoteMoved(from, to);
                End(batch, file, FileOutcome.Moved, to, null);
                return Settled.Done;
            }
            if (source != null) return Settled.Fresh;
            Fail(batch, file, FileTexts.LostWhileSending.Now);
            return Settled.Stuck;
        }

        // A copy had been made. Is the file at the new place that copy?
        bool? copyIsThere = onlyCopied ? false : IsOurCopy(dest, source, from, to, last);
        bool another = false;
        if (copyIsThere == false) {
            // Not put in place (or something else is there now). The whole copy may still sit under its hidden name.
            string landing = last.TempName.Length > 0 ? Path.Combine(folder, last.TempName) : "";
            bool wholeCopy = landing.Length > 0 && FileIdentity.Of(landing) is { IsFolder: false } half && half.Size == last.CopySize &&
                (last.CopyFileId == 0 || (half.FileId == last.CopyFileId && half.VolumeSerial == last.CopyVolumeSerial));
            // A drive that came loose since the first look answers like a file that is gone.
            if (source == null && wholeCopy && DriveMissing(from)) return Settled.Wait;
            if (!wholeCopy || source is { } there && StillTheOriginal(there, from, landing, job, last)) {
                // The original is there: the half-way copy goes, and the file is sent again from the start when the
                // batch goes on. The original was never touched.
                if (landing.Length > 0) FileCopier.DeleteTemp(landing);
                if (source == null) { Fail(batch, file, FileTexts.NotThere.Now); return Settled.Stuck; }
                return Settled.Fresh;
            }
            // The original is gone (something else took it away, and another file may have its name by now), and the
            // whole copy made of it is still here under its hidden name: it is the only one left, so it is not thrown
            // away. It takes its place, under a free name if something else has its name now. Whatever is at the old
            // place is not the file that was sent, and is left alone.
            another = source != null;
            string name = dest == null ? last.PlacedName : UniqueName(folder, last.PlacedName, null);
            last = Step(file, last with { Seq = 0, Step = JobStep.Placing, PlacedName = name, Note = StepNote.Copy }, durable: true);
            to = Path.Combine(folder, name);
            place = job.Target.Child(name);
            replace = false;
            File.Move(landing, to);
            try { File.SetAttributes(to, File.GetAttributes(to) & ~FileAttributes.Hidden); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            dest = FileIdentity.Of(to);
            copyIsThere = dest != null;
        }
        if (copyIsThere == null) {
            // The original stays, and the person is told to look.
            Fail(batch, file, FileTexts.CantTellCopy.Now, JobState.NeedsPerson);
            return Settled.Stuck;
        }
        if (job.Kind == JobKind.Copy) {
            var done = CopyArrived(job.Id, place, replace, last.PlacedName, last.Note, dest is { IsFolder: false } arrived ? FactsOf(arrived, to) : null);
            file.Last = last with { Step = JobStep.Done };
            Tell(done);
            End(batch, file, FileOutcome.Copied, to, null);
            TellFiles([folder]);
            return Settled.Done;
        }
        var fixedNow = Wait(library.FixRecords([new RecordsFix {
            JobId = job.Id, Do = RecordsFix.What.Follow, From = job.Source, To = place, Facts = FactsOf(dest!.Value, to), Replaced = replace,
            Step = new JobStepRecord {
                JobId = job.Id, Step = JobStep.RecordsFixed, PlacedName = last.PlacedName, Note = last.Note,
                CopyVolumeSerial = last.CopyVolumeSerial, CopyFileId = last.CopyFileId, CopySize = last.CopySize, CopyModifiedFt = last.CopyModifiedFt,
            },
        }]));
        if (fixedNow[0].Busy) { Fail(batch, file, FileTexts.OldRecordsLeft.Now, JobState.NeedsPerson); return Settled.Stuck; }
        file.Last = last with { Step = JobStep.RecordsFixed };
        Tell(fixedNow);
        // The original goes through the same check as always. (Gone already: nothing to do. Another file that has its
        // name now is never deleted, however much it looks like it.)
        string? leftover = source == null ? null : another ? FileTexts.OriginalChanged.Now
            : StepNote.TryGetSource(last.Note, out long wasSize, out long wasModified, out uint wasSerial, out ulong wasId)
                ? RemoveOriginal(from, wasSize, wasModified, wasSerial, wasId) : FileTexts.OriginalNotDeleted.Now;
        FinishMove(batch, file, from, to, leftover);
        TellFiles([PathText.Parent(from), folder]);
        return Settled.Done;
    }

    bool FolderIsOurs(string folder, JobStepRecord placing) {
        if (placing.CopyFileId == 0) return true;   // numbers don't last on this drive: the old place being empty is all there is
        return FileIdentity.Of(folder) is { } now && now.IsFolder && now.VolumeSerial == placing.CopyVolumeSerial && now.FileId == placing.CopyFileId;
    }

    // ----- whole folders inside one drive -----

    // Why a folder can't go to this place, or null.
    string? FolderProblem(string from, string to) {
        if (PathText.IsRoot(from) || !Directory.Exists(from)) return PathText.IsRoot(from) ? FileTexts.WholeDrive.Now : FileTexts.FolderNotFound.Now;
        bool caseOnly = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && PathText.IsUnder(to, from)) return FileTexts.IntoItself.Now;
        if (host.DataRoot is { Length: > 0 } root && PathText.IsUnder(root, from)) return FileTexts.OwnRecordsFolder.Now;
        if (!caseOnly && (Directory.Exists(to) || File.Exists(to))) return FileTexts.AlreadyNamedEither.Format(PathText.NameOf(to));
        if (guard.HoldsUnder(from)) return FileTexts.CoverBeingMadeInFolder.Now;
        return null;
    }

    // Moves a folder in one step (a rename) and tells every record that knew it by its old path the new one. The
    // journal row is either the queued file's own, or a new one for a rename done at once.
    string MoveWholeFolder(QueuedFile? queued, string fromFolder, string toFolder) {
        string from = PathText.TrimEnd(fromFolder), to = PathText.TrimEnd(toFolder);
        if (from == to) return from;
        if (FolderProblem(from, to) is { } problem) throw new IOException(problem);
        bool caseOnly = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);
        var source = Wait(host.StoreFor(from));
        var target = Wait(host.StoreFor(to));
        if (source == null || target == null) throw new IOException(FileTexts.DriveNotConnected.Now);
        if (source.Value.VolumeId != target.Value.VolumeId || source.Value.IsNetwork != target.Value.IsNetwork)
            throw new IOException(FileTexts.FolderNotFound.Now);
        if (!caseOnly && Wait(library.AnyRecordUnder(target.Value))) throw new IOException(FileTexts.OldRecordsLeft.Now);
        var stamp = FileIdentity.Of(from) ?? throw new IOException(FileTexts.FolderNotFound.Now);
        bool trusted = options.TrustIds(from);
        var file = queued;
        if (file == null) {
            var job = Wait(library.AddJobs([new JobRecord {
                Kind = JobKind.Rename, State = JobState.Running, Source = source.Value, Target = target.Value.Parent,
                SourceFileId = trusted ? stamp.FileId : 0, SourceSerial = trusted ? stamp.VolumeSerial : 0,
                Options = new JobOptions { WholeFolder = true }.ToText(),
            }]))[0];
            file = new QueuedFile(job, new JobStepRecord { JobId = job.Id, Seq = 1, Step = JobStep.Queued });
        }
        string name = PathText.NameOf(to);
        string temp = caseOnly ? FileCopier.LandingName("") : "";
        Step(file, new JobStepRecord {
            JobId = file.Job.Id, Step = JobStep.Placing, PlacedName = name, TempName = temp, Note = StepNote.Build(inPlace: true, replace: false),
            CopyVolumeSerial = trusted ? stamp.VolumeSerial : 0, CopyFileId = trusted ? stamp.FileId : 0,
        }, durable: true);
        Checkpoint("placing", file.Job.Id);
        try {
            if (caseOnly) {
                string aside = PathText.Join(PathText.Parent(from)!, temp);
                Directory.Move(from, aside);
                try { Directory.Move(aside, to); } catch (Exception) { try { Directory.Move(aside, from); } catch (Exception quiet) { ErrorLog.Quiet(quiet); } throw; }
            } else Directory.Move(from, to);
        } catch (Exception problem2) when (problem2 is IOException or UnauthorizedAccessException) {
            // Ended as "not done" only when the folder is where it was. Left under its temporary name (it could
            // not be put back either), the journal keeps saying so, and the next start gives it its name back.
            if (queued == null && Directory.Exists(from)) Fail(null, file, problem2.Message);
            throw new IOException(FileTexts.FolderInUse.Now, problem2);
        }
        Checkpoint("placed", file.Job.Id);
        var moved = Wait(library.MoveFolderRecords(source.Value, target.Value,
            new JobStepRecord { JobId = file.Job.Id, Step = JobStep.RecordsFixed, PlacedName = name, Note = StepNote.Build(inPlace: true, replace: false) }, JobState.Done));
        if (moved.Busy) {
            try { Directory.Move(to, from); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            // (Only when it is really back; otherwise the journal still says where it is, for the next start.)
            if (queued == null && Directory.Exists(from)) Fail(null, file, FileTexts.OldRecordsLeft.Now);
            throw new IOException(FileTexts.OldRecordsLeft.Now);
        }
        file.Last = file.Last with { Step = JobStep.RecordsFixed };
        Checkpoint("fixed", file.Job.Id);
        Rebase(source.Value, target.Value, from, to, file);
        TellFolder(moved, from, to);
        TellFiles([PathText.Parent(from), PathText.Parent(to)]);
        return to;
    }

    // Whoever keeps the records in memory is told that a folder went, and before that which records gave way to it.
    void TellFolder(FolderRecordsMoved moved, string from, string to) {
        try {
            if (moved.Aside is { Count: > 0 } aside) host.RecordsChanged(new RecordsChange { Moved = aside });
            host.RecordsChanged(new RecordsChange { Folder = (from, to) });
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }

    // A folder (or a file) is at another path now: what waits in the queue under its old path is told the new one,
    // in memory here; the journal learned it together with the records. So is what Ctrl+Z would put back.
    void Rebase(StoredPath was, StoredPath now, string from, string to, QueuedFile? self) {
        StoredPath? Moved(StoredPath place) => place.IsEmpty || !place.IsUnder(was) ? null
            : new StoredPath(now.VolumeId, now.Path.TrimEnd('\\') + place.Path[was.Path.TrimEnd('\\').Length..]);
        string Text(string path) => PathText.IsUnder(path, from) ? to + PathText.TrimEnd(path)[from.Length..] : path;
        List<(string From, string To)> Pairs(IReadOnlyList<(string From, string To)> pairs) => pairs.Select(p => (Text(p.From), Text(p.To))).ToList();
        lock (gate) {
            foreach (var batch in batches) {
                foreach (var file in batch.Files) {
                    if (file.Ended || ReferenceEquals(file, self)) continue;
                    var job = file.Job;
                    var source = Moved(job.Source);
                    var target = Moved(job.Target);
                    if (source != null || target != null) file.Job = job with { Source = source ?? job.Source, Target = target ?? job.Target };
                }
                if (batch.Partial is { } half && PathText.IsUnder(half.Landing, from)) batch.Partial = half with { Landing = Text(half.Landing) };
                // (What it has moved already is where the undo will look for it.)
                batch.RebaseMoved(Text);
                lock (batch.Roots) {
                    for (int i = 0; i < batch.Roots.Count; i++) batch.Roots[i] = (Text(batch.Roots[i].From), Text(batch.Roots[i].To));
                    for (int i = 0; i < batch.EmptyDirs.Count; i++) batch.EmptyDirs[i] = (Text(batch.EmptyDirs[i].From), Text(batch.EmptyDirs[i].To));
                }
                lock (batch.Created) {
                    var under = batch.Created.Where(path => PathText.IsUnder(path, from)).ToList();
                    foreach (string path in under) { batch.Created.Remove(path); batch.Created.Add(Text(path)); }
                }
            }
        }
        lock (undo) {
            for (int i = 0; i < undo.Count; i++) {
                var entry = undo[i];
                undo[i] = entry with {
                    Pairs = Pairs(entry.Pairs), Roots = Pairs(entry.Roots), Empties = Pairs(entry.Empties),
                    Created = new HashSet<string>(entry.Created.Select(Text), StringComparer.OrdinalIgnoreCase),
                };
            }
        }
    }

    /// <summary>Gives a folder another name, with the records of everything inside it. Returns its new path.</summary>
    public Task<string> RenameFolder(string folder, string newName) => AtOnce(() => {
        if (OriginalRules.NameProblem(newName) is { } problem) throw new IOException(problem.Now);
        string from = PathText.TrimEnd(options.RealPath(folder));
        string parent = PathText.Parent(from) ?? throw new IOException(FileTexts.WholeDrive.Now);
        string to = MoveWholeFolder(null, from, PathText.Join(parent, newName));
        if (to != from) PushUndo(new UndoEntry([(from, to)], Rename: true));
        return to;
    });

    // ----- renaming a file (F2) -----

    /// <summary>
    /// Renames an original where it is; its covers and tags stay with it. Written to the journal like a move
    /// inside the drive: if the program stops between the rename and the records, the next start brings them in line.
    /// Returns the new path.
    /// </summary>
    public Task<string> RenameFile(string path, string newName) => AtOnce(() => RenameNow(options.RealPath(path), newName, undoable: true));

    string RenameNow(string path, string newName, bool undoable) {
        if (OriginalRules.NameProblem(newName) is { } problem) throw new IOException(problem.Now);
        string folder = PathText.Parent(path) ?? throw new IOException(FileTexts.NotThere.Now);
        string oldName = PathText.NameOf(path), to = PathText.Join(folder, newName);
        if (oldName == newName) return path;
        if (FileIdentity.Of(path) is not { } stamp || stamp.IsFolder) throw new FileNotFoundException(FileTexts.OriginalMissing.Now, path);
        bool caseOnly = string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(to) || Directory.Exists(to))) throw new IOException(FileTexts.AlreadyNamed.Format(newName));
        if (guard.Holds(path)) throw new IOException(FileTexts.CoverBeingMade.Now);
        var source = Wait(host.StoreFor(path)) ?? throw new IOException(FileTexts.DriveNotConnected.Now);
        var place = source.Parent.Child(newName);
        if (!caseOnly && Wait(library.KeeperAt(place)) != null) throw new IOException(FileTexts.OldRecordsLeft.Now);
        bool trusted = options.TrustIds(path);
        var job = Wait(library.AddJobs([new JobRecord {
            Kind = JobKind.Rename, State = JobState.Running, Source = source, Target = source.Parent, TotalBytes = stamp.Size,
            SourceSize = stamp.Size, SourceModifiedFt = stamp.ModifiedFt, SourceFileId = trusted ? stamp.FileId : 0, SourceSerial = trusted ? stamp.VolumeSerial : 0,
        }]))[0];
        var file = new QueuedFile(job, new JobStepRecord { JobId = job.Id, Seq = 1, Step = JobStep.Queued });
        string temp = caseOnly ? FileCopier.LandingName(oldName) : "";
        string note = StepNote.Build(inPlace: true, replace: false);
        Step(file, new JobStepRecord {
            JobId = job.Id, Step = JobStep.Placing, PlacedName = newName, TempName = temp, Note = note,
            CopyVolumeSerial = trusted ? stamp.VolumeSerial : 0, CopyFileId = trusted ? stamp.FileId : 0, CopySize = stamp.Size, CopyModifiedFt = stamp.ModifiedFt,
        }, durable: true);
        Checkpoint("placing", job.Id);
        try {
            if (caseOnly) {
                // Windows takes "a.jpg" → "A.JPG" for the same name: it goes by way of another one.
                string aside = PathText.Join(folder, temp);
                File.Move(path, aside);
                try { File.Move(aside, to); } catch (Exception) { try { File.Move(aside, path); } catch (Exception quiet) { ErrorLog.Quiet(quiet); } throw; }
            } else File.Move(path, to);
        } catch (Exception problem2) when (problem2 is IOException or UnauthorizedAccessException) {
            // Ended as "not done" only when the file is under its old name. Left under its temporary name (it could
            // not be put back either), the journal keeps saying so, and the next start gives it its name back.
            if (File.Exists(path)) Fail(null, file, problem2.Message);
            throw;
        }
        Checkpoint("placed", job.Id);
        var results = Wait(library.FixRecords([new RecordsFix {
            JobId = job.Id, Do = RecordsFix.What.Follow, From = source, To = place, Facts = FactsOf(stamp, to), NewState = JobState.Done,
            Step = new JobStepRecord { JobId = job.Id, Step = JobStep.RecordsFixed, PlacedName = newName, Note = note },
        }]));
        if (results[0].Busy) {
            try { File.Move(to, path); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            if (File.Exists(path)) Fail(null, file, FileTexts.OldRecordsLeft.Now);
            throw new IOException(FileTexts.OldRecordsLeft.Now);
        }
        Checkpoint("fixed", job.Id);
        // The same file waiting in the queue under its old name is sent under its new one.
        var waiting = new List<QueuedFile>();
        lock (gate) {
            foreach (var batch in batches)
                foreach (var queued in batch.Files) {
                    if (queued.Ended || queued.LastStep != JobStep.Queued || !queued.Job.Source.Equals(source)) continue;
                    queued.Job = queued.Job with { Source = place };
                    waiting.Add(queued);
                }
        }
        foreach (var queued in waiting) {
            try { Wait(library.SetJobSource(queued.JobId, place, queued.Job.Options)); }
            catch (RecordsClosedException) { throw; }
            catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        }
        lock (undo) {
            for (int i = 0; i < undo.Count; i++) {
                var entry = undo[i];
                if (!entry.Pairs.Any(p => PathText.Same(p.To, path))) continue;
                undo[i] = entry with { Pairs = entry.Pairs.Select(p => PathText.Same(p.To, path) ? (p.From, to) : p).ToList() };
            }
        }
        Tell(results);
        TellFiles([folder]);
        if (undoable) PushUndo(new UndoEntry([(path, to)], Rename: true));
        return to;
    }

    // ----- sending originals to the Recycle Bin -----

    /// <summary>
    /// Sends originals to the Windows Recycle Bin, one by one. Their records are kept with their covers and tags and
    /// wait for them: restored from the bin, an original has them again (the old app's RecycleOriginals).
    /// A file a cover is being made from is left alone. Nothing is ever deleted for good: where Windows has no
    /// Recycle Bin for the place, the file stays and the reason comes back.
    /// </summary>
    /// <param name="expected">The size and time each file had when it was looked at (by the path asked for): a file
    /// that is not that any more stays. Null: the size and time read now.</param>
    public Task<RecycleReport> Recycle(IReadOnlyList<string> paths, IReadOnlyDictionary<string, (long Size, long ModifiedFt)>? expected = null) => AtOnce(() => {
        var recycled = new List<string>();
        var failed = new List<string>();
        int held = 0;
        var jobs = new List<JobRecord>();
        var live = new List<string>();
        foreach (string asked in paths) {
            string path = options.RealPath(asked);
            string name = PathText.NameOf(path);
            if (guard.Holds(path)) { held++; continue; }
            if (FileIdentity.Of(path) is not { } stamp || stamp.IsFolder) { failed.Add(name + " — " + FileTexts.NotThere.Now); continue; }
            if (expected != null && expected.TryGetValue(asked, out var was) && (was.Size != stamp.Size || was.ModifiedFt != stamp.ModifiedFt)) { failed.Add(name + " — " + FileTexts.NotThere.Now); continue; }
            var source = Wait(host.StoreFor(path));
            if (source == null) { failed.Add(name + " — " + FileTexts.DriveNotConnected.Now); continue; }
            bool trusted = options.TrustIds(path);
            jobs.Add(new JobRecord {
                Kind = JobKind.Recycle, State = JobState.Running, Source = source.Value, TotalBytes = stamp.Size, SourceSize = stamp.Size, SourceModifiedFt = stamp.ModifiedFt,
                SourceFileId = trusted ? stamp.FileId : 0, SourceSerial = trusted ? stamp.VolumeSerial : 0,
            });
            live.Add(path);
        }
        if (jobs.Count == 0) return new RecycleReport(recycled, held, failed);
        var added = Wait(library.AddJobs(jobs));
        var all = new List<RecordsFixed>();
        for (int i = 0; i < added.Count; i++) {
            var file = new QueuedFile(added[i], new JobStepRecord { JobId = added[i].Id, Seq = 1, Step = JobStep.Queued });
            string path = live[i];
            FileFacts facts;
            try {
                // Looked at once more right before it goes: still the file the person chose.
                if (FileIdentity.Of(path) is not { IsFolder: false } now || now.Size != file.Job.SourceSize || now.ModifiedFt != file.Job.SourceModifiedFt)
                    throw new IOException(FileTexts.NotThere.Now);
                facts = FactsOf(now, path);
                host.Recycle(path);
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) {
                Fail(null, file, problem.Message);
                failed.Add(PathText.NameOf(path) + " — " + problem.Message);
                continue;
            }
            Checkpoint("recycled", file.Job.Id);
            all.AddRange(Wait(library.FixRecords([new RecordsFix {
                JobId = file.Job.Id, Do = RecordsFix.What.Recycled, From = file.Job.Source, Facts = facts, NewState = JobState.Done,
                Step = new JobStepRecord { JobId = file.Job.Id, Step = JobStep.RecordsFixed },
            }])));
            recycled.Add(path);
        }
        Tell(all);
        TellFiles(recycled.Select(PathText.Parent));
        return new RecycleReport(recycled, held, failed);
    });

    // ----- undo (Ctrl+Z) -----

    /// <summary>What one undo puts back: files a batch moved (old path, new path), or one rename.</summary>
    public sealed record UndoEntry(IReadOnlyList<(string From, string To)> Pairs, bool Rename) {
        /// <summary>The folders the move sent file by file (old place, new place), the ones that were empty, and
        /// the folders it made at the new place: putting the move back tidies these too.</summary>
        public IReadOnlyList<(string From, string To)> Roots { get; init; } = [];
        public IReadOnlyList<(string From, string To)> Empties { get; init; } = [];
        public IReadOnlySet<string> Created { get; init; } = new HashSet<string>();
        /// <summary>The rest of putting a whole folder back file by file: any folder emptied by it goes.</summary>
        internal bool AnyFolder { get; init; }
        /// <summary>How many times in a row this was tried and nothing of it could be put back.</summary>
        internal int FailedTries { get; init; }
    }

    readonly List<UndoEntry> undo = new();
    const int MostUndo = 50;

    void PushUndo(UndoEntry entry) {
        lock (undo) {
            undo.Add(entry);
            if (undo.Count > MostUndo) undo.RemoveAt(0);
        }
    }

    public bool CanUndo { get { lock (undo) return undo.Count > 0; } }

    /// <summary>The entry Ctrl+Z would take now, only looked at (nothing is taken): a window that did something else meanwhile (a
    /// paste of adjustments on thumbnails) can tell whether that came after it.</summary>
    public UndoEntry? LastUndo { get { lock (undo) return undo.Count > 0 ? undo[^1] : null; } }

    /// <summary>The last thing that can be put back, taken off the list; null when there is none, or (held) when a cover is
    /// being made from a file in it: then it stays on the list.</summary>
    public UndoEntry? TakeUndo(out bool held) {
        held = false;
        lock (undo) {
            if (undo.Count == 0) return null;
            var last = undo[^1];
            held = guard.Any && last.Pairs.Any(p => guard.Holds(p.From) || guard.Holds(p.To) || guard.HoldsUnder(p.To));
            if (held) return null;
            undo.RemoveAt(undo.Count - 1);
            return last;
        }
    }

    // There is nothing at this path and its drive is there: it can't be put back any more.
    static bool NotThereAnyMore(string path) => FileIdentity.NothingAt(path) && !DriveMissing(path);

    // What an undo did not put back is on the list again: files it never got to (it was cancelled) and files that could
    // not be put back this time. (One the person chose to skip, and one that is gone, would only come up every time.)
    void PushRest(Batch batch, bool cancelled) {
        var table = host.Volumes;
        var rest = new List<(string From, string To)>(batch.LeftBehind);
        foreach (var file in batch.Files) {
            if (file.Ended && file.Outcome != FileOutcome.Failed) continue;
            // Where it is now and where it goes (either may have been renamed while it waited).
            string? now = table.FullPath(file.Job.Source), folder = table.FullPath(file.Job.Target);
            (string From, string To) pair;
            if (now != null && folder != null) pair = (PathText.Join(folder, file.Options.RestoreName.Length > 0 ? file.Options.RestoreName : file.Name), now);
            else if (batch.Backs == null || !batch.Backs.TryGetValue(file.JobId, out pair)) continue;
            if (file.Ended && NotThereAnyMore(pair.To)) continue;
            rest.Add(pair);
        }
        if (rest.Count == 0) return;
        List<(string From, string To)> roots, empties;
        lock (batch.Roots) { roots = batch.Roots.Select(r => (r.To, r.From)).ToList(); empties = cancelled ? batch.EmptyDirs.Select(e => (e.To, e.From)).ToList() : []; }
        var entry = batch.UndoOf ?? new UndoEntry([], false);
        // (The folders of the same move are tidied when the rest of it is put back too.)
        batch.Rest = PushRest(entry with {
            Pairs = rest, Roots = roots, Empties = empties, Created = batch.OnlyThese ?? entry.Created, AnyFolder = batch.OnlyThese == null && roots.Count > 0,
        }, nothingDone: !cancelled && batch.Count(FileOutcome.Moved) == 0);
    }

    UndoRest PushRest(UndoEntry rest, bool nothingDone) {
        rest = rest with { FailedTries = nothingDone ? rest.FailedTries + 1 : 0 };
        lock (undo) {
            // Tried again and nothing of it could be put back again: what was moved before it comes first, or it would bar
            // the way there for good.
            bool later = rest.FailedTries >= 2 && undo.Count > 0;
            undo.Insert(later ? 0 : undo.Count, rest);
            if (undo.Count > MostUndo) undo.RemoveAt(later ? 1 : 0);
            return later ? UndoRest.Later : UndoRest.Again;
        }
    }

    /// <summary>
    /// What to queue to put a batch's files back where they came from. A file that was given another name to keep
    /// both gets its old name back when that name is free. Same-name questions are the caller's to ask, as for any
    /// batch (a file with no answer that meets a same-name file is left where it is and reported).
    /// </summary>
    public static TransferRequest UndoRequest(UndoEntry entry, string title = "") => new() {
        Undo = true, Title = title,
        // The folders go back the other way; of the ones emptied by it, only those the move had made itself go.
        Roots = entry.Roots.Select(r => (r.To, r.From)).ToList(), EmptyDirs = entry.Empties.Select(e => (e.To, e.From)).ToList(),
        OnlyThese = entry.Roots.Count + entry.Empties.Count > 0 && !entry.AnyFolder ? entry.Created : null, UndoOf = entry,
        Items = entry.Pairs.Select(pair => new TransferItem {
            From = pair.To, TargetFolder = PathText.Parent(pair.From) ?? "", MakeFolder = true, WholeFolder = Directory.Exists(pair.To), Back = pair,
            RestoreName = string.Equals(PathText.NameOf(pair.From), PathText.NameOf(pair.To), StringComparison.Ordinal) ? "" : PathText.NameOf(pair.From),
        }).ToList(),
    };

    /// <summary>Ctrl+Z: puts back the last move or rename. Null when there was nothing to undo.</summary>
    public async Task<EnqueueResult?> UndoLast(string title = "") {
        var entry = TakeUndo(out bool held);
        if (held) return new EnqueueResult(null, [FileTexts.CoverBeingMade.Now]) { Rest = UndoRest.Again };
        if (entry == null) return null;
        if (!entry.Rename) return await Enqueue(UndoRequest(entry, title)).ConfigureAwait(false);
        await UndoRename(entry).ConfigureAwait(false);
        return new EnqueueResult(null, []);
    }

    /// <summary>Gives a renamed file or folder its old name back (an entry taken with <see cref="TakeUndo"/>).</summary>
    public async Task UndoRename(UndoEntry entry) {
        var (from, to) = entry.Pairs[0];
        string back = PathText.NameOf(from);
        try {
            if (Directory.Exists(to)) await AtOnce(() => MoveWholeFolder(null, to, from)).ConfigureAwait(false);
            else await AtOnce(() => RenameNow(to, back, undoable: false)).ConfigureAwait(false);
        } catch (Exception problem) {
            // (Not done this time: it stays on the list. Where, goes along with what went wrong.)
            problem.Data["rest"] = await Task.Run(() => NotThereAnyMore(to) ? UndoRest.None : PushRest(entry, nothingDone: true)).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>An entry that was taken but could not be used after all (the window closed) goes back on the list.</summary>
    public void ReturnUndo(UndoEntry entry) => PushUndo(entry);
}
