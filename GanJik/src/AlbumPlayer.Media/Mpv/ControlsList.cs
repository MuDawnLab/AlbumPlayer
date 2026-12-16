using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

/// <summary>One button of the controls window.</summary>
public sealed record ControlButton {
    /// <summary>The command it runs: one of the command list's, or one only this window has.</summary>
    public required string Command { get; init; }
    /// <summary>What it says for the state the large view is in.</summary>
    public required Func<ViewerStatus, string> Label { get; init; }
    public LocalText? Tip { get; init; }
    /// <summary>What the tip is for the state the large view is in, when it changes; null: always <see cref="Tip"/>.</summary>
    public Func<ViewerStatus, LocalText>? TipNow { get; init; }
    /// <summary>The tip says the key too.</summary>
    public bool KeyInTip { get; init; }
    /// <summary>Other words the label can be: the button keeps room for the widest, so nothing moves when it changes.</summary>
    public IReadOnlyList<LocalText> AlsoSays { get; init; } = [];
    /// <summary>True: the window stays open and the button repeats while it is held (one press is one step, like
    /// one press of the key). False: the window closes and the command runs.</summary>
    public bool Stays { get; init; } = true;
    /// <summary>A held button does not repeat this one (it happens once per press, like its key).</summary>
    public bool Once { get; init; }
    public Func<ViewerStatus, bool>? Enabled { get; init; }
    /// <summary>The key shown behind the label; null takes the command's key, "" shows none.</summary>
    public string? Key { get; init; }
    /// <summary>Another command whose key this button wears while <see cref="WearsNow"/> says so (the part's one key sits on
    /// the button of what it would do now). The button keeps room for that key either way, so nothing moves when it goes.</summary>
    public string? Wears { get; init; }
    public Func<ViewerStatus, bool>? WearsNow { get; init; }
    /// <summary>The tip shows also while the button is pale: it says what makes it work.</summary>
    public bool TipWhenOff { get; init; }
}

public enum MenuNodeKind { Command, Sub, Divider, Number, Special }

/// <summary>A number that can be typed in the right-click menu: its range, its unit, and where it is now.</summary>
public sealed record NumberLine(string Id, double Min, double Max, string Unit, Func<ViewerStatus, double> Now, string Format) {
    public string Text(ViewerStatus s) => Now(s).ToString(Format, System.Globalization.CultureInfo.CurrentCulture) + (Unit == "s" ? " s" : Unit);
}

/// <summary>One line of the right-click menu (<see cref="ControlsList.Menu"/>).</summary>
public sealed record MenuNode {
    public MenuNodeKind Kind { get; init; }
    /// <summary>A command's line: its button (key, whether it can be pressed now, whether the menu stays open).</summary>
    public ControlButton? Button { get; init; }
    /// <summary>What a command's line says, where it is not the button's own words; null: the button's.</summary>
    public Func<ViewerStatus, string>? Label { get; init; }
    /// <summary>A line that is on or off: ✓ in front while it is on.</summary>
    public Func<ViewerStatus, bool>? Checked { get; init; }
    /// <summary>The line is there only while this says so; null: always.</summary>
    public Func<ViewerStatus, bool>? Shown { get; init; }
    /// <summary>A number line: pale while this says no.</summary>
    public Func<ViewerStatus, bool>? Enabled { get; init; }
    /// <summary>A submenu's, a number line's or a special line's words.</summary>
    public LocalText? Name { get; init; }
    /// <summary>A submenu's number, said at the right end of its line.</summary>
    public Func<ViewerStatus, string>? Value { get; init; }
    public IReadOnlyList<MenuNode> Under { get; init; } = [];
    public NumberLine? Number { get; init; }
    /// <summary>A line the window makes itself: "speakers", "exportNext", "stutter".</summary>
    public string Special { get; init; } = "";
    public static readonly MenuNode Divider = new() { Kind = MenuNodeKind.Divider };
}

public sealed record ControlRow(LocalText? Name, IReadOnlyList<ControlButton> Buttons, Func<ViewerStatus, bool>? Shown = null, string Section = "");

/// <summary>
/// What is in the right-click controls window, declared once: every command of the large view has a button
/// here with its key behind its words, so everything a key does can also be done with the mouse alone, and the keys can
/// be learned from it (a test checks that no command is missing). The keys shown are the ones in force now.
/// </summary>
public static class ControlsList {
    /// <summary>Commands only this window has (no key of their own).</summary>
    public static readonly IReadOnlySet<string> Own = new HashSet<string> {
        "findGaps", "selectRange", "volumeReset", "turnReset", "partRepeat", "thumbnailBox", "areaEdit", "areaLarge", "areaClear", "subBigger", "subSmaller", "subSizeReset",
        "openAdjust", "openSubtitles", "openAudioSync", "aiSubtitles", "aiGenerateSubtitlesChoose", "lagFix", "sharpFrame", "folderDown", "album", "fileLocation", "shareWindows", "playlists", "slides", "mirror", "areaPanel", "clearVoiceLevel", "sourceScene",
    };

    static ControlButton B(string command, LocalText label, bool stays = true, bool once = false, LocalText? tip = null, Func<ViewerStatus, bool>? enabled = null, string? key = null) =>
        new() { Command = command, Label = _ => label.Now, Stays = stays, Once = once, Tip = tip, Enabled = enabled, Key = key };
    static ControlButton B(string command, string label, bool stays = true, bool once = false, LocalText? tip = null, Func<ViewerStatus, bool>? enabled = null, string? key = null) =>
        new() { Command = command, Label = _ => label, Stays = stays, Once = once, Tip = tip, Enabled = enabled, Key = key };
    static ControlButton D(string command, Func<ViewerStatus, string> label, bool stays = true, bool once = true, LocalText? tip = null, Func<ViewerStatus, bool>? enabled = null, string? key = null) =>
        new() { Command = command, Label = label, Stays = stays, Once = once, Tip = tip, Enabled = enabled, Key = key };

