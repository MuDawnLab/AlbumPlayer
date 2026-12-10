using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The new files made from the original that is on in a large view, small, in a column at its left: the twin of the
/// column of thumbnails at its right (<see cref="CoverStrip"/>), with the same width, spaces and letters. A click shows
/// that file in the view; dragging it out hands the file itself to another program, as a copy; a right-click opens
/// its menu. A moving picture moves while the mouse is on it, unless a video is playing. A file whose drive is not
/// plugged in, or that can't be found, is pale. The column can be folded to a narrow one.
/// Its small pictures are the tiles' own (read from C: where the folder is an added one); nothing here asks a
/// sleeping drive for anything. It takes no keys.
/// </summary>
public sealed class MadeStrip : Border {
    public const double StripWidth = CoverStrip.StripWidth, FoldedWidth = 30;

    readonly Catalog catalog;
    readonly StackPanel list = new() { Spacing = 6, Margin = new Thickness(8, 4, 8, 10) };
    readonly Button fold, unfold, back;
    readonly DockPanel whole = new();
    readonly List<(MadeFile File, Button Tile, Picture Picture)> tiles = new();
    string shownKey = "";
    long marked;
    bool folded, gone, original = true;
    int count;

    /// <summary>A made file was clicked.</summary>
    public event Action<MadeFile>? Chosen;
    /// <summary>A made file was right-clicked: the file, and its tile (the menu opens there).</summary>
    public event Action<MadeFile, Control>? MenuAsked;
    /// <summary>A made file is being dragged out of the column.</summary>
    public event Action<MadeFile>? DragAsked;
    /// <summary>The person folded the column, or opened it again.</summary>
    public event Action<bool>? FoldAsked;
    /// <summary>[Show the original] was pressed (a made file is on in the original's place).</summary>
    public event Action? BackAsked;

    // What was just done to a made file and a button that takes it back, for a few seconds, under the files (as in the
    // column of thumbnails: beside the video, never over it).
    readonly TextBlock offerWords = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    readonly Button offerButton;
    readonly Border offer;
    readonly DispatcherTimer offerTimer = new();
    Action? offerRun;

    public bool Offering => offer.IsVisible;
    public event Action? OfferEnded;

    public void Offer(string words, string button, Action run, double seconds) {
        if (gone) return;
        offerWords.Text = TextRules.KeepWords(words);
        offerButton.Content = button;
        offerRun = run;
        offer.IsVisible = true;
        offerTimer.Stop();
        offerTimer.Interval = TimeSpan.FromSeconds(seconds);
        offerTimer.Start();
    }

    public void EndOffer() {
        offerTimer.Stop();
        if (!offer.IsVisible) return;
        offer.IsVisible = false;
        offerRun = null;
        OfferEnded?.Invoke();
    }

    public MadeStrip(Catalog catalog, bool floating = false) {
        this.catalog = catalog;
        Width = StripWidth;
        IsVisible = false;
        if (floating) Background = Brushes.Black; else this[!BackgroundProperty] = this.GetResourceObservable("Panel").ToBinding();
        back = Small(() => BackAsked?.Invoke());
        offerButton = Small(() => { var run = offerRun; EndOffer(); run?.Invoke(); });
        offerButton.Classes.Add("chosen");
        offer = new Border { IsVisible = false, Padding = new Thickness(8, 6, 8, 8), Child = new StackPanel { Spacing = 5, Children = { offerWords, offerButton } } };
        offerTimer.Tick += (_, _) => EndOffer();
        fold = new Button { Classes = { "flat" }, Content = "◂", MinWidth = 0, MinHeight = 0, Width = 22, Height = 22, Padding = new Thickness(0), FontSize = 12, Focusable = false, VerticalAlignment = VerticalAlignment.Top };
        fold.Click += (_, _) => FoldAsked?.Invoke(true);
        unfold = new Button { Classes = { "flat" }, Content = "▸", MinWidth = 0, MinHeight = 0, Width = 24, Height = 40, Padding = new Thickness(0), FontSize = 12, Focusable = false, Margin = new Thickness(3, 8, 3, 0), VerticalAlignment = VerticalAlignment.Top, IsVisible = false };
        unfold.Click += (_, _) => FoldAsked?.Invoke(false);
        var title = new TextBlock { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap }.Text(MadeTexts.Title);
        var head = new DockPanel();
        DockPanel.SetDock(fold, Dock.Right);
        head.Children.Add(fold);
        head.Children.Add(title);
        var top = new StackPanel { Spacing = 5, Margin = new Thickness(8, 8, 8, 4), Children = { head, back } };
        DockPanel.SetDock(top, Dock.Top);
        whole.Children.Add(top);
        DockPanel.SetDock(offer, Dock.Bottom);
        whole.Children.Add(offer);
        whole.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Child = new Panel { Children = { whole, unfold } };
        Tx.Follow(this, _ => Words());
        hoverWait.Tick += (_, _) => { hoverWait.Stop(); StartMoving(); };
        catalog.TilesArrived += PicturesArrived;
        catalog.TilePlayer.FrameReady += MovingReady;
        catalog.Playing.Began += StopMoving;
        // (The floating one leaves the screen each time it rests: what moves in it stands then, and it is let go with its large view.)
        DetachedFromVisualTree += (_, _) => { if (floating) StopMoving(); else Release(); };
    }

