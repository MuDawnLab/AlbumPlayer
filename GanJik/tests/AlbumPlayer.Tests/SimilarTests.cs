using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Media;
using SkiaSharp;

namespace AlbumPlayer.Tests;

/// <summary>Step 6d: the similar-photo collection's rules, fingerprints, records and the safety right before the Recycle Bin.</summary>
public class SimilarTests {
    static SimilarFile File(string path, long size = 1000, long modified = 100, int width = 0, int height = 0, string? sha = null, ulong? hash = null) {
        var f = new SimilarFile { Path = path, Folder = PathText.Parent(path)!, Name = PathText.NameOf(path), Size = size, ModifiedFt = modified, Kind = FileKinds.Of(path) };
        f.Width = width; f.Height = height; f.Sha = sha;
        if (hash is { } h) { f.Hash = h; f.HasHash = true; }
        return f;
    }

    [Fact]
    public void Dense_group_keeps_the_same_representative_and_tie_order() {
        var files = Enumerable.Range(0, 300).Select(i => File($@"C:\P\{i}.jpg", hash: (ulong)(i % 128))).ToArray();
        var group = Assert.Single(SimilarGroups.Near(files, 8, new HashSet<(long, long)>()));
        var expected = files.OrderBy(f => files.Sum(g => SimilarFiles.Distance(f.Hash, g.Hash)))
            .ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(expected, group.Files);
    }

