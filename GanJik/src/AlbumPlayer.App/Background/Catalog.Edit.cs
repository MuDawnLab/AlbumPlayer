using System.Globalization;
using System.IO;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

// A new video made from one: parts taken out of it, a box of its picture kept, a part of it kept, or those together;
// and several videos joined into one. The originals are only read, as for a part cut (Catalog.Cut.cs), and the same
// care is taken: the new file's name is taken first (an empty file), the video is written beside it under a hidden
// name, read again, and only then takes the name; a stop, a failure or a sudden end leaves nothing but what was made
// for it, and that goes (at once, or at the next start from the list of cuts being written). It waits its turn in the
// line of makings, as a part cut does, and is kept in the list of what waits on C: when the program closes first.
//
// With the quality as it is, each part that is kept is copied into a hidden file of its own beside the new one, and those are then put
// one after the other into the new file (no picture is made again); they go as soon as it is made. Quick and exact (SmartCutter) makes
// again only the stretches near each cut, in hidden files beside the new one as well, and joins them with the copied rest, the sound
// made again in one piece; when that can't be done for this video here, it is made exactly. Exactly (and always with a box), the kept
// parts are read and made again as one H.264 MP4 in one run of FFmpeg.
public sealed partial class Catalog {
    /// <summary>Makes a new video from <paramref name="source"/> as <paramref name="edit"/> says, where new files go, as a job behind with
    /// [Stop] in the list of work. <paramref name="how"/>: quick and exact, made again from the very start of each part (always with a
    /// box), or copied with the quality as it is.</summary>
    public Task<CutOutcome> EditVideo(string source, VideoEdit edit, CutHow how, Action<double>? told = null, Action<string>? why = null) =>
        EditVideo(source, edit, how, told, why, known: 0, kept: false);

    /// <param name="into">Made under the original's own name in this hidden folder of the program's beside the original, to take its
    /// place: the folder is made when its turn comes, and the file is not tied to the original as a made file. Null: where
    /// new files go.</param>
    Task<CutOutcome> EditVideo(string source, VideoEdit edit, CutHow how, Action<double>? told, Action<string>? why, long known, bool kept, Func<string, string?>? into = null) {
        // (Subtitles drawn in: every picture is made again.)
        if (edit.Burn != null) edit = edit with { Burn = KeepBurn(edit.Burn) };
        if (edit.Boxed || edit.Burn != null) how = CutHow.Exact;
        string title = edit.JoinedParts ? EditTexts.PickedJob.Format(PathText.NameOf(source), edit.Kept.Count) : EditTexts.Job.Format(PathText.NameOf(source));
        var job = Jobs.Start(JobKind2.Make, title, doing: EditTexts.Doing.Now);
        var (now, ready, id) = Follow(source, known);
        string stored = (edit.JoinedParts ? PartsLine(source, edit.Kept, how, id) : EditLine(source, edit, how, id, inPlace: into != null)) + BurnText(edit.Burn);
        var entry = FfmpegPath == null ? null : Line.Add(job, asked: true, title, now, ready, stored, kept);
        if (entry != null) entry.Told = why;
        return Behind(job, async () => {
            if (entry == null) return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");
            try {
                while (true) {
                    using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                    try {
                        string from = now() ?? source;
                        string? folder = null;
                        if (edit.Seen is { } expected && !await Disk.Run(from, WorkRank.OnScreen,
                            () => FileIdentity.Of(from)?.Matches(expected) == true, either.Token).ConfigureAwait(false))
                            return CutOutcome.Not(CutTrouble.Failed, ReplaceTexts.ChangedMeanwhile.Now);
                        if (into != null) {
                            folder = await Disk.Run(from, WorkRank.OnScreen, () => into(from), either.Token).ConfigureAwait(false);
                            if (folder == null) return CutOutcome.Not(CutTrouble.Failed);
                        }
                        using (turn.Tools()) return await Edit(from, edit, how, job, told, either.Token, folder).ConfigureAwait(false);
                    } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { }
                }
            } finally {
                Line.Leave(entry);
                LetGoOfBurn(edit.Burn);
            }
        }, tell: into == null);
    }

    // The making behind, and the job told how it ended. (A file made to take its original's place is not a new file: tell is false.)
    Task<CutOutcome> Behind(JobRegistry.Handle job, Func<Task<CutOutcome>> make, bool tell = true) {
        var work = Task.Run(async () => {
            CutOutcome outcome;
            try { outcome = await make().ConfigureAwait(false); }
            catch (OperationCanceledException) { outcome = CutOutcome.Not(CutTrouble.Stopped); }
            catch (Exception problem) { ErrorLog.Quiet(problem); outcome = CutOutcome.Not(CutTrouble.Failed, problem.Message); }
            if (outcome.File != null) { job.Done(); if (tell) Made(outcome.File); }
            else if (outcome.Trouble == CutTrouble.Stopped) job.Cancelled();
            else job.Failed(EditWordsFor(outcome));
            return outcome;
        });
        // (The program waits a little for it when it ends, as for a moving picture.)
        moving = Task.WhenAll(moving, work);
        return work;
    }

