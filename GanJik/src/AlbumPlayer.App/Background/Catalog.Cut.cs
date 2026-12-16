using System.IO;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

/// <summary>How cutting a part went.</summary>
public enum CutTrouble { None, Stopped, CantCopy, TooShortForCopy, Unreadable, NoRoom, NoEncoder, Failed }

/// <summary>What cutting a part made.</summary>
/// <param name="File">The new file; null when none was made.</param>
/// <param name="Elsewhere">It could not go where new files go, so it went to the one folder for them.</param>
/// <param name="StartMs">Where it really begins in the original (the key picture before the part's start, with the quality as it is).</param>
/// <param name="EndMs">Where it really ends: its beginning and its own length, as read again from the new file.</param>
/// <param name="SubtitlesLeft">The original has subtitles that this kind of file can't hold, so they were left out.</param>
/// <param name="StayedMs">A new video without parts taken out: how much of those stays in it all the same (the quality
/// as it is begins each part kept on the key picture before it).</param>
/// <param name="LengthMs">How long the new video is (a new video made of several parts, or videos joined; 0: not said).</param>
/// <param name="Pieces">The parts of the original the new video holds, in its order, as they really begin and end (null: from
/// <paramref name="StartMs"/> to <paramref name="EndMs"/>).</param>
/// <param name="SourceMs">How long the original is (0: not read).</param>
/// <param name="FellBack">Asked quick and exact, but this video or this PC couldn't be cut that way, so it was made again whole.</param>
/// <param name="BurnLeft">The subtitles were to be drawn in, but there were none that could be.</param>
public sealed record CutOutcome(string? File, bool Elsewhere, double StartMs, double EndMs, CutTrouble Trouble, string Problem = "", bool SubtitlesLeft = false,
    double StayedMs = 0, double LengthMs = 0, IReadOnlyList<Part>? Pieces = null, double SourceMs = 0, bool FellBack = false, bool BurnLeft = false) {
    public static CutOutcome Not(CutTrouble trouble, string problem = "") => new(null, false, 0, 0, trouble, problem);

    /// <summary>How the times of the original are found in the new video (null: not known).</summary>
    public VideoTrim? Trim => SourceMs <= 0 || File == null ? null : new VideoTrim(Pieces ?? [new Part(StartMs, Math.Max(StartMs + 1, EndMs))], SourceMs);
}

// The part of a video cut out into a new video file. The original is only read. The new file's name is taken first
// (an empty file), the video is written beside it under a hidden name, read again (it must have a video and a
// length), and only then takes the name; nothing that is there is ever written over. A stop, a failure or a sudden
// end leaves nothing but what was made for it, and that goes: at once, or (after a sudden end) when the program next
// starts, from a small list of the cuts being written.
//
// How it rests while a video plays: it stands in the line of makings with every other one (MakeLine), so by the
// setting it waits until no video plays (the first value), or until the person starts it, or goes on slowly beside
// the video. With the quality as it is it copies the part's bytes outside the drive's line, as a copy in the file
// queue is (the short steps around it, reading its length and taking and giving the name, stay in that line);
// exactly, it makes the video again outside that line, as Make a GIF's making is. Nothing is read and no name is
// taken before its turn.
public sealed partial class Catalog {
    // The new video's quality when it is made again: libx264's crf 17 in the old app's numbers (H264.QualityForCrf), its "high".
    const int ExactQuality = 90;
    // Room kept free on the drive besides the part (as a copy keeps).
    const long CutSpare = 64L << 20;
    // A long video on a slow drive may take a while; the person can stop it in the list of work at any moment.
    const int CutTimeoutMs = 6 * 3600 * 1000;

    string CutJournalFile => CutJournal.FileIn(paths);

    /// <summary>Where a part that begins at this moment of the video really begins when it is cut with the quality as it is: the last key
    /// picture at or before it (read in that drive's line, behind). Null when that can't be told.</summary>
    public Task<double?> CutStartOf(string path, double atMs) {
        if (FfprobePath is not { } ffprobe) return Task.FromResult<double?>(null);
        return Disk.Run(path, WorkRank.OnScreen, () => KeyBefore(ffprobe, path, atMs, default));
    }

