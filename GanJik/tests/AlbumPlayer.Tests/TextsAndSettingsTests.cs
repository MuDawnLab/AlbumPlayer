using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace AlbumPlayer.Tests;

public class TextsTests {
    static IReadOnlyList<LocalText> AllTexts() {
        // Touch every place that makes texts, so they are all in the list. LocalText.All holds the texts made so far, so
        // every class with texts of its own is made first: what the list held otherwise hung on which classes the tests
        // run before this one happened to use.
        foreach (var type in typeof(LocalText).Assembly.GetTypes())
            if (!type.ContainsGenericParameters && type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Any(f => f.FieldType == typeof(LocalText)))
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);
        _ = Texts.Close;
        _ = FolderTexts.Back;
        _ = PlaceTexts.Everything;
        _ = Commands.Viewer.Count;
        _ = AppSettings.All.Count;
        return LocalText.All;
    }

    [Fact]
    public void Every_text_has_both_languages() {
        var all = AllTexts();
        Assert.True(all.Count > 80);
        foreach (var text in all) {
            // A text empty in both languages says nothing on purpose (ViewerTexts.NoTip: no tooltip), and one that is only
            // a space in both stands between two others (Lags.Then).
            if (string.IsNullOrWhiteSpace(text.Ko) && string.IsNullOrWhiteSpace(text.En)) continue;
            Assert.False(string.IsNullOrWhiteSpace(text.Ko), "Korean missing for: " + text.En);
            Assert.False(string.IsNullOrWhiteSpace(text.En), "English missing for: " + text.Ko);
        }
    }

    [Fact]
    public void Both_languages_fill_in_the_same_blanks() {
        foreach (var text in AllTexts()) {
            var ko = Regex.Matches(text.Ko, @"\{(\d+)").Select(m => m.Groups[1].Value).Distinct().Order();
            var en = Regex.Matches(text.En, @"\{(\d+)").Select(m => m.Groups[1].Value).Distinct().Order();
            Assert.Equal(ko, en);
        }
    }

    [Fact]
    public void Texts_keep_to_the_house_rules() {
        foreach (var text in AllTexts()) {
            // The old app is named only as "LoveMyShelf" (texts about what is brought over from it say its name), and
            // screen text does not shout.
            Assert.DoesNotContain("Love My Shelf", text.Ko + text.En);
            Assert.DoesNotContain("러브마이셀프", text.Ko);
            Assert.DoesNotContain("!", text.Ko + text.En);
            // '을(를)' style double particles are not used.
            Assert.DoesNotMatch(@"[을를이가은는]\([을를이가은는]\)", text.Ko);
        }
    }

    [Fact]
    public void Korean_words_are_kept_whole_when_lines_wrap() {
        const char joiner = '⁠';
        string kept = TextRules.KeepWords("간직에 추가 ok");
        Assert.Equal("간" + joiner + "직" + joiner + "에 추" + joiner + "가 ok", kept);
        Assert.Equal("", TextRules.KeepWords(null));
        Assert.Equal("abc def", TextRules.KeepWords("abc def"));
        // A sign right after or before Korean stays with its word: "[간직]"
        Assert.Equal("[" + joiner + "간" + joiner + "직" + joiner + "]", TextRules.KeepWords("[간직]"));
    }
}

public class SettingsTests {
    [Fact]
    public void Subtitle_start_and_scan_choices_survive_reload() {
        var defaults = SettingsSnapshot.Empty;
        Assert.Equal(AppSettings.SubBeginning, defaults.Get(AppSettings.SubStart));
        Assert.False(defaults.Get(AppSettings.SubPreScan));
        var saved = defaults.With(AppSettings.SubStart, AppSettings.SubCurrent).With(AppSettings.SubPreScan, true);
        Assert.Equal(AppSettings.SubCurrent, saved.Stored("subStart"));
        var read = SettingsSnapshot.From(saved.Changed);
        Assert.Equal(AppSettings.SubCurrent, read.Get(AppSettings.SubStart));
        Assert.True(read.Get(AppSettings.SubPreScan));
        Assert.Empty(read.With(AppSettings.SubStart, AppSettings.SubBeginning).With(AppSettings.SubPreScan, false).Changed);
    }

    [Fact]
    public void Lag_notices_are_hidden_until_enabled() {
        var renderer = new OsdRenderer();
        var state = new OsdState { Size = new SizeD(960, 672), ShowLagFix = SettingsSnapshot.Empty.Get(AppSettings.LagAutoHint) };
        Assert.True(renderer.Layout(state).Of(OsdHit.LagFix).IsEmpty);
        var enabled = SettingsSnapshot.Empty.With(AppSettings.LagAutoHint, true);
        Assert.False(renderer.Layout(state with { ShowLagFix = enabled.Get(AppSettings.LagAutoHint) }).Of(OsdHit.LagFix).IsEmpty);
    }

