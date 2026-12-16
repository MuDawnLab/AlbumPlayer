namespace AlbumPlayer.Tests;

public class FileKindsTests {
    [Theory]
    [InlineData("a.jpg", MediaKind.Photo)]
    [InlineData("A.JPEG", MediaKind.Photo)]
    [InlineData("iphone.HEIC", MediaKind.Photo)]
    [InlineData("x.avif", MediaKind.Photo)]
    [InlineData("meme.gif", MediaKind.Animation)]
    [InlineData("clip.MP4", MediaKind.Video)]
    [InlineData("film.mkv", MediaKind.Video)]
    [InlineData("film.ko.srt", MediaKind.Subtitle)]
    [InlineData("notes.txt", MediaKind.Other)]
    [InlineData("no extension", MediaKind.Other)]
    [InlineData(".jpg", MediaKind.Other)]   // a name that is only an extension is a hidden-style file, not a photo
    [InlineData("ends.", MediaKind.Other)]
    public void A_file_is_told_from_its_name(string name, MediaKind kind) {
        Assert.Equal(kind, FileKinds.Of(name));
    }

    [Fact]
    public void The_lists_are_the_old_apps() {
        Assert.Equal(12, FileKinds.PhotoExtensions.Count);
        Assert.Equal(13, FileKinds.VideoExtensions.Count);
        Assert.Equal(6, FileKinds.SubtitleExtensions.Count);
        Assert.True(FileKinds.UsesFfmpeg("a.heic") && FileKinds.UsesFfmpeg("a.HEIF") && FileKinds.UsesFfmpeg("a.avif"));
        Assert.False(FileKinds.UsesFfmpeg("a.jpg"));
    }

    [Fact]
    public void Formats_are_named_the_way_the_format_list_shows_them() {
        Assert.Equal("JPG", FileKinds.FormatOf("a.jpeg"));
        Assert.Equal("JPG", FileKinds.FormatOf("a.JFIF"));
        Assert.Equal("TIF", FileKinds.FormatOf("a.tiff"));
        Assert.Equal("PNG", FileKinds.FormatOf("a.png"));
        Assert.Equal("MP4", FileKinds.FormatOf("clip.mp4"));
        Assert.Equal("", FileKinds.FormatOf("none"));
        Assert.Same(FileKinds.FormatOf("x.png"), FileKinds.FormatOf("y.PNG"));   // one shared name, however many files
        Assert.True(FileKinds.FormatIsVideo("MP4"));
        Assert.False(FileKinds.FormatIsVideo("JPG"));
    }

    [Fact]
    public void Names_sort_the_way_file_explorer_sorts_them() {
        string[] names = ["a10.jpg", "a2.jpg", "A1.jpg", "b.jpg", "a02.jpg", "가.jpg", "10.jpg", "9.jpg", "a.jpg"];
        var sorted = names.Order(NaturalNameComparer.Instance).ToArray();
        Assert.Equal(["9.jpg", "10.jpg", "a.jpg", "A1.jpg", "a02.jpg", "a2.jpg", "a10.jpg", "b.jpg", "가.jpg"], sorted);
        Assert.Equal(0, NaturalNameComparer.Instance.Compare("same", "same"));
        Assert.True(NaturalNameComparer.Instance.Compare("img_99999999999999999999.jpg", "img_100000000000000000000.jpg") < 0);   // longer than any number type
        // The same order whichever way round they come: sorting never depends on where the two started.
        Assert.Equal(-NaturalNameComparer.Instance.Compare("A.jpg", "a.jpg"), NaturalNameComparer.Instance.Compare("a.jpg", "A.jpg"));
        Assert.NotEqual(0, NaturalNameComparer.Instance.Compare("A.jpg", "a.jpg"));
    }
}

