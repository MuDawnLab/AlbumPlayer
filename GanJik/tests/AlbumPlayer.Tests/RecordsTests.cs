using AlbumPlayer.Data;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Tests;

public class LibraryStoreTests {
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
    public async Task A_new_file_gets_every_table_and_the_format_number() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        Assert.Equal(LibrarySchema.Version, await store.FormatNumber());
        var tables = await store.Worker.Read(conn => conn.Rows("SELECT name FROM sqlite_master WHERE type='table'", r => r.GetString(0)));
        foreach (string table in LibrarySchema.Tables) Assert.Contains(table, tables);
        Assert.Equal("wal", await store.Worker.Read(conn => conn.Text("PRAGMA journal_mode")));
        Assert.Equal(1, await store.Worker.Read(conn => conn.Long("PRAGMA foreign_keys")));
        await Close(store);
    }

    [Fact]
    public async Task Opening_again_keeps_what_was_written() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        await store.SaveSetting("uiScale", "150");
        await Close(store);

        store = await Open(temp);
        Assert.Equal(150, (await store.LoadSettings()).Get(AppSettings.UiScale));
        await Close(store);
        // Closed cleanly: the write-ahead file is folded back in.
        Assert.False(File.Exists(temp.File("library.sqlite-wal")) && new FileInfo(temp.File("library.sqlite-wal")).Length > 0);
    }

    [Fact]
    public async Task Only_changed_settings_have_a_row() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        await store.SaveSetting("theme", "dark");
        await store.SaveSetting("uiScale", "125");
        await store.SaveSetting("uiScale", null);
        var settings = await store.LoadSettings();
        Assert.False(settings.LightTheme);
        Assert.Equal(100, settings.Get(AppSettings.UiScale));
        Assert.Equal(1, await store.Worker.Read(conn => conn.Long("SELECT COUNT(*) FROM setting")));

        var play = Commands.Find("play")!;
        await store.SaveSettings(settings.With(AppSettings.Language, AppSettings.LanguageEnglish).WithViewerKeys(KeyMap.Defaults.With(play, new KeyChord(KeyCode.P))));
        var again = await store.LoadSettings();
        Assert.False(again.Korean);
        Assert.Equal(new KeyChord(KeyCode.P), again.ViewerKeys().ChordOf(play));
        Assert.Equal(3, again.Changed.Count);
        await Close(store);
    }

    [Fact]
    public async Task A_file_from_a_newer_version_is_only_read() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        await store.SaveSetting("theme", "dark");
        await store.Worker.Write(conn => conn.Exec("PRAGMA user_version=" + (LibrarySchema.Version + 1)));
        await Close(store);

        store = new LibraryStore(temp.File("library.sqlite"));
        Assert.Equal(DbOpenState.ReadOnlyNewer, await store.Opened);
        Assert.False((await store.LoadSettings()).LightTheme);
        await Assert.ThrowsAsync<RecordsClosedException>(() => store.SaveSetting("theme", "light"));
        // Not even a statement slipped in through a read can change it: SQLite itself has the file read only.
        await Assert.ThrowsAsync<SqliteException>(() => store.Worker.Read(conn => conn.Exec("UPDATE setting SET value='light'")));
        Assert.False((await store.LoadSettings()).LightTheme);
        await Close(store);
    }

    [Fact]
    public async Task Another_programs_database_is_not_taken_for_ours_even_when_its_format_number_matches() {
        // By chance its user_version is 1 and it has a table called setting, as ours does.
        using var temp = new TempFolder();
        string file = temp.File("library.sqlite");
        using (var other = new SqliteConnection("Data Source=" + file + ";Pooling=False")) {
            other.Open();
            other.Exec("CREATE TABLE setting(key TEXT PRIMARY KEY, value TEXT NOT NULL)");
            other.Exec("INSERT INTO setting(key, value) VALUES('language', 'theirs')");
            other.Exec("PRAGMA user_version=" + LibrarySchema.Version);
        }
        var store = new LibraryStore(file);
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        Assert.Empty((await store.LoadSettings()).Changed);
        await store.SaveSetting("language", "ko");
        await Close(store);

        string aside = Assert.Single(Directory.GetFiles(temp.Path, "library.sqlite.not-ours-*"), f => !f.EndsWith("-wal") && !f.EndsWith("-shm"));
        using (var other = new SqliteConnection("Data Source=" + aside + ";Pooling=False")) {
            other.Open();
            Assert.Equal("theirs", other.Text("SELECT value FROM setting WHERE key='language'"));
            Assert.Equal("delete", other.Text("PRAGMA journal_mode"));   // not even its journal mode was changed
        }
    }

    [Fact]
    public async Task Letters_outside_a_to_z_compare_without_case_too_as_windows_file_names_do() {
        // SQLite's own NOCASE folds only A to Z: "Été.jpg" and "été.jpg" would be one file to the program and two
        // records to the database, splitting the covers and tags of one original.
        using var temp = new TempFolder();
        var store = await Open(temp);
        var upper = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\Été\ПРИВЕТ.jpg") });
        var lower = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\été\привет.JPG") });
        Assert.Equal(upper.Id, lower.Id);
        Assert.Equal(new StoredPath(StoredPath.NoVolume, @"\\nas\Été\ПРИВЕТ.jpg"), new StoredPath(StoredPath.NoVolume, @"\\nas\été\привет.JPG"));
        var tag = await store.AddTag(upper.Id, "Été");
        Assert.Equal(tag.Id, (await store.AddTag(upper.Id, "été")).Id);
        var folder = await store.AddShelfFolder(new StoredPath(StoredPath.NoVolume, @"\\nas\Été"));
        Assert.Equal(folder.Id, (await store.AddShelfFolder(new StoredPath(StoredPath.NoVolume, @"\\nas\été"))).Id);
        // Korean has no case: different names stay different.
        Assert.NotEqual(upper.Id, (await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\Été\고양이.jpg") })).Id);
        await Close(store);
    }

    [Fact]
    public async Task A_file_that_cannot_be_opened_does_not_stop_the_program() {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("library.sqlite"), "this is not a database, it is a text file that is long enough to be read as a header");
        var store = new LibraryStore(temp.File("library.sqlite"));
        Assert.Equal(DbOpenState.Failed, await store.Opened);
        await Assert.ThrowsAsync<RecordsClosedException>(() => store.LoadSettings());
        await Assert.ThrowsAsync<RecordsClosedException>(() => store.SaveSetting("theme", "dark"));
        await Close(store);
        // The damaged file is left alone: it may hold records that can still be saved by hand.
        Assert.StartsWith("this is not a database", File.ReadAllText(temp.File("library.sqlite")));
    }

    [Fact]
    public async Task A_database_this_program_did_not_make_is_moved_aside_whole_and_a_fresh_one_started() {
        // The lab prototype left a library.sqlite of its own shape (tables folders, covers, settings) under the same name.
        using var temp = new TempFolder();
        string file = temp.File("library.sqlite");
        using (var lab = new SqliteConnection("Data Source=" + file + ";Pooling=False")) {
            lab.Open();
            lab.Exec("CREATE TABLE folders(path TEXT PRIMARY KEY, added_at TEXT NOT NULL)");
            lab.Exec("CREATE TABLE covers(source_path TEXT PRIMARY KEY, cover_file TEXT NOT NULL)");
            lab.Exec("CREATE TABLE settings(key TEXT PRIMARY KEY, value TEXT NOT NULL)");
            lab.Exec("INSERT INTO settings(key, value) VALUES('tile', '240')");
        }

        var store = new LibraryStore(file);
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        var tables = await store.Worker.Read(conn => conn.Rows("SELECT name FROM sqlite_master WHERE type='table'", r => r.GetString(0)));
        Assert.DoesNotContain("folders", tables);   // nothing of the other program's is mixed in
        Assert.Contains("shelf_folder", tables);
        Assert.Empty((await store.LoadSettings()).Changed);
        await store.SaveSetting("theme", "dark");
        await Close(store);

        // The other file is still there under another name, with what it held.
        string aside = Assert.Single(Directory.GetFiles(temp.Path, "library.sqlite.not-ours-*"), f => !f.EndsWith("-wal") && !f.EndsWith("-shm"));
        using (var lab = new SqliteConnection("Data Source=" + aside + ";Pooling=False")) {
            lab.Open();
            Assert.Equal("240", lab.Text("SELECT value FROM settings WHERE key='tile'"));
        }

        // Opening again does not set anything aside a second time.
        store = await Open(temp);
        Assert.False((await store.LoadSettings()).LightTheme);
        await Close(store);
        Assert.Single(Directory.GetFiles(temp.Path, "library.sqlite.not-ours-*"), f => !f.EndsWith("-wal") && !f.EndsWith("-shm"));
    }

    [Fact]
    public async Task Work_runs_on_the_stores_own_thread_never_on_the_callers() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        int caller = Environment.CurrentManagedThreadId;
        var (id, name) = await store.Worker.Read(_ => (Environment.CurrentManagedThreadId, Thread.CurrentThread.Name));
        Assert.NotEqual(caller, id);
        Assert.Equal("GanJik library", name);
        var written = await store.Worker.Write(_ => Environment.CurrentManagedThreadId);
        Assert.Equal(id, written);
        await Close(store);
    }

    [Fact]
    public async Task A_write_that_fails_leaves_nothing_behind() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.Worker.Write(conn => {
            conn.Exec("INSERT INTO setting(key, value) VALUES('half', 'done')");
            throw new InvalidOperationException("stopped in the middle");
        }));
        Assert.Equal(0, await store.Worker.Read(conn => conn.Long("SELECT COUNT(*) FROM setting")));
        // And the store still works.
        await store.SaveSetting("theme", "dark");
        Assert.Equal(1, await store.Worker.Read(conn => conn.Long("SELECT COUNT(*) FROM setting")));
        await Close(store);
    }

    [Fact]
    public async Task A_durable_write_puts_the_usual_mode_back() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        Assert.Equal(1, await store.Worker.Read(conn => conn.Long("PRAGMA synchronous")));   // NORMAL
        long during = await store.Worker.Write(conn => conn.Long("PRAGMA synchronous"), durable: true);
        Assert.Equal(2, during);                                                                // FULL
        Assert.Equal(1, await store.Worker.Read(conn => conn.Long("PRAGMA synchronous")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.Worker.Write<int>(_ => throw new InvalidOperationException("x"), durable: true));
        Assert.Equal(1, await store.Worker.Read(conn => conn.Long("PRAGMA synchronous")));
        await Close(store);
    }

    [Fact]
    public async Task After_closing_nothing_more_is_taken() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var last = store.SaveSetting("theme", "dark");   // queued before closing: still done
        await Close(store);
        await last;
        await Assert.ThrowsAsync<RecordsClosedException>(() => store.LoadSettings());
    }

    static readonly MountedVolume DriveE = new() { Letter = "E", Serial = 0xABCD1234, TotalBytes = 2_000_000_000_000, FileSystem = "NTFS", Label = "Movies", Kind = DriveKind.Removable };

    [Fact]
    public async Task A_drive_gets_one_record_however_often_and_wherever_it_is_plugged_in() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var first = await store.EnsureVolume(DriveE, [DriveE]);
        var moved = DriveE with { Letter = "G", Label = "Renamed" };
        var second = await store.EnsureVolume(moved, [moved]);
        Assert.NotNull(first);
        Assert.Equal(first!.Id, second!.Id);
        Assert.Equal("G", second.LastLetter);
        var all = await store.LoadVolumes();
        var one = Assert.Single(all);
        Assert.Equal(0xABCD1234u, one.Serial);
        Assert.Equal("G", one.LastLetter);
        Assert.Equal("Renamed", one.Label);
        Assert.Equal(DriveKind.Removable, one.Kind);

        var smaller = DriveE with { Letter = "H", TotalBytes = 500_000_000_000 };
        var other = await store.EnsureVolume(smaller, [moved, smaller]);
        Assert.NotEqual(first.Id, other!.Id);
        await Close(store);
    }

    [Fact]
    public async Task Two_cloned_disks_plugged_in_together_are_not_made_one_in_the_records() {
        // E and F have the same serial number, size and file system. Asked one after the other, the second must
        // not take over the first one's record: neither can be told apart, so neither is linked.
        using var temp = new TempFolder();
        var store = await Open(temp);
        var e = DriveE;
        var f = DriveE with { Letter = "F" };
        Assert.Null(await store.EnsureVolume(e, [e, f]));
        Assert.Null(await store.EnsureVolume(f, [e, f]));
        Assert.Empty(await store.LoadVolumes());

        // With only one of them plugged in it is an ordinary drive again.
        var alone = await store.EnsureVolume(e, [e]);
        Assert.NotNull(alone);
        Assert.Null(await store.EnsureVolume(f, [e, f]));
        Assert.Equal("E", Assert.Single(await store.LoadVolumes()).LastLetter);
        await Close(store);
    }

    [Fact]
    public async Task When_two_records_fit_one_drive_none_is_touched() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        await store.EnsureVolume(DriveE, [DriveE]);
        // A second record with the same three numbers, as a restored backup could bring.
        await store.Worker.Write(conn => conn.Exec(
            "INSERT INTO volume(serial, total_bytes, file_system, last_letter) VALUES($s, $b, 'NTFS', 'X')", ("$s", (long)DriveE.Serial), ("$b", DriveE.TotalBytes)));
        var q = DriveE with { Letter = "Q" };
        Assert.Null(await store.EnsureVolume(q, [q]));
        Assert.DoesNotContain(await store.LoadVolumes(), v => v.LastLetter == "Q");
        await Close(store);
    }

    [Fact]
    public async Task Added_folders_keep_their_order_and_are_not_added_twice() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var volume = (await store.EnsureVolume(DriveE, [DriveE]))!;
        var a = await store.AddShelfFolder(new StoredPath(volume.Id, @"\Photos"));
        var b = await store.AddShelfFolder(new StoredPath(volume.Id, @"\Clips"));
        var again = await store.AddShelfFolder(new StoredPath(volume.Id, @"\PHOTOS"));
        var network = await store.AddShelfFolder(new StoredPath(StoredPath.NoVolume, @"\\nas\media"));
        Assert.Equal(a.Id, again.Id);
        Assert.True(b.Rank > a.Rank);
        var shelf = await store.LoadShelf();
        Assert.Equal([a.Id, b.Id, network.Id], shelf.Select(f => f.Id));
        Assert.True(shelf[2].Place.IsNetwork);
        Assert.Equal(@"\\nas\media", shelf[2].Place.Path);

        Assert.True(await store.RemoveShelfFolder(a.Id));
        Assert.False(await store.RemoveShelfFolder(a.Id));
        // A folder added again after it was taken out gets a new number, so late results for the old one fit nothing.
        var back = await store.AddShelfFolder(new StoredPath(volume.Id, @"\Photos"));
        Assert.True(back.Id > network.Id);
        await Close(store);
    }

    [Fact]
    public async Task One_original_has_several_covers_each_with_all_its_fields() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var volume = (await store.EnsureVolume(DriveE, [DriveE]))!;
        var item = await store.EnsureItem(new ItemRecord {
            Place = new StoredPath(volume.Id, @"\Clips\long video.mp4"), Size = 5_000_000_000, ModifiedFt = 133_500_000_000_000_000,
            CreatedFt = 133_400_000_000_000_000, FileId = 0xFEDCBA9876543210, Signature = [1, 2, 3], Kind = ItemKind.Video,
            Width = 3840, Height = 2160, DurationMs = 7_200_000,
        });
        var same = await store.EnsureItem(new ItemRecord { Place = new StoredPath(volume.Id, @"\CLIPS\LONG VIDEO.MP4") });
        Assert.Equal(item.Id, same.Id);
        Assert.Equal(0xFEDCBA9876543210, same.FileId);
        Assert.Equal([1, 2, 3], same.Signature);

        var first = await store.AddCover(new CoverRecord {
            ItemId = item.Id, SceneMs = 754_200.5, Width = 1350, Height = 2400, Crop = new CropFraction(0.3, 0, 0.3164, 1),
            Rotation = 2.5, Adjust = new AdjustValues(Light.Encode(40, LightStyle.Dark), 10, -5, 20, 30) { Numbers = new LightNumbers(4.5, 0.1, 0.5, 2, 0.003) }, Drawings = new Drawings("box 1"),
            Spots = AdjustSpots.Of([new AdjustSpot(SpotShape.Ellipse, new RectD(0.1, 0.25, 0.3, 0.2), -12.5, new AdjustValues(Light.Encode(-40, LightStyle.Sheet), 1, 2, 3, 4), 70),
                new AdjustSpot(SpotShape.Box, new RectD(0, 0, 1, 0.5), 0, AdjustValues.None, 0)]),
            HasClip = true, ClipMs = 3000,
        });
        var second = await store.AddCover(new CoverRecord {
            ItemId = item.Id, SceneMs = 3_600_000, Width = 2400, Height = 1350, Rank = 0.5, Hidden = true, Revision = 2, Upscale = UpscaleChoice.Upscaled,
        });
        var outside = await store.AddCover(new CoverRecord { ItemId = item.Id, Width = 1200, Height = 1200, OutsidePicture = "made outside.png", TrashedUtc = 1234 });

        var covers = await store.LoadCovers();
        Assert.Equal(3, covers.Count);
        Assert.Equal(first, covers[0]);
        Assert.Equal(second, covers[1]);
        Assert.Equal(outside, covers[2]);
        Assert.Null(covers[2].SceneMs);
        Assert.True(covers[2].IsOutside);
        Assert.Equal(0.5625, covers[0].Aspect);
        Assert.True(covers[0].CreatedUtc > 0);
        Assert.Equal(2, covers[0].Spots.All.Count);
        Assert.Equal(-12.5, covers[0].Spots.All[0].Turn);
        Assert.True(covers[1].Spots.IsEmpty);
        // The brightness rule's numbers it was made with come back as they were; none are the first ones.
        Assert.Equal(new LightNumbers(4.5, 0.1, 0.5, 2, 0.003), covers[0].Adjust.Numbers);
        Assert.Null(covers[1].Adjust.Numbers);
        var numbered = await store.UpdateCover(covers[1] with { Adjust = covers[1].Adjust with { Numbers = new LightNumbers(3, 0.04, 1, 5, 0.01) } });
        Assert.Equal(5, (await store.LoadCovers())[1].Adjust.Numbers!.Dark);
        await store.UpdateCover(numbered! with { Adjust = numbered.Adjust with { Numbers = LightNumbers.First } });
        Assert.Null((await store.LoadCovers())[1].Adjust.Numbers);
        // Changed, and taken away again.
        var moved = await store.UpdateCover(covers[1] with { Spots = covers[0].Spots });
        Assert.Equal(covers[0].Spots, (await store.LoadCovers())[1].Spots);
        await store.UpdateCover(moved! with { Spots = AdjustSpots.None });
        Assert.True((await store.LoadCovers())[1].Spots.IsEmpty);

        var items = await store.LoadItems();
        Assert.Equal(ItemKind.Video, Assert.Single(items).Kind);
        await Close(store);
    }

    [Fact]
    public async Task Tags_are_made_once_and_put_on_many_originals() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var a = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\a.jpg") });
        var b = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\b.jpg") });
        var tag = await store.AddTag(a.Id, " 강아지 ");
        var sameTag = await store.AddTag(b.Id, "강아지");
        await store.AddTag(a.Id, "강아지");
        await store.AddTag(a.Id, "여행");
        Assert.Equal(tag.Id, sameTag.Id);
        Assert.Equal("강아지", tag.Name);
        var links = await store.LoadItemTags();
        Assert.Equal([(a.Id, "강아지"), (a.Id, "여행"), (b.Id, "강아지")], links);
        await Close(store);
    }

    [Fact]
    public async Task The_journal_keeps_every_step_and_knows_what_is_unfinished() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var volume = (await store.EnsureVolume(DriveE, [DriveE]))!;
        var job = await store.AddJob(new JobRecord {
            Kind = JobKind.Move, Source = new StoredPath(StoredPath.NoVolume, @"\\nas\a.mp4"), Target = new StoredPath(volume.Id, @"\Clips\a.mp4"),
            TotalBytes = 900, SourceSize = 900, SourceModifiedFt = 133_500_000_000_000_000, SourceFileId = 42, SourceSerial = 0x55, QueueRank = 1,
        });
        var done = await store.AddJob(new JobRecord { Kind = JobKind.Copy, Source = new StoredPath(volume.Id, @"\x"), QueueRank = 2 });
        await store.AddJobStep(new JobStepRecord { JobId = done.Id, Step = JobStep.Done }, JobState.Done);

        await store.AddJobStep(new JobStepRecord { JobId = job.Id, Step = JobStep.Copying, BytesDone = 400, TempName = ".a.mp4.ganjik-part" }, JobState.Running);
        var placing = await store.AddJobStep(new JobStepRecord {
            JobId = job.Id, Step = JobStep.Placing, BytesDone = 900, TempName = ".a.mp4.ganjik-part", PlacedName = "a.mp4",
            CopyVolumeSerial = DriveE.Serial, CopyFileId = 0xFFFF_FFFF_FFFF_FFF0, CopySize = 900, CopyModifiedFt = 133_500_000_000_000_001,
        });
        Assert.Equal(3, placing.Seq);

        var open = await store.LoadOpenJobs();
        var (loaded, last) = Assert.Single(open);
        Assert.Equal(job.Id, loaded.Id);
        Assert.Equal(JobState.Running, loaded.State);
        Assert.True(loaded.Source.IsNetwork);
        Assert.Equal(new StoredPath(volume.Id, @"\Clips\a.mp4"), loaded.Target);
        Assert.Equal(42ul, loaded.SourceFileId);
        Assert.Equal(JobStep.Placing, last.Step);
        Assert.Equal("a.mp4", last.PlacedName);
        Assert.Equal(DriveE.Serial, last.CopyVolumeSerial);
        Assert.Equal(0xFFFF_FFFF_FFFF_FFF0, last.CopyFileId);
        Assert.Equal(133_500_000_000_000_001, last.CopyModifiedFt);
        await Close(store);
    }

    [Fact]
    public async Task Taking_an_original_out_of_the_records_takes_its_covers_and_tag_links_too() {
        using var temp = new TempFolder();
        var store = await Open(temp);
        var item = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\a.jpg") });
        await store.AddCover(new CoverRecord { ItemId = item.Id, Width = 10, Height = 10 });
        await store.AddTag(item.Id, "t");
        await store.Worker.Write(conn => conn.Exec("DELETE FROM item WHERE id=$i", ("$i", item.Id)));
        Assert.Empty(await store.LoadCovers());
        Assert.Empty(await store.LoadItemTags());
        // A cover can't point at an original that has no record.
        await Assert.ThrowsAsync<SqliteException>(() => store.AddCover(new CoverRecord { ItemId = 999, Width = 1, Height = 1 }));
        await Close(store);
    }
}