    // A switch: it says whether it is on, and its tip what pressing it does, with the key.
    static ControlButton Switch(string command, Func<ViewerStatus, bool> on) =>
        D(command, s => (on(s) ? ViewerTexts.IsOn : ViewerTexts.IsOff).Now) with {
            TipNow = s => on(s) ? ViewerTexts.PressForOff : ViewerTexts.PressForOn, KeyInTip = true, AlsoSays = [ViewerTexts.IsOn, ViewerTexts.IsOff],
        };

    // A [Reset] that works both ways: [Undo] once it was pressed, until something else changes (the old app's ResetToggle).
    static ControlButton Reset(string command, Func<ViewerStatus, bool> undo, string? key = null) =>
        D(command, s => (undo(s) ? ViewerTexts.Undo : ViewerTexts.Reset).Now, key: key) with {
            TipNow = s => undo(s) ? MovingTexts.UndoResetTip : ViewerTexts.NoTip, AlsoSays = [ViewerTexts.Reset, ViewerTexts.Undo],
        };

    static bool WholePart(ViewerStatus s) => s.PartStartMs.HasValue && s.PartEndMs.HasValue;
    // What the part's one key does now (PartMarks.Cycle): clear a whole part, end one with only its start, else start one.
    static string CycleDoes(ViewerStatus s) => WholePart(s) ? "partClear" : s.PartStartMs.HasValue ? "partEnd" : "partStart";
    // Start, end and clear wear that key in turn, and say what it does (no button of its own for it).
    static ControlButton Cycled(ControlButton b) => b with { Wears = "partCycle", WearsNow = s => CycleDoes(s) == b.Command, Tip = ViewerTexts.PartKeyTip };
    static bool AnyPart(ViewerStatus s) => s.PartStartMs.HasValue || s.PartEndMs.HasValue;
    static bool Motion(ViewerStatus s) => s.Motion;
    // A part of a video (not of a GIF) can be thrown away or kept as a new file, when it is not the whole video. (Not
    // while something else is shown in the original's place.)
    static bool CanCut(ViewerStatus s) => WholePart(s) && !s.PartAll && !s.CoverView && s.Item is { } item && FileKinds.IsVideo(item.Path);
    // A JPG or PNG photo shown as itself, with a box drawn on it; or a video with one, whose box goes into a new file.
    static bool CanCutOriginal(ViewerStatus s) => s.Area != null && s.Cover == null &&
        (s.Item is { Kind: MediaKind.Photo } item && PhotoCut.KindOf(item.Path) != PhotoCut.Kind.None || s.VideoOn);
    static bool IsPhoto(ViewerStatus s) => !s.CoverView && s.Item is { Kind: MediaKind.Photo };
    static bool IsVideo(ViewerStatus s) => !s.CoverView && s.Item is { } item && FileKinds.IsVideo(item.Path);
    static bool IsPhotoOrVideo(ViewerStatus s) => !s.CoverView && s.Item is { } item && (item.Kind == MediaKind.Photo || FileKinds.IsVideo(item.Path));
    static bool Sound(ViewerStatus s) => s.Motion && s.HasSound;
    static bool Subtitles(ViewerStatus s) => s.Motion && (s.Subtitle != null || s.HasOwnSubtitle);

