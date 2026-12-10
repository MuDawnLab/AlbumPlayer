using System.Diagnostics;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class FaceCheck {
    static Task<bool> Until(Func<bool> done, int ms = 30000) => MadeUp.Until(done, ms);

    /// <summary>Pictures of four people (and of cats, dogs and a tram): every kind of file there is, cut out of the Pexels files.</summary>
    internal static void Media(string media, string ffmpeg) {
        string real = TestMedia.RealFolder() ?? throw new DirectoryNotFoundException("No sample media folder (GANJIK_REAL or .real-media.txt).");
        var scenes = Scenes().ToDictionary(f => Path.GetFileNameWithoutExtension(f));
        string trip = Path.Combine(media, "안쪽"), noTile = Path.Combine(media, "칸 그림 없음");
        foreach (string folder in new[] { media, trip, noTile }) Directory.CreateDirectory(folder);
        SKBitmap Of(string file) => SKBitmap.Decode(file);
        void Cut(SKBitmap from, string to, double x, double y, double w, double h, bool mirror = false, float bright = 1, SKEncodedOrigin? turned = null) {
            var part = SKRectI.Create((int)(x * from.Width), (int)(y * from.Height), (int)(w * from.Width), (int)(h * from.Height));
            using var made = new SKBitmap(new SKImageInfo(part.Width, part.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(made)) {
                if (mirror) canvas.Scale(-1, 1, part.Width / 2f, 0);
                using var paint = new SKPaint { ColorFilter = SKColorFilter.CreateLighting(new SKColor((byte)(255 * Math.Min(1, bright)), (byte)(255 * Math.Min(1, bright)), (byte)(255 * Math.Min(1, bright))), bright > 1 ? new SKColor((byte)((bright - 1) * 255), (byte)((bright - 1) * 255), (byte)((bright - 1) * 255)) : SKColors.Black) };
                using var image = SKImage.FromBitmap(from);
                canvas.DrawImage(image, SKRect.Create(part.Left, part.Top, part.Width, part.Height), SKRect.Create(part.Width, part.Height), new SKSamplingOptions(SKFilterMode.Linear), paint);
            }
            if (to.EndsWith(".png")) Pictures.SavePng(made, to);
            else if (to.EndsWith(".webp")) { using var image = SKImage.FromBitmap(made); using var data = image.Encode(SKEncodedImageFormat.Webp, 92); File.WriteAllBytes(to, data.ToArray()); }
            else Pictures.SaveJpeg(made, to, 92);
        }
        using (var violin = Of(scenes["17711111-0"]))
        using (var violin2 = Of(scenes["17711111-1"]))
        using (var violin3 = Of(scenes["17711111-2"])) {
            Cut(violin, Path.Combine(media, "바이올린 1.jpg"), 0, 0, 1, 1);
            Cut(violin2, Path.Combine(media, "바이올린 2.jpg"), 0.1, 0, 0.8, 1, bright: 0.8f);
            Cut(violin3, Path.Combine(media, "바이올린 3.png"), 0.2, 0, 0.6, 0.9);
            Cut(violin2, Path.Combine(media, "바이올린 거울.webp"), 0.2, 0, 0.7, 1, mirror: true);
            Cut(violin3, Path.Combine(trip, "바이올린 밝게.jpg"), 0.1, 0, 0.7, 1, bright: 1.15f);
            Cut(violin, Path.Combine(noTile, "바이올린 나중.jpg"), 0.15, 0, 0.7, 1);
        }
        using (var man = CoverRender.ReadPicture(Path.Combine(real, "black-and-white-portrait-mens-fashion.jpg"), ffmpeg, 1600)!) {
            Cut(man, Path.Combine(media, "남자.jpg"), 0, 0, 1, 1);
            Cut(man, Path.Combine(media, "남자 둘.jpg"), 0.08, 0.03, 0.85, 0.8, bright: 0.85f);
            Cut(man, Path.Combine(trip, "남자 거울.jpg"), 0.05, 0, 0.9, 0.9, mirror: true);
        }
        using (var suit = CoverRender.ReadPicture(Path.Combine(real, "정장.jpg"), ffmpeg, 1600)!) {
            Cut(suit, Path.Combine(media, "정장.jpg"), 0, 0, 1, 1);
            Cut(suit, Path.Combine(noTile, "정장 나중.jpg"), 0.1, 0, 0.8, 0.8);
        }
        using (var cook = Of(scenes["17722882-1"])) Cut(cook, Path.Combine(media, "요리사.jpg"), 0, 0, 1, 1);
        using (var shop = Of(scenes["17720944-1"])) Cut(shop, Path.Combine(media, "가게.jpg"), 0, 0, 1, 1);
        using (var cat = Of(scenes["15307802-0"])) Cut(cat, Path.Combine(media, "고양이.jpg"), 0, 0, 1, 1);
        using (var tram = Of(scenes["17099251-0"])) Cut(tram, Path.Combine(media, "전차.jpg"), 0, 0, 1, 1);
        // Two people in one picture.
        using (var a = Of(Path.Combine(media, "남자.jpg")))
        using (var b = Of(Path.Combine(media, "바이올린 1.jpg")))
        using (var two = new SKBitmap(new SKImageInfo(1600, 900, SKColorType.Bgra8888, SKAlphaType.Opaque))) {
            using (var canvas = new SKCanvas(two)) {
                using var left = SKImage.FromBitmap(a);
                using var right = SKImage.FromBitmap(b);
                var how = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
                canvas.DrawImage(left, SKRect.Create(0, 0, 900f * a.Width / a.Height, 900), how);
                canvas.DrawImage(right, SKRect.Create(b.Width * 0.2f, 0, b.Width * 0.6f, b.Height * 0.9f), SKRect.Create(800, 0, 800, 900), how);
            }
            Pictures.SaveJpeg(two, Path.Combine(media, "둘이 함께.jpg"), 92);
        }
        void Make(string to, string arguments) { var (exit, _, errors) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -y " + arguments + " " + Ffmpeg.Quote(to), 120000); if (exit != 0) Fail(Path.GetFileName(to) + ": " + errors); }
        string film = Path.Combine(real, "17711111_1920_1080_25fps.mp4");
        Make(Path.Combine(media, "바이올린 영상.mp4"), $"-ss 1 -t 6 -i {Ffmpeg.Quote(film)} -an -vf scale=1280:-2 -c:v h264_mf -hw_encoding 0 -b:v 4M -pix_fmt nv12");
        Make(Path.Combine(media, "바이올린 움짤.gif"), $"-ss 3 -t 2 -i {Ffmpeg.Quote(film)} -vf fps=8,scale=640:-2");
        Make(Path.Combine(media, "바이올린 움짤.webp"), $"-ss 4 -t 2 -i {Ffmpeg.Quote(film)} -an -vf fps=8,scale=640:-2 -c:v libwebp_anim -quality 85 -loop 0");
        Make(Path.Combine(media, "남자.avif"), $"-i {Ffmpeg.Quote(Path.Combine(media, "남자.jpg"))} -c:v libsvtav1 -crf 30 -pix_fmt yuv420p");
        // A video Windows has no picture for (it has no codec for it).
        Make(Path.Combine(noTile, "옛 영상.mkv"), $"-ss 2 -t 1 -i {Ffmpeg.Quote(film)} -an -vf scale=960:-2 -c:v ffv1 -pix_fmt yuv420p");
        // A photo saved lying on its side, with a note in it that says so.
        string turned = Path.Combine(media, "돌아간 사진.jpg");
        Make(Path.Combine(media, "tmp.jpg"), $"-i {Ffmpeg.Quote(Path.Combine(media, "남자.jpg"))} -vf transpose=2 -q:v 2");
        File.WriteAllBytes(turned, WithOrigin(File.ReadAllBytes(Path.Combine(media, "tmp.jpg")), 6));
        File.Delete(Path.Combine(media, "tmp.jpg"));
    }

    // The bytes of a JPEG with an EXIF note "turn it so".
    static byte[] WithOrigin(byte[] jpeg, byte origin) {
        byte[] exif = [0xFF, 0xE1, 0, 34, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, origin, 0, 0, 0, 0, 0, 0];
        return [.. jpeg.AsSpan(0, 2), .. exif, .. jpeg.AsSpan(2)];
    }

    // Tile pictures are made for what is in this folder, as when it is looked at.
    internal static async Task Tiles(Catalog catalog, string folder) {
        var listing = catalog.Listings.Find(folder)!;
        var tiles = listing.Files.Select(f => new Tile { Folder = folder, File = f, CaseExact = listing.CaseSensitive }).ToList();
        var asker = new object();
        catalog.Tiles.Want(asker, tiles.Select(t => catalog.WantFor(t, 200)).ToList());
        await Until(() => tiles.All(t => catalog.Listings.Find(folder)!.Files.First(f => f.Name == t.Name).TileSaved), 60000);
        catalog.Tiles.Want(asker, []);
        foreach (var f in catalog.Listings.Find(folder)!.Files.Where(f => !f.TileSaved)) Fail("no tile picture: " + f.Name);
    }

    internal static async Task<CoverRecord> Cover(NightCheck.Room room, string path, CropFraction crop, double? ms = null) {
        CoverDraft draft;
        if (ms is { } at) {
            var peek = await Task.Run(() => ScenePeek.Open(path, room.Ffprobe));
            var frame = await CoverChecks.Scene(peek!, (int)at);
            peek!.Dispose();
            draft = new CoverDraft { Path = path, SceneMs = at, Frame = frame, DurationMs = 6000, Crop = crop };
        } else draft = new CoverDraft { Path = path, Crop = crop };
        var made = (await room.Catalog.SaveCover(draft)).Cover!;
        await Until(() => room.Catalog.Jobs.Summary().Open == 0, 120000);
        return room.Catalog.Model.Cover(made.Id)!;
    }

    internal static async Task Ready(FaceSearch search) => await Until(() => !search.Loading && !search.Busy, 120000);

    static string Where(FacePicture p) => p.Name + (p.Kind == FacePictureKind.Cover ? " (thumbnail)" : "");

    /// <summary>Looking for faces, without a window: which pictures are looked at, stopping, resting while a video plays, tiles that
    /// are missing, drives that are away, moving, renaming, changed files, thumbnails made later, deleting everything.</summary>
    public static async Task Find() {
        Say("== looking for faces ==");
        if (TestMedia.RealFolder() == null) { Say("      (no sample media folder: skipped)"); return; }
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        MadeCheck.OnlyOwnDrive(catalog, room.Data);
        await catalog.AfterFirstScreen();
        await Task.Run(() => catalog.UseToolsForChecks(room.Ffmpeg, room.Ffprobe));
        FaceSearch.ModelFolder = Models;
        string bin = Path.Combine(room.Data, "bin");
        Directory.CreateDirectory(bin);
        catalog.RecycleForChecks = path => File.Move(path, Path.Combine(bin, Path.GetFileName(path)), true);
        string media = room.Media, inner = Path.Combine(media, "안쪽"), noTile = Path.Combine(media, "칸 그림 없음");
        AppState.Change(AppSettings.PremakeTiles, "0");
        FaceSearch? search = null;
        try {
            await Task.Run(() => Media(media, room.Ffmpeg));
            await catalog.AddFolder(media);
            await Until(() => catalog.Listings.Find(media) != null && catalog.Listings.Find(inner) != null && catalog.Listings.Find(noTile) != null);
            int files = catalog.Listings.Tree(media).Sum(l => l.Files.Count);
            Say($"      {files} files");
            await Tiles(catalog, media);
            await Tiles(catalog, inner);
            var rowsBefore = await OldAppCheck.Dump(room.Library);
            Check(!File.Exists(room.Paths.FacesDb), "nothing about faces is written before anybody asks");

            // ----- what there is to look at -----
            search = catalog.NewFaceSearch();
            await search.Load();
            await Ready(search);
            int tiles = catalog.Listings.Find(media)!.Files.Count + catalog.Listings.Find(inner)!.Files.Count;
            Check(search is { Any: false, Problem: null, Closed: false } && search.Pictures == tiles && search.Unread == tiles && search.Missing == 3 && search.FaceCount == 0,
                $"{search.Pictures} pictures to look at (the tiles that are on C:), {search.Missing} files without one");
            Check(!File.Exists(room.Paths.FacesDb) && FaceSearch.ChildrenForChecks == 0, "opening the window starts nothing and writes nothing");

            // ----- a video plays: it rests -----
            var playing = new object();
            catalog.Playing.Set(playing, true);
            search.Start();
            await Until(() => search.Resting, 10000);
            Check(search.Busy && search.Resting && search.Done == 0 && FaceSearch.ChildrenForChecks == 0, "while a video plays it rests, and no copy of the program is running");
            catalog.Playing.Set(playing, false);
            await Until(() => FaceSearch.ChildrenForChecks == 1, 10000);
            Check(FaceSearch.ChildrenForChecks == 1, "it goes on when the video stops, with one copy of the program");
            // ----- stopped half-way: what was found stays -----
            await Until(() => search.FaceCount > 0 || search.Done > 0 || FaceSearch.ChildrenForChecks == 0, 5000);
            search.Stop();
            await Ready(search);
            int first = search.Pictures - search.Unread;
            Check(FaceSearch.ChildrenForChecks == 0 && search.Unread + first == tiles, $"stopped: {first} of {tiles} were looked at, {search.FaceCount} faces; no copy is running");
            var clock = Stopwatch.StartNew();
            search.Start();
            await Ready(search);
            Check(search.Unread == 0 && search.Problem == null, $"again: only the {tiles - first} others ({clock.Elapsed.TotalSeconds:F1} s)" + search.Problem);
            foreach (var p in search.PicturesForChecks) Say($"      {Where(p)}: {p.Faces.Count} faces" + (p.Faces.Count > 0 ? " — " + string.Join(", ", p.Faces.Select(f => $"{f.Score:F2}")) : ""));
            FacePicture Pic(string name, FacePictureKind kind = FacePictureKind.Tile) => search.PicturesForChecks.First(p => p.Name == name && p.Kind == kind && p.Current);
            int FacesOf(string name) => Pic(name).Faces.Count;
            string[] with = ["바이올린 1.jpg", "바이올린 2.jpg", "바이올린 3.png", "바이올린 거울.webp", "바이올린 밝게.jpg", "남자.jpg", "남자 둘.jpg", "남자 거울.jpg", "정장.jpg", "바이올린 영상.mp4", "바이올린 움짤.gif", "바이올린 움짤.webp", "남자.avif", "돌아간 사진.jpg"];
            Check(with.All(n => FacesOf(n) >= 1), "a face in each photo (JPG, PNG, WebP, AVIF, one saved on its side), the video, the GIF and the moving WebP" + string.Concat(with.Where(n => FacesOf(n) == 0).Select(n => " — none: " + n)));
            Check(FacesOf("둘이 함께.jpg") == 2 && FacesOf("고양이.jpg") == 0 && FacesOf("전차.jpg") == 0, "two in the picture of two, none in the cat and the tram");
            var groups = await Task.Run(() => FaceGroups.Build(FaceQuestion.Of(search.Faces(), search.Numbers), 0.36, 2, default));
            var faces = search.Faces();
            foreach (var g in groups.Groups) Say("      group: " + string.Join(", ", g.Faces.Select(i => Where(faces[i].Picture))));
            Say("      alone: " + string.Join(", ", groups.Singles.Select(i => Where(faces[i].Picture))));
            Check(groups.Groups.Count >= 2 && groups.Groups.Any(g => g.Faces.Count >= 8 && g.Faces.All(i => faces[i].Picture.Name.StartsWith("바이올린") || faces[i].Picture.Name.StartsWith("둘이"))), "the violin maker is one group");
            OldAppCheck.StillThere(rowsBefore, await OldAppCheck.Dump(room.Library), "looking for faces");
            Check((await OldAppCheck.Dump(room.Library))["item"].Count == rowsBefore["item"].Count && catalog.Model.Tags.IsEmpty, "and nothing new is in the records either: no record, no tag");

            // ----- the tiles that are missing, only when asked -----
            search.StartMissing();
            await Ready(search);
            Check(search.Missing == 0 && search.Unread == 0 && catalog.Listings.Find(noTile)!.Files.All(f => f.TileSaved) && Pic("정장 나중.jpg").Faces.Count == 1 && Pic("옛 영상.mkv").Faces.Count == 1, $"[이것도 찾기]: the tiles are made, stay on C:, and were looked at (missing {search.Missing})");
            Check(FaceSearch.ChildrenForChecks == 0, "and no copy is running");

            // ----- naming: a tag on the original, and only then a record -----
            var violin = faces.Where(f => f.Picture.Name.StartsWith("바이올린") && f.Picture.Name != "바이올린 나중.jpg").ToList();
            Say($"      pictures looked at: {search.Pictures}");
            violin = search.Faces().Where(f => f.Picture.Name.StartsWith("바이올린") && f.Picture.Name != "바이올린 나중.jpg").ToList();
            var shelfBefore = catalog.Model.Shelf.Length;
            await search.Name(violin, " #장인 ");
            Check(catalog.Model.Tags.CountOf("장인") == violin.Select(f => f.Picture).Distinct().Count() && catalog.Model.Shelf.Length == shelfBefore && !catalog.Model.Covers.Any(),
                $"named: {catalog.Model.Tags.CountOf("장인")} files carry the tag; no folder and no thumbnail came of it");
            groups = await Task.Run(() => FaceGroups.Build(FaceQuestion.Of(faces = search.Faces(), search.Numbers), 0.36, 2, default));
            var person = groups.Groups[0];
            Check(person.Name == "장인" && person.Faces.Count == violin.Count && person.New.Any(i => faces[i].Picture.Name == "바이올린 나중.jpg"), "the person comes first, with the others that look like them offered as new: " + string.Join(", ", person.New.Select(i => Where(faces[i].Picture))));
            var later = faces.First(f => f.Picture.Name == "바이올린 나중.jpg");
            Check(later.Name == "" && catalog.Model.Tags.Of(catalog.Model.ItemAt(later.Picture.Place)?.Id ?? 0).Count == 0, "nobody is tagged who was not said to be");

            // ----- not this person -----
            var mirror = violin.First(f => f.Picture.Name == "바이올린 거울.webp");
            await search.NotThisPerson([mirror], "장인");
            Check(mirror.Name == "" && mirror.IsNot("장인") && !catalog.Model.Tags.Carries(mirror.Picture.ItemId, "장인"), "not this person: the name and the tag come off");
            var two = search.Faces().Where(f => f.Picture.Name == "둘이 함께.jpg").ToList();
            await search.Name(two, "둘 다");
            await search.NotThisPerson([two[0]], "둘 다");
            Check(catalog.Model.Tags.Carries(two[1].Picture.ItemId, "둘 다"), "with another face of that person in the same file the tag stays");
            await search.NotThisPerson([two[1]], "둘 다");
            Check(!catalog.Model.Tags.Carries(two[1].Picture.ItemId, "둘 다"), "and goes with the last one");
            await search.TakeOut([search.Faces().First(f => f.Picture.Name == "정장.jpg")]);

            // ----- a tag renamed and deleted elsewhere -----
            catalog.RenameTag("장인", "바이올린 장인");
            await catalog.RecordsLineForChecks;
            await catalog.FacesLineForChecks;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Check(violin.Where(f => f != mirror).All(f => f.Name == "바이올린 장인") && mirror.IsNot("바이올린 장인"), "the tag gets another name: so does the person");

            // ----- closed and opened again: it is all there -----
            string Told() => string.Join("\n", search!.PicturesForChecks.SelectMany(p => p.Faces.Select(f => $"{p.Name}|{f.X:R}|{f.Name}|{string.Join(",", f.Not)}")).Order(StringComparer.Ordinal));
            string before = Told();
            async Task Again() {
                search!.Close();
                search = catalog.NewFaceSearch();
                await search.Load();
                await Ready(search);
            }
            await Again();
            Check(Told() == before && search.Unread == 0 && search.Missing == 0, "closed and opened: the same faces, the same names, nothing to look at again");

            // ----- moved, renamed, its folder renamed: the faces and what was said go along -----
            string there = Path.Combine(media, "옮긴 곳");
            Directory.CreateDirectory(there);
            var batch = (await catalog.Files!.Enqueue(new AlbumPlayer.Files.TransferRequest { Items = [new() { From = Path.Combine(media, "바이올린 1.jpg"), TargetFolder = there }, new() { From = Path.Combine(media, "바이올린 거울.webp"), TargetFolder = there }, new() { From = Path.Combine(media, "남자.jpg"), TargetFolder = there }] })).Batch!;
            await Until(() => !batch.Active);
            await catalog.Files.RenameFile(Path.Combine(media, "정장.jpg"), "새 정장.jpg");
            await Until(() => catalog.Listings.Find(there) is { Files.Count: 3 } && catalog.Listings.Find(media)!.Files.Any(f => f.Name == "새 정장.jpg"));
            await Task.Delay(700);
            await catalog.FacesLineForChecks;
            await Again();
            Check(search.Unread == 0 && Pic("바이올린 1.jpg").Faces[0].Name == "바이올린 장인" && Pic("바이올린 거울.webp").Faces[0].IsNot("바이올린 장인") && Pic("남자.jpg").Faces.Count == 1 && Pic("새 정장.jpg").Faces[0].Alone,
                $"moved and renamed here: everything goes along, nothing is looked at again ({search.Unread} unread, {search.Missing} without a tile)");
            Check(File.Exists(Pic("바이올린 1.jpg").File), "its face is still shown from the tile it had");
            string renamed = await catalog.Files.RenameFolder(there, "새 이름의 폴더");
            await Until(() => catalog.Listings.Find(renamed) is { Files.Count: 3 } && catalog.Listings.Find(media)!.Folders.Any(f => f.Name == "새 이름의 폴더"));
            await Task.Delay(700);
            await catalog.FacesLineForChecks;
            await Again();
            Check(search.Unread == 0 && Pic("바이올린 1.jpg").Faces[0].Name == "바이올린 장인" && Pic("남자.jpg").Faces.Count == 1, $"a folder renamed: the same ({search.Unread} unread)");

            // ----- the file changed: looked at again, and the same face keeps what was said of it -----
            string changed = Path.Combine(media, "바이올린 2.jpg");
            await Task.Run(() => {
                using var picture = SKBitmap.Decode(changed);
                using var part = new SKBitmap(new SKImageInfo(picture.Width * 9 / 10, picture.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
                using (var canvas = new SKCanvas(part)) canvas.DrawBitmap(picture, 0, 0);
                Pictures.SaveJpeg(part, changed, 90);
            });
            catalog.Open(media, WorkRank.OnScreen, fresh: true);
            await Until(() => catalog.Listings.Find(media)!.Files.First(f => f.Name == "바이올린 2.jpg") is { TileSaved: false });
            await Tiles(catalog, media);
            await Again();
            Check(search.Unread == 1, $"a changed file is to be looked at again ({search.Unread})");
            search.Start();
            await Ready(search);
            Check(search.Unread == 0 && Pic("바이올린 2.jpg").Faces is [{ Name: "바이올린 장인" }] && search.PicturesForChecks.Count(p => p.Name == "바이올린 2.jpg") == 1, "its face keeps its name, and what was found before is gone");

            // ----- it gets a thumbnail: that is looked at, the tile's faces don't show twice -----
            var cover = await Cover(room, Path.Combine(renamed, "바이올린 1.jpg"), new CropFraction(0.2, 0, 0.6, 1));
            var other = await Cover(room, Path.Combine(media, "바이올린 영상.mp4"), new CropFraction(0.15, 0, 0.7, 1), 2500);
            // (One whose frame shows none of the face that was named.)
            var empty = await Cover(room, Path.Combine(media, "바이올린 3.png"), new CropFraction(0, 0.7, 0.3, 0.3));
            await Again();
            Check(search.Unread == 3, $"the thumbnails are to be looked at ({search.Unread})");
            int Shown(string name) => search!.Faces().Count(f => f.Picture.Name == name);
            Check(Shown("바이올린 1.jpg") == 1, "until then what was said of the tile's face still shows");
            search.Start();
            await Ready(search);
            var now = search.Faces().Where(f => f.Picture.Name == "바이올린 1.jpg").ToList();
            Check(now is [{ Name: "바이올린 장인", Picture.Kind: FacePictureKind.Cover }], "then the thumbnail's face shows instead, with its name, once");
            Check(Shown("바이올린 영상.mp4") == 1 && Shown("바이올린 3.png") == 1 && search.Faces().First(f => f.Picture.Name == "바이올린 3.png").Picture.Kind == FacePictureKind.Tile, "a name the thumbnail has no face for is not lost");
            await Again();
            Check(Shown("바이올린 1.jpg") == 1 && Shown("바이올린 3.png") == 1 && search.Unread == 0, "also when opened again");
            // ----- hidden, in the bin, deleted: not looked at, and back again -----
            catalog.HideCovers([cover.Id], true);
            await catalog.RecordsLineForChecks;
            await Again();
            Check(Shown("바이올린 1.jpg") == 0 && search.Unread == 0, "a file whose thumbnails are all hidden shows none of its faces");
            catalog.HideCovers([cover.Id], false);
            await catalog.RecordsLineForChecks;
            catalog.TrashCovers([other.Id]);
            await catalog.RecordsLineForChecks;
            await Again();
            Check(Shown("바이올린 1.jpg") == 1 && Shown("바이올린 영상.mp4") == 1 && search.Faces().First(f => f.Picture.Name == "바이올린 영상.mp4") is { Name: "바이올린 장인", Picture.Kind: FacePictureKind.Tile }, "shown again it is there; without its thumbnail the video's tile shows its face and name again");
            // ----- in the Recycle Bin -----
            await catalog.RecycleOriginals([Path.Combine(media, "남자 둘.jpg")]);
            await Until(() => catalog.Listings.Find(media)!.Files.All(f => f.Name != "남자 둘.jpg"));
            await Again();
            Check(Shown("남자 둘.jpg") == 0, "a file in the Recycle Bin shows none");

            // ----- a file made from an original: its people are the original's -----
            string made = Path.Combine(media, "새 파일.jpg");
            await Task.Run(() => File.Copy(Path.Combine(renamed, "남자.jpg"), made));
            catalog.Open(media, WorkRank.OnScreen, fresh: true);
            await Until(() => catalog.Listings.Find(media)!.Files.Any(f => f.Name == "새 파일.jpg"));
            await catalog.NoteMade(made, Path.Combine(media, "고양이.jpg"), MadeHow.NewFile, null);
            await Tiles(catalog, media);
            await Again();
            search.Start();
            await Ready(search);
            var fromMade = search.Faces().First(f => f.Picture.Name == "새 파일.jpg");
            await search.Name([fromMade], "새 사람");
            catalog.Model.Volumes.TryStore(Path.Combine(media, "고양이.jpg"), out var source);
            catalog.Model.Volumes.TryStore(made, out var madePlace);
            Check(catalog.Model.Tags.Of(catalog.Model.ItemAt(source)!.Id).SequenceEqual(["새 사람"]) && catalog.Model.Tags.Of(catalog.Model.ItemAt(madePlace)!.Id).Count == 0, "a new file made from an original: the tag is the original's");

            // ----- the drive is away -----
            var drives = catalog.ReadDrives;
            catalog.ReadDrives = _ => Task.CompletedTask;
            await catalog.CheckDrivesForChecks();
            await Again();
            Check(search.Unread == 0 && search.Missing == 0 && Shown("바이올린 2.jpg") == 1 && search.Faces().All(f => f.Picture.Path == null) && search.Faces().All(f => File.Exists(f.Picture.File)),
                $"with the drive away the faces are still there, from what is on C: ({search.FaceCount} faces)");
            var away = search.Faces().First(f => f.Picture.Name == "요리사.jpg" || f.Picture.Name == "가게.jpg" || f.Picture.Name == "남자.avif");
            await search.Name([away], "빠진 하드 사람");
            Check(catalog.Model.Tags.CountOf("빠진 하드 사람") == 1, "and can be named");
            catalog.ReadDrives = drives;
            await catalog.CheckDrivesForChecks();
            await Until(() => catalog.Listings.Find(media) != null);
            await Task.Delay(500);
            await Again();
            Check(search.Faces().All(f => f.Picture.Path != null), "back again, it is as it was");

            // ----- a tag deleted -----
            catalog.DeleteTag("바이올린 장인");
            await catalog.RecordsLineForChecks;
            await catalog.FacesLineForChecks;
            await Again();
            Check(search.PicturesForChecks.All(p => p.Faces.All(f => f.Name != "바이올린 장인" && !f.IsNot("바이올린 장인"))), "a deleted tag: the person is forgotten");

            // ----- everything deleted -----
            var rows = await OldAppCheck.Dump(room.Library);
            Check(File.Exists(room.Paths.FacesDb) && await search.Forget(), "[얼굴 정보 모두 지우기]");
            Check(FaceStore.FilesOf(room.Paths.FacesDb).All(f => !File.Exists(f)), "the file is gone, with everything beside it");
            OldAppCheck.StillThere(rows, await OldAppCheck.Dump(room.Library), "deleting all face information");
            Check(!search.Any && search.Unread == search.Pictures && search.FaceCount == 0 && catalog.Model.Tags.Has("새 사람"), "the tags stay, and everything can be looked at again");
            // ----- closed while it runs: nothing is left, what was found is kept -----
            search.Start();
            await Until(() => FaceSearch.ChildrenForChecks == 1);
            await Task.Delay(900);
            search.Close();
            Check(await Until(() => FaceSearch.ChildrenForChecks == 0, 5000), "closed while it runs: the copy of the program is gone");
            await Task.Delay(500);
            search = catalog.NewFaceSearch();
            await search.Load();
            await Ready(search);
            Check(search.Any && search.Unread < search.Pictures, $"and what was found until then is there ({search.Pictures - search.Unread} of {search.Pictures})");
            ErrorLog.Flush(500);
            string errors = Path.Combine(room.Data, "errors.txt");
            if (File.Exists(errors)) Say("      errors.txt: " + await Task.Run(() => File.ReadAllText(errors)));
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            search?.Close();
            await NightCheck.Close(room);
        }
    }
}