public class CacheStoreTests {
    static async Task Close(CacheStore store) {
        store.Close();
        await store.Closed;
    }

    static readonly ListingRow[] Rows = [
        new() { Name = "a.jpg", Size = 100, ModifiedFt = 1, CreatedFt = 2, FileId = 0xFFFF_FFFF_FFFF_FFFE, Kind = 1, Width = 4000, Height = 3000, TileKey = [0xAB, 0xCD] },
        new() { Name = "b.mp4", Size = 200, ModifiedFt = 3, Kind = 2 },
        new() { Name = "b.srt", Size = 5, ModifiedFt = 4, Kind = 4 },
    ];

    [Fact]
    public async Task A_new_cache_has_its_tables() {
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        Assert.Equal(CacheStore.Version, await store.FormatNumber());
        var tables = await store.Worker.Read(conn => conn.Rows("SELECT name FROM sqlite_master WHERE type='table'", r => r.GetString(0)));
        foreach (string table in CacheStore.Tables) Assert.Contains(table, tables);
        await Close(store);
    }

    [Fact]
    public async Task A_folders_list_is_remembered_and_replaced_whole() {
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        var folder = new StoredPath(7, @"\Photos");
        Assert.Null(await store.LoadListing(folder));

        long id = await store.SaveListing(folder, shelfFolderId: 1, generation: 1, folderModifiedFt: 10, Rows);
        var loaded = await store.LoadListing(new StoredPath(7, @"\PHOTOS"));
        Assert.Equal(3, loaded!.Count);
        Assert.Equal("a.jpg", loaded[0].Name);
        Assert.Equal(0xFFFF_FFFF_FFFF_FFFE, loaded[0].FileId);
        Assert.Equal([0xAB, 0xCD], loaded[0].TileKey);
        Assert.Equal(4, loaded[2].Kind);   // the subtitle of the same folder is remembered too

        long again = await store.SaveListing(folder, 1, 2, 11, [Rows[1]]);
        Assert.Equal(id, again);
        Assert.Equal("b.mp4", Assert.Single((await store.LoadListing(folder))!).Name);
        Assert.Empty((await store.LoadListing(new StoredPath(7, @"\Empty")) ?? []));
        await Close(store);
    }

