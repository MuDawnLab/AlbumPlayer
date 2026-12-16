using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace AlbumPlayer.Tests;

public class LibraryStoreStep2Tests {
    static async Task<LibraryStore> Open(TempFolder temp) {
        var store = new LibraryStore(temp.File("library.sqlite"));
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        return store;
    }

    static async Task Close(LibraryStore store) {
        store.Close();
        await store.Closed;
    }

    [Fact]
    public async Task Records_made_by_step_1_are_upgraded_and_keep_everything() {
        using var temp = new TempFolder();
        // A file as the first build made it (format 1), with an original and a cover in it.
        using (var conn = DbWorker.Open(temp.File("library.sqlite"))) {
            LibrarySchema.MakeFormat(conn, 1);
            conn.Exec("INSERT INTO volume(id, serial, total_bytes, file_system) VALUES(1, 11, 100, 'NTFS')");
            conn.Exec("INSERT INTO item(id, volume_id, path, added_utc) VALUES(5, 1, '\\Photos\\Cat.jpg', 1)");
            conn.Exec("INSERT INTO cover(item_id, width, height, created_utc, updated_utc) VALUES(5, 800, 600, 1, 1)");
            conn.Exec("INSERT INTO setting(key, value) VALUES('theme', 'dark')");
        }
        var store = await Open(temp);
        Assert.Equal(LibrarySchema.Version, await store.FormatNumber());
        var (volumes, shelf, items, covers) = await store.LoadModelParts();
        Assert.Single(volumes);
        Assert.Empty(shelf);
        Assert.Equal(@"\Photos\Cat.jpg", Assert.Single(items).Place.Path);
        Assert.False(items[0].CaseExact);
        Assert.Equal(800, Assert.Single(covers).Width);
        Assert.False((await store.LoadSettings()).LightTheme);
        // One place is still one record whatever the case.
        var same = await store.EnsureItem(new ItemRecord { Place = new StoredPath(1, @"\photos\CAT.JPG") });
        Assert.Equal(5, same.Id);
        await Close(store);
    }