    /// <summary>Its pictures are let go; it is not shown again.</summary>
    public void Release() {
        if (gone) return;
        gone = true;
        offerTimer.Stop();
        StopMoving();
        catalog.TilesArrived -= PicturesArrived;
        catalog.TilePlayer.FrameReady -= MovingReady;
        catalog.Playing.Began -= StopMoving;
        catalog.Tiles.Want(this, []);
        movingPicture?.Dispose();
        movingPicture = null;
    }

    static Button Small(Action click) {
        var button = new Button { Classes = { "plain" }, MinHeight = 27, MinWidth = 0, Padding = new Thickness(6, 2, 6, 3), FontSize = 12, Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += (_, _) => click();
        return button;
    }

    void Words() {
        back.Content = MadeTexts.ViewOriginal.Now;
        ToolTip.SetTip(fold, MadeTexts.Fold.Now);
        ToolTip.SetTip(unfold, MadeTexts.Unfold.Format(count));
        foreach (var (file, tile, _) in tiles) ToolTip.SetTip(tile, TipOf(file));
    }

    string TipOf(MadeFile file) {
        // (Only while it is still in the bin: emptied from here since, it is gone.)
        if (file.Item is { RecycledUtc: > 0 } item && catalog.InBin(item)) return MadeTexts.InRecycleBin.Now;
        if (file.Away) return WhyAway(catalog, file.Item!);
        if (file.Gone) return MadeTexts.FileGone.Now;
        return file.Name + "\n" + TextRules.KeepWords(MadeTexts.DragTip.Now);
    }

    /// <summary>The words that say a file's drive is not plugged in, with the drive's name when it is known.</summary>
    public static string WhyAway(Catalog catalog, ItemRecord item) {
        string drive = catalog.WhereIs(item).Drive;
        return drive.Length > 0 ? MadeTexts.DriveAway.Format(drive) : MadeTexts.DriveAwayNoName.Now;
    }

    /// <summary>The made files to show (none hides the column), which one is on in the view (0: none), whether the
    /// column is folded, and whether the original itself is on.</summary>
    /// <param name="emptyToo">The column is there also with nothing made yet (the person asked for that): its heading alone.</param>
    /// <param name="canFold">False where it is never folded (in the black of a full screen).</param>
    public void Show(IReadOnlyList<MadeFile> files, long markedMade, bool fold, bool originalOn, bool emptyToo = false, bool canFold = true) {
        if (gone) return;
        this.fold.IsVisible = canFold;
        marked = markedMade;
        original = originalOn;
        count = files.Count;
        string key = string.Join(",", files.Select(f => f.Row.Id + "." + f.Row.ItemId + "." + (f.Usable ? f.Path : f.Away ? "away" : "gone") + "." + f.Name));
        if (key != shownKey) {
            shownKey = key;
            StopMoving();
            tiles.Clear();
            list.Children.Clear();
            foreach (var file in files) {
                var picture = new Picture(this, file);
                var words = new TextBlock { Text = Caption(file), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
                var tile = new Button {
                    Classes = { "plain" }, Padding = new Thickness(0), ClipToBounds = true, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinWidth = 0, MinHeight = 0,
                    Content = new StackPanel { Children = { picture, words } }, Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch, Opacity = file.Usable ? 1 : 0.45,
                };
                var mine = file;
                tile.Click += (_, _) => Chosen?.Invoke(mine);
                Point? down = null;
                tile.AddHandler(PointerPressedEvent, (_, e) => {
                    down = e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed ? e.GetPosition(tile) : null;
                    StopMoving();
                }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                tile.AddHandler(PointerMovedEvent, (_, e) => {
                    if (down is not { } from) return;
                    if (!e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed) { down = null; return; }
                    var now = e.GetPosition(tile);
                    if (Math.Abs(now.X - from.X) <= 6 && Math.Abs(now.Y - from.Y) <= 6) return;
                    down = null;
                    // (The button lets go of the mouse: the drag has it from here, and no click follows.)
                    e.Pointer.Capture(null);
                    DragAsked?.Invoke(mine);
                }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
                tile.AddHandler(PointerReleasedEvent, (_, e) => {
                    down = null;
                    if (e.InitialPressMouseButton != MouseButton.Right) return;
                    e.Handled = true;
                    MenuAsked?.Invoke(mine, tile);
                }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                tile.PointerEntered += (_, _) => Hover(mine, picture);
                tile.PointerExited += (_, _) => { if (ReferenceEquals(hoverOn, picture)) Hover(null, null); };
                ToolTip.SetTip(tile, TipOf(file));
                tiles.Add((file, tile, picture));
                list.Children.Add(tile);
            }
            AskPictures();
            if (files.Count > 0) catalog.CheckMadeMissing(files);
        }
        foreach (var (file, tile, _) in tiles) tile.Classes.Set("chosen", file.Row.Id == marked);
        back.IsVisible = !original;
        bool show = files.Count > 0 || Offering || emptyToo;
        if (folded != fold || show != IsVisible) {
            folded = fold;
            Width = folded ? FoldedWidth : StripWidth;
            whole.IsVisible = !folded;
            unfold.IsVisible = folded;
            if (folded) StopMoving();
            IsVisible = show;
            if (show) Layouts.Renew(this);
        }
        ToolTip.SetTip(unfold, MadeTexts.Unfold.Format(count));
    }

    static string Caption(MadeFile file) => file.Row.SceneMs is { } ms ? file.Mark + " · " + TimeText.Length(ms) : file.Mark;

    // ----- the small pictures: the tiles' own -----

    const int Side = 260;

    // What to ask the tile pictures for, for one made file: as a tile of its folder would. Null when its picture would
    // have to be read from a drive that may be asleep (it is asked for the next time the column is shown).
    TileWant? WantOf(MadeFile file) {
        if (!file.Usable || file.Item == null || PathText.Parent(file.Path!) is not { } folder) return null;
        string name = PathText.NameOf(file.Path!);
        var listing = catalog.Listings.Find(folder);
        FileEntry? entry = null;
        if (listing != null) foreach (var one in listing.Files) if (string.Equals(one.Name, name, listing.NameComparison)) { entry = one; break; }
        entry ??= new FileEntry { Name = name, Size = file.Item.Size, ModifiedFt = file.Item.ModifiedFt, CreatedFt = file.Item.CreatedFt, FileId = file.Item.FileId, Kind = FileKinds.Of(name), Width = file.Item.Width, Height = file.Item.Height };
        if (!entry.TileSaved && !catalog.Awake(file.Path!)) return null;
        return catalog.WantFor(new Tile { Folder = folder, File = entry, CaseExact = listing?.CaseSensitive ?? file.Item.CaseExact }, Side);
    }

    void AskPictures() {
        var wants = new List<TileWant>();
        foreach (var (file, _, picture) in tiles) {
            picture.Want = WantOf(file);
            if (picture.Want != null) wants.Add(picture.Want);
            // (A picture that is in memory already has its own shape from the start.)
            picture.Arrived();
        }
        catalog.Tiles.Want(this, wants);
    }

    void PicturesArrived() {
        if (gone || !IsVisible || folded) return;
        foreach (var (_, _, picture) in tiles) picture.Arrived();
    }

    // One made file's picture. Drawn from the tile pictures in memory each time (they are let go of and read again as
    // memory asks); while the mouse is on a moving picture, from the pictures of the hover player.
    sealed class Picture : Control {
        readonly MadeStrip strip;
        readonly MadeFile file;
        double shape;
        public TileWant? Want;
        public WriteableBitmap? Moving;

        public Picture(MadeStrip strip, MadeFile file) {
            this.strip = strip;
            this.file = file;
            shape = file.Item is { Width: > 0, Height: > 0 } item ? (double)item.Width / item.Height : 16.0 / 9;
        }

        Bitmap? Still => Want == null ? null : strip.catalog.Tiles.Get(Want.Key);

        public void Arrived() {
            if (Still is { } picture && picture.PixelSize.Height > 0) {
                double now = (double)picture.PixelSize.Width / picture.PixelSize.Height;
                if (Math.Abs(now - shape) > 0.01) { shape = now; InvalidateMeasure(); }
            }
            InvalidateVisual();
        }

        // (A very tall or very wide one does not take the column over.)
        protected override Size MeasureOverride(Size available) {
            double wide = double.IsInfinity(available.Width) ? StripWidth - 16 : available.Width;
            return new Size(wide, Math.Round(wide / Math.Clamp(shape, 0.5, 3)));
        }

        public override void Render(DrawingContext context) {
            var room = new Rect(Bounds.Size);
            IImage? picture = Moving ?? (IImage?)Still;
            if (picture == null || picture.Size.Width <= 0 || picture.Size.Height <= 0) {
                context.FillRectangle(new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)), room);
                return;
            }
            double scale = Math.Min(room.Width / picture.Size.Width, room.Height / picture.Size.Height);
            double w = picture.Size.Width * scale, h = picture.Size.Height * scale;
            context.DrawImage(picture, new Rect(picture.Size), new Rect((room.Width - w) / 2, (room.Height - h) / 2, w, h));
        }
    }

    // ----- the one that moves while the mouse is on it -----

    readonly DispatcherTimer hoverWait = new() { Interval = TimeSpan.FromMilliseconds(Grid.TileGrid.HoverMs) };
    Picture? hoverOn, movingOn;
    MadeFile? hoverFile;
    WriteableBitmap? movingPicture;
    MovingPicture? movingWebp;
    long movingToken;
    int movingPending, movingAsk;
    static long tokens = 1L << 40;   // (apart from the grids' own)

    void Hover(MadeFile? file, Picture? picture) {
        StopMoving();
        hoverOn = picture;
        hoverFile = file;
        if (file is { Usable: true, Row.Kind: MadeKind.Moving }) hoverWait.Start();
    }

    void StartMoving() {
        var picture = hoverOn;
        var file = hoverFile;
        // (Never while a video plays, and never from a drive that may be asleep.)
        if (gone || folded || picture == null || file is not { Usable: true } || catalog.Playing.Busy || !catalog.Awake(file.Path!)) return;
        double device = (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) * UiScale.Current;
        int w = (int)Math.Round(picture.Bounds.Width * device), h = (int)Math.Round(picture.Bounds.Height * device);
        if (w < 8 || h < 8) return;
        string path = file.Path!;
        long token = movingToken = Interlocked.Increment(ref tokens);
        movingOn = picture;
        int ask = ++movingAsk;
        if (!path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) { catalog.TilePlayer.Play(path, w, h, token); return; }
        // A moving WebP is read here and handed to the player picture by picture (it can't read one by itself).
        catalog.ReadMovingWebp(path).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            var read = task.IsCompletedSuccessfully ? task.Result : null;
            if (gone || ask != movingAsk || movingToken != token || read == null) { read?.Dispose(); return; }
            movingWebp = read;
            catalog.TilePlayer.Play(read.Address, w, h, token, null, read.LoadOptions);
        }), TaskScheduler.Default);
    }