    [Fact]
    public async Task A_folder_with_names_that_differ_only_in_case_is_remembered_whole() {
        // Windows can be told to treat a folder as case sensitive; it may then hold both A.jpg and a.jpg.
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        var folder = new StoredPath(7, @"\Linux things");
        await store.SaveListing(folder, 1, 1, 0, [new ListingRow { Name = "A.jpg", Size = 1 }, new ListingRow { Name = "a.jpg", Size = 2 }]);
        var loaded = await store.LoadListing(folder);
        Assert.Equal(["A.jpg", "a.jpg"], loaded!.Select(r => r.Name));
        Assert.Equal([1L, 2L], loaded!.Select(r => r.Size));
        await Close(store);
    }

    [Fact]
    public async Task Another_programs_database_under_the_caches_name_is_set_aside_not_emptied() {
        using var temp = new TempFolder();
        string file = temp.File("cache.sqlite");
        using (var other = new SqliteConnection("Data Source=" + file + ";Pooling=False")) {
            other.Open();
            other.Exec("CREATE TABLE theirs(x TEXT)");
            other.Exec("INSERT INTO theirs(x) VALUES('kept')");
        }
        var store = new CacheStore(file);
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        await Close(store);
        string aside = Assert.Single(Directory.GetFiles(temp.Path, "cache.sqlite.not-ours-*"), f => !f.EndsWith("-wal") && !f.EndsWith("-shm"));
        using (var other = new SqliteConnection("Data Source=" + aside + ";Pooling=False")) {
            other.Open();
            Assert.Equal("kept", other.Text("SELECT x FROM theirs"));
        }
    }

