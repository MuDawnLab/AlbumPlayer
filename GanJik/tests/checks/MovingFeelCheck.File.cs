using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using AlbumPlayer.App;
using AlbumPlayer.App.Grid;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

// The preview and the real file (table E), making it (F), the options (G).
public static partial class MovingFeelCheck {
    static string Said(AppWindow w) => Clean(string.Join(" / ", w.Notices.GetVisualDescendantsOf<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)));

    public static async Task RealFile() {
        Say("== the preview and the real file ==");
        await Open(AppSettings.LanguageKorean, s => s.With(AppSettings.ViewerTheme, AppSettings.ThemeLight));
        var w = await Window("wide.mp4", 3000);
        var hand = new Hand(w);
        var m = w.ModelForChecks;
        Point P(double x) => new(x, StripModel.TopRail + w.StripForChecks.PictureHeight / 2);

        bool Live() => w.LiveVideoForChecks && !w.GuideShownForChecks && w.StateForChecks.Preparing < 0;
        bool Result() => !w.LiveVideoForChecks && w.StateForChecks is { Own: true, DraftOn: false, Preparing: < 0 };
        // The viewer plays the chosen part directly. Only its scene strip needs thumbnails.
        Check(await Until(Live, 8000) && w.ButtonsForChecks.See.IsEnabled && w.CompactForChecks == MovingPane.QueueHintNow(), "E4 the live video and its queue guidance: " + w.CompactForChecks);
        Check(await Until(() => w.KeptForChecks.Strip > 0, 8000), $"E2 the strip's scenes are read too ({w.KeptForChecks.Strip})");
        await Settle(w, 100);
        double before = m.End;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await hand.Pull(w.StripForChecks, P(m.X(m.End)), P(m.X(m.End - 600)));
        Check(await Until(() => Live() && m.End < before && w.StateForChecks.At >= m.Start && w.StateForChecks.At <= m.End, 5000), $"E1 a shorter part plays directly: {Ends(m)}");
        double shorter = m.End;
        await hand.Pull(w.StripForChecks, P(m.X(m.End)), P(m.X(m.End + 1200)));
        Check(await Until(() => Live() && m.End > shorter && w.StateForChecks.At >= m.Start && w.StateForChecks.At <= m.End, 5000), $"E1 a longer part plays directly: {Ends(m)}");
        w.SetPartForChecks(2000, 4000);
        var request = w.RequestForChecks;
        int expected = request.Options.Pictures(request.Part.LengthMs / 1000);
        Check(w.SummaryForChecks.StartsWith($"2.0초 · {expected}장 · 약 "), $"D26 {w.SummaryForChecks} ({Ends(m)})");

        // E5: see the result
        Check(await Until(Live, 8000), "E5 the video stays live until the result is requested");
        await Press(hand, w.ButtonsForChecks.See);
        Check(w.StateForChecks.Preparing >= 0, "E5 [see the result]: it is being made");
        var told = new HashSet<string>();
        for (int i = 0; i < 1600 && w.StateForChecks.Preparing >= 0; i++) { told.Add(w.GuideForChecks.Split('|')[2]); await Task.Delay(25); }
        Check(told.Any(t => t.StartsWith("실제 파일 만드는 중 ·") && t.EndsWith('%')), "E4 how far it is: " + string.Join(" , ", told.Take(6)));
        Check(await Until(Result, 5000), "E5 the made file itself plays");
        string file = w.PreparedFileForChecks ?? "";
        long bytes = await Task.Run(() => new FileInfo(file).Length);
        using (var codec = await Task.Run(() => SKCodec.Create(file))) {
            string size = bytes < 1048576 ? Math.Max(1, Math.Round(bytes / 1024.0)).ToString("N0") + "KB" : (bytes / 1048576.0).ToString(bytes >= 10485760 ? "0" : "0.0") + "MB";
            Check(w.SummaryForChecks == $"2.0초 · {codec.FrameCount}장 · {codec.Info.Width}×{codec.Info.Height} · {size}", "D26 E5 the file's own numbers: " + w.SummaryForChecks);
            Check(w.StageForChecks.Frames!.Count == codec.FrameCount, "E5 every picture of it");
        }
        Check(w.GuideForChecks.StartsWith("✓  이게 실제 파일 모습이에요|방금 만들어진 파일을") && w.GuideForChecks.Contains("이미 만들어 둔 파일이라 바로 끝나요"), "E4 " + w.GuideForChecks.Replace("\n", " "));
        await Snap(w, "moving-file-real");
        await hand.Key(0x20);
        Check(w.StateForChecks.Held, "C7 Space pauses it too");
        await hand.Key(0x20);
        await Press(hand, w.LoopForChecks[1]);
        Check(await Until(() => Live() && !w.StateForChecks.Own && w.OptionsForChecks.Play == MovingPlay.ThereAndBack, 5000), "E4 a choice changed: back to the video");
        await Press(hand, w.LoopForChecks[0]);
        await Press(hand, w.ButtonsForChecks.See);
        Check(Result() && w.PreparedFileForChecks == file, "E8 changed back: the file that is there shows again, nothing is made");

        // the text: where the file has it already only a dashed box shows, and dragging it goes back to the preview
        if (!w.StyleForChecks.IsOpen) await Press(hand, w.StyleForChecks.OpenerForChecks);
        await Settle(w, 230);
        await Press(hand, w.TextForChecks);
        await hand.Type("글자");
        await hand.Key(0x1B);
        Check(await Until(() => Live() && w.OptionsForChecks.Text == "글자", 5000), "D21 editing the text restores the video");
        await Press(hand, w.ButtonsForChecks.See);
        Check(await Until(() => Result() && w.StageForChecks.Text.BoxForChecks.Width > 10, 60000), "D21 made with the text");
        await Settle(w, 150);
        await Snap(w, "moving-file-real-text");
        var mark = w.StageForChecks.Text;
        await hand.Pull(mark, mark.BoxForChecks.Center, new Point(mark.Bounds.Width * 0.5, mark.Bounds.Height * 0.3));
        Check(await Until(() => Live() && !w.StateForChecks.Own, 5000) && Same(w.OptionsForChecks.TextY, 0.3, 0.03), "D21 dragged where the made file shows: " + w.OptionsForChecks.TextY);
        await Press(hand, w.TextForChecks);
        w.TextForChecks.SelectAll();
        await hand.Key(0x2E, true);
        await hand.Key(0x1B);
        await Press(hand, w.ButtonsForChecks.See);
        Check(await Until(Result, 60000) && w.OptionsForChecks.Text.Length == 0, "D21 the next result has no text");
        file = w.PreparedFileForChecks!;

        // E6
        await Press(hand, w.ButtonsForChecks.Ways);
        Check(await Until(() => OptionsWindow.OpenForChecks != null, 4000), "E6 [preview settings] opens the options");
        await Settle(OptionsWindow.OpenForChecks!, 150);
        Check(OptionsWindow.OpenForChecks!.ChapterForChecks == "gif.queue", "E6 the preview settings chapter: " + OptionsWindow.OpenForChecks.ChapterForChecks);

        // E7, E13: by itself
        AppState.Change(AppSettings.MovingReal, AppSettings.MovingAuto);
        OptionsWindow.OpenForChecks!.Close();
        Check(await Until(Result, 4000), "E13 E8 chosen there, the file that is there goes on showing");
        Check(w.GuideForChecks.Contains("실제 파일을 새로 만들어요"), "E4 " + w.GuideForChecks.Split('|')[3].Replace("\n", " "));
        AppState.Change(AppSettings.MovingDelay, 1000);
        watch.Restart();
        await hand.Pull(w.StripForChecks, P(m.X(m.End)), P(m.X(m.End - 400)));
        Check(Live() && w.CompactForChecks == MovingTexts.RealSoon.Now, "E4 the part changed: " + w.CompactForChecks);
        Check(await Until(() => w.StateForChecks.Preparing >= 0, 8000) && watch.ElapsedMilliseconds >= 900, $"E7 auto-making starts after the chosen delay ({watch.ElapsedMilliseconds} ms)");
        double end = m.End;
        await hand.Pull(w.StripForChecks, P(m.X(m.End)), P(m.X(m.End + 200)));
        Check(w.StateForChecks.Preparing < 0 && m.End != end, "E7 changed while it is made: thrown away");
        Check(await Until(() => w.StateForChecks.Preparing >= 0, 8000) && await Until(Result, 60000), "E7 and made again, then it shows");
        string second = w.PreparedFileForChecks!;
        Check(second != file && await Until(() => !File.Exists(file), 3000) && File.Exists(second), "E14 the one before is gone");
        bool closed = false;
        w.Done += () => closed = true;
        watch.Restart();
        await hand.Click(w.ButtonsForChecks.Make);
        Check(closed, "F1 [make] closes the window");
        Check(await Until(() => w.LastMadeForChecks != null, 30000) && w.UsedPreparedForChecks && File.Exists(w.LastMadeForChecks), $"F1 the file that was there is used: {Path.GetFileName(w.LastMadeForChecks)} after {watch.ElapsedMilliseconds} ms");
        Check(await Until(() => !File.Exists(second), 3000), "E14 and nothing is left of it in the work folder");
        AppState.Change(AppSettings.MovingReal, AppSettings.MovingAsk);

        // E10: more than 300 pictures
        w = await Window("long.mp4", 300000, more: s => s with { Part = new Part(300000, 345000) });
        hand = new Hand(w);
        await Press(hand, w.ButtonsForChecks.See);
        Check(await Until(() => w.StateForChecks.Own, 120000) && w.GuideForChecks.Contains("가볍게 줄인 모습"), "E10 a long one: a lighter copy plays, and it is said: " + w.GuideForChecks.Split('|')[1]);
        Check(w.StageForChecks.Frames!.Count <= 300, $"E10 {w.StageForChecks.Frames!.Count} pictures of it");
        // E12
        w.Shell!.WindowState = WindowState.Minimized;
        await Task.Delay(200);
        int at = w.StageForChecks.Index;
        await Task.Delay(700);
        Check(w.StageForChecks.Index == at, "E12 minimized, the preview rests");
        w.Shell!.WindowState = WindowState.Normal;
        Check(await Until(() => w.StageForChecks.Index != at, 4000), "E12 and goes on");
        await Close(w);

        // E4, E9 in a narrow window: one line
        w = await Window("wide.mp4", 3000, 640, 663);
        hand = new Hand(w);
        Check(await Until(Live, 8000) && w.CompactForChecks == MovingPane.QueueHintNow() && w.ButtonsForChecks.See.IsEffectivelyVisible, "E4 a narrow window: " + w.CompactForChecks);
        await Press(hand, w.ButtonsForChecks.See);
        told.Clear();
        for (int i = 0; i < 1600 && w.StateForChecks.Preparing >= 0; i++) { told.Add(w.CompactForChecks); await Task.Delay(25); }
        Check(told.Any(t => t.Contains('%')), "E4 and how far it is: " + string.Join(" , ", told.Take(5)));
        Check(await Until(() => w.CompactForChecks.Contains("실제 파일 모습"), 5000), "E4 and then " + w.CompactForChecks);
        await Close(w);

        // F3: cancel while it is being made to look at
        w = await Window("big.mp4", 3000);
        hand = new Hand(w);
        await Press(hand, w.ButtonsForChecks.See);
        await Until(() => w.StateForChecks.Preparing > 0.05, 20000);
        closed = false;
        w.Done += () => closed = true;
        await hand.Click(w.ButtonsForChecks.Cancel);
        Check(closed, "F3 [cancel] closes");
        Check(await Until(() => !Directory.GetFiles(Path.Combine(data, "work"), "moving-*").Any(), 5000), "F3 E14 what was being made is stopped and gone");

        // the window's language
        w = await Window("wide.mp4", 3000);
        AppState.Change(AppSettings.Language, AppSettings.LanguageEnglish);
        await Settle(w, 150);
        Check(await Until(Live, 8000) && Clean(w.ButtonsForChecks.Make.Content) == "Make" && w.CompactForChecks == MovingTexts.QueueWhenClosed.Now && Said(w.SpeedForChecks.Reset) == "Reset(Z)", "the words follow the language at once: " + w.CompactForChecks);
        AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);
        await Settle(w, 100);
        Check(Clean(w.ButtonsForChecks.Make.Content) == "만들기", "and back");
        await Close(w);

        // G8, G9, G12, E13: the options reach the window
        AppState.Change(AppSettings.MovingAround, 0.5);
        AppState.Change(AppSettings.MovingStripSeconds, 5);
        AppState.Change(AppSettings.MovingPreviewStep, 200);
        AppState.Change(AppSettings.MovingStripHeight, 100);
        w = await Window("wide.mp4", 3000);
        Check(Same(w.ModelForChecks.Start, 2500) && Same(w.ModelForChecks.End, 3500) && Same(w.ModelForChecks.Span, 5000), "G8 G9 half a second on each side, five seconds of strip: " + Ends(w.ModelForChecks));
        Check(await Until(Live, 8000) && Same(w.StripForChecks.PictureHeight, 100), "G12 G13 live video, strip pictures 100 tall");
        AppState.Change(AppSettings.MovingPreviewStep, 100);
        Check(await Until(() => Live() && AppState.Settings.Get(AppSettings.MovingPreviewStep) == 100 && !w.StateForChecks.DraftOn, 5000), "E13 changing the draft interval does not replace the live video");
        AppState.Change(AppSettings.MovingQuality, 60);
        AppState.Change(AppSettings.MovingFormat, "gif");
        Check(w.OptionsForChecks is { Quality: 60, Format: "gif" }, "E13 a first value changed there is taken over");
        await Close(w);
        await End();
    }

    static Tile? TileOf(FolderWindow w, string name) => w.Tiles.Tiles.FirstOrDefault(t => t.Name == name);

    public static async Task Making() {
        Say("== making it, and making one smaller ==");
        await Open(AppSettings.LanguageKorean);
        // F2: said in the folder window
        var folder = FolderWindows.Open(AlbumPlayer.Core.Place.Folder(media))!;
        Place(folder, 1000, 660);
        Check(await Until(() => TileOf(folder, "wide.mp4") != null, 15000), "the folder is there");
        var tile = TileOf(folder, "wide.mp4")!;
        Check(folder.CoverEntriesForChecks(tile).Concat(folder.CoverEntriesForChecks(tile).SelectMany(e => e.Under ?? [])).Any(e => Clean(e.Label) == "움짤 만들기"), "the tile's menu opens it");
        var w = MovingHere.Open(folder, catalog, new MovingStart { Path = Video("wide.mp4"), PositionMs = 3000 });
        await Until(() => w.ReadyForChecks, 20000);
        await Settle(w, 150);
        var area = w.Shell!.Screens.ScreenFromWindow(w.Shell!)!;
        double roomW = area.WorkingArea.Width / area.Scaling, roomH = area.WorkingArea.Height / area.Scaling;
        var full = w.Shell!.FrameSize ?? w.Shell!.ClientSize;
        double cx = w.Shell!.Position.X + full.Width * area.Scaling / 2, cy = w.Shell!.Position.Y + full.Height * area.Scaling / 2;
        var fs = folder.FrameSize ?? folder.ClientSize;
        Say($"      A1 opened {N(w.Shell!.ClientSize.Width)} x {N(w.Shell!.ClientSize.Height)} (960 x 820 where there is room: the screen has {N(roomW)} x {N(roomH)}), least {N(w.MinWidth)} x {N(w.MinHeight)}, middle {N(cx)},{N(cy)}, the owner's {N(folder.Position.X + fs.Width * area.Scaling / 2)},{N(folder.Position.Y + fs.Height * area.Scaling / 2)}");
        Check(w.Shell!.ClientSize.Width <= roomW + 1 && w.Shell!.ClientSize.Height <= roomH + 1, "A1 inside the screen");
        Place(w, 1280, 672);
        await Settle(w, 100);
        Check(w.Shell is ViewerWindow { Engine: null }, "A1 a large view that is there only for it, without a player");
        var hand = new Hand(w);
        bool closed = false;
        w.Done += () => closed = true;
        await hand.Click(w.ButtonsForChecks.Make);
        Check(closed, "F1 [make] closes it");
        var seen = new HashSet<string>();
        var jobs = new HashSet<string>();
        for (int i = 0; i < 2000 && w.LastMadeForChecks == null; i++) { seen.Add(Said(folder)); jobs.Add(string.Join(",", catalog.Jobs.Snapshot().Where(j => j.IsOpen).Select(j => $"{j.Title} {j.Progress:0.0}"))); await Task.Delay(25); }
        Check(seen.Any(s => s.Contains("움짤을 만들고 있어요") && s.Contains("wide.mp4")), "F2 it says that it is being made: " + string.Join(" | ", seen.Take(3)));
        Check(jobs.Count > 2, "F2 and how far it is (the bottom row): " + string.Join(" | ", jobs.Take(8)));
        await Task.Delay(200);
        Check(Said(folder).Contains("움짤을 만들었어요") && Said(folder).Contains(Path.GetFileName(w.LastMadeForChecks!)) && Said(folder).Contains("폴더에서 보기"), "F2 made: " + Said(folder));
        var show = folder.Notices.GetVisualDescendantsOf<Button>().FirstOrDefault(b => Clean(b.Content) == "폴더에서 보기");
        if (show == null) Fail("F2 no [show in its folder]");
        else { await new Hand(folder).Click(show); Check(await Until(() => FolderWindows.Open_.Any(f => TileOf(f, Path.GetFileName(w.LastMadeForChecks!)) != null), 8000), "F2 [show in its folder] opens it"); }

        // F5: a tile's menu
        bool HasShrink(string name) => folder.CoverEntriesForChecks(TileOf(folder, name)!).Concat(folder.CoverEntriesForChecks(TileOf(folder, name)!).SelectMany(e => e.Under ?? [])).Any(e => Clean(e.Label) == "움짤 용량 줄이기…");
        Check(HasShrink("big.gif") && HasShrink("big.webp"), "F5 a GIF's and a WebP's menu has [make it smaller]");
        Check(!HasShrink("wide.mp4"), "F5 a video's has not");
        string copies = Path.Combine(data, "shrink");
        foreach (string name in new[] { "big.gif", "big.webp", "clear.gif" }) await Task.Run(() => { Directory.CreateDirectory(copies); File.Copy(Video(name), Path.Combine(copies, name)); });
        foreach (var (name, mb) in new[] { ("big.gif", 0.0), ("big.webp", 0.2), ("clear.gif", 0.1) }) {
            string path = Path.Combine(copies, name);
            byte[] before = await Task.Run(() => File.ReadAllBytes(path));
            var s = ShrinkWindow.Open(folder, catalog, path);
            Place(s, 500, 340);
            await Until(() => s.Asked, 5000);
            await Settle(s, 100);
            hand = new Hand(s);
            var (target, quality, go) = s.PartsForChecks;
            Check(s.WordsForChecks.Contains(name) && s.WordsForChecks.Contains("지금 ") && quality!.Value == 75, $"F5 {name}: " + s.WordsForChecks + $" / {target!.Value} MB, {quality!.Value}");
            if (mb > 0) await TypeInto(hand, target!.Box, mb.ToString(System.Globalization.CultureInfo.InvariantCulture), enter: false);
            else { double was = target!.Value; await Press(hand, target.Less); Check(target.Value < was, $"F5 [−]: {was} → {target.Value}"); }
            await Snap(s, "moving-shrink-ask-" + name.Replace('.', '-'));
            await Press(hand, go!);
            double want = target!.Value;
            Check(await Until(() => s.DoneForChecks, 180000) && s.LastForChecks != null, $"F5 {name} made smaller, under {want} MB");
            await Until(() => s.WordsForChecks.Contains('→'), 3000);
            if (s.LastForChecks is { } result) {
                byte[] small = await Task.Run(() => File.ReadAllBytes(result.File));
                string ext = Path.GetExtension(name);
                Check(Path.GetFileName(result.File) == Path.GetFileNameWithoutExtension(name) + " (작게)" + ext, "F5 beside it: " + Path.GetFileName(result.File));
                Check(small.Length <= want * 1048576 && s.WordsForChecks.Contains("목표 안에 들어왔어요") || result.Over && s.WordsForChecks.Contains("여기서 멈췄어요"), $"F5 {before.Length} → {small.Length} bytes of {want} MB: " + s.WordsForChecks);
                Check((await Task.Run(() => File.ReadAllBytes(path))).AsSpan().SequenceEqual(before), "F5 the file itself is as it was");
                Check(MovingShrink.PlaysOf(small, ext) == MovingShrink.PlaysOf(before, ext), $"F5 it plays as often ({MovingShrink.PlaysOf(before, ext)} → {MovingShrink.PlaysOf(small, ext)})");
                double Length(byte[] file) { using var codec = SKCodec.Create(new MemoryStream(file)); return codec.FrameInfo.Sum(f => f.Duration); }
                Check(Same(Length(before), Length(small), 120), $"F5 as long ({N(Length(before))} → {N(Length(small))} ms)");
                int Clear(byte[] file) { using var codec = SKCodec.Create(new MemoryStream(file)); using var b = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul)); codec.GetPixels(b.Info, b.GetPixels()); int n = 0; for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) if (b.GetPixel(x, y).Alpha < 128) n++; return n * 100 / (b.Width * b.Height); }
                if (name == "clear.gif") Check(Clear(before) > 0 && Math.Abs(Clear(before) - Clear(small)) <= 3, $"F5 what is see-through stays so ({Clear(before)}% → {Clear(small)}%)");
            }
            await Snap(s, "moving-shrink-" + name.Replace('.', '-'));
            s.Close();
        }
        // cancel, and one that does not move
        var big = ShrinkWindow.Open(folder, catalog, Path.Combine(copies, "big.gif"));
        await Until(() => big.Asked, 5000);
        Place(big, 500, 340);
        await Settle(big, 60);
        hand = new Hand(big);
        await TypeInto(hand, big.PartsForChecks.Target!.Box, "0.1");
        await hand.Key(0x0D);
        await Task.Delay(300);
        var stop = big.GetVisualDescendantsOf<Button>().FirstOrDefault(b => Clean(b.Content) == "취소");
        Check(stop != null, "F5 Enter starts it, and it can be stopped");
        if (stop != null) { await Press(hand, stop); Check(await Until(() => big.DoneForChecks, 15000) && big.WordsForChecks.Contains("멈췄어요."), "F5 stopped: " + big.WordsForChecks); }
        big.Close();
        string still = Path.Combine(copies, "still.gif");
        await Task.Run(() => Ffmpeg.Run(ffmpeg, "-v error -y -f lavfi -i testsrc2=size=64x64:rate=1:duration=1 -frames:v 1 " + Ffmpeg.Quote(still)));
        var one = ShrinkWindow.Open(folder, catalog, still);
        await Until(() => one.Asked, 5000);
        Place(one, 500, 340);
        await Settle(one, 60);
        await Press(new Hand(one), one.PartsForChecks.Go!);
        Check(await Until(() => one.DoneForChecks, 15000) && one.WordsForChecks.Contains("움직이는 그림이 아니에요."), "F5 one that does not move: " + one.WordsForChecks);
        one.Close();
        Check(Directory.GetFiles(copies, "* (작게)*").Length == 3, "F5 nothing else was made: " + string.Join(", ", Directory.GetFiles(copies).Select(Path.GetFileName)));
        folder.Close();
        await End();
    }

    public static async Task Viewer() {
        Say("== asked for from the large view ==");
        await Open(AppSettings.LanguageKorean);
        var v = ViewerWindows.Open(catalog, [new ViewerItem(Video("wide.mp4"), "wide.mp4", MediaKind.Video)], 0, null)!;
        Place(v, 1000, 660);
        Check(await Until(() => v.Status is { Showing: true, Motion: true }, 15000), "the large view plays it");
        var engine = v.Engine!;
        // F4: ; with a marked part
        engine.Command("play");
        await Until(() => v.Status.Paused, 5000);
        engine.Seek(1000); await Task.Delay(600); engine.Command("partCycle");
        await Until(() => v.Status.PartStartMs != null, 5000);
        engine.Seek(3000); await Task.Delay(600); engine.Command("partCycle");
        Check(await Until(() => v.Status.PartEndMs != null, 5000), $"a part is marked: {v.Status.PartStartMs} to {v.Status.PartEndMs}");
        engine.Command("saveGif");
        var works = new HashSet<string>();
        for (int i = 0; i < 1600; i++) { works.Add(engine.WorkForChecks); if (works.Any(x => x.Length > 0) && engine.WorkForChecks.Length == 0) break; await Task.Delay(25); }
        Check(works.Any(x => x.StartsWith("움짤 만드는 중 ·")), "F2 F4 the bar says how far it is: " + string.Join(" | ", works.Take(6)));
        string saves = Path.Combine(data, "saves");
        string[] Files() => Directory.Exists(saves) ? Directory.GetFiles(saves) : [];
        Check(await Until(() => Files().Length == 1, 5000), "F4 ; makes it right away: " + string.Join(", ", Files().Select(Path.GetFileName)));
        if (Files().Length > 0) using (var codec = await Task.Run(() => SKCodec.Create(Files()[0])))
            Check(Files()[0].EndsWith(".webp") && Math.Abs(codec.FrameInfo.Sum(f => f.Duration) - 2000) < 60 && codec.Info.Width == 1280, $"F4 with the same first values: {Path.GetFileName(Files()[0])} {codec.Info.Width}x{codec.Info.Height} {codec.FrameCount} pictures");
        // the window from there: the part, the line in the bar instead of a notice
        var w = MovingHere.Open(v, catalog, new MovingStart { Path = Video("wide.mp4"), PositionMs = 2000, Part = new Part(1000, 3000) });
        Place(w, 1280, 672);
        await Until(() => w.ReadyForChecks, 20000);
        await Settle(w, 100);
        Check(w.OptionsForChecks.Speed == 1 && Same(w.ModelForChecks.Start, 1000) && Same(w.ModelForChecks.End, 3000), "N11 the part comes along, and the speed begins at 1");
        works.Clear();
        await new Hand(w).Click(w.ButtonsForChecks.Make);
        for (int i = 0; i < 1600 && w.LastMadeForChecks == null; i++) { works.Add(engine.WorkForChecks); await Task.Delay(25); }
        Check(works.Any(x => x.StartsWith("움짤 만드는 중 ·")), "F2 [make] from the window: the bar says how far: " + string.Join(" | ", works.Take(6)));
        Check(await Until(() => engine.WorkForChecks.Length == 0, 3000), "F2 and nothing when it is done");
        v.Close();
        await End();
    }

    public static async Task Options() {
        Say("== the options about moving pictures ==");
        // What an earlier version remembered: a value that was changed stays, one still at that version's first value is today's.
        var first = new MovingOptions { Format = "webp", Rate = 30, Side = 1280, Quality = 90 };
        MovingOptions Was(string stored) => MovingOptions.Parse(stored, first);
        Check(Was("gif|0|1|15|720|80|0|0|0|0|0|0|1|0.5|0.88|8|4294967295|4278190080|8") is { Format: "webp", Rate: 30, Side: 1280, Quality: 90 }, "G1–G4 nothing had been changed: today's first values");
        Check(Was("mp4|0|1|24|480|60|2|0.5|0|3|1|0|0|0.2|0.3|12|4294959437|4278190080|5") is { Format: "mp4", Rate: 24, Side: 480, Quality: 60, Plays: 2, Hold: 0.5, LimitMb: 3, FlipX: true, Sound: false, TextX: 0.2, TextSize: 12, Edge: 5 }, "G1–G4 everything had been changed: everything stays");
        Check(Was("gif|0|1|12|720|80|0|0|0|0|0|0|1|0.5|0.88|8|4294967295|4278190080|8") is { Format: "webp", Rate: 12, Side: 1280, Quality: 90 }, "G1–G4 only what had been changed stays");
        var today = first with { Format = "gif", Rate = 15, Side = 720, Quality = 80, RateOriginal = true, Font = "dohyeon", Band = true };
        Check(Was(today.ToStored()) == today.Clamped(), "N14 what is remembered today comes back as it was, those values too");
        await Open(AppSettings.LanguageKorean);
        foreach (string language in new[] { AppSettings.LanguageKorean, AppSettings.LanguageEnglish }) {
            AppState.Change(AppSettings.Language, language);
            var o = OptionsWindow.Open(null, "gif");
            Place(o, 980, 760);
            await Settle(o, 150);
            var page = o.PageForChecks();
            string[] ids = [.. page.Children.Select(c => c.Tag as string).OfType<string>()];
            string[] wanted = [.. new SettingDef[] { AppSettings.MovingFormat, AppSettings.MovingQuality, AppSettings.MovingRate, AppSettings.MovingSide, AppSettings.MovingHighRate, AppSettings.MovingLargeSide, AppSettings.MovingLimit, AppSettings.MovingAround, AppSettings.MovingStripSeconds, AppSettings.MovingReal, AppSettings.MovingDelay, AppSettings.MovingPreviewStep, AppSettings.MovingStripHeight, AppSettings.MovingWebpWork }.Select(d => d.Key)];
            Check(wanted.All(ids.Contains), "G1–G14 every one of them is there: " + string.Join(" ", ids));
            if (language == AppSettings.LanguageKorean) {
                Control CardOf(SettingDef def) => page.Children.First(c => Equals(c.Tag, def.Key));
                var hand = new Hand(o);
                async Task Tile(SettingDef def, int index) { var button = CardOf(def).GetVisualDescendantsOf<Button>().Where(b => b.Classes.Contains("choice")).ElementAt(index); await Press(hand, button); }
                async Task Own(SettingDef def, string words) => await TypeInto(hand, CardOf(def).GetVisualDescendantsOf<TextBox>().Single(), words);
                string Words(SettingDef def) => Clean(string.Join(" / ", CardOf(def).GetVisualDescendantsOf<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)));
                var s = () => AppState.Settings;
                Check(Words(AppSettings.MovingFormat).Contains("✓  webp") && Words(AppSettings.MovingQuality).Contains("✓  높게") && Words(AppSettings.MovingRate).Contains("✓  1초에 30장") && Words(AppSettings.MovingSide).Contains("✓  1280픽셀"), "G1–G4 the first values are the chosen ones");
                await Reach(CardOf(AppSettings.MovingFormat)); await Settle(o, 200); await Tile(AppSettings.MovingFormat, 2);
                Check(s().Get(AppSettings.MovingFormat) == "mp4", "G1 mp4: " + s().Get(AppSettings.MovingFormat));
                await Tile(AppSettings.MovingQuality, 1);
                Check(s().Get(AppSettings.MovingQuality) == 75, "G2 normal");
                await Own(AppSettings.MovingQuality, "66");
                Check(s().Get(AppSettings.MovingQuality) == 66, "G2 a number typed");
                await Own(AppSettings.MovingRate, "45");
                Check(s().Get(AppSettings.MovingRate) == 30 && Words(AppSettings.MovingRate).Contains("30장보다 큰 값은 넣을 수 없어서"), "G3 30 at the most: " + s().Get(AppSettings.MovingRate));
                await Own(AppSettings.MovingRate, "17");
                Check(s().Get(AppSettings.MovingRate) == 17, "G3 17 typed is 17");
                Check(await Until(() => Words(AppSettings.MovingLargeSide).Contains("그래픽카드 "), 5000), "G6 the graphics card's name: " + Words(AppSettings.MovingLargeSide));
                await Tile(AppSettings.MovingHighRate, 1);
                await Settle(o, 100);
                page = o.PageForChecks();
                Check(s().Get(AppSettings.MovingHighRate), "G5 on");
                await Own(AppSettings.MovingRate, "45");
                Check(s().Get(AppSettings.MovingRate) == 45 && Words(AppSettings.MovingRate).Contains("60장까지"), "G5 and then 45 can be typed: " + s().Get(AppSettings.MovingRate));
                await Tile(AppSettings.MovingLargeSide, 1);
                await Settle(o, 100);
                page = o.PageForChecks();
                await Own(AppSettings.MovingSide, "2000");
                Check(s().Get(AppSettings.MovingSide) == 2000, "G6 a big size");
                await Tile(AppSettings.MovingAround, 3);
                Check(s().Get(AppSettings.MovingAround) == 2, "G8 two seconds each");
                await Own(AppSettings.MovingAround, "0.7");
                Check(Same(s().Get(AppSettings.MovingAround), 0.7, 0.001), "G8 0.7 typed");
                await Tile(AppSettings.MovingStripSeconds, 2);
                Check(s().Get(AppSettings.MovingStripSeconds) == 10, "G9 ten seconds");
                await Tile(AppSettings.MovingReal, 0);
                Check(s().Get(AppSettings.MovingReal) == AppSettings.MovingAuto, "G10 by itself");
                await Tile(AppSettings.MovingDelay, 3);
                Check(s().Get(AppSettings.MovingDelay) == 1500, "G11 a second and a half");
                await Own(AppSettings.MovingDelay, "0.45");
                Check(s().Get(AppSettings.MovingDelay) == 450, "G11 0.45 typed: " + s().Get(AppSettings.MovingDelay));
                await Own(AppSettings.MovingPreviewStep, "0.001");
                Check(s().Get(AppSettings.MovingPreviewStep) == 1, "G12 0.001 typed: " + s().Get(AppSettings.MovingPreviewStep));
                await Tile(AppSettings.MovingStripHeight, 2);
                Check(s().Get(AppSettings.MovingStripHeight) == 156, "G13 156");
                await Tile(AppSettings.MovingWebpWork, 2);
                Check(s().Get(AppSettings.MovingWebpWork) == AppSettings.WebpQuickest, "G14 very quickly");
            }
            // (Pictures of the whole page, a screenful at a time.)
            int n = 0;
            for (double y = 0; y < page.Bounds.Height && n < 20; y += 650) { o.ScrollerForChecks.Offset = new Vector(0, y); await Settle(o, 60); await Snap(o, $"moving-options-{(language == AppSettings.LanguageKorean ? "ko" : "en")}-{n++:00}"); }
            o.Close();
            await Task.Delay(60);
        }
        await End();
    }
}
