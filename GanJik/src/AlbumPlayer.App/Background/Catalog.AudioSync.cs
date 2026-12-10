using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

// Lossless audio sync save (-itsoffset + -c copy): copies all streams without re-encoding, offsetting audio timestamps
// to match mpv's audio-delay, into a new file without ever touching the original. Runs in MakeLine like Cut/Edit.
public sealed partial class Catalog {
    /// <summary>Saves a new copy of <paramref name="source"/> with its audio shifted by <paramref name="delaySec"/> seconds
    /// without re-encoding. Positive delays audio; negative advances audio (same sign as mpv audio-delay).</summary>
    public Task<CutOutcome> SaveAudioSyncCopy(string source, double delaySec, Action<double>? told = null, Action<string>? why = null) {
        string title = ViewerTexts.SoundSyncJob.Format(PathText.NameOf(source));
        var job = Jobs.Start(JobKind2.Make, title, doing: ViewerTexts.SoundSyncDoing.Now);
        var (now, ready, _) = Follow(source, 0);
        var entry = FfmpegPath == null ? null : Line.Add(job, asked: true, title, now, ready);
        if (entry != null) entry.Told = why;
        return Behind(job, async () => {
            if (entry == null) return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");
            try {
                while (true) {
                    using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                    try {
                        using (turn.Tools()) return await RunAudioSyncCopy(now() ?? source, delaySec, job, told, either.Token).ConfigureAwait(false);
                    } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { }
                }
            } finally { Line.Leave(entry); }
        });
    }

    async Task<CutOutcome> RunAudioSyncCopy(string source, double delaySec, JobRegistry.Handle job, Action<double>? told, CancellationToken stop) {
        if (FfmpegPath is not { } ffmpeg || FfprobePath is not { } ffprobe) return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");
        if (!double.IsFinite(delaySec) || Math.Abs(delaySec) < 0.0005) return CutOutcome.Not(CutTrouble.Failed);
        job.Report(0.02, ViewerTexts.SoundSyncChecking.Now);
        using var hold = Guard.Take(source, 0, "new file");
        var (facts, bytes, hasSound) = await Disk.Run(source, WorkRank.OnScreen, () => {
            var read = Ffmpeg.Probe(ffprobe, source, stop);
            long size = 0;
            try { size = new FileInfo(source).Length; } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
            bool sound = read != null && HasSound(ffprobe, source, stop);
            return (read, size, sound);
        }, stop).ConfigureAwait(false);
        if (facts is not { DurationMs: > 0 }) return CutOutcome.Not(CutTrouble.Unreadable);
        if (!hasSound) return CutOutcome.Not(CutTrouble.Failed, ViewerTexts.ClearVoiceNoSound.Now);

        string ending = Path.GetExtension(source);
        if (string.IsNullOrEmpty(ending)) ending = ".mp4";
        string wanted = NewFiles.FolderFor(source, AppState.Settings.Get(AppSettings.NewFilePlace), ViewerSetup.NewFilesFolder());
        string stem = NewFiles.StemFor(PathText.NameOf(source), null, L.P("_싱크", "_sync"));
        long need = bytes > 0 ? (long)(bytes * 1.02) : 0;

        var spot = await NewVideoSpot(wanted, stem, ending, need, stop).ConfigureAwait(false);
        if (spot.Final == null) return spot.Missing > 0 ? CutOutcome.Not(CutTrouble.NoRoom, FileTexts.NoRoom.Format(FileTexts.Bytes(spot.Missing))) : CutOutcome.Not(CutTrouble.Failed);
        string named = spot.Final, temp = spot.Temp!, place = spot.Where!;
        bool placed = false;
        try {
            double total = Math.Max(1, facts.DurationMs);
            void Report(string line) {
                if (CutRules.Written(line) is not { } seconds) return;
                double share = Math.Clamp(seconds * 1000 / total, 0, 1);
                int pct = (int)Math.Floor(share * 100);
                job.Report(share, ViewerTexts.SoundSyncSavingPercent.Format(pct));
                told?.Invoke(share);
            }
            int way = -1;
            for (int w = 0; w < CutRules.AudioSyncWays; w++) {
                stop.ThrowIfCancellationRequested();
                var (exit, errors) = Ffmpeg.RunLines(ffmpeg, CutRules.AudioSyncArguments(source, temp, delaySec, w), CutTimeoutMs, stop, Report);
                if (exit == 0 && Usable(ffprobe, temp, stop)) { way = w; break; }
                ErrorLog.Note("Saving synced audio copy", "way " + w + ": " + LastLines(errors));
                Empty(temp);
            }
            if (way < 0) return CutOutcome.Not(CutTrouble.CantCopy);
            bool subtitlesLeft = way == CutRules.AudioSyncWays - 1 && HasSubtitles(ffprobe, source, stop);
            stop.ThrowIfCancellationRequested();
            job.Report(0.98, ViewerTexts.SoundSyncFinishing.Now);
            double length = Ffmpeg.Probe(ffprobe, temp, stop)?.DurationMs ?? facts.DurationMs;
            string reserved = named;
            named = await Disk.Run(place, WorkRank.OnScreen, () => PutCutInPlace(temp, reserved, place, stem, ending, CutJournalFile)).ConfigureAwait(false);
            placed = true;
            CutJournal.Remove(CutJournalFile, temp);
            _ = NoteMade(named, source, MadeHow.AudioSync, null, null);
            return new CutOutcome(named, !PathText.Same(place, wanted), 0, length, CutTrouble.None, "", subtitlesLeft, LengthMs: length, SourceMs: facts.DurationMs);
        } finally {
            if (!placed) LetGo(temp, named);
        }
    }
}
