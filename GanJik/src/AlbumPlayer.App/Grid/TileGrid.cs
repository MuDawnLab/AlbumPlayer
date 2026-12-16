using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Grid;

/// <summary>
/// The grid of tiles. One control draws only the rows in view, straight from a finished layout: no control is
/// made per tile, so a hundred thousand files cost what one screenful costs. It has its own scroll bar and keeps
/// its own place, so a new layout (a wider window, a picture whose shape just became known) never moves what the
/// person is looking at.
///
/// It sits inside the window's size scale like everything else, but the tiles are not scaled by it: the cell size
/// is divided by the scale going in, so a tile is as big on screen as "cover size" says. The names under the
/// tiles do grow with "text and button size".
/// </summary>
public sealed class TileGrid : Panel, ICustomHitTest {
    /// <summary>Layouts of this many tiles or fewer are worked out on the spot; bigger ones on a worker, the
    /// screen keeping the layout it has until the new one is ready (measured at step 2: see the design's notes).
    /// While the number of columns is to be chosen several layouts are worked out, and all their tiles count.</summary>
    public const int SyncLimit = 20000;

    readonly Surface surface;
    readonly ScrollBar bar = new() { Orientation = Orientation.Vertical, AllowAutoHide = true, Focusable = false };
    readonly NameCard nameCard = new();
    IReadOnlyList<Tile> tiles = [];
    double[] aspects = [];
    int[] families = [];
    // The similar-photo collection: tiles that start a row of their own (each group); null elsewhere.
    bool[]? newRow;
    // The order is a shuffled one: the ends of rows are filled by swapping places then, whatever the option says.
    bool shuffled;
    GridPlan plan = new([], [], null, 0, true, true, 0);
    GridLayout layout = GridLayout.Empty;
    double layoutWidth = -1, offset;
    int layoutVersion, layoutApplied;
    CancellationTokenSource? layoutWork;
    GridPlan? layoutWorkOf;
    int layoutWorkColumns;
    int tileSize = GridRules.DefaultTile;
    readonly HashSet<int> selected = new();
    int focus = -1, anchor = -1, hover = -1;
    double keepX = -1;
    bool pickMode, wantsDirty = true, settled;
    // A range being drawn with the mouse.
    Point? dragFrom;
    Point dragTo;
    bool dragging, dragAdds, dragToggles;
    HashSet<int>? dragBase;
    readonly DispatcherTimer edgeScroll = new() { Interval = TimeSpan.FromMilliseconds(30) };
    Tile? pendingTop;
    double pendingTopInset;
    bool pendingWhole;   // (the page was at its very top)
    Catalog? catalog;

    /// <summary>A tile was opened (double-click, Enter).</summary>
    public event Action<Tile>? Opened;
    public event Action? SelectionChanged;
    internal event Action? ReplaceFolderSelection;
    /// <summary>The right button was clicked: on a tile (it is selected first) or on empty space (null).</summary>
    public event Action<Tile?, Point>? MenuAsked;
    /// <summary>Every tile in view has its picture, or what stands in for it (its name).</summary>
    public event Action? Settled;
    /// <summary>The person scrolled, clicked or pressed a key here.</summary>
    public event Action? Used;
    /// <summary>A tile was pressed and pulled away: the chosen tiles are being dragged (the press that began it,
    /// and the tile under it). Nothing is asked of any disk here.</summary>
    public event Action<PointerPressedEventArgs, Tile>? DragAsked;
    /// <summary>A mark for made files on a tile was pressed and pulled away: the tile, and the kind the mark says ("webp").</summary>
    public event Action<Tile, string>? MarkDragAsked;
    /// <summary>A range was drawn with the right button (and not let go of again with Esc).</summary>
    public event Action? RangeDrawn;
    /// <summary>A range is being drawn with the mouse.</summary>
    public bool DrawingRange => dragging;
    /// <summary>Tiles that are drawn faded (files that were cut and wait to be pasted). Set by the window.</summary>
    public Func<Tile, bool>? IsFaded { get; set; }

    /// <summary>Draws the tiles again (what is faded changed).</summary>
    public void Redraw() => surface.InvalidateVisual();

    /// <summary>The pictures were let go while the windows were minimized: those in view are asked for again.</summary>
    public void AskAgain() {
        wantsDirty = true;
        surface.InvalidateVisual();
    }

    // A tile that was pressed and may be dragged.
    PointerPressedEventArgs? pressArgs;
    int pressTile = -1;
    Point pressAt;
    bool collapseOnRelease;

    public TileGrid() {
        surface = new Surface(this);
        Children.Add(surface);
        Children.Add(bar);
        Children.Add(nameCard);
        Focusable = true;
        ClipToBounds = true;
        bar.ValueChanged += (_, e) => { if (Math.Abs(e.NewValue - offset) > 0.01) ScrollTo(e.NewValue, fromBar: true); };
        edgeScroll.Tick += (_, _) => EdgeScroll();
        hoverWait.Tick += (_, _) => { hoverWait.Stop(); StartMoving(); };
        wakeWait.Tick += (_, _) => WakeHovered();
        AppState.Follow(this, () => { if (ReadSettings()) Relayout(); else surface.InvalidateVisual(); });
        UiScale.Changed += ScaleChanged;
        DetachedFromVisualTree += (_, _) => { UiScale.Changed -= ScaleChanged; StopMoving(); wakeWait.Stop(); Disconnect(); edgeScroll.Stop(); layoutWork?.Cancel(); };
        AttachedToVisualTree += (_, _) => { UiScale.Changed -= ScaleChanged; UiScale.Changed += ScaleChanged; Connect(); };
        ActualThemeVariantChanged += (_, _) => { surface.ForgetLook(); surface.InvalidateVisual(); };
        ReadSettings();
    }

    void ScaleChanged() { surface.ForgetLook(); Relayout(); }

    void Connect() {
        var now = AppState.Catalog;
        if (ReferenceEquals(now, catalog)) return;
        Disconnect();
        catalog = now;
        if (catalog != null) {
            catalog.TilesArrived += PicturesArrived;
            catalog.TilePlayer.FrameReady += MovingPictureReady;
            catalog.TilePlayer.Refused += MovingRefused;
            catalog.Playing.Began += StopMoving;
        }
    }

    void Disconnect() {
        if (catalog != null) {
            catalog.TilesArrived -= PicturesArrived;
            catalog.TilePlayer.FrameReady -= MovingPictureReady;
            catalog.TilePlayer.Refused -= MovingRefused;
            catalog.Playing.Began -= StopMoving;
            catalog.Tiles.Want(this, []);
        }
        catalog = null;
    }

    // ----- the one tile that moves while the mouse is on it (design 9.6) -----

    /// <summary>How long the mouse rests on a tile before it starts to move.</summary>
    public const int HoverMs = 150;
    readonly DispatcherTimer hoverWait = new() { Interval = TimeSpan.FromMilliseconds(HoverMs) };
    int movingTile = -1;
    long movingToken;
    static long tokens;
    WriteableBitmap? movingPicture;
    bool movingShown;
    int movingPending;
    // A tile without a thumbnail whose original moves: the reading of it that stops when the mouse leaves, and what holds
    // it in memory while it moves.
    CancellationTokenSource? movingStop;
    IDisposable? movingHeld;

    // The mouse came onto another tile (or left): what was moving stops, and the new tile waits its moment.
    void HoverChanged() {
        WakeLater();
        StopMoving();
        if (!hoverPlay || hover < 0 || hover >= tiles.Count) return;
        // (Without a thumbnail: whether its original may move is asked of what is in memory only. Nothing is read yet.)
        if (tiles[hover].Cover is not { HasClip: true } && (catalog == null || !catalog.MayMoveOriginal(tiles[hover], plainSeconds))) return;
        hoverWait.Start();
    }

    void StartMoving() {
        if (catalog == null || hover < 0 || hover >= tiles.Count || layoutApplied != layoutVersion || hover >= layout.Count || dragging) return;
        // (While a 4K video plays, the thumbnails rest.)
        if (catalog.Playing.Heavy && AppState.Settings.Get(AppSettings.RestOthers) == AppSettings.FourKAuto) return;
        if (tiles[hover].Cover is not { HasClip: true } cover) { StartMovingOriginal(); return; }
        var box = PictureBoxOf(hover);
        if (box.IsEmpty) return;
        // As many dots as the tile has on screen, and never more than the video itself has.
        double device = DeviceScale;
        var trim = CoverTrim.Of(cover);
        // (The same place its still cover has: see the drawing.)
        var fit = FillsCells(tiles[hover], layout.Placements[PlacementIndex(hover)], cover.PictureAspect)
            ? GridRules.FillWhole(cover.PictureAspect, box) : GridRules.FitWhole(cover.PictureAspect, box);
        int w = (int)Math.Round(Math.Min(fit.Width * device, cover.Width * (trim?.Inside.Width ?? 1))), h = (int)Math.Round(Math.Min(fit.Height * device, cover.Height * (trim?.Inside.Height ?? 1)));
        if (w < 8 || h < 8) return;
        movingTile = hover;
        movingToken = Interlocked.Increment(ref tokens);
        movingShown = false;
        catalog.TilePlayer.Play(catalog.Paths.ClipFile(cover.Id, cover.Revision), w, h, movingToken, trim);
    }

    // A tile without a thumbnail: its original is read behind, whole into memory, and moves from its beginning once it is there. What
    // moves takes exactly the place and shape of the still picture: it is asked for in that picture's
    // shape, as big as the tile shows it, and is drawn the same way.
    void StartMovingOriginal() {
        var tile = tiles[hover];
        if (catalog is not { } now || !now.MayMoveOriginal(tile, plainSeconds)) return;
        if (now.Tiles.Get(Catalog.MemoryKeyOf(tile), out uint average) is not { } still) return;
        var box = PictureBoxOf(hover);
        if (box.IsEmpty) return;
        double device = DeviceScale, read = still.PixelSize.Width / (double)Math.Max(1, still.PixelSize.Height), known = tile.Aspect;
        var fit = FillsCells(tile, layout.Placements[PlacementIndex(hover)], known > 0 ? known : read)
            ? GridRules.FillWhole(read, box) : GridRules.FitWhole(read, box);
        int w = (int)Math.Round(fit.Width * device), h = (int)Math.Round(fit.Height * device);
        if (w < 8 || h < 8) return;
        movingTile = hover;
        long token = movingToken = Interlocked.Increment(ref tokens);
        movingShown = false;
        var stop = movingStop = new CancellationTokenSource();
        now.ReadToMove(tile, w, h, surface.UnderOf(tile, average), plainSeconds, stop.Token, move => {
            if (movingToken != token || catalog == null) { if (move != null) LetGoLater(move.Held); return; }
            if (move == null) { StopMoving(); return; }
            movingHeld = move.Held;
            catalog.TilePlayer.Play(move.Address, w, h, token, null, move.Options, move.Check);
        });
    }

    // ----- waking the drive of the tile the mouse rests on -----

    // Once the mouse has rested on a tile for a moment (AppSettings.WakeHoverSeconds), the drive its file is on is woken behind, so that
    // a drive that was asleep is turning by the time the file is opened (Catalog.WakeDrive: a small read, nothing written; not for a
    // drive read a moment ago, one that files are moved or copied on, or an SSD).
    readonly DispatcherTimer wakeWait = new();

    void WakeLater() {
        wakeWait.Stop();
        if (!wakeOnHover || catalog == null || hover < 0 || hover >= tiles.Count || dragging) return;
        if (wakeHoverSeconds <= 0) { WakeHovered(); return; }
        wakeWait.Interval = TimeSpan.FromSeconds(wakeHoverSeconds);
        wakeWait.Start();
    }

    void WakeHovered() {
        wakeWait.Stop();
        if (wakeOnHover && catalog != null && hover >= 0 && hover < tiles.Count && !dragging) catalog.WakeDrive(tiles[hover].Path);
    }

    // What was read of an original is let go a moment after the player was stopped (it may be reading from it this very instant).
    static void LetGoLater(IDisposable held) => DispatcherTimer.RunOnce(held.Dispose, TimeSpan.FromSeconds(1));

    // A video the player looked at is not one that moves (longer than asked, of another shape, HDR, or it can't be played): its tile
    // stays still, and what was found is remembered while the program runs.
    void MovingRefused(long token, double ms, bool still) => Dispatcher.UIThread.Post(() => {
        if (token == 0 || token != movingToken || movingTile < 0 || movingTile >= tiles.Count) return;
        catalog?.NoteHover(tiles[movingTile], ms, still);
        StopMoving();
    });

    /// <summary>The tile goes back to its still cover (the mouse left, a click, a key, a scroll).</summary>
    void StopMoving() {
        hoverWait.Stop();
        if (movingTile < 0) return;
        movingTile = -1;
        movingToken = 0;
        movingShown = false;
        catalog?.TilePlayer.Stop();
        // (An original being read stops being read, and one in memory is let go.)
        if (movingStop is { } stop) { movingStop = null; stop.Cancel(); }
        if (movingHeld is { } held) { movingHeld = null; LetGoLater(held); }
        surface.InvalidateVisual();
    }

    // Called on the player's worker for every new picture: the screen fetches the newest one when it next draws.
    void MovingPictureReady() {
        if (Interlocked.Exchange(ref movingPending, 1) != 0) return;
        Dispatcher.UIThread.Post(TakeMovingPicture, DispatcherPriority.Render);
    }