    /// <summary>What a new video that was made is, in words for the person: its name and length, where it went when that was not where
    /// it was asked, and how much of what was taken out stays all the same.</summary>
    public static string EditMadeWords(CutOutcome outcome, bool boxed, string file, int joinedParts = 0) =>
        (joinedParts > 0 ? EditTexts.PickedMade.Format(joinedParts, PathText.NameOf(file), TimeText.Length(outcome.LengthMs))
            : (boxed ? EditTexts.MadeBox : EditTexts.Made).Format(PathText.NameOf(file), TimeText.Length(outcome.LengthMs)))
        + (outcome.Elsewhere ? EditTexts.Elsewhere.Now : "")
        + (outcome.StayedMs >= 50 ? EditTexts.Stayed.Format((outcome.StayedMs / 1000).ToString("0.0", CultureInfo.InvariantCulture)) : "")
        + (outcome.SubtitlesLeft ? CutTexts.SubtitlesLeft.Now : "")
        + (outcome.FellBack ? CutTexts.FellBack.Now : "")
        + (outcome.BurnLeft ? CutTexts.BurnLeft.Now : "");

    /// <summary>Why a new video could not be made, in words for the person.</summary>
    public static string EditWordsFor(CutOutcome outcome) => outcome.Trouble switch {
        CutTrouble.CantCopy => CutTexts.CantCopy.Now,
        CutTrouble.TooShortForCopy => EditTexts.TooShortForCopy.Now,
        CutTrouble.Unreadable => CutTexts.Unreadable.Now,
        CutTrouble.NoRoom => outcome.Problem,
        CutTrouble.NoEncoder => CutTexts.NoEncoder.Now,
        CutTrouble.Failed when outcome.Problem == EditTexts.NothingLeft.Now || outcome.Problem == ReplaceTexts.ChangedMeanwhile.Now => outcome.Problem,
        _ => EditTexts.Failed.Now,
    };

    // Quick and exact first; when this video or this PC can't be cut that way, nothing of that try is left and it is made again whole.
    async Task<CutOutcome> Edit(string source, VideoEdit edit, CutHow how, JobRegistry.Handle job, Action<double>? told, CancellationToken stop, string? inFolder = null) {
        if (how == CutHow.Quick && await EditOnce(source, edit, CutHow.Quick, job, told, stop, inFolder).ConfigureAwait(false) is { } quick) return quick;
        var made = await EditOnce(source, edit, how == CutHow.Copy ? CutHow.Copy : CutHow.Exact, job, told, stop, inFolder).ConfigureAwait(false) ?? CutOutcome.Not(CutTrouble.Failed);
        return how == CutHow.Quick && made.Trouble == CutTrouble.None ? made with { FellBack = true } : made;
    }

