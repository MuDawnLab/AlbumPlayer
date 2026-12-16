using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using SkiaSharp;

namespace AlbumPlayer.App.Background;

// Offline auto-thumbnail queue jobs (내용 파악 도와주는 자동 썸네일 만들기):
// Uses MakeLine so it respects MakeWhen (pause while playing, slow mode, StartAll/HoldAll, QueueWindow progress/cancel)
// and persists in makings-waiting.txt across restarts.
public sealed partial class Catalog {
    /// <summary>What a run of automatic thumbnails was handed to the line: how many videos, and, when all of them ended, how many
    /// thumbnails were made and how many videos got none.</summary>
    public sealed record AutoCoverRun(int Queued, Task<(int Made, int Missed)> Ended);

    /// <summary>Queues offline automatic thumbnail creation for one or more videos on <see cref="Line"/>.</summary>
    /// <param name="straight">Started at once: it waits neither for [Start all] nor behind the others, and still rests while a
    /// video plays as the making settings say.</param>
    public AutoCoverRun QueueAutoCovers(IReadOnlyList<string> videoPaths, int countPerVideo, bool skipExisting, bool straight = false) {
        if (!canWrite || FfmpegPath == null || videoPaths.Count == 0) return new AutoCoverRun(0, Task.FromResult((0, 0)));
        int count = Math.Clamp(countPerVideo, 1, 4);
        var works = new List<Task<int>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in videoPaths) {
            if (string.IsNullOrWhiteSpace(path) || !seen.Add(path)) continue;
            works.Add(QueueAutoCoverOne(path, count, skipExisting, known: 0, kept: false, straight));
        }
        var ended = Task.WhenAll(works).ContinueWith(all => {
            if (!all.IsCompletedSuccessfully) return (0, works.Count);
            int[] made = all.Result;
            return (made.Where(n => n > 0).Sum(), made.Count(n => n == 0));
        }, TaskScheduler.Default);
        return new AutoCoverRun(works.Count, ended);
    }

    // The people named in the face records (none when faces were never looked for), read again after two minutes so a name
    // given meanwhile counts.
    (long At, IReadOnlyList<(string Name, float[] Numbers)> People)? namedPeople;

    async Task<IReadOnlyList<(string Name, float[] Numbers)>> NamedPeopleNow() {
        long now = Environment.TickCount64;
        if (namedPeople is { } known && now - known.At < 120_000) return known.People;
        IReadOnlyList<(string Name, float[] Numbers)> people = [];
        try {
            if (await FaceStoreNow(make: false).ConfigureAwait(false) is { } store && await store.Opened.ConfigureAwait(false) == DbOpenState.Ready)
                people = await store.NamedPeople().ConfigureAwait(false);
        } catch (Exception problem) when (problem is RecordsClosedException or Microsoft.Data.Sqlite.SqliteException or IOException) {
            ErrorLog.Quiet(problem);
        }
        namedPeople = (now, people);
        return people;
    }

    /// <returns>How many thumbnails it made (0: none, or it was stopped; -1: skipped, as it has a thumbnail already).</returns>
    internal Task<int> QueueAutoCoverOne(string source, int countPerVideo, bool skipExisting, long known, bool kept, bool straight = false, string? checkpoint = null) {
        if (!canWrite || FfmpegPath == null) return Task.FromResult(0);
        int count = Math.Clamp(countPerVideo, 1, 4);
        string title = CoverTexts.AutoJob.Format(PathText.NameOf(source));
        var job = Jobs.Start(JobKind2.Make, title, doing: CoverTexts.AutoDoing.Now);
        var (where, ready, id) = Follow(source, known);
        var entry = Line.Add(job, asked: true, title, where, ready, AutoCoverLine(source, count, skipExisting, id, straight) + (checkpoint == null ? "" : "\t" + checkpoint), kept, straight);
        entry.CooperativePause = true;

        var work = Task.Run(async () => {
            try {
                List<AutoCoverPick>? picks = null;
                double durationMs = 0;
                int nextPickIndex = 0;
                int savedCount = 0;
                string? identity = null;
                long before = 0;
                while (true) {
                    using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                    string? path = where();
                    if (string.IsNullOrEmpty(path) || FileIdentity.Of(path) is not { IsFolder: false } stamp) {
                        job.Failed(CoverTexts.PartMissing.Now);
                        return 0;
                    }

                    string current = FormattableString.Invariant($"{stamp.VolumeSerial}:{stamp.FileId}:{stamp.Size}:{stamp.CreatedFt}:{stamp.ModifiedFt}");
                    identity ??= current;
                    if (identity != current || (checkpoint != null && picks == null &&
                        !RestorePicks(checkpoint, current, out picks, out durationMs, out before))) {
                        job.Failed(CoverTexts.PartMissing.Now);
                        return 0;
                    }
                    // Check skipExisting right before starting work so newly created covers are respected,
                    // but do not abort mid-job after we already saved some picks and yielded on turn.Again.
                    if (skipExisting && checkpoint == null && savedCount == 0 && HasShownCover(path)) {
                        job.Done();
                        return -1;
                    }

                    using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                    if (picks == null) {
                        try {
                            var named = await NamedPeopleNow().ConfigureAwait(false);
                            using (Guard.Take(path, 0, "auto cover"))
                            using (turn.Tools())
                            using (BehindThreads.Enter())
                            using (var faces = AutoFaceFinder.Open(FaceEngine.DefaultFolder, threads: 2)) {
                                // Cut in the number of cells nearest the video's shape, unless one cell was chosen or the
                                // grid shows every file in one cell.
                                var settings = AppState.Settings;
                                bool fitCells = settings.Get(AppSettings.AutoCoverShape) != AppSettings.AutoShapeOne && settings.Get(AppSettings.WideTiles);
                                (picks, durationMs) = await AutoCoverAnalyzer.AnalyzeAsync(
                                    FfmpegPath!, FfprobePath, path, count, settings.CellShape, fitCells, faces, named,
                                    share => job.Report(share),
                                    stop => turn.WaitWhilePausedAsync(stop),
                                    either.Token).ConfigureAwait(false);
                            }
                        } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) {
                            continue;
                        }

                        if (picks.Count == 0) {
                            job.Failed(CoverTexts.PartNoScenes.Now);
                            return 0;
                        }
                        // Save the chosen frames before writing any of them. A restart can then distinguish
                        // a frame already committed by this request from a pre-existing thumbnail.
                        before = model.AllCoversOf(Follow(path).Id).Select(c => c.Id).DefaultIfEmpty().Max();
                        checkpoint = string.Join(";", current, before.ToString(Inv), R(durationMs),
                            string.Join(";", picks.Select(p => string.Join(",", R(p.SceneMs), R(p.Crop.X), R(p.Crop.Y), R(p.Crop.Width), R(p.Crop.Height)))));
                        entry.Stored = AutoCoverLine(path, count, skipExisting, id, straight) + "\t" + checkpoint;
                        WriteWaiting();
                    }

                    bool retry = false;
                    for (int i = nextPickIndex; i < picks.Count; i++) {
                        job.Stop.ThrowIfCancellationRequested();
                        await turn.WaitWhilePausedAsync(job.Stop).ConfigureAwait(false);
                        var pick = picks[i];
                        if (kept && model.AllCoversOf(Follow(path).Id).Any(c => c.Id > before && c.SceneMs == pick.SceneMs)) {
                            savedCount++;
                            nextPickIndex = i + 1;
                            continue;
                        }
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

                        await turn.WaitWhilePausedAsync(job.Stop).ConfigureAwait(false);
                        if (FileIdentity.Of(path)?.Matches(stamp) != true) {
                            job.Failed(CoverTexts.PartMissing.Now);
                            return savedCount;
                        }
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
                    return savedCount;
                }
            } catch (OperationCanceledException) {
                job.Cancelled();
                return 0;
            } catch (Exception problem) {
                ErrorLog.Quiet(problem);
                job.Failed(problem.Message);
                return 0;
            } finally {
                Line.Leave(entry);
            }
        });
        moving = Task.WhenAll(moving, work);
        return work;
    }

    static bool RestorePicks(string saved, string identity, out List<AutoCoverPick> picks, out double duration, out long before) {
        picks = [];
        duration = 0;
        before = 0;
        var fields = saved.Split(';');
        if (fields.Length is < 4 or > 7 || fields[0] != identity || !long.TryParse(fields[1], NumberStyles.None, Inv, out before)
            || !Number(fields[2], out duration) || duration < 0) return false;
        foreach (string scene in fields.Skip(3)) {
            var values = scene.Split(',');
            if (values.Length != 5 || !Number(values[0], out double ms) || ms < 0 ||
                !Number(values[1], out double x) || !Number(values[2], out double y) ||
                !Number(values[3], out double width) || !Number(values[4], out double height) || width <= 0 || height <= 0) return false;
            picks.Add(new AutoCoverPick(ms, new CropFraction(x, y, width, height), 0, false));
        }
        return true;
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

    static string AutoCoverLine(string source, int countPerVideo, bool skipExisting, long item, bool straight) =>
        string.Join("\t", "autocover", item.ToString(Inv), Esc(source), countPerVideo.ToString(Inv), skipExisting ? "1" : "0", straight ? "1" : "0");
}