    [Fact]
    public void Fingerprint_preserves_the_direct_transform() {
        var random = new Random(15);
        var gray = new double[32, 32];
        var low = new double[64];
        for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++) gray[y, x] = random.Next(256);
        for (int u = 0; u < 8; u++) for (int v = 0; v < 8; v++) {
            for (int y = 0; y < 32; y++) {
                double row = 0;
                for (int x = 0; x < 32; x++) row += gray[y, x] * Math.Cos((2 * x + 1) * v * Math.PI / 64);
                low[u * 8 + v] += row * Math.Cos((2 * y + 1) * u * Math.PI / 64);
            }
        }
        double middle = low.Skip(1).Order().Skip(31).Take(2).Average();
        ulong expected = 0;
        for (int i = 0; i < 64; i++) if (low[i] > middle) expected |= 1UL << i;
        Assert.Equal(expected, SimilarFiles.Fingerprint(gray, out _));
    }

    static SKBitmap Blocks(int seed, int width = 320, int height = 240) {
        var random = new Random(seed);
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint();
        for (int y = 0; y < 6; y++)
            for (int x = 0; x < 8; x++) {
                paint.Color = new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                canvas.DrawRect(x * width / 8f, y * height / 6f, width / 8f + 1, height / 6f + 1, paint);
            }
        return bitmap;
    }

    [Fact]
    public void A_recompressed_smaller_copy_has_nearly_the_same_fingerprint_and_another_picture_does_not() {
        using var temp = new TempFolder();
        using (var a = Blocks(1)) Pictures.SaveJpeg(a, temp.File("a.jpg"), 90);
        using (var a = Blocks(1)) using (var small = a.Resize(new SKImageInfo(240, 180, SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear))) Pictures.SaveJpeg(small, temp.File("a small.jpg"), 50);
        using (var b = Blocks(2)) Pictures.SaveJpeg(b, temp.File("b.jpg"), 90);
        var a1 = SimilarReader.Read(temp.File("a.jpg"), null, null);
        var a2 = SimilarReader.Read(temp.File("a small.jpg"), null, null);
        var b1 = SimilarReader.Read(temp.File("b.jpg"), null, null);
        Assert.True(a1.HasHash && a2.HasHash && b1.HasHash);
        Assert.Equal((320, 240), (a1.Width, a1.Height));
        Assert.Equal((240, 180), (a2.Width, a2.Height));
        Assert.InRange(SimilarFiles.Distance(a1.Hash, a2.Hash), 0, 4);
        Assert.True(SimilarFiles.Distance(a1.Hash, b1.Hash) > 10);
        // A file that is not a picture can't be read, and says so.
        System.IO.File.WriteAllText(temp.File("bad.jpg"), "not a picture");
        Assert.True(SimilarReader.Read(temp.File("bad.jpg"), null, null).Failed);
    }

    [Fact]
    public void The_helpers_lines_come_back_as_they_went_and_a_half_line_is_dropped() {
        var read = new SimilarRead(4000, 3000, 0x0123456789abcdefUL, true, true, false, false);
        Assert.Equal((7, read), SimilarReader.Parse(SimilarReader.Line(7, read)));
        var moving = new SimilarRead(100, 100, 0, false, false, true, false);
        Assert.Equal((1, moving), SimilarReader.Parse(SimilarReader.Line(1, moving)));
        Assert.True(SimilarReader.Parse(SimilarReader.Line(2, new SimilarRead(0, 0, 0, false, false, false, true)))!.Value.Read.Failed);
        Assert.Null(SimilarReader.Parse("pic 3 100 100 0123456789abcdef "));   // cut in the middle of writing
        Assert.Null(SimilarReader.Parse("go 3"));
    }

    [Fact]
    public void The_helper_reads_its_list_and_writes_a_line_for_every_picture() {
        using var temp = new TempFolder();
        var paths = new List<string>();
        for (int i = 0; i < 12; i++) { string p = temp.File("p" + i + ".jpg"); using var b = Blocks(i); Pictures.SaveJpeg(b, p); paths.Add(p); }
        paths.Add(temp.File("없는 파일.jpg"));
        System.IO.File.WriteAllLines(temp.File("list.txt"), paths);
        Assert.Equal(0, SimilarReader.RunChild(temp.File("list.txt"), temp.File("out.txt"), 3, null, null));
        var lines = System.IO.File.ReadAllLines(temp.File("out.txt"));
        var read = lines.Select(SimilarReader.Parse).Where(r => r != null).Select(r => r!.Value).ToList();
        Assert.Equal(13, read.Count);
        Assert.Equal(13, lines.Count(l => l.StartsWith("go ")));
        Assert.Equal(12, read.Count(r => r.Read.HasHash));
        Assert.True(read.Single(r => r.Index == 12).Read.Failed);
    }

    [Fact]
    public void Exact_copies_group_by_size_and_content_and_the_one_to_keep_has_a_cover_then_is_not_in_downloads_then_is_newest() {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var a = File(@"Q:\사진\a.jpg", 500, 300, sha: "aa");
        var b = File(Path.Combine(downloads, "a.jpg"), 500, 100, sha: "aa");
        var c = File(@"Q:\보관\a (2).jpg", 500, 200, sha: "aa");
        var other = File(@"Q:\사진\b.jpg", 500, 100, sha: "bb");
        var alone = File(@"Q:\사진\c.jpg", 999, 100, sha: "aa");   // same content can't be another size: no group
        var groups = SimilarGroups.Exact([a, b, c, other, alone]);
        var group = Assert.Single(groups);
        Assert.True(group.Exact);
        // Not in Downloads, then the most recently changed: a (300) before c (200); b in Downloads comes last.
        Assert.Equal([a, c, b], group.Files);
        Assert.Equal(1000, group.Saving);
        a.HasCover = true;
        Assert.Equal(a, SimilarGroups.Exact([a, b, c]).Single().Keep);
        Assert.Contains(SimilarTexts.WhyCover.Now, SimilarInfo.KeepReason(SimilarGroups.Exact([a, b, c]).Single()));
    }

    [Fact]
    public void Nearly_the_same_pictures_gather_around_a_lead_and_a_chain_of_small_steps_does_not_pull_in_a_different_one() {
        // 0 → +3 bits → +3 more: the far end is 6 bits from the lead, beyond "normal" (4).
        var lead = File(@"Q:\a\lead.jpg", 900, 1, 4000, 3000, hash: 0UL);
        var near = File(@"Q:\a\near.jpg", 800, 1, 2000, 1500, hash: 0b111UL);
        var far = File(@"Q:\a\far.jpg", 700, 1, 2000, 1500, hash: 0b111111UL);
        var flat = File(@"Q:\a\flat.jpg", 600, 1, 100, 100, hash: 0b1UL);
        flat.Flat = true;
        var groups = SimilarGroups.Near([far, near, lead, flat], 4, new HashSet<(long, long)>());
        // "near" leads (two neighbours): lead and far both join it... unless lead leads. The rule: most neighbours first.
        var group = Assert.Single(groups);
        Assert.DoesNotContain(flat, group.Files);
        Assert.Equal(lead, group.Keep);   // the most pixels
        Assert.All(group.Files, f => Assert.True(SimilarFiles.Distance(f.Hash, near.Hash) <= 4));
        // Two the person said are different photos never meet in a group.
        lead.ItemId = 1; near.ItemId = 2; far.ItemId = 3;
        var apart = SimilarGroups.Near([lead, near], 4, new HashSet<(long, long)> { (1, 2) });
        Assert.Empty(apart);
        // A group of exact copies only belongs to the other list.
        var x = File(@"Q:\a\x.jpg", 10, 1, 10, 10, sha: "s", hash: 5UL);
        var y = File(@"Q:\b\x.jpg", 10, 1, 10, 10, sha: "s", hash: 5UL);
        Assert.Empty(SimilarGroups.Near([x, y], 4, new HashSet<(long, long)>()));
    }

    [Fact]
    public void What_a_tile_says_about_how_a_file_differs_from_the_suggested_one() {
        var keep = File(@"Q:\a\keep.jpg", 2_000_000, 1, 4000, 3000, hash: 0UL);
        var smaller = File(@"Q:\a\small.jpg", 500_000, 1, 2000, 1500, hash: 1UL);
        var cut = File(@"Q:\a\cut.jpg", 500_000, 1, 3000, 3000, hash: 1UL);
        var webp = File(@"Q:\a\keep.webp", 1_900_000, 1, 4000, 3000, hash: 0UL);
        var marked = File(@"Q:\a\marked.jpg", 2_000_000, 1, 4000, 3000, hash: 3UL);
        var saved = File(@"Q:\a\saved.jpg", 1_000_000, 1, 4000, 3000, hash: 0UL);
        Assert.Equal(SimilarTexts.Smaller.Format("2000×1500"), SimilarInfo.Versus(smaller, keep, false));
        Assert.Equal(SimilarTexts.OtherShape.Now, SimilarInfo.Versus(cut, keep, false));
        Assert.Equal(SimilarTexts.OtherType.Format("WEBP"), SimilarInfo.Versus(webp, keep, false));
        Assert.Equal(SimilarTexts.PictureDiffers.Now, SimilarInfo.Versus(marked, keep, false));
        Assert.Equal(SimilarTexts.MoreCompressed.Now, SimilarInfo.Versus(saved, keep, false));
        var group = new SimilarGroup { Files = [keep, smaller] };
        string lines = SimilarInfo.TileLines(group, smaller, 2);
        Assert.Contains("2000×1500", lines);
        Assert.Contains(SimilarTexts.CoversCount.Format(2), lines);
        Assert.Contains(SimilarTexts.ComparedWith.Now, SimilarInfo.TileLines(group, keep, 0));
        Assert.Contains(SimilarTexts.WhyPixels.Now, SimilarInfo.Card(group, keep, 0));
    }

    [Fact]
    public void A_search_or_a_format_shows_whole_groups() {
        var a = File(@"Q:\a\강아지.jpg"); var b = File(@"Q:\a\copy.png");
        var c = File(@"Q:\a\고양이.jpg"); var d = File(@"Q:\a\cat.jpg");
        var dogs = new SimilarGroup { Files = [a, b] };
        var cats = new SimilarGroup { Files = [c, d] };
        IReadOnlyList<string> Tags(SimilarFile f) => f == d ? ["산책"] : [];
        Assert.Equal([dogs], SimilarGroups.Filter([dogs, cats], "강아지", null, Tags));
        Assert.Equal([cats], SimilarGroups.Filter([dogs, cats], "#산책", null, Tags));
        Assert.Equal([dogs], SimilarGroups.Filter([dogs, cats], "", new HashSet<string> { "PNG" }, Tags));
        Assert.Equal(2, SimilarGroups.Filter([dogs, cats], "", null, Tags).Count);
    }

    [Fact]
    public void What_was_worked_out_about_a_file_is_packed_for_the_cache_and_comes_back_whole() {
        var f = File(@"Q:\a.jpg", width: 4032, height: 3024, sha: new string('a', 64), hash: 0xfeedfaceUL);
        f.Flat = true;
        var g = File(@"Q:\a.jpg");
        Assert.True(SimilarCache.Unpack(SimilarCache.Pack(f), g));
        Assert.Equal((4032, 3024, 0xfeedfaceUL, true, true, false, f.Sha), (g.Width, g.Height, g.Hash, g.HasHash, g.Flat, g.Moving, g.Sha));
        var moving = File(@"Q:\m.webp");
        moving.Moving = true;
        var h = File(@"Q:\m.webp");
        Assert.True(SimilarCache.Unpack(SimilarCache.Pack(moving), h));
        Assert.True(h.Moving && !h.HasHash && h.Sha == null);
        Assert.False(SimilarCache.Unpack([9, 9, 9], h));
    }

    [Fact]
    public void The_date_a_photo_was_taken_is_read_from_its_exif_block() {
        // A JPEG start with an EXIF block (little-endian TIFF): IFD0 points to the EXIF IFD, which has 0x9003.
        var tiff = new List<byte> { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 };
        void U16(int v) { tiff.Add((byte)v); tiff.Add((byte)(v >> 8)); }
        void U32(int v) { U16(v & 0xFFFF); U16(v >> 16); }
        U16(1); U16(0x8769); U16(4); U32(1); U32(26); U32(0);      // IFD0 at 8: one entry, the EXIF IFD at 26
        U16(1); U16(0x9003); U16(2); U32(20); U32(44); U32(0);     // EXIF IFD at 26: the date, 20 bytes at 44
        tiff.AddRange(System.Text.Encoding.ASCII.GetBytes("2024:05:17 14:03:09\0"));
        var app1 = new List<byte> { 0xFF, 0xE1 };
        int length = 2 + 6 + tiff.Count;
        app1.Add((byte)(length >> 8)); app1.Add((byte)length);
        app1.AddRange("Exif\0\0"u8.ToArray());
        app1.AddRange(tiff);
        byte[] jpeg = [0xFF, 0xD8, .. app1, 0xFF, 0xDA, 0, 2];
        Assert.Equal(new DateTime(2024, 5, 17, 14, 3, 9), ExifDate.Read(jpeg));
        Assert.Null(ExifDate.Read([0xFF, 0xD8, 0xFF, 0xDA, 0, 2]));
        Assert.Null(ExifDate.Read("not a picture"u8));
        Assert.True(ExifDate.Has("a.JPG") && !ExifDate.Has("a.png"));
    }

    [Fact]
    public void The_collection_is_a_place_of_its_own() {
        Assert.Equal(Place.Similar, Place.Parse(Place.Similar.ToStored()));
        Assert.Equal(Place.Similar, Place.FromTyped("Album Player\\비슷한 사진 모음"));
        Assert.Equal(Place.Similar, Place.FromTyped("Similar photos"));
        Assert.True(Place.Similar.IsCollection && Place.Similar.Gathers && !Place.Similar.HasPath);
    }

    [Fact]
    public void Each_group_starts_a_row_of_its_own() {
        var input = new GridInput {
            Aspects = [1, 1, 1, 1, 1, 1], Families = [1, 2, 3, 4, 5, 6], NewRow = [true, false, true, false, false, true],
            Columns = 4, CellShape = 0.75, CellWidth = 100,
        };
        var layout = GridLayout.Compute(input);
        Assert.Equal(3, layout.Rows);
        Assert.Equal(0, layout.PlacementOf(2).Column);
        Assert.Equal(0, layout.PlacementOf(5).Column);
        Assert.Equal(2, layout.PlacementOf(4).Column);
    }

    // ----- right before the Recycle Bin -----

    static SimilarFile OnDisk(string path) {
        var info = new FileInfo(path);
        return new SimilarFile { Path = path, Folder = PathText.Parent(path)!, Name = info.Name, Size = info.Length, ModifiedFt = info.LastWriteTimeUtc.ToFileTimeUtc(), Kind = MediaKind.Photo };
    }

    [Fact]
    public void A_copy_goes_only_while_another_byte_for_byte_copy_is_held_and_the_path_still_leads_to_it() {
        using var temp = new TempFolder();
        System.IO.File.WriteAllBytes(temp.File("a.jpg"), [1, 2, 3, 4, 5]);
        System.IO.File.Copy(temp.File("a.jpg"), temp.File("b.jpg"));
        var a = OnDisk(temp.File("a.jpg"));
        var b = OnDisk(temp.File("b.jpg"));
        var group = new SimilarGroup { Exact = true, Files = [a, b] };
        using (var hold = SimilarHold.Lock(b, [group], [b])) {
            Assert.NotNull(hold);
            Assert.Same(a, hold!.Stays);
            Assert.True(hold.StillAt(b.Path));
            // The one that stays can't be deleted or changed meanwhile.
            Assert.ThrowsAny<IOException>(() => System.IO.File.Delete(a.Path));
            Assert.ThrowsAny<IOException>(() => System.IO.File.WriteAllBytes(a.Path, [9]));
        }
        // Both chosen: nothing stays, so nothing goes.
        Assert.Null(SimilarHold.Lock(b, [group], [a, b]));
        // The one that would stay changed since it was looked at (another time): it doesn't count.
        System.IO.File.SetLastWriteTimeUtc(a.Path, DateTime.UtcNow.AddMinutes(-5));
        Assert.Null(SimilarHold.Lock(b, [group], [b]));
    }

    [Fact]
    public void An_exact_copy_is_compared_byte_for_byte_once_more_and_a_link_to_the_same_file_is_no_copy() {
        using var temp = new TempFolder();
        System.IO.File.WriteAllBytes(temp.File("a.jpg"), [1, 2, 3]);
        System.IO.File.WriteAllBytes(temp.File("b.jpg"), [1, 2, 4]);   // same size, other content
        var a = OnDisk(temp.File("a.jpg"));
        var b = OnDisk(temp.File("b.jpg"));
        Assert.Null(SimilarHold.Lock(b, [new SimilarGroup { Exact = true, Files = [a, b] }], [b]));
        // Nearly the same photos are not compared byte for byte.
        using (var near = SimilarHold.Lock(b, [new SimilarGroup { Files = [a, b] }], [b])) Assert.NotNull(near);
        // A hard link is the same file under two names: not a second copy.
        string link = temp.File("link.jpg");
        if (CreateHardLink(link, a.Path, 0)) {
            var linked = OnDisk(link);
            Assert.Null(SimilarHold.Lock(linked, [new SimilarGroup { Exact = true, Files = [a, linked] }], [linked]));
        }
    }

    [Fact]
    public void A_file_put_in_the_place_of_the_one_that_was_checked_is_not_sent() {
        using var temp = new TempFolder();
        System.IO.File.WriteAllBytes(temp.File("a.jpg"), [1, 2, 3]);
        System.IO.File.WriteAllBytes(temp.File("b.jpg"), [1, 2, 3]);
        var a = OnDisk(temp.File("a.jpg"));
        var b = OnDisk(temp.File("b.jpg"));
        using var hold = SimilarHold.Lock(b, [new SimilarGroup { Exact = true, Files = [a, b] }], [b]);
        Assert.NotNull(hold);
        // Renamed away (the held file allows that) and another file put in its place.
        System.IO.File.Move(b.Path, temp.File("b moved.jpg"));
        System.IO.File.WriteAllBytes(temp.File("b.jpg"), [1, 2, 3]);
        Assert.False(hold!.StillAt(b.Path));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string newName, string existing, nint security);

    // ----- records -----

    [Fact]
    public async Task Fingerprints_are_kept_for_files_of_added_folders_and_go_when_the_folder_is_taken_out() {
        using var temp = new TempFolder();
        var cache = new CacheStore(temp.File("cache.sqlite"));
        var folder = new StoredPath(3, @"\Photos");
        await cache.SaveListing(folder, 7, 1, 0, []);
        await cache.SaveFingerprints([new CacheStore.FingerprintRow(3, @"\Photos\a.jpg", 10, 20, [1, 2]), new CacheStore.FingerprintRow(3, @"\Other\b.jpg", 1, 2, [3])], SimilarFiles.Model);
        var back = await cache.LoadFingerprints(SimilarFiles.Model);
        Assert.Equal(2, back.Count);
        Assert.Equal([1, 2], back.Single(r => r.Path.EndsWith("a.jpg")).Data);
        Assert.Empty(await cache.LoadFingerprints(SimilarFiles.Model + 1));
        await cache.ForgetShelfFolder(7);
        Assert.Equal(@"\Other\b.jpg", Assert.Single(await cache.LoadFingerprints(SimilarFiles.Model)).Path);
        cache.Close();
        await cache.Closed;
    }

    [Fact]
    public async Task Different_photos_are_remembered_and_covers_and_tags_hand_over_to_the_copy_that_stays_and_back() {
        using var temp = new TempFolder();
        var store = new LibraryStore(temp.File("library.sqlite"));
        Assert.Equal(DbOpenState.Ready, await store.Opened);
        var a = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\p\a.jpg") });
        var b = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\p\b.jpg") });
        await store.AddNotSame([(b.Id, a.Id), (a.Id, a.Id)]);
        Assert.Equal([(Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id))], await store.LoadNotSame());
        var cover = await store.AddCover(new CoverRecord { ItemId = a.Id, Width = 10, Height = 10 });
        var other = await store.AddCover(new CoverRecord { ItemId = b.Id, Width = 20, Height = 10 });
        await store.TagItems([a.Id], "산책");
        await store.TagItems([a.Id, b.Id], "강아지");
        var handed = await store.HandOver(a.Id, b.Id);
        Assert.Equal([cover.Id], handed.Covers);
        Assert.Equal(["산책"], handed.NewTags);
        Assert.All(await store.LoadCovers(), picture => Assert.Equal(b.Id, picture.ItemId));
        Assert.Equal(2, (await store.LoadCovers()).Count);
        Assert.Contains((b.Id, "산책"), await store.LoadItemTags());
        await store.HandBack(a.Id, b.Id, handed);
        Assert.Equal(a.Id, (await store.LoadCovers()).Single(c => c.Id == cover.Id).ItemId);
        Assert.Equal(b.Id, (await store.LoadCovers()).Single(c => c.Id == other.Id).ItemId);
        Assert.DoesNotContain((b.Id, "산책"), await store.LoadItemTags());
        Assert.Contains((b.Id, "강아지"), await store.LoadItemTags());
        store.Close();
    }

    // ----- what the second reader found -----

    [Fact]
    public void A_copy_of_the_lead_that_was_judged_apart_from_another_picture_can_still_join_it() {
        var a1 = File(@"Q:\a\a1.jpg", 10, 1, 100, 100, sha: "s", hash: 0UL);
        var a2 = File(@"Q:\b\a2.jpg", 10, 1, 100, 100, sha: "s", hash: 0UL);
        var b = File(@"Q:\a\b.jpg", 9, 1, 100, 100, hash: 1UL);
        a1.ItemId = 1; a2.ItemId = 2; b.ItemId = 3;
        var groups = SimilarGroups.Near([a1, a2, b], 4, new HashSet<(long, long)> { (1, 3) });
        var group = Assert.Single(groups);
        Assert.Contains(b, group.Files);
        Assert.DoesNotContain(a1, group.Files);
    }

    [Fact]
    public void Fill_bytes_and_markers_without_a_length_before_the_exif_block_are_stepped_over() {
        byte[] tiff = [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 1, 0, 0x69, 0x87, 4, 0, 1, 0, 0, 0, 26, 0, 0, 0, 0, 0, 0, 0,
            1, 0, 3, 0x90, 2, 0, 20, 0, 0, 0, 44, 0, 0, 0, 0, 0, 0, 0, .. System.Text.Encoding.ASCII.GetBytes("2023:01:02 03:04:05\0")];
        int length = 2 + 6 + tiff.Length;
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xFF, 0xD0, 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. "Exif\0\0"u8.ToArray(), .. tiff, 0xFF, 0xDA, 0, 2];
        Assert.Equal(new DateTime(2023, 1, 2, 3, 4, 5), ExifDate.Read(jpeg));
    }

    [Fact]
    public void In_a_case_sensitive_folder_two_names_that_differ_by_case_are_two_files() {
        var upper = new SimilarFile { Path = @"Q:\p\A.jpg", Folder = @"Q:\p", Name = "A.jpg", Size = 5, ModifiedFt = 7, CaseExact = true };
        var lower = new SimilarFile { Path = @"Q:\p\a.jpg", Folder = @"Q:\p", Name = "a.jpg", Size = 5, ModifiedFt = 7, CaseExact = true };
        Assert.False(upper.SameAs(lower));
        var plain = new SimilarFile { Path = @"Q:\p\a.jpg", Folder = @"Q:\p", Name = "a.jpg", Size = 5, ModifiedFt = 7 };
        Assert.True(plain.SameAs(new SimilarFile { Path = @"Q:\p\A.jpg", Folder = @"Q:\p", Name = "A.jpg", Size = 5, ModifiedFt = 7 }));
    }

    [Fact]
    public async Task Taking_a_folder_out_forgets_the_fingerprints_right_inside_it_also_with_emoji_and_keeps_a_folder_added_on_its_own() {
        using var temp = new TempFolder();
        var cache = new CacheStore(temp.File("cache.sqlite"));
        await cache.SaveListing(new StoredPath(3, @"\사진 😀"), 7, 1, 0, []);
        await cache.SaveListing(new StoredPath(3, @"\사진 😀\따로"), 8, 1, 0, []);
        await cache.SaveFingerprints([new CacheStore.FingerprintRow(3, @"\사진 😀\a.jpg", 1, 1, [1]), new CacheStore.FingerprintRow(3, @"\사진 😀\따로\b.jpg", 1, 1, [2])], SimilarFiles.Model);
        await cache.ForgetShelfFolder(7);
        Assert.Equal(@"\사진 😀\따로\b.jpg", Assert.Single(await cache.LoadFingerprints(SimilarFiles.Model)).Path);
        cache.Close();
        await cache.Closed;
    }

    [Fact]
    public void Readers_read_every_file_once_a_few_at_a_time_and_stop_when_asked() {
        var items = Enumerable.Range(0, 200).ToList();
        var seen = new System.Collections.Concurrent.ConcurrentDictionary<int, int>();
        int now = 0, most = 0;
        var threads = new System.Collections.Concurrent.ConcurrentDictionary<int, bool>();
        Readers.Run(items, 8, i => {
            int at = Interlocked.Increment(ref now);
            int seenMost;
            while (at > (seenMost = Volatile.Read(ref most)) && Interlocked.CompareExchange(ref most, at, seenMost) != seenMost) { }
            threads[Environment.CurrentManagedThreadId] = Thread.CurrentThread.Priority == ThreadPriority.BelowNormal;
            seen.AddOrUpdate(i, 1, (_, n) => n + 1);
            Thread.Sleep(1);
            Interlocked.Decrement(ref now);
        }, CancellationToken.None);
        Assert.Equal(200, seen.Count);
        Assert.All(seen.Values, n => Assert.Equal(1, n));
        Assert.InRange(most, 2, 8);
        Assert.All(threads.Values, Assert.True);   // below normal: the screen goes first

        // Fewer files than readers, none, and no number of readers given.
        int few = 0;
        Readers.Run([1, 2], 8, _ => Interlocked.Increment(ref few), CancellationToken.None);
        Readers.Run(new List<int>(), 8, _ => Interlocked.Increment(ref few), CancellationToken.None);
        Readers.Run([3], 0, _ => Interlocked.Increment(ref few), CancellationToken.None);
        Assert.Equal(3, few);

        // Stopped: it throws once the readers have stopped, and reads no more.
        using var stop = new CancellationTokenSource();
        int read = 0;
        Assert.Throws<OperationCanceledException>(() => Readers.Run(items, 3, _ => { if (Interlocked.Increment(ref read) == 10) stop.Cancel(); }, stop.Token));
        Assert.InRange(read, 10, 13);

        // A reader's own problem comes out, and the others stop.
        int tried = 0;
        var problem = Assert.Throws<InvalidOperationException>(() => Readers.Run(items, 4, i => { Interlocked.Increment(ref tried); if (i == 5) throw new InvalidOperationException("five"); }, CancellationToken.None));
        Assert.Equal("five", problem.Message);
        Assert.True(tried < items.Count);
    }

    [Fact]
    public void Whether_a_drive_seeks_is_asked_without_rights_and_not_for_a_network_folder() {
        Assert.Null(AlbumPlayer.Windows.FileIdentity.NoSeekPenalty(@"\\server\share\a.jpg"));
        // C: answers on this PC (an SSD or a disk), the same each time.
        var c = AlbumPlayer.Windows.FileIdentity.NoSeekPenalty(@"C:\Windows");
        Assert.Equal(c, AlbumPlayer.Windows.FileIdentity.NoSeekPenalty(@"C:\Users"));
    }
}