    public static readonly LocalText GapText = new("구간 분석", "Analyze scenes");
    /// <summary>The name of the folded group of the buttons most people do not need.</summary>
    public static readonly LocalText MoreRow = new("더 보기", "More");
    static readonly LocalText AiEdit = new("AI 편집", "AI editing"), Make = new("만들기", "Create"), Fine = new("자세히 맞추기", "Fine-tune");
    public static readonly IReadOnlyDictionary<string, LocalText> OptionalRows = new Dictionary<string, LocalText> {
        ["play"] = ViewerTexts.RowPlay, ["scene"] = ViewerTexts.RowScene, ["speed"] = ViewerTexts.RowSpeed,
        ["part"] = ViewerTexts.RowPart, ["skip"] = ViewerTexts.RowSkip, ["create"] = Make, ["area"] = ViewerTexts.RowArea,
        ["ai"] = AiEdit, ["brightness"] = ViewerTexts.RowBrightness, ["adjust"] = ViewerTexts.RowAdjust,
        ["turn"] = ViewerTexts.RowRotation, ["zoom"] = ViewerTexts.RowZoom, ["move"] = ViewerTexts.RowMove,
        ["sound"] = ViewerTexts.RowSound, ["voice"] = ViewerTexts.RowClearVoice, ["sync"] = ViewerTexts.RowSoundTiming,
        ["sub"] = ViewerTexts.RowSubtitles, ["size"] = ViewerTexts.RowSubtitleSize, ["timing"] = ViewerTexts.RowSubtitleTiming,
        ["file"] = ViewerTexts.RowFile,
    };
    public static bool DefaultOn(string id) => id is not ("skip" or "move");
    public static bool Wants(SettingsSnapshot settings, string id) => DefaultOn(id) != settings.Get(AppSettings.MenuRows).Split(',').Contains(id);
    public static IReadOnlyList<ControlRow> Rows(SettingsSnapshot settings) {
        var rows = AllRows(settings);
        var commands = rows.SelectMany(row => row.Buttons).ToDictionary(b => b.Command);
        var visible = new List<ControlRow>();
        void Row(string id, Func<ViewerStatus, bool>? condition, params ControlButton[] buttons) {
            if (!Wants(settings, id)) return;
            string group = id switch {
                "create" or "area" or "ai" => "create",
                "brightness" or "adjust" or "turn" or "zoom" or "move" => "picture",
                "sound" or "voice" or "sync" or "sub" or "size" or "timing" => "sound",
                "file" => "file", _ => "play",
            };
            visible.Add(new(OptionalRows[id], buttons, condition, group));
        }
        ControlButton Button(string command) => commands[command];
        ControlButton Value(string command, Func<ViewerStatus, string> label) => Button(command) with { Label = label, AlsoSays = [] };
        ControlButton Minus(string command) => Value(command, _ => "−");
        ControlButton Plus(string command) => Value(command, _ => "+");
        ControlButton[] From(LocalText name) => rows.First(row => row.Name == name).Buttons.ToArray();
        var top = new List<ControlButton>();
        if (Wants(settings, "play")) top.Add(Button("play"));
        if (Wants(settings, "create")) top.AddRange([Button("coverWindow"), Button("movingWindow"), Button("saveJpg")]);
        top.Add(Button("recycle"));
        visible.Add(new(null, top));
        visible.Add(rows.Single(row => row.Buttons.Any(b => b.Command == "sourceScene")));
        Row("scene", Motion, Button("sceneBack"), Button("sceneForward"));
        Row("speed", Motion, Minus("slower"), Value("speedReset", s => $"{s.Speed:0.##}×"), Plus("faster"), Button("double"));
        // Buttons most people do not need: one [더 보기] group near the end, closed until opened.
        var more = new List<ControlButton>();
        if (Wants(settings, "part")) more.Add(B("findGaps", GapText, stays: false, enabled: IsVideo));
        Row("part", Motion, B("selectRange", CutTexts.Entry, stays: false), Button("partStart"), Button("partEnd"), Button("partClear"), Button("partRepeat"), Button("removePart"), Button("cutPart"));
        if (!Wants(settings, "create") && Wants(settings, "part")) {
            var part = visible[^1];
            visible[^1] = part with { Buttons = [.. part.Buttons, Button("movingWindow")] };
        }
        if (Wants(settings, "skip")) {
            int start = rows.ToList().FindIndex(r => r.Name == ViewerTexts.RowSkip);
            visible.Add(rows[start] with { Section = "play" });
            visible.Add(rows[start + 1] with { Section = "play" });
        }
        Row("create", null, Button("thumbnailBox"), Button("makeCover"));
        if (Wants(settings, "create")) more.Add(Button("sharpFrame"));
        Row("area", null, Value("areaEdit", _ => ViewerTexts.RowArea.Now), Button("areaPanel"), Button("areaLarge"), Button("areaClear"), Button("cutOriginal"));
        if (Wants(settings, "ai")) more.AddRange([Button("photoUpscale"), Button("photoErase")]);
        Row("brightness", null, Minus("darker"), Plus("brighter"), Button("brightnessStyle"), Button("lightFormula"),
            Value("brightnessReset", s => s.CanUndoLook ? L.P("보정 되돌리기", "Restore adjustments") : L.P("보정 모두 초기화", "Reset all adjustments")));
        Row("adjust", null, From(ViewerTexts.RowAdjust));
        Row("turn", null, Minus("turnLeft"), Value("turnReset", s => $"{s.Turn}°"), Plus("turnRight"), Button("turn90left"), Button("turn90"), Button("levelLine"));
        Row("zoom", null, Minus("zoomOut"), Value("zoomReset", s => $"{s.Zoom:0.##}×"), Plus("zoomIn"));
        Row("move", null, From(ViewerTexts.RowMove));
        Row("sound", Sound, Button("mute"), Minus("volumeDown"), D("volumeReset", s => $"{s.Volume:0}%"), Plus("volumeUp"));
        Row("voice", Sound, From(ViewerTexts.RowClearVoice));
        Row("sync", Sound, Minus("audioEarlier"), Value("audioReset", s => $"{s.AudioDelay:0.###} s"), Plus("audioLater"), Value("openAudioSync", _ => Fine.Now));
        Row("sub", Motion, From(ViewerTexts.RowSubtitles));
        Row("size", Subtitles, Minus("subSmaller"), Value("subSizeReset", s => $"{s.SubtitlePercent}%"), Plus("subBigger"));
        Row("timing", Subtitles, Minus("subEarlier"), Value("subReset", s => $"{s.SubtitleDelay:0.##} s"), Plus("subLater"));
        if (Wants(settings, "file")) {
            visible.Add(new(new("목록", "Lists"), [Button("playlists"), Button("slides")], Section: "play"));
            more.Add(Button("mirror"));
            Row("file", null, From(ViewerTexts.RowFile));
            visible.Add(new(new("창", "Window"), [Button("onTop"), Button("fullScreen"), Button("close")], Section: "file"));
        }
        if (more.Count > 0) visible.Add(new(MoreRow, more, Section: "more"));
        if (Wants(settings, "file")) visible.Add(new(new("도움", "Help"), [Button("lagFix"), Button("reportProblem")], Section: "help"));
        return visible;
    }

    // Back from the longest to the shortest, then forward from the shortest to the longest.
    static List<ControlButton> Skips(SettingsSnapshot settings, Func<int, bool> which, string? key = null) {
        var slots = Enumerable.Range(0, settings.Get(AppSettings.SkipCount)).Where(which).Select(i => (At: i, Time: settings.Get(AppSettings.SkipTimes[i]))).OrderBy(s => s.Time).ToList();
        var row = new List<ControlButton>();
        for (int i = slots.Count - 1; i >= 0; i--) row.Add(B(SkipSlots.Ids[slots[i].At].Back, "◀" + SkipSlots.Time(slots[i].Time), key: key));
        foreach (var slot in slots) row.Add(B(SkipSlots.Ids[slot.At].Forward, SkipSlots.Time(slot.Time) + "▶", key: key));
        return row;
    }