    [Fact]
    public void Optional_commands_and_lag_notices_respect_stored_choices() {
        foreach (var option in new[] { AppSettings.LagAutoHint, AppSettings.ShowHideThumbnail }) {
            Assert.False(SettingsSnapshot.Empty.Get(option));
            Assert.False(SettingsSnapshot.From(new Dictionary<string, string> { [option.Key] = "0" }).Get(option));
            var enabled = SettingsSnapshot.From(new Dictionary<string, string> { [option.Key] = "1" });
            Assert.True(enabled.Get(option));
            Assert.False(enabled.With(option, false).Get(option));
            Assert.False(enabled.With(option, false).Changed.ContainsKey(option.Key));
        }
    }

    [Fact]
    public void A_fresh_install_has_the_first_values() {
        var s = SettingsSnapshot.Empty;
        Assert.Null(s.LightTheme);
        Assert.Equal(1.0, s.UiScale);
        Assert.Equal(L.WindowsIsKorean(), s.Korean);
        Assert.Empty(s.Changed);
        Assert.Empty(s.ViewerKeys().Changed);
    }

    [Fact]
    public void Only_changed_values_are_kept() {
        var s = SettingsSnapshot.Empty.With(AppSettings.UiScale, 150).With(AppSettings.Theme, AppSettings.ThemeDark);
        Assert.Equal(1.5, s.UiScale);
        Assert.False(s.LightTheme);
        Assert.Equal(2, s.Changed.Count);
        Assert.Equal("150", s.Stored("uiScale"));

        var back = s.With(AppSettings.UiScale, 100);
        Assert.Single(back.Changed);
        Assert.Null(back.Stored("uiScale"));
        Assert.False(back.IsChanged(AppSettings.UiScale));
    }

    [Theory]
    [InlineData(10, 70)]
    [InlineData(70, 70)]
    [InlineData(100, 100)]
    [InlineData(200, 200)]
    [InlineData(999, 200)]
    public void The_size_number_stays_between_70_and_200(int typed, int kept) {
        Assert.Equal(kept, SettingsSnapshot.Empty.With(AppSettings.UiScale, typed).Get(AppSettings.UiScale));
    }

    [Fact]
    public void Stored_nonsense_falls_back_to_the_first_value() {
        var s = SettingsSnapshot.From(new Dictionary<string, string> { ["uiScale"] = "big", ["theme"] = "pink", ["language"] = "xx", ["later"] = "kept" });
        Assert.Equal(100, s.Get(AppSettings.UiScale));
        Assert.Null(s.LightTheme);
        Assert.Equal(L.WindowsIsKorean(), s.Korean);
        // A key this version does not know (a newer one wrote it) is not thrown away.
        Assert.Equal("kept", s.Stored("later"));
    }

