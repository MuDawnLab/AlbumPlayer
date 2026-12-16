using System.IO;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows.Shell;
using Avalonia.Controls;

namespace AlbumPlayer.App.Covers;

internal sealed record ShareItem(string Path, MediaKind Kind, CoverRecord? Cover) {
    public string Name => PathText.NameOf(Path);
}

internal static class Sharing {
    internal static List<MenuEntry> Menu(Window owner, Catalog catalog, IReadOnlyList<ShareItem> items, Action<Notice> tell, Func<bool> gone) {
        MenuEntry Group(bool copy) {
            var choices = new List<MenuEntry>();
            foreach (var choice in AppSettings.DragOut.Choices) {
                var what = choice.Value;
                bool enabled = what switch {
                    AppSettings.DragOriginal => true,
                    AppSettings.DragClip => items.Any(i => i.Cover?.HasClip == true),
                    _ => items.Any(i => i.Cover != null),
                };
                choices.Add(new MenuEntry(choice.Label.Now, () => _ = Send(owner, catalog, items, what, copy, false, tell, gone)) {
                    Bold = what == AppState.Settings.Get(AppSettings.DragOut), Enabled = enabled
                });
            }
            if (copy && items.Any(i => i.Cover != null))
                choices.Add(new MenuEntry(WorkTexts.CopyCoverForUpload.Now, () => _ = Send(owner, catalog, items, AppSettings.DragCover, true, true, tell, gone)) { About = WorkTexts.AboutCopyCoverForUploadFull.Now });
            return new MenuEntry(copy ? WorkTexts.Copy.Now : L.P("공유", "Share")) { Under = choices };
        }
        return [Group(true), Group(false)];
    }

    static bool HasOriginal(LibraryModel model, ShareItem item) {
        IoGuard.AssertOffUi();
        long? id = item.Cover?.ItemId;
        if (id == null && model.Volumes.TryStore(item.Path, out var place)) id = model.ItemAt(place)?.Id;
        return id is long known ? Catalog.SameSource(model, known, item.Path) : File.Exists(item.Path);
    }