    static double? KeyBefore(string ffprobe, string path, double atMs, CancellationToken stop) {
        try {
            var (exit, output, _) = Ffmpeg.Run(ffprobe, CutRules.StartArguments(path), 30000, stop, quiet: true);
            double fileStart = exit == 0 ? CutRules.SecondsOf(Encoding.UTF8.GetString(output)) : 0;
            var (read, packets, _) = Ffmpeg.Run(ffprobe, CutRules.KeyArguments(path, fileStart, atMs), 30000, stop, quiet: true);
            return read == 0 ? CutRules.KeyBefore(Encoding.UTF8.GetString(packets), fileStart, atMs) : null;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            return null;
        }
    }

    /// <summary>Cuts the part of a video into a new video file where new files go, as a job behind with [Stop] in the list of work.
    /// <paramref name="how"/>: made again only near the cuts with the rest copied (the kind of file stays; made again whole when that
    /// can't be done here), made again from the very start (an MP4), or copied with the quality as it is.</summary>
    /// <param name="why">Told why it waits, whenever that changes ("" while it is made), any thread.</param>
    /// <param name="ending">Put after the original's name instead of the part's start time ("_part2" for a part saved one by one).</param>
    /// <param name="burn">The subtitles shown, drawn into its pictures (it is then made again whole); null: none.</param>
    public Task<CutOutcome> CutPart(string source, Part part, CutHow how, Action<double>? told = null, Action<string>? why = null, string ending = "", SubtitleBurn? burn = null) =>
        CutPart(source, part, how, told, why, known: 0, kept: false, ending, KeepBurn(burn));

    /// <param name="known">The record its original was followed by in the last run (0: none).</param>
    /// <param name="kept">It was kept from the last run (it keeps the line stopped when it was stopped then).</param>
    Task<CutOutcome> CutPart(string source, Part part, CutHow how, Action<double>? told, Action<string>? why, long known, bool kept, string ending = "", SubtitleBurn? burn = null) {
        if (burn != null) how = CutHow.Exact;
        string title = CutTexts.Job.Format(PathText.NameOf(source));
        var job = Jobs.Start(JobKind2.Make, title, doing: CutTexts.Doing.Now);
        // In the line of makings from the moment it is asked for, and kept in the list of what waits on C: (made at the next
        // start when the program is closed or the computer goes off first).
        var (now, ready, id) = Follow(source, known);
        var entry = FfmpegPath == null ? null : Line.Add(job, asked: true, title, now, ready, CutLine(source, part, how, id, ending, burn), kept);
        if (entry != null) entry.Told = why;
        var work = Task.Run(async () => {
            CutOutcome outcome;
            try { outcome = entry == null ? CutOutcome.Not(CutTrouble.Failed, "no FFmpeg") : await InLine(entry, now, source, part, how, ending, burn, job, told).ConfigureAwait(false); }
            catch (OperationCanceledException) { outcome = CutOutcome.Not(CutTrouble.Stopped); }
            catch (Exception problem) { ErrorLog.Quiet(problem); outcome = CutOutcome.Not(CutTrouble.Failed, problem.Message); }
            LetGoOfBurn(burn);
            if (outcome.File != null) { job.Done(); Made(outcome.File); }
            else if (outcome.Trouble == CutTrouble.Stopped) job.Cancelled();
            else job.Failed(WordsFor(outcome));
            return outcome;
        });
        // (The program waits a little for it when it ends, as for a moving picture.)
        moving = Task.WhenAll(moving, work);
        return work;
    }

    /// <summary>Why a part could not be cut, in words for the person.</summary>
    public static string WordsFor(CutOutcome outcome) => outcome.Trouble switch {
        CutTrouble.CantCopy => CutTexts.CantCopy.Now,
        CutTrouble.Unreadable => CutTexts.Unreadable.Now,
        CutTrouble.NoRoom => outcome.Problem,
        CutTrouble.NoEncoder => CutTexts.NoEncoder.Now,
        _ => CutTexts.Failed.Now,
    };

