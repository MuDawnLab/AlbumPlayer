using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Grid;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Files;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// Files that were cut and wait to be pasted are drawn faded in every folder window, like File Explorer. The mark
/// goes when they are pasted, or when something else is put on the clipboard.
/// </summary>
public static class FileMarks {
    static readonly HashSet<string> cut = new(StringComparer.OrdinalIgnoreCase);   // screen thread only
    static uint sequence;

    public static event Action? Changed;
    public static bool IsCut(string path) => cut.Count > 0 && cut.Contains(path);

    public static void SetCut(IEnumerable<string> paths, uint clipboardSequence) {
        cut.Clear();
        foreach (string path in paths) cut.Add(path);
        sequence = clipboardSequence;
        Changed?.Invoke();
    }

    public static void Clear() {
        if (cut.Count == 0) return;
        cut.Clear();
        Changed?.Invoke();
    }

    /// <summary>Asked when a window comes to the front: something else on the clipboard ends the faded look.</summary>
    public static void ClipboardMayHaveChanged() {
        if (cut.Count > 0 && FileClipboard.Sequence != sequence) Clear();
    }
}

// File work in the folder window: copy, cut and paste through the Windows clipboard, dragging (inside the window,
// to the folder tree, to another window or another program), renaming, the Recycle Bin, undo, finding an original
// again, File Explorer's own menu, and the file queue's button. Everything asked of a disk is asked behind.
public sealed partial class FolderWindow {
    /// <summary>The originals of the drag that began in GanJik and is going on right now (screen thread only): what
    /// a folder of GanJik takes to move them itself, with their covers and tags. Null when no such drag is on.</summary>
    internal static IReadOnlyList<string>? DraggingNow { get; private set; }

    /// <summary>For the checks: stands in for the drag itself (which needs a real mouse).</summary>
    internal static Action<IReadOnlyList<string>>? DragForChecks { get; set; }