    // Control button labels with their shortcut keys; uses descriptive text labels.
    // each button says what it does.
    static IReadOnlyList<ControlRow> AllRows(SettingsSnapshot settings) {
        return [
            // On top; pale for a photo. Beside it, the part thrown away and the part kept as a new file, with the same names as
            // in the bottom row; pale without a part, and their tips say how one is set.
            new(null, [
                B("movingWindow", ViewerTexts.MovingOpen, stays: false, once: true, tip: ViewerTexts.MovingOpenTip),
                B("removePart", CutTexts.DropLabel(settings.Get(AppSettings.DiscardOriginal) == AppSettings.OriginalToBin), stays: false, once: true, tip: CutTexts.DiscardTipWith(settings.Get(AppSettings.DiscardOriginal) == AppSettings.OriginalToBin, KeyNames.Of(settings.ViewerKeys(), "partCycle")), enabled: CanCut) with { TipWhenOff = true },
                B("cutPart", CutTexts.KeepLabel(settings.Get(AppSettings.NewFileOriginal) == AppSettings.OriginalToBin), stays: false, once: true, tip: CutTexts.TipWith(settings.Get(AppSettings.NewFileOriginal) == AppSettings.OriginalToBin, KeyNames.Of(settings.ViewerKeys(), "partCycle")), enabled: CanCut) with { TipWhenOff = true },
            ], Motion),
            // Under it and alone, to throw files away one after another while looking through them.
            new(null, [B("recycle", ViewerTexts.Recycle, stays: false)]),
            // Only while the file on screen was made from another one: the way back to that one.
            new(null, [B("sourceScene", MadeTexts.MenuSource, stays: false, once: true, tip: MadeTexts.AboutSource, key: "")], s => s.HasSource),
            new(ViewerTexts.RowPlay, [
                D("play", s => (s.Paused || !s.Motion ? ViewerTexts.Play : ViewerTexts.Pause).Now, enabled: Motion),
                // (In the order of their first keys on the keyboard: , . /)
                B("saveJpg", ViewerTexts.SaveJpg, once: true),
                B("coverWindow", CoverTexts.OpenWindow, stays: false, once: true, tip: CoverTexts.OpenWindowTip),
                D("makeCover", s => (s.BoxReady ? CoverTexts.SetBoxNow : CoverTexts.SetNow).Now, stays: false, once: true, tip: CoverTexts.SetNowTip) with {
                    TipNow = s => s.BoxReady ? CoverTexts.SetBoxNowTip : CoverTexts.SetNowTip, AlsoSays = [CoverTexts.SetNow, CoverTexts.SetBoxNow],
                },
            ]),
            new(ViewerTexts.RowScene, [
                B("sceneBack", ViewerTexts.PreviousScene),
                B("sceneForward", ViewerTexts.NextScene),
                B("sharpFrame", SharpFrameTexts.MenuOpen, stays: false, once: true, tip: SharpFrameTexts.MenuOpenTip, enabled: IsVideo, key: ""),
            ], Motion),
            // One line (it wraps where the window is narrow).
            new(ViewerTexts.RowPart, [
                Cycled(B("partStart", ViewerTexts.Start, once: true)), Cycled(B("partEnd", ViewerTexts.End, once: true)),
                Cycled(B("partClear", ViewerTexts.ClearPart, once: true, enabled: AnyPart)),
                D("partRepeat", s => ViewerTexts.RepeatPart.Now, enabled: WholePart, key: ""),
                B("saveGif", ViewerTexts.SaveGif, once: true, enabled: WholePart),
            ], Motion),
            new(ViewerTexts.RowArea, [
                B("thumbnailBox", new LocalText("썸네일 영역 그리기", "Draw a thumbnail box"), stays: false, enabled: s => s.AreaAvailable && s.Cover == null, key: ""),
                D("areaEdit", s => (s.AreaEditing ? ViewerTexts.AreaStop : ViewerTexts.RowArea).Now, stays: false, enabled: s => s.AreaAvailable, key: ""),
                D("areaLarge", s => (s.AreaEnlarged ? ViewerTexts.AreaSmall : ViewerTexts.AreaLarge).Now, stays: false, enabled: s => s.Area != null, key: ""),
                B("areaClear", ViewerTexts.ClearArea, stays: false, enabled: s => s.Area != null, key: ""),
                B("areaPanel", ViewerTexts.AreaNumbers, stays: false, enabled: s => s.AreaAvailable || s.Cover != null, key: ""),
                // The photo's original cut to the box, in place; pale without a box, for a video, and for kinds not cut yet. On a
                // video the same button keeps the box in a new file.
                D("cutOriginal", s => PhotoCutTexts.Button.Now, stays: false, tip: PhotoCutTexts.Tip, enabled: CanCutOriginal) with {
                    TipWhenOff = true, TipNow = s => PhotoCutTexts.Tip,
                    AlsoSays = [PhotoCutTexts.Button, EditTexts.Box],
                },
                B("photoUpscale", PhotoAiTexts.MenuUpscale, stays: false, once: true, tip: PhotoAiTexts.MenuUpscaleTip, enabled: IsPhotoOrVideo) with { TipWhenOff = true },
                B("photoErase", PhotoAiTexts.MenuErase, stays: false, once: true, tip: PhotoAiTexts.MenuEraseTip, enabled: IsPhotoOrVideo) with { TipWhenOff = true },
            ]),
            new(ViewerTexts.RowSkip, Skips(settings, i => i is 0 or > 3), Motion),
            new(null, Skips(settings, i => i is 1 or 2 or 3, ""), Motion),
            new(ViewerTexts.RowSpeed, [
                Reset("speedReset", s => s.CanUndoSpeed), B("slower", ViewerTexts.Slower), B("faster", ViewerTexts.Faster),
                D("double", s => (Math.Abs(s.Speed - 2) < 0.001 ? "✓ " : "") + ViewerTexts.Twice.Now),
            ], Motion),
            new(ViewerTexts.RowBrightness, [
                D("brightnessReset", s => (s.CanUndoLook ? ViewerTexts.Undo : ViewerTexts.AllNormal).Now),
                B("darker", ViewerTexts.Darker), B("brighter", ViewerTexts.Brighter),
                D("brightnessStyle", s => ViewerTexts.StyleButtonWords(s.Style)),
                B("lightFormula", LightTexts.Title, stays: false, once: true, tip: LightTexts.OpenTip),
            ]),
            new(ViewerTexts.RowAdjust, [
                B("openAdjust", ViewerTexts.AdjustOpen, stays: false, tip: ViewerTexts.AdjustOpenTip, key: ""),
                D("autoAdjust", s => (s.CanUndoAuto ? ViewerTexts.AutoUndo : ViewerTexts.AutoAdjust).Now, tip: ViewerTexts.AutoTip) with {
                    AlsoSays = [ViewerTexts.AutoAdjust, ViewerTexts.AutoUndo],
                },
                D("sharpen", s => ViewerTexts.Sharpness.Now + (s.Adjust.Sharpness > 0 ? " ✓" : "")),
                B("copyLook", CoverTexts.MenuCopyLook, stays: false, once: true, tip: ViewerTexts.CopyLookTip),
            ]),
            new(ViewerTexts.Contrast, [B("contrastDown", ViewerTexts.Lower), B("contrastUp", ViewerTexts.Higher)]),
            new(ViewerTexts.Saturation, [B("saturationDown", ViewerTexts.Paler), B("saturationUp", ViewerTexts.Deeper)]),
            new(ViewerTexts.Temperature, [B("cooler", ViewerTexts.Cooler), B("warmer", ViewerTexts.Warmer)]),
            new(ViewerTexts.RowRotation, [
                Reset("turnReset", s => s.CanUndoTurn, ""), B("turnLeft", ViewerTexts.TurnLeft), B("turnRight", ViewerTexts.TurnRight),
                B("turn90left", ViewerTexts.TurnLeft90, once: true), B("turn90", ViewerTexts.TurnRight90, once: true),
                // (the window goes, so the line can be drawn on the picture.)
                B("levelLine", ViewerTexts.LevelLine, stays: false, once: true, tip: ViewerTexts.LevelTip),
            ]),
            new(ViewerTexts.RowZoom, [Reset("zoomReset", s => s.CanUndoZoom), B("zoomOut", ViewerTexts.Smaller), B("zoomIn", ViewerTexts.Bigger)]),
            new(ViewerTexts.RowMove, [
                B("panLeft", ViewerTexts.PanLeft), B("panRight", ViewerTexts.PanRight), B("panUp", ViewerTexts.PanUp), B("panDown", ViewerTexts.PanDown),
                B("panReset", ViewerTexts.Middle, once: true),
            ]),
            new(ViewerTexts.RowSound, [
                Switch("mute", s => !s.Muted),
                B("volumeDown", ViewerTexts.Quieter), B("volumeUp", ViewerTexts.Louder),
                B("openAudioSync", ViewerTexts.SoundSyncOpen, stays: false, tip: ViewerTexts.SoundSyncOpenTip, key: ""),
            ], Sound),
            // (The window puts the line of its strength behind it.)
            new(ViewerTexts.RowClearVoice, [Switch("clearVoice", s => s.ClearVoice)], Sound),
            new(ViewerTexts.RowSoundTiming, [
                B("audioEarlier", ViewerTexts.Earlier), B("audioLater", ViewerTexts.Later), B("audioReset", ViewerTexts.Reset, once: true),
            ], Sound),
            new(ViewerTexts.RowSubtitles, [
                B("openSubtitles", ViewerTexts.OpenSubtitleExplorer, stays: false, key: ""),
                D("subtitlesShow", s => ViewerTexts.SubtitleShow.Now + (s.SubtitlesVisible ? " ✓" : ""), enabled: Subtitles),
                B("aiGenerateSubtitles", AiConnectTexts.SttMenuButton, stays: false, once: true, tip: AiConnectTexts.SttMenuTip, enabled: Motion),
                B("aiGenerateSubtitlesChoose", AiConnectTexts.SttChooseButton, stays: false, once: true, tip: AiConnectTexts.SttChooseTip, enabled: Motion, key: ""),
                B("aiSubtitles", AiConnectTexts.SubButton, stays: false, once: true, tip: AiConnectTexts.SubTip, enabled: s => s.Motion && s.Subtitle != null, key: ""),
            ], Motion),
            new(ViewerTexts.RowSubtitleSize, [
                Reset("subSizeReset", s => s.CanUndoSubSize, ""), B("subSmaller", ViewerTexts.Smaller, key: ""), B("subBigger", ViewerTexts.Bigger, key: ""),
            ], Subtitles),
            new(ViewerTexts.RowSubtitleTiming, [
                B("subEarlier", ViewerTexts.Earlier), B("subLater", ViewerTexts.Later), B("subReset", ViewerTexts.Reset, once: true),
            ], Subtitles),
            new(null, [
                B("playlists", SlideTexts.Title, stays: false, once: true, key: ""),
                B("slides", SlideTexts.Show, stays: false, once: true, key: ""),
                B("mirror", SlideTexts.TV, stays: false, once: true, tip: SlideTexts.TVTip, key: ""),
            ]),
            new(ViewerTexts.RowFile, [
                D("previous", _ => "◀ " + ViewerTexts.Previous.Now, stays: false, once: true, enabled: s => s.Index > 0),
                D("next", _ => ViewerTexts.Next.Now + " ▶", stays: false, once: true, enabled: s => s.Index < s.Count - 1),
                B("info", ViewerTexts.Info, stays: false),
                B("fileLocation", ViewerTexts.FileLocation, stays: false, tip: ViewerTexts.FileLocationTip, key: ""),
                B("shareWindows", WorkTexts.ShareWindows, stays: false, once: true, tip: WorkTexts.AboutShareFile, key: ""),
                B("album", ViewerTexts.AlbumOpen, stays: false, tip: ViewerTexts.TipAlbum, key: ""),
                B("folderDown", ViewerTexts.FolderDown, stays: false, tip: ViewerTexts.FolderDownTip, key: ""),
            ]),
            new(null, [
                D("onTop", s => (s.OnTop ? ViewerTexts.OnTopNow : ViewerTexts.OnTop).Now) with { AlsoSays = [ViewerTexts.OnTop, ViewerTexts.OnTopNow] },
                D("fullScreen", s => ViewerTexts.FullScreen.Now + (s.FullScreen ? " ✓" : ""), stays: false),
                B("close", ViewerTexts.Close, stays: false),
                // [Reduce lag] is here always (the bar has no button for it; the small window comes up only when a lag was judged).
                B("lagFix", ViewerTexts.LagFixButton, stays: false, once: true, tip: ViewerTexts.LagFixTip, enabled: Motion, key: ""),
                B("reportProblem", ReportTexts.Menu, stays: false, once: true),
            ]),
        ];
    }

