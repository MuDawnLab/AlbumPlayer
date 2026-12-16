using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

internal static partial class EditCheck {
    internal static string Hash(string path) {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static Func<string, string> SimulatedBin(string root) => path => {
        if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("File outside the test folder.");
        string to = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "bin")).FullName, Guid.NewGuid().ToString("N") + Path.GetExtension(path));
        File.Move(path, to);
        return to;
    };

    static string tool = "", probe = "";
    static string Q(string path) => Ffmpeg.Quote(path);
    static string? Encode(string path, string options, bool optional = false) {
        var (exit, _, why) = Ffmpeg.Run(tool, "-v error -nostdin " + options + " " + Q(path), 120000);
        if (exit == 0) return path;
        if (optional) return null;
        throw new IOException(why);
    }

    static Task<bool> Until(Func<bool> done, int ms = 10000) => MadeUp.Until(done, ms);

    public static async Task Run(bool screen = false) {
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "edits-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(root, "data"), saves = Path.Combine(root, "saves");
        ErrorLog.Use(data);
        tool = TestMedia.Ffmpeg()!;
        probe = TestMedia.Ffprobe()!;
        Say(root);
        string video = Path.Combine(root, "01.mp4"), photo = Path.Combine(root, "02.jpg");
        await Task.Run(() => {
            Directory.CreateDirectory(root);
            var folder = Environment.GetEnvironmentVariable("ALBUM_SELECTION_EXAMPLES");
            File.Copy(folder == null ? TestMedia.Videos()[0] : Directory.GetFiles(folder, "*.mp4").First(), video);
            File.Copy(folder == null ? TestMedia.Photo("p-12mp-a.jpg", 4000, 3000, 3) : Directory.GetFiles(folder, "*.jpg").First(), photo);
        });
        var sources = new[] { video, photo };
        var hashes = await Task.Run(() => sources.Select(Hash).ToArray());
        Say(string.Join(" ", hashes));
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight)
            .With(AppSettings.ViewerTheme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean)
            .With(AppSettings.MakeWhen, AppSettings.MakeAfterPlay).With(AppSettings.NewFilePlace, AppSettings.NewFileTogether));
        var opened = await MadeUp.Open(data, before: c => MadeCheck.OnlyOwnDrive(c, data));
        var catalog = opened.Catalog;
        catalog.BinForChecks = SimulatedBin(root);
        AppState.UseForChecks(opened.Paths);
        ViewerSetup.NewFilesFolderForChecks = saves;
        ViewerWindow.TreatAsActive = ViewerWindow.StartMutedForChecks = true;
        try {
            await Task.Run(() => {
                ViewerSetup.PutFonts(opened.Paths);
                MpvLibrary.EnsureLoaded();
                catalog.UseToolsForChecks(tool, probe);
            });
            Check(AppSettings.CutHowOf(AppState.Settings.Get(AppSettings.CutWay)) == CutHow.Quick &&
                !AppState.Settings.Get(AppSettings.NewSoundEven) && !AppState.Settings.Get(AppSettings.NewSoundQuiet) &&
                !AppState.Settings.Get(AppSettings.NewSubtitlesBurn), "quick by default, audio filters and subtitle drawing off");
            if (screen) await Screen(catalog, video, photo);
            else {
                string[] results = await Task.Run(() => Files(catalog, root, photo));
                await Replay(catalog, results);
            }
            Check(await Task.Run(() => sources.Select(Hash).SequenceEqual(hashes)), "video and photo SHA-256 unchanged");
        } finally {
            foreach (var window in ViewerWindows.Open_.ToArray()) window.Close();
            ViewerWindow.TreatAsActive = ViewerWindow.StartMutedForChecks = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            ViewerSetup.NewFilesFolderForChecks = null;
        }
    }

    static async Task<string[]> Files(Catalog catalog, string root, string photo) {
        const string pattern = "-f lavfi -i testsrc2=size=640x360:rate=30:duration=6 -f lavfi -i sine=frequency=440:sample_rate=48000:duration=6 -g 60 -c:a aac ";
        string source = Encode(Path.Combine(root, "source.mp4"), pattern + "-c:v libopenh264 -b:v 2M")!;
        var hevc = Encode(Path.Combine(root, "hevc.mp4"), pattern + "-vf format=nv12 -c:v hevc_mf -hw_encoding 1 -bf 0 -b:v 2M", optional: true);
        string turn = Encode(Path.Combine(root, "turn.mp4"), "-display_rotation 90 -i " + Q(source) + " -c copy -an")!;
        string bare = Encode(Path.Combine(root, "bars.mp4"), "-f lavfi -i color=black:s=640x360:d=1 -f lavfi -i color=white:s=480x240:d=2 -filter_complex [1:v]pad=640:360:80:60:black[pad];[0:v][pad]concat=n=2:v=1:a=0[v] -map [v] -c:v mpeg4")!;
        var marks = await catalog.FindGaps(bare, false, 3000);
        Check(marks != null && marks.Any(m => m.Kind == VideoMarkKind.Black && m.End > m.Start) &&
              marks.Any(m => m.Kind == VideoMarkKind.Scene && m.End == m.Start) && marks.Any(m => m.Kind == VideoMarkKind.Quiet && m.Start == 0 && m.End == 3000),
            "no audio track, black stretch, scene point: " + string.Join(", ", marks ?? []));
        string original = Hash(source);
        var part = new Part(1300, 4700);
        var watch = new Stopwatch();
        async Task<string> Made(string label, Func<Task<CutOutcome>> work, double? from = null) {
            watch.Restart();
            var got = await work();
            watch.Stop();
            if (got.File == null) throw new IOException(label + " " + got.Trouble + " " + got.Problem);
            var (_, bytes, _) = Ffmpeg.Run(probe, "-v error -show_entries stream=codec_name,width,height,duration:format=duration -of csv=p=0 " + Q(got.File), 30000);
            var read = Ffmpeg.Run(tool, "-xerror -v error -nostdin -i " + Q(got.File) + " -map 0:v:0 -map 0:a? -f null -", 30000);
            Check(read.ExitCode == 0 && !got.BurnLeft && (from == null || got.StartMs == from),
                $"{label}, {watch.ElapsedMilliseconds} ms, start {got.StartMs} ms, fallback {got.FellBack}, {Encoding.UTF8.GetString(bytes).Trim().Replace("\n", " ")} {read.Errors} {got.File}");
            return got.File;
        }
        foreach (string path in new[] {source, hevc}.OfType<string>()) {
            string hash = Hash(path);
            foreach (var how in new[] { CutHow.Quick, CutHow.Copy, CutHow.Exact })
                await Made(Path.GetFileName(path) + " " + how, () => catalog.CutPart(path, part, how), how == CutHow.Copy ? 0 : part.StartMs);
            Check(Hash(path) == hash, "three cut methods keep the same input " + hash);
        }
        if (hevc == null) Say("No HEVC encoder available");
        await Made("rotation", () => catalog.CutPart(turn, part, CutHow.Quick), part.StartMs);
        var other = await catalog.CutPart(bare, new Part(1200, 2500), CutHow.Quick);
        Check(other.FellBack && other.StartMs == 1200 && other.File != null, "non-matching codec uses exact at selected start");
        var join = new VideoEdit { Kept = [new Part(3200, 4700), new Part(300, 1400)] };
        await Made("joined", () => catalog.EditVideo(source, join, CutHow.Quick), 3200);
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => AppState.Change(AppSettings.NewSoundEven, "1"));
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => AppState.Change(AppSettings.NewSoundQuiet, "1"));
        const string words = "1\n00:00:00,500 --> 00:00:01,200\n첫 장면\n\n2\n00:00:03,500 --> 00:00:04,500\n두 번째 장면\n";
        string srt = Path.Combine(root, "my-subtitles.srt");
        File.WriteAllText(srt, words, new UTF8Encoding(false));
        string withSubs = Encode(Path.Combine(root, "inside.mkv"), "-i " + Q(source) + " -i " + Q(srt) + " -map 0:v -map 0:a -map 1:s -c copy")!;
        string external = await Made("outside + audio", () => catalog.EditVideo(source, join with { Burn = new SubtitleBurn { Text = words } }, CutHow.Quick), 3200);
        string embedded = await Made("inside + audio", () => catalog.EditVideo(withSubs, join with { Burn = new SubtitleBurn { Stream = 0 } }, CutHow.Quick), 3200);
        await Made("external path", () => catalog.CutPart(source, part, CutHow.Exact, burn: new SubtitleBurn { File = srt }));
        Check(File.Exists(srt) && File.ReadAllText(srt) == words && !Directory.EnumerateFiles(Path.Combine(root, "data", "burn")).Any(), "only the app's temporary subtitle copies are removed");
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => AppState.Change(AppSettings.NewSoundEven, "0"));
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => AppState.Change(AppSettings.NewSoundQuiet, "0"));
        Check(Hash(source) == original, "saving new files keeps source SHA-256 " + original);
        var box = new DrawnArea(new RectD(.125, .125, .75, .75), 0);
        var copy = await catalog.CutPhotoToNewFile(photo, box);
        Check(copy.File != null && copy.Crop != null && Hash(copy.File) != Hash(photo), "new photo " + copy.File + " " + copy.Why);
        string fake = Path.Combine(root, "in-place.jpg");
        File.Copy(photo, fake);
        var seenPhoto = FileIdentity.Of(fake)!.Value.Facts;
        File.Move(fake, fake + ".old");
        File.Copy(photo, fake);
        File.SetLastWriteTimeUtc(fake, DateTime.FromFileTimeUtc(seenPhoto.ModifiedFt));
        var rejected = await catalog.CutOriginal(fake, box, seenPhoto);
        Check(!rejected.Done && Hash(fake) == Hash(photo), "replacement photo with identical size and timestamp is left alone");
        var cut = await catalog.CutOriginal(fake, box, FileIdentity.Of(fake)!.Value.Facts);
        Check(cut.Done && Hash(fake) == Hash(copy.File!), "photo in place matches the verified copy " + cut.Why);
        var undo = await catalog.UndoCut(fake);
        Check(undo.Done && Hash(fake) == Hash(photo), "photo undo matches original bytes " + undo.Words);
        var frame = Ffmpeg.Run(tool, "-v error -ss 4.5 -i " + Q(source) + " -frames:v 1 -pix_fmt bgra -f rawvideo pipe:1");
        var saved = await catalog.SaveCover(new CoverDraft { Path = source, Frame = new RawFrame(640, 360, 2560, frame.Output, 4500),
            SceneMs = 4500, ClipFromMs = 4000, ClipSeconds = .5, DurationMs = 6000, Crop = new CropFraction(.25, .25, .5, .5) });
        if (saved.Cover is not { } cover) throw new IOException(saved.Problem);
        await Until(() => !catalog.Guard.Holds(source) && !catalog.Jobs.Snapshot().Any(j => j.IsOpen), 30000);
        CoverRecord? Now() => catalog.Model.Cover(cover.Id);
        var edit = new VideoEdit { Crop = box.Crop, Seen = FileIdentity.Of(source)!.Value.Facts };
        var identical = await catalog.ReplaceOriginal(source, source, new OriginalChange(Box: edit.Crop));
        string empty = Path.Combine(root, "empty.mp4");
        File.WriteAllBytes(empty, []);
        var noData = await catalog.ReplaceOriginal(source, empty, new OriginalChange(Box: edit.Crop));
        Check(!identical.Done && !noData.Done && Hash(source) == original, "same path and empty replacement rejected");
        var clip = await Made("crop copy", () => catalog.EditVideo(source, edit, CutHow.Quick));
        var crop = await catalog.CropOriginal(source, edit, _ => {}, _ => {});
        Check(crop.Replaced && Hash(source) != original && Ffmpeg.Probe(probe, source, default)?.Upright == (480, 270) &&
              catalog.Model.Item(cover.ItemId)?.Width == 480 && await Until(() => Now()?.Crop != cover.Crop), "crop updates the thumbnail source and framing " + crop.Why + " " + Now()?.Crop);
        var uncrop = await catalog.UndoSwap(source);
        Check(uncrop.Done && Hash(source) == original && Now() is { } restored && Math.Abs(restored.Crop.X - cover.Crop.X) < 1e-9 &&
            Math.Abs(restored.Crop.Width - cover.Crop.Width) < 1e-9, "video uncrop restores original bytes and framing " + uncrop.Words);
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => AppState.Change(AppSettings.DiscardOriginal, AppSettings.OriginalToBin));
        var discard = await catalog.DiscardPart(source, new Part(1000, 3000), CutHow.Exact);
        Check(discard.Replaced && Hash(source) != original && await Until(() => Now() is { SceneMs: 2500, ClipFromMs: 2000 }),
            "scene and moving start follow removed part " + discard.Why + " " + Now()?.SceneMs + "/" + Now()?.ClipFromMs);
        var back = await catalog.UndoSwap(source);
        Check(back.Done && Hash(source) == original && Now() is { SceneMs: 4500, ClipFromMs: 4000 }, "undo restores scene, moving start and bytes " + back.Words);
        var failed = await catalog.DiscardPart(source, new Part(0, 6000), CutHow.Exact);
        Check(!failed.Replaced && Hash(source) == original && Now()?.ItemId == cover.ItemId, "failure keeps source and thumbnail");
        var missing = await catalog.CropOriginal(source, edit with { Burn = new SubtitleBurn() }, _ => {}, _ => {});
        Check(!missing.Replaced && missing.Made is { BurnLeft: true, File: not null } && Hash(source) == original && Now()?.ItemId == cover.ItemId,
            "missing subtitles keep the original and thumbnail, the result is saved separately");
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => AppState.Change(AppSettings.MakeWhen, AppSettings.MakeOnPress));
        var stale = catalog.CropOriginal(source, edit, _ => {}, _ => {});
        File.Move(source, source + ".old");
        File.Copy(source + ".old", source);
        File.SetLastWriteTimeUtc(source, DateTime.FromFileTimeUtc(edit.Seen!.Value.ModifiedFt));
        catalog.Line.StartAll();
        var notReplaced = await stale;
        Check(!notReplaced.Replaced && notReplaced.Made.Trouble == CutTrouble.Failed && Hash(source) == original && Now()?.ItemId == cover.ItemId,
              "queued crop rejects a different file of the same size and time");
        File.Move(source, source + ".other");
        File.Move(source + ".old", source);
        var waiting = catalog.CropOriginal(source, edit, _ => {}, _ => {});
        catalog.Jobs.CancelAll();
        Check((await waiting).Made.Trouble == CutTrouble.Stopped && Hash(source) == original && Now()?.ItemId == cover.ItemId, "cancel keeps original and thumbnail");
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => AppState.Change(AppSettings.MakeWhen, AppSettings.MakeAfterPlay));
        return [clip, external, embedded, bare];
    }

    static async Task Replay(Catalog catalog, string[] results) {
        var viewer = ViewerWindows.Open(catalog, results.Select(p => new ViewerItem(p, Path.GetFileName(p), MediaKind.Video)).ToArray(), 0, null)!;
        Place(viewer, 960, 620);
        for (int i = 0; i < results.Length; i++) {
            if (i > 0) viewer.Engine!.Show(i);
            Check(await Until(() => viewer.Status is { Showing: true, Motion: true } && viewer.Status.Index == i),
                "reopened " + Path.GetFileName(results[i]));
            viewer.Engine!.SetPaused(true);
            viewer.Engine.Seek(i == 3 ? 1600 : 800);
            await Task.Delay(500);
            if (i == 3) {
                viewer.Run("areaEdit");
                if (!await Until(() => !viewer.Engine.PlaceOf(OsdHit.TrimBlack).IsEmpty)) throw new IOException("no area row");
                var p = viewer.Engine.PlaceOf(OsdHit.TrimBlack).Middle;
                foreach (var kind in new[] { HostMouse.Move, HostMouse.LeftDown, HostMouse.LeftUp }) viewer.Engine.Mouse(new HostMouseEvent(kind, (int)p.X, (int)p.Y));
                Check(await Until(() => viewer.Status.Area is { Fraction.Width: .75 }), "black bars trimmed from the actual frame");
            }
            await ViewerChecks.Save(viewer, "edits-result-" + i);
        }
    }
}
