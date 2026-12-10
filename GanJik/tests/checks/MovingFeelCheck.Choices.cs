using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using AlbumPlayer.App;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

// The choices beside the preview (table D) under the mouse and the keyboard.
public static partial class MovingFeelCheck {
    // One of the rows of an open list: it has a window of its own.
    static async Task Choose(Hand hand, ComboBox combo, int index) {
        await Reach(combo);
        await hand.Click(combo);
        await Until(() => combo.IsDropDownOpen && combo.ContainerFromIndex(index) is { } c && TopLevel.GetTopLevel(c) != null && c.Bounds.Width > 0, 3000);
        if (combo.ContainerFromIndex(index) is not { } row) { Fail("the list did not open: " + combo.Name); return; }
        await new Hand(TopLevel.GetTopLevel(row)!).Click(row);
        await Until(() => !combo.IsDropDownOpen, 2000);
        await Hand.Apart();
    }

    static string[] menuWords = [];
    static string[] MenuWords(MenuFlyout menu) => menu.Items.Select(i => i is MenuItem item ? Clean(item.Header) + (item.IsChecked ? " ✓" : "") : "|").ToArray();

    static async Task Pick(Hand hand, MovingPane w, Button opener, string words) {
        await Reach(opener);
        await hand.Click(opener);
        await Until(() => w.LastMenuForChecks is { IsOpen: true }, 3000);
        var item = w.LastMenuForChecks!.Items.OfType<MenuItem>().FirstOrDefault(i => Clean(i.Header) == words);
        if (item is null || !await Until(() => TopLevel.GetTopLevel(item) != null && item.Bounds.Width > 0, 3000)) { Fail("no " + words + " in the list"); return; }
        menuWords = MenuWords(w.LastMenuForChecks!);
        await new Hand(TopLevel.GetTopLevel(item!)!).Click(item!);
        await Until(() => w.LastMenuForChecks is not { IsOpen: true }, 2000);
        await Hand.Apart();
    }

    static async Task TypeInto(Hand hand, TextBox box, string words, bool enter = true) {
        await Reach(box);
        await hand.Click(box);
        box.SelectAll();
        if (words.Length == 0) await hand.Key(0x2E, true); else await hand.Type(words);
        if (box.Text != words) Say($"      typed \"{words}\", the box says \"{box.Text}\" (focus {box.IsFocused}, at {box.TranslatePoint(default, TopLevel.GetTopLevel(box)!)})");
        if (enter) await hand.Key(0x0D);
        await Task.Delay(30);
    }