    // ----- the right-click menu: one thin column, with submenus that open to the side -----

    /// <summary>The numbers that can be typed in the menu, with their range and unit (what <c>ViewerEngine.SetNumber</c> takes).</summary>
    public static readonly IReadOnlyDictionary<string, NumberLine> Numbers = new Dictionary<string, NumberLine> {
        ["speed"] = new("speed", 0.2, 4, "×", s => s.Speed, "0.##"),
        ["volume"] = new("volume", 0, 100, "%", s => s.Volume, "0"),
        ["voice"] = new("voice", 1, 100, "", s => s.ClearVoiceLevel, "0"),
        ["audio"] = new("audio", -30, 30, "s", s => s.AudioDelay, "0.###"),
        ["subDelay"] = new("subDelay", -600, 600, "s", s => s.SubtitleDelay, "0.##"),
        ["subSize"] = new("subSize", 50, 300, "%", s => s.SubtitlePercent, "0"),
        ["turn"] = new("turn", -359, 359, "°", s => TurnShown(s.Turn), "0"),
        ["zoom"] = new("zoom", 0.1, 8, "×", s => s.Zoom, "0.##"),
        ["brightness"] = new("brightness", -100, 100, "", s => SpotModel.Field(s.Adjust, 0), "0"),
    };
    static int TurnShown(int turn) => turn > 180 ? turn - 360 : turn;