    void TakeMovingPicture() {
        Volatile.Write(ref movingPending, 0);
        // (Every grid hears of every new picture: only the one with a tile moving fetches it, or the other
        // window would take the pictures away from it.)
        if (movingTile < 0) return;
        var player = catalog?.TilePlayer;
        var frame = player?.Take();
        if (frame == null || player == null) return;
        try {
            // A picture of a tile the mouse has left already is not shown anywhere.
            if (movingTile < 0 || frame.Token != movingToken) return;
            using var doing = LagWatch.Doing("tile grid: a moving tile's picture");
            if (movingPicture == null || movingPicture.PixelSize.Width != frame.Width || movingPicture.PixelSize.Height != frame.Height) {
                movingPicture?.Dispose();
                movingPicture = new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque);
            }
            using (var locked = movingPicture.Lock()) frame.CopyTo(locked.Address, locked.RowBytes);
            movingShown = true;
            MovingPicturesShown++;
            surface.InvalidateVisual();
        } finally { player.Return(frame); }
    }

    // The shape of what a tile shows, as far as it is known without its picture; 0 when it is not.
    // A photo or video without a thumbnail, which the person has fill its cells (where photos are compared all of each is shown).
    bool Plain(Tile tile) => fillPlain && tile.Cover == null && tile.Similar == null;

    static double ShapeOf(Tile tile) => Catalog.PictureShapeOf(tile) is > 0 and var own ? own : tile.Aspect;

    // Does a tile's picture of this shape fill its cells (some of its edges not seen), or show whole inside them? A tile
    // made narrower or wider to fill the end of its row ('잘라서 맞추기') is cut to fill its cells where, without a thumbnail,
    // it would fill the cells its shape asks for; a thumbnail, a very long one and the similar-photo collection show
    // whole in them, smaller.
    bool FillsCells(Tile tile, Placement placement, double shape) => placement.Fitted
        ? Plain(tile) && GridRules.Fills(shape, placement.Natural * cellShape, true)
        : GridRules.Fills(shape, placement.Span * cellShape, Plain(tile));

    // Where a tile's picture is drawn, in the surface's own units (the same numbers the drawing uses).
    RectD PictureBoxOf(int tile) {
        if (tile < 0 || tile >= layout.Count) return RectD.Empty;
        var placement = layout.Placements[PlacementIndex(tile)];
        if (placement.Tile != tile) return RectD.Empty;
        double cell = layout.CellWidth, half = GridRules.Gap / 2 / UiScale.Current;
        double top = layout.RowTop(layout.RowOfTile(tile)) - offset;
        double x0 = placement.Column * cell + half, x1 = (placement.Column + placement.Span) * cell - half;
        return new RectD(x0, top + half, Math.Max(1, x1 - x0), Math.Max(1, layout.PictureHeight - 2 * half));
    }

    /// <summary>For the checks: how many pictures of a moving tile were put on screen.</summary>
    internal int MovingPicturesShown { get; private set; }
    internal int MovingTileForChecks => movingShown ? movingTile : -1;
    /// <summary>For the checks: the mouse is on this tile (as if it had rested there).</summary>
    internal void HoverForChecks(int tile) {
        hover = tile;
        HoverChanged();
        if (tile >= 0) { hoverWait.Stop(); StartMoving(); }
    }

    void PicturesArrived() {
        wantsDirty = true;
        surface.InvalidateVisual();
    }

    // ----- what it shows -----

    double cellShape = 0.75;
    bool wide = true, hoverPlay = true, coverTimes, fillPlain = true, madeMarks = true, wakeOnHover = true, openByDoubleClick = true;
    double wakeHoverSeconds = 0.3;
    // How many seconds a video without a thumbnail may last to move in its tile (0: none moves; GIFs and WebPs do).
    int plainSeconds = 15;
    string gaps = AppSettings.GapsNone;
    // What is drawn in the cells left empty at the end of a row, and whether the page is sorted by date modified (the
    // date says the next row's month then).
    string gapLook = AppSettings.GapLinen;
    string gapDateUnit = AppSettings.GapDateDay;
    bool byDate;
    int nameLines;
    string mark = AppSettings.MarkFormat;

    bool ReadSettings() {
        var s = AppState.Settings;
        bool cells = cellShape != s.CellShape || wide != s.Get(AppSettings.WideTiles) || gaps != s.Get(AppSettings.FillGaps), changed = cells || nameLines != s.NameLines;
        cellShape = s.CellShape; wide = s.Get(AppSettings.WideTiles); gaps = s.Get(AppSettings.FillGaps); nameLines = s.NameLines;
        gapLook = s.Get(AppSettings.GapLook);
        gapDateUnit = s.Get(AppSettings.GapDateUnit);
        if (cells) { columnsFor.Clear(); columnsBefore.Clear(); MakePlan(); }
        hoverPlay = s.Get(AppSettings.HoverPlay);
        plainSeconds = s.Get(AppSettings.HoverVideoSeconds);
        wakeOnHover = s.Get(AppSettings.WakeOnHover);
        wakeHoverSeconds = s.Get(AppSettings.WakeHoverSeconds);
        openByDoubleClick = s.Get(AppSettings.OpenBy) != AppSettings.OpenSingle;
        if (!wakeOnHover) wakeWait.Stop();
        coverTimes = s.Get(AppSettings.CoverTimes);
        madeMarks = s.Get(AppSettings.MadeMarks);
        // (A picture that fills its cells is read a little bigger: asked for again.)
        if (fillPlain != s.Get(AppSettings.FillTiles)) { fillPlain = !fillPlain; wantsDirty = true; }
        mark = s.Get(AppSettings.TileMark);
        if (!hoverPlay) StopMoving();
        return changed;
    }

    public IReadOnlyList<Tile> Tiles => tiles;
    public GridLayout Layout => layout;
    public int Columns => layout.Columns;

    /// <summary>The width a cell aims for, in screen units (60 to 480): "cover size". Each window has its own.</summary>
    public int TileSize {
        get => tileSize;
        set {
            int clamped = Math.Clamp(value, GridRules.SmallestTile, GridRules.LargestTile);
            if (clamped == tileSize) return;
            tileSize = clamped;
            Relayout();
        }
    }

    /// <summary>[Select]: one click chooses or lets go of a tile, a click on empty space keeps what is chosen.</summary>
    public bool PickMode {
        get => pickMode;
        set { pickMode = value; surface.InvalidateVisual(); }
    }

    /// <summary>
    /// Shows these tiles. What was selected and where the page was scrolled to are found again by file (the tiles
    /// are new objects after every reading, the files are not), unless <paramref name="fromTop"/> says the page is a new one.
    /// </summary>
    /// <param name="shuffle">The tiles are in a shuffled order.</param>
    /// <param name="byDate">They are sorted by date modified.</param>
    /// <param name="place">Another number for every place that is gone to: how many columns show is decided anew there, and only
    /// there (the same place in another order, filtered or searched keeps them). Without it every page from the top is a new place.</param>
    public void SetTiles(IReadOnlyList<Tile> next, bool fromTop, string? topTile = null, bool shuffle = false, int? place = null, bool byDate = false, bool keepSelection = false) {
        using var doing = LagWatch.Doing("tile grid: new tiles");
        Connect();
        bool newPlace = place == null ? fromTop : place != placeShown;
        placeShown = place;
        // A range being drawn was drawn over the old tiles: what it held are their numbers, which mean other tiles
        // (or none) from here on. What is chosen so far stays chosen; the drawing ends.
        if (dragFrom != null) EndDrag();
        var chosen = selected.Count > 0 && (!fromTop || keepSelection && !newPlace) ? selected.Where(i => i < tiles.Count).Select(i => tiles[i]).ToList() : null;
        bool keepFocus = !fromTop || keepSelection && !newPlace;
        Tile? focused = keepFocus && focus >= 0 && focus < tiles.Count ? tiles[focus] : null;
        Tile? anchored = keepFocus && anchor >= 0 && anchor < tiles.Count ? tiles[anchor] : null;
        var precedingTiles = tiles;
        if (!fromTop && pendingTop == null) RememberTop();
        // (The tile that was moving is found again below, by its file, when the mouse is still on it.)
        Tile? hovered = !fromTop && hover >= 0 && hover < tiles.Count ? tiles[hover] : null;
        // The button is held on a tile: that file is found again below, or the press is forgotten (its number would mean another file).
        Tile? pressed = !fromTop && pressArgs != null && pressTile >= 0 && pressTile < tiles.Count ? tiles[pressTile] : null;
        bool collapse = collapseOnRelease;
        StopMoving();
        GridLayout? kept = null;
        bool foundRemoval = false, resizedCover = false, changedGroup = false;
        if (!fromTop && !newPlace && place != null && LaidOut && tiles.Count > 0 && next.Count > 0 && layoutWidth == surface.Bounds.Width) {
            var where = new Dictionary<string, int>(next.Count, StringComparer.Ordinal);
            for (int i = 0; i < next.Count; i++) where.TryAdd(Identity(next[i]), i);
            int[] changes = new int[tiles.Count];
            Array.Fill(changes, -1);
            int found = 0;
            for (int i = 0; i < tiles.Count; i++) {
                if (!where.Remove(Identity(tiles[i]), out int at)) continue;
                changes[i] = at;
                found++;
            }
            if (found < Math.Min(next.Count, tiles.Count)) {
                var files = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (int at in where.Values) files.TryAdd(next[at].Path, at);
                for (int i = 0; i < tiles.Count; i++) {
                    if (changes[i] >= 0 || !files.Remove(renames.GetValueOrDefault(tiles[i].Path, tiles[i].Path), out int at)) continue;
                    changes[i] = at;
                    found++;
                }
            }
            // Only a newly made or changed cover can ask for a new width. A file's
            // dimensions arriving in the background must not move the other tiles.
            int CoverSpan(int old, int at) {
                if (next[at].Cover is not { } cover) return 0;
                if (old >= 0 && tiles[old].Cover is { } prior && prior.Id == cover.Id &&
                    prior.Revision == cover.Revision && prior.Width == cover.Width && prior.Height == cover.Height) return 0;
                int span = GridRules.SpanOf(cover.Aspect, cellShape, layout.Columns, wide);
                if (old >= 0 && layout.PlacementOf(old).Span != span) resizedCover = true;
                return span;
            }
            if (found > 0) {
                // The list groups a file's covers together, but the file itself can have
                // a different position on screen. Only reorder within those same slots.
                Dictionary<int, int>? through = null;
                Dictionary<int, int>? used = null;
                foreach (var p in layout.Placements) {
                    int at = changes[p.Tile];
                    if (at < 0 || next[at] is not { Cover: { } cover, CoverCount: > 1, CoverNumber: > 0, Similar: null } tile) continue;
                    int first = at - tile.CoverNumber + 1, last = first + tile.CoverCount - 1;
                    if (first < 0 || last >= next.Count || next[first].Cover?.ItemId != cover.ItemId || next[last].Cover?.ItemId != cover.ItemId) continue;
                    used ??= [];
                    int slot = used.TryGetValue(first, out int previous) ? previous + 1 : first;
                    used[first] = slot;
                    if (slot != at) { changes[p.Tile] = slot; changedGroup = true; }
                }
                if (used != null) foreach (var (first, slot) in used) {
                    int last = first + next[first].CoverCount - 1;
                    if (slot < last) { (through ??= [])[slot] = last; changedGroup = true; }
                }
                kept = layout.KeepCells(changes, next.Count, CoverSpan, through);
                foundRemoval = found < tiles.Count;
            }
        }
        if (fromTop) { slideFrom = null; leaving = null; renames.Clear(); pendingTop = null; }
        else if (kept != null) {
            bool moved = foundRemoval || resizedCover || changedGroup;
            if (moved) CapturePlaces(null);
            // Removing a row above the viewport changes the row numbers, so keep
            // the same visible tile and inset. At the top, always fill from row zero.
            if (!moved || pendingWhole) pendingTop = null;
        }
        else RememberPlaces(next);
        tiles = next;
        aspects = new double[next.Count];
        families = new int[next.Count];
        for (int i = 0; i < next.Count; i++) { aspects[i] = next[i].Aspect; families[i] = next[i].Family; }
        newRow = null;
        for (int i = 0; i < next.Count; i++) if (next[i].Similar is { StartsGroup: true }) (newRow ??= new bool[next.Count])[i] = true;
        shuffled = shuffle;
        this.byDate = byDate;
        int originals = plan.Originals;
        MakePlan();
        ForgetColumns(newPlace, originals);
        selected.Clear();
        focus = anchor = hover = -1;
        pressTile = -1;
        collapseOnRelease = false;
        if (chosen != null || focused != null || anchored != null || topTile != null || hovered != null || pressed != null) {
            var where = new Dictionary<string, int>(next.Count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < next.Count; i++) where[Identity(next[i])] = i;
            // (A file that just got its first cover, or lost its last one, is the same tile; it is known by another name then.)
            Dictionary<string, int>? firstOf = null;
            Dictionary<(ulong Id, long Cover), int>? byNumber = null;
            bool Find(Tile tile, out int at) {
                bool SameFile(int i) => tile.File.FileId == 0 || next[i].File.FileId == 0 || next[i].File.FileId == tile.File.FileId;
                if (where.TryGetValue(Identity(tile), out at) && SameFile(at)) return true;
                if ((at = FindRenamed(tile, next, where)) >= 0 && SameFile(at)) return true;
                // A name swap can reach a second window before the rename notification.
                // Follow the file within this folder even when its old name still exists.
                if (tile.File.FileId != 0) {
                    if (byNumber == null) {
                        byNumber = new();
                        for (int i = 0; i < next.Count; i++) if (next[i].File.FileId != 0) {
                            byNumber.TryAdd((next[i].File.FileId, next[i].Cover?.Id ?? 0), i);
                            byNumber.TryAdd((next[i].File.FileId, 0), i);
                        }
                    }
                    if ((byNumber.TryGetValue((tile.File.FileId, tile.Cover?.Id ?? 0), out at) ||
                        byNumber.TryGetValue((tile.File.FileId, 0), out at)) &&
                        StringComparer.OrdinalIgnoreCase.Equals(tile.Folder, next[at].Folder)) return true;
                    return false;
                }
                if (tile.Cover != null) return where.TryGetValue(tile.Path, out at) && next[at].Cover == null;
                if (firstOf == null) {
                    firstOf = new Dictionary<string, int>(next.Count, StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < next.Count; i++) if (next[i].Cover != null) firstOf.TryAdd(next[i].Path, i);
                }
                return firstOf.TryGetValue(tile.Path, out at);
            }
            // The mouse has not moved: the tile under it is the same file (its cover may just have got its few seconds).
            if (hovered != null && Find(hovered, out int under)) hover = under;
            if (pressed != null && Find(pressed, out int held)) { pressTile = held; collapseOnRelease = collapse; }
            if (chosen != null) foreach (var tile in chosen) if (Find(tile, out int at)) selected.Add(at);
            if (focused != null && Find(focused, out int f)) focus = f;
            if (anchored != null && Find(anchored, out int a)) anchor = a;
            if (topTile != null) {
                if (where.TryGetValue(topTile, out int t)) pendingTop = next[t];
                else if (!newPlace && keepSelection && next.Count > 0) {
                    int previous = 0;
                    while (previous < precedingTiles.Count && Identity(precedingTiles[previous]) != topTile) previous++;
                    if (previous < precedingTiles.Count) {
                        for (int i = previous + 1; i < precedingTiles.Count; i++)
                            if (where.TryGetValue(Identity(precedingTiles[i]), out int after)) { pendingTop = next[after]; break; }
                        if (pendingTop == null) for (int i = previous - 1; i >= 0; i--)
                            if (where.TryGetValue(Identity(precedingTiles[i]), out int before)) { pendingTop = next[before]; break; }
                    }
                }
                if (pendingTop != null) { pendingTopInset = 0; pendingWhole = false; }
            }
        }
        if (pressTile < 0) pressArgs = null;
        if (renames.Count > 0) {
            // A records update can precede the directory update. Keep the mapping
            // until the new names have actually been used to restore the selection.
            var paths = next.Select(t => t.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string path in renames.Where(p => paths.Contains(p.Value)).Select(p => p.Key).ToArray())
                renames.Remove(path);
        }
        if (fromTop && pendingTop == null) offset = 0;
        settled = false;
        FirstDrawAt = SettledAt = -1;
        surface.ForgetNames();
        if (kept == null) Relayout();
        else Apply(kept, layoutWidth, ++layoutVersion);
        if (hover >= 0) { HoverChanged(); nameCard.Move(TileBoxOf(hover)); } else nameCard.Hide();
        if (chosen != null && chosen.Count != selected.Count) SelectionChanged?.Invoke();
    }

    // Files that are being given, or were just given, another name: their tiles are found again under it.
    readonly Dictionary<string, string> renames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>This file is being given another name: what is chosen stays chosen.</summary>
    public void RenamingTogether(IReadOnlyList<(string From, string To)> plan) {
        foreach (var pair in plan) renames.Remove(pair.To);
        foreach (var pair in plan) renames[pair.From] = pair.To;
    }

    public void Renaming(string from, string to) { if (!PathText.Same(from, to)) { renames.Remove(to); renames[from] = to; } }

    // A renamed file's tile in the new list: the same cover under its new name, or (its covers may come a moment after its
    // name, or before) any tile of the file.
    int FindRenamed(Tile tile, IReadOnlyList<Tile> next, Dictionary<string, int> where) {
        if (renames.Count == 0) return -1;
        string path = tile.Path;
        if (renames.TryGetValue(path, out string? to)) path = to;
        else if (!renames.ContainsValue(path)) return -1;
        if (tile.Cover != null && where.TryGetValue(path + "|" + tile.Cover.Id, out int at) || where.TryGetValue(path, out at)) return at;
        for (int i = 0; i < next.Count; i++) if (PathText.Same(next[i].Path, path)) return i;
        return -1;
    }

    /// <summary>What a tile is known by across readings: its file, and its cover if it shows one.</summary>
    public static string Identity(Tile tile) => tile.Cover == null ? tile.Path : tile.Path + "|" + tile.Cover.Id;

    /// <summary>The tile at the top of the page now, to come back to later; "" when the page is empty.</summary>
    public string TopTile {
        get {
            int row = layout.Rows > 0 ? layout.RowAt(offset + 1) : -1;
            if (row < 0 || layout.RowStart(row) >= layout.Count) return "";
            // (A big list's layout comes a frame or two after its tiles: its numbers may be those of the list before.)
            int tile = EarliestOf(row);
            return tile < tiles.Count ? Identity(tiles[tile]) : "";
        }
    }

    /// <summary>The same when the page is scrolled; null while it is at its top (then that is where it stays).</summary>
    public string? TopTileIfScrolled => offset > 0.5 ? TopTile : null;

    // ----- layout -----

    void MakePlan() {
        // (The similar-photo collection: each group starts a row, and nothing but the very next file ever fills one.)
        // In shuffled order, tiles are swapped to fill row gaps regardless of the gap setting.
        int reach = newRow != null ? 0 : shuffled ? GridRules.ShuffledReach : gaps == AppSettings.GapsSwap ? GridRules.NearReach : 0;
        bool crop = gaps == AppSettings.GapsCrop && reach == 0, fill = gaps != AppSettings.GapsNone && gaps != AppSettings.GapsCrop;
        if (!plan.IsOf(aspects, families, newRow, cellShape, wide, fill, reach, crop)) plan = new GridPlan(aspects, families, newRow, cellShape, wide, fill, reach, crop);
    }

    // How many columns show where the tile size gives so many (GridPlan.Choose). Decided when a place is gone to and kept while it
    // is on screen: shuffling, sorting, filtering or searching, a file that comes or goes, or a thumbnail that is made does not
    // change how big the tiles are.
    readonly Dictionary<int, int> columnsFor = new(), columnsBefore = new();
    int knownThen, unknownThen;
    int? placeShown;
    bool inUse;

    /// <summary>The person scrolled, clicked or pressed a key at this place: from here on its columns stay as they are.</summary>
    public void InUse() {
        if (inUse) return;
        inUse = true;
        // (While no shape was known they were not decided yet: the ones that show are the ones.)
        if (plan.ChoosesColumns && LaidOut && tiles.Count > 0) columnsFor.TryAdd(AskedColumns(layoutWidth), layout.Columns);
    }

    int AskedColumns(double width) => GridRules.ColumnsFor(width * UiScale.Current, tileSize, cellShape);

    void ForgetColumns(bool newPlace, int originals) {
        if (newPlace) { columnsFor.Clear(); columnsBefore.Clear(); inUse = false; return; }
        if (inUse || columnsFor.Count == 0) return;
        // Decided anew, with the number that shows taken where it is as good: once at least as many shapes were learned as were
        // known then (a folder that is opened for the first time), and when a list that was still being read comes in.
        bool learned = unknownThen - plan.Unknown >= Math.Max(1, knownThen);
        bool came = plan.Originals >= 2 * originals && plan.Originals - originals > Math.Max(1, layout.Columns);
        if (!learned && !came) return;
        columnsBefore.Clear();
        foreach (var (asked, shown) in columnsFor) columnsBefore[asked] = shown;
        columnsFor.Clear();
    }

    // Of the tiles of a row, the one that comes first in the list: it stays in its row best when places are swapped anew.
    int EarliestOf(int row) {
        int tile = int.MaxValue;
        for (int p = layout.RowStart(row); p < layout.RowEnd(row); p++) tile = Math.Min(tile, layout.Placements[p].Tile);
        return tile;
    }

    void RememberTop() {
        if (layout.Rows == 0 || tiles.Count == 0) { pendingTop = null; return; }
        int row = layout.RowAt(offset);
        if (layout.RowStart(row) >= layout.Count) { pendingTop = null; return; }
        int tile = EarliestOf(row);
        if (tile >= tiles.Count) { pendingTop = null; return; }
        pendingTop = tiles[tile];
        pendingTopInset = offset - layout.RowTop(row);
        pendingWhole = offset < 0.5;
    }

    /// <summary>Works the layout out again for the width, tile size and settings of now. Small lists at once; big
    /// ones on a worker, the old layout staying on screen for the frame or two that takes.</summary>
    void Relayout() {
        double width = surface.Bounds.Width;
        if (width < 8) { layoutWidth = -1; return; }
        if (pendingTop == null && layout.Rows > 0) RememberTop();
        int asked = AskedColumns(width);
        int decided = columnsFor.GetValueOrDefault(asked, plan.ChoosesColumns ? 0 : asked), shown = columnsBefore.GetValueOrDefault(asked);
        var names = nameLines < 0 ? surface.NameWidths : null;
        var (now, list, shape, lines) = (plan, tiles, cellShape, Math.Max(0, nameLines));
        GridLayout Make(CancellationToken stop) {
            int columns = decided > 0 ? decided : now.Choose(asked, shown, stop);
            var packing = now.Packing(columns, stop);
            double cell = width / columns;
            byte[]? whole = null;
            if (names != null) {
                double room = Math.Max(20, cell - GridRules.Gap - 6);
                whole = new byte[list.Count];
                for (int i = 0; i < whole.Length; i++) {
                    if ((i & 0x3FFF) == 0) stop.ThrowIfCancellationRequested();
                    whole[i] = (byte)names.Lines(list[i].Name, room);
                }
            }
            return new GridLayout(packing, cell, shape, lines, whole);
        }
        void Decide(GridLayout made) {
            if (!now.ChoosesColumns || list.Count == 0 || now.Known == 0 && !inUse) return;
            if (columnsFor.Count == 0) (knownThen, unknownThen) = (now.Known, now.Unknown);
            columnsFor[asked] = made.Columns;
        }
        int version = ++layoutVersion;
        // (While an edge is dragged the packing is there already: only where the rows begin is worked out.)
        int passes = (decided == 0 ? 3 : now.Ready(decided) == null ? 1 : 0) + (names != null ? 1 : 0);
        bool atOnce = (long)tiles.Count * passes <= SyncLimit;
        // It is being worked out already, for a width of a moment ago: the rows are the same ones.
        if (!atOnce && names == null && layoutWork is { IsCancellationRequested: false } && ReferenceEquals(layoutWorkOf, now) && layoutWorkColumns == asked) return;
        layoutWork?.Cancel();
        layoutWork = null;
        if (atOnce) {
            var made = Make(CancellationToken.None);
            Decide(made);
            Apply(made, width, version);
            return;
        }
        var work = layoutWork = new CancellationTokenSource();
        var token = work.Token;
        (layoutWorkOf, layoutWorkColumns) = (names == null ? now : null, asked);
        Task.Run(() => Make(token), token).ContinueWith(task => {
            if (token.IsCancellationRequested) return;
            Dispatcher.UIThread.Post(() => {
                if (!ReferenceEquals(layoutWork, work)) return;
                layoutWork = null;
                if (!task.IsCompletedSuccessfully) return;
                if (ReferenceEquals(plan, now)) Decide(task.Result);
                if (version == layoutVersion) Apply(task.Result, width, version); else Relayout();
            }, DispatcherPriority.Render);
        }, TaskScheduler.Default);
    }

    void Apply(GridLayout next, double width, int version) {
        using var doing = LagWatch.Doing("tile grid: new layout");
        // While the width keeps changing (an edge is being dragged) the names keep the wrapping they have, a few
        // pixels off at most; they are laid out exactly once the width has rested for a moment.
        bool resizing = layoutWidth > 0 && Math.Abs(width - layoutWidth) > 0.01 && Math.Abs(next.CellWidth - layout.CellWidth) < 4 && ReferenceEquals(namesFor, tiles);
        layout = next;
        layoutWidth = width;
        layoutApplied = version;
        if (pendingTop != null) {
            int at = IndexOf(pendingTop);
            // (The first file of the list may come to the second row when places are swapped: the top of the page is the top.)
            if (at == 0 && pendingWhole) offset = 0;
            else if (at >= 0) offset = layout.RowTop(layout.RowOfTile(at)) + Math.Min(pendingTopInset, layout.RowHeight(layout.RowOfTile(at)) - 1);
            pendingTop = null;
        }
        if (focus >= tiles.Count) focus = -1;
        keepX = -1;
        ClampOffset();
        SyncBar();
        if (slideWaits) { slideWaits = false; slideBegan = Stopwatch.GetTimestamp(); }
        if (pendingReveal != null) {
            int shown = IndexOf(pendingReveal);
            pendingReveal = null;
            if (shown >= 0) BringIntoView(shown);
        }
        if (leaving != null && !tiles.Any(leaving)) {
            leaving = null;
            if (layout.Count > 0) {
                int came = layout.Placements[Math.Min(leavingAt, layout.Count - 1)].Tile;
                SelectOnly(came);
                BringIntoView(came);
            }
        }
        if (resizing) {
            exactNames ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            exactNames.Tick -= ExactNames;
            exactNames.Tick += ExactNames;
            exactNames.Stop();
            exactNames.Start();
        } else surface.ForgetNames();
        namesFor = tiles;
        wantsDirty = true;
        surface.InvalidateVisual();
    }

    // ----- tiles that leave: the ones behind them slide forward, and the one that comes to the place is chosen (the old app's
    // RemoveTiles, Reflow and DeleteSelected) -----

    const double SlideMs = 220;
    // Where the tiles in view were on screen when the list changed, and the ones that joined it.
    Dictionary<string, Point>? slideFrom;
    readonly HashSet<string> slideFresh = new(StringComparer.OrdinalIgnoreCase);
    long slideBegan;
    bool slideWaits;
    Func<Tile, bool>? leaving;
    int leavingAt;

    /// <summary>These tiles are about to leave the page: once they have, the tile that came to the place of the first of
    /// them is chosen, as in File Explorer.</summary>
    public void ChooseNextAfter(Func<Tile, bool> going) {
        if (layout.Count == 0 || layoutApplied != layoutVersion) return;
        int first = int.MaxValue;
        for (int i = 0; i < tiles.Count; i++) if (going(tiles[i])) first = Math.Min(first, PlacementIndex(i));
        if (first == int.MaxValue) return;
        leaving = going;
        leavingAt = first;
    }

    /// <summary>They did not leave.</summary>
    public void StopChoosingNext() => leaving = null;

    static bool SameFile(Tile a, Tile b) =>
        string.Equals(a.File.Name, b.File.Name, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Folder, b.Folder, StringComparison.OrdinalIgnoreCase);

    // Called before the list is another one. The tiles slide when all that happened is that some left or that covers joined
    // their own originals; another order or other files just show. (Nothing is kept for a very big list.)
    void RememberPlaces(IReadOnlyList<Tile> next) {
        if (tiles.Count > SyncLimit || next.Count > SyncLimit || layout.Rows == 0 || layout.Count != tiles.Count || layoutApplied != layoutVersion) { slideFrom = null; return; }
        int at = 0;
        bool changed = false;
        List<Tile>? joined = null;
        for (int i = 0; i < next.Count; i++)
            while (true) {
                if (at < tiles.Count && (tiles[at].Cover?.Id ?? 0) == (next[i].Cover?.Id ?? 0) && SameFile(tiles[at], next[i])) { at++; break; }
                if (i > 0 && SameFile(next[i - 1], next[i]) || at < tiles.Count && SameFile(tiles[at], next[i])) { (joined ??= []).Add(next[i]); changed = true; break; }
                if (at >= tiles.Count) { slideFrom = null; return; }
                at++;
                changed = true;
            }
        if (!changed && at >= tiles.Count) return;   // (the same list read anew: what slides goes on)
        CapturePlaces(joined);
    }

    internal bool SlidingForChecks => slideFrom != null;
    void CapturePlaces(List<Tile>? joined) {
        double left = SlideLeft(), cell = layout.CellWidth, half = GridRules.Gap / 2 / UiScale.Current;
        var was = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase);
        int first = layout.RowAt(offset), last = layout.RowAt(offset + ViewHeight);
        for (int row = first; row <= last && row < layout.Rows; row++)
            for (int p = layout.RowStart(row); p < layout.RowEnd(row); p++) {
                var placement = layout.Placements[p];
                string id = Identity(tiles[placement.Tile]);
                var here = new Point(placement.Column * cell + half, layout.RowTop(row) - offset + half);
                if (slideFrom != null && slideFrom.TryGetValue(id, out var from)) here += (from - here) * left;
                was[id] = here;
            }
        slideFrom = was;
        slideFresh.Clear();
        if (joined != null) foreach (var tile in joined) if (!was.ContainsKey(Identity(tile))) slideFresh.Add(Identity(tile));
        slideWaits = true;
        slideBegan = Stopwatch.GetTimestamp();
    }

    // How much of the way is left: 1 at the start, 0 when the tiles are where they belong.
    double SlideLeft() {
        if (slideFrom == null) return 0;
        double t = Stopwatch.GetElapsedTime(slideBegan).TotalMilliseconds / SlideMs;
        if (t >= 1) { slideFrom = null; return 0; }
        double rest = 1 - Math.Max(0, t);
        return rest * rest * rest;
    }

    DispatcherTimer? exactNames;
    object? namesFor;

    void ExactNames(object? sender, EventArgs e) {
        exactNames?.Stop();
        surface.ForgetNames();
        surface.InvalidateVisual();
    }

    int IndexOf(Tile tile) {
        string id = Identity(tile);
        for (int i = 0; i < tiles.Count; i++) if (ReferenceEquals(tiles[i], tile)) return i;
        for (int i = 0; i < tiles.Count; i++) if (string.Equals(Identity(tiles[i]), id, StringComparison.OrdinalIgnoreCase)) return i;
        // (Its first cover came, or its last one went.)
        for (int i = 0; i < tiles.Count; i++) if ((tile.Cover == null) != (tiles[i].Cover == null) && SameFile(tiles[i], tile)) return i;
        return -1;
    }

    double ViewHeight => surface.Bounds.Height;
    double MostOffset => Math.Max(0, layout.Height - ViewHeight);

    void ClampOffset() => offset = Math.Clamp(offset, 0, MostOffset);

    void SyncBar() {
        bar.Maximum = MostOffset;
        bar.ViewportSize = ViewHeight;
        bar.LargeChange = Math.Max(1, ViewHeight * 0.9);
        bar.SmallChange = Math.Max(1, layout.Rows > 0 ? layout.RowHeight(0) : 40);
        bar.Value = offset;
        bool wanted = MostOffset > 0.5;
        if (wanted != bar.IsVisible) {
            bar.IsVisible = wanted;
            if (wanted) Layouts.Renew(bar);   // its sizes changed while it was out of sight
        }
    }

    void ScrollTo(double to, bool fromBar = false) {
        double before = offset;
        offset = to;
        ClampOffset();
        if (Math.Abs(before - offset) < 0.01) return;
        InUse();
        StopMoving();
        nameCard.Hide();
        catalog?.Tiles.NoteScroll();
        if (LeadScrollOn) scrollLead.Note(LagWatch.Now, offset);
        if (!fromBar) bar.Value = offset;
        wantsDirty = true;
        surface.InvalidateVisual();
        Used?.Invoke();
    }

    protected override Size MeasureOverride(Size available) {
        bar.Measure(available);
        double width = double.IsInfinity(available.Width) ? 600 : available.Width, height = double.IsInfinity(available.Height) ? 400 : available.Height;
        surface.Measure(new Size(Math.Max(0, width - bar.DesiredSize.Width), height));
        nameCard.Measure(new Size(width, height));
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final) {
        double barWidth = bar.DesiredSize.Width;
        bar.Arrange(new Rect(final.Width - barWidth, 0, barWidth, final.Height));
        // The tiles keep the same width whether or not the bar shows, so nothing jumps when a folder grows past a page.
        double before = surface.Bounds.Width, beforeHeight = surface.Bounds.Height;
        surface.Arrange(new Rect(0, 0, Math.Max(0, final.Width - barWidth), final.Height));
        nameCard.Arrange(new Rect(0, 0, Math.Max(0, final.Width - barWidth), final.Height));
        if (Math.Abs(surface.Bounds.Width - before) > 0.01 || layoutWidth < 0) Relayout();
        else if (Math.Abs(surface.Bounds.Height - beforeHeight) > 0.01) { ClampOffset(); SyncBar(); wantsDirty = true; }
        return final;
    }

    // ----- pictures -----

    // Reading ahead of the scroll: where the hand is (the α-β filter), and a moment after it rests the pictures are asked
    // for again the usual way.
    readonly Lead scrollLead = new();
    DispatcherTimer? scrollRestTimer;
    DispatcherTimer scrollRest => scrollRestTimer ??= MakeScrollRest();

    DispatcherTimer MakeScrollRest() {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Lead.StillMs + 50) };
        timer.Tick += (_, _) => { timer.Stop(); wantsDirty = true; surface.InvalidateVisual(); };
        return timer;
    }

    static bool LeadScrollOn => AppState.Settings.Get(AppSettings.LeadScroll);

    double DeviceScale => UiScale.Current * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);

    // The pictures in view, from the middle row outward (the old app's TileQueue), then the next screenful: what the tile
    // pictures are asked for now. While the album is scrolled with "칸을 굴릴 때 가는 쪽을 더 미리 읽기" on, the screenful ahead is the
    // one it is going to, and past it as many rows as the hand will pass while what was asked comes.
    void AskForPictures() {
        wantsDirty = false;
        if (catalog == null || layout.Rows == 0 || tiles.Count == 0 || layoutApplied != layoutVersion && tiles.Count != layout.Count) return;
        double device = DeviceScale, now = LagWatch.Now;
        // How fast the hand scrolls (dots a millisecond, + downward; 0 while it rests or turns back, or with the setting off).
        double speed = LeadScrollOn && scrollLead.Ahead(now, 0) != null ? scrollLead.Speed(now) : 0;
        int first = layout.RowAt(offset), last = layout.RowAt(offset + ViewHeight), ahead = layout.RowAt(offset + ViewHeight * 2), aheadUp = first;
        // (Going up, the screenful above takes the place of the one below.)
        if (speed < 0) { ahead = last; aheadUp = layout.RowAt(Math.Max(0, offset - ViewHeight)); }
        var wants = new List<TileWant>((ahead - aheadUp + 1) * layout.Columns);
        bool allThere = true;
        // What the pictures asked for will take to come, as far as is known (TileSupply.PictureMs).
        double coming = 0;
        int middle = Math.Clamp(layout.RowAt(offset + ViewHeight / 2), first, last), above = middle, below = middle + 1;
        int Next() {
            if (below > last) return above >= first ? above-- : below <= ahead ? below++ : above >= aheadUp ? above-- : -1;
            return above < first || below - middle < middle - above ? below++ : above--;
        }
        void AddRow(int row, bool awakeOnly) {
            for (int p = layout.RowStart(row); p < layout.RowEnd(row); p++) {
                var placement = layout.Placements[p];
                if (placement.Tile >= tiles.Count) continue;
                var tile = tiles[placement.Tile];
                double wide = placement.Span * layout.CellWidth, tall = layout.PictureHeight, shape = ShapeOf(tile);
                if (FillsCells(tile, placement, shape)) (wide, tall) = (Math.Max(wide, tall * shape), Math.Max(tall, wide / shape));
                int side = (int)Math.Ceiling(Math.Max(wide, tall) * device);
                var want = catalog.WantFor(tile, side);
                // (Read only from C: or from a drive that is turning: a sleeping drive is not woken for rows ahead.)
                if (awakeOnly && want.SavedFile == null && !catalog.Awake(want.Path)) continue;
                if (row > last || row < first) want = want with { InView = false };
                wants.Add(want);
                // Probing the cache is not a display hit.
                bool inView = want.InView;
                if ((inView || speed != 0) && !catalog.Tiles.IsHeld(want.Key) && !catalog.Tiles.IsFailed(want.Key)) {
                    if (inView) allThere = false;
                    if (speed != 0 && inView) coming += catalog.Tiles.PictureMs(want.SavedFile != null);
                }
            }
        }
        for (int row; (row = Next()) >= 0;) {
            if (row >= layout.Rows) continue;
            AddRow(row, awakeOnly: row < first);
        }
        // Past that, a row more only as far as the visible work predicts. Extra rows must not extend their own horizon.
        if (speed != 0) {
            int step = speed > 0 ? 1 : -1, end = speed > 0 ? Math.Min(layout.Rows - 1, layout.RowAt(offset + ViewHeight * 5)) : layout.RowAt(Math.Max(0, offset - ViewHeight * 4));
            for (int row = speed > 0 ? ahead + 1 : aheadUp - 1; speed > 0 ? row <= end : row >= Math.Max(0, end); row += step) {
                double distance = speed > 0 ? layout.RowTop(row) - (offset + ViewHeight) : offset - (layout.RowTop(row) + layout.RowHeight(row));
                if (distance > Math.Abs(speed) * coming) break;
                AddRow(row, awakeOnly: true);
            }
            // (When the hand rests, the album asks again as it did before.)
            scrollRest.Stop();
            scrollRest.Start();
        }
        catalog.Tiles.Want(this, wants);
        if (allThere && !settled) {
            settled = true;
            SettledAt = LagWatch.Now;
            Settled?.Invoke();
        }
    }

    /// <summary>True once every tile in view has its picture or what stands in for it.</summary>
    public bool IsSettled => settled;

    /// <summary>For the checks: does every tile in view right now have its picture (or its name standing in)?</summary>
    internal bool PicturesInViewReady() {
        if (catalog == null || layout.Rows == 0 || tiles.Count == 0) return true;
        if (!LayoutIsCurrent || wantsDirty) return false;
        int first = layout.RowAt(offset), last = layout.RowAt(offset + ViewHeight);
        for (int row = first; row <= last && row < layout.Rows; row++)
            for (int p = layout.RowStart(row); p < layout.RowEnd(row); p++) {
                var tile = tiles[layout.Placements[p].Tile];
                string key = Catalog.MemoryKeyOf(tile);
                if (!catalog.Tiles.IsHeld(key) && !catalog.Tiles.IsFailed(key)) return false;
            }
        return true;
    }

    /// <summary>For the checks: of the tiles in view, how many have no picture yet, and how many of those can't be made.</summary>
    internal (int InView, int Missing, int Failed) MissingInViewForChecks() {
        if (catalog == null || layout.Rows == 0 || tiles.Count == 0) return (0, 0, 0);
        int inView = 0, missing = 0, failed = 0;
        int first = layout.RowAt(offset), last = layout.RowAt(offset + ViewHeight);
        for (int row = first; row <= last && row < layout.Rows; row++)
            for (int p = layout.RowStart(row); p < layout.RowEnd(row); p++) {
                if (layout.Placements[p].Tile >= tiles.Count) continue;
                string key = Catalog.MemoryKeyOf(tiles[layout.Placements[p].Tile]);
                inView++;
                if (catalog.Tiles.IsHeld(key)) continue;
                missing++;
                if (catalog.Tiles.IsFailed(key)) failed++;
                LastMissingForChecks = key + " " + catalog.Tiles.StateForChecks(key) + $" wantsDirty={wantsDirty}";
            }
        return (inView, missing, failed);
    }
    internal string LastMissingForChecks { get; private set; } = "";

    /// <summary>For the checks: when the tiles were first drawn after the last change of page (on LagWatch's clock).</summary>
    internal double FirstDrawAt { get; private set; } = -1;
    internal double SettledAt { get; private set; } = -1;

    // ----- selection -----

    /// <summary>The order on screen is the order of everything: a tile may stand before one that comes sooner in the list (see
    /// <see cref="GridPacking"/>).</summary>
    public IReadOnlyList<Tile> InOrder {
        get {
            if (!LaidOut) return tiles;
            var all = new Tile[layout.Count];
            for (int p = 0; p < all.Length; p++) all[p] = tiles[layout.Placements[p].Tile];
            return all;
        }
    }

    // (A big list's layout comes a frame or two after its tiles.)
    bool LaidOut => layoutApplied == layoutVersion && layout.Count == tiles.Count;

    public IReadOnlyList<Tile> Selected {
        get {
            var which = selected.Where(i => i < tiles.Count);
            return (LaidOut ? which.OrderBy(i => layout.IndexOf(i)) : which.Order()).Select(i => tiles[i]).ToList();
        }
    }
    public int SelectedCount => selected.Count;
    public Tile? Focused => focus >= 0 && focus < tiles.Count ? tiles[focus] : null;

    /// <summary>Chooses exactly these tiles (by their place in the list).</summary>
    public void SelectOnly(IReadOnlyList<int> which) {
        selected.Clear();
        foreach (int i in which) if (i >= 0 && i < tiles.Count) selected.Add(i);
        focus = which.Count > 0 ? which[0] : focus;
        SelectionChanged?.Invoke();
        surface.InvalidateVisual();
    }

    public void ClearSelection() {
        if (selected.Count == 0) return;
        selected.Clear();
        SelectionChanged?.Invoke();
        surface.InvalidateVisual();
    }

    public void SelectAll() {
        for (int i = 0; i < tiles.Count; i++) selected.Add(i);
        SelectionChanged?.Invoke();
        surface.InvalidateVisual();
    }

    void SelectOnly(int tile) {
        selected.Clear();
        if (tile >= 0) selected.Add(tile);
        focus = anchor = tile;
        SelectionChanged?.Invoke();
        surface.InvalidateVisual();
    }

    void SelectRange(int from, int to, bool add) {
        if (!add) selected.Clear();
        if (from < 0) from = to;
        // A range follows the order on screen (a tile pulled into a gap sits before its wide neighbor there).
        int a = PlacementIndex(from), b = PlacementIndex(to);
        if (a > b) (a, b) = (b, a);
        for (int p = a; p <= b && p < layout.Count; p++) selected.Add(layout.Placements[p].Tile);
        focus = to;
        SelectionChanged?.Invoke();
        surface.InvalidateVisual();
    }

    int PlacementIndex(int tile) => tile < 0 || tile >= layout.Count ? 0 : layout.IndexOf(tile);

    void Toggle(int tile) {
        if (!selected.Remove(tile)) selected.Add(tile);
        focus = anchor = tile;
        SelectionChanged?.Invoke();
        surface.InvalidateVisual();
    }

    Tile? pendingReveal;

    /// <summary>Chooses this tile alone and scrolls just far enough for it to be whole in view (once the list is laid out).</summary>
    public void Reveal(int tile) {
        if (tile < 0 || tile >= tiles.Count) return;
        SelectOnly(tile);
        if (LaidOut) BringIntoView(tile); else pendingReveal = tiles[tile];
    }

    /// <summary>Scrolls just far enough for a tile to be whole in view.</summary>
    public void BringIntoView(int tile) {
        if (tile < 0 || tile >= layout.Count) return;
        var box = layout.BoxOf(tile);
        if (box.Top < offset) ScrollTo(box.Top);
        else if (box.Bottom > offset + ViewHeight) ScrollTo(box.Bottom - ViewHeight);
    }

    // ----- keys -----

    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);
        if (e.Handled) return;
        e.Handled = HandleKey(e.Key, e.KeyModifiers);
    }

    /// <summary>The grid's own keys. The window sends keys here when nothing else wanted them.</summary>
    public bool HandleKey(Key key, KeyModifiers modifiers) {
        bool shift = (modifiers & KeyModifiers.Shift) != 0, control = (modifiers & KeyModifiers.Control) != 0;
        if ((modifiers & KeyModifiers.Alt) != 0) return false;
        InUse();
        StopMoving();
        if (key == Key.Escape) {
            // (In [Select] the range ends and the window ends [Select] with it.)
            if (dragging) { CancelDrag(); return !pickMode; }
            if (selected.Count > 0 && !pickMode) { ClearSelection(); return true; }
            return false;
        }
        if (key == Key.A && control) { SelectAll(); return true; }
        // While the layout is behind the tiles (a big list, for a frame or two) the keys wait: where "the tile to
        // the right" is, is not known yet.
        if (layout.Count == 0 || layoutApplied != layoutVersion) return false;
        if (key == Key.Enter && !control) {
            if (Focused is { } tile) { Opened?.Invoke(tile); return true; }
            return false;
        }
        if (key == Key.Space && control && focus >= 0) { Toggle(focus); return true; }
        int from = focus >= 0 ? focus : -1, to;
        switch (key) {
            case Key.Left: to = from < 0 ? layout.FirstTile : layout.Beside(from, -1); keepX = -1; break;
            case Key.Right: to = from < 0 ? layout.FirstTile : layout.Beside(from, 1); keepX = -1; break;
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown:
                if (from < 0) { to = layout.FirstTile; break; }
                if (keepX < 0) keepX = layout.MiddleX(from);
                to = key == Key.Up ? layout.Vertical(from, -1, keepX) : key == Key.Down ? layout.Vertical(from, 1, keepX)
                    : layout.PageFrom(from, ViewHeight, key == Key.PageUp ? -1 : 1, keepX);
                break;
            case Key.Home: to = layout.FirstTile; keepX = -1; break;
            case Key.End: to = layout.LastTile; keepX = -1; break;
            default: return false;
        }
        if (to < 0) return true;
        if (shift) SelectRange(anchor >= 0 ? anchor : from, to, add: false);
        else if (control) { focus = to; surface.InvalidateVisual(); }
        else {
            double keep = keepX;
            SelectOnly(to);
            keepX = keep;
        }
        BringIntoView(to);
        Used?.Invoke();
        return true;
    }

    // ----- the marks for what was made from a thumbnail's original -----

    // The kinds of the files made from a tile's original that go with this tile ("jpg", "webp 2"), from the records in
    // memory. Worked out once per thumbnail and kept until the records change: the drawing only looks them up, and with
    // nothing made from anything (the usual case) it does not even do that.
    LibraryModel? marksOf;
    readonly Dictionary<long, string[]> marksByCover = new();
    static readonly string[] NoMarks = [];

    string[] MadeMarksOf(Tile tile) {
        if (!madeMarks || tile.Cover == null || tile.ItemId == 0 || catalog == null) return NoMarks;
        var model = catalog.Model;
        if (model.Made.IsEmpty) return NoMarks;
        if (!ReferenceEquals(model, marksOf)) { marksOf = model; marksByCover.Clear(); }
        if (marksByCover.TryGetValue(tile.Cover.Id, out var have)) return have;
        var rows = model.Made.Of(tile.ItemId);
        string[] marks = NoMarks;
        if (rows.Count > 0) {
            var kinds = new List<(string Kind, int Count)>();
            foreach (var row in MadeRules.ForCover(rows, model.ShownCoversOf(tile.ItemId), tile.Cover.Id)) {
                if (model.Item(row.ItemId) is not { RecycledUtc: 0, MissingSinceUtc: 0 } item) continue;
                string kind = MadeRules.Mark(item.Place.Name).ToLowerInvariant();
                int at = kinds.FindIndex(k => k.Kind == kind);
                if (at < 0) kinds.Add((kind, 1)); else kinds[at] = (kind, kinds[at].Count + 1);
            }
            if (kinds.Count > 0) marks = kinds.Select(k => k.Count > 1 ? k.Kind + " " + k.Count.ToString(CultureInfo.InvariantCulture) : k.Kind).ToArray();
        }
        return marksByCover[tile.Cover.Id] = marks;
    }

    /// <summary>The kind of a mark as the records name it: "webp" of "webp 2".</summary>
    public static string KindOfMark(string mark) => mark.IndexOf(' ') is > 0 and var cut ? mark[..cut] : mark;

    // ----- mouse -----

    /// <summary>All of it takes the mouse, also where nothing is drawn (an empty folder, below the last row, the end of a row).
    /// Without this only what is drawn would: the screen toolkit asks what was drawn at the point.</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    int TileAt(Point point) => layout.TileAt(point.X, point.Y + offset) is var t && t >= 0 && t < tiles.Count ? t : -1;

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) {
        base.OnPointerWheelChanged(e);
        if (e.Handled || layout.Rows == 0) return;
        slideFrom = null;
        // One notch, one row (no more than most of a page for very big tiles).
        double row = Math.Min(layout.RowHeight(Math.Clamp(layout.RowAt(offset), 0, layout.Rows - 1)), ViewHeight * 0.8);
        ScrollTo(offset - e.Delta.Y * row);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(surface);
        if (bar.IsVisible && point.Position.X > surface.Bounds.Width) return;
        InUse();
        StopMoving();
        Focus();
        Used?.Invoke();
        // A click in the frame or two while a big list's layout is behind its tiles would land on a tile of the
        // list before: it is not taken.
        if (layoutApplied != layoutVersion) { e.Handled = true; return; }
        var properties = point.Properties;
        int tile = TileAt(point.Position);
        bool control = (e.KeyModifiers & KeyModifiers.Control) != 0, shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        if (properties.IsRightButtonPressed) nameCard.Hide();
        if (properties.IsLeftButtonPressed) {
            keepX = -1;
            if (!control && !pickMode) ReplaceFolderSelection?.Invoke();
            if (tile >= 0) {
                if (e.ClickCount == 2 && !control && !shift) {
                    if (openByDoubleClick) Opened?.Invoke(tiles[tile]);
                    e.Handled = true;
                    return;
                }
                // A press on a tile that is already chosen keeps what is chosen, so all of it can be dragged; let
                // go without dragging, that tile alone stays chosen (like File Explorer).
                bool keep = !shift && !control && !pickMode && selected.Contains(tile) && selected.Count > 1;
                if (shift) SelectRange(anchor, tile, add: control);
                else if (control || pickMode) Toggle(tile);
                else if (keep) { focus = tile; surface.InvalidateVisual(); }
                else SelectOnly(tile);
                if (!shift && !control && !pickMode) {
                    pressArgs = e; pressTile = tile; pressAt = point.Position; collapseOnRelease = keep;
                    // (On one of its marks for made files: pulled away, that mark's files go, not the tile's.)
                    pressMark = surface.MadeMarkAt(tile, point.Position);
                }
            } else {
                // Empty space: a range can be drawn from here. A plain click lets go of what was chosen (not in [Select]).
                dragFrom = new Point(point.Position.X, point.Position.Y + offset);
                dragAdds = control || shift || pickMode;
                dragToggles = control;
                dragBase = dragAdds ? new HashSet<int>(selected) : null;
                (dragFocus, dragAnchor) = (focus, anchor);
                if (!dragAdds) ClearSelection();
            }
            e.Handled = true;
        } else if (properties.IsRightButtonPressed) {
            // The right button draws a range too, from anywhere; released without moving, it opens the menu.
            dragFrom = new Point(point.Position.X, point.Position.Y + offset);
            dragAdds = control || shift || pickMode;
            dragToggles = control;
            dragBase = dragAdds ? new HashSet<int>(selected) : null;
            (dragFocus, dragAnchor) = (focus, anchor);
            rightDown = true;
            e.Handled = true;
        }
        if (dragFrom != null) e.Pointer.Capture(this);
    }

    bool rightDown;
    string? pressMark;

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        var position = e.GetPosition(surface);
        if (pressTile >= 0 && pressArgs != null) {
            if (!e.GetCurrentPoint(surface).Properties.IsLeftButtonPressed) { pressTile = -1; pressArgs = null; collapseOnRelease = false; }
            else if (Math.Abs(position.X - pressAt.X) > 6 || Math.Abs(position.Y - pressAt.Y) > 6) {
                var began = pressArgs;
                int at = pressTile;
                string? markPulled = pressMark;
                pressTile = -1;
                pressArgs = null;
                pressMark = null;
                collapseOnRelease = false;
                if (at < tiles.Count) { if (markPulled != null) MarkDragAsked?.Invoke(tiles[at], KindOfMark(markPulled)); else DragAsked?.Invoke(began, tiles[at]); }
                return;
            }
        }
        if (dragFrom is { } from) {
            dragTo = new Point(position.X, position.Y + offset);
            if (!dragging && (Math.Abs(dragTo.X - from.X) > 4 || Math.Abs(dragTo.Y - from.Y) > 4)) {
                dragging = true;
                if (!dragAdds) ReplaceFolderSelection?.Invoke();
                edgeScroll.Start();
                hover = -1;
                nameCard.Hide();   // (a name does not come up over the rectangle)
            }
            if (dragging) UpdateDrag();
            return;
        }
        int tile = position.X <= surface.Bounds.Width ? TileAt(position) : -1;
        if (tile != hover) {
            hover = tile;
            // The whole name shows after a moment on a tile, unless it is written in full under the tile already.
            string words = tile >= 0 ? TipFor?.Invoke(tiles[tile]) ?? tiles[tile].Name : "";
            if (tile < 0 || layoutApplied != layoutVersion || nameLines < 0 && words == tiles[tile].Name && FitsUnder(words)) nameCard.Hide();
            else nameCard.Soon(words, TileBoxOf(tile));
            HoverChanged();
            surface.InvalidateVisual();
        }
    }

    bool FitsUnder(string name) => surface.NameWidths.Lines(name, Math.Max(20, layout.CellWidth - GridRules.Gap - 6)) < GridRules.MostNameLines;

    // Where a tile is on screen, with the name under it.
    Rect TileBoxOf(int tile) {
        var box = PictureBoxOf(tile);
        if (box.IsEmpty) return default;
        return new Rect(box.X, box.Y, box.Width, box.Height + layout.NameStrip(layout.RowOfTile(tile)));
    }

    /// <summary>The name card goes (the window went behind another, a menu opened).</summary>
    public void HideName() => nameCard.Hide();

    /// <summary>The window went behind another: its moving tile goes back to its still cover, until the mouse comes to a tile again
    /// (the old app's way).</summary>
    public void Rest() => StopMoving();

    /// <summary>For the checks and the pictures: the name card of this tile, as if the mouse had rested on it.</summary>
    internal (string? Words, Rect Bounds) ShownName => (nameCard.Shown, nameCard.ShownBounds);

    /// <summary>What a tile's name card says (its name; on a page that gathers folders, also where it is). Set by the window.</summary>
    public Func<Tile, string>? TipFor { get; set; }

    void UpdateDrag() {
        if (dragFrom is not { } from) return;
        var area = new RectD(Math.Min(from.X, dragTo.X), Math.Min(from.Y, dragTo.Y), Math.Abs(dragTo.X - from.X), Math.Abs(dragTo.Y - from.Y));
        selected.Clear();
        if (dragBase != null) foreach (int tile in dragBase) selected.Add(tile);
        int last = -1;
        foreach (int tile in layout.TilesIn(area)) {
            if (tile >= tiles.Count) continue;
            last = tile;
            // With Ctrl, what was chosen before and is touched is let go again (the old app's way, and File Explorer's).
            if (!(dragToggles && dragBase!.Contains(tile) && selected.Remove(tile))) selected.Add(tile);
        }
        if (last >= 0) focus = anchor = last;
        SelectionChanged?.Invoke();
        surface.InvalidateVisual();
    }

    // Dragging past the top or bottom edge scrolls, faster the farther out the pointer is.
    void EdgeScroll() {
        if (!dragging || dragFrom == null) { edgeScroll.Stop(); return; }
        double y = dragTo.Y - offset, speed = 0;
        if (y < 24) speed = -Math.Min(60, (24 - y) * 0.8);
        else if (y > ViewHeight - 24) speed = Math.Min(60, (y - (ViewHeight - 24)) * 0.8);
        if (speed == 0) return;
        double before = offset;
        ScrollTo(offset + speed);
        dragTo = new Point(dragTo.X, dragTo.Y + (offset - before));
        UpdateDrag();
    }

    // Where the keys were and where a Shift range began when the drawing started: given up with Esc, they are there again
    // (drawing moves both to the last tile it touched).
    int dragFocus = -1, dragAnchor = -1;

    void CancelDrag() {
        if (dragBase != null || dragging) {
            selected.Clear();
            if (dragBase != null) foreach (int tile in dragBase) selected.Add(tile);
            if (dragging) (focus, anchor) = (dragFocus < tiles.Count ? dragFocus : -1, dragAnchor < tiles.Count ? dragAnchor : -1);
            SelectionChanged?.Invoke();
        }
        EndDrag();
    }

    void EndDrag() {
        dragFrom = null;
        dragging = false;
        dragBase = null;
        rightDown = false;
        edgeScroll.Stop();
        surface.InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) {
        base.OnPointerReleased(e);
        // What was going on is read before the pointer is let go: letting it go ends the drag (see
        // OnPointerCaptureLost) and would forget that the right button was the one held.
        bool wasDragging = dragging, wasRight = rightDown;
        var position = e.GetPosition(surface);
        if (pressTile >= 0) {
            int clicked = pressTile;
            bool collapse = collapseOnRelease;
            pressTile = -1;
            pressArgs = null;
            collapseOnRelease = false;
            if (collapse && clicked < tiles.Count) SelectOnly(clicked);
            if (!openByDoubleClick && !pickMode && !wasDragging && clicked < tiles.Count && TileAt(position) == clicked)
                Opened?.Invoke(tiles[clicked]);
        }
        if (dragging) { anchor = focus; }
        EndDrag();
        e.Pointer.Capture(null);
        if (wasRight && wasDragging) RangeDrawn?.Invoke();
        if (wasRight && !wasDragging) {
            int tile = TileAt(position);
            // A right click on a tile that is not among the chosen ones chooses it alone, like File Explorer.
            if (tile >= 0 && !selected.Contains(tile)) {
                ReplaceFolderSelection?.Invoke();
                SelectOnly(tile);
            }
            MenuAsked?.Invoke(tile >= 0 ? tiles[tile] : null, e.GetPosition(this));
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) {
        base.OnPointerCaptureLost(e);
        if (dragFrom != null) EndDrag();
    }

    protected override void OnPointerExited(PointerEventArgs e) {
        base.OnPointerExited(e);
        if (hover < 0) return;
        hover = -1;
        nameCard.Hide();
        HoverChanged();
        surface.InvalidateVisual();
    }

    // For the checks.
    internal double Offset => offset;
    /// <summary>For the checks: as if this tile had been pressed and pulled away.</summary>
    internal void DragForChecks(Tile tile) => DragAsked?.Invoke(null!, tile);
    /// <summary>For the checks: the marks a tile shows for made files, and as if one of them had been pulled away.</summary>
    internal string[] MadeMarksForChecks(Tile tile) => MadeMarksOf(tile);
    internal void MarkDragForChecks(Tile tile, string kind) => MarkDragAsked?.Invoke(tile, kind);
    internal string? MarkAtForChecks(int tile, Point at) => surface.MadeMarkAt(tile, at);
    internal Rect MarkBoxForChecks(int tile, int mark) => surface.MadeMarkBoxes(tile).ElementAtOrDefault(mark).Pill;
    internal void SelectForChecks(params int[] which) { selected.Clear(); foreach (int i in which) selected.Add(i); focus = which.Length > 0 ? which[0] : -1; SelectionChanged?.Invoke(); surface.InvalidateVisual(); }
    internal void ScrollForChecks(double to) => ScrollTo(to);
    internal bool WholeInViewForChecks(int tile) => LaidOut && tile >= 0 && tile < layout.Count && layout.BoxOf(tile) is var box && box.Top >= offset - 0.5 && box.Bottom <= offset + ViewHeight + 0.5;
    internal double LastDrawMs => surface.LastDrawMs;
    internal int Drawn => surface.Drawn;
    internal int DrawCountForChecks => surface.Renders;
    internal bool LayoutIsCurrent => layoutApplied == layoutVersion;
    internal Control DrawingSurface => surface;

    /// <summary>The part that draws. Everything it needs is read from the grid at the moment of drawing.</summary>
    sealed class Surface : Control, ICustomHitTest {
        readonly TileGrid grid;
        IBrush? band, text, subtle, accent, focusLine, strongLine, accentWash, fade;
        IPen? accentPen, accentInner, focusPen, hoverPen, familyPen;
        Typeface typeface;
        NameMeasure? measure;
        readonly Dictionary<int, FormattedText> names = new();
        // The similar-photo collection: each tile's lines of facts, laid out once (by tile and width).
        readonly Dictionary<(int Tile, int Width), FormattedText[]> infos = new();
        // The small labels on the tiles ("mp4", "2/5", "12:34"): each laid out once and drawn again and again.
        readonly Dictionary<string, TextLayout> formats = new(StringComparer.Ordinal);
        readonly Dictionary<(int Number, int Count), TextLayout> counts = new();
        readonly Dictionary<long, TextLayout> times = new();
        static readonly IBrush Shade = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0));
        static readonly IBrush OnShade = Brushes.White;

        public double LastDrawMs { get; private set; }
        public int Drawn { get; private set; }
        public int Renders { get; private set; }
        /// <summary>Laying a name out takes most of a millisecond. A frame lays out this many new ones at most; the
        /// rest wait one frame, so a page of names that are all new (a fast scroll, a new folder) never costs a long frame.</summary>
        const int NamesPerFrame = 14;
        int namesMade;
        bool namesLeft;

        public Surface(TileGrid grid) {
            this.grid = grid;
            ClipToBounds = true;
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.MediumQuality);
        }

        /// <summary>The gaps between the tiles and the room under the last row belong to it too.</summary>
        public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

        // What is left over of a cell beside a picture without a cover: the plain color with a little of the picture's own in it.
        const double TintPart = 0.18;
        readonly Dictionary<uint, IBrush> tints = new();

        IBrush Tinted(uint average) {
            if (tints.TryGetValue(average, out var brush)) return brush;
            if (tints.Count > 4000) tints.Clear();
            var plain = band is ISolidColorBrush solid ? solid.Color : Colors.Gray;
            byte Mix(byte of, int shift) => (byte)Math.Round(of + ((byte)(average >> shift) - of) * TintPart);
            return tints[average] = new ImmutableSolidColorBrush(Color.FromRgb(Mix(plain.R, 16), Mix(plain.G, 8), Mix(plain.B, 0)));
        }

        /// <summary>The color a tile's still picture lies on (0xAARRGGBB): what is see-through in a moving original lies on it too.</summary>
        public uint UnderOf(Tile tile, uint average) {
            var brush = average != 0 && tile.Cover == null && tile.Similar == null ? Tinted(average) : band;
            return brush is ISolidColorBrush solid ? solid.Color.ToUInt32() : 0xFF808080;
        }

        public void ForgetLook() { band = null; tints.Clear(); rangeWords = null; names.Clear(); infos.Clear(); formats.Clear(); counts.Clear(); times.Clear(); measure = null; dates.Clear(); hatches.Clear(); ForgetFoils(); }
        public void ForgetNames() { names.Clear(); infos.Clear(); dates.Clear(); ForgetFoils(); }

        IBrush Brush(string key) =>
            Application.Current != null && Application.Current.TryGetResource(key, ActualThemeVariant, out object? value) && value is IBrush brush ? brush : Brushes.Gray;

        void Look() {
            if (band != null) return;
            band = Brush("TileBand"); text = Brush("Text"); subtle = Brush("Subtle"); accent = Brush("Accent");
            focusLine = Brush("FocusLine"); strongLine = Brush("StrongLine");
            var color = accent is ISolidColorBrush solid ? solid.Color : Colors.DodgerBlue;
            accentWash = new SolidColorBrush(Color.FromArgb(0x38, color.R, color.G, color.B));
            var paper = Brush("Paper") is ISolidColorBrush page ? page.Color : Colors.White;
            fade = new SolidColorBrush(Color.FromArgb(0x99, paper.R, paper.G, paper.B));
            // Lines keep their thickness on screen whatever the size scale: they are part of the tile, not of the text.
            double s = UiScale.Current;
            accentPen = new Pen(accent, 3 / s);
            // (Between the border and the picture, so that it shows on a picture of its own color too.)
            accentInner = new Pen(new SolidColorBrush(paper), 1 / s);
            focusPen = new Pen(focusLine, 1.5 / s);
            hoverPen = new Pen(strongLine, 1 / s);
            familyPen = new Pen(accent, 1.5 / s);
            // (What is drawn in an empty cell lies under a wash of the page's own color, so it is never taken for a file.)
            blurWash = new SolidColorBrush(Color.FromArgb(0x59, paper.R, paper.G, paper.B));
            sceneWash = new SolidColorBrush(Color.FromArgb(0xB3, paper.R, paper.G, paper.B));
            var faint = subtle is ISolidColorBrush lines ? lines.Color : Colors.Gray;
            hatchPen = new Pen(new SolidColorBrush(Color.FromArgb(0x50, faint.R, faint.G, faint.B)), 1 / s);
            darkPaper = paper.R * 0.299 + paper.G * 0.587 + paper.B * 0.114 < 128;
            var family = Application.Current != null && Application.Current.TryGetResource("AppFont", ActualThemeVariant, out object? font) && font is FontFamily f ? f : FontFamily.Default;
            typeface = new Typeface(family);
        }

        /// <summary>The widths of letters in the name font, measured once, so lines of a name can be counted without laying text out.</summary>
        public NameMeasure NameWidths {
            get {
                if (measure != null) return measure;
                Look();
                double Width(string s) => new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, GridRules.NameFont, null).WidthIncludingTrailingWhitespace;
                var widths = new double[95];
                // A letter alone can measure narrower than inside a word; ten of each are measured.
                for (int i = 0; i < widths.Length; i++) widths[i] = Width(new string((char)(32 + i), 10)) / 10;
                return measure = new NameMeasure(widths, Width("가나다라마바사아자차") / 10, Width("éüñøß") / 5);
            }
        }

        // Whole pixels: an edge that falls between two pixels would be drawn half and half, as a blurry line.
        static double Snap(double value, double device) => Math.Round(value * device) / device;

        public override void Render(DrawingContext context) {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            Renders++;
            using var doing = LagWatch.Doing("tile grid: drawing");
            Look();
            if (grid.wantsDirty) grid.AskForPictures();
            namesMade = 0;
            blursMade = 0;
            namesLeft = false;
            var layout = grid.layout;
            var tiles = grid.tiles;
            Drawn = 0;
            if (layout.Rows == 0 || tiles.Count == 0) { DrawRange(context); return; }
            if (grid.FirstDrawAt < 0) grid.FirstDrawAt = LagWatch.Now;
            double offset = grid.offset, height = Bounds.Height, cell = layout.CellWidth, picture = layout.PictureHeight;
            double device = grid.DeviceScale, half = GridRules.Gap / 2 / UiScale.Current;
            int first = layout.RowAt(offset), last = layout.RowAt(offset + height);
            var catalog = grid.catalog;
            int hoverFamily = grid.hover >= 0 && grid.hover < tiles.Count && tiles[grid.hover].CoverCount > 1 ? tiles[grid.hover].Family : -1;
            double slideLeft = grid.SlideLeft();
            for (int row = first; row <= last && row < layout.Rows; row++) {
                double top = layout.RowTop(row) - offset;
                if (top > height) break;
                double strip = layout.NameStrip(row);
                for (int p = layout.RowStart(row); p < layout.RowEnd(row); p++) {
                    var placement = layout.Placements[p];
                    if (placement.Tile >= tiles.Count) continue;
                    var tile = tiles[placement.Tile];
                    double x0 = Snap(placement.Column * cell + half, device), x1 = Snap((placement.Column + placement.Span) * cell - half, device);
                    double y0 = Snap(top + half, device), y1 = Snap(top + picture - half, device);
                    var box = new Rect(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0));
                    // On its way from where it was: drawn that much beside its place. One that joined comes up out of nothing.
                    DrawingContext.PushedState? aside = null;
                    if (slideLeft > 0 && grid.slideFrom is { } slideFrom) {
                        string id = Identity(tile);
                        if (slideFrom.TryGetValue(id, out var was)) {
                            if (Math.Abs(was.X - x0) >= 0.5 || Math.Abs(was.Y - y0) >= 0.5) aside = context.PushTransform(Matrix.CreateTranslation((was.X - x0) * slideLeft, (was.Y - y0) * slideLeft));
                        } else if (grid.slideFresh.Contains(id)) aside = context.PushOpacity(1 - slideLeft);
                    }
                    uint average = 0;
                    Bitmap? image = catalog?.Tiles.Get(Catalog.MemoryKeyOf(tile), out average);
                    // (Beside a cover it is always the plain color: room left there was left on purpose.)
                    context.FillRectangle(average != 0 && tile.Cover == null && tile.Similar == null ? Tinted(average) : band!, box);
                    // The tile the mouse is on shows its few seconds of video, in the very place its cover is drawn.
                    if (placement.Tile == grid.movingTile && grid.movingShown && grid.movingPicture is { } moving) image = moving;
                    if (image != null) {
                        var size = image.PixelSize;
                        // (A cover that takes more room than its picture fills: the room left over is the same on both sides.)
                        double shape = Catalog.PictureShapeOf(tile), known = shape > 0 ? shape : tile.Aspect, read = (double)size.Width / Math.Max(1, size.Height);
                        bool plain = grid.Plain(tile);
                        if (grid.FillsCells(tile, placement, known > 0 ? known : read)) {
                            // Only a thin line would be left empty, or it has no thumbnail yet: the picture fills its cells, and some of
                            // its edges is not seen (of one without a thumbnail more below than above: faces are in the upper part).
                            // (A cover's few seconds have its shape but not its very dots: the part is told from the shape, so both lie alike.)
                            var part = GridRules.SeenPart(tile.Cover != null && known > 0 ? known : read, box.Width / box.Height, plain ? GridRules.PlainTop : 0.5);
                            context.DrawImage(image, new Rect(part.X * size.Width, part.Y * size.Height, part.Width * size.Width, part.Height * size.Height), box);
                        } else {
                            var fit = GridRules.FitWhole(shape > 0 ? shape : read, new RectD(box.X, box.Y, box.Width, box.Height));
                            context.DrawImage(image, new Rect(0, 0, size.Width, size.Height),
                                new Rect(Snap(fit.X, device), Snap(fit.Y, device), Math.Max(1, Snap(fit.Width, device)), Math.Max(1, Snap(fit.Height, device))));
                        }
                    } else if (catalog == null || catalog.Tiles.IsFailed(Catalog.MemoryKeyOf(tile)) || catalog.Tiles.WantsScene(Catalog.MemoryKeyOf(tile))) {
                        // No picture can be made: the name stands in, so the tile is never an empty box.
                        DrawName(context, tile.Name, box.Deflate(6 / UiScale.Current), -placement.Tile - 1, 3, subtle!, middle: true);
                    }
                    if (tile.Similar is { } mark) DrawSimilar(context, tile, mark, box, placement.Tile);
                    else {
                        double taken = DrawMark(context, tile, box, top: false);
                        if (tile.CoverCount > 1) DrawCount(context, tile, box);
                        bool timed = grid.coverTimes && tile.Cover?.SceneMs != null && box.Width >= 56 && box.Height >= 40;
                        if (timed) DrawTime(context, tile.Cover!.SceneMs!.Value, box, taken);
                        if (tile.Cover != null && grid.MadeMarksOf(tile) is { Length: > 0 } made) DrawMade(context, made, box, taken, timed);
                    }
                    if (strip > 0)
                        DrawName(context, tile.Name, new Rect(x0 + 3, y1 + 2, Math.Max(8, box.Width - 6), strip - 3), placement.Tile,
                            grid.nameLines < 0 ? GridRules.MostNameLines : grid.nameLines, text!, middle: false);
                    // A file that was cut is drawn faded until it is pasted.
                    if (grid.IsFaded is { } faded && faded(tile)) context.FillRectangle(fade!, box);
                    bool chosen = grid.selected.Contains(placement.Tile);
                    if (chosen) {
                        context.DrawRectangle(accentPen!, box.Deflate(accentPen!.Thickness / 2));
                        context.DrawRectangle(accentInner!, box.Deflate(accentPen!.Thickness + accentInner!.Thickness / 2));
                    } else if (hoverFamily >= 0 && tile.Family == hoverFamily) context.DrawRectangle(familyPen!, box.Deflate(familyPen!.Thickness / 2));
                    else if (placement.Tile == grid.hover) context.DrawRectangle(hoverPen!, box.Deflate(hoverPen!.Thickness / 2));
                    if (placement.Tile == grid.focus && grid.IsFocused && !chosen) context.DrawRectangle(focusPen!, box.Deflate(focusPen!.Thickness / 2));
                    aside?.Dispose();
                    Drawn++;
                }
                if (grid.gapLook != AppSettings.GapPlain && row < layout.Rows - 1) DrawGap(context, layout, tiles, row, top, cell, picture, half, device);
            }
            DrawRange(context);
            // Names that did not get their turn in this frame are drawn in the next one.
            if (namesLeft) Dispatcher.UIThread.Post(InvalidateVisual, DispatcherPriority.Background);
            if (slideLeft > 0) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ => InvalidateVisual());
            LastDrawMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }

        FormattedText? rangeWords;
        int rangeCount;

        // ----- what shows in the cells left empty at the end of a row -----

        // Only what is in memory already is drawn there: no tile picture is asked for, read or made for it. A row that ends a group of the
        // similar-photo collection, and the last row, are left as they are.
        IBrush? blurWash, sceneWash;
        IPen? hatchPen;
        // A very small copy of the picture before the empty cells, made once from the one in memory: drawn stretched, it is blurred.
        readonly Dictionary<string, Bitmap> blurs = new(StringComparer.Ordinal);
        const int BlurSide = 10, MostBlurs = 300, BlursPerFrame = 3;
        int blursMade;
        readonly Dictionary<(string Unit, long Bucket, int Width, AppLanguage Lang), FormattedText> dates = new();
        readonly Dictionary<(int Width, int Height), StreamGeometry> hatches = new();

        void DrawGap(DrawingContext context, GridLayout layout, IReadOnlyList<Tile> tiles, int row, double top, double cell, double picture, double half, double device) {
            int end = layout.RowEnd(row);
            if (end <= layout.RowStart(row) || end >= layout.Count) return;
            var last = layout.Placements[end - 1];
            int used = last.Column + last.Span, following = layout.Placements[end].Tile;
            if (used >= layout.Columns || last.Tile >= tiles.Count || following >= tiles.Count) return;
            if (tiles[following].Similar is { StartsGroup: true }) return;
            double x0 = Snap(used * cell + half, device), x1 = Snap(layout.Columns * cell - half, device);
            double y0 = Snap(top + half, device), y1 = Snap(top + picture - half, device);
            if (x1 - x0 < 4 || y1 - y0 < 4) return;
            var box = new Rect(x0, y0, x1 - x0, y1 - y0);
            switch (grid.gapLook) {
                case AppSettings.GapBlur: DrawBlurred(context, tiles[last.Tile], box); break;
                case AppSettings.GapDate: if (grid.byDate) DrawDate(context, tiles[following], box); break;
                case AppSettings.GapPattern: DrawHatch(context, box); break;
                case AppSettings.GapScene: DrawOtherScene(context, tiles, last.Tile, box); break;
                case AppSettings.GapLinen: DrawLinen(context, tiles[following], box, device); break;
            }
        }

        // 흐린 배경: the picture of the tile right before the empty cells, made very small and drawn stretched over them.
        void DrawBlurred(DrawingContext context, Tile tile, Rect box) {
            string key = Catalog.MemoryKeyOf(tile);
            if (!blurs.TryGetValue(key, out var small)) {
                if (grid.catalog?.Tiles.Get(key) is not { } image) return;
                if (blursMade >= BlursPerFrame) { namesLeft = true; return; }
                blursMade++;
                var size = image.PixelSize;
                double shape = size.Width / (double)Math.Max(1, size.Height);
                var to = shape >= 1 ? new PixelSize(BlurSide, Math.Max(2, (int)Math.Round(BlurSide / shape))) : new PixelSize(Math.Max(2, (int)Math.Round(BlurSide * shape)), BlurSide);
                if (blurs.Count >= MostBlurs) {
                    foreach (var old in blurs.Values) Dispatcher.UIThread.Post(old.Dispose, DispatcherPriority.Background);
                    blurs.Clear();
                }
                small = blurs[key] = image.CreateScaledBitmap(to, BitmapInterpolationMode.MediumQuality);
            }
            DrawFilling(context, small, box, BitmapInterpolationMode.HighQuality);
            context.FillRectangle(blurWash!, box);
        }

        // 날짜: sorted by date modified, the date of the first file of the next row (month, day, or time per GapDateUnit).
        void DrawDate(DrawingContext context, Tile tile, Rect box) {
            if (MonthOf(tile) is not { } when) return;
            string unit = grid.gapDateUnit;
            var key = (unit, DateBucket(when, unit), (int)box.Width, L.Current);
            if (!dates.TryGetValue(key, out var words)) {
                if (namesMade >= NamesPerFrame) { namesLeft = true; return; }
                namesMade++;
                words = new FormattedText(DateWords(when, unit), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(typeface.FontFamily, FontStyle.Normal, FontWeight.SemiBold), GridRules.NameFont + 2, subtle) {
                    MaxTextWidth = Math.Max(10, box.Width - 8), MaxLineCount = 2, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
                };
                if (dates.Count > 400) dates.Clear();
                dates[key] = words;
            }
            using (context.PushClip(box)) context.DrawText(words, new Point(box.X + 4, box.Y + Math.Max(0, (box.Height - words.Height) / 2)));
        }

        // The date a file was last changed on, by the date modified on its tile; null when it has none.
        static DateTime? MonthOf(Tile tile) {
            long ft = tile.File.ModifiedFt;
            return ft <= 0 || ft >= DateTime.MaxValue.ToFileTimeUtc() ? null : DateTime.FromFileTimeUtc(ft).ToLocalTime();
        }

        static long DateBucket(DateTime when, string unit) => unit switch {
            AppSettings.GapDateMonth => when.Year * 12L + when.Month - 1,
            AppSettings.GapDateTime => when.Ticks / TimeSpan.TicksPerMinute,
            _ => when.Ticks / TimeSpan.TicksPerDay,
        };

        static string DateWords(DateTime when, string unit) {
            var inv = CultureInfo.InvariantCulture;
            if (L.IsKorean) {
                return unit switch {
                    AppSettings.GapDateMonth => string.Create(inv, $"{when.Year}년 {when.Month}월"),
                    AppSettings.GapDateTime => string.Create(inv, $"{when.Year}년 {when.Month}월 {when.Day}일 {when.Hour:00}:{when.Minute:00}"),
                    _ => string.Create(inv, $"{when.Year}년 {when.Month}월 {when.Day}일"),
                };
            }
            if (L.Current is AppLanguage.Japanese or AppLanguage.ChineseSimplified or AppLanguage.ChineseTraditional) {
                return unit switch {
                    AppSettings.GapDateMonth => string.Create(inv, $"{when.Year}年{when.Month}月"),
                    AppSettings.GapDateTime => string.Create(inv, $"{when.Year}年{when.Month}月{when.Day}日 {when.Hour:00}:{when.Minute:00}"),
                    _ => string.Create(inv, $"{when.Year}年{when.Month}月{when.Day}日"),
                };
            }
            string mon = inv.DateTimeFormat.GetAbbreviatedMonthName(when.Month);
            return unit switch {
                AppSettings.GapDateMonth => inv.DateTimeFormat.GetMonthName(when.Month) + " " + when.Year.ToString(inv),
                AppSettings.GapDateTime => string.Create(inv, $"{mon} {when.Day}, {when.Year} {when.Hour:00}:{when.Minute:00}"),
                _ => string.Create(inv, $"{mon} {when.Day}, {when.Year}"),
            };
        }

        // 리넨 천: the weave, made once for the theme and the screen's scale (a thread is as many dots as that scale wants) and
        // copied dot for dot over the empty cells; sorted by date modified, the next row's date in gold foil on it (by
        // month, day or time), made once per unit, bucket and width (and again for another theme, text size or screen scale).
        // Scrolling only copies what is made.
        Bitmap? cloth;
        (bool Dark, int Thread) clothFor;
        IPen? clothEdge;
        double clothEdgeAt;
        bool darkPaper;
        readonly Dictionary<(string Unit, long Bucket, int Width, AppLanguage Lang), Bitmap?> foils = new();
        double foilsAt;
        const int MostFoils = 120;

        void ForgetFoils() {
            foreach (var old in foils.Values) if (old != null) Dispatcher.UIThread.Post(old.Dispose, DispatcherPriority.Background);
            foils.Clear();
        }

        void DrawLinen(DrawingContext context, Tile following, Rect box, double device) {
            (bool Dark, int Thread) want = (darkPaper, Linen.ThreadWidth(device / UiScale.Current));
            if (cloth == null || clothFor != want) {
                if (cloth != null) Dispatcher.UIThread.Post(cloth.Dispose, DispatcherPriority.Background);
                cloth = Linen.Cloth(want.Thread, want.Dark);
                clothFor = want;
                clothEdge = null;
            }
            if (clothEdge == null || clothEdgeAt != device) {
                clothEdge = new Pen(new SolidColorBrush(Linen.EdgeOf(darkPaper)), 1 / device);
                clothEdgeAt = device;
            }
            // Copies of the weave from the box's corner, dot for dot (the box's edges are on whole dots).
            int side = cloth.PixelSize.Width, wide = (int)Math.Round(box.Width * device), high = (int)Math.Round(box.Height * device);
            for (int y = 0; y < high; y += side)
                for (int x = 0; x < wide; x += side) {
                    int w = Math.Min(side, wide - x), h = Math.Min(side, high - y);
                    context.DrawImage(cloth, new Rect(0, 0, w, h), new Rect(box.X + x / device, box.Y + y / device, w / device, h / device));
                }
            context.DrawRectangle(clothEdge, box.Deflate(0.5 / device), 0);
            if (!grid.byDate || MonthOf(following) is not { } when) return;
            if (foilsAt != device) { ForgetFoils(); foilsAt = device; }
            string unit = grid.gapDateUnit;
            var key = (unit, DateBucket(when, unit), (int)box.Width, L.Current);
            if (!foils.TryGetValue(key, out var foil)) {
                if (namesMade >= NamesPerFrame) { namesLeft = true; return; }
                namesMade++;
                if (foils.Count >= MostFoils) ForgetFoils();
                foil = foils[key] = Linen.Foil(DateWords(when, unit), new Typeface(typeface.FontFamily, FontStyle.Normal, FontWeight.SemiBold), box.Width - 8, device, darkPaper);
            }
            if (foil == null) return;
            var size = foil.PixelSize;
            double fw = size.Width / device, fh = size.Height / device;
            var at = new Rect(Snap(box.X + (box.Width - fw) / 2, device), Snap(box.Y + (box.Height - fh) / 2, device), fw, fh);
            using (context.PushClip(box)) context.DrawImage(foil, new Rect(0, 0, size.Width, size.Height), at);
        }

        // 옅은 무늬: faint slanting lines.
        void DrawHatch(DrawingContext context, Rect box) {
            var key = ((int)Math.Round(box.Width), (int)Math.Round(box.Height));
            if (!hatches.TryGetValue(key, out var lines)) {
                if (hatches.Count > 64) hatches.Clear();
                double step = 9 / UiScale.Current;
                lines = new StreamGeometry();
                using (var g = lines.Open())
                    for (double d = step / 2; d < key.Item1 + key.Item2; d += step) {
                        g.BeginFigure(new Point(d, 0), false);
                        g.LineTo(new Point(d - key.Item2, key.Item2));
                        g.EndFigure(false);
                    }
                hatches[key] = lines;
            }
            using (context.PushClip(box))
            using (context.PushTransform(Matrix.CreateTranslation(box.X, box.Y)))
                context.DrawGeometry(null, hatchPen, lines);
        }

        // 앞 파일의 다른 장면: another thumbnail of the original of the tile right before the empty cells (of those in memory, the one
        // farthest from it in the list), or the original's own picture where the app read one before it had a thumbnail. Faint. None:
        // nothing (an original without a thumbnail has no other picture).
        void DrawOtherScene(DrawingContext context, IReadOnlyList<Tile> tiles, int index, Rect box) {
            var catalog = grid.catalog;
            var tile = tiles[index];
            if (catalog == null || tile.Cover == null) return;
            Bitmap? image = null;
            int farthest = 0;
            for (int i = index - 1; i >= 0 && tiles[i].Family == tile.Family; i--)
                if (index - i > farthest && catalog.Tiles.Get(Catalog.MemoryKeyOf(tiles[i])) is { } found) { image = found; farthest = index - i; }
            for (int i = index + 1; i < tiles.Count && tiles[i].Family == tile.Family; i++)
                if (i - index > farthest && catalog.Tiles.Get(Catalog.MemoryKeyOf(tiles[i])) is { } found) { image = found; farthest = i - index; }
            image ??= catalog.Tiles.Get(TileKeys.Memory(tile.Path, tile.File.Size, tile.File.ModifiedFt, tile.CaseExact));
            if (image == null) return;
            DrawFilling(context, image, box, BitmapInterpolationMode.MediumQuality);
            context.FillRectangle(sceneWash!, box);
        }

        // A picture filling a box, the middle of it seen.
        static void DrawFilling(DrawingContext context, Bitmap image, Rect box, BitmapInterpolationMode quality) {
            var size = image.PixelSize;
            var part = GridRules.SeenPart(size.Width / (double)Math.Max(1, size.Height), box.Width / box.Height);
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = quality }))
                context.DrawImage(image, new Rect(part.X * size.Width, part.Y * size.Height, part.Width * size.Width, part.Height * size.Height), box);
        }

        // The rectangle being drawn with the mouse, and beside the pointer how many tiles are chosen.
        void DrawRange(DrawingContext context) {
            if (!grid.dragging || grid.dragFrom is not { } from) return;
            double s = 1 / UiScale.Current, offset = grid.offset;
            var to = new Point(grid.dragTo.X, grid.dragTo.Y - offset);
            context.DrawRectangle(accentWash, new Pen(accent, s), new Rect(new Point(from.X, from.Y - offset), to).Normalize());
            int chosen = grid.selected.Count;
            if (rangeWords == null || rangeCount != chosen) {
                rangeCount = chosen;
                rangeWords = new FormattedText(FolderTexts.SelectedCount.Format(chosen), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(typeface.FontFamily, FontStyle.Normal, FontWeight.SemiBold), 12 * s, text);
            }
            var card = new Rect(to.X + 14 * s, to.Y + 16 * s, rangeWords.Width + 12 * s, rangeWords.Height + 4 * s);
            context.FillRectangle(Brush("CardBack"), card, (float)(4 * s));
            context.DrawText(rangeWords, new Point(card.X + 6 * s, card.Y + 2 * s));
        }

        void DrawName(DrawingContext context, string name, Rect room, int key, int lines, IBrush brush, bool middle) {
            if (room.Width < 8 || room.Height < 8) return;
            if (!names.TryGetValue(key, out var formatted)) {
                if (namesMade >= NamesPerFrame) { namesLeft = true; return; }
                namesMade++;
                formatted = new FormattedText(name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, GridRules.NameFont, brush) {
                    MaxTextWidth = room.Width, MaxLineCount = Math.Max(1, lines), Trimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = TextAlignment.Center, LineHeight = GridRules.NameLine,
                };
                if (names.Count > 4000) names.Clear();
                names[key] = formatted;
            }
            double y = middle ? room.Y + Math.Max(0, (room.Height - formatted.Height) / 2) : room.Y;
            using (context.PushClip(room)) context.DrawText(formatted, new Point(room.X, y));
        }

        // What the corner of a tile says: the original's type, a triangle on videos only, or nothing. Returns the room it took
        // from the tile's right edge.
        double DrawMark(DrawingContext context, Tile tile, Rect box, bool top) {
            double s = 1 / UiScale.Current;
            if (box.Width < 40 || box.Height < 40 || grid.mark == AppSettings.MarkNone) return 5 * s;
            if (grid.mark == AppSettings.MarkVideo) {
                if (!tile.IsVideo) return 5 * s;
                DrawVideoMark(context, box, top);
                return 26 * s;
            }
            string format = FileKinds.FormatOf(tile.Name);
            if (format.Length == 0) return 5 * s;
            if (!formats.TryGetValue(format, out var label)) formats[format] = label = Label(format.ToLowerInvariant());
            var pill = new Rect(0, 0, label.Width + 9 * s, label.Height + 3 * s);
            // (A type too long for its tile is not drawn.)
            if (pill.Width > box.Width - 8 * s) return 5 * s;
            pill = pill.WithX(box.Right - pill.Width - 5 * s).WithY(top ? box.Y + 5 * s : box.Bottom - pill.Height - 5 * s);
            context.FillRectangle(Shade, pill, (float)(4 * s));
            label.Draw(context, new Point(pill.X + 4.5 * s, pill.Y + 1.5 * s));
            return pill.Width + 6 * s;
        }

        TextLayout Label(string text) => new(text, typeface, 10.5 / UiScale.Current, OnShade);

        // The marks for what was made from a thumbnail's original: small pills at the bottom left of its tile, one for each
        // kind ("jpg", "webp 2"), above the scene's time where that is shown. Their words are laid out once and kept, like
        // the file types. Where they are is worked out by one rule for the drawing and for the mouse.
        IEnumerable<(string Mark, Rect Pill, TextLayout Label)> MadePills(string[] marks, Rect box, double taken, bool timed) {
            double s = 1 / UiScale.Current;
            if (box.Width < 56 || box.Height < 56) yield break;
            double x = box.X + 5 * s;
            foreach (string mark in marks) {
                if (!formats.TryGetValue(mark, out var label)) formats[mark] = label = Label(mark);
                var pill = new Rect(x, box.Bottom - label.Height - 8 * s - (timed ? label.Height + 6 * s : 0), label.Width + 9 * s, label.Height + 3 * s);
                // (Never over the file's type at the right, or past the tile.)
                if (pill.Right > box.Right - (timed ? 5 * s : taken)) yield break;
                yield return (mark, pill, label);
                x = pill.Right + 3 * s;
            }
        }

        void DrawMade(DrawingContext context, string[] marks, Rect box, double taken, bool timed) {
            double s = 1 / UiScale.Current;
            foreach (var (_, pill, label) in MadePills(marks, box, taken, timed)) {
                context.FillRectangle(Shade, pill, (float)(4 * s));
                label.Draw(context, new Point(pill.X + 4.5 * s, pill.Y + 1.5 * s));
            }
        }

        /// <summary>The marks of a tile where they are on screen now (empty when it has none, or is not on screen).</summary>
        public List<(string Mark, Rect Pill)> MadeMarkBoxes(int tile) {
            var found = new List<(string, Rect)>();
            if (tile < 0 || tile >= grid.tiles.Count || grid.tiles[tile].Cover == null || grid.tiles[tile].Similar != null) return found;
            var marks = grid.MadeMarksOf(grid.tiles[tile]);
            var room = grid.PictureBoxOf(tile);
            if (marks.Length == 0 || room.IsEmpty) return found;
            var box = new Rect(room.X, room.Y, room.Width, room.Height);
            double s = 1 / UiScale.Current;
            // (The room the file's type takes at the right, as the drawing has it.)
            double taken = 5 * s;
            if (grid.mark == AppSettings.MarkVideo) taken = grid.tiles[tile].IsVideo ? 26 * s : 5 * s;
            else if (grid.mark != AppSettings.MarkNone && FileKinds.FormatOf(grid.tiles[tile].Name) is { Length: > 0 } format) {
                if (!formats.TryGetValue(format, out var type)) formats[format] = type = Label(format.ToLowerInvariant());
                if (type.Width + 9 * s <= box.Width - 8 * s) taken = type.Width + 15 * s;
            }
            bool timed = grid.coverTimes && grid.tiles[tile].Cover?.SceneMs != null && box.Width >= 56 && box.Height >= 40;
            foreach (var (mark, pill, _) in MadePills(marks, box, taken, timed)) found.Add((mark, pill));
            return found;
        }

        /// <summary>The mark of a tile that is at this point, or null.</summary>
        public string? MadeMarkAt(int tile, Point at) {
            if (!grid.madeMarks || grid.catalog == null || grid.catalog.Model.Made.IsEmpty) return null;
            foreach (var (mark, pill) in MadeMarkBoxes(tile)) if (pill.Inflate(2 / UiScale.Current).Contains(at)) return mark;
            return null;
        }

        // A label laid out once; a frame makes so many new ones and no more, as with the names.
        TextLayout? Kept<T>(Dictionary<T, TextLayout> kept, T key, Func<T, string> words) where T : notnull {
            if (kept.TryGetValue(key, out var label)) return label;
            if (namesMade >= NamesPerFrame) { namesLeft = true; return null; }
            namesMade++;
            if (kept.Count > 4000) kept.Clear();
            return kept[key] = Label(words(key));
        }

        void DrawVideoMark(DrawingContext context, Rect box, bool top) {
            double s = 1 / UiScale.Current, size = 20 * s;
            var mark = new Rect(box.Right - size - 5 * s, top ? box.Y + 5 * s : box.Bottom - size - 5 * s, size, size);
            context.FillRectangle(Shade, mark, (float)(4 * s));
            var triangle = new StreamGeometry();
            using (var g = triangle.Open()) {
                double cx = mark.X + mark.Width / 2, cy = mark.Y + mark.Height / 2;
                g.BeginFigure(new Point(cx - 3.2 * s, cy - 4.6 * s), true);
                g.LineTo(new Point(cx + 5 * s, cy));
                g.LineTo(new Point(cx - 3.2 * s, cy + 4.6 * s));
                g.EndFigure(true);
            }
            context.DrawGeometry(OnShade, null, triangle);
        }

        // "12:34": where the cover's scene is in its video (an option).
        void DrawTime(DrawingContext context, double sceneMs, Rect box, double taken) {
            double s = 1 / UiScale.Current;
            if (Kept(times, (long)sceneMs, static ms => TimeText.Length(ms)) is not { } label) return;
            var pill = new Rect(box.X + 5 * s, box.Bottom - label.Height - 8 * s, label.Width + 10 * s, label.Height + 3 * s);
            if (pill.Right > box.Right - taken) return;
            context.FillRectangle(Shade, pill, (float)(pill.Height / 2));
            label.Draw(context, new Point(pill.X + 5 * s, pill.Y + 1.5 * s));
        }

        // The similar-photo collection: the group's label on its first tile, "Suggested to keep", and the facts over the
        // bottom of the picture (size, type, date and how it differs). The other marks of a tile are not drawn there.
        void DrawSimilar(DrawingContext context, Tile tile, SimilarMark mark, Rect box, int index) {
            double s = 1 / UiScale.Current;
            // (A tile big enough for the facts says its type there.)
            bool says = box.Width >= 70 && box.Height >= 64 && mark.Info.Length > 0;
            if (grid.mark != AppSettings.MarkFormat || !says) DrawMark(context, tile, box, top: true);
            double y = box.Y + 5 * s;
            if (mark.StartsGroup) y = Pill(context, SimilarTexts.GroupLabel.Format(mark.Number, mark.Group.Files.Count), box, y, accent!) + 3 * s;
            if (mark.IsKeep) Pill(context, SimilarTexts.KeepLabel.Now, box, y, Keep);
            if (!says) return;
            var key = (index, (int)box.Width);
            if (!infos.TryGetValue(key, out var lines)) {
                if (namesMade >= NamesPerFrame) { namesLeft = true; return; }
                namesMade++;
                // Each line on its own, cut short with "…" when it is too long: a long first line used to wrap and push
                // the last one out, and the drive the file is on must stay. Three lines at most, as before.
                lines = mark.Info.Split('\n').Take(3).Select(line => new FormattedText(line, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 10.5 * s, OnShade) {
                    MaxTextWidth = Math.Max(10, box.Width - 10 * s), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, LineHeight = 14 * s,
                }).ToArray();
                if (infos.Count > 4000) infos.Clear();
                infos[key] = lines;
            }
            double tall = 0;
            foreach (var one in lines) tall += one.Height;
            double height = Math.Min(tall + 8 * s, box.Height * 0.6);
            var strip = new Rect(box.X, box.Bottom - height, box.Width, height);
            context.FillRectangle(Band, strip);
            using (context.PushClip(strip)) {
                double at = strip.Y + 4 * s;
                foreach (var one in lines) { context.DrawText(one, new Point(strip.X + 5 * s, at)); at += one.Height; }
            }
        }

        static readonly IBrush Band = new SolidColorBrush(Color.FromArgb(0xB8, 0x10, 0x12, 0x16));
        static readonly IBrush Keep = new SolidColorBrush(Color.FromRgb(0x1E, 0x8E, 0x3E));

        // A small label on a tile; returns where the next one goes.
        double Pill(DrawingContext context, string text, Rect box, double y, IBrush back) {
            double s = 1 / UiScale.Current;
            var label = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 10.5 * s, OnShade) {
                MaxTextWidth = Math.Max(10, box.Width - 20 * s), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
            };
            var pill = new Rect(box.X + 5 * s, y, Math.Min(label.Width + 10 * s, box.Width - 10 * s), label.Height + 3 * s);
            if (pill.Width < 16 * s || pill.Bottom > box.Bottom) return y;
            context.FillRectangle(back, pill, (float)(pill.Height / 2));
            using (context.PushClip(pill)) context.DrawText(label, new Point(pill.X + 5 * s, pill.Y + 1.5 * s));
            return pill.Bottom;
        }

        // "2/5": which of its original's covers this is.
        void DrawCount(DrawingContext context, Tile tile, Rect box) {
            double s = 1 / UiScale.Current;
            if (Kept(counts, (tile.CoverNumber, tile.CoverCount), static n => n.Item1 + "/" + n.Item2) is not { } label) return;
            var pill = new Rect(box.X + 5 * s, box.Y + 5 * s, label.Width + 10 * s, label.Height + 3 * s);
            if (pill.Right > box.Right) return;
            context.FillRectangle(Shade, pill, (float)(pill.Height / 2));
            label.Draw(context, new Point(pill.X + 5 * s, pill.Y + 1.5 * s));
        }
    }
}
