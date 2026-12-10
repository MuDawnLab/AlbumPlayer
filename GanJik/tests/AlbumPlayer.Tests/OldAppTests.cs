using AlbumPlayer.Data;

namespace AlbumPlayer.Tests;

/// <summary>Bringing things over from the old app (LoveMyShelf): its names, the numbers of a cover's picture, the order of what
/// came in, and what is written and not written twice. (The whole of it, on records the old app's own code made: check.ps1 oldapp.)</summary>
public class OldAppTests {
    [Fact]
    public void The_old_apps_cover_files_are_known_by_their_names() {
        foreach (string yes in new[] { "photo_cover_0123456789abcdef.jpg", "a b-cover-0123456789ABCDEF.webp", "x_cover_0123456789abcdef-upscaled.jpg", "x-cover-0123456789abcdef (2).mp4", "x_cover_0123456789abcdef-upscaled (13).gif" })
            Assert.True(OldAppReader.IsCoverName(yes), yes);
        foreach (string no in new[] { "photo_cover_0123456789abcde.jpg", "photo_cover_0123456789abcdeg.jpg", "photo_cover_0123456789abcdef.png", "photo_cover_0123456789abcdef", "photocover-0123456789abcdef.jpg", "cover.jpg", ".jpg", "photo.jpg" })
            Assert.False(OldAppReader.IsCoverName(no), no);
        Assert.Equal(32, OldAppReader.KeyOf("photo.jpg").Length);
        Assert.Equal(OldAppReader.KeyOf("photo.jpg"), OldAppReader.KeyOf("PHOTO.JPG"));
        string key = new('A', 32);
        Assert.Equal(@"C:\f\p-" + key, OldAppReader.OriginalOf(@"C:\f\p-" + key + "-0123456789"));
        Assert.Equal(@"C:\f\p-" + key, OldAppReader.OriginalOf(@"C:\f\p-" + key));
    }

    [Fact]
    public void A_cover_files_dots_are_told_from_the_black_around_them() {
        // 9:16 of a 1600x1200 photo, inside it: all of the file.
        var inside = OldCoverCut.Of(675, 1200, new CropFraction(0.3, 0, 0.421875, 1), 0, 0.5625);
        Assert.Equal((0, 0, 675, 1200), inside.Source);
        Assert.Equal((675, 1200), (inside.Width, inside.Height));
        Assert.InRange(inside.Frame.Width, 674, 676);
        // The frame reaches past the picture at both sides: black columns in the file, left off with a dot more.
        var columns = OldCoverCut.Of(1800, 800, new CropFraction(-0.5, 0.25, 2, 0.5), 0, 2.25);
        Assert.Equal((451, 0, 898, 800), columns.Source);
        // Past the top and the bottom: the rows are not in the file any more.
        var rows = OldCoverCut.Of(384, 720, new CropFraction(0.35, -0.5, 0.3, 2), 0, 384 / 1440.0);
        Assert.Equal((0, 0, 384, 720), rows.Source);
        Assert.Equal((384, 1440), (rows.Frame.Width, rows.Frame.Height));
        Assert.Equal(720, rows.Padded);
        // The same of a cover that was drawn on: the whole frame is in the file.
        var drawn = OldCoverCut.Of(384, 1440, new CropFraction(0.35, -0.5, 0.3, 2), 0, 384 / 1440.0);
        Assert.Equal((0, 361, 384, 718), drawn.Source);
        // Turned a little: the frame stays whole; rows the old app left off come back as black.
        var (top, bottom) = OldCoverCut.Rows(new CropFraction(0, -1, 1, 3), 5, 1 / 3.0 * 4 / 3);
        Assert.InRange(top, 0.1, 0.34);
        Assert.InRange(bottom, 0.66, 0.9);
        var turned = OldCoverCut.Of(400, (int)Math.Round(900 * (bottom - top)), new CropFraction(0, -1, 1, 3), 5, 400 / 900.0);
        Assert.Equal((400, 900), (turned.Width, turned.Padded));
        Assert.InRange(turned.PadTop, 1, 400);
        // Made bigger, and bigger than a thumbnail may be: the frame is as if it had been made here, the picture 2,400 at most.
        var big = OldCoverCut.Of(4000, 3000, new CropFraction(0, 0, 0.5, 0.5), 0, 4 / 3.0, nativeWidth: 1000);
        Assert.Equal((1000, 750), (big.Frame.Width, big.Frame.Height));
        Assert.Equal((2400, 1800), (big.Width, big.Height));
    }

