using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The covers of the original that is on in a large view, small, in a column at its right (the old app's cover strip).
/// A click goes to that cover: to its scene in the video while the original is shown, or to the cover's own picture
/// while covers are shown. Above them: [Show the cover] / [Show the original], and [Change the cover]. It takes no
/// keys: every shortcut of the large view goes on working. Its small pictures are read from C: behind. In full screen
/// (<c>floating</c>) it lies in the black beside the picture, dark, as high as what is in it. A file without a
/// thumbnail may have one card here instead: the picture its tile shows in the grid, the same shape and cut the same
/// way, read from C: only. That card can be folded to a narrow column; the thumbnails never are.
/// </summary>
public sealed class CoverStrip : Border {
    public const double StripWidth = 132, FoldedWidth = 30;

    /// <summary>What the tile of a file without a thumbnail shows: its picture kept on C:, the shape of a cell, whether
    /// wide pictures take more cells, whether such tiles fill their cells, whether the file moves (a click goes to its
    /// beginning: which scene Windows took for the tile is not known), and the key that makes a thumbnail ("" for
    /// none).</summary>
    public sealed record PlainCard(string SavedFile, double CellShape, bool Wide, bool Fill, bool Moves, string CoverKey);

    readonly StackPanel list = new() { Spacing = 6, Margin = new Thickness(8, 4, 8, 10) };
    readonly Button toggle, edit;
    readonly Dictionary<string, Bitmap> pictures = new(StringComparer.Ordinal);
    // The picture control each cover has on screen right now, and the covers whose picture is being read.
    readonly Dictionary<string, Image> images = new(StringComparer.Ordinal);
    readonly HashSet<string> reading = new(StringComparer.Ordinal);
    readonly List<(CoverRecord Cover, Button Tile)> tiles = new();
    string shownKey = "";
    long marked;
    string broughtFor = "";
    bool coverView, gone;
    Func<CoverRecord, string> fileOf = _ => "";

    /// <summary>A cover was clicked.</summary>
    public event Action<CoverRecord>? Chosen;
    public event Action? ToggleAsked;
    public event Action? EditAsked;
    /// <summary>A cover was right-clicked: the cover, and its tile (the menu opens there).</summary>
    public event Action<CoverRecord, Control>? MenuAsked;
    /// <summary>The card of a file without a thumbnail was clicked (a video's).</summary>
    public event Action? PlainChosen;
    /// <summary>The person folded that card, or opened it again.</summary>
    public event Action<bool>? FoldAsked;

    // The card of a file without a thumbnail: the picture as its tile shows it, and a line under it.
    readonly TextBlock heading = new() { FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap };
    readonly Button fold, unfold, plainTile;
    readonly PlainPicture plainPicture = new();
    readonly TextBlock plainWords = new() { FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    readonly DockPanel whole = new();
    PlainCard? plain;
    string plainKey = "";
    // The card's pictures that could not be read: the card is not shown for them.
    readonly HashSet<string> plainFailed = new(StringComparer.Ordinal);
    bool folded, canFold = true;

    // What was just done to a thumbnail and a button that takes it back, for a few seconds, under the thumbnails: the
    // video is not covered.
    readonly TextBlock offerWords = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    readonly Button offerButton;
    readonly Border offer;
    readonly DispatcherTimer offerTimer = new();
    Action? offerRun;

    /// <summary>The line is up (the column stays, even with no thumbnail left to show).</summary>
    public bool Offering => offer.IsVisible;
    /// <summary>The line went away, by its time or by its button.</summary>
    public event Action? OfferEnded;

    public void Offer(string words, string button, Action run, double seconds) {
        if (gone) return;
        offerWords.Text = TextRules.KeepWords(words);
        offerButton.Content = Lines(button);
        offerRun = run;
        offer.IsVisible = true;
        if (!IsVisible) { IsVisible = true; Layouts.Renew(this); }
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

    public CoverStrip(bool floating = false) {
        Width = StripWidth;
        IsVisible = false;
        if (floating) Background = Brushes.Black; else this[!BackgroundProperty] = this.GetResourceObservable("Panel").ToBinding();
        toggle = Small(() => ToggleAsked?.Invoke());
        edit = Small(() => EditAsked?.Invoke());
        // (At the right of the picture: folded, it goes to the right; opened, it comes back to the left.)
        fold = new Button { Classes = { "flat" }, Content = "▸", MinWidth = 0, MinHeight = 0, Width = 22, Height = 22, Padding = new Thickness(0), FontSize = 12, Focusable = false, VerticalAlignment = VerticalAlignment.Top, IsVisible = false };
        fold.Click += (_, _) => FoldAsked?.Invoke(true);
        unfold = new Button { Classes = { "flat" }, Content = "◂", MinWidth = 0, MinHeight = 0, Width = 24, Height = 40, Padding = new Thickness(0), FontSize = 12, Focusable = false, Margin = new Thickness(3, 8, 3, 0), VerticalAlignment = VerticalAlignment.Top, IsVisible = false };
        unfold.Click += (_, _) => FoldAsked?.Invoke(false);
        plainTile = new Button { Classes = { "plain" }, Padding = new Thickness(0), ClipToBounds = true, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinWidth = 0, MinHeight = 0,
            Content = plainPicture, Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch };
        plainTile.Click += (_, _) => { if (plain is { Moves: true }) PlainChosen?.Invoke(); };
        offerButton = Small(() => { var run = offerRun; EndOffer(); run?.Invoke(); });
        offerButton.Classes.Add("chosen");
        offer = new Border { IsVisible = false, Padding = new Thickness(8, 6, 8, 8), Child = new StackPanel { Spacing = 5, Children = { offerWords, offerButton } } };
        offerTimer.Tick += (_, _) => EndOffer();
        Tx.Follow(this, _ => Words());
        var top = new StackPanel { Spacing = 5, Margin = new Thickness(8, 8, 8, 4) };
        var head = new DockPanel();
        DockPanel.SetDock(fold, Dock.Right);
        head.Children.Add(fold);
        head.Children.Add(heading);
        top.Children.Add(head);
        top.Children.Add(toggle);
        top.Children.Add(edit);
        DockPanel.SetDock(top, Dock.Top);
        whole.Children.Add(top);
        DockPanel.SetDock(offer, Dock.Bottom);
        whole.Children.Add(offer);
        whole.Children.Add(new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Child = new Panel { Children = { whole, unfold } };
        // (The floating one leaves the screen each time it rests: it is let go with its large view.)
        if (!floating) DetachedFromVisualTree += (_, _) => Release();
    }

    /// <summary>Its pictures are let go; it is not shown again.</summary>
    public void Release() { gone = true; offerTimer.Stop(); Forget(); }

    static Button Small(Action click) {
        var button = new Button { Classes = { "plain" }, MinHeight = 27, MinWidth = 0, Padding = new Thickness(6, 2, 6, 3), FontSize = 12, Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += (_, _) => click();
        return button;
    }

    // A button's words go on to a second line when the column is too narrow for them ("Change the thumbnail" in English
    // was cut at "Change the thumbı"); in Korean they stay on one line.
    static TextBlock Lines(string words) =>
        new() { Text = TextRules.KeepWords(words), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };

    void Words() {
        toggle.Content = Lines((coverView ? CoverTexts.ViewOriginal : CoverTexts.ViewCover).Now);
        edit.Content = Lines(CoverTexts.MenuChange.Now);
        heading.Text = TextRules.KeepWords((plain != null ? CoverTexts.PlainHeading : CoverTexts.CoversOfThis).Now);
        if (plain != null) plainWords.Text = TextRules.KeepWords(CoverTexts.PlainWords.Format(CoverTexts.PlainMake.Now + KeyNames.Behind(plain.CoverKey)));
        ToolTip.SetTip(fold, CoverTexts.PlainFold.Now);
        ToolTip.SetTip(unfold, CoverTexts.PlainUnfold.Now);
        ToolTip.SetTip(plainTile, plain is { Moves: true } ? CoverTexts.PlainTip.Now : null);
    }

    void Forget() {
        foreach (var picture in pictures.Values) picture.Dispose();
        pictures.Clear();
    }

    /// <summary>The covers to show (none hides the strip), which one is marked, and whether a cover's own picture is on.</summary>
    /// <param name="plainCard">With no cover: the card of the file's tile instead (null: none).</param>
    /// <param name="foldCard">That card is folded to a narrow column.</param>
    /// <param name="mayFold">False where it is never folded (in the black of a full screen).</param>
    public void Show(IReadOnlyList<CoverRecord> covers, long markedCover, bool showingCover, Func<CoverRecord, string> coverFile,
            PlainCard? plainCard = null, bool foldCard = false, bool mayFold = true) {
        fileOf = coverFile;
        marked = markedCover;
        coverView = showingCover;
        canFold = mayFold;
        var card = covers.Count == 0 && plainCard != null && !plainFailed.Contains(plainCard.SavedFile) ? plainCard : null;
        plain = card;
        toggle.IsVisible = edit.IsVisible = card == null;
        fold.IsVisible = card != null && mayFold;
        Words();
        string key = card != null ? "plain|" + card.SavedFile : string.Join(",", covers.Select(c => c.Id + "." + c.Revision));
        if (card != null) ShowPlain(card, key);
        else if (key != shownKey) {
            shownKey = key;
            tiles.Clear();
            images.Clear();
            list.Children.Clear();
            // Pictures of covers that are no longer listed are let go.
            var keep = new HashSet<string>(covers.Select(c => c.Id + "." + c.Revision), StringComparer.Ordinal);
            foreach (string old in pictures.Keys.Where(k => !keep.Contains(k)).ToList()) { pictures[old].Dispose(); pictures.Remove(old); }
            int number = 0;
            foreach (var cover in covers) {
                number++;
                var image = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch };
                var frame = new Panel { Children = { image } };
                // Which one of them it is (the old app's badge).
                if (covers.Count > 1) frame.Children.Add(new Border {
                    Background = new SolidColorBrush(Color.FromArgb(0xCC, 0, 0, 0)), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1), Margin = new Thickness(4),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
                    Child = new TextBlock { Text = number + "/" + covers.Count, FontSize = 11, Foreground = Brushes.White },
                });
                var content = new StackPanel { Children = { frame } };
                if (cover.SceneMs is { } ms) content.Children.Add(new TextBlock { Text = TimeText.Length(ms), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) });
                var tile = new Button { Classes = { "plain" }, Padding = new Thickness(0), ClipToBounds = true, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinWidth = 0, MinHeight = 0, Content = content, Focusable = false, HorizontalAlignment = HorizontalAlignment.Stretch };
                var mine = cover;
                tile.Click += (_, _) => Chosen?.Invoke(mine);
                // (The thumbnail that was clicked, not the marked one. Nothing else of the column has a menu.)
                tile.AddHandler(PointerReleasedEvent, (_, e) => {
                    if (e.InitialPressMouseButton != Avalonia.Input.MouseButton.Right) return;
                    e.Handled = true;
                    MenuAsked?.Invoke(mine, tile);
                }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                tiles.Add((cover, tile));
                list.Children.Add(tile);
                Fetch(cover, image);
            }
        }
        foreach (var (cover, tile) in tiles) tile.Classes.Set("chosen", cover.Id == marked);
        bool show = covers.Count > 0 || card != null || Offering;
        bool narrow = card != null && foldCard && mayFold && !Offering;
        if (show != IsVisible || narrow != folded) {
            folded = narrow;
            Width = folded ? FoldedWidth : StripWidth;
            whole.IsVisible = !folded;
            unfold.IsVisible = folded;
            IsVisible = show;
            if (show) Layouts.Renew(this);
        }
        // The marked one is in sight, once for each time it is marked: where the person scrolled to afterwards stays.
        string bring = key + "|" + marked;
        if (bring == broughtFor || !show) return;
        broughtFor = bring;
        BringMarked();
    }

    // The card of a file without a thumbnail: made once for each file, its picture read from C: behind. One that can't be read takes
    // the card away (nothing else is read for it).
    void ShowPlain(PlainCard card, string key) {
        plainTile.IsHitTestVisible = card.Moves;
        plainPicture.Shape(card.CellShape, card.Wide, card.Fill);
        if (key == shownKey) return;
        shownKey = key;
        tiles.Clear();
        images.Clear();
        list.Children.Clear();
        Forget();
        plainPicture.Source = null;
        list.Children.Add(plainTile);
        list.Children.Add(plainWords);
        plainKey = card.SavedFile;
        string file = card.SavedFile;
        Task.Run(() => {
            try {
                using var read = TileSupply<object>.ReadSaved(file, 260);
                return read == null ? (Bitmap?)null : ScreenBitmaps.From(read);
            } catch (Exception problem) { ErrorLog.Quiet(problem); return (Bitmap?)null; }
        }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            var picture = task.IsCompletedSuccessfully ? task.Result : null;
            if (gone || plainKey != file) { picture?.Dispose(); return; }
            if (picture == null) {
                plainFailed.Add(file);
                // (The window lays the column out again, as when a line under it went away.)
                if (plain?.SavedFile == file) { plain = null; shownKey = ""; list.Children.Clear(); IsVisible = Offering; OfferEnded?.Invoke(); }
                return;
            }
            pictures["plain"] = picture;
            plainPicture.Source = picture;
        }), TaskScheduler.Default);
    }

    /// <summary>Scrolls to the marked one, once everything has its place.</summary>
    public void BringMarked() {
        var now = tiles.FirstOrDefault(t => t.Cover.Id == marked).Tile;
        if (now != null) Dispatcher.UIThread.Post(() => { if (!gone && now.IsEffectivelyVisible) now.BringIntoView(); }, DispatcherPriority.Background);
    }

    // A cover's small picture: from memory, else read from C: on a worker and put in when it comes. It goes to
    // the picture control the cover has on screen then (the list may have been made again meanwhile).
    void Fetch(CoverRecord cover, Image image) {
        string key = cover.Id + "." + cover.Revision;
        images[key] = image;
        if (pictures.TryGetValue(key, out var have)) { image.Source = have; return; }
        if (!reading.Add(key)) return;
        string file = fileOf(cover);
        var trim = CoverTrim.Of(cover);
        Task.Run(() => {
            try {
                using var read = TileSupply<object>.ReadSaved(file, 260, trim);
                return read == null ? (Bitmap?)null : ScreenBitmaps.From(read);
            } catch (Exception problem) { ErrorLog.Quiet(problem); return (Bitmap?)null; }
        }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            reading.Remove(key);
            var picture = task.IsCompletedSuccessfully ? task.Result : null;
            if (picture == null) return;
            if (gone || !images.TryGetValue(key, out var shown)) { picture.Dispose(); return; }
            if (pictures.TryGetValue(key, out var kept)) { picture.Dispose(); picture = kept; } else pictures[key] = picture;
            shown.Source = picture;
        }), TaskScheduler.Default);
    }

    // For the checks.
    internal bool PlainForChecks => plain != null;
    internal int CountForChecks => tiles.Count;
    internal long MarkedForChecks => marked;
    internal void ChooseForChecks(int index) => Chosen?.Invoke(tiles[index].Cover);
    internal void ToggleForChecks() => ToggleAsked?.Invoke();
    internal void MenuForChecks(int index) => MenuAsked?.Invoke(tiles[index].Cover, tiles[index].Tile);
    internal (string Words, Button Button) OfferForChecks => (offerWords.Text ?? "", offerButton);
}

