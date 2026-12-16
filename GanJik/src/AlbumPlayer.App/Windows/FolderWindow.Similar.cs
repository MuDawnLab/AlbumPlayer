using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>
/// The similar-photo collection in the folder window: groups of the same pictures, each group starting a row of its
/// own, shown with the same tiles as any folder. Above the tiles it has a bar of its own, as in the old app (the rule
/// that no row may take room from the photos became "in principle", and the person found the old app's bar better
/// here): which folders, Find / Stop, Tidy up, the two lists, how alike, covers or originals, how "Suggested to keep"
/// is picked, and what is going on. It wraps onto a second line only when the window is narrow. The progress of a
/// search is also the bottom row's work button; the bottom row says how many groups are shown.
/// </summary>
public sealed partial class FolderWindow {
    readonly WrapPanel similarBar = new() { IsVisible = false, Margin = new Thickness(8, 5, 8, 3), ItemSpacing = 2, LineSpacing = 2 };
    readonly Button similarLook = new() { Classes = { "flat" } };
    readonly Button[] similarLists = [new() { Classes = { "flat" } }, new() { Classes = { "flat" } }];
    readonly Button[] similarLevels = [new() { Classes = { "flat" } }, new() { Classes = { "flat" } }, new() { Classes = { "flat" } }];
    readonly Button[] similarShows = [new() { Classes = { "flat" } }, new() { Classes = { "flat" } }];
    readonly Button similarFind = new() { Classes = { "flat" } };
    readonly Button similarTidy = new() { Classes = { "flat" } };
    readonly TextBlock similarRule = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0), TextDecorations = TextDecorations.Underline,
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Help) };
    readonly TextBlock similarStatus = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 560, Classes = { "subtle" } };
    readonly TextBlock similarHow = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 2, 0), Classes = { "subtle" } };
    Flyout? similarList;
    StackPanel? similarRows;

    SimilarSearch Similar => catalog.Similar;
    bool OnSimilar => view.Place.Kind == PlaceKind.Similar;

    static Control Gap() => new Border { Width = 10 };

    void SetupSimilar() {
        // The bar sits above the folders area and the tiles: the middle of the window becomes the bar and what was there.
        body.Children.Remove(center);
        var host = new DockPanel();
        DockPanel.SetDock(similarBar, Dock.Top);
        host.Children.Add(similarBar);
        host.Children.Add(center);
        Avalonia.Controls.Grid.SetColumn(host, 2);
        body.Children.Add(host);
        foreach (var control in new Control[] { similarLook, similarFind, similarTidy, Gap(), similarLists[0], similarLists[1], similarHow, similarLevels[0], similarLevels[1], similarLevels[2],
                     Gap(), similarShows[0], similarShows[1], similarRule, similarStatus })
            similarBar.Children.Add(control);
        foreach (var b in similarBar.Children.OfType<Button>()) b.VerticalAlignment = VerticalAlignment.Center;
        similarLook.Click += (_, _) => OpenSimilarList();
        similarLists[0].Click += (_, _) => ShowSimilarList(near: false);
        similarLists[1].Click += (_, _) => ShowSimilarList(near: true);
        for (int i = 0; i < 3; i++) { int level = i; similarLevels[i].Click += (_, _) => Similar.SetLevel(level); }
        similarShows[0].Click += (_, _) => { if (!Similar.ShowOriginals) return; Similar.ShowOriginals = false; Similar.ViewChanged(); };
        similarShows[1].Click += (_, _) => { if (Similar.ShowOriginals) return; Similar.ShowOriginals = true; Similar.ViewChanged(); };
        similarFind.Click += (_, _) => FindOrStop();
        similarTidy.Click += (_, _) => TidyExact();
        // How [Tidy up…] goes is changed on its right click (as in the old app).
        similarTidy.AddHandler(PointerReleasedEvent, (_, e) => {
            if (e.InitialPressMouseButton != Avalonia.Input.MouseButton.Right) return;
            e.Handled = true;
            var ways = new[] { SimilarTexts.AskEachTime, SimilarTexts.ByFolder, SimilarTexts.Automatically };
            MenuFrame.Show(similarTidy, ways.Select((w, i) => new MenuEntry(w.Now, () => { Similar.TidyWay = i; Similar.SaveSettings(); }) { Marked = Similar.TidyWay == i }).ToList());
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        ToolTip.SetShowDelay(similarRule, 150);
        // Wider or narrower: the bar's words follow (short ones in a narrow window).
        center.SizeChanged += (_, e) => { if (e.WidthChanged && OnSimilar && !gone) SimilarTexts_(); };
        Similar.Changed += SimilarStateChanged;
    }

    void TeardownSimilar() {
        Similar.Changed -= SimilarStateChanged;
        similarList?.Hide();
        similarList = null;
        similarRows = null;
    }

    void SimilarStateChanged() {
        if (gone || !OnSimilar) return;
        ShowMessage();
        Texts();
        if (similarList?.IsOpen == true) FillSimilarList();
    }

    // Opening the collection the first time shows last time's groups (from what the cache kept).
    void SimilarArrived() {
        if (!Similar.HasResult && !Similar.Busy && Similar.Folders.Count > 0) Similar.Start(quick: true);
    }

    void ShowSimilarList(bool near) {
        if (Similar.ShowNear == near) return;
        Similar.ShowNear = near;
        Similar.ViewChanged();
    }

    void FindOrStop() {
        if (Similar.Working) { Similar.StopWork = true; Texts(); return; }
        if (Similar.Busy && !Similar.QuickRunning) { Similar.Stop(); return; }
        if (Similar.Folders.Count == 0) { OpenSimilarList(); return; }
        Similar.StartFull();
    }

    /// <summary>From a folder's right-click menu: this folder is looked through and the collection opens.</summary>
    internal void FindSimilar(string folder) {
        if ((!Similar.Busy || Similar.QuickRunning) && !Similar.Working) {
            Similar.AddFolder(folder);
            Similar.StartFull();   // before the collection opens, so it doesn't show last time's result instead
        }
        Go(Place.Similar);
    }

    // ----- [Look in ▾]: the folders -----

    void OpenSimilarList() {
        using var doing = LagWatch.Doing("similar photos: the [Look in] list");
        similarRows = new StackPanel { MinWidth = 300, MaxWidth = 420 };
        similarList = new Flyout { Content = new ScrollViewer { Content = similarRows, MaxHeight = 520 }, Placement = PlacementMode.BottomEdgeAlignedLeft };
        FillSimilarList();
        similarList.ShowAt(similarLook);
    }

    void FillSimilarList() {
        if (similarRows == null) return;
        similarRows.Children.Clear();
        var s = Similar;
        bool can = !s.Busy && !s.Working;
        void Add(Control row) { row.IsEnabled = can; similarRows.Children.Add(row); }
        similarRows.Children.Add(new TextBlock { Text = SimilarTexts.LookInShort.Now, FontSize = 12.5, Classes = { "subtle" }, Margin = new Thickness(9, 6, 8, 4) });
        foreach (string folder in s.Folders.ToList()) {
            string f = folder;
            var row = Icons.Row(SimilarTexts.TakeOut.Format(PathText.NameOf(f)), () => { s.RemoveFolders(x => PathText.Same(x, f)); FillSimilarList(); Texts(); }, withMarkColumn: false);
            ToolTip.SetTip(row, f);
            Add(row);
        }
        Add(Icons.Row(SimilarTexts.AddFolder.Now, () => {
            similarList?.Hide();
            FolderPickerWindow.Choose(this, s.Folders.LastOrDefault(), path => { if (s.AddFolder(path)) Texts(); });
        }, withMarkColumn: false));
        var shelf = catalog.Model.Shelf.Where(f => !f.Hidden).Select(f => catalog.Model.PathOf(f)).OfType<string>().ToList();
        if (shelf.Count > 0) Add(Icons.Row(SimilarTexts.AddEvery.Now, () => { foreach (string p in shelf) s.AddFolder(p); FillSimilarList(); Texts(); }, withMarkColumn: false));
        if (s.Folders.Count >= 2) Add(Icons.Row(SimilarTexts.TakeOutAll.Format(s.Folders.Count), () => { s.RemoveFolders(_ => true); FillSimilarList(); Texts(); }, withMarkColumn: false));
        similarRows.Children.Add(Divider());
        Add(Icons.Row(SimilarTexts.Inside.Now, () => { s.Inside = !s.Inside; s.SaveSettings(); FillSimilarList(); }, marked: s.Inside));
        if (s.Folders.Any(f => !catalog.Model.IsKept(f)))
            similarRows.Children.Add(new TextBlock { Text = TextRules.KeepWords(SimilarTexts.NotKeptNote.Now), FontSize = 11.5, Classes = { "subtle" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(9, 2, 8, 6), LineHeight = 17 });
    }

    // ----- the words of the bar -----

    string similarWords = "";

    void SimilarTexts_() {
        bool on = OnSimilar;
        similarBar.IsVisible = on;
        similarWords = "";
        if (!on) return;
        var s = Similar;
        // Narrow (two windows side by side): shorter words, so the bar takes two lines at most.
        bool narrow = center.Bounds.Width > 0 && center.Bounds.Width < 760;
        similarLook.Content = LookLabel(narrow);
        ToolTip.SetTip(similarLook, s.Folders.Count == 0 ? SimilarTexts.ChooseFirst.Now : string.Join("\n", s.Folders));
        similarFind.Content = FindLabel();
        similarFind.Classes.Set("on", s.Busy || s.Working);
        similarFind.IsEnabled = !(s.Working && s.StopWork);
        similarTidy.Content = SimilarTexts.Tidy.Now;
        string tidyWay = (s.TidyWay switch { 1 => SimilarTexts.ByFolder, 2 => SimilarTexts.Automatically, _ => SimilarTexts.AskEachTime }).Now;
        ToolTip.SetTip(similarTidy, TextRules.KeepWords(
            SimilarTexts.TidyTip.Now + "\n" +
            L.PF("현재 방식: {0} · 오른쪽 클릭으로 정리 방식을 바꿀 수 있어요", "Current mode: {0} · Right-click to change how it tidies up", tidyWay)));
        similarTidy.IsVisible = playlistTarget == null && !s.Busy && !s.Working && !s.ShowNear && s.Exact.Count > 0;
        similarLists[0].Content = (narrow ? SimilarTexts.ExactShort : SimilarTexts.Exact).Format(s.Exact.Count);
        similarLists[1].Content = (narrow ? SimilarTexts.NearShort : SimilarTexts.Near).Format(s.Near.Count);
        similarLists[0].Classes.Set("on", !s.ShowNear);
        similarLists[1].Classes.Set("on", s.ShowNear);
        ToolTip.SetTip(similarLists[0], SavingTip(near: false));
        ToolTip.SetTip(similarLists[1], SavingTip(near: true));
        // How alike: only for nearly the same photos.
        similarHow.Text = SimilarTexts.HowAlike.Now + ":";
        similarHow.IsVisible = s.ShowNear && !narrow;
        var levels = new[] { SimilarTexts.Strict, SimilarTexts.Normal, SimilarTexts.Loose };
        for (int i = 0; i < 3; i++) {
            similarLevels[i].Content = levels[i].Now;
            similarLevels[i].IsVisible = s.ShowNear;
            similarLevels[i].Classes.Set("on", s.Level == i);
            ToolTip.SetTip(similarLevels[i], SimilarTexts.HowAlikeTip.Now);
        }
        similarShows[0].Content = (narrow ? SimilarTexts.CoversShort : SimilarTexts.ShowCovers).Now;
        similarShows[1].Content = (narrow ? SimilarTexts.OriginalsShort : SimilarTexts.ShowOriginals).Now;
        similarShows[0].Classes.Set("on", !s.ShowOriginals);
        similarShows[1].Classes.Set("on", s.ShowOriginals);
        similarRule.Text = narrow ? "ⓘ" : SimilarTexts.RuleLink.Now;
        ToolTip.SetTip(similarRule, TextRules.KeepWords(SimilarInfo.Rule(!s.ShowNear) + "\n\n" + SimilarTexts.Hint.Now));
        similarStatus.Text = s.Folders.Count == 0 ? SimilarTexts.ChooseFirst.Now : s.Phase;
        ToolTip.SetTip(similarStatus, similarStatus.Text);
        // (Narrow: what is going on is on [Find]'s tip, and the bottom row's count stays.)
        similarStatus.IsVisible = similarStatus.Text.Length > 0 && !narrow;
        ToolTip.SetTip(similarFind, similarStatus.Text.Length > 0 ? FindLabel() + "\n" + similarStatus.Text : null);
    }

    string LookLabel(bool narrow) {
        var s = Similar;
        if (s.Folders.Count == 0) return SimilarTexts.ChooseFolders.Now + "  ▾";
        if (narrow) return SimilarTexts.LookInShort.Now + "  ▾";
        string first = PathText.NameOf(s.Folders[0]);
        return SimilarTexts.LookIn.Format(s.Folders.Count == 1 ? first : SimilarTexts.FolderAndMore.Format(first, s.Folders.Count - 1)) + "  ▾";
    }

    string FindLabel() => Similar.Busy || Similar.Working ? SimilarTexts.Stop.Now : Similar.HasResult ? SimilarTexts.FindAgain.Now : SimilarTexts.Find.Now;

    void ApplySimilarLevel(int level) { }

    // The bottom row's count: groups, files and what keeping one of each frees (the bar says what is going on).
    (string Full, string Short) SimilarCount() {
        var s = Similar;
        if (s.Working && s.Phase.Length > 0) return (s.Phase, "");
        // While it looks the words stay the same (words that change many times a second would be measured again and again).
        if (s.Busy) return (SimilarTexts.Looking.Now, "");
        var groups = view.Result.Tiles.Where(t => t.Similar is { StartsGroup: true }).Select(t => t.Similar!.Group).ToList();
        if (groups.Count == 0) return ("", "");
        return (SimilarTexts.Count.Format(groups.Count, groups.Sum(g => g.Files.Count), FileTexts.Bytes(groups.Sum(g => g.Saving))), SimilarTexts.CountShort.Format(groups.Count));
    }

    string SavingTip(bool near) {
        var s = Similar;
        var groups = near ? s.Near : s.Exact;
        string head = (near ? SimilarTexts.Near : SimilarTexts.Exact).Format(groups.Count);
        if (groups.Count == 0) return head;
        return head + "\n" + SimilarTexts.Count.Format(groups.Count, groups.Sum(g => g.Files.Count), FileTexts.Bytes(groups.Sum(g => g.Saving)));
    }

    (LocalText? Title, LocalText? Body) SimilarEmpty() {
        var s = Similar;
        if (view.Query.Search.Trim().Length > 0) return (null, null);
        if (s.Busy) return (SimilarTexts.Looking, SimilarTexts.LookingBody);
        if (s.Folders.Count == 0) return (SimilarTexts.NoFolders, SimilarTexts.NoFoldersBody);
        if (!s.HasResult) return (SimilarTexts.NotYet, SimilarTexts.NotYetBody);
        return s.ShowNear ? (SimilarTexts.NoNear, SimilarTexts.NoNearBody) : (SimilarTexts.NoExact, null);
    }

    string SimilarTip(Tile tile) => tile.Similar is { } mark ? SimilarInfo.Card(mark.Group, mark.File, mark.Covers, mark.Drive) : tile.Name;

    // ----- right-click on a tile of the collection -----

    List<MenuEntry> SimilarEntries(Tile tile) {
        var entries = new List<MenuEntry>();
        if (tile.Similar is not { } mark) return entries;
        var group = mark.Group;
        var file = mark.File;
        if (group.Exact) entries.Add(new MenuEntry(SimilarTexts.KeepOnly.Now, () => KeepOnly(tile)));
        if (group.Exact || file.IsPicture && group.Files.Count(f => f.IsPicture) > 1)
            entries.Add(new MenuEntry((group.Exact ? SimilarTexts.ChooseKeep : SimilarTexts.CompareMenu).Now, () => CompareSimilar(tile)));
        entries.Add(new MenuEntry(SimilarTexts.LargeView.Now, () => OpenLargeAt(tile)));
        entries.Add(new MenuEntry(SimilarTexts.ChooseOthers.Now, () => {
            var which = new List<int>();
            for (int i = 0; i < grid.Tiles.Count; i++) if (grid.Tiles[i].Similar is { } m && ReferenceEquals(m.Group, group) && !ReferenceEquals(m.File, file)) which.Add(i);
            grid.SelectOnly(which);
        }));
        if (!group.Exact) {
            entries.Add(new MenuEntry(SimilarTexts.ThisOneDiffers.Now, () => _ = Similar.NotSame(group, file)));
            entries.Add(new MenuEntry(SimilarTexts.NotOneGroup.Now, () => _ = Similar.NotSame(group, null)));
        }
        entries.Add(MenuEntry.Divider);
        return entries;
    }

    // Opening a tile (double-click, Enter): the compare window when it can compare, otherwise the large view.
    bool SimilarOpen(Tile tile) {
        if (tile.Similar is not { } mark) return false;
        if (!mark.Group.Exact && (!mark.File.IsPicture || mark.Group.Files.Count(f => f.IsPicture) < 2)) return false;
        CompareSimilar(tile);
        return true;
    }

    // The compare window for this tile's group. Two chosen tiles of one group are the first pair.
    void CompareSimilar(Tile tile) {
        if (tile.Similar is not { } mark) return;
        var chosen = grid.Selected.Where(t => t.Similar is { } m && ReferenceEquals(m.Group, mark.Group) && m.File.IsPicture).Select(t => t.Similar!.File).Distinct().ToList();
        SimilarFile? other = !mark.Group.Exact && chosen.Count == 2 && chosen.Contains(mark.File) ? chosen.First(f => f != mark.File) : null;
        SimilarCompareWindow.Open(this, catalog, mark.Group, mark.File, other);
    }

    /// <summary>From the compare window: the large view of one of its files (from this page's tiles).</summary>
    internal void OpenSimilarLarge(SimilarFile file) {
        var tile = view.Result.Tiles.FirstOrDefault(t => t.Similar is { } m && ReferenceEquals(m.File, file));
        if (tile != null) OpenLargeAt(tile);
        else SimilarTell(CompareTexts.NotShown.Now);
    }

    internal void SimilarTell(string text, NoticeKind kind = NoticeKind.Info) {
        if (!gone) Notices.Show(new Notice(PlaceTexts.Similar.Now, text, kind) { Seconds = kind == NoticeKind.Info ? 0 : 8 });
    }

    // ----- to the Recycle Bin -----

    internal List<SimilarGroup> VisibleExactGroups() {
        if (gone || !OnSimilar || playlistTarget != null || Similar.ShowNear ||
            view.Query.Search != view.Result.Query.Search || !Equals(view.Query.Formats, view.Result.Query.Formats)) return [];
        var current = Similar.Exact.ToHashSet();
        return view.Result.Tiles.Where(t => t.Similar is { StartsGroup: true, Group.Exact: true })
            .Select(t => t.Similar!.Group).Where(current.Contains).ToList();
    }

    bool SimilarReady() {
        if (playlistTarget != null) return false;
        if (Similar.Busy) { Notices.Show(new Notice(SimilarTexts.StillLooking.Now, SimilarTexts.StillLookingBody.Now)); return false; }
        if (Similar.Working) { SimilarTell(SimilarTexts.Busy.Now); return false; }
        return true;
    }

    // Delete (or the menu): the chosen originals go, each judged in the group it is shown in. A group keeps at least one.
    async void SimilarDelete(Tile? asked) {
        try {
            var shown = TargetsOf(asked).Where(t => t.Similar != null).GroupBy(t => t.Similar!.File).Select(g => g.First()).ToList();
            var picked = shown.Select(t => t.Similar!.File).ToList();
            var groupOf = shown.ToDictionary(t => t.Similar!.File, t => t.Similar!.Group);
            if (picked.Count == 0 || !SimilarReady()) return;
            if (groupOf.Values.Distinct().Any(g => g.Files.All(picked.Contains))) {
                Warn(SimilarTexts.LeaveOne.Now, null);
                return;
            }
            string lead = SimilarTexts.AskRecycle.Format(picked.Count, FileTexts.Bytes(picked.Sum(f => f.Size)));
            var body = new List<string>();
            int covers = picked.Count(f => f.HasCover);
            if (covers > 0) {
                body.Add(SimilarTexts.AskRecycleCovers.Format(covers));
                if (picked.Any(f => f.HasCover && groupOf[f].Exact)) body.Add(SimilarTexts.AskRecycleKeepOnly.Now);
            }
            if (picked.Any(f => !groupOf[f].Exact)) body.Add(SimilarTexts.AskRecycleNear.Now);
            if (!await AskWindow.Ask(this, PlaceTexts.Similar, lead, body.Count > 0 ? string.Join("\n\n", body) : null, WorkTexts.RecycleYes.Now)) return;
            if (gone || !SimilarReady() || !Similar.TryBegin()) return;
            grid.ClearSelection();
            var gone_ = new List<SimilarFile>();
            int skipped = 0;
            string? lastError = null;
            try {
                foreach (var file in picked) {
                    if (Similar.StopWork || gone) break;
                    // (One file's problem never loses what happened to the ones before it.)
                    try {
                        var outcome = await catalog.RecycleSimilar(file, [groupOf[file]], picked, coversTo: null);
                        if (outcome.Gone) gone_.Add(file); else { skipped++; lastError = outcome.Problem; }
                    } catch (Exception problem) { ErrorLog.Quiet(problem); skipped++; lastError = problem.Message; }
                }
            } finally { Similar.End(); }
            SimilarDone(gone_, skipped, lastError, 0);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    void SimilarDone(List<SimilarFile> went, int skipped, string? lastError, int coversMoved) {
        Similar.Removed(went);
        if (gone) return;
        grid.ClearSelection();
        string text = SimilarTexts.Went.Format(went.Count);
        if (coversMoved > 0) text += " " + SimilarTexts.CoversMoved.Format(coversMoved);
        if (skipped > 0) text += " " + SimilarTexts.LeftAlone.Format(skipped);
        if (lastError != null && (went.Count == 0 || lastError == SimilarTexts.NotItsOwn.Now)) text += " " + lastError;
        SimilarTell(text, skipped > 0 ? NoticeKind.Warning : NoticeKind.Done);
    }

    // Exactly the same files: this one stays; the covers and tags of every copy move to it, then the copies go to
    // the Recycle Bin. A copy that can't go gets its covers back.
    async void KeepOnly(Tile tile) {
        try {
            if (tile.Similar is not { Group.Exact: true } mark || !SimilarReady()) return;
            var keeper = mark.File;
            var copies = mark.Group.Files.Where(f => f != keeper).ToList();
            int covers = 0, tags = 0;
            foreach (var copy in copies) { var (c, t) = catalog.RecordsOf(copy); covers += c; tags += t; }
            string lead = SimilarTexts.AskKeepOnly.Format(keeper.Name, SimilarInfo.Where(DriveTexts.OfPath(keeper.Folder, catalog.Drives, catalog.Model.Volumes), keeper.Folder), copies.Count);
            string? body = covers > 0 || tags > 0 ? SimilarTexts.AskKeepOnlyCovers.Format(covers, tags) : null;
            if (!await AskWindow.Ask(this, PlaceTexts.Similar, lead, body, WorkTexts.RecycleYes.Now)) return;
            if (!VisibleExactGroups().Contains(mark.Group)) { SimilarTell(CompareTexts.NotShown.Now); return; }
            if (gone || !SimilarReady() || !Similar.TryBegin()) return;
            var (went, skipped, error, moved) = (new List<SimilarFile>(), 0, (string?)null, 0);
            try { (skipped, error, moved) = await TidyGroup(keeper, copies, went); }
            finally { Similar.End(); }
            SimilarDone(went, skipped, error, moved);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // One group of exact copies: the keeper stays; each copy hands its covers and tags to it and goes.
    async Task<(int Skipped, string? Error, int Moved)> TidyGroup(SimilarFile keeper, List<SimilarFile> copies, List<SimilarFile> went) {
        int skipped = 0, moved = 0;
        string? error = null;
        foreach (var copy in copies) {
            // (Not stopped by the folder window closing: a choice made in the compare window still goes through.)
            if (Similar.StopWork) break;
            // The copy may go only while this very file stays (and is byte for byte the same).
            var pair = new SimilarGroup { Exact = true, Files = [keeper, copy] };
            try {
                var outcome = await catalog.RecycleSimilar(copy, [pair], [copy], coversTo: keeper);
                if (outcome.Gone) { went.Add(copy); moved += outcome.CoversMoved; } else { skipped++; error = MoreTelling(error, outcome.Problem); }
            } catch (Exception problem) { ErrorLog.Quiet(problem); skipped++; error = MoreTelling(error, problem.Message); }
        }
        return (skipped, error, moved);
    }

    // Of several reasons the last one is told, except that thumbnails nobody could tell the owner of are always told of.
    static string? MoreTelling(string? before, string? now) => before == SimilarTexts.NotItsOwn.Now ? before : now ?? before;

    /// <summary>For the compare window: one group of exact copies tidied up, no question asked (the window showed the choice).</summary>
    internal async Task<string?> SimilarTidyNow(SimilarFile keeper, List<SimilarFile> copies) {
        await SimilarTurn();
        if (!VisibleExactGroups().Any(g => g.Files.Contains(keeper) && copies.All(f => g.Files.Contains(f))))
            return CompareTexts.NotShown.Now;
        if (!Similar.TryBegin()) return SimilarTexts.Busy.Now;
        var went = new List<SimilarFile>();
        (int, string?, int) result;
        try { result = await TidyGroup(keeper, copies, went); }
        finally { Similar.End(); }
        SimilarDone(went, result.Item1, result.Item2, result.Item3);
        return null;
    }

    /// <summary>For the compare window: one photo goes while another stays; its covers move to that one, or go to the cover
    /// bin. Null when done, otherwise why not.</summary>
    internal async Task<string?> SimilarTrashNow(SimilarFile file, SimilarFile stays, bool moveCovers, bool trashCovers) {
        await SimilarTurn();
        if (!Similar.TryBegin()) return SimilarTexts.Busy.Now;
        SimilarOutcome outcome;
        // Two exact copies (in whichever list they were shown) are compared byte for byte once more before one goes.
        bool same = file.Size == stays.Size && file.Sha != null && file.Sha == stays.Sha || Similar.Exact.Any(g => g.Files.Contains(file) && g.Files.Contains(stays));
        try { outcome = await catalog.RecycleSimilar(file, [new SimilarGroup { Exact = same, Files = [stays, file] }], [file], moveCovers ? stays : null, tagsTo: stays, coversToBin: trashCovers); }
        finally { Similar.End(); }
        if (!outcome.Gone) return outcome.Problem ?? SimilarTexts.ChangedOrGone.Now;
        Similar.Removed([file]);
        return null;
    }

    // A choice of the compare window waits while a search or another tidying up runs (it is not refused).
    async Task SimilarTurn() {
        for (int waited = 0; (Similar.Busy || Similar.Working) && waited < 600_000; waited += 200) await Task.Delay(200);
    }

    // [Tidy up…]: one group at a time (the compare window asks the folder for each photo) or automatically.
    async void TidyExact() {
        try {
            if (Similar.ShowNear || !SimilarReady()) return;
            var visible = VisibleExactGroups();
            if (visible.Count == 0) { SimilarTell(CompareTexts.NotShown.Now); return; }
            int way = Similar.TidyWay;
            if (way == 0) {
                var (chosen, remember) = await ChoiceWindow.Ask(this, SimilarTexts.Tidy, SimilarTexts.HowTidy.Format(visible.Count), null, [
                    (1, SimilarTexts.ByFolder.Now, SimilarTexts.ByFolderBody.Now, true),
                    (2, SimilarTexts.Automatically.Now, SimilarTexts.AutomaticallyBody.Now, false),
                ], SimilarTexts.DontAsk.Now, CompareTexts.Cancel.Now);
                if (chosen == 0 || gone) return;
                way = chosen;
                if (remember) { Similar.TidyWay = chosen; Similar.SaveSettings(); }
            }
            if (way == 1) {
                if (VisibleExactGroups().FirstOrDefault(g => g.Files.Count > 1) is { } first) SimilarCompareWindow.Open(this, catalog, first, null, null);
            } else KeepAllSuggested();
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // Every group of exactly the same files at once: each keeps its suggested file, the copies' covers and tags move to
    // it, and the copies go to the Recycle Bin. One question for all, with the folders the copies go from.
    async void KeepAllSuggested() {
        try {
            // What is tidied is fixed now, so nothing changing meanwhile can disturb it.
            var groups = VisibleExactGroups().Where(g => g.Keep != null && g.Files.Count > 1).Select(g => (Group: g, Keeper: g.Keep!, Copies: g.Files.Skip(1).ToList())).ToList();
            if (groups.Count == 0) return;
            int copies = groups.Sum(g => g.Copies.Count), covers = groups.Sum(g => g.Copies.Sum(f => catalog.RecordsOf(f).Covers));
            long bytes = groups.Sum(g => g.Group.Saving);
            string lead = SimilarTexts.AskTidyAll.Format(groups.Count, copies, FileTexts.Bytes(bytes));
            var body = new List<string>();
            if (covers > 0) body.Add(SimilarTexts.AskTidyAllCovers.Format(covers));
            body.Add(SimilarTexts.AskTidyAllRule.Now);
            body.Add(SimilarTexts.AskTidyAllFrom.Now + "\n" + SimilarInfo.ByFolder(groups.SelectMany(g => g.Copies)));
            body.Add(SimilarTexts.AskTidyAllStay.Now + "\n" + SimilarInfo.ByFolder(groups.Select(g => g.Keeper)));
            body.Add(SimilarTexts.AskTidyAllOther.Now);
            if (!await AskWindow.Ask(this, SimilarTexts.Tidy, lead, string.Join("\n\n", body), WorkTexts.RecycleYes.Now)) return;
            if (gone || !SimilarReady() || !Similar.TryBegin()) return;
            // Another window may have tidied some of them while the question was open: those are left out.
            var stillShown = VisibleExactGroups().ToHashSet();
            groups = groups.Where(g => stillShown.Contains(g.Group)).ToList();
            var went = new List<SimilarFile>();
            int skipped = 0, moved = 0, tidied = 0, reached = 0;
            string? error = null;
            try {
                foreach (var (_, keeper, list) in groups) {
                    if (Similar.StopWork || gone) break;
                    reached++;
                    Similar.SetPhase(SimilarTexts.Tidying.Format(reached, groups.Count));
                    int before = went.Count;
                    var (s, e, m) = await TidyGroup(keeper, list, went);
                    skipped += s; moved += m; error = MoreTelling(error, e);
                    if (went.Count > before) tidied++;
                }
            } finally { Similar.End(); }
            int left = groups.Count - reached;
            Similar.SetPhase(SimilarTexts.TidiedAll.Format(tidied, went.Count) + (left > 0 ? " " + SimilarTexts.TidyStopped.Format(left) : ""));
            SimilarDone(went, skipped, error, moved);
        } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    // For the checks.
    internal Button SimilarLookButton => similarLook;
    internal WrapPanel SimilarBar => similarBar;
    internal Button[] SimilarListButtons => similarLists;
    internal Button SimilarFindButton => similarFind;
    internal Button SimilarTidyButton => similarTidy;
    internal void OpenSimilarListForChecks() => OpenSimilarList();
    internal List<MenuEntry> SimilarEntriesForChecks(Tile tile) => SimilarEntries(tile);
}
