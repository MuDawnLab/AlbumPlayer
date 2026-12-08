using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using GanJik.Core;
using GanJik.Media;
using GanJik.Media.Ai;
using GanJik.Media.Mpv;
using GanJik.Windows;
using SkiaSharp;

namespace GanJik.App.Background;

// Offline auto-thumbnail queue jobs (내용 파악 도와주는 자동 썸네일 만들기):
// Uses MakeLine so it respects MakeWhen (pause while playing, slow mode, StartAll/HoldAll, QueueWindow progress/cancel)
// and persists in makings-waiting.txt across restarts.
public sealed partial class Catalog {
    /// <summary>Queues offline automatic thumbnail creation for one or more videos on <see cref="Line"/>.</summary>
    public int QueueAutoCovers(IReadOnlyList<string> videoPaths, int countPerVideo, bool skipExisting) {
        if (!canWrite || FfmpegPath == null || videoPaths.Count == 0) return 0;
        int count = Math.Clamp(countPerVideo, 1, 4);
        int queued = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in videoPaths) {
            if (string.IsNullOrWhiteSpace(path) || !seen.Add(path)) continue;
            QueueAutoCoverOne(path, count, skipExisting, known: 0, kept: false);
            queued++;
        }
        return queued;
    }

    internal void QueueAutoCoverOne(string source, int countPerVideo, bool skipExisting, long known, bool kept) {
        if (!canWrite || FfmpegPath == null) return;
        int count = Math.Clamp(countPerVideo, 1, 4);
        string title = CoverTexts.AutoJob.Format(PathText.NameOf(source));
        var job = Jobs.Start(JobKind2.Make, title, doing: CoverTexts.AutoDoing.Now);
        var (where, ready, id) = Follow(source, known);
        var entry = Line.Add(job, asked: true, title, where, ready, AutoCoverLine(source, count, skipExisting, id), kept);
        entry.CooperativePause = true;

        var work = Task.Run(async () => {
            try {
                List<AutoCoverPick>? picks = null;
                double durationMs = 0;
                int nextPickIndex = 0;
                int savedCount = 0;
                while (true) {
                    using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                    string path = where() ?? source;
                    if (string.IsNullOrEmpty(path) || !File.Exists(path)) {
                        job.Failed(CoverTexts.PartMissing.Now);
                        return;
                    }

                    // Check skipExisting right before starting work so newly created covers are respected,
                    // but do not abort mid-job after we already saved some picks and yielded on turn.Again.
                    if (skipExisting && savedCount == 0 && HasShownCover(path)) {
                        job.Done();
                        return;
                    }

                    using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                    if (picks == null) {
                        try {
                            using (Guard.Take(path, 0, "auto cover"))
                            using (turn.Tools())
                            using (BehindThreads.Enter()) {
                                YuNetDetector? detector = null;
                                try {
                                    if (YuNetDetector.Available(FaceEngine.DefaultFolder))
                                        detector = new YuNetDetector(FaceEngine.DefaultFolder, threads: 2);
                                    double targetAspect = AppState.Settings.CellShape;
                                    (picks, durationMs) = await AutoCoverAnalyzer.AnalyzeAsync(
                                        FfmpegPath!, FfprobePath, path, count, targetAspect, detector,
                                        share => job.Report(share),
                                        stop => turn.WaitWhilePausedAsync(stop),
                                        either.Token).ConfigureAwait(false);
                                } finally {
                                    detector?.Dispose();
                                }
                            }
                        } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) {
                            continue;
                        }

                        if (picks.Count == 0) {
                            job.Failed(CoverTexts.PartNoScenes.Now);
                            return;
                        }
                    }

                    bool retry = false;
                    for (int i = nextPickIndex; i < picks.Count; i++) {
                        job.Stop.ThrowIfCancellationRequested();
                        await turn.WaitWhilePausedAsync(job.Stop).ConfigureAwait(false);
                        var pick = picks[i];
                        SKBitmap? fullScene;
                        try {
                            using (turn.Tools())
                            using (BehindThreads.Enter())
                                fullScene = Ffmpeg.SceneAt(FfmpegPath!, path, pick.SceneMs, either.Token);
                        } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) {
                            retry = true;
                            break;
                        }
                        if (fullScene == null) {
                            nextPickIndex = i + 1;
                            continue;
                        }
                        RawFrame raw;
                        using (fullScene) raw = BitmapToRawFrame(fullScene, pick.SceneMs);

                        var outcome = await SaveCover(new CoverDraft {
                            Path = path,
                            SceneMs = pick.SceneMs,
                            Crop = pick.Crop,
                            Frame = raw,
                            DurationMs = durationMs,
                        }).ConfigureAwait(false);
                        if (outcome.Made) savedCount++;
                        nextPickIndex = i + 1;
                        job.Report(0.85 + 0.15 * nextPickIndex / picks.Count);
                    }
                    if (retry && nextPickIndex < picks.Count) continue;

                    if (savedCount > 0) job.Done();
                    else job.Failed(CoverTexts.PartNoScenes.Now);
                    return;
                }
            } catch (OperationCanceledException) {
                job.Cancelled();
            } catch (Exception problem) {
                ErrorLog.Quiet(problem);
                job.Failed(problem.Message);
            } finally {
                Line.Leave(entry);
            }
        });
        moving = Task.WhenAll(moving, work);
    }

    bool HasShownCover(string path) {
        var now = model;
        string real = Volumes.RealPath(path);
        if (real.StartsWith(@"\\", StringComparison.Ordinal)) {
            var item = now.ItemAt(new StoredPath(StoredPath.NoVolume, real));
            return item != null && now.ShownCoversOf(item.Id).Count > 0;
        }
        if (now.Volumes.TryStore(real, out var place) && now.ItemAt(place) is { } found)
            return now.ShownCoversOf(found.Id).Count > 0;
        return false;
    }

    static RawFrame BitmapToRawFrame(SKBitmap bitmap, double timeMs) {
        int w = bitmap.Width, h = bitmap.Height, stride = w * 4;
        var data = GC.AllocateUninitializedArray<byte>(stride * h);
        nint src = bitmap.GetPixels();
        for (int y = 0; y < h; y++)
            Marshal.Copy(src + y * bitmap.RowBytes, data, y * stride, stride);
        return new RawFrame(w, h, stride, data, timeMs);
    }

    static string AutoCoverLine(string source, int countPerVideo, bool skipExisting, long item) =>
        string.Join("\t", "autocover", item.ToString(Inv), Esc(source), countPerVideo.ToString(Inv), skipExisting ? "1" : "0");
}
