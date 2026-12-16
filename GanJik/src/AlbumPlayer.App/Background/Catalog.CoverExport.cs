using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

public sealed partial class Catalog {
    readonly ConcurrentDictionary<long, JobRegistry.Handle> exports = new();

    void CancelExport(long id) {
        if (exports.TryRemove(id, out var job)) Jobs.Cancel(job.Id);
    }

    void UpdateExport(CoverRecord cover, bool? once = null, Task? full = null) {
        if (once ?? AppState.Settings.Get(AppSettings.CoverExport)) _ = QueueExport(cover, full);
        else CancelExport(cover.Id);
    }

    internal Task<string?> QueueExport(CoverRecord cover, Task? full = null) => QueueExport(cover, AppState.Settings.Get(AppSettings.NewFilePlace),
        ViewerSetup.NewFilesFolder(), AppState.Settings.Get(AppSettings.CoverReplace), kept: false, full);

    void ResumeExport(string[] p, long item) {
        if (p.Length != 7 || !long.TryParse(p[2], System.Globalization.NumberStyles.None, Inv, out long id)
            || !int.TryParse(p[3], System.Globalization.NumberStyles.None, Inv, out int revision)
            || p[4] is not (AppSettings.NewFileBeside or AppSettings.NewFileSubfolder or AppSettings.NewFileTogether)
            || p[5] is not ("0" or "1") || !Path.IsPathFullyQualified(Unesc(p[6]))) return;
        if (Model.Cover(id) is not { TrashedUtc: 0 } cover || cover.ItemId != item || cover.Revision != revision || Model.Item(item) == null) return;
        _ = QueueExport(cover, p[4], Unesc(p[6]), p[5] == "1", kept: true);
    }

    Task<string?> QueueExport(CoverRecord cover, string place, string together, bool replace, bool kept, Task? full = null) {
        var (now, ready, _) = Follow(OriginalOf(cover) ?? "", cover.ItemId);
        string name = PathText.NameOf(now() ?? Model.Item(cover.ItemId)?.Place.Name ?? "");
        string title = L.PF("‘{0}’ 썸네일을 JPG로 저장", "Save the thumbnail of ‘{0}’ as JPG", name);
        string stored = string.Join("\t", "jpg", cover.ItemId.ToString(Inv), cover.Id.ToString(Inv), cover.Revision.ToString(Inv),
            place, replace ? "1" : "0", Esc(together));
        CancelExport(cover.Id);
        var job = Jobs.Start(JobKind2.Make, title, doing: FolderTexts.DoingNewFile.Now);
        exports[cover.Id] = job;
        var entry = Line.Add(job, asked: true, title, now, ready, stored, kept);
        if (!kept && !IoGuard.OnUi) WriteWaiting();
        var task = Task.Run(async () => {
            try {
                // A frame captured from playback may differ from the nearest frame found by seeking.
                // When keeping it in the library, export that same picture as soon as it is complete.
                if (full != null) await full.WaitAsync(job.Stop).ConfigureAwait(false);
                while (true) {
                    using var turn = await Line.Take(entry, job.Stop).ConfigureAwait(false);
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(job.Stop, turn.Again);
                    try {
                        either.Token.ThrowIfCancellationRequested();
                        if (!CurrentExport(cover)) throw new OperationCanceledException();
                        if (now() is not { Length: > 0 } original) { job.Failed(CoverTexts.SaveFileNoOriginal.Now); return null; }
                        using var hold = Guard.Take(original, cover.Id, "export");
                        string? file;
                        using (turn.Tools()) {
                            var folder = NewFiles.FolderFor(original, place, together);
                            file = ExportPicture(cover, original, folder, replace, kept, either.Token);
                        }
                        if (file == null) {
                            either.Token.ThrowIfCancellationRequested();
                            job.Failed(CoverTexts.FileNotSaved.Now);
                        } else {
                            await NoteMade(file, original, MadeHow.NewFile, cover.SceneMs).ConfigureAwait(false);
                            job.Done(file);
                            Made(file);
                        }
                        return file;
                    } catch (OperationCanceledException) when (!job.Stop.IsCancellationRequested && turn.Again.IsCancellationRequested) { }
                }
            } catch (OperationCanceledException) { job.Cancelled(); return null; }
            catch (Exception problem) { ErrorLog.Quiet(problem); job.Failed(problem.Message); return null; }
            finally {
                exports.TryRemove(new KeyValuePair<long, JobRegistry.Handle>(cover.Id, job));
                Line.Leave(entry);
            }
        });
        moving = Task.WhenAll(moving, task);
        return task;
    }