    // In the line of makings (MakeLine: one at a time, resting while a video plays as the settings say), from where the original is
    // when its turn comes. Nothing is made and no name is taken before that.
    async Task<CutOutcome> InLine(MakeEntry entry, Func<string?> now, string source, Part part, CutHow how, string named, SubtitleBurn? burn, JobRegistry.Handle job, Action<double>? told) {
        try {
            while (true) {
                using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                try {
                    using (turn.Tools()) return await Cut(now() ?? source, part, how, named, burn, job, told, either.Token).ConfigureAwait(false);
                } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { }
            }
        } finally { Line.Leave(entry); }
    }

    // Quick and exact first; when this video or this PC can't be cut that way, nothing of that try is left and the part is made again whole.
    async Task<CutOutcome> Cut(string source, Part part, CutHow how, string named, SubtitleBurn? burn, JobRegistry.Handle job, Action<double>? told, CancellationToken stop) {
        if (how == CutHow.Quick && await CutOnce(source, part, CutHow.Quick, named, null, job, told, stop).ConfigureAwait(false) is { } quick) return quick;
        var made = await CutOnce(source, part, how == CutHow.Copy ? CutHow.Copy : CutHow.Exact, named, how == CutHow.Exact ? burn : null, job, told, stop).ConfigureAwait(false) ?? CutOutcome.Not(CutTrouble.Failed);
        return how == CutHow.Quick && made.Trouble == CutTrouble.None ? made with { FellBack = true } : made;
    }