    public static async Task Choices() {
        Say("== the choices under the mouse ==");
        await Open(AppSettings.LanguageKorean);
        var w = await Window("wide.mp4", 3000);
        var hand = new Hand(w);
        MovingOptions O() => w.OptionsForChecks;
        Check(O() is { Format: "webp", Quality: 90, Rate: 30, Side: 1280, Speed: 1, Play: MovingPlay.Forward, Plays: 0, Hold: 0, Blend: 0, Text: "" }, $"G1–G4 the first values: {O().Format} {O().Quality} {O().Rate} {O().Side}");

        // D1–D3: the speed
        var s = w.SpeedForChecks;
        Check(Said(s.Reset) == "원래대로(Z)" && Said(s.Double) == "2배(V)" && s.Words.Text == "1배", "D1 [Z] [X −] 1× [C +] [V 2×]: " + s.Words.Text);
        await hand.Click(s.Slower);
        Check(O().Speed == 0.9 && s.Words.Text == "0.9배", "D1 [X −] a tenth slower");
        await hand.Click(s.Faster); await hand.Click(s.Faster); await hand.Click(s.Faster);
        Check(O().Speed == 1.2, "D1 [C +] a tenth faster each time");
        await hand.Click(s.Reset);
        Check(O().Speed == 1 && Said(s.Reset) == "되돌리기(Z)", "D3 [Z] 1×, and it offers to go back");
        await hand.Click(s.Reset);
        Check(O().Speed == 1.2 && Said(s.Reset) == "원래대로(Z)", "D3 pressed again: 1.2×");
        await hand.Click(s.Double);
        Check(O().Speed == 2 && s.Double.Classes.Contains("lined"), "D3 [V] 2×, the button stands out");
        await hand.Click(s.Double);
        Check(O().Speed == 1 && !s.Double.Classes.Contains("lined"), "D3 again: 1×");
        Point mid = new(s.Faster.Bounds.Width / 2, s.Faster.Bounds.Height / 2);
        await hand.Down(s.Faster, mid);
        await Task.Delay(300);
        double early = O().Speed;
        await Task.Delay(600);
        await hand.Up(s.Faster, mid);
        double late = O().Speed;
        await Task.Delay(300);
        Check(early <= 1.11 && late >= 1.3 && O().Speed == late, $"D2 held, it keeps going after a moment and stops when let go ({early} → {late})");
        for (int i = 0; i < 40; i++) s.Faster.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Check(O().Speed == 4, "D1 4× at the most");
        for (int i = 0; i < 60; i++) s.Slower.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Check(O().Speed == 0.2, "D1 0.2× at the least");
        await hand.Click(s.Reset);

        // D4: how it plays, and what the preview does with it
        await Until(() => w.StateForChecks.DraftOn, 8000);
        await hand.Click(w.LoopForChecks[1]);
        Check(O().Play == MovingPlay.ThereAndBack && w.LoopForChecks[1].Classes.Contains("chosen"), "D4 back and forth");
        await Until(() => w.StageForChecks.Frames is { } f && f.Times.Length > 2 && f.Times[^1] <= f.Times[f.Count / 2], 8000);
        var times = w.StageForChecks.Frames!.Times;
        Check(times[^1] < times[times.Length / 2] && times[0] < times[times.Length / 2], "E3 the preview goes there and back");
        await hand.Click(w.LoopForChecks[2]);
        Check(O().Play == MovingPlay.Backward && await Until(() => w.StageForChecks.Frames is { } f && f.Times[0] > f.Times[^1], 8000), "D4 E3 backward, in the preview too");
        await hand.Click(w.LoopForChecks[0]);
        Check(O().Play == MovingPlay.Forward && await Until(() => w.StageForChecks.Frames is { } f && f.Times[0] < f.Times[^1], 8000), "D4 E3 loop");
        await hand.Click(s.Double);
        Check(await Until(() => w.StageForChecks.Frames is { } f && Math.Abs(f.Total - 1000) < 60, 8000), $"E3 2×: the preview takes half the time ({N(w.StageForChecks.Frames!.Total)} ms)");
        await hand.Click(s.Double);
        await Until(() => w.StageForChecks.Frames is { } f && f.Total > 1900, 8000);

        // D5: the smooth loop
        var (sound, blendOn, limitOn, flipX, flipY) = w.BoxesForChecks;
        var n = w.NumbersForChecks;
        // It is on at first; off, the preview is half a second longer, and on again as much shorter.
        int count = w.StageForChecks.Frames!.Count;
        Check(O().Blend == 0.5 && blendOn.IsChecked == true, "D5 the smooth loop is on at first: half a second");
        await Press(hand, blendOn);
        Check(O().Blend == 0 && await Until(() => w.StageForChecks.Frames!.Count > count + 5, 8000), $"D5 E3 off: the preview is longer ({count} → {w.StageForChecks.Frames!.Count})");
        count = w.StageForChecks.Frames!.Count;
        await Press(hand, blendOn);
        Check(O().Blend == 0.5 && await Until(() => w.StageForChecks.Frames!.Count < count - 5, 8000), $"D5 E3 the smooth loop: half a second, the preview is as much shorter ({count} → {w.StageForChecks.Frames!.Count})");
        await Press(hand, n.Blend.More);
        Check(Same(O().Blend, 0.6, 0.001), "D5 [+] a tenth: " + O().Blend);
        await TypeInto(hand, n.Blend.Box, "0.04");
        Check(Same(O().Blend, 0.04, 0.001), "D5 0.01 at the least can be typed: " + O().Blend);
        await TypeInto(hand, n.Blend.Box, "0.001");
        Check(Same(O().Blend, 0.01, 0.0001), "D5 less becomes 0.01: " + O().Blend);
        await Press(hand, blendOn);
        Check(O().Blend == 0, "D5 and off");

        // D6, D8, D10: the pictures a second
        var rate = w.RateForChecks;
        await Pick(hand, w, rate.Presets, "15");
        Check(O().Rate == 15 && rate.Box.Text == "15" && menuWords.SequenceEqual(["10", "12", "15", "20", "24", "30 ✓", "|", "원본대로"]), "D6 ▾: " + string.Join(" ", menuWords));
        await TypeInto(hand, rate.Box, "45");
        Check(O().Rate == 30 && Clean(rate.Note.Text) == "1초에 30장으로 맞췄어요." && rate.Settings.IsVisible, "D8 too many: " + rate.Note.Text);
        await Press(hand, rate.Settings);
        Check(await Until(() => OptionsWindow.OpenForChecks != null, 4000), "D8 [open settings] opens the options");
        await Settle(OptionsWindow.OpenForChecks!, 150);
        Check(OptionsWindow.OpenForChecks!.ScrollerForChecks.Offset.Y > 100, "D8 at that very setting");
        AppState.Change(AppSettings.MovingHighRate, "1");
        Place(OptionsWindow.OpenForChecks!, 900, 700);
        var page = OptionsWindow.OpenForChecks!.PageForChecks();
        OptionsWindow.OpenForChecks!.Close();
        await TypeInto(hand, rate.Box, "60");
        Check(O().Rate == 60 && !rate.Settings.IsVisible, "G5 with the high rates on, 60 can be typed");
        await Pick(hand, w, rate.Presets, "원본대로");
        Check(O().RateOriginal && rate.Box.Text == "30" && rate.Original.IsVisible && Clean(rate.Original.Text) == "원본대로", "D6 as the original: 30");
        Check(menuWords.SequenceEqual(["10", "12", "15", "20", "24", "30", "50", "60 ✓", "|", "원본대로"]), "G5 D6 ▾ has 50 and 60 too: " + string.Join(" ", menuWords));
        await TypeInto(hand, rate.Box, "60");
        await Choose(hand, w.CombosForChecks.Format, 0);
        Check(O().Format == "gif" && w.EffectiveForChecks.Rate == 50 && Clean(rate.Note.Text).Contains("50장까지만"), "D10 a GIF: 50 at the most, and it is said: " + rate.Note.Text);
        await Choose(hand, w.CombosForChecks.Format, 1);
        AppState.Change(AppSettings.MovingHighRate, "0");
        await TypeInto(hand, rate.Box, "abc");
        Check(rate.Box.Text != "abc", "D6 letters are not a number: " + rate.Box.Text);
        await TypeInto(hand, rate.Box, "24");
        rate.Box.Focus();
        await hand.Wheel(rate.Box, new Point(10, 10), 1);
        Check(O().Rate == 25, "D6 the wheel in the box: one more");
        await hand.Key(0x1B);

        // D7, D8, D9: the size
        var side = w.SideNumberForChecks;
        Check(Clean(side.Name.Text) == "가로 크기", "D7 a wide one's size is its width");
        Check(!side.Smaller.IsVisible, "D9 1280 of 1280: nothing is said");
        await Pick(hand, w, side.Presets, "720");
        Check(O().Side == 720 && menuWords.SequenceEqual(["480", "640", "720", "960", "1280 ✓", "|", "원본 크기"]), "D7 ▾: " + string.Join(" ", menuWords));
        await TypeInto(hand, side.Box, "2000");
        Check(O().Side == 1280 && Clean(side.Note.Text) == "1280px로 맞췄어요." && side.Settings.IsVisible, "D8 too big: " + side.Note.Text);
        AppState.Change(AppSettings.MovingLargeSide, "1");
        await TypeInto(hand, side.Box, "1920");
        Check(O().Side == 1920 && side.Smaller.IsVisible && Clean(side.Smaller.Text) == "원본에서 자른 부분이 1280px라서 1280px로 만들어요.", "G6 D9 " + side.Smaller.Text);
        await Pick(hand, w, side.Presets, "원본 크기");
        Check(O().SideOriginal && side.Box.Text == "1280" && Clean(side.Original.Text) == "원본 크기" && menuWords.Contains("3840"), "D7 the original's size: " + string.Join(" ", menuWords));
        AppState.Change(AppSettings.MovingLargeSide, "0");
        await TypeInto(hand, side.Box, "100");
        Check(O().Side == MovingOptions.SmallestSide, "D7 240 at the least: " + O().Side);
        await TypeInto(hand, side.Box, "640");

        // D11: the quality
        var (quality, format) = w.CombosForChecks;
        Check((quality.ItemsSource as string[])!.SequenceEqual(["높게", "보통", "낮게"]), "D11 high, normal, low");
        await Choose(hand, quality, 1);
        Check(O().Quality == 75 && n.Quality.Box.Text == "75", "D11 normal fills in 75");
        await TypeInto(hand, n.Quality.Box, "33");
        Check(O().Quality == 33 && quality.SelectedIndex == 2, "D11 a number typed is its own: 33");
        await Press(hand, n.Quality.More);
        Check(O().Quality == 35, "D11 [+] goes to the next five: " + O().Quality);
        await Choose(hand, quality, 0);
        Check(O().Quality == 90, "D11 high fills in 90");

        // D12, D13: the file and the sound
        Check(!sound.IsVisible, "D13 a webp has no sound to put in");
        Check((format.ItemsSource as string[])!.SequenceEqual(["GIF · 어디서나 움직여요 · 용량이 커요", "WebP · 색이 곱고 용량이 작아요 · 안 되는 곳도 있어요", "MP4 · 용량이 가장 작고 선명해요 · 동영상으로 올라가요"]), "D12 what each file is like");
        await Choose(hand, format, 2);
        Check(O().Format == "mp4" && sound.IsVisible && sound.IsEnabled && sound.IsChecked == true && w.SoundNoteForChecks.Length > 0, "D13 an mp4 has: " + w.SoundNoteForChecks);
        await Press(hand, sound);
        Check(!O().Sound, "D13 the sound is taken out");
        await Press(hand, sound);
        await Press(hand, w.LoopForChecks[1]);
        Check(!sound.IsEnabled && Clean(w.SoundNoteForChecks) == "소리는 재생 방식이 [반복]일 때만 들어가요.", "D13 not back and forth, and why: " + w.SoundNoteForChecks);
        await Press(hand, w.LoopForChecks[0]);
        await TypeInto(hand, n.Hold.Box, "1");
        Check(sound.IsEnabled && O().TakesSound && !w.SoundNoteForChecks.Contains("끝에서 멈춤"), "D13 with a pause at the end too, as in the old app: " + w.SoundNoteForChecks);

        // D17: how many times, and a pause
        Check(O().Hold == 1 && await Until(() => w.StageForChecks.Frames is { } f && f.Delays[^1] > 900, 8000), "D17 E3 a pause at the end, in the preview too");
        await Press(hand, n.Hold.Less);
        Check(O().Hold == 0.5, "D17 [−] half a second");
        await Press(hand, n.Hold.Less);
        Check(O().Hold == 0 && sound.IsEnabled, "D17 none, and the sound is back");
        await Press(hand, n.Plays.More); await Press(hand, n.Plays.More);
        Check(O().Plays == 2, "D17 plays twice");
        await TypeInto(hand, n.Plays.Box, "0");
        Check(O().Plays == 0, "D17 0: for ever");
        await TypeInto(hand, n.Hold.Box, "99");
        Check(O().Hold == 30, "D17 30 s at the most");
        await TypeInto(hand, n.Hold.Box, "0");
        await Choose(hand, format, 1);

        // D18: the size to stay under (and the one in the options, N3)
        await TypeInto(hand, n.Limit.Box, "3");
        Check(O().LimitMb == 3 && limitOn.IsChecked == true, "D18 a size typed ticks the box");
        Check(w.SummaryForChecks.Contains("3.0MB"), "D26 the summary says it: " + w.SummaryForChecks);
        await Press(hand, limitOn);
        Check(O().LimitMb == 0, "D18 unticked: none");
        await Press(hand, limitOn);
        Check(O().LimitMb == 3, "D18 ticked again: the same size");
        await Press(hand, n.Limit.More);
        Check(O().LimitMb == 3.5, "D18 [+] half a megabyte");
        AppState.Change(AppSettings.MovingLimit, 8.0);
        Check(O().LimitMb == 3.5, "N3 the options' size does not change the one typed here");
        await TypeInto(hand, n.Limit.Box, "");
        Check(O().LimitMb == 8 && w.LimitForChecks.Note == "설정에서 정한 용량이에요", "N3 left empty: the options' — " + w.LimitForChecks.Note);
        AppState.Change(AppSettings.MovingLimit, 0.0);
        Check(O().LimitMb == 0, "N3 and it follows the options");

        // D15: the flips
        await Press(hand, flipX);
        Check(O().FlipX && w.StageForChecks.FlippedForChecks == (true, false), "D15 E3 left and right, in the preview at once");
        await Press(hand, flipY);
        Check(O().FlipY && w.StageForChecks.FlippedForChecks == (true, true), "D15 up and down");
        await Press(hand, flipX); await Press(hand, flipY);
        Check(!O().FlipX && !O().FlipY && w.StageForChecks.FlippedForChecks == (false, false), "D15 and back");

        // D14, D27
        await Press(hand, w.ButtonsForChecks.Explain);
        Check(await Until(() => OptionsWindow.OpenForChecks != null, 4000), "D14 [what do these mean]");
        OptionsWindow.OpenForChecks?.Close();
        await Settle(w, 100);
        await Close(w);

        // D28, N14: the last values are there the next time, the speed and the play style are fresh
        w = await Window("tall.mp4", 3000);
        Check(O2(w).Rate == 25 && O2(w).Side == 640 && O2(w).Quality == 90 && O2(w).Format == "webp" && O2(w).Speed == 1 && O2(w).Play == MovingPlay.Forward && O2(w).Text == "", $"D28 N14 the next window starts with the last values: {O2(w).Rate} {O2(w).Side}");
        Check(Clean(w.SideNumberForChecks.Name.Text) == "세로 크기", "D7 a tall one's size is its height");
        await Close(w);
        await End();
        static MovingOptions O2(MovingPane w) => w.OptionsForChecks;
    }

