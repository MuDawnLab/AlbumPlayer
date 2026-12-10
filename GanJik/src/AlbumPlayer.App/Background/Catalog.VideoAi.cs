using System.IO;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

public sealed record VideoEraseJobRequest {
    public required string SourcePath { get; init; }
    public required IReadOnlyList<VideoEraseBox> Boxes { get; init; }
    public required VideoEraseMethod Method { get; init; }
    public double? StartSec { get; init; }
    public double? EndSec { get; init; }
    public ImageEditApiConfig? ApiConfig { get; init; }
}

public sealed record VideoUpscaleJobRequest {
    public required string SourcePath { get; init; }
    public required VideoUpscaleMethod Method { get; init; }
    public int Scale { get; init; } = 2;
    public VideoUpscaleModel Model { get; init; } = VideoUpscaleModel.FastAnime;
    public double? StartSec { get; init; }
    public double? EndSec { get; init; }
    public ImageEditApiConfig? ApiConfig { get; init; }
}

/// <summary>
/// Background job queue integration for video text and watermark erasing.
/// Runs inside MakeLine so it supports progress, cancellation, playback yielding,
/// never overwrites the original, saves as _글자지움.mp4, and links via NoteMade.
/// </summary>
public sealed partial class Catalog {
    public Task<CutOutcome> EraseVideo(VideoEraseJobRequest request, Action<double>? told = null, Action<string>? why = null) {
        string title = VideoAiTexts.JobTitle.Format(PathText.NameOf(request.SourcePath));
        var job = Jobs.Start(JobKind2.Make, title, doing: VideoAiTexts.JobDoing.Now);
        var (now, ready, _) = Follow(request.SourcePath, 0);
        var entry = FfmpegPath == null ? null : Line.Add(job, asked: true, title, now, ready);
        if (entry != null) entry.Told = why;
        return Behind(job, async () => {
            if (entry == null) return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");
            try {
                while (true) {
                    using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                    try {
                        using (turn.Tools())
                            return await RunEraseVideo(now() ?? request.SourcePath, request, job, told, either.Token).ConfigureAwait(false);
                    } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { }
                }
            } finally { Line.Leave(entry); }
        });
    }