    public static readonly LocalText MenuPlayPause = new("재생 / 일시정지", "Play / pause");
    public static readonly LocalText MenuPlay = new("재생", "Playback");
    public static readonly LocalText MenuSubtitles = new("자막", "Subtitles");
    public static readonly LocalText MenuSound = new("소리", "Sound");
    public static readonly LocalText MenuPicture = new("화면 · 보정", "Picture · adjust");
    public static readonly LocalText MenuCreate = new("만들기 · 자르기", "Create · crop");
    public static readonly LocalText MenuFile = new("파일 · 창", "File · window");
    public static readonly LocalText MenuNumber = new("숫자로 넣기", "Type a number");
    public static readonly LocalText MenuSoundOn = new("소리 켜짐", "Sound on");
    public static readonly LocalText MenuVolume = new("볼륨", "Volume");
    public static readonly LocalText MenuSpeaker = new("스피커 선택", "Choose speaker");
    public static readonly LocalText MenuSpeed = new("배속", "Speed");
    public static readonly LocalText MenuSubSize = new("크기", "Size");
    public static readonly LocalText MenuSync = new("싱크", "Sync");
    public static readonly LocalText MenuHelp = new("재생 문제 및 의견 보내기", "Playback help and feedback");
    public static readonly LocalText MenuExportNext = new("다음 썸네일을 원본 화질로도 저장", "Also save the next thumbnail at full resolution");
    public static readonly LocalText MenuCropStart = new("가장자리 그리기", "Draw the edges");
    public static readonly LocalText MenuSelectRange = new("구간 정하기", "Set a part");
    public static readonly LocalText MenuWhy = new("버벅인 까닭", "Why it stuttered");

