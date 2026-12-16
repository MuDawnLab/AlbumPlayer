using AlbumPlayer.Data;
using System.IO.Compression;
using System.Text.Json;

namespace AlbumPlayer.Tests;

public class PortableRecordsTests {
    static readonly MountedVolume Source = new() { Letter = "Q", Serial = 77, TotalBytes = 900, FileSystem = "NTFS" };
    static readonly MountedVolume Other = Source with { Serial = 88 };
    static readonly MountedVolume Back = Source with { Letter = "R" };
    static readonly SavedPlaylist Tour = new("산책", 2.5m, [@"Q:\pets\walk.mp4", @"Q:\pets\scene.jpg", @"Q:\pets\walk.mp4"]);
    static Task<FaceStore?> NoFaces() => Task.FromResult<FaceStore?>(null);

    static async Task<string> Backup(TempFolder temp) {
        var root = new AppPaths(temp.File("source"));
        var library = new LibraryStore(root.LibraryDb);
        string zip = temp.File("records.zip");
        try {
            Assert.Equal(DbOpenState.Ready, await library.Opened);
            long volume = (await library.EnsureVolume(Source, [Source]))!.Id;
            var table = new VolumeTable(await library.LoadVolumes(), [Source]);
            var folder = new StoredPath(volume, @"\pets");
            await library.AddShelfFolder(folder);
            var video = await library.EnsureItem(new ItemRecord { Place = folder.Child("walk.mp4"), Size = 137 });
            var photo = await library.EnsureItem(new ItemRecord { Place = folder.Child("scene.jpg"), Size = 20 });
            await library.AddMade(new MadeRecord { ItemId = photo.Id, SourceItemId = video.Id, Kind = MadeKind.Picture, How = MadeHow.SceneKey, SceneMs = 500 });
            await library.NoteOldFolder(@"Q:\pets", folder);
            await library.AddOldTags([new(video, Tour.Files[0], ["나들이"])]);
            var (id, _) = await library.ReserveCoverNumbers(1);
            await library.AddOldCovers([new(video,
                new CoverRecord { Id = id, ItemId = video.Id, Width = 48, Height = 32, Revision = 1, SceneMs = 500, Rotation = 90, CreatedUtc = 123, Adjust = new AdjustValues(22) },
                new OldCoverRow { Folder = @"Q:\old\p-1", Revision = "grid-1.jpg", MadeTicks = 37 })]);
            Directory.CreateDirectory(root.CoverFolder(id));
            File.WriteAllBytes(root.CoverFile(id, 1), [1, 2, 3]);
            File.WriteAllBytes(root.FullFile(id, 1), [4, 5]);
            await library.SaveSetting("test.setting", "source");
            File.WriteAllBytes(Path.Combine(root.CoverFolder(id), "outside-2.png"), [6, 7]);
            await library.SaveSetting("ui.aiDraft", "unsent");
            await library.SaveSetting("ui.aiEmailDraft", "unsent@example.invalid");
            await library.SaveSetting(AppSettings.UiPrefix + "togetherSets", "산책\t1\t" + folder + "\t" + folder.Child("inside"));
            var linked = Tour with { Originals = [new(137, 20, 3, 7), new(20, 8, 4, ulong.MaxValue), new(137, 20, 3, 7)] };
            Assert.False(await library.SavePlaylist(Tour with { Originals = [] }, mounted: table));
            Assert.True(await library.SavePlaylist(linked, mounted: table));
            Assert.True(await library.SavePlaylist(Tour with { Name = "old" }));
            await library.NoteViewed(new ViewedRecord(Tour.Files[0], MediaKind.Video, 137, 7, 1000), 10, table);
            await library.NoteResume(new ResumeRecord(Place.Together([@"Q:\pets", @"Q:\pets\inside"], true).ToStored(), 31, Tour.Files[0], 1000), 10);
            await library.SetAudioSync(Tour.Files[0], 0.25, 1000, table);
            Directory.CreateDirectory(root.WorkDir);
            File.WriteAllText(Path.Combine(root.WorkDir, "scratch.txt"), "test");
            await BackupEngine.CreateBackupAsync(root, library, NoFaces, zip, new BackupOptions(false, false));
            using var archive = ZipFile.OpenRead(zip);
            Assert.All(archive.Entries, e => Assert.True(e.FullName is "manifest.json" or "library.sqlite" || e.FullName.StartsWith("covers/", StringComparison.Ordinal)));
            Assert.DoesNotContain(archive.Entries, e => e.Name == "outside-2.png");
            Assert.Equal("unsent", (await library.LoadSettings()).Ui("aiDraft"));
            return zip;
        } finally { library.Close(); await library.Closed; }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Restore_reopens_order_and_history_on_the_right_volume_only(bool full) {
        using var temp = new TempFolder();
        string zip = await Backup(temp);
        var root = new AppPaths(temp.File("destination"));
        var library = new LibraryStore(root.LibraryDb);
        try {
            Assert.Equal(DbOpenState.Ready, await library.Opened);
            await library.EnsureVolume(Other, [Other]);
            var other = new VolumeTable(await library.LoadVolumes(), [Other]);
            await library.SaveSetting("test.setting", "mine");
            Assert.True(await library.SavePlaylist(Tour, mounted: other));
            if (!full) {
                foreach (bool replace in new[] { false, true }) {
                    var result = await BackupEngine.MergeRestoreAsync(root, library, NoFaces, () => Task.CompletedTask, zip, replace);
                    Assert.Equal(replace ? 0 : 1, result.Report.Covers);
                    Assert.Equal(replace ? "source" : "mine", await library.Worker.Read(c => c.Text("SELECT value FROM setting WHERE key='test.setting'")));
                }
            }
        } finally { library.Close(); await library.Closed; }
        if (full) {
            await BackupEngine.StageFullRestoreAsync(root, zip);
            BackupEngine.ApplyPendingFullRestore(root);
            Assert.True(BackupEngine.TakeStartupNotice(root.Root)?.Success);
        }
        library = new LibraryStore(root.LibraryDb);
        try {
            Assert.Equal(DbOpenState.Ready, await library.Opened);
            var known = await library.LoadVolumes();
            var table = new VolumeTable(known, [Other, Back]);
            var folder = Assert.Single(await library.LoadShelf());
            Assert.Equal(@"R:\pets", table.FullPath(folder.Place));
            var (viewed, resume) = await library.LoadWatched(table);
            Assert.Equal(@"R:\pets\walk.mp4", Assert.Single(viewed).Path);
            Assert.Equal(new ResumeRecord(Place.Together([@"R:\pets", @"R:\pets\inside"], true).ToStored(), 31, @"R:\pets\walk.mp4", 1000), Assert.Single(resume));
            Assert.Equal((@"R:\pets\walk.mp4", 0.25), Assert.Single(await library.LoadAudioSync(table)));
            var lists = await library.Playlists(table);
            Assert.Equal(full ? 2 : 3, lists.Count);
            var imported = lists.Single(l => l.Name == (full ? "산책" : "산책 (2)"));
            Assert.Equal(Tour.Files.Select(f => "R" + f[1..]), imported.Files);
            Assert.Equal(new[] { new FileFacts(137, 20, 3, 7), new FileFacts(20, 8, 4, ulong.MaxValue), new FileFacts(137, 20, 3, 7) }, imported.Originals);
            Assert.Equal(imported.Files, lists.Single(l => l.Name == "old").Files);
            if (!full) Assert.Equal(Tour.Files, lists.Single(l => l.Name == "산책").Files);
            var absent = new VolumeTable(known, [Other]);
            Assert.False(imported.Available(absent));
            Assert.True((await library.Playlists(absent)).Single(l => l.Name == imported.Name).Offline);
            Assert.Empty((await library.LoadWatched(absent)).Viewed);
            Assert.Empty((await library.LoadWatched(absent)).Resume);
            Assert.Empty(await library.LoadAudioSync(absent));
            var cover = Assert.Single(await library.LoadCovers());
            Assert.Equal((500d, 90d, 22), (cover.SceneMs!.Value, cover.Rotation, cover.Adjust.Brightness));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(root.CoverFile(cover.Id, 1)));
            Assert.Equal([4, 5], File.ReadAllBytes(root.FullFile(cover.Id, 1)));
            var made = Assert.Single(await library.LoadMade());
            Assert.Equal(cover.ItemId, made.SourceItemId);
            Assert.Equal("scene.jpg", (await library.LoadItems()).Single(i => i.Id == made.ItemId).Place.Name);
            var old = await library.LoadOldApp();
            Assert.Equal(cover.Id, Assert.Single(old.Covers).CoverId);
            Assert.Equal(cover.ItemId, old.TagItems[Tour.Files[0]]);
            Assert.Contains(@"Q:\pets", old.Folders);
            Assert.Equal((cover.ItemId, "나들이"), Assert.Single(await library.LoadItemTags()));
            Assert.Contains(folder.Place.ToString(), (await library.LoadSettings()).Ui("togetherSets"));
            Assert.Empty((await library.LoadSettings()).Ui("aiDraft"));
            Assert.Empty((await library.LoadSettings()).Ui("aiEmailDraft"));
        } finally { library.Close(); await library.Closed; }
    }