    [Fact]
    public async Task In_a_case_sensitive_folder_two_names_that_differ_only_in_case_have_two_records() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var upper = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\linux\A.jpg"), CaseExact = true });
        var lower = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\linux\a.jpg"), CaseExact = true });
        Assert.NotEqual(upper.Id, lower.Id);
        // Asked again, each gets its own back.
        Assert.Equal(upper.Id, (await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\linux\A.jpg"), CaseExact = true })).Id);
        Assert.Equal(lower.Id, (await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\linux\a.jpg"), CaseExact = true })).Id);
        await store.AddTag(upper.Id, "위");
        await store.AddTag(lower.Id, "아래");
        var tags = await store.LoadItemTags();
        Assert.Equal("위", tags.Single(t => t.ItemId == upper.Id).Tag);
        Assert.Equal("아래", tags.Single(t => t.ItemId == lower.Id).Tag);
        // In an ordinary folder the same two names are one record, and the records themselves refuse a second.
        var plain = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\win\A.jpg") });
        Assert.Equal(plain.Id, (await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\win\a.jpg") })).Id);
        await Assert.ThrowsAsync<SqliteException>(() => store.Worker.Write(conn =>
            conn.Exec("INSERT INTO item(volume_id, path, added_utc) VALUES(NULL, '\\\\nas\\win\\a.JPG', 1)")));
        var again = (await store.LoadModelParts()).Items;
        Assert.Equal(2, again.Count(i => i.CaseExact));
        await Close(store);
    }

    [Fact]
    public async Task An_added_folder_can_be_moved_hidden_and_left_out_of_the_no_cover_collection() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var a = await store.AddShelfFolder(new StoredPath(StoredPath.NoVolume, @"\\nas\a"));
        var b = await store.AddShelfFolder(new StoredPath(StoredPath.NoVolume, @"\\nas\b"));
        Assert.True(await store.ChangeShelfFolder(b.Id, rank: a.Rank - 1, hidden: true, offUncovered: true));
        var shelf = await store.LoadShelf();
        Assert.Equal([b.Id, a.Id], shelf.Select(f => f.Id));
        Assert.True(shelf[0].Hidden && shelf[0].OffUncovered);
        Assert.False(await store.ChangeShelfFolder(999, hidden: true));
        await Close(store);
    }

    [Fact]
    public async Task A_hint_is_remembered_by_a_hash_of_the_folders_path_never_by_its_name() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        byte[] hash = TileKeys.OfPath(@"E:\내 비밀 폴더");
        Assert.False(await store.HintSeenBefore(LibraryStore.HintAddFolder, hash));
        Assert.True(await store.HintSeenBefore(LibraryStore.HintAddFolder, hash));
        Assert.False(await store.HintSeenBefore(LibraryStore.HintAddFolder, TileKeys.OfPath(@"E:\other")));
        await Close(store);
        // The folder's name is nowhere in the file.
        byte[] file = File.ReadAllBytes(temp.File("library.sqlite"));
        Assert.Equal(-1, file.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes("비밀")));
        Assert.Equal(-1, file.AsSpan().IndexOf(System.Text.Encoding.Unicode.GetBytes("비밀")));
    }
}

/// <summary>Format 4 (what was made from an original stays tied to it): going up from format 3 changes no row that
/// was there, a copy of the older file stays beside it, and the ties hold through everything that happens to either file.</summary>
public class LibraryFormat4Tests {
    static async Task<LibraryStore> Open(TempFolder temp) {
        var store = new LibraryStore(temp.File("library.sqlite"));
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        return store;
    }

    static async Task Close(LibraryStore store) {
        store.Close();
        await store.Closed;
    }

    // Every row of every table of a file, as text, in a fixed order.
    static Dictionary<string, List<string>> Dump(string file) {
        var all = new Dictionary<string, List<string>>();
        using var conn = DbWorker.Open(file, readOnly: true);
        foreach (string table in conn.Rows("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name", r => r.GetString(0))) {
            var rows = conn.Rows("SELECT * FROM " + table, r => {
                var cells = new List<string>();
                for (int i = 0; i < r.FieldCount; i++)
                    cells.Add(r.GetName(i) + "=" + (r.IsDBNull(i) ? "NULL" : r.GetValue(i) is byte[] bytes ? Convert.ToHexString(bytes) : Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)));
                return string.Join("|", cells);
            });
            rows.Sort(StringComparer.Ordinal);
            all[table] = rows;
        }
        return all;
    }

    // The rows of a file of an older format as they are to be in this one: a thumbnail's row has one more value, empty, in format 6
    // (the spots), one more in format 7 (the brightness rule's numbers), one more in format 8 (the light and dark parts, vibrance) and
    // one more, NULL, in format 9 (where the few seconds start).
    static List<string> AsNow(string table, List<string> rows) => table == "cover"
        ? rows.Select(r => r.Contains("|spots=") ? r : r + "|spots=").Select(r => r.Contains("|light=") ? r : r + "|light=")
            .Select(r => r.Contains("|tones=") ? r : r + "|tones=").Select(r => r.Contains("|clip_from_ms=") ? r : r + "|clip_from_ms=NULL").ToList() : rows;

    // A file as the build before made it (format 3), with something in every table.
    static void MakeFormat3(string file) {
        using var conn = DbWorker.Open(file);
        LibrarySchema.MakeFormat(conn, 3);
        conn.Exec("INSERT INTO meta(key, value) VALUES('created_utc', '5'), ('created_by', '1.0.0'), ('batch_seq', '7')");
        conn.Exec("INSERT INTO volume(id, serial, total_bytes, file_system, label, drive_kind, last_letter, last_seen_utc) VALUES(1, 11, 100, 'NTFS', 'Data', 1, 'D', 9), (2, 22, 200, 'exFAT', '여행', 2, 'E', 8)");
        conn.Exec("INSERT INTO shelf_folder(id, volume_id, path, rank, hidden, off_uncovered, generation, added_utc) VALUES(1, 1, '\\Photos', 1.5, 0, 1, 3, 4), (2, NULL, '\\\\nas\\share', 2, 1, 0, 1, 5)");
        conn.Exec("""
            INSERT INTO item(id, volume_id, path, size, modified_ft, created_ft, file_id, signature, kind, width, height, duration_ms, missing_since_utc, added_utc, case_exact, recycled_utc) VALUES
            (5, 1, '\Photos\Cat.jpg', 10, 20, 30, 40, NULL, 1, 800, 600, 0, 0, 1, 0, 0),
            (6, 2, '\Trip\강아지 산책.mp4', 11, 21, 31, 0, x'0102ff', 2, 1920, 1080, 61000, 77, 2, 0, 0),
            (7, 1, '\Photos\Cat.jpg', 12, 22, 32, 42, NULL, 1, 0, 0, 0, 88, 3, 0, 99),
            (8, NULL, '\\nas\linux\A.jpg', 1, 2, 3, 0, NULL, 1, 0, 0, 0, 0, 4, 1, 0),
            (9, NULL, '\\nas\linux\a.jpg', 1, 2, 3, 0, NULL, 1, 0, 0, 0, 0, 4, 1, 0)
            """);
        conn.Exec("""
            INSERT INTO cover(id, item_id, rank, scene_ms, width, height, crop_x, crop_y, crop_w, crop_h, rotation, brightness, contrast, saturation, temperature, sharpness,
                drawings, hidden, trashed_utc, outside_picture, has_clip, clip_ms, revision, upscale_choice, created_utc, updated_utc) VALUES
            (1, 5, NULL, NULL, 800, 600, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, '', 0, 0, '', 0, 0, 1, 0, 100, 100),
            (2, 6, 2.5, 12345.678, 608, 1080, 0.1, 0.2, 0.3, 0.4, -7.5, 10, -20, 30, -40, 50, 'lines', 1, 0, 'outside.png', 1, 5000, 4, 2, 200, 300),
            (3, 7, NULL, NULL, 10, 10, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, '', 0, 555, '', 0, 0, 1, 0, 400, 400)
            """);
        conn.Exec("INSERT INTO tag(id, name, rank, created_utc) VALUES(1, '강아지', 0, 1), (2, 'Trip', 1, 2)");
        conn.Exec("INSERT INTO item_tag(item_id, tag_id) VALUES(5, 1), (6, 1), (6, 2), (7, 2)");
        conn.Exec("INSERT INTO person(id, tag_id, name, created_utc) VALUES(1, 1, '멍멍', 3)");
        conn.Exec("INSERT INTO face(id, item_id, cover_id, person_id, x, y, w, h, score, embedding, model, created_utc) VALUES(1, 5, 1, 1, 0.1, 0.2, 0.3, 0.4, 0.9, x'aabb', 'm', 6)");
        conn.Exec("INSERT INTO setting(key, value) VALUES('theme', 'dark'), ('coverFull', '1')");
        conn.Exec("INSERT INTO not_same(item_a, item_b, decided_utc) VALUES(5, 6, 7)");
        conn.Exec("INSERT INTO seen_hint(kind, hash, at_utc) VALUES(1, x'00ff', 8)");
        conn.Exec("""
            INSERT INTO job(id, kind, state, source_volume_id, source_path, target_volume_id, target_path, item_id, total_bytes, source_size, source_modified_ft, source_file_id,
                source_serial, queue_rank, batch_id, options, error, created_utc, updated_utc)
            VALUES(1, 1, 5, 1, '\Photos\b.jpg', 2, '\Trip', 0, 9, 9, 8, 7, 11, 1, 7, 'opt', 'why', 1, 2)
            """);
        conn.Exec("INSERT INTO job_step(job_id, seq, step, bytes_done, temp_name, placed_name, copy_volume_serial, copy_file_id, copy_size, copy_modified_ft, note, at_utc) VALUES(1, 1, 1, 0, '', '', 0, 0, 0, 0, '', 1), (1, 2, 2, 5, 't', 'p', 22, 3, 9, 8, 'n', 2)");
    }

    [Fact]
    public async Task Going_from_format_3_to_4_changes_no_row_that_was_there_and_keeps_a_copy_of_the_older_file() {
        using var temp = new TempFolder();
        string file = temp.File("library.sqlite");
        MakeFormat3(file);
        var before = Dump(file);
        Assert.DoesNotContain("made", before.Keys);

        var store = await Open(temp);
        Assert.Equal(LibrarySchema.Version, await store.FormatNumber());
        Assert.Empty(await store.LoadMade());
        await Close(store);

        var after = Dump(file);
        Assert.Empty(after["made"]);
        // Every table that was there has exactly the rows it had, cell for cell.
        foreach (var (table, rows) in before) Assert.Equal(AsNow(table, rows), after[table]);
        string[] added = ["made", "old_cover", "old_tag", "old_folder", "viewed", "resume", "audio_sync"];
        Assert.All(added, table => Assert.Empty(after[table]));
        Assert.Equal(before.Keys.Concat(added).Order(), after.Keys.Order());

        // The copy is the older file, whole: format 3, our mark, the same rows.
        string copy = LibrarySchema.CopyName(file, 3);
        Assert.True(File.Exists(copy));
        Assert.False(File.Exists(copy + ".part"));
        using (var conn = DbWorker.Open(copy, readOnly: true)) {
            Assert.Equal(3, conn.Long("PRAGMA user_version"));
            Assert.Equal(LibrarySchema.ApplicationId, conn.Long("PRAGMA application_id"));
        }
        var kept = Dump(copy);
        Assert.Equal(before.Keys.Order(), kept.Keys.Order());
        foreach (var (table, rows) in before) Assert.Equal(rows, kept[table]);

        // Opened again, nothing more happens to it (and the copy is not made anew).
        var copied = File.GetLastWriteTimeUtc(copy);
        store = await Open(temp);
        var (volumes, shelf, items, covers) = await store.LoadModelParts();
        Assert.Equal(2, volumes.Count);
        Assert.Equal(2, shelf.Count);
        Assert.Equal(5, items.Count);
        Assert.Equal(3, covers.Count);
        Assert.Equal(99, items.Single(i => i.Id == 7).RecycledUtc);
        Assert.Equal(12345.678, covers.Single(c => c.Id == 2).SceneMs);
        await Close(store);
        Assert.Equal(copied, File.GetLastWriteTimeUtc(copy));
        foreach (var (table, rows) in before) Assert.Equal(AsNow(table, rows), Dump(file)[table]);
    }

    [Fact]
    public async Task When_the_copy_cant_be_made_the_older_file_is_left_exactly_as_it_was() {
        using var temp = new TempFolder();
        string file = temp.File("library.sqlite");
        MakeFormat3(file);
        var before = Dump(file);
        // Something is in the way of the copy: a folder where its unfinished file would be written.
        Directory.CreateDirectory(LibrarySchema.CopyName(file, 3) + ".part");
        var store = new LibraryStore(file);
        Assert.Equal(DbOpenState.Failed, await store.Opened);
        await Close(store);
        using (var conn = DbWorker.Open(file, readOnly: true)) Assert.Equal(3, conn.Long("PRAGMA user_version"));
        var after = Dump(file);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (table, rows) in before) Assert.Equal(rows, after[table]);
        // With the way clear, the next start goes up as usual.
        Directory.Delete(LibrarySchema.CopyName(file, 3) + ".part");
        store = await Open(temp);
        Assert.Equal(LibrarySchema.Version, await store.FormatNumber());
        await Close(store);
        foreach (var (table, rows) in before) Assert.Equal(AsNow(table, rows), Dump(file)[table]);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public async Task Going_from_format_4_5_6_7_8_or_9_to_this_one_changes_no_row_that_was_there_and_keeps_a_copy_of_the_older_file(int have) {
        using var temp = new TempFolder();
        string file = temp.File("library.sqlite");
        MakeFormat3(file);
        using (var conn = DbWorker.Open(file)) {
            LibrarySchema.MakeNextFormat(conn);
            conn.Exec("INSERT INTO made(id, item_id, source_item_id, kind, how, scene_ms, end_ms, recipe, detached_utc, created_utc) VALUES(1, 5, 6, 2, 3, 1000.5, 4000, '', 0, 50), (2, 8, NULL, 1, 6, NULL, NULL, '', 70, 60)");
            if (have >= 5) {
                LibrarySchema.MakeNextFormat(conn);
                conn.Exec("INSERT INTO old_cover(id, folder, revision, made_ticks, item_id, cover_id, state, clip, tied, cover_file, motion_file, xml, brought_utc) VALUES(1, 'f', 'grid-1.jpg', 9, 6, 2, 1, 1, 0, 'c.jpg', 'm.gif', '<photo/>', 80)");
                conn.Exec("INSERT INTO old_tag(item_id, tag, source) VALUES(6, 'Trip', 's')");
                conn.Exec("INSERT INTO old_folder(source, volume_id, path, brought_utc) VALUES('D:\\a', 1, '\\a', 81)");
            }
            if (have >= 6) {
                LibrarySchema.MakeNextFormat(conn);
                conn.Exec("UPDATE cover SET spots='made in format 6' WHERE id=2");
            }
            if (have >= 7) {
                LibrarySchema.MakeNextFormat(conn);
                conn.Exec("UPDATE cover SET light='made in format 7' WHERE id=2");
            }
            if (have >= 8) {
                LibrarySchema.MakeNextFormat(conn);
                conn.Exec("UPDATE cover SET tones='made in format 8' WHERE id=2");
            }
            if (have >= 9) {
                LibrarySchema.MakeNextFormat(conn);
                conn.Exec("UPDATE cover SET clip_from_ms=NULL WHERE id=2");
            }
            if (have >= 10) {
                LibrarySchema.MakeNextFormat(conn);
            }
        }
        var before = Dump(file);
        Assert.Equal(have >= 5, before.ContainsKey("old_cover"));
        var store = await Open(temp);
        Assert.Equal(11, LibrarySchema.Version);
        Assert.Equal(11, await store.FormatNumber());
        Assert.Equal(2, (await store.LoadMade()).Count);
        // (A spots text that can't be read is no spots.)
        Assert.All(await store.LoadCovers(), c => Assert.True(c.Spots.IsEmpty));
        // Every thumbnail that was there is read with the first numbers of the brightness rule.
        Assert.All(await store.LoadCovers(), c => Assert.Null(c.Adjust.Numbers));
        // ...and without the light parts, the dark parts and vibrance of format 8 (a text that can't be read is none of them)...
        Assert.All(await store.LoadCovers(), c => Assert.False(c.Adjust.HasMore));
        // ...and with its few seconds at its scene, as before format 9.
        Assert.All(await store.LoadCovers(), c => Assert.Null(c.ClipFromMs));
        await Close(store);
        var after = Dump(file);
        // (Format 10 brought viewed/resume; format 11 brought audio_sync: empty at first.)
        string[] added = have >= 10 ? ["audio_sync"] : have >= 5 ? ["viewed", "resume", "audio_sync"] : ["old_cover", "old_tag", "old_folder", "viewed", "resume", "audio_sync"];
        Assert.All(added, table => Assert.Empty(after[table]));
        foreach (var (table, rows) in before) Assert.Equal(AsNow(table, rows), after[table]);
        Assert.Equal(before.Keys.Concat(added).Order(), after.Keys.Order());
        string copy = LibrarySchema.CopyName(file, have);
        Assert.True(File.Exists(copy) && !File.Exists(copy + ".part"));
        using (var conn = DbWorker.Open(copy, readOnly: true)) Assert.Equal(have, conn.Long("PRAGMA user_version"));
        var kept = Dump(copy);
        Assert.Equal(before.Keys.Order(), kept.Keys.Order());
        foreach (var (table, rows) in before) Assert.Equal(rows, kept[table]);
        // A copy that can't be made leaves the older file as it was (see the test before this one for what happens then).
        Directory.CreateDirectory(temp.File("again"));
        string other = Path.Combine(temp.File("again"), "library.sqlite");
        File.Copy(copy, other);
        Directory.CreateDirectory(LibrarySchema.CopyName(other, have) + ".part");
        var blocked = new LibraryStore(other);
        Assert.Equal(DbOpenState.Failed, await blocked.Opened);
        await Close(blocked);
        using (var conn = DbWorker.Open(other, readOnly: true)) Assert.Equal(have, conn.Long("PRAGMA user_version"));
        foreach (var (table, rows) in before) Assert.Equal(rows, Dump(other)[table]);
    }

    [Fact]
    public async Task A_new_file_of_format_4_keeps_no_copy_and_a_made_file_is_tied_once() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        Assert.Empty(Directory.GetFiles(temp.Path, "library.sqlite.format-*"));
        var original = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\v\Dog.mp4") });
        var gif = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\v\edits\Dog_00-00-12.000.gif") });
        var (made, added) = await store.AddMade(new MadeRecord { ItemId = gif.Id, SourceItemId = original.Id, Kind = MadeKind.Moving, How = MadeHow.MovingKey, SceneMs = 12000, EndMs = 15000 });
        Assert.True(added);
        Assert.True(made.Tied);
        // Noted again (found by its name later, say): the first row stands.
        var (again, addedAgain) = await store.AddMade(new MadeRecord { ItemId = gif.Id, SourceItemId = original.Id, Kind = MadeKind.Moving, How = MadeHow.FoundByName });
        Assert.False(addedAgain);
        Assert.Equal(made.Id, again.Id);
        Assert.Equal(MadeHow.MovingKey, again.How);
        await Assert.ThrowsAsync<ArgumentException>(() => store.AddMade(new MadeRecord { ItemId = original.Id, SourceItemId = original.Id, Kind = MadeKind.Picture }));

        // Taken off its original: the row stays (so the name does not tie it again), and both records are as they were.
        var off = await store.SetMadeDetached(made.Id, 50);
        Assert.False(off!.Tied);
        Assert.False((await store.AddMade(new MadeRecord { ItemId = gif.Id, SourceItemId = original.Id, Kind = MadeKind.Moving, How = MadeHow.FoundByName })).Added);
        Assert.True((await store.SetMadeDetached(made.Id, 0))!.Tied);

        // The made file is renamed: its record follows it (as any record does), and the tie is still between the same two.
        var moved = await store.FollowItem(gif.Id, new StoredPath(StoredPath.NoVolume, @"\\nas\v\edits\강아지.gif"), null);
        Assert.NotNull(moved);
        var rows = await store.LoadMade();
        var table = new MadeTable(rows);
        Assert.Equal(gif.Id, Assert.Single(table.Of(original.Id)).ItemId);
        Assert.Equal(original.Id, table.SourceOf(gif.Id));
        // The covers, tags and items tables hold nothing new but the two records.
        Assert.Equal(2, (await store.LoadItems()).Count);
        Assert.Empty(await store.LoadCovers());
        await Close(store);
    }
}