    readonly Border dropHint = new() {
        CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 9, 16, 10), Margin = new Thickness(12), MaxWidth = 520, BorderThickness = new Thickness(1),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false, IsHitTestVisible = false,
    };
    readonly TextBlock dropHintText = new() { FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    readonly DispatcherTimer dropHintTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    IDataTransfer? dragData;
    IReadOnlyList<string>? dragPaths;
    int menuNumber;

    void SetupFileWork() {
        grid.DragAsked += DragTiles;
        grid.MarkDragAsked += DragMark;
        pane.DragAsked += (_, folders) => DragOut(folders);
        // Folders and tiles are never chosen at the same time: F2, Delete, Ctrl+C and Ctrl+X go only to what was pressed last.
        pane.Taken += grid.ClearSelection;
        grid.SelectionChanged += () => { if (grid.SelectedCount > 0) pane.ClearChosen(); };
        AddHandler(PointerPressedEvent, (_, e) => {
            bool inTree = InTree(e.Source);
            tree.LetKeysGo();
            // (The arrow keys after a press in the tree are the photos'.)
            if (inTree) FocusPhotos();
            treeLast = inTree;
            // (Also a press on the empty space of the tiles; scrolling them by their bar is not one.)
            if (e.Source is Visual at && (ReferenceEquals(at, grid) || grid.IsVisualAncestorOf(at)) && at.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>(includeSelf: true) == null) pane.ClearChosen();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(GotFocusEvent, (_, e) => {
            if (InTree(e.Source) && e.NavigationMethod == NavigationMethod.Tab && !tree.Keys) { treeLast = true; tree.TakeKeys(); }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        // A key the photos took is the last thing that was done: F2 and Delete mean them from then on.
        grid.AddHandler(KeyDownEvent, (_, e) => { if (e.Handled) treeLast = false; }, RoutingStrategies.Bubble, handledEventsToo: true);
        grid.IsFaded = tile => FileMarks.IsCut(tile.Path);
        FileMarks.Changed += grid.Redraw;
        catalog.FolderMoved += FolderMovedTo;
        catalog.DrivesApplied += FollowDrives;
        Activated += (_, _) => FileMarks.ClipboardMayHaveChanged();
        dropHint[!Border.BackgroundProperty] = dropHint.GetResourceObservable("CardBack").ToBinding();
        dropHint[!Border.BorderBrushProperty] = dropHint.GetResourceObservable("Accent").ToBinding();
        dropHint.Child = dropHintText;
        Avalonia.Controls.Grid.SetRowSpan(dropHint, 3);
        dropHint.ZIndex = 6;
        center.Children.Add(dropHint);
        dropHintTimer.Tick += (_, _) => HideDropHint();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => { HideDropHint(); tree.FilesGone(); });
        FolderWindows.Hook(catalog);
    }

    void TeardownFileWork() {
        FileMarks.Changed -= grid.Redraw;
        catalog.FolderMoved -= FolderMovedTo;
        catalog.DrivesApplied -= FollowDrives;
        dropHintTimer.Stop();
    }

    // A folder this window shows (or one above it) is at another path now: the window follows it.
    void FolderMovedTo(string from, string to) {
        if (gone) return;
        pane.Renamed(from, to);
        tree.Moved(from, to);
        string was = PathText.TrimEnd(from), now = PathText.TrimEnd(to);
        Place Now(Place place) => place.Moved(was, now);
        if (beforeTags is { } before) beforeTags = Now(before);
        if (view.Follow(visit => Now(visit.Place), grid.TopTile)) wentCount++;
    }

    // Drives have other letters now: the window stays with its folder.
    void FollowDrives() { if (!gone && view.FollowDrives(grid.TopTile)) wentCount++; }

    // ----- what the keys and the menus act on -----

    // The tiles a command is for: every chosen tile when the one it was asked on is among them, else that one alone.
    IReadOnlyList<Tile> TargetsOf(Tile? asked) {
        var chosen = grid.Selected;
        if (asked == null) return chosen;
        return chosen.Any(t => SameTile(t, asked)) ? chosen : [asked];
    }

    // The same tile, also after the page was made anew meanwhile (a menu that was open while a picture arrived
    // still means the tile it was opened on, and everything chosen with it).
    static bool SameTile(Tile a, Tile b) => ReferenceEquals(a, b) || string.Equals(TileGrid.Identity(a), TileGrid.Identity(b), StringComparison.OrdinalIgnoreCase);

    static List<string> OriginalsOf(IEnumerable<Tile> tiles) => tiles.Select(t => t.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // The folder files would be pasted or dropped into here: only a folder's own page has one.
    string? FolderOnScreen => view.Place.IsFolder ? view.Place.Path : null;

    // The tree is what the person did something in last: a row of it was pressed, or the keyboard came into it by Tab. F2, Delete,
    // Ctrl+C and Ctrl+X mean it then; the arrow keys only while the keyboard is in it (FolderTree.Keys).
    bool treeLast;
    bool InTree(object? source) => source is Avalonia.Visual at && (ReferenceEquals(at, tree) || tree.IsVisualAncestorOf(at)) && !(ReferenceEquals(at, aiBox) || aiBox.IsVisualAncestorOf(at));

    bool FileKey(Key key, bool control) {
        if (treeLast && tree.IsVisible) {
            // F2 gives the tree's folder a new name (the old app's FolderForRename). A drive, a collection and a heading
            // have none to give, and nothing that is chosen elsewhere is meant.
            if (key == Key.F2) {
                if (tree.Current is { Path: { } path, Away: false, DriveHeading: false }) RenameSelected(null, path);
                return true;
            }
            if (key == Key.Delete || control && key is Key.C or Key.X) return true;
        }
        if (control && key == Key.C) { CopySelection(false, null); return true; }
        if (control && key == Key.X) { CopySelection(true, null); return true; }
        if (control && key == Key.V) { PasteInto(null); return true; }
        if (control && key == Key.Z) { if (!UndoPasteFirst()) UndoFileWork(); return true; }
        if (key == Key.F2) { RenameSelected(null, null); return true; }
        if (key == Key.Delete) {
            if (grid.SelectedCount == 0 && pane.Chosen is { Count: > 0 } folders) DeleteChosenFolders(folders); else DeleteSelected(null);
            return true;
        }
        return false;
    }

    // A failure (<paramref name="failed"/>, its words with no name in them) has [Report it] at its end.
    void Warn(string title, string? body, LocalText? failed = null) {
        if (!gone) Notices.Show(new Notice(title, body, NoticeKind.Warning) { Seconds = 6, Report = failed is { } what ? ProblemCase.Failed(what) : null });
    }

    static string Lines(IReadOnlyList<string> lines) =>
        string.Join("\n", lines.Take(3)) + (lines.Count > 3 ? "\n" + WorkTexts.AndMore.Format(lines.Count - 3) : "");

    // ----- the clipboard -----

    // Copy or cut: the originals of the chosen tiles, or the chosen folders. In the cover collection the covers
    // themselves are copied (under their originals' names); a cover never leaves without its original.
    async void CopySelection(bool cut, Tile? asked, IReadOnlyList<string>? folders = null) {
        try {
            var tiles = TargetsOf(asked);
            List<string> files;
            if (folders == null && tiles.Count == 0 && pane.Chosen.Count > 0) folders = pane.Chosen;
            if (folders != null) files = folders.ToList();
            else if (view.Place.Kind == PlaceKind.Covered) {
                files = new List<string>();
                foreach (var tile in tiles.Where(t => t.Cover != null))
                    if (await catalog.NamedCoverCopy(tile.Cover!, tile.Name) is { } copy) files.Add(copy);
                cut = false;
            } else if (view.Place.Kind == PlaceKind.CoverBin) return;
            else files = OriginalsOf(tiles);
            if (files.Count == 0 || gone) return;
            var (done, sequence) = await Task.Run(() => (FileClipboard.SetFiles(files, cut), FileClipboard.Sequence));
            if (gone) return;
            if (!done) { Warn(WorkTexts.ClipboardBusy.Now, null, WorkTexts.ClipboardBusy); return; }
            FileMarks.SetCut(cut ? files : [], sequence);
            Notices.Show(new Notice((cut ? WorkTexts.CutDone : WorkTexts.Copied).Now, (cut ? WorkTexts.CutBody : WorkTexts.CopiedBody).Now, NoticeKind.Done));
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // A cover goes on the clipboard as a file named after its original. "For upload" also puts its full path there
    // as text: a site's file window takes the path with Ctrl+V and opens it with Enter.
    void CopyCover(Tile tile, bool forUpload) {
        if (tile.Cover != null) _ = Covers.CoverMenu.Copy(catalog, tile.Cover, tile.Name, forUpload, notice => { if (!gone) Notices.Show(notice); }, () => gone);
    }

    // The clipboard is being read for a paste, in this folder window or another (screen thread only): a Ctrl+V meanwhile is the
    // same press again, and what was cut is pasted once.
    static bool pasting;

    // Pastes the files on the clipboard into the folder on screen (or into the given folder).
    async void PasteInto(string? folder) {
        if (pasting || catalog.Files == null) return;
        try {
            string? target = folder ?? FolderOnScreen;
            if (target == null) { Notices.Show(new Notice(WorkTexts.NothingToPasteHere.Now, WorkTexts.NothingToPasteHereBody.Now)); return; }
            pasting = true;
            var (held, sequence) = await Task.Run(() => (FileClipboard.ReadFiles(), FileClipboard.Sequence));
            if (gone || held == null) return;
            var (paths, cut) = held.Value;
            if (cut) {
                // What was cut can't be pasted a second time: the clipboard is emptied now, before the same-name questions and the
                // queue (the old app's PasteFromClipboard). (Only if it still holds what was read.)
                await Task.Run(() => { if (FileClipboard.Sequence == sequence) FileClipboard.Clear(); });
                FileMarks.Clear();
            }
            Send(paths, target, copy: !cut);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { pasting = false; }
    }

    // ----- sending files to a folder -----

    static string TitleFor(IReadOnlyList<string> paths, string target) {
        var from = paths.Select(p => PathText.Parent(p) ?? p).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return (from.Count == 1 ? from[0] : WorkTexts.PlacesCount.Format(from.Count)) + "  →  " + target;
    }

    /// <summary>The name of the folder a batch goes to, from its title ("…  →  E:\Photos\Dogs").</summary>
    internal static string FolderNameOf(string title) {
        int arrow = title.LastIndexOf("→", StringComparison.Ordinal);
        string target = arrow >= 0 ? title[(arrow + 1)..].Trim() : title;
        string name = PathText.NameOf(target);
        return name.Length > 0 ? name : target;
    }

    // Looks for same-name files first and asks about each (so the queue never stops in the night to ask), then
    // puts the batch in the file queue. The queue sends one batch at a time.
    async void Send(IReadOnlyList<string> paths, string target, bool copy, TransferRequest? prepared = null) {
        var engine = catalog.Files;
        if (engine == null || prepared == null && paths.Count == 0) return;
        try {
            var request = prepared ?? new TransferRequest {
                Items = paths.Select(p => new TransferItem { From = p, TargetFolder = target }).ToList(), Copy = copy,
                Verify = AppState.Settings.Get(AppSettings.VerifyCopies), Title = TitleFor(paths, target),
            };
            // Said only when looking takes a moment (a folder with thousands of files, a drive that has to wake).
            long busy = 0;
            var soon = DispatcherTimer.RunOnce(() => { if (!gone) busy = Notices.Show(new Notice(WorkTexts.GettingReady.Now, null, NoticeKind.Busy)); }, TimeSpan.FromMilliseconds(450));
            IReadOnlyList<SameName> same;
            try { same = await engine.SameNames(request); }
            finally { soon.Dispose(); if (busy != 0 && !gone) Notices.Close(busy); }
            var answers = new Dictionary<string, SameNameAnswer>(StringComparer.OrdinalIgnoreCase);
            ConflictChoice? always = null;
            for (int i = 0; i < same.Count; i++) {
                var one = same[i];
                if (always == null) {
                    if (gone) { if (request.Undo && prepared != null && undoTaken != null) { engine.ReturnUndo(undoTaken); undoTaken = null; } return; }
                    string folderName = request.Undo ? WorkTexts.OriginalFolder.Now : PathText.NameOf(PathText.Parent(one.To) ?? one.To);
                    var (choice, all, answered) = await SameNameWindow.Ask(this, catalog, new SameNameInfo(one.From, one.To, folderName, i + 1, same.Count, request.Copy));
                    // Putting back (Ctrl+Z), the question closed with Esc or ✕: nothing is put back, and Ctrl+Z can do it all
                    // again. (As "keep the existing file" that file could never have been put back: what is undone is used up.
                    // Sending and copying are as they were: there Esc keeps the existing file, as in the old app.)
                    if (!answered && request.Undo && prepared != null && undoTaken != null) {
                        engine.ReturnUndo(undoTaken);
                        undoTaken = null;
                        if (!gone) Notices.Show(new Notice(WorkTexts.UndoGivenUp.Now, WorkTexts.UndoGivenUpBody.Now));
                        return;
                    }
                    answers[one.From] = new SameNameAnswer(choice, one.SeenSize, one.SeenModifiedFt);
                    if (all) always = choice;
                } else answers[one.From] = new SameNameAnswer(always.Value, one.SeenSize, one.SeenModifiedFt);
            }
            var result = await engine.Enqueue(request with { Answers = answers });
            // (Only the putting back that took it lets it go: a paste or a drop sent meanwhile has nothing to do with it.)
            if (request.Undo && prepared != null) undoTaken = null;
            if (gone) return;
            if (result.Rejected.Count > 0)
                Warn((request.Undo ? WorkTexts.SomeNotPutBack : WorkTexts.SomeRejected).Now, Lines(result.Rejected) + (FolderWindows.RestWords(result.Rest) is { } rest ? "\n" + rest : ""), request.Undo ? WorkTexts.SomeNotPutBack : WorkTexts.SomeRejected);
            if (result.Batch is { } batch) FolderWindows.Queued(catalog, batch, this);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or OperationCanceledException or AlbumPlayer.Data.RecordsClosedException) {
            ErrorLog.Quiet(problem);
            // (An undo that could not be queued is not lost: Ctrl+Z can try it again.)
            if (prepared is { Undo: true } && undoTaken != null) { engine.ReturnUndo(undoTaken); undoTaken = null; }
            Warn(WorkTexts.SomeNotMoved.Now, problem.Message, WorkTexts.SomeNotMoved);
        }
    }

    // A move is being put back and is not in the queue yet, from this folder window or another (screen thread only): the next Ctrl+Z
    // waits, or it would put an earlier move back first (the old app's static undoPending).
    static TransferEngine.UndoEntry? undoTaken;
    // A name is being given back right now, from this folder window or another (screen thread only): the next Ctrl+Z is for
    // what was done before it, and waits until this one has worked out or not.
    static bool namingBack;

    // Ctrl+Z: puts the files of the latest move back where they were (or gives a renamed file its old name back).
    // A move waits its turn in the file queue too, so it never touches a file another batch is sending.
    async void UndoFileWork() {
        var engine = catalog.Files;
        if (engine == null || undoTaken != null || namingBack) return;
        if (engine.Batches.Any(b => b.Undo && b.Active)) {
            QueueWindow.Show(catalog, this, true);
            Notices.Show(new Notice(WorkTexts.StillPuttingBack.Now, WorkTexts.StillPuttingBackBody.Now));
            return;
        }
        var entry = engine.TakeUndo(out bool held);
        if (held) { Notices.Show(new Notice(WorkTexts.UndoHeld.Now, WorkTexts.UndoHeldBody.Now)); return; }
        if (entry == null) { Notices.Show(new Notice(WorkTexts.NothingToUndo.Now)); return; }
        if (entry.Rename) {
            namingBack = true;
            try {
                // (Behind: it looks at the disk before it does anything.)
                // (The tile stays chosen, and where it is, under the name it has again.)
                foreach (var (from, to) in entry.Pairs) { view.Renaming(Here(to), Here(from)); grid.Renaming(Here(to), Here(from)); }
                await Task.Run(() => engine.UndoRename(entry));
                if (!gone) Notices.Show(new Notice(WorkTexts.PutBack.Now, null, NoticeKind.Done));
            } catch (Exception problem) {
                // (Not put back: the tile is under the name the file still has, as after an F2 that failed.)
                if (!gone) foreach (var (from, to) in entry.Pairs) { view.Renaming(Here(from), Here(to)); grid.Renaming(Here(from), Here(to)); }
                if (problem is IOException or UnauthorizedAccessException or OperationCanceledException)
                    Warn(WorkTexts.CouldNotRename.Now, problem.Message + (problem.Data["rest"] is UndoRest left && FolderWindows.RestWords(left) is { } rest ? "\n" + rest : ""), WorkTexts.CouldNotRename);
                else ErrorLog.Quiet(problem);
            } finally { namingBack = false; }
            return;
        }
        undoTaken = entry;
        string title = WorkTexts.KindPutBack.Now + "  →  " + (entry.Pairs.Count > 0 ? PathText.Parent(entry.Pairs[0].From) ?? "" : entry.Roots.Count > 0 ? entry.Roots[0].From : "");
        // (Made behind: whether each thing to put back is a file or a folder is asked of the disk.)
        var request = await Task.Run(() => TransferEngine.UndoRequest(entry, title));
        if (gone) { engine.ReturnUndo(entry); undoTaken = null; return; }
        Send([], "", false, prepared: request);
    }

    // A path the file work gives (the real one) as this window shows it: through the drive letter its folder is opened by, when
    // that letter stands for a folder or a share (Z:\a.jpg for \\nas\photos\a.jpg).
    string Here(string path) {
        if (!view.Place.HasPath || PathText.IsUnder(path, view.Place.Path)) return path;
        try { return AlbumPlayer.Windows.Volumes.OtherDoors(path).FirstOrDefault(p => PathText.IsUnder(p, view.Place.Path)) ?? path; }
        catch (Exception problem) { ErrorLog.Quiet(problem); return path; }
    }

    // ----- renaming (F2) -----

    async void RenameSelected(Tile? tile, string? folder) {
        var engine = catalog.Files;
        if (engine == null) return;
        if (tile == null && folder == null) {
            if (grid.SelectedCount > 0) tile = grid.Focused ?? grid.Selected[0];
            else if (pane.Chosen.Count == 1) folder = pane.Chosen[0];
        }
        string? path = folder ?? tile?.Path;
        if (path == null || view.Place.Kind == PlaceKind.CoverBin || PathText.IsRoot(path)) return;
        try {
            string? name = await RenameWindow.Ask(this, PathText.NameOf(path), folder != null);
            if (name == null || gone || name == PathText.NameOf(path)) return;
            void Done() { if (!gone) Notices.Show(new Notice(WorkTexts.RenamedDone.Now, WorkTexts.RenamedFromTo.Format(PathText.NameOf(path), name), NoticeKind.Done)); }
            if (folder != null) {
                string now = await engine.RenameFolder(path, name);
                // (As it is written here: its real path may be another one, through a link or a drive made of a folder.)
                if (!gone && PathText.Parent(path) is { } parent) pane.Renamed(path, PathText.Join(parent, PathText.NameOf(now)));
                Done();
            } else {
                // (Told before: the folder's list may have the new name before the answer is here.)
                string now = PathText.Join(PathText.Parent(path)!, name);
                void Tell(string from, string to) { view.Renaming(from, to); grid.Renaming(from, to); }
                Tell(path, now);
                try { await engine.RenameFile(path, name); }
                catch { if (!gone) Tell(now, path); throw; }
                Done();
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or OperationCanceledException) {
            Warn(WorkTexts.CouldNotRename.Now, problem.Message, WorkTexts.CouldNotRename);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // ----- the Recycle Bin (Delete) -----

    // In the cover collection Delete takes covers to the cover bin; anywhere else it sends originals to the Windows
    // Recycle Bin. The tiles leave the page at once; one that could not be sent comes back with the reason.
    async void DeleteSelected(Tile? asked) {
        if (OnSimilar) { SimilarDelete(asked); return; }
        var tiles = TargetsOf(asked);
        if (tiles.Count == 0 || view.Place.Kind == PlaceKind.CoverBin) return;
        if (view.Place.Kind == PlaceKind.Covered) {
            var covers = tiles.Where(t => t.Cover != null).Select(t => t.Cover!.Id).ToHashSet();
            grid.ChooseNextAfter(t => t.Cover != null && covers.Contains(t.Cover.Id));
            DeleteCovers(covers.ToList());
            return;
        }
        var originals = OriginalsOf(tiles);
        try {
            // An original with several cover tiles is one original.
            if (originals.Count > 1 && !await AskWindow.Ask(this, WorkTexts.RecycleOriginal, WorkTexts.RecycleAsk.Format(originals.Count), WorkTexts.RecycleAskBody.Now, WorkTexts.RecycleYes.Now)) return;
            if (gone) return;
            var leaving = originals.ToHashSet(StringComparer.OrdinalIgnoreCase);
            grid.ChooseNextAfter(t => leaving.Contains(t.Path));
            grid.ClearSelection();
            var report = await catalog.RecycleOriginals(originals);
            if (report == null || report.Recycled.Count < originals.Count) grid.StopChoosingNext();
            if (gone || report == null) return;
            if (report.Failed.Count > 0) Warn(WorkTexts.NotRecycled.Now, Lines(report.Failed), WorkTexts.NotRecycled);
            else if (report.Recycled.Count == 1) Notices.Show(new Notice(WorkTexts.Recycled.Format(PathText.NameOf(report.Recycled[0])), WorkTexts.RecycledBody.Now, NoticeKind.Done) { Seconds = 3 });
            else if (report.Recycled.Count > 1) Notices.Show(new Notice(WorkTexts.RecycledMany.Format(report.Recycled.Count), WorkTexts.RecycledBody.Now, NoticeKind.Done) { Seconds = 3 });
            // The one a thumbnail is being made from stayed: said every time, also when the others went (the old app's
            // WithoutCoverWork; it was said only when nothing went).
            if (report.Held > 0) Warn(WorkTexts.HeldByCover.Now, null);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // ----- finding an original again -----

    async void FindOriginal(Tile tile) {
        try {
            var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = WorkTexts.ChooseOriginal.Now, AllowMultiple = false, SuggestedFileName = tile.Name });
            string? path = picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
            if (gone || string.IsNullOrEmpty(path)) return;
            var (linked, matches) = await catalog.LinkOriginal(tile.ItemId, path, evenIfDifferent: false);
            if (gone) return;
            if (linked == null && !matches) {
                // The file may have been edited since (tags added, say). The person knows best: asked, not refused.
                if (!await AskWindow.Ask(this, WorkTexts.FindOriginal, WorkTexts.LinkAnyway.Format(PathText.NameOf(path)), null, WorkTexts.LinkYes.Now)) return;
                (linked, _) = await catalog.LinkOriginal(tile.ItemId, path, evenIfDifferent: true);
                if (gone) return;
            }
            if (linked != null) Notices.Show(new Notice(WorkTexts.OriginalFound.Now, null, NoticeKind.Done));
            else Warn(WorkTexts.NotTheOriginal.Now, WorkTexts.NotTheOriginalBody.Now);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // ----- menu lines -----

    // Cut, copy, paste, rename and the Recycle Bin for the tile's menu: GanJik does these itself (File Explorer's
    // own lines for them are left out of its part), so covers and tags stay with their originals.
    List<MenuEntry> FileEntries(Tile tile, IReadOnlyList<Tile> chosen) {
        var entries = new List<MenuEntry> { MenuEntry.Divider };
        var targets = chosen.Any(t => SameTile(t, tile)) ? chosen : [tile];
        int originals = OriginalsOf(targets).Count;
        bool covers = view.Place.Kind == PlaceKind.Covered, canWrite = catalog.Files != null;
        if (tile.Cover != null) {
            var copies = Covers.CoverMenu.CopyLines(catalog, tile.Cover, () => CopyCover(tile, false), () => CopyCover(tile, true)).ToList();
            entries.Add(copies[0]);
            // Right under it: the few seconds that move, of this cover and of every other chosen one that has them.
            var moving = targets.Where(t => t.Cover is { HasClip: true }).Select(t => (t.Cover!, t.Name)).DistinctBy(c => c.Item1.Id).ToList();
            if (moving.Count > 0) entries.Add(new MenuEntry(moving.Count == 1 ? WorkTexts.CopyClip.Now : WorkTexts.CopyClips.Format(moving.Count), () => _ = Covers.CoverMenu.CopyClips(catalog, moving, notice => { if (!gone) Notices.Show(notice); }, () => gone)) { About = WorkTexts.AboutCopyClip.Now });
            entries.Add(copies[1]);
            // (Right under the copies: the thumbnail clicked, as a file of its own at the original's quality.)
            entries.Add(Covers.CoverMenu.SaveFileLine(catalog, tile.Cover, notice => { if (!gone) Notices.Show(notice); }, () => gone));
        }
        if (!covers) entries.Add(new MenuEntry(WorkTexts.Cut.Now + "\tCtrl+X", () => CopySelection(true, tile)) { Enabled = canWrite });
        entries.Add(new MenuEntry(WorkTexts.Copy.Now + "\tCtrl+C", () => CopySelection(false, tile)));
        entries.Add(new MenuEntry(WorkTexts.ShareWindows.Now, () => _ = ShareTiles(targets)) { About = WorkTexts.AboutShareTile.Now });
        if (FolderOnScreen != null) entries.Add(new MenuEntry(WorkTexts.Paste.Now + "\tCtrl+V", () => PasteInto(null)) { Enabled = canWrite && FileClipboard.HasFiles() });
        if (originals == 1) entries.Add(new MenuEntry(WorkTexts.Rename.Now + "\tF2", () => RenameSelected(tile, null)) { Enabled = canWrite });
        if (tile.ItemId != 0 && catalog.Model.Item(tile.ItemId) is { MissingSinceUtc: not 0 })
            entries.Add(new MenuEntry(WorkTexts.FindOriginal.Now, () => FindOriginal(tile)) { Enabled = canWrite });
        if (!covers) entries.Add(new MenuEntry((originals > 1 ? WorkTexts.RecycleOriginals.Format(originals) : WorkTexts.RecycleOriginal.Now) + "\tDelete", () => DeleteSelected(tile)) { Enabled = canWrite });
        return entries;
    }

    // Shares the selected tiles via the Windows Share window: a cover tile shares its thumbnail, an original tile shares its original.
    async Task ShareTiles(IReadOnlyList<Tile> targets) {
        try {
            var paths = new List<string>();
            foreach (var t in targets) {
                if (t.Cover != null) {
                    if (await catalog.NamedCoverCopy(t.Cover, t.Name) is { } file) paths.Add(file);
                } else if (!string.IsNullOrEmpty(t.Path)) {
                    paths.Add(t.Path);
                }
            }
            if (gone) return;
            await Covers.CoverMenu.ShareFiles(this, paths, notice => { if (!gone) Notices.Show(notice); }, () => gone);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // For the menu of a folder (in the folders area or the tree) and of the page's empty space.
    List<MenuEntry> FolderFileEntries(string folder, bool chosenInPane) {
        bool canWrite = catalog.Files != null;
        var entries = new List<MenuEntry> { MenuEntry.Divider };
        IReadOnlyList<string> folders = chosenInPane && pane.Chosen.Contains(folder, StringComparer.OrdinalIgnoreCase) ? pane.Chosen : [folder];
        entries.Add(new MenuEntry(WorkTexts.Cut.Now, () => CopySelection(true, null, folders)) { Enabled = canWrite && !PathText.IsRoot(folder) });
        entries.Add(new MenuEntry(WorkTexts.Copy.Now, () => CopySelection(false, null, folders)) { Enabled = !PathText.IsRoot(folder) });
        entries.Add(new MenuEntry(WorkTexts.PasteInto.Now, () => PasteInto(folder)) { Enabled = canWrite && FileClipboard.HasFiles() });
        if (!PathText.IsRoot(folder)) {
            entries.Add(new MenuEntry(WorkTexts.Rename.Now, () => RenameSelected(null, folder)) { Enabled = canWrite });
            // (Windows has its own line for this at the very end of a menu that programs have made long: it is here instead.)
            if (!folders.Any(PathText.IsRoot))
                entries.Add(new MenuEntry(folders.Count > 1 ? WorkTexts.DeleteFolders.Format(folders.Count) : WorkTexts.DeleteFolder.Now, () => DeleteFolders(folders)));
        }
        return entries;
    }

    // ----- deleting folders -----

    // Delete, with folders chosen in the folders' area and no tile (F2, Ctrl+C and Ctrl+X mean those folders under the
    // same condition): what [Delete] of their menu does, for all of them. What that menu has no [Delete] for is not
    // deleted by the key either: a drive itself among them. One at a time: a press while Windows is still asking about
    // folders or sending them deletes nothing more. (A key that is held counts once: see OnKeyDown. Nothing is chosen
    // afterwards, so a second press deletes nothing.)
    void DeleteChosenFolders(IReadOnlyList<string> folders) {
        if (folders.Count == 0 || folders.Any(PathText.IsRoot) || folderDeletes > 0) return;
        DeleteFolders(folders, byKey: true);
    }

    // Folders that are being deleted just now (Windows may be asking, or sending much).
    int folderDeletes;

    /// <summary>For the checks: stands in for File Explorer deleting these folders, its questions included (null: Windows does it).</summary>
    internal static Func<IReadOnlyList<string>, Task>? DeleteFoldersForChecks { get; set; }

    // A folder is deleted by File Explorer itself, with its own questions and its own Recycle Bin: the line of its menu is
    // carried out. The one that was got ready for the menu that is open is used, else one is got ready now.
    async void DeleteFolders(IReadOnlyList<string> folders, bool byKey = false) {
        folderDeletes++;
        try {
            Func<bool> done;
            if (DeleteFoldersForChecks is { } play) {
                var playing = play(folders);
                done = () => playing.IsCompleted;
            } else {
                // (Where Windows shows what it asks: at the menu that was clicked, or for the key in the middle of the window.)
                var point = this.PointToScreen(byKey ? new Point(Bounds.Width / 2, Bounds.Height / 2) : lastMenuPoint);
                static ShellMenuRow? Line(ExplorerMenu? menu) => menu?.Rows.FirstOrDefault(r => r.Verb == "delete" && r.Enabled);
                // (One whose thread has ended carries nothing out any more: a menu that was closed a while ago.)
                var menu = folderMenu is { Menu.Ended: false } ready && ready.Folders.SequenceEqual(folders, StringComparer.OrdinalIgnoreCase) ? ready.Menu : null;
                if (Line(menu) == null) menu = await ExplorerMenu.Open(folders, null, TryGetPlatformHandle()?.Handle ?? 0);
                if (gone) { menu?.Close(); return; }
                if (Line(menu) is not { } line) {
                    menu?.Close();
                    Warn(WorkTexts.FolderNotDeleted.Now, null, WorkTexts.FolderNotDeleted);
                    return;
                }
                bool over = false;
                var asked = menu!;
                asked.AfterInvoked = () => { catalog.FoldersMayBeGone(folders); Volatile.Write(ref over, true); };
                if (!asked.Invoke(line, point.X, point.Y)) {
                    asked.Close();
                    Warn(WorkTexts.FolderNotDeleted.Now, null, WorkTexts.FolderNotDeleted);
                    return;
                }
                asked.Close();
                // Until Windows is done with it: its thread says so when the line was carried out, and has ended either way by then.
                done = () => Volatile.Read(ref over) || asked.Ended;
            }
            // What is gone is taken note of as soon as it is (Windows may be asking first, or sending much).
            var left = folders.ToList();
            while (!gone && left.Count > 0) {
                bool last = done();
                await Task.Delay(300);
                foreach (string folder in left.ToList()) {
                    if (gone || await catalog.KindOf(folder) != AlbumPlayer.Windows.FolderReader.PathKind.Missing) continue;
                    left.Remove(folder);
                    FolderWindows.FolderGone(catalog, folder);
                }
                if (last) break;
            }
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { folderDeletes--; }
    }

    // The folder on screen is not there any more: the nearest one above it that still is opens, as in File Explorer.
    internal void LeaveGone(string folder) {
        if (gone) return;
        tree.Forget(PathText.Parent(folder) ?? folder);
        if (view.Place.Kind == PlaceKind.Together) { if (LeftTogether(folder)) return; }
        else if (!view.Place.HasPath || !PathText.IsUnder(view.Place.Path, folder)) return;
        void Nearest(string? path) {
            if (path == null) { Go(Place.ThisPc); return; }
            int asked = ++wentCount;
            catalog.Ask(path, kind => {
                if (gone || asked != wentCount) return;
                if (kind == AlbumPlayer.Windows.FolderReader.PathKind.Folder) Go(Place.Folder(path)); else Nearest(PathText.Parent(path));
            });
        }
        Nearest(PathText.Parent(folder));
    }

    // File Explorer's menu as it was got ready last for folders.
    (IReadOnlyList<string> Folders, ExplorerMenu Menu)? folderMenu;

    List<MenuEntry> PageFileEntries() {
        var entries = new List<MenuEntry>();
        var engine = catalog.Files;
        if (engine == null) return entries;
        entries.Add(MenuEntry.Divider);
        // (On the pages that gather it is there, but nothing can be pasted: they are not folders.)
        entries.Add(new MenuEntry(WorkTexts.Paste.Now + "\tCtrl+V", () => PasteInto(null)) { Enabled = FolderOnScreen != null && FileClipboard.HasFiles() });
        entries.Add(new MenuEntry(WorkTexts.UndoMove.Now + "\tCtrl+Z", UndoFileWork) { Enabled = engine.CanUndo });
        if (engine.Batches.Count > 0 || engine.NeedsPerson.Count > 0) entries.Add(new MenuEntry(WorkTexts.OpenQueue.Now, () => QueueWindow.Show(catalog, this, true)));
        return entries;
    }

    // ----- File Explorer's own menu, under ours -----

    static readonly HashSet<string> OursNotExplorers = new(StringComparer.OrdinalIgnoreCase) { "delete", "rename", "cut", "copy", "paste", "pastelink" };
    // (A folder is deleted by File Explorer's own line too, which is not shown here but among ours: see DeleteFolders.)
    static readonly HashSet<string> OursForFolders = new(StringComparer.OrdinalIgnoreCase) { "rename", "cut", "copy", "paste", "pastelink" };

    /// <summary>For the checks: stands in for asking Windows for File Explorer's menu (null: ask Windows).</summary>
    public static Func<IReadOnlyList<string>, string?, Task<IReadOnlyList<MenuEntry>>>? ExplorerMenuForChecks { get; set; }

    ExplorerMenu? shellMenu;

    // The lines of File Explorer's menu for these files (all in one folder) or for a folder's empty space, asked
    // for behind on a thread of the shell's own kind. Our menu is on screen meanwhile; these lines join it when
    // they come. Returns the asking and what to do when the menu closes.
    (Func<Task<IReadOnlyList<MenuEntry>>>? More, Action Closed) ExplorerLines(IReadOnlyList<string> paths, string? background, bool folders = false) {
        int mine = ++menuNumber;
        folderMenu = null;
        void Closed() {
            menuNumber++;
            var open = shellMenu;
            shellMenu = null;
            // (A moment later: the click that closed the menu hands its line over first.)
            if (open != null) DispatcherTimer.RunOnce(open.Close, TimeSpan.FromMilliseconds(400));
        }
        if (ExplorerMenuForChecks is { } play) return (() => play(paths, background), Closed);
        if (background == null && (paths.Count == 0 || paths.Select(p => PathText.Parent(p) ?? "").Distinct(StringComparer.OrdinalIgnoreCase).Count() != 1)) return (null, Closed);
        nint handle = TryGetPlatformHandle()?.Handle ?? 0;
        var point = this.PointToScreen(lastMenuPoint);
        bool shift = shiftDown;
        async Task<IReadOnlyList<MenuEntry>> Ask() {
            var menu = await ExplorerMenu.Open(paths, background, handle, shift, folders ? OursForFolders : OursNotExplorers);
            if (menu == null) return [];
            // The menu was closed while Windows was still building its part.
            if (mine != menuNumber || gone) { menu.Close(); return []; }
            shellMenu = menu;
            // A line of the empty space's menu may make a folder: its name can be typed right away, as in File Explorer.
            if (background != null) {
                var before = catalog.FolderNames(background);
                menu.Commanded = () => Dispatcher.UIThread.Post(() => NameNewFolder(background, before));
            }
            if (!folders) return menu.Rows.Select(row => ShellEntry(menu, row, point)).ToList();
            var asked = paths.ToList();
            folderMenu = (asked, menu);
            menu.AfterInvoked = () => catalog.FoldersMayBeGone(asked);
            var shown = menu.Rows.Where(row => row.Verb != "delete").ToList();
            // (No divider at the end, and never two in a row, where the line was taken out.)
            shown = shown.Where((row, i) => !row.IsDivider || i + 1 < shown.Count && !shown[i + 1].IsDivider).ToList();
            return shown.Select(row => ShellEntry(menu, row, point)).ToList();
        }
        return (Ask, Closed);
    }

    // (Windows may come back from the command before the folder is there: it is looked for until two seconds have gone by. The
    // old app's StartRenameOfNewFolder.)
    async void NameNewFolder(string parent, Task<HashSet<string>?> before) {
        try {
            // What the command did to the files shows too, also where nothing watches the folder.
            Soon(() => catalog.Open(parent, WorkRank.Soon, fresh: true), TimeSpan.FromMilliseconds(1200));
            long until = Environment.TickCount64 + 2000;
            if (await before is not { } was) return;
            do {
                if (gone || await catalog.FolderNames(parent) is not { } now || gone) return;
                var added = now.Where(name => !was.Contains(name)).Take(2).ToList();
                if (added.Count > 1) return;
                if (added.Count == 1) {
                    if (view.Place.IsFolder && PathText.Same(view.Place.Path, parent)) catalog.Open(parent, WorkRank.OnScreen, fresh: true);
                    tree.Forget(parent);
                    RenameSelected(null, PathText.Join(parent, added[0]));
                    return;
                }
                await Task.Delay(100);
            } while (Environment.TickCount64 < until);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    static MenuEntry ShellEntry(ExplorerMenu menu, ShellMenuRow row, PixelPoint at) {
        if (row.IsDivider) return MenuEntry.Divider;
        if (row.Under != null) return new MenuEntry(row.Label) { Under = row.Under.Select(under => ShellEntry(menu, under, at)).ToList(), Enabled = row.Enabled };
        return new MenuEntry(row.Label, () => menu.Invoke(row, at.X, at.Y)) { Enabled = row.Enabled, Marked = row.Checked };
    }

    Point lastMenuPoint;
    bool shiftDown;

    // ----- dragging out, and dropping in -----

    // Tiles pulled away. A folder of GanJik (the tree, the folders area, the page of another window) takes the originals
    // and moves or copies them itself, exactly as before. Another program is handed what the settings say: for a tile
    // with a thumbnail, the thumbnail's picture under its original's name (the one at the original's size where there is
    // one) and the moving pictures made from that original (the old app's Sharing.AttachDrag and ShareFiles.Immediate). A
    // tile without a thumbnail hands over its original, as it always did. Nothing can be moved out of the program this
    // way: only copied.
    void DragTiles(PointerPressedEventArgs press, Tile tile) {
        if (view.Place.Kind == PlaceKind.CoverBin) return;
        var targets = TargetsOf(tile);
        var originals = OriginalsOf(targets);
        string what = AppState.Settings.Get(AppSettings.DragOut);
        if (what == AppSettings.DragOriginal || !targets.Any(t => t.Cover != null)) { RunDrag(originals, null); return; }
        // The thumbnails go under their originals' names: copies on C:, made behind from the moment the pointer leaves the
        // program's windows. The drag itself begins at once, as it did in the old app (Sharing.AttachDrag): a folder of the
        // program takes the originals and needs no copy. Nothing here waits on the screen thread, and no drive is asked: the
        // made files are handed over by their paths as the records in memory have them.
        var model = catalog.Model;
        RunDrag(originals, new FilesToCome(stop => HandedFiles(targets, model, what, stop), originals));
    }

    // What another program is handed for these tiles (see above). On a worker.
    List<string> HandedFiles(IReadOnlyList<Tile> tiles, LibraryModel model, string what, CancellationToken stop) {
        var covered = tiles.Where(t => t.Cover != null).ToList();
        var copies = catalog.NamedCoverCopies(covered.Select(t => (t.Cover!, t.Name, t.Path, t.File.Kind, t.ItemId)).ToList(), model, stop);
        var files = new List<string>(tiles.Count);
        int at = 0;
        foreach (var t in tiles) {
            string? picture = t.Cover == null ? null : copies[at++];
            if (picture == null) { files.Add(t.Path); continue; }
            files.Add(picture);
            if (what != AppSettings.DragCover) files.AddRange(MadeOfTile(model, t, null));
            if (what == AppSettings.DragAll) files.Add(t.Path);
        }
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    void RunDrag(IReadOnlyList<string> originals, FilesToCome? handed) {
        overHere = long.MinValue / 2;
        bool took = DragOut(originals, handed);
        // (Let go over this window a moment ago: while the files are over it, it hears of them again and again.)
        if (!took && Environment.TickCount64 - overHere < 500) DragTookNothing();
    }

    // The files made from a tile's original that go with this tile, where they are now: the moving pictures, or (for a
    // mark) those of one kind. From the records in memory; one whose drive is away or that is gone is left out.
    static List<string> MadeOfTile(LibraryModel model, Tile tile, string? kind) {
        var files = new List<string>();
        if (tile.Cover == null || tile.ItemId == 0) return files;
        var rows = model.Made.Of(tile.ItemId);
        if (rows.Count == 0) return files;
        var covers = model.ShownCoversOf(tile.ItemId);
        foreach (var row in kind == null ? MadeRules.MovingFor(rows, covers, tile.Cover.Id) : MadeRules.ForCover(rows, covers, tile.Cover.Id)) {
            if (model.Item(row.ItemId) is not { RecycledUtc: 0, MissingSinceUtc: 0 } item || model.PathOf(item) is not { } path) continue;
            if (kind == null || MadeRules.Mark(item.Place.Name).Equals(kind, StringComparison.OrdinalIgnoreCase)) files.Add(path);
        }
        return files;
    }

    // One of a tile's marks for made files pulled away: only the files that mark stands for go, as copies. They are not
    // the tile's original: a folder of GanJik they are dropped on takes them as it takes files from any other program.
    void DragMark(Tile tile, string kind) {
        if (gone || DraggingNow != null) return;
        var files = MadeOfTile(catalog.Model, tile, kind);
        LastMarkDragForChecks = files;
        if (files.Count == 0 || DragForChecks != null) return;
        try { OleDrag.Run(files, OleDrag.Copy); }
        catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { if (!gone) { HideDropHint(); tree.FilesGone(); } }
    }

    long overHere;   // when dragged files were last over this window

    // What is dragged is only the paths that are in memory: nothing asks the disk whether a file is still there,
    // so a drag begins at once even when the drive is asleep. Other programs take the files as copies; a folder
    // of GanJik takes them to move them itself ("link" is our word for that, which no other program picks).
    // (Windows runs the drag right here, on the screen thread, handling the window's messages meanwhile, until the
    // files are let go. The list of paths is Windows' own kind, made by AlbumPlayer.Windows: the screen toolkit's kind
    // can only be made by asking the disk about every file first.)
    // (True when something took them.)
    /// <param name="handed">What another program is handed instead of these paths (thumbnails and made files); a folder of
    /// GanJik still takes <paramref name="paths"/>, the originals. Null: the paths themselves.</param>
    bool DragOut(IReadOnlyList<string> paths, FilesToCome? handed = null) {
        if (paths.Count == 0 || DraggingNow != null) return true;
        LastDragForChecks = paths;
        LastComingForChecks = handed;
        if (DragForChecks is { } play) { play(paths); return true; }
        DraggingNow = paths;
        uint effect = 1;
        try { effect = handed != null ? OleDrag.Run(handed, OleDrag.Copy | OleDrag.Link) : OleDrag.Run(paths, OleDrag.Copy | OleDrag.Link); }
        catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally {
            DraggingNow = null;
            if (!gone) { HideDropHint(); tree.FilesGone(); }
        }
        return effect != 0;
    }

    IReadOnlyList<string> DraggedPaths(DragEventArgs e) {
        if (ReferenceEquals(dragData, e.DataTransfer) && dragPaths != null) return dragPaths;
        var list = new List<string>();
        foreignFolders = 0;
        try {
            // A drag of our own: the paths are the ones it began with. Files from another program are asked of it.
            if (DraggingNow is { } ours) list.AddRange(ours);
            else if (e.DataTransfer.Contains(DataFormat.File))
                foreach (var file in e.DataTransfer.TryGetFiles() ?? [])
                    if (file.TryGetLocalPath() is { Length: > 0 } path) { list.Add(path); if (file is IStorageFolder) foreignFolders++; }
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        dragData = e.DataTransfer;
        dragPaths = list;
        return list;
    }

    // How many of the things dragged in from another program are folders.
    int foreignFolders;

    enum FolderDrop { Refused, Add, TakePlace, AlreadyAdded, Open }

    // What dropping folders from another program (File Explorer) does, the old app's way (GalleryWindow's Drop): a single
    // folder is added where it is dropped on the program's part of the tree (one that is added already takes the place of
    // the row it is dropped on), and anywhere else it opens. A folder from there is never moved or copied; several of
    // them, or folders and files together, are not taken.
    (FolderDrop What, TreeRow? Over, long Shelf) FolderDropAt(DragEventArgs e, IReadOnlyList<string> paths) {
        if (paths.Count != 1) return (FolderDrop.Refused, null, 0);
        if (FolderTree.RowAt(e.Source) is not { } row || !tree.InOwnPart(row)) return (FolderDrop.Open, null, 0);
        var model = catalog.Model;
        var shelf = model.Volumes.TryStore(paths[0], out var place) ? model.ShelfAt(place) : null;
        if (shelf == null || shelf.Hidden) return (catalog.Files == null ? FolderDrop.Refused : FolderDrop.Add, row, shelf?.Id ?? 0);
        return (catalog.Files != null && tree.CanTakePlace(shelf.Id, row) ? FolderDrop.TakePlace : FolderDrop.AlreadyAdded, row, shelf.Id);
    }

    void FolderDragOver(DragEventArgs e, IReadOnlyList<string> paths) {
        var what = FolderDropAt(e, paths).What;
        e.DragEffects = what is FolderDrop.Refused or FolderDrop.AlreadyAdded ? DragDropEffects.None : EffectFor(false, e.DragEffects);
        if (what == FolderDrop.Refused) { HideDropHint(); return; }
        pane.MarkDrop(null);
        tree.MarkDrop(null);
        string name = PathText.NameOf(paths[0]);
        ShowDropHint(what switch {
            FolderDrop.Add => WorkTexts.DropAdds.Format(name), FolderDrop.TakePlace => WorkTexts.DropTakesPlace.Now,
            FolderDrop.AlreadyAdded => WorkTexts.DropAlreadyAdded.Now, _ => WorkTexts.DropOpens.Format(name),
        });
    }

    void FolderDropped(DragEventArgs e, IReadOnlyList<string> paths) {
        var (what, over, shelf) = FolderDropAt(e, paths);
        e.DragEffects = what is FolderDrop.Refused or FolderDrop.AlreadyAdded ? DragDropEffects.None : EffectFor(false, e.DragEffects);
        // Done once the drag has ended, as with files.
        Dispatcher.UIThread.Post(() => {
            if (gone) return;
            // (One that was added and hidden shows again.)
            if (what == FolderDrop.Add) { if (shelf != 0) catalog.ChangeFolder(shelf, hidden: false); AddToGanJik(paths[0]); }
            else if (what == FolderDrop.TakePlace) tree.TakePlace(shelf, over!);
            else if (what == FolderDrop.Open) Go(Place.Folder(paths[0]));
        }, DispatcherPriority.Background);
    }

    void ShowDropHint(string words) {
        dropHintText.Text = TextRules.KeepWords(words);
        if (!dropHint.IsVisible) { dropHint.IsVisible = true; Layouts.Renew(dropHint); }
        // (DragOver keeps coming while the pointer is here; when it stops, the hint goes.)
        dropHintTimer.Stop();
        dropHintTimer.Start();
    }

    // Where dragged files would go: a folder of the tree or of the folders area under the pointer, else the folder
    // on screen. The collections are not folders: nothing can be dropped on their pages.
    (string? Path, string Name, bool OnFolder) DropTargetAt(DragEventArgs e) {
        if (FolderTree.RowAt(e.Source) is { } row)
            return row.Path != null && !row.Away ? (row.Path, row.Label, true) : (null, "", true);
        if (e.Source is Visual source && (ReferenceEquals(source, pane) || pane.IsVisualAncestorOf(source)) && pane.FolderAtPoint(e.GetPosition(pane)) is { } folder)
            return (folder, PathText.NameOf(folder), true);
        if (e.Source is Visual inTree && (ReferenceEquals(inTree, tree) || tree.IsVisualAncestorOf(inTree))) return (null, "", true);
        return FolderOnScreen is { } here ? (here, view.Place.Title, false) : (null, "", false);
    }

    static bool CanDrop(IReadOnlyList<string> paths, string? target) =>
        paths.Count > 0 && target != null && paths.Any(p => !PathText.Same(PathText.Parent(p), target))
        && !paths.Any(p => PathText.IsUnder(target, p));   // a folder is never dropped into itself

    // Like File Explorer: files move within the same drive and are copied to another one; Ctrl always copies and
    // Shift always moves. Between drives the person's own choice in the options comes first.
    // True to copy, false to move, null to ask once the files are let go. Worked out from the paths alone.
    static bool? CopiesOnDrop(KeyModifiers keys, IReadOnlyList<string> paths, string target) {
        if ((keys & KeyModifiers.Control) != 0) return true;
        if ((keys & KeyModifiers.Shift) != 0) return false;
        static string RootOf(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) ? string.Join("\\", path.Split('\\').Take(4)) : path.Length >= 2 ? path[..2] : path;
        string root = RootOf(target);
        if (!paths.Any(p => !string.Equals(RootOf(p), root, StringComparison.OrdinalIgnoreCase))) return false;
        string choice = AppState.Settings.Get(AppSettings.DropAcross);
        return choice == AppSettings.DropCopy ? true : choice == AppSettings.DropMove ? false : null;
    }

    // A program that hands its files over only as copies gets them copied: they are never moved away from it.
    static bool? Respect(bool? choice, DragDropEffects allowed) =>
        (allowed & (DragDropEffects.Move | DragDropEffects.Link)) == 0 ? true : choice;

    void OnDragOver(object? sender, DragEventArgs e) {
        if (gone) return;
        e.Handled = true;
        overHere = Environment.TickCount64;
        var allowed = e.DragEffects;
        var paths = DraggedPaths(e);
        if (foreignFolders > 0) { FolderDragOver(e, paths); return; }
        // (Also where they can't be dropped: a folder further down may be meant.)
        if (InTree(e.Source)) tree.FilesOver(FolderTree.RowAt(e.Source), e.GetPosition(tree.List)); else tree.FilesGone();
        var (target, name, onFolder) = DropTargetAt(e);
        if (catalog.Files == null || !CanDrop(paths, target)) {
            e.DragEffects = DragDropEffects.None;
            HideDropHint();
            return;
        }
        bool? choice = Respect(CopiesOnDrop(e.KeyModifiers, paths, target!), allowed);
        e.DragEffects = EffectFor(choice != false, allowed);
        pane.MarkDrop(onFolder ? target : null);
        tree.MarkDrop(onFolder ? FolderTree.RowAt(e.Source) : null);
        string words = choice == null ? WorkTexts.DropAsk.Format(paths.Count, name)
            : onFolder ? (choice == true ? WorkTexts.DropCopyInto : WorkTexts.DropMoveInto).Format(paths.Count, name)
            : (choice == true ? WorkTexts.DropCopyHere : WorkTexts.DropMoveHere).Format(paths.Count, name);
        ShowDropHint(words);
    }

    // What the program the files came from is told. "Move" is never said to another program: it would delete its
    // files itself, while the moving (with covers and tags) is GanJik's own to do.
    static DragDropEffects EffectFor(bool copy, DragDropEffects allowed) {
        if (!copy && (allowed & DragDropEffects.Link) != 0) return DragDropEffects.Link;
        return (allowed & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : (allowed & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.None;
    }

    void HideDropHint() {
        dropHintTimer.Stop();
        if (dropHint.IsVisible) dropHint.IsVisible = false;
        pane.MarkDrop(null);
        tree.MarkDrop(null);
    }

    void OnDrop(object? sender, DragEventArgs e) {
        if (gone) return;
        e.Handled = true;
        HideDropHint();
        tree.FilesGone();
        var allowed = e.DragEffects;
        var paths = DraggedPaths(e);
        if (foreignFolders > 0) {
            dragData = null;
            dragPaths = null;
            FolderDropped(e, paths);
            return;
        }
        var (target, name, _) = DropTargetAt(e);
        dragData = null;
        dragPaths = null;
        if (catalog.Files == null || !CanDrop(paths, target)) { e.DragEffects = DragDropEffects.None; return; }
        bool? choice = Respect(CopiesOnDrop(e.KeyModifiers, paths, target!), allowed);
        e.DragEffects = EffectFor(choice != false, allowed);
        // Started once the drag has ended, so a question or a notice never opens in the middle of it.
        Dispatcher.UIThread.Post(() => _ = DropChosen(paths, target!, name, choice), DispatcherPriority.Background);
    }

    async Task DropChosen(IReadOnlyList<string> paths, string target, string name, bool? choice) {
        try {
            if (gone) return;
            if (choice == null) {
                var (copy, remember) = await CopyOrMoveWindow.Ask(this, paths.Count, name);
                if (copy == null || gone) return;
                choice = copy;
                if (remember) AppState.Change(AppSettings.DropAcross, copy.Value ? AppSettings.DropCopy : AppSettings.DropMove);
            }
            Send(paths, target, choice.Value);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // For the checks.
    internal IReadOnlyList<string>? LastDragForChecks { get; private set; }
    /// <summary>For the checks: what the last drag handed to other programs, and what the last mark pulled away stood for.</summary>
    internal FilesToCome? LastComingForChecks { get; private set; }
    internal IReadOnlyList<string>? LastMarkDragForChecks { get; private set; }
    internal Border DropHintForChecks => dropHint;
    internal bool FileKeyForChecks(Key key, bool control) => FileKey(key, control);
    internal List<MenuEntry> FileEntriesForChecks(Tile tile) => FileEntries(tile, grid.Selected);
    internal static bool? CopiesOnDropForChecks(KeyModifiers keys, IReadOnlyList<string> paths, string target) => CopiesOnDrop(keys, paths, target);
    internal static bool CanDropForChecks(IReadOnlyList<string> paths, string? target) => CanDrop(paths, target);
    internal void SendForChecks(IReadOnlyList<string> paths, string target, bool copy) => Send(paths, target, copy);
    internal void DeleteForChecks(Tile? tile) => DeleteSelected(tile);

    static List<string> VideosOf(IEnumerable<Tile> tiles) => OriginalsOf(tiles.Where(t => t.File.Kind == MediaKind.Video));

    // Joining videos: the chosen ones, in the grid's order, into one new file. Of the same kind and size they are joined
    // at once with the quality as it is; others have to be made again, and a card says so first, with the button that
    // does it.
    async Task JoinChosen(IReadOnlyList<Tile> chosen) {
        var videos = VideosOf(chosen);
        if (videos.Count < 2) { Notices.Show(new Notice(EditTexts.JoinNeedTwo.Now)); return; }
        bool? asIs = await catalog.CanJoinAsIs(videos);
        if (gone) return;
        if (asIs == null) Notices.Show(new Notice(EditTexts.JoinFailed.Now, CutTexts.Unreadable.Now, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(EditTexts.JoinFailed) });
        else if (asIs == true) FolderWindows.StartJoin(catalog, videos, exact: false);
        else Notices.Show(FolderWindows.RemakeCard(catalog, videos));
    }
}

// What the folder windows share about file work: the notices when a batch ends, and the queue window opening by itself.
public static partial class FolderWindows {
    static Catalog? hooked;
    static bool leftoverTold;

    internal static void Hook(Catalog catalog) {
        if (ReferenceEquals(hooked, catalog)) return;
        if (hooked != null) {
            hooked.BatchEnded -= BatchEnded; hooked.FileWorkChanged -= WorkChanged; hooked.GifResumed -= GifResumed; hooked.CutResumed -= CutResumed;
            hooked.EditResumed -= EditResumed; hooked.JoinResumed -= JoinResumed; hooked.DiscardResumed -= DiscardResumed;
        }
        hooked = catalog;
        leftoverTold = false;
        catalog.BatchEnded += BatchEnded;
        catalog.FileWorkChanged += WorkChanged;
        catalog.GifResumed += GifResumed;
        catalog.CutResumed += CutResumed;
        catalog.EditResumed += EditResumed;
        catalog.DiscardResumed += DiscardResumed;
        catalog.JoinResumed += JoinResumed;
        QueueWindow.ClosedWhileWorking -= QueueClosedWhileWorking;
        QueueWindow.ClosedWhileWorking += QueueClosedWhileWorking;
    }

    // A GIF or a cut part the last run could not make, made now: the front folder window says how it went, as it does for
    // one whose large view was closed meanwhile.
    static void GifResumed(string? file, string problem, long over, MovingOptions options) => Dispatcher.UIThread.Post(() => {
        if (Making.MovingPane.EndNotice(file, problem, over, options) is { } notice) Front?.Notices.Show(notice);
    });

    static void CutResumed(string source, Part part, CutOutcome outcome) => Dispatcher.UIThread.Post(() => {
        Notice? card = null;
        switch (outcome.Trouble) {
            case CutTrouble.None when outcome.File is { } file: {
                string pulled = part.StartMs - outcome.StartMs >= 50
                    ? CutTexts.PulledBack.Format(((part.StartMs - outcome.StartMs) / 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)) : "";
                string words = (outcome.Elsewhere ? CutTexts.MadeElsewhere : CutTexts.Made).Format(PathText.NameOf(file), TimeText.Stamp(outcome.StartMs), TimeText.Stamp(outcome.EndMs))
                    + pulled + (outcome.SubtitlesLeft ? CutTexts.SubtitlesLeft.Now : "");
                card = new Notice(words, PathText.Parent(file), outcome.Elsewhere ? NoticeKind.Warning : NoticeKind.Done) {
                    Seconds = 10, Actions = [new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file))],
                };
                break;
            }
            case CutTrouble.Stopped: break;
            case CutTrouble.CantCopy:
                // (One button that makes it again exactly, as in the large view.)
                card = new Notice(CutTexts.CantCopy.Now, null, NoticeKind.Warning) {
                    Seconds = 6, Actions = [new NoticeAction(CutTexts.DoExact.Now, () => hooked?.CutPart(source, part, true).ContinueWith(task => {
                        if (task.IsCompletedSuccessfully) CutResumed(source, part, task.Result);
                    }, TaskScheduler.Default))],
                };
                break;
            default: {
                string why = Catalog.WordsFor(outcome);
                card = new Notice(CutTexts.Failed.Now, why == CutTexts.Failed.Now ? null : why, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(CutTexts.Failed) };
                break;
            }
        }
        if (card != null) Front?.Notices.Show(card);
    });

    // A new video without parts taken out, with picked parts joined, or of a box, kept from the last run and made now: said as a cut part is.
    static void EditResumed(string source, bool boxed, int joinedParts, CutOutcome outcome) => Dispatcher.UIThread.Post(() =>
        ShowMade(outcome, file => Catalog.EditMadeWords(outcome, boxed, file, joinedParts), EditTexts.Failed, Catalog.EditWordsFor(outcome)));

    // A part thrown away, kept from the last run and made now: in the original's place with [Undo], or a new file.
    static void DiscardResumed(string source, DiscardOutcome outcome) => Dispatcher.UIThread.Post(() => {
        if (outcome.Made is { Trouble: CutTrouble.None, File: { } file }) {
            string words = Catalog.DiscardWords(outcome, file);
            Front?.Notices.Show(new Notice(words, PathText.Parent(file), outcome.Replaced ? NoticeKind.Done : NoticeKind.Warning) {
                Seconds = 10,
                Actions = outcome.Replaced ? [new NoticeAction(PhotoCutTexts.Undo.Now, () => UndoSwapFromCard(file))]
                    : [new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file))],
            });
            return;
        }
        ShowMade(outcome.Made, made => Catalog.DiscardWords(outcome, made), EditTexts.Failed, Catalog.EditWordsFor(outcome.Made));
    });

    // [Undo] on a card: the new file that took its original's place goes to the Recycle Bin and the old one comes back.
    internal static void UndoSwapFromCard(string path) {
        if (hooked is not { } catalog) return;
        catalog.UndoSwap(path).ContinueWith(task => {
            var (done, words, _) = task.IsCompletedSuccessfully ? task.Result : (false, ReplaceTexts.Failed.Now, null);
            Dispatcher.UIThread.Post(() => Front?.Notices.Show(new Notice(words, null, done ? NoticeKind.Done : NoticeKind.Warning) { Seconds = 6 }));
        }, TaskScheduler.Default);
    }

    // Videos joined, kept from the last run and made now; or joined from here.
    internal static void JoinResumed(IReadOnlyList<string> sources, CutOutcome outcome) => Dispatcher.UIThread.Post(() =>
        ShowMade(outcome, file => EditTexts.JoinMade.Format(PathText.NameOf(file), TimeText.Length(outcome.LengthMs)) + (outcome.Elsewhere ? EditTexts.Elsewhere.Now : ""),
            EditTexts.JoinFailed, Catalog.EditWordsFor(outcome)));

    internal static void StartJoin(Catalog catalog, IReadOnlyList<string> videos, bool exact) {
        if (Front is { } front) front.Notices.Show(new Notice(EditTexts.JoinBegun.Format(videos.Count), null, NoticeKind.Busy) { Actions = [OpenQueueAction(catalog, front)] });
        catalog.JoinVideos(videos, exact).ContinueWith(task => {
            var outcome = task.IsCompletedSuccessfully ? task.Result : CutOutcome.Not(CutTrouble.Failed);
            // (Read as the same kind, yet the copy did not join: the same card as for different ones.)
            if (outcome.Trouble == CutTrouble.CantCopy && !exact) Dispatcher.UIThread.Post(() => Front?.Notices.Show(RemakeCard(catalog, videos)));
            else JoinResumed(videos, outcome);
        }, TaskScheduler.Default);
    }

    internal static Notice RemakeCard(Catalog catalog, IReadOnlyList<string> videos) => new(EditTexts.JoinRemakeTitle.Now, EditTexts.JoinRemake.Now, NoticeKind.Warning) {
        Seconds = 6, Actions = [new NoticeAction(EditTexts.JoinRemakeAction.Now, () => StartJoin(catalog, videos, exact: true))],
    };

    // How a new video went, on a card of the front folder window: what it is with a button that shows it, or why it was not made.
    static void ShowMade(CutOutcome outcome, Func<string, string> made, LocalText failed, string why) {
        Notice? card = outcome.Trouble switch {
            CutTrouble.None when outcome.File is { } file => new Notice(made(file), PathText.Parent(file), outcome.Elsewhere ? NoticeKind.Warning : NoticeKind.Done) {
                Seconds = 10, Actions = [new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file))],
            },
            CutTrouble.Stopped => null,
            _ => new Notice(failed.Now, why == failed.Now || why == EditTexts.Failed.Now ? null : why, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(failed) },
        };
        if (card != null) Front?.Notices.Show(card);
    }

    /// <summary>A folder was deleted from here: the windows that show it or something in it go to the nearest one above, and
    /// the lists and the trees have it no more.</summary>
    internal static void FolderGone(Catalog catalog, string folder) {
        if (PathText.Parent(folder) is { } above) catalog.Open(above, AlbumPlayer.Core.WorkRank.Soon, fresh: true);
        foreach (var window in open.ToList()) window.LeaveGone(folder);
    }

    static NoticeAction OpenQueueAction(Catalog catalog, Window near) => new(WorkTexts.OpenQueue.Now, () => QueueWindow.Show(catalog, near, true));

    // Batches an earlier run left unfinished are back in the queue, paused: said once, when they have been read.
    static void WorkChanged() {
        var catalog = hooked;
        var engine = catalog?.Files;
        var window = Front;
        if (leftoverTold || catalog == null || engine == null || window == null) return;
        int left = engine.Batches.Count(b => b.Loaded && b.Active), look = engine.NeedsPerson.Count;
        if (left == 0 && look == 0) return;
        leftoverTold = true;
        if (left > 0) window.Notices.Show(new Notice(WorkTexts.Leftover.Now, WorkTexts.LeftoverBody.Format(left)) { Actions = [OpenQueueAction(catalog, window)], Seconds = 15 });
        else window.Notices.Show(new Notice(WorkTexts.NeedsLook.Now, WorkTexts.NeedsLookBody.Format(look), NoticeKind.Warning) { Actions = [OpenQueueAction(catalog, window)], Seconds = 15, Report = ProblemCase.Failed(WorkTexts.NeedsLook) });
    }

    static void QueueClosedWhileWorking() {
        var catalog = hooked;
        var window = Front;
        if (catalog == null || window == null) return;
        window.Notices.Show(new Notice(WorkTexts.StillSending.Now, WorkTexts.StillSendingBody.Now) { Actions = [OpenQueueAction(catalog, window)], Seconds = 8 });
    }

    /// <summary>A batch was put in the queue from this window. One that is done in a blink (a move inside one
    /// drive) needs no window; anything longer shows the queue, and the first few times says where to find it again.</summary>
    internal static void Queued(Catalog catalog, Batch batch, FolderWindow from) {
        DispatcherTimer.RunOnce(() => {
            if (!batch.Active || batch.State == BatchState.Paused || open.Count == 0) return;
            QueueWindow.Show(catalog, from.IsVisible ? from : Front, activate: false);
            int tips = (int)AppState.Settings.UiNumber("queueTips", 0, 0, 99);
            if (tips >= 3) return;
            AppState.Remember("queueTips", (tips + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            var window = from.IsVisible ? from : Front;
            window?.Notices.Show(new Notice(WorkTexts.InQueue.Now, WorkTexts.InQueueBody.Now) { Actions = [OpenQueueAction(catalog, window)], Seconds = 15 });
        }, TimeSpan.FromMilliseconds(700));
    }

    // What is said of the part of an undo that was not put back.
    internal static string? RestWords(UndoRest rest) => rest switch { UndoRest.Again => WorkTexts.RestAgain.Now, UndoRest.Later => WorkTexts.RestLater.Now, _ => null };

    // A batch of the file queue has ended (done or cancelled): what came of it.
    static void BatchEnded(Batch batch) {
        var catalog = hooked;
        var window = Front;
        if (catalog == null || window == null) return;
        // Every window that shows the folder they came to says so once if its [Format] hides them (put back too).
        foreach (var each in open.ToList()) each.NoteArrivals(batch);
        int moved = batch.Count(FileOutcome.Moved), copied = batch.Count(FileOutcome.Copied) + batch.Count(FileOutcome.CopiedOriginalKept);
        int skipped = batch.Count(FileOutcome.Skipped), already = batch.Count(FileOutcome.AlreadyThere);
        var failed = batch.Failures();
        bool cancelled = batch.State == BatchState.Cancelled;
        if (batch.Undo) {
            // (A cancelled one may be told of here before the queue's thread has put the rest on the list.)
            string? rest = RestWords(cancelled && batch.Files.Any(f => !f.Ended) ? UndoRest.Again : batch.Rest);
            string more = rest != null ? "\n" + rest : "";
            if (failed.Count > 0) window.Notices.Show(new Notice(WorkTexts.SomeNotPutBack.Now, string.Join("\n", failed.Take(3)) + more, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(WorkTexts.SomeNotPutBack) });
            else if (moved > 0) window.Notices.Show(new Notice(WorkTexts.PutBack.Now, WorkTexts.PutBackBody.Format(moved) + more, NoticeKind.Done) { Seconds = rest != null ? 6 : 0 });
            else if (cancelled && rest != null) window.Notices.Show(new Notice(WorkTexts.UndoCancelled.Now, rest) { Seconds = 6 });
            return;
        }
        string folder = FolderWindow.FolderNameOf(batch.Title);
        string done = batch.Copy ? WorkTexts.CopiedTo.Format(copied, folder) : WorkTexts.MovedTo.Format(moved, folder);
        var lines = new List<string>();
        if (cancelled) lines.Add(WorkTexts.RestCancelled.Now);
        if (moved > 0 && !batch.Copy) lines.Add(WorkTexts.CanUndo.Now);
        if (skipped > 0) lines.Add(WorkTexts.SkippedSame.Format(skipped));
        if (already > 0) lines.Add(WorkTexts.AlreadyHere.Format(already));
        if (failed.Count == 0) {
            if (moved + copied > 0) window.Notices.Show(new Notice((batch.Copy ? WorkTexts.Copied : WorkTexts.Moved).Now, done + (lines.Count > 0 ? "\n" + string.Join(" ", lines) : ""), NoticeKind.Done) { Seconds = 4 });
            else if (lines.Count > 0 && !cancelled) window.Notices.Show(new Notice(WorkTexts.NothingMoved.Now, string.Join(" ", lines)));
        } else {
            string body = string.Join("\n", failed.Take(3)) + (failed.Count > 3 ? "\n" + WorkTexts.AndMore.Format(failed.Count - 3) : "") + (moved + copied > 0 ? "\n" + done : "");
            window.Notices.Show(new Notice(WorkTexts.SomeNotMoved.Now, body, NoticeKind.Warning) { Actions = [OpenQueueAction(catalog, window)], Seconds = 10, Report = ProblemCase.Failed(WorkTexts.SomeNotMoved) });
        }
    }
}
