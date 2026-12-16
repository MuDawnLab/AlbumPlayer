using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using AlbumPlayer.Windows.Shell;

namespace AlbumPlayer.App.Viewer;

// The new files made from the original that is on, in a column at the left of the picture: the twin of the column of
// thumbnails at the right. It is there only while the original has such files, it appears and goes when the other one
// does, and in full screen it lies in the black beside the picture. Where both columns open would take something out
// of the bar under the video, this one starts folded. Everything it knows comes from the records in memory.
public sealed partial class ViewerWindow {
    MadeStrip made = null!;
    IReadOnlyList<MadeFile> madeFiles = [];
    // The bar has everything with the column open (asked of the player, which lays the bar out); until it has answered
    // once the column waits, so it comes up in the state it stays in.
    bool madeRoom, madeRoomKnown;
    // The person opened the column in this window although room is short: it stays open here.
    bool madeOpenedHere;
    string stripMadeView = "";

    void SetupMade() {
        made = new MadeStrip(catalog);
        made.Chosen += MadeChosen;
        made.BackAsked += BackToOriginal;
        made.MenuAsked += MadeMenu;
        made.DragAsked += MadeDrag;
        made.FoldAsked += MadeFold;
        made.OfferEnded += ShowStrip;
    }

    // The made files of the original that is on. None for a plain player opened from Windows, while a thumbnail is being
    // made here, and in a view that is there only to make one: as the column of thumbnails. Deleted or missing files
    // (file.Gone) are hidden so they do not linger as empty gray tiles; files on an unplugged drive (file.Away) stay.
    IReadOnlyList<MadeFile> MadeOf(string path) {
        if (alone || pane.IsOn || onlyFor != null || path.Length == 0) return [];
        string wanted = AppState.Settings.Get(AppSettings.MadeColumn);
        if (wanted == AppSettings.MadeColumnNever) return [];
        var all = catalog.MadeOf(path, EntryOf(path).CaseExact);
        if (all.Count == 0) return all;
        var kept = new List<MadeFile>(all.Count);
        foreach (var file in all) if (!file.Gone) kept.Add(file);
        return kept;
    }

    bool MadeFolded => AppState.Settings.UiFlag("madeFolded") || !madeRoom && !madeOpenedHere;

    void ShowMadeColumn(ViewerStatus status) {
        string path = status.Item?.Path ?? "";
        madeFiles = MadeOf(path);
        long on = status.MadeView is { } shown ? madeFiles.FirstOrDefault(f => f.Path != null && PathText.Same(f.Path, shown))?.Row.Id ?? 0 : 0;
        // (Always there, also with nothing made yet, when the person asked for that: its heading alone.)
        bool always = AppState.Settings.Get(AppSettings.MadeColumn) == AppSettings.MadeColumnAlways && !alone && !pane.IsOn && onlyFor == null && path.Length > 0;
        bool here = moving == null && !IsFullScreen && madeRoomKnown && (madeFiles.Count > 0 || always);
        made.Show(here ? madeFiles : [], on, MadeFolded, status.MadeView == null, emptyToo: here && always);
        // The way back to the original is offered in the corner while a made file is on (in its place, or opened by itself).
        engine?.OfferSource(status.MadeView != null || path.Length > 0 && catalog.MadeFrom(path, EntryOf(path).CaseExact) != null);
        if (!madeRoomKnown || madeFiles.Count > 0) AskRoom();
    }

    // Is the bar whole with the column open: everything in it that a wide window has? Where the window is too narrow for
    // that, with the column or already without it, the column starts folded and the video keeps the room. The width asked
    // about is the video's with the column open, worked out from the layout whatever state the column is in now, so the
    // answer does not change with it.
    void AskRoom() {
        if (gone || leaving || engine is not { } player || video.Bounds.Width <= 0) return;
        double dots = RenderScaling * UiScale.Current;
        double all = video.Bounds.Width + (made.IsVisible ? made.Bounds.Width : 0);
        double narrow = (all - MadeStrip.StripWidth) * dots, wide = narrow * 4 + 4000 * dots;
        player.BarKeeps(wide, narrow, answer => Dispatcher.UIThread.Post(() => {
            if (gone || answer is not { } keeps || madeRoomKnown && keeps == madeRoom) return;
            madeRoom = keeps;
            madeRoomKnown = true;
            ShowStrip();
        }));
    }

