using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Grid;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// The folder window: the top row (back, forward, up, refresh, the address bar, formats, search), the folder tree on
/// the left, the folders area and the grid of tiles, and the bottom row (All / Cover O / Cover X, the collections, the
/// count, select, sort, cover size, work behind). New buttons go into the rows that exist: in principle no row is
/// added that would take room from the photos. The one exception is the similar-photo
/// collection's bar (FolderWindow.Similar.cs).
/// </summary>
public sealed partial class FolderWindow : AppWindow {
    // The last window while work goes on: kept in the tray, stopped, or asked about first.
    protected override void OnClosing(WindowClosingEventArgs e) {
        if (AlbumPlayer.App.Shell.LastWindowGuard.Holds(this, e)) return;
        base.OnClosing(e);
    }

    readonly Catalog catalog;
    readonly FolderView view;
    readonly TileGrid grid = new();
    readonly FolderPane pane = new();
    readonly AiWorkPanel aiBox = new();
    readonly FolderTree tree;
    readonly AddressBar address = new();
    readonly Avalonia.Controls.Grid body = new(), center = new(), bottom = new();
    readonly DockPanel top = new() { Margin = new Thickness(5, 3, 5, 3), LastChildFill = true };
    readonly ColumnDefinition treeColumn = new(220, GridUnitType.Pixel), splitColumn = new(4, GridUnitType.Pixel);
    readonly GridSplitter splitter = new() { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent, Focusable = false };
    readonly Button back, forward, up, refresh, treeButton, searchButton, formatButton, newWindow, options;
    readonly Button searchScopeButton = new() { Classes = { "flat" }, IsVisible = false, Focusable = false };
    readonly TextBox search = new() { Classes = { "plain" }, Width = SearchMost, IsVisible = false };
    bool searchScopeMenuOpen;
    readonly Button[] filters = new Button[3], collections = new Button[3];
    readonly TextBlock count = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "subtle" } };
    readonly Button rangeButton = new() { Classes = { "flat" }, IsVisible = false };
    readonly Button select = new() { Classes = { "flat" } }, sort = new() { Classes = { "flat" } }, size = new() { Classes = { "flat" } }, jobs = new() { Classes = { "flat" }, IsVisible = false }, queue = new() { Classes = { "flat" }, IsVisible = false };
    readonly Button tagsButton = new() { Classes = { "flat" } };
    readonly StackPanel left = new() { Orientation = Orientation.Horizontal, Spacing = 3 }, middle = new() { Orientation = Orientation.Horizontal, Spacing = 3 },
        right = new() { Orientation = Orientation.Horizontal, Spacing = 3, HorizontalAlignment = HorizontalAlignment.Right };
    readonly ThumbnailDiagram firstAlbum = new();
    readonly Button firstNews = new() { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Center };
    readonly StackPanel message = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460, Spacing = 6, IsVisible = false };
    readonly TextBlock messageTitle = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
        messageBody = new() { FontSize = 13, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Classes = { "subtle" } };
    readonly Button messageButton = new() { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
    Action? messageAction;
    Flyout? sizeList, formatList, sortList, jobList;
    bool treeOpen, gone;
    string hintedFor = "";

    public FolderView View => view;
    public TileGrid Tiles => grid;

    internal void AskForPicturesAgain() {
        grid.AskAgain();
        pane.AskAgain();
    }

    public FolderWindow(Catalog catalog, Place start) : this(catalog, start, null, false) { }

    internal FolderWindow(Catalog catalog, Place start, Viewer.PlaylistWindow? destination, bool pickFolders) {
        this.catalog = catalog;
        playlistTarget = destination;
        view = new FolderView(catalog);
        SetBaseSize(1100, 680, 420, 320);
        // While a large view is in front, a notice of this window is said in its corner instead (nothing covers a video).
        Notices.Redirect = AlbumPlayer.App.Viewer.ViewerWindows.SayInFront;

        // ----- the top row -----
        treeButton = Icons.Button(Icons.Tree, FolderTexts.Tree, ToggleTree);
        back = Icons.Button(Icons.Back, FolderTexts.Back, () => GoBack());
        forward = Icons.Button(Icons.Forward, FolderTexts.Forward, () => GoForward());
        up = Icons.Button(Icons.Up, FolderTexts.Up, GoUp);
        refresh = Icons.Button(Icons.Refresh, FolderTexts.Refresh, () => view.Refresh());
        ejectButton = Icons.Button(Icons.Eject, DriveTexts.EjectList, () => OpenEjectList(ejectButton!));
        foreach (var button in new[] { treeButton, ejectButton, back, forward, up, refresh }) { DockPanel.SetDock(button, Dock.Left); top.Children.Add(button); }
        ejectButton.Margin = new Thickness(0, 0, 4, 0);
        options = Icons.Button(Icons.Gear, FolderTexts.Options, () => OptionsWindow.Open(this));
        newWindow = Icons.Button(Icons.NewWindow, FolderTexts.NewWindowTip, () => FolderWindows.Open(view.Place, this));
        searchButton = Icons.Button(Icons.Search, FolderTexts.Search, BeginSearch);
        searchScopeButton.Click += (_, _) => OpenSearchScope();
        formatButton = new Button { Classes = { "flat" } }.Hint(FolderTexts.Format, FolderTexts.FormatTip);
        formatButton.Click += (_, _) => OpenFormats();
        foreach (var control in new Control[] { options, newWindow, search, searchScopeButton, searchButton, formatButton }) { DockPanel.SetDock(control, Dock.Right); top.Children.Add(control); }
        search.Margin = new Thickness(4, 0, 0, 0);
        searchScopeButton.Margin = new Thickness(4, 0, 0, 0);
        address.Margin = new Thickness(4, 0, 4, 0);
        top.Children.Add(address);
        address.Chosen += place => Go(place);
        address.Typed += typed => GoToTyped(typed, byPerson: true);
        address.Left += () => grid.Focus();
        // (What is looked at stays in view while a word is typed in a folder, as in the old app; the pages that gather start from the top.)
        search.TextChanged += (_, _) => {
            string text = search.Text ?? "";
            var q = view.Query with { Search = text };
            if (string.IsNullOrWhiteSpace(text) && q.Sort == SortKind.Relevance) {
                var (savedSort, savedDown) = ReadSort();
                q = q with { Sort = savedSort, Descending = savedDown };
            }
            view.SetQuery(q, view.Place.IsFolder && view.Query.Scope == SearchScope.CurrentFolder ? grid.TopTileIfScrolled : null);
            if (string.IsNullOrWhiteSpace(text) && view.Query.Sort != SortKind.Relevance) Texts();
        };
        search.KeyDown += (_, e) => {
            if (e.Key == Key.Escape) { search.Text = ""; EndSearch(); e.Handled = true; }
            else if (e.Key is Key.Enter or Key.Down) { grid.Focus(); e.Handled = true; }
        };
        search.LostFocus += (_, _) => { if (string.IsNullOrEmpty(search.Text) && !searchScopeMenuOpen && !searchScopeButton.IsPointerOver) EndSearch(); };

        // ----- the bottom row -----
        bottom.ColumnDefinitions = new ColumnDefinitions("*,Auto,*");
        bottom.Margin = new Thickness(5, 1, 5, 3);
        bottom.SizeChanged += (_, e) => Notices.Margin = new Thickness(12, 12, 12, e.NewSize.Height + 16);
        for (int i = 0; i < 3; i++) {
            var filter = (CoverFilter)i;
            filters[i] = new Button { Classes = { "flat" } };
            filters[i].Click += (_, _) => view.SetQuery(view.Query with { Filter = filter }, grid.TopTileIfScrolled);
            left.Children.Add(filters[i]);
        }
        rangeButton.Click += (_, _) => OpenRange();
        left.Children.Add(rangeButton);
        left.Children.Add(count);
        // Only [Tags] stays in the middle of the bottom row; Everything, Covered and Uncovered move to the top of the [Tags] list.
        var places = new[] { Place.Everything, Place.Covered, Place.Uncovered };
        for (int i = 0; i < 3; i++) {
            var place = places[i];
            collections[i] = new Button { Classes = { "flat" } };
            collections[i].Click += (_, _) => Go(place);
        }
        jobs.Click += (_, _) => OpenJobs();
        queue.Click += (_, _) => QueueWindow.Show(catalog, this, true);
        workTick.Tick += (_, _) => JobsChanged();
        select.Click += (_, _) => { grid.PickMode = !grid.PickMode; Texts(); };
        sort.Click += (_, _) => OpenSort();
        size.Click += (_, _) => OpenSizes();
        tagsButton.Click += (_, _) => OpenTags();
        middle.Children.Add(tagsButton);
        if (destination == null) {
            playlistButton.Click += (_, _) => OpenPlaylist();
            middle.Children.Add(playlistButton);
        }
        foreach (var button in new[] { jobs, queue, select, sort, size }) right.Children.Add(button);
        foreach (var button in (Button[])[.. filters, rangeButton, .. collections, tagsButton, jobs, queue, select, sort, size]) button.Classes.Add("edge");
        Avalonia.Controls.Grid.SetColumn(middle, 1);
        Avalonia.Controls.Grid.SetColumn(right, 2);
        bottom.Children.Add(left);
        bottom.Children.Add(middle);
        bottom.Children.Add(right);

        // ----- the middle: tree | folders area + tiles -----
        center.RowDefinitions = new RowDefinitions("Auto,*,Auto");
        Avalonia.Controls.Grid.SetRow(grid, 1);
        Avalonia.Controls.Grid.SetRow(message, 1);
        center.Children.Add(grid);
        center.Children.Add(pane);
        // (The words let the mouse through to the tiles' room under them: a right click on them is one on empty space.)
        messageTitle.IsHitTestVisible = messageBody.IsHitTestVisible = false;
        message.Children.Add(firstAlbum);
        message.Children.Add(messageTitle);
        message.Children.Add(messageBody);
        message.Children.Add(messageButton);
        message.Children.Add(firstNews);
        firstNews.Click += (_, _) => NewsWindow.Open(this);
        messageButton.Click += (_, _) => messageAction?.Invoke();
        center.Children.Add(message);
        body.ColumnDefinitions = new ColumnDefinitions { treeColumn, splitColumn, new ColumnDefinition(1, GridUnitType.Star) };
        tree = new FolderTree(aiBox);
        tree[!BackgroundProperty] = tree.GetResourceObservable("Panel").ToBinding();
        Avalonia.Controls.Grid.SetColumn(splitter, 1);
        Avalonia.Controls.Grid.SetColumn(center, 2);
        body.Children.Add(tree);
        body.Children.Add(splitter);
        body.Children.Add(center);

        var whole = new DockPanel();
        var line = new Border { Height = 1 };
        line[!Border.BackgroundProperty] = line.GetResourceObservable("Line").ToBinding();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(line, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        whole.Children.Add(top);
        whole.Children.Add(line);
        whole.Children.Add(bottom);
        whole.Children.Add(body);
        Body = whole;
        if (destination != null) PreparePlaylistPicker(whole, destination, pickFolders);
        OldAppScreens.Follow(catalog);

        // ----- what happens -----
        treeOpen = AppState.Settings.UiFlag("treeOpen", fallback: true);
        ApplyTree();
        splitter.DragCompleted += (_, _) => AppState.Remember("treeWidth", ((int)Math.Clamp(treeColumn.Width.Value, 160, 400)).ToString(CultureInfo.InvariantCulture));
        body.SizeChanged += (_, e) => {
            if (e.WidthChanged && treeOpen) ApplyTree();
        };
        tree.Chosen += GoFromTree;
        tree.MenuAsked += TreeMenu;
        SetUpTogether();
        pane.Opened += OpenPaneFolder;
        pane.GatherAsked += GatherFoundFolders;
        pane.MenuAsked += PaneMenu;
        pane.Resized += () => { PlacePane(); ShowMessage(); };
        grid.Opened += OpenTile;
        grid.SelectionChanged += Texts;
        grid.MenuAsked += TileMenu;
        grid.Used += catalog.NoteInput;
        grid.TipFor = TipOf;
        view.Changed += ViewChanged;
        view.PlaceChanged += PlaceChanged;
        // (a page comes back with the shuffle it was left with; the page of files looked at follows when they are cleared,
        // and its line in the tree comes and goes with its setting.)
        view.ShuffleOf = place => catalog.Watched.ResumeOf(place)?.Seed;
        catalog.Watched.Cleared += RecentCleared;
        catalog.JobsChanged += JobsChanged;
        catalog.FileWorkChanged += JobsChanged;
        catalog.ComputerChanged += ComputerChanged;
        catalog.OldAppChanged += ShowOldOffer;
        // (The folder on screen added to the app or taken out of it: [＋ View together] comes or goes at once,, 7.)
        catalog.ModelChanged += address.KeptChanged;
        AppState.Follow(this, ShowOldOffer);
        ShowOldOffer();
        center.SizeChanged += (_, _) => { PlacePane(); ShowMessage(); };
        bottom.SizeChanged += (_, e) => { if (e.WidthChanged) FitRows(); };
        top.SizeChanged += (_, e) => { if (e.WidthChanged) FitRows(); };
        AppState.Follow(this, PlacePane);
        AppState.Follow(this, () => { if (!gone) view.SettingsChanged(); });
        // "12 new files are not shown", beside the count: a click opens the setting that says so.
        count.PointerPressed += (_, e) => {
            if (view.HiddenMade <= 0 || choosing || !e.GetCurrentPoint(count).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            OptionsWindow.Open(this, "save", AppSettings.MadeShown.Key);
        };
        ScalingChanged += (_, _) => FitRows();
        AddHandler(PointerPressedEvent, MouseButtons, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => down.Remove(e.PhysicalKey), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => grid.InUse(), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) => { down.Clear(); grid.HideName(); grid.Rest(); };
        SetupFileWork();
        SetupSimilar();
        SetupRangeTips();
        Closed += (_, _) => {
            // A closed window lives on until memory is cleaned, and the language or a setting changing would still
            // reach it: from here on it does nothing (what it measured would no longer be what is on screen).
            gone = true;
            // One-shot timers still waiting would hold the closed window (and its page) until they ran.
            foreach (var timer in soon.ToArray()) timer.Dispose();
            soon.Clear();
            TeardownFileWork();
            TeardownSimilar();
            view.Close();
            catalog.JobsChanged -= JobsChanged;
            catalog.FileWorkChanged -= JobsChanged;
            workTick.Stop();
            catalog.ComputerChanged -= ComputerChanged;
            catalog.OldAppChanged -= ShowOldOffer;
            catalog.ModelChanged -= address.KeptChanged;
            catalog.Watched.Cleared -= RecentCleared;
            FolderWindows.Closed(this);
        };
        var sorting = ReadSort();
        view.SetQuery(view.Query with { Sort = sorting.Sort, Descending = sorting.Descending, Scope = ReadSearchScope() });
        // (The folder of the last run, and the drive it was on then: its letter may be another disk's now.)
        bool again = AppState.Settings.Ui("lastPlace") == start.ToStored();
        bool known = long.TryParse(AppState.Settings.Ui("lastPlaceVolume"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long lastVolume);
        ResumeAt(start);
        view.Go(start, volumeId: !again || !known ? 0 : lastVolume == 0 ? -1 : lastVolume);
        JobsChanged();
        // The words follow the language from here on (everything they are put on exists by now).
        Tx.Follow(this, _ => { if (gone) return; Title = view.Place.Title; ShowMessage(); Texts(); });
    }

    // The line above the bottom row that offers to bring things over from the old app: only where its records are, and only
    // until it was pressed or closed. (There, and not on top: the tiles don't move under the mouse when it comes.)
    Border? oldOffer;
    internal Border? OldOfferForChecks => oldOffer;

    void ShowOldOffer() {
        if (gone) return;
        bool offers = OldAppScreens.Offers(catalog);
        if (oldOffer == null && !offers) return;
        if (oldOffer == null) {
            var words = new TextBlock { FontSize = 14, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Text(OldAppTexts.Offer, keepWords: true);
            var bring = new Button { Classes = { "plain", "chosen" }, VerticalAlignment = VerticalAlignment.Center }.Label(OldAppTexts.Bring);
            bring.Click += (_, _) => OldAppScreens.Begin(catalog);
            var off = Icons.Button(Icons.Close, OldAppTexts.OfferOff, OldAppScreens.OfferOff);
            off.Content = Icons.Draw(Icons.Close, 11);
            off.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(off, Dock.Right);
            var row = new WrapPanel { ItemSpacing = 14, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { words, bring } };
            oldOffer = new Border { Padding = new Thickness(12, 7, 8, 7), BorderThickness = new Thickness(0, 1, 0, 0), Child = new DockPanel { Children = { off, row } } };
            oldOffer[!Border.BackgroundProperty] = oldOffer.GetResourceObservable("Panel").ToBinding();
            oldOffer[!Border.BorderBrushProperty] = oldOffer.GetResourceObservable("Line").ToBinding();
            DockPanel.SetDock(oldOffer, Dock.Bottom);
            if (Body is DockPanel whole) whole.Children.Insert(whole.Children.IndexOf(body), oldOffer);
        }
        oldOffer.IsVisible = offers;
    }

    // ----- going places -----

    public void Go(Place place) {
        tree.LetKeysGo(open: false);
        GoFromTree(place);
        treeLast = false;
        FocusPhotos();
    }

    // (Where there are only folders the photos have no room of their own: the folders' area takes the keyboard.)
    void FocusPhotos() { if (!grid.Focus()) pane.Focus(); }

    // (Chosen in the tree, the keyboard stays where it is: there when it came by Tab, else with the photos.)
    void GoFromTree(Place place) {
        if (place.Kind == PlaceKind.Folder && place.Path.Length == 0) return;
        wentCount++;
        ResumeAt(place);
        view.Go(place, grid.TopTile);
    }

    // ----- picking up where a page was left -----

    // The file looked at last on the page being gone to: chosen and scrolled to once it is among the tiles (its shuffle comes back
    // through FolderView.ShuffleOf). Not by Back and Forward, which go back to where the page was scrolled.
    string? resumeFile;
    Place? resumePlace;
    long resumeUntil;

    void ResumeAt(Place place) {
        resumeFile = null;
        if (catalog.Watched.ResumeOf(place) is not { File.Length: > 0 } left) return;
        resumeFile = left.File;
        resumePlace = place;
        resumeUntil = Environment.TickCount64 + 8000;
    }

    void TryResume() {
        if (playlistTarget != null || resumeFile == null) return;
        if (gone || Environment.TickCount64 > resumeUntil || !view.Place.Equals(resumePlace)) { resumeFile = null; return; }
        var tiles = grid.Tiles;
        for (int i = 0; i < tiles.Count; i++) {
            if (!PathText.Same(tiles[i].Path, resumeFile)) continue;
            resumeFile = null;
            grid.Reveal(i);
            return;
        }
    }

    // [최근 본 것 지우기], or fewer kept: the page of them is made again from what is left.
    void RecentCleared() {
        if (!gone && view.Place.Kind == PlaceKind.Recent) view.Refresh(byPerson: false);
    }

    /// <summary>The page on screen and its shuffle, for a large view opened from here to note what it shows.</summary>
    internal (Place Place, int? Seed) PageNow => (view.Place, view.Query.ShuffleSeed);

    // Counts every time the window goes somewhere: an answer that was asked for before the last time is too late.
    int wentCount;

    bool GoBack() { wentCount++; return view.Back(grid.TopTile); }
    bool GoForward() { wentCount++; return view.Forward(grid.TopTile); }
    void GoUp() { if (view.Above is { } above) Go(above); }

    // What was typed in the address bar: a collection's name, or a path. A path to a file opens its folder.
    // One that is not there is said, and the window stays where it is (the old app's GoToTyped).
    void GoToTyped(string typed, bool byPerson) {
        // (The words of a page of chosen folders, as they were: the page stays.)
        if (view.Place.Kind == PlaceKind.Together && string.Equals(typed.Trim(), view.Place.AddressText, StringComparison.OrdinalIgnoreCase)) return;
        var place = Place.FromTyped(typed);
        void NotThere() => Warn(FolderTexts.NoSuchPlace.Now, FolderTexts.NoSuchPlaceBody.Format(typed.Trim()));
        if (place == null) { if (byPerson && typed.Trim().Length > 0) NotThere(); return; }
        if (!place.IsFolder) { Go(place); return; }
        // Whether it is a file or a folder is asked on its drive, which may take a moment (a sleeping drive). If the
        // person has gone somewhere else by the time the answer comes (another path typed, a click), it is dropped.
        int asked = ++wentCount;
        catalog.Ask(place.Path, kind => {
            if (gone || asked != wentCount) return;
            if (kind == AlbumPlayer.Windows.FolderReader.PathKind.File && PathText.Parent(place.Path) is { } parent) Go(Place.Folder(parent));
            // (A folder whose list is remembered shows it also while its drive is away.)
            else if (byPerson && kind == AlbumPlayer.Windows.FolderReader.PathKind.Missing && catalog.Listings.Find(place.Path) == null) NotThere();
            else Go(place);
        });
    }

    /// <summary>Opens what File Explorer or a second start handed over: a folder, or the folder of a file.</summary>
    public void OpenFromOutside(string path) => GoToTyped(path, byPerson: false);

    Place? placeBefore;

    void PlaceChanged() {
        using var doing = LagWatch.Doing("folder window: new place");
        // The tiles of the page before may stay on screen for a moment: what was chosen among them is let go now, so that no
        // key means them on the page that is coming.
        if (!view.Place.Equals(placeBefore)) { placeBefore = view.Place; grid.ClearSelection(); arrivals.Clear(); }
        Title = view.Place.Title;
        address.Show(view.Place);
        tree.Show(view.Place);
        if (playlistTarget == null) {
            AppState.Remember("lastPlace", view.Place.ToStored());
            AppState.Remember("lastPlaceVolume", Math.Max(0, view.History.Current?.VolumeId ?? 0).ToString(CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrEmpty(search.Text) && view.Query.Search.Length == 0) { search.Text = ""; EndSearch(); }
        else if (view.Query.Search.Length > 0 && search.Text != view.Query.Search) {
            searchButton.IsVisible = false;
            searchScopeButton.IsVisible = true;
            search.IsVisible = true;
            search.Text = view.Query.Search;
            Layouts.Renew(searchScopeButton);
            Layouts.Renew(search);
        }
        if (OnSimilar) SimilarArrived();
        Texts();
    }

    // ----- the page -----

    bool showingSubtitles;
    ViewQuery? displayedQuery;
    static readonly LocalText PartialMatches = new("검색 결과 일부만 확인했습니다.", "Only some results were checked.");
    static readonly LocalText NarrowSearch = new("검색어를 더 입력해 범위를 좁혀 보세요.", "Type more to narrow your search.");
    static readonly LocalText MissingSubtitleMatch = new("검색어와 자막 조건에 모두 맞는 영상이 없습니다.", "No videos match both the search and subtitle filter.");
    int displayedVisit;
    string? beforeSubtitleFilter;
    void ViewChanged(bool fromTop, string? topTile) {
        using var doing = LagWatch.Doing("folder window: new tiles");
        if (view.TopAsked) grid.InUse();
        var updated = view.Result.Query;
        bool filterChanged = displayedVisit == view.Visits && displayedQuery is { } last && last.Scope == updated.Scope && last.Search == updated.Search &&
            (last.Filter != updated.Filter || last.Formats != updated.Formats || last.SubtitlesOnly != updated.SubtitlesOnly);
        displayedVisit = view.Visits;
        displayedQuery = updated;
        if (filterChanged) topTile ??= grid.TopTileIfScrolled;
        grid.SetTiles(view.Result.Tiles, fromTop, topTile, shuffle: view.Result.Query.ShuffleSeed != null, place: view.Visits,
            byDate: view.Result.Query is { Sort: SortKind.Modified, ShuffleSeed: null },
            keepSelection: filterChanged || showingSubtitles || view.Result.Query.NeedsSubtitles);
        showingSubtitles = view.Result.Query.NeedsSubtitles;
        FolderListing? listing = view.Place.IsFolder ? catalog.Listings.Find(view.Place.Path) : null;
        bool noFiles = view.Result.InSource == 0 || (view.FoundFolders.Count > 0 && view.Result.Tiles.Count == 0);
        pane.Show(view.Subfolders, noFiles: noFiles, view.Place.ToStored(), listing, view.FoundFolders);
        ShowMessage();
        Texts();
        PlacePane();
        MaybeHint();
        TellHiddenArrivals();
        ShowRangeNote();
        TryReveal();
        TryResume();
        if (tagList?.IsOpen == true) FillTags();
    }

    void ShowMessage() {
        if (gone) return;
        var state = view.State;
        (LocalText? title, LocalText? body, LocalText? button, Action? action) = state switch {
            PageState.Loading when view.WholePcSearching => (FolderTexts.WholePcSearching, null, null, null),
            PageState.Loading => (FolderTexts.Loading, null, null, null),
            PageState.Empty when view.Place.Kind == PlaceKind.CoverBin => (CoverTexts.BinIsEmpty, CoverTexts.BinNote, null, null),
            PageState.Empty when view.Place.Kind == PlaceKind.Recent => (
                PlaceTexts.RecentEmpty,
                AppState.Settings.Get(AppSettings.RecentOn) ? PlaceTexts.RecentEmptyNote : PlaceTexts.RecentOffNote,
                AppState.Settings.Get(AppSettings.RecentOn) ? null : FolderTexts.TurnOnRecent,
                AppState.Settings.Get(AppSettings.RecentOn) ? null : (Action)(() => { AppState.Change(AppSettings.RecentOn, "1"); view.Refresh(byPerson: false); })),
            PageState.Empty when OnSimilar && SimilarEmpty() is { Title: { } st } empty => (
                st,
                empty.Body,
                Similar.Busy ? null : FolderTexts.ChooseSimilarFolders,
                Similar.Busy ? null : (Action)OpenSimilarList),
            PageState.Empty => (view.Place.Gathers ? FolderTexts.EmptyCollection : FolderTexts.Empty, null, null, null),
            PageState.NothingFound when view.WholePcTruncated => (
                PartialMatches, NarrowSearch, null, null),
            PageState.NothingFound when view.Query.SubtitlesOnly && view.Query.Search.Trim().Length > 0 => (
                view.CheckingTracks ? FolderTexts.CheckingTracks : MissingSubtitleMatch,
                null, FolderTexts.ClearSubtitleFilter, (Action)ToggleSubtitles),
            PageState.NothingFound when view.Query.SubtitlesOnly => (
                view.CheckingTracks ? FolderTexts.CheckingTracks : FolderTexts.NoSubtitles,
                null, FolderTexts.ClearSubtitleFilter, (Action)ToggleSubtitles),
            // Nothing is left by [Cover O] or [Cover X] alone: nothing was searched for.
            PageState.NothingFound when view.Query.Search.Trim().Length == 0 => (
                view.Query.Filter == CoverFilter.Uncovered ? FolderTexts.AllCovered : FolderTexts.NoneCovered,
                view.Place.Kind == PlaceKind.Uncovered ? null : FolderTexts.PressAll,
                view.Place.Kind == PlaceKind.Uncovered ? null : FolderTexts.ShowAllItems,
                view.Place.Kind == PlaceKind.Uncovered ? null : (Action)(() => view.SetQuery(view.Query with { Filter = CoverFilter.All }))),
            PageState.NothingFound => (
                FolderTexts.NothingFound,
                view.WholePcFallback ? FolderTexts.WholePcFallbackNote : null,
                FolderTexts.ClearSearch,
                (Action)(() => { search.Text = ""; view.SetQuery(view.Query with { Search = "" }); })),
            PageState.OnlyOtherFormats => (FolderTexts.OtherFormats, null, FolderTexts.ShowAllFormats, (Action)(() => view.SetQuery(view.Query with { Formats = null }))),
            PageState.Missing => (FolderTexts.Missing, FolderTexts.MissingBody, FolderTexts.RefreshNow, (Action)(() => view.Refresh())),
            PageState.NoAccess => (FolderTexts.NoAccess, null, null, null),
            PageState.DriveGone => (FolderTexts.DriveGone, FolderTexts.DriveGoneBody, FolderTexts.RefreshNow, (Action)(() => view.Refresh())),
            PageState.Locked => (FolderTexts.DriveLocked, FolderTexts.DriveLockedBody, FolderTexts.OpenBitLockerUnlock,
                (Action)(() => { string p = view.Place.Path; _ = Task.Run(() => AlbumPlayer.Windows.BitLocker.OpenUnlockWindow(p)); })),
            PageState.Problem => (FolderTexts.Problem, FolderTexts.ProblemBody, FolderTexts.RefreshNow, (Action)(() => view.Refresh())),
            PageState.NoFoldersAdded when view.Place.Kind == PlaceKind.Uncovered => (FolderTexts.NoFoldersUncovered, null, FolderTexts.ChooseFolderToAdd, (Action)ChooseFolderToAdd),
            PageState.NoFoldersAdded => (FolderTexts.NoFoldersAdded, FolderTexts.NoFoldersAddedBody, FolderTexts.ChooseFolderToAdd, (Action)ChooseFolderToAdd),
            _ => ((LocalText?)null, (LocalText?)null, (LocalText?)null, (Action?)null),
        };
        // A folder with only folders in it says nothing: its folders fill the area. Folded they would leave an empty page that
        // looks frozen: that is said, with a button that shows them (the old app's FoldersFoldedAway).
        bool folded = view.Result.Tiles.Count == 0 && view.Subfolders.Count > 0 && pane.IsFolded && (state is PageState.Empty or PageState.NothingFound or PageState.Drives);
        // (The same when a search found folders and nothing else.)
        bool silent = !folded && (title == null || (state == PageState.Empty || state == PageState.NothingFound && view.Query.Search.Trim().Length > 0) && view.Subfolders.Count > 0);
        bool first = !silent && !folded && title == FolderTexts.NoFoldersAdded;
        firstAlbum.IsVisible = first && center.Bounds.Height >= 310 && center.Bounds.Width >= 330;
        firstNews.IsVisible = first && center.Bounds.Height >= 220;
        firstNews.Content = GuideTexts.NewsSee.Now;
        messageButton.Classes.Set("chosen", first);
        message.IsVisible = !silent;
        if (silent) return;
        if (folded) {
            bool drives = state == PageState.Drives;
            messageTitle.Text = TextRules.KeepWords(drives ? PlaceTexts.ThisPc.Now : title == FolderTexts.NothingFound ? title!.Format(view.Query.Search.Trim()) : title!.Now);
            messageBody.Text = TextRules.KeepWords((drives ? FolderTexts.DrivesFolded : FolderTexts.FoldersFolded).Format(view.Subfolders.Count));
            messageButton.Content = (drives ? FolderTexts.ShowDrives : FolderTexts.ShowFolders).Format(view.Subfolders.Count);
            messageBody.IsVisible = messageButton.IsVisible = true;
            messageAction = pane.Unfold;
            return;
        }
        messageTitle.Text = TextRules.KeepWords(title == FolderTexts.NothingFound ? title!.Format(view.Query.Search.Trim()) : title!.Now);
        messageBody.Text = TextRules.KeepWords(first ? body!.Now + "\n" +
            L.P("등록 없이 보려면 Ctrl+O를 누르거나 왼쪽에서 폴더를 고르세요.", "To browse without adding, select a folder on the left or press Ctrl+O.") : body?.Now);
        messageBody.IsVisible = body != null;
        messageButton.Content = button?.Now;
        messageButton.IsVisible = button != null;
        messageAction = action;
    }

    // Where the folders area sits and how tall it is: above or below the tiles, half the room at most, all of it
    // when the folders are all there is.
    void PlacePane() {
        if (gone) return;
        bool below = AppState.Settings.Get(AppSettings.FoldersBelow);
        Avalonia.Controls.Grid.SetRow(pane, below ? 2 : 0);
        double room = center.Bounds.Height, width = center.Bounds.Width;
        if (room <= 0) return;
        pane.Height = pane.IsVisible ? Math.Min(room, pane.WantedHeight(width, room)) : 0;
        grid.IsVisible = !pane.FillsArea;
    }

    string TipOf(Tile tile) {
        if (tile.Similar != null) return SimilarTip(tile);
        string tags = tile.Tags.Count > 0 ? "\n#" + string.Join(" #", tile.Tags) : "";
        if (!view.Place.Gathers && !view.IsCrossFolderSearch) return tile.Name + tags;
        // On a page that gathers folders the tip also says where the file is, from its added folder down.
        var model = catalog.Model;
        string folder = catalog.FolderOf(tile);
        // In one page with everything under a folder: where inside that folder (the old app's way).
        if (!view.IsCrossFolderSearch && view.Place.Kind == PlaceKind.Scope) {
            string top = PathText.TrimEnd(view.Place.Path);
            string inside = PathText.Same(folder, top) ? FolderTexts.InTopFolder.Now : PathText.IsUnder(folder, top) ? folder[top.Length..].TrimStart('\\') : folder;
            return tile.Name + "\n" + inside + tags;
        }
        var shelf = model.ShelfFor(folder);
        string? root = shelf == null ? null : model.PathOf(shelf);
        string where = root != null && folder.Length >= root.Length
            ? PathText.NameOf(root) + folder[PathText.TrimEnd(root).Length..].Replace("\\", " › ")
            : folder;
        return tile.Name + "\n" + where + tags;
    }

    // The large view opens on the tile, with everything on the page to go through with K and L (each original once,
    // in the order on screen). It is a window of its own; this one stays usable behind it.
    void OpenTile(Tile tile) {
        if (playlistTarget != null) { AcceptPlaylistSelection(tile); return; }
        if (OnSimilar && SimilarOpen(tile)) return;
        if (tile.ItemId != 0 && catalog.Model.Item(tile.ItemId) is { RecycledUtc: not 0 }) { OpenRestored(tile); return; }
        if (tile.ItemId != 0 && catalog.Model.Item(tile.ItemId) is { MissingSinceUtc: not 0, Signature: not null }) { OpenMoved(tile); return; }
        OpenLargeAt(tile);
    }

    // A cover whose original was not found on a drive that has no lasting file numbers: it is looked for by what is in it
    // first (the old app's OriginalLocator.Resolve). Not longer than a moment; the large view says it when there is nothing.
    async void OpenMoved(Tile tile) {
        try {
            await Task.WhenAny(catalog.LookForMoved([tile.ItemId]), Task.Delay(4000));
            if (gone) return;
            if (catalog.Model.Item(tile.ItemId) is { RecycledUtc: 0 } item && catalog.Model.PathOf(item) is { } full && !PathText.Same(full, AlbumPlayer.Windows.Volumes.RealPath(tile.Path)))
                Opener(catalog, [new AlbumPlayer.Media.Mpv.ViewerItem(full, PathText.NameOf(full), tile.File.Kind, tile.File.Size) { Seen = FileFacts.Of(tile.File), StartMs = tile.Cover?.SceneMs, CoverId = tile.Cover?.Id ?? 0 }], 0, this);
            else OpenLargeAt(tile);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // A cover whose original went to the Recycle Bin. It may have been restored since: looked at now (the old app's
    // OriginalLocator.Resolve), and then it opens. Otherwise the large view says that it can't be found.
    async void OpenRestored(Tile tile) {
        try {
            await catalog.LookForRestored([tile.ItemId]);
            if (catalog.Model.Item(tile.ItemId) is { GaveWay: true }) await Task.WhenAny(catalog.LookForMoved([tile.ItemId]), Task.Delay(4000));
            if (gone) return;
            if (catalog.Model.Item(tile.ItemId) is { RecycledUtc: 0 } item && catalog.Model.PathOf(item) is { } full) {
                tile = new Tile {
                    Folder = PathText.Parent(full) ?? full, File = tile.File with { Name = PathText.NameOf(full) }, Cover = tile.Cover, CoverNumber = tile.CoverNumber,
                    CoverCount = tile.CoverCount, ItemId = tile.ItemId, Family = tile.Family, CaseExact = tile.CaseExact, Tags = tile.Tags,
                };
                Opener(catalog, [new AlbumPlayer.Media.Mpv.ViewerItem(tile.Path, tile.Name, tile.File.Kind, tile.File.Size) { Seen = FileFacts.Of(tile.File), StartMs = tile.Cover?.SceneMs, CoverId = tile.Cover?.Id ?? 0 }], 0, this);
            } else OpenLargeAt(tile);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // File Explorer on the folder of the tile's original, with the original chosen. One that is not at its place is looked for
    // first, like when it is opened (the old app's ShowInExplorer).
    async void ShowInExplorer(Tile tile) {
        try {
            string path = tile.Path;
            if (await catalog.KindOf(path) != AlbumPlayer.Windows.FolderReader.PathKind.File) {
                if (tile.ItemId != 0) {
                    await catalog.LookForRestored([tile.ItemId]);
                    await Task.WhenAny(catalog.LookForMoved([tile.ItemId]), Task.Delay(4000));
                }
                string? found = tile.ItemId != 0 && catalog.Model.Item(tile.ItemId) is { RecycledUtc: 0 } item ? catalog.Model.PathOf(item) : null;
                if (found == null || await catalog.KindOf(found) != AlbumPlayer.Windows.FolderReader.PathKind.File) { Warn(FolderTexts.OriginalGone.Now, PathText.NameOf(path)); return; }
                path = found;
            }
            await AlbumPlayer.Windows.Feedback.ShowFile(path);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    void OpenLargeAt(Tile tile) {
        var items = new List<AlbumPlayer.Media.Mpv.ViewerItem>(view.Result.Tiles.Count);
        // (In a folder where Windows tells names apart by case, "A.jpg" and "a.jpg" are two files.)
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenExact = new HashSet<string>(StringComparer.Ordinal);
        int index = 0;
        foreach (var other in grid.InOrder) {
            if (!(other.CaseExact ? seenExact : seen).Add(other.Path)) continue;
            bool opened = other.CaseExact || tile.CaseExact ? string.Equals(other.Path, tile.Path, StringComparison.Ordinal) : PathText.Same(other.Path, tile.Path);
            if (opened) index = items.Count;
            // A video opened from one of its covers starts at that cover's scene, with that cover marked.
            items.Add(new AlbumPlayer.Media.Mpv.ViewerItem(other.Path, other.Name, other.File.Kind, other.File.Size) {
                Seen = FileFacts.Of(opened ? tile.File : other.File),
                StartMs = opened ? tile.Cover?.SceneMs : null, CoverId = opened ? tile.Cover?.Id ?? 0 : 0,
            });
        }
        if (items.Count == 0) items.Add(new AlbumPlayer.Media.Mpv.ViewerItem(tile.Path, tile.Name, tile.File.Kind, tile.File.Size) { Seen = FileFacts.Of(tile.File) });
        Opener(catalog, items, index, this);
    }

    /// <summary>What opens the large view (the checks that run without a window put their own in).</summary>
    public static Action<Catalog, IReadOnlyList<AlbumPlayer.Media.Mpv.ViewerItem>, int, Window?> Opener { get; set; } =
        (catalog, items, index, from) => AlbumPlayer.App.Viewer.ViewerWindows.Open(catalog, items, index, from);

    // A folder that is not added to GanJik: once per folder, a corner card offers to add it.
    void MaybeHint() {
        var place = view.Place;
        if (!place.IsFolder || view.IsKept || view.State != PageState.Tiles || PathText.IsRoot(place.Path)) return;
        if (string.Equals(hintedFor, place.Path, StringComparison.OrdinalIgnoreCase)) return;
        hintedFor = place.Path;
        catalog.AskHint(place.Path, seenBefore => {
            if (seenBefore || !view.Place.Equals(place) || view.IsKept) return;
            Notices.Show(new Notice(FolderTexts.AddHint.Now) { Actions = [new NoticeAction(FolderTexts.AddToGanJik.Now, () => AddToGanJik(place.Path))] });
        });
    }

    public void AddToGanJik(string path) => Add(path, open: false);

    void Add(string path, bool open) {
        catalog.AddFolder(path).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            bool added = task.IsCompletedSuccessfully && task.Result != null;
            if (added) Notices.Show(new Notice(FolderTexts.Added.Format(PathText.NameOf(path)), FolderTexts.AddedBody.Now, NoticeKind.Done) { Seconds = 4 });
            else Notices.Show(new Notice(FolderTexts.CouldNotAdd.Now, FolderTexts.CouldNotAddBody.Now, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Failed(FolderTexts.CouldNotAdd) });
            if (added && !gone) tree.UnfoldAdded(task.Result!);
            if (open && !gone) Go(Place.Folder(path));
        }), TaskScheduler.Default);
    }

    void RemoveFromGanJik(ShelfFolderRecord folder, string name) {
        catalog.RemoveFolder(folder.Id).ContinueWith(_ => Dispatcher.UIThread.Post(() => {
            Notices.Show(new Notice(FolderTexts.Removed.Format(name), FolderTexts.RemovedBody.Now) { Seconds = 4 });
            // A folder taken out of GanJik is not kept among the similar photos' folders either.
            if (!gone) Similar.SaveSettings();
        }), TaskScheduler.Default);
    }

    // The folder chosen is added, and opens once it is.
    void ChooseFolderToAdd() => FolderPickerWindow.Choose(this, view.Place.HasPath ? view.Place.Path : null, path => Add(path, open: true));

    void ChooseFolderToOpen() => FolderPickerWindow.Choose(this, view.Place.HasPath ? view.Place.Path : null, path => Go(Place.Folder(path)));

    // ----- the folder tree -----

    void ToggleTree() {
        treeOpen = !treeOpen;
        if (!treeOpen && tree.Keys) LeaveTree();
        AppState.Remember("treeOpen", treeOpen ? "1" : "0");
        ApplyTree();
    }

    /// <summary>The box for writing to the makers: the tree is opened if it is not, and the cursor goes in.</summary>
    public void ShowAiBox() {
        if (!treeOpen) ToggleTree();
        Activate();
        Dispatcher.UIThread.Post(() => { tree.ShowAfter(); aiBox.FocusBox(); }, DispatcherPriority.Background);
    }

    void ApplyTree() {
        bool shown = treeOpen && !tree.IsVisible;
        tree.IsVisible = splitter.IsVisible = treeOpen;
        if (shown) Layouts.Renew(tree);
        // The tree keeps the width the person gave it, but in a narrow window never more than about a third: the
        // photos keep most of the room.
        double wanted = AppState.Settings.UiNumber("treeWidth", 220, 160, 400);
        double room = body.Bounds.Width > 0 ? body.Bounds.Width : Width / UiScale.Current;
        double width = Math.Max(120, Math.Min(wanted, room * 0.36));
        treeColumn.MinWidth = treeOpen ? 110 : 0;
        treeColumn.Width = treeOpen ? new GridLength(width, GridUnitType.Pixel) : new GridLength(0);
        splitColumn.Width = new GridLength(treeOpen ? 4 : 0);
        treeButton.Classes.Set("on", treeOpen);
    }

    void TreeMenu(TreeRow row, Control at) {
        if (playlistTarget != null) {
            if (row.Place is { } target) MenuFrame.Show(at, [new MenuEntry(FolderTexts.Open.Now, () => Go(target))]);
            return;
        }
        if (row.Set is { } set) { SetMenu(set, at); return; }
        var entries = new List<MenuEntry>();
        if (row.Place != null) {
            var place = row.Place;
            entries.Add(new MenuEntry(FolderTexts.Open.Now, () => Go(place)));
            entries.Add(new MenuEntry(FolderTexts.OpenInNewWindow.Now, () => FolderWindows.Open(place, this)));
        }
        if (row is { Place: null, DriveHeading: true, Path: { } drive }) {
            entries.Add(new MenuEntry(FolderTexts.Open.Now, () => Go(Place.Folder(PathText.TrimEnd(drive)))));
            entries.Add(new MenuEntry(FolderTexts.OpenInNewWindow.Now, () => FolderWindows.Open(Place.Folder(PathText.TrimEnd(drive)), this)));
        }
        // Drive and folder order is changed by dragging rows directly rather than via context menu items.
        if (row.Path != null && !row.Away) {
            string path = row.Path;
            var model = catalog.Model;
            var shelf = row.Shelf ?? (model.Volumes.TryStore(path, out var stored) ? model.ShelfAt(stored) : null);
            bool kept = model.IsKept(path);
            entries.Add(MenuEntry.Divider);
            if (kept) entries.Add(new MenuEntry(FolderTexts.ScopeHere.Now, () => Go(Place.Scope(path))));
            AddTogetherEntries(entries, path);
            if (shelf == null) entries.Add(new MenuEntry(FolderTexts.AddToGanJik.Now, () => AddToGanJik(path)));
            else {
                entries.Add(new MenuEntry(shelf.OffUncovered ? FolderTexts.OnUncovered.Now : FolderTexts.OffUncovered.Now, () => catalog.ChangeFolder(shelf.Id, offUncovered: !shelf.OffUncovered)));
                entries.Add(new MenuEntry(FolderTexts.HideFolder.Now, () => catalog.ChangeFolder(shelf.Id, hidden: !shelf.Hidden)) { Marked = shelf.Hidden });
                entries.Add(new MenuEntry(FolderTexts.RemoveFromGanJik.Now, () => RemoveFromGanJik(shelf, PathText.NameOf(path))));
            }
            entries.Add(new MenuEntry(SimilarTexts.FindHere.Now, () => FindSimilar(path)));
            entries.Add(AiEntry([path], true));
            entries.Add(PrepareAiEntry([path], true));
            entries.Add(new MenuEntry(CoverTexts.AutoMenu.Now, () => _ = AutoCoverFolder(path)) { About = CoverTexts.AutoAbout.Now, Advanced = true });
            entries.AddRange(PlaylistEntries(new([], [path])));
            entries.AddRange(FolderFileEntries(path, chosenInPane: false));
            entries.AddRange(BinEntries(path));
            entries.AddRange(EjectEntries(path));
            entries.AddRange(DriveLockEntries(path));
        } else if (row.Shelf != null) {
            // An added folder whose drive is away can still be taken out.
            var shelf = row.Shelf;
            entries.Add(new MenuEntry(FolderTexts.RemoveFromGanJik.Now, () => RemoveFromGanJik(shelf, row.Label)));
        }
        // File Explorer's own menu for the folder joins when it is ready, as in the folders area (a computer of the network has none).
        (Func<Task<IReadOnlyList<MenuEntry>>>? more, Action closed) = row is { Path: { } folder, Away: false } && !(folder.StartsWith(@"\\", StringComparison.Ordinal) && folder.IndexOf('\\', 2) < 0)
            ? ExplorerLines([folder], null, folders: true) : (null, () => { });
        if (entries.Count > 0) MenuFrame.Show(at, entries, more, closed);
    }

    // ----- a drive's Windows Recycle Bin -----

    // [Empty this drive's Recycle Bin], on a drive that has one: how many items and how big comes behind once the menu is up (a sleeping
    // drive is not waited for; late, the line stays without numbers), and it is greyed when the bin is empty.
    List<MenuEntry> BinEntries(string path) {
        if (!PathText.IsRoot(path) || AlbumPlayer.Windows.RecycleBin.RootOf(path) is not { } root || !AlbumPlayer.Windows.RecycleBin.HasBin(root)) return [];
        return [MenuEntry.Divider, new MenuEntry(WorkTexts.EmptyBin.Now, () => EmptyBin(root)) {
            About = WorkTexts.EmptyBinAbout.Now,
            Later = () => Task.Run<(string, bool)?>(() => AlbumPlayer.Windows.RecycleBin.Query(root) is not { } now ? null
                : now.Items == 0 ? (WorkTexts.EmptyBinNone.Now, false) : (WorkTexts.EmptyBinCount.Format(now.Items, FileTexts.Bytes(now.Bytes)), true)),
        }];
    }

    // Windows asks the person in its own box over this window, and empties that one drive's bin behind (the screen and a video go on).
    void EmptyBin(string root) {
        nint owner = TryGetPlatformHandle()?.Handle ?? 0;
        string drive = root[..2];
        AlbumPlayer.Windows.RecycleBin.Empty(owner, root).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            if (!task.IsCompletedSuccessfully) {
                if (task.Exception != null) ErrorLog.Quiet(task.Exception);
                if (!gone) Notices.Show(new Notice(WorkTexts.BinNotEmptied.Now, null, NoticeKind.Warning) { Seconds = 6 });
                return;
            }
            var emptied = task.Result;
            if (emptied.Done || emptied.Before is { } before && emptied.After is { } after && after.Items < before.Items) catalog.BinEmptied(root);
            if (gone || emptied.Declined) return;
            if (emptied.Done)
                Notices.Show(new Notice(emptied.Before is { } was ? WorkTexts.BinEmptied.Format(drive, was.Items, FileTexts.Bytes(was.Bytes)) : WorkTexts.BinEmptiedPlain.Format(drive),
                    WorkTexts.BinEmptiedBody.Now, NoticeKind.Done) { Seconds = 6 });
            else if (emptied.After is { Items: > 0 } left && emptied.Result == 0)
                Notices.Show(new Notice(WorkTexts.BinPartly.Format(drive, left.Items), null, NoticeKind.Warning) { Seconds = 6 });
            else Notices.Show(new Notice(WorkTexts.BinNotEmptied.Now, AlbumPlayer.Windows.RecycleBin.Why(emptied.Result), NoticeKind.Warning) { Seconds = 6 });
        }), TaskScheduler.Default);
    }

    // ----- taking drives out -----

    Flyout? ejectFlyout;
    readonly Button ejectButton;

    void OpenEjectList(Control at) {
        ejectFlyout = new Flyout { Content = new EjectList(catalog), Placement = PlacementMode.BottomEdgeAlignedLeft };
        ejectFlyout.ShowAt(at);
    }

    internal EjectList? EjectListForChecks => ejectFlyout is { IsOpen: true, Content: EjectList list } ? list : null;
    internal Button EjectButtonForChecks => ejectButton;

    // The lines of a drive's menu: taking it out (only where Windows says it can be), and the whole list.
    List<MenuEntry> EjectEntries(string path) {
        var entries = new List<MenuEntry>();
        if (!PathText.IsRoot(path) || path.Length < 2 || path[1] != ':') return entries;
        if (catalog.DeviceOf(path[..1]) is not { } device) return entries;
        entries.Add(MenuEntry.Divider);
        string label = device.Letters.Count > 1 ? DriveTexts.EjectTogether.Format(string.Join(", ", device.Letters.Select(l => l + ":"))) : DriveTexts.Eject.Now;
        entries.Add(new MenuEntry(label, () => EjectDrive(device)) { Enabled = catalog.EjectOf(device.Id) is not { Phase: EjectPhase.Working } });
        entries.Add(new MenuEntry(DriveTexts.EjectListMenu.Now, () => OpenEjectList(ejectButton.IsVisible ? ejectButton : treeButton)));
        return entries;
    }

    // Drive-level BitLocker guide link: never asks for a password; opens the guide chapter.
    List<MenuEntry> DriveLockEntries(string path) {
        if (!PathText.IsRoot(path) || path.Length < 2 || path[1] != ':') return [];
        return [new MenuEntry(DriveTexts.LockDriveGuide.Now, () => OptionsWindow.Open(this, "bitlocker")) { About = DriveTexts.LockDriveGuideAbout.Now }];
    }

    void EjectDrive(DriveDevice device) {
        catalog.Eject(device).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            if (!task.IsCompletedSuccessfully) return;
            var state = task.Result;
            // (While the list is open its line says it.)
            if (EjectListForChecks != null || state.Phase == EjectPhase.Working) return;
            if (gone) return;
            if (state.Phase == EjectPhase.Done) {
                Notices.Show(new Notice(DriveTexts.EjectedNamed.Format(state.Name), null, NoticeKind.Done) { Seconds = 6 });
            } else {
                var actions = state.Answer is EjectAnswer.InUse or EjectAnswer.Refused
                    ? (IReadOnlyList<NoticeAction>)[new NoticeAction(DriveTexts.FindBlockers.Now, () => EjectBlockedWindow.Open(this, catalog, device))]
                    : [];
                Notices.Show(new Notice(DriveTexts.NotEjected.Now + " · " + state.Name, state.Why, NoticeKind.Warning) { Seconds = 8, Actions = actions });
            }
            catalog.ForgetEnded();
        }), TaskScheduler.Default);
    }

    void OpenPaneFolder(string path) {
        if (pane.FoundOf(path) is { Offline: true } hit) {
            Notices.Show(new Notice(FolderTexts.OfflineFolderTitle.Format(hit.DriveName), FolderTexts.OfflineFolderBody.Now) { Seconds = 5 });
            return;
        }
        Go(Place.Folder(path));
    }

    // [View all found together] in the folder search header: opens the connected found folders in Together (with
    // subfolders) so all matching folders' files show on one page and can be saved to the tree.
    void GatherFoundFolders(IReadOnlyList<FoundFolder> found) {
        var connected = FolderSearch.OutermostConnected(found);
        var offline = found.Where(f => f.Offline).ToList();
        if (connected.Count == 0) {
            Notices.Show(new Notice(FolderTexts.GatherAllOffline.Now, FolderTexts.GatherAllOfflineBody.Now) { Seconds = 5 });
            return;
        }
        var place = Place.Of(connected, deep: true);
        if (place == null) return;
        Go(place);
        if (offline.Count > 0) {
            string drives = string.Join(", ", offline.Select(f => f.DriveName).Distinct(StringComparer.OrdinalIgnoreCase));
            Notices.Show(new Notice(FolderTexts.GatherSkippedOffline.Format(offline.Count), FolderTexts.GatherSkippedOfflineBody.Format(drives)) { Seconds = 6 });
        }
    }

    void PaneMenu(string? path, Control at) {
        if (playlistTarget != null) {
            if (path != null) MenuFrame.Show(at, [new MenuEntry(FolderTexts.Open.Now, () => Go(Place.Folder(path))),
                .. PlaylistEntries(pane.Chosen.Contains(path) ? PlaylistSelection() : new Viewer.PlaylistBatch([], [path], recursive?.IsChecked == true))]);
            return;
        }
        var entries = new List<MenuEntry>();
        if (path != null) {
            if (pane.FoundOf(path) is { Offline: true } offlineHit) {
                entries.Add(new MenuEntry(offlineHit.DriveName + " · " + FolderTexts.OfflineFolder.Now) { Enabled = false });
                MenuFrame.Show(at, entries);
                return;
            }
            entries.Add(new MenuEntry(FolderTexts.Open.Now, () => Go(Place.Folder(path))));
            entries.Add(new MenuEntry(FolderTexts.OpenInNewWindow.Now, () => FolderWindows.Open(Place.Folder(path), this)));
            entries.AddRange(PlaylistEntries(PlaylistSelection()));
            entries.Add(MenuEntry.Divider);
            var model = catalog.Model;
            if (model.IsKept(path)) entries.Add(new MenuEntry(FolderTexts.ScopeHere.Now, () => Go(Place.Scope(path))));
            if (model.Volumes.TryStore(path, out var stored) && model.ShelfAt(stored) is { } shelf)
                entries.Add(new MenuEntry(FolderTexts.RemoveFromGanJik.Now, () => RemoveFromGanJik(shelf, PathText.NameOf(path))));
            else entries.Add(new MenuEntry(FolderTexts.AddToGanJik.Now, () => AddToGanJik(path)));
            entries.Add(new MenuEntry(SimilarTexts.FindHere.Now, () => FindSimilar(path)));
            entries.Add(new MenuEntry(CoverTexts.AutoMenu.Now, () => _ = AutoCoverFolder(path)) { About = CoverTexts.AutoAbout.Now, Advanced = true });
            entries.AddRange(FolderFileEntries(path, chosenInPane: true));
            entries.AddRange(EjectEntries(path));
            entries.AddRange(DriveLockEntries(path));
        } else entries.AddRange(PageEntries());
        // File Explorer's own menu for the folder (or for the empty space of the folder on screen) joins when it is ready.
        var chosenFolders = path == null ? [] : pane.Chosen.Contains(path, StringComparer.OrdinalIgnoreCase) ? pane.Chosen : (IReadOnlyList<string>)[path];
        if (path != null) {
            entries.Add(AiEntry(chosenFolders, true));
            entries.Add(PrepareAiEntry(chosenFolders, true));
        }
        var (more, closed) = path != null ? ExplorerLines(chosenFolders, null, folders: true) : FolderOnScreen is { } here ? ExplorerLines([], here) : (null, () => { });
        MenuFrame.Show(at, entries, more, closed);
    }

    // ----- right-click on the tiles -----

    /// <summary>Lines that take time to get ready (File Explorer's own menu) are added by step 5 through this.</summary>
    public static Func<IReadOnlyList<Tile>, Task<IReadOnlyList<MenuEntry>>>? MoreForTiles { get; set; }

    void TileMenu(Tile? tile, Point at) {
        var entries = new List<MenuEntry>();
        Func<Task<IReadOnlyList<MenuEntry>>>? more = null;
        Action? closed = null;
        MenuEntry? footer = null;
        lastMenuPoint = grid.TranslatePoint(at, this) ?? at;
        if (playlistTarget != null) {
            var batch = PlaylistSelection(tile);
            if (!batch.Empty) MenuFrame.Show(grid, PlaylistEntries(batch).ToList());
            return;
        }
        if (tile != null && view.Place.Kind == PlaceKind.CoverBin) {
            // In the cover bin a cover can only come back or go for good.
            var ids = grid.Selected.Where(t => t.Cover != null).Select(t => t.Cover!.Id).ToList();
            if (ids.Count == 0 && tile.Cover != null) ids.Add(tile.Cover.Id);
            entries.Add(new MenuEntry(ids.Count > 1 ? CoverTexts.BinRestoreMany.Format(ids.Count) : CoverTexts.BinRestore.Now, () => {
                catalog.RestoreCovers(ids);
                Notices.Show(new Notice(CoverTexts.BinRestored.Now, null, NoticeKind.Done));
            }));
            entries.Add(new MenuEntry(CoverTexts.BinDelete.Now, () => catalog.PurgeCovers(ids)));
            entries.Add(MenuEntry.Divider);
            entries.Add(new MenuEntry(CoverTexts.BinEmpty.Now, EmptyBin));
        } else if (tile != null) {
            if (OnSimilar) entries.AddRange(SimilarEntries(tile));
            entries.AddRange(HideEntries(tile, grid.Selected));
            entries.Add(new MenuEntry(FolderTexts.Open.Now, () => OpenTile(tile)));
            entries.Add(new MenuEntry(FolderTexts.Details.Now, () => DetailsWindow.Open(this, catalog, tile)));
            // ([내 컴퓨터에서 재 보기] with a video chosen here. Only on a video.)
            if (tile.IsVideo) { string video = tile.Path; entries.Add(new MenuEntry(FolderTexts.MeasureLag.Now, () => OptionsWindow.MeasureWith(this, video)) { About = FolderTexts.MeasureLagAbout.Now, Advanced = true }); }
            entries.Add(new MenuEntry(WorkTexts.ShowInExplorer.Now, () => ShowInExplorer(tile)));
            if (view.Place.Gathers || view.IsCrossFolderSearch) entries.Add(new MenuEntry(FolderTexts.OpenItsFolder.Now, () => Go(Place.Folder(catalog.FolderOf(tile)))));
            var chosen = grid.Selected;
            entries.AddRange(CoverEntries(tile, chosen));
            var files = FileEntries(tile, chosen);
            var open = entries.First(e => e.Label == FolderTexts.Open.Now);
            entries.Remove(open);
            entries.Insert(0, open);
            if (files.FirstOrDefault(e => e.Label?.EndsWith("\tDelete") == true) is { } recycle) {
                files.Remove(recycle);
                entries.Insert(1, recycle);
            }
            entries.InsertRange(1, PlaylistEntries(PlaylistSelection(tile)));
            entries.AddRange(files);
            if (MoreForTiles is { } ask) more = () => ask(chosen);
            else (more, closed) = ExplorerLines(OriginalsOf(TargetsOf(tile)), null);
            footer = new MenuEntry(FolderTexts.RangeLine.Now) { Enabled = false };
        } else {
            entries.AddRange(PageEntries());
            if (FolderOnScreen is { } here && MoreForTiles == null) (more, closed) = ExplorerLines([], here);
        }
        MenuFrame.Show(grid, entries, more, closed, footer);
    }

    /// <summary>The lines a right click on the first tile of the page would show now (the page's own lines when it
    /// has no tile), made from what is in memory and with "Loading…" where File Explorer's part comes: for the
    /// menu that is opened ahead of the first right click. Nothing is asked of File Explorer.</summary>
    internal IReadOnlyList<MenuEntry> LinesForAhead() {
        var entries = new List<MenuEntry>();
        var tile = grid.Tiles.Count > 0 && view.Place.Kind != PlaceKind.CoverBin ? grid.Tiles[0] : null;
        if (tile != null) {
            entries.AddRange(HideEntries(tile, [tile]));
            entries.Add(new MenuEntry(FolderTexts.Open.Now));
            entries.Add(new MenuEntry(FolderTexts.Details.Now));
            if (tile.IsVideo) entries.Add(new MenuEntry(FolderTexts.MeasureLag.Now) { Advanced = true });
            entries.Add(new MenuEntry(WorkTexts.ShowInExplorer.Now));
            if (view.Place.Gathers || view.IsCrossFolderSearch) entries.Add(new MenuEntry(FolderTexts.OpenItsFolder.Now));
            entries.AddRange(CoverEntries(tile, [tile]));
            var files = FileEntries(tile, [tile]);
            var open = entries.First(e => e.Label == FolderTexts.Open.Now);
            entries.Remove(open);
            entries.Insert(0, open);
            if (files.FirstOrDefault(e => e.Label?.EndsWith("\tDelete") == true) is { } recycle) {
                files.Remove(recycle);
                entries.Insert(1, recycle);
            }
            entries.AddRange(files);
        } else entries.AddRange(PageEntries());
        entries.Add(MenuEntry.Divider);
        entries.Add(new MenuEntry(FolderTexts.ExplorerMenuSubmenu.Now) { Under = [new MenuEntry(FolderTexts.MoreLoading.Now) { Enabled = false }] });
        return entries;
    }

    // ----- covers and tags, from a tile's menu -----

    void TellFromCover(Notice notice) { if (!gone) Notices.Show(notice); }

    void OpenCoverWindow(Tile tile, CoverRecord? existing, double? sceneMs = null, string outside = "") =>
        AlbumPlayer.App.Viewer.ViewerWindows.MakeCover(catalog, new Covers.CoverRequest {
            Path = tile.Path, File = tile.File, CaseExact = tile.CaseExact, Existing = existing, SceneMs = sceneMs, OutsideFile = outside,
        }, this, TellFromCover);

    // A picture made elsewhere is chosen in Windows' own file window, then cut in the large view like any other.
    async Task PickOutside(Tile tile) {
        try {
            var picked = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions {
                Title = CoverTexts.OutsidePick.Now, AllowMultiple = false,
                FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType(CoverTexts.OutsideKinds.Now) { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp"] }],
            });
            string? path = picked.Count > 0 ? Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(picked[0]) : null;
            if (!gone && !string.IsNullOrEmpty(path)) OpenCoverWindow(tile, null, null, path);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    void DeleteCovers(IReadOnlyList<long> coverIds) {
        var went = catalog.TrashCovers(coverIds);
        if (went.Count == 0) return;
        var leaving = went.ToHashSet();
        grid.ChooseNextAfter(t => t.Cover != null && leaving.Contains(t.Cover.Id));
        // Three seconds to take it back; after that it is still in the cover bin.
        Notices.Show(new Notice(went.Count == 1 ? CoverTexts.Deleted.Now : CoverTexts.DeletedMany.Format(went.Count)) {
            Actions = [new NoticeAction(CoverTexts.Undo.Now, () => catalog.RestoreCovers(went))], Seconds = 3,
        });
    }

    // Chosen videos: made at once, unasked (one more thumbnail even where there are some), as many as the setting says.
    Task AutoCoverVideos(IReadOnlyList<string> videos) {
        if (videos.Count > 0 && !gone) StartAutoCovers(videos, AppState.Settings.Get(AppSettings.AutoCoverCount), skipExisting: false, straight: true);
        return Task.CompletedTask;
    }

    async Task AutoCoverFolder(string folderPath) {
        try {
            if (string.IsNullOrEmpty(folderPath) || gone) return;
            var chosen = await Covers.AutoCoverWindow.AskForFolder(this, catalog, folderPath);
            if (chosen is not { } c) return;
            StartAutoCovers(c.Videos, c.CountPerVideo, c.SkipExisting, c.Straight);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // Hands them to the line; made at once ([Make now] in the folder's window, or chosen videos), it says so now and again when
    // all of them are done.
    void StartAutoCovers(IReadOnlyList<string> videos, int count, bool skipExisting, bool straight) {
        var run = catalog.QueueAutoCovers(videos, count, skipExisting, straight);
        if (run.Queued == 0 || gone) return;
        var openQueue = new NoticeAction(WorkTexts.OpenQueue.Now, () => QueueWindow.Show(catalog, this, true));
        long started = Notices.Show(new Notice(straight ? CoverTexts.AutoStartedNotice.Format(run.Queued) : CoverTexts.AutoQueuedNotice.Format(run.Queued), straight ? CoverTexts.AutoStartedBody.Now : null, NoticeKind.Busy) {
            Actions = [openQueue],
        });
        if (!straight) return;
        run.Ended.ContinueWith(task => {
            if (!task.IsCompletedSuccessfully) return;
            var (made, missed) = task.Result;
            Dispatcher.UIThread.Post(() => {
                if (gone) return;
                // The spinning "making" card would otherwise stay up next to the "made" one.
                Notices.Close(started);
                string said = missed == 0 ? CoverTexts.AutoDoneNotice.Format(made) : CoverTexts.AutoDoneMissed.Format(made, missed);
                Notices.Show(new Notice(said, null, made > 0 ? NoticeKind.Done : NoticeKind.Warning) {
                    Actions = missed > 0 ? [openQueue] : [],
                });
            });
        }, TaskScheduler.Default);
    }

    // Only the length: the moving part is made again behind, and the rest of the cover stays as it is.
    Task ChangeClips(Tile tile, IReadOnlyList<Tile> chosen) {
        var tiles = chosen.Any(t => t.Cover?.Id == tile.Cover?.Id) ? chosen : [tile];
        if (tile.Cover is not { } first) return Task.CompletedTask;
        return Covers.CoverMenu.ChangeClips(this, catalog, first, tiles.Select(t => t.Cover).Where(c => c != null).Select(c => c!).ToList(), notice => { if (!gone) Notices.Show(notice); }, () => gone);
    }

    void EmptyBin() => catalog.PurgeCovers(catalog.Model.TrashedCovers().Select(c => c.Id).ToList());

    // ----- adjustments copied and pasted (the first of its five) -----

    // The thumbnails a paste is for: every chosen one that has a thumbnail when the tile is among them, else the tile's.
    List<long> LookTargets(Tile? tile) =>
        (tile == null ? grid.Selected : TargetsOf(tile)).Where(t => t.Cover != null).Select(t => t.Cover!.Id).Distinct().ToList();

    // Shift+C keeps the adjustments of the tile the keyboard is on (or the one chosen tile); Shift+V puts them on the chosen ones.
    void LookKey(bool paste) {
        if (view.Place.Kind == PlaceKind.CoverBin) return;
        if (!paste) {
            var from = grid.Focused?.Cover != null ? grid.Focused : grid.Selected.Count == 1 ? grid.Selected[0] : null;
            if (from?.Cover is { } cover) Covers.CoverMenu.CopyLook(catalog, cover.Adjust, TellFromCover);
            return;
        }
        var targets = LookTargets(grid.Selected.Count > 0 ? null : grid.Focused);
        if (catalog.CopiedLook == null) { if (targets.Count > 0) Notices.Show(new Notice(CoverTexts.AboutPasteNothing.Now)); return; }
        _ = Covers.CoverMenu.PasteLook(catalog, targets, TellFromCover, () => gone, this, pasted: MarkPaste);
    }

    // What Ctrl+Z would put back of the files' work when the paste was over: Ctrl+Z takes the paste back first while nothing was
    // done with the files since.
    void MarkPaste() => pasteMark = catalog.Files?.LastUndo;

    // Ctrl+Z: the paste of adjustments made here, when it came after the last work with the files that can be taken back.
    object? pasteMark;
    bool UndoPasteFirst() {
        if (!catalog.CanUndoPaste(this)) return false;
        if (catalog.Files is { } engine && !ReferenceEquals(engine.LastUndo, pasteMark)) return false;
        _ = Covers.CoverMenu.UndoPaste(catalog, TellFromCover, () => gone, this);
        return true;
    }

    // As the thumbnail shows it: its scene, its frame, its turn and its adjustments (a picture made elsewhere says nothing
    // about the video).
    internal static Making.MovingStart MovingFrom(Tile tile) => MovingFrom(tile.Path, tile.Cover);

    /// <summary>The same for a thumbnail of the large view's column.</summary>
    internal static Making.MovingStart MovingFrom(string path, CoverRecord? of) => of is { IsOutside: false } cover
        ? new() { Path = path, PositionMs = cover.SceneMs ?? 0, Crop = cover.Crop, Turn = cover.Rotation, Adjust = cover.Adjust, Spots = cover.Spots }
        : new() { Path = path };

    /// <summary>The line that begins a moving picture is there for these: a video, a GIF, a WebP.</summary>
    internal static bool CanMove(MediaKind kind, string name) => kind is MediaKind.Video or MediaKind.Animation || name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);

    // Hiding a cover, deleting it and showing the hidden ones again are the first lines of the menu, with a line under them (the
    // old app's MakeTile). With several tiles chosen only hiding is up here (its MenuFor): what deletes is farther down.
    List<MenuEntry> HideEntries(Tile tile, IReadOnlyList<Tile> chosen) {
        var entries = new List<MenuEntry>();
        bool many = chosen.Count > 1 && chosen.Any(t => SameTile(t, tile));
        var covers = (many ? chosen : [tile]).Where(t => t.Cover != null).Select(t => t.Cover!.Id).Distinct().ToList();
        if (covers.Count > 0) {
            if (AppState.Settings.Get(AppSettings.ShowHideThumbnail)) {
                entries.Add(new MenuEntry(covers.Count > 1 ? CoverTexts.MenuHideMany.Format(covers.Count) : CoverTexts.MenuHide.Now, () => {
                    catalog.HideCovers(covers, true);
                    if (many) grid.ClearSelection();
                    Notices.Show(new Notice(CoverTexts.Hidden.Now, CoverTexts.HiddenBody.Now));
                }) { About = (covers.Count > 1 ? CoverTexts.AboutHideMany : CoverTexts.AboutHide).Now, Advanced = true });
            }
            if (!many) entries.Add(new MenuEntry(CoverTexts.MenuDelete.Now, () => DeleteCovers(covers)) { About = CoverTexts.AboutDelete.Now });
        }
        if (!many && tile.ItemId != 0 && catalog.Model.HiddenCoversOf(tile.ItemId) is > 0 and var hidden) {
            var ids = catalog.Model.AllCoversOf(tile.ItemId).Where(c => c.Hidden && c.TrashedUtc == 0).Select(c => c.Id).ToList();
            entries.Add(new MenuEntry(CoverTexts.MenuShowHidden.Format(hidden), () => catalog.HideCovers(ids, false)) { About = CoverTexts.AboutShowHidden.Now });
        }
        if (entries.Count > 0) entries.Add(MenuEntry.Divider);
        return entries;
    }

    static (string Path, ClipRange Part)[] MarkedRanges(IEnumerable<Tile> selected) =>
        selected.Where(t => t.Cover is { ClipMs: > 0 } c && (c.ClipFromMs ?? c.SceneMs) != null)
            .Select(t => {
                var c = t.Cover!;
                var from = (c.ClipFromMs ?? c.SceneMs)!.Value;
                return (t.Path, ClipRange.FromMs(from, from + c.ClipMs));
            }).ToArray();
    internal AiTaskChatWindow OpenTaskChat() {
        var selected = grid.Selected.ToArray();
        var window = new AiTaskChatWindow(catalog, selected.Select(t => t.Path).ToArray(), marks: MarkedRanges(selected));
        window.Show();
        return window;
    }
    MenuEntry AiEntry(IEnumerable<string> paths, bool folders, (string Path, ClipRange Part)[]? marks = null) {
        var roots = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new MenuEntry(AiConnectTexts.Work.Now, () => new AiWorkWindow(catalog, roots, folders, marks: marks).Show(this));
    }
    internal MenuEntry PrepareAiEntry(IEnumerable<string> paths, bool folders) {
        var roots = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return new MenuEntry(QueueWindow.AddLabel, () => QueueWindow.Prepare(catalog, roots, folders)) {
            Under = QueueWindow.WorkChoices(roots, folders, task => QueueWindow.Prepare(catalog, roots, folders, task)),
            About = L.P("목록에만 담습니다. 대기열에서 고른 파일을 확인한 뒤 작업을 시작할 수 있습니다.",
                "Saves a list only. Review your selection in the queue before starting."),
            Advanced = true,
        };
    }

    List<MenuEntry> CoverEntries(Tile tile, IReadOnlyList<Tile> chosen) {
        var entries = new List<MenuEntry> { MenuEntry.Divider };
        var model = catalog.Model;
        if (tile.Cover is { } cover) {
            entries.Add(new MenuEntry(CoverTexts.MenuChange.Now, () => OpenCoverWindow(tile, cover)) { About = CoverTexts.AboutChange.Now });
            entries.Add(new MenuEntry(CoverTexts.MenuOneMore.Now, () => OpenCoverWindow(tile, null, cover.SceneMs)) { About = CoverTexts.AboutOneMore.Now });
            if (catalog.CanChangeClip(cover)) entries.Add(new MenuEntry(CoverTexts.MenuClip.Now, () => _ = ChangeClips(tile, chosen)) { About = CoverTexts.AboutClip.Now });
            // (this thumbnail's adjustments kept, or the ones kept put on every chosen one.)
            entries.AddRange(Covers.CoverMenu.LookLines(catalog, cover, LookTargets(tile), TellFromCover, () => gone, from: this, copyKey: "\tShift+C", pasteKey: "\tShift+V", pasted: MarkPaste));
        } else entries.Add(new MenuEntry(CoverTexts.MenuMake.Now, () => OpenCoverWindow(tile, null)));
        entries.Add(AiEntry(TargetsOf(tile).Select(t => t.Path), false, MarkedRanges(TargetsOf(tile))));
        entries.Add(PrepareAiEntry(TargetsOf(tile).Select(t => t.Path), false));
        var autoVideos = VideosOf(TargetsOf(tile));
        if (autoVideos.Count > 0)
            entries.Add(new MenuEntry(CoverTexts.AutoMenu.Now, () => _ = AutoCoverVideos(autoVideos)) { About = CoverTexts.AutoAbout.Now, Advanced = true });
        if (tile.File.Kind == MediaKind.Photo && !string.IsNullOrEmpty(tile.Path)) {
            entries.Add(new MenuEntry(PhotoAiTexts.MenuUpscale.Now, () => new Viewer.PhotoAiEditWindow(catalog, tile.Path, Viewer.PhotoAiMode.Upscale, msg => {
                if (!gone) Notices.Show(new Notice(msg, null, NoticeKind.Done) { Seconds = 5 });
            }).Show(this)) { About = PhotoAiTexts.MenuUpscaleTip.Now, Advanced = true });
            entries.Add(new MenuEntry(PhotoAiTexts.MenuErase.Now, () => new Viewer.PhotoAiEditWindow(catalog, tile.Path, Viewer.PhotoAiMode.Erase, msg => {
                if (!gone) Notices.Show(new Notice(msg, null, NoticeKind.Done) { Seconds = 5 });
            }).Show(this)) { About = PhotoAiTexts.MenuEraseTip.Now, Advanced = true });
        }
        if (CanMove(tile.File.Kind, tile.Name))
            entries.Add(new MenuEntry(ViewerTexts.MovingOpen.Now, () => AlbumPlayer.App.Viewer.ViewerWindows.MakeMoving(catalog, MovingFrom(tile), this)));
        // (two or more videos chosen are joined into one new file.)
        if (VideosOf(chosen).Count > 1) entries.Add(new MenuEntry(EditTexts.Join.Now + "\tJ", () => _ = JoinChosen(chosen)) { About = EditTexts.JoinTip.Now });
        // A GIF or WebP: a smaller copy beside it, under a size you pick.
        if (tile.Name.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) || tile.Name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
            entries.Add(new MenuEntry(MovingTexts.ShrinkMenu.Now, () => Making.ShrinkWindow.Open(this, catalog, tile.Path)));
        entries.Add(new MenuEntry(CoverTexts.MenuOutside.Now, () => _ = PickOutside(tile)) { About = CoverTexts.AboutOutside.Now });
        if (tile.Cover is { } shown) {
            if (tile.CoverCount > 1) entries.Add(Covers.CoverMenu.Order(catalog, shown, tile.CoverNumber, tile.CoverCount));
        }
        // (For one tile it is among the first lines: HideEntries.)
        var covers = chosen.Where(t => t.Cover != null).Select(t => t.Cover!.Id).Distinct().ToList();
        if (covers.Count > 0 && chosen.Count > 1) entries.Add(new MenuEntry(covers.Count == 1 ? CoverTexts.MenuDelete.Now : CoverTexts.MenuDeleteMany.Format(covers.Count), () => DeleteCovers(covers)) { About = (covers.Count == 1 ? CoverTexts.AboutDelete : CoverTexts.AboutDeleteMany).Now });
        entries.Add(MenuEntry.Divider);
        var tagged = chosen.Count > 0 ? chosen : [tile];
        entries.Add(new MenuEntry(CoverTexts.MenuTags.Now, () => TagWindow.Open(this, catalog, tagged)));
        // On a tag's own page the tag can be taken off right here.
        foreach (string tag in view.Place.Tags) {
            string name = tag;
            if (tagged.Any(t => t.Tags.Contains(name, StringComparer.OrdinalIgnoreCase))) entries.Add(new MenuEntry(CoverTexts.TagOff.Format(name), () => catalog.SetTag(tagged, name, false)));
        }
        return entries;
    }

    // ----- the tags list of the bottom row -----

    Flyout? tagList;
    StackPanel? tagRows;
    Place? beforeTags;

    // One click opens the tags to choose from. Choosing one shows everything that carries it, whatever folder it is
    // in; the list stays open, so another click adds a tag (anything that carries either) or takes one away again.
    void OpenTags() {
        tagRows = new StackPanel { MinWidth = 220, MaxWidth = 340 };
        tagList = new Flyout { Content = new ScrollViewer { Content = tagRows, MaxHeight = 460 }, Placement = PlacementMode.TopEdgeAlignedRight };
        FillTags();
        tagList.ShowAt(tagsButton);
        Dispatcher.UIThread.Post(() => FirstTipWindow.TryShow(this, tagsButton, FirstTipTexts.AlbumTags, FirstTipWindow.Side.Right), DispatcherPriority.Background);
    }

    void FillTags() {
        if (tagRows == null) return;
        tagRows.Children.Clear();
        // Everything, With thumbnail, and No thumbnail collections sit at the top row of the [Tags] list.
        var topRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(6, 4, 6, 4) };
        var topPlaces = new (Place Place, LocalText Name)[] {
            (Place.Everything, PlaceTexts.Everything), (Place.Covered, PlaceTexts.Covered), (Place.Uncovered, PlaceTexts.Uncovered),
        };
        foreach (var (place, name) in topPlaces) {
            var target = place;
            var btn = new Button { Classes = { "flat" }, Content = name.Now, Padding = new Thickness(8, 4), FontSize = 12.5 };
            btn.Classes.Set("on", view.Place.Kind == target.Kind);
            btn.Click += (_, _) => { tagList?.Hide(); Go(target); };
            topRow.Children.Add(btn);
        }
        tagRows.Children.Add(topRow);
        tagRows.Children.Add(Divider());
        var all = catalog.Model.Tags.All;
        var on = view.Place.Tags;
        tagRows.Children.Add(new TextBlock { Text = CoverTexts.TagsTip.Now, FontSize = 12.5, Classes = { "subtle" }, Margin = new Thickness(9, 4, 8, 4) });
        if (all.Count == 0) {
            tagRows.Children.Add(new TextBlock { Text = TextRules.KeepWords(CoverTexts.TagNone.Now + "\n" + CoverTexts.TagNoneBody.Now), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(9, 4, 8, 8), LineHeight = 19, FontSize = 12.5 });
            tagRows.Children.Add(Divider());
            tagRows.Children.Add(FacesRow());
            return;
        }
        if (on.Count > 1) tagRows.Children.Add(Icons.Row(CoverTexts.TagClearAll.Now, () => LeaveTags(), withMarkColumn: true));
        foreach (var (name, count) in all) {
            string tag = name;
            bool marked = on.Contains(tag, StringComparer.OrdinalIgnoreCase);
            tagRows.Children.Add(Icons.Row(tag, () => ToggleTag(tag), marked, count.ToString("N0", L.Culture)));
        }
        tagRows.Children.Add(Divider());
        tagRows.Children.Add(Icons.Row(CoverTexts.TagManage.Now, () => { tagList?.Hide(); TagWindow.Manage(this, catalog); }, withMarkColumn: false));
        tagRows.Children.Add(FacesRow());
        tagRows.Children.Add(Icons.Row(PlaceTexts.Similar.Now, () => { tagList?.Hide(); Go(Place.Similar); }, withMarkColumn: false));
    }

    Control FacesRow() => Icons.Row(FaceTexts.Menu.Now, () => { tagList?.Hide(); AlbumPlayer.App.Faces.FaceWindow.Open(catalog, this); }, withMarkColumn: false);

    void ToggleTag(string tag) {
        var now = view.Place.Tags.ToList();
        int at = now.FindIndex(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) now.RemoveAt(at); else now.Add(tag);
        if (now.Count == 0) { LeaveTags(); return; }
        if (view.Place.Kind != PlaceKind.Tagged) { beforeTags = view.Place; Go(Place.Tagged(now)); return; }
        // Changing which tags are shown is the same place: it adds no step to [Back] (the old app's ToggleShownTag).
        wentCount++;
        view.GoInstead(Place.Tagged(now));
    }

    // Back to where the window was before the first tag was chosen (the old app's ClearShownTags): by a step back, where that is
    // where the tags were opened from.
    void LeaveTags() {
        if (view.Place.Kind == PlaceKind.Tagged) {
            var before = beforeTags;
            beforeTags = null;
            if (view.History.Behind is [{ Kind: not PlaceKind.Tagged }, ..]) GoBack();
            else if (before != null) Go(before);
            else if (!GoBack()) Go(Place.Covered);
        }
        if (tagList?.IsOpen == true) FillTags();
    }

    // The menu of the page itself (empty space), as File Explorer's: how it is shown, the order, reading it again (the old app's
    // ShowBackgroundMenu), and then what the rows' buttons do, within reach of the mouse.
    List<MenuEntry> PageEntries() {
        string shape = AppState.Settings.Get(AppSettings.TileShape);
        bool wide = AppState.Settings.Get(AppSettings.WideTiles), below = AppState.Settings.Get(AppSettings.FoldersBelow);
        var entries = new List<MenuEntry> {
            new(SlideTexts.Title.Now + "\tCtrl+P", OpenPlaylist),
            new(FolderTexts.View.Now) { Under = [
                new(FolderTexts.WithSubtitles.Now, ToggleSubtitles) { Marked = view.Query.SubtitlesOnly, Enabled = !OnSimilar },
                MenuEntry.Divider,
                .. SizeNames.Select(s => new MenuEntry(s.Name.Now + "  " + s.Size + " px", () => grid.TileSize = s.Size) { Marked = grid.TileSize == s.Size }),
                MenuEntry.Divider,
                new(AppSettings.TileShape.Title.Now) { Under = [
                    .. AppSettings.TileShape.Choices.Select(c => new MenuEntry(c.Label.Now, () => AppState.Change(AppSettings.TileShape, c.Value)) { Marked = shape == c.Value }),
                    MenuEntry.Divider,
                    new(AppSettings.WideTiles.Title.Now, () => AppState.Change(AppSettings.WideTiles, wide ? "0" : "1")) { Marked = wide },
                ] },
                MenuEntry.Divider,
                new(FolderTexts.FoldersLine.Now) { Under = [
                    .. FolderPane.ViewEntries(),
                    MenuEntry.Divider,
                    new(FolderTexts.FoldersAbove.Now, () => AppState.Change(AppSettings.FoldersBelow, "0")) { Marked = !below },
                    new(FolderTexts.FoldersUnder.Now, () => AppState.Change(AppSettings.FoldersBelow, "1")) { Marked = below },
                ] },
            ] },
            new(SortTitle()) { Under = SortEntries() },
            new(StripKey(FolderTexts.Refresh.Now) + "\tF5", () => view.Refresh()),
            new(GuideTexts.Write.Now, ShowAiBox),
            new(ReportTexts.Menu.Now + "	B", ReportProblem),
            MenuEntry.Divider,
            new(FolderTexts.SelectAll.Now, grid.SelectAll) { Enabled = grid.Tiles.Count > 0 },
            new(FolderTexts.Select.Now, () => { grid.PickMode = !grid.PickMode; Texts(); }) { Marked = grid.PickMode },
            new(StripKey(FolderTexts.NewWindowTip.Now), () => FolderWindows.Open(view.Place, this)),
        };
        int binned = catalog.Model.TrashedCovers().Count;
        if (view.Place.Kind == PlaceKind.CoverBin) entries.Add(new MenuEntry(CoverTexts.BinEmpty.Now, EmptyBin) { Enabled = binned > 0 });
        else if (binned > 0) entries.Add(new MenuEntry(CoverTexts.BinOpen.Format(binned), () => Go(Place.CoverBin)));
        if (view.Place.IsFolder && !PathText.IsRoot(view.Place.Path)) {
            string path = view.Place.Path;
            var model = catalog.Model;
            entries.Add(MenuEntry.Divider);
            if (model.Volumes.TryStore(path, out var stored) && model.ShelfAt(stored) is { } shelf)
                entries.Add(new MenuEntry(FolderTexts.RemoveFromGanJik.Now, () => RemoveFromGanJik(shelf, PathText.NameOf(path))));
            else if (!model.IsKept(path)) entries.Add(new MenuEntry(FolderTexts.AddToGanJik.Now, () => AddToGanJik(path)));
            if (model.IsKept(path)) entries.Add(new MenuEntry(FolderTexts.ScopeHere.Now, () => Go(Place.Scope(path))));
        }
        if (FolderOnScreen is { } folderPath) {
            entries.Add(AiEntry([folderPath], true));
            entries.Add(PrepareAiEntry([folderPath], true));
        }
        AddTogetherPageEntries(entries);
        entries.AddRange(PageFileEntries());
        return entries;
    }

    static string StripKey(string label) {
        int cut = label.IndexOf(" (", StringComparison.Ordinal);
        return cut > 0 ? label[..cut] : label;
    }

    // ----- telling that the right button chooses many (the old app's MarqueeTip, ShowRangeHint and NoteDragWithoutDrop) -----

    readonly Border rangeNote = new() {
        CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 4, 4, 4), BorderThickness = new Thickness(1), Margin = new Thickness(12, 12, 24, 12), ZIndex = 4,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false,
    };
    // For this run of the program.
    static bool rangeNoteClosed, rangeTipSaid;
    static long rangeTipDrag = long.MinValue / 2;

    static int RangesDrawn => AppState.Settings.UiNumber("marqueeUses", 0, 0, 1000);

    void SetupRangeTips() {
        rangeNote[!Border.BackgroundProperty] = rangeNote.GetResourceObservable("CardBack").ToBinding();
        rangeNote[!Border.BorderBrushProperty] = rangeNote.GetResourceObservable("Line").ToBinding();
        var words = new TextBlock { FontSize = 11.5, Classes = { "subtle" }, VerticalAlignment = VerticalAlignment.Center }.Text(FolderTexts.RangeCorner);
        var close = new Button { Classes = { "flat" }, Content = "✕", FontSize = 11, Width = 24, MinWidth = 0, MinHeight = 22, Padding = new Thickness(0), Margin = new Thickness(4, 0, 0, 0), Opacity = 0.7 };
        Tx.Follow(close, b => Avalonia.Automation.AutomationProperties.SetName(b, AlbumPlayer.Core.Texts.Close.Now));
        close.Click += (_, _) => {
            rangeNoteClosed = true;
            if (RangesDrawn < 3) AppState.Remember("marqueeUses", "3");
            foreach (var window in FolderWindows.Open_) window.ShowRangeNote();
        };
        rangeNote.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { words, close } };
        Avalonia.Controls.Grid.SetRow(rangeNote, 1);
        center.Children.Add(rangeNote);
        grid.RangeDrawn += () => {
            if (RangesDrawn < 1000) AppState.Remember("marqueeUses", (RangesDrawn + 1).ToString(CultureInfo.InvariantCulture));
            foreach (var window in FolderWindows.Open_) window.ShowRangeNote();
        };
        Notices.ShowingChanged += ShowRangeNote;
        // Choosing several one by one: once in a run.
        grid.SelectionChanged += () => {
            ShowRangeNote();
            if (grid.SelectedCount < 2 || grid.DrawingRange || rangeTipSaid || RangesDrawn >= 3 || !IsVisible) return;
            rangeTipSaid = true;
            RangeTip();
        };
    }

    void ShowRangeNote() {
        // (A notice comes up in the same corner.)
        bool shows = RangesDrawn < 3 && !rangeNoteClosed && grid.SelectedCount > 1 && grid.Tiles.Count > 1 && Notices.Showing == null;
        if (shows == rangeNote.IsVisible) return;
        rangeNote.IsVisible = shows;
        if (shows) Layouts.Renew(rangeNote);
    }

    readonly List<IDisposable> soon = new();

    /// <summary>Runs this once after a while, unless the window is closed first (closing stops what still waits).</summary>
    void Soon(Action action, TimeSpan after) {
        IDisposable? timer = null;
        timer = DispatcherTimer.RunOnce(() => {
            soon.Remove(timer!);
            if (!gone) action();
        }, after);
        soon.Add(timer);
    }

    void RangeTip() {
        if (!gone && RangesDrawn < 3) Notices.Show(new Notice(FolderTexts.RangeTip.Now, FolderTexts.RangeTipBody.Now));
    }

    // Tiles were dragged with the left button and let go over this window where nothing took them: a range was meant, probably.
    void DragTookNothing() {
        if (gone || RangesDrawn >= 3 || Environment.TickCount64 - rangeTipDrag < 60000) return;
        rangeTipDrag = Environment.TickCount64;
        Notices.Show(new Notice(FolderTexts.RangeInstead.Now, FolderTexts.RangeInsteadBody.Now));
    }

    // ----- search -----

    void BeginSearch() {
        searchButton.IsVisible = false;
        searchScopeButton.IsVisible = true;
        search.IsVisible = true;
        search.PlaceholderText = CoverTexts.SearchHintTags.Now;
        Layouts.Renew(searchScopeButton);
        Layouts.Renew(search);
        Dispatcher.UIThread.Post(() => {
            search.Focus();
            search.SelectAll();
            FirstTipWindow.TryShow(this, search, FirstTipTexts.AlbumSearch, FirstTipWindow.Side.Below);
        }, DispatcherPriority.Input);
        FitRows();
    }

    // The box folds back into its button only when it is empty: a search in force is never hidden.
    void EndSearch() {
        if (!string.IsNullOrEmpty(search.Text)) return;
        search.IsVisible = false;
        searchScopeButton.IsVisible = false;
        searchButton.IsVisible = true;
        FitRows();
    }

    void OpenSearchScope() {
        var now = view.Query.Scope;
        var entries = new List<MenuEntry> {
            new(FolderTexts.SearchScopeCurrent.Now, () => ChooseSearchScope(SearchScope.CurrentFolder)) {
                Marked = now == SearchScope.CurrentFolder, About = FolderTexts.SearchScopeCurrentAbout.Now,
            },
            new(FolderTexts.SearchScopeAddedMenu.Now, () => ChooseSearchScope(SearchScope.AddedAll)) {
                Marked = now == SearchScope.AddedAll, About = FolderTexts.SearchScopeAddedAbout.Now,
            },
            new(FolderTexts.SearchScopeWholePc.Now, () => ChooseSearchScope(SearchScope.WholePc)) {
                Marked = now == SearchScope.WholePc, About = FolderTexts.SearchScopeWholePcAbout.Now,
            },
        };
        searchScopeMenuOpen = true;
        MenuFrame.Show(searchScopeButton, entries, closed: () => {
            searchScopeMenuOpen = false;
            if (!gone && search.IsVisible) Dispatcher.UIThread.Post(() => search.Focus(), DispatcherPriority.Input);
        });
    }

    void ChooseSearchScope(SearchScope scope) {
        AppState.Remember("searchScope", scope.ToString());
        view.SetQuery(view.Query with { Scope = scope }, view.Place.IsFolder && scope == SearchScope.CurrentFolder ? grid.TopTileIfScrolled : null);
        Texts();
    }

    internal static SearchScope ReadSearchScope() =>
        Enum.TryParse(AppState.Settings.Ui("searchScope"), out SearchScope parsed) && Enum.IsDefined(parsed) ? parsed : SearchScope.CurrentFolder;

    /// <summary>Applies a search query suggested by the optional AI assistant.</summary>
    internal void ApplyAiSearch(string query) {
        query = (query ?? "").Trim();
        if (query.Length == 0) return;
        searchButton.IsVisible = false;
        searchScopeButton.IsVisible = true;
        search.IsVisible = true;
        search.PlaceholderText = CoverTexts.SearchHintTags.Now;
        search.Text = query;
        Layouts.Renew(searchScopeButton);
        FitRows();
        Activate();
    }

    // ----- formats -----

    void ToggleSubtitles() {
        bool enable = !view.Query.SubtitlesOnly;
        if (enable) beforeSubtitleFilter = grid.TopTileIfScrolled;
        view.SetQuery(view.Query with { SubtitlesOnly = enable }, grid.TopTileIfScrolled ?? beforeSubtitleFilter);
        if (!enable) beforeSubtitleFilter = null;
        Texts();
    }

    void OpenFormats() {
        var rows = new StackPanel { MinWidth = 190 };
        formatList = new Flyout { Content = new ScrollViewer { Content = rows, MaxHeight = 460 }, Placement = PlacementMode.BottomEdgeAlignedRight };
        void Fill() {
            rows.Children.Clear();
            var counts = view.Result.Formats;
            var chosen = view.Query.Formats;
            if (!OnSimilar) {
                rows.Children.Add(Icons.Row(FolderTexts.WithSubtitles.Now, () => { formatList.Hide(); ToggleSubtitles(); }, marked: view.Query.SubtitlesOnly));
                rows.Children.Add(Divider());
            }
            rows.Children.Add(Icons.Row(FolderTexts.AllFormats.Now, () => { view.SetQuery(view.Query with { Formats = null }); }, marked: chosen is not { Count: > 0 },
                note: view.Result.BeforeFormats.ToString("N0", L.Culture)));
            foreach (bool videos in new[] { false, true }) {
                var group = counts.Keys.Where(f => f.Length > 0 && FileKinds.FormatIsVideo(f) == videos).OrderBy(f => f, StringComparer.Ordinal).ToList();
                if (group.Count == 0) continue;
                // The heading chooses its whole group.
                var heading = Icons.Row((videos ? FolderTexts.Videos : FolderTexts.Photos).Now, () => view.SetQuery(view.Query with { Formats = group.ToHashSet() }),
                    marked: chosen != null && group.All(chosen.Contains) && chosen.Count == group.Count, note: group.Sum(f => counts[f]).ToString("N0", L.Culture));
                ((TextBlock)((DockPanel)heading.Content!).Children[^1]).FontWeight = FontWeight.SemiBold;
                rows.Children.Add(heading);
                foreach (string format in group)
                    rows.Children.Add(Icons.Row("  " + format, () => view.SetQuery(view.Query with { Formats = Picked(format) }), marked: chosen?.Contains(format) == true,
                        note: counts[format].ToString("N0", L.Culture)));
            }
        }
        // From "all formats" the first click shows only that one; after that a click adds or takes away; with
        // nothing left it is all formats again.
        IReadOnlySet<string>? Picked(string format) {
            var now = view.Query.Formats;
            if (now is not { Count: > 0 }) return new HashSet<string> { format };
            var next = new HashSet<string>(now);
            if (!next.Remove(format)) next.Add(format);
            return next.Count == 0 ? null : next;
        }
        void Again(bool _, string? __) => Fill();
        view.Changed += Again;
        formatList.Closed += (_, _) => view.Changed -= Again;
        Fill();
        formatList.ShowAt(formatButton);
    }

    // Files that came into the folder on screen and that [Format] hides: said once they are in its list, with a button that shows
    // them too (the old app's NoticeHiddenArrivals). They wait here until then.
    readonly HashSet<string> arrivals = new(StringComparer.OrdinalIgnoreCase);
    long arrivalsTold, arrivalsFrom;

    internal void NoteArrivals(AlbumPlayer.Files.Batch batch) {
        if (gone || !IsVisible || !view.Place.IsFolder || !view.Query.HasFormats) return;
        foreach (var file in batch.Files) {
            if (file.IsWholeFolder || file.Outcome is not (AlbumPlayer.Files.FileOutcome.Moved or AlbumPlayer.Files.FileOutcome.Copied or AlbumPlayer.Files.FileOutcome.CopiedOriginalKept)) continue;
            if (file.Arrived is not { } path || !PathText.Same(PathText.Parent(path), view.Place.Path)) continue;
            string name = PathText.NameOf(path);
            if (FileKinds.IsMedia(FileKinds.Of(name)) && !view.Query.Formats!.Contains(FileKinds.FormatOf(name))) arrivals.Add(path);
        }
        if (arrivals.Count == 0) return;
        // (A moment later: what became of the files is said first, and one card shows at a time.)
        arrivalsFrom = Environment.TickCount64 + 2100;
        Soon(TellHiddenArrivals, TimeSpan.FromMilliseconds(2150));
    }

    void TellHiddenArrivals() {
        if (gone || arrivals.Count == 0 || Environment.TickCount64 < arrivalsFrom || !view.Place.IsFolder || catalog.Listings.Find(view.Place.Path) is not { } listing) return;
        // Only those that the cover filter and the search would show. (One that is not in the list yet goes on waiting.)
        var here = listing.Files.Where(f => arrivals.Contains(PathText.Join(listing.Path, f.Name))).ToList();
        if (here.Count == 0) return;
        var only = new FolderListing { Path = listing.Path, Files = here, Folders = [], CaseSensitive = listing.CaseSensitive, ReadUtc = listing.ReadUtc };
        var found = new ViewSession(TileComposer.Compose([only], catalog.Model)).Apply(view.Query with { Formats = null }).Tiles;
        foreach (var tile in found) arrivals.Remove(tile.Path);
        var hidden = found.DistinctBy(t => t.Family).Select(t => FileKinds.FormatOf(t.Name)).Where(f => view.Query.Formats?.Contains(f) == false).ToList();
        if (!view.Query.HasFormats || hidden.Count == 0 || Environment.TickCount64 - arrivalsTold < 2000) return;
        arrivalsTold = Environment.TickCount64;
        int visit = wentCount;
        Notices.Show(new Notice(FolderTexts.HiddenArrivals.Format(hidden.Count), FolderTexts.HiddenArrivalsBody.Now) { Actions = [new NoticeAction(FolderTexts.HiddenArrivalsShow.Now, () => {
            if (gone || visit != wentCount || !view.Query.HasFormats) return;
            view.SetQuery(view.Query with { Formats = view.Query.Formats!.Concat(hidden).ToHashSet() });
        })] });
    }

    // ----- sort -----

    static readonly (SortKind Kind, LocalText Name)[] SortNames = [
        (SortKind.Name, FolderTexts.SortName), (SortKind.Modified, FolderTexts.SortModified), (SortKind.Size, FolderTexts.SortSize),
        (SortKind.Type, FolderTexts.SortType), (SortKind.CoverOrder, FolderTexts.SortCover), (SortKind.SubtitleOrder, FolderTexts.SortSubtitle), (SortKind.RecentlyViewed, FolderTexts.SortRecent), (SortKind.Relevance, FolderTexts.SortRelevance),
    ];

    internal static (SortKind Sort, bool Descending) ReadSort() {
        var s = AppState.Settings;
        var kind = Enum.TryParse(s.Ui("sort"), out SortKind parsed) && Enum.IsDefined(parsed) && parsed != SortKind.Relevance ? parsed : SortKind.CoverOrder;
        return (kind, s.Ui("sortDown", ViewQuery.NaturalDirection(kind) ? "1" : "0") == "1");
    }

    // ----- a new file saved into the folder on screen -----

    string? revealing;
    long revealUntil;

    /// <summary>
    /// A new file was just saved into the folder this window shows ([Save as new file]): it is chosen and brought into view as
    /// soon as it is in the list (the old app's RevealSavedFile). What would keep it from showing is taken off: thumbnails
    /// only, formats that leave it out, a search. The window stays where it is among the others: the large view the file was
    /// saved from is not covered. False: this window shows another place.
    /// </summary>
    internal bool Reveal(string file) {
        if (gone || !view.Place.IsFolder || PathText.Parent(file) is not { } folder || !PathText.Same(view.Place.Path, folder)) return false;
        var query = view.Query;
        bool formatHides = query.HasFormats && !query.Formats!.Contains(FileKinds.FormatOf(PathText.NameOf(file)));
        if (query.Filter == CoverFilter.Covered || formatHides || query.Search.Length > 0 || !string.IsNullOrEmpty(search.Text)) {
            if (!string.IsNullOrEmpty(search.Text)) { search.Text = ""; EndSearch(); }
            view.SetQuery(view.Query with { Filter = query.Filter == CoverFilter.Covered ? CoverFilter.All : query.Filter, Formats = formatHides ? null : query.Formats, Search = "" }, byPerson: false);
            Texts();
        }
        revealing = file;
        revealUntil = Environment.TickCount64 + 8000;
        // (The folder is read again now; the watcher would say so a moment later.)
        catalog.Open(folder, WorkRank.Soon, fresh: true);
        TryReveal();
        return true;
    }

    void TryReveal() {
        if (revealing == null) return;
        if (gone || Environment.TickCount64 > revealUntil || !view.Place.IsFolder) { revealing = null; return; }
        var tiles = grid.Tiles;
        for (int i = 0; i < tiles.Count; i++) {
            if (!PathText.Same(tiles[i].Path, revealing)) continue;
            revealing = null;
            grid.Reveal(i);
            return;
        }
    }

    /// <summary>A thumbnail was just set in a large view: its folder shows with the newest thumbnail first, and the
    /// person is told that the cells' shape can be changed.</summary>
    internal void ShowNewest(string folder, bool added, Action goBack) {
        if (!(view.Place.IsFolder && PathText.Same(view.Place.Path, folder))) Go(Place.Folder(folder));
        search.Text = "";
        EndSearch();
        AppState.Remember("sort", SortKind.CoverOrder.ToString());
        AppState.Remember("sortDown", "1");
        view.SetQuery(view.Query with { Sort = SortKind.CoverOrder, Descending = true, ShuffleSeed = null, Filter = CoverFilter.All, Formats = null, Search = "" }, byPerson: false);
        Texts();
        string shape = AppState.Settings.Get(AppSettings.TileShape);
        // (A moment later: while the large view is still in front, a card would be said there as one line without its buttons.)
        Soon(() => { if (!gone) Notices.Show(new Notice(CoverTexts.FirstTitle.Now,
            (added ? CoverTexts.SetAndAdded.Format(PathText.NameOf(folder)) + "\n\n" : "") + CoverTexts.FirstBody.Now + "\n\n" + CoverTexts.ShapeHint.Format(shape), NoticeKind.Done) {
            Stays = true,
            Actions = [.. new[] { AppSettings.Shape916, AppSettings.Shape34, AppSettings.Shape11 }.Select(s => new NoticeAction(s, () => AppState.Change(AppSettings.TileShape, s)) { Keeps = true }),
                new NoticeAction(CoverTexts.FirstBack.Now, goBack), new NoticeAction(CoverTexts.Close.Now, () => { })],
        }); }, TimeSpan.FromMilliseconds(400));
    }

    string SortTitle() => view.Query.ShuffleSeed != null ? FolderTexts.SortShuffled.Now
        : view.Place.Kind == PlaceKind.Recent && view.RecentOrder ? FolderTexts.Sort.Format(PlaceTexts.RecentOrder.Now)
        : FolderTexts.Sort.Format(SortNames.First(s => s.Kind == view.Query.Sort).Name.Now);

    // Picking a criterion or a direction is remembered for every window; shuffling is for this window only (in every
    // folder it goes to). A page that keeps how it was left keeps it sorted from now on.
    void ChooseSort(SortKind kind, bool descending) {
        if (kind != SortKind.Relevance) {
            AppState.Remember("sort", kind.ToString());
            AppState.Remember("sortDown", descending ? "1" : "0");
        }
        view.SetRecentOrder(false);
        view.SetQuery(view.Query with { Sort = kind, Descending = descending, ShuffleSeed = null });
        catalog.Watched.NoteResume(view.Place, null, onlyKnown: true);
        Texts();
    }

    void Shuffle() {
        int seed = Random.Shared.Next(1, int.MaxValue);
        view.SetQuery(view.Query with { ShuffleSeed = seed });
        catalog.Watched.NoteResume(view.Place, seed);
        Texts();
    }

    // The page of files looked at, back in the order they were looked at.
    void RecentFirst() {
        view.SetQuery(view.Query with { ShuffleSeed = null });
        view.SetRecentOrder(true);
        Texts();
    }

    /// <summary>The order chosen in the options: for every window, like one picked from its sort list.</summary>
    internal static void SortAll(SortKind kind, bool descending) {
        AppState.Remember("sort", kind.ToString());
        AppState.Remember("sortDown", descending ? "1" : "0");
        foreach (var window in FolderWindows.Open_) window.ChooseSort(kind, descending);
    }

    List<MenuEntry> SortEntries() {
        var q = view.Query;
        var entries = new List<MenuEntry>();
        entries.Add(new MenuEntry(L.P("다시 정렬", "Sort again"), view.SortAgain));
        // (The page of files looked at has its own order first.)
        bool recent = view.Place.Kind == PlaceKind.Recent, recentOrder = recent && view.RecentOrder && q.ShuffleSeed == null;
        if (recent) {
            entries.Add(new MenuEntry(PlaceTexts.RecentOrder.Now, RecentFirst) { Marked = recentOrder });
            entries.Add(MenuEntry.Divider);
        }
        bool hasSearch = !string.IsNullOrWhiteSpace(q.Search);
        foreach (var (kind, name) in SortNames) {
            if (kind == SortKind.Relevance && !hasSearch && q.Sort != SortKind.Relevance) continue;
            // A new criterion starts in its natural direction: newest first for dates, highest first for relevance, otherwise A → Z, smallest first.
            entries.Add(new MenuEntry(name.Now, () => ChooseSort(kind, kind == q.Sort ? q.Descending : ViewQuery.NaturalDirection(kind))) { Marked = !recentOrder && q.ShuffleSeed == null && q.Sort == kind });
        }
        entries.Add(MenuEntry.Divider);
        foreach (bool descending in new[] { false, true })
            entries.Add(new MenuEntry(FolderTexts.Direction(q.Sort, descending).Now, () => ChooseSort(q.Sort, descending)) { Marked = !recentOrder && q.ShuffleSeed == null && q.Descending == descending });
        entries.Add(MenuEntry.Divider);
        entries.Add(new MenuEntry(FolderTexts.Shuffle.Now, Shuffle) { Marked = q.ShuffleSeed != null });
        // How a page of chosen folders is shuffled: shown once it is.
        if (q.ShuffleSeed != null && view.Place.Kind == PlaceKind.Together) {
            string how = AppState.Settings.Get(AppSettings.ShuffleTogether);
            foreach (var choice in AppSettings.ShuffleTogether.Choices)
                entries.Add(new MenuEntry("    " + choice.Label.Now, () => AppState.Change(AppSettings.ShuffleTogether, choice.Value)) { Marked = how == choice.Value });
        }
        return entries;
    }

    void OpenSort() {
        var rows = new StackPanel { MinWidth = 190 };
        sortList = new Flyout { Content = rows, Placement = PlacementMode.TopEdgeAlignedRight };
        foreach (var entry in SortEntries()) {
            if (entry.IsDivider) { rows.Children.Add(Divider()); continue; }
            var row = Icons.Row(entry.Label, () => { sortList.Hide(); entry.Run?.Invoke(); }, entry.Marked);
            if (entry.Label == FolderTexts.SortSubtitle.Now) ToolTip.SetTip(row, TextRules.KeepWords(FolderTexts.SubtitleOrderTip.Now));
            rows.Children.Add(row);
        }
        sortList.ShowAt(sort);
    }

    static Border Divider() {
        var line = new Border { Height = 1, Margin = new Thickness(6, 4) };
        line[!Border.BackgroundProperty] = line.GetResourceObservable("Line").ToBinding();
        return line;
    }

    // ----- cover size -----

    static readonly (int Size, LocalText Name)[] SizeNames = [
        (GridRules.NamedSizes[0], FolderTexts.SizeSmall), (GridRules.NamedSizes[1], FolderTexts.SizeMedium),
        (GridRules.NamedSizes[2], FolderTexts.SizeLarge), (GridRules.NamedSizes[3], FolderTexts.SizeExtraLarge),
    ];

    // One click opens the sizes to choose from (the one in use is marked) and a box for any size. The list stays
    // open, so the new size can be seen and changed again right away. Each window has its own size; it is not kept.
    void OpenSizes() {
        var rows = new StackPanel { MinWidth = 230 };
        sizeList = new Flyout { Content = rows, Placement = PlacementMode.TopEdgeAlignedRight };
        void Fill() {
            rows.Children.Clear();
            rows.Children.Add(new TextBlock { Text = FolderTexts.CoverSize.Now, FontSize = 12.5, Classes = { "subtle" }, Margin = new Thickness(9, 4, 8, 4) });
            foreach (var (value, name) in SizeNames)
                rows.Children.Add(Icons.Row(name.Now, () => { grid.TileSize = value; Fill(); }, marked: grid.TileSize == value, note: value + " px"));
            var own = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(9, 8, 8, 4), Spacing = 4 };
            var box = new TextBox { Classes = { "number" }, Text = grid.TileSize.ToString(CultureInfo.InvariantCulture), Width = 62, MaxLength = 4 };
            Avalonia.Automation.AutomationProperties.SetName(box, FolderTexts.CoverSize.Now + " (px)");
            int Typed() => int.TryParse(box.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : grid.TileSize;
            void Set(int value) { grid.TileSize = value; Fill(); }
            var minus = new Button { Classes = { "plain" }, Content = "−", MinWidth = 30, Padding = new Thickness(0) };
            var plus = new Button { Classes = { "plain" }, Content = "+", MinWidth = 30, Padding = new Thickness(0) };
            var apply = new Button { Classes = { "plain" }, Content = FolderTexts.Apply.Now };
            minus.Click += (_, _) => Set(Typed() - 10);
            plus.Click += (_, _) => Set(Typed() + 10);
            apply.Click += (_, _) => Set(Typed());
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Set(Typed()); e.Handled = true; } };
            own.Children.Add(new TextBlock { Text = FolderTexts.SizeOwn.Now, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
            own.Children.Add(minus);
            own.Children.Add(box);
            own.Children.Add(plus);
            own.Children.Add(new TextBlock { Text = "px", VerticalAlignment = VerticalAlignment.Center, Classes = { "subtle" }, Margin = new Thickness(2, 0, 6, 0) });
            own.Children.Add(apply);
            rows.Children.Add(own);
            rows.Children.Add(new TextBlock {
                Text = TextRules.KeepWords(FolderTexts.SizeRange.Format(GridRules.SmallestTile, GridRules.LargestTile)), FontSize = 11.5, Classes = { "subtle" },
                TextWrapping = TextWrapping.Wrap, MaxWidth = 280, Margin = new Thickness(9, 0, 8, 6), LineHeight = 17,
            });
        }
        Fill();
        sizeList.ShowAt(size);
    }

    // ----- work behind -----

    // The bottom row says what is being made, how far it is and how long it will take, while there is some ("Making GIF 45% ·
    // about 30 s left", or "2 jobs · 45%"), and beside it how far the file queue is (the old app's GalleryWork and ShowQueueButton).
    readonly DispatcherTimer workTick = new() { Interval = TimeSpan.FromMilliseconds(700) };

    static string Percent(double share) => ((int)Math.Floor(Math.Clamp(share, 0, 1) * 100)).ToString(CultureInfo.InvariantCulture) + "%";
    static string LeftWords(double seconds) => seconds < 60 ? FolderTexts.JobSecondsLeft.Format((int)Math.Ceiling(seconds)) : FolderTexts.JobMinutesLeft.Format((int)Math.Ceiling(seconds / 60));

    static readonly IBrush JobErrorBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));

    static long jobsAckEndedAt;

    void JobsChanged() {
        if (gone) return;
        var all = catalog.Jobs.Snapshot().Where(j => j.Kind != JobKind2.Transfer).ToList();
        var open = all.Where(j => j.IsOpen).ToList();
        var ended = all.Where(j => !j.IsOpen && !catalog.AiHistory.HasResultNotice(j.Id)).ToList();
        long nowTick = Environment.TickCount64;
        long latestEnded = ended.Count > 0 ? ended.Max(j => j.EndedAt) : 0;
        bool showEnded = ended.Count > 0 && latestEnded > jobsAckEndedAt && (latestEnded == 0 || nowTick - latestEnded < 60_000);
        var failed = ended.Where(j => j.Phase == JobPhase.Failed).ToList();
        jobs.IsVisible = open.Count > 0 || showEnded || jobList?.IsOpen == true;
        bool tickWork = false;
        if (open.Count == 0) {
            if (showEnded && failed.Count > 0) {
                jobsFull = "● " + FolderTexts.JobsError.Format(failed.Count);
                jobsShort = "● " + FolderTexts.JobsErrorShort.Format(failed.Count);
                jobs.Foreground = JobErrorBrush;
                ToolTip.SetTip(jobs, string.Join("\n", failed.Take(5).Select(j => j.Title + (!string.IsNullOrWhiteSpace(j.Error) ? " — " + j.Error : ""))) + "\n" + FolderTexts.JobsErrorTip.Now);
                tickWork = latestEnded > 0;
            } else if (showEnded) {
                jobsFull = FolderTexts.JobsRecent.Format(ended.Count);
                jobsShort = FolderTexts.JobsRecentShort.Format(ended.Count);
                jobs.ClearValue(Button.ForegroundProperty);
                ToolTip.SetTip(jobs, string.Join("\n", ended.Take(5).Select(j => j.Title + (!string.IsNullOrWhiteSpace(j.Detail) ? " · " + j.Detail : ""))) + "\n" + FolderTexts.JobsRecentTip.Now);
                tickWork = latestEnded > 0;
            } else {
                jobsFull = jobsShort = FolderTexts.Jobs.Now;
                jobs.ClearValue(Button.ForegroundProperty);
                ToolTip.SetTip(jobs, FolderTexts.JobsTip.Now);
            }
        } else {
            jobs.ClearValue(Button.ForegroundProperty);
            var lineEntries = catalog.Line.Snapshot();
            var entryById = lineEntries.ToDictionary(e => e.Id);
            int making = lineEntries.Count;

            bool IsActivelyRunning(JobInfo j) {
                if (entryById.TryGetValue(j.Id, out var entry)) return entry.ActivelyRunning;
                return j.Phase == JobPhase.Running;
            }

            var runningOpen = open.Where(IsActivelyRunning).ToList();
            bool anyRunning = runningOpen.Count > 0;
            tickWork = runningOpen.Any(j => j.Progress >= 0);

            if (making > 0 && catalog.Line.HeldAll && !anyRunning) {
                jobsShort = "Ⅱ " + making.ToString(CultureInfo.InvariantCulture);
                jobsFull = MakeTexts.PausedChip.Format(making);
            } else if (!anyRunning) {
                bool allMaking = making == open.Count;
                bool waitingForClose = allMaking && lineEntries.All(e => catalog.Line.WhyOf(e) == MakeTexts.WhileOpen.Now);
                bool waitingForPlay = allMaking && lineEntries.All(e => {
                    string w = catalog.Line.WhyOf(e);
                    return w == MakeTexts.WhilePlaying.Now || w == MakeTexts.While4K.Now || w == MakeTexts.SameDrive.Now;
                });
                jobsShort = FolderTexts.JobsWaitingShort.Format(open.Count);
                jobsFull = (waitingForClose ? FolderTexts.JobsAfterClose : waitingForPlay ? FolderTexts.JobsAfterPlay : FolderTexts.JobsWaiting).Format(open.Count);
            } else {
                bool known = runningOpen.All(j => j.Progress >= 0);
                jobsShort = known ? Percent(runningOpen.Average(j => j.Progress)) : FolderTexts.Jobs.Now;
                var first = runningOpen[0];
                // (Two or more files waiting to be made, or being made: how many,.)
                jobsFull = making > 1 ? MakeTexts.Count.Format(making) + (open.Count > making ? " · " + FolderTexts.JobsMany.Format(open.Count) : "") + (known ? " · " + jobsShort : "")
                    : open.Count > 1 ? FolderTexts.JobsMany.Format(open.Count) + (known ? " · " + jobsShort : "")
                    : first.Doing + (known ? " " + jobsShort : "…") + (first.SecondsLeft is { } left ? " · " + LeftWords(left) : "");
            }

            string JobTipLine(JobInfo j) {
                if (entryById.TryGetValue(j.Id, out var entry)) {
                    string why = catalog.Line.WhyOf(entry);
                    if (entry.ActivelyRunning)
                        return j.Title + " · " + (why.Length > 0 ? why : MakeTexts.Making.Now) + (j.Progress >= 0 ? " " + Percent(j.Progress) : "");
                    string state = catalog.Line.StoppedFor(entry) ? MakeTexts.PausedNow.Now : why.Length > 0 ? why : MakeTexts.Waiting.Now;
                    return j.Title + " · " + state;
                }
                if (j.Phase == JobPhase.Waiting)
                    return j.Title + " · " + (!string.IsNullOrWhiteSpace(j.Detail) ? j.Detail : MakeTexts.Waiting.Now);
                return j.Title + " · " + MakeTexts.Making.Now + (j.Progress >= 0 ? " " + Percent(j.Progress) : "");
            }
            ToolTip.SetTip(jobs, string.Join("\n", open.Select(JobTipLine)) + "\n" + FolderTexts.JobsTip.Now);
        }
        var sending = catalog.Files?.Batches.Where(b => b.Active).ToList();
        queue.IsVisible = sending is { Count: > 0 };
        if (queue.IsVisible) {
            long total = sending!.Sum(b => b.TotalBytes), sent = sending!.Sum(b => b.DoneBytes);
            bool working = sending!.Any(b => b.State is AlbumPlayer.Files.BatchState.Running or AlbumPlayer.Files.BatchState.Waiting);
            string how = total > 0 ? Percent((double)sent / total) : sending!.Count.ToString(CultureInfo.InvariantCulture);
            queueShort = (working ? "⇄ " : "Ⅱ ") + how;
            queueFull = (working ? "⇄ " : "Ⅱ ") + FolderTexts.QueueWord.Now + " " + how;
            ToolTip.SetTip(queue, (working ? FolderTexts.QueueSendingTip : FolderTexts.QueuePausedTip).Now);
        }
        // (The time left moves on also while nothing is said.)
        if (tickWork) { if (!workTick.IsEnabled) workTick.Start(); } else workTick.Stop();
        if (jobList?.IsOpen == true) FillJobs();
        FitRows();
    }

    StackPanel? jobRows;

    void OpenJobs() {
        // Unified queue items (making/subtitles/sync, file transfers, or recent finished/failed records): open the unified QueueWindow directly.
        var all = catalog.Jobs.Snapshot();
        var endedNonTransfer = all.Where(j => !j.IsOpen && j.Kind != JobKind2.Transfer).ToList();
        if (endedNonTransfer.Count > 0) {
            long latest = endedNonTransfer.Max(j => j.EndedAt);
            if (latest > jobsAckEndedAt) {
                jobsAckEndedAt = latest;
                foreach (var window in FolderWindows.Open_) window.JobsChanged();
            }
        }
        var open = all.Where(j => j.IsOpen).ToList();
        bool hasRecent = endedNonTransfer.Count > 0;
        if ((catalog.Line.Count > 0 || hasRecent || (open.Count > 0 && open.All(j => j.Kind == JobKind2.Transfer))) && catalog.Files != null) {
            QueueWindow.Show(catalog, this, true);
            return;
        }
        jobRows = new StackPanel { MinWidth = 300, MaxWidth = 420 };
        jobList = new Flyout { Content = jobRows, Placement = PlacementMode.TopEdgeAlignedRight };
        jobList.Closed += (_, _) => JobsChanged();
        FillJobs();
        jobList.ShowAt(jobs);
    }

    void FillJobs() {
        if (jobRows == null) return;
        jobRows.Children.Clear();
        jobRows.Children.Add(new TextBlock { Text = FolderTexts.Jobs.Now, FontSize = 12.5, Classes = { "subtle" }, Margin = new Thickness(9, 4, 8, 4) });
        var all = catalog.Jobs.Snapshot();
        // (The queue window has the files being sent, and what waits to be made with its own buttons.)
        if (all.Any(j => j.Kind == JobKind2.Transfer) || catalog.Line.Count > 0)
            jobRows.Children.Add(Icons.Row(WorkTexts.OpenQueue.Now, () => { jobList?.Hide(); QueueWindow.Show(catalog, this, true); }, withMarkColumn: false));
        if (all.Count == 0) jobRows.Children.Add(new TextBlock { Text = FolderTexts.NoJobs.Now, Margin = new Thickness(9, 4, 8, 8) });
        foreach (var job in all) {
            var line = new DockPanel { Margin = new Thickness(9, 4, 6, 4), LastChildFill = true };
            if (job.IsOpen && job.CanCancel) {
                var stop = new Button { Classes = { "plain" }, Content = FolderTexts.JobStop.Now, MinHeight = 26, Padding = new Thickness(9, 2) };
                long id = job.Id;
                stop.Click += (_, _) => catalog.Jobs.Cancel(id);
                DockPanel.SetDock(stop, Dock.Right);
                line.Children.Add(stop);
            }
            string state = job.Phase switch {
                JobPhase.Done => FolderTexts.JobDone.Now, JobPhase.Cancelled => FolderTexts.JobStopped.Now, JobPhase.Failed => FolderTexts.JobFailed.Now,
                JobPhase.Waiting => MakeTexts.Waiting.Now,
                _ => job.Progress >= 0 ? Percent(job.Progress) + (job.SecondsLeft is { } left ? " · " + LeftWords(left) : "") : FolderTexts.JobRunning.Now,
            };
            var words = new StackPanel();
            words.Children.Add(new TextBlock { Text = TextRules.KeepWords(job.Title), TextWrapping = TextWrapping.Wrap, FontSize = 13 });
            string extra = job.Phase == JobPhase.Failed && !string.IsNullOrWhiteSpace(job.Error) ? job.Error : job.Detail;
            var subLine = new TextBlock { Text = state + (extra.Length > 0 ? " · " + extra : ""), FontSize = 12, TextWrapping = TextWrapping.Wrap };
            if (job.Phase == JobPhase.Failed) subLine.Foreground = JobErrorBrush;
            else subLine.Classes.Add("subtle");
            words.Children.Add(subLine);
            line.Children.Add(words);
            jobRows.Children.Add(line);
        }
        if (all.Any(j => !j.IsOpen)) {
            var clear = Icons.Row(FolderTexts.JobsClear.Now, () => { catalog.Jobs.ClearFinished(); }, withMarkColumn: false);
            jobRows.Children.Add(Divider());
            jobRows.Children.Add(clear);
        }
    }

    // ----- the words of the rows, and making them fit -----

    // ----- where the "no cover yet" collection looks -----

    // The chooser sits where All / Cover O / Cover X are on other pages: no row is added for it.
    string RangeLabel() {
        if (!catalog.UncoveredUsesComputer) return FolderTexts.RangeAdded.Now;
        var state = catalog.Computer;
        return state.HasList || state.Running ? FolderTexts.RangeComputer.Format(state.PictureFolders) : FolderTexts.RangeComputerPlain.Now;
    }

    void ComputerChanged() {
        if (view.Place.Kind != PlaceKind.Uncovered) return;
        Texts();
        if (rangeList?.IsOpen == true) FillRange();
    }

    Flyout? rangeList;
    StackPanel? rangeRows;

    void OpenRange() {
        rangeRows = new StackPanel { MinWidth = 280, MaxWidth = 380 };
        rangeList = new Flyout { Content = rangeRows, Placement = PlacementMode.TopEdgeAlignedLeft };
        FillRange();
        rangeList.ShowAt(rangeButton);
    }

    void FillRange() {
        if (rangeRows == null) return;
        rangeRows.Children.Clear();
        bool computer = catalog.UncoveredUsesComputer;
        var state = catalog.Computer;
        rangeRows.Children.Add(new TextBlock { Text = AppSettings.UncoveredRange.Title.Now, FontSize = 12.5, Classes = { "subtle" }, Margin = new Thickness(9, 4, 8, 4) });
        void Choose(string value) {
            AppState.Change(AppSettings.UncoveredRange, value);
            view.Refresh(byPerson: false);
            FillRange();
            Texts();
        }
        rangeRows.Children.Add(Icons.Row(FolderTexts.RangeAdded.Now, () => Choose(AppSettings.UncoveredAdded), marked: !computer));
        rangeRows.Children.Add(Icons.Row(FolderTexts.RangeComputerPlain.Now, () => Choose(AppSettings.UncoveredComputer), marked: computer));
        rangeRows.Children.Add(new TextBlock { Text = TextRules.KeepWords(FolderTexts.RangeNote.Now), FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, MaxWidth = 280, Margin = new Thickness(9, 0, 8, 6), LineHeight = 17 });
        if (computer) {
            string status = state.Running ? FolderTexts.Crawling.Format(state.FoldersSeen, state.PictureFolders)
                : state.HasList ? FolderTexts.CrawlDone.Format(state.PictureFolders) + (state.FromEverything ? " " + FolderTexts.CrawlFromEverything.Now : "") : "";
            if (status.Length > 0)
                rangeRows.Children.Add(new TextBlock { Text = TextRules.KeepWords(status), FontSize = 12, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(9, 6, 8, 4), LineHeight = 18 });
            var act = new Button { Classes = { "plain" }, Margin = new Thickness(9, 2, 8, 6), HorizontalAlignment = HorizontalAlignment.Left,
                Content = (state.Running ? FolderTexts.CrawlStop : FolderTexts.CrawlAgain).Now };
            act.Click += (_, _) => { if (catalog.Computer.Running) catalog.StopScan(); else { catalog.ScanComputer(again: true); } };
            rangeRows.Children.Add(act);
        }
        rangeRows.Children.Add(Divider());
        rangeRows.Children.Add(Icons.Row(FolderTexts.MoreSettings.Now, () => { rangeList?.Hide(); OptionsWindow.Open(this, "uncovered", AppSettings.UncoveredRange.Key); }, withMarkColumn: false));
    }

    void Texts() {
        if (gone) return;
        var q = view.Query;
        bool collection = view.Place.Kind is PlaceKind.Covered or PlaceKind.Uncovered or PlaceKind.CoverBin or PlaceKind.Similar;
        SimilarTexts_();
        tagsButton.Classes.Set("on", view.Place.Kind == PlaceKind.Tagged);
        // The two cover collections are one filter each: the choice is not offered there. Nor in Everything: there All, Cover
        // O and Cover X gave the pages of the three buttons beside them ([Everything], the thumbnails and the no-thumbnail
        // collection; the old app showed both), so one way to each page is left on the screen.
        bool ownFilter = collection || view.Place.Kind == PlaceKind.Everything;
        for (int i = 0; i < 3; i++) {
            filters[i].Classes.Set("on", q.Filter == (CoverFilter)i);
            filters[i].IsVisible = !ownFilter;
        }
        rangeButton.IsVisible = view.Place.Kind == PlaceKind.Uncovered;
        rangeFull = rangeButton.IsVisible ? RangeLabel() : "";
        var places = new[] { PlaceKind.Everything, PlaceKind.Covered, PlaceKind.Uncovered };
        for (int i = 0; i < 3; i++) collections[i].Classes.Set("on", view.Place.Kind == places[i]);
        var result = view.Result;
        pane.PickMode = grid.PickMode;
        int chosenCount = grid.SelectedCount + pane.ChosenCount;
        choosing = grid.PickMode || chosenCount > 1;
        UpdatePlaylistPicker(chosenCount);
        // (This PC lists drives, not files: there is nothing to count unless searching across folders.)
        countFull = choosing ? FolderTexts.SelectedCount.Format(chosenCount)
            : view.Place.Kind == PlaceKind.ThisPc && !view.IsCrossFolderSearch ? ""
            : OnSimilar ? SimilarCount().Full
            : q.HasFormats ? FolderTexts.CountOf.Format(result.Originals, result.BeforeFormats)
            : FolderTexts.Count.Format(result.Originals);
        countShort = choosing ? FolderTexts.SelectedShort.Format(chosenCount) : OnSimilar ? SimilarCount().Short : countFull;
        if (!choosing && view.CheckingTracks) countFull += "  ·  " + FolderTexts.CheckingTracks.Now;
        // New files the settings leave out of this page are counted beside it (where there is room for the long words),
        // so none of them is lost sight of.
        bool hides = !choosing && !OnSimilar && view.HiddenMade > 0;
        if (hides) countFull += "  ·  " + MadeTexts.HiddenCount.Format(view.HiddenMade);
        bool fallback = !choosing && !OnSimilar && view.WholePcFallback;
        if (fallback) countFull += (countFull.Length > 0 ? "  ·  " : "") + FolderTexts.WholePcFallbackNote.Now;
        bool truncated = !choosing && !OnSimilar && view.WholePcTruncated;
        if (truncated) {
            countFull += L.P(" · 일부 결과만 표시", " · Partial results");
            countShort += L.P(" · 일부", " · Partial");
        }
        count.Cursor = hides ? new Cursor(StandardCursorType.Hand) : null;
        ToolTip.SetTip(count, truncated ? L.P("결과가 많아 일부만 표시했습니다. 검색어를 더 입력해 범위를 좁혀 보세요.", "Showing some matches. Type more to narrow your search.") :
            hides ? MadeTexts.HiddenTip.Now : fallback ? FolderTexts.WholePcFallbackNote.Now : null);
        select.Classes.Set("on", grid.PickMode);
        ToolTip.SetTip(select, FolderTexts.SelectTip.Now);
        back.IsEnabled = view.History.CanGoBack;
        forward.IsEnabled = view.History.CanGoForward;
        up.IsEnabled = view.Above != null;
        formatButton.Classes.Set("on", q.HasFormats || q.SubtitlesOnly);
        ToolTip.SetTip(formatButton, (q.SubtitlesOnly ? FolderTexts.ClearSubtitleFilter : FolderTexts.FormatTip).Now);
        FitRows();
    }

    // Words with every number the same: while only a percentage or a count of seconds moves on, the row is as wide as it was.
    static string Shape(string words) => string.Create(words.Length, words, static (to, from) => { for (int i = 0; i < to.Length; i++) to[i] = char.IsAsciiDigit(from[i]) ? '0' : from[i]; });

    const int LastLevel = 5;
    // Screen thread only: how wide the bottom row's three parts are at each level, by the words they show.
    static readonly Dictionary<string, double[]> measuredLevels = new();
    int rowsLevel = -1;
    string fitted = "";
    readonly double[] levelLeft = new double[LastLevel + 1], levelMiddle = new double[LastLevel + 1], levelRight = new double[LastLevel + 1];
    // What the row's changing words say in full; how much of each shows depends on the level.
    string countFull = "", countShort = "", jobsFull = "", jobsShort = "", queueFull = "", queueShort = "", rangeFull = "";
    bool choosing;

    // Labels shrink step by step only as far as the window needs, so nothing in the rows overlaps: 1 Sort and Cover
    // size become drawings, 2 the collections and filters drop the word "cover", 3 Select becomes a drawing and the
    // range chooser drops its count, 4 the collections become drawings and the count goes, 5 (the narrowest window
    // at the largest text) what is left says the least it can. A button's full name always shows when the mouse is on it.
    void FitRows() {
        if (gone) return;
        double width = bottom.Bounds.Width;
        // Before the window has been laid out there is no width to fit into: the full names go in, and the first
        // layout calls this again with the real width.
        if (width <= 0) { if (rowsLevel < 0) { ApplyLevel(0); rowsLevel = 0; } else ApplyWords(rowsLevel); FitTop(0); return; }
        // How wide the rows are at each level depends on their words, not on the window: it is measured once per
        // set of words. A new width (every frame while an edge is dragged) then only picks the level.
        using var doing = LagWatch.Doing("folder window: fitting the rows");
        // (Sizes are rounded to whole pixels of the monitor the window is on: another monitor's scale is another set. Whether
        // the filters show is part of the set too: a window can be laid out before its place has hidden them.)
        string now = string.Join("|", UiScale.Current, RenderScaling, L.Code, SortTitle(), choosing, filters[0].IsVisible, jobs.IsVisible ? Shape(jobsFull) : "", queue.IsVisible ? Shape(queueFull) : "",
            countFull.Length, rangeFull.Length, view.Place.Kind, playlistTarget != null,
            view.Place.Kind == PlaceKind.Uncovered && catalog.UncoveredUsesComputer, view.WholePcFallback, similarWords);
        if (now != fitted) {
            fitted = now;
            // Measuring six sets of words takes a few milliseconds, and going from folder to folder brings the same
            // sets back again and again: each set is measured once and kept (for every folder window).
            if (!measuredLevels.TryGetValue(now, out double[]? widths)) {
                widths = new double[(LastLevel + 1) * 3];
                for (int level = 0; level <= LastLevel; level++) {
                    ApplyLevel(level);
                    widths[level * 3] = NaturalWidth(left);
                    widths[level * 3 + 1] = NaturalWidth(middle);
                    widths[level * 3 + 2] = NaturalWidth(right);
                }
                if (measuredLevels.Count >= 400) measuredLevels.Clear();
                measuredLevels[now] = widths;
            }
            for (int level = 0; level <= LastLevel; level++) {
                levelLeft[level] = widths[level * 3];
                levelMiddle[level] = widths[level * 3 + 1];
                levelRight[level] = widths[level * 3 + 2];
            }
            rowsLevel = -1;
        }
        int fits = LastLevel;
        for (int level = 0; level <= LastLevel; level++) {
            // The middle sits in the middle: each side has half of what is left.
            double side = (width - levelMiddle[level]) / 2;
            if (levelLeft[level] <= side && levelRight[level] <= side) { fits = level; break; }
        }
        if (fits != rowsLevel) { rowsLevel = fits; ApplyLevel(fits); } else ApplyWords(fits);
        FitTop(width);
    }

    // How wide something wants to be with what it shows right now. New words in a button do not reach the sizes of
    // what holds it until the next layout, so everything inside is told to measure itself again first: without
    // that the width of the words before would come back.
    static double NaturalWidth(Control part) => Layouts.NaturalWidth(part);

    string topFitted = "";
    double formatWidth, scopeWidth, scopeArrowWidth;
    string scopeLabel = "";

    /// <summary>The address bar never gets narrower than this while anything else in its row can still give way.</summary>
    internal const double AddressLeast = 110;
    const double SearchLeast = 120, SearchMost = 190;

    // The top row: the format button's words give way first; then, only as far as the window needs, New window,
    // Refresh and Up go (each is still in the right-click menu, on its key, and Up in the address bar itself) and
    // the search box gets narrower. The address bar keeps its room.
    void FitTop(double width) {
        var q = view.Query;
        double topWidth = top.Bounds.Width > 0 ? top.Bounds.Width : width > 0 ? width : 1000;
        string full = q.HasFormats ? string.Join("·", q.Formats!.OrderBy(f => f, StringComparer.Ordinal)) + "  ▾" : FolderTexts.Format.Now + "  ▾";
        if (q.SubtitlesOnly && !OnSimilar) full = FolderTexts.WithSubtitles.Now + (q.HasFormats ? " · " + FolderTexts.FormatCount.Format(q.Formats!.Count) : "") + "  ▾";
        // Words while there is room, then "2 formats", then the funnel alone. Set only when it changes.
        int step = topWidth >= 760 ? 0 : q.HasFormats && topWidth >= 560 ? 1 : 2;
        bool searching = search.IsVisible;
        bool narrowScope = topWidth < 920;
        bool tagsOnly = q.Scope == SearchScope.WholePc && q.Search.TrimStart().StartsWith('#');
        string key = step + "|" + full + "|" + searching + "|" + q.Scope + "|" + narrowScope + "|" + L.Code + "|" + UiScale.Current + "|" + RenderScaling;
        key += "|" + view.WholePcFallback + "|" + tagsOnly;
        if (key != topFitted) {
            topFitted = key;
            formatButton.Content = step == 0 ? full :
                q.SubtitlesOnly && !OnSimilar ? L.P("자막만", "Subs") + (q.HasFormats ? " · " + q.Formats!.Count : "") + " ▾" :
                step == 1 ? FolderTexts.FormatCount.Format(q.Formats!.Count) : Icons.Draw(Icons.Funnel);
            formatWidth = NaturalWidth(formatButton);
            if (searching) {
                var (wideLabel, shortLabel, tipTitle, tipAbout) = q.Scope switch {
                    SearchScope.AddedAll => (FolderTexts.SearchScopeAdded, FolderTexts.SearchScopeAddedShort, FolderTexts.SearchScopeAddedMenu, FolderTexts.SearchScopeAddedAbout),
                    SearchScope.WholePc when view.WholePcFallback || tagsOnly => (FolderTexts.SearchRemembered, FolderTexts.SearchRememberedShort, FolderTexts.SearchScopeWholePc,
                        tagsOnly ? FolderTexts.SearchScopeWholePcAbout : FolderTexts.WholePcFallbackNote),
                    SearchScope.WholePc => (FolderTexts.SearchScopeWholePc, FolderTexts.SearchScopeWholePcShort, FolderTexts.SearchScopeWholePc, FolderTexts.SearchScopeWholePcAbout),
                    _ => (FolderTexts.SearchScopeCurrent, FolderTexts.SearchScopeCurrentShort, FolderTexts.SearchScopeCurrent, FolderTexts.SearchScopeCurrentAbout),
                };
                scopeLabel = (narrowScope ? shortLabel : wideLabel).Now + " ▾";
                ToolTip.SetTip(searchScopeButton, tipTitle.Now + "\n" + tipAbout.Now);
                searchScopeButton.Content = "▾";
                scopeArrowWidth = NaturalWidth(searchScopeButton) + 4;
                searchScopeButton.Content = scopeLabel;
                scopeWidth = NaturalWidth(searchScopeButton) + 4;
            } else {
                scopeWidth = 0;
            }
        }
        double icon = back.DesiredSize.Width > 0 ? back.DesiredSize.Width : 30;
        // Always there: the tree button (with its gap), Back, Forward, Options, Format, and the gaps around the address bar.
        double room = topWidth - (icon * 5 + 4) - formatWidth - 10;
        double searchNeeds = searching ? SearchLeast + 4 + scopeWidth : icon;
        bool showNew = true, showRefresh = true, showUp = true, showEject = true;
        double Address() => room + (showEject ? 0 : icon + 4) - searchNeeds - (showNew ? icon : 0) - (showRefresh ? icon : 0) - (showUp ? icon : 0);
        if (Address() < AddressLeast) showNew = false;
        if (Address() < AddressLeast) showRefresh = false;
        if (Address() < AddressLeast) showUp = false;
        // (In the narrowest windows the list of drives is still in the right-click menu of a drive in the tree.)
        if (Address() < AddressLeast) showEject = false;
        // Then, in the narrowest windows at big text, where the search looks says only its arrow (its name is in its tip
        // and in the list it opens).
        bool arrowOnly = searching && Address() < AddressLeast;
        if (arrowOnly) searchNeeds -= scopeWidth - scopeArrowWidth;
        if (searching && !Equals(searchScopeButton.Content, arrowOnly ? "▾" : scopeLabel)) searchScopeButton.Content = arrowOnly ? "▾" : scopeLabel;
        if (ejectButton.IsVisible != showEject) ejectButton.IsVisible = showEject;
        if (newWindow.IsVisible != showNew) newWindow.IsVisible = showNew;
        if (refresh.IsVisible != showRefresh) refresh.IsVisible = showRefresh;
        if (up.IsVisible != showUp) up.IsVisible = showUp;
        // What is left over the address bar's least goes to the search box first, up to its full width.
        double box = Math.Round(Math.Clamp(SearchLeast + Address() - AddressLeast, SearchLeast, SearchMost));
        if (searching && Math.Abs(search.Width - box) > 0.5) search.Width = box;
    }

    void ApplyLevel(int level) {
        filters[0].Content = FolderTexts.All.Now;
        filters[1].Content = (level >= 2 ? FolderTexts.CoveredShort : FolderTexts.Covered).Now;
        filters[2].Content = (level >= 2 ? FolderTexts.UncoveredShort : FolderTexts.Uncovered).Now;
        ToolTip.SetTip(filters[1], FolderTexts.Covered.Now);
        ToolTip.SetTip(filters[2], FolderTexts.Uncovered.Now);
        var names = new[] { PlaceTexts.Everything, PlaceTexts.Covered, PlaceTexts.Uncovered };
        string[] drawings = [Icons.Grid4, Icons.CoverYes, Icons.CoverNo];
        for (int i = 0; i < 3; i++) {
            collections[i].Content = level >= 4 ? Icons.Draw(drawings[i]) : names[i].Now;
            ToolTip.SetTip(collections[i], names[i].Now);
        }
        sort.Content = level >= 1 ? Icons.Draw(Icons.Sort) : SortTitle() + "  ▴";
        ToolTip.SetTip(sort, SortTitle());
        size.Content = level >= 1 ? Icons.Draw(Icons.Size) : FolderTexts.CoverSize.Now + "  ▴";
        ToolTip.SetTip(size, FolderTexts.CoverSize.Now);
        select.Content = level >= 3 ? Icons.Draw(Icons.Check) : FolderTexts.Select.Now;
        tagsButton.Content = level >= 1 ? Icons.Draw(Icons.Tag) : L.P("모음·태그", "Collections") + "  ▴";
        ToolTip.SetTip(tagsButton, L.P("전체 모음, 썸네일 모음과 태그", "All items, thumbnails and tags"));
        playlistButton.Content = level >= 1 ? Icons.Draw("M 2,4 L 16,4 M 2,9 L 9,9 M 2,14 L 9,14 M 12,8 L 17,11.5 L 12,15 Z") : SlideTexts.Title.Now;
        Avalonia.Automation.AutomationProperties.SetName(playlistButton, SlideTexts.Title.Now);
        ToolTip.SetTip(playlistButton, SlideTexts.Title.Now + "   Ctrl+P");
        count.IsVisible = level < 4 || choosing;
        ApplySimilarLevel(level);
        ApplyWords(level);
    }

    // The words that change while the row stays the same (a count, a percentage): put in as they are now.
    void ApplyWords(int level) {
        string counted = level >= LastLevel ? countShort : countFull;
        if (count.Text != counted) count.Text = counted;
        if (jobs.IsVisible) {
            string working = level >= 3 ? jobsShort : jobsFull;
            if (!Equals(jobs.Content, working)) jobs.Content = working;
        }
        if (queue.IsVisible) {
            string sending = level >= LastLevel ? queueShort[..1] : level >= 2 ? queueShort : queueFull;
            if (!Equals(queue.Content, sending)) queue.Content = sending;
        }
        if (rangeButton.IsVisible) {
            string range = (level >= LastLevel ? FolderTexts.RangeShort.Now
                : level >= 3 ? (catalog.UncoveredUsesComputer ? FolderTexts.RangeComputerPlain : FolderTexts.RangeAdded).Now : rangeFull) + "  ▴";
            if (!Equals(rangeButton.Content, range)) rangeButton.Content = range;
            ToolTip.SetTip(rangeButton, rangeFull);
        }
    }

    // ----- keys and mouse buttons -----

    readonly HashSet<PhysicalKey> down = new();

    void MouseButtons(object? sender, PointerPressedEventArgs e) {
        var properties = e.GetCurrentPoint(this).Properties;
        shiftDown = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        if (properties.IsRightButtonPressed) lastMenuPoint = e.GetPosition(this);
        if (properties.IsXButton1Pressed) { GoBack(); e.Handled = true; }
        else if (properties.IsXButton2Pressed) { GoForward(); e.Handled = true; }
        catalog.NoteInput();
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        catalog.NoteInput();
        shiftDown = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        if (e.Handled) return;
        bool typing = e.Source is TextBox;
        bool control = (e.KeyModifiers & KeyModifiers.Control) != 0, alt = (e.KeyModifiers & KeyModifiers.Alt) != 0;
        bool handled = true;
        if (alt && e.Key == Key.Left) GoBack();
        else if (alt && e.Key == Key.Right) GoForward();
        else if (alt && e.Key == Key.Up) GoUp();
        else if (e.Key == Key.F5) view.Refresh();
        else if (e.Key == Key.F1 && !typing) OptionsWindow.Open(this, OnSimilar ? "tidy" : view.Place.Kind == PlaceKind.Uncovered ? "uncovered" : "browse");
        else if (control && e.Key == Key.L || alt && e.Key == Key.D || e.Key == Key.F4 && !alt) address.BeginEdit();
        else if (control && e.Key == Key.F) BeginSearch();
        else if (!typing && e.KeyModifiers == KeyModifiers.Control && e.PhysicalKey == PhysicalKey.I) OpenTaskChat();
        else if (control && e.Key == Key.T) ToggleTree();
        else if (control && e.Key == Key.N) FolderWindows.Open(view.Place, this);
        else if (control && e.Key == Key.O) ChooseFolderToOpen();
        else if (!typing && e.KeyModifiers == KeyModifiers.Control && e.PhysicalKey == PhysicalKey.P) OpenPlaylist();
        else if (!typing && e.Key == Key.Escape && grid.SelectedCount > 0 && pane.ChosenCount > 0) { pane.ClearChosen(); grid.ClearSelection(); }
        else if (typing) handled = false;
        else if (e.Key == Key.Tab && (e.KeyModifiers & ~KeyModifiers.Shift) == 0 && TabKey(e)) { }
        else if (e.Key == Key.Escape && tree.Keys) LeaveTree();
        // (After a Delete the next file is the chosen one: a key that is held comes again and again, and one press sends one.)
        else if (e.Key == Key.Delete && e.PhysicalKey != PhysicalKey.None && !down.Add(e.PhysicalKey)) { }
        else if (FileKey(e.Key, control)) { }
        else if (tree.Keys && tree.IsVisible && e.KeyModifiers == KeyModifiers.None && tree.HandleKey(e.Key)) { }
        else if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.None && OnSimilar && grid.Focused is { } spaced) OpenLargeAt(spaced);
        else if (e.Key == Key.Back) GoBack();
        // (the box for telling the makers what isn't working. B as in the large view.)
        else if (e.PhysicalKey == PhysicalKey.B && e.KeyModifiers == KeyModifiers.None) ReportProblem();
        // (the chosen videos joined into one new file, as in the menu.)
        else if (e.PhysicalKey == PhysicalKey.J && e.KeyModifiers == KeyModifiers.None && view.Place.Kind != PlaceKind.CoverBin) _ = JoinChosen(grid.Selected);
        // (the adjustments of a thumbnail copied and pasted, as in its menu. Shift+C and Shift+V were free here.)
        else if (e.PhysicalKey is PhysicalKey.C or PhysicalKey.V && e.KeyModifiers == KeyModifiers.Shift) LookKey(e.PhysicalKey == PhysicalKey.V);
        // ([Select] ends first, in full screen too; what Esc does otherwise comes with the next press.)
        else if (e.Key == Key.Escape && grid.PickMode) { grid.PickMode = false; Texts(); }
        else if (e.Key == Key.Escape && !string.IsNullOrEmpty(search.Text) && grid.SelectedCount == 0 && !IsFullScreen) { search.Text = ""; EndSearch(); }
        else if (handled = !ReferenceEquals(e.Source, grid) && grid.HandleKey(e.Key, e.KeyModifiers)) treeLast = false;
        // Which key, and whether this window did something with it, for a report to the makers: not while something is typed.
        if (!typing && KeyCodes.From(e.PhysicalKey) is var code and not KeyCode.None)
            Report.Key(new KeyChord(code, KeyCodes.From(e.KeyModifiers)), handled ? ReportTexts.InFolder.Now : "");
        if (handled) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    void ReportProblem() => ProblemBox.Open(this, ProblemCase.Any(StateWords()));

    // What this window is like now, for a report: the kind of place, never its name or path.
    internal string StateWords() {
        var words = new List<string> {
            ReportTexts.InFolder.Now,
            (IsFullScreen ? ReportTexts.FullScreen : WindowState == WindowState.Maximized ? ReportTexts.Maximized : ReportTexts.Windowed).Now,
            ReportTexts.Place.Format(view.Place.Kind),
        };
        if (tree.IsVisible) words.Add(ReportTexts.Tree.Now);
        if (grid.PickMode) words.Add(ReportTexts.Picking.Now);
        if (grid.SelectedCount > 0) words.Add(ReportTexts.Chosen.Format(grid.SelectedCount));
        if (OnSimilar) words.Add(ReportTexts.Similar.Now);
        return string.Join(" · ", words);
    }

    // Tab goes from the photos (or the folders' area) into the tree, and from there back to the photos. From anywhere else it
    // goes on as it does everywhere, and where a button stands in the empty page it goes to that first.
    bool TabKey(KeyEventArgs e) {
        if (tree.Keys) { LeaveTree(); return true; }
        bool photos = ReferenceEquals(e.Source, grid) || ReferenceEquals(e.Source, pane) || ReferenceEquals(e.Source, this);
        if (e.KeyModifiers != KeyModifiers.None || !photos || !tree.IsVisible || messageButton.IsEffectivelyVisible) return false;
        treeLast = true;
        tree.TakeKeys();
        return true;
    }

    void LeaveTree() {
        tree.LetKeysGo();
        treeLast = false;
        FocusPhotos();
    }

    // For the checks.
    internal FolderPane Pane => pane;
    internal FolderTree Tree => tree;
    internal AiWorkPanel AiBoxForChecks => aiBox;
    internal AddressBar Address => address;
    internal Avalonia.Controls.Grid BottomRow => bottom;
    internal DockPanel TopRow => top;
    internal StackPanel Message => message;
    internal TextBox SearchBox => search;
    internal Button SearchScopeButton => searchScopeButton;
    internal int RowsLevel => rowsLevel;
    /// <summary>How wide the bottom row's three parts are at a level, as last measured.</summary>
    internal (double Left, double Middle, double Right) LevelWidths(int level) => (levelLeft[level], levelMiddle[level], levelRight[level]);
    internal Button[] FilterButtons => filters;
    internal Button[] CollectionButtons => collections;
    internal Button SortButton => sort;
    internal Button SizeButton => size;
    internal Button SelectButton => select;
    internal Button FormatButton => formatButton;
    internal Button JobsButton => jobs;
    internal Button QueueButton => queue;
    internal Button RangeButton => rangeButton;
    internal Button TagsButton => tagsButton;
    internal void OpenTagsForChecks() => OpenTags();
    internal StackPanel? TagRowsForChecks => tagRows;
    internal void ToggleTagForChecks(string tag) => ToggleTag(tag);
    internal List<MenuEntry> CoverEntriesForChecks(Tile tile) => [.. HideEntries(tile, grid.Selected), .. CoverEntries(tile, grid.Selected)];
    internal void DeleteCoversForChecks(IReadOnlyList<long> ids) => DeleteCovers(ids);
    internal Button[] TopButtons => [treeButton, back, forward, up, refresh, formatButton, searchButton, newWindow, options];
    internal StackPanel[] BottomParts => [left, middle, right];
    internal Avalonia.Controls.Grid Center => center;
    internal TextBlock CountText => count;
    internal void SearchForChecks(string text) { BeginSearch(); search.Text = text; }
    internal void MenuForChecks(Tile? tile) => TileMenu(tile, default);
    internal void OpenTileForChecks(Tile tile) => OpenTile(tile);
}

/// <summary>
/// The folder windows that are open. A new one opens beside the one it was asked from; the program ends when the
/// last is closed. When every one of them is minimized for five seconds, the pictures in memory are let go.
/// </summary>
public static partial class FolderWindows {
    static readonly List<FolderWindow> open = new();
    static DispatcherTimer? idle;
    static bool letGo, following;
    // The pictures were let go while a large view was open, and the memory not given back yet.
    static bool memoryKept;

    public static IReadOnlyList<FolderWindow> Open_ => open;
    /// <summary>Raised when the last folder window was closed.</summary>
    public static event Action? AllClosed;

    public static FolderWindow? Open(Place place, FolderWindow? from = null) {
        var catalog = AppState.Catalog;
        if (catalog == null) return null;
        var window = new FolderWindow(catalog, place);
        Action? beside = null;
        if (from != null) {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Tiles.TileSize = from.Tiles.TileSize;
            if (from.IsFullScreen || from.IsMaximized) beside = Halves(from, window);
            if (beside == null) {
                // (The old app's 40, in the person's own sizes.)
                int aside = (int)Math.Round(40 * from.RenderScaling);
                window.Position = new PixelPoint(from.Position.X + aside, from.Position.Y + aside);
                if (from.WindowState == WindowState.Normal) { window.Width = from.Width; window.Height = from.Height; }
            }
        } else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Track(window);
        window.Show();
        beside?.Invoke();
        return window;
    }

    // A window that fills the screen and the new one share it, half and half, so both can be seen (the old app's
    // OpenAnotherWindow). Returns what puts the new one exactly beside the other once it is up.
    static Action? Halves(FolderWindow from, FolderWindow window) {
        nint handle = from.TryGetPlatformHandle()?.Handle ?? 0;
        var area = handle == 0 ? default : AlbumPlayer.Windows.WindowTools.Screen(handle).Work;
        if (area.Width <= 0 || area.Height <= 0) return null;
        from.BeOrdinary();
        int half = area.Width / 2;
        var left = area with { Right = area.Left + half };
        var right = area with { Left = area.Left + half };
        var frame = AlbumPlayer.Windows.WindowTools.UnseenFrame(handle);
        AlbumPlayer.Windows.WindowTools.PlaceSeen(handle, left, frame);
        // (Near its place from the start, so it is not seen to jump.)
        window.Position = new PixelPoint(right.Left - frame.Left, right.Top - frame.Top);
        window.Width = right.Width / from.RenderScaling;
        window.Height = right.Height / from.RenderScaling;
        return () => AlbumPlayer.Windows.WindowTools.PlaceSeen(window.TryGetPlatformHandle()?.Handle ?? 0, right, frame);
    }

    /// <summary>A window made by someone else (the first one at start) joins the list.</summary>
    public static void Track(FolderWindow window) {
        if (!following) {
            following = true;
            // A large view went into or out of full screen, came forward, closed or moved; the setting changed.
            AlbumPlayer.App.Shell.AppWindow.Rearranged += Watch;
            AppState.SettingsChanged += Watch;
            AlbumPlayer.App.Viewer.ViewerWindows.AllClosed += GiveBackIfStillUnseen;
        }
        open.Add(window);
        // A newer version found while no folder window was up is told in the first that comes.
        window.Opened += (_, _) => Dispatcher.UIThread.Post(AlbumPlayer.App.Shell.NewVersionNotice.TellIfYouCan, DispatcherPriority.Background);
        window.PropertyChanged += (_, e) => { if (e.Property == Window.WindowStateProperty) Watch(); };
    }

    internal static void Closed(FolderWindow window) {
        open.Remove(window);
        if (open.Count == 0) AllClosed?.Invoke();
        else Watch();
    }

    // Minimized, or covered by a full-screen large view, the windows show nothing: after five seconds their pictures are let
    // go, and read back from C: when a window can be seen again.
    static void Watch() {
        bool allUnseen = open.Count > 0 && open.All(Unseen);
        if (!allUnseen) { idle?.Stop(); if (letGo) WakeUp(); return; }
        if (letGo) return;
        idle ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        idle.Tick -= LetGo;
        idle.Tick += LetGo;
        // (Asked again while all stay unseen, a large view coming forward, say: the five seconds go on. Any window seen in
        // between stopped them above, so they begin again only after that.)
        if (idle.IsEnabled) return;
        idle.Start();
    }

    /// <summary>Nothing of this folder window can be seen: it is minimized, or, with the setting on, a large view in full
    /// screen covers it on the monitor it is on. A folder window on another monitor, or partly on one, or brought in front
    /// of the large view, can be seen.</summary>
    internal static bool Unseen(FolderWindow window) => window.WindowState == WindowState.Minimized || UnderFullScreenView(window);

    static bool UnderFullScreenView(FolderWindow window) {
        if (!window.IsVisible || !AppState.Settings.Get(AppSettings.LetGoUnderFullScreen)) return false;
        nint handle = window.TryGetPlatformHandle()?.Handle ?? 0;
        if (handle == 0) return false;
        // What of the window is seen (its own rectangle less the few pixels at its edges that are there for the mouse only).
        var box = AlbumPlayer.Windows.WindowTools.WindowRect(handle);
        var frame = AlbumPlayer.Windows.WindowTools.UnseenFrame(handle);
        var seen = new AlbumPlayer.Windows.WindowTools.Edges(box.Left + frame.Left, box.Top + frame.Top, box.Right - frame.Right, box.Bottom - frame.Bottom);
        if (seen.Width <= 0 || seen.Height <= 0) return false;
        foreach (var view in AlbumPlayer.App.Viewer.ViewerWindows.Open_) {
            if (!view.IsVisible || !view.IsFullScreen) continue;
            if (!view.Topmost && view.FrontNumber < window.FrontNumber) continue;   // the folder window was brought in front of it
            nint theirs = view.TryGetPlatformHandle()?.Handle ?? 0;
            if (theirs == 0) continue;
            var monitor = AlbumPlayer.Windows.WindowTools.Screen(theirs).Monitor;
            if (seen.Left >= monitor.Left && seen.Top >= monitor.Top && seen.Right <= monitor.Right && seen.Bottom <= monitor.Bottom) return true;
        }
        return false;
    }

    static void LetGo(object? sender, EventArgs e) {
        idle?.Stop();
        if (open.Count == 0 || !open.All(Unseen)) return;
        // (The window that asks about a same-name file still shows its two pictures.)
        if (open.Any(w => w.OwnedWindows.Any(inside => inside is SameNameWindow))) return;
        letGo = true;
        // While a large view is open (a video playing or paused, the moving-picture or thumbnail window too), only the
        // pictures go: collecting hard and giving the memory back to Windows would push out what the player has read ahead
        // and its scenes as well, read back from the page file while it plays. That is done once the last large view is
        // closed, if the folder windows still cannot be seen.
        memoryKept = AlbumPlayer.App.Viewer.ViewerWindows.Open_.Count > 0;
        AppState.Catalog?.LetGoOfPictures(giveBackMemory: !memoryKept);
    }

    static void GiveBackIfStillUnseen() {
        if (!letGo || !memoryKept) return;
        if (open.Count == 0 || !open.All(Unseen)) return;
        memoryKept = false;
        Catalog.GiveBackMemory();
    }

    // A window is up again: the tiles on screen take their pictures back, with nothing to be scrolled or pressed for it
    // (the old app's WakeUp).
    static void WakeUp() {
        letGo = memoryKept = false;
        foreach (var window in open) window.AskForPicturesAgain();
    }

    /// <summary>The window to bring forward when a second start hands something over.</summary>
    public static FolderWindow? Front => open.LastOrDefault(w => w.IsActive) ?? open.LastOrDefault();

    internal static void ResetForChecks() { open.Clear(); idle?.Stop(); letGo = memoryKept = false; hooked = null; leftoverTold = false; }
}
