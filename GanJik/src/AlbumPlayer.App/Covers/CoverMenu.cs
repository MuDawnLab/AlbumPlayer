using Avalonia.Controls;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.App.Covers;

/// <summary>
/// What a thumbnail's right-click lines do, wherever the thumbnail is: a tile of the album, or the column at the right
/// of the large view. Where it is said how it went is the window's own (a card in the album, the corner line in the
/// large view).
/// </summary>
public static class CoverMenu {
    /// <summary>[Order of covers ▸] for the thumbnail that is the number-th of count.</summary>
    public static MenuEntry Order(Catalog catalog, CoverRecord cover, int number, int count) => new(CoverTexts.MenuOrder.Now) { About = CoverTexts.AboutOrder.Now, Under = [
        new MenuEntry(CoverTexts.OrderEarlier.Now, () => catalog.MoveCover(cover.Id, -1)) { Enabled = number > 1 },
        new MenuEntry(CoverTexts.OrderLater.Now, () => catalog.MoveCover(cover.Id, 1)) { Enabled = number < count },
        new MenuEntry(CoverTexts.OrderFirst.Now, () => catalog.MoveCover(cover.Id, int.MinValue)) { Enabled = number > 1 },
        MenuEntry.Divider,
        new MenuEntry(CoverTexts.OrderAuto.Now, () => catalog.AutoOrderCovers(cover.ItemId)) { Enabled = catalog.Model.AllCoversOf(cover.ItemId).Any(c => c.Rank != null) },
    ] };

    /// <summary>[Save the cover as a new file (original quality)]: made behind; how it went is said where the menu was
    /// (<paramref name="tell"/>), and a folder window says the file with [View] as after [Save as new file].</summary>
    public static MenuEntry SaveFileLine(Catalog catalog, CoverRecord cover, Action<Notice> tell, Func<bool> gone) =>
        new(CoverTexts.MenuSaveFile.Now, () => _ = SaveFile(catalog, cover, tell, gone)) { About = CoverTexts.AboutSaveFile.Now };

