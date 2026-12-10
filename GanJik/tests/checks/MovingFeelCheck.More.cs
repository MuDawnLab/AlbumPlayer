using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

// What a second list of the old window's features named: each of them in the window itself.
public static partial class MovingFeelCheck {
    static async Task<ViewerWindow> Marked(double from, double to) {
        var v = ViewerWindows.Open(catalog, [new ViewerItem(Video("ramp.mp4"), "ramp.mp4", MediaKind.Video)], 0, null)!;
        Place(v, 1000, 660);
        Check(await Until(() => v.Status is { Showing: true, Motion: true }, 15000), "the large view plays it");
        var engine = v.Engine!;
        engine.SetPaused(true);
        await Until(() => v.Status.Paused, 5000);
        engine.Seek(from); await Task.Delay(600); engine.Command("partCycle");
        await Until(() => v.Status.PartStartMs != null, 5000);
        engine.Seek(to); await Task.Delay(600); engine.Command("partCycle");
        Check(await Until(() => v.Status.PartEndMs != null, 5000), $"a part is marked: {v.Status.PartStartMs} to {v.Status.PartEndMs}");
        engine.SetPaused(true);
        return v;
    }

    static async Task<MovingPane> Opened(Window? owner, MovingStart start) {
        var w = MovingHere.Open(owner, catalog, start);
        Place(w, 1280, 672);
        Check(await Until(() => w.ReadyForChecks, 20000), "the window opens");
        await Settle(w, 150);
        return w;
    }