    // Null: quick and exact can't be done for this video here (nothing of it is left).
    async Task<CutOutcome?> CutOnce(string source, Part part, CutHow how, string nameEnding, SubtitleBurn? burn, JobRegistry.Handle job, Action<double>? told, CancellationToken stop) {
        if (FfmpegPath is not { } ffmpeg || FfprobePath is not { } ffprobe) return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");
        bool exact = how == CutHow.Exact, quick = how == CutHow.Quick;
        // (Quick and exact keeps the original's kind of file, and only some kinds can be joined that way.)
        if (quick && !SmartCut.FileKindFits(source)) return null;
        // The original is not moved, renamed or sent away while it is read.
        using var hold = Guard.Take(source, 0, "new file");
        // Its length and size, and where a copy really begins.
        var (facts, bytes, key) = await Disk.Run(source, WorkRank.OnScreen, () => {
            var read = Ffmpeg.Probe(ffprobe, source, stop);
            long size = 0;
            try { size = new FileInfo(source).Length; } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
            return (read, size, how != CutHow.Copy || read == null ? null : KeyBefore(ffprobe, source, part.StartMs, stop));
        }, stop).ConfigureAwait(false);
        if (facts is not { DurationMs: > 0 }) return CutOutcome.Not(CutTrouble.Unreadable);
        double startMs = how != CutHow.Copy ? part.StartMs : Math.Min(part.StartMs, key ?? part.StartMs);
        double endMs = Math.Min(part.EndMs, facts.DurationMs);
        string ending = exact ? ".mp4" : Path.GetExtension(source);
        string together = ViewerSetup.NewFilesFolder();
        string wanted = NewFiles.FolderFor(source, AppState.Settings.Get(AppSettings.NewFilePlace), together);
        string stem = nameEnding.Length > 0 ? NewFiles.StemFor(PathText.NameOf(source), null, nameEnding) : NewFiles.StemFor(PathText.NameOf(source), startMs, "");
        // (Quick and exact: the stretches lie beside the new file until they are joined into it.)
        long need = exact ? 0 : CutRules.Expected(bytes, facts.DurationMs, endMs - startMs) * (quick ? 2 : 1);

        // The name first, then the hidden file beside it, in the places new files go, in order.
        (string Final, string Temp, string Where)? spot = null;
        long missing = 0;
        foreach (string where in ViewerSetup.NewFilePlaces(wanted)) {
            try {
                spot = await Disk.Run(where, WorkRank.OnScreen, () => {
                    long free = FileIdentity.FreeBytes(where);
                    if (need > 0 && free >= 0 && free < need + CutSpare) { missing = need + CutSpare - free; return ((string, string, string)?)null; }
                    string final = Pictures.ReserveName(where, stem, ending);
                    string temp = Path.Combine(where, FileCopier.LandingName(final));
                    CutJournal.Add(CutJournalFile, temp, final);
                    try {
                        using (new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                        File.SetAttributes(temp, File.GetAttributes(temp) | FileAttributes.Hidden);
                    } catch {
                        LetGo(temp, final);
                        throw;
                    }
                    return (final, temp, where);
                }, stop).ConfigureAwait(false);
                if (spot != null) break;
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or NotSupportedException) { ErrorLog.Quiet(problem); }
        }
        if (spot is not { } at) return missing > 0 ? CutOutcome.Not(CutTrouble.NoRoom, FileTexts.NoRoom.Format(FileTexts.Bytes(missing))) : CutOutcome.Not(CutTrouble.Failed);
        var (named, temp, place) = at;
        bool placed = false;
        var stretches = new List<string>();
        string sound = SoundRules.Chain(AppState.Settings);
        try {
            double length = Math.Max(1, endMs - startMs);
            void Told(string line) {
                if (CutRules.Written(line) is not { } seconds) return;
                double share = Math.Clamp(seconds * 1000 / length, 0, 1);
                job.Report(share);
                told?.Invoke(share);
            }
            bool subtitlesLeft = false, burnLeft = false;
            if (quick) {
                SmartOutcome made;
                string place2 = place, named2 = named;
                using (BehindThreads.Enter())
                    made = new SmartCutter(ffmpeg, ffprobe).Make(source, [new Part(startMs, endMs)], temp, n => {
                        var files = HiddenBeside(place2, named2, n);
                        stretches.AddRange(files);
                        return files;
                    }, QuickH264(stop), MathParams.Current.QuickCutQuality, MathParams.Current.QuickCutReach, sound, stop, share => {
                        share = Math.Clamp(share, 0, 1);
                        job.Report(share);
                        told?.Invoke(share);
                    });
                foreach (string stretch in stretches) if (FileCopier.DeleteTemp(stretch)) CutJournal.Remove(CutJournalFile, stretch);
                if (made.End != SmartEnd.Made) return null;
                startMs = made.Pieces[0].StartMs;
                endMs = made.Pieces[^1].EndMs;
                subtitlesLeft = made.SubtitlesLeft;
            } else if (!exact) {
                // The copy itself runs outside the drive's line, as a copy in the file queue does (its own thread), so the short
                // readings the screen needs from that drive meanwhile (a folder opened for the first time, a video's subtitles) do
                // not stand behind it for as long as it takes. They are short, so the copy only slows for those moments; and one
                // making at a time (the line of makings), so a second cut does not read the drive at the same time as the first.
                int way = -1;
                for (int w = 0; w < CutRules.Ways; w++) {
                    stop.ThrowIfCancellationRequested();
                    var (exit, errors) = Ffmpeg.RunLines(ffmpeg, CutRules.CopyArguments(source, temp, part.StartMs, endMs, w, sound), CutTimeoutMs, stop, Told);
                    if (exit == 0 && Usable(ffprobe, temp, stop)) { way = w; break; }
                    ErrorLog.Note("Cutting a part", "way " + w + ": " + LastLines(errors));
                    Empty(temp);
                }
                if (way < 0) return CutOutcome.Not(CutTrouble.CantCopy);
                subtitlesLeft = way == CutRules.Ways - 1 && HasSubtitles(ffprobe, source, stop);
            } else {
                CutTrouble made;
                string taken = "", burnFilter = "";
                if (burn != null) {
                    if (BurnFile(ffmpeg, source, burn, stop, out taken) is { } drawn) burnFilter = BurnRules.Filter(drawn, burn, ViewerSetup.FontsFolder(paths), part.StartMs / 1000);
                    else burnLeft = true;
                }
                try { using (BehindThreads.Enter()) made = MakeExact(ffmpeg, ffprobe, source, temp, part.StartMs, endMs, facts, sound, burnFilter, stop, Told); }
                finally { DeleteTaken(taken); }
                if (made != CutTrouble.None) return CutOutcome.Not(made);
            }
            stop.ThrowIfCancellationRequested();
            double realEnd = startMs + (Ffmpeg.Probe(ffprobe, temp, stop)?.DurationMs ?? endMs - startMs);
            // (Once it is made it is put in place whatever happens meanwhile: no stop reaches this.)
            string kept = named;
            named = await Disk.Run(place, WorkRank.OnScreen, () => PutCutInPlace(temp, kept, place, stem, ending, CutJournalFile)).ConfigureAwait(false);
            placed = true;
            CutJournal.Remove(CutJournalFile, temp);
            // The new file stays tied to its original (behind; nobody waits for it).
            _ = NoteMade(named, source, MadeHow.PartCut, startMs, realEnd);
            return new CutOutcome(named, !PathText.Same(place, wanted), startMs, realEnd, CutTrouble.None, "", subtitlesLeft,
                LengthMs: realEnd - startMs, SourceMs: facts.DurationMs, BurnLeft: burnLeft);
        } finally {
            if (!placed) {
                foreach (string stretch in stretches) LetGo(stretch, named);
                LetGo(temp, named);
            }
        }
    }

    // The H.264 encoders quick and exact tries, in the order they were found to work here (as a part made again whole tries them).
    IReadOnlyList<SmartCut.Encoder> QuickH264(CancellationToken stop) {
        if (clips is not { } maker) return [];
        var usual = maker.Encoders.Choose(stop);
        if (usual == H264Encoder.None) return [];
        return H264Chooser.ToTry(usual).Select(e => e switch {
            H264Encoder.MediaFoundationHardware => SmartCut.Encoder.H264WindowsHardware,
            H264Encoder.MediaFoundationSoftware => SmartCut.Encoder.H264WindowsSoftware,
            _ => SmartCut.Encoder.H264OpenH264,
        }).ToList();
    }

    // What was made for one cut goes, and its line in the list with it once nothing of it is left: the hidden file being written, and the
    // name taken for it while it is still empty. Nothing else is ever touched.
    void LetGo(string temp, string final) {
        bool gone = FileCopier.DeleteTemp(temp);
        try { if (File.Exists(final) && new FileInfo(final).Length == 0) File.Delete(final); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); gone = false; }
        if (gone) CutJournal.Remove(CutJournalFile, temp);
    }