    static async Task SaveFile(Catalog catalog, CoverRecord cover, Action<Notice> tell, Func<bool> gone) {
        try {
            var (file, elsewhere, why) = await catalog.SaveCoverAsFile(cover);
            if (gone()) return;
            if (file == null) { tell(new Notice((why ?? CoverTexts.FileNotSaved).Now, null, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(why ?? CoverTexts.FileNotSaved) }); return; }
            tell(SavedNotice.For(file, elsewhere));
            foreach (var window in FolderWindows.Open_.ToList()) window.Reveal(file);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    /// <summary>
    /// [Copy adjustments] and [Paste adjustments]: the first keeps this thumbnail's adjustments, the second puts the ones
    /// kept on <paramref name="targets"/> (dimmed while nothing is kept). How it went is said where the menu was
    /// (<paramref name="tell"/>, or <paramref name="offer"/> for the line with [Undo] in the large view); <paramref
    /// name="from"/> is whoever asked, so that its own Ctrl+Z takes it back.
    /// </summary>
    public static IEnumerable<MenuEntry> LookLines(Catalog catalog, CoverRecord cover, IReadOnlyList<long> targets, Action<Notice> tell, Func<bool> gone,
        object? from = null, Action<string, Action>? offer = null, string copyKey = "", string pasteKey = "", Action? pasted = null) {
        yield return new MenuEntry(CoverTexts.MenuCopyLook.Now + copyKey, () => CopyLook(catalog, cover.Adjust, tell)) { About = CoverTexts.AboutCopyLook.Now };
        bool many = targets.Count > 1, can = catalog.CopiedLook != null;
        yield return new MenuEntry((many ? CoverTexts.MenuPasteLookMany.Format(targets.Count) : CoverTexts.MenuPasteLook.Now) + pasteKey, () => _ = PasteLook(catalog, targets, tell, gone, from, offer, pasted)) {
            Enabled = can, About = (can ? many ? CoverTexts.AboutPasteLookMany : CoverTexts.AboutPasteLook : CoverTexts.AboutPasteNothing).Now,
        };
    }

    /// <summary>Keeps these adjustments to paste, and says so.</summary>
    public static void CopyLook(Catalog catalog, AdjustValues look, Action<Notice> tell) {
        catalog.CopyLook(look);
        tell(new Notice(CoverTexts.LookCopied.Now, CoverTexts.LookCopiedBody.Now, NoticeKind.Done));
    }

    /// <summary>Pastes the adjustments kept on these thumbnails, and says what changed and what did not (with [Undo]).
    /// <paramref name="pasted"/> is told when it is over (on the window's thread) and something was changed: a paste that changed
    /// nothing leaves Ctrl+Z as it was.</summary>
    public static async Task PasteLook(Catalog catalog, IReadOnlyList<long> targets, Action<Notice> tell, Func<bool> gone, object? from = null, Action<string, Action>? offer = null, Action? pasted = null) {
        if (catalog.CopiedLook is not { } look || targets.Count == 0) return;
        try {
            var work = catalog.PasteLook(targets, look, from);
            // (One that takes a while says it began; the bar of the work below says how far it is.)
            if (!work.IsCompleted && targets.Count > 1) tell(new Notice(CoverTexts.LookPasting.Format(targets.Count), catalog.Playing.Busy ? CoverTexts.ClipChangingWaits.Now : null));
            var report = await work;
            if (report.Changed > 0) pasted?.Invoke();
            if (gone()) return;
            var lines = new List<string>();
            if (report.Skipped > 0) lines.Add(CoverTexts.LookPasteSkipped.Format(report.Skipped));
            if (report.Same > 0) lines.Add(CoverTexts.LookPasteSame.Format(report.Same));
            if (report.Drawn > 0) lines.Add(CoverTexts.LookPasteDrawn.Format(report.Drawn));
            if (report.Meanwhile > 0) lines.Add(CoverTexts.LookPasteMeanwhile.Format(report.Meanwhile));
            if (report.Failed > 0) lines.Add(CoverTexts.LookPasteFailed.Format(report.Failed));
            string? body = lines.Count > 0 ? string.Join("\n", lines) : null;
            var failed = report.Failed > 0 ? ProblemCase.Failed(CoverTexts.LookPasteFailed) : null;
            if (report.Stopped) { tell(new Notice(CoverTexts.LookPasteStopped.Now, body)); return; }
            if (report.Changed == 0) {
                tell(new Notice(CoverTexts.LookPasteNone.Now, body, failed != null ? NoticeKind.Warning : NoticeKind.Info) { Seconds = failed != null ? 6 : 0, Report = failed });
                return;
            }
            void Undo() => _ = UndoPaste(catalog, tell, gone, from);
            // (In the large view: one line with [Undo] beside the thumbnails; what was left out is said in the corner.)
            if (offer != null) {
                offer(CoverTexts.LookPasted.Format(report.Changed), Undo);
                if (body != null) tell(new Notice(body, null, failed != null ? NoticeKind.Warning : NoticeKind.Info) { Seconds = 6, Report = failed });
                return;
            }
            tell(new Notice(CoverTexts.LookPasted.Format(report.Changed), body, NoticeKind.Done) {
                Actions = [new NoticeAction(CoverTexts.LookUndoButton.Now, Undo)], Seconds = 6, Report = failed,
            });
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    /// <summary>Takes the last paste back (with <paramref name="from"/>: only one made from there), and says so. False when there was none to take back.</summary>
    public static async Task<bool> UndoPaste(Catalog catalog, Action<Notice> tell, Func<bool> gone, object? from = null) {
        try {
            if (await catalog.UndoPaste(from) is not { } report) return false;
            if (!gone()) tell(new Notice(CoverTexts.LookPasteUndone.Format(report.Back), report.Kept > 0 ? CoverTexts.LookUndoKept.Format(report.Kept) : null, NoticeKind.Done));
            return true;
        } catch (Exception problem) { ErrorLog.Quiet(problem); return true; }
    }

    /// <summary>[How long it moves…]: only the length; the moving part is made again behind, and the rest of each cover stays as it is.</summary>
    /// <param name="first">The one whose length the small window begins with.</param>
    public static async Task ChangeClips(Window owner, Catalog catalog, CoverRecord first, IReadOnlyList<CoverRecord> all, Action<Notice> tell, Func<bool> gone) {
        try {
            var covers = all.Where(catalog.CanChangeClip).DistinctBy(c => c.Id).ToList();
            if (covers.Count == 0) return;
            List<Task<ClipAnswer>> works;
            using (AlbumPlayer.App.Shell.AppWindow.KeepInputAlive()) {
                if (await ClipLengthWindow.Ask(owner, catalog.ClipSecondsOf(first), covers.Count) is not { } seconds) return;
                covers.RemoveAll(c => catalog.ClipIs(c, seconds));
                if (covers.Count == 0) return;
                works = covers.Select(c => catalog.ChangeClipLength(c.Id, seconds)).ToList();
                if (!gone()) tell(new Notice(CoverTexts.ClipChanging.Format(seconds), catalog.Playing.Busy ? CoverTexts.ClipChangingWaits.Now : null));
            }
            var answers = await Task.WhenAll(works);
            if (gone() || !answers.Any(a => a is ClipAnswer.NoOriginal or ClipAnswer.Failed)) return;
            tell(new Notice(CoverTexts.ClipNotChanged.Now, (answers.Contains(ClipAnswer.NoOriginal) ? CoverTexts.ClipPlugIn : CoverTexts.ClipLogged).Now, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(CoverTexts.ClipNotChanged) });
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // ----- Windows Share -----

    static readonly HashSet<nint> trackedShareHandles = new();

    /// <summary>Opens the Windows Share window for these files (originals or prepared thumbnail copies).</summary>
    public static async Task ShareFiles(Window owner, IReadOnlyList<string> paths, Action<Notice> tell, Func<bool> gone) {
        try {
            var ready = await Task.Run(() => paths.Where(p => !string.IsNullOrEmpty(p) && System.IO.File.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
            if (gone()) return;
            if (ready.Count == 0) { tell(new Notice(WorkTexts.ShareEmpty.Now, null, NoticeKind.Warning) { Seconds = 4 }); return; }
            nint handle = owner.TryGetPlatformHandle()?.Handle ?? 0;
            if (handle == 0) { tell(new Notice(WorkTexts.ShareFailed.Now, null, NoticeKind.Warning) { Seconds = 5 }); return; }
            if (trackedShareHandles.Add(handle)) {
                nint captured = handle;
                owner.Closed += (_, _) => { trackedShareHandles.Remove(captured); ShellCalls.ReleaseShareWindow(captured); };
            }
            string title = ready.Count == 1 ? PathText.NameOf(ready[0]) : WorkTexts.ShareCountTitle.Format(ready.Count);
            if (!ShellCalls.ShareFiles(handle, ready, title))
                tell(new Notice(WorkTexts.ShareFailed.Now, null, NoticeKind.Warning) { Seconds = 5 });
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }
}