    [Fact]
    public async Task Taking_a_folder_out_forgets_its_lists() {
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        await store.SaveListing(new StoredPath(7, @"\Photos"), 1, 1, 0, Rows);
        await store.SaveListing(new StoredPath(7, @"\Photos\Trip"), 1, 1, 0, Rows);
        await store.SaveListing(new StoredPath(7, @"\Clips"), 2, 1, 0, Rows);
        Assert.Equal(2, await store.ForgetShelfFolder(1));
        Assert.Null(await store.LoadListing(new StoredPath(7, @"\Photos\Trip")));
        Assert.NotNull(await store.LoadListing(new StoredPath(7, @"\Clips")));
        Assert.Equal(3, await store.Worker.Read(conn => conn.Long("SELECT COUNT(*) FROM listing")));
        await Close(store);
    }

    [Fact]
    public async Task A_cache_of_another_format_is_started_afresh() {
        using var temp = new TempFolder();
        var store = new CacheStore(temp.File("cache.sqlite"));
        await store.SaveListing(new StoredPath(7, @"\Photos"), 1, 1, 0, Rows);
        await store.Worker.Write(conn => conn.Exec("PRAGMA user_version=" + (CacheStore.Version + 5)));
        await Close(store);

        store = new CacheStore(temp.File("cache.sqlite"));
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        Assert.Equal(CacheStore.Version, await store.FormatNumber());
        Assert.Null(await store.LoadListing(new StoredPath(7, @"\Photos")));
        await Close(store);
    }