    public static async Task Look() {
        Say("== the text, the adjustments and the crop under the mouse ==");
        await Open(AppSettings.LanguageKorean);
        var w = await Window("wide.mp4", 3000);
        var hand = new Hand(w);
        var n = w.NumbersForChecks;
        var mark = w.StageForChecks.Text;
        MovingOptions O() => w.OptionsForChecks;

        // D19–D22: the text
        await Press(hand, w.TextForChecks);
        await hand.Type("강아지 산책");
        Check(O().Text == "강아지 산책", "D19 typed: " + O().Text);
        Check(await Until(() => mark.BoxForChecks.Width > 20, 4000), "D21 it shows on the preview");
        hand.KeyDown(0x20); hand.KeyUp(0x20);
        Check(!w.StateForChecks.Held, "C8 Space is the text's while typing");
        await hand.Key(0x0D);
        await hand.Type("두 번째 줄");
        Check(O().Text.Replace("\r\n", "\n").Replace("\r", "\n") == "강아지 산책\n두 번째 줄", "N4 Enter begins another line: " + O().Text.Replace("\r", "\\r").Replace("\n", "\\n"));
        await hand.Key(0x1B);
        Check(w.IsVisible && !w.TextForChecks.IsFocused, "D19 Esc only leaves the box");
        await Until(() => mark.BoxForChecks.Height > 20, 4000);
        var box = mark.BoxForChecks;
        Check(mark.Cursor?.ToString() == new Cursor(StandardCursorType.SizeAll).ToString() && Clean(ToolTip.GetTip(mark)).Length > 5, "D21 over it: the four arrows, and a word about dragging");
        bool held = w.StateForChecks.Held;
        var to = new Point(mark.Bounds.Width * 0.3, mark.Bounds.Height * 0.25);
        await hand.Pull(mark, box.Center, to);
        Check(Same(O().TextX, 0.3, 0.02) && Same(O().TextY, 0.25, 0.02) && n.X.Box.Text == "30" && w.StateForChecks.Held == held, $"D21 dragged: {O().TextX} {O().TextY}, the numbers follow ({n.X.Box.Text} {n.Y.Box.Text}), the preview is not paused");
        await hand.Pull(mark, mark.BoxForChecks.Center, new Point(mark.Bounds.Width + 200, mark.Bounds.Height + 200));
        box = mark.BoxForChecks;
        Check(box.Right <= mark.Bounds.Width + 0.5 && box.Bottom <= mark.Bounds.Height + 0.5, $"D21 never outside the picture ({N(box.Right)} of {N(mark.Bounds.Width)}, {N(box.Bottom)} of {N(mark.Bounds.Height)})");
        await TypeInto(hand, n.X.Box, "50");
        await TypeInto(hand, n.Y.Box, "88");
        Check(O().TextX == 0.5 && O().TextY == 0.88, "D20 the exact place typed");
        await Press(hand, n.X.More);
        Check(Same(O().TextX, 0.55, 0.001), "D20 [+] five");
        double tall = mark.BoxForChecks.Height;
        await TypeInto(hand, n.TextSize.Box, "16");
        Check(O().TextSize == 16 && await Until(() => mark.BoxForChecks.Height > tall * 1.6, 4000), $"D22 twice the size ({N(tall)} → {N(mark.BoxForChecks.Height)})");
        await TypeInto(hand, n.TextSize.Box, "8");

        // D23: the text style
        var style = w.StyleForChecks;
        Check(Clean(style.OpenerForChecks.Content).StartsWith("글자 꾸미기"), "D23 " + Clean(style.OpenerForChecks.Content));
        await Press(hand, style.OpenerForChecks);
        Check(Clean(style.OpenerForChecks.Content).EndsWith("▴"), "D23 unfolded");
        await Until(() => style.FontsForChecks.ItemCount > 6, 15000);
        Check((style.FontsForChecks.ItemsSource as System.Collections.IEnumerable)!.Cast<object>().Take(4).Select(o => o.ToString()).Count() == 4, $"D23 fonts: {style.FontsForChecks.ItemCount}, first " + string.Join(", ", (style.FontsForChecks.ItemsSource as System.Collections.IEnumerable)!.Cast<object>().Take(5)));
        await Press(hand, style.LooksForChecks[1]);
        Check(O().TextColor == 0xFFFFE14D && O().Edge == 8 && !O().Band, "D23 yellow, black edge");
        await Press(hand, style.LooksForChecks[2]);
        Check(O().Band && O().TextColor == 0xFFFFFFFF && O().BandStrength == 60 && style.BandForChecks.Rows.IsVisible, "D23 on a dark band");
        await Press(hand, style.LooksForChecks[0]);
        Check(!O().Band && !style.BandForChecks.Rows.IsVisible, "D23 white, black edge");
        await Choose(hand, style.FontsForChecks, 1);
        string first = O().Font;
        Check(first.Length > 0, "D23 one of our own fonts: " + first + ", " + style.FontNoteForChecks);
        Say("      " + string.Join(", ", (style.FontsForChecks.ItemsSource as System.Collections.IEnumerable)!.Cast<object>().Select(o => o.ToString()).Where((n, i) => i % 12 == 4 || n!.StartsWith("Arial"))));
        int own = 0;
        var items = (style.FontsForChecks.ItemsSource as System.Collections.IEnumerable)!.Cast<object>().ToList();
        for (int i = 0; i < items.Count && own == 0; i++) if (Clean(items[i].ToString()) == "Arial (한글 없음)") own = i;
        if (own > 0) {
            style.FontsForChecks.SelectedIndex = own;
            Check(O().Font.StartsWith("sys:Arial;") && style.FontNoteForChecks == "이 글꼴에는 한글이 없어서 한글이 빈 네모로 나와요.", "D23 a font without Korean says so: " + style.FontNoteForChecks);
        } else Say("      (Arial is not on this computer)");
        int korean = items.FindIndex(i => i.ToString() == "맑은 고딕" || i.ToString() == "Malgun Gothic");
        if (korean > 0) { style.FontsForChecks.SelectedIndex = korean; Check(O().Font.StartsWith("sys:") && style.FontNoteForChecks.StartsWith("내 컴퓨터에 깔린 글꼴이에요."), "D23 one of this computer's fonts: " + O().Font); }
        style.FontsForChecks.SelectedIndex = 0;
        var colors = style.ColorsForChecks;
        await Press(hand, colors.Letters.ChipsForChecks[3].Chip);
        Check(O().TextColor == 0xFFFF4D4D, "D23 red letters");
        await Press(hand, colors.Edges.ChipsForChecks[0].Chip);
        Check(O().EdgeColor == 0xFFFFFFFF, "D23 a white edge");
        style.PickForChecks = now => 0xFF123456;
        await Press(hand, colors.Letters.Children.OfType<Button>().Single());
        Check(O().TextColor == 0xFF123456 && colors.Letters.Color == 0xFF123456, "D23 [other color…]: Windows' own window");
        style.PickForChecks = _ => null;
        await Press(hand, colors.Letters.Children.OfType<Button>().Single());
        Check(O().TextColor == 0xFF123456, "D23 cancelled: nothing changes");
        style.PickForChecks = null;
        await TypeInto(hand, style.BandForChecks.Edge.Box, "0");
        Check(O().Edge == 0, "D23 no edge");
        await TypeInto(hand, style.BandForChecks.Edge.Box, "12");
        await Press(hand, style.BandForChecks.Band);
        Check(O().Band && style.BandForChecks.Rows.IsVisible, "D23 a band");
        await TypeInto(hand, style.BandForChecks.Strength.Box, "85");
        await Press(hand, colors.Bands.ChipsForChecks[6].Chip);
        Check(O().BandStrength == 85 && O().BandColor == 0xFF4DB8FF, "D23 its color and how solid it is");
        await Settle(w, 250);
        await Snap(w, "moving-look-style");
        await Press(hand, style.OpenerForChecks);
        await Press(hand, w.TextForChecks);
        w.TextForChecks.SelectAll();
        await hand.Key(0x2E, true);
        await hand.Key(0x1B);
        Check(O().Text == "" && await Until(() => mark.BoxForChecks.Width == 0, 4000), "D19 emptied: no text");

        // D24: the adjustments
        var fold = w.AdjustForChecks;
        await Press(hand, fold.OpenerForChecks);
        Check(fold.IsOpen && !w.HintBarForChecks.IsVisible, "D24 A13 unfolded; the hints step aside");
        var rows = fold.RowsForChecks.RowsForChecks;
        Check(rows.Length == 5 && fold.RowsForChecks.HintForChecks == "줄을 누르고 ←/→를 꾹 눌러요.", "D24 five lines: " + fold.RowsForChecks.HintForChecks);
        await Press(hand, rows[0].NameForChecks);
        Check(rows[0].IsFocused && fold.RowsForChecks.HintForChecks.StartsWith("←/→를 꾹 누르거나"), "D24 a press on a line chooses it: " + fold.RowsForChecks.HintForChecks);
        double start = w.ModelForChecks.End;
        await hand.Right();
        Check(rows[0].Value == 1 && w.ModelForChecks.End == start, "D24 → one more (and the part stays)");
        hand.KeyDown(0x27, true);
        await Task.Delay(900);
        for (int i = 0; i < 4; i++) hand.KeyDown(0x27, true);   // (Windows repeats the key)
        hand.KeyUp(0x27, true);
        await Task.Delay(120);
        int after = rows[0].Value;
        await Task.Delay(200);
        Check(after > 8 && rows[0].Value == after, $"D24 held, it runs, and stops when let go (1 → {after})");
        Check(Light.Level(w.LookForChecks.Brightness) == after, "D24 and it is put on the GIF");
        await hand.Wheel(rows[0], new Point(20, 8), 1);
        await Task.Delay(120);
        Check(rows[0].Value == after + 1, "D24 the wheel: one more");
        await hand.Down_();
        Check(rows[1].IsFocused, "D24 ↓ the next line");
        await hand.Left(); await Task.Delay(120);
        Check(w.LookForChecks.Contrast == -1, "D24 contrast −1");
        await hand.Up();
        Check(rows[0].IsFocused, "D24 ↑ the line before");
        await hand.DoubleClick(rows[0].NameForChecks);
        await Task.Delay(150);
        Check(rows[0].Value == 0, "D24 a double press on the name: 0");
        await TypeInto(hand, rows[2].BoxForChecks, "37");
        Check(w.LookForChecks.Saturation == 37, "D24 a number typed");
        await Hand.Apart();
        await hand.Pull(rows[3].SliderForChecks, new Point(rows[3].SliderForChecks.Bounds.Width / 2, rows[3].SliderForChecks.Bounds.Height / 2), new Point(rows[3].SliderForChecks.Bounds.Width * 0.75, rows[3].SliderForChecks.Bounds.Height / 2));
        await Task.Delay(200);
        Check(w.LookForChecks.Temperature > 20, "D24 the slider dragged: " + w.LookForChecks.Temperature);
        Check(await Until(() => w.StateForChecks.DraftOn, 8000), "E3 the preview shows it");
        await Press(hand, fold.ResetForChecks);
        Check(w.LookForChecks.IsIdentity && Clean(fold.ResetForChecks.Content) == "되돌리기", "D24 [reset]: all 0, and it offers to go back");
        await Press(hand, fold.ResetForChecks);
        Check(w.LookForChecks.Saturation == 37 && w.LookForChecks.Contrast == -1, "D24 pressed again: back");
        await Press(hand, fold.AutoForChecks);
        Check(await Until(() => Said(fold.AutoForChecks).StartsWith("자동 보정 되돌리기") || fold.NoteForChecks.Length > 0, 5000), "D24 [auto]: " + w.LookForChecks + " " + fold.NoteForChecks);
        await Press(hand, fold.AutoForChecks);
        Check(await Until(() => w.LookForChecks.Saturation == 37 && fold.NoteForChecks == "자동 보정 전으로 되돌렸어요.", 3000), "D24 pressed again: as it was before: " + fold.NoteForChecks);
        string light = fold.StyleWordsForChecks;
        await Press(hand, fold.StyleForChecks);
        Check(fold.StyleWordsForChecks != light, $"D24 the brightness type: {light} → {fold.StyleWordsForChecks}");
        await Press(hand, rows[0].NameForChecks);
        await hand.Key(0x1B);
        Check(!rows[0].IsKeyboardFocusWithin && w.IsVisible, "D24 Esc leaves the line, not the window");
        await Press(hand, fold.OpenerForChecks);
        Check(!fold.IsOpen && Clean(fold.OpenerForChecks.Content).Contains("대비 -1") && Clean(fold.OpenerForChecks.Content).Contains("외 1"), "D24 folded, the button says what is changed: " + Clean(fold.OpenerForChecks.Content));
        w.TakeKeys();

        // D25: the adjust keys
        await hand.Key(0x51);
        Check(w.LookForChecks.IsIdentity, "D25 Q: everything back to normal");
        int step = AppState.Settings.Get(AppSettings.BrightnessStep);
        foreach (var (key, name, read, want) in new (int, string, Func<int>, int)[] {
            (0x45, "E brighter", () => Light.Level(w.LookForChecks.Brightness), step), (0x57, "W darker", () => Light.Level(w.LookForChecks.Brightness), 0),
            (0x54, "T more contrast", () => w.LookForChecks.Contrast, step), (0x52, "R less contrast", () => w.LookForChecks.Contrast, 0),
            (0x55, "U more saturation", () => w.LookForChecks.Saturation, step), (0x59, "Y less saturation", () => w.LookForChecks.Saturation, 0),
            (0x4F, "O warmer", () => w.LookForChecks.Temperature, step), (0x49, "I cooler", () => w.LookForChecks.Temperature, 0) }) {
            await Task.Delay(260);
            await hand.Key(key);
            Check(read() == want, $"D25 {name}: {read()}");
        }
        int lost = 0;
        for (int i = 0; i < 80; i++) {
            int before = w.LookForChecks.Contrast, want = i % 2 == 0 ? before + step : before - step;
            await Task.Delay(i % 7 * 45);
            string focus = w.Shell!.FocusManager?.GetFocusedElement()?.ToString() ?? "";
            await hand.Key(i % 2 == 0 ? 0x54 : 0x52);
            if (w.LookForChecks.Contrast != want) { lost++; Say($"      press {i}: {before} → {w.LookForChecks.Contrast}, wanted {want}; the keyboard was on {focus}, now {w.Shell!.FocusManager?.GetFocusedElement()}"); }
        }
        Check(lost == 0, $"D25 eighty presses, every one counts ({lost} did not)");
        light = fold.StyleWordsForChecks;
        await hand.Key(0x34);
        Check(fold.StyleWordsForChecks != light, "D25 4: the brightness type");
        using (hand.With(KeyModifiers.Control)) await hand.Key(0x52);
        Check(w.LookForChecks.Sharpness == 40, "D25 Ctrl+R: sharpen");
        using (hand.With(KeyModifiers.Control)) await hand.Key(0x52);
        Check(w.LookForChecks.Sharpness == 0, "D25 and off");
        await hand.Key(0xBB);
        Check(await Until(() => !w.LookForChecks.IsIdentity || fold.NoteForChecks.Length > 0, 4000), "D25 =: auto: " + w.LookForChecks);
        await hand.Key(0x51);

        // D16, N1: the crop
        await Press(hand, w.CropButton);
        Check(w.CropFrameForChecks != null && await Until(() => w.CropReadyForChecks, 8000), "D16 the scene whole, with a frame");
        await Settle(w, 100);
        var surface = w.CropSurfaceForChecks!;
        var frame = w.CropFrameForChecks!;
        Check(w.StateForChecks.Held, "D16 the preview waits");
        var buttons = w.CropBar!.Children.OfType<Button>().Select(b => Clean(b.Content)).ToArray();
        Say("      " + string.Join("  ", buttons));
        Check(w.CropBar!.Children.OfType<TextBlock>().Any(t => Clean(t.Text).Contains("칸")), "D16 how much of its cell it fills: " + Clean(w.CropBar!.Children.OfType<TextBlock>().First().Text));
        await hand.Click(w.CropBar!.Children.OfType<Button>().First(b => Clean(b.Content) == "9:16"));
        Check(Same(frame.Aspect, 9 / 16.0, 0.01), "N1 9:16: " + N(frame.Aspect));
        Check(w.CropBoxesForChecks.Across.Text + ":" + w.CropBoxesForChecks.Tall.Text == "9:16", "D16 the numbers follow: " + w.CropBoxesForChecks.Across.Text + ":" + w.CropBoxesForChecks.Tall.Text);
        var f = frame.Frame;
        await hand.Pull(surface, new Point(f.X + f.Width, f.Y + f.Height / 2), new Point(f.X + f.Width + 60, f.Y + f.Height / 2));
        Check(frame.Aspect > 9 / 16.0 + 0.05, $"D16 an edge dragged: {N(frame.Aspect)}");
        double beforeX = frame.Fraction.X;
        await hand.Wheel(surface, new Point(f.X + f.Width / 2, f.Y + f.Height / 2), 2);
        var narrower = frame.Fraction;
        await hand.Pull(surface, new Point(f.X + f.Width / 2, f.Y + f.Height / 2), new Point(f.X + f.Width / 2 - 40, f.Y + f.Height / 2));
        Check(frame.Fraction != narrower, $"D16 the wheel and a drag inside move and size it ({narrower} → {frame.Fraction})");
        await hand.Click(w.CropKeepForChecks!);
        double kept = frame.Aspect;
        f = frame.Frame;
        await hand.Pull(surface, new Point(f.X + f.Width, f.Y + f.Height), new Point(f.X + f.Width - 30, f.Y + f.Height - 10));
        Check(Same(frame.Aspect, kept, 0.01), "D16 [keep the shape]: a corner dragged keeps it");
        w.CropKeepForChecks!.IsChecked = false;
        await TypeInto(hand, w.CropBoxesForChecks.Across, "4", enter: false);
        await TypeInto(hand, w.CropBoxesForChecks.Tall, "3");
        Check(Same(frame.Aspect, 4 / 3.0, 0.01), "D16 the shape typed: 4:3");
        await Snap(w, "moving-look-crop");
        await hand.Key(0x1B);
        Check(w.CropFrameForChecks == null && w.IsVisible && w.CutForChecks.Crop == CropFraction.Whole && !w.StateForChecks.Held, "D16 Esc closes only the frame; nothing is cut and it plays on");
        await Press(hand, w.CropButton);
        await Until(() => w.CropReadyForChecks, 8000);
        await Settle(w, 60);
        await hand.Click(w.CropBar!.Children.OfType<Button>().First(b => Clean(b.Content) == "1:1"));
        w.CropSurfaceForChecks!.Focus();
        await hand.Key(0x0D);
        Check(w.CropFrameForChecks == null && Same(w.CutForChecks.Crop.Width * 1280, w.CutForChecks.Crop.Height * 720, 4), "D16 Enter cuts it there: " + w.CutForChecks.Crop);
        Check(await Until(() => w.StateForChecks.DraftOn && Same(w.FrameBoxForChecks.Width, w.FrameBoxForChecks.Height, 3), 8000) && Same(w.StripForChecks.Aspect, 1, 0.02), "A9 B1 the preview and the strip take its shape");
        Check(Clean(w.SideNumberForChecks.Name.Text) == "세로 크기", "D7 the size's name follows the shape");
        await Press(hand, w.CropButton);
        await Until(() => w.CropReadyForChecks, 8000);
        await Press(hand, w.CropNoneForChecks!);
        await Press(hand, w.CropUseForChecks!);
        Check(w.CutForChecks.Crop == CropFraction.Whole, "D16 [no crop], [crop here]");
        await Press(hand, w.CropButton);
        await Until(() => w.CropReadyForChecks, 8000);
        await Press(hand, w.CropCancelForChecks!);
        Check(w.CropFrameForChecks == null, "D16 [cancel]");

        // A7: the column folded
        var b2 = w.ButtonsForChecks;
        double wideBefore = w.FrameBoxForChecks.Width;
        if (b2.Fold.IsEffectivelyVisible) {
            await Press(hand, b2.Fold);
            await Settle(w, 100);
            Check(w.ArrangedForChecks.Folded && !w.SideForChecks.IsEffectivelyVisible && w.FrameBoxForChecks.Width >= wideBefore, $"A7 the column folded: the preview has the room ({N(wideBefore)} → {N(w.FrameBoxForChecks.Width)})");
            await Press(hand, b2.Fold);
            await Settle(w, 100);
            Check(!w.ArrangedForChecks.Folded && w.SideForChecks.IsEffectivelyVisible, "A7 and back");
        } else Fail("A7 there is no fold button");
        await Close(w);

        // A8: a narrow window
        w = await Window("wide.mp4", 3000, 640, 663);
        hand = new Hand(w);
        Check(w.ArrangedForChecks.Folded && w.CompactForChecks.Length > 0, "A5 a narrow window: the choices folded away, one line about the preview: " + w.CompactForChecks);
        await Press(hand, w.ButtonsForChecks.Fold);
        await Settle(w, 100);
        Check(!w.ArrangedForChecks.Folded && Clean(w.ButtonsForChecks.Fold.Content).StartsWith("▸"), "A8 [settings] unfolds them");
        await Snap(w, "moving-look-more");
        await Press(hand, w.AdjustForChecks.OpenerForChecks);
        await Settle(w, 100);
        Check(w.AdjustForChecks.IsOpen, "A8 the adjustments in a narrow window");
        await Snap(w, "moving-look-more-adjust");
        await Press(hand, w.AdjustForChecks.OpenerForChecks);
        await Press(hand, w.ButtonsForChecks.Fold);
        Check(w.ArrangedForChecks.Folded, "A8 and folds");
        await Close(w);
        await End();
    }
}