    // Null: quick and exact can't be done for this video here (nothing of it is left).
    async Task<CutOutcome?> EditOnce(string source, VideoEdit edit, CutHow how, JobRegistry.Handle job, Action<double>? told, CancellationToken stop, string? inFolder) {
        if (FfmpegPath is not { } ffmpeg || FfprobePath is not { } ffprobe) return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");
        bool exact = how == CutHow.Exact, quick = how == CutHow.Quick, asIs = how == CutHow.Copy;
        if (quick && !SmartCut.FileKindFits(source)) return null;
        // The original is not moved, renamed or sent away while it is read.
        using var hold = Guard.Take(source, 0, "new file");
        // Its length and size; with the quality as it is, where each kept part's copy really begins, and the notes to carry over.
        var (facts, bytes, kept, keys, notes) = await Disk.Run(source, WorkRank.OnScreen, () => {
            var read = Ffmpeg.Probe(ffprobe, source, stop);
            long size = 0;
            try { size = new FileInfo(source).Length; } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
            var parts = read is { DurationMs: > 0 }
                ? (edit.JoinedParts ? EditRules.Picked(edit.Kept, read.DurationMs) : EditRules.Kept(edit.Removed, read.DurationMs, edit.Within))
                : new List<Part>();
            var found = new List<double?>();
            if (asIs) foreach (var p in parts) found.Add(p.StartMs <= 0 ? 0 : KeyBefore(ffprobe, source, p.StartMs, stop));
            return (read, size, parts, found, !asIs || parts.Count < 2 ? "" : Notes(ffprobe, source, stop));
        }, stop).ConfigureAwait(false);
        if (facts is not { DurationMs: > 0 }) return CutOutcome.Not(CutTrouble.Unreadable);
        if (kept.Count == 0) return CutOutcome.Not(CutTrouble.Failed, EditTexts.NothingLeft.Now);
        var pieces = !asIs ? kept.Select(p => new EditRules.Piece(p.StartMs, p.EndMs, p.StartMs)).ToList()
            : edit.JoinedParts ? EditRules.PickedPieces(kept, keys)
            : EditRules.Pieces(kept, keys);
        // With "quality as is", if keyframe rounding merged the kept pieces back into the whole video, stop instead of making an identical copy.
        if (asIs && edit.Removed.Count > 0 && !edit.JoinedParts) {
            double keptMs = pieces.Sum(p => p.LengthMs);
            bool nothingRemoved = (pieces.Count == 1 && pieces[0].StartMs <= 50 && pieces[0].EndMs >= facts.DurationMs - 50)
                || (facts.DurationMs - keptMs < 100);
            if (nothingRemoved) return CutOutcome.Not(CutTrouble.TooShortForCopy);
        }
        double total = Math.Max(1, pieces.Sum(p => p.LengthMs));
        string ending = exact ? ".mp4" : Path.GetExtension(source);
        string wanted = inFolder ?? NewFiles.FolderFor(source, AppState.Settings.Get(AppSettings.NewFilePlace), ViewerSetup.NewFilesFolder());
        string stem = inFolder != null ? Path.GetFileNameWithoutExtension(PathText.NameOf(source))
            : edit.JoinedParts ? NewFiles.StemFor(PathText.NameOf(source), null, L.P("_이어붙임", "_joined"))
            : NewFiles.StemFor(PathText.NameOf(source), edit.Within?.StartMs, L.P("_편집", "_edit"));
        long need = CutRules.Expected(bytes, facts.DurationMs, total);
        if (edit.Crop is { } box) need = (long)(need * Math.Clamp(box.Width * box.Height, 0.05, 1));
        // (The copies of the parts, or the stretches, lie beside the new file until they are joined into it.)
        if (quick || (asIs && pieces.Count > 1)) need *= 2;

        var spot = await NewVideoSpot(wanted, stem, ending, need, stop, only: inFolder != null).ConfigureAwait(false);
        if (spot.Final == null) return spot.Missing > 0 ? CutOutcome.Not(CutTrouble.NoRoom, FileTexts.NoRoom.Format(FileTexts.Bytes(spot.Missing))) : CutOutcome.Not(CutTrouble.Failed);
        string named = spot.Final, temp = spot.Temp!, place = spot.Where!;
        var copies = new List<string>();
        bool placed = false;
        string sound = SoundRules.Chain(AppState.Settings);
        try {
            // How far it is: with copies, they are the first half and joining them the second.
            void Report(double share) { share = Math.Clamp(share, 0, 1); job.Report(share); told?.Invoke(share); }
            Action<string> Along(double doneMs, double half, double from) => line => {
                if (CutRules.Written(line) is { } seconds) Report(from + half * (doneMs + seconds * 1000) / total);
            };
            bool subtitlesLeft = false, burnLeft = false;
            if (quick) {
                SmartOutcome made;
                string place2 = place, named2 = named;
                using (BehindThreads.Enter())
                    made = new SmartCutter(ffmpeg, ffprobe).Make(source, kept, temp, n => {
                        var files = HiddenBeside(place2, named2, n);
                        copies.AddRange(files);
                        return files;
                    }, QuickH264(stop), MathParams.Current.QuickCutQuality, MathParams.Current.QuickCutReach, sound, stop, Report);
                if (made.End != SmartEnd.Made) {
                    foreach (string copy2 in copies) if (FileCopier.DeleteTemp(copy2)) CutJournal.Remove(CutJournalFile, copy2);
                    copies.Clear();
                    return null;
                }
                pieces = made.Pieces.Select(p => new EditRules.Piece(p.StartMs, p.EndMs, p.StartMs)).ToList();
                subtitlesLeft = made.SubtitlesLeft;
            } else if (asIs) {
                if (pieces.Count > 1) copies = await Disk.Run(place, WorkRank.OnScreen, () => HiddenBeside(place, named, pieces.Count), stop).ConfigureAwait(false);
                string list = pieces.Count > 1 ? Path.Combine(Path.GetTempPath(), "albumplayer-join-" + Guid.NewGuid().ToString("N")[..12] + ".txt") : "";
                try {
                    if (list.Length > 0) File.WriteAllText(list, EditRules.ConcatList(copies), new UTF8Encoding(false));
                    int way = -1;
                    for (int w = 0; w < CutRules.Ways && way < 0; w++) {
                        bool good = true;
                        double done = 0, half = pieces.Count > 1 ? 0.5 : 1;
                        for (int i = 0; i < pieces.Count && good; i++) {
                            stop.ThrowIfCancellationRequested();
                            string into = pieces.Count > 1 ? copies[i] : temp;
                            var (exit, errors) = Ffmpeg.RunLines(ffmpeg, CutRules.CopyArguments(source, into, pieces[i].StartMs, pieces[i].EndMs, w, pieces.Count > 1 ? "" : sound), CutTimeoutMs, stop, Along(done, half, 0));
                            if (exit == 0 && Usable(ffprobe, into, stop)) { done += pieces[i].LengthMs; continue; }
                            ErrorLog.Note("Making a new video", "way " + w + ", part " + i + ": " + LastLines(errors));
                            good = false;
                        }
                        if (good && pieces.Count > 1) {
                            stop.ThrowIfCancellationRequested();
                            var (exit, errors) = Ffmpeg.RunLines(ffmpeg, EditRules.JoinArguments(list, temp, w, notes, sound), CutTimeoutMs, stop, Along(0, 0.5, 0.5));
                            good = exit == 0 && Usable(ffprobe, temp, stop);
                            if (!good) ErrorLog.Note("Making a new video", "joining, way " + w + ": " + LastLines(errors));
                        }
                        if (good) way = w;
                        else { Empty(temp); foreach (string copy in copies) Empty(copy); }
                    }
                    if (way < 0) return CutOutcome.Not(CutTrouble.CantCopy);
                    subtitlesLeft = way == CutRules.Ways - 1 && HasSubtitles(ffprobe, source, stop);
                } finally {
                    if (list.Length > 0) try { File.Delete(list); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
                }
            } else {
                CutTrouble made;
                string taken = "";
                string? drawn = null;
                if (edit.Burn is { } burn) {
                    drawn = BurnFile(ffmpeg, source, burn, stop, out taken);
                    burnLeft = drawn == null;
                }
                try { using (BehindThreads.Enter()) made = MakeEditExact(ffmpeg, ffprobe, source, temp, kept, edit, facts, sound, drawn, stop, Along(0, 1, 0)); }
                finally { DeleteTaken(taken); }
                if (made != CutTrouble.None) return CutOutcome.Not(made);
            }
            stop.ThrowIfCancellationRequested();
            double length = Ffmpeg.Probe(ffprobe, temp, stop)?.DurationMs ?? total;
            // (Once it is made it is put in place whatever happens meanwhile: no stop reaches this.)
            string reserved = named;
            named = await Disk.Run(place, WorkRank.OnScreen, () => {
                foreach (string copy in copies) if (FileCopier.DeleteTemp(copy)) CutJournal.Remove(CutJournalFile, copy);
                return PutCutInPlace(temp, reserved, place, stem, ending, CutJournalFile);
            }).ConfigureAwait(false);
            placed = true;
            CutJournal.Remove(CutJournalFile, temp);
            // The new file stays tied to its original, from where it begins to where it ends there (behind; nobody waits for it). One
            // made to take the original's place is not tied: it becomes the original.
            if (inFolder == null) _ = NoteMade(named, source, MadeHow.PartCut, pieces[0].FromMs, pieces[^1].EndMs);
            return new CutOutcome(named, !PathText.Same(place, wanted), pieces[0].FromMs, pieces[^1].EndMs, CutTrouble.None, "", subtitlesLeft,
                StayedMs: !asIs || edit.JoinedParts ? 0 : EditRules.StayedMs(kept, pieces), LengthMs: length,
                Pieces: pieces.Select(p => new Part(p.FromMs, p.EndMs)).ToList(), SourceMs: facts.DurationMs, BurnLeft: burnLeft);
        } finally {
            if (!placed) {
                foreach (string copy in copies) LetGo(copy, named);
                LetGo(temp, named);
            }
        }
    }

    // Made again, with the encoders in the order they were found to work (as a part cut exactly is).
    // (drawn: the subtitle file drawn into the pictures, null for none.)
    CutTrouble MakeEditExact(string ffmpeg, string ffprobe, string source, string temp, IReadOnlyList<Part> kept, VideoEdit edit, MediaFacts facts,
        string soundChain, string? drawn, CancellationToken stop, Action<string> told) {
        if (clips is not { } maker) return CutTrouble.NoEncoder;
        var usual = maker.Encoders.Choose(stop);
        if (usual == H264Encoder.None) return CutTrouble.NoEncoder;
        var (width, height) = facts.Upright;
        double rate = Ffmpeg.PicturesASecond(ffprobe, source, stop);
        string? untagged = Untagged(source);
        // Subtitles are drawn on each part before the parts are joined (their clocks differ); on a box of one part, on the box itself.
        string fonts = ViewerSetup.FontsFolder(paths);
        var burns = drawn == null || edit.Burn is not { } burn ? null : kept.Select(p => BurnRules.Filter(drawn, burn, fonts, p.StartMs / 1000)).ToList();
        bool onBox = burns != null && edit.Crop != null && kept.Count == 1;
        var (chain, w, h) = edit.Crop is { } crop ? EditRules.BoxChain(width, height, crop, edit.Turn, untagged, onBox ? burns![0] : "")
            : (CutRules.ExactChain(width, height, untagged), Math.Max(2, width / 2 * 2), Math.Max(2, height / 2 * 2));
        if (onBox) burns = null;
        bool sound = HasSound(ffprobe, source, stop);
        bool usualTried = false;
        foreach (var encoder in H264Chooser.ToTry(usual)) {
            stop.ThrowIfCancellationRequested();
            if (encoder == usual) usualTried = true;
            var (exit, errors) = Ffmpeg.RunLines(ffmpeg, EditRules.ExactArguments(source, temp, kept, sound, chain, H264.Arguments(encoder, ExactQuality, w, h, rate), soundChain, burns), CutTimeoutMs, stop, told);
            if (exit == 0 && Usable(ffprobe, temp, stop)) {
                if (encoder != usual && usualTried) maker.Encoders.Doubt(usual, stop);
                return CutTrouble.None;
            }
            ErrorLog.Note("Making a new video exactly", H264.NameOf(encoder) + ": " + LastLines(errors));
            Empty(temp);
        }
        return CutTrouble.Failed;
    }

    // The new file's name, then the hidden file beside it, in the places new files go, in order (as a part cut takes them). Missing: how
    // much room the drive lacks when that was why.
    async Task<(string? Final, string? Temp, string? Where, long Missing)> NewVideoSpot(string wanted, string stem, string ending, long need, CancellationToken stop, bool only = false) {
        long missing = 0;
        foreach (string where in only ? [wanted] : ViewerSetup.NewFilePlaces(wanted)) {
            try {
                var spot = await Disk.Run(where, WorkRank.OnScreen, () => {
                    long free = FileIdentity.FreeBytes(where);
                    if (need > 0 && free >= 0 && free < need + CutSpare) { missing = need + CutSpare - free; return ((string, string)?)null; }
                    string final = Pictures.ReserveName(where, stem, ending);
                    string temp = Path.Combine(where, FileCopier.LandingName(final));
                    CutJournal.Add(CutJournalFile, temp, final);
                    try { MakeHidden(temp); } catch { LetGo(temp, final); throw; }
                    return (final, temp);
                }, stop).ConfigureAwait(false);
                if (spot is { } found) return (found.Item1, found.Item2, where, 0);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or NotSupportedException) { ErrorLog.Quiet(problem); }
        }
        return (null, null, null, missing);
    }

    // An empty hidden file that FFmpeg then writes into ("-truncate 0": Windows refuses to make a hidden file again over itself).
    static void MakeHidden(string file) {
        using (new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.Hidden);
    }

    // The hidden files the parts are copied into, beside the new one, each in the list of cuts being written with the new file's name.
    List<string> HiddenBeside(string place, string final, int count) {
        var made = new List<string>(count);
        try {
            for (int i = 0; i < count; i++) {
                string copy = Path.Combine(place, FileCopier.LandingName(final));
                CutJournal.Add(CutJournalFile, copy, final);
                made.Add(copy);
                MakeHidden(copy);
            }
            return made;
        } catch {
            foreach (string copy in made) if (FileCopier.DeleteTemp(copy)) CutJournal.Remove(CutJournalFile, copy);
            throw;
        }
    }

    // The original's notes worth carrying into the new file (the joining does not carry them by itself).
    static string Notes(string ffprobe, string source, CancellationToken stop) {
        try {
            var (exit, output, _) = Ffmpeg.Run(ffprobe, EditRules.NotesArguments(source), 30000, stop, quiet: true);
            return exit == 0 ? EditRules.NotesFrom(Encoding.UTF8.GetString(output)) : "";
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) { return ""; }
    }

    static bool HasSound(string ffprobe, string source, CancellationToken stop) {
        try {
            var (exit, output, _) = Ffmpeg.Run(ffprobe, EditRules.SoundArguments(source), 30000, stop, quiet: true);
            return exit == 0 && Encoding.UTF8.GetString(output).Trim().Length > 0;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    // edit, its original's record (0: none), where it was, whether it is made again exactly, the parts taken out
    // ("a-b;a-b"), the part kept ("a-b" or ""), the box ("x,y,w,h" or "") and its turn. (And, last, "p" when it is made
    // to take its original's place.)
    static string EditLine(string source, VideoEdit edit, CutHow how, long item, bool inPlace = false) =>
        string.Join("\t", "edit", item.ToString(Inv), Esc(source), HowText(how), string.Join(";", edit.Removed.Select(PartText)),
            edit.Within is { } within ? PartText(within) : "", edit.Crop is { } c ? string.Join(",", R(c.X), R(c.Y), R(c.Width), R(c.Height)) : "", R(edit.Turn))
        + (inPlace && edit.Seen is { } s ? FormattableString.Invariant($"\tp\t{s.Size},{s.ModifiedFt},{s.CreatedFt},{s.FileId}") : "");

    static string PartText(Part part) => R(part.StartMs) + "-" + R(part.EndMs);

    static bool PartFrom(string text, out Part part) {
        part = default;
        int cut = text.IndexOf('-', 1);
        if (cut <= 0 || !Number(text[..cut], out double a) || !Number(text[(cut + 1)..], out double b) || a < 0 || b <= a) return false;
        part = new Part(a, b);
        return true;
    }

    static string PartsLine(string source, IReadOnlyList<Part> kept, CutHow how, long item) =>
        string.Join("\t", "parts", item.ToString(Inv), Esc(source), HowText(how), string.Join(";", kept.Select(PartText)));

    /// <summary>A new video kept from the last run ended: its original, whether it had a box, how many picked parts (0 for non-picked), and how it went. Any thread.</summary>
    public event Action<string, bool, int, CutOutcome>? EditResumed;

    void ResumeParts(string[] p, long item, SubtitleBurn? burn) {
        if (p.Length != 5) return;
        string source = Unesc(p[2]);
        if (source.Length == 0 || p[4].Length == 0) return;
        var picked = new List<Part>();
        foreach (string one in p[4].Split(';')) { if (!PartFrom(one, out var part)) return; picked.Add(part); }
        if (picked.Count == 0) return;
        var edit = new VideoEdit { Kept = picked, Burn = burn };
        EditVideo(source, edit, HowOf(p[3]), null, null, item, kept: true).ContinueWith(task => {
            var outcome = task.IsCompletedSuccessfully ? task.Result : CutOutcome.Not(CutTrouble.Failed);
            if (!closed) EditResumed?.Invoke(source, false, picked.Count, outcome);
        }, TaskScheduler.Default);
    }

    void ResumeEdit(string[] p, long item, SubtitleBurn? burn) {
        if (p.Length is not (8 or 9 or 10)) return;
        string source = Unesc(p[2]);
        if (source.Length == 0) return;
        var removedParts = new List<Part>();
        if (p[4].Length > 0) foreach (string one in p[4].Split(';')) { if (!PartFrom(one, out var part)) return; removedParts.Add(part); }
        Part? within = null;
        if (p[5].Length > 0) { if (!PartFrom(p[5], out var part)) return; within = part; }
        CropFraction? crop = null;
        if (p[6].Length > 0) {
            string[] c = p[6].Split(',');
            if (c.Length != 4 || !Number(c[0], out double x) || !Number(c[1], out double y) || !Number(c[2], out double w) || !Number(c[3], out double h) || w <= 0 || h <= 0) return;
            crop = new CropFraction(x, y, w, h);
        }
        if (!Number(p[7], out double turn)) return;
        var edit = new VideoEdit { Removed = removedParts, Within = within, Crop = crop, Turn = turn, Burn = burn };
        // A queued replacement has to match the file from when it was requested. Legacy entries
        // have no such identity and can only produce a separate copy.
        if (p.Length >= 9 && p[8] != "p") return;
        if (p.Length == 10) {
            string[] fields = p[9].Split(',');
            if (fields.Length != 4 || !long.TryParse(fields[0], NumberStyles.Integer, Inv, out long size)
                || !long.TryParse(fields[1], NumberStyles.Integer, Inv, out long modified)
                || !long.TryParse(fields[2], NumberStyles.Integer, Inv, out long created)
                || !ulong.TryParse(fields[3], NumberStyles.Integer, Inv, out ulong fileId)) return;
            edit = edit with { Seen = new FileFacts(size, modified, created, fileId) };
            DiscardPart(source, edit, HowOf(p[3]), null, null, item, kept: true).ContinueWith(task => {
                if (task.IsCompletedSuccessfully && !closed) DiscardResumed?.Invoke(source, task.Result);
            }, TaskScheduler.Default);
            return;
        }
        EditVideo(source, edit, HowOf(p[3]), null, null, item, kept: true).ContinueWith(task => {
            var outcome = task.IsCompletedSuccessfully ? task.Result : CutOutcome.Not(CutTrouble.Failed);
            if (!closed) EditResumed?.Invoke(source, edit.Boxed, 0, outcome);
        }, TaskScheduler.Default);
    }

    // ----- joining videos into one -----

    /// <summary>Whether these videos can be joined with the quality as it is: the same kind of file, and their pictures and sound of the
    /// same kind, size and turn (read behind, on each drive's line). Null when one of them can't be read.</summary>
    public async Task<bool?> CanJoinAsIs(IReadOnlyList<string> sources) {
        if (FfprobePath is not { } ffprobe || sources.Count < 2) return null;
        string? first = null;
        foreach (string source in sources) {
            string? kind = await Disk.Run(source, WorkRank.OnScreen, () => {
                var facts = Ffmpeg.Probe(ffprobe, source, default);
                if (facts is not { DurationMs: > 0 }) return null;
                try {
                    var (exit, output, _) = Ffmpeg.Run(ffprobe, EditRules.KindArguments(source), 30000, default, quiet: true);
                    return exit == 0 ? EditRules.KindOf(Encoding.UTF8.GetString(output), facts.Rotation, source) : null;
                } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
            }).ConfigureAwait(false);
            if (kind == null) return null;
            if (first == null) first = kind;
            else if (kind != first) return false;
        }
        return true;
    }

    /// <summary>Joins these videos, in this order, into one new file where new files made from the first go, as a job behind.
    /// <paramref name="exact"/>: made again (as big as the first); else copied with the quality as it is.</summary>
    public Task<CutOutcome> JoinVideos(IReadOnlyList<string> sources, bool exact, Action<double>? told = null) => JoinVideos(sources, exact, told, kept: false);

    Task<CutOutcome> JoinVideos(IReadOnlyList<string> sources, bool exact, Action<double>? told, bool kept) {
        string title = EditTexts.JoinJob.Format(sources.Count);
        var job = Jobs.Start(JobKind2.Make, title, doing: EditTexts.Doing.Now);
        var (now, ready, _) = Follow(sources[0]);
        string stored = string.Join("\t", new[] { "join", "0", exact ? "1" : "0" }.Concat(sources.Select(Esc)));
        var entry = FfmpegPath == null || sources.Count < 2 ? null : Line.Add(job, asked: true, title, now, ready, stored, kept);
        return Behind(job, async () => {
            if (entry == null) return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");
            try {
                while (true) {
                    using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                    try {
                        using (turn.Tools()) return await Join(sources, exact, job, told, either.Token).ConfigureAwait(false);
                    } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { }
                }
            } finally { Line.Leave(entry); }
        });
    }

    async Task<CutOutcome> Join(IReadOnlyList<string> sources, bool exact, JobRegistry.Handle job, Action<double>? told, CancellationToken stop) {
        if (FfmpegPath is not { } ffmpeg || FfprobePath is not { } ffprobe) return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");
        var holds = new List<IDisposable>();
        try {
            foreach (string source in sources) holds.Add(Guard.Take(source, 0, "new file"));
            // Each one's length, size and sound.
            var facts = new List<MediaFacts>();
            var sounds = new List<bool>();
            long bytes = 0;
            foreach (string source in sources) {
                var (read, size, sound) = await Disk.Run(source, WorkRank.OnScreen, () => {
                    var probed = Ffmpeg.Probe(ffprobe, source, stop);
                    long length = 0;
                    try { length = new FileInfo(source).Length; } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
                    return (probed, length, probed != null && HasSound(ffprobe, source, stop));
                }, stop).ConfigureAwait(false);
                if (read is not { DurationMs: > 0 }) return CutOutcome.Not(CutTrouble.Unreadable);
                facts.Add(read);
                sounds.Add(sound);
                bytes += size;
            }
            double total = Math.Max(1, facts.Sum(f => f.DurationMs));
            string first = sources[0];
            string ending = exact ? ".mp4" : Path.GetExtension(first);
            string wanted = NewFiles.FolderFor(first, AppState.Settings.Get(AppSettings.NewFilePlace), ViewerSetup.NewFilesFolder());
            string stem = NewFiles.StemFor(PathText.NameOf(first), null, L.P("_이어붙임", "_joined"));
            var spot = await NewVideoSpot(wanted, stem, ending, (long)(bytes * 1.02), stop).ConfigureAwait(false);
            if (spot.Final == null) return spot.Missing > 0 ? CutOutcome.Not(CutTrouble.NoRoom, FileTexts.NoRoom.Format(FileTexts.Bytes(spot.Missing))) : CutOutcome.Not(CutTrouble.Failed);
            string named = spot.Final, temp = spot.Temp!, place = spot.Where!;
            bool placed = false;
            try {
                void Along(string line) {
                    if (CutRules.Written(line) is not { } seconds) return;
                    double share = Math.Clamp(seconds * 1000 / total, 0, 1);
                    job.Report(share);
                    told?.Invoke(share);
                }
                if (!exact) {
                    string list = Path.Combine(Path.GetTempPath(), "albumplayer-join-" + Guid.NewGuid().ToString("N")[..12] + ".txt");
                    try {
                        File.WriteAllText(list, EditRules.ConcatList(sources), new UTF8Encoding(false));
                        int way = -1;
                        for (int w = 0; w < CutRules.Ways && way < 0; w++) {
                            stop.ThrowIfCancellationRequested();
                            var (exit, errors) = Ffmpeg.RunLines(ffmpeg, EditRules.JoinArguments(list, temp, w, ""), CutTimeoutMs, stop, Along);
                            if (exit == 0 && Usable(ffprobe, temp, stop)) { way = w; break; }
                            ErrorLog.Note("Joining videos", "way " + w + ": " + LastLines(errors));
                            Empty(temp);
                        }
                        if (way < 0) return CutOutcome.Not(CutTrouble.CantCopy);
                    } finally {
                        try { File.Delete(list); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
                    }
                } else {
                    CutTrouble made;
                    using (BehindThreads.Enter()) made = MakeJoinExact(ffmpeg, ffprobe, sources, facts, sounds, temp, stop, Along);
                    if (made != CutTrouble.None) return CutOutcome.Not(made);
                }
                stop.ThrowIfCancellationRequested();
                double length = Ffmpeg.Probe(ffprobe, temp, stop)?.DurationMs ?? total;
                string reserved = named;
                named = await Disk.Run(place, WorkRank.OnScreen, () => PutCutInPlace(temp, reserved, place, stem, ending, CutJournalFile)).ConfigureAwait(false);
                placed = true;
                CutJournal.Remove(CutJournalFile, temp);
                return new CutOutcome(named, !PathText.Same(place, wanted), 0, length, CutTrouble.None, LengthMs: length);
            } finally {
                if (!placed) LetGo(temp, named);
            }
        } finally {
            foreach (var hold in holds) hold.Dispose();
        }
    }

    CutTrouble MakeJoinExact(string ffmpeg, string ffprobe, IReadOnlyList<string> sources, IReadOnlyList<MediaFacts> facts, IReadOnlyList<bool> sounds, string temp,
        CancellationToken stop, Action<string> told) {
        if (clips is not { } maker) return CutTrouble.NoEncoder;
        var usual = maker.Encoders.Choose(stop);
        if (usual == H264Encoder.None) return CutTrouble.NoEncoder;
        var (width, height) = facts[0].Upright;
        int w = Math.Max(2, width / 2 * 2), h = Math.Max(2, height / 2 * 2);
        double rate = Ffmpeg.PicturesASecond(ffprobe, sources[0], stop);
        var untagged = sources.Select(Untagged).ToList();
        var lengths = facts.Select(f => f.DurationMs).ToList();
        bool usualTried = false;
        foreach (var encoder in H264Chooser.ToTry(usual)) {
            stop.ThrowIfCancellationRequested();
            if (encoder == usual) usualTried = true;
            var (exit, errors) = Ffmpeg.RunLines(ffmpeg, EditRules.JoinExactArguments(sources, lengths, sounds, untagged, temp, w, h, H264.Arguments(encoder, ExactQuality, w, h, rate)), CutTimeoutMs, stop, told);
            if (exit == 0 && Usable(ffprobe, temp, stop)) {
                if (encoder != usual && usualTried) maker.Encoders.Doubt(usual, stop);
                return CutTrouble.None;
            }
            ErrorLog.Note("Joining videos exactly", H264.NameOf(encoder) + ": " + LastLines(errors));
            Empty(temp);
        }
        return CutTrouble.Failed;
    }

    /// <summary>Videos joined that were kept from the last run ended: how it went. Any thread.</summary>
    public event Action<IReadOnlyList<string>, CutOutcome>? JoinResumed;

    void ResumeJoin(string[] p) {
        if (p.Length < 5) return;
        var sources = p.Skip(3).Select(Unesc).ToList();
        if (sources.Any(s => s.Length == 0)) return;
        JoinVideos(sources, p[2] == "1", null, kept: true).ContinueWith(task => {
            var outcome = task.IsCompletedSuccessfully ? task.Result : CutOutcome.Not(CutTrouble.Failed);
            if (!closed) JoinResumed?.Invoke(sources, outcome);
        }, TaskScheduler.Default);
    }
}