    void MadeFold(bool fold) {
        AppState.Remember("madeFolded", fold ? "1" : "0");
        madeOpenedHere = !fold;
        ShowStrip();
    }

    // Why a made file can't be shown, dragged or copied right now; null when it can.
    string? WhyNot(MadeFile file) {
        if (file.Usable) return null;
        if (file.Item is { RecycledUtc: > 0 } item && catalog.InBin(item)) return MadeTexts.InRecycleBin.Now;
        return file.Away ? MadeStrip.WhyAway(catalog, file.Item!) : MadeTexts.FileGone.Now;
    }

    void MadeChosen(MadeFile file) {
        if (engine == null || gone || leaving) return;
        if (WhyNot(file) is { } why) { engine.Say(why); return; }
        // (A cover's picture that was still being looked at behind is not put on after this.)
        coverAsked++;
        string name = PathText.NameOf(file.Path!);
        engine.ShowMade(new ViewerItem(file.Path!, name, FileKinds.Of(name), file.Item?.Size ?? 0) { Seen = file.Item == null ? null : FileFacts.Of(file.Item) });
    }

    void BackToOriginal() {
        coverAsked++;
        engine?.ShowOriginalAgain();
    }

    /// <summary>For the checks: stands in for the drag itself (which needs a real mouse): the files, and what may be done with them.</summary>
    internal static Action<IReadOnlyList<string>, uint>? MadeDragForChecks { get; set; }

