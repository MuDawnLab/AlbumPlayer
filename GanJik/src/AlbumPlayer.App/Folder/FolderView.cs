using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using AlbumPlayer.Data;

namespace AlbumPlayer.App.Folder;

/// <summary>What a page has to say when it has no tiles.</summary>
public enum PageState { Tiles, Loading, Empty, NothingFound, OnlyOtherFormats, Missing, NoAccess, DriveGone, Locked, Problem, NoFoldersAdded, Drives }

/// <summary>
/// One folder window's page (P1): where it is, how its tiles are filtered and ordered, and the tiles themselves.
/// Gathering files, composing tiles, sorting and filtering run on a worker that can be told to stop: a new
/// request (the next letter of a search, the next place) makes the one before it stop, and only the newest
/// result ever reaches the screen. A small folder is worked out on the spot, so its page changes in the same frame.
/// </summary>
public sealed class FolderView {
    /// <summary>Sources of this many tiles or fewer are composed, sorted and filtered on the spot.</summary>
    public const int SyncLimit = 3000;

    readonly Catalog catalog;
    // The sorted tiles together with what they were made from, as one thing that is swapped whole: the worker and
    // the screen thread may both put one here, and a session must never be paired with another one's sources.
    /// <param name="Rule">What the settings said about new files made from an original when the tiles were put together
    /// (MadeShow.RuleAt), and how many of them were left out.</param>
    sealed record Made(ViewSession Session, List<FolderListing> Lists, LibraryModel Model, PlaceKind Kind, string Key, SearchScope Scope, string Rule = AppSettings.MadeAll, int Hidden = 0);

    /// <summary>How many new files made from an original this page leaves out (the settings say so): said beside the count.</summary>
    public int HiddenMade { get; private set; }

    /// <summary>The settings changed: when they say something else about the new files on this page, it is made again.</summary>
    public void SettingsChanged() {
        if (made is { } have && have.Rule != MadeShow.RuleAt(AppState.Settings, RuleKind(Place)) || !ReferenceEquals(EvenFor(Place, Query), evenShown)) Rebuild();
    }

    // A page of chosen folders follows what the settings say for a folder opened by itself, or for one with its subfolders when it shows those.
    static PlaceKind RuleKind(Place place) => place.Kind != PlaceKind.Together ? place.Kind : place.Deep ? PlaceKind.Scope : PlaceKind.Folder;

    // The chosen folders, taken in turns when the page is shuffled and the settings say so (always the same list for the same page, so the
    // order is not worked out again for nothing).
    IReadOnlyList<string>? evenOf, evenShown;
    Place? evenPlace;

    IReadOnlyList<string>? EvenFor(Place place, ViewQuery query) {
        if (place.Kind != PlaceKind.Together || query.ShuffleSeed == null || AppState.Settings.Get(AppSettings.ShuffleTogether) != AppSettings.ShuffleTurns) return null;
        if (!place.Equals(evenPlace)) { evenPlace = place; evenOf = place.Members; }
        return evenOf;
    }
    volatile Made? made;
    CancellationTokenSource? work, wholePcWork;
    string? wholePcKey;
    WholePcSearchResult? wholePcResult;
    int asked, shown;
    Place? watching;
    bool wantTop;
    string? wantTile;

