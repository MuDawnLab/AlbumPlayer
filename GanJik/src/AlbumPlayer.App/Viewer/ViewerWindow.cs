using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The large view: a window of its own (its own taskbar button, the folder window stays usable behind it) with
/// one player in it for as long as it lives; another file only changes what the player plays. The window does
/// three things: it holds the video area, it hands keys and the mouse to the player's worker, and it does what the
/// worker asks of it (open the controls window here, go full screen, close). It never waits for the player.
/// What shows over the picture is drawn by the player inside the video; what needs typing or a long list
/// (the controls window, the adjust panel, the subtitle explorer) are small windows beside it. A thumbnail is made in
/// this same window: a column beside the picture and a row under it. So is a moving picture (ViewerWindow.Moving.cs).
/// </summary>
public sealed partial class ViewerWindow : AppWindow {
    readonly Catalog catalog;
    readonly VideoArea video = new();
    IReadOnlyList<ViewerItem> items;
    readonly int first;
    string firstPath;
    readonly UiSignal statusSignal;
    readonly HashSet<PhysicalKey> down = new();
    readonly DispatcherTimer settled = new() { Interval = TimeSpan.FromMilliseconds(700) };
    readonly List<ToolWindow> tools = new();
    readonly CoverStrip strip = new();
    // The picture's surroundings are black whatever the colors of the rest of the program.
    readonly DockPanel back = new() { Background = Brushes.Black, LastChildFill = true };
    readonly Panel centerHost = new() { Background = Brushes.Black };
    ViewerEngine? engine;
    ControlsMenu? controls;
    AdjustPanel? adjustPanel;
    AudioSyncPanel? audioSyncPanel;
    SubtitleExplorerWindow? explorer;
    PixelRect normalPlace;
    bool stripCoverView;
    string monitorKey = "", speakerInUse = "";
    bool ended, leaving, gone;

    public ViewerEngine? Engine => gone ? null : engine;
    public ViewerStatus Status => engine?.Status ?? ViewerStatus.Empty;
    public Catalog Catalog => catalog;
    internal VideoArea Video => video;
    /// <summary>Raised on the screen thread when the player's state changed (the small windows redraw).</summary>
    public event Action<ViewerStatus>? StatusChanged;