    [Fact]
    public async Task A_damaged_cache_is_thrown_away_and_made_again() {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("cache.sqlite"), "this is not a database, it is a text file that is long enough to be read as a header");
        var store = new CacheStore(temp.File("cache.sqlite"));
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        await store.SaveListing(new StoredPath(7, @"\Photos"), 1, 1, 0, Rows);
        Assert.Equal(3, (await store.LoadListing(new StoredPath(7, @"\Photos")))!.Count);
        await Close(store);
    }

    [Fact]
    public async Task The_cache_has_its_own_thread_so_a_big_write_there_never_holds_the_journal() {
        using var temp = new TempFolder();
        var cache = new CacheStore(temp.File("cache.sqlite"));
        var library = new LibraryStore(temp.File("library.sqlite"));
        await cache.Opened;
        await library.Opened;
        using var release = new ManualResetEventSlim(false);
        var slow = cache.Worker.Write(_ => { release.Wait(5000); return 1; });
        // While the cache is busy, a journal step still goes through.
        var job = await library.AddJob(new JobRecord { Kind = JobKind.Move, Source = new StoredPath(StoredPath.NoVolume, @"\\nas\a") }).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.True(job.Id > 0);
        Assert.False(slow.IsCompleted);
        release.Set();
        await slow;
        await Close(cache);
        library.Close();
        await library.Closed;
    }
}
