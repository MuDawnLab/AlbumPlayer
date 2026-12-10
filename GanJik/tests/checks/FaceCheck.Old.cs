using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class FaceCheck {
    /// <summary>
    /// Thumbnails that came over from LoveMyShelf: what its faces.txt says of their faces goes on to the same faces found here,
    /// when the person looks for faces, and only then. The records are made by the old app's own code, the faces in them by its
    /// own code too (tests\oldapp), in a folder of the check's own.
    /// </summary>
    public static async Task Old() {
        Say("== the names of faces LoveMyShelf knows ==");
        if (TestMedia.RealFolder() == null) { Say("      (no sample media folder: skipped)"); return; }
        if (!File.Exists(Maker)) { Fail("no OldMaker.exe: run tests\\oldapp\\build.ps1 first"); return; }
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        MadeCheck.OnlyOwnDrive(catalog, room.Data);
        FaceSearch.ModelFolder = Models;
        AppState.Change(AppSettings.PremakeTiles, "0");
        string old = Path.Combine(room.Data, "LoveMyShelf"), media = Path.Combine(room.Data, "파일"), second = Path.Combine(media, "둘째"), trip = Path.Combine(media, "여행"), extra = Path.Combine(room.Data, "사진들");
        FaceSearch? search = null;
        try {
            Directory.CreateDirectory(media);
            await Task.Run(() => {
                OldAppCheck.Media(media, room.Ffmpeg);
                Directory.CreateDirectory(extra);
                Media(extra, room.Ffmpeg);
                // Faces where the old records have made-up pictures: the same names, real people.
                void Put(string from, string to) { using var p = SKBitmap.Decode(Path.Combine(extra, from)); using var big = p.Resize(new SKImageInfo(1600, 1200, SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear)); Pictures.SaveJpeg(big, to, 93); }
                Put("바이올린 1.jpg", Path.Combine(trip, "photo.jpg"));
                Put("남자.jpg", Path.Combine(second, "renamed.jpg"));
                Put("둘이 함께.jpg", Path.Combine(second, "moved.jpg"));
                Put("정장.jpg", Path.Combine(second, "oldstyle.jpg"));
                Put("바이올린 2.jpg", Path.Combine(second, "gone.jpg"));
            });
            if (!await Task.Run(() => OldAppCheck.RunMaker("make", old, media))) return;
            var expect = OldAppCheck.ExpectationsForFaces(old);
            // The old app looks at its own small picture of each cover; here a cover's own file stands for it (the frame at full size).
            var pictures = expect.Where(e => e.File.Length > 0 && File.Exists(e.File)).GroupBy(e => e.Folder).Select(g => g.First()).ToList();
            var found = await Task.Run(() => OldFaces(pictures.Select(p => p.File).ToList()));
            var lines = new List<string>();
            var said = new Dictionary<string, List<string>>();
            string Line(string folder, FoundFace f, string name, string not) => string.Join("\t", folder, string.Join(" ", new[] { f.X, f.Y, f.W, f.H, f.Score }.Select(v => v.ToString("R", Inv))), name, not, Convert.ToBase64String(MemoryMarshal.AsBytes<float>(f.Vector)));
            for (int i = 0; i < pictures.Count; i++)
                foreach (var (f, n) in found![i]!.Select((f, n) => (f, n))) {
                    string name = pictures[i].Key switch { "renamed" => "흑백 남자", "oldstyle" => "", "moved" => n == 0 ? "첫 사람" : "둘째 사람", _ => "장인" };
                    string not = pictures[i].Key == "moved" ? "누군가" : pictures[i].Key == "oldstyle" ? "*" : "";
                    lines.Add(Line(pictures[i].Folder, f, name, not));
                    Say($"      the old app finds in {pictures[i].Key}: {f.W:F2} wide, \"{name}\" not \"{not}\"");
                }
            // One whose numbers are of another face altogether (the cover's face was never this one): it must not be forced on anybody.
            var strange = Enumerable.Range(0, 128).Select(i => (float)Math.Sin(i * 1.7)).ToArray();
            float length = (float)Math.Sqrt(strange.Sum(v => v * v));
            string tall = pictures.First(p => p.Key == "tall").Folder;
            lines.Add(Line(tall, new FoundFace(0.3f, 0.3f, 0.2f, 0.2f, 0.9f, strange.Select(v => v / length).ToArray()), "아무도 아님", ""));
            string input = Path.Combine(room.Data, "names.txt");
            await File.WriteAllLinesAsync(input, lines, new UTF8Encoding(false));
            if (!await Task.Run(() => OldAppCheck.RunMaker("names", old, input))) return;
            // Of one cover the record says another picture by now (it was made again there after it came over): nothing is taken.
            string goneFolder = pictures.First(p => p.Key == "gone").Folder;
            await Task.Run(() => { string f = Path.Combine(goneFolder, "faces.txt"); File.WriteAllText(f, File.ReadAllText(f).Replace("faces1\tgrid-", "faces1\tother-")); });
            catalog.FindOldApp = () => [old];
            await catalog.AfterFirstScreen();
            await Task.Run(() => catalog.UseToolsForChecks(room.Ffmpeg, room.Ffprobe));
            var report = await catalog.BringOldApp();
            Say($"      {report?.Covers} thumbnails and {report?.Tags} tags came over");
            await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
            var before = await Task.Run(() => OldAppCheck.Fingerprint(old));
            var rowsBefore = await OldAppCheck.Dump(room.Library);
            Check(!File.Exists(room.Paths.FacesDb), "bringing over takes nothing of the faces by itself");

            search = catalog.NewFaceSearch();
            await search.Load();
            await Ready(search);
            search.Start();
            await Ready(search);
            foreach (var p in search.PicturesForChecks.Where(p => p.Faces.Count > 0)) Say($"      {Where(p)} {p.CoverId}: " + string.Join(", ", p.Faces.Select(f => $"\"{f.Name}\"" + (f.Not.Count > 0 ? " not " + string.Join("/", f.Not) : ""))));
            var rows = (await room.Library.LoadOldApp()).Covers;
            List<FaceInfo> Of(string key) => rows.FirstOrDefault(r => r.Folder == pictures.First(p => p.Key == key).Folder) is { CoverId: not 0 } row ? search!.PicturesForChecks.First(p => p.CoverId == row.CoverId).Faces : [];
            Check(Of("renamed") is [{ Name: "흑백 남자" }], "a name there is the name here");
            Check(Of("moved") is { Count: 2 } two && two.Any(f => f.Name == "첫 사람" && f.IsNot("누군가")) && two.Any(f => f.Name == "둘째 사람" && f.IsNot("누군가")), "two faces in one picture: each its own name, and who they are not");
            Check(Of("gone").Count > 0 && Of("gone").All(f => f.Name == "" && f.Not.Count == 0), "a record of another picture of the cover is not taken");
            Check(search.PicturesForChecks.All(p => p.Faces.All(f => f.Name != "아무도 아님")), "numbers that are not alike are not forced on anybody");
            OldAppCheck.Same(before, await Task.Run(() => OldAppCheck.Fingerprint(old)), "the old app's records");
            OldAppCheck.StillThere(rowsBefore, await OldAppCheck.Dump(room.Library), "looking for faces");
            Check((await OldAppCheck.Dump(room.Library))["item_tag"].Count == rowsBefore["item_tag"].Count, "no tag came of it");
            // Said otherwise here, it stays so: it is taken over once.
            var man = Of("renamed")[0];
            await search.Name([man], "다른 이름");
            search.Close();
            search = catalog.NewFaceSearch();
            await search.Load();
            await Ready(search);
            Check(Of("renamed") is [{ Name: "다른 이름" }] && search.Unread == 0, "what is said here stays");
            // Without the old app's records nothing is looked for there.
            await search.Forget();
            catalog.FindOldApp = () => [];
            await Task.Run(catalog.StartOldApp);
            search.Start();
            await Ready(search);
            Check(search.PicturesForChecks.All(p => p.Faces.All(f => f.Name == "")), "where the old app's records are not looked for, nothing is taken");
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            search?.Close();
            await NightCheck.Close(room);
        }
    }
}