    // The finished file takes the name kept for it: the empty file that held the name goes first, and the move never writes over
    // anything (another name is taken if something else was put there meanwhile). Then it is shown.
    static string PutCutInPlace(string temp, string final, string folder, string stem, string ending, string journal) {
        for (int i = 0; ; i++) {
            if (File.Exists(final) && new FileInfo(final).Length == 0) File.Delete(final);
            try { File.Move(temp, final, false); break; }
            catch (IOException) when (i < 3 && File.Exists(final)) {
                final = Pictures.ReserveName(folder, stem, ending);
                CutJournal.Add(journal, temp, final);
            }
        }
        try { File.SetAttributes(final, File.GetAttributes(final) & ~FileAttributes.Hidden); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        return final;
    }

    // Made again, with the encoders in the order they were found to work (as the moving part of a tile is made).
    // (burn: the filters that draw the subtitles first, "" for none.)
    CutTrouble MakeExact(string ffmpeg, string ffprobe, string source, string temp, double startMs, double endMs, MediaFacts facts, string sound, string burn, CancellationToken stop, Action<string> told) {
        if (clips is not { } maker) return CutTrouble.NoEncoder;
        var usual = maker.Encoders.Choose(stop);
        if (usual == H264Encoder.None) return CutTrouble.NoEncoder;
        var (width, height) = facts.Upright;
        double rate = Ffmpeg.PicturesASecond(ffprobe, source, stop);
        string chain = (burn.Length > 0 ? burn + "," : "") + CutRules.ExactChain(width, height, Untagged(source));
        bool usualTried = false;
        foreach (var encoder in H264Chooser.ToTry(usual)) {
            stop.ThrowIfCancellationRequested();
            if (encoder == usual) usualTried = true;
            var (exit, errors) = Ffmpeg.RunLines(ffmpeg, CutRules.ExactArguments(source, temp, startMs, endMs, chain, H264.Arguments(encoder, ExactQuality, width, height, rate), sound), CutTimeoutMs, stop, told);
            if (exit == 0 && Usable(ffprobe, temp, stop)) {
                if (encoder != usual && usualTried) maker.Encoders.Doubt(usual, stop);
                return CutTrouble.None;
            }
            ErrorLog.Note("Cutting a part exactly", H264.NameOf(encoder) + ": " + LastLines(errors));
            Empty(temp);
        }
        return CutTrouble.Failed;
    }

    // Read again: it has a video, a length, and bytes.
    static bool Usable(string ffprobe, string file, CancellationToken stop) {
        try { return new FileInfo(file).Length > 0 && Ffmpeg.Probe(ffprobe, file, stop) is { DurationMs: > 0 }; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return false; }
    }

    // What one way wrote goes before the next way writes (FFmpeg is told not to empty it: the file is hidden).
    static void Empty(string file) {
        try { using var stream = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.None); stream.SetLength(0); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    static bool HasSubtitles(string ffprobe, string source, CancellationToken stop) {
        try {
            var (exit, output, _) = Ffmpeg.Run(ffprobe, "-v error -select_streams s -show_entries stream=index -of csv=p=0 " + Ffmpeg.Quote(source), 30000, stop, quiet: true);
            return exit == 0 && Encoding.UTF8.GetString(output).Trim().Length > 0;
        } catch (Exception problem) when (problem is IOException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    static string LastLines(string errors) => string.Join(" / ", errors.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(3));
}

/// <summary>
/// The cuts being written, as lines in a small file ("hidden file → name"), so that what a sudden end leaves behind is put right the next
/// time the program starts: the hidden file being written goes (only a name of the program's own, <see cref="FileCopier.DeleteTemp"/>),
/// the name kept for it goes while it is still empty, and a finished file that was not shown yet is shown. A line whose drive is not
/// there stays for the next time.
/// </summary>
static class CutJournal {
    static readonly Lock Gate = new();

    public static string FileIn(AppPaths paths) => Path.Combine(paths.Root, "cuts-unfinished.txt");

    public static void Add(string journal, string temp, string final) {
        lock (Gate) {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(journal)!);
                File.AppendAllText(journal, temp + "\t" + final + "\n", new UTF8Encoding(false));
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
    }

    public static void Remove(string journal, string temp) {
        lock (Gate) {
            try {
                if (!File.Exists(journal)) return;
                Write(journal, File.ReadAllLines(journal).Where(line => line.Length > 0 && !line.StartsWith(temp + "\t", StringComparison.OrdinalIgnoreCase)).ToList());
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
    }

    /// <summary>At the start (behind): each line's leftovers are put right.</summary>
    public static void Settle(string journal) {
        lock (Gate) {
            try {
                if (!File.Exists(journal)) return;
                var left = new List<string>();
                foreach (string line in File.ReadAllLines(journal)) {
                    string[] two = line.Split('\t');
                    if (two.Length == 2 && !PutRight(two[0], two[1])) left.Add(line);
                }
                Write(journal, left);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
    }

    // True when nothing of it is left to do.
    static bool PutRight(string temp, string final) {
        try {
            string? root = Path.GetPathRoot(final);
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return false;
            if (File.Exists(temp) && !FileCopier.DeleteTemp(temp)) return false;
            if (File.Exists(final)) {
                var about = new FileInfo(final);
                if (about.Length == 0) about.Delete();
                else if (about.Attributes.HasFlag(FileAttributes.Hidden)) File.SetAttributes(final, about.Attributes & ~FileAttributes.Hidden);
            }
            return true;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); return false; }
    }

    static void Write(string journal, List<string> lines) {
        if (lines.Count == 0) File.Delete(journal);
        else File.WriteAllText(journal, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
    }
}