    /// <summary>
    /// The right-click menu, as data: what is in it and where. Every button of <see cref="Rows"/> is somewhere in it (a test
    /// checks that nothing is missing), so settings that leave a row out leave its lines out here too. Lines that change a value
    /// keep the menu open; a submenu with a number in it says the number on its line.
    /// </summary>
    public static IReadOnlyList<MenuNode> Menu(SettingsSnapshot settings) {
        var rows = Rows(settings);
        // (A button as it is in its own row, with its own words; the few made only for the rows, as they are there.)
        var all = AllRows(settings).SelectMany(r => r.Buttons).Concat(rows.SelectMany(r => r.Buttons)).GroupBy(b => b.Command).ToDictionary(g => g.Key, g => g.First());
        var wanted = rows.SelectMany(r => r.Buttons).Select(b => b.Command).ToHashSet();
        // (The skip buttons are made from the settings: the ones of the rows, as they are.)
        var skips = rows.Where(r => r.Name == ViewerTexts.RowSkip || r.Name == null && r.Buttons.Count > 0 && r.Buttons.All(b => SkipSlots.Of(b.Command) != null)).SelectMany(r => r.Buttons).ToList();
        // (A line is there while its row would be: the row's condition, such as "a video", goes with it.)
        var shownBy = new Dictionary<string, Func<ViewerStatus, bool>?>();
        foreach (var row in rows) foreach (var b in row.Buttons) shownBy.TryAdd(b.Command, row.Shown);
        shownBy["play"] = Motion;
        shownBy["movingWindow"] = Motion;
        MenuNode? C(string command, LocalText? label = null, Func<ViewerStatus, bool>? on = null, Func<ViewerStatus, string>? says = null) {
            if (!wanted.Contains(command) || !all.TryGetValue(command, out var button)) return null;
            return new MenuNode { Kind = MenuNodeKind.Command, Button = button, Label = says ?? (label is { } l ? _ => l.Now : null), Checked = on, Shown = shownBy.GetValueOrDefault(command) };
        }
        MenuNode Sub(LocalText name, Func<ViewerStatus, bool>? shown, Func<ViewerStatus, string>? value, params MenuNode?[] under) =>
            new() { Kind = MenuNodeKind.Sub, Name = name, Shown = shown, Value = value, Under = Tidy(under) };
        MenuNode Number(string id, Func<ViewerStatus, bool>? enabled = null) => new() { Kind = MenuNodeKind.Number, Name = MenuNumber, Number = Numbers[id], Enabled = enabled };
        MenuNode Special(string id, LocalText name, Func<ViewerStatus, bool>? shown = null) => new() { Kind = MenuNodeKind.Special, Special = id, Name = name, Shown = shown };
        string Value(string id, ViewerStatus s) => Numbers[id].Text(s);
        var divider = MenuNode.Divider;

        var play = Sub(MenuPlay, null, null,
            C("sceneBack"), C("sceneForward"),
            wanted.Contains("slower") ? Sub(MenuSpeed, Motion, s => Value("speed", s),
                C("slower"), C("faster"), C("double", ViewerTexts.Twice, s => Math.Abs(s.Speed - 2) < 0.001),
                C("speedReset", says: s => s.CanUndoSpeed ? L.P("이전 재생 속도로", "Restore previous speed") : L.P("재생 속도를 1배로", "Reset speed to 1×")),
                divider, Number("speed")) : null,
            wanted.Contains("partStart") ? Sub(ViewerTexts.RowPart, Motion, null,
                C("selectRange", MenuSelectRange), divider, C("partStart"), C("partEnd"), C("partClear"), C("partRepeat", ViewerTexts.RepeatPart, s => s.PartRepeat),
                divider, C("saveGif"), C("removePart"), C("cutPart")) : null,
            skips.Count > 0 ? new MenuNode { Kind = MenuNodeKind.Sub, Name = ViewerTexts.RowSkip, Shown = Motion,
                Under = skips.Select(b => new MenuNode { Kind = MenuNodeKind.Command, Button = b, Shown = Motion }).ToList() } : null,
            divider, C("playlists"), C("slides"));
        var subtitles = Sub(MenuSubtitles, Motion, null,
            C("subtitlesShow", ViewerTexts.SubtitleShow, s => s.SubtitlesVisible),
            divider, C("aiGenerateSubtitles"), C("openSubtitles"), C("aiGenerateSubtitlesChoose"), C("aiSubtitles"),
            divider,
            wanted.Contains("subBigger") ? Sub(ViewerTexts.RowSubtitleSize, Subtitles, s => Value("subSize", s),
                C("subSmaller"), C("subBigger"),
                C("subSizeReset", says: s => s.CanUndoSubSize ? L.P("이전 자막 크기로", "Restore previous subtitle size") : L.P("자막을 기본 크기로", "Reset subtitle size")),
                divider, Number("subSize")) : null,
            wanted.Contains("subLater") ? Sub(ViewerTexts.RowSubtitleTiming, Subtitles, s => Value("subDelay", s),
                C("subEarlier"), C("subLater"), C("subReset", says: _ => L.P("자막 지연 0초와 이전 값 사이 전환", "Toggle subtitle delay between zero and the previous value")),
                divider, Number("subDelay")) : null);
        var sound = Sub(MenuSound, Sound, null,
            C("mute", MenuSoundOn, s => !s.Muted),
            wanted.Contains("volumeUp") ? Sub(MenuVolume, Sound, s => Value("volume", s),
                C("volumeDown"), C("volumeUp"), C("volumeReset", says: _ => L.P("음량 100%와 이전 음량 사이 전환", "Toggle between 100% and the previous volume")),
                divider, Number("volume")) : null,
            wanted.Contains("clearVoice") ? Sub(ViewerTexts.RowClearVoice, Sound, s => s.ClearVoice ? Value("voice", s) : "",
                C("clearVoice", ViewerTexts.RowClearVoice, s => s.ClearVoice), divider,
                Number("voice") with { Name = ViewerTexts.Strength }) : null,
            Special("speakers", MenuSpeaker, Sound),
            wanted.Contains("audioLater") ? Sub(ViewerTexts.RowSoundTiming, Sound, s => Value("audio", s),
                C("audioEarlier"), C("audioLater"), C("audioReset", says: _ => L.P("소리 지연 0초와 이전 값 사이 전환", "Toggle audio delay between zero and the previous value")),
                divider, Number("audio"), C("openAudioSync")) : null);
        var picture = Sub(MenuPicture, null, null,
            wanted.Contains("brighter") ? Sub(ViewerTexts.RowBrightness, null, s => Value("brightness", s),
                C("darker"), C("brighter"), divider, Number("brightness")) : null,
            C("brightnessStyle"), C("lightFormula"),
            C("brightnessReset", says: s => s.CanUndoLook ? L.P("보정 되돌리기", "Restore adjustments") : L.P("보정 모두 초기화", "Reset all adjustments")),
            divider, C("openAdjust"), C("autoAdjust"), C("sharpen", ViewerTexts.Sharpness, s => s.Adjust.Sharpness > 0), C("copyLook"),
            wanted.Contains("contrastUp") ? Sub(ViewerTexts.Contrast, null, s => s.Adjust.Contrast.ToString(System.Globalization.CultureInfo.CurrentCulture), C("contrastDown"), C("contrastUp")) : null,
            wanted.Contains("saturationUp") ? Sub(ViewerTexts.Saturation, null, s => s.Adjust.Saturation.ToString(System.Globalization.CultureInfo.CurrentCulture), C("saturationDown"), C("saturationUp")) : null,
            wanted.Contains("warmer") ? Sub(ViewerTexts.Temperature, null, s => s.Adjust.Temperature.ToString(System.Globalization.CultureInfo.CurrentCulture), C("cooler"), C("warmer")) : null,
            divider,
            wanted.Contains("turnLeft") ? Sub(ViewerTexts.RowRotation, null, s => Value("turn", s),
                C("turnLeft"), C("turnRight"), C("turn90left"), C("turn90"),
                C("turnReset", says: s => s.CanUndoTurn ? L.P("이전 각도로", "Restore previous rotation") : L.P("회전 각도를 0°로", "Reset rotation to 0°")),
                divider, Number("turn"), C("levelLine")) : null,
            wanted.Contains("zoomIn") ? Sub(ViewerTexts.RowZoom, null, s => Value("zoom", s),
                C("zoomOut"), C("zoomIn"),
                C("zoomReset", says: s => s.CanUndoZoom ? L.P("이전 배율로", "Restore previous zoom") : L.P("배율을 1배로", "Reset zoom to 1×")),
                divider, Number("zoom")) : null,
            wanted.Contains("panLeft") ? Sub(ViewerTexts.RowMove, null, null, C("panLeft"), C("panRight"), C("panUp"), C("panDown"), C("panReset")) : null);
        var create = Sub(MenuCreate, null, null,
            wanted.Contains("areaEdit") ? Sub(ViewerTexts.RowArea, null, null,
                C("areaEdit", says: s => (s.AreaEditing ? ViewerTexts.AreaStop : MenuCropStart).Now), C("areaPanel"),
                C("areaLarge"), C("areaClear"), divider, C("cutOriginal")) : null,
            C("thumbnailBox"), C("makeCover"),
            wanted.Contains("thumbnailBox") ? Special("exportNext", MenuExportNext) : null);
        var file = Sub(MenuFile, null, null,
            C("previous", ViewerTexts.Previous), C("next", ViewerTexts.Next), divider,
            C("info"), C("fileLocation"), C("shareWindows"), divider,
            C("album"), C("folderDown"), C("onTop", ViewerTexts.OnTop, s => s.OnTop), C("fullScreen", ViewerTexts.FullScreen, s => s.FullScreen));
        var more = Sub(MoreRow, null, null,
            C("findGaps"), C("sharpFrame"), C("photoUpscale"), C("photoErase"), C("mirror"),
            wanted.Contains("reportProblem") ? divider : null,
            wanted.Contains("reportProblem") ? Sub(MenuHelp, null, null,
                C("lagFix"), C("reportProblem"), Special("stutter", MenuWhy, s => s.Stutter.Length > 0)) : null);
        return Tidy([
            C("play", MenuPlayPause), divider,
            C("coverWindow"), C("movingWindow"), C("saveJpg"), C("sourceScene"), divider,
            play, subtitles, sound, picture, create, file, more, divider,
            C("recycle"), C("close"),
        ]);
    }

