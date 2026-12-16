namespace AlbumPlayer.Tests;

public class CommandsTests {
    static KeyChord Key(KeyCode key, KeyMods mods = KeyMods.None) => new(key, mods);

    [Fact]
    public void Viewer_commands_have_unique_ids() {
        Assert.Equal(88, Commands.Viewer.Count);
        Assert.Equal(Commands.Viewer.Count, Commands.Viewer.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void Every_command_has_a_name_in_both_languages() {
        foreach (var command in Commands.Viewer) {
            Assert.False(string.IsNullOrWhiteSpace(command.Name.Ko), command.Id);
            Assert.False(string.IsNullOrWhiteSpace(command.Name.En), command.Id);
        }
    }

    [Fact]
    public void No_two_commands_share_a_first_key() {
        // The whole key is compared: K and Alt+K are two keys, and so are , and Shift+,.
        var chords = Commands.Viewer.Select(c => c.Default).Where(c => !c.IsNone).ToList();
        Assert.Equal(chords.Count, chords.Distinct().Count());
    }

    [Fact]
    public void Extra_keys_are_free_so_all_of_them_work() {
        // An extra key that another command's first key already uses would silently not work.
        var first = Commands.Viewer.Select(c => c.Default).ToHashSet();
        var extras = new HashSet<KeyChord>();
        foreach (var command in Commands.Viewer)
            foreach (var also in command.Also) {
                Assert.DoesNotContain(also, first);
                Assert.True(extras.Add(also), command.Id + " shares an extra key");
                Assert.Same(command, KeyMap.Defaults.CommandFor(also));
            }
    }

    [Fact]
    public void Keys_that_keep_their_own_job_are_never_given_to_a_command() {
        foreach (var command in Commands.Viewer) {
            Assert.DoesNotContain(command.Default.Key, Commands.Fixed);
            foreach (var also in command.Also) Assert.DoesNotContain(also.Key, Commands.Fixed);
        }
        Assert.False(Commands.CanUse(Key(KeyCode.Escape)));
        Assert.False(Commands.CanUse(Key(KeyCode.F1)));
        Assert.False(Commands.CanUse(Key(KeyCode.F11)));
        Assert.False(Commands.CanUse(Key(KeyCode.F11, KeyMods.Ctrl)));
        // Shift, Ctrl or Alt pressed alone is no key at all.
        // Windows' own: Alt+F4, Alt+Space, Alt+Tab (the same keys alone, or with another of Shift and Ctrl, can be given).
        Assert.False(Commands.CanUse(Key(KeyCode.F4, KeyMods.Alt)));
        Assert.False(Commands.CanUse(Key(KeyCode.Space, KeyMods.Alt)));
        Assert.False(Commands.CanUse(Key(KeyCode.Tab, KeyMods.Alt)));
        Assert.True(Commands.CanUse(Key(KeyCode.F4)));
        Assert.True(Commands.CanUse(Key(KeyCode.Space, KeyMods.Alt | KeyMods.Shift)));
        Assert.False(Commands.CanUse(KeyChord.None));
        Assert.False(Commands.CanUse(Key(KeyCode.None, KeyMods.Ctrl | KeyMods.Shift)));
    }

    [Fact]
    public void First_keys_only_this_app_has_use_one_key_or_shift_at_most() {
        // App-specific default shortcuts use at most Shift (no Ctrl/Alt): range, thumbnail, saving, scene steps, fine rotation,
        // and the adjustments are ours. (The first keys only: the person may change any of them to anything.)
        string[] ours = ["sceneBack", "sceneForward", "makeCover", "saveJpg", "partStart", "partEnd", "partCycle", "partClear", "saveGif",
            "brightnessReset", "darker", "brighter", "brightnessStyle", "autoAdjust", "clearVoice", "turnLeft", "turnRight"];
        foreach (string id in ours) {
            var command = Commands.Find(id)!;
            Assert.True((command.Default.Mods & (KeyMods.Ctrl | KeyMods.Alt)) == 0, id);
        }
    }

    [Fact]
    public void Every_group_of_the_controls_window_is_used() {
        // Each command sits in a group of the right-click controls window, so every key can be done by mouse too.
        var used = Commands.Viewer.Select(c => c.Group).ToHashSet();
        foreach (var group in Enum.GetValues<CommandGroup>()) Assert.Contains(group, used);
    }

    [Fact]
    public void The_once_per_press_commands_are_the_ones_that_switch_or_make_something() {
        string[] expected = ["play", "mute", "double", "clearVoice", "recycle", "info", "partStart", "partEnd", "partClear", "makeCover", "coverWindow", "saveJpg",
            "brightnessReset", "brightnessStyle", "sharpen", "autoAdjust", "turn90", "turn90left", "zoomReset", "panReset", "subReset", "audioReset",
            "partCycle", "saveGif", "movingWindow", "onTop", "close", "fullScreen", "lightFormula", "copyLook", "levelLine", "cutPart", "removePart",
            "cutOriginal", "photoUpscale", "photoErase", "reportProblem", "aiGenerateSubtitles", "subtitlesShow"];
        Assert.Equal(expected.Order(), Commands.Viewer.Where(c => c.OncePerPress).Select(c => c.Id).Order());
        // Holding A or S keeps turning.
        Assert.False(Commands.Find("turnLeft")!.OncePerPress);
        Assert.False(Commands.Find("turnRight")!.OncePerPress);
    }

    [Fact]
    public void The_keys_are_the_ones_decided() {
        var keys = KeyMap.Defaults;
        Assert.Equal("audioReset", keys.CommandFor(KeyCode.Slash, KeyMods.Shift)!.Id);
        Assert.Equal("subtitlesShow", keys.CommandFor(KeyCode.S, KeyMods.Alt)!.Id);
        Assert.Equal("aiGenerateSubtitles", keys.CommandFor(KeyCode.S, KeyMods.Ctrl | KeyMods.Shift)!.Id);
        Assert.Equal("partCycle", keys.CommandFor(KeyCode.Quote, KeyMods.None)!.Id);
        Assert.Null(keys.CommandFor(KeyCode.Backspace, KeyMods.None));
        Assert.Equal("brightnessStyle", keys.CommandFor(KeyCode.D4, KeyMods.None)!.Id);
        Assert.Equal("turn90", keys.CommandFor(KeyCode.K, KeyMods.Alt)!.Id);
        Assert.Equal("previous", keys.CommandFor(KeyCode.K, KeyMods.None)!.Id);
        Assert.Equal("back300", keys.CommandFor(KeyCode.Left, KeyMods.Ctrl | KeyMods.Alt)!.Id);
        Assert.Equal("levelLine", keys.CommandFor(KeyCode.G, KeyMods.None)!.Id);
        Assert.Null(keys.CommandFor(KeyCode.H, KeyMods.None));
    }

    [Fact]
    public void Slash_makes_a_cover_and_the_bracket_saves_a_jpg() {
        // / creates a thumbnail and . opens the thumbnail column.
        var keys = KeyMap.Defaults;
        Assert.Equal("coverWindow", keys.CommandFor(KeyCode.Period, KeyMods.None)!.Id);
        Assert.Equal("makeCover", keys.CommandFor(KeyCode.Slash, KeyMods.None)!.Id);
        Assert.Equal("makeCover", keys.CommandFor(KeyCode.NumPadDivide, KeyMods.None)!.Id);
        Assert.Equal("saveJpg", keys.CommandFor(KeyCode.Comma, KeyMods.None)!.Id);
        Assert.Equal("saveGif", keys.CommandFor(KeyCode.Semicolon, KeyMods.None)!.Id);
        Assert.Equal("fullScreen", keys.CommandFor(KeyCode.Enter, KeyMods.None)!.Id);
        Assert.Null(Commands.Find("capture"));
        Assert.Null(Commands.Find("quickGif"));
    }

    [Fact]
    public void The_part_has_one_key_and_its_start_and_end_have_none() {
        // [ opens the GIF maker; range start/end use ' instead of [].
        var keys = KeyMap.Defaults;
        Assert.Equal("movingWindow", keys.CommandFor(KeyCode.BracketLeft, KeyMods.None)!.Id);
        Assert.Equal("cutPart", keys.CommandFor(KeyCode.BracketRight, KeyMods.None)!.Id);
        Assert.True(Commands.Find("partStart")!.Default.IsNone);
        Assert.True(Commands.Find("partEnd")!.Default.IsNone);
        Assert.True(keys.ChordOf(Commands.Find("partStart")!).IsNone);
        // They are still commands (the controls window has them), and the person can give them a key.
        var start = Commands.Find("partStart")!;
        var given = keys.With(start, Key(KeyCode.BracketLeft));
        Assert.Same(start, given.CommandFor(KeyCode.BracketLeft, KeyMods.None));
        // A [ the person gave to something before it became that window's first key stays where they put it, with every
        // other change of theirs, and the window's command has no key (it never had one before).
        var before = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> { ["partStart"] = Key(KeyCode.BracketLeft), ["play"] = Key(KeyCode.P) });
        Assert.Same(start, before.CommandFor(KeyCode.BracketLeft, KeyMods.None));
        Assert.Equal("play", before.CommandFor(KeyCode.P, KeyMods.None)!.Id);
        Assert.True(before.ChordOf(Commands.Find("movingWindow")!).IsNone);
        Assert.Equal(2, before.Changed.Count);
    }

    [Fact]
    public void A_and_S_turn_a_little_to_the_left_and_to_the_right() {
        // A and S rotate slightly left and right.
        var keys = KeyMap.Defaults;
        Assert.Equal("turnLeft", keys.CommandFor(KeyCode.A, KeyMods.None)!.Id);
        Assert.Equal("turnRight", keys.CommandFor(KeyCode.S, KeyMods.None)!.Id);
        Assert.Equal(CommandGroup.View, Commands.Find("turnLeft")!.Group);
        // The color temperature keeps I and O.
        Assert.Equal("cooler", keys.CommandFor(KeyCode.I, KeyMods.None)!.Id);
        Assert.Equal("warmer", keys.CommandFor(KeyCode.O, KeyMods.None)!.Id);
        // The angle of one turn is the person's number: 1 to 45, 10 at first.
        Assert.Equal(10, SettingsSnapshot.Empty.Get(AppSettings.RotateStep));
        Assert.Equal(45, SettingsSnapshot.Empty.With(AppSettings.RotateStep, 90).Get(AppSettings.RotateStep));
        Assert.Equal(1, SettingsSnapshot.Empty.With(AppSettings.RotateStep, 0).Get(AppSettings.RotateStep));
    }

    [Fact]
    public void Names_no_longer_speak_of_a_gif_cover_or_of_capturing() {
        foreach (var command in Commands.Viewer) {
            Assert.DoesNotContain("GIF 썸네일", command.Name.Ko);
            Assert.DoesNotContain("GIF cover", command.Name.En);
            Assert.DoesNotContain("캡처", command.Name.Ko);
            Assert.DoesNotContain("Capture", command.Name.En);
        }
    }

    [Fact]
    public void A_command_can_have_a_second_key() {
        var play = Commands.Find("play")!;
        var map = KeyMap.Defaults.WithSecond(play, Key(KeyCode.F12));
        Assert.Same(play, map.CommandFor(KeyCode.Space, KeyMods.None));
        Assert.Same(play, map.CommandFor(KeyCode.F12, KeyMods.None));
        Assert.Same(play, map.UsedBy(Key(KeyCode.F12), Commands.Find("mute")!));
        // It is saved and read back with the other settings, and stays when the first key is changed.
        var saved = SettingsSnapshot.Empty.WithViewerKeys(map.With(play, Key(KeyCode.P)));
        Assert.Equal("F12", saved.Stored("key.play#2"));
        Assert.Equal(Key(KeyCode.F12), saved.ViewerKeys().SecondOf(play));
        Assert.Same(play, saved.ViewerKeys().CommandFor(KeyCode.P, KeyMods.None));
        // The first key becoming the second one leaves one; another command's key is never taken, nor a fixed one.
        Assert.True(map.With(play, Key(KeyCode.F12)).SecondOf(play).IsNone);
        Assert.Equal("next", KeyMap.Defaults.WithSecond(play, Key(KeyCode.L)).CommandFor(KeyCode.L, KeyMods.None)!.Id);
        Assert.True(KeyMap.Defaults.WithSecond(play, Key(KeyCode.Escape)).SecondOf(play).IsNone);
        Assert.Empty(map.WithSecond(play, KeyChord.None).Changed);
    }

    [Fact]
    public void Changing_a_key_keeps_only_real_changes() {
        var play = Commands.Find("play")!;
        var map = KeyMap.Defaults.With(play, Key(KeyCode.P));
        Assert.Equal(Key(KeyCode.P), map.ChordOf(play));
        Assert.Same(play, map.CommandFor(KeyCode.P, KeyMods.None));
        Assert.Null(map.CommandFor(KeyCode.Space, KeyMods.None));
        Assert.Single(map.Changed);

        var back = map.With(play, Key(KeyCode.Space));
        Assert.Empty(back.Changed);
        Assert.Same(play, back.CommandFor(KeyCode.Space, KeyMods.None));
    }

    [Fact]
    public void A_key_is_changed_to_exactly_what_was_pressed() {
        // Users can rebind any command to any key combination without forced modifiers.
        var turn = Commands.Find("turn90")!;          // Alt+K at first
        Assert.Equal(Key(KeyCode.K, KeyMods.Alt), turn.Default);

        // To one key, with nothing held.
        var one = KeyMap.Defaults.With(turn, Key(KeyCode.H));
        Assert.Same(turn, one.CommandFor(KeyCode.H, KeyMods.None));
        Assert.Null(one.CommandFor(KeyCode.H, KeyMods.Alt));
        Assert.Null(one.CommandFor(KeyCode.K, KeyMods.Alt));
        // "Previous file" on K is untouched.
        Assert.Equal("previous", one.CommandFor(KeyCode.K, KeyMods.None)!.Id);

        // To another helper key, or to several.
        var shift = KeyMap.Defaults.With(turn, Key(KeyCode.H, KeyMods.Shift));
        Assert.Same(turn, shift.CommandFor(KeyCode.H, KeyMods.Shift));
        Assert.Null(shift.CommandFor(KeyCode.H, KeyMods.None));
        var many = KeyMap.Defaults.With(turn, Key(KeyCode.H, KeyMods.Ctrl | KeyMods.Alt | KeyMods.Shift));
        Assert.Same(turn, many.CommandFor(KeyCode.H, KeyMods.Ctrl | KeyMods.Alt | KeyMods.Shift));

        // A command that starts with one key can be given helper keys just as well.
        var play = Commands.Find("play")!;
        var held = KeyMap.Defaults.With(play, Key(KeyCode.H, KeyMods.Ctrl));
        Assert.Same(play, held.CommandFor(KeyCode.H, KeyMods.Ctrl));
        Assert.Null(held.CommandFor(KeyCode.H, KeyMods.None));

        // Keeping the key and only dropping what was held with it is a change too.
        var bare = KeyMap.Defaults.With(Commands.Find("sharpen")!, Key(KeyCode.J));
        Assert.Equal("sharpen", bare.CommandFor(KeyCode.J, KeyMods.None)!.Id);
        Assert.Null(bare.CommandFor(KeyCode.R, KeyMods.Ctrl));
    }

    [Fact]
    public void A_key_in_use_is_reported_as_a_whole_key_extra_keys_included() {
        var play = Commands.Find("play")!;
        Assert.Equal("next", KeyMap.Defaults.UsedBy(Key(KeyCode.L), play)!.Id);
        Assert.Equal("makeCover", KeyMap.Defaults.UsedBy(Key(KeyCode.NumPadDivide), play)!.Id);
        Assert.Null(KeyMap.Defaults.UsedBy(Key(KeyCode.Space), play));
        Assert.Equal("levelLine", KeyMap.Defaults.UsedBy(Key(KeyCode.G), play)!.Id);
        Assert.Null(KeyMap.Defaults.UsedBy(Key(KeyCode.H), play));
        // The same letter with something else held is another key: K is taken, Alt+K is taken, Shift+K is free.
        Assert.Equal("previous", KeyMap.Defaults.UsedBy(Key(KeyCode.K), play)!.Id);
        Assert.Equal("turn90", KeyMap.Defaults.UsedBy(Key(KeyCode.K, KeyMods.Alt), play)!.Id);
        Assert.Null(KeyMap.Defaults.UsedBy(Key(KeyCode.K, KeyMods.Shift), play));
        // R is "less contrast" and Ctrl+R is "sharpen": each is in use on its own.
        Assert.Equal("contrastDown", KeyMap.Defaults.UsedBy(Key(KeyCode.R), play)!.Id);
        Assert.Equal("sharpen", KeyMap.Defaults.UsedBy(Key(KeyCode.R, KeyMods.Ctrl), play)!.Id);
    }

    [Fact]
    public void An_extra_key_stops_working_once_its_command_has_another_key() {
        var cover = Commands.Find("makeCover")!;
        var map = KeyMap.Defaults.With(cover, Key(KeyCode.P));
        Assert.Null(map.CommandFor(KeyCode.NumPadDivide, KeyMods.None));
        Assert.Null(map.CommandFor(KeyCode.Slash, KeyMods.None));
    }

    [Fact]
    public void A_damaged_record_with_two_commands_on_one_key_goes_back_to_first_keys() {
        var map = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> { ["play"] = Key(KeyCode.L) });
        Assert.Empty(map.Changed);
        Assert.Equal("next", map.CommandFor(KeyCode.L, KeyMods.None)!.Id);
        // Two changed keys that are the same whole key.
        var both = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> {
            ["play"] = Key(KeyCode.G, KeyMods.Shift), ["mute"] = Key(KeyCode.G, KeyMods.Shift),
        });
        Assert.Empty(both.Changed);
        // The same letter with different helper keys is not a clash.
        var apart = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> {
            ["play"] = Key(KeyCode.G, KeyMods.Shift), ["mute"] = Key(KeyCode.G),
        });
        Assert.Equal(2, apart.Changed.Count);
    }

    [Fact]
    public void A_key_the_person_gave_away_stays_theirs_when_it_becomes_another_commands_first_key() {
        // Existing user key overrides are preserved when default bindings change.
        var jpg = Commands.Find("saveJpg")!;
        var column = Commands.Find("coverWindow")!;
        var map = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> { ["saveJpg"] = Key(KeyCode.J), ["mute"] = Key(KeyCode.Period) });
        Assert.Equal(2, map.Changed.Count);
        Assert.Equal("mute", map.CommandFor(KeyCode.Period, KeyMods.None)!.Id);
        Assert.Equal("saveJpg", map.CommandFor(KeyCode.J, KeyMods.None)!.Id);
        // The thumbnail column keeps the key it had then.
        Assert.Equal(Key(KeyCode.Comma), map.ChordOf(column));
        Assert.Same(column, map.CommandFor(KeyCode.Comma, KeyMods.None));
        // Both of its keys taken: it has none, and nothing else is lost.
        var none = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> { ["saveJpg"] = Key(KeyCode.J), ["mute"] = Key(KeyCode.Period), ["play"] = Key(KeyCode.Comma) });
        Assert.Equal(3, none.Changed.Count);
        Assert.True(none.ChordOf(column).IsNone);
        Assert.Equal("play", none.CommandFor(KeyCode.Comma, KeyMods.None)!.Id);
        // Given as a second key back then, it is the person's just the same: "save as JPG" was moved to J, and . became the
        // second key of "mute". The thumbnail column, whose first key . is now, keeps the key it had.
        var second = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> { ["saveJpg"] = Key(KeyCode.J), ["mute" + KeyMap.SecondMark] = Key(KeyCode.Period) });
        Assert.Equal(2, second.Changed.Count);
        Assert.Equal("mute", second.CommandFor(KeyCode.Period, KeyMods.None)!.Id);
        Assert.Equal(Key(KeyCode.Period), second.SecondOf(Commands.Find("mute")!));
        Assert.Equal(Key(KeyCode.Comma), second.ChordOf(column));
        Assert.Same(column, second.CommandFor(KeyCode.Comma, KeyMods.None));
        // Whoever changed nothing has the new keys.
        Assert.Same(jpg, KeyMap.Defaults.CommandFor(KeyCode.Comma, KeyMods.None));
        Assert.Same(column, KeyMap.Defaults.CommandFor(KeyCode.Period, KeyMods.None));
    }

    [Fact]
    public void Unknown_commands_and_fixed_keys_in_a_record_are_dropped() {
        var map = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> {
            ["nothing"] = Key(KeyCode.P), ["play"] = Key(KeyCode.F11), ["mute"] = Key(KeyCode.Escape, KeyMods.Shift),
        });
        Assert.Empty(map.Changed);
    }

    [Fact]
    public void A_whole_key_is_stored_and_read_back_the_same() {
        KeyChord[] keys = [
            Key(KeyCode.G), Key(KeyCode.Left, KeyMods.Ctrl | KeyMods.Alt), Key(KeyCode.Slash, KeyMods.Shift),
            Key(KeyCode.NumPad5, KeyMods.Ctrl), Key(KeyCode.D4), Key(KeyCode.F4, KeyMods.Ctrl | KeyMods.Alt | KeyMods.Shift),
        ];
        foreach (var key in keys) {
            Assert.True(KeyChord.TryParse(key.ToStored(), out var back), key.ToStored());
            Assert.Equal(key, back);
        }
        Assert.Equal("Ctrl+Alt+Left", Key(KeyCode.Left, KeyMods.Ctrl | KeyMods.Alt).ToStored());
        Assert.Equal("G", Key(KeyCode.G).ToStored());
        // What is not a key is not read as one.
        foreach (string nonsense in new[] { "", "Ctrl+", "Ctrl+Ctrl+G", "Win+G", "12", "-1", "None", "Shift+None", "G+Shift", "ctrl+g" })
            Assert.False(KeyChord.TryParse(nonsense, out _), nonsense);
        Assert.False(KeyChord.TryParse(null, out _));
    }

    [Fact]
    public void Keys_are_written_the_way_the_guide_writes_them() {
        Assert.Equal("Ctrl+Alt+←", KeyNames.Label(new KeyChord(KeyCode.Left, KeyMods.Ctrl | KeyMods.Alt)));
        Assert.Equal("Shift+/", KeyNames.Label(new KeyChord(KeyCode.Slash, KeyMods.Shift)));
        Assert.Equal("Num /", KeyNames.Label(KeyCode.NumPadDivide));
        Assert.Equal("Num 5", KeyNames.Label(KeyCode.NumPad5));
        Assert.Equal("4", KeyNames.Label(KeyCode.D4));
        Assert.Equal("\\", KeyNames.Label(KeyCode.Backslash));
        Assert.Equal("]", KeyNames.Label(KeyCode.BracketRight));
        Assert.Equal("=", KeyNames.Label(KeyCode.Equal));
        Assert.Equal("Space", KeyNames.Label(KeyCode.Space));
        Assert.Equal("K", KeyNames.Label(KeyCode.K));
        Assert.Equal("", KeyNames.Label(KeyChord.None));
    }
}