    internal static List<string> Prepare(Catalog catalog, LibraryModel model, IReadOnlyList<ShareItem> items, string what, CancellationToken stop, IReadOnlyDictionary<string, string>? parts = null) {
        IoGuard.AssertOffUi();
        var files = new List<string>();
        var covered = items.Where(i => i.Cover != null).DistinctBy(i => i.Cover!.Id).ToList();
        if (what == AppSettings.DragClip) {
            foreach (var i in covered.Where(i => i.Cover!.HasClip)) {
                stop.ThrowIfCancellationRequested();
                if (catalog.CopyClipOnWorker(i.Cover!, i.Name) is { } clip) files.Add(clip);
            }
            return files;
        }
        if (what != AppSettings.DragOriginal) {
            var pictures = catalog.NamedCoverCopies(covered.Select(i => (i.Cover!, i.Name, i.Path, i.Kind, i.Cover!.ItemId)).ToList(), model, stop);
            for (int index = 0; index < covered.Count; index++) {
                var cover = covered[index].Cover!;
                if (pictures[index] is { } path) files.Add(path);
                if (what is AppSettings.DragAll or AppSettings.DragCoverAndMoving) {
                    foreach (var row in MadeRules.MovingFor(model.Made.Of(cover.ItemId), model.ShownCoversOf(cover.ItemId), cover.Id))
                        if (model.Item(row.ItemId) is { RecycledUtc: 0, MissingSinceUtc: 0 } item && model.PathOf(item) is { } made
                            && Catalog.SameSource(model, item.Id, made)) files.Add(made);
                }
            }
        }
        if (what is AppSettings.DragOriginal or AppSettings.DragBoth or AppSettings.DragAll) {
            foreach (var i in items.DistinctBy(i => i.Path, StringComparer.OrdinalIgnoreCase)) {
                stop.ThrowIfCancellationRequested();
                if (parts != null && parts.TryGetValue(i.Path, out string? part)) {
                    if (!PathText.Same(part, i.Path) && File.Exists(part)) files.Add(part);
                } else if (HasOriginal(model, i)) files.Add(i.Path);
            }
        }
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static async Task Send(Window owner, Catalog catalog, IReadOnlyList<ShareItem> items, string what, bool copy, bool upload, Action<Notice> tell, Func<bool> gone) {
        try {
            var model = catalog.Model;
            int limit = AppState.Settings.Get(AppSettings.ShareLimit);
            int seconds = AppState.Settings.Get(AppSettings.ShareSeconds);
            var parts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (limit > 0 && what is AppSettings.DragOriginal or AppSettings.DragBoth or AppSettings.DragAll) {
                var large = await Task.Run(() => items.Where(i => i.Kind == MediaKind.Video && HasOriginal(model, i) && new FileInfo(i.Path).Length > limit * 1048576L)
                    .DistinctBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList());
                if (gone()) return;
                if (large.Count > 0) {
                    var ask = new LargeVideos(limit, seconds, large.Count, copy);
                    await ask.ShowDialog(owner);
                    if (gone() || ask.Short == null) return;
                    if (ask.Short == true) {
                        tell(new Notice(WorkTexts.GettingReady.Now) { Seconds = 2 });
                        foreach (var i in large) {
                            var part = await Task.Run(() => HasOriginal(model, i) ? catalog.ShortShare(i.Path, i.Cover?.SceneMs ?? 0, seconds) : null);
                            if (part == null) { tell(new Notice(CoverTexts.FileNotSaved.Now, i.Name, NoticeKind.Warning)); return; }
                            parts.Add(i.Path, part);
                        }
                    }
                }
            }
            if (gone()) return;
            if (what != AppSettings.DragOriginal) tell(new Notice(WorkTexts.GettingReady.Now) { Seconds = 2 });
            var files = await Task.Run(() => Prepare(catalog, model, items, what, CancellationToken.None, parts: parts));
            if (gone()) return;
            if (files.Count == 0) {
                tell(new Notice((what == AppSettings.DragOriginal ? FolderTexts.OriginalGone : WorkTexts.CoverFileGone).Now, null, NoticeKind.Warning));
                return;
            }
            if (!copy) { await CoverMenu.ShareFiles(owner, files, tell, gone); return; }
            bool ok = await Task.Run(() => FileClipboard.SetFiles(files, false, upload ? string.Join(" ", files.Select(path => $"\"{path}\"")) : null));
            if (ok) FileMarks.Clear();
            if (!gone()) tell(ok ? new Notice(WorkTexts.Copied.Now, (upload ? WorkTexts.UploadBody : WorkTexts.CopiedBody).Now, NoticeKind.Done)
                : new Notice(WorkTexts.ClipboardBusy.Now, null, NoticeKind.Warning));
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            if (!gone()) tell(new Notice(WorkTexts.CoverFileGone.Now, null, NoticeKind.Warning));
        }
    }

    sealed class LargeVideos : AskingWindow {
        public bool? Short { get; private set; }
        public LargeVideos(int mb, int seconds, int count, bool copy) : base(copy ? WorkTexts.Copy : WorkTexts.ShareWindows, 500) {
            Line(L.PF("{0} MB를 넘는 영상이 {1}개 있어요.", "{1} videos exceed {0} MB.", mb, count), 15);
            Line(L.P("짧게 자를 때 썸네일 장면이 없는 영상은 처음부터 잘라요. 실제 시작은 조금 이를 수 있어요. 원본은 그대로예요.",
                "Without a thumbnail scene, clips start at the beginning. Clips may start slightly earlier. Originals stay unchanged."), 13);
            Action(WorkTexts.Cancel.Now, Close);
            Action(copy ? L.P("그대로 복사", "Copy as is") : L.P("그대로 보내기", "Send as is"), () => { Short = false; Close(); });
            Action(copy ? L.PF("썸네일 장면 앞뒤로 {0}초만 복사", "Copy {0}s on each side", seconds)
                : L.PF("썸네일 장면 앞뒤로 {0}초만 보내기", "Send {0}s on each side", seconds), () => { Short = true; Close(); });
            Finish();
        }
    }
}