public class CacheStoreStep2Tests {
    static FolderListing Listing(string path) => new() {
        Path = path, CaseSensitive = false,
        Files = [
            new FileEntry { Name = "a2.jpg", Size = 10, ModifiedFt = 5, CreatedFt = 4, FileId = 77, Kind = MediaKind.Photo, Width = 448, Height = 336, TileSaved = true },
            new FileEntry { Name = "a10.mp4", Size = 20, ModifiedFt = 6, Kind = MediaKind.Video },
        ],
        Folders = [new SubfolderEntry { Name = "sub", ModifiedFt = 9 }, new SubfolderEntry { Name = "숨김", Hidden = true, System = true, Link = true }],
        Subtitles = ["a10.srt"],
    };

    static byte[] Key(byte b) => Enumerable.Repeat(b, 16).ToArray();

    [Fact]
    public async Task A_folders_list_comes_back_as_it_went_in_marked_as_remembered() {
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        var place = new StoredPath(3, @"\Photos");
        var listing = Listing(@"E:\Photos");
        await store.SaveListing(place, 1, 1, 0, CacheStore.RowsOf(listing, f => Key(1)), listing.CaseSensitive);
        var remembered = await store.LoadFolder(place);
        var back = CacheStore.ListingOf(@"F:\Photos\", remembered!);   // the drive came back under another letter
        Assert.Equal(@"F:\Photos", back.Path);
        Assert.True(back.Remembered);
        Assert.Equal(["a2.jpg", "a10.mp4"], back.Files.Select(f => f.Name));   // File Explorer's order, not the table's
        Assert.Equal((448, 336, true, 77UL), (back.Files[0].Width, back.Files[0].Height, back.Files[0].TileSaved, back.Files[0].FileId));
        Assert.False(back.Files[1].TileSaved);
        Assert.Equal(MediaKind.Video, back.Files[1].Kind);
        Assert.Equal(["sub", "숨김"], back.Folders.Select(f => f.Name));
        Assert.True(back.Folders[1].Hidden && back.Folders[1].System && back.Folders[1].Link && !back.Folders[0].Hidden);
        Assert.Equal(["a10.srt"], back.Subtitles);
        Assert.Null(await store.LoadFolder(new StoredPath(3, @"\Nothing")));
        store.Close();
        await store.Closed;
    }

    [Fact]
    public async Task Everything_remembered_is_read_in_one_go_folder_by_folder() {
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        for (int i = 0; i < 30; i++)
            await store.SaveListing(new StoredPath(3, @"\P\" + i), i % 2 + 1, 1, 0, CacheStore.RowsOf(Listing(@"E:\P\" + i), _ => null));
        var all = await store.LoadFolders();
        Assert.Equal(30, all.Count);
        Assert.All(all, f => Assert.Equal(5, f.Rows.Count));   // two files, a subtitle and two folders each
        Assert.Equal(15, (await store.LoadFolders(shelfFolderId: 2)).Count);
        store.Close();
        await store.Closed;
    }

    [Fact]
    public async Task A_list_read_for_a_folder_that_was_taken_out_meanwhile_is_not_written() {
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        var place = new StoredPath(3, @"\Photos");
        Assert.Equal(0, await store.SaveListing(place, 1, 1, 0, CacheStore.RowsOf(Listing(@"E:\Photos"), _ => null), stillWanted: () => false));
        Assert.Null(await store.LoadFolder(place));
        Assert.True(await store.SaveListing(place, 1, 1, 0, CacheStore.RowsOf(Listing(@"E:\Photos"), _ => null), stillWanted: () => true) > 0);
        store.Close();
        await store.Closed;
    }

    [Fact]
    public async Task What_tile_making_learned_is_noted_only_for_the_file_it_was_made_from() {
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        var place = new StoredPath(3, @"\Photos");
        await store.SaveListing(place, 1, 1, 0, CacheStore.RowsOf(Listing(@"E:\Photos"), _ => null));
        Assert.True(await store.NoteTile(place, "a10.mp4", 20, 6, 448, 252, Key(7), 9000, 448, 252));
        Assert.False(await store.NoteTile(place, "a10.mp4", 21, 6, 100, 100, Key(8), 9000, 100, 100));   // the file changed since
        var rows = (await store.LoadFolder(place))!.Rows;
        var video = rows.Single(r => r.Name == "a10.mp4");
        Assert.Equal((448, 252), (video.Width, video.Height));
        Assert.Equal(Key(7), video.TileKey);
        // A size learned without a saved picture (a folder being looked at before its tile is kept) leaves the key alone.
        Assert.True(await store.NoteTile(place, "a10.mp4", 20, 6, 0, 0, null, 0, 0, 0));
        Assert.Equal(Key(7), (await store.LoadFolder(place))!.Rows.Single(r => r.Name == "a10.mp4").TileKey);
        Assert.Equal(18000, await store.TileBytes());
        store.Close();
        await store.Closed;
    }

    [Fact]
    public async Task Past_the_limit_the_tile_pictures_not_used_for_longest_go_first() {
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        var place = new StoredPath(3, @"\Photos");
        var files = Enumerable.Range(0, 10).Select(i => new FileEntry { Name = $"f{i}.jpg", Size = i, ModifiedFt = 1, Kind = MediaKind.Photo }).ToArray();
        await store.SaveListing(place, 1, 1, 0, CacheStore.RowsOf(new FolderListing { Path = @"E:\Photos", Files = files }, _ => null));
        for (int i = 0; i < 10; i++) {
            await store.NoteTile(place, $"f{i}.jpg", i, 1, 100, 100, Key((byte)i), 1000, 100, 100);
            await store.Worker.Write(conn => conn.Exec("UPDATE tile SET last_used_utc=$t WHERE key=$k", ("$t", 100 + i), ("$k", Key((byte)i))));
        }
        Assert.Empty(await store.TrimTiles(10000));   // exactly at the limit: nothing goes
        // The oldest two were looked at just now.
        await store.TouchTiles([Key(0), Key(1)]);
        var gone = await store.TrimTiles(8000);       // down to nine tenths of the limit: 7,200, so three go
        Assert.Equal([Key(2), Key(3), Key(4)], gone);
        Assert.Equal(7000, await store.TileBytes());
        var rows = (await store.LoadFolder(place))!.Rows;
        Assert.Null(rows.Single(r => r.Name == "f3.jpg").TileKey);       // the grid will make it again when it is next seen
        Assert.NotNull(rows.Single(r => r.Name == "f0.jpg").TileKey);
        await store.ForgetTile(Key(9));
        Assert.Null((await store.LoadFolder(place))!.Rows.Single(r => r.Name == "f9.jpg").TileKey);
        store.Close();
        await store.Closed;
    }

    [Fact]
    public async Task Taking_a_folder_out_gives_back_the_tile_pictures_only_it_used() {
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        var outer = new StoredPath(3, @"\Photos");
        var inner = new StoredPath(3, @"\Photos\Trip");
        var one = new FolderListing { Path = @"E:\Photos", Files = [new FileEntry { Name = "a.jpg", Size = 1, ModifiedFt = 1, Kind = MediaKind.Photo }] };
        await store.SaveListing(outer, shelfFolderId: 1, 1, 0, CacheStore.RowsOf(one, _ => null));
        await store.SaveListing(inner, shelfFolderId: 2, 1, 0, CacheStore.RowsOf(one, _ => null));   // a folder inside, added on its own
        await store.NoteTile(outer, "a.jpg", 1, 1, 10, 10, Key(1), 500, 10, 10);
        await store.NoteTile(inner, "a.jpg", 1, 1, 10, 10, Key(2), 500, 10, 10);
        var (folders, keys) = await store.ForgetShelfFolderWithTiles(1);
        Assert.Equal(1, folders);
        Assert.Equal([Key(1)], keys);
        Assert.NotNull(await store.LoadFolder(inner));   // the inner folder keeps its list and its picture
        Assert.Equal(500, await store.TileBytes());
        store.Close();
        await store.Closed;
    }
}

public class FolderReaderTests {
    static void Touch(string path, int bytes = 3) => File.WriteAllBytes(path, new byte[bytes]);

    [Fact]
    public void A_folder_is_listed_in_one_pass_without_looking_inside_its_folders() {
        using var temp = new TempFolder();
        Touch(temp.File("b10.jpg"), 7);
        Touch(temp.File("b2.JPG"), 5);
        Touch(temp.File("clip.mp4"));
        Touch(temp.File("clip.srt"));
        Touch(temp.File("notes.txt"));
        Touch(temp.File("secret.png"));
        File.SetAttributes(temp.File("secret.png"), FileAttributes.Hidden);
        Directory.CreateDirectory(temp.File("zeta"));
        Directory.CreateDirectory(temp.File("Alpha"));
        Directory.CreateDirectory(temp.File("hidden folder"));
        new DirectoryInfo(temp.File("hidden folder")).Attributes |= FileAttributes.Hidden;
        Touch(Path.Combine(temp.File("zeta"), "inside.jpg"));

        var listing = FolderReader.Read(temp.Path + "\\", trustFileIds: true);
        Assert.Equal(temp.Path, listing.Path);
        Assert.Equal(["b2.JPG", "b10.jpg", "clip.mp4"], listing.Files.Select(f => f.Name));   // File Explorer's order; no text file, no hidden file
        Assert.Equal([5L, 7L, 3L], listing.Files.Select(f => f.Size));
        Assert.All(listing.Files, f => Assert.True(f.ModifiedFt > 0 && f.CreatedFt > 0));
        Assert.Equal(["clip.srt"], listing.Subtitles);
        Assert.Equal(["Alpha", "hidden folder", "zeta"], listing.Folders.Select(f => f.Name));
        Assert.True(listing.Folders[1].Hidden);
        Assert.False(listing.Folders[0].Hidden || listing.Folders[0].Link);
        Assert.False(listing.CaseSensitive);
        Assert.False(listing.Remembered);
        // On this drive (the temp folder is on a local NTFS disk) every file has its number, and they differ.
        if (listing.Files.All(f => f.FileId != 0)) Assert.Equal(3, listing.Files.Select(f => f.FileId).Distinct().Count());
        Assert.All(FolderReader.Read(temp.Path, trustFileIds: false).Files, f => Assert.Equal(0UL, f.FileId));
        Assert.Equal(["Alpha", "zeta"], FolderReader.Subfolders(temp.Path));
    }

    [Fact]
    public void A_folder_that_is_not_there_says_so_and_a_path_is_told_apart() {
        using var temp = new TempFolder();
        Assert.Throws<DirectoryNotFoundException>(() => FolderReader.Read(temp.File("nothing here"), false));
        Assert.Empty(FolderReader.Subfolders(temp.File("nothing here")));
        Touch(temp.File("a.jpg"));
        Assert.Equal(FolderReader.PathKind.File, FolderReader.KindOf(temp.File("a.jpg")));
        Assert.Equal(FolderReader.PathKind.Folder, FolderReader.KindOf(temp.Path));
        Assert.Equal(FolderReader.PathKind.Missing, FolderReader.KindOf(temp.File("b.jpg")));
    }

    [Fact]
    public void A_very_deep_folder_is_read_too() {
        using var temp = new TempFolder();
        string deep = temp.Path;
        while (deep.Length < 300) deep = Path.Combine(deep, "a folder with a fairly long name " + deep.Length);
        Directory.CreateDirectory(@"\\?\" + deep);
        File.WriteAllBytes(@"\\?\" + Path.Combine(deep, "far down.jpg"), [1]);
        Assert.Equal("far down.jpg", Assert.Single(FolderReader.Read(deep, false).Files).Name);
    }

    [Fact]
    public void Reading_stops_when_told_to() {
        using var temp = new TempFolder();
        var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => FolderReader.Read(temp.Path, false, stop.Token));
    }
}

public class ComputerScanTests {
    static void Photo(string folder, string name = "a.jpg") {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name), [1, 2, 3]);
    }

    [Fact]
    public void Folders_with_photos_are_found_and_the_usual_ones_are_left_out() {
        using var temp = new TempFolder();
        Photo(temp.File("Photos"));
        Photo(temp.File(@"Photos\Trip\Day 1"), "clip.mp4");
        Directory.CreateDirectory(temp.File("Empty"));
        File.WriteAllText(temp.File(@"Empty\notes.txt"), "x");
        Photo(temp.File(@"Users\me\AppData\Local\cache"));          // AppData anywhere: left out
        Photo(temp.File(@"code\node_modules\icons"));               // and node_modules
        Photo(temp.File("Hidden"));
        new DirectoryInfo(temp.File("Hidden")).Attributes |= FileAttributes.Hidden;
        Photo(temp.File(@"Taken out\deep"));
        Photo(temp.File("Windows"));                                 // only left out right on a drive, which this is not

        var progress = new ScanProgress();
        var request = new ScanRequest { Roots = [temp.Path], AskEverything = false, Excluded = p => PathText.IsUnder(p, temp.File("Taken out")) };
        var found = ComputerScan.Run(request, progress, CancellationToken.None);
        Assert.Equal(new[] { temp.File("Photos"), temp.File(@"Photos\Trip\Day 1"), temp.File("Windows") }.Order(), found.Select(l => l.Path).Order());
        Assert.Equal("clip.mp4", found.Single(l => l.Path.EndsWith("Day 1")).Files.Single().Name);
        Assert.Equal(3, progress.PictureFolders);
        Assert.True(progress.Folders >= 8);
        Assert.False(progress.FromEverything);

        // With hidden folders asked for, and system ones no longer left out.
        var all = ComputerScan.Run(new ScanRequest { Roots = [temp.Path], AskEverything = false, Hidden = true, SkipSystem = false }, new ScanProgress(), CancellationToken.None);
        Assert.Contains(all, l => l.Path == temp.File("Hidden"));
        Assert.Contains(all, l => l.Path.EndsWith(@"AppData\Local\cache"));
        Assert.Contains(all, l => l.Path.EndsWith(@"Taken out\deep"));
    }

    [Fact]
    public void The_rules_for_leaving_a_folder_out_are_the_old_apps() {
        var request = new ScanRequest();
        Assert.True(ComputerScan.Skip("Windows", false, false, top: true, @"C:\Windows", request));
        Assert.False(ComputerScan.Skip("Windows", false, false, top: false, @"C:\a\Windows", request));
        Assert.True(ComputerScan.Skip("Program Files (x86)", false, false, true, @"C:\Program Files (x86)", request));
        Assert.True(ComputerScan.Skip("appdata", false, false, false, @"C:\Users\me\AppData", request));
        Assert.True(ComputerScan.Skip(".git", false, false, false, @"C:\code\.git", request));
        Assert.True(ComputerScan.Skip("x", hidden: true, false, false, @"C:\x", request));
        Assert.True(ComputerScan.Skip("x", false, system: true, false, @"C:\x", request));
        Assert.False(ComputerScan.Skip("Photos", false, false, true, @"C:\Photos", request));
        var wide = new ScanRequest { Hidden = true, SkipSystem = false };
        Assert.False(ComputerScan.Skip("Windows", true, true, true, @"C:\Windows", wide));
    }

    [Fact]
    public void A_stopped_look_keeps_what_it_found_and_two_roots_that_overlap_count_a_folder_once() {
        using var temp = new TempFolder();
        Photo(temp.File("Photos"));
        var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Empty(ComputerScan.Run(new ScanRequest { Roots = [temp.Path], AskEverything = false }, new ScanProgress(), stop.Token));
        var twice = ComputerScan.Run(new ScanRequest { Roots = [temp.Path, temp.File("Photos")], AskEverything = false, RootsAtOnce = 2 }, new ScanProgress(), CancellationToken.None);
        Assert.Single(twice);
    }

    [Fact]
    public void Everythings_own_settings_decide_whether_it_can_be_trusted() {
        var plain = EverythingSettings.Parse(new Dictionary<string, string>());
        Assert.True(plain.Usable(wantHidden: true, skipSystem: false));
        var noHidden = EverythingSettings.Parse(new Dictionary<string, string> { ["exclude_hidden_files_and_folders"] = "1" });
        Assert.False(noHidden.Usable(wantHidden: true, skipSystem: true));   // we want hidden folders and it leaves them out
        Assert.True(noHidden.Usable(wantHidden: false, skipSystem: true));
        var noSystem = EverythingSettings.Parse(new Dictionary<string, string> { ["exclude_system_files_and_folders"] = "1" });
        Assert.False(noSystem.Usable(false, skipSystem: false));
        Assert.True(noSystem.Usable(false, skipSystem: true));
        var filtered = EverythingSettings.Parse(new Dictionary<string, string> { ["exclude_files"] = "*.tmp" });
        Assert.False(filtered.Usable(false, true));
        var folders = EverythingSettings.Parse(new Dictionary<string, string> { ["exclude_folders"] = "\"C:\\\\Temp\",D:\\Old\\" });
        Assert.Equal([@"C:\Temp", @"D:\Old"], folders.ExcludedFolders);
        Assert.True(folders.Usable(false, true));
        var pattern = EverythingSettings.Parse(new Dictionary<string, string> { ["exclude_folders"] = "C:\\*\\cache" });
        Assert.False(pattern.Usable(false, true));   // a pattern can't be read the plain way
        var off = EverythingSettings.Parse(new Dictionary<string, string> { ["exclude_list_enabled"] = "0", ["exclude_files"] = "*.tmp" });
        Assert.True(off.Usable(false, true));
        Assert.Equal(["a", "b c", "d,e"], EverythingSettings.List("a, \"b c\",\"d,e\""));
    }
}

/// <summary>What the tile pictures are turned into in these tests: only their size.</summary>
public sealed record FakeImage(int Width, int Height);

[Collection("shared state")]
public class TileSupplyTests {
    static TileSupply<FakeImage> Supply(List<FakeImage>? released = null) =>
        new(bitmap => new FakeImage(bitmap.Width, bitmap.Height), image => { lock (released ?? new List<FakeImage>()) released?.Add(image); });

    static string Jpeg(TempFolder temp, string name, int width, int height, int seed = 1) {
        using var bitmap = Pictures.MadeUp(width, height, seed);
        Pictures.SaveJpeg(bitmap, temp.File(name));
        return temp.File(name);
    }

    static async Task<bool> Until(Func<bool> done, int ms = 15000) {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done()) {
            if (clock.ElapsedMilliseconds > ms) return false;
            await Task.Delay(10);
        }
        return true;
    }

    [Fact]
    public async Task A_picture_kept_on_C_is_read_without_touching_the_original() {
        using var temp = new TempFolder();
        string saved = Jpeg(temp, "saved.jpg", 448, 336);
        using var supply = Supply();
        int arrived = 0;
        supply.Arrived += () => Interlocked.Increment(ref arrived);
        try {
            // The original is on a "sleeping drive": if it were asked, this would take five seconds.
            SlowDiskSim.Set(@"Z:\asleep", 5000);
            var want = new TileWant { Key = "k", Path = @"Z:\asleep\original.jpg", SavedFile = saved, Side = 200 };
            Assert.Null(supply.Get("k"));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            supply.Want(this, [want]);
            Assert.True(await Until(() => supply.Get("k") != null, 3000));
            Assert.True(clock.ElapsedMilliseconds < 2000);
            Assert.Equal(0, SlowDiskSim.Touched);
            var image = supply.Get("k")!;
            Assert.True(Math.Max(image.Width, image.Height) <= 200 && image.Width > image.Height);   // read no bigger than asked, shape kept
            Assert.True(arrived >= 1);
            // A clearly bigger tile later: read again from C:, still without the original.
            supply.Want(this, [want with { Side = 440 }]);
            Assert.True(await Until(() => supply.Get("k")!.Width > 300, 3000));
            Assert.Equal(0, SlowDiskSim.Touched);
        } finally { SlowDiskSim.Set(null, 0); }
    }

    [Fact]
    public async Task A_tile_made_from_an_original_is_kept_on_C_and_what_it_learned_is_told() {
        using var temp = new TempFolder();
        string original = Jpeg(temp, "original.jpg", 1600, 900);
        string saveTo = temp.File(@"tiles\ab\key.jpg");
        using var supply = Supply();
        TileMade? made = null;
        supply.Made += m => made = m;
        supply.Want(this, [new TileWant { Key = "o", Path = original, SaveTo = saveTo, Side = 120, Size = 5, ModifiedFt = 6 }]);
        Assert.True(await Until(() => made != null), "no tile was made (Windows gave no thumbnail for a made-up JPEG)");
        Assert.True(await Until(() => supply.Get("o") != null));
        Assert.True(File.Exists(saveTo));
        Assert.Equal(made!.SavedBytes, new FileInfo(saveTo).Length);
        Assert.True(Math.Max(made.SavedWidth, made.SavedHeight) <= TileSupply<FakeImage>.SavedSide);
        Assert.Equal(16.0 / 9, (double)made.Width / made.Height, 1);       // the picture's shape, which decides how many cells it takes
        Assert.Equal((5L, 6L), (made.Want.Size, made.Want.ModifiedFt));    // for the file it was made from
        Assert.True(Math.Max(supply.Get("o")!.Width, supply.Get("o")!.Height) <= 120);
        // The saved picture reads back as a picture.
        using var back = TileSupply<FakeImage>.ReadSaved(saveTo, 0);
        Assert.NotNull(back);
        Assert.Equal(made.SavedWidth, back!.Width);
    }

    [Fact]
    public async Task A_file_no_picture_can_be_made_of_is_given_up_after_two_tries_and_a_broken_saved_one_is_made_again() {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("broken.jpg"), "this is not a picture");
        string original = Jpeg(temp, "fine.jpg", 800, 600);
        File.WriteAllText(temp.File("saved-broken.jpg"), "neither is this");
        using var supply = Supply();
        TileWant? unreadable = null;
        supply.SavedUnreadable += w => unreadable = w;
        supply.Want(this, [
            new TileWant { Key = "bad", Path = temp.File("broken.jpg"), Side = 100 },
            new TileWant { Key = "mended", Path = original, SavedFile = temp.File("saved-broken.jpg"), Side = 100 },
        ]);
        Assert.True(await Until(() => supply.IsFailed("bad")));
        Assert.Null(supply.Get("bad"));
        Assert.True(await Until(() => supply.Get("mended") != null), "the picture was not made again from the original");
        Assert.Equal("mended", unreadable?.Key);
        supply.RetryFailed();
        Assert.False(supply.IsFailed("bad"));
    }