    public ViewerWindow(Catalog catalog, IReadOnlyList<ViewerItem> items, int index) {
        this.catalog = catalog;
        this.items = items;
        first = Math.Clamp(index, 0, Math.Max(0, items.Count - 1));
        SetBaseSize(1100, 680, 320, 240);
        // (Its own colors, dark at first, whatever the folder window's:, ViewerWindow.Colors.cs.)
        UseColors();
        WatchWindowsColors();
        firstPath = items.Count > 0 ? items[first].Path : "";
        Title = items.Count > 0 ? items[first].Name : "";
        Background = Brushes.Black;
        // The covers of the original that is on sit in a column at the right (only while it has any; in full screen it
        // lies in the black beside the picture, see PlaceFloat); the video has the rest.
        pane = new Covers.CoverPane(this);
        pane.Saved += CoverSaved;
        pane.Cancelled += CancelCover;
        DockPanel.SetDock(pane.Column, Dock.Right);
        back.Children.Add(pane.Column);
        // The brightness formula's column stands where the thumbnail's does.
        light = new LightColumn(this, pane, () => keySink.Focus());
        DockPanel.SetDock(light.Column, Dock.Right);
        back.Children.Add(light.Column);
        DockPanel.SetDock(strip, Dock.Right);
        back.Children.Add(strip);
        // The new files made from it, in a column at the left (ViewerWindow.Made.cs).
        SetupMade();
        SetupPlain();
        DockPanel.SetDock(made, Dock.Left);
        back.Children.Add(made);
        // The band where the part a thumbnail moves in is set comes up under the picture, beside the column.
        DockPanel.SetDock(pane.Band, Dock.Bottom);
        back.Children.Add(pane.Band);
        back.Children.Add(floatHost);
        back.Children.Add(floatMadeHost);
        centerHost.Children.Add(video);
        back.Children.Add(centerHost);
        Body = new Panel { Children = { keySink, back, movingHost } };
        strip.Chosen += CoverChosen;
        strip.ToggleAsked += ToggleCoverView;
        strip.EditAsked += ChangeMarkedCover;
        strip.MenuAsked += StripMenu;
        strip.OfferEnded += ShowStrip;
        floatSleep.Tick += (_, _) => {
            // (It stays while the mouse is on it, while a thumbnail's menu is open, and while [Undo] is offered.)
            if (floating is { IsPointerOver: true } || stripMenuOpen || floating is { Offering: true }) return;
            if (floatingMade is { IsPointerOver: true } || madeMenuOpen || floatingMade is { Offering: true }) return;
            floatSleep.Stop();
            floatAwake = false;
            PlaceFloat();
        };
        catalog.ModelChanged += ShowStrip;
        // A folder's list that comes or changes while a video of it is on may have its subtitle.
        catalog.ListingsChanged += FoldersListed;
        // A subtitle file dropped anywhere on the window is shown with the video.
        AcceptSubtitleDrops(this);
        // A notice meant for this window is said in the corner of the video, never as a card over it.
        // (While a moving picture is put together here the video is out of sight: the card covers nothing of it.)
        Notices.Redirect = notice => { if (moving != null && !video.IsVisible) return false; SayInCorner(notice); return true; };

        statusSignal = new UiSignal(OnStatus);
        video.Ready += StartPlayer;
        video.Mouse = e => {
            if (MenuClickOnVideo(e.Kind)) return;
            if (e.Kind is HostMouse.LeftDown or HostMouse.LeftDouble) subtitlePointerDown = true;
            if (e.Kind is HostMouse.LeftUp or HostMouse.CaptureLost && subtitlePointerDown) {
                Volatile.Write(ref subtitleReleased, Environment.TickCount64);
                subtitlePointerDown = false;
            }
            if (JustEnded(e.Kind)) return;
            if (e.Kind == HostMouse.Move) WakeFloat(e.X, e.Y);
            if (e.Kind is HostMouse.LeftDown or HostMouse.RightUp) { pane.LetGoOfKeys(); light.LetGoOfKeys(); FirstTipWindow.CloseOnOutsideClick(); }
            engine?.Mouse(e);
        };
        video.SizeChanged += (_, _) => { engine?.Resized(); AskRoom(); AskPlainRoom(); };
        // (With two videos playing, the one clicked last stays as it is longest.)
        Activated += (_, _) => { engine?.Clicked(); WatchSubtitles(); Tell(); };
        Deactivated += (_, _) => { down.Clear(); Tell(); };
        ScalingChanged += (_, _) => Tell();
        UiScale.Changed += Tell;
        AppState.Follow(this, SettingsChanged);
        // The brightness rule's numbers are one set for every large view: other ones show on the file here at once.
        RuleNumbersNow.Changed += NumbersChanged;
        PositionChanged += (_, _) => { NotePlace(); settled.Stop(); settled.Start(); };
        Resized += (_, _) => NotePlace();
        settled.Tick += (_, _) => { settled.Stop(); UseMonitorSpeaker(); };
        AddHandler(PointerWheelChangedEvent, (_, e) => { if (moving == null) engine?.WheelAtWindow((int)Math.Round(e.Delta.Y * 120)); }, Avalonia.Interactivity.RoutingStrategies.Bubble);
        // A press anywhere in the window around the video closes the list of brightness types in the bar; one in the video
        // the player judges itself.
        AddHandler(PointerPressedEvent, (_, _) => { if (engine is { Status.StyleBarOpen: true } player) player.CloseStyleList(); }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        catalog.SubtitleMakingChanged += FindSubtitleWork;
        catalog.Jobs.Updated += SubtitleUpdated;
        Closed += (_, _) => {
            catalog.SubtitleMakingChanged -= FindSubtitleWork;
            catalog.Jobs.Updated -= SubtitleUpdated;
            gone = true;
            if (catalog.Line.Watching?.Owner == this) catalog.Line.Watch(null);
            DropMoving();
            settled.Stop();
            floatSleep.Stop();
            floatHost.IsOpen = false;
            floating?.Release();
            floatMadeHost.IsOpen = false;
            floatingMade?.Release();
            UiScale.Changed -= Tell;
            RuleNumbersNow.Changed -= NumbersChanged;
            catalog.ModelChanged -= ShowStrip;
            catalog.ListingsChanged -= FoldersListed;
            catalog.Playing.Set(this, false);
            catalog.Playing.SetOpen(this, false);
            Watching.Set(this, false);
            ViewerWindows.Closed(this);
        };
    }

    // ----- covers: making one with /, and the column of this original's covers -----

    // Opened from Windows: start on the original. Saved scenes are still available beside it.
    bool alone;
    internal void StandAlone() { alone = true; album = null; ShowStrip(); }

    // The page of the album this was opened from, with its shuffle then: what shows here is noted as the file looked at
    // last on it. Null when it was opened from elsewhere or went its own way.
    (Place Place, int? Seed)? album;

    internal void FromAlbum((Place Place, int? Seed) page) => album = page;

    // ----- making a thumbnail here: the column beside the picture, the same player -----

    readonly Covers.CoverPane pane;
    readonly LightColumn light;
    // Opened from elsewhere only to make or change a thumbnail: it goes when that is done, back to where it came from.
    Covers.CoverRequest? onlyFor;
    Window? cameFrom;
    Action<Notice>? tellFrom;

    internal Covers.CoverRequest? OnlyFor => onlyFor;

    internal void MakeOnly(Covers.CoverRequest request, Window? from, Action<Notice>? tell) {
        onlyFor = request;
        cameFrom = from;
        tellFrom = tell;
        pane.On(request);
        ShowStrip();
        Dispatcher.UIThread.Post(() => ShowViewerTip(FirstTipTexts.ViewerCover, rightColumn: true), DispatcherPriority.Background);
    }

    // [썸네일 만들기(.)], or [⋯] of the row under a box. With it open already, the key folds the column and back.
    void OpenCover() {
        var player = engine;
        if (pane.IsOn) { pane.ToggleFold(); return; }
        if (moving != null) { SayMovingOn(); return; }
        var status = Status;
        if (player == null || status.Item is not { } item || !status.Showing || status.CoverView) { player?.Say(CoverTexts.NothingToCover.Now); return; }
        var (file, caseExact) = EntryOf(item.Path);
        BeginCover(new Covers.CoverRequest { Path = item.Path, File = file, CaseExact = caseExact });
    }

    void BeginCover(Covers.CoverRequest request) {
        var player = engine;
        if (player == null || gone || leaving) return;
        // The player begins first and the column comes with its answer (the file on may have changed meanwhile).
        player.BeginCover(request.Start(alone: false), begun => Dispatcher.UIThread.Post(() => {
            if (!begun || gone || leaving) return;
            // (A moving picture was begun in between.)
            if (moving != null) { player.EndCover(false); return; }
            if (!PathText.Same(Status.Item?.Path ?? "", request.Path)) { player.EndCover(false); return; }
            pane.On(request);
            ShowStrip();
            Dispatcher.UIThread.Post(() => ShowViewerTip(FirstTipTexts.ViewerCover, rightColumn: true), DispatcherPriority.Background);
        }));
    }

    // The column goes; the view is as it was.
    void EndCover(bool saved) {
        if (!pane.IsOn) return;
        engine?.EndCover(saved);
        pane.Off();
        ShowStrip();
    }

    void CoverSaved(Covers.CoverRequest request, string says) {
        if (gone || leaving) return;
        if (onlyFor != null) { GoBack(says); return; }
        EndCover(saved: true);
        if (request.Existing == null) _ = ShowInAlbum(request.Path);
    }

    void CancelCover() {
        if (pane.Working) return;
        if (onlyFor != null) { GoBack(null); return; }
        EndCover(saved: false);
    }

    void GoBack(string? says) {
        closeCover = true;
        var back = cameFrom;
        var tell = tellFrom;
        bool front = IsActive;
        Close();
        if (says != null) tell?.Invoke(new Notice(says, null, NoticeKind.Done));
        if (front && back is { IsVisible: true }) { if (back.WindowState == WindowState.Minimized) back.WindowState = WindowState.Normal; back.Activate(); }
    }

    // A thumbnail that is not saved is about to be left: saved, dropped, or not left after all.
    bool closeCover;

    void AskAboutCover(Action<bool, bool> answer) {
        Ask(new SaveAskWindow.Words(CoverTexts.Unsaved, CoverTexts.SaveAndGo, CoverTexts.DropAndGo, CoverTexts.Stay), choice => {
            switch (choice) {
                case LeaveChoice.Save: pane.Save(asNew: false, made => answer(made, true)); break;
                case LeaveChoice.Discard: answer(true, false); break;
                default: answer(false, false); break;
            }
        });
    }

    async Task ShowInAlbum(string path) {
        if (PathText.Parent(path) is not { } folder) return;
        bool kept = catalog.Model.IsKept(folder), added = false;
        if (!kept) {
            try { added = await catalog.AddFolder(folder) != null; } catch (Exception problem) { ErrorLog.Quiet(problem); }
        }
        if (gone) return;
        if (AppState.Settings.UiFlag("albumShown")) {
            Corner(added ? CoverTexts.SetAndAdded.Format(PathText.NameOf(folder)) : CoverTexts.SetDone.Now);
            return;
        }
        bool wasFull = IsFullScreen;
        if (wasFull) ToggleFullScreen();
        var window = FolderWindows.Open_.LastOrDefault() ?? FolderWindows.Open(Place.Folder(folder));
        if (window == null) return;
        AppState.Remember("albumShown", "1");
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        window.ShowNewest(folder, added, () => {
            if (gone) return;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            if (wasFull && !IsFullScreen) ToggleFullScreen();
        });
    }

    string stripFor = "";
    long markedCover;

    // The folder list's entry of a file (its size, times and file number), from what is in memory.
    (FileEntry? File, bool CaseExact) EntryOf(string path) {
        string? folder = PathText.Parent(path);
        var listing = folder == null ? null : catalog.Listings.Find(folder);
        if (listing == null) return (null, false);
        string name = PathText.NameOf(path);
        foreach (var file in listing.Files) if (string.Equals(file.Name, name, listing.NameComparison)) return (file, listing.CaseSensitive);
        return (null, listing.CaseSensitive);
    }

    // Called on a worker with the scene the / key was pressed on: the cover is made behind, and the corner says how it went.
    int exportNext = -1;
    internal bool ExportNext {
        get => exportNext < 0 ? AppState.Settings.Get(AppSettings.CoverExport) : exportNext == 1;
        set => Interlocked.Exchange(ref exportNext, value ? 1 : 0);
    }

    void MakeCover(CoverShot shot, ViewerEngine from) {
        var (file, caseExact) = EntryOf(shot.Path);
        catalog.SaveCover(new CoverDraft {
            Export = Interlocked.Exchange(ref exportNext, -1) switch { 1 => true, 0 => false, _ => null },
            Path = shot.Path, File = file, CaseExact = caseExact, SceneMs = shot.SceneMs, Crop = shot.Crop, Rotation = shot.Turn,
            Adjust = shot.Adjust, Spots = shot.Spots, Frame = shot.Frame, DurationMs = shot.DurationMs,
        }).ContinueWith(task => {
            bool made = task.IsCompletedSuccessfully && task.Result.Made;
            LastCoverForChecks = task.IsCompletedSuccessfully ? task.Result : null;
            from.CoverResult(made, shot);
            if (made) Dispatcher.UIThread.Post(() => { if (!gone) _ = ShowInAlbum(shot.Path); });
        }, TaskScheduler.Default);
    }

    IReadOnlyList<CoverRecord> CoversOf(string path) {
        var model = catalog.Model;
        if (path.Length == 0 || !model.Volumes.TryStore(path, out var place)) return [];
        var item = model.ItemAt(place, EntryOf(path).CaseExact);
        return item == null ? [] : model.ShownCoversOf(item.Id);
    }

    // What a thumbnail puts on its original when that is looked at: the one it was opened from, or the first one of a
    // file that is come to (a picture made outside says nothing about the file, and no other one is looked for). From the
    // records in memory; asked by the player's worker.
    CoverLook? LookOf(ViewerItem item, bool opened) {
        if (onlyFor != null || onlyMoving) return null;
        if (!opened) return AppState.Settings.Get(AppSettings.LookOnNext) && CoversOf(item.Path) is [var first, ..] ? LookOf(first) : null;
        return item.CoverId != 0 && AppState.Settings.Get(AppSettings.LookOnOpen) && catalog.Model.Cover(item.CoverId) is { TrashedUtc: 0 } cover ? LookOf(cover) : null;
    }

    // Apply the thumbnail's rotation and zoom only when enabled; otherwise keep the original angle
    // and full frame. This is what opening, coming to a file and choosing in the column all ask.)
    CoverLook LookOf(CoverRecord cover) {
        var look = CoverLook.Of(cover, catalog.Model.Item(cover.ItemId));
        var settings = AppState.Settings;
        if (look.Turn != 0 && !settings.Get(AppSettings.LookTurn)) look = look with { Turn = 0 };
        if (look.Crop != null && !settings.Get(AppSettings.LookZoom)) look = look with { Crop = null };
        return look;
    }

    // The picture of the thumbnail a video was opened from, to show in its place while the video opens: only one that is
    // the scene as it is (no adjustments, spots or turn; cut from inside it) at the very scene the video opens at.
    SceneStill? StillOf(ViewerItem item) {
        if (onlyFor != null || onlyMoving || item.CoverId == 0 || item.StartMs is not { } start) return null;
        var model = catalog.Model;
        if (model.Cover(item.CoverId) is not { TrashedUtc: 0, IsOutside: false } cover || cover.SceneMs is not { } scene || Math.Abs(scene - start) > 0.5) return null;
        if (!cover.Adjust.Clamped().IsIdentity || cover.Spots.Shows || cover.Rotation != 0) return null;
        const double Edge = 1e-6;
        var cut = cover.Crop;
        if (cut.IsEmpty || cut.X < -Edge || cut.Y < -Edge || cut.X + cut.Width > 1 + Edge || cut.Y + cut.Height > 1 + Edge) return null;
        if (model.Item(cover.ItemId) is not { Width: > 0, Height: > 0 } original) return null;
        return new SceneStill(catalog.Paths.CoverFile(cover.Id, cover.Revision), cut, original.Width, original.Height);
    }

    // The same for a thumbnail that is chosen in the column; null: nothing of what shows changes.
    CoverLook? LookChosen(CoverRecord? cover) => cover != null && AppState.Settings.Get(AppSettings.LookOnOpen) ? LookOf(cover) : null;

    void ShowStrip() {
        if (gone) return;
        var status = Status;
        string path = status.Item?.Path ?? "";
        IReadOnlyList<CoverRecord> covers = pane.IsOn || onlyFor != null || moving != null ? [] : CoversOf(path);
        if (path != stripFor) {
            stripFor = path;
            // Opened from one of its covers: that cover is the marked one.
            long opened = status.Item?.CoverId ?? 0;
            markedCover = opened != 0 && covers.Any(c => c.Id == opened) ? opened
                : status.Item?.StartMs is { } start ? covers.FirstOrDefault(c => c.SceneMs is { } ms && Math.Abs(ms - start) < 0.5)?.Id ?? 0 : 0;
        }
        if (markedCover != 0 && !pane.IsOn && moving == null && covers.All(c => c.Id != markedCover)) markedCover = 0;
        // (With no thumbnail: the picture the file's tile shows, once it is known whether the card has room open.)
        var card = covers.Count == 0 ? PlainCardOf(status, path) : null;
        strip.Show(IsFullScreen ? [] : covers, markedCover, status.CoverView, cover => catalog.Paths.CoverFile(cover.Id, cover.Revision),
            IsFullScreen || !plainRoomKnown ? null : card, PlainFolded);
        floatCovers = IsFullScreen ? covers : [];
        floatPlain = IsFullScreen ? card : null;
        if (card != null && !plainRoomKnown) AskPlainRoom();
        ShowMadeColumn(status);
        PlaceFloat();
    }

    // ----- full screen: the same column in the black beside the picture -----

    // It is there only where the picture leaves room for all of it, and it rests with the mouse, so only the picture is left
    // (the old app's PlaceCoverStrip and WakeCoverStrip). It lies over the video area: the picture keeps its place and size.
    readonly Avalonia.Controls.Primitives.Popup floatHost = new() {
        Placement = PlacementMode.AnchorAndGravity, PlacementAnchor = Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.Right,
        PlacementGravity = Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.Left,
        PlacementConstraintAdjustment = Avalonia.Controls.Primitives.PopupPositioning.PopupPositionerConstraintAdjustment.None,
        IsLightDismissEnabled = false, TakesFocusFromNativeControl = false,
    };
    readonly DispatcherTimer floatSleep = new() { Interval = TimeSpan.FromSeconds(2.6) };
    readonly LayoutTransformControl floatScale = new();
    IReadOnlyList<CoverRecord> floatCovers = [];
    CoverStrip.PlainCard? floatPlain;
    CoverStrip? floating;
    bool floatAwake;
    string floatFor = "";
    (int X, int Y) floatPointer = (-1, -1);

    void WakeFloat(int x, int y) {
        if (!IsFullScreen || gone || leaving || (x, y) == floatPointer) return;
        floatPointer = (x, y);
        floatAwake = true;
        floatSleep.Stop();
        floatSleep.Start();
        if (!floatHost.IsOpen) PlaceFloat();
    }

    void PlaceFloat() {
        PlaceFloatMade();
        PlaceFloatCovers();
        TellPreviewRoom();
    }

    // The floating columns are windows over the video, so what the player draws under them is hidden: the small picture
    // above the seek bar is told how much of each edge they cover now (nothing out of full screen, where the columns sit
    // beside the video and not over it).
    void TellPreviewRoom() {
        if (engine == null) return;
        double dots = RenderScaling * UiScale.Current;
        engine.PreviewCovered(floatMadeHost.IsOpen ? MadeStrip.StripWidth * dots : 0, floatHost.IsOpen ? CoverStrip.StripWidth * dots : 0);
    }

    void PlaceFloatCovers() {
        bool may = floatAwake && IsFullScreen && !gone && !leaving && moving == null && IsVisible && (floatCovers.Count > 0 || floatPlain != null || floating is { Offering: true }) && video.Host != null;
        var status = Status;
        // (Between two covers of one original it stays where it is.)
        if (may && floatHost.IsOpen && floatFor == stripFor && (!status.Showing || status.UprightAspect <= 0)) return;
        if (!may || !status.Showing || status.UprightAspect <= 0) { floatHost.IsOpen = false; return; }
        double s = UiScale.Current, dots = RenderScaling * s;
        var room = video.Host!.Size();
        var picture = new ViewLayout(new SizeD(room.Width, room.Height), status.UprightAspect, engine?.Scene()?.Pose ?? ViewPose.Plain).PictureRect;
        double top = OsdRenderer.TitleHeight, height = room.Height / dots - top - OsdRenderer.BarHeight;
        if (room.Width - picture.Right < CoverStrip.StripWidth * dots || height < 160) { floatHost.IsOpen = false; return; }
        if (floating == null) {
            floating = new CoverStrip(floating: true);
            floating.Chosen += CoverChosen;
            floating.ToggleAsked += ToggleCoverView;
            floating.EditAsked += ChangeMarkedCover;
            floating.MenuAsked += StripMenu;
            floating.OfferEnded += ShowStrip;
            floating.PlainChosen += PlainChosen;
            floatScale.Child = floating;
            // (Dark whatever the colors of the rest: it lies in the black around the picture.)
            var scope = new ThemeVariantScope { RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark, Child = floatScale };
            AcceptSubtitleDrops(scope);
            floatHost.Child = scope;
            floatHost.PlacementTarget = video;
        }
        floatScale.LayoutTransform = new ScaleTransform(s, s);
        floating.MaxHeight = height;
        floating.Show(floatCovers, markedCover, status.CoverView, cover => catalog.Paths.CoverFile(cover.Id, cover.Revision), floatPlain, mayFold: false);
        var rect = new Rect(0, top, video.Bounds.Width, Math.Max(1, video.Bounds.Height - top - OsdRenderer.BarHeight));
        if (floatHost.PlacementRect != rect) floatHost.PlacementRect = rect;
        floatHost.Topmost = Topmost;
        bool opens = !floatHost.IsOpen;
        floatFor = stripFor;
        floatHost.IsOpen = true;
        if (opens) floating.BringMarked();
    }

    void CoverChosen(CoverRecord cover) {
        if (engine == null) return;
        markedCover = cover.Id;
        // While covers are shown, the cover's own picture; while the original is shown (or a file made from it in its place),
        // the cover's scene in the original.
        if (Status is { CoverView: true, MadeView: null }) ShowCoverPicture(cover);
        else { coverAsked++; engine.ShowOriginal(cover.SceneMs, LookChosen(cover)); }
        ShowStrip();
    }

    // The cover's own picture, large. Its file is looked at behind first (the player takes a damaged picture for opened and
    // leaves the one before on the screen). One that was saved with black around it is shown without. One that can't be read
    // has the same cut, made for the moment, in its place; when none can be made, the original at the cover's scene.
    // If another cover was chosen meanwhile, or the original, it is not put on.
    // Called on the player's worker when opening a file: if the user chose to open the thumbnail large first
    // (AppSettings.OpenPhotoView / OpenMotionView), returns the thumbnail's picture file; null opens the original.
    string? InitialCoverOf(ViewerItem item) {
        if (alone || onlyFor != null || pane.IsOn) return null;
        var settings = AppState.Settings;
        bool motion = item.Kind is MediaKind.Video or MediaKind.Animation
            || FileKinds.ExtensionOf(item.Path).Equals(".webp", StringComparison.OrdinalIgnoreCase);
        var setting = motion ? AppSettings.OpenMotionView : AppSettings.OpenPhotoView;
        if (settings.Get(setting) != AppSettings.ViewCover) return null;
        var covers = CoversOf(item.Path);
        var cover = (item.CoverId != 0 ? covers.FirstOrDefault(c => c.Id == item.CoverId) : null) ?? covers.FirstOrDefault();
        return cover == null ? null : catalog.CoverPictureToShow(cover, item.Path);
    }

    void ShowCoverPicture(CoverRecord cover) {
        int asked = ++coverAsked;
        string of = stripFor;
        Task.Run(() => catalog.CoverPictureToShow(cover, of)).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            if (gone || asked != coverAsked || of != stripFor || pane.IsOn) return;
            if (task.IsCompletedSuccessfully && task.Result is { } file) engine?.ShowCover(file);
            else { engine?.ShowOriginal(cover.SceneMs, LookChosen(cover)); engine?.Say(ViewerTexts.CoverUnreadable.Now); }
        }), TaskScheduler.Default);
    }

    int coverAsked;

    // The player could not open the picture it was handed for a cover: the original, at the cover's scene.
    void CoverUnreadable() {
        // (A made file that was on in the original's place: the original, where it was.)
        if (Status.MadeView != null) { BackToOriginal(); engine?.Say(MadeTexts.CantOpen.Now); return; }
        var covers = CoversOf(stripFor);
        var cover = covers.FirstOrDefault(c => c.Id == markedCover) ?? covers.FirstOrDefault();
        coverAsked++;
        engine?.ShowOriginal(cover?.SceneMs, LookChosen(cover));
        engine?.Say(ViewerTexts.CoverUnreadable.Now);
    }

    void ToggleCoverView() {
        if (engine == null) return;
        if (Status.MadeView != null) { BackToOriginal(); return; }
        var covers = CoversOf(stripFor);
        var cover = covers.FirstOrDefault(c => c.Id == markedCover) ?? covers.FirstOrDefault();
        if (Status.CoverView) { coverAsked++; engine.ShowOriginal(cover?.SceneMs, LookChosen(cover)); }
        else if (cover != null) { markedCover = cover.Id; ShowCoverPicture(cover); }
    }

    void ChangeMarkedCover() {
        var covers = CoversOf(stripFor);
        var cover = covers.FirstOrDefault(c => c.Id == markedCover) ?? covers.FirstOrDefault();
        if (cover != null) ChangeCover(cover);
    }

    void ChangeCover(CoverRecord cover) {
        var (file, caseExact) = EntryOf(stripFor);
        var request = new Covers.CoverRequest { Path = stripFor, File = file, CaseExact = caseExact, Existing = cover };
        // (A picture of its own, or the cover's own picture on screen: the original is not what is on, so a view of its own.)
        if (cover.IsOutside || Status.CoverView) ViewerWindows.MakeCover(catalog, request, this, notice => engine?.Say(notice.Title));
        else BeginCover(request);
    }

    // One more thumbnail of the same original, beginning at this one's scene.
    void OneMoreCover(CoverRecord cover) {
        var (file, caseExact) = EntryOf(stripFor);
        var request = new Covers.CoverRequest { Path = stripFor, File = file, CaseExact = caseExact, SceneMs = cover.IsOutside ? null : cover.SceneMs };
        if (Status.CoverView) ViewerWindows.MakeCover(catalog, request, this, notice => engine?.Say(notice.Title));
        else BeginCover(request);
    }

    // ----- a thumbnail of the column, right-clicked -----
    //
    // The album's lines for a thumbnail, doing the same (Covers.CoverMenu), for the thumbnail that was clicked. Nothing of
    // them touches the original; the Delete key of the large view (the original to the Recycle Bin) is as it was. The video
    // is not stopped or opened again by any of them.

    bool stripMenuOpen;
    ContextMenu? stripMenu;

    // The video is a window of its own that the toolkit's menus never hear about, so a click on it would leave an open
    // right-click menu up (in full screen there was nothing else to click). Here the press closes it; like a click outside
    // any menu of the program, it does only that: it is not also a play or pause, nor is the rest of that press.
    // (A second press right after it comes as a double click, which would play or pause: it is taken too.)
    bool menuPressEaten;
    long menuClosedOnVideoAt = long.MinValue;

    bool MenuClickOnVideo(HostMouse kind) {
        if (menuPressEaten) {
            if (kind is HostMouse.LeftUp or HostMouse.CaptureLost) { menuPressEaten = false; return true; }
            if (kind is HostMouse.LeftDouble) return true;
        }
        if (kind is HostMouse.LeftDouble && menuClosedOnVideoAt != long.MinValue && Environment.TickCount64 - menuClosedOnVideoAt < WindowTools.DoubleClickMs) {
            menuClosedOnVideoAt = long.MinValue;
            menuPressEaten = true;
            return true;
        }
        if (kind is not (HostMouse.LeftDown or HostMouse.LeftDouble or HostMouse.MiddleDown)) return false;
        bool closed = false;
        if (controls is { IsOpen: true } open) { open.Close(); closed = true; }
        if (stripMenu is { IsOpen: true } strip) { strip.Close(); closed = true; }
        if (madeMenu is { IsOpen: true } made) { made.Close(); closed = true; }
        if (!closed) return false;
        menuPressEaten = kind != HostMouse.MiddleDown;
        menuClosedOnVideoAt = Environment.TickCount64;
        MenuClosedOnVideoForChecks++;
        return true;
    }

    /// <summary>For the checks: how many presses on the video closed a menu (and did nothing else).</summary>
    internal int MenuClosedOnVideoForChecks { get; private set; }
    // A paste of adjustments from the column's menu was the last thing done: Ctrl+Z takes it back (any other key ends that).
    bool pasteArmed;

    void StripMenu(CoverRecord cover, Control at) {
        if (gone || leaving || engine == null) return;
        var covers = CoversOf(stripFor);
        int index = -1;
        for (int i = 0; i < covers.Count; i++) if (covers[i].Id == cover.Id) index = i;
        if (index < 0) return;
        // (As the records have it now: the column's own copy may be from before its few seconds were made.)
        cover = covers[index];
        string name = PathText.NameOf(stripFor);
        void Tell(Notice notice) { if (!gone) Notices.Show(notice); }
        var entries = new List<MenuEntry> {
            new(CoverTexts.MenuDeleteKeeps.Now, () => {
                if (catalog.Guard.BlocksCoverBin(cover.Id)) return;
                LeaveCover(cover);
                var went = catalog.TrashCovers([cover.Id]);
                // Three seconds to take it back; after that it is still in the cover bin.
                if (went.Count > 0) OfferOnStrip(CoverTexts.Deleted.Now, () => catalog.RestoreCovers(went));
            }) { About = CoverTexts.AboutDelete.Now },
        };
        if (AppState.Settings.Get(AppSettings.ShowHideThumbnail)) {
            entries.Add(new MenuEntry(CoverTexts.MenuHide.Now, () => {
                LeaveCover(cover);
                catalog.HideCovers([cover.Id], true);
                OfferOnStrip(CoverTexts.Hidden.Now, () => catalog.HideCovers([cover.Id], false));
            }) { About = CoverTexts.AboutHide.Now, Advanced = true });
        }
        if (catalog.Model.HiddenCoversOf(cover.ItemId) is > 0 and var hidden) {
            var ids = catalog.Model.AllCoversOf(cover.ItemId).Where(c => c.Hidden && c.TrashedUtc == 0).Select(c => c.Id).ToList();
            entries.Add(new MenuEntry(CoverTexts.MenuShowHidden.Format(hidden), () => catalog.HideCovers(ids, false)) { About = CoverTexts.AboutShowHidden.Now });
        }
        entries.Add(MenuEntry.Divider);
        entries.Add(new MenuEntry(CoverTexts.MenuChange.Now, () => ChangeCover(cover)) { About = CoverTexts.AboutChange.Now });
        entries.Add(new MenuEntry(CoverTexts.MenuOneMore.Now, () => OneMoreCover(cover)) { About = CoverTexts.AboutOneMore.Now });
        if (catalog.CanChangeClip(cover)) entries.Add(new MenuEntry(CoverTexts.MenuClip.Now, () => _ = Covers.CoverMenu.ChangeClips(this, catalog, cover, [cover], Tell, () => gone)) { About = CoverTexts.AboutClip.Now });
        // (this thumbnail's adjustments kept, or the ones kept put on it; Ctrl+Z here takes that back.)
        entries.AddRange(Covers.CoverMenu.LookLines(catalog, cover, [cover.Id], Tell, () => gone, from: this, offer: (words, undo) => { pasteArmed = true; OfferOnStrip(words, undo); }));
        // The album's line for it, doing the same: a moving picture is begun as this thumbnail shows its original (its scene,
        // its frame, its turn, its adjustments). For a video, a GIF or a WebP.
        string moves = stripFor;
        if (FolderWindow.CanMove(EntryOf(moves).File?.Kind ?? FileKinds.Of(moves), name)) entries.Add(new MenuEntry(CoverTexts.MenuMovingFromCover.Now, () => MovingFromCover(moves, cover)));
        if (covers.Count > 1) entries.Add(Covers.CoverMenu.Order(catalog, cover, index + 1, covers.Count));
        entries.Add(MenuEntry.Divider);
        entries.Add(new MenuEntry(AiConnectTexts.Work.Now, () => new Windows.AiWorkWindow(catalog, [moves], false, this, marks: MarkedRanges(moves)).Show(this)));
        entries.AddRange(Covers.Sharing.Menu(this, catalog, [new Covers.ShareItem(moves, FileKinds.Of(moves), cover)], Tell, () => gone));
        entries.Add(Covers.CoverMenu.SaveFileLine(catalog, cover, Tell, () => gone));
        // (In full screen the column rests with the mouse: not while its menu is open.)
        stripMenuOpen = true;
        LastStripMenuForChecks = entries;
        stripMenu = MenuFrame.Show(at, entries, closed: () => {
            stripMenuOpen = false;
            if (gone) return;
            if (IsFullScreen) { floatSleep.Stop(); floatSleep.Start(); }
            // The keys are the large view's again. Not when the person has gone to another window meanwhile (the click on
            // it is what closed the menu): the large view must not come in front of that window.
            Dispatcher.UIThread.Post(() => {
                if (gone || leaving || IsActive || ToolWindowsOpenForKeys()) return;
                nint front = WindowTools.Foreground(), mine = TryGetPlatformHandle()?.Handle ?? 0;
                if (front != 0 && mine != 0 && WindowTools.RootOwner(front) != mine) return;
                Activate();
            }, DispatcherPriority.Background);
        });
    }

    // As from the bar's button, in this same window. A part that is marked in this file comes along when the
    // thumbnail's scene is in it or near it (as it does from the album).
    void MovingFromCover(string path, CoverRecord cover) {
        if (gone || leaving) return;
        var begin = FolderWindow.MovingFrom(path, cover);
        if (Status is { Item: { } on, PartStartMs: { } start, PartEndMs: { } end } && end > start && PathText.Same(on.Path, path)) begin = begin with { Part = new Part(start, end) };
        BeginMoving(begin);
    }

    // (A window of the large view's own that was opened from the menu, as the one that asks how long a thumbnail moves, keeps the keys.)
    bool ToolWindowsOpenForKeys() => OwnedWindows.Any(w => w.IsActive);

    // The thumbnail whose own picture is on goes away (deleted or hidden): the next one's picture comes on, the one before it
    // when it was the last, and with none left the original, at its scene. With the original on, nothing changes.
    void LeaveCover(CoverRecord cover) {
        if (engine == null || Status is not { CoverView: true, MadeView: null } || markedCover != cover.Id) return;
        var covers = CoversOf(stripFor);
        int at = -1;
        for (int i = 0; i < covers.Count; i++) if (covers[i].Id == cover.Id) at = i;
        var next = at >= 0 && at + 1 < covers.Count ? covers[at + 1] : at > 0 ? covers[at - 1] : null;
        if (next != null) { markedCover = next.Id; ShowCoverPicture(next); }
        else { markedCover = 0; coverAsked++; engine.ShowOriginal(cover.SceneMs); }
    }

    // What was done, with [Undo], for three seconds under the thumbnails (beside the video, not over it).
    void OfferOnStrip(string words, Action undo) {
        var where = IsFullScreen ? floating : strip;
        if (where == null || gone) { engine?.Say(words); return; }
        if (IsFullScreen) { floatAwake = true; floatSleep.Stop(); floatSleep.Start(); }
        where.Offer(words, CoverTexts.Undo.Now, () => { if (!gone) undo(); }, 3);
        ShowStrip();
    }

    internal IReadOnlyList<MenuEntry>? LastStripMenuForChecks { get; private set; }

    internal Covers.CoverPane PaneForChecks => pane;
    internal void ChangeForChecks() => ChangeMarkedCover();
    internal void ToggleCoverForChecks() => ToggleCoverView();
    internal CoverStrip StripForChecks => strip;
    internal CoverOutcome? LastCoverForChecks { get; private set; }

    // ----- the player -----

    void StartPlayer(VideoHost host) {
        if (engine != null || gone || AppState.Paths is not { } paths) return;
        var settings = AppState.Settings;
        subtitleScaleTold = settings.Get(AppSettings.SubtitleScale);
        var made = new ViewerEngine(new ViewerHost {
            Video = host,
            // The newest snapshot, read from memory by the worker; a snapshot never changes.
            Settings = () => AppState.Settings,
            FindSubtitle = FindSubtitle,
            FindSubtitleOnDisk = catalog.FindSubtitleOnDisk,
            SubtitleOpened = catalog.LinkSubtitle,
            SceneOf = path => CoversOf(path).FirstOrDefault(c => c.SceneMs.HasValue)?.SceneMs,
            LookOf = LookOf,
            OnDisk = (path, work) => catalog.Disk.Run(path, WorkRank.OnScreen, work),
            WakeDrive = catalog.WakeDrive,
            DriveReadLately = path => catalog.Disk.AwakeLately(path),
            PreloadNextVideo = catalog.PreloadVideoHead,
            ScenesOf = path => CoversOf(path).Where(c => c.SceneMs.HasValue).Select(c => (double)c.SceneMs!.Value).ToList(),
            Behind = (path, work) => catalog.Disk.Run(path, WorkRank.Behind, work),
            StillOf = StillOf,
            CoverToOpen = InitialCoverOf,
            // (A large view opened before the fonts were got ready has its own player put them there first: the subtitles and
            // the bar are in the program's font from the very first video. The old app's fonts were always beside it.)
            FontsFolder = ViewerSetup.FontsReady || !LateFontsForChecks ? ViewerSetup.FontsFolder(paths) : "",
            MakeReady = ViewerSetup.FontsReady || LateFontsForChecks ? null : () => ViewerSetup.PutPlayerFonts(paths),
            WorkFolder = paths.WorkDir,
            NewFilesFolder = ViewerSetup.NewFilesFolder,
            NewFilePlaces = ViewerSetup.NewFilePlaces,
            CutStartOf = catalog.CutStartOf,
            ShaderCacheFolder = ViewerSetup.ShaderCacheFolder(paths),
            // A copy to play a 4K video from, made behind for one that stuttered here.
            CopyOf = catalog.Copies.Of,
            CopyFile = catalog.Copies.FileOf,
            CopyUsed = catalog.CopyUsed,
            Struggled = video => Dispatcher.UIThread.Post(() => QueueCopy(video)),
            AudioSyncOf = catalog.AudioSync.Get,
            SaveAudioSync = catalog.AudioSync.Set,
        });
        engine = made;
        made.SubtitleWorkClicked += () => Dispatcher.UIThread.Post(() => {
            if (gone || subtitleRecord == null) return;
            Windows.AiQueueWindow.Open(catalog, subtitleRecord.Id);
            if (!subtitleRecord.Active) ClearSubtitleWork();
        });
        if (IsActive) made.Clicked();
        if (WindowState == WindowState.Minimized) made.Hidden(true);
        made.StatusChanged += statusSignal.Raise;
        made.CoverAsked += shot => MakeCover(shot, made);
        // (The large view says it in its corner; a folder window, when one is open, says it with a button that shows the file.)
        made.FileSaved += (file, elsewhere) => Dispatcher.UIThread.Post(() => SavedNotice.Tell(file, elsewhere));
        // The saved scene stays tied to the file it was saved from (written behind).
        made.SceneSaved += (file, source, sceneMs) => _ = catalog.NoteMade(file, source, MadeHow.SceneKey, sceneMs);
        made.GifAsked += shot => {
            var how = Catalog.MovingFromSettings() with { Speed = shot.Speed, Sound = FileKinds.IsVideo(shot.Path) };
            catalog.SaveMoving(new AlbumPlayer.Media.MovingRequest {
            Source = shot.Path, Part = shot.Part, Width = shot.Width, Height = shot.Height, Crop = shot.Crop, Turn = shot.Turn, Adjust = shot.Adjust, Spots = shot.Spots, Options = how,
            }, told: share => made.GifProgress(shot, share), how: MadeHow.MovingKey, why: words => made.MakingWaits(true, words)).ContinueWith(task => {
                var (file, problem, over) = task.IsCompletedSuccessfully ? task.Result : (null, "", 0);
                string? tooBig = file != null && over > 0 ? Making.MovingPane.OverWords(how, over) : null;
                // (With the large view closed or put away meanwhile, a folder window says it, with a button that shows the file.)
                Dispatcher.UIThread.Post(() => {
                    if (!GifEnded(file, tooBig, shot, Making.MovingPane.WasStopped(file, problem)) && Making.MovingPane.EndNotice(file, problem, over, how) is { } notice) FolderWindows.Front?.Notices.Show(notice);
                });
            }, TaskScheduler.Default);
        };
        made.CropSaved += (path, box) => catalog.SaveLocalCrop(path, box);
        made.CutAsked += shot => StartCut(shot, AppSettings.CutHowOf(AppState.Settings.Get(AppSettings.CutWay)), made);
        made.EditAsked += shot => StartEdit(shot, AppSettings.CutHowOf(AppState.Settings.Get(AppSettings.CutWay)), made);
        made.DiscardAsked += shot => StartDiscard(shot, AppSettings.CutHowOf(AppState.Settings.Get(AppSettings.CutWay)), made);
        made.PhotoCutAsked += shot => StartPhotoCut(shot, made);
        made.PhotoNewFileAsked += shot => StartPhotoNewFile(shot, made);
        made.UndoCutAsked += path => StartUndoCut(path, made);
        made.Asked +=request => Dispatcher.UIThread.Post(() => OnAsked(request));
        made.SubtitleSizeChosen += percent => Dispatcher.UIThread.Post(() => AppState.Change(AppSettings.SubtitleScale, percent));
        made.SetSound(settings.UiNumber("volume", 100, 0, 100), StartMutedForChecks, settings.UiFlag("clearVoice"), settings.UiNumber("clearVoiceLevel", 50, 1, 100));
        // The speaker of the monitor the window is on, picked before anything plays: the first moment of sound does not come
        // from another one (the old app's PlayMpv).
        if (Monitors.Of(TryGetPlatformHandle()?.Handle ?? 0) is { } monitor && SpeakerChoices.DeviceFor(settings, monitor.Key) is { Length: > 0 } chosen) {
            monitorKey = monitor.Key;
            speakerInUse = chosen;
            made.StartSpeaker(chosen, settings.UiNumber(SpeakerChoices.VolumeKey(chosen), settings.UiNumber("volume", 100, 0, 100), 0, 100));
        }
        if (onlyFor is { } only) made.CoverWanted(only.Start(alone: true));
        made.Start();
        Tell();
        if (InitialSlideSeconds > 0) made.OpenOther(items, photoSeconds: InitialSlideSeconds, startIndex: first);
        else made.Open(items, Math.Max(0, firstPath.Length > 0 ? items.ToList().FindIndex(i => PathText.Same(i.Path, firstPath)) : first));
        moving?.AttachLivePlayer(made);
        // (And once more when the window has settled: it may have come up on another monitor.)
        DispatcherTimer.RunOnce(UseMonitorSpeaker, TimeSpan.FromMilliseconds(600));
    }

    /// <summary>A moving picture of this view's video is being made behind: said in a line of the view. False when it can't be.</summary>
    internal bool GifBegun(string? note = null) { if (gone || !IsVisible || engine is not { } player) return false; player.GifBegun(note); return true; }
    /// <summary>It is made (null: it could not be). False: the view is gone or put away, so someone else says it.</summary>
    /// <param name="stopped">The person stopped it in the list of work: the line that says how far it is goes, and nothing
    /// is said (not "could not be made").</param>
    internal bool GifEnded(string? file, string? also, object id, bool stopped = false) {
        if (gone || engine is not { } player) return false;
        bool says = IsVisible && WindowState != WindowState.Minimized, here = says && !stopped && moving == null;
        player.GifResult(file, also, id, here);
        // (Another one is being put together here meanwhile: the corner of the video is out of sight.)
        if (says && !stopped && !here) Corner(file == null ? ViewerTexts.CouldNotSaveGif.Now : also ?? ViewerTexts.Saved.Format(PathText.NameOf(file)));
        return says;
    }
    // The part cut into a new video file, behind. The view that asked for it counts it in its bar and says in its corner
    // how it went (nothing covers the video); put away or closed meanwhile, a folder window says it, with its buttons.
    void StartCut(CutShot shot, CutHow how, ViewerEngine? counted) {
        bool replaceRequested = ReplaceAtOnce;
        catalog.CutPart(shot.Path, shot.Part, how, share => { if (!gone) counted?.CutProgress(share); }, words => { if (!gone) counted?.MakingWaits(false, words); }, burn: shot.Burn).ContinueWith(task => {
            var outcome = task.IsCompletedSuccessfully ? task.Result : CutOutcome.Not(CutTrouble.Failed);
            Dispatcher.UIThread.Post(() => CutEnded(shot, outcome, counted, replaceRequested));
        }, TaskScheduler.Default);
    }

    void CutEnded(CutShot shot, CutOutcome outcome, ViewerEngine? counted, bool replaceRequested) {
        bool ours = counted != null && !gone && engine == counted, here = ours && IsVisible && WindowState != WindowState.Minimized;
        // (Nothing made: the scissors may send the same part again.)
        bool made = outcome.Trouble == CutTrouble.None && outcome.File != null;
        void Say(string words, string action = "", Action? run = null) {
            if (ours) counted!.CutEnded(here ? words : "", here ? action : "", here ? run : null, made);
        }
        Notice? card = null;
        switch (outcome.Trouble) {
            case CutTrouble.None when outcome.File is { } file: {
                string pulled = shot.Part.StartMs - outcome.StartMs >= 50
                    ? CutTexts.PulledBack.Format(((shot.Part.StartMs - outcome.StartMs) / 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)) : "";
                string words = (outcome.Elsewhere ? CutTexts.MadeElsewhere : CutTexts.Made).Format(PathText.NameOf(file), TimeText.Stamp(outcome.StartMs), TimeText.Stamp(outcome.EndMs))
                    + pulled + (outcome.SubtitlesLeft ? CutTexts.SubtitlesLeft.Now : "") + (outcome.FellBack ? CutTexts.FellBack.Now : "") + (outcome.BurnLeft ? CutTexts.BurnLeft.Now : "");
                var change = new OriginalChange(Trim: outcome.Trim, Seen: shot.Seen);
                // (one button on the notice; by the setting, at once.)
                if (replaceRequested && !outcome.BurnLeft) { Say(words); StartReplace(shot.Path, file, change, counted); break; }
                Say(words, ReplaceTexts.ToBin.Now, () => Dispatcher.UIThread.Post(() => StartReplace(shot.Path, file, change, ours ? counted : null)));
                if (!here) card = new Notice(words, PathText.Parent(file), outcome.Elsewhere ? NoticeKind.Warning : NoticeKind.Done) {
                    Seconds = 10, Actions = [new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file)),
                        new NoticeAction(ReplaceTexts.ToBin.Now, () => StartReplace(shot.Path, file, change, null))],
                };
                break;
            }
            case CutTrouble.Stopped: Say(""); break;
            case CutTrouble.CantCopy:
                // Why, and one button that makes it again exactly (the corner's underlined words in the view).
                Say(CutTexts.CantCopy.Now, CutTexts.DoExact.Now, () => Dispatcher.UIThread.Post(() => CutAgain(shot)));
                if (!here) card = new Notice(CutTexts.CantCopy.Now, null, NoticeKind.Warning) { Seconds = 6, Actions = [new NoticeAction(CutTexts.DoExact.Now, () => CutAgain(shot))] };
                break;
            default: {
                // A failure has [Report it] at its end, in the corner as on a card.
                string why = Catalog.WordsFor(outcome);
                Say(why, ReportTexts.Tell.Now, () => Dispatcher.UIThread.Post(() => ProblemBox.Open(this, ProblemCase.Failed(CutTexts.Failed))));
                if (!here) card = new Notice(CutTexts.Failed.Now, why == CutTexts.Failed.Now ? null : why, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(CutTexts.Failed) };
                break;
            }
        }
        if (card != null) FolderWindows.Front?.Notices.Show(card);
    }

    void CutAgain(CutShot shot) {
        var counted = !gone && engine is { } player ? player : null;
        counted?.CutBegun();
        StartCut(shot, CutHow.Exact, counted);
    }

    // A new video without the parts taken out, or with only the box kept, behind; said as a part cut is: in the corner of
    // the view that asked, or by a folder window when the view was put away or closed meanwhile.
    void StartEdit(EditShot shot, CutHow how, ViewerEngine? counted) {
        if (shot.Replace == true && shot.Edit.Boxed) {
            catalog.CropOriginal(shot.Path, shot.Edit, share => { if (!gone) counted?.CutProgress(share); },
                words => { if (!gone) counted?.MakingWaits(false, words); }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
                    var result = task.IsCompletedSuccessfully ? task.Result : new DiscardOutcome(CutOutcome.Not(CutTrouble.Failed), false);
                    if (!result.Replaced || result.Made.File is not { } file) {
                        EditEnded(shot with { Replace = false }, result.Made, counted);
                        if (result.Why != null) FolderWindows.Front?.Notices.Show(new Notice(result.Why, null, NoticeKind.Warning));
                        return;
                    }
                    counted?.CutEnded("");
                    PhotoCutEnded(file, true, PhotoCutTexts.Button.Now + " · " + WorkTexts.CanUndo.Now, counted, undo: true);
                }), TaskScheduler.Default);
            return;
        }
        if (shot.Edit.OneByOne) { StartSplit(shot, how, counted); return; }
        bool replaceRequested = shot.Replace ?? ReplaceAtOnce;
        catalog.EditVideo(shot.Path, shot.Edit, how, share => { if (!gone) counted?.CutProgress(share); }, words => { if (!gone) counted?.MakingWaits(false, words); }).ContinueWith(task => {
            var outcome = task.IsCompletedSuccessfully ? task.Result : CutOutcome.Not(CutTrouble.Failed);
            Dispatcher.UIThread.Post(() => EditEnded(shot, outcome, counted, replaceRequested));
        }, TaskScheduler.Default);
    }

    // [Save one by one]: each picked part a part cut of its own (each waits its turn in the line of makings, as cut parts do), named after
    // the original with its number; one line when all of them have ended. The original is never touched.
    void StartSplit(EditShot shot, CutHow how, ViewerEngine? counted) {
        var parts = shot.Edit.Kept;
        var shares = new double[parts.Count];
        var jobs = new List<Task<CutOutcome>>(parts.Count);
        for (int i = 0; i < parts.Count; i++) {
            int at = i;
            jobs.Add(catalog.CutPart(shot.Path, parts[i], how, share => { shares[at] = share; if (!gone) counted?.CutProgress(shares.Average()); },
                words => { if (!gone) counted?.MakingWaits(false, words); }, ending: EditTexts.SplitSuffix.Now + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), burn: shot.Edit.Burn));
        }
        Task.WhenAll(jobs).ContinueWith(_ => {
            var outcomes = jobs.Select(j => j.IsCompletedSuccessfully ? j.Result : CutOutcome.Not(CutTrouble.Failed)).ToList();
            Dispatcher.UIThread.Post(() => SplitEnded(outcomes, counted));
        }, TaskScheduler.Default);
    }

    void SplitEnded(IReadOnlyList<CutOutcome> outcomes, ViewerEngine? counted) {
        bool ours = counted != null && !gone && engine == counted, here = ours && IsVisible && WindowState != WindowState.Minimized;
        var made = outcomes.Where(o => o.Trouble == CutTrouble.None && o.File != null).ToList();
        int left = outcomes.Count(o => o.Trouble is not (CutTrouble.None or CutTrouble.Stopped)) + outcomes.Count(o => o.Trouble == CutTrouble.None && o.File == null);
        string words;
        if (made.Count == 0) words = left == 0 ? "" : EditTexts.SplitFailed.Now + " · " + Catalog.WordsFor(outcomes.First(o => o.Trouble is not (CutTrouble.None or CutTrouble.Stopped)));
        else {
            string folder = PathText.Parent(made[0].File!) is { } parent ? PathText.NameOf(parent) : "";
            words = EditTexts.SplitMade.Format(made.Count, folder) + (left > 0 ? EditTexts.SplitSomeLeft.Format(left) : "")
                + (made.Any(o => o.Elsewhere) ? EditTexts.Elsewhere.Now : "") + (made.Any(o => o.SubtitlesLeft) ? CutTexts.SubtitlesLeft.Now : "")
                + (made.Any(o => o.FellBack) ? CutTexts.FellBack.Now : "") + (made.Any(o => o.BurnLeft) ? CutTexts.BurnLeft.Now : "");
        }
        if (ours) counted!.CutEnded(here ? words : "", made: made.Count > 0);
        if (!here && words.Length > 0) {
            string? first = made.Count > 0 ? made[0].File : null;
            FolderWindows.Front?.Notices.Show(new Notice(words, first == null ? null : PathText.Parent(first), made.Count > 0 && left == 0 ? NoticeKind.Done : NoticeKind.Warning) {
                Seconds = 10, Actions = first == null ? [] : [new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(first))],
            });
        }
    }

    void EditEnded(EditShot shot, CutOutcome outcome, ViewerEngine? counted, bool replaceRequested = false) {
        bool ours = counted != null && !gone && engine == counted, here = ours && IsVisible && WindowState != WindowState.Minimized;
        void Say(string words, string action = "", Action? run = null) {
            if (ours) counted!.CutEnded(here ? words : "", here ? action : "", here ? run : null);
        }
        Notice? card = null;
        switch (outcome.Trouble) {
            case CutTrouble.None when outcome.File is { } file: {
                string words = Catalog.EditMadeWords(outcome, shot.Edit.Boxed, file, shot.Edit.Kept.Count);
                var change = new OriginalChange(Trim: outcome.Trim, Box: shot.Edit.Crop, BoxTurn: shot.Edit.Turn, Seen: shot.Edit.Seen);
                if (shot.Replace == false || outcome.BurnLeft) {
                    Say(words);
                    if (!here) card = new Notice(words, PathText.Parent(file), NoticeKind.Done);
                    break;
                }
                if (replaceRequested) { Say(words); StartReplace(shot.Path, file, change, counted); break; }
                Say(words, ReplaceTexts.ToBin.Now, () => Dispatcher.UIThread.Post(() => StartReplace(shot.Path, file, change, ours ? counted : null)));
                if (!here) card = new Notice(words, PathText.Parent(file), outcome.Elsewhere ? NoticeKind.Warning : NoticeKind.Done) {
                    Seconds = 10, Actions = [new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file)),
                        new NoticeAction(ReplaceTexts.ToBin.Now, () => StartReplace(shot.Path, file, change, null))],
                };
                break;
            }
            case CutTrouble.Stopped: Say(""); break;
            case CutTrouble.CantCopy:
                // Why, and one button that makes it again exactly.
                Say(CutTexts.CantCopy.Now, EditTexts.DoExact.Now, () => Dispatcher.UIThread.Post(() => EditAgain(shot)));
                if (!here) card = new Notice(CutTexts.CantCopy.Now, null, NoticeKind.Warning) { Seconds = 6, Actions = [new NoticeAction(EditTexts.DoExact.Now, () => EditAgain(shot))] };
                break;
            case CutTrouble.TooShortForCopy:
                Say(EditTexts.TooShortForCopy.Now, EditTexts.ProceedExact.Now, () => Dispatcher.UIThread.Post(() => EditAgain(shot)));
                if (!here) card = new Notice(EditTexts.TooShortForCopy.Now, null, NoticeKind.Warning) { Seconds = 10, Actions = [new NoticeAction(EditTexts.ProceedExact.Now, () => EditAgain(shot))] };
                break;
            default: {
                string why = Catalog.EditWordsFor(outcome);
                Say(why, ReportTexts.Tell.Now, () => Dispatcher.UIThread.Post(() => ProblemBox.Open(this, ProblemCase.Failed(EditTexts.Failed))));
                if (!here) card = new Notice(EditTexts.Failed.Now, why == EditTexts.Failed.Now ? null : why, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(EditTexts.Failed) };
                break;
            }
        }
        if (card != null) FolderWindows.Front?.Notices.Show(card);
    }

    void EditAgain(EditShot shot) {
        var counted = !gone && engine is { } player ? player : null;
        counted?.EditBegun(shot.Edit.Boxed, shot.Edit.Kept.Count);
        StartEdit(shot, CutHow.Exact, counted);
    }

    // The original of a photo cut to its box, in place, behind. The view says in its corner how it went, with [Undo] at
    // the end; put away or closed meanwhile, a folder window says it, with the same button.
    void StartPhotoCut(PhotoCutShot shot, ViewerEngine? asking) {
        catalog.CutOriginal(shot.Path, shot.Box, shot.Seen).ContinueWith(task => {
            var outcome = task.IsCompletedSuccessfully ? task.Result : new PhotoCutOutcome(PhotoCutTexts.Failed.Now);
            string words = outcome.Why ?? PhotoCutTexts.Done.Now + (outcome.Widened > 0 ? PhotoCutTexts.Widened.Format(outcome.Widened) : "");
            Dispatcher.UIThread.Post(() => PhotoCutEnded(shot.Path, outcome.Done, words, asking, undo: outcome.Done));
        }, TaskScheduler.Default);
    }

    // Only a photo's box as a new file, behind: the corner says how it went, with [Original to Recycle Bin] at its end;
    // put away or closed meanwhile, a folder window says it, with the same button. By the setting the original goes at
    // once.
    void StartPhotoNewFile(PhotoCutShot shot, ViewerEngine? asking) {
        catalog.CutPhotoToNewFile(shot.Path, shot.Box, shot.Seen).ContinueWith(task => {
            var (file, crop, why, widened) = task.IsCompletedSuccessfully ? task.Result : (null, null, PhotoCutTexts.NewFileFailed.Now, 0);
            Dispatcher.UIThread.Post(() => PhotoNewFileEnded(shot, file, crop, why, widened, asking));
        }, TaskScheduler.Default);
    }

    void PhotoNewFileEnded(PhotoCutShot shot, string? file, PhotoCrop? crop, string? why, int widened, ViewerEngine? asking) {
        bool ours = asking != null && !gone && engine == asking, here = ours && IsVisible && WindowState != WindowState.Minimized;
        if (file == null || crop == null) {
            // (The cut's own failure says the photo is as it was: here it is the original that is.)
            string words = why == null || why == PhotoCutTexts.Failed.Now ? PhotoCutTexts.NewFileFailed.Now : why;
            bool broke = words == PhotoCutTexts.NewFileFailed.Now || Array.Exists(PhotoCutFaults, fault => words.StartsWith(fault.Now, StringComparison.Ordinal));
            var report = ProblemCase.Failed(PhotoCutTexts.NewFileFailed);
            if (ours) asking!.PhotoNewFileEnded(here ? words : "", here && broke ? ReportTexts.Tell.Now : "", here && broke ? () => Dispatcher.UIThread.Post(() => ProblemBox.Open(this, report)) : null);
            if (!here) FolderWindows.Front?.Notices.Show(new Notice(words, null, NoticeKind.Warning) { Seconds = 6, Report = broke ? report : null });
            return;
        }
        string made = PhotoCutTexts.NewFileMade.Format(PathText.NameOf(file)) + (widened > 0 ? PhotoCutTexts.Widened.Format(widened) : "");
        if (ours) asking!.PhotoNewFileEnded(here ? made : "");
        if (!here) FolderWindows.Front?.Notices.Show(new Notice(made, PathText.Parent(file), NoticeKind.Done));
    }

    void StartUndoCut(string path, ViewerEngine? asking) {
        // (The last new file that took its original's place, or the last photo cut in place.)
        if (catalog.CanUndoSwap(path)) {
            catalog.UndoSwap(path).ContinueWith(task => {
                var (done, words, back) = task.IsCompletedSuccessfully ? task.Result : (false, ReplaceTexts.Failed.Now, null);
                Dispatcher.UIThread.Post(() => PhotoCutEnded(back ?? path, done, words, asking, undo: false));
            }, TaskScheduler.Default);
            return;
        }
        catalog.UndoCut(path).ContinueWith(task => {
            var (done, words) = task.IsCompletedSuccessfully ? task.Result : (false, PhotoCutTexts.Failed.Now);
            Dispatcher.UIThread.Post(() => PhotoCutEnded(path, done, words, asking, undo: false));
        }, TaskScheduler.Default);
    }

    void PhotoCutEnded(string path, bool done, string words, ViewerEngine? asking, bool undo) {
        undo &= done && (catalog.CanUndoSwap(path) || catalog.CanUndoCut(path));
        bool ours = asking != null && !gone && engine == asking, here = ours && IsVisible && WindowState != WindowState.Minimized;
        // A failure that is not a limit has [Report it] at its end; in the view, [Undo] at the end of its corner line asks it
        // the way Ctrl+Z does.
        LocalText? broke = done ? null : Array.Find(PhotoCutFaults, fault => words.StartsWith(fault.Now, StringComparison.Ordinal));
        if (ours) asking!.PhotoCutEnded(path, done, here && broke == null ? words : "", undo);
        if (ours && here && broke != null) asking!.Offer(words, ReportTexts.Tell.Now, () => Dispatcher.UIThread.Post(() => ProblemBox.Open(this, ProblemCase.Failed(broke))));
        if (!here && words.Length > 0)
            FolderWindows.Front?.Notices.Show(new Notice(words, null, done ? NoticeKind.Done : NoticeKind.Warning) {
                Seconds = 6, Actions = undo ? [new NoticeAction(PhotoCutTexts.Undo.Now, () => StartUndoCut(path, null))] : [],
                Report = broke != null ? ProblemCase.Failed(broke) : null,
            });
    }

    // What a cut of an original says when it went wrong where it should not have (the rest are its limits: a kind it can't cut,
    // a moving picture, something else busy with it, the photo changed meanwhile).
    static readonly LocalText[] PhotoCutFaults = [PhotoCutTexts.Failed, PhotoCutTexts.BadCut, PhotoCutTexts.NoJpegTool, PhotoCutTexts.Unreadable, ReplaceTexts.Failed, ReplaceTexts.UndoHalf];

    // ----- a new file in its original's place -----

    // ‘새 파일로 남긴 뒤 원본은?’ is [휴지통으로 보내고 새 파일로 바꾸기]: no button, it is done at once.
    static bool ReplaceAtOnce => AppState.Settings.Get(AppSettings.NewFileOriginal) == AppSettings.OriginalToBin;

    // [Throw this part away], behind: said as a new video is, in the corner of the view that asked, with [Undo] when it took the original's
    // place; put away or closed meanwhile, a folder window says it, with the same button.
    void StartDiscard(CutShot shot, CutHow how, ViewerEngine? counted) {
        catalog.DiscardPart(shot.Path, shot.Part, how, share => { if (!gone) counted?.CutProgress(share); }, words => { if (!gone) counted?.MakingWaits(false, words); }, shot.Burn, shot.Seen).ContinueWith(task => {
            var outcome = task.IsCompletedSuccessfully ? task.Result : new DiscardOutcome(CutOutcome.Not(CutTrouble.Failed), false);
            Dispatcher.UIThread.Post(() => DiscardEnded(shot, outcome, counted));
        }, TaskScheduler.Default);
    }

    void DiscardEnded(CutShot shot, DiscardOutcome outcome, ViewerEngine? counted) {
        bool ours = counted != null && !gone && engine == counted, here = ours && IsVisible && WindowState != WindowState.Minimized;
        var made = outcome.Made;
        bool any = made.Trouble == CutTrouble.None && made.File != null;
        void Say(string words, string action = "", Action? run = null) {
            if (ours) counted!.CutEnded(here ? words : "", here ? action : "", here ? run : null, any);
        }
        Notice? card = null;
        switch (made.Trouble) {
            case CutTrouble.None when made.File is { } file: {
                string words = Catalog.DiscardWords(outcome, file);
                if (outcome.Replaced) {
                    // (The bar's line ends, then the corner says it with [Undo]; Ctrl+Z does the same.)
                    Say("");
                    bool canUndo = catalog.CanUndoSwap(file);
                    if (ours) counted!.PhotoCutEnded(file, true, here ? words : "", undo: canUndo);
                    if (!here) card = new Notice(words, PathText.Parent(file), NoticeKind.Done) {
                        Seconds = 10, Actions = canUndo ? [new NoticeAction(PhotoCutTexts.Undo.Now, () => StartUndoCut(file, null))] : [],
                    };
                    break;
                }
                Say(words);
                if (!here) card = new Notice(words, PathText.Parent(file), outcome.Why != null || made.Elsewhere ? NoticeKind.Warning : NoticeKind.Done) {
                    Seconds = 10, Actions = [new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file))],
                };
                break;
            }
            case CutTrouble.Stopped: Say(""); break;
            case CutTrouble.CantCopy:
                // Why, and one button that makes it again exactly.
                Say(CutTexts.CantCopy.Now, EditTexts.DoExact.Now, () => Dispatcher.UIThread.Post(() => DiscardAgain(shot)));
                if (!here) card = new Notice(CutTexts.CantCopy.Now, null, NoticeKind.Warning) { Seconds = 6, Actions = [new NoticeAction(EditTexts.DoExact.Now, () => DiscardAgain(shot))] };
                break;
            case CutTrouble.TooShortForCopy:
                Say(EditTexts.TooShortForCopy.Now, EditTexts.ProceedExact.Now, () => Dispatcher.UIThread.Post(() => DiscardAgain(shot)));
                if (!here) card = new Notice(EditTexts.TooShortForCopy.Now, null, NoticeKind.Warning) { Seconds = 10, Actions = [new NoticeAction(EditTexts.ProceedExact.Now, () => DiscardAgain(shot))] };
                break;
            default: {
                string why = Catalog.EditWordsFor(made);
                Say(why, ReportTexts.Tell.Now, () => Dispatcher.UIThread.Post(() => ProblemBox.Open(this, ProblemCase.Failed(EditTexts.Failed))));
                if (!here) card = new Notice(EditTexts.Failed.Now, why == EditTexts.Failed.Now ? null : why, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(EditTexts.Failed) };
                break;
            }
        }
        if (card != null) FolderWindows.Front?.Notices.Show(card);
    }

    void DiscardAgain(CutShot shot) {
        var counted = !gone && engine is { } player ? player : null;
        counted?.EditBegun(false);
        StartDiscard(shot, CutHow.Exact, counted);
    }

    // [Original to Recycle Bin] on the notice of a new file made from an original, behind: the corner says how it went,
    // with [Undo] (Ctrl+Z); put away or closed meanwhile, a folder window says it.
    void StartReplace(string original, string made, OriginalChange change, ViewerEngine? asking) {
        catalog.ReplaceOriginal(original, made, change).ContinueWith(task => {
            var outcome = task.IsCompletedSuccessfully ? task.Result : ReplaceOutcome.Not(ReplaceTexts.Failed.Now);
            string path = outcome.Done ? outcome.Kept ?? original : original;
            Dispatcher.UIThread.Post(() => PhotoCutEnded(path, outcome.Done, outcome.Words, asking, undo: outcome.Done));
        }, TaskScheduler.Default);
    }

    /// <summary>A moving picture was made from the part that is marked in this file: the mark goes.</summary>
    internal void DropPart(string path) => engine?.DropPart(path);
    /// <summary>How far it is (any thread).</summary>
    internal void GifProgress(object id, double share) => engine?.GifProgress(id, share);
    /// <summary>Why a moving picture begun from Make a GIF waits in the line of makings (said once in the corner).</summary>
    internal void MakingWaits(string why) { if (!gone) engine?.MakingWaits(true, why); }

    // The subtitle that goes with a video, from the folder list that is in memory (when it has none, the player asks the disk on
    // that drive's worker: FindSubtitleOnDisk).
    string? FindSubtitle(string path) {
        if (catalog.HasLinkedSubtitle(path)) return null;
        string? folder = PathText.Parent(path);
        if (folder == null) return null;
        string? name = catalog.Listings.Find(folder)?.SubtitleFor(PathText.NameOf(path));
        return name == null ? null : PathText.Join(folder, name);
    }

    void FoldersListed(IReadOnlyList<string> folders) { if (!gone) engine?.FolderListed(folders); }

    // ----- a subtitle file dropped on the window -----

    // The window, and the columns that float over the black in full screen (each a window of its own). Over the video the
    // drop reaches the window: the video area has no target of its own, and Windows hands it to the window around it.
    void AcceptSubtitleDrops(Control target) {
        DragDrop.SetAllowDrop(target, true);
        target.AddHandler(DragDrop.DragOverEvent, (_, e) => {
            if (DroppedSubtitle(e) == null) return;
            e.DragEffects = LookingEffect(e.DragEffects);
            e.Handled = true;
        });
        target.AddHandler(DragDrop.DropEvent, (_, e) => {
            if (DroppedSubtitle(e) is not { } file) return;
            e.DragEffects = LookingEffect(e.DragEffects);
            e.Handled = true;
            // (Opened once the drag has ended: Explorer waits for the drop to return.)
            Dispatcher.UIThread.Post(() => { if (!gone) engine?.OpenSubtitle(file); });
        });
    }

    // Only looked at, never moved: a copy where the one who drags allows it, else a link.
    static DragDropEffects LookingEffect(DragDropEffects allowed) =>
        (allowed & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : (allowed & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.None;

    // The first subtitle file of what is dragged in, while a video is on; null for anything else (that is left as it was).
    // (What is dragged is asked once a drag, not at every move of the mouse.)
    IDataTransfer? subtitleDrag;
    string? subtitleDragPath;
    string? DroppedSubtitle(DragEventArgs e) {
        if (gone || moving != null || engine?.Status is not { Motion: true }) return null;
        if (ReferenceEquals(subtitleDrag, e.DataTransfer)) return subtitleDragPath;
        subtitleDrag = e.DataTransfer;
        subtitleDragPath = null;
        try {
            if (!e.DataTransfer.Contains(DataFormat.File)) return null;
            foreach (var file in e.DataTransfer.TryGetFiles() ?? []) {
                if (file is IStorageFolder || file.TryGetLocalPath() is not { Length: > 0 } path) continue;
                if (FileKinds.SubtitleExtensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) return subtitleDragPath = path;
            }
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        return null;
    }

    void Tell() {
        if (engine == null || gone) return;
        bool active = IsActive || TreatAsActive || tools.Any(t => t.IsActive);
        engine.WindowChanged(active, IsFullScreen, Topmost, RenderScaling * UiScale.Current, lightColors == true);
    }

    // The subtitle size the player was told last (it is told when the setting is another one, not at every change of any setting).
    int subtitleScaleTold;

    void NumbersChanged() => engine?.SetNumbers(RuleNumbersNow.Current);

    void SettingsChanged() {
        if (gone) return;
        UseColors();
        int scale = AppState.Settings.Get(AppSettings.SubtitleScale);
        if (scale != subtitleScaleTold) { subtitleScaleTold = scale; engine?.SubtitleSize(scale); }
        engine?.DrawingChanged();
        engine?.EndsChanged();
    }

    void OnStatus() {
        if (gone || engine == null) return;
        var status = engine.Status;
        ReadSelection(status);
        catalog.Playing.Set(this, status.Motion && !status.Paused && !status.Failed, status.Item?.Path, status.FourK);
        catalog.Playing.SetOpen(this, status.Motion && !status.Failed);
        TellWatching();
        if (status.Item is { } there && there.Path != aheadFor) { aheadFor = ""; Interlocked.Increment(ref aheadNumber); }
        // The player went on to another file (nothing was left unsaved, or it was asked about).
        if (pane.IsOn && onlyFor == null && status.Cover == null && !PathText.Same(status.Item?.Path ?? "", pane.Request!.Path)) { pane.Off(); ShowStrip(); }
        if (subtitleWorkPath != SubtitleVideo) {
            subtitleWorkPath = SubtitleVideo;
            ClearSubtitleWork();
            if (catalog.IsMakingSubtitles(subtitleWorkPath)) FindSubtitleWork();
        }
        ShowTitle(status);
        if (catalog.Line.Watching?.Owner == this || IsActive) WatchSubtitles();
        StatusChanged?.Invoke(status);
        light.Show(status);
        NoteFile(status);
        if ((status.Item?.Path ?? "") != stripFor || status.CoverView != stripCoverView || (status.MadeView ?? "") != stripMadeView) {
            stripCoverView = status.CoverView;
            stripMadeView = status.MadeView ?? "";
            ShowStrip();
        }
        else if (floatAwake) PlaceFloat();
        // (Whether the column at the left has room is asked once the video area has its size.)
        if (status.Showing) PrepareMenu();
        if (status.Showing && !madeRoomKnown) AskRoom();
        if (status.Showing && !plainRoomKnown && plainCard != null) AskPlainRoom();
        ReadAhead(status);
        CheckViewerFirstTips(status);
    }

    bool wasPartOpen, wasPhotoCropOpen, wasStyleBarOpen;

    void CheckViewerFirstTips(ViewerStatus status) {
        bool partNow = status.VideoOn && status.PartStartMs.HasValue && moving == null && !pane.IsOn;
        bool photoCropNow = !status.Motion && status.AreaEditing && !status.DrawingThumbnail && !pane.IsOn;
        bool styleNow = status.StyleBarOpen && moving == null && !pane.IsOn;
        if (partNow && !wasPartOpen)
            Dispatcher.UIThread.Post(() => ShowViewerTip(FirstTipTexts.ViewerCutVideo, rightColumn: false), DispatcherPriority.Background);
        else if (photoCropNow && !wasPhotoCropOpen)
            Dispatcher.UIThread.Post(() => ShowViewerTip(FirstTipTexts.ViewerCutPhoto, rightColumn: false), DispatcherPriority.Background);
        else if (styleNow && !wasStyleBarOpen)
            Dispatcher.UIThread.Post(() => ShowViewerTip(FirstTipTexts.ViewerAdjust, rightColumn: false), DispatcherPriority.Background);
        wasPartOpen = partNow;
        wasPhotoCropOpen = photoCropNow;
        wasStyleBarOpen = styleNow;
    }

    internal void ShowViewerTip(FirstTip tip, bool rightColumn) {
        if (gone || leaving || !FirstTipWindow.ShouldShow(tip)) return;
        if (TryGetPlatformHandle()?.Handle is not { } handle || handle == 0) return;
        var win = WindowTools.WindowRect(handle);
        if (win.Width <= 0 || win.Height <= 0) return;
        int s = Math.Max(1, (int)Math.Round(RenderScaling));
        if (rightColumn) {
            int colW = Math.Min(win.Width / 3, 280 * s);
            var anchor = new PixelRect(win.Right - colW, win.Top + 44 * s, colW, Math.Max(40 * s, win.Height / 3));
            FirstTipWindow.TryShowAt(this, anchor, tip, FirstTipWindow.Side.Right);
        } else {
            int barH = 44 * s;
            int barW = Math.Min(win.Width, 340 * s);
            var anchor = new PixelRect(win.Right - barW, win.Bottom - barH, barW, barH);
            FirstTipWindow.TryShowAt(this, anchor, tip, FirstTipWindow.Side.Below);
        }
    }

    // The photos before and after the one that is on are read before they are asked for, a moment after it is up: the keys
    // held down go through a folder without it.
    string aheadFor = "";
    int aheadNumber;

    void ReadAhead(ViewerStatus status) {
        if (!status.Showing || status.CoverView || onlyFor != null || status.Item is not { } on || on.Path == aheadFor || catalog.Playing.Busy) return;
        aheadFor = on.Path;
        int number = ++aheadNumber;
        bool Wanted() => !gone && number == Volatile.Read(ref aheadNumber);
        DispatcherTimer.RunOnce(() => {
            var now = Status;
            if (!Wanted() || !now.Showing || now.Index >= items.Count || !PathText.Same(items[now.Index].Path, on.Path)) return;
            var beside = new List<string>();
            foreach (int at in (int[])[now.Index + 1, now.Index - 1])
                if (at >= 0 && at < items.Count && items[at] is { Kind: MediaKind.Photo } photo) beside.Add(photo.Path);
            catalog.ReadAhead(beside, on.Path, Wanted);
        }, TimeSpan.FromMilliseconds(150));
    }

    // The file came on screen, or it could not be opened: told once (see Catalog.NoteOpened).
    string noted = "";

    void NoteFile(ViewerStatus status) {
        if (status.Item is not { } item || status.CoverView || !status.Showing && !status.Failed) return;
        string what = (status.Failed ? "!" : "") + item.Path;
        if (what == noted) return;
        noted = what;
        var (file, caseExact) = EntryOf(item.Path);
        if (status.Failed) catalog.NoteNotOpened(item.Path, caseExact); else catalog.NoteOpened(item.Path, file, caseExact);
        // What was looked at: only an original looked at here, not one opened only to make something of it.
        if (status.Failed || item.OnePicture || onlyFor != null || onlyMoving) return;
        catalog.Watched.NoteViewed(item.Path, file?.Kind ?? item.Kind, file?.Size ?? item.Size, file?.ModifiedFt ?? 0);
        if (album is { } page) catalog.Watched.NoteResume(page.Place, page.Seed, item.Path, keepSeed: true);
    }

    void OnAsked(ViewerRequest request) {
        if (gone) return;
        switch (request.Ask) {
            case ViewerAsk.ShowControls: ShowControls(new PixelPoint(request.X, request.Y)); break;
            case ViewerAsk.ShowAudioSync: ToggleAudioSyncPanel(); break;
            case ViewerAsk.PartTimes:
                if (timesWindow != null) timesWindow.Close();
                timesWindow = new SelectionWindow(this);
                timesWindow.Closed += (_, _) => timesWindow = null;
                timesWindow.ShowAt(new PixelPoint(request.X, request.Y), ToolWindow.Anchor.Above);
                break;
            case ViewerAsk.AreaSize: ShowBoxSize(new PixelPoint(request.X, request.Y)); break;
            case ViewerAsk.PickedParts: ShowPickedParts(new PixelPoint(request.X, request.Y)); break;
            case ViewerAsk.LagFix: ShowLagFix(new PixelPoint(request.X, request.Y)); break;
            case ViewerAsk.Close: Close(); break;
            case ViewerAsk.OpenAlbum: OpenAlbum(); break;
            case ViewerAsk.OpenQueue: QueueWindow.Show(catalog, this, true); break;
            case ViewerAsk.CoverWindow: OpenCover(); break;
            case ViewerAsk.CoverUnreadable: CoverUnreadable(); break;
            case ViewerAsk.SourceScene: GoToSource(); break;
            case ViewerAsk.LightFormula: if (moving == null) light.On(); break;
            case ViewerAsk.SaveCover: pane.Save(asNew: false); break;
            case ViewerAsk.CancelCover: CancelCover(); break;
            case ViewerAsk.ConfirmCover: AskAboutCover((leave, saved) => {
                engine?.AnswerCover(leave, saved);
                if (leave) { pane.Off(); ShowStrip(); }
            }); break;
            case ViewerAsk.ToggleFullScreen: ToggleFullScreen(); break;
            case ViewerAsk.LeaveFullScreen: if (IsFullScreen) ToggleFullScreen(); break;
            case ViewerAsk.Minimize: WindowState = WindowState.Minimized; break;
            case ViewerAsk.MinimizeFolderWindows: Run("folderDown"); break;
            case ViewerAsk.ToggleOnTop: SwitchOnTop(); break;
            case ViewerAsk.ConfirmSubtitle: AskAboutSubtitle(choice => engine?.AnswerLeave(choice)); break;
            case ViewerAsk.Recycle: _ = RecycleCurrent(); break;
            case ViewerAsk.Ended:
                ended = true;
                Close();
                break;
            // (the file came to its end. While a thumbnail or a moving picture is made here it goes round, as it always did.)
            case ViewerAsk.EndNext or ViewerAsk.EndClose:
                if (pane.IsOn || moving != null || onlyFor != null || onlyMoving) engine?.PlayAgain();
                // (With subtitle changes not saved it stays on its last scene: nothing is asked about by itself.)
                else if (request.Ask == ViewerAsk.EndClose) { if (!Status.SubtitleDirty) Close(); }
                else engine?.NextAfterEnd();
                break;
        }
    }

    /// <summary>Says a line in the corner of the video.</summary>
    public void Say(string text) => Corner(text);

    // The folder this file is in, as a folder window: one already up comes forward, else a new one opens.
    void OpenAlbum() {
        string? folder = Status.Item is { } item ? PathText.Parent(item.Path) : null;
        if (folder == null) return;
        if (IsFullScreen) ToggleFullScreen();
        var place = Place.Folder(folder);
        var window = FolderWindows.Open_.FirstOrDefault(w => w.View.Place.IsFolder && PathText.Same(w.View.Place.Path, folder)) ?? FolderWindows.Open_.LastOrDefault();
        if (window == null) { FolderWindows.Open(place); return; }
        if (!(window.View.Place.IsFolder && PathText.Same(window.View.Place.Path, folder))) window.Go(place);
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    // File Explorer on this file's folder, with the file chosen (the old app's [Open file location]).
    async void ShowInExplorer() {
        try {
            if (Status.Item is not { } item) return;
            if (await catalog.KindOf(item.Path) != FolderReader.PathKind.File) engine?.Say(FolderTexts.OriginalGone.Now);
            else await Feedback.ShowFile(item.Path);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    void ShareCurrent() {
        string? path = Status.MadeView ?? Status.Item?.Path;
        if (path == null) return;
        var cover = Status.MadeView == null ? CoversOf(path).FirstOrDefault(c => c.Id == markedCover) ?? CoversOf(path).FirstOrDefault() : null;
        MenuFrame.Show(this, Covers.Sharing.Menu(this, catalog, [new Covers.ShareItem(path, FileKinds.Of(path), cover)],
            notice => { if (!gone) Notices.Show(notice); }, () => gone));
    }

    /// <summary>This window can take another file (it is not on its way out).</summary>
    internal bool CanTake => !gone && !leaving && !pane.IsOn && onlyFor == null && moving == null && !onlyMoving;

    /// <summary>Another file was opened in Windows: it shows here, in the window that is up already.</summary>
    internal void TakeOther(ViewerItem item) {
        GoTo(item, fromOutside: true);
    }

    // Another file, with its own folder as the list. Where something of the file that is on is not saved, the person is asked
    // first and may stay: then the list, the folder and what Delete sends away are as they were.
    void GoTo(ViewerItem item, bool fromOutside = false) {
        IReadOnlyList<ViewerItem> list = [item];
        void Take() {
            if (gone) return;
            if (fromOutside) StandAlone();
            items = list;
            firstPath = item.Path;
            if (PathText.Parent(item.Path) is { } folder) FollowFolder(folder);
        }
        // (Not started yet: the player opens what is wanted by then.)
        if (engine is not { } player) Take();
        else player.OpenOther(list, () => Dispatcher.UIThread.Post(Take));
    }

    // Opened from outside with one file: the rest of its folder joins the list once the folder has been read.
    string relistFolder = "";
    internal void FollowFolder(string folder) {
        bool first = relistFolder.Length == 0;
        relistFolder = folder;
        if (first) {
            catalog.ListingsChanged += ListingsCame;
            Closed += (_, _) => catalog.ListingsChanged -= ListingsCame;
        }
        catalog.Open(folder);
        ListingsCame([folder]);
    }

    void ListingsCame(IReadOnlyList<string> folders) {
        if (gone || recycling || relistFolder.Length == 0 || !folders.Any(f => PathText.Same(f, relistFolder))) return;
        var listing = catalog.Listings.Find(relistFolder);
        if (listing == null) return;
        var (sort, descending) = FolderWindow.ReadSort();
        var view = new ViewSession(listing.Files.Where(f => FileKinds.IsMedia(f.Kind)).Select((f, i) => new Tile { Folder = listing.Path, File = f, Family = i, CaseExact = listing.CaseSensitive }).ToList())
            .Apply(new ViewQuery { Sort = sort, Descending = descending });
        var list = view.Tiles.Select(t => new ViewerItem(t.Path, t.Name, t.File.Kind, t.File.Size) { Seen = FileFacts.Of(t.File) }).ToList();
        if (list.Count == 0) return;
        items = list;
        engine?.Relist(list);
    }

    bool recycling;

    // Delete: the original on screen goes to the Windows Recycle Bin. The list loses it first and the view moves on
    // to the next file at once (the player lets go of the file); the work itself runs behind. If it can't be sent,
    // it comes back to its place in the list and the reason is said in the corner.
    async Task RecycleCurrent() {
        var player = engine;
        if (player == null || recycling || gone || onlyFor != null) return;
        if (pane.IsOn) { player.Say(FileTexts.CoverBeingMade.Now); return; }
        if (moving != null) { SayMovingOn(); return; }
        var status = player.Status;
        // With a file made from this one on in its place, that file is what Delete sends away; the original stays.
        if (status.OpenedFile is not { IsCompletedSuccessfully: true, Result: { } seen }) { player.Say(FileTexts.DifferentFile.Now); return; }
        if (status.MadeView is { } shownMade) { _ = RecycleMade(shownMade, seen); return; }
        if (status.Item is not { } item || catalog.Files == null) return;
        recycling = true;
        try {
            var before = items;
            int at = Math.Clamp(status.Index, 0, Math.Max(0, before.Count - 1));
            if (at >= before.Count || !PathText.Same(before[at].Path, item.Path)) at = before.ToList().FindIndex(i => PathText.Same(i.Path, item.Path));
            if (at < 0) return;
            var rest = before.Where((_, i) => i != at).ToList();
            if (rest.Count > 0) {
                items = rest;
                player.OpenPast(rest, Math.Min(at, rest.Count - 1));
            }
            AlbumPlayer.Files.RecycleReport? report = null;
            // (The player needs a moment to let go of the file it was showing.)
            for (int attempt = 0; attempt < 4; attempt++) {
                if (attempt > 0 || rest.Count > 0) await Task.Delay(attempt == 0 ? 150 : 400);
                report = await catalog.RecycleOriginals([item.Path], new Dictionary<string, FileFacts> { [item.Path] = seen });
                if (report == null || report.Recycled.Count > 0 || report.Held > 0 ||
                    report.Failed.Any(error => error.Contains(FileTexts.DifferentFile.Now, StringComparison.Ordinal))) break;
            }
            if (gone) return;
            if (report is { Recycled.Count: > 0 }) {
                // (Asked already whether the changed subtitle is saved or dropped: the closing does not ask again.)
                player.Recycled(() => Dispatcher.UIThread.Post(() => { if (rest.Count == 0 && !gone) Close(); }));
                if (rest.Count > 0) engine?.Say(WorkTexts.RecycledCorner.Now);
                return;
            }
            // Back to where it was.
            if (rest.Count > 0) {
                items = before;
                engine?.ComeBack(before, at);
            }
            string why = report == null ? WorkTexts.NotRecycled.Now : report.Held > 0 ? FileTexts.CoverBeingMade.Now
                : WorkTexts.NotRecycled.Now + (report.Failed.Count > 0 ? " · " + report.Failed[0] : "");
            engine?.Say(why, stays: false, seconds: 7);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
        finally { recycling = false; }
    }

    // ----- keys -----

    (string Path, ClipRange Part)[] MarkedRanges(string path) {
        var now = Status;
        return now.PartStartMs is { } start && now.PartEndMs is { } end && end > start &&
            PathText.Same(now.MadeView ?? now.Item?.Path ?? "", path) ? [(path, ClipRange.FromMs(start, end))] : [];
    }
    internal Windows.AiTaskChatWindow OpenTaskChat(string path) {
        var window = new Windows.AiTaskChatWindow(catalog, [path], this, MarkedRanges(path));
        window.Show();
        return window;
    }
    protected override void OnKeyDown(KeyEventArgs e) {
        // (A moving picture that is put together here has had the key first: see MovingPane.KeysFirst.)
        if (!e.Handled && (moving != null ? MovingKey(e) : e.Source is not TextBox && HandleKey(e))) e.Handled = true;
        if (!e.Handled) base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e) {
        KeyReleased(e.PhysicalKey);
        base.OnKeyUp(e);
    }

    /// <summary>
    /// A key pressed in this window or in one of its small windows (unless a number is being typed there). Keys go
    /// by where they sit on the keyboard, so they work while Korean is being typed. Esc, F1 and F11 keep their own
    /// jobs; every other key does what the command list says, with the person's changes.
    /// </summary>
    public bool HandleKey(KeyEventArgs e, string? except = null) {
        if (moving != null) return false;
        if (engine == null) {
            // (For a report: a key that came before the view was ready did nothing.)
            if (KeyCodes.From(e.PhysicalKey) is var early and not KeyCode.None) Report.Did(ReportTexts.KeyPressed.Format(KeyNames.Label(new KeyChord(early, KeyCodes.From(e.KeyModifiers)))) + " → " + ReportTexts.NotReady.Now);
            return false;
        }
        bool repeat = !down.Add(e.PhysicalKey);
        var code = KeyCodes.From(e.PhysicalKey);
        var mods = KeyCodes.From(e.KeyModifiers);
        if (code == KeyCode.None) return false;
        if (code == KeyCode.I && mods == KeyMods.Ctrl && Status.Item is { } active && AppState.Settings.ViewerKeys().CommandFor(code, mods) == null) {
            if (!repeat) OpenTaskChat(Status.MadeView ?? active.Path);
            return true;
        }
        // Which key, and which command it called (or none), for a report to the makers. Once for each press.
        void Pressed(string command) { if (!repeat) Report.Key(new KeyChord(code, mods), command); }
        // While the list of brightness types is open, ↑ ↓, Enter, Esc, 1 to 5 and the 4 key are its; another key closes it.
        if (pane.StyleKey(code, mods, repeat)) { Pressed("brightnessStyle"); return true; }
        // The same for the list in the bar's row, which the player keeps; ← → go through it as ↑ ↓ do.
        if (engine.Status.StyleBarOpen && engine.StyleBarKey(code, mods, repeat, AppState.Settings.ViewerKeys().CommandFor(code, mods)?.Id == "brightnessStyle")) {
            Pressed("brightnessStyle");
            return true;
        }
        if (code == KeyCode.F11) { Pressed("fullScreen"); if (!repeat) ToggleFullScreen(); return true; }
        if (code == KeyCode.F1) { Pressed("guide"); if (!repeat) OptionsWindow.Open(this, pane.IsOn ? "editor" : "large"); return true; }
        if (code == KeyCode.Escape) { Pressed("escape"); engine.Command("escape", repeat); return true; }
        var status = engine.Status;
        // (A paste of adjustments made here from a thumbnail's menu, when it is the last thing done and nothing is being drawn.)
        if (code == KeyCode.Z && mods == KeyMods.Ctrl && !repeat && pasteArmed && !pane.IsOn && !status.AreaEditing && !status.Spot.Editing && catalog.CanUndoPaste(this)) {
            Pressed("undoPaste");
            pasteArmed = false;
            _ = Covers.CoverMenu.UndoPaste(catalog, notice => { if (!gone) Notices.Show(notice); }, () => gone, this);
            return true;
        }
        // (Shift, Ctrl and Alt alone never come here: they are no key of their own.)
        if (!repeat) pasteArmed = false;
        if (code == KeyCode.Z && mods == KeyMods.Ctrl) { Pressed("areaRestore"); engine.Command("areaRestore", repeat); return true; }
        if (code == KeyCode.Y && mods == KeyMods.Ctrl && status.Spot.Editing) { Pressed("spotRedo"); engine.Command("spotRedo", repeat); return true; }
        if (code == KeyCode.Enter && mods == KeyMods.None && status.AreaEditing) { Pressed("enter"); engine.Command("enter", repeat); return true; }
        var command = AppState.Settings.ViewerKeys().CommandFor(code, mods);
        Pressed(command?.Id ?? "");
        if (command == null || command.Id == except) return false;
        if (!(repeat && command.OncePerPress)) Run(command.Id, repeat);
        return true;
    }

    /// <summary>A key let go in one of the small windows (a held key is told from a new press by this).</summary>
    internal void KeyReleased(PhysicalKey key) { down.Remove(key); moving?.Released(key); }

    /// <summary>Opens the controls window at a place of the screen (pixels).</summary>
    internal void ShowControlsAt(PixelPoint at, PixelPoint pointer) => ShowControls(at, pointer);

    /// <summary>Runs a command by its name: the ones this window does itself, the rest by the player.</summary>
    /// <param name="button">Pressed in the controls window: its [Reset]s work both ways there (the keys only reset).</param>
    public void Run(string command, bool repeat = false, bool button = false) {
        if (button && !repeat) Report.Did(ReportTexts.ButtonPressed.Now + " → " + command);
        if (button && !repeat && ViewerEngine.BothWays.Contains(command)) { engine?.ResetOrUndo(command); return; }
        switch (command) {
            case "findGaps": FindGaps(); break;
            case "reportProblem": if (!repeat) ProblemBox.Open(this, ProblemCase.Any(StateWords())); break;
            case "openAdjust": ShowAdjustPanel(); break;
            case "openAudioSync": ShowAudioSyncPanel(); break;
            // (the list of types under [밝기 종류] while the thumbnail's column shows it. 182: else in the bar's row, in place of its
            // buttons; with no bar, never over the picture: the next type, said in a line, as before.)
            case "brightnessStyle":
                if (repeat) break;
                if (!AppState.Settings.LightList) engine?.Command(command, repeat);
                else if (!pane.OpenStyleList()) engine?.OpenStyleBar();
                break;
            case "lightFormula": light.Toggle(); break;
            // (A line drawn after a paste is the last thing done: Ctrl+Z takes back the line, not the paste.)
            case "levelLine": if (!repeat) pasteArmed = false; engine?.Command(command, repeat); break;
            // (what shows now, to paste on thumbnails from their menu.)
            case "copyLook": if (!repeat && engine != null) Covers.CoverMenu.CopyLook(catalog, engine.Status.Adjust, notice => { if (!gone) Notices.Show(notice); }); break;
            case "openSubtitles": ShowSubtitleExplorer(); break;
            case "aiSubtitles": ShowSubtitleExplorer(); explorer?.OpenAiMenuFromViewer(); break;
            case "aiGenerateSubtitles": if (!repeat) StartMakeSubtitles(); break;
            case "aiGenerateSubtitlesChoose": if (!repeat) StartMakeSubtitles(choose: true); break;
            case "lagFix": if (!repeat) OpenLagFix(); break;
            case "photoUpscale": OpenUpscaleTool(); break;
            case "photoErase": OpenEraseTool(); break;
            case "sharpFrame": OpenSharpFrameTool(); break;
            case "folderDown": foreach (var window in FolderWindows.Open_) window.WindowState = WindowState.Minimized; break;
            case "fullScreen": ToggleFullScreen(); break;
            case "album": OpenAlbum(); break;
            case "fileLocation": ShowInExplorer(); break;
            case "playlists": OpenPlaylists(); break;
            case "slides": OpenSlideshow(); break;
            case "mirror":
                if (!IsFullScreen) ToggleFullScreen();
                Dispatcher.UIThread.Post(() => { if (IsActive) WindowTools.ConnectDisplay(); else Say(SlideTexts.TVTip.Now); }, DispatcherPriority.Background);
                break;
            case "shareWindows": ShareCurrent(); break;
            case "sourceScene": GoToSource(); break;
            case "areaPanel": if (Status.Cover != null) OpenCover(); else engine?.Command("edgeNumbers"); break;
            case "coverWindow": OpenCover(); break;
            case "movingWindow":
                if (Status is { Motion: true, Item: { } on } now) {
                    var scene = engine?.Scene();
                    BeginMoving(new Making.MovingStart {
                        // (With a moving file made from the original on in its place, everything here is that file's.)
                        Path = now.MadeView ?? on.Path, PositionMs = now.PositionMs, Part = scene?.Part, Adjust = now.Adjust, Spots = now.Spots,
                        Crop = scene?.Area?.Crop ?? scene?.Visible ?? CropFraction.Whole, Turn = scene?.Area?.Turn ?? scene?.Pose.Rotation ?? 0,
                    });
                }
                break;
            default: engine?.Command(command, repeat); break;
        }
    }

    // What this view is like now, for a report to the makers: never a file's name.
    string StateWords() {
        var s = Status;
        var words = new List<string> {
            ReportTexts.InView.Now,
            (IsFullScreen ? ReportTexts.FullScreen : WindowState == WindowState.Maximized ? ReportTexts.Maximized : ReportTexts.Windowed).Now,
            (s.Item?.Kind switch { MediaKind.Photo => ReportTexts.Photo, MediaKind.Video => ReportTexts.Video, MediaKind.Animation => ReportTexts.Moving, _ => ReportTexts.NoFile }).Now,
        };
        if (s.Motion) words.Add((s.Paused ? ReportTexts.Paused : ReportTexts.Playing).Now);
        if (s.Failed) words.Add(ReportTexts.NotOpened.Now);
        if (Topmost) words.Add(ReportTexts.OnTop.Now);
        var open = new List<string>();
        if (pane.IsOn) open.Add(CoverTexts.MakeTitle.Now);
        if (light.IsOn) open.Add(LightTexts.Title.Now);
        if (adjustPanel is { IsVisible: true }) open.Add(ViewerTexts.AdjustTitle.Now);
        if (audioSyncPanel is { IsVisible: true }) open.Add(ViewerTexts.SoundSyncOpen.Now);
        if (controls is { IsOpen: true }) open.Add(ViewerTexts.Controls.Now);
        if (explorer is { IsVisible: true }) open.Add(ViewerTexts.SubtitleExplorer.Now);
        if (moving != null) open.Add(MovingTexts.Title.Now);
        if (s.AreaEditing) open.Add(ReportTexts.Box.Now);
        if (s.Spot.Editing) open.Add(ReportTexts.SpotsDrawing.Now);
        words.Add(ReportTexts.OpenNow.Format(open.Count > 0 ? string.Join(", ", open) : ReportTexts.NothingOpen.Now));
        if (ViewerWindows.Open_.Count > 1) words.Add(ReportTexts.Views.Format(ViewerWindows.Open_.Count));
        // (Why the video stuttered last, ⑥: no file's name or place is in it.)
        return string.Join(" · ", words) + (s.Stutter.Length > 0 ? "\n" + ReportTexts.Stutter.Format(s.Stutter) : "");
    }

    // Ordinary, maximized, covering the monitor, full screen or minimized: whenever that changes, also where the toolkit's
    // WindowState stays what it was (a maximized view that covers the monitor under a full-screen folder window is "full
    // screen" to the toolkit already: Enter there changed nothing it could see, and the title bar stayed up over the video).
    protected override void OnShownStateChanged() {
        // (Minimized, a 4K video is drawn once a second.)
        engine?.Hidden(WindowState == WindowState.Minimized);
        // (While it was minimized another speaker may have been chosen for its monitor.)
        if (WindowState != WindowState.Minimized) { settled.Stop(); settled.Start(); }
        // In full screen the title bar is drawn by the player inside the video, only while the pointer is at the top. (While a
        // moving picture is put together the video is out of sight, and the window's own bar is there.)
        TitleBar.IsVisible = !IsFullScreen || moving != null;
        ShowStrip();
        NotePlace();
        Tell();
        TellWatching();
    }

    // The copy to play a 4K video from is made at the size of the monitor this view is on, turned the video's way.
    void QueueCopy(StruggledVideo video) {
        if (gone || (Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen) return;
        var size = screen.Bounds;
        catalog.QueuePlayCopy(video, Math.Max(size.Width, size.Height), Math.Min(size.Width, size.Height));
    }

    // A video that is seen or heard goes first: playing, and on the screen (not minimized) or making a sound. Paused,
    // closed, or minimized with no sound, it does not any more, at once.
    void TellWatching() {
        if (gone || engine == null) { Watching.Set(this, false); return; }
        var status = engine.Status;
        bool playing = status.Motion && !status.Paused && !status.Failed && status.Item is { } item && FileKinds.IsVideo(item.Path);
        bool seen = IsVisible && WindowState != WindowState.Minimized, heard = status.HasSound && !status.Muted && status.Volume > 0;
        Watching.Set(this, playing && (seen || heard));
    }

    // ----- the small windows -----

    internal void Register(ToolWindow tool) {
        tools.Add(tool);
        // (The large view's colors, not the folder window's.)
        tool.RequestedThemeVariant = RequestedThemeVariant;
        tool.Activated += (_, _) => Tell();
        tool.Deactivated += (_, _) => Dispatcher.UIThread.Post(Tell, DispatcherPriority.Background);
        tool.Closed += (_, _) => {
            tools.Remove(tool);
            // (One made ahead and never shown: nothing was in front of the large view.)
            if (!tool.WasShown) return;
            if (ReferenceEquals(tool, adjustPanel)) adjustPanel = null;
            if (ReferenceEquals(tool, audioSyncPanel)) audioSyncPanel = null;
            if (!gone && !leaving) { Activate(); Tell(); }
        };
    }

    void ShowControls(PixelPoint at, PixelPoint? pointer = null) {
        controls?.Close();
        var made = MenuNow();
        controls = made;
        made.ShowAt(at);
    }

    // The right-click menu is made once, ahead (once a file is showing and nothing waits), and put up again each time: making
    // its hundred lines anew for every right-click held the screen. It is made again only when what it says is different:
    // another language, other keys, other rows chosen in the settings.
    ControlsMenu? menuReady;
    string menuReadyWords = "";

    ControlsMenu MenuNow() {
        string words = ControlsWords();
        if (menuReady != null && words == menuReadyWords) return menuReady;
        var made = new ControlsMenu(this);
        made.Closed += () => {
            if (!ReferenceEquals(controls, made)) return;
            controls = null;
            if (!gone && !leaving) Tell();
        };
        menuReady = made;
        menuReadyWords = words;
        return made;
    }

    bool menuAhead;

    void PrepareMenu() {
        if (menuAhead || gone || leaving) return;
        menuAhead = true;
        Dispatcher.UIThread.Post(() => { if (!gone && !leaving && controls == null && IsVisible) MenuNow().OpenAhead(); }, DispatcherPriority.Background);
    }

    static string ControlsWords() {
        var words = new System.Text.StringBuilder(L.Code);
        foreach (var pair in AppState.Settings.ViewerKeys().Changed) words.Append('|').Append(pair.Key).Append('=').Append(pair.Value.ToStored());
        foreach (var row in ControlsList.Rows(AppState.Settings)) {
            words.Append('|').Append(row.Name?.Now);
            foreach (var button in row.Buttons) words.Append('/').Append(button.Command).Append(button.Label(ViewerStatus.Empty));
        }
        return words.ToString();
    }

    // A photo's [Shape and size] under its box: above the button. A second click on it puts it away (the click first
    // takes it away as it brings the large view forward: it is not brought back right after).
    BoxSizeWindow? boxSize;
    long boxSizeGone;

    void ShowBoxSize(PixelPoint at) {
        controls?.Close();
        if (boxSize != null) { boxSize.Close(); return; }
        if (Environment.TickCount64 - boxSizeGone < 400) return;
        var made = new BoxSizeWindow(this);
        boxSize = made;
        made.Closed += (_, _) => { if (boxSize == made) boxSize = null; boxSizeGone = Environment.TickCount64; };
        made.ShowAt(at, ToolWindow.Anchor.Above);
    }

    // [N parts] in the playback bar: above the button. A second click puts it away.
    PickedPartsWindow? pickedPartsWindow;
    long pickedPartsGone;

    void ShowPickedParts(PixelPoint at) {
        controls?.Close();
        if (pickedPartsWindow != null) { pickedPartsWindow.Close(); return; }
        if (Environment.TickCount64 - pickedPartsGone < 400) return;
        var made = new PickedPartsWindow(this);
        pickedPartsWindow = made;
        made.Closed += (_, _) => { if (pickedPartsWindow == made) pickedPartsWindow = null; pickedPartsGone = Environment.TickCount64; };
        made.ShowAt(at, ToolWindow.Anchor.Above);
    }

    // [렉 줄이기] in the small window that comes up when a lag was judged: above the button. A second click puts it away.
    LagFixWindow? lagFixWindow;
    long lagFixGone;

    // [렉 줄이기] from the controls window: by the video's bottom right corner, where the small window comes up, above the bar.
    void OpenLagFix() {
        if (lagFixWindow != null) { lagFixWindow.Activate(); return; }
        var video = VideoRect();
        double scaling = RenderScaling;
        ShowLagFix(new PixelPoint(video.Right - (int)Math.Round(190 * scaling), video.Bottom - (int)Math.Round(OsdRenderer.BarHeight * UiScale.Current * scaling)));
    }

    void ShowLagFix(PixelPoint at) {
        controls?.Close();
        if (lagFixWindow != null) { lagFixWindow.Close(); return; }
        if (Environment.TickCount64 - lagFixGone < 400) return;
        var made = new LagFixWindow(this);
        lagFixWindow = made;
        made.Closed += (_, _) => { if (lagFixWindow == made) lagFixWindow = null; lagFixGone = Environment.TickCount64; };
        made.ShowAt(at, ToolWindow.Anchor.Above);
    }

    void ShowAdjustPanel() {
        controls?.Close();
        if (adjustPanel != null) { adjustPanel.Activate(); return; }
        adjustPanel = new AdjustPanel(this);
        adjustPanel.ShowInCorner();
        Dispatcher.UIThread.Post(() => {
            if (gone || leaving || adjustPanel is not { IsVisible: true } panel) return;
            var p = panel.Position;
            int w = Math.Max(1, (int)Math.Ceiling(panel.Bounds.Width * panel.RenderScaling));
            int h = Math.Max(1, (int)Math.Ceiling(panel.Bounds.Height * panel.RenderScaling));
            FirstTipWindow.TryShowAt(this, new PixelRect(p.X, p.Y, w, h), FirstTipTexts.ViewerAdjust, FirstTipWindow.Side.Above);
        }, DispatcherPriority.Background);
    }

    void ShowSubtitleExplorer() {
        controls?.Close();
        if (explorer != null) { explorer.Activate(); return; }
        explorer = new SubtitleExplorerWindow(this);
        explorer.Closed += (_, _) => explorer = null;
        explorer.Show(this);
    }

    /// <summary>The video on screen: the one whose subtitles are made.</summary>
    internal string? SubtitleVideo => Status is { Motion: true, Item: { } item } ? Status.MadeView ?? item.Path : null;

    volatile bool subtitlePointerDown;
    long subtitleReleased;
    bool SubtitleDragging() => subtitlePointerDown || Environment.TickCount64 - Volatile.Read(ref subtitleReleased) < 150;

    string? subtitleWorkPath;
    AiRecord? subtitleRecord;
    long subtitleJob;
    void ClearSubtitleWork() {
        subtitleRecord = null;
        Interlocked.Exchange(ref subtitleJob, 0);
        engine?.SubtitleWork("", "", "");
    }
    void FindSubtitleWork() {
        // Capture the active job before posting. A short job can finish before the window handles the notification.
        string? path = Volatile.Read(ref subtitleWorkPath);
        if (path == null) return;
        var row = catalog.AiHistory.Snapshot().Where(r => r.Active && PathText.Same(r.Source, path) &&
            r.Operation is AiOperation.Listen or AiOperation.Translate or AiOperation.HearEnglish or AiOperation.Both).MaxBy(r => r.Started);
        if (row == null) return;
        Dispatcher.UIThread.Post(() => {
            if (gone || path != SubtitleVideo || row.Job < subtitleJob) return;
            subtitleRecord = row;
            Interlocked.Exchange(ref subtitleJob, row.Job);
            UpdateSubtitleWork(row.Job);
        });
    }
    void SubtitleUpdated(long id) {
        if (id == Interlocked.Read(ref subtitleJob)) Dispatcher.UIThread.Post(() => UpdateSubtitleWork(id));
    }
    void UpdateSubtitleWork(long id) {
        if (gone || id != subtitleJob || subtitleRecord == null || catalog.Jobs.Find(id) is not { } job) return;
        var row = subtitleRecord = catalog.AiHistory.Snapshot().FirstOrDefault(r => r.Job == id) ?? subtitleRecord;
        string detail = job.Error.Length > 0 ? job.Error : job.Detail;
        bool checking = detail.Contains(L.P("전체 문맥", "Checking context"));
        bool translating = detail.Contains("번역") || detail.Contains("translat", StringComparison.OrdinalIgnoreCase) ||
            row.Operation == AiOperation.Translate || row.Subtitles is { OriginalComplete: true, Target: not null };
        bool waiting = detail.Contains("뒤 이어서") || detail.Contains("going on in");
        string stage = job.Phase switch {
            JobPhase.Done => L.P("자막 끝남", "Subtitles done"),
            JobPhase.Cancelled => L.P("자막 멈춤", "Subtitles stopped"),
            JobPhase.Failed => translating ? L.P("번역 멈춤", "Translation stopped") : L.P("인식 멈춤", "Speech stopped"),
            JobPhase.Waiting => L.P("자막 대기", "Subtitles queued"),
            _ when waiting => L.P("자동 재시도 대기", "Retry pending"),
            _ when checking => L.P("교정 중", "Reviewing"),
            _ when translating => L.P("번역 중", "Translating"),
            _ => L.P("듣는 중", "Listening")
        };
        string extra = row.Issue switch {
            AiServiceIssue.Access => L.P("키 확인", "Check key"),
            AiServiceIssue.Credit => L.P("잔액 부족", "Low credit"),
            AiServiceIssue.Model => L.P("모델 확인", "Check model"),
            AiServiceIssue.Limit => L.P("요청이 많음", "Rate limit"),
            _ when job.Phase == JobPhase.Failed && (detail.Contains("오래") || detail.Contains("timed out")) => L.P("시간 초과", "Timed out"),
            _ when job.Phase == JobPhase.Failed && (detail.Contains("연결") || detail.Contains("network")) => L.P("연결 확인", "Check connection"),
            _ when job.Phase == JobPhase.Failed => L.P("사유 보기", "See details"),
            _ => ""
        };
        if (job.IsOpen && !checking && detail.Length >= 8 && TimeSpan.TryParseExact(detail[..8], @"hh\:mm\:ss",
            System.Globalization.CultureInfo.InvariantCulture, out var time)) {
            extra = detail[..8];
            double at = Status.PositionMs / 1000;
            if (at >= time.TotalSeconds && at < time.TotalSeconds + AppState.Settings.Get(AppSettings.SubOpeningSeconds))
                stage = L.P("현재 장면 ", "Scene · ") + stage;
        } else if (job.IsOpen && row.Subtitles is { } sub)
            extra = L.PF("{0}줄", "{0} lines", translating ? sub.Translated : sub.Lines);
        string full = stage + (extra.Length == 0 ? "" : " · " + extra);
        var tip = full + " · " + (detail.Length > 0 ? detail + " · " : "") + L.P("눌러서 진행·결과 보기", "Click for progress and results");
        engine?.SubtitleWork(full, job.IsOpen && extra.Length > 0 ? full.Replace(L.P("현재 장면 ", "Scene · "), "") : full, tip.Replace('\n', ' ').Replace('\r', ' '));
    }

    void WatchSubtitles() {
        if (gone) return;
        string? path = SubtitleVideo;
        var current = catalog.Line.Watching;
        if (current?.Owner == this && current.Path == path) return;
        catalog.Line.Watch(new(this, path, () => path == null ? null : SubtitlePosition(path), SubtitleDragging));
    }

    internal double? SubtitlePosition(string path) => !gone && engine?.Status is { Motion: true } now
        && PathText.Same(now.MadeView ?? now.Item?.Path ?? "", path) ? now.PositionMs / 1000.0 : null;
    internal double SubtitleSpeed => engine?.Status.Speed ?? 1;

    internal delegate void GeneratedDisplay(string file, SubtitleFile? preview = null, IReadOnlyList<SrtEntry>? corrected = null);
    internal GeneratedDisplay BatchSubtitleDisplay(string path, Func<bool>? cancelled = null) {
        var display = engine?.BeginSubtitleDisplay(path, Status.Subtitle?.Path);
        int revision = 0;
        return (file, preview, corrected) => Dispatcher.UIThread.Post(() => {
            bool CanShow() => cancelled?.Invoke() != true && !gone && SubtitleVideo is { } on && PathText.Same(on, path) &&
                Status.Subtitle is not { Dirty: true } && explorer is not { Editing: true };
            bool Reading(SrtEntry row) {
                double at = Status.PositionMs - Status.SubtitleDelay * 1000;
                return row.StartMs <= at && at < row.EndMs;
            }
            if (display == null || !CanShow()) return;
            int current = ++revision;
            if (corrected?.FirstOrDefault(Reading) is { } active) {
                DispatcherTimer.Run(() => {
                    if (revision != current || !CanShow()) return false;
                    if (Reading(active)) return true;
                    engine?.OpenGeneratedSubtitle(display, file);
                    return false;
                }, TimeSpan.FromMilliseconds(100));
            } else if (preview == null) engine?.OpenGeneratedSubtitle(display, file);
            else engine?.PreviewSubtitle(display, preview);
        });
    }

    internal void StartMakeSubtitles(bool choose = false, Window? owner = null, Action<string>? said = null, Action<SubtitleMakeOutcome>? ended = null) =>
        _ = StartMakeSubtitlesAsync(choose, owner ?? this, said, ended);

    async Task StartMakeSubtitlesAsync(bool choose, Window owner, Action<string>? said, Action<SubtitleMakeOutcome>? ended) {
        var timing = new SubtitleTiming();
        controls?.Close();
        if (SubtitleVideo is not { } videoPath || AppState.Paths is not { } paths) return;
        void Tell(string words) { if (gone) return; if (said != null) said(words); else Say(words); }
        void NeedKey() {
            Tell(AiConnectTexts.SttNeedKey.Now);
            Windows.OptionsWindow.Open(owner, "ai.stt", AppSettings.SttProvider.Key);
        }
        if (catalog.IsMakingSubtitles(videoPath)) { Tell(AiConnectTexts.MakeAlready.Now); return; }
        var plan = SubtitleMakePlan.FromSettings(videoPath, AppState.Settings, paths);
        if (choose) {
            var (chosen, settings) = await SubtitleGenDialog.Ask(owner, plan);
            if (settings is { } place) { Windows.OptionsWindow.Open(owner, place.Section, place.Setting); return; }
            if (chosen == null) return;
            plan = chosen;
        }
        plan = plan with { DurationSeconds = Status.DurationMs > 0 ? Status.DurationMs / 1000.0 : null };
        WatchSubtitles();
        CancellationToken displayStop = default;
        var show = BatchSubtitleDisplay(videoPath, () => displayStop.IsCancellationRequested);
        if (!choose && (Status.Subtitle != null || !plan.Stt.IsReady)) {
            var shown = explorer is { Editing: true } ? null : Status.Subtitle;
            double? seconds = plan.DurationSeconds;
            var finished = await Task.Run(() => SubtitleMaking.Finished(plan, catalog.SubtitlesMade, catalog.FfprobePath, default));
            if (gone || SubtitleVideo is not { } current || !PathText.Same(current, videoPath)) return;
            if (finished != null) {
                show(finished.Path!);
                Say(finished.Note);
                ended?.Invoke(finished);
                return;
            }
            if (shown != null && ReferenceEquals(shown, Status.Subtitle))
                plan = await Task.Run(() => SubtitleMaking.WithShown(plan, shown, catalog.SubtitlesMade, seconds));
            plan = plan with { ReuseFinished = false };
        }
        if (plan.FromOriginal == null && !plan.Stt.IsReady && (!plan.Reuse || await Task.Run(() =>
            SubtitleMaking.Reusable(videoPath, null, catalog.SubtitlesMade)?.Mark.Whole) != true)) { NeedKey(); return; }
        if (gone || SubtitleVideo is not { } still || !PathText.Same(still, videoPath)) return;

        said?.Invoke(plan.FromOriginal != null ? L.PF("화면에 있는 자막을 번역합니다. 영상의 말을 새로 들으려면 [{0}]를 누르세요.",
            "Translating the subtitles on screen. To transcribe the audio again, select [{0}].", AiConnectTexts.SttChooseButton.Now)
            : plan.Translate == null && !choose && SubtitleMakePlan.AfterMake(AppState.Settings) != null ? AiConnectTexts.MakeNoTranslateAi.Now
            : plan.Translate != null && !choose && AiClient.SubtitleUsesGeneral(AppState.Settings, paths) ? AiClient.SubtitleAiLine(AppState.Settings, paths)
            : AiConnectTexts.MakeStarted.Now);
        var outcome = await catalog.MakeSubtitles(plan with {
            Timing = timing, Position = () => SubtitlePosition(videoPath), DisplayStop = token => displayStop = token,
            Speed = () => Status.Paused ? 0 : SubtitleSpeed,
            OnProgress = words => Dispatcher.UIThread.Post(() => { if (!gone) said?.Invoke(words); }),
            OnShow = file => show(file, null),
            OnCorrection = (file, edits) => show(file, null, edits),
            Preview = file => show(file.Path, file),
        });
        if (gone) return;
        if (!outcome.Ok && !outcome.Cancelled && outcome.Path != null) show(outcome.Path, null);
        if (!outcome.Ok && !outcome.Cancelled && SubtitleVideo is { } playing && PathText.Same(playing, videoPath)) said?.Invoke(outcome.Error);
        if (outcome.Ok && outcome.Note.Length > 0 && SubtitleVideo is { } on && PathText.Same(on, videoPath)) said?.Invoke(outcome.Note);
        ended?.Invoke(outcome);
    }

    internal bool StartTranslateSubtitles(SubtitleFile file, SubtitleAiMode mode, Action<string>? onExplorerProgress = null, Action<Background.SubtitleTranslateOutcome>? onExplorerDone = null) {
        controls?.Close();
        if (!AiClient.IsSubtitleReady(AppState.Settings, AppState.Paths)) {
            Say(AiConnectTexts.SubNeedAi.Now);
            Windows.OptionsWindow.Open(this, "ai.subtitle", AppSettings.SubAiProvider.Key);
            return false;
        }
        if (catalog.IsTranslatingSubtitle(file.Path)) {
            Say(AiConnectTexts.SubAlreadyTranslating.Now);
            return false;
        }
        // No translation AI chosen: the general AI translates, and one line says so.
        if (AiClient.SubtitleUsesGeneral(AppState.Settings, AppState.Paths)) Say(AiClient.SubtitleAiLine(AppState.Settings, AppState.Paths));
        string targetSubPath = file.Path;
        string? videoAtStart = SubtitleVideo;
        bool CanRefresh() => videoAtStart != null && SubtitleVideo is { } on && PathText.Same(on, videoAtStart)
            && Status.Subtitle is { Dirty: false } && explorer is not { Editing: true };
        string? activeTranslatedPath = null;
        Say(AiConnectTexts.SubQueued.Now);
        _ = catalog.TranslateSubtitles(
            file, mode,
            onProgress: msg => Dispatcher.UIThread.Post(() => {
                if (gone) return;
                onExplorerProgress?.Invoke(msg);
            }),
            onPartialSaved: partialPath => Dispatcher.UIThread.Post(() => {
                if (gone) return;
                activeTranslatedPath = partialPath;
                if (CanRefresh() && Status.Subtitle != null && (PathText.Same(Status.Subtitle.Path, targetSubPath) || PathText.Same(Status.Subtitle.Path, partialPath))) {
                    engine?.OpenSubtitle(partialPath);
                }
            })).ContinueWith(t => Dispatcher.UIThread.Post(() => {
            if (gone) return;
            var outcome = t.IsCompletedSuccessfully
                ? t.Result
                : new Background.SubtitleTranslateOutcome(false, null, L.P("자막 처리 중 오류가 났어요.", "Subtitle processing failed."));
            onExplorerDone?.Invoke(outcome);
            if (outcome.Ok && !string.IsNullOrEmpty(outcome.NewPath)) {
                if (CanRefresh() && Status.Subtitle != null && (PathText.Same(Status.Subtitle.Path, targetSubPath)
                    || (activeTranslatedPath != null && PathText.Same(Status.Subtitle.Path, activeTranslatedPath)))) {
                    engine?.OpenSubtitle(outcome.NewPath);
                }
            } else if (!string.IsNullOrEmpty(outcome.NewPath)) {
                if (CanRefresh() && Status.Subtitle != null && (PathText.Same(Status.Subtitle.Path, targetSubPath)
                    || PathText.Same(Status.Subtitle.Path, outcome.NewPath))) {
                    engine?.OpenSubtitle(outcome.NewPath);
                }
            }
        }), TaskScheduler.Default);
        return true;
    }

    void ShowAudioSyncPanel() {
        controls?.Close();
        if (audioSyncPanel != null) { audioSyncPanel.Activate(); return; }
        audioSyncPanel = new AudioSyncPanel(this);
        audioSyncPanel.ShowInCorner();
    }

    void ToggleAudioSyncPanel() {
        controls?.Close();
        if (audioSyncPanel != null) { audioSyncPanel.Close(); return; }
        audioSyncPanel = new AudioSyncPanel(this);
        audioSyncPanel.ShowInCorner();
    }

    internal void StartAudioSyncSave(string path, double delaySec, Action? done = null) {
        var counted = !gone && engine is { } player ? player : null;
        counted?.Say(ViewerTexts.SoundSyncSaving.Now);
        catalog.SaveAudioSyncCopy(path, delaySec,
            share => { if (!gone) counted?.CutProgress(share); },
            words => { if (!gone) counted?.MakingWaits(false, words); }).ContinueWith(task => {
            var outcome = task.IsCompletedSuccessfully ? task.Result : CutOutcome.Not(CutTrouble.Failed);
            Dispatcher.UIThread.Post(() => {
                done?.Invoke();
                AudioSyncSaveEnded(outcome, counted);
            });
        }, TaskScheduler.Default);
    }

    void AudioSyncSaveEnded(CutOutcome outcome, ViewerEngine? counted) {
        bool ours = counted != null && !gone && engine == counted, here = ours && IsVisible && WindowState != WindowState.Minimized;
        void Say(string words, string action = "", Action? run = null) {
            if (ours) counted!.CutEnded(here ? words : "", here ? action : "", here ? run : null);
        }
        Notice? card = null;
        switch (outcome.Trouble) {
            case CutTrouble.None when outcome.File is { } file: {
                string words = (outcome.Elsewhere ? ViewerTexts.SoundSyncMadeElsewhere : ViewerTexts.SoundSyncMade).Format(PathText.NameOf(file))
                    + (outcome.SubtitlesLeft ? CutTexts.SubtitlesLeft.Now : "");
                Say(words, FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file));
                if (!here) card = new Notice(words, PathText.Parent(file), outcome.Elsewhere ? NoticeKind.Warning : NoticeKind.Done) {
                    Seconds = 10, Actions = [new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file))],
                };
                break;
            }
            case CutTrouble.Stopped: Say(""); break;
            default: {
                string why = outcome.Trouble == CutTrouble.NoRoom ? outcome.Problem
                    : outcome.Trouble == CutTrouble.Unreadable ? CutTexts.Unreadable.Now
                    : outcome.Problem.Length > 0 && outcome.Problem != "no FFmpeg" ? outcome.Problem
                    : ViewerTexts.SoundSyncFailed.Now;
                Say(why, ReportTexts.Tell.Now, () => Dispatcher.UIThread.Post(() => ProblemBox.Open(this, ProblemCase.Failed(ViewerTexts.SoundSyncFailed))));
                if (!here) card = new Notice(ViewerTexts.SoundSyncFailed.Now, why == ViewerTexts.SoundSyncFailed.Now ? null : why, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(ViewerTexts.SoundSyncFailed) };
                break;
            }
        }
        if (card != null) FolderWindows.Front?.Notices.Show(card);
    }

    internal void OpenSharpFrameTool(SharpFrameMode initialMode = SharpFrameMode.FindSharpest) {
        controls?.Close();
        var status = Status;
        if (status.CoverView || status.Item is not { } item || !FileKinds.IsVideo(item.Path)) {
            engine?.Say(SharpFrameTexts.VideoOnly.Now);
            return;
        }
        string path = status.MadeView ?? item.Path;
        if (string.IsNullOrWhiteSpace(path)) return;
        var win = new SharpFrameWindow(
            catalog,
            path,
            status.PositionMs,
            (ms, done) => {
                if (gone || engine == null) { done(false); return; }
                engine.GoToScene(ms, forVideo: path, jumped: done);
            },
            msg => { if (!gone) engine?.Say(msg); },
            initialMode);
        win.Show(this);
    }

    internal void OpenUpscaleTool() {
        var status = Status;
        if (!status.CoverView && status.Item is { } item && FileKinds.IsVideo(item.Path)) {
            OpenVideoUpscale();
            return;
        }
        OpenPhotoAiEdit(PhotoAiMode.Upscale);
    }

    internal void OpenVideoUpscale() {
        controls?.Close();
        var status = Status;
        if (status.CoverView || status.Item is not { } item || !FileKinds.IsVideo(item.Path)) {
            engine?.Say(VideoUpscaleTexts.VideoOnly.Now);
            return;
        }
        string path = status.MadeView ?? item.Path;
        if (string.IsNullOrWhiteSpace(path)) return;
        double durMs = status.DurationMs > 0 ? status.DurationMs : 10000;
        var counted = !gone && engine is { } player ? player : null;
        var win = new VideoUpscaleWindow(
            catalog,
            path,
            durMs,
            status.PartStartMs,
            status.PartEndMs,
            req => StartVideoUpscale(req, counted));
        win.Show(this);
    }

    void StartVideoUpscale(VideoUpscaleJobRequest req, ViewerEngine? counted) {
        bool replaceRequested = ReplaceAtOnce;
        counted?.Say(VideoUpscaleTexts.QueuedNotice.Now);
        counted?.CutBegun();
        catalog.UpscaleVideo(
            req,
            share => { if (!gone) counted?.CutProgress(share); },
            words => { if (!gone) counted?.MakingWaits(false, words); })
            .ContinueWith(task => {
                var outcome = task.IsCompletedSuccessfully ? task.Result : CutOutcome.Not(CutTrouble.Failed);
                Dispatcher.UIThread.Post(() => VideoUpscaleEnded(req, outcome, counted, replaceRequested));
            }, TaskScheduler.Default);
    }

    void VideoUpscaleEnded(VideoUpscaleJobRequest req, CutOutcome outcome, ViewerEngine? counted, bool replaceRequested) {
        bool ours = counted != null && !gone && engine == counted, here = ours && IsVisible && WindowState != WindowState.Minimized;
        void Say(string words, string action = "", Action? run = null) {
            if (ours) counted!.CutEnded(here ? words : "", here ? action : "", here ? run : null);
        }
        Notice? card = null;
        switch (outcome.Trouble) {
            case CutTrouble.None when outcome.File is { } file: {
                string words = VideoUpscaleTexts.MadeNotice.Format(PathText.NameOf(file), TimeText.Length(outcome.LengthMs));
                bool hasRange = req.StartSec.HasValue || req.EndSec.HasValue;
                if (hasRange) {
                    Say(words);
                    if (!here) card = new Notice(words, PathText.Parent(file), outcome.Elsewhere ? NoticeKind.Warning : NoticeKind.Done);
                    break;
                }
                var change = new OriginalChange(PhotoEdit: true);
                if (replaceRequested) { Say(words); StartReplace(req.SourcePath, file, change, counted); break; }
                Say(words, PhotoAiTexts.ReplaceOriginal.Now, () => Dispatcher.UIThread.Post(() => StartReplace(req.SourcePath, file, change, ours ? counted : null)));
                if (!here) card = new Notice(words, PathText.Parent(file), outcome.Elsewhere ? NoticeKind.Warning : NoticeKind.Done) {
                    Seconds = 10,
                    Actions = [
                        new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file)),
                        new NoticeAction(PhotoAiTexts.ReplaceOriginal.Now, () => StartReplace(req.SourcePath, file, change, null)),
                    ],
                };
                break;
            }
            case CutTrouble.Stopped: Say(""); break;
            default: {
                string why = string.IsNullOrWhiteSpace(outcome.Problem) ? Catalog.EditWordsFor(outcome) : outcome.Problem;
                Say(why, ReportTexts.Tell.Now, () => Dispatcher.UIThread.Post(() => ProblemBox.Open(this, ProblemCase.Failed(EditTexts.Failed))));
                if (!here) card = new Notice(EditTexts.Failed.Now, why == EditTexts.Failed.Now ? null : why, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(EditTexts.Failed) };
                break;
            }
        }
        if (card != null) FolderWindows.Front?.Notices.Show(card);
    }

    internal void OpenEraseTool() {
        var status = Status;
        if (!status.CoverView && status.Item is { } item && FileKinds.IsVideo(item.Path)) {
            OpenVideoAiEdit();
            return;
        }
        OpenPhotoAiEdit(PhotoAiMode.Erase);
    }

    internal void OpenVideoAiEdit() {
        controls?.Close();
        var status = Status;
        if (status.CoverView || status.Item is not { } item || !FileKinds.IsVideo(item.Path)) {
            engine?.Say(VideoAiTexts.VideoOnly.Now);
            return;
        }
        string path = status.MadeView ?? item.Path;
        if (string.IsNullOrWhiteSpace(path)) return;
        double curSec = Math.Max(0, status.PositionMs / 1000.0);
        double durMs = status.DurationMs > 0 ? status.DurationMs : 10000;
        var counted = !gone && engine is { } player ? player : null;
        var win = new VideoAiEditWindow(
            catalog,
            path,
            curSec,
            durMs,
            status.PartStartMs,
            status.PartEndMs,
            req => StartVideoErase(req, counted));
        win.Show(this);
    }

    void StartVideoErase(VideoEraseJobRequest req, ViewerEngine? counted) {
        bool replaceRequested = ReplaceAtOnce;
        counted?.Say(VideoAiTexts.QueuedNotice.Now);
        counted?.CutBegun();
        catalog.EraseVideo(
            req,
            share => { if (!gone) counted?.CutProgress(share); },
            words => { if (!gone) counted?.MakingWaits(false, words); })
            .ContinueWith(task => {
                var outcome = task.IsCompletedSuccessfully ? task.Result : CutOutcome.Not(CutTrouble.Failed);
                Dispatcher.UIThread.Post(() => VideoEraseEnded(req, outcome, counted, replaceRequested));
            }, TaskScheduler.Default);
    }

    void VideoEraseEnded(VideoEraseJobRequest req, CutOutcome outcome, ViewerEngine? counted, bool replaceRequested) {
        bool ours = counted != null && !gone && engine == counted, here = ours && IsVisible && WindowState != WindowState.Minimized;
        void Say(string words, string action = "", Action? run = null) {
            if (ours) counted!.CutEnded(here ? words : "", here ? action : "", here ? run : null);
        }
        Notice? card = null;
        switch (outcome.Trouble) {
            case CutTrouble.None when outcome.File is { } file: {
                string words = VideoAiTexts.MadeNotice.Format(PathText.NameOf(file), TimeText.Length(outcome.LengthMs));
                bool hasRange = req.StartSec.HasValue || req.EndSec.HasValue;
                if (hasRange) {
                    Say(words);
                    if (!here) card = new Notice(words, PathText.Parent(file), outcome.Elsewhere ? NoticeKind.Warning : NoticeKind.Done);
                    break;
                }
                var change = new OriginalChange(PhotoEdit: true);
                if (replaceRequested) { Say(words); StartReplace(req.SourcePath, file, change, counted); break; }
                Say(words, PhotoAiTexts.ReplaceOriginal.Now, () => Dispatcher.UIThread.Post(() => StartReplace(req.SourcePath, file, change, ours ? counted : null)));
                if (!here) card = new Notice(words, PathText.Parent(file), outcome.Elsewhere ? NoticeKind.Warning : NoticeKind.Done) {
                    Seconds = 10,
                    Actions = [
                        new NoticeAction(FolderTexts.View.Now, () => _ = AlbumPlayer.Windows.Feedback.ShowFile(file)),
                        new NoticeAction(PhotoAiTexts.ReplaceOriginal.Now, () => StartReplace(req.SourcePath, file, change, null)),
                    ],
                };
                break;
            }
            case CutTrouble.Stopped: Say(""); break;
            default: {
                string why = string.IsNullOrWhiteSpace(outcome.Problem) ? Catalog.EditWordsFor(outcome) : outcome.Problem;
                Say(why, ReportTexts.Tell.Now, () => Dispatcher.UIThread.Post(() => ProblemBox.Open(this, ProblemCase.Failed(EditTexts.Failed))));
                if (!here) card = new Notice(EditTexts.Failed.Now, why == EditTexts.Failed.Now ? null : why, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(EditTexts.Failed) };
                break;
            }
        }
        if (card != null) FolderWindows.Front?.Notices.Show(card);
    }

    internal void OpenPhotoAiEdit(PhotoAiMode editMode) {
        controls?.Close();
        var status = Status;
        if (status.CoverView || status.Item is not { Kind: MediaKind.Photo } item) {
            engine?.Say(PhotoAiTexts.PhotoOnly.Now);
            return;
        }
        string path = status.MadeView ?? item.Path;
        if (string.IsNullOrWhiteSpace(path)) return;
        var win = new PhotoAiEditWindow(catalog, path, editMode, msg => {
            if (!gone) Dispatcher.UIThread.Post(() => engine?.Say(msg));
        });
        win.Show(this);
    }

    /// <summary>The video area's rectangle on the screen, in pixels (the small windows place themselves by it).</summary>
    internal PixelRect VideoRect() {
        if (video.Host is not { } host) return new PixelRect(Position, new PixelSize(0, 0));
        var origin = host.ScreenOrigin();
        var size = host.Size();
        return new PixelRect(origin.X, origin.Y, size.Width, size.Height);
    }

    // ----- where the window is, and the speaker of its monitor -----

    void NotePlace() {
        if (gone || WindowState != WindowState.Normal || !IsVisible) return;
        normalPlace = new PixelRect(Position, PixelSize.FromSize(ClientSize, RenderScaling));
    }

    internal PixelRect PlaceNow => WindowState == WindowState.Normal && IsVisible ? new PixelRect(Position, PixelSize.FromSize(ClientSize, RenderScaling)) : normalPlace;

    // The sound follows the monitor the window is on, looked at only once the window has stopped moving.
    void UseMonitorSpeaker() {
        if (gone || engine == null || WindowState == WindowState.Minimized) return;
        nint handle = TryGetPlatformHandle()?.Handle ?? 0;
        var monitor = handle == 0 ? null : Monitors.Of(handle);
        if (monitor == null) return;
        monitorKey = monitor.Key;
        string chosen = SpeakerChoices.DeviceFor(AppState.Settings, monitorKey);
        if (chosen == speakerInUse) return;
        SaveSound();
        speakerInUse = chosen;
        engine.SetSpeaker(chosen, AppState.Settings.UiNumber(SpeakerChoices.VolumeKey(chosen), (int)Math.Round(Status.Volume), 0, 100));
    }

    /// <summary>A speaker was chosen for a monitor, here, in another large view or in the options.</summary>
    internal void SpeakerChosen() => UseMonitorSpeaker();

    /// <summary>The monitor this window is on, by its own name (for "the speaker of this monitor").</summary>
    internal string MonitorKey {
        get {
            if (monitorKey.Length == 0) monitorKey = Monitors.Of(TryGetPlatformHandle()?.Handle ?? 0)?.Key ?? "";
            return monitorKey;
        }
    }

    /// <summary>The person chose a speaker for this monitor (the controls window).</summary>
    internal void ChooseSpeaker(string device, string name) {
        if (MonitorKey.Length == 0) return;
        speakerInUse = "\u0001";   // not what is in use: the choice is applied anew
        SpeakerChoices.Choose(MonitorKey, device, name);
    }

    void SaveSound() {
        if (engine == null) return;
        var status = engine.Status;
        var inv = CultureInfo.InvariantCulture;
        AppState.Remember(SpeakerChoices.VolumeKey(status.Speaker), ((int)Math.Round(status.Volume)).ToString(inv));
        AppState.Remember("clearVoice", status.ClearVoice ? "1" : "0");
        AppState.Remember("clearVoiceLevel", status.ClearVoiceLevel.ToString(inv));
    }

    // ----- closing: the window goes at once, the player stops behind, and only then is the window destroyed -----

    // ----- subtitle changes that are not saved -----

    SaveAskWindow? saveAsk;
    bool closeDecided;

    // Asks once (a second request while the question is up changes nothing on screen). Saving a subtitle with lines
    // pushed to before the video starts is asked about once more, as with the explorer's own [Save].
    void AskAboutSubtitle(Action<LeaveChoice> answer) =>
        Ask(new SaveAskWindow.Words(ViewerTexts.SubtitleUnsaved, ViewerTexts.SaveAndGo, ViewerTexts.DropAndGo, ViewerTexts.KeepEditing), choice => {
            if (choice != LeaveChoice.Save || engine is not { } player) { answer(choice); return; }
            player.CountEarlyLines(lines => Dispatcher.UIThread.Post(() => {
                if (gone || leaving) return;
                if (lines == 0) { answer(LeaveChoice.Save); return; }
                Ask(new SaveAskWindow.Words(ViewerTexts.SubtitleEarly, ViewerTexts.SaveAnyway, null, ViewerTexts.Cancel) { Count = lines },
                    sure => answer(sure == LeaveChoice.Save ? LeaveChoice.Save : LeaveChoice.Stay));
            }));
        });

    void Ask(SaveAskWindow.Words words, Action<LeaveChoice> answer) {
        if (gone || leaving) return;
        if (saveAsk != null && saveAsk.Asks == words) { saveAsk.Replace(answer); saveAsk.Activate(); return; }
        saveAsk?.Close();
        var ask = new SaveAskWindow(this, words, answer);
        saveAsk = ask;
        ask.Closed += (_, _) => { if (ReferenceEquals(saveAsk, ask)) saveAsk = null; };
        var video = VideoRect();
        ask.ShowAt(new PixelPoint(video.X + video.Width / 2, video.Y + video.Height / 2), ToolWindow.Anchor.Above);
    }

    protected override void OnClosing(WindowClosingEventArgs e) {
        if (!ended && !leaving && explorer is { PendingLine: true } editing) {
            e.Cancel = true;
            editing.FocusLine();
            return;
        }
        if (onlyMoving) {
            bool inFront = IsActive;
            base.OnClosing(e);
            // Back to where it was opened from.
            if (!e.Cancel && inFront && cameFrom is { IsVisible: true } from) Closed += (_, _) => { if (from.WindowState == WindowState.Minimized) from.WindowState = WindowState.Normal; from.Activate(); };
            return;
        }
        // A moving picture that is being put together goes with the window. (With subtitle changes to ask about, the video is
        // there again first: the question comes up over it, and the person may stay.)
        if (moving != null && engine != null && !ended && !leaving && !closeDecided && Status.SubtitleDirty) {
            e.Cancel = true;
            EndMoving();
            Dispatcher.UIThread.Post(() => { if (!gone && !leaving) Close(); }, DispatcherPriority.Background);
            return;
        }
        if (engine != null && !ended && !leaving && !closeCover && Status is { Cover.Unsaved: true } or { CoverComing: true }) {
            // So with a thumbnail that is not saved.
            e.Cancel = true;
            AskAboutCover((leave, saved) => {
                if (!leave || gone) return;
                if (onlyFor != null) { GoBack(saved ? (onlyFor.Existing != null ? CoverTexts.Changed : CoverTexts.Made).Now : null); return; }
                closeCover = true;
                Close();
            });
            return;
        }
        if (engine != null && !ended && !leaving && !closeDecided && Status.SubtitleDirty) {
            // The window stays up until the person has said what to do with the changed subtitle.
            e.Cancel = true;
            var player = engine;
            AskAboutSubtitle(choice => player.LeaveSubtitle(choice, ok => Dispatcher.UIThread.Post(() => {
                if (!ok || gone) return;
                closeDecided = true;
                Close();
            })));
            return;
        }
        // The last window while work goes on: kept in the tray, stopped, or asked about first.
        if (!leaving && !ended && AlbumPlayer.App.Shell.LastWindowGuard.Holds(this, e)) return;
        if (engine != null && !ended) {
            e.Cancel = true;
            if (leaving) return;
            leaving = true;
            // Like a video player: the next large view opens where this one was, maximized when it was (before full screen too).
            // (Not one that was there only to make a thumbnail.)
            var place = PlaceNow;
            if (onlyFor == null && ViewerPlacement.Write(new RectD(place.X, place.Y, place.Width, place.Height), IsMaximizedAsWindow) is { } text) AppState.Remember("viewerPlace", text);
            SaveSound();
            pane.Off();
            DropMoving();
            foreach (var tool in tools.ToArray()) {
                if (!tool.ShowInTaskbar || !tool.WasShown) tool.Close();
                else if (tool.Content is Control body) body.IsEnabled = false;
            }
            if (explorer is { IsVisible: false }) explorer.Show();
            floatHost.IsOpen = false;
            floatMadeHost.IsOpen = false;
            Hide();
            engine.Close();
            return;
        }
        base.OnClosing(e);
    }

    // For the checks.
    /// <summary>A check window is never in front (nothing may take the person's keyboard): it is treated as if it were.</summary>
    internal static bool TreatAsActive { get; set; }
    /// <summary>A check that plays real files makes no sound (the speaker is opened and fed all the same).</summary>
    internal static bool StartMutedForChecks { get; set; }
    /// <summary>For the checks, to measure against: as it was before, a large view opened early goes without the fonts.</summary>
    internal static bool LateFontsForChecks { get; set; }
    internal ControlsMenu? ControlsForChecks => controls;
    /// <summary>For the checks: the right-click menu has been made and put up ahead (and closed again).</summary>
    internal bool ControlsReadyForChecks => menuReady is { AheadForChecks: false } && menuAhead;
    internal SaveAskWindow? SaveAskForChecks => saveAsk;
    internal PickedPartsWindow? PickedPartsForChecks => pickedPartsWindow;
    internal void ShowPickedPartsForChecks(PixelPoint at) => ShowPickedParts(at);
    internal AdjustPanel? AdjustForChecks => adjustPanel;
    internal SubtitleExplorerWindow? ExplorerForChecks => explorer;
    internal void OpenControlsForChecks(PixelPoint at) => ShowControls(at);
}

/// <summary>Which speaker belongs to which monitor, and the volume kept for each speaker. Kept like the other
/// things windows remember ("ui.speaker.&lt;monitor&gt;" = the device and its name).</summary>
public static class SpeakerChoices {
    static string Key(string monitor) => "speaker." + monitor;

    /// <summary>The device chosen for a monitor; "" for the Windows default.</summary>
    public static string DeviceFor(SettingsSnapshot settings, string monitor) {
        string stored = settings.Ui(Key(monitor));
        int cut = stored.IndexOf('\n');
        return cut < 0 ? stored : stored[..cut];
    }

    /// <summary>The name of the speaker chosen for a monitor (so it can still be named while it is unplugged); "" for none.</summary>
    public static string NameFor(SettingsSnapshot settings, string monitor) {
        string stored = settings.Ui(Key(monitor));
        int cut = stored.IndexOf('\n');
        return cut < 0 ? "" : stored[(cut + 1)..];
    }

    /// <summary>Raised on the screen thread when a speaker was chosen for a monitor.</summary>
    public static event Action? Changed;

    /// <summary>The person chose a speaker for a monitor (the controls window, the options): kept, and used at once by every large view there.</summary>
    public static void Choose(string monitor, string device, string name) {
        AppState.Remember(Key(monitor), device.Length == 0 ? null : device + "\n" + name);
        foreach (var window in ViewerWindows.Open_.ToArray()) window.SpeakerChosen();
        Changed?.Invoke();
    }

    /// <summary>Under which name a speaker's volume is kept ("volume" for the Windows default).</summary>
    public static string VolumeKey(string device) => device.Length == 0 ? "volume" : "volume." + device;
}

/// <summary>
/// The large views that are open. Each is its own window; several can be up at once, one beside the other, and
/// the next one opens where the last one was left.
/// </summary>
public static class ViewerWindows {
    static readonly List<ViewerWindow> open = new();   // screen thread only

    public static IReadOnlyList<ViewerWindow> Open_ => open;
    /// <summary>Raised when the last large view is gone for good (its player has stopped).</summary>
    public static event Action? AllClosed;

    /// <summary>Opens a large view on one of these files, from a folder window.</summary>
    public static ViewerWindow? Open(Catalog catalog, IReadOnlyList<ViewerItem> items, int index, Window? from) =>
        Open(catalog, items, index, from, 0);

    internal static ViewerWindow? Open(Catalog catalog, IReadOnlyList<ViewerItem> items, int index, Window? from, double photoSeconds) {
        IoGuard.AssertOnUi();
        if (items.Count == 0) return null;
        using var doing = LagWatch.Doing("large view: opening");
        var window = new ViewerWindow(catalog, items, index) { InitialSlideSeconds = photoSeconds };
        if (from is AlbumPlayer.App.Windows.FolderWindow album) window.FromAlbum(album.PageNow);
        Place(window, from);
        open.Add(window);
        window.Show();
        return window;
    }

    /// <summary>A large view only to make or change a thumbnail, on its scene and with its cut; saved or given up, it
    /// goes and the window it was asked from is in front again. One already up for the same thumbnail comes forward.</summary>
    public static ViewerWindow? MakeCover(Catalog catalog, Covers.CoverRequest request, Window? from, Action<Notice>? tell) {
        IoGuard.AssertOnUi();
        foreach (var other in open)
            if (other.OnlyFor is { } up && PathText.Same(up.Path, request.Path) && up.Existing?.Id == request.Existing?.Id && up.OutsideFile == request.OutsideFile) {
                if (other.WindowState == WindowState.Minimized) other.WindowState = WindowState.Normal;
                other.Activate();
                return other;
            }
        string picture = request.OutsideFile.Length > 0 ? request.OutsideFile
            : request.Existing is { IsOutside: true } own ? PathText.Join(catalog.Paths.CoverFolder(own.Id), own.OutsidePicture) : request.Path;
        var start = request.Start(alone: true);
        var window = new ViewerWindow(catalog, [new ViewerItem(picture, PathText.NameOf(picture), request.Outside ? MediaKind.Photo : FileKinds.Of(PathText.NameOf(picture)), request.Outside ? 0 : request.File?.Size ?? 0) {
            StartMs = start.SceneMs, OnePicture = request.Outside,
        }], 0);
        window.MakeOnly(request, from, tell);
        Place(window, from);
        open.Add(window);
        window.Show();
        return window;
    }

    /// <summary>A large view that is there only to make a moving picture, from the album: made or given up, it goes and the
    /// window it was asked from is in front again.</summary>
    internal static ViewerWindow MakeMoving(Catalog catalog, Making.MovingStart start, Window? from) {
        IoGuard.AssertOnUi();
        string name = PathText.NameOf(start.Path);
        var window = new ViewerWindow(catalog, [new ViewerItem(start.Path, name, FileKinds.Of(name)) { StartMs = start.PositionMs }], 0);
        window.MakeOnlyMoving(start, from);
        Place(window, from);
        open.Add(window);
        window.Show();
        return window;
    }

    internal static void Closed(ViewerWindow window) {
        open.Remove(window);
        if (open.Count > 0) return;
        AllClosed?.Invoke();
        // The scenes handed about while looking (a 4K scene is 33 MB each time one is saved or measured) are let go
        // now rather than whenever memory next runs short: behind, without stopping the screen.
        Task.Delay(1500).ContinueWith(_ => {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
        }, TaskScheduler.Default);
    }

    /// <summary>
    /// A notice from a folder window while a large view is up: it is said in that view's corner, as one line. The view
    /// that is in front, itself or one of its small windows (the controls, the adjust panel, the subtitle explorer); with
    /// none in front, any that is up, as in the old app (GalleryWindow.Notify), unless the person is in a folder window:
    /// the card shows there then, with its buttons, and it covers no video (here the cards are inside the folder window;
    /// the old app's lay over whatever window was in front).
    /// </summary>
    public static bool SayInFront(Notice notice) {
        var up = open.Where(w => w.IsVisible && w.WindowState != WindowState.Minimized && w.Engine != null).ToList();
        var front = up.LastOrDefault(w => w.IsActive || w.OwnedWindows.Any(o => o.IsActive));
        if (front == null && (up.Count == 0 || FolderWindows.Open_.Any(w => w.IsActive))) return false;
        (front ?? up[^1]).SayNotice(notice);
        return true;
    }

    static void Place(ViewerWindow window, Window? from) {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        var spots = Monitors.All();
        var works = spots.Select(s => new RectD(s.Work.Left, s.Work.Top, s.Work.Width, s.Work.Height)).ToList();
        var monitors = spots.Select(s => new RectD(s.Monitor.Left, s.Monitor.Top, s.Monitor.Width, s.Monitor.Height)).ToList();
        var showing = new List<ViewerPlacement.OpenView>();
        foreach (var other in open) {
            if (!other.IsVisible || other.WindowState == WindowState.Minimized) continue;
            var box = other.PlaceNow;
            string key = other.MonitorKey;
            showing.Add(new ViewerPlacement.OpenView(new RectD(box.X, box.Y, box.Width, box.Height), other.IsMaximized, other.IsFullScreen, spots.FindIndex(s => s.Key == key)));
        }
        double scale = from?.RenderScaling ?? 1;
        var spot = ViewerPlacement.Place(showing, works, monitors, AppState.Settings.Ui("viewerPlace"), scale);
        if (spot.Box is { } place) {
            // The scale of the monitor the place is on (windows are sized in units, placed in pixels).
            double there = window.Screens.ScreenFromPoint(new PixelPoint((int)place.Middle.X, (int)place.Middle.Y))?.Scaling ?? scale;
            window.Position = new PixelPoint((int)Math.Round(place.Left), (int)Math.Round(place.Top));
            window.Width = Math.Max(window.MinWidth, place.Width / there);
            window.Height = Math.Max(window.MinHeight, place.Height / there);
            if (spot.FullScreen) window.Opened += (_, _) => { if (!window.IsFullScreen) window.ToggleFullScreen(); };
            else if (spot.Maximized) window.WindowState = WindowState.Maximized;
            return;
        }
        // Nothing remembered: over the folder window it was opened from, at its size.
        if (from == null) { window.WindowStartupLocation = WindowStartupLocation.CenterScreen; return; }
        if (from.WindowState == WindowState.Normal) {
            window.Width = from.Width;
            window.Height = from.Height;
            window.Position = from.Position;
        } else {
            var screen = from.Screens.ScreenFromWindow(from) ?? from.Screens.Primary;
            if (screen != null) {
                double w = Math.Min(1120, screen.WorkingArea.Width / screen.Scaling), h = Math.Min(800, screen.WorkingArea.Height / screen.Scaling);
                window.Width = w;
                window.Height = h;
                window.Position = new PixelPoint(screen.WorkingArea.X + (int)((screen.WorkingArea.Width - w * screen.Scaling) / 2), screen.WorkingArea.Y + (int)((screen.WorkingArea.Height - h * screen.Scaling) / 2));
            }
            if (from.WindowState == WindowState.Maximized) window.WindowState = WindowState.Maximized;
        }
    }

    internal static void OfferAgainForChecks() { }

    internal static void ResetForChecks() { open.Clear(); }
}