    void StopMoving() {
        hoverWait.Stop();
        movingAsk++;
        if (movingOn == null && movingToken == 0) return;
        if (movingOn is { } was) { was.Moving = null; was.InvalidateVisual(); }
        movingOn = null;
        movingToken = 0;
        catalog.TilePlayer.Stop();
        var webp = movingWebp;
        movingWebp = null;
        // (Let go a moment later: the player may be reading from it this instant.)
        if (webp != null) DispatcherTimer.RunOnce(webp.Dispose, TimeSpan.FromSeconds(1));
    }

    // Called on the player's worker for every new picture.
    void MovingReady() {
        if (Interlocked.Exchange(ref movingPending, 1) != 0) return;
        Dispatcher.UIThread.Post(TakeMoving, DispatcherPriority.Render);
    }

    void TakeMoving() {
        Volatile.Write(ref movingPending, 0);
        // (Every grid and every column hears of every new picture: only the one with something moving fetches it.)
        if (movingOn == null || gone) return;
        var player = catalog.TilePlayer;
        var frame = player.Take();
        if (frame == null) return;
        try {
            if (movingOn == null || frame.Token != movingToken) return;
            if (movingPicture == null || movingPicture.PixelSize.Width != frame.Width || movingPicture.PixelSize.Height != frame.Height) {
                movingPicture?.Dispose();
                movingPicture = new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque);
            }
            using (var locked = movingPicture.Lock()) frame.CopyTo(locked.Address, locked.RowBytes);
            movingOn.Moving = movingPicture;
            movingOn.InvalidateVisual();
            MovingShownForChecks++;
        } finally { player.Return(frame); }
    }

    // For the checks.
    internal int CountForChecks => tiles.Count;
    internal bool FoldedForChecks => folded;
    internal long MarkedForChecks => marked;
    internal int MovingShownForChecks { get; private set; }
    internal IReadOnlyList<MadeFile> FilesForChecks => tiles.Select(t => t.File).ToList();
    internal void ChooseForChecks(int index) => Chosen?.Invoke(tiles[index].File);
    internal void MenuForChecks(int index) => MenuAsked?.Invoke(tiles[index].File, tiles[index].Tile);
    internal void DragForChecks(int index) => DragAsked?.Invoke(tiles[index].File);
    internal void HoverForChecks(int index) { if (index < 0) Hover(null, null); else { Hover(tiles[index].File, tiles[index].Picture); hoverWait.Stop(); StartMoving(); } }
    internal void FoldForChecks(bool fold) => FoldAsked?.Invoke(fold);
    internal (string Words, Button Button) OfferForChecks => (offerWords.Text ?? "", offerButton);
    internal bool HasPictureForChecks(int index) => tiles[index].Picture.Want is { } want && catalog.Tiles.Get(want.Key) != null;
}