    async Task<CutOutcome> RunEraseVideo(
        string source,
        VideoEraseJobRequest request,
        JobRegistry.Handle job,
        Action<double>? told,
        CancellationToken stop) {
        if (FfmpegPath is not { } ffmpeg || FfprobePath is not { } ffprobe || clips is not { } maker)
            return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");

        using var hold = Guard.Take(source, 0, "new file");
        var (facts, bytes) = await Disk.Run(source, WorkRank.OnScreen, () => {
            var read = Ffmpeg.Probe(ffprobe, source, stop);
            long size = 0;
            try { size = new FileInfo(source).Length; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return (read, size);
        }, stop).ConfigureAwait(false);

        if (facts is not { DurationMs: > 0 })
            return CutOutcome.Not(CutTrouble.Unreadable);

        double totalMs = facts.DurationMs;
        double startMs = request.StartSec is { } s ? Math.Clamp(s * 1000.0, 0, Math.Max(0, totalMs - 50)) : 0;
        double endMs = request.EndSec is { } e ? Math.Clamp(e * 1000.0, startMs + 50, totalMs) : totalMs;
        bool hasRange = request.StartSec.HasValue || request.EndSec.HasValue;
        double clipMs = Math.Max(50, endMs - startMs);

        string wanted = NewFiles.FolderFor(source, AppState.Settings.Get(AppSettings.NewFilePlace), ViewerSetup.NewFilesFolder());
        string stem = NewFiles.StemFor(PathText.NameOf(source), hasRange ? startMs : null, VideoAiTexts.SuffixVideoErase.Now);
        const string ending = ".mp4";
        long need = CutRules.Expected(bytes, totalMs, clipMs);

        var spot = await NewVideoSpot(wanted, stem, ending, need, stop).ConfigureAwait(false);
        if (spot.Final == null)
            return spot.Missing > 0
                ? CutOutcome.Not(CutTrouble.NoRoom, FileTexts.NoRoom.Format(FileTexts.Bytes(spot.Missing)))
                : CutOutcome.Not(CutTrouble.Failed);

        string named = spot.Final, temp = spot.Temp!, place = spot.Where!;
        bool placed = false;
        try {
            var mp = MathParams.Current;
            var eraseReq = new VideoEraseRequest {
                SourcePath = source,
                OutputTempPath = temp,
                Boxes = request.Boxes,
                Method = request.Method,
                StartSec = request.StartSec,
                EndSec = request.EndSec,
                WindowRadius = mp.VideoEraseWindow,
                FeatherPx = mp.VideoEraseFeather,
                Paths = paths,
                ApiConfig = request.ApiConfig,
            };

            void OnProgress(double share) {
                double s = Math.Clamp(share, 0, 1);
                int pct = (int)Math.Floor(s * 100);
                job.Report(s, VideoAiTexts.JobPercent.Format(pct));
                told?.Invoke(s);
            }

            VideoEraseOutcome outcome;
            if (request.Method == VideoEraseMethod.ExternalApi) {
                outcome = await VideoEraser.RunAsync(ffmpeg, ffprobe, maker.Encoders, eraseReq, OnProgress, stop).ConfigureAwait(false);
            } else {
                using (BehindThreads.Enter())
                    outcome = await VideoEraser.RunAsync(ffmpeg, ffprobe, maker.Encoders, eraseReq, OnProgress, stop).ConfigureAwait(false);
            }

            if (outcome.Cancelled) return CutOutcome.Not(CutTrouble.Stopped);
            if (!outcome.Ok) return CutOutcome.Not(CutTrouble.Failed, outcome.Error);

            stop.ThrowIfCancellationRequested();
            string reserved = named;
            named = await Disk.Run(place, WorkRank.OnScreen, () => PutCutInPlace(temp, reserved, place, stem, ending, CutJournalFile)).ConfigureAwait(false);
            placed = true;
            CutJournal.Remove(CutJournalFile, temp);

            _ = NoteMade(named, source, MadeHow.PartCut, startMs, endMs);
            return new CutOutcome(
                named,
                !PathText.Same(place, wanted),
                startMs,
                endMs,
                CutTrouble.None,
                "",
                SubtitlesLeft: false,
                LengthMs: outcome.OutputDurationMs > 0 ? outcome.OutputDurationMs : clipMs,
                Pieces: [new Part(startMs, endMs)],
                SourceMs: totalMs);
        } finally {
            if (!placed) LetGo(temp, named);
        }
    }

    public Task<CutOutcome> UpscaleVideo(VideoUpscaleJobRequest request, Action<double>? told = null, Action<string>? why = null) {
        int scale = request.Scale >= 4 ? 4 : 2;
        string title = VideoUpscaleTexts.JobTitle.Format(PathText.NameOf(request.SourcePath), scale);
        var job = Jobs.Start(JobKind2.Make, title, doing: VideoUpscaleTexts.JobDoing.Now);
        var (now, ready, _) = Follow(request.SourcePath, 0);
        var entry = FfmpegPath == null ? null : Line.Add(job, asked: true, title, now, ready);
        if (entry != null) entry.Told = why;
        return Behind(job, async () => {
            if (entry == null) return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");
            try {
                while (true) {
                    using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                    try {
                        using (turn.Tools())
                            return await RunUpscaleVideo(now() ?? request.SourcePath, request, job, told, either.Token).ConfigureAwait(false);
                    } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { }
                }
            } finally { Line.Leave(entry); }
        });
    }

    async Task<CutOutcome> RunUpscaleVideo(
        string source,
        VideoUpscaleJobRequest request,
        JobRegistry.Handle job,
        Action<double>? told,
        CancellationToken stop) {
        if (FfmpegPath is not { } ffmpeg || FfprobePath is not { } ffprobe || clips is not { } maker)
            return CutOutcome.Not(CutTrouble.Failed, "no FFmpeg");

        using var hold = Guard.Take(source, 0, "new file");
        var (facts, bytes) = await Disk.Run(source, WorkRank.OnScreen, () => {
            var read = Ffmpeg.Probe(ffprobe, source, stop);
            long size = 0;
            try { size = new FileInfo(source).Length; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return (read, size);
        }, stop).ConfigureAwait(false);

        if (facts is not { DurationMs: > 0 })
            return CutOutcome.Not(CutTrouble.Unreadable);

        int scale = request.Scale >= 4 ? 4 : 2;
        double totalMs = facts.DurationMs;
        double startMs = request.StartSec is { } s ? Math.Clamp(s * 1000.0, 0, Math.Max(0, totalMs - 50)) : 0;
        double endMs = request.EndSec is { } e ? Math.Clamp(e * 1000.0, startMs + 50, totalMs) : totalMs;
        bool hasRange = request.StartSec.HasValue || request.EndSec.HasValue;
        double clipMs = Math.Max(50, endMs - startMs);

        string wanted = NewFiles.FolderFor(source, AppState.Settings.Get(AppSettings.NewFilePlace), ViewerSetup.NewFilesFolder());
        string stem = NewFiles.StemFor(PathText.NameOf(source), hasRange ? startMs : null, VideoUpscaleTexts.SuffixVideoUpscale.Now);
        const string ending = ".mp4";
        long need = CutRules.Expected(bytes, totalMs, clipMs) * (scale >= 4 ? 4 : 2);

        var spot = await NewVideoSpot(wanted, stem, ending, need, stop).ConfigureAwait(false);
        if (spot.Final == null)
            return spot.Missing > 0
                ? CutOutcome.Not(CutTrouble.NoRoom, FileTexts.NoRoom.Format(FileTexts.Bytes(spot.Missing)))
                : CutOutcome.Not(CutTrouble.Failed);

        string named = spot.Final, temp = spot.Temp!, place = spot.Where!;
        bool placed = false;
        try {
            var upReq = new VideoUpscaleRequest {
                SourcePath = source,
                OutputTempPath = temp,
                Method = request.Method,
                Scale = scale,
                Model = request.Model,
                StartSec = request.StartSec,
                EndSec = request.EndSec,
                Paths = paths,
                ApiConfig = request.ApiConfig,
            };

            void OnProgress(double share) {
                double s = Math.Clamp(share, 0, 1);
                int pct = (int)Math.Floor(s * 100);
                job.Report(s, VideoUpscaleTexts.JobPercent.Format(pct));
                told?.Invoke(s);
            }

            VideoUpscaleOutcome outcome;
            if (request.Method == VideoUpscaleMethod.ExternalApi) {
                outcome = await VideoUpscaler.RunAsync(ffmpeg, ffprobe, maker.Encoders, upReq, OnProgress, stop).ConfigureAwait(false);
            } else {
                using (BehindThreads.Enter())
                    outcome = await VideoUpscaler.RunAsync(ffmpeg, ffprobe, maker.Encoders, upReq, OnProgress, stop).ConfigureAwait(false);
            }

            if (outcome.Cancelled) return CutOutcome.Not(CutTrouble.Stopped);
            if (!outcome.Ok) return CutOutcome.Not(CutTrouble.Failed, outcome.Error);

            stop.ThrowIfCancellationRequested();
            string reserved = named;
            named = await Disk.Run(place, WorkRank.OnScreen, () => PutCutInPlace(temp, reserved, place, stem, ending, CutJournalFile)).ConfigureAwait(false);
            placed = true;
            CutJournal.Remove(CutJournalFile, temp);

            _ = NoteMade(named, source, MadeHow.PartCut, startMs, endMs);
            return new CutOutcome(
                named,
                !PathText.Same(place, wanted),
                startMs,
                endMs,
                CutTrouble.None,
                "",
                SubtitlesLeft: false,
                LengthMs: outcome.OutputDurationMs > 0 ? outcome.OutputDurationMs : clipMs,
                Pieces: [new Part(startMs, endMs)],
                SourceMs: totalMs);
        } finally {
            if (!placed) LetGo(temp, named);
        }
    }
}
