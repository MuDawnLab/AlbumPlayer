using AlbumPlayer.Data;

namespace AlbumPlayer.Tests;

/// <summary>New files that stay tied to their original: the names GanJik gives them read back, which original a name
/// means (only when it is certain), which moving pictures go with which thumbnail, and the ties in the records.</summary>
public class MadeTests {
    static FileEntry F(string name, MediaKind? kind = null) => new() { Name = name, Size = 10, ModifiedFt = 5, CreatedFt = 4, Kind = kind ?? FileKinds.Of(name) };

    [Fact]
    public void The_names_given_to_made_files_are_read_back() {
        // The scene key and [Save as new file] (NewFiles.StemFor), with the number a second file of the name gets.
        Assert.Equal(new MadeNames.Parsed("강아지 산책", 754567, false), MadeNames.Parse("강아지 산책_00-12-34.567.jpg"));
        Assert.Equal(new MadeNames.Parsed("Dog", 12000, false), MadeNames.Parse("Dog_00-00-12.000_edited.jpg"));
        Assert.Equal(new MadeNames.Parsed("Dog", 12000, false), MadeNames.Parse("Dog_00-00-12.000_편집 (3).JPG"));
        Assert.Equal(new MadeNames.Parsed("a_b", 3 * 3600000.0 + 1, false), MadeNames.Parse("a_b_03-00-00.001.webp"));
        Assert.Equal(new MadeNames.Parsed("long", 100 * 3600000.0, false), MadeNames.Parse("long_100-00-00.000.gif"));
        Assert.Equal(new MadeNames.Parsed("Cat", null, false), MadeNames.Parse("Cat_편집.jpg"));
        Assert.Equal(new MadeNames.Parsed("Dog_00-00-12.000", null, true), MadeNames.Parse("Dog_00-00-12.000 (작게).gif"));
        Assert.Equal(new MadeNames.Parsed("Dog", null, true), MadeNames.Parse("Dog (smaller) (2).webp"));
        // "_편집" alone is any program's name: it counts only inside GanJik's own folder for new files.
        Assert.True(MadeNames.Parse("Cat_편집.jpg")!.Value.OnlyEdited);
        Assert.False(MadeNames.Parse("Dog_00-00-12.000_edited.jpg")!.Value.OnlyEdited);
        Assert.False(MadeNames.Parse("Dog (작게).gif")!.Value.OnlyEdited);
        Assert.Equal("강아지 산책_00-12-34.567.gif", NewFiles.StemFor("강아지 산책.mp4", 754567, "") + ".gif");
        // Anything else is not such a name.
        foreach (string other in new[] { "Dog.jpg", "Dog_2024-01-02.jpg", "Dog_00-61-00.000.jpg", "Dog_00-00-12.00.jpg", "_00-00-12.000.jpg", "Dog (2).jpg", "IMG_1234.jpg", "Dog_00-00-12.000", "_편집.jpg", " (작게).gif" })
            Assert.Null(MadeNames.Parse(other));
        Assert.True(MadeNames.IsSubfolder("앨범 플레이어 편집") && MadeNames.IsSubfolder("album player edits") && !MadeNames.IsSubfolder("edits"));
        Assert.Equal(NewFiles.SubfolderName, MadeNames.SubfolderNames[L.Korean ? 0 : 1]);
    }