    // Without the lines that are not there, submenus with nothing in them, and dividers at either end or two in a row.
    static List<MenuNode> Tidy(IEnumerable<MenuNode?> nodes) {
        var kept = new List<MenuNode>();
        foreach (var node in nodes) {
            if (node == null || node.Kind == MenuNodeKind.Sub && !node.Under.Any(n => n.Kind != MenuNodeKind.Divider)) continue;
            if (node.Kind == MenuNodeKind.Divider && (kept.Count == 0 || kept[^1].Kind == MenuNodeKind.Divider)) continue;
            kept.Add(node);
        }
        while (kept.Count > 0 && kept[^1].Kind == MenuNodeKind.Divider) kept.RemoveAt(kept.Count - 1);
        return kept;
    }

    /// <summary>Every command somewhere in the menu, submenus included.</summary>
    public static IEnumerable<string> MenuCommands(IEnumerable<MenuNode> nodes) =>
        nodes.SelectMany(n => n.Kind == MenuNodeKind.Command ? [n.Button!.Command] : MenuCommands(n.Under));

    /// <summary>The key written behind a button's words: the one its command has now, or what the button says.</summary>
    public static string KeyOf(ControlButton button, KeyMap keys) {
        if (button.Key != null) return button.Key;
        var command = Commands.Find(button.Command);
        return command == null ? "" : KeyNames.Label(keys.ChordOf(command));
    }

    /// <summary>The key of the command a button wears now and then (<see cref="ControlButton.Wears"/>); empty for none.</summary>
    public static string WornKeyOf(ControlButton button, KeyMap keys) => button.Wears is { } id ? KeyNames.Of(keys, id) : "";

    /// <summary>All a button's keys behind its words: its own, and the one it wears now.</summary>
    public static string KeysNow(string own, string worn, bool wearing) =>
        !wearing || worn.Length == 0 ? own : own.Length == 0 ? worn : own + ", " + worn;
}