    public static async Task More() {
        Say("== what a second list of the old window named ==");
        await Open(AppSettings.LanguageKorean);

        // H1, H2: the part that is marked in a large view
        var v = await Marked(10000, 12000);
        var folder = FolderWindows.Open(AlbumPlayer.Core.Place.Folder(media))!;
        Place(folder, 1000, 660);
        Check(await Until(() => TileOf(folder, "ramp.mp4") != null, 15000), "the folder is there");
        var w = await Opened(folder, new MovingStart { Path = Video("ramp.mp4"), PositionMs = 13500 });
        Check(Same(w.ModelForChecks.Start, 10000, 80) && Same(w.ModelForChecks.End, 12000, 80) && w.HelpForChecks == "영상을 보면서 정해 둔 구간으로 시작해요.", "H2 opened from a folder window: the part marked in the large view: " + Ends(w.ModelForChecks));
        await new Hand(w).Click(w.ButtonsForChecks.Cancel);
        await Task.Delay(200);
        Check(v.Status.PartStartMs != null && v.Status.PartEndMs != null, "H1 cancelled: the mark stays");
        w = await Opened(folder, new MovingStart { Path = Video("ramp.mp4"), PositionMs = 14500 });
        Check(Same(w.ModelForChecks.Start, 13500) && w.HelpForChecks == "", "H2 a part more than 2 s from the scene is left alone: " + Ends(w.ModelForChecks));
        await new Hand(w).Click(w.ButtonsForChecks.Make);
        await Until(() => w.LastMadeForChecks != null, 60000);
        Check(v.Status.PartStartMs != null, "H1 a GIF made from elsewhere: the mark stays");
        w = await Opened(folder, new MovingStart { Path = Video("wide.mp4"), PositionMs = 11000 });
        Check(Same(w.ModelForChecks.Start, 10000) == false || w.HelpForChecks == "", "H2 another file: not its part");
        await Close(w);
        w = await Opened(folder, new MovingStart { Path = Video("ramp.mp4"), PositionMs = 11000 });
        await new Hand(w).Click(w.ButtonsForChecks.Make);
        Check(await Until(() => v.Status is { PartStartMs: null, PartEndMs: null }, 5000), "H1 made from the part: its mark goes");
        await Until(() => w.LastMadeForChecks != null, 60000);
        Check(w.LastMadeForChecks!.Length > 0, "H1 and it is made: " + Path.GetFileName(w.LastMadeForChecks));
        v.Close();
        await Until(() => ViewerWindows.Open_.Count == 0, 8000);
        v = await Marked(20000, 21500);
        w = await Opened(v, new MovingStart { Path = Video("ramp.mp4"), PositionMs = 20500, Part = new Part(v.Status.PartStartMs!.Value, v.Status.PartEndMs!.Value) });
        await new Hand(w).Click(w.ButtonsForChecks.Make);
        Check(await Until(() => v.Status is { PartStartMs: null, PartEndMs: null }, 5000), "H1 the same from the large view itself");
        await Until(() => w.LastMadeForChecks != null, 60000);
        v.Close();
        await Until(() => ViewerWindows.Open_.Count == 0, 8000);

        // H3: as the thumbnail shows it
        var peek = await Task.Run(() => ScenePeek.Open(Video("wide.mp4"), ffprobe));
        var frame = await CoverChecks.Scene(peek!, 2000);
        peek!.Dispose();
        var outcome = await catalog.SaveCover(new CoverDraft { Path = Video("wide.mp4"), SceneMs = 2000, Frame = frame, DurationMs = 6000, Crop = new CropFraction(0.25, 0.1, 0.4, 0.8), Rotation = 4, Adjust = new AdjustValues(12, 8, 5, -6, 10) });
        Check(outcome.Made, "a thumbnail is made");
        Check(await Until(() => TileOf(folder, "wide.mp4")?.Cover != null, 15000), "its tile shows it");
        var from = FolderWindow.MovingFrom(TileOf(folder, "wide.mp4")!);
        var cover = TileOf(folder, "wide.mp4")!.Cover!;
        Check(from.PositionMs == 2000 && from.Crop == cover.Crop && from.Turn == cover.Rotation && from.Adjust == cover.Adjust && !from.Adjust.IsIdentity, $"H3 from a tile: the thumbnail's scene, frame, turn and adjustments ({from.PositionMs} ms, {from.Crop.Width:0.00} x {from.Crop.Height:0.00}, {from.Turn}°)");
        w = await Opened(folder, from);
        Check(w.CutForChecks == (cover.Crop, cover.Rotation) && w.LookForChecks == cover.Adjust && Same(w.ModelForChecks.Moment, 2000), "H3 the window has them");
        Check(await Until(() => w.StripForChecks.MissingExactForChecks == 0, 10000), "H3 and the strip is cut the same");
        await Snap(w, "moving-more-cover");
        await Close(w);
        var none = FolderWindow.MovingFrom(TileOf(folder, "tall.mp4")!);
        Check(none.Crop == CropFraction.Whole && none.Adjust.IsIdentity && none.PositionMs == 0, "H3 no thumbnail: the whole picture from the beginning");
        folder.Close();

        // H4: the guess of each button
        var o = new MovingOptions { Format = "webp", Quality = 75, Rate = 30, Side = 1280 };
        double Guess(string format, int quality) => (o with { Format = format, Quality = quality }).Guess(2, 1280, 16 / 9.0) * 1048576 / (720.0 * 1280 * 60);
        Check(Same(Guess("gif", 90), 0.52, 0.001) && Same(Guess("gif", 75), 0.44, 0.001) && Same(Guess("gif", 55), 0.33, 0.001) && Same(Guess("webp", 90), 0.07, 0.001) && Same(Guess("webp", 75), 0.05, 0.001) && Same(Guess("webp", 55), 0.03, 0.001)
            && Same(Guess("mp4", 90), 0.05, 0.001) && Same(Guess("mp4", 75), 0.035, 0.001) && Same(Guess("mp4", 55), 0.02, 0.001) && Same(Guess("gif", 80), 0.33 + 0.19 * 25 / 35, 0.001), "H4 the guess: the buttons' own sizes, a typed number in between");

        // H5: a switch of the options that changes "as the original"
        AppState.Change(AppSettings.MovingReal, AppSettings.MovingAuto);
        AppState.Change(AppSettings.MovingDelay, 200);
        w = await Window("fast.mp4", 2000);
        w.ChangeForChecks(x => x with { RateOriginal = true, Side = 320, Format = "mp4" });
        Check(await Until(() => w.StateForChecks.Own, 60000) && w.EffectiveForChecks.Rate == 30, "H5 as the original is held to 30");
        string before = w.PreparedFileForChecks!;
        AppState.Change(AppSettings.MovingHighRate, "1");
        Check(await Until(() => w.PreparedFileForChecks != before && w.StateForChecks.Own, 60000) && w.EffectiveForChecks.Rate == 60, "H5 the high rates switched on: the file is made again at 60: " + w.SummaryForChecks);
        AppState.Change(AppSettings.MovingHighRate, "0");
        Check(await Until(() => w.EffectiveForChecks.Rate == 30 && w.StateForChecks.Own, 60000), "H5 and off: at 30 again");
        await Close(w);
        AppState.Change(AppSettings.MovingReal, AppSettings.MovingAsk);

        // H6: Enter on a tick and on a closed list
        foreach (string what in new[] { "a tick", "a closed list", "the strip's side" }) {
            w = await Window("ramp.mp4", 20000);
            w.ChangeForChecks(x => x with { RateOriginal = false, Rate = 10, Side = 320, Format = "mp4" });
            var hand = new Hand(w);
            if (what == "a tick") { await Press(hand, w.BoxesForChecks.FlipX); Check(w.BoxesForChecks.FlipX.IsFocused, "the tick has the keyboard"); }
            else if (what == "a closed list") w.CombosForChecks.Format.Focus();
            else w.TakeKeys();
            bool closed = false;
            w.Done += () => closed = true;
            await hand.Key(0x0D);
            Check(closed && await Until(() => w.LastMadeForChecks != null, 60000) && w.LastMadeForChecks!.Length > 0, "H6 Enter on " + what + " is [make]");
            if (!closed) await Close(w);
        }
        // … and in a list that is open it chooses
        w = await Window("ramp.mp4", 20000);
        {
            var hand = new Hand(w);
            await Reach(w.CombosForChecks.Quality);
            await hand.Click(w.CombosForChecks.Quality);
            await Until(() => w.CombosForChecks.Quality.IsDropDownOpen, 3000);
            bool closed = false;
            w.Done += () => closed = true;
            var row = w.CombosForChecks.Quality.ContainerFromIndex(1);
            if (row != null && TopLevel.GetTopLevel(row) is { } popup) { row.Focus(); await new Hand(popup).Key(0x0D); }
            Check(!closed && !w.CombosForChecks.Quality.IsDropDownOpen, "H6 in an open list Enter only chooses");
            w.ChangeForChecks(x => x with { Quality = 90 });
        }

        // H7: what [Make] says
        Check(Clean(ToolTip.GetTip(w.ButtonsForChecks.Make)).StartsWith("새 파일로 저장해요. 저장은 뒤에서 하고 이 창은 바로 닫혀요."), "H7 [make] says where it goes");

        // H8: a number typed and not entered counts when [Make] is pressed
        {
            var hand = new Hand(w);
            await TypeInto(hand, w.NumbersForChecks.Plays.Box, "4", enter: false);
            w.ChangeForChecks(x => x with { Format = "webp", Rate = 10, Side = 320 });
            await TypeInto(hand, w.RateForChecks.Box, "12", enter: false);
            await TypeInto(hand, w.NumbersForChecks.Hold.Box, "0.5", enter: false);
            await hand.Click(w.ButtonsForChecks.Make);
            Check(await Until(() => w.LastMadeForChecks != null, 60000), "H8 made");
            byte[] made = await Task.Run(() => File.ReadAllBytes(w.LastMadeForChecks!));
            using var codec = SkiaSharp.SKCodec.Create(new MemoryStream(made));
            Check(MovingShrink.PlaysOf(made, ".webp") == 4 && w.OptionsForChecks is { Plays: 4, Hold: 0.5, Rate: 12 } && Same(codec.FrameInfo.Sum(f => f.Duration), 2500, 120), $"H8 the numbers still in their boxes are used: plays {MovingShrink.PlaysOf(made, ".webp")}, {w.OptionsForChecks.Rate} a second, {codec.FrameInfo.Sum(f => f.Duration)} ms, {codec.FrameCount} pictures");
        }

        // H9, H10: a narrow window
        w = await Window("wide.mp4", 3000, 640, 663);
        {
            w.ChangeForChecks(x => x with { Plays = 0, Hold = 0, Rate = 30, Side = 1280 });
            var hand = new Hand(w);
            Check(w.HintBarForChecks.IsVisible && Same(w.StripForChecks.PictureHeight, 72), "H9 the hints are over the strip");
            await Press(hand, w.ButtonsForChecks.Fold);
            await Settle(w, 80);
            await Press(hand, w.AdjustForChecks.OpenerForChecks);
            await Settle(w, 80);
            Check(!w.HintBarForChecks.IsVisible, "H9 H10 the adjustments unfolded: the hints step aside");
            await Press(hand, w.AdjustForChecks.OpenerForChecks);
            await Press(hand, w.ButtonsForChecks.Fold);
            await Settle(w, 80);
            Check(w.HintBarForChecks.IsVisible && Same(w.StripForChecks.PictureHeight, 72), "H9 H10 and back");
        }
        await Close(w);

        // H11: the real file can't be made
        w = await Window("big.mp4", 3000);
        {
            var hand = new Hand(w);
            AppState.Change(AppSettings.MovingHighRate, "1");
            AppState.Change(AppSettings.MovingLargeSide, "1");
            w.SetPartForChecks(0, 6000);
            w.ChangeForChecks(x => x with { Play = MovingPlay.Backward, Rate = 60, Side = 3840 });
            await Until(() => w.StateForChecks.DraftOn, 15000);
            await Press(hand, w.ButtonsForChecks.See);
            Check(await Until(() => w.StatusForChecks.Length > 0 && w.StateForChecks.Preparing < 0, 60000) && w.StatusForChecks == "거꾸로 재생하기에는 너무 길거나 커요. 구간이나 크기를 줄여 주세요." && w.GuideForChecks.StartsWith("실제 파일을 만들지 못했어요|"), "H11 E4 too big to turn around: " + w.StatusForChecks + " / " + w.GuideForChecks.Split('|')[0]);
            Check(w.ButtonsForChecks.See.IsVisible, "H11 and it can be tried again");
            await Press(hand, w.LoopForChecks[0]);
            Check(w.StatusForChecks.Length == 0 && w.GuideForChecks.StartsWith("지금은 미리보기예요"), "H11 changed, it is the preview again");
            AppState.Change(AppSettings.MovingHighRate, "0");
            AppState.Change(AppSettings.MovingLargeSide, "0");
            w.ChangeForChecks(x => x with { Rate = 30, Side = 1280 });
        }
        await Close(w);
        catalog.UseToolsForChecks(Path.Combine(media, "none.exe"), ffprobe);
        w = MovingHere.Open(null, catalog, new MovingStart { Path = Video("wide.mp4"), PositionMs = 3000 });
        Place(w, 1280, 672);
        await Until(() => w.ButtonsForChecks.Make.IsEnabled, 15000);
        await Settle(w, 300);
        w.SeeForChecks();
        Check(await Until(() => w.GuideForChecks.StartsWith("실제 파일을 만들지 못했어요|"), 20000), "H11 no program to make it with: " + w.GuideForChecks.Split('|')[0] + " / " + w.StatusForChecks);
        await Close(w);
        catalog.UseToolsForChecks(ffmpeg, ffprobe);
        ErrorLog.Flush(500);
        await Task.Run(() => File.Delete(Path.Combine(data, "errors.txt")));   // (that one was meant)

        // H12: the player can't read the file: the strip gets its pictures from FFmpeg's scenes
        w = await Window("ramp.mp4", 20000);
        w.StripForChecks.Rough = w.StripForChecks.Exact = null;
        w.StripForChecks.Renew(keep: false);
        Check(await Until(() => Enumerable.Range(w.ModelForChecks.VisibleFirst, w.ModelForChecks.VisibleLast - w.ModelForChecks.VisibleFirst).All(k => !w.ModelForChecks.Exists(k) || w.StripForChecks.ThumbsForChecks.ContainsKey(k)), 10000), "H12 without the players every picture on screen still comes");
        double worst = 0;
        foreach (var (k, picture) in w.StripForChecks.ThumbsForChecks) worst = Math.Max(worst, Math.Abs(RampMs(Brightness(picture)) - w.ModelForChecks.MiddleOf(k)));
        Check(worst < 400, $"H12 and is of its own moment (off by {N(worst)} ms at most)");
        {
            var hand = new Hand(w);
            await hand.Wheel(w.StripForChecks, new Point(400, 40), -4);
            Check(await Until(() => Enumerable.Range(w.ModelForChecks.VisibleFirst, w.ModelForChecks.VisibleLast - w.ModelForChecks.VisibleFirst).All(k => w.StripForChecks.ThumbsForChecks.ContainsKey(k)), 10000), "H12 rolled on: those too");
        }
        await Close(w);

        // H13: the list of fonts
        w = await Window("wide.mp4", 3000);
        {
            var fonts = w.StyleForChecks.FontsForChecks;
            var rows = (fonts.ItemsSource as System.Collections.IEnumerable)!.Cast<object>().ToList();
            if (rows.Count <= 6) Check(rows[^1] is ComboBoxItem { IsEnabled: false }, "H13 the row that says how to load this computer's fonts can't be chosen");
            await new Hand(w).Click(w.StyleForChecks.OpenerForChecks);
            await Press(new Hand(w), w.StyleForChecks.OpenerForChecks);
            await Until(() => fonts.ItemCount > 6, 15000);
            rows = (fonts.ItemsSource as System.Collections.IEnumerable)!.Cast<object>().ToList();
            Check(rows[4] is ComboBoxItem { IsEnabled: false, Content: Border } && fonts.SelectedIndex == 0, "H13 a line between ours and this computer's");
            Check(rows.Skip(5).All(x => x is not ComboBoxItem), $"H13 {rows.Count - 5} of them after it");
        }
        await Close(w);
        await End();
    }
}
