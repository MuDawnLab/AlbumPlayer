using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Settings and guide: that no setting and no shortcut is missing, that the keys, the numbers and the skips do what they
/// say, and pictures of every chapter at the sizes the person uses. No records behind it: nothing is saved anywhere.
/// </summary>
public static partial class OptionsCheck {
    static SettingsSnapshot Start(bool korean) => SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight)
        .With(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish).With(AppSettings.UncoveredRange, AppSettings.UncoveredComputer).With(AppSettings.SkipCount, 10);

    static IEnumerable<T> All<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>();
    static string Says(TextBlock t) => (t.Text ?? "").Replace("⁠", "");
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    public static async Task Run(bool playbackOnly = false, bool sharingOnly = false, bool layoutOnly = false) {
        Say("== guide and options ==");
        try {
            foreach (bool korean in new[] { true, false }) {
                AppState.UseForChecks(Start(korean));
                var clock = Stopwatch.StartNew();
                var window = new OptionsWindow();
                double made = clock.Elapsed.TotalMilliseconds;
                Place(window, 1280, 672);
                window.Show();
                await Settle(window, 500);
                Say($"      {(korean ? "Korean" : "English")}: made in {made:F0} ms");
                if (korean && !playbackOnly) {
                    Counts(window);
                    await Navigation(window);
                }
                var sizes = new[] { (1280, 672), (1138, 663), (960, 672) };
                if (layoutOnly) sizes = [(600, 480), .. sizes];
                foreach (var (width, height) in sizes) {
                    window.Width = width;
                    window.Height = height;
                    await Settle(window, 150);
                    foreach (string id in window.SectionIds) {
                        if (playbackOnly && id != "math.video") continue;
                        if (sharingOnly && id is not ("share" or "save.place" or "save.show")) continue;
                        clock.Restart();
                        window.Go(id, null);
                        double went = clock.Elapsed.TotalMilliseconds;
                        window.UpdateLayout();
                        double laid = clock.Elapsed.TotalMilliseconds;
                        var page = window.PageForChecks();
                        Cut(window, page, $"{(korean ? "ko" : "en")} {width} {id}");
                        if (width == 1280 && korean) Say($"      {id,-10} {went,5:F0} ms, laid out {laid,5:F0} ms, all {clock.Elapsed.TotalMilliseconds,5:F0} ms, {page.Children.Count - 1} cards");
                        if (layoutOnly && !(width == 960 && id is "keys" or "start.album" or "start.guide" or "start.ask" or "screen" or "advanced" or "ai.chat" or "browse.layout")) continue;
                        await Settle(window, 60);
                        await Snap(window, $"options-{(korean ? "ko" : "en")}-{width}-{id}");
                        // The whole page, as one picture.
                        if (!layoutOnly && width != 1138) {
                            var size = page.Bounds.Size;
                            using var picture = new RenderTargetBitmap(new PixelSize((int)size.Width + 60, (int)Math.Min(size.Height + 60, 16000)), new Vector(96, 96));
                            picture.Render(page);
#pragma warning disable CS0618
                            picture.Save(Path.Combine(OutFolder, $"optionspage-{(korean ? "ko" : "en")}-{width}-{id}.png"));
                        }
                    }
                }
                if (sharingOnly) {
                    if (korean) await Works(window);
                    window.Close();
                    continue;
                }
                if (playbackOnly) {
                    Check(window.SectionIds.Contains("math.video"), "playback formulas are available");
                    window.Close();
                    continue;
                }
                // Two long keys on many lines, and bigger text, in half a screen's width.
                var before = AppState.Settings;
                var long_ = new Dictionary<string, KeyChord>();
                var free = Enum.GetValues<KeyCode>().Where(k => Commands.CanUse(new KeyChord(k))).ToList();
                foreach (var (command, key) in Commands.Viewer.Zip(free)) { long_[command.Id] = new KeyChord(key, KeyMods.Ctrl | KeyMods.Alt | KeyMods.Shift); long_[command.Id + KeyMap.SecondMark] = new KeyChord(key, KeyMods.Alt | KeyMods.Shift); }
                foreach (int percent in new[] { 100, 150 }) {
                    AppState.UseForChecks(before.WithViewerKeys(new KeyMap(Commands.Viewer, long_)).With(AppSettings.UiScale, percent));
                    await Settle(window, 150);
                    foreach (string id in window.SectionIds) { window.Go(id, null); Cut(window, window.PageForChecks(), $"long keys {percent}% {id}"); }
                    window.Go("advanced", "keys");
                    await Settle(window, 100);
                    await Snap(window, $"options-long-{(korean ? "ko" : "en")}-{percent}");
                }
                AppState.UseForChecks(before);
                await Settle(window, 100);
                if (korean) await Works(window);
                window.Close();
                await Task.Delay(100);
            }
            Say("      pictures in " + OutFolder);
        } finally { AppState.UseForChecks(SettingsSnapshot.Empty); }
    }

    // Every setting and every command, one by one.
    static async Task Navigation(OptionsWindow window) {
        window.Width = 700;
        window.Go("large.fourk", null);
        Border LagNotice() => All<Border>(window.PageForChecks()).Single(b => Equals(b.Tag, AppSettings.LagAutoHint.Key));
        Check(!LagNotice().IsEffectivelyVisible && !AppState.Settings.Get(AppSettings.LagAutoHint), "automatic lag notices start off in the folded details");
        bool quality = AppState.Settings.Get(AppSettings.EaseWhenBusy);
        window.Go("large", AppSettings.LagAutoHint.Key);
        var choices = All<Button>(LagNotice()).Where(b => b.Classes.Contains("choice")).ToArray();
        Check(LagNotice().IsEffectivelyVisible && choices[0].Classes.Contains("chosen"), "the lag notice link reveals the disabled setting");
        await Settle(window, 150);
        await Snap(window, "settings-lag");
        Click(choices[1]);
        Check(AppState.Settings.Get(AppSettings.LagAutoHint) && AppState.Settings.Get(AppSettings.EaseWhenBusy) == quality, "enabling the notice leaves automatic playback quality alone");
        Click(choices[0]);
        Check(!AppState.Settings.Get(AppSettings.LagAutoHint) && AppState.Settings.Get(AppSettings.EaseWhenBusy) == quality, "disabling the notice leaves automatic playback quality alone");
        window.Go("subtitles", AppSettings.SubAtOnce.Key);
        Check(All<Border>(window.PageForChecks()).Any(b => Equals(b.Tag, AppSettings.SubAtOnce.Key) && b.IsEffectivelyVisible), "subtitle links reveal the nested setting");
        window.Go("shortcuts", null);
        Check(window.ChapterForChecks == "keys", "shortcuts open on the reference");
        window.Go("advanced", null);
        Check(window.ChapterForChecks == "advanced", "the change-shortcuts link still works");
        window.Go("tidy", null);
        Border HideMenu() => All<Border>(window.PageForChecks()).Single(b => Equals(b.Tag, AppSettings.ShowHideThumbnail.Key));
        Check(!HideMenu().IsEffectivelyVisible && !AppState.Settings.Get(AppSettings.ShowHideThumbnail), "the hidden-thumbnail command starts off and folded");
        var search = All<TextBox>(window).First(t => t.PlaceholderText == GuideTexts.FindHint.Now);
        search.Text = AppSettings.ShowHideThumbnail.Title.Now;
        await Settle(window, 350);
        Check(HideMenu().IsEffectivelyVisible, "search reaches folded settings");
        await Snap(window, "settings-search");
        Click(All<Button>(HideMenu()).First(b => b.Content is string s && s.Contains("정리하기")));
        await Settle(window, 200);
        Check(window.ChapterForChecks == "tidy" && HideMenu().IsEffectivelyVisible, "the search link opens the matching setting");
        await Snap(window, "settings-tidy");
        Click(All<Button>(window).First(b => b.Content is string s && s.Contains("검색 결과로")));
        await Settle(window, 200);
        Check(search.Text == AppSettings.ShowHideThumbnail.Title.Now && HideMenu().IsEffectivelyVisible, "back restores the query and the results");
        search.Text = "";
        await Settle(window, 150);
        Check(window.ChapterForChecks == "tidy", "clearing the search restores the previous chapter");
        window.Width = 1280;
    }

    static void Counts(OptionsWindow window) {
        var shown = window.SettingsForChecks.ToList();
        // Every page, with what is inside its folds too.
        var tags = new HashSet<string>();
        var texts = new HashSet<string>();
        foreach (string id in window.SectionIds) {
            window.Go(id, null);
            foreach (var control in All<Control>(window.PageForChecks())) {
                if (control.Tag is string tag) tags.Add(tag);
                if (control is TextBlock text) texts.Add(Says(text));
            }
        }
        // A formula's numbers stand under the formula with their titles, and the AI connection draws its settings step by
        // step in its own panels: those are there when the title is on a page, or when the four panels are.
        // (The AI chapter and the subtitles chapter, which holds speech to text and the translation AI.)
        var ai = AppSettings.Sections.Where(s => s.Settings.Contains(AppSettings.AiProvider) || s.Settings.Contains(AppSettings.SttProvider)).SelectMany(s => s.Settings).ToList();
        bool aiPanels = new SettingDef[] { AppSettings.AiProvider, AppSettings.SubAiProvider, AppSettings.SttProvider, AppSettings.ImgEditProvider }.All(d => tags.Contains(d.Key));
        var missing = AppSettings.All.Where(d => !shown.Contains(d) && !texts.Contains(TextRules.KeepWords(d.Title.Now).Replace("⁠", "")) && !(aiPanels && ai.Contains(d))).Select(d => d.Key).ToList();
        Check(missing.Count == 0, $"every setting is there: {AppSettings.All.Count - missing.Count} of {AppSettings.All.Count} ({shown.Distinct().Count()} as cards)" + (missing.Count > 0 ? ", missing " + string.Join(" ", missing) : ""));
        var undrawn = window.SettingIdsForChecks.Where(id => !tags.Contains(id)).ToList();
        Check(undrawn.Count == 0, "every one of them is drawn as a card" + string.Concat(undrawn.Select(u => " -" + u)));
        window.Go("advanced", null);
        var rows = All<StackPanel>(window.PageForChecks()).Where(p => p.Tag is string).Select(p => (string)p.Tag!).ToHashSet();
        var gone = Commands.Viewer.Where(c => !rows.Contains(c.Id)).Select(c => c.Id).ToList();
        Check(gone.Count == 0, $"every command has its line: {rows.Count} of {Commands.Viewer.Count}" + string.Concat(gone.Select(g => " -" + g)));
        window.Go("skip", null);
        var skips = All<StackPanel>(window.PageForChecks()).Where(p => p.Tag is string).Select(p => (string)p.Tag!).ToHashSet();
        Check(SkipSlots.Ids.All(s => skips.Contains(s.Back) && skips.Contains(s.Forward)), $"the skips have all their keys ({skips.Count})");
    }

    // Nothing sticks out of its card, nothing is cut, no text runs into another.
    static void Cut(OptionsWindow window, StackPanel page, string where) {
        var scroll = window.ScrollerForChecks;
        if (scroll.Extent.Width > scroll.Viewport.Width + 0.5) Fail($"{where}: the page is wider than its place ({scroll.Extent.Width:F0} > {scroll.Viewport.Width:F0})");
        foreach (var card in page.Children.OfType<Border>()) {
            foreach (var child in All<Control>(card).Where(c => c is TextBlock or Button or TextBox || c is Border b && (b.Classes.Contains("guidekey") || b.Classes.Contains("chip")))) {
                if (!child.IsEffectivelyVisible || child.TranslatePoint(default, card) is not { } at) continue;
                if (at.X < -0.5 || at.X + child.Bounds.Width > card.Bounds.Width + 0.5) Fail($"{where}: {Name(child)} sticks out of its card ({at.X:F0}..{at.X + child.Bounds.Width:F0} of {card.Bounds.Width:F0})");
            }
        }
        foreach (var text in All<TextBlock>(page)) {
            if (!text.IsEffectivelyVisible || text.TextLayout.TextLines.Count == 0) continue;
            if (text.Bounds.Height + 0.5 < text.TextLayout.Height) Fail($"{where}: cut in height: {Name(text)}");
            if (text.TextWrapping == TextWrapping.NoWrap && text.TextLayout.WidthIncludingTrailingWhitespace > text.Bounds.Width + 1) Fail($"{where}: cut in width: {Name(text)}");
            if (Says(text).Contains("밀리초") || text.Inlines is { } inlines && inlines.OfType<Avalonia.Controls.Documents.Run>().Any(r => (r.Text ?? "").Replace("⁠", "").Contains("밀리초"))) Fail($"{where}: says 밀리초");
        }
        // A chip is never taller than the line it is in.
        foreach (var chip in All<Border>(page).Where(b => b.Classes.Contains("chip") || b.Classes.Contains("guidekey")))
            if (chip.IsEffectivelyVisible && chip.FindAncestorOfType<TextBlock>() is { } line && chip.Bounds.Height > line.LineHeight + 0.5) Fail($"{where}: chip {chip.Bounds.Height:F1} in a line of {line.LineHeight:F0}: " + (chip.Child is TextBlock words ? Says(words) : ""));
        foreach (var keys in All<OptionsWindow.NameAndKeys>(page)) {
            var (a, b) = (keys.Children[0].Bounds, keys.Children[1].Bounds);
            if (keys.IsEffectivelyVisible && a.Deflate(0.6).Intersects(b.Deflate(0.6))) Fail($"{where}: a name runs into its keys");
        }
    }

    static string Name(Control c) => c is TextBlock t ? "\"" + (Says(t) is { Length: > 24 } s ? s[..24] : Says(t)) + "\"" : c is Button b ? "button " + (b.Content as string ?? "") : c.GetType().Name;

    static async Task Works(OptionsWindow window) {
        void Key(PhysicalKey physical, Key key, KeyModifiers mods = KeyModifiers.None, Interactive? from = null) =>
            (from ?? window).RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, PhysicalKey = physical, KeyModifiers = mods, Source = from ?? window });
        Border Card(string section, string tag) { window.Go(section, tag); return All<Border>(window.PageForChecks()).First(b => Equals(b.Tag, tag)); }
        StackPanel Row(string id) => All<StackPanel>(window.PageForChecks()).First(p => Equals(p.Tag, id));
        Button Labelled(Visual within, string label) => All<Button>(within).First(b => Equals(b.Content, label));
        Button Main(string id) => All<Button>(Row(id)).First(b => b.Classes.Contains("key"));
        KeyMap Map() => AppState.Settings.ViewerKeys();

        // D and F: the box is in seconds, the value is kept as before.
        var scene = Card("video", "sceneStep");
        var box = All<TextBox>(scene).Single();
        Check(box.Text == "0.2", "D and F: the box says 0.2 (" + box.Text + ")");
        box.Focus();
        box.Text = "0.35";
        Key(PhysicalKey.Enter, Avalonia.Input.Key.Enter, from: box);
        Check(AppState.Settings.Get(AppSettings.SceneStep) == 350, "0.35 is kept as 350");
        box.Text = "9";
        Key(PhysicalKey.Enter, Avalonia.Input.Key.Enter, from: box);
        Check(AppState.Settings.Get(AppSettings.SceneStep) == 2000 && box.Text == "2", "9 is brought to 2");
        box.Text = "0,03";
        Key(PhysicalKey.Enter, Avalonia.Input.Key.Enter, from: box);
        Check(AppState.Settings.Get(AppSettings.SceneStep) == 30, "0,03 is kept as 30");
        box.Text = "abc";
        Key(PhysicalKey.Escape, Avalonia.Input.Key.Escape, from: box);
        Check(AppState.Settings.Get(AppSettings.SceneStep) == 30 && box.Text == "0.03" && window.IsVisible, "Esc in the box puts the number back and the window stays");
        box.Focus();
        Key(PhysicalKey.F1, Avalonia.Input.Key.F1, from: box);
        Check(window.IsVisible, "F1 in the box does not close the window");
        Click(All<Button>(scene).Where(b => b.Classes.Contains("choice")).ElementAt(1));
        Check(AppState.Settings.Get(AppSettings.SceneStep) == 200 && All<Button>(scene).Where(b => b.Classes.Contains("choice")).ElementAt(1).Classes.Contains("chosen"), "a choice sets it back to 0.2");
        await Settle(window, 100);
        Check(All<TextBlock>(scene).Any(t => t.IsEffectivelyVisible && Says(t).StartsWith('✓') && Says(t).Contains("저장됐어요")), "and it says it is saved");

        // Moving under the mouse, and how long: the time shows only while it is on, and keeps its value.
        AppState.Change(AppSettings.ClipSeconds, 7);
        var hover = Card("editor", "hoverPlay");
        var noThumbnail = Card("editor", "hoverVideoSeconds");
        var duration = Card("editor", "clipSeconds");
        Check(noThumbnail.Parent is StackPanel details && details.Children.IndexOf(duration) == details.Children.IndexOf(noThumbnail) + 1 && duration.IsEffectivelyVisible, "the two hover details open together in order");
        Click(All<Button>(hover).Where(b => b.Classes.Contains("choice")).ElementAt(1));
        Check(!Card("editor", "clipSeconds").IsVisible && AppState.Settings.Get(AppSettings.ClipSeconds) == 7, "off: the time hides and keeps 7");
        await Snap(window, "options-hover-off");
        Click(All<Button>(hover).Where(b => b.Classes.Contains("choice")).ElementAt(0));
        Check(Card("editor", "clipSeconds").IsVisible, "on: it shows again");
        Click(All<Button>(Card("uncovered", "uncoveredRange")).Where(b => b.Classes.Contains("choice")).ElementAt(0));
        Check(!Card("uncovered", "uncoveredRecheck").IsVisible, "added folders only: the whole computer's settings hide");
        Click(All<Button>(Card("uncovered", "uncoveredRange")).Where(b => b.Classes.Contains("choice")).ElementAt(1));
        Click(All<Button>(Card("browse", "wideTiles")).Where(b => b.Classes.Contains("choice")).ElementAt(1));
        Check(!Card("browse", "fillGaps").IsEffectivelyVisible, "one cell each: the gap setting hides");
        Click(All<Button>(Card("browse", "wideTiles")).Where(b => b.Classes.Contains("choice")).ElementAt(0));

        // The wait before the real file: only while the file is made by itself. Asked to go to it while it is hidden, the
        // window goes to the setting above it.
        AppState.Change(AppSettings.MovingDelay, 1500);
        Check(!Card("gif", "movingDelay").IsVisible && AppState.Settings.Get(AppSettings.MovingDelay) == 1500, "only when Make is clicked: the wait hides and keeps 1.5 s");
        window.Go("gif", "movingDelay");
        window.UpdateLayout();
        var real = window.PageForChecks().Children.OfType<Border>().First(b => Equals(b.Tag, "movingReal"));
        double realTop = real.TranslatePoint(default, window.PageForChecks())!.Value.Y;
        Check(Math.Abs(window.ScrollerForChecks.Offset.Y - Math.Min(Math.Max(0, window.ScrollerForChecks.Extent.Height - window.ScrollerForChecks.Viewport.Height), realTop + window.PageForChecks().Margin.Top - 12)) < 2, $"going to the hidden wait goes to the setting above it ({window.ScrollerForChecks.Offset.Y:F0} for {realTop:F0})");
        Click(All<Button>(real).Where(b => b.Classes.Contains("choice")).ElementAt(0));
        Check(Card("gif", "movingDelay").IsVisible, "by itself in the background: the wait shows");
        await Snap(window, "options-wait-shown");
        Click(All<Button>(Card("gif", "movingReal")).Where(b => b.Classes.Contains("choice")).ElementAt(1));
        Check(!Card("gif", "movingDelay").IsVisible, "and hides again");

        // The one folder for new files: its card shows only while "all in one folder" is chosen, and keeps the folder.
        var place = Card("save", "newFilePlace");
        TextBox Folder() => All<TextBox>(Card("save", "newFilePlace")).First(b => b.IsReadOnly);
        Check(!Folder().IsEffectivelyVisible, "a folder inside that folder: no folder to choose");
        Click(All<Button>(place).Where(b => b.Classes.Contains("choice")).ElementAt(2));
        await Settle(window, 60);
        string first = AlbumPlayer.App.Background.ViewerSetup.FirstNewFilesFolder();
        Check(Folder().IsEffectivelyVisible && Folder().Text == first, "all in one folder: the folder shows, the first one: " + Folder().Text);
        Check(!Labelled(place, "기본 폴더로 되돌리기").IsVisible && Labelled(place, "다른 폴더 선택…").IsEffectivelyVisible && Labelled(place, "이 폴더 열기").IsEffectivelyVisible, "with its two buttons");
        AppState.Change(AppSettings.NewFilesFolder, @"Q:\모아 두는 곳\새 파일");
        await Settle(window, 60);
        Check(Folder().Text == @"Q:\모아 두는 곳\새 파일" && Labelled(place, "기본 폴더로 되돌리기").IsVisible && AlbumPlayer.App.Background.ViewerSetup.NewFilesFolder() == @"Q:\모아 두는 곳\새 파일", "a chosen folder shows, with the way back");
        Check(string.Join(" | ", AlbumPlayer.App.Background.ViewerSetup.NewFilePlaces(@"C:\사진\앨범 플레이어 편집")) == @"C:\사진\앨범 플레이어 편집 | Q:\모아 두는 곳\새 파일 | " + first, "a new file is tried in the place asked for, the chosen folder, then the first folder");
        await Snap(window, "options-one-folder");
        window.Go("all", null);
        Check(All<TextBlock>(window.PageForChecks()).Any(t => Says(t).Contains("한곳에 다 모으기") && Says(t).Contains(@"Q:\모아 두는 곳\새 파일")), "the overview says the folder too");
        Click(All<Button>(Card("save", "newFilePlace")).Where(b => b.Classes.Contains("choice")).ElementAt(1));
        Check(!Folder().IsEffectivelyVisible && AppState.Settings.Get(AppSettings.NewFilesFolder) == @"Q:\모아 두는 곳\새 파일", "beside the file: the folder hides and is kept");
        Click(All<Button>(Card("save", "newFilePlace")).Where(b => b.Classes.Contains("choice")).ElementAt(2));
        Click(Labelled(Card("save", "newFilePlace"), "기본 폴더로 되돌리기"));
        Check(Folder().Text == first && AppState.Settings.Get(AppSettings.NewFilesFolder) == "", "[Back to the first folder] puts the first one back");
        Click(All<Button>(Card("save", "newFilePlace")).Where(b => b.Classes.Contains("choice")).ElementAt(0));

        // The keys.
        window.Go("advanced", "keys");
        window.PageForChecks();
        Click(Main("play"));
        await Settle(window, 60);
        await Snap(window, "options-key-waiting");
        Key(PhysicalKey.F11, Avalonia.Input.Key.F11);
        Check(Map().ChordOf(Commands.Find("play")!).Key == KeyCode.Space && !window.IsFullScreen, "F11 is not taken");
        Key(PhysicalKey.F12, Avalonia.Input.Key.F12);
        Check(Map().CommandFor(KeyCode.F12, KeyMods.None)?.Id == "play", "a new key is taken");
        Click(Labelled(Row("play"), "원래대로"));
        Check(Map().CommandFor(KeyCode.Space, KeyMods.None)?.Id == "play" && Map().Changed.Count == 0, "back to the first key");
        Click(Labelled(Row("play"), "되돌리기"));
        Check(Map().CommandFor(KeyCode.F12, KeyMods.None)?.Id == "play", "and back again");
        Click(Labelled(Row("play"), "+"));
        Key(PhysicalKey.F9, Avalonia.Input.Key.F9);
        Check(Map().CommandFor(KeyCode.F9, KeyMods.None)?.Id == "play" && Map().CommandFor(KeyCode.F12, KeyMods.None)?.Id == "play", "a second key");
        Click(Main("next"));
        Key(PhysicalKey.F9, Avalonia.Input.Key.F9);
        await Settle(window, 60);
        await Snap(window, "options-key-take");
        Click(Labelled(Row("next"), "가져오기"));
        Check(Map().CommandFor(KeyCode.F9, KeyMods.None)?.Id == "next" && Map().SecondOf(Commands.Find("play")!).IsNone, "another job's second key is taken over");
        Click(Main("mute"));
        Key(PhysicalKey.N, Avalonia.Input.Key.N);
        window.Go("advanced", "keys");
        Click(Main("mute"));
        Key(PhysicalKey.N, Avalonia.Input.Key.N);
        Click(Labelled(Row("mute"), "맞바꾸기"));
        Check(Map().CommandFor(KeyCode.N, KeyMods.None)?.Id == "mute" && Map().CommandFor(KeyCode.M, KeyMods.None)?.Id == "clearVoice" && Map().CommandFor(KeyCode.F9, KeyMods.None)?.Id == "next", "two jobs swap keys, the others keep theirs");
        Click(Main("subLater"));
        Key(PhysicalKey.D, Avalonia.Input.Key.D);
        Key(PhysicalKey.K, Avalonia.Input.Key.K);
        Check(Map().CommandFor(KeyCode.K, KeyMods.None)?.Id == "previous", "a job without a key can't leave another without one");
        Key(PhysicalKey.G, Avalonia.Input.Key.G, KeyModifiers.Control);
        Check(Map().CommandFor(KeyCode.G, KeyMods.Ctrl)?.Id == "subLater", "and takes the next one, with Ctrl");
        Say("      " + string.Join(" ", Map().Changed.Select(c => c.Key + "=" + c.Value.ToStored())));
        int changed = Map().Changed.Count;
        Click(Labelled(window.PageForChecks(), "모두 원래대로"));
        Check(Map().Changed.Count == 0, "all back");
        Click(All<Button>(window.PageForChecks()).Last(b => Equals(b.Content, "되돌리기")));
        Check(Map().Changed.Count == changed, "and all as they were");
        AppState.ChangeKeys(KeyMap.Defaults);
        Click(Main("play"));
        Key(PhysicalKey.Escape, Avalonia.Input.Key.Escape);
        Key(PhysicalKey.Escape, Avalonia.Input.Key.Escape);
        Check(window.IsVisible && Map().Changed.Count == 0, "Esc only cancels, also held");
        // The cursor in a box: the keys typed are text.
        Click(Main("play"));
        Card("screen", "uiScale");
        var scale = All<TextBox>(window.PageForChecks()).First();
        scale.Focus();
        Key(PhysicalKey.G, Avalonia.Input.Key.G, from: scale);
        Check(Map().Changed.Count == 0, "with the cursor in a box no key is taken");

        // The skips.
        window.Go("skip", null);
        window.PageForChecks();
        AppState.Change(AppSettings.SkipTimes[7], 12.5);
        Click(Main("skip8back"));
        Key(PhysicalKey.H, Avalonia.Input.Key.H);
        Check(Map().CommandFor(KeyCode.H, KeyMods.None)?.Id == "skip8back", "a skip takes a key");
        Border Line(string key) => All<Border>(window.PageForChecks()).First(b => Equals(b.Tag, key));
        Click(Labelled(Line("skip7"), "빼기"));
        Check(AppState.Settings.Get(AppSettings.SkipCount) == 9 && AppState.Settings.Get(AppSettings.SkipTimes[6]) == 12.5 && Map().CommandFor(KeyCode.H, KeyMods.None)?.Id == "skip7back", "one taken away: the next moves up with its time and key");
        Click(Labelled(Row("skip7back"), "키 빼기"));
        Check(Map().CommandFor(KeyCode.H, KeyMods.None) == null, "its key is taken off");
        Click(Labelled(window.PageForChecks(), SkipTexts.Add.Now));
        Check(AppState.Settings.Get(AppSettings.SkipCount) == 10, "and one is added");
        var skipBox = All<TextBox>(Line("skip5")).Single();
        skipBox.Focus();
        skipBox.Text = "0,25";
        Click(Main("skip5back"));
        Check(AppState.Settings.Get(AppSettings.SkipTimes[4]) == 0.25, "a skip's time is taken when the cursor leaves its box");
        Key(PhysicalKey.Escape, Avalonia.Input.Key.Escape);

        // The language: the page stays, in the other language.
        window.Go("screen", null);
        AppState.Change(AppSettings.Language, AppSettings.LanguageEnglish);
        // (The page asks each setting as a question: the colors' line is "Light or dark album window?".)
        Check(All<TextBlock>(window.PageForChecks()).Any(t => Says(t).Contains("Light or dark album window?")) && !All<TextBlock>(window.PageForChecks()).Any(t => Says(t).Contains("앨범창을 밝게 할까요")), "the language changes the page at once");
    }
}