    bool CurrentExport(CoverRecord cover) => Model.Cover(cover.Id) is { TrashedUtc: 0 } current
        && current.ItemId == cover.ItemId && current.Revision == cover.Revision;

    static string Digest(string path) {
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    // A delayed render must never read a different picture that took the original's name.
    internal static bool SameSource(LibraryModel model, long itemId, string path) =>
        model.Item(itemId) is { RecycledUtc: 0 } item && PathText.Same(model.PathOf(item), path)
        && FileIdentity.Of(path) is { IsFolder: false } stamp
        && OriginalRules.LooksSame(item, stamp.Size, stamp.ModifiedFt, stamp.CreatedFt, item.FileId == 0 ? 0 : stamp.FileId)
        && (item.Size == 0 || item.Size == stamp.Size) && (item.ModifiedFt == 0 || stamp.ModifiedFt == item.ModifiedFt);

    string? ExportPicture(CoverRecord cover, string original, string wanted, bool replace, bool kept, CancellationToken stop) {
        string record = Path.Combine(paths.CoverFolder(cover.Id), "export.txt");
        string journal = record + ".pending";
        string revision = cover.Revision.ToString(Inv);
        string stem = NewFiles.StemFor(PathText.NameOf(original), cover.SceneMs, CoverTexts.EditedSuffix.Now);
        string? temp = null;
        try {
            if (!SameSource(Model, cover.ItemId, original)) return null;
            // The journal is written before publication and becomes the receipt afterwards. A crash between
            // the two renames may leave a finished JPG and only its journal. Never publish that request twice.
            bool Valid(string[] lines) => lines is [var path, var hash, _] && !PathText.Same(path, original)
                && Path.GetExtension(path).Equals(".jpg", StringComparison.OrdinalIgnoreCase) && File.Exists(path) && Digest(path) == hash;
            if (File.Exists(journal) && Valid(File.ReadAllLines(journal))) File.Move(journal, record, true);
            string[] previous = File.Exists(record) ? File.ReadAllLines(record) : [];
            bool unchanged = Valid(previous);
            if (kept && previous is [_, _, var done] && done == revision) {
                if (!unchanged) throw new OperationCanceledException();
                return previous[0];
            }
            if (unchanged && previous[2] == revision && PathText.Same(Path.GetDirectoryName(previous[0]), wanted)) return previous[0];
            string? source = FullOf(cover) ?? (temp = RenderFullForShare(cover, original, FileKinds.Of(original), stop));
            if (source == null) return null;
            string digest = Digest(source);
            foreach (string where in ViewerSetup.NewFilePlaces(wanted)) {
                string? pending = null;
                try {
                    stop.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(where);
                    bool samePlace = unchanged && PathText.Same(Path.GetDirectoryName(previous[0]), where);
                    if (samePlace && previous[2] == revision) return previous[0];
                    pending = Path.Combine(where, Guid.NewGuid().ToString("N") + ".tmp");
                    File.Copy(source, pending);
                    stop.ThrowIfCancellationRequested();
                    bool overwrite = replace && samePlace && Valid(previous);
                    for (int n = 1; ; n++) {
                        string target = overwrite ? previous[0] : Path.Combine(where, (n == 1 ? stem : $"{stem} ({n})") + ".jpg");
                        if (!overwrite && File.Exists(target)) continue;
                        File.WriteAllLines(journal, [target, digest, revision]);
                        stop.ThrowIfCancellationRequested();
                        if (!CurrentExport(cover)) throw new OperationCanceledException();
                        if (!SameSource(Model, cover.ItemId, original)) return null;
                        if (overwrite && !Valid(previous)) { overwrite = false; n = 0; continue; }
                        try { File.Move(pending, target, overwrite); }
                        catch (IOException) when (!overwrite && File.Exists(target)) { continue; }
                        pending = null;
                        try { File.Move(journal, record, true); }
                        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
                        return target;
                    }
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or NotSupportedException) {
                    ErrorLog.Quiet(problem);
                } finally { if (pending != null) DeleteQuietly(pending); }
            }
            return null;
        } finally { if (temp != null) DeleteQuietly(temp); }
    }
}