    [Fact]
    public async Task Interrupted_swap_recovers_previous_records_and_never_removes_an_unmoved_original() {
        using var temp = new TempFolder();
        var paths = new AppPaths(temp.File("test"));
        var safe = Path.Combine(paths.BackupBeforeRestoreDir, "full-test");
        Directory.CreateDirectory(safe);
        Directory.CreateDirectory(paths.CoversDir);
        Directory.CreateDirectory(paths.RestoreStagingDir);
        File.WriteAllText(Path.Combine(paths.RestoreStagingDir, "READY"), "");
        File.WriteAllText(paths.LibraryDb, "partial");
        File.WriteAllText(Path.Combine(paths.CoversDir, "one.jpg"), "old picture");
        string saved = Path.Combine(safe, "library.sqlite");
        File.WriteAllText(saved, "old");
        File.WriteAllText(Path.Combine(paths.Root, "restore-undo-left.json"), JsonSerializer.Serialize(new {
            safetyBackupDir = safe,
            placed = new[] { new { live = paths.LibraryDb, dir = false }, new { live = paths.CoversDir, dir = true } },
            moved = new[] { new { live = paths.LibraryDb, saved, dir = false }, new { live = paths.CoversDir, saved = Path.Combine(safe, "covers"), dir = true } }
        }));
        await Task.Run(() => BackupEngine.ApplyPendingFullRestore(paths));
        Assert.Equal("old", File.ReadAllText(paths.LibraryDb));
        Assert.Equal("old picture", File.ReadAllText(Path.Combine(paths.CoversDir, "one.jpg")));
        Assert.False(BackupEngine.HasPendingFullRestore(paths.Root));
        Assert.False(BackupEngine.TakeStartupNotice(paths.Root)?.Success);
    }
}