public class PathTextTests {
    [Fact]
    public void Paths_are_joined_and_taken_apart_as_text() {
        Assert.Equal(@"E:\a.jpg", PathText.Join(@"E:\", "a.jpg"));
        Assert.Equal(@"E:\Photos\a.jpg", PathText.Join(@"E:\Photos", "a.jpg"));
        Assert.Equal(@"E:\Photos", PathText.Parent(@"E:\Photos\Trip"));
        Assert.Equal(@"E:\", PathText.Parent(@"E:\Photos"));
        Assert.Null(PathText.Parent(@"E:\"));
        Assert.Null(PathText.Parent(@"\\nas\share"));
        Assert.Equal(@"\\nas\share", PathText.Parent(@"\\nas\share\a"));
        Assert.Equal("Trip", PathText.NameOf(@"E:\Photos\Trip\"));
        Assert.Equal("E:", PathText.NameOf(@"E:\"));
        Assert.Equal(@"E:\", PathText.TrimEnd(@"E:"));
        Assert.Equal(@"E:\Photos", PathText.TrimEnd(@"E:\Photos\\"));
        Assert.True(PathText.IsRoot(@"C:\") && PathText.IsRoot(@"\\nas\share") && !PathText.IsRoot(@"C:\a"));
    }

    [Fact]
    public void Inside_means_the_folder_itself_or_below_it_never_a_name_that_only_starts_the_same() {
        Assert.True(PathText.IsUnder(@"E:\Photos", @"E:\Photos"));
        Assert.True(PathText.IsUnder(@"E:\photos\Trip\a.jpg", @"E:\Photos\"));
        Assert.False(PathText.IsUnder(@"E:\Photos2", @"E:\Photos"));
        Assert.True(PathText.IsUnder(@"E:\anything", @"E:\"));
        Assert.False(PathText.IsUnder(@"F:\Photos", @"E:\Photos"));
        Assert.True(PathText.Same(@"E:\Photos\", @"e:\photos"));
        Assert.False(PathText.Same(null, null));
    }

    [Fact]
    public void What_is_typed_is_made_into_a_path() {
        Assert.Equal(@"E:\Photos", PathText.Clean(" \"E:/Photos/\" "));
        Assert.Equal(@"E:\", PathText.Clean("E:"));
        Assert.True(PathText.LooksLikePath(@"E:\a") && PathText.LooksLikePath(@"\\nas\a") && PathText.LooksLikePath("E:"));
        Assert.False(PathText.LooksLikePath("Photos") || PathText.LooksLikePath("1:\\a"));
    }
}

public class PlaceTests {
    [Fact]
    public void A_place_is_remembered_and_read_back() {
        foreach (var place in new[] { Place.Folder(@"E:\Photos"), Place.Scope(@"E:\Photos\Trip"), Place.Everything, Place.Covered, Place.Uncovered, Place.ThisPc })
            Assert.Equal(place, Place.Parse(place.ToStored()));
        Assert.Null(Place.Parse(""));
        Assert.Null(Place.Parse("nonsense"));
        Assert.Null(Place.Parse("folder|"));
        Assert.Equal(Place.Folder(@"E:\Photos"), Place.Folder(@"e:\photos\"));
        Assert.NotEqual(Place.Folder(@"E:\Photos"), Place.Scope(@"E:\Photos"));
    }

    [Fact]
    public void What_is_typed_in_the_address_bar_is_read_as_a_place() {
        Assert.Equal(Place.Folder(@"E:\Photos"), Place.FromTyped(@" ""E:\Photos\"" "));
        Assert.Equal(Place.Everything, Place.FromTyped("앨범 플레이어\\전체 모음"));
        Assert.Equal(Place.Everything, Place.FromTyped("Album Player\\전체 모음"));
        Assert.Equal(Place.Everything, Place.FromTyped("Album Player\\Everything"));
        Assert.Equal(Place.Covered, Place.FromTyped("썸네일 O 모음"));
        Assert.Equal(Place.Uncovered, Place.FromTyped("No thumbnail yet"));
        Assert.Equal(Place.ThisPc, Place.FromTyped("내 PC"));
        Assert.Null(Place.FromTyped("just words"));
        Assert.Null(Place.FromTyped("   "));
    }

    [Fact]
    public void Back_and_forward_work_like_file_explorers() {
        var history = new PlaceHistory();
        Assert.False(history.CanGoBack || history.CanGoForward);
        var a = history.Go(Place.Folder(@"E:\a"));
        history.Go(Place.Folder(@"E:\b"));
        history.Go(Place.Folder(@"E:\c"));
        var here = history.Current;
        Assert.Same(here, history.Go(Place.Folder(@"E:\c")));   // going where we are adds nothing
        Assert.NotSame(a, here);
        Assert.Equal(Place.Folder(@"E:\b"), history.Back()!.Place);
        Assert.Equal(Place.Folder(@"E:\a"), history.Back()!.Place);
        Assert.Null(history.Back());
        Assert.Equal(Place.Folder(@"E:\b"), history.Forward()!.Place);
        // Going somewhere new from the middle forgets what was ahead.
        history.Go(Place.Everything);
        Assert.False(history.CanGoForward);
        Assert.Equal([Place.Folder(@"E:\b"), Place.Folder(@"E:\a")], history.Behind);
        // A visit remembers how its page was left.
        history.Current!.TopTile = "x";
        history.Back();
        Assert.Equal("x", history.Forward()!.TopTile);
    }
}

public class LibraryModelTests {
    static VolumeTable Table() => new(
        [new VolumeRecord { Id = 1, Serial = 11, TotalBytes = 100, FileSystem = "NTFS" }, new VolumeRecord { Id = 2, Serial = 22, TotalBytes = 200, FileSystem = "NTFS", LastLetter = "F" }],
        [new MountedVolume { Letter = "E", Serial = 11, TotalBytes = 100, FileSystem = "NTFS" }]);

    static ShelfFolderRecord Shelf(long id, string path, double rank = 0, long volume = 1) =>
        new() { Id = id, Place = new StoredPath(volume, path), Rank = rank == 0 ? id : rank };

    [Fact]
    public void A_path_is_inside_the_innermost_added_folder_that_holds_it() {
        var model = new LibraryModel(Table(), [Shelf(1, @"\Photos"), Shelf(2, @"\Photos\Trip"), Shelf(3, @"\Clips")], [], []);
        Assert.Equal(1, model.ShelfFor(@"E:\Photos\a.jpg")!.Id);
        Assert.Equal(2, model.ShelfFor(@"E:\Photos\Trip\Day 1\a.jpg")!.Id);
        Assert.Equal(1, model.ShelfFor(@"e:\photos")!.Id);
        Assert.Null(model.ShelfFor(@"E:\Photos2\a.jpg"));
        Assert.Null(model.ShelfFor(@"C:\Photos\a.jpg"));   // a drive that has no record
        Assert.True(model.IsKept(@"E:\Clips\x"));
        Assert.Equal(@"E:\Photos\Trip", model.PathOf(model.Shelf[1]));
    }

    [Fact]
    public void An_added_folder_on_a_drive_that_is_not_plugged_in_has_no_path_now() {
        var model = new LibraryModel(Table(), [Shelf(1, @"\Away", volume: 2)], [], []);
        Assert.Null(model.PathOf(model.Shelf[0]));
        Assert.Null(model.ShelfFor(@"F:\Away\a.jpg"));
    }

    [Fact]
    public void Gathering_everything_visits_no_file_twice() {
        var model = new LibraryModel(Table(), [
            Shelf(1, @"\Photos"), Shelf(2, @"\Photos\Trip"), Shelf(3, @"\Clips") with { OffUncovered = true }, Shelf(4, @"\Clips\Short"),
        ], [], []);
        Assert.Equal([1L, 3L], model.OutermostShelf().Select(f => f.Id));
        // For "no cover yet", a folder taken out is left out, and a folder added inside it then stands on its own.
        Assert.Equal([1L, 4L], model.OutermostShelf(forUncovered: true).Select(f => f.Id));
    }

    [Fact]
    public void The_added_folders_keep_the_order_the_person_gave_them() {
        var model = new LibraryModel(Table(), [Shelf(1, @"\a", rank: 3), Shelf(2, @"\b", rank: 1), Shelf(3, @"\c", rank: 2)], [], []);
        Assert.Equal([2L, 3L, 1L], model.Shelf.Select(f => f.Id));
        Assert.Equal([3L, 2L, 1L], model.WithShelf(model.Shelf.Select(f => f.Id == 3 ? f with { Rank = 0.5 } : f)).Shelf.Select(f => f.Id));
    }

    [Fact]
    public void In_a_case_sensitive_folder_each_name_has_only_its_own_record() {
        var upper = new ItemRecord { Id = 1, Place = new StoredPath(1, @"\Linux\A.jpg"), CaseExact = true };
        var lower = new ItemRecord { Id = 2, Place = new StoredPath(1, @"\Linux\a.jpg"), CaseExact = true };
        var plain = new ItemRecord { Id = 3, Place = new StoredPath(1, @"\Photos\Cat.jpg") };
        var model = new LibraryModel(Table(), [], [upper, lower, plain], []);
        Assert.Equal(1, model.ItemAt(new StoredPath(1, @"\Linux\A.jpg"), caseSensitiveFolder: true)!.Id);
        Assert.Equal(2, model.ItemAt(new StoredPath(1, @"\Linux\a.jpg"), caseSensitiveFolder: true)!.Id);
        Assert.Null(model.ItemAt(new StoredPath(1, @"\Linux\A.JPG"), caseSensitiveFolder: true));
        // Everywhere else one place is one file whatever the case.
        Assert.Equal(3, model.ItemAt(new StoredPath(1, @"\photos\CAT.JPG"))!.Id);
        Assert.Null(model.ItemAt(new StoredPath(1, @"\Photos\Dog.jpg")));
    }

    [Fact]
    public void Covers_come_in_the_persons_order_and_hidden_ones_are_left_out_of_the_grid() {
        CoverRecord Cover(long id, double? rank = null, bool hidden = false, long trashed = 0) =>
            new() { Id = id, ItemId = 1, Width = 100, Height = 100, Rank = rank, Hidden = hidden, TrashedUtc = trashed };
        var model = new LibraryModel(Table(), [], [new ItemRecord { Id = 1, Place = new StoredPath(1, @"\a.mp4") }],
            [Cover(5), Cover(6, rank: 1), Cover(7, hidden: true), Cover(8, trashed: 9), Cover(9)]);
        Assert.Equal([6L, 5L, 9L], model.ShownCoversOf(1).Select(c => c.Id));
        Assert.Equal(5, model.AllCoversOf(1).Count);
        Assert.Empty(model.ShownCoversOf(42));
        Assert.Equal(5, model.CoverCount);
    }

    [Fact]
    public void Before_any_drive_is_asked_volumes_are_taken_to_be_where_they_were_last_seen() {
        var known = new[] {
            new VolumeRecord { Id = 1, Serial = 11, TotalBytes = 100, FileSystem = "NTFS", LastLetter = "E", LastSeenUtc = 5 },
            new VolumeRecord { Id = 2, Serial = 22, TotalBytes = 200, FileSystem = "NTFS", LastLetter = "E", LastSeenUtc = 9 },   // seen later on the same letter
            new VolumeRecord { Id = 3, Serial = 33, TotalBytes = 300, FileSystem = "exFAT", LastLetter = "G" },                    // no such letter now
            new VolumeRecord { Id = 4, Serial = 44, TotalBytes = 400, FileSystem = "NTFS" },                                       // never seen
        };
        var table = VolumeTable.Provisional(known, ["C", "E"]);
        Assert.Equal(@"E:\Photos", table.FullPath(new StoredPath(2, @"\Photos")));
        Assert.Null(table.FullPath(new StoredPath(1, @"\Photos")));
        Assert.Null(table.FullPath(new StoredPath(3, @"\Photos")));
        Assert.True(table.TryStore(@"E:\x", out var stored) && stored.VolumeId == 2);
        Assert.Single(table.PluggedIn);
    }
}

public class ViewTests {
    static FileEntry File(string name, long size = 1, long modified = 1, int w = 0, int h = 0) =>
        new() { Name = name, Size = size, ModifiedFt = modified, Kind = FileKinds.Of(name), Width = w, Height = h };

    static FolderListing Listing(string path, params FileEntry[] files) => new() { Path = path, Files = files };

    [Fact]
    public void Extended_search_matches_a_fresh_query_after_composition_or_filters() {
        var tiles = TileComposer.Compose([Listing(@"E:\P", File("각.jpg"), File("여름-휴가.png"), File("여름.jpg"), File("가.mp4"))], ModelWithCovers());
        var session = new ViewSession(tiles);
        foreach (var q in new[] { "가", "각", "여름", "여름휴", "여름휴가", "여름 휴", "휴가 여름", "여름_휴가", "여름", "-", "-각", "#", "각", "" }) {
            var query = new ViewQuery { Search = q };
            var expected = new ViewSession(tiles).Apply(query);
            var actual = session.Apply(query);
            Assert.Equal(expected.Tiles, actual.Tiles);
            Assert.Equal(expected.InSource, actual.InSource);
            Assert.Equal(expected.Formats, actual.Formats);
        }
        session.Apply(new ViewQuery { Search = "여", Formats = new HashSet<string> { "JPG" } });
        Assert.Equal(2, session.Apply(new ViewQuery { Search = "여름" }).Tiles.Count);
    }

    [Fact]
    public void Folder_ancestors_include_drive_and_network_roots() {
        FoundFolder F(string path) => new(path, "", "", "", "", 0, false);
        var result = FolderSearch.OutermostConnected([F(@"C:\one"), F(@"C:\"), F(@"\\s\share\sub"), F(@"\\s\SHARE"), F(@"\\s\shares")]);
        Assert.Equal([@"C:\", @"\\s\SHARE", @"\\s\shares"], result);
    }

    static LibraryModel ModelWithCovers() {
        var table = new VolumeTable([new VolumeRecord { Id = 1, Serial = 1, TotalBytes = 1, FileSystem = "NTFS" }],
            [new MountedVolume { Letter = "E", Serial = 1, TotalBytes = 1, FileSystem = "NTFS" }]);
        var item = new ItemRecord { Id = 7, Place = new StoredPath(1, @"\P\long.mp4") };
        CoverRecord Cover(long id, long made) => new() { Id = id, ItemId = 7, Width = 1600, Height = 900, CreatedUtc = made };
        return new LibraryModel(table, [], [item], [Cover(1, 300), Cover(2, 100), Cover(3, 200)]);
    }

    [Fact]
    public void An_original_gives_one_tile_per_cover_or_itself_without_one() {
        var tiles = TileComposer.Compose([Listing(@"E:\P", File("a.jpg"), File("long.mp4"), File("z.png"))], ModelWithCovers());
        Assert.Equal(["a.jpg", "long.mp4", "long.mp4", "long.mp4", "z.png"], tiles.Select(t => t.Name));
        Assert.Equal([0, 1, 2, 3, 0], tiles.Select(t => t.CoverNumber));
        Assert.All(tiles.Where(t => t.HasCover), t => Assert.Equal(3, t.CoverCount));
        Assert.Equal(3, tiles.Select(t => t.Family).Distinct().Count());
        Assert.Equal(tiles[1].Family, tiles[3].Family);
        Assert.Equal(16.0 / 9, tiles[1].Aspect, 6);   // a cover tile has the cover's shape
        Assert.Equal(0, tiles[0].Aspect);             // a file whose picture has not been seen yet: shape unknown
        Assert.Equal(@"E:\P\a.jpg", tiles[0].Path);
    }

    [Fact]
    public void The_cover_filter_shows_all_covers_only_or_files_without_one() {
        var session = new ViewSession(TileComposer.Compose([Listing(@"E:\P", File("a.jpg"), File("long.mp4"), File("z.png"))], ModelWithCovers()));
        Assert.Equal(5, session.Apply(new ViewQuery()).Tiles.Count);
        Assert.Equal(3, session.Apply(new ViewQuery { Filter = CoverFilter.Covered }).Tiles.Count);
        Assert.Equal(["a.jpg", "z.png"], session.Apply(new ViewQuery { Filter = CoverFilter.Uncovered }).Tiles.Select(t => t.Name));
    }

    [Fact]
    public void A_search_and_the_formats_narrow_the_page_and_the_counts_say_by_how_much() {
        var session = new ViewSession(TileComposer.Compose([Listing(@"E:\P",
            File("고양이 1.jpg"), File("고양이 2.PNG"), File("강아지.jpg"), File("고양이 clip.mp4"), File("CAT.jpeg"))], LibraryModel.Empty));
        var all = session.Apply(new ViewQuery());
        Assert.Equal(5, all.Tiles.Count);
        Assert.Equal(3, all.Formats["JPG"]);
        Assert.Equal(1, all.Formats["PNG"]);
        Assert.Equal(1, all.Formats["MP4"]);

        var cats = session.Apply(new ViewQuery { Search = " 고양이 " });
        Assert.Equal(3, cats.Tiles.Count);
        Assert.Equal(1, cats.Formats["JPG"]);   // the format counts follow the search

        var catsJpg = session.Apply(new ViewQuery { Search = "고양이", Formats = new HashSet<string> { "JPG" } });
        Assert.Equal("고양이 1.jpg", Assert.Single(catsJpg.Tiles).Name);
        Assert.Equal(3, catsJpg.BeforeFormats);   // "1 of 3"
        Assert.Equal(5, catsJpg.InSource);

        Assert.Equal(["CAT.jpeg"], session.Apply(new ViewQuery { Search = "cat" }).Tiles.Select(t => t.Name));   // case does not matter
        Assert.Empty(session.Apply(new ViewQuery { Search = "없는 이름" }).Tiles);
    }

    [Fact]
    public void Sorting_keeps_the_covers_of_one_original_together_first_cover_on_the_left() {
        var tiles = TileComposer.Compose([Listing(@"E:\P", File("a.jpg", size: 30, modified: 3), File("long.mp4", size: 10, modified: 9), File("z.png", size: 20, modified: 1))], ModelWithCovers());
        var session = new ViewSession(tiles);
        string Order(ViewQuery q) => string.Join(" ", session.Apply(q).Tiles.Select(t => t.Name[0] + (t.Cover != null ? t.Cover.Id.ToString() : "")));
        // The covers of long.mp4 stay in their own order (the person's, then the order they were made in).
        Assert.Equal("a l1 l2 l3 z", Order(new ViewQuery { Sort = SortKind.Name }));
        Assert.Equal("z l1 l2 l3 a", Order(new ViewQuery { Sort = SortKind.Name, Descending = true }));   // families reversed, not the covers inside one
        Assert.Equal("l1 l2 l3 z a", Order(new ViewQuery { Sort = SortKind.Size }));
        Assert.Equal("z a l1 l2 l3", Order(new ViewQuery { Sort = SortKind.Modified }));
        Assert.Equal("l1 l2 l3 a z", Order(new ViewQuery { Sort = SortKind.Modified, Descending = true }));
        Assert.Equal("a l1 l2 l3 z", Order(new ViewQuery { Sort = SortKind.Type }));   // JPG, MP4, PNG
        // "Order covers were made": originals without a cover come after every cover.
        Assert.Equal("l1 l2 l3 a z", Order(new ViewQuery { Sort = SortKind.CoverOrder }));
    }

    [Fact]
    public void Shuffling_moves_originals_not_covers_apart_and_the_same_seed_gives_the_same_order() {
        var files = Enumerable.Range(0, 60).Select(i => File($"f{i:00}.jpg")).Append(File("long.mp4")).ToArray();
        var model = ModelWithCovers();
        var session = new ViewSession(TileComposer.Compose([Listing(@"E:\P", files)], model));
        var first = session.Apply(new ViewQuery { ShuffleSeed = 5 }).Tiles;
        var again = new ViewSession(TileComposer.Compose([Listing(@"E:\P", files)], model)).Apply(new ViewQuery { ShuffleSeed = 5 }).Tiles;
        Assert.Equal(first.Select(t => t.Name + t.CoverNumber), again.Select(t => t.Name + t.CoverNumber));
        Assert.NotEqual(first.Select(t => t.Name), session.Apply(new ViewQuery { ShuffleSeed = 6 }).Tiles.Select(t => t.Name));
        Assert.NotEqual(first.Select(t => t.Name), session.Apply(new ViewQuery()).Tiles.Select(t => t.Name));
        int at = first.ToList().FindIndex(t => t.HasCover);
        Assert.Equal([1, 2, 3], first.Skip(at).Take(3).Select(t => t.CoverNumber));
        Assert.Equal(63, first.Count);
    }

    [Fact]
    public void A_new_search_walks_the_sorted_order_it_already_has() {
        var files = Enumerable.Range(0, 5000).Select(i => File($"img {i % 97} {i}.jpg")).ToArray();
        var session = new ViewSession(TileComposer.Compose([Listing(@"E:\P", files)], LibraryModel.Empty));
        var all = session.Apply(new ViewQuery());
        var some = session.Apply(new ViewQuery { Search = "img 5 " });
        // The found tiles are in the same order as in the whole page.
        var positions = some.Tiles.Select(t => ((List<Tile>)all.Tiles).IndexOf(t)).ToList();
        Assert.Equal(positions.Order(), positions);
        Assert.True(some.Tiles.Count > 10);
    }

    [Fact]
    public void Working_a_page_out_stops_when_told_to() {
        var files = Enumerable.Range(0, 60000).Select(i => File($"img {i}.jpg")).ToArray();
        var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => TileComposer.Compose([Listing(@"E:\P", files)], LibraryModel.Empty, stop.Token));
        var session = new ViewSession(TileComposer.Compose([Listing(@"E:\P", files)], LibraryModel.Empty));
        Assert.Throws<OperationCanceledException>(() => session.Apply(new ViewQuery { Sort = SortKind.Name, Descending = true }, stop.Token));
    }

    [Fact]
    public void A_tile_is_found_again_by_its_file_and_cover_after_a_new_reading() {
        var one = TileComposer.Compose([Listing(@"E:\P", File("a.jpg"), File("long.mp4"))], ModelWithCovers());
        var two = TileComposer.Compose([Listing(@"E:\P", File("a.jpg"), File("long.mp4"))], ModelWithCovers());
        Assert.True(one[0].SameAs(two[0]));
        Assert.True(one[2].SameAs(two[2]));
        Assert.False(one[1].SameAs(two[2]));   // another cover of the same original
        Assert.False(one[0].SameAs(null));
    }
}

public class ListingBookTests {
    static FileEntry File(string name, long size = 1, long modified = 1, int w = 0, int h = 0, bool saved = false) =>
        new() { Name = name, Size = size, ModifiedFt = modified, Kind = MediaKind.Photo, Width = w, Height = h, TileSaved = saved };

    [Fact]
    public void A_new_reading_of_the_same_files_changes_nothing_on_screen() {
        var book = new ListingBook();
        var changed = new List<string>();
        book.Changed += changed.Add;
        Assert.True(book.Put(new FolderListing { Path = @"E:\P\", Files = [File("a.jpg")] }));
        Assert.False(book.Put(new FolderListing { Path = @"e:\p", Files = [File("a.jpg")] }));
        Assert.Single(changed);
        Assert.True(book.Put(new FolderListing { Path = @"E:\P", Files = [File("a.jpg"), File("b.jpg")] }));
        Assert.True(book.Put(new FolderListing { Path = @"E:\P", Files = [File("a.jpg", size: 2), File("b.jpg")] }));   // a file changed
        Assert.Equal(3, changed.Count);
        Assert.Equal(2, book.Find(@"E:\P")!.Files.Count);
        // A change the screen does not lay out (a tile picture was saved) still takes the old list's place, quietly.
        Assert.False(book.Put(new FolderListing { Path = @"E:\P", Files = [File("a.jpg", size: 2, saved: true), File("b.jpg")] }));
        Assert.True(book.Find(@"E:\P")!.Files[0].TileSaved);
        Assert.Equal(3, changed.Count);
    }

    [Fact]
    public void What_was_learned_about_a_picture_is_kept_only_while_it_is_the_same_file() {
        var old = new FolderListing { Path = @"E:\P", Files = [File("a.jpg", 10, 5, 400, 300, saved: true), File("b.jpg", 10, 5, 300, 400), File("gone.jpg", 1, 1, 9, 9)] };
        var fresh = new FolderListing { Path = @"E:\P", Files = [File("A.JPG", 10, 5), File("b.jpg", 11, 5), File("new.jpg")] };
        var kept = ListingBook.KeepKnown(fresh, old);
        Assert.Equal((400, 300, true), (kept.Files[0].Width, kept.Files[0].Height, kept.Files[0].TileSaved));   // the same file (renamed only in case)
        Assert.Equal((0, 0, false), (kept.Files[1].Width, kept.Files[1].Height, kept.Files[1].TileSaved));     // changed since: learned again
        Assert.Equal(0, kept.Files[2].Width);
        Assert.Same(fresh, ListingBook.KeepKnown(fresh, null));
    }

    [Fact]
    public void Notes_from_tile_making_are_laid_over_the_list_in_one_go() {
        var listing = new FolderListing { Path = @"E:\P", Files = [File("a.jpg", 10, 5), File("b.jpg", 20, 6, 448, 252), File("c.jpg", 30, 7)] };
        var next = ListingBook.WithTiles(listing, [
            new("a.jpg", 10, 5, 448, 336, true),
            new("b.jpg", 20, 6, 896, 505, false),     // a bigger copy of the same picture: the shape it was laid out with stays
            new("c.jpg", 31, 7, 100, 100, true),      // not the same file any more: dropped
            new("missing.jpg", 1, 1, 5, 5, true),
        ])!;
        Assert.Equal((448, 336, true), (next.Files[0].Width, next.Files[0].Height, next.Files[0].TileSaved));
        Assert.Equal((448, 252), (next.Files[1].Width, next.Files[1].Height));
        Assert.Equal((0, false), (next.Files[2].Width, next.Files[2].TileSaved));
        Assert.Null(ListingBook.WithTiles(next, [new("a.jpg", 10, 5, 448, 336, true)]));   // nothing new
        Assert.Null(ListingBook.WithTiles(listing, []));
    }

    [Fact]
    public void A_tree_is_gathered_from_memory_and_hidden_system_and_linked_folders_are_not_gone_into() {
        var book = new ListingBook();
        book.Put(new FolderListing { Path = @"E:\P", Files = [File("root.jpg")], Folders = [
            new SubfolderEntry { Name = "b" }, new SubfolderEntry { Name = "a" }, new SubfolderEntry { Name = "hidden", Hidden = true },
            new SubfolderEntry { Name = "link", Link = true }, new SubfolderEntry { Name = "unknown" },
        ] });
        book.Put(new FolderListing { Path = @"E:\P\a", Files = [File("a.jpg")], Folders = [new SubfolderEntry { Name = "deep" }] });
        book.Put(new FolderListing { Path = @"E:\P\a\deep", Files = [File("deep.jpg")] });
        book.Put(new FolderListing { Path = @"E:\P\b", Files = [File("b.jpg")] });
        book.Put(new FolderListing { Path = @"E:\P\hidden", Files = [File("h.jpg")] });
        book.Put(new FolderListing { Path = @"E:\P\link", Files = [File("l.jpg")] });
        book.Put(new FolderListing { Path = @"E:\Other", Files = [File("o.jpg")] });
        Assert.Equal([@"E:\P", @"E:\P\b", @"E:\P\a", @"E:\P\a\deep"], book.Tree(@"E:\P\").Select(l => l.Path));
        Assert.Equal(6, book.Tree(@"E:\P", skipHiddenAndLinks: false).Count);
        var cancelled = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => book.Tree(@"E:\P", stop: cancelled));
        Assert.Equal(4, book.Tree(@"E:\P").Count);
        Assert.Empty(book.Tree(@"E:\Nowhere"));
        book.ForgetTree(@"E:\P");
        Assert.Null(book.Find(@"E:\P\a\deep"));
        Assert.NotNull(book.Find(@"E:\Other"));
    }

    [Fact]
    public void A_videos_subtitle_is_found_from_the_remembered_names() {
        var listing = new FolderListing { Path = @"E:\P", Subtitles = ["film.ko.srt", "Film.srt", "other.smi"] };
        Assert.Equal("Film.srt", listing.SubtitleFor("film.mkv"));
        Assert.Equal("other.smi", listing.SubtitleFor("other.mp4"));
        Assert.Equal("film.ko.srt", new FolderListing { Path = @"E:\P", Subtitles = ["film.ko.srt"] }.SubtitleFor("film.mkv"));
        Assert.Null(listing.SubtitleFor("nothing.mp4"));
        // The old app's order: the Korean one before any other language, a SMI before an SRT of the same name.
        Assert.Equal("film.ko.srt", new FolderListing { Path = @"E:\P", Subtitles = ["film.en.srt", "film.ko.srt", "film.zz.smi"] }.SubtitleFor("film.mkv"));
        Assert.Equal("film.KOR.smi", new FolderListing { Path = @"E:\P", Subtitles = ["film.en.smi", "film.ko.srt", "film.KOR.smi"] }.SubtitleFor("film.mkv"));
        Assert.Equal("film.en.srt", new FolderListing { Path = @"E:\P", Subtitles = ["film.jp.srt", "film.en.srt"] }.SubtitleFor("film.mkv"));
        Assert.Equal("film.smi", new FolderListing { Path = @"E:\P", Subtitles = ["film.srt", "film.smi", "film.ko.srt"] }.SubtitleFor("film.mkv"));
    }

    [Fact]
    public void Tile_keys_follow_the_file_not_the_drive_letter() {
        var place = new StoredPath(3, @"\Photos\a.jpg");
        Assert.Equal(TileKeys.For(place, 10, 5), TileKeys.For(new StoredPath(3, @"\PHOTOS\A.JPG"), 10, 5));
        Assert.NotEqual(TileKeys.For(place, 10, 5), TileKeys.For(place, 11, 5));   // changed: a new key, so an old picture is never shown for it
        Assert.NotEqual(TileKeys.For(place, 10, 5), TileKeys.For(place, 10, 6));
        Assert.NotEqual(TileKeys.For(place, 10, 5), TileKeys.For(new StoredPath(4, @"\Photos\a.jpg"), 10, 5));
        Assert.Equal(16, TileKeys.For(place, 10, 5).Length);
        Assert.Equal(32, TileKeys.Hex(TileKeys.For(place, 10, 5)).Length);
        Assert.Equal(TileKeys.OfPath(@"E:\Photos\"), TileKeys.OfPath(@"e:\photos"));
        string file = new AppPaths(@"C:\data").TileFile(TileKeys.Hex(TileKeys.For(place, 10, 5)));
        Assert.StartsWith(@"C:\data\tiles\", file);
        Assert.EndsWith(".jpg", file);
    }
}

[Collection("shared state")]
public class WorkTests {
    [Fact]
    public async Task A_sleeping_drive_holds_up_only_its_own_line() {
        using var queues = new VolumeQueues();
        using var wake = new ManualResetEventSlim(false);
        var asleep = queues.Run(@"E:\Photos", WorkRank.OnScreen, () => { wake.Wait(5000); return 1; });
        // While E: is "waking", work for C: and for a network share goes through.
        Assert.Equal(2, await queues.Run(@"C:\x", WorkRank.OnScreen, () => 2).WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(3, await queues.Run(@"\\nas\share\x", WorkRank.Behind, () => 3).WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.False(asleep.IsCompleted);
        Assert.True(queues.Busy(@"e:\other"));
        Assert.False(queues.AwakeLately(@"E:\"));
        wake.Set();
        Assert.Equal(1, await asleep);
        Assert.True(queues.AwakeLately(@"E:\anything"));
        Assert.False(queues.AwakeLately(@"Z:\never read"));
    }

    [Fact]
    public async Task Within_a_line_what_is_on_screen_goes_before_what_is_done_ahead() {
        using var queues = new VolumeQueues();
        using var hold = new ManualResetEventSlim(false);
        using var started = new ManualResetEventSlim(false);
        var order = new List<string>();
        var first = queues.Run(@"E:\a", WorkRank.OnScreen, () => { started.Set(); hold.Wait(5000); lock (order) order.Add("running"); });
        Assert.True(started.Wait(5000));   // the line is busy with this one; the rest wait behind it
        var behind = queues.Run(@"E:\a", WorkRank.Behind, () => { lock (order) order.Add("behind"); });
        var soon = queues.Run(@"E:\a", WorkRank.Soon, () => { lock (order) order.Add("soon"); });
        var onScreen = queues.Run(@"E:\a", WorkRank.OnScreen, () => { lock (order) order.Add("on screen"); });
        var newer = queues.Run(@"E:\a", WorkRank.OnScreen, () => { lock (order) order.Add("on screen, newer"); });
        hold.Set();
        await Task.WhenAll(first, behind, soon, onScreen, newer).WaitAsync(TimeSpan.FromSeconds(5));
        // Of two pieces of the same rank the newer goes first: what the person is looking at now.
        Assert.Equal(["running", "on screen, newer", "on screen", "soon", "behind"], order);
    }

    [Fact]
    public async Task Work_that_was_told_to_stop_before_its_turn_is_not_done_and_a_failure_stays_its_own() {
        using var queues = new VolumeQueues();
        var stop = new CancellationTokenSource();
        using var hold = new ManualResetEventSlim(false);
        using var started = new ManualResetEventSlim(false);
        var first = queues.Run(@"E:\a", WorkRank.OnScreen, () => { started.Set(); return hold.Wait(5000); });
        Assert.True(started.Wait(5000));
        bool ran = false;
        var cancelled = queues.Run(@"E:\a", WorkRank.OnScreen, () => { ran = true; }, stop.Token);
        var failing = queues.Run<int>(@"E:\a", WorkRank.Behind, () => throw new IOException("no"));
        stop.Cancel();
        hold.Set();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        await Assert.ThrowsAsync<IOException>(() => failing);
        Assert.False(ran);
        Assert.Equal(7, await queues.Run(@"E:\a", WorkRank.OnScreen, () => 7).WaitAsync(TimeSpan.FromSeconds(3)));   // the line carries on
    }

    [Fact]
    public void The_line_of_a_path_is_its_drive_or_its_share() {
        Assert.Equal("E", VolumeQueues.LineOf(@"e:\Photos\a.jpg"));
        Assert.Equal(@"\\nas\share", VolumeQueues.LineOf(@"\\nas\share\a\b.jpg"));
        Assert.Equal(VolumeQueues.LineOf(@"E:\"), VolumeQueues.LineOf(@"E:\deep\er"));
    }

    [Fact]
    public void A_sleeping_drive_can_be_played_by_a_delay_and_only_under_its_root() {
        try {
            SlowDiskSim.Set(@"E:\Asleep", 60);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            SlowDiskSim.Touch(@"C:\elsewhere\a.jpg");
            Assert.True(clock.ElapsedMilliseconds < 40);
            SlowDiskSim.Touch(@"E:\asleep\deep\a.jpg");
            Assert.True(clock.ElapsedMilliseconds >= 50);
            Assert.Equal(1, SlowDiskSim.Touched);
        } finally { SlowDiskSim.Set(null, 0); }
    }

    [Fact]
    public void Queue_events_do_not_overwrite_results_or_another_files_progress() {
        var jobs = new JobRegistry();
        var first = jobs.Start(JobKind2.Make, "first");
        var next = jobs.Start(JobKind2.Make, "next");
        first.Report(.3, "part one");
        first.Schedule(1, "paused");
        first.Report(.4, "part two");
        Assert.Equal(JobPhase.Waiting, jobs.Find(first.Id)!.Phase);
        Assert.Equal("paused", jobs.Find(first.Id)!.Detail);
        Assert.Equal(.4, jobs.Find(first.Id)!.Progress);
        next.Schedule(1, "waiting");
        first.Schedule(3, "");
        first.Schedule(2, "late");
        Assert.Equal(JobPhase.Running, jobs.Find(first.Id)!.Phase);
        Assert.Equal("part two", jobs.Find(first.Id)!.Detail);
        Assert.Equal(-1, jobs.Find(next.Id)!.Progress);
        first.Done("result.jpg");
        first.Schedule(4, "waiting");
        first.Report(.9);
        Assert.Equal("result.jpg", jobs.Find(first.Id)!.Detail);
        next.Cancelled();
        Assert.Equal("", jobs.Find(next.Id)!.Detail);
        Assert.Equal(JobPhase.Cancelled, jobs.Find(next.Id)!.Phase);
    }

    [Fact]
    public void Work_behind_is_registered_with_its_progress_and_a_way_to_stop_it() {
        var jobs = new JobRegistry();
        int changes = 0;
        jobs.Changed += () => Interlocked.Increment(ref changes);
        Assert.Equal((0, 1.0), jobs.Summary());
        var a = jobs.Start(JobKind2.Remember, "기억하는 중");
        var b = jobs.Start(JobKind2.Tiles, "칸 그림");
        Assert.Equal(2, jobs.Summary().Open);
        Assert.True(jobs.Summary().Progress < 0);   // nobody can say how far yet
        a.Report(0.5, "폴더 10개");
        b.Report(1.0);
        Assert.Equal(0.75, jobs.Summary().Progress, 6);
        Assert.Equal("폴더 10개", jobs.Snapshot()[0].Detail);
        jobs.Cancel(a.Id);
        Assert.True(a.Stop.IsCancellationRequested);
        Assert.False(b.Stop.IsCancellationRequested);
        a.Cancelled();
        b.Done("끝");
        a.Report(0.9);   // news from a job that already ended changes nothing
        Assert.Equal(JobPhase.Cancelled, jobs.Snapshot()[0].Phase);
        Assert.Equal(JobPhase.Done, jobs.Snapshot()[1].Phase);
        Assert.Equal(0, jobs.Summary().Open);
        jobs.ClearFinished();
        Assert.Empty(jobs.Snapshot());
        Assert.True(changes >= 7);
        var failed = jobs.Start(JobKind2.Crawl, "훑기", canCancel: false);
        jobs.Cancel(failed.Id);
        Assert.False(failed.Stop.IsCancellationRequested);   // a job that can't be stopped is not stopped
        failed.Failed("디스크");
        Assert.Equal("디스크", jobs.Snapshot()[0].Error);
    }
}