    [Fact]
    public void What_came_over_goes_after_the_thumbnails_made_here_and_changes_nothing_about_those() {
        static CoverRecord C(long id, double? scene, double? rank = null, bool hidden = false, string outside = "") =>
            new() { Id = id, ItemId = 1, Width = 10, Height = 10, SceneMs = scene, Rank = rank, Hidden = hidden, OutsidePicture = outside };
        long[] Order(params CoverRecord[] covers) => CoverOrder.Sort(covers).Select(c => c.Id).ToArray();
        // By their scenes, and then those that came over, in their own order.
        Assert.Equal([2, 1, 11, 10], Order(C(1, 9000), C(2, 1000), C(10, 10, CoverOrder.After + 2), C(11, 20000, CoverOrder.After + 1)));
        // (One of them without a scene does not make the others forget theirs.)
        Assert.Equal([2, 1, 10], Order(C(1, 9000), C(2, 1000), C(10, null, CoverOrder.After + 1)));
        // Arranged by the person: the same.
        Assert.Equal([1, 2, 3, 10], Order(C(1, 9000, 1), C(2, 1000, 2), C(3, 500), C(10, 10, CoverOrder.After + 1)));
        // A picture from outside goes first among those made here, not before all.
        Assert.Equal([3, 1, 10], Order(C(1, 9000), C(3, null, outside: "outside.jpg"), C(10, null, CoverOrder.After + 1, outside: "outside.png")));
        // Moved by the person, all of them have places as always.
        var moved = CoverOrder.Moved(CoverOrder.Sort([C(1, 9000), C(10, 10, CoverOrder.After + 1)]), 10, -1)!;
        Assert.Equal([(10L, 1.0), (1L, 2.0)], moved);
    }

    static OldCoverToAdd Add(long id, ItemRecord item, string revision, long ticks, double? rank = null) => new(item,
        new CoverRecord { Id = id, ItemId = 0, Width = 608, Height = 1080, SceneMs = 1000, Rank = rank, CreatedUtc = 5, UpdatedUtc = 5 },
        new OldCoverRow { Folder = @"C:\old\Folders\folder-1\p-" + revision, Revision = "grid-" + revision + ".jpg", MadeTicks = ticks, Clip = OldClip.Wanted, Xml = "<photo/>" });