    public Place Place { get; private set; } = Place.ThisPc;
    /// <summary>The shuffle a page was left with: asked when a page is gone to (not when it is read again). Null: nothing
    /// is kept of it, and the order stays as it is; 0: it was sorted; another number: its shuffle.</summary>
    public Func<Place, int?>? ShuffleOf { get; set; }
    /// <summary>The page of the files looked at shows them in the order they were looked at, the newest first (until another order is
    /// chosen there; every time it is gone to again it starts so).</summary>
    public bool RecentOrder { get; private set; } = true;
    // The files looked at, as they were when the page of them was gone to or read again: the page does not move under the person
    // while they look at its files.
    IReadOnlyList<ViewedRecord> recentShown = [];
    // When each file was last viewed, as it was when the page was loaded or sorted again (the order stays while the person looks).
    IReadOnlyDictionary<string, long> viewedAt = new Dictionary<string, long>();
    void TakeViewed() {
        var at = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in catalog.Watched.Viewed)
            if (!at.TryGetValue(record.Path, out var seen) || record.ViewedUtc > seen) at[record.Path] = record.ViewedUtc;
        viewedAt = at;
    }
    public PlaceHistory History { get; } = new();
    public ViewQuery Query { get; private set; } = ViewQuery.Plain;
    public ViewResult Result { get; private set; } = ViewResult.Empty;
    public PageState State { get; private set; } = PageState.Loading;
    /// <summary>The folders inside the page's folder (full paths), for the folders area; empty on other pages.</summary>
    public IReadOnlyList<string> Subfolders { get; private set; } = [];
    /// <summary>Folders matched by a search in the album window; empty when not searching.</summary>
    public IReadOnlyList<FoundFolder> FoundFolders { get; private set; } = [];
    public bool IsKept { get; private set; }
    /// <summary>True when a non-empty search is looking outside the current folder (all added folders or whole PC).</summary>
    public bool IsCrossFolderSearch => Query.Search.Trim().Length > 0 && Query.Scope != SearchScope.CurrentFolder;
    /// <summary>True when Whole PC search fell back to remembered folders because Everything was not running.</summary>
    public bool WholePcFallback { get; private set; }
    public bool WholePcTruncated => wholePcResult?.Truncated == true && !WholePcSearching && Query.Scope == SearchScope.WholePc;
    /// <summary>True while an asynchronous Everything query for Whole PC search is in flight.</summary>
    public bool WholePcSearching { get; private set; }
    /// <summary>True while the newest request is still being worked out.</summary>
    public bool Busy => asked != shown || WholePcSearching;
    public bool CheckingTracks { get; private set; }

    /// <summary>The tiles changed. True: the page is a new one and starts from the top (or from the tile given).</summary>
    public event Action<bool, string?>? Changed;
    public event Action? PlaceChanged;

    public FolderView(Catalog catalog) {
        this.catalog = catalog;
        catalog.ListingsChanged += ListingsChanged;
        catalog.SubtitleLinkChanged += SubtitleLinkChanged;
        catalog.ModelChanged += ModelChanged;
        catalog.ComputerChanged += ComputerChanged;
        catalog.GoingChanged += GoingChanged;
        catalog.Similar.GroupsChanged += SimilarChanged;
    }

    void SubtitleLinkChanged() {
        if (Query.NeedsSubtitles) Rebuild();
    }

    // The similar-photo groups changed. During a search the tiles stay as they are (nothing jumps under the person);
    // they change when it ends, or at once while the page is empty.
    void SimilarChanged() {
        if (Place.Kind != PlaceKind.Similar) return;
        if (catalog.Similar.Busy && Result.Tiles.Count > 0) return;
        Rebuild();
    }

    // Files are on their way to the Recycle Bin (or are not any more): the page is made again without them.
    void GoingChanged() => Rebuild();

    int computerShown = -1;

    // The whole-computer list grew or finished: the "no cover yet" page takes it in when it is done (while it is
    // still being read only the count on the button moves, so the page does not reshuffle under the person).
    void ComputerChanged() {
        if (Place.Kind != PlaceKind.Uncovered || !catalog.UncoveredUsesComputer) return;
        var state = catalog.Computer;
        // Which finished look the page shows, not how many folders it found: the same folders can hold other files.
        if (state.Running || state.Generation == computerShown) return;
        Rebuild();
    }

    public void Close() {
        catalog.ListingsChanged -= ListingsChanged;
        catalog.SubtitleLinkChanged -= SubtitleLinkChanged;
        catalog.ModelChanged -= ModelChanged;
        catalog.ComputerChanged -= ComputerChanged;
        catalog.GoingChanged -= GoingChanged;
        catalog.Similar.GroupsChanged -= SimilarChanged;
        work?.Cancel();
        wholePcWork?.Cancel();
        wholePcWork = null;
        loadingSoon?.Dispose();
        loadingSoon = null;
        StopRereading();
        Watch(null);
    }

    // ----- going places -----

    /// <summary>Goes to a place. The page that is left remembers where it was scrolled to and what it showed.</summary>
    /// <param name="volumeId">The drive the place is on, when that is known from before (-1: it is known that it has no record).</param>
    public void Go(Place place, string topTileOfLeftPage = "", long volumeId = 0) {
        if (History.Current is { } leaving) Leave(leaving, topTileOfLeftPage);
        var visit = History.Go(place);
        if (volumeId != 0) visit.VolumeId = volumeId;
        Came(visit);
        Show(visit, fresh: false);
    }

    /// <summary>How many times another place was gone to. (The place on screen in another order, filtered, read again or under
    /// another path is the same place.)</summary>
    public int Visits { get; private set; }

    void Came(PlaceHistory.Visit visit) { if (Visits == 0 || !visit.Place.Equals(Place)) Visits++; }

    /// <summary>The place on screen becomes another one without a step in the history (which tags are shown is the same place).</summary>
    public void GoInstead(Place place) => Show(History.Replace(place), fresh: false);

    /// <summary>Places have other paths now. When the page on screen is one of them it is shown at its new place, without a step in
    /// the history and where it was scrolled to (the old app's FolderRenamed and DrivesChanged). True when it was.</summary>
    public bool Follow(Func<PlaceHistory.Visit, Place> now, string topTile) {
        string before = Place.Path;
        History.Rewrite(now);
        if (History.Current is not { } visit || string.Equals(visit.Place.Path, before, StringComparison.Ordinal)) return false;
        visit.Formats = Query.Formats;
        visit.Search = Query.Search;
        visit.TopTile = topTile.StartsWith(before, StringComparison.OrdinalIgnoreCase) ? visit.Place.Path + topTile[before.Length..] : topTile;
        Show(visit, fresh: false);
        return true;
    }

    void Leave(PlaceHistory.Visit visit, string topTile) {
        visit.TopTile = topTile;
        visit.Formats = Query.Formats;
        visit.Search = Query.Search;
    }

    public bool Back(string topTile = "") {
        if (!History.CanGoBack) return false;
        if (History.Current is { } leaving) Leave(leaving, topTile);
        var visit = History.Back()!;
        Came(visit);
        Show(visit, fresh: false);
        return true;
    }

    public bool Forward(string topTile = "") {
        if (!History.CanGoForward) return false;
        if (History.Current is { } leaving) Leave(leaving, topTile);
        var visit = History.Forward()!;
        Came(visit);
        Show(visit, fresh: false);
        return true;
    }

    /// <summary>The place above: the folder a folder is in, "This PC" above a drive. Null at the top.</summary>
    public Place? Above => Place.Kind switch {
        PlaceKind.Folder or PlaceKind.Scope => PathText.Parent(Place.Path) is { } parent ? Place.Folder(parent) : Place.ThisPc,
        _ => null,
    };

    /// <summary>F5: the disk is read again, and pictures that could not be made are tried again.</summary>
    /// <param name="byPerson">False when the page only has to be made again for a setting: nothing more is asked of any disk than then.</param>
    public void Refresh(bool byPerson = true) {
        // A page made from the records alone wakes no drive, by F5 either: its pictures that could not be made are tried again
        // where they are on C: or their drive is awake.
        bool records = Place.Kind is PlaceKind.Covered or PlaceKind.Tagged or PlaceKind.CoverBin or PlaceKind.Recent;
        if (records) catalog.Tiles.RetryFailed(Result.Tiles.Where(t => t.Cover != null || catalog.Awake(t.Path)).Select(Catalog.MemoryKeyOf).ToList());
        else catalog.Tiles.RetryFailed();
        if (byPerson) { wholePcKey = null; wholePcResult = null; }
        if (History.Current is { } visit) Show(visit, fresh: true);
        // Whether an original is back from the Recycle Bin is looked at now, where its drive is awake.
        if (records && catalog.Model.AnyRecycled)
            _ = catalog.LookForRestored(catalog.Model.Items.Where(i => i.RecycledUtc != 0 && catalog.Model.PathOf(i) is { } path && catalog.Awake(path)).Select(i => i.Id).ToList());
        if (!byPerson) return;
        catalog.LookOver(Place);
        // The pages that gather the added folders: their disks are read again (and the whole computer, where that is looked through).
        if (Place.Kind is PlaceKind.Everything or PlaceKind.Uncovered) {
            rereading ??= new CancellationTokenSource();
            catalog.ReadShelfAgain(Place.Kind == PlaceKind.Uncovered, rereading.Token);
            if (Place.Kind == PlaceKind.Uncovered && catalog.UncoveredUsesComputer) catalog.ScanComputer(again: true);
        }
    }

    // The reading F5 began ends when the page is left.
    CancellationTokenSource? rereading;

    void StopRereading() {
        rereading?.Cancel();
        rereading = null;
    }

    // When the page was loaded, and when what it shows was last chosen: an original that got its first cover since then
    // stays among those without one until the page is loaded again.
    long loadedUtc, uncoveredSince;

    // The files that got another name on this page, with the name each is still sorted by (never changed once in use).
    Dictionary<string, string> namesBefore = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>This file is being given another name: its tile stays where it is, under its new one, until the page is
    /// loaded again (the old app's RenameOriginal).</summary>
    public void RenamingTogether(IReadOnlyList<(string From, string To)> plan) {
        var next = new Dictionary<string, string>(namesBefore, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in plan) next.Remove(pair.From);
        foreach (var pair in plan) next[pair.To] = namesBefore.GetValueOrDefault(pair.From, PathText.NameOf(pair.From));
        namesBefore = next;
    }

    public void Renaming(string from, string to) {
        if (PathText.Same(from, to)) return;
        var next = new Dictionary<string, string>(namesBefore, StringComparer.OrdinalIgnoreCase);
        next[to] = next.Remove(from, out string? first) ? first : PathText.NameOf(from);
        namesBefore = next;
    }

    // What came after the order was shuffled, or after the page was gone to with a shuffled one. (Read again with F5 it is the
    // same shuffle.)
    ShuffleArrivals arrivals = new(0);

    /// <summary>A drive has another letter now, or came back under another: the page on screen and those gone to before are where
    /// it is now. True when the page on screen was one of them.</summary>
    public bool FollowDrives(string topTile) {
        var drives = catalog.Model.Volumes;
        return Follow(visit => visit.VolumeId != 0 && visit.Place.HasPath && visit.Place.Path is [_, ':', ..] path && drives.Mounted(visit.VolumeId) is { } drive &&
            !string.Equals(drive.Letter, path[..1], StringComparison.OrdinalIgnoreCase) ? visit.Place with { Path = drive.Letter + path[1..] } : visit.Place, topTile);
    }

    // The drive a place is on, as the records know it: the one on its letter now, or (while no drive is on that letter) the one
    // that was seen there last.
    long VolumeOf(Place place) {
        if (!place.HasPath || place.Path is not [var letter, ':', ..]) return 0;
        var drives = catalog.Model.Volumes;
        // (A letter that only stands for a folder or a share is no drive of its own here.)
        if (drives.TryStore(letter + @":\", out var stored, throughDoors: false)) return stored.VolumeId;
        if (catalog.DriveLetters().Any(l => string.Equals(l, letter.ToString(), StringComparison.OrdinalIgnoreCase))) return 0;
        var seen = drives.Known.Where(v => string.Equals(v.LastLetter, letter.ToString(), StringComparison.OrdinalIgnoreCase)).ToList();
        return seen.Count == 1 ? seen[0].Id : 0;
    }

    void Show(PlaceHistory.Visit visit, bool fresh) {
        if (!fresh) StopRereading();
        var before = Place.Folders;
        Place = visit.Place;
        if (visit.VolumeId == 0) visit.VolumeId = VolumeOf(Place);
        // A new page starts with every format and no search; coming back to one puts it as it was left; reading the same page
        // again (F5) changes neither. All / Cover O / Cover X stays as the person chose it from folder to folder; the two
        // cover collections are a filter of their own, and leaving one brings the person's choice back. Everything always
        // shows all of it: there the three collection buttons beside it are the way to split it, and All / Cover O / Cover X
        // are not shown.
        Query = Query with { Formats = fresh ? Query.Formats : visit.Formats, Search = fresh ? Query.Search : visit.Search, Filter = FilterAt(Place) };
        // A page that was left shuffled comes back with its shuffle, one left sorted sorted.
        if (!fresh && ShuffleOf?.Invoke(Place) is { } seed) Query = Query with { ShuffleSeed = seed == 0 ? null : seed };
        TakeViewed();
        if (Place.Kind == PlaceKind.Recent) {
            recentShown = catalog.Watched.Viewed;
            if (!fresh) RecentOrder = true;
        } else recentShown = [];
        made = null;
        loadedUtc = uncoveredSince = Clock.NowUtc();
        if (namesBefore.Count > 0) namesBefore = new(StringComparer.OrdinalIgnoreCase);
        if (!fresh) arrivals = new ShuffleArrivals(loadedUtc);
        cameAt = Environment.TickCount64;
        wantTop = !fresh;
        TopAsked = false;
        wantTile = fresh || visit.TopTile.Length == 0 ? null : visit.TopTile;
        Watch(Place);
        ReadDisk(fresh, before);
        PlaceChanged?.Invoke();
        Rebuild();
    }

    CoverFilter chosenFilter = CoverFilter.All;

    CoverFilter FilterAt(Place place) => place.Kind == PlaceKind.Uncovered ? CoverFilter.Uncovered
        : place.Kind == PlaceKind.Covered ? CoverFilter.Covered : place.Kind is PlaceKind.CoverBin or PlaceKind.Everything ? CoverFilter.All : chosenFilter;

    /// <param name="before">The folders of the page that was on screen.</param>
    void ReadDisk(bool fresh, IReadOnlyList<string> before) {
        switch (Place.Kind) {
            case PlaceKind.Folder: catalog.Open(Place.Path, WorkRank.OnScreen, fresh); break;
            case PlaceKind.Scope when fresh:
                foreach (var listing in catalog.Listings.Tree(Place.Path)) catalog.Open(listing.Path, WorkRank.Soon, true);
                break;
            case PlaceKind.Scope: catalog.Open(Place.Path, WorkRank.OnScreen); break;
            // Each chosen folder as its own page would be. One more chosen reads only that one: the others were read when they came,
            // and are watched since.
            case PlaceKind.Together:
                foreach (string folder in Place.Members) {
                    if (fresh && Place.Deep) foreach (var listing in catalog.Listings.Tree(folder)) catalog.Open(listing.Path, WorkRank.Soon, true);
                    else if (fresh) catalog.Open(folder, WorkRank.OnScreen, true);
                    else if (!before.Any(f => PathText.Same(f, folder))) catalog.Open(folder, WorkRank.OnScreen);
                }
                break;
        }
    }

    // The folder on screen is watched, so a file another program adds or removes shows up by itself.
    void Watch(Place? place) {
        // Exactly what was asked for is given back: the added folders may have changed since (a collection's list
        // of folders is worked out from them), and working it out again would give back the wrong ones.
        var next = place == null ? new List<(string Path, bool Deep)>() : WatchedOf(place);
        foreach (var (path, deep) in next) catalog.WatchFolder(path, deep);
        foreach (var (path, deep) in watched) catalog.Unwatch(path, deep);
        watched = next;
        watching = place;
    }

    List<(string Path, bool Deep)> watched = new();
    /// <summary>For the checks: what this page asked to have watched.</summary>
    internal IReadOnlyList<(string Path, bool Deep)> WatchedForChecks => watched;

    List<(string Path, bool Deep)> WatchedOf(Place place) {
        var list = new List<(string, bool)>();
        var model = catalog.Model;
        switch (place.Kind) {
            case PlaceKind.Folder: list.Add((place.Path, false)); break;
            case PlaceKind.Scope: list.Add((place.Path, true)); break;
            case PlaceKind.Together: foreach (string folder in place.Members) list.Add((folder, place.Deep)); break;
            case PlaceKind.Everything or PlaceKind.Uncovered:
                foreach (var folder in model.OutermostShelf())
                    if (model.PathOf(folder) is { } path) list.Add((path, true));
                break;
        }
        return list;
    }

    // ----- how the page is filtered and ordered -----

    /// <summary>The page that is coming starts from its top because the person asked for another order, filter or search in this place.</summary>
    public bool TopAsked { get; private set; }

    /// <summary>Sort by the current names, including files renamed while this page was open.</summary>
    public void SortAgain() {
        namesBefore = new(StringComparer.OrdinalIgnoreCase);
        TakeViewed();
        TopAsked = wantTop = true;
        wantTile = null;
        Rebuild();
    }

    /// <param name="keep">The tile at the top of what is on screen: it stays there if it is still among the tiles. Null: from the top.</param>
    /// <param name="byPerson">False when the program chose it (the place it has just gone to for the person is to be shown so).</param>
    public void SetQuery(ViewQuery query, string? keep = null, bool byPerson = true) {
        if (Place.Kind is PlaceKind.Uncovered or PlaceKind.Covered or PlaceKind.CoverBin or PlaceKind.Everything) query = query with { Filter = FilterAt(Place) };
        else chosenFilter = query.Filter;
        if (query == Query) return;
        if (query.Filter != Query.Filter) uncoveredSince = Clock.NowUtc();
        if (query.ShuffleSeed != Query.ShuffleSeed) arrivals = new ShuffleArrivals(Clock.NowUtc());
        if (query.Sort == SortKind.RecentlyViewed && Query.Sort != SortKind.RecentlyViewed) TakeViewed();
        Query = query;
        TopAsked |= byPerson;
        wantTop = true;
        wantTile = keep is { Length: > 0 } ? keep : null;
        Rebuild();
    }

    /// <summary>The page of the files looked at: in the order they were looked at (on), or as the sort says.</summary>
    public void SetRecentOrder(bool on) {
        if (RecentOrder == on) return;
        RecentOrder = on;
        if (Place.Kind != PlaceKind.Recent) return;
        TopAsked = true;
        wantTop = true;
        wantTile = null;
        Rebuild();
    }

    void ListingsChanged(IReadOnlyList<string> paths) {
        bool mine = (IsCrossFolderSearch && (Query.Scope == SearchScope.AddedAll || WholePcFallback)) || Place.Kind switch {
            PlaceKind.Folder => paths.Any(p => PathText.Same(p, Place.Path)),
            PlaceKind.Scope => paths.Any(p => PathText.IsUnder(p, Place.Path)),
            PlaceKind.Together => paths.Any(p => Place.Members.Any(f => Place.Deep ? PathText.IsUnder(p, f) : PathText.Same(p, f))),
            PlaceKind.Everything or PlaceKind.Uncovered => true,
            _ => false,
        };
        if (!mine && !(Query.NeedsSubtitles && Place.Kind is PlaceKind.Covered or PlaceKind.CoverBin or PlaceKind.Tagged or PlaceKind.Recent)) return;
        Rebuild();
    }

    void ModelChanged() {
        // The added folders, the drives or the covers changed: every page may look different now. A collection
        // also watches other folders from now on.
        if (watching is { Kind: PlaceKind.Everything or PlaceKind.Uncovered }) {
            var now = WatchedOf(watching);
            if (!now.SequenceEqual(watched)) Watch(watching);
        }
        if (History.Current is { VolumeId: 0 } visit) visit.VolumeId = VolumeOf(Place);
        Rebuild();
    }

    // ----- working the page out -----

    void Rebuild() {
        IoGuard.AssertOnUi();
        using var doing = LagWatch.Doing("folder view: asking for the page");
        work?.Cancel();
        work = null;
        CheckingTracks = false;
        int request = ++asked;
        var place = Place;
        string rawSearch = Query.Search.Trim();
        bool isTagSearch = rawSearch.StartsWith('#');
        var activeScope = rawSearch.Length > 0 ? Query.Scope : SearchScope.CurrentFolder;
        bool crossFolder = activeScope != SearchScope.CurrentFolder;
        var model = catalog.Model;

        if (activeScope != SearchScope.WholePc || isTagSearch) {
            wholePcWork?.Cancel();
            wholePcWork = null;
            wholePcKey = null;
            wholePcResult = null;
            WholePcFallback = false;
            WholePcSearching = false;
        } else if (wholePcKey != rawSearch || wholePcResult == null) {
            // Start (or keep waiting for) the background Everything query for this search text.
            if (wholePcKey != rawSearch || wholePcWork == null) {
                wholePcWork?.Cancel();
                var cts = wholePcWork = new CancellationTokenSource();
                var wholePcToken = cts.Token;
                wholePcKey = rawSearch;
                wholePcResult = null;
                WholePcSearching = true;
                WholePcFallback = false;
                string searchFor = rawSearch;
                _ = Task.Run(async () => {
                    try {
                        await Task.Delay(120, wholePcToken).ConfigureAwait(false);
                        var res = catalog.SearchWholePc(searchFor, catalog.Model, wholePcToken);
                        if (wholePcToken.IsCancellationRequested) return;
                        Dispatcher.UIThread.Post(() => {
                            if (wholePcToken.IsCancellationRequested || wholePcKey != searchFor || Query.Scope != SearchScope.WholePc || Query.Search.Trim() != searchFor) return;
                            wholePcResult = res;
                            WholePcSearching = false;
                            Rebuild();
                        }, DispatcherPriority.Background);
                    } catch (OperationCanceledException) { }
                    catch (Exception problem) {
                        ErrorLog.Quiet(problem);
                        if (!wholePcToken.IsCancellationRequested) {
                            Dispatcher.UIThread.Post(() => {
                                if (wholePcToken.IsCancellationRequested || wholePcKey != searchFor) return;
                                wholePcResult = new WholePcSearchResult(false, [], []);
                                WholePcSearching = false;
                                Rebuild();
                            }, DispatcherPriority.Background);
                        }
                    }
                }, CancellationToken.None);
            }
            loadingSoon?.Dispose();
            loadingSoon = null;
            IsKept = place.HasPath && model.IsKept(place.Path);
            Subfolders = [];
            FoundFolders = [];
            Result = ViewResult.Empty;
            HiddenMade = 0;
            State = PageState.Loading;
            shown = request;
            bool topNow = wantTop;
            string? tileNow = wantTile;
            wantTop = false;
            wantTile = null;
            Changed?.Invoke(topNow, tileNow);
            TopAsked = false;
            return;
        }

        var query = Query.Filter == CoverFilter.Uncovered ? Query with { KeptSinceUtc = uncoveredSince } : Query;
        if (namesBefore.Count > 0) query = query with { NamesBefore = namesBefore };
        evenShown = crossFolder ? null : EvenFor(place, query);
        if (evenShown != null) query = query with { EvenGroups = evenShown };
        // (The old app's minSizeKb: only where the whole computer is looked through, which is where the icons are.)
        if (!crossFolder && place.Kind == PlaceKind.Uncovered && catalog.UncoveredUsesComputer && AppState.Settings.Get(AppSettings.UncoveredMinSizeKb) is > 0 and var least) query = query with { LeastBytes = least * 1024L };
        IsKept = place.HasPath && model.IsKept(place.Path);
        long loaded = loadedUtc;
        // A cross-folder search can visit every cached folder on each keystroke. Shuffle
        // still takes its arrivals snapshot on the UI thread before the worker starts.
        bool deferShelf = activeScope == SearchScope.AddedAll && query.ShuffleSeed == null;
        IReadOnlyList<string> subfolders = [];
        Func<CancellationToken, List<FoundFolder>>? folderSearch = null;
        PageState emptyState = PageState.Tiles;
        List<FolderListing> listings = deferShelf ? [] : Gather(place, model, query, activeScope, out subfolders, out folderSearch, out emptyState);
        loadingSoon?.Dispose();
        loadingSoon = null;
        // Going to a page that is still being read: the one before stays on screen for a moment, and when the new one comes
        // within it, it takes its place at once. Only a longer reading clears the tiles and says "Loading…" (the old app's Refresh).
        if (emptyState == PageState.Loading && wantTop && LoadingAfterMs - (Environment.TickCount64 - cameAt) is > 0 and var rest) {
            loadingSoon = DispatcherTimer.RunOnce(() => { loadingSoon = null; if (request == asked) Rebuild(); }, TimeSpan.FromMilliseconds(rest + 5));
            return;
        }
        IReadOnlyList<FoundFolder> foundFolders = [];
        int files = 0;
        foreach (var listing in listings) files += listing.Files.Count;
        bool top = wantTop;
        string? tile = wantTile;
        // The similar-photo collection: its groups in their own order (sorting and shuffling don't apply to them).
        var similarGroups = !crossFolder && place.Kind == PlaceKind.Similar ? catalog.Similar.Shown : null;
        bool originals = catalog.Similar.ShowOriginals;
        var drives = catalog.Drives;
        if (similarGroups != null) foreach (var group in similarGroups) files += group.Files.Count;
        // (A page made from the records alone has no folder lists to count: the covers stand for its size.)
        bool fromRecords = !crossFolder && place.Kind is PlaceKind.Covered or PlaceKind.Tagged or PlaceKind.CoverBin or PlaceKind.Recent;
        var recent = recentShown;
        if (!crossFolder && place.Kind == PlaceKind.Recent && RecentOrder) query = query with { AsGiven = true };
        if (query.Sort == SortKind.RecentlyViewed) query = query with { Viewed = viewedAt };
        var came = arrivals;
        string madeRule = MadeShow.RuleAt(AppState.Settings, crossFolder ? PlaceKind.Everything : RuleKind(place));
        int hiddenMade = 0;
        bool shuffled = query.ShuffleSeed != null && similarGroups == null;
        var changes = shuffled && !fromRecords ? came.Note(listings, catalog.IsReading, catalog.TimesRead) : [];

        var pending = new List<Tile>();
        Made? subtitlePage = null;
        ViewResult Work(CancellationToken stop) {
            if (deferShelf)
                listings = Gather(place, model, query, activeScope, out subfolders, out folderSearch, out emptyState, stop);
            if (folderSearch != null) {
                foundFolders = folderSearch(stop);
                stop.ThrowIfCancellationRequested();
                subfolders = foundFolders.Select(f => f.Path).ToList();
            }
            if (similarGroups != null) return SimilarPage(similarGroups, originals, model, drives, query, stop);
            // The session (the sorted order) is kept while the files and the records are the same ones.
            var have = made;
            if (have == null || have.Rule != madeRule || !SameBasis(have, listings, model, place, activeScope)) {
                var tiles = crossFolder ? TileComposer.Compose(listings, model, stop) : place.Kind switch {
                    PlaceKind.Covered => CoverTiles(model, loaded),
                    PlaceKind.Tagged => catalog.TaggedTiles(model, place.Tags),
                    PlaceKind.CoverBin => catalog.BinTiles(model),
                    PlaceKind.Recent => catalog.RecentTiles(model, recent),
                    _ => TileComposer.Compose(listings, model, stop),
                };
                // New files made from an original that the settings leave out of this kind of page (from the records in
                // memory; with none made, or all shown, nothing is looked at).
                int left = MadeShow.Filter(tiles, model, madeRule);
                made = have = new Made(new ViewSession(tiles), listings, model, place.Kind, place.Path, activeScope, madeRule, left);
            }
            hiddenMade = have.Hidden;
            var asks = !shuffled ? query : query with { Arrived = fromRecords ? came.In(have.Session.Source) : came.In(changes, query.NamesBefore, stop) };
            if (asks.NeedsSubtitles) {
                subtitlePage = have;
                asks = asks with { Subtitles = catalog.SubtitleIndex(have.Session.Source, pending, stop) };
            }
            lock (have) return have.Session.Apply(asks, stop);
        }

        void Done(ViewResult result, bool checking = false) {
            if (request != asked) return;
            CheckingTracks = checking;
            using var showing = LagWatch.Doing("folder view: page ready");
            Subfolders = subfolders;
            FoundFolders = foundFolders;
            shown = request;
            // An original that is being sent to the Recycle Bin has left the page already (it comes back if it can't go).
            if (catalog.AnyGoing && result.Tiles.Any(t => catalog.IsGoing(t.Path)))
                result = new ViewResult {
                    Tiles = result.Tiles.Where(t => !catalog.IsGoing(t.Path)).ToList(), BeforeFormats = result.BeforeFormats, InSource = result.InSource,
                    Formats = result.Formats, Query = result.Query,
                };
            Result = result;
            HiddenMade = similarGroups == null ? hiddenMade : 0;
            State = result.Tiles.Count > 0 ? PageState.Tiles
                : emptyState != PageState.Tiles ? emptyState
                : result.InSource == 0 && !(query.Search.Trim().Length > 0 && (place.IsFolder || crossFolder || FoundFolders.Count > 0)) ? PageState.Empty
                : result.BeforeFormats > 0 ? PageState.OnlyOtherFormats
                : PageState.NothingFound;
            wantTop = false;
            wantTile = null;
            Changed?.Invoke(top, tile);
            top = false;
            tile = null;
            TopAsked = false;
        }

        if (!deferShelf && !query.NeedsSubtitles && folderSearch == null && (files <= SyncLimit && !fromRecords || fromRecords && model.CoverCount + model.ItemCount <= SyncLimit)) {
            Done(Work(CancellationToken.None));
            return;
        }
        var stopper = work = new CancellationTokenSource();
        var token = stopper.Token;
        // One request at a time works on the session: the one before was told to stop and this one waits its turn.
        var previous = running;
        running = Task.Run(async () => {
            try { await previous.ConfigureAwait(false); } catch (Exception) { }
            if (token.IsCancellationRequested) return;
            try {
                var result = Work(token);
                Dispatcher.UIThread.Post(() => Done(result, pending.Count > 0), DispatcherPriority.Background);
                if (pending.Count == 0 || subtitlePage == null) return;

                // Show sidecars immediately. Probe the remaining videos one by one and publish immutable batches.
                var dates = new Dictionary<string, SubtitleDates>(result.Query.Subtitles!, StringComparer.Ordinal);
                long published = Environment.TickCount64;
                bool changed = false;
                for (int i = 0; i < pending.Count; i++) {
                    token.ThrowIfCancellationRequested();
                    var candidate = pending[i];
                    if (await catalog.CheckForTrack(candidate, token).ConfigureAwait(false)) {
                        dates[candidate.Path] = default;
                        changed = true;
                    }
                    bool more = i + 1 < pending.Count;
                    if (more && (!changed || Environment.TickCount64 - published < 500)) continue;
                    ViewResult batch;
                    lock (subtitlePage) batch = subtitlePage.Session.Apply(result.Query with {
                        Subtitles = new Dictionary<string, SubtitleDates>(dates, StringComparer.Ordinal)
                    }, token);
                    Dispatcher.UIThread.Post(() => Done(batch, more), DispatcherPriority.Background);
                    published = Environment.TickCount64;
                    changed = false;
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception problem) { ErrorLog.Quiet(problem); return; }
        }, CancellationToken.None);
    }

    Task running = Task.CompletedTask;

    const int LoadingAfterMs = 150;
    IDisposable? loadingSoon;
    long cameAt;   // when the place on screen was gone to

    static bool SameBasis(Made was, List<FolderListing> listings, LibraryModel model, Place place, SearchScope activeScope) {
        // (Two pages of tags are made of the same records and no folder lists: only their tags tell them apart.)
        if (was.Scope != activeScope || was.Kind != place.Kind || !string.Equals(was.Key, place.Path, StringComparison.OrdinalIgnoreCase)) return false;
        if (!ReferenceEquals(was.Model, model) || was.Lists.Count != listings.Count) return false;
        for (int i = 0; i < listings.Count; i++) if (!ReferenceEquals(was.Lists[i], listings[i])) return false;
        return true;
    }

    // The folder lists a place is made of, from memory only. Also says what the page is when it has no files.
    List<FolderListing> Gather(Place place, LibraryModel model, ViewQuery query, SearchScope activeScope, out IReadOnlyList<string> subfolders, out Func<CancellationToken, List<FoundFolder>>? folderSearch, out PageState empty, CancellationToken cancellation = default) {
        var lists = new List<FolderListing>();
        subfolders = [];
        folderSearch = null;
        empty = PageState.Tiles;
        string rawSearch = query.Search.Trim();
        var searchTerms = rawSearch.Length > 0 && !rawSearch.StartsWith('#') ? FolderSearch.Parse(rawSearch) : default;
        if (activeScope == SearchScope.AddedAll) {
            foreach (var folder in model.OutermostShelf(forUncovered: false)) {
                if (folder.Hidden) continue;
                string? root = model.PathOf(folder);
                if (root != null) lists.AddRange(catalog.Listings.Tree(root, stop: cancellation));
            }
            if (model.Shelf.IsEmpty && lists.Count == 0) empty = PageState.NoFoldersAdded;
            else if (lists.Count == 0 && !catalog.RestLoaded) empty = PageState.Loading;
            if (!searchTerms.IsEmpty) {
                folderSearch = stop => SearchFolders(Place.Everything, model, query, searchTerms, stop, lists);
            }
            return lists;
        }
        if (activeScope == SearchScope.WholePc) {
            if (rawSearch.StartsWith('#')) {
                WholePcFallback = false;
                GatherAllRemembered(lists);
                return lists;
            }
            if (wholePcResult is { UsedEverything: true } ev) {
                WholePcFallback = false;
                lists = ev.Listings;
                if (!searchTerms.IsEmpty && ev.Folders.Count > 0) {
                    folderSearch = stop => SortFoundFolders(ev.Folders.ToList(), query);
                }
                return lists;
            }
            // Fallback when Everything is not running: search every remembered folder in memory without waking drives.
            WholePcFallback = true;
            GatherAllRemembered(lists);
            if (!searchTerms.IsEmpty) {
                folderSearch = stop => SearchWholePcRememberedFolders(model, query, searchTerms, stop);
            }
            return lists;
        }
        switch (place.Kind) {
            case PlaceKind.Folder: {
                var listing = catalog.Listings.Find(place.Path);
                var problem = catalog.ProblemOf(place.Path);
                if (listing != null) {
                    lists.Add(listing);
                    if (searchTerms.IsEmpty) {
                        // The folders follow the sort by date and the direction of the sort by name, as in File Explorer (the old app's
                        // Subfolders); whatever else the files are sorted by, the folders are by name.
                        IEnumerable<SubfolderEntry> inside = listing.Folders.Where(f => !f.Hidden && !f.System);
                        if (query.Sort == SortKind.Modified) inside = inside.OrderBy(f => f.ModifiedFt);
                        if (query.Descending && (query.Sort is SortKind.Modified or SortKind.Name)) inside = inside.Reverse();
                        subfolders = inside.Select(f => PathText.Join(listing.Path, f.Name)).ToList();
                    }
                    // What was remembered stays on screen while the drive is away; only its being unreachable is said.
                    if (listing.Files.Count == 0 && problem != FolderProblem.None) empty = StateOf(problem);
                } else empty = problem == FolderProblem.None ? PageState.Loading : StateOf(problem);
                break;
            }
            case PlaceKind.Scope:
                lists = catalog.Listings.Tree(place.Path);
                if (lists.Count == 0) empty = catalog.ProblemOf(place.Path) is var p && p != FolderProblem.None ? StateOf(p) : PageState.Loading;
                break;
            case PlaceKind.Together: {
                // Each chosen folder as it is remembered, the same way as [Everything] gathers the added folders. One that is chosen twice
                // (it is inside another chosen one) is taken once.
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool reading = false;
                var problem = FolderProblem.None;
                foreach (string folder in place.Members) {
                    var found = place.Deep ? catalog.Listings.Tree(folder) : catalog.Listings.Find(folder) is { } one ? [one] : new List<FolderListing>();
                    foreach (var listing in found) if (taken.Add(PathText.TrimEnd(listing.Path))) lists.Add(listing);
                    if (found.Count > 0) continue;
                    var now = catalog.ProblemOf(folder);
                    if (now == FolderProblem.None) reading = true;
                    else if (problem == FolderProblem.None) problem = now;
                }
                if (reading && lists.All(l => l.Files.Count == 0)) empty = PageState.Loading;
                else if (lists.Count == 0 && problem != FolderProblem.None) empty = StateOf(problem);
                break;
            }
            case PlaceKind.Everything or PlaceKind.Uncovered:
                foreach (var folder in model.OutermostShelf(forUncovered: place.Kind == PlaceKind.Uncovered)) {
                    if (folder.Hidden) continue;
                    string? root = model.PathOf(folder);
                    if (root != null) lists.AddRange(catalog.Listings.Tree(root));
                }
                // The added folder nearest above a folder decides for it: one taken out of "no cover yet" stays out
                // although the folder around it is in.
                if (place.Kind == PlaceKind.Uncovered && model.Shelf.Any(f => f.OffUncovered))
                    lists.RemoveAll(listing => model.ShelfFor(listing.Path)?.OffUncovered == true);
                bool computer = place.Kind == PlaceKind.Uncovered && catalog.UncoveredUsesComputer;
                if (computer) {
                    // The whole computer: what was found outside the added folders joins what is remembered of them.
                    catalog.ScanComputer();
                    computerShown = catalog.Computer.Generation;
                    lists.AddRange(catalog.ComputerListings());
                    if (lists.Count == 0 && catalog.Computer.Running) empty = PageState.Loading;
                } else if (model.Shelf.IsEmpty && lists.Count == 0) empty = PageState.NoFoldersAdded;
                else if (lists.Count == 0 && !catalog.RestLoaded) empty = PageState.Loading;
                break;
            case PlaceKind.ThisPc:
                subfolders = catalog.DriveLetters().Select(letter => letter + @":\").ToList();
                empty = PageState.Drives;
                break;
        }
        if (!searchTerms.IsEmpty && place.Kind is PlaceKind.Folder or PlaceKind.Scope or PlaceKind.Together or PlaceKind.Everything or PlaceKind.Uncovered) {
            folderSearch = stop => SearchFolders(place, model, query, searchTerms, stop);
        }
        return lists;
    }

    // Searches all deep folders under the current place from memory only (never wakes a sleeping drive), including
    // remembered folders on unplugged drives (188 &).
    List<FoundFolder> SearchFolders(Place place, LibraryModel model, ViewQuery query, SearchTerms terms, CancellationToken stop, List<FolderListing>? gathered = null) {
        var found = new List<FoundFolder>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var drives = catalog.Drives;
        var volumes = model.Volumes;
        bool forUncovered = place.Kind == PlaceKind.Uncovered;
        bool anyOff = forUncovered && model.Shelf.Any(f => f.OffUncovered);

        void AddConnected(string path, string name, long modifiedFt) {
            stop.ThrowIfCancellationRequested();
            string clean = PathText.TrimEnd(path);
            if (clean.Length == 0 || PathText.IsRoot(clean) || !terms.Matches(name)) return;
            if (anyOff && model.ShelfFor(clean)?.OffUncovered == true) return;
            if (!seen.Add(clean)) return;
            string driveName = DriveTexts.OfPath(clean, drives, volumes);
            string driveKey = FolderSearch.DriveKeyOf(clean, volumes);
            found.Add(new FoundFolder(clean, name, driveKey, driveName, FolderSearch.LocationOf(clean, driveName), modifiedFt, Offline: false));
        }

        void Children(List<FolderListing> folders) {
            foreach (var listing in folders) {
                stop.ThrowIfCancellationRequested();
                if (anyOff && model.ShelfFor(listing.Path)?.OffUncovered == true) continue;
                foreach (var sub in listing.Folders) {
                    if (sub.Hidden || sub.System || sub.Link) continue;
                    AddConnected(PathText.Join(listing.Path, sub.Name), sub.Name, sub.ModifiedFt);
                }
            }
        }

        switch (place.Kind) {
            case PlaceKind.Folder or PlaceKind.Scope:
                Children(catalog.Listings.Tree(place.Path, stop: stop));
                break;
            case PlaceKind.Together:
                foreach (string member in place.Members) Children(catalog.Listings.Tree(member, stop: stop));
                break;
            case PlaceKind.Everything or PlaceKind.Uncovered: {
                foreach (var shelf in model.OutermostShelf(forUncovered)) {
                    if (shelf.Hidden) continue;
                    if (model.PathOf(shelf) is { } root) {
                        AddConnected(root, PathText.NameOf(root), 0);
                        if (gathered == null) Children(catalog.Listings.Tree(root, stop: stop));
                    }
                }
                if (gathered != null) Children(gathered);
                // Remembered folders on unplugged drives (never touches a disk).
                var seenOffline = new HashSet<StoredPath>();
                void AddOffline(StoredPath stored, long modifiedFt) {
                    stop.ThrowIfCancellationRequested();
                    if (!seenOffline.Add(stored)) return;
                    if (anyOff && model.ShelfFor(stored)?.OffUncovered == true) return;
                    string name = stored.Name;
                    if (name.Length == 0 || !terms.Matches(name)) return;
                    string full = FolderSearch.OfflineFullPath(stored, volumes);
                    string driveName = FolderSearch.OfflineDriveName(stored, volumes);
                    string driveKey = FolderSearch.DriveKeyOf(full, volumes, stored);
                    found.Add(new FoundFolder(full, name, driveKey, driveName, FolderSearch.LocationOf(full, driveName), modifiedFt, Offline: true, Stored: stored));
                }
                foreach (var shelf in model.Shelf) {
                    if (shelf.Hidden || (forUncovered && shelf.OffUncovered)) continue;
                    if (model.PathOf(shelf) != null) continue;
                    AddOffline(shelf.Place, 0);
                    foreach (var (stored, modFt) in catalog.RememberedFoldersOf(shelf.Id)) AddOffline(stored, modFt);
                }
                if (forUncovered && catalog.UncoveredUsesComputer) {
                    foreach (var listing in catalog.ComputerListings()) {
                        AddConnected(listing.Path, PathText.NameOf(listing.Path), 0);
                        foreach (var sub in listing.Folders) {
                            if (sub.Hidden || sub.System || sub.Link) continue;
                            AddConnected(PathText.Join(listing.Path, sub.Name), sub.Name, sub.ModifiedFt);
                        }
                    }
                }
                break;
            }
        }

        return SortFoundFolders(found, query);
    }

    void GatherAllRemembered(List<FolderListing> lists) {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var listing in catalog.Listings.All)
            if (seen.Add(PathText.TrimEnd(listing.Path))) lists.Add(listing);
        foreach (var listing in catalog.ComputerListings())
            if (seen.Add(PathText.TrimEnd(listing.Path))) lists.Add(listing);
    }

    List<FoundFolder> SearchWholePcRememberedFolders(LibraryModel model, ViewQuery query, SearchTerms terms, CancellationToken stop) {
        var found = SearchFolders(Place.Everything, model, query, terms, stop);
        var seen = new HashSet<string>(found.Where(f => !f.Offline).Select(f => PathText.TrimEnd(f.Path)), StringComparer.OrdinalIgnoreCase);
        var drives = catalog.Drives;
        var volumes = model.Volumes;

        void AddConnected(string path, string name, long modifiedFt) {
            stop.ThrowIfCancellationRequested();
            string clean = PathText.TrimEnd(path);
            if (clean.Length == 0 || PathText.IsRoot(clean) || !terms.Matches(name)) return;
            if (!seen.Add(clean)) return;
            string driveName = DriveTexts.OfPath(clean, drives, volumes);
            string driveKey = FolderSearch.DriveKeyOf(clean, volumes);
            found.Add(new FoundFolder(clean, name, driveKey, driveName, FolderSearch.LocationOf(clean, driveName), modifiedFt, Offline: false));
        }

        void ScanListing(FolderListing listing) {
            AddConnected(listing.Path, PathText.NameOf(listing.Path), 0);
            foreach (var sub in listing.Folders) {
                if (sub.Hidden || sub.System || sub.Link) continue;
                AddConnected(PathText.Join(listing.Path, sub.Name), sub.Name, sub.ModifiedFt);
            }
        }

        foreach (var listing in catalog.Listings.All) ScanListing(listing);
        foreach (var listing in catalog.ComputerListings()) ScanListing(listing);
        return SortFoundFolders(found, query);
    }

    static List<FoundFolder> SortFoundFolders(List<FoundFolder> found, ViewQuery query) {
        if (found.Count > 1) {
            if (query.Sort == SortKind.Relevance && !string.IsNullOrWhiteSpace(query.Search)) {
                string qText = query.Search.Trim();
                if (qText.StartsWith('#')) qText = qText[1..].Trim();
                var terms = FolderSearch.Parse(qText);
                if (!terms.IsEmpty) {
                    long nowUtcFt = DateTime.UtcNow.ToFileTimeUtc();
                    var scores = new Dictionary<FoundFolder, double>(found.Count, ReferenceEqualityComparer.Instance);
                    foreach (var f in found)
                        scores[f] = FolderSearch.Score(f.Name, null, f.Offline ? 0 : f.ModifiedFt, nowUtcFt, terms);
                    bool descRel = query.Descending;
                    found.Sort((a, b) => {
                        int byOnline = a.Offline.CompareTo(b.Offline);
                        if (byOnline != 0) return byOnline;
                        int byScore = descRel ? scores[b].CompareTo(scores[a]) : scores[a].CompareTo(scores[b]);
                        if (byScore != 0) return byScore;
                        int byName = NaturalNameComparer.Compare(a.Name, b.Name);
                        if (byName != 0) return byName;
                        int byDrive = NaturalNameComparer.Compare(a.DriveName, b.DriveName);
                        return byDrive != 0 ? byDrive : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
                    });
                    return found;
                }
            }
            bool byDate = query.Sort == SortKind.Modified;
            bool desc = query.Descending && (query.Sort is SortKind.Modified or SortKind.Name);
            found.Sort((a, b) => {
                int byOnline = a.Offline.CompareTo(b.Offline);
                if (byOnline != 0) return byOnline;
                int primary = byDate ? a.ModifiedFt.CompareTo(b.ModifiedFt) : NaturalNameComparer.Compare(a.Name, b.Name);
                if (primary != 0) return desc ? -primary : primary;
                int byName = NaturalNameComparer.Compare(a.Name, b.Name);
                if (byName != 0) return byName;
                int byDrive = NaturalNameComparer.Compare(a.DriveName, b.DriveName);
                return byDrive != 0 ? byDrive : StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path);
            });
        }
        return found;
    }

    static PageState StateOf(FolderProblem problem) => problem switch {
        FolderProblem.Missing => PageState.Missing, FolderProblem.NoAccess => PageState.NoAccess,
        FolderProblem.DriveGone => PageState.DriveGone, FolderProblem.Locked => PageState.Locked, _ => PageState.Problem,
    };

    // The similar-photo collection: one tile per file (its first cover, or the original when "Show originals" is chosen
    // or it has none), each group starting a row of its own. A search or a format shows the groups that hold a match, whole.
    static ViewResult SimilarPage(IReadOnlyList<SimilarGroup> groups, bool originals, LibraryModel model, IReadOnlyList<MountedVolume> drives, ViewQuery query, CancellationToken stop) {
        ItemRecord? ItemOf(SimilarFile f) => model.Volumes.TryStore(f.Path, out var place) ? model.ItemAt(place, f.CaseExact) : null;
        IReadOnlyList<string> TagsOf(SimilarFile f) => ItemOf(f) is { } item ? model.Tags.Of(item.Id) : [];
        var searched = SimilarGroups.Filter(groups, query.Search, null, TagsOf);
        var formats = new Dictionary<string, int>(StringComparer.Ordinal);
        int before = 0, inSource = 0;
        foreach (var group in groups) inSource += group.Files.Count;
        foreach (var file in searched.SelectMany(g => g.Files)) { before++; string f = FileKinds.FormatOf(file.Name); formats[f] = formats.GetValueOrDefault(f) + 1; }
        var shown = query.HasFormats ? SimilarGroups.Filter(searched, "", query.Formats, TagsOf) : searched;
        var tiles = new List<Tile>();
        int family = 0, number = 0;
        foreach (var group in shown) {
            stop.ThrowIfCancellationRequested();
            number++;
            for (int i = 0; i < group.Files.Count; i++) {
                var f = group.Files[i];
                var item = ItemOf(f);
                var covers = item != null ? model.ShownCoversOf(item.Id) : [];
                var cover = !originals && covers.Count > 0 ? covers[0] : null;
                var entry = new FileEntry { Name = f.Name, Size = f.Size, ModifiedFt = f.ModifiedFt, CreatedFt = f.CreatedFt, FileId = f.FileId, Kind = f.Kind, Width = f.Width, Height = f.Height };
                // Which drive it is on, from the drives the app already knows (two copies often sit in folders of the same name on two drives, 196).
                string drive = DriveTexts.OfPath(f.Folder, drives, model.Volumes);
                tiles.Add(new Tile {
                    Folder = f.Folder, File = entry, Cover = cover, CoverNumber = cover != null ? 1 : 0, CoverCount = cover != null ? covers.Count : 0,
                    ItemId = item?.Id ?? 0, Family = ++family, CaseExact = f.CaseExact, Tags = item != null ? model.Tags.Of(item.Id) : [],
                    Similar = new SimilarMark(group, f, number, i == 0, i == 0, SimilarInfo.TileLines(group, f, covers.Count, drive), covers.Count, drive),
                });
            }
        }
        return new ViewResult { Tiles = tiles, BeforeFormats = before, InSource = inSource, Formats = formats, Query = query };
    }

    // Every cover, from the records alone: the covers are on C:, so this page needs no folder list and no drive.
    // The covers of an original that is in the Recycle Bin are here too, as in the old app (Store.SavedCovers); those of one
    // that was sent there while the page is on screen leave it, and are here again when it is loaded anew (RemoveTiles there).
    static List<Tile> CoverTiles(LibraryModel model, long loadedUtc) {
        var tiles = new List<Tile>();
        int family = 0;
        foreach (var item in model.Items.OrderBy(i => i.Id)) {
            if (item.RecycledUtc != 0 && item.RecycledUtc >= loadedUtc) continue;
            var covers = model.ShownCoversOf(item.Id);
            if (covers.Count == 0) continue;
            family++;
            // (Never the path itself while it is in the bin: a file that is there now is another one, and must not be opened for it.)
            string? full = item.RecycledUtc != 0 ? "?:" + item.Place.Path : model.Volumes.FullPath(item.Place);
            // A drive that is not plugged in: the path is shown under the letter it last had.
            if (full == null) {
                string letter = model.Volumes.Find(item.Place.VolumeId)?.LastLetter ?? "";
                full = (letter.Length > 0 ? letter : "?") + ":" + item.Place.Path;
            }
            string folder = PathText.Parent(full) ?? full;
            var file = new FileEntry {
                Name = PathText.NameOf(full), Size = item.Size, ModifiedFt = item.ModifiedFt, CreatedFt = item.CreatedFt, FileId = item.FileId,
                Kind = (MediaKind)(int)item.Kind, Width = item.Width, Height = item.Height,
            };
            var tags = model.Tags.Of(item.Id);
            for (int i = 0; i < covers.Count; i++)
                tiles.Add(new Tile { Folder = folder, File = file, Cover = covers[i], CoverNumber = i + 1, CoverCount = covers.Count, ItemId = item.Id, Family = family, CaseExact = item.CaseExact, Tags = tags });
        }
        return tiles;
    }
}