    // The file itself goes, to whatever program it is dropped on, as a copy: never moved. (Windows runs the drag right
    // here, on the screen thread, until the file is let go; only its path is handed over, and no disk is asked.)
    void MadeDrag(MadeFile file) {
        if (gone || leaving) return;
        if (WhyNot(file) is { } why) { engine?.Say(why); return; }
        string[] paths = [file.Path!];
        if (MadeDragForChecks is { } play) { play(paths, OleDrag.Copy); return; }
        try { OleDrag.Run(paths, OleDrag.Copy); }
        catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    bool madeMenuOpen;
    ContextMenu? madeMenu;
    internal IReadOnlyList<MenuEntry>? LastMadeMenuForChecks { get; private set; }

    void MadeMenu(MadeFile file, Control at) {
        if (gone || leaving || engine == null) return;
        string? why = WhyNot(file);
        var row = file.Row;
        var entries = new List<MenuEntry> {
            new(MadeTexts.MenuCopy.Now, () => _ = SendMade(file, true)) { About = why ?? MadeTexts.AboutCopy.Now, Enabled = why == null },
            new(MadeTexts.MenuShow.Now, () => _ = Feedback.ShowFile(file.Path!)) { About = why ?? MadeTexts.AboutShow.Now, Enabled = why == null },
            new(WorkTexts.ShareWindows.Now, () => _ = SendMade(file, false)) { About = why ?? WorkTexts.AboutShareFile.Now, Enabled = why == null },
            new(MadeTexts.MenuSource.Now, () => GoToSource(row)) { About = MadeTexts.AboutSource.Now },
            MenuEntry.Divider,
            new(MadeTexts.MenuRecycle.Now, () => _ = RecycleMade(file.Path!, FileFacts.Of(file.Item!))) { About = why ?? MadeTexts.AboutRecycle.Now, Enabled = why == null && file.Item != null },
            new(MadeTexts.MenuDetach.Now, () => {
                if (Status.MadeView is { } on && file.Path != null && PathText.Same(on, file.Path)) BackToOriginal();
                catalog.DetachMade(row.Id, true);
                OfferOnMade(MadeTexts.Detached.Now, () => catalog.DetachMade(row.Id, false));
            }) { About = MadeTexts.AboutDetach.Now },
        };
        madeMenuOpen = true;
        LastMadeMenuForChecks = entries;
        madeMenu = MenuFrame.Show(at, entries, closed: () => {
            madeMenuOpen = false;
            if (gone) return;
            if (IsFullScreen) { floatSleep.Stop(); floatSleep.Start(); }
            Dispatcher.UIThread.Post(() => {
                if (gone || leaving || IsActive || ToolWindowsOpenForKeys()) return;
                nint front = WindowTools.Foreground(), mine = TryGetPlatformHandle()?.Handle ?? 0;
                if (front != 0 && mine != 0 && WindowTools.RootOwner(front) != mine) return;
                Activate();
            }, DispatcherPriority.Background);
        });
    }

    // What was done, with [Undo], for three seconds under the made files (beside the video, not over it).
    void OfferOnMade(string words, Action undo) {
        var where = IsFullScreen ? floatingMade : made;
        if (where == null || gone) { engine?.Say(words); return; }
        if (IsFullScreen) { floatAwake = true; floatSleep.Stop(); floatSleep.Start(); }
        where.Offer(words, CoverTexts.Undo.Now, () => { if (!gone) undo(); }, 3);
        ShowStrip();
    }

    Task SendMade(MadeFile file, bool copy) {
        if (file.Path is not { } path) return Task.CompletedTask;
        return Covers.Sharing.Send(this, catalog, [new Covers.ShareItem(path, FileKinds.Of(path), null)],
            AppSettings.DragOriginal, copy, false, notice => { if (!gone) engine?.Say(notice.Title); }, () => gone);
    }

    // A made file goes to the Windows Recycle Bin, the way an original does from here (nothing is asked for one file; it
    // can be taken out of the bin again, and its tie is there again with it). The original is not touched. When the
    // file is the one on screen, the original comes back first, so the player has let go of it.
    async Task RecycleMade(string path, FileFacts seen) {
        if (catalog.Files == null || recycling || gone) return;
        recycling = true;
        try {
            bool on = Status.MadeView is { } shown && PathText.Same(shown, path);
            if (on) BackToOriginal();
            AlbumPlayer.Files.RecycleReport? report = null;
            for (int attempt = 0; attempt < 4; attempt++) {
                if (attempt > 0 || on) await Task.Delay(attempt == 0 ? 150 : 400);
                report = await catalog.RecycleOriginals([path], new Dictionary<string, FileFacts> { [path] = seen });
                if (report == null || report.Recycled.Count > 0 || report.Held > 0) break;
            }
            if (gone) return;
            if (report is { Recycled.Count: > 0 }) engine?.Say(MadeTexts.Recycled.Now);
            else engine?.Say(report == null ? WorkTexts.NotRecycled.Now : report.Held > 0 ? FileTexts.CoverBeingMade.Now
                : WorkTexts.NotRecycled.Now + (report.Failed.Count > 0 ? " · " + report.Failed[0] : ""), stays: false, seconds: 7);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { recycling = false; }
    }

    // [Go to that scene of the original]: from a made file's menu, the corner of the video, or the controls window.
    // With a made file on in its original's place, the original comes back at that scene with everything that was set
    // on it. With a made file opened by itself (from the album), its original is opened here at that scene; when its
    // drive is not plugged in, the corner says which drive.
    void GoToSource(MadeRecord? asked = null) {
        if (engine is not { } player || gone || leaving) return;
        var status = Status;
        string path = status.Item?.Path ?? "";
        if (asked != null || status.MadeView != null) {
            var row = asked ?? madeFiles.FirstOrDefault(f => f.Path != null && status.MadeView != null && PathText.Same(f.Path, status.MadeView))?.Row;
            coverAsked++;
            if (row?.SceneMs is { } scene) player.ShowOriginal(scene); else player.ShowOriginalAgain();
            return;
        }
        if (path.Length == 0) return;
        if (catalog.MadeFrom(path, EntryOf(path).CaseExact) is not { } from) { player.Say(MadeTexts.SourceUnknown.Now); return; }
        var (where, drive) = catalog.WhereIs(from.Source);
        if (where == null || from.Source.MissingSinceUtc != 0) {
            player.Say(where != null || from.Source.RecycledUtc != 0 ? MadeTexts.SourceGone.Now : drive.Length > 0 ? MadeTexts.SourceAway.Format(drive) : MadeTexts.SourceAwayNoName.Now, stays: false, seconds: 7);
            return;
        }
        string name = PathText.NameOf(where);
        var item = new ViewerItem(where, name, FileKinds.Of(name), from.Source.Size) { StartMs = from.Row.SceneMs };
        GoTo(item);
    }

    // ----- full screen: the column in the black at the left of the picture, as the other one at its right -----

    readonly Popup floatMadeHost = new() {
        Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.Left,
        PlacementGravity = Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.Right,
        PlacementConstraintAdjustment = Avalonia.Controls.Primitives.PopupPositioning.PopupPositionerConstraintAdjustment.None,
        IsLightDismissEnabled = false, TakesFocusFromNativeControl = false,
    };
    readonly LayoutTransformControl floatMadeScale = new();
    MadeStrip? floatingMade;
    string floatMadeFor = "";

    void PlaceFloatMade() {
        bool may = floatAwake && IsFullScreen && !gone && !leaving && moving == null && IsVisible && (madeFiles.Count > 0 || floatingMade is { Offering: true }) && video.Host != null;
        var status = Status;
        if (may && floatMadeHost.IsOpen && floatMadeFor == stripFor && (!status.Showing || status.UprightAspect <= 0)) return;
        if (!may || !status.Showing || status.UprightAspect <= 0) { floatMadeHost.IsOpen = false; return; }
        double s = UiScale.Current, dots = RenderScaling * s;
        var room = video.Host!.Size();
        var picture = new ViewLayout(new SizeD(room.Width, room.Height), status.UprightAspect, engine?.Scene()?.Pose ?? ViewPose.Plain).PictureRect;
        double top = OsdRenderer.TitleHeight, height = room.Height / dots - top - OsdRenderer.BarHeight;
        if (picture.Left < MadeStrip.StripWidth * dots || height < 160) { floatMadeHost.IsOpen = false; return; }
        if (floatingMade == null) {
            floatingMade = new MadeStrip(catalog, floating: true);
            floatingMade.Chosen += MadeChosen;
            floatingMade.BackAsked += BackToOriginal;
            floatingMade.MenuAsked += MadeMenu;
            floatingMade.DragAsked += MadeDrag;
            floatingMade.OfferEnded += ShowStrip;
            floatMadeScale.Child = floatingMade;
            var scope = new ThemeVariantScope { RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark, Child = floatMadeScale };
            AcceptSubtitleDrops(scope);
            floatMadeHost.Child = scope;
            floatMadeHost.PlacementTarget = video;
        }
        floatMadeScale.LayoutTransform = new ScaleTransform(s, s);
        floatingMade.MaxHeight = height;
        long on = status.MadeView is { } shown ? madeFiles.FirstOrDefault(f => f.Path != null && PathText.Same(f.Path, shown))?.Row.Id ?? 0 : 0;
        // (In the black there is no folding: it is there whole, or not at all.)
        floatingMade.Show(madeFiles, on, false, status.MadeView == null, canFold: false);
        var rect = new Rect(0, top, video.Bounds.Width, Math.Max(1, video.Bounds.Height - top - OsdRenderer.BarHeight));
        if (floatMadeHost.PlacementRect != rect) floatMadeHost.PlacementRect = rect;
        floatMadeHost.Topmost = Topmost;
        floatMadeFor = stripFor;
        floatMadeHost.IsOpen = true;
    }

    internal MadeStrip MadeForChecks => made;
    internal MadeStrip? FloatingMadeForChecks => floatingMade;
    internal bool MadeRoomForChecks => madeRoom;
    internal void GoToSourceForChecks() => GoToSource();
    /// <summary>For the checks: the mouse moved over the picture in full screen (the columns in the black wake).</summary>
    internal void WakeFloatForChecks(int x, int y) => WakeFloat(x, y);
}