/// <summary>
/// The picture of a tile without a thumbnail, as the grid draws it (GridRules): in a box of as many cells as a picture of its shape
/// takes, filling it with the same part cut off (more below than above: faces are in the upper part), or whole inside it where so
/// much would be cut that the grid shows it whole.
/// </summary>
sealed class PlainPicture : Control {
    Bitmap? source;
    double cellShape = 9.0 / 16;
    bool wide = true, fill = true;

    public Bitmap? Source {
        get => source;
        set { source = value; InvalidateMeasure(); InvalidateVisual(); }
    }

    public void Shape(double cell, bool wideTiles, bool fillTiles) {
        if (cell == cellShape && wideTiles == wide && fillTiles == fill) return;
        (cellShape, wide, fill) = (cell, wideTiles, fillTiles);
        InvalidateMeasure();
        InvalidateVisual();
    }

    double PictureShape => source is { } s && s.PixelSize.Height > 0 ? (double)s.PixelSize.Width / s.PixelSize.Height : cellShape;

    // (Three cells to a row at least: where there are fewer, the grid widens nothing, and the column says how most rows look.)
    double BoxShape => GridRules.SpanOf(PictureShape, cellShape, GridRules.MostSpan, wide) * cellShape;

    protected override Size MeasureOverride(Size available) {
        double width = double.IsFinite(available.Width) ? available.Width : CoverStrip.StripWidth - 16;
        return new Size(width, Math.Round(width / BoxShape));
    }

    public override void Render(DrawingContext context) {
        var box = new Rect(Bounds.Size);
        if (this.TryFindResource("TileBand", ActualThemeVariant, out object? band) && band is IBrush ground) context.FillRectangle(ground, box);
        if (source is not { } picture) return;
        var size = picture.PixelSize;
        double shape = PictureShape, room = box.Width / Math.Max(1, box.Height);
        if (GridRules.Fills(shape, room, fill)) {
            var part = GridRules.SeenPart(shape, room, fill ? GridRules.PlainTop : 0.5);
            context.DrawImage(picture, new Rect(part.X * size.Width, part.Y * size.Height, part.Width * size.Width, part.Height * size.Height), box);
        } else {
            var whole = GridRules.FitWhole(shape, new RectD(box.X, box.Y, box.Width, box.Height));
            context.DrawImage(picture, new Rect(0, 0, size.Width, size.Height), new Rect(whole.X, whole.Y, whole.Width, whole.Height));
        }
    }
}