    [Fact]
    public void A_made_file_is_tied_by_its_name_only_to_the_one_file_it_can_be_from() {
        var scene = MadeNames.Parse("Dog_00-00-12.000.jpg")!.Value;
        var names = StringComparison.OrdinalIgnoreCase;
        Assert.Equal("dog.MP4", MadeNames.OriginalAmong(scene, "Dog_00-00-12.000.jpg", [F("Cat.mp4"), F("dog.MP4"), F("Dog2.mp4"), F("Dog.srt")], names)!.Name);
        // Two files of the name: not certain, so nothing.
        Assert.Null(MadeNames.OriginalAmong(scene, "Dog_00-00-12.000.jpg", [F("Dog.mp4"), F("Dog.mkv")], names));
        // A photo has no scenes (a WebP may move).
        Assert.Null(MadeNames.OriginalAmong(scene, "Dog_00-00-12.000.jpg", [F("Dog.jpg")], names));
        Assert.Equal("Dog.webp", MadeNames.OriginalAmong(scene, "Dog_00-00-12.000.jpg", [F("Dog.webp")], names)!.Name);
        Assert.Equal("Dog.gif", MadeNames.OriginalAmong(scene, "Dog_00-00-12.000.jpg", [F("Dog.gif"), F("Dog.jpg")], names)!.Name);
        // A photo's own new file.
        var edited = MadeNames.Parse("Cat_편집.jpg")!.Value;
        Assert.Equal("Cat.png", MadeNames.OriginalAmong(edited, "Cat_편집.jpg", [F("Cat.png"), F("Cat_편집.jpg")], names)!.Name);
        // The smaller copy: from the moving picture beside it, never from itself.
        var small = MadeNames.Parse("Dog (작게).gif")!.Value;
        Assert.Equal("Dog.gif", MadeNames.OriginalAmong(small, "Dog (작게).gif", [F("Dog.gif"), F("Dog (작게).gif"), F("Dog.jpg")], names)!.Name);
        Assert.Null(MadeNames.OriginalAmong(small, "Dog (작게).gif", [F("Dog.jpg")], names));
        // Where names differ by case, they are told apart.
        Assert.Null(MadeNames.OriginalAmong(scene, "Dog_00-00-12.000.jpg", [F("dog.mp4")], StringComparison.Ordinal));
    }

    [Fact]
    public void Moving_pictures_go_with_the_thumbnail_nearest_to_where_they_begin() {
        static MadeRecord M(long id, double? scene, double? end = null, MadeKind kind = MadeKind.Moving) => new() { Id = id, ItemId = 100 + id, SourceItemId = 1, Kind = kind, SceneMs = scene, EndMs = end };
        static CoverRecord C(long id, double? scene) => new() { Id = id, ItemId = 1, Width = 10, Height = 10, SceneMs = scene };
        MadeRecord[] made = [M(1, 1000, 4000), M(2, 60000, 63000), M(3, null), M(4, 2000, kind: MadeKind.Picture), M(5, 31000, 31500)];
        // One thumbnail: every moving picture (never the pictures).
        Assert.Equal([1, 2, 3, 5], MadeRules.MovingFor(made, [C(7, 500)], 7).Select(m => m.Id));
        // Several: each goes with the nearest one; one without a scene with each of them.
        CoverRecord[] covers = [C(7, 2000), C(8, 61000)];
        Assert.Equal([1, 3, 5], MadeRules.MovingFor(made, covers, 7).Select(m => m.Id));
        Assert.Equal([2, 3], MadeRules.MovingFor(made, covers, 8).Select(m => m.Id));
        // Thumbnails without scenes (a picture from outside): all with each.
        Assert.Equal([1, 2, 3, 5], MadeRules.MovingFor(made, [C(7, null), C(8, 61000)], 8).Select(m => m.Id));
        Assert.Equal("WebP", MadeRules.Mark("a.b.webp"));
        Assert.Equal("JPG", MadeRules.Mark("a.jpeg"));
        Assert.Equal("MP4", MadeRules.Mark("a.mp4"));
        Assert.Equal(MadeKind.Moving, MadeRules.KindOf("a.webp"));
        Assert.Equal(MadeKind.Picture, MadeRules.KindOf("a.JPG"));
    }

    [Fact]
    public void The_table_in_memory_answers_by_records_and_leaves_out_what_was_taken_off() {
        var table = new MadeTable([
            new MadeRecord { Id = 1, ItemId = 11, SourceItemId = 5, Kind = MadeKind.Moving, SceneMs = 9000, CreatedUtc = 2 },
            new MadeRecord { Id = 2, ItemId = 12, SourceItemId = 5, Kind = MadeKind.Picture, SceneMs = 1000, CreatedUtc = 3 },
            new MadeRecord { Id = 3, ItemId = 13, SourceItemId = 5, Kind = MadeKind.Picture, CreatedUtc = 1, DetachedUtc = 8 },
            new MadeRecord { Id = 4, ItemId = 14, SourceItemId = 6, Kind = MadeKind.Picture },
        ]);
        Assert.Equal([2, 1], table.Of(5).Select(m => m.Id));
        Assert.Empty(table.Of(0));
        Assert.Equal(5, table.SourceOf(11));
        Assert.Equal(0, table.SourceOf(13));          // taken off
        Assert.NotNull(table.ByItem(13));              // …but still known as a made file
        Assert.Equal([2, 1, 3], table.With(table.Find(3)! with { DetachedUtc = 0 }).Of(5).Select(m => m.Id).OrderBy(id => id == 3 ? 9 : 0).ThenBy(id => id == 1 ? 1 : 0));
        Assert.Equal([1], table.WithoutItems(new HashSet<long> { 12 }).Of(5).Select(m => m.Id));
        Assert.Empty(table.WithoutItems(new HashSet<long> { 5 }).Of(5));
        // The library model carries it through every change.
        var model = new LibraryModel(VolumeTable.Empty, [], [new ItemRecord { Id = 5, Place = new StoredPath(StoredPath.NoVolume, @"\\nas\a.mp4") }], [], null, table);
        Assert.Same(table, model.WithItem(new ItemRecord { Id = 9, Place = new StoredPath(StoredPath.NoVolume, @"\\nas\b.mp4") }).WithTags(TagTable.Empty).Made);
        Assert.Same(table, model.After([], [], [], [], null).Made);
    }