    [Fact]
    public async Task Predicted_tiles_yield_to_both_visible_windows() {
        using var temp = new TempFolder();
        using var supply = Supply();
        supply.MemoryLimit = 240_000;
        var requests = Enumerable.Range(0, 6).Select(i => new TileWant {
            Key = i.ToString(), Path = @"Z:\none\" + i, SavedFile = Jpeg(temp, i + ".jpg", 200, 150, i),
            SavedIsFinal = true, Side = 200, InView = i == 0,
        }).ToList();
        supply.Want(this, requests);
        var second = new object();
        supply.Want(second, [requests[5] with { InView = true }]);
        Assert.True(await Until(() => supply.IsHeld("0") && supply.IsHeld("5")));
        supply.Want(second, [requests[3] with { InView = true }]);
        Assert.True(await Until(() => supply.IsHeld("0") && supply.IsHeld("3")));
    }

    [Fact]
    public async Task Memory_is_limited_by_bytes_and_what_is_wanted_now_is_never_let_go() {
        using var temp = new TempFolder();
        var released = new List<FakeImage>();
        using var supply = Supply(released);
        // Each picture is 200 x 150 = 120,000 bytes in memory; room for about three.
        supply.MemoryLimit = 400_000;
        var wants = Enumerable.Range(0, 8).Select(i => new TileWant { Key = "k" + i, Path = @"Z:\none\" + i, SavedFile = Jpeg(temp, i + ".jpg", 200, 150, i), Side = 200, SavedIsFinal = true }).ToList();
        supply.Want(this, wants.Take(3).ToList());
        Assert.True(await Until(() => supply.HeldCount == 3));
        // The page moves on: the next three are wanted, the first three are not any more.
        supply.Want(this, wants.Skip(3).Take(3).ToList());
        Assert.True(await Until(() => wants.Skip(3).Take(3).All(w => supply.Get(w.Key) != null)));
        Assert.True(supply.HeldBytes <= 400_000, supply.HeldBytes.ToString());
        Assert.True(wants.Take(3).Count(w => supply.Get(w.Key) == null) >= 2);
        lock (released) Assert.True(released.Count >= 2);
        // Two askers: each keeps its own list, and one leaving does not take the other's pictures away.
        var other = new object();
        supply.Want(other, [wants[6]]);
        Assert.True(await Until(() => supply.Get("k6") != null));
        supply.Want(this, []);
        supply.Want(other, [wants[6], wants[7]]);
        Assert.True(await Until(() => supply.Get("k7") != null));
        Assert.NotNull(supply.Get("k6"));
        supply.DropAll();
        Assert.Equal(0, supply.HeldCount);
        Assert.Equal(0, supply.HeldBytes);
    }

    [Fact]
    public void A_photo_stored_lying_on_its_side_is_turned_upright() {
        using var temp = new TempFolder();
        // A 40 x 20 picture, red on the left half and blue on the right, saved as PNG (no turn mark): read as it is.
        using var bitmap = new SKBitmap(new SKImageInfo(40, 20, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap)) {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(0, 0, 20, 20, red);
        }
        Pictures.SavePng(bitmap, temp.File("flat.png"));
        using var read = TileSupply<FakeImage>.ReadSaved(temp.File("flat.png"), 0, out int full);
        Assert.Equal((40, 20, 40), (read!.Width, read.Height, full));
        Assert.Equal(SKColors.Red, read.GetPixel(5, 10));
        Assert.Equal(SKColors.Blue, read.GetPixel(35, 10));
        Assert.Null(TileSupply<FakeImage>.ReadSaved(temp.File("not there.jpg"), 0));
    }
}
