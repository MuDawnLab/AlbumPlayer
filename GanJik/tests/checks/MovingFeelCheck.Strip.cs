using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using AlbumPlayer.App;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Windows;
using AlbumPlayer.Core;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

// The strip and the two ends: every press, double press, drag and wheel turn of the old window's (table B), and the
// keys and the times (table C).
public static partial class MovingFeelCheck {
    static bool Same(double a, double b, double within = 1.5) => Math.Abs(a - b) <= within;
    static string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    static string Ends(StripModel m) => $"{N(m.Start)}..{N(m.End)} of {N(m.ViewStart)}+{N(m.Span)}";

    // How bright a picture of the strip is in its middle (ramp.mp4 gets brighter with time, so this says which moment it shows).
    static double Brightness(Avalonia.Media.Imaging.Bitmap picture) {
        using var copy = new Avalonia.Media.Imaging.WriteableBitmap(picture.PixelSize, picture.Dpi, Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
        using (var to = copy.Lock()) picture.CopyPixels(new PixelRect(picture.PixelSize), to.Address, to.RowBytes * picture.PixelSize.Height, to.RowBytes);
        using var read = copy.Lock();
        byte[] all = new byte[read.RowBytes * picture.PixelSize.Height];
        System.Runtime.InteropServices.Marshal.Copy(read.Address, all, 0, all.Length);
        double sum = 0;
        int n = 0;
        for (int y = picture.PixelSize.Height / 4; y < picture.PixelSize.Height * 3 / 4; y++)
            for (int x = picture.PixelSize.Width / 4; x < picture.PixelSize.Width * 3 / 4; x++) { sum += all[y * read.RowBytes + x * 4 + 1]; n++; }
        return sum / Math.Max(1, n);
    }

    // The moment of ramp.mp4 a brightness stands for (16 + 219 · t / 40 in the video, shown as 255 · t / 40).
    static double RampMs(double brightness) => brightness / 255 * 40000;

    // Every picture on screen shows its own moment. Gives the worst mistake (ms).
    static async Task<(double Worst, int Seen)> RampPictures(MovingPane w) {
        var strip = w.StripForChecks;
        await Until(() => strip.MissingExactForChecks == 0, 15000);
        await Settle(w, 150);
        double worst = 0;
        int seen = 0;
        for (int k = w.ModelForChecks.VisibleFirst; k <= w.ModelForChecks.VisibleLast; k++) {
            if (!w.ModelForChecks.Exists(k) || !strip.ThumbsForChecks.TryGetValue(k, out var picture)) continue;
            double off = Math.Abs(RampMs(Brightness(picture)) - w.ModelForChecks.MiddleOf(k));
            if (off > 260) Say($"      picture {k} at {N(w.ModelForChecks.MiddleOf(k))}: brightness {N(Brightness(picture))}, {picture.PixelSize}");
            worst = Math.Max(worst, off);
            seen++;
        }
        return (worst, seen);
    }

    public static async Task Strip() {
        Say("== the strip under the mouse ==");
        await Open(AppSettings.LanguageKorean);
        var w = await Window("ramp.mp4", 20000);
        var hand = new Hand(w);
        var strip = w.StripForChecks;
        var m = w.ModelForChecks;
        Point P(double x) => new(x, StripModel.TopRail + strip.PictureHeight / 2);
        double X(double ms) => m.X(ms);

        Check(Same(m.Span, 4000) && Same(m.ViewStart, 18000), "B20 the strip shows 4 s, the scene in the middle: " + Ends(m));
        Check(Same(m.Start, 19000) && Same(m.End, 21000), "G8 a second before and after it");
        Check(Same(X(m.ViewStart), 18) && Same(X(m.ViewStart + m.Span), strip.Bounds.Width - 18), "B10 18 of room at each end");
        int cells = (int)Math.Round(m.Span / m.CellMs);
        double cellWidth = m.CellMs * m.PixelsPerMs;
        Check(cells >= 3 && Math.Abs(cellWidth - strip.PictureHeight * strip.Aspect) < strip.PictureHeight * strip.Aspect / 3, $"B1 {cells} pictures of the cut's shape ({N(cellWidth)} x {N(strip.PictureHeight)})");
        Check(Same(strip.CardForChecks.X, X(20000), 1.5), "B8 the small card stands at the scene");
        Check(Clean(ToolTip.GetTip(strip.Children[2])).Contains("보던 장면"), "B8 and says what it is");
        var (worst, seen) = await RampPictures(w);
        Check(seen >= cells && worst < 260, $"B2 every picture shows its own moment ({seen} pictures, off by {N(worst)} ms at most)");
        Check(strip.MissingForChecks == 0, "B3 nothing on screen is missing, and the screenful on each side is read too");

        // B17, B18: the pointer
        hand.MoveNow(strip, P(X(m.End)));
        Check(strip.ArrowsForChecks && w.PointedForChecks == 0, "B17 B18 over a handle: a double arrow, the first hint lit");
        var lit = w.HintsForChecks[0].Foreground?.ToString();
        hand.MoveNow(strip, P(X(20500)));
        Check(!strip.ArrowsForChecks && w.PointedForChecks == 1, "B17 B18 over the pictures: a hand, the second hint");
        Check(w.HintsForChecks[0].Foreground?.ToString() != lit, "B18 the hint that was lit is not any more");
        hand.MoveNow(strip, P(X(21700)));
        Check(w.PointedForChecks == 2, "B18 outside the part: the third hint");
        hand.MoveNow(w.StageForChecks, new Point(5, 5));
        await Task.Delay(30);
        Check(w.PointedForChecks == -1, "B18 away from the strip: none");

        // B11, B12: the handles
        await hand.Pull(strip, P(X(m.End)), P(X(21650)));
        Check(Same(m.End, 21600) && Same(m.Start, 19000), "B11 B12 the end dragged: on the grid of scenes that goes through the scene: " + Ends(m));
        Check(m.Active == StripModel.EndHandle, "B6 the one that was held is the one in use");
        await hand.Pull(strip, P(X(m.Start) - 15), P(X(19230)));
        Check(Same(m.Start, 19200) && m.Active == StripModel.StartHandle, "B11 it is taken hold of from 15 outside it: " + Ends(m));
        await hand.Pull(strip, P(X(m.Start) + 13), P(X(18830)));
        Check(Same(m.Start, 18800), "B11 and from 13 inside it");
        double before = m.ViewStart;
        await hand.Pull(strip, P(X(m.Start)), P(X(m.End) + 300));
        Check(Same(m.Start, m.End - 200), "B12 the two stay a scene apart: " + Ends(m));
        await hand.DoubleClick(strip, P(X(19000)));
        Check(Same(m.Start, 19000), "B16 a double press before the part brings the start there: " + Ends(m));
        await Hand.Apart();

        // B9: the mark of what plays
        await Until(() => !w.StateForChecks.Held && !double.IsNaN(strip.PlayAtForChecks), 8000);
        double at = strip.PlayAtForChecks;
        Check(at >= m.Start - 1 && at <= m.End + 1, "B9 the dot under the pictures is where the preview plays");
        Check(await Until(() => !double.IsNaN(strip.PlayAtForChecks) && strip.PlayAtForChecks != at, 3000), "B9 and it goes on");
        await hand.Down(strip, P(X(m.End)));
        await hand.Drag(strip, P(X(m.End) - 30));
        Check(double.IsNaN(strip.PlayAtForChecks), "B9 it is hidden while a handle is held");
        // While the video itself plays in the middle, no card stands over it.
        Check(w.LiveVideoForChecks ? !w.GuideShownForChecks : w.GuideForChecks.StartsWith("구간을 정하고 있어요"), "E4 and the card says the part is being set, or none covers the video playing in the middle: " + (w.LiveVideoForChecks ? "the video plays" : w.GuideForChecks));
        await hand.Up(strip, P(X(m.End) - 30));
        await Hand.Apart();

        // B13: held at the strip's end, the strip follows
        before = m.ViewStart;
        double endBefore = m.End;
        await hand.Down(strip, P(X(m.End)));
        await hand.Drag(strip, P(X(m.End) + 20));
        await hand.Drag(strip, P(strip.Bounds.Width - 4));
        await Task.Delay(700);
        Check(m.ViewStart > before + 500 && m.End > endBefore + 500, $"B13 a handle held at the strip's end: the strip follows it ({N(before)} → {N(m.ViewStart)}, the end {N(endBefore)} → {N(m.End)})");
        await hand.Up(strip, P(strip.Bounds.Width - 4));
        double stopped = m.ViewStart;
        await Task.Delay(200);
        Check(m.ViewStart == stopped, "B13 let go, it stops");
        await Hand.Apart();

        // B14: the pictures
        var (s0, e0) = (m.Start, m.End);
        before = m.ViewStart;
        double grab = X(m.Start + 900);
        if (m.HandleAt(grab) != StripModel.None || grab < 40 || grab > strip.Bounds.Width - 40) grab = strip.Bounds.Width / 2;
        await hand.Down(strip, P(grab));
        await hand.Drag(strip, P(grab - 60));
        Check(strip.ArrowsForChecks, "B17 a double arrow while the pictures are dragged");
        await hand.Drag(strip, P(grab - 120));
        await hand.Up(strip, P(grab - 120));
        Check(Same(m.ViewStart, before + 120 / m.PixelsPerMs, 3) && m.Start == s0 && m.End == e0, $"B14 the pictures dragged: the strip moved, the ends did not ({N(before)} → {N(m.ViewStart)})");
        Check(!strip.ArrowsForChecks, "B17 let go: a hand again");
        (worst, seen) = await RampPictures(w);
        if (worst > 260) await Snap(w, "moving-strip-b14");
        Check(seen > 3 && worst < 260, $"B14 the pictures that came into view are of their own moments (off by {N(worst)} ms at most)");
        await Hand.Apart();

        // B15: the wheel
        before = m.ViewStart;
        await hand.Wheel(strip, P(400), -1);
        Check(Same(m.ViewStart, before + m.Span / 4), "B15 a notch down: a quarter of the strip later");
        await hand.Wheel(strip, P(400), 1);
        Check(Same(m.ViewStart, before), "B15 a notch up: a quarter earlier");
        await hand.Wheel(strip, P(400), -3);
        Check(Same(m.ViewStart, before + m.Span * 3 / 4), "B15 three notches at once");
        Check(m.Start == s0 && m.End == e0, "B15 the ends stay");
        (worst, seen) = await RampPictures(w);
        Check(seen > 3 && worst < 260, $"B15 after the wheel rested the pictures are there (off by {N(worst)} ms at most)");
        // Fast turning never makes the screen wait.
        long slowest = 0;
        for (int i = 0; i < 60; i++) { var watch = System.Diagnostics.Stopwatch.StartNew(); await hand.Wheel(strip, P(400), i % 12 < 6 ? -1 : 1); slowest = Math.Max(slowest, watch.ElapsedMilliseconds); }
        Say($"      60 notches in a row: the longest one took {slowest} ms");

        // C6: back to the scene
        await hand.Click(w.ButtonsForChecks.Back);
        Check(Same(m.ViewStart, 20000 - m.Span / 2), "C6 [back to the scene]: " + Ends(m));
        Check((ToolTip.GetTip(w.ButtonsForChecks.Back) as string ?? "").Length > 10, "C6 it says what it does");

        // B16: double presses
        w.SetPartForChecks(19000, 21000);
        await Hand.Apart();
        await hand.DoubleClick(strip, P(X(21610)));
        Check(Same(m.End, 21600) && Same(m.Start, 19000) && m.Active == StripModel.EndHandle, "B16 after the part: the end comes there: " + Ends(m));
        await Hand.Apart();
        await hand.DoubleClick(strip, P(X(18390)));
        Check(Same(m.Start, 18400) && Same(m.End, 21600), "B16 before the part: the start comes there: " + Ends(m));
        await Hand.Apart();
        await hand.DoubleClick(strip, P(X(19390)));
        Check(Same(m.Start, 19400) && Same(m.End, 21600), "B16 inside, before the scene: the start comes in: " + Ends(m));
        await Hand.Apart();
        await hand.DoubleClick(strip, P(X(20790)));
        Check(Same(m.Start, 19400) && Same(m.End, 20800), "B16 inside, after the scene: the end comes in: " + Ends(m));
        await Hand.Apart();
        Check(!w.StateForChecks.Held, "B16 and it plays on");

        // N9, N10: only in this program
        double span = m.Span;
        using (hand.With(KeyModifiers.Control)) await hand.Wheel(strip, P(X(20000)), -1);
        Check(m.Span > span * 1.3, "N9 Ctrl and the wheel down: more of the video shows: " + Ends(m));
        using (hand.With(KeyModifiers.Control)) { await hand.Wheel(strip, P(X(20000)), 1); await hand.Wheel(strip, P(X(20000)), 1); }
        Check(m.Span < span, "N9 Ctrl and the wheel up: less of it: " + Ends(m));
        using (hand.With(KeyModifiers.Control)) await hand.Wheel(strip, P(X(20000)), -1);
        using (hand.With(KeyModifiers.Control)) await hand.Click(strip, P(X(19800)));
        // With the video itself playing in the middle, it goes there and pauses (the player says so a moment later).
        Check(await Until(() => w.StateForChecks.Held && Same(w.StateForChecks.At, 19800, 60), 8000), $"N10 Ctrl and a press: that scene is looked at, paused ({N(w.StateForChecks.At)})");
        using (hand.With(KeyModifiers.Control)) await hand.Click(strip, P(X(21500)));
        Check(await Until(() => w.LiveVideoForChecks ? w.StateForChecks.Held && Same(w.StateForChecks.At, 21500, 60) : !double.IsNaN(w.LookedForChecks) && Same(w.LookedForChecks, 21500, 60), 8000), $"N10 also outside the part ({N(w.LookedForChecks)}, at {N(w.StateForChecks.At)})");
        Check(Same(m.Start, 19400) && Same(m.End, 20800), "N10 the part stays");

        // B22: the line over the strip
        double tall = strip.PictureHeight;
        var grip = w.GripForChecks;
        Point G(double y) => grip.TranslatePoint(new Point(200, y), w) ?? default;
        await hand.Pull(w, G(6), G(-54));
        Check(Same(strip.PictureHeight, tall + 60, 2), $"B22 the line dragged up: bigger pictures ({N(tall)} → {N(strip.PictureHeight)})");
        Check(AppState.Settings.Get(AppSettings.MovingStripHeight) == (int)Math.Round(strip.PictureHeight) || AppState.Settings.Get(AppSettings.MovingStripHeight) > 100, "B22 remembered: " + AppState.Settings.Get(AppSettings.MovingStripHeight));
        await Until(() => strip.MissingForChecks == 0, 10000);
        await Snap(w, "moving-strip-tall");
        await Hand.Apart();
        await Frames(w, 3);
        await hand.DoubleClick(grip, new Point(200, 6));
        Check(Same(strip.PictureHeight, 72) && AppState.Settings.Get(AppSettings.MovingStripHeight) == 72, "B22 a double press: the usual height");
        Check((ToolTip.GetTip(grip) as string ?? "").Length > 10, "B22 it says what it does");
        await hand.Pull(w, G(6), G(-400));
        double most = strip.PictureHeight;
        Check(most <= 320 && w.FrameBoxForChecks.Height > 100, $"B23 dragged as far as it goes, the preview keeps its room (pictures {N(most)}, preview {N(w.FrameBoxForChecks.Width)} x {N(w.FrameBoxForChecks.Height)})");
        await Hand.Apart();
        await hand.DoubleClick(grip, new Point(200, 6));
        await Close(w);
        await End();
    }

    public static async Task StripRest() {
        Say("== the strip: ends of the video, marked parts, short and long videos ==");
        await Open(AppSettings.LanguageKorean);
        // B19: shorter than the strip
        var w = await Window("short.mp4", 1200);
        var m = w.ModelForChecks;
        Check(m.WholeClipShown && Same(m.Span, m.Duration, 2), "B19 a video shorter than the strip fills it: " + Ends(m));
        Check(w.HelpForChecks == "영상 전체(2.5초)가 띠에 다 보여요.", "B19 and it is said: " + w.HelpForChecks);
        var hand = new Hand(w);
        Point P(double x) => new(x, StripModel.TopRail + w.StripForChecks.PictureHeight / 2);
        double at = m.ViewStart;
        await hand.Wheel(w.StripForChecks, P(300), -1);
        Check(m.ViewStart == at, "B19 there is nothing to roll to");
        // B5: dragged past the video's end
        await hand.Pull(w.StripForChecks, P(m.X(m.End)), P(w.StripForChecks.Bounds.Width + 60));
        Check(Same(m.End, m.Duration, 1), "B5 the end goes to the video's end and no further: " + Ends(m));
        Check(w.PointedForChecks == -1, "B18 let go outside the strip: no hint stays lit");
        await Until(() => w.StripForChecks.MissingExactForChecks == 0, 10000);
        await Snap(w, "moving-strip-short");
        await Close(w);

        // B5, at the end of a longer one
        w = await Window("ramp.mp4", 39500);
        m = w.ModelForChecks;
        Check(Same(m.ViewStart, 36000, 60) && m.End <= m.Duration + 1, "B5 near the video's end the strip ends with it: " + Ends(m));
        var (worst, seen) = await RampPictures(w);
        Check(seen > 3 && worst < 400, $"B5 with the right pictures (off by {N(worst)} ms at most)");
        await Snap(w, "moving-strip-end");
        await Close(w);

        // B21: a part that was marked
        w = await Window("ramp.mp4", 12000, more: s => s with { Part = new Part(10050, 17250) });
        m = w.ModelForChecks;
        Check(Same(m.Start, 10050) && Same(m.End, 17250) && Same(m.Span, 9000, 2), "B21 a marked part: the window opens on it and the strip widens: " + Ends(m));
        Check(w.HelpForChecks == "영상을 보면서 정해 둔 구간으로 시작해요.", "B21 and it is said");
        await Close(w);

        // N13: a part has no longest length
        w = await Window("long.mp4", 300000, more: s => s with { Part = new Part(300000, 357000) });
        m = w.ModelForChecks;
        hand = new Hand(w);
        Check(Same(m.Span, 71250, 2), "a 57 s part: " + Ends(m));
        await hand.Pull(w.StripForChecks, P(m.X(m.End)), P(m.X(m.End + 6500)));
        Check(m.End - m.Start > 62000, "N13 a part goes on past a minute: " + Ends(m));
        await Until(() => w.StripForChecks.MissingForChecks == 0 && w.StateForChecks.DraftOn, 20000);
        Check(w.KeptForChecks.Draft <= 400, $"E2 a long part keeps no more than 400 scenes ({w.KeptForChecks.Draft}), read further apart");
        Say("      " + w.GuideForChecks.Split('|')[1]);
        await Close(w);

        // a wide strip, 4K, a side-turned video, GIF and WebP
        foreach (var (name, position) in new[] { ("big.mp4", 3000.0), ("turned.mp4", 3000.0), ("tall.mp4", 3000.0), ("m.gif", 1500.0), ("m.webp", 1500.0), ("fast.mp4", 2000.0) }) {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            w = await Window(name, position);
            Check(await Until(() => w.StripForChecks.MissingExactForChecks == 0, 30000), $"B2 {name}: every picture of the strip is there ({watch.ElapsedMilliseconds} ms, {w.StripForChecks.KeptForChecks} pictures, preview {w.KeptForChecks.Draft} scenes)");
            hand = new Hand(w);
            m = w.ModelForChecks;
            double before = m.End;
            await hand.Pull(w.StripForChecks, P(m.X(m.End)), P(m.X(m.End - 450)));
            Check(m.End < before && await Until(() => w.StateForChecks.DraftOn && !w.StateForChecks.Held, 8000), $"B11 {name}: the end dragged: {Ends(m)}");
            await Settle(w, 200);
            await Snap(w, "moving-strip-" + name.Replace('.', '-'));
            if (name is "big.mp4" or "tall.mp4") {
                // Nothing the hand does waits for the video (4K too).
                long slow = 0;
                for (int i = 0; i < 40; i++) { var each = System.Diagnostics.Stopwatch.StartNew(); await hand.Wheel(w.StripForChecks, P(400), i % 8 < 4 ? -1 : 1); slow = Math.Max(slow, each.ElapsedMilliseconds); }
                long slowDrag = 0;
                await hand.Down(w.StripForChecks, P(m.X(m.End)));
                for (int i = 0; i < 40; i++) { var each = System.Diagnostics.Stopwatch.StartNew(); await hand.Drag(w.StripForChecks, P(m.X(m.End) + (i % 10 < 5 ? 9 : -9))); slowDrag = Math.Max(slowDrag, each.ElapsedMilliseconds); }
                await hand.Up(w.StripForChecks, P(m.X(m.End)));
                Say($"      {name}: the longest of 40 wheel notches {slow} ms, of 40 steps of a drag {slowDrag} ms (with 5 ms of waiting in each)");
            }
            var pictures = w.StripForChecks.ThumbsForChecks;
            await Close(w);
            Check(pictures.Count == 0 && w.StageForChecks.GoneForChecks && w.KeptForChecks == (0, 0), $"E14 {name}: closed, every picture and the players are let go");
        }
        // Opened and closed over and over, nothing piles up.
        var used = new List<string>();
        for (int round = 0; round < 8; round++) {
            w = await Window("big.mp4", 3000);
            await Until(() => w.StripForChecks.MissingExactForChecks == 0, 30000);
            await Close(w);
            await Task.Delay(700);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            used.Add((self.PrivateMemorySize64 >> 20) + " MB/" + self.HandleCount + "/" + self.Threads.Count);
        }
        Say("      4K opened and closed eight times: memory/handles/threads after each " + string.Join("  ", used));
        await End();
    }

    public static async Task Keys() {
        Say("== the times and the keys ==");
        await Open(AppSettings.LanguageKorean);
        var w = await Window("ramp.mp4", 20000);
        var hand = new Hand(w);
        var m = w.ModelForChecks;
        var (startChip, endChip) = w.ChipsForChecks;
        Button[] Steps(Border chip) => chip.GetVisualDescendantsOf<Button>();
        Check(w.TimesForChecks.Start.Text == "0:19.00" && w.TimesForChecks.End.Text == "0:21.00", "C1 the times: " + w.TimesForChecks.Start.Text + " " + w.TimesForChecks.End.Text);
        double wide = w.TimesForChecks.Start.Bounds.Width;
        await hand.Click(Steps(startChip)[0]);
        Check(Same(m.Start, 18800) && m.Active == StripModel.StartHandle, "C2 ‹ a scene earlier: " + Ends(m));
        await hand.Click(Steps(startChip)[1]);
        await hand.Click(Steps(startChip)[1]);
        Check(Same(m.Start, 19200), "C2 › a scene later: " + Ends(m));
        await hand.Click(Steps(endChip)[1]);
        Check(Same(m.End, 21200) && m.Active == StripModel.EndHandle, "C2 the end's ›: " + Ends(m));
        await hand.Click(Steps(endChip)[0]);
        Check(Same(m.End, 21000), "C2 the end's ‹");
        Check(Clean(ToolTip.GetTip(Steps(endChip)[0])) == "끝을 한 장면 앞으로", "C2 they say what they do");
        Check(Same(w.TimesForChecks.Start.Bounds.Width, wide, 0.1), "C4 the time's width does not shift");
        await hand.Click(startChip, new Point(8, startChip.Bounds.Height / 2));
        Check(m.Active == StripModel.StartHandle, "C3 a press on the start: the arrow keys move it");
        await hand.Left();
        Check(Same(m.Start, 19000), "C5 ← a scene earlier: " + Ends(m));
        await hand.Right();
        Check(Same(m.Start, 19200), "C5 → a scene later");
        await hand.Click(endChip, new Point(8, endChip.Bounds.Height / 2));
        using (hand.With(KeyModifiers.Shift)) await hand.Right();
        Check(Same(m.End, 22000), "C5 Shift and →: a second: " + Ends(m));
        using (hand.With(KeyModifiers.Shift)) for (int i = 0; i < 4; i++) await hand.Right();
        Check(Same(m.End, 26000) && m.ViewStart + m.Span >= 26000, "C5 gone off the screen, the strip goes with it: " + Ends(m));
        using (hand.With(KeyModifiers.Shift)) for (int i = 0; i < 5; i++) await hand.Left();
        Check(Same(m.End, 21000), "C5 Shift and ← back");
        await hand.Click(w.ButtonsForChecks.Back);

        // N6: a time typed
        await Hand.Apart();
        await hand.DoubleClick(w.TimesForChecks.Start);
        Check(w.TypeForChecks.Start.IsVisible, "N6 a double press on the time: it can be typed");
        w.TypeForChecks.Start.SelectAll();
        await hand.Type("0:18.7");
        await hand.Key(0x0D);
        Check(Same(m.Start, 18700) && !w.TypeForChecks.Start.IsVisible, "N6 typed, Enter: " + Ends(m));
        await Hand.Apart();
        await hand.DoubleClick(w.TimesForChecks.End);
        w.TypeForChecks.End.SelectAll();
        await hand.Type("21.35");
        Check(!w.StateForChecks.Held, "C8 letters go into the box");
        await hand.Key(0x0D);
        Check(Same(m.End, 21350), "N6 seconds alone work too: " + Ends(m));
        await Hand.Apart();
        await hand.DoubleClick(w.TimesForChecks.End);
        w.TypeForChecks.End.SelectAll();
        await hand.Type("25");
        await hand.Key(0x1B);
        Check(Same(m.End, 21350) && !w.TypeForChecks.End.IsVisible && w.IsVisible, "N6 Esc: as it was, the window stays");
        w.SetPartForChecks(19000, 21000);

        // C7, C9, C10: pause and play
        await Until(() => w.StateForChecks.DraftOn, 8000);
        await hand.Key(0x20);
        Check(w.StateForChecks.Held && w.StatusForChecks == "일시정지 · 누르면 재생" && w.PlayWordsForChecks == "▶ 재생", "C7 E9 Space pauses: " + w.StatusForChecks + " / " + w.PlayWordsForChecks);
        await hand.Key(0x20);
        Check(!w.StateForChecks.Held && w.PlayWordsForChecks == "⏸ 멈춤" && w.StatusForChecks.Length == 0, "C7 and plays");
        await hand.Click(w.ButtonsForChecks.Play);
        Check(w.StateForChecks.Held, "C9 the button pauses");
        await hand.Click(w.ButtonsForChecks.Play);
        Check(!w.StateForChecks.Held, "C9 and plays");
        var viewer = (ViewerWindow)w.Shell!;
        void ClickVideo() {
            viewer.Video.Mouse?.Invoke(new HostMouseEvent(HostMouse.LeftDown, 50, 50));
            viewer.Video.Mouse?.Invoke(new HostMouseEvent(HostMouse.LeftUp, 50, 50));
        }
        ClickVideo();
        Check(await Until(() => w.StateForChecks.Held, 3000), "C10 a press on the live preview pauses");
        ClickVideo();
        Check(await Until(() => !w.StateForChecks.Held, 3000), "C10 and plays");

        // C7: the speed keys
        await hand.Key(0x58);
        Check(w.OptionsForChecks.Speed == 0.9, "C7 X: 0.9×");
        await hand.Key(0x43); await hand.Key(0x43);
        Check(w.OptionsForChecks.Speed == 1.1, "C7 C: 1.1×");
        await hand.Key(0x5A);
        Check(w.OptionsForChecks.Speed == 1, "C7 Z: 1×");
        await hand.Key(0x5A);
        Check(w.OptionsForChecks.Speed == 1.1, "D3 Z again: the speed from before");
        await hand.Key(0x56);
        Check(w.OptionsForChecks.Speed == 2, "C7 V: 2×");
        await hand.Key(0x56);
        Check(w.OptionsForChecks.Speed == 1, "D3 V again: 1×");
        // Korean input mode: the key comes as VK_PROCESSKEY with its own scan code.
        hand.KeyDown(0xE5, scan: 0x2D); hand.KeyUp(0x58);
        await Task.Delay(30);
        Check(w.OptionsForChecks.Speed == 0.9, "C7 X in Korean input mode");
        await hand.Key(0x5A);

        // A user can rebind the primary and secondary keys without reopening the editor.
        var mapped = KeyMap.Defaults.With(Commands.Slower, new KeyChord(KeyCode.F6))
            .With(Commands.Faster, new KeyChord(KeyCode.F7)).With(Commands.Double, new KeyChord(KeyCode.F8))
            .With(Commands.SpeedReset, new KeyChord(KeyCode.F9)).WithSecond(Commands.Faster, new KeyChord(KeyCode.F10))
            .With(Commands.SceneBack, new KeyChord(KeyCode.F2)).WithSecond(Commands.SceneForward, new KeyChord(KeyCode.F3));
        AppState.ChangeKeys(mapped);
        await Settle(w);
        await hand.Key(0x58);
        Check(w.OptionsForChecks.Speed == 1, "the former speed shortcut stops after a change");
        await hand.Key(0x75);
        Check(w.OptionsForChecks.Speed == 0.9, "remapped slower");
        await hand.Key(0x76);
        await hand.Key(0x79);
        Check(w.OptionsForChecks.Speed == 1.1 && Said(w.SpeedForChecks.Faster).Contains("F7 / F10"), "both faster keys appear and work");
        await hand.Key(0x77);
        Check(w.OptionsForChecks.Speed == 2, "remapped double speed");
        await hand.Key(0x78);
        Check(w.OptionsForChecks.Speed == 1, "remapped reset");
        await Snap(w, "keys-gif");
        using (hand.With(KeyModifiers.Control))
            await hand.Click(w.StripForChecks, new Point(m.X(19500), w.StripForChecks.Bounds.Height / 2));
        Check(await Until(() => w.StateForChecks.Held && Same(w.StateForChecks.At, 19500, 50), 3000), "choose a point away from both handles");
        await hand.Key(0x71);
        double one = w.StateForChecks.At;
        await hand.Key(0x72);
        Check(Same(w.StateForChecks.At - one, 1000.0 / 30, 1), $"remapped steps move one frame ({one} to {w.StateForChecks.At})");
        AppState.ChangeKeys(KeyMap.Defaults);

        // N8, N7: one scene at a time, start and end here
        await Until(() => !double.IsNaN(w.StateForChecks.At), 8000);
        await hand.Key(0x44);
        Check(w.StateForChecks.Held, "N8 D stops and goes a scene back");
        double at = w.StateForChecks.At;
        await hand.Key(0x46);
        Check(Same(w.StateForChecks.At - at, 1000.0 / 30, 1), $"N8 F a scene forward ({N(at)} → {N(w.StateForChecks.At)})");
        double here = w.StateForChecks.At;
        await hand.Key(0xDB);
        Check(Same(m.Start, here, 2), "N7 [ starts there: " + Ends(m));
        await Until(() => Same(w.StateForChecks.At, m.Start, 40), 3000);
        AppState.Change(AppSettings.PictureStep, 200);
        for (int i = 0; i < 4; i++) await hand.Key(0x46);
        here = w.StateForChecks.At;
        await hand.Key(0xDD);
        Check(Same(m.End, here, 2), "N7 ] ends there: " + Ends(m));
        using (hand.With(KeyModifiers.Control))
            await hand.Click(w.StripForChecks, new Point(m.X((m.Start + m.End) / 2), w.StripForChecks.Bounds.Height / 2));
        await Until(() => Same(w.StateForChecks.At, (m.Start + m.End) / 2, 40), 3000);
        here = w.StateForChecks.At;
        await Press(hand, w.EndHereButton);
        AppState.Change(AppSettings.PictureStep, 0);
        Check(Same(m.End, here, 2), $"N7 the buttons do the same ({N(here)}): {Ends(m)}");
        await hand.Key(0x20);

        // C7: F1, Enter in a box, Esc
        await hand.Key(0x70);
        Check(await Until(() => AlbumPlayer.App.Windows.OptionsWindow.OpenForChecks != null, 4000), "C7 F1 opens the guide");
        AlbumPlayer.App.Windows.OptionsWindow.OpenForChecks?.Close();
        await Task.Delay(60);
        var plays = w.NumbersForChecks.Plays;
        plays.Box.Focus();
        plays.Box.SelectAll();
        bool held = w.StateForChecks.Held;
        await hand.Type("3");
        hand.KeyDown(0x20); hand.KeyUp(0x20);
        Check(w.StateForChecks.Held == held, "C8 Space in a number's box is the box's");
        await hand.Key(0x58);
        Check(w.OptionsForChecks.Speed == 1, "C8 letters in a number's box too");
        await hand.Key(0x0D);
        Check(w.IsVisible && w.OptionsForChecks.Plays == 3, "C8 Enter in a number's box only takes the number");
        await hand.Key(0x20);
        Check(w.StateForChecks.Held != held, "C8 and gives the keys back");
        bool closed = false;
        w.Done += () => closed = true;
        await hand.Key(0x1B);
        Check(closed, "C7 Esc closes");
        Check(w.LastMadeForChecks == null, "F3 and nothing is made");

        // C7: Enter makes
        w = await Window("ramp.mp4", 20000);
        hand = new Hand(w);
        closed = false;
        w.Done += () => closed = true;
        await hand.Key(0x0D);
        Check(closed, "C7 F1 Enter makes: the window closes right away");
        Check(await Until(() => w.LastMadeForChecks != null, 60000) && w.LastMadeForChecks!.Length > 0, "F1 and it is made behind: " + Path.GetFileName(w.LastMadeForChecks));
        await End();
    }

    static string Clean(object? words) => (words as string ?? "").Replace("︎", "").Replace("⁠", "");
    // What a button that writes its key behind its words says: "원래대로(Z)".
    static string Said(Button button) => Clean(button.Content is TextBlock text ? AlbumPlayer.App.Shell.KeyWords.Of(text) : button.Content);

    // A press on something that may have to be scrolled to first.
    static async Task Press(Hand hand, Control control, Point? at = null) {
        await Reach(control);
        await hand.Click(control, at);
    }

    // Scrolled to, and drawn there (what is under the pointer is asked of the picture that was drawn last).
    static async Task Reach(Control control) {
        control.BringIntoView();
        if (TopLevel.GetTopLevel(control) is not { } top) return;
        await Frames(top, 3);
        await Task.Delay(40);
        await Until(() => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), top) is { } at && top.InputHitTest(at) is Visual there
            && (ReferenceEquals(there, control) || Avalonia.VisualTree.VisualExtensions.IsVisualAncestorOf(control, there)), 800);
    }

    static T[] GetVisualDescendantsOf<T>(this Visual from) where T : Visual => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(from).OfType<T>().ToArray();
}