    [Fact]
    public void Where_made_files_show_is_what_the_settings_say_and_one_whose_original_is_gone_always_shows() {
        // (Apart from the old app's cover files, which are another setting: see below.)
        var first = SettingsSnapshot.Empty.With(AppSettings.OldCoverTiles, "1");
        // The first value: out of the no-thumbnail collection only (and not matched with its own original as similar).
        Assert.Equal(AppSettings.MadeNone, MadeShow.RuleAt(first, PlaceKind.Uncovered));
        Assert.Equal(AppSettings.MadeNone, MadeShow.RuleAt(first, PlaceKind.Similar));
        foreach (var place in new[] { PlaceKind.Folder, PlaceKind.Scope, PlaceKind.Everything, PlaceKind.Covered, PlaceKind.Tagged, PlaceKind.CoverBin })
            Assert.Equal(AppSettings.MadeAll, MadeShow.RuleAt(first, place));
        var everywhere = first.With(AppSettings.MadeShown, AppSettings.MadeShownEverywhere);
        Assert.All(Enum.GetValues<PlaceKind>(), place => Assert.Equal(AppSettings.MadeAll, MadeShow.RuleAt(everywhere, place)));
        var folders = first.With(AppSettings.MadeShown, AppSettings.MadeShownFolders);
        Assert.Equal(AppSettings.MadeAll, MadeShow.RuleAt(folders, PlaceKind.Folder));
        Assert.Equal(AppSettings.MadeNone, MadeShow.RuleAt(folders, PlaceKind.Everything));
        Assert.Equal(AppSettings.MadeNone, MadeShow.RuleAt(folders, PlaceKind.Scope));
        var custom = first.With(AppSettings.MadeShown, AppSettings.MadeShownCustom).With(AppSettings.MadeInScope, AppSettings.MadePictures);
        Assert.Equal(AppSettings.MadePictures, MadeShow.RuleAt(custom, PlaceKind.Scope));
        Assert.Equal(AppSettings.MadeNone, MadeShow.RuleAt(custom, PlaceKind.Uncovered));   // its own first value
        Assert.Equal(AppSettings.MadeAll, MadeShow.RuleAt(custom, PlaceKind.Everything));

        static ItemRecord I(long id, long missing = 0, long recycled = 0) => new() { Id = id, Place = new StoredPath(StoredPath.NoVolume, @"\\nas\f\" + id + ".x"), MissingSinceUtc = missing, RecycledUtc = recycled };
        var model = new LibraryModel(VolumeTable.Empty, [], [I(1), I(2, missing: 5), I(11), I(12), I(13), I(14), I(15)], [], null, new MadeTable([
            new MadeRecord { Id = 1, ItemId = 11, SourceItemId = 1, Kind = MadeKind.Picture },
            new MadeRecord { Id = 2, ItemId = 12, SourceItemId = 1, Kind = MadeKind.Moving },
            new MadeRecord { Id = 3, ItemId = 13, SourceItemId = 2, Kind = MadeKind.Picture },               // its original is gone
            new MadeRecord { Id = 4, ItemId = 14, SourceItemId = 1, Kind = MadeKind.Picture, DetachedUtc = 9 }, // taken off
        ]));
        static Tile T(long item, int family) => new() { Folder = @"\\nas\f", File = new FileEntry { Name = item + ".x" }, ItemId = item, Family = family };
        List<Tile> All() => [T(1, 1), T(11, 2), T(11, 2), T(12, 3), T(13, 4), T(14, 5), T(15, 6), T(0, 7)];
        var tiles = All();
        Assert.Equal(0, MadeShow.Filter(tiles, model, AppSettings.MadeAll));
        Assert.Equal(8, tiles.Count);
        // None: the two tied ones go (the one with two tiles counts once); the one whose original is gone, the one taken off
        // and files that are no made files stay.
        Assert.Equal(2, MadeShow.Filter(tiles, model, AppSettings.MadeNone));
        Assert.Equal([1, 13, 14, 15, 0], tiles.Select(t => t.ItemId));
        tiles = All();
        Assert.Equal(1, MadeShow.Filter(tiles, model, AppSettings.MadeMoving));
        Assert.DoesNotContain(tiles, t => t.ItemId == 11);
        Assert.Contains(tiles, t => t.ItemId == 12);
        tiles = All();
        Assert.Equal(1, MadeShow.Filter(tiles, model, AppSettings.MadePictures));
        Assert.DoesNotContain(tiles, t => t.ItemId == 12);
        // The old app's cover files show nowhere as tiles at first, not even in their own folder; one whose original is gone does.
        var old = new LibraryModel(VolumeTable.Empty, [], [I(1), I(2, missing: 5), I(11), I(12), I(13)], [], null, new MadeTable([
            new MadeRecord { Id = 1, ItemId = 11, SourceItemId = 1, Kind = MadeKind.Picture, How = MadeHow.OldApp },
            new MadeRecord { Id = 2, ItemId = 12, SourceItemId = 1, Kind = MadeKind.Moving, How = MadeHow.MovingKey },
            new MadeRecord { Id = 3, ItemId = 13, SourceItemId = 2, Kind = MadeKind.Moving, How = MadeHow.OldApp },
        ]));
        List<Tile> Old() => [T(1, 1), T(11, 2), T(12, 3), T(13, 4)];
        foreach (var place in new[] { PlaceKind.Folder, PlaceKind.Everything, PlaceKind.Tagged }) {
            tiles = Old();
            Assert.Equal(1, MadeShow.Filter(tiles, old, MadeShow.RuleAt(SettingsSnapshot.Empty, place)));
            Assert.Equal([1, 12, 13], tiles.Select(t => t.ItemId));
            tiles = Old();
            Assert.Equal(0, MadeShow.Filter(tiles, old, MadeShow.RuleAt(first, place)));
        }
        tiles = Old();
        Assert.Equal(2, MadeShow.Filter(tiles, old, MadeShow.RuleAt(SettingsSnapshot.Empty, PlaceKind.Uncovered)));
        Assert.Equal([1, 13], tiles.Select(t => t.ItemId));
        // For who never brought anything over, no page is gone through for them.
        Assert.True(MadeShow.ShowsAll(MadeShow.RuleAt(SettingsSnapshot.Empty, PlaceKind.Folder), model));
        Assert.False(MadeShow.ShowsAll(MadeShow.RuleAt(SettingsSnapshot.Empty, PlaceKind.Folder), old));

        // The similar search: an original and what was made from it are kept apart by the same rule.
        var apart = new HashSet<(long, long)>();
        MadeShow.AddApart(apart, model, AppSettings.MadeNone);
        Assert.Equal([(1, 11), (1, 12), (2, 13)], apart.Order());
        apart.Clear();
        MadeShow.AddApart(apart, model, AppSettings.MadeAll);
        Assert.Empty(apart);
    }

    [Fact]
    public async Task Files_found_by_name_are_tied_in_one_go_and_nothing_that_was_there_changes() {
        using var temp = new TempFolder();
        var store = new LibraryStore(temp.File("library.sqlite"));
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        static ItemRecord R(string path, long size = 7) => new() { Place = new StoredPath(StoredPath.NoVolume, path), Size = size, ModifiedFt = 3, CreatedFt = 2 };
        // An original that has a record and a thumbnail already.
        var dog = await store.EnsureItem(R(@"\\nas\v\Dog.mp4", 500) with { Width = 1920, Height = 1080 });
        var cover = await store.AddCover(new CoverRecord { ItemId = dog.Id, Width = 608, Height = 1080, SceneMs = 12000 });
        await store.AddTag(dog.Id, "강아지");
        var (items, rows) = await store.AddFoundMade([
            new(R(@"\\nas\v\앨범 플레이어 편집\Dog_00-00-12.000.gif"), R(@"\\nas\v\Dog.mp4", 999), new MadeRecord { Kind = MadeKind.Moving, How = MadeHow.FoundByName, SceneMs = 12000, CreatedUtc = 77 }),
            new(R(@"\\nas\v\앨범 플레이어 편집\Dog_00-00-12.000 (작게).gif"), R(@"\\nas\v\앨범 플레이어 편집\Dog_00-00-12.000.gif"), new MadeRecord { Kind = MadeKind.Moving, How = MadeHow.Shrunk }),
            new(R(@"\\nas\v\Cat_편집.jpg"), R(@"\\nas\v\Cat.png"), new MadeRecord { Kind = MadeKind.Picture, How = MadeHow.FoundByName }),
        ]);
        Assert.Equal(3, rows.Count);
        Assert.Equal(5, items.Count);
        // The record that was there is the one used, exactly as it was (not the size the list said).
        var all = await store.LoadItems();
        var dogNow = all.Single(i => i.Id == dog.Id);
        Assert.Equal(dog, dogNow);
        Assert.Equal(cover.Id, Assert.Single(await store.LoadCovers()).Id);
        Assert.Equal("강아지", Assert.Single(await store.LoadItemTags()).Tag);
        var table = new MadeTable(await store.LoadMade());
        // The smaller copy went with the video its moving picture was made from, at that scene.
        Assert.Equal(3 - 1, table.Of(dog.Id).Count);
        Assert.All(table.Of(dog.Id), m => Assert.Equal(12000, m.SceneMs));
        Assert.Equal(77, table.Of(dog.Id)[0].CreatedUtc);
        // Asked again (the folder is read again): nothing is added.
        var (_, again) = await store.AddFoundMade([new(R(@"\\nas\v\Cat_편집.jpg"), R(@"\\nas\v\Cat.png"), new MadeRecord { Kind = MadeKind.Picture, How = MadeHow.FoundByName })]);
        Assert.Empty(again);
        // A place whose record waits for a file in the Recycle Bin is left alone.
        var waits = await store.EnsureItem(R(@"\\nas\v\Bird.mp4"));
        await store.Worker.Write(conn => conn.Exec("UPDATE item SET recycled_utc=5 WHERE id=$id", ("$id", waits.Id)));
        var (_, none) = await store.AddFoundMade([new(R(@"\\nas\v\Bird_00-00-01.000.jpg"), R(@"\\nas\v\Bird.mp4"), new MadeRecord { Kind = MadeKind.Picture, How = MadeHow.FoundByName, SceneMs = 1000 })]);
        Assert.Empty(none);
        // A file made right now at a name an older, gone file had: the row says what this one is.
        var gif = all.Single(i => i.Place.Path.EndsWith("Dog_00-00-12.000.gif", StringComparison.Ordinal));
        var cat = all.Single(i => i.Place.Path.EndsWith("Cat.png", StringComparison.Ordinal));
        var (now, added) = await store.AddMade(new MadeRecord { ItemId = gif.Id, SourceItemId = cat.Id, Kind = MadeKind.Moving, How = MadeHow.MovingKey, SceneMs = 5 }, justMade: true);
        Assert.False(added);
        Assert.Equal((cat.Id, MadeHow.MovingKey, 5.0), (now.SourceItemId, now.How, now.SceneMs!.Value));
        Assert.Single(new MadeTable(await store.LoadMade()).Of(dog.Id));

        // A backup takes the ties along, between the records the files have in the other library.
        string backup = temp.File("backup.sqlite");
        await store.ExportForBackup(backup);
        store.Close();
        await store.Closed;
        var other = new LibraryStore(temp.File("other.sqlite"));
        Assert.Equal(DbOpenState.Ready, await other.Opened);
        await other.EnsureItem(R(@"\\nas\x\first.jpg"));   // so the numbers differ
        await other.RestoreFromBackup(backup);
        var there = new MadeTable(await other.LoadMade());
        var items2 = await other.LoadItems();
        long catThere = items2.Single(i => i.Place.Path.EndsWith("Cat.png", StringComparison.Ordinal)).Id;
        Assert.Equal(2, there.Of(catThere).Count);
        await other.RestoreFromBackup(backup);
        Assert.Equal(3, (await other.LoadMade()).Count);
        other.Close();
        await other.Closed;
    }
}