    [Fact]
    public async Task Numbers_are_reserved_and_never_given_twice_and_rows_that_were_there_stay_as_they_are() {
        using var temp = new TempFolder();
        var store = new LibraryStore(temp.File("library.sqlite"));
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        Assert.Equal("", (await store.LoadOldAppState()).State);
        static ItemRecord R(string path) => new() { Place = new StoredPath(StoredPath.NoVolume, path), Size = 7, ModifiedFt = 3, CreatedFt = 2 };
        var dog = await store.EnsureItem(R(@"\\nas\dog.mp4"));
        var mine = await store.AddCover(new CoverRecord { ItemId = dog.Id, Width = 10, Height = 10, SceneMs = 9000 });
        await store.AddTag(dog.Id, "강아지");
        var rows = await store.Worker.Read(conn => conn.Rows("SELECT * FROM cover", r => string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => r.GetValue(i)))));

        var (first, none) = await store.ReserveCoverNumbers(3);
        Assert.True(first > mine.Id);
        Assert.Empty(none);
        var (items, covers) = await store.AddOldCovers([Add(first, R(@"\\nas\dog.mp4") with { Size = 99 }, "a", 1), Add(first + 1, R(@"\\nas\cat.mp4"), "b", 2, rank: 2.5)]);
        Assert.Equal(dog, items.Single(i => i.Id == dog.Id));
        // After the thumbnail made here; where there was none, in the place it had there.
        Assert.Equal(CoverOrder.After + 1, covers[0].Rank);
        Assert.Equal(2.5, covers[1].Rank);
        var all = await store.LoadCovers();
        Assert.Equal(3, all.Count);
        Assert.Equal(rows, (await store.Worker.Read(conn => conn.Rows("SELECT * FROM cover WHERE id=" + mine.Id, r => string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => r.GetValue(i)))))));
        // A thumbnail made after that gets a number of its own.
        Assert.True((await store.AddCover(new CoverRecord { ItemId = dog.Id, Width = 10, Height = 10 })).Id >= first + 3);
        // Reserved and not written (the program ended in between): told the next time.
        var (second, left0) = await store.ReserveCoverNumbers(2);
        Assert.Empty(left0);
        var (third, left) = await store.ReserveCoverNumbers(1);
        Assert.Equal([second, second + 1], left);
        Assert.Equal(second + 2, third);

        // Purged here, its row stays and says that it came in once.
        await store.DeleteCovers([first + 1]);
        var known = await store.LoadOldApp();
        Assert.Equal(2, known.Covers.Count);
        Assert.Equal(0, known.Covers.Single(c => c.Revision == "grid-b.jpg").CoverId);
        Assert.Equal(@"C:\old\Folders\folder-1\p-a", (await store.OldCoverOf(first))!.Folder);

        // Tags: one that was taken off here is not put on again; a tag that was there is left.
        var (_, added) = await store.AddOldTags([new(R(@"\\nas\dog.mp4"), @"Z:\dog.mp4", ["강아지", "여행"])]);
        Assert.Equal([(dog.Id, "여행")], added);
        await store.UntagItems([dog.Id], "여행");
        (_, added) = await store.AddOldTags([new(R(@"\\nas\dog.mp4") with { Id = (await store.LoadOldApp()).TagItems[@"z:\DOG.mp4"] }, @"Z:\dog.mp4", ["강아지", "여행", "새것"])]);
        Assert.Equal([(dog.Id, "새것")], added);
        await store.SetOldAppState("running");
        await store.SetOldAppState("done", "123 E:");
        Assert.Equal(("done", "123 E:"), ((await store.LoadOldAppState()).State, (await store.LoadOldAppState()).Waiting));
        // Its whole picture: only while it is as it came in.
        var small = all.Single(c => c.Id == first);
        Assert.NotNull(await store.WholeOldCover(small with { Width = 1080, Height = 1920, Revision = 2 }, 1));
        Assert.Null(await store.WholeOldCover(small with { Width = 1, Height = 1, Revision = 2 }, 1));
        Assert.Equal((1080, 2), ((await store.LoadCovers()).Single(c => c.Id == first).Width, (await store.LoadCovers()).Single(c => c.Id == first).Revision));
        store.Close();
        await store.Closed;
    }

    [Fact]
    public void The_old_apps_keys_take_their_places_and_the_keys_from_before_come_back() {
        static KeyMap With(params (string Id, KeyCode Key)[] changed) => new(Commands.Viewer, changed.ToDictionary(c => c.Id, c => new KeyChord(c.Key)));
        static string Of(KeyMap map, string id) => KeyNames.Label(map.ChordOf(Commands.Find(id)!));
        static void Whole(KeyMap before, KeyMap after) {
            Assert.True(OldAppKeys.InForce(after));
            foreach (var (id, key) in OldAppKeys.Meant) Assert.Same(Commands.Find(id), after.CommandFor(key));
            // Nothing lost its key, no two have one, and only who had to make room has another.
            var keys = Commands.Viewer.Select(after.ChordOf).Where(k => !k.IsNone).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
            foreach (var c in Commands.Viewer) {
                if (before.ChordOf(c).IsNone) continue;
                Assert.False(after.ChordOf(c).IsNone, c.Id);
                if (!OldAppKeys.Meant.Any(m => m.Id == c.Id || m.Key == before.ChordOf(c))) Assert.Equal(before.ChordOf(c), after.ChordOf(c));
            }
            // Pressed again, nothing is different, and what was before can be read back from its text.
            Assert.Equal(after.Changed, OldAppKeys.Over(after).Changed);
            Assert.Equal(before.Changed, OldAppKeys.Read(OldAppKeys.Write(before))!.Changed);
        }
        var first = OldAppKeys.Over(KeyMap.Defaults);
        Whole(KeyMap.Defaults, first);
        // \ and ] are the part's new-file keys here, so those two move as well (4 and 5 are the brightness keys).
        string[] made = ["coverWindow", "makeCover", "movingWindow", "cutPart", "removePart", "fullScreen"];
        Assert.Equal("1 2 3 6 7 8", string.Join(' ', made.Select(id => Of(first, id))));
        Assert.Equal("saveJpg", first.CommandFor(KeyCode.NumPadDivide, KeyMods.None)!.Id);
        Assert.Equal(OldAppKeys.Meant.Select(m => m.Id).Concat(made), OldAppKeys.Changes(KeyMap.Defaults, first).Select(c => c.Command.Id));
        // Keys the person had changed: kept, or moved to a key of their own where the old app needs it.
        var own = With(("play", KeyCode.BracketRight), ("mute", KeyCode.D1), ("next", KeyCode.Slash), ("makeCover", KeyCode.L));
        var over = OldAppKeys.Over(own);
        Whole(own, over);
        Assert.Equal(("Space", "1", "2", "L"), (Of(over, "play"), Of(over, "mute"), Of(over, "coverWindow"), Of(over, "makeCover")));
        Assert.NotEqual("", Of(over, "next"));
        // A command that made room in an earlier version (the thumbnail's , and .), and second keys.
        var older = With(("play", KeyCode.Period)).WithSecond(Commands.Find("mute")!, new KeyChord(KeyCode.Backspace)).WithSecond(Commands.Find("info")!, new KeyChord(KeyCode.NumPadDivide));
        var late = OldAppKeys.Over(older);
        Whole(older, late);
        Assert.True(late.SecondOf(Commands.Find("mute")!).IsNone);
        Assert.Equal("info", late.CommandFor(KeyCode.NumPadDivide, KeyMods.None)!.Id);
        // Through the settings, as the program keeps them.
        var settings = SettingsSnapshot.Empty.WithViewerKeys(own);
        Assert.Equal(over.Changed, settings.WithViewerKeys(over).ViewerKeys().Changed);
        Assert.Equal(own.Changed, settings.WithViewerKeys(over).WithViewerKeys(OldAppKeys.Read(OldAppKeys.Write(own))!).ViewerKeys().Changed);
        Assert.Null(OldAppKeys.Read(""));
        Assert.Null(OldAppKeys.Read("what"));
        Assert.Contains(KeyCode.F11, Commands.Fixed);
    }
}