    [Fact]
    public void Language_and_theme_choices_mean_what_they_say() {
        Assert.True(SettingsSnapshot.Empty.With(AppSettings.Language, AppSettings.LanguageKorean).Korean);
        Assert.False(SettingsSnapshot.Empty.With(AppSettings.Language, AppSettings.LanguageEnglish).Korean);
        Assert.True(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).LightTheme);
    }

    [Fact]
    public void Every_setting_has_a_unique_key_and_a_valid_first_value() {
        Assert.Equal(AppSettings.All.Count, AppSettings.All.Select(s => s.Key).Distinct().Count());
        foreach (var setting in AppSettings.All) {
            Assert.Equal(setting.DefaultText, setting.Normalize(setting.DefaultText));
            Assert.False(setting.Key.StartsWith(AppSettings.ShortcutPrefix, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Changed_shortcuts_travel_with_the_settings() {
        var play = Commands.Find("play")!;
        var s = SettingsSnapshot.Empty.With(AppSettings.UiScale, 125).WithViewerKeys(KeyMap.Defaults.With(play, new KeyChord(KeyCode.P)));
        Assert.Equal("P", s.Stored("key.play"));
        Assert.Equal(new KeyChord(KeyCode.P), s.ViewerKeys().ChordOf(play));
        Assert.Equal(125, s.Get(AppSettings.UiScale));

        var reset = s.WithViewerKeys(KeyMap.Defaults);
        Assert.Null(reset.Stored("key.play"));
        Assert.Equal(125, reset.Get(AppSettings.UiScale));
    }

    [Fact]
    public void A_changed_shortcut_is_stored_with_everything_held_with_it() {
        // The whole key is what is stored, so Alt+K changed to a plain G reads back as a plain G next time.
        var turn = Commands.Find("turn90")!;
        var s = SettingsSnapshot.Empty.WithViewerKeys(KeyMap.Defaults.With(turn, new KeyChord(KeyCode.G)));
        Assert.Equal("G", s.Stored("key.turn90"));
        var again = SettingsSnapshot.From(s.Changed);
        Assert.Same(turn, again.ViewerKeys().CommandFor(KeyCode.G, KeyMods.None));
        Assert.Null(again.ViewerKeys().CommandFor(KeyCode.K, KeyMods.Alt));

        var held = SettingsSnapshot.Empty.WithViewerKeys(KeyMap.Defaults.With(Commands.Find("play")!, new KeyChord(KeyCode.P, KeyMods.Ctrl | KeyMods.Shift)));
        Assert.Equal("Ctrl+Shift+P", held.Stored("key.play"));
        Assert.Equal("play", SettingsSnapshot.From(held.Changed).ViewerKeys().CommandFor(KeyCode.P, KeyMods.Ctrl | KeyMods.Shift)!.Id);

        // A stored value that is not a key leaves the command with its first key.
        var damaged = SettingsSnapshot.From(new Dictionary<string, string> { ["key.play"] = "Ctrl+", ["key.mute"] = "7" });
        Assert.Empty(damaged.ViewerKeys().Changed);
    }

    [Fact]
    public void The_grid_settings_mean_what_they_say() {
        var s = SettingsSnapshot.Empty;
        Assert.Equal(9.0 / 16, s.CellShape);
        Assert.Equal(0, s.NameLines);
        Assert.True(s.Get(AppSettings.WideTiles));
        Assert.Equal(AppSettings.GapsNone, s.Get(AppSettings.FillGaps));
        Assert.Equal(3.0 / 4, s.With(AppSettings.TileShape, AppSettings.Shape34).CellShape);
        Assert.Equal(1.0, s.With(AppSettings.TileShape, AppSettings.Shape11).CellShape);
        Assert.Equal(-1, s.With(AppSettings.TileNames, AppSettings.NamesWhole).NameLines);
        Assert.Equal(2, s.With(AppSettings.TileNames, AppSettings.NamesTwo).NameLines);
        // What a window remembers by itself travels the same way and is not a setting.
        var ui = s.WithStored("ui.treeWidth", "260");
        Assert.Equal(260, ui.UiNumber("treeWidth", 220, 160, 400));
        Assert.Equal(220, s.UiNumber("treeWidth", 220, 160, 400));
        Assert.Equal(400, s.WithStored("ui.treeWidth", "9999").UiNumber("treeWidth", 220, 160, 400));
        Assert.True(s.WithStored("ui.treeOpen", "1").UiFlag("treeOpen"));
        Assert.DoesNotContain(AppSettings.All, d => d.Key.StartsWith(AppSettings.UiPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_setting_is_under_one_heading() {
        var listed = AppSettings.Sections.SelectMany(s => s.Settings).ToList();
        Assert.Equal(AppSettings.All.Count, listed.Count);
        Assert.Equal(AppSettings.All.Order(Comparer<SettingDef>.Create((a, b) => string.CompareOrdinal(a.Key, b.Key))),
            listed.Order(Comparer<SettingDef>.Create((a, b) => string.CompareOrdinal(a.Key, b.Key))));
    }

    [Fact]
    public void Reset_pressed_twice_gives_the_value_back() {
        var toggle = new ResetToggle<int>(100);
        Assert.False(toggle.OffersUndo);
        Assert.Equal(100, toggle.Press(150));   // first press: the first value
        Assert.True(toggle.OffersUndo);
        Assert.Equal(150, toggle.Press(100));   // again right away: what it was
        Assert.False(toggle.OffersUndo);
    }

    [Fact]
    public void Reset_forgets_once_the_value_is_changed_by_hand() {
        var toggle = new ResetToggle<int>(100);
        toggle.Press(150);
        toggle.Changed();
        Assert.False(toggle.OffersUndo);
        Assert.Equal(100, toggle.Press(130));
    }

    [Fact]
    public void Reset_on_the_first_value_does_nothing() {
        var toggle = new ResetToggle<int>(100);
        Assert.Equal(100, toggle.Press(100));
        Assert.False(toggle.OffersUndo);
    }
}

public class NoticeTests {
    [Fact]
    public void Cards_close_by_themselves() {
        Assert.Equal(2, NoticeRules.SecondsOnScreen(new Notice("a")));
        Assert.Equal(6, NoticeRules.SecondsOnScreen(new Notice("a") { Actions = [new NoticeAction("b", () => { })] }));
        Assert.Equal(6, NoticeRules.SecondsOnScreen(new Notice("a") { Seconds = 30, Actions = [new NoticeAction("b", () => { })] }));
        Assert.Equal(2, NoticeRules.SecondsOnScreen(new Notice("a") { Seconds = 4 }));
    }

    [Fact]
    public void A_working_card_stays_until_its_work_ends() {
        Assert.Equal(2, NoticeRules.SecondsOnScreen(new Notice("a…", Kind: NoticeKind.Busy)));
    }

    [Fact]
    public void In_the_large_view_redirected_notices_do_not_stay() {
        Assert.False(NoticeRules.CornerLineStays(new Notice("a", Kind: NoticeKind.Warning)));
        Assert.False(NoticeRules.CornerLineStays(new Notice("a", Kind: NoticeKind.Busy)));
        Assert.False(NoticeRules.CornerLineStays(new Notice("a")));
        Assert.False(NoticeRules.CornerLineStays(new Notice("a", Kind: NoticeKind.Warning) { Seconds = 3 }));
        Assert.Equal(1.6, NoticeRules.CornerLine);
    }
}
