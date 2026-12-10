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

public sealed record ControlRow(LocalText? Name, IReadOnlyList<ControlButton> Buttons, Func<ViewerStatus, bool>? Shown = null);

/// <summary>
/// What is in the right-click controls window, declared once: every command of the large view has a button
/// here with its key behind its words, so everything a key does can also be done with the mouse alone, and the keys can
/// be learned from it (a test checks that no command is missing). The keys shown are the ones in force now.
/// </summary>
public static class ControlsList {
    /// <summary>Commands only this window has (no key of their own).</summary>
    public static readonly IReadOnlySet<string> Own = new HashSet<string> {
        "turnReset", "partRepeat", "areaEdit", "areaLarge", "areaClear", "subBigger", "subSmaller", "subSizeReset", "subtitlesShow",
        "openAdjust", "openSubtitles", "openAudioSync", "aiSubtitles", "aiGenerateSubtitles", "aiLagDiagnose", "lagFix", "sharpFrame", "folderDown", "album", "fileLocation", "shareWindows", "areaPanel", "clearVoiceLevel", "sourceScene",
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

    // The same rows whatever is on, so the window looks the same for a photo and a video.
    static ControlRow Same(ControlRow row) {
        if (row.Shown is not { } needs || !(needs == Motion || needs == Sound)) return row;
        return new ControlRow(row.Name, row.Buttons.Select(b => { var own = b.Enabled; return b with { Enabled = s => needs(s) && (own?.Invoke(s) ?? true) }; }).ToList());
    }

    public static IReadOnlyList<ControlRow> Rows(SettingsSnapshot settings) => AllRows(settings).Select(Same).ToList();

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
                B("removePart", CutTexts.Discard, stays: false, once: true, tip: CutTexts.DiscardTipWith(settings.Get(AppSettings.DiscardOriginal) == AppSettings.OriginalToBin, KeyNames.Of(settings.ViewerKeys(), "partCycle")), enabled: CanCut) with { TipWhenOff = true },
                B("cutPart", CutTexts.Button, stays: false, once: true, tip: CutTexts.TipWith(settings.Get(AppSettings.NewFileOriginal) == AppSettings.OriginalToBin, KeyNames.Of(settings.ViewerKeys(), "partCycle")), enabled: CanCut) with { TipWhenOff = true },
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
                D("partRepeat", s => ViewerTexts.RepeatPart.Now + (s.PartRepeat ? " ✓" : ""), enabled: WholePart, key: ""),
                B("saveGif", ViewerTexts.SaveGif, once: true, enabled: WholePart),
            ], Motion),
            new(ViewerTexts.RowArea, [
                D("areaEdit", s => (s.AreaEditing ? ViewerTexts.AreaStop : s.Area == null ? ViewerTexts.AreaStart : ViewerTexts.AreaEdit).Now, stays: false, enabled: s => s.AreaAvailable && !s.AreaEnlarged, key: ""),
                D("areaLarge", s => (s.AreaEnlarged ? ViewerTexts.AreaSmall : ViewerTexts.AreaLarge).Now, stays: false, enabled: s => s.Area != null, key: ""),
                B("areaClear", ViewerTexts.ClearArea, stays: false, enabled: s => s.Area != null, key: ""),
                B("areaPanel", ViewerTexts.AreaNumbers, stays: false, enabled: s => s.AreaAvailable || s.Cover != null, key: ""),
                // The photo's original cut to the box, in place; pale without a box, for a video, and for kinds not cut yet. On a
                // video the same button keeps the box in a new file.
                D("cutOriginal", s => (s.VideoOn ? EditTexts.Box : PhotoCutTexts.Button).Now, stays: false, tip: PhotoCutTexts.Tip, enabled: CanCutOriginal) with {
                    TipWhenOff = true, TipNow = s => s.VideoOn ? EditTexts.BoxTip(settings.Get(AppSettings.NewFileOriginal) == AppSettings.OriginalToBin) : PhotoCutTexts.Tip,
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
                D("subtitlesShow", s => ViewerTexts.SubtitleShow.Now + (s.SubtitlesVisible ? " ✓" : ""), enabled: Subtitles, key: ""),
                B("aiGenerateSubtitles", AiConnectTexts.SttMenuButton, stays: false, once: true, tip: AiConnectTexts.SttMenuTip, enabled: Motion, key: ""),
                B("aiSubtitles", AiConnectTexts.SubButton, stays: false, once: true, tip: AiConnectTexts.SubTip, enabled: s => s.Motion && s.Subtitle != null, key: ""),
            ], Motion),
            new(ViewerTexts.RowSubtitleSize, [
                Reset("subSizeReset", s => s.CanUndoSubSize, ""), B("subSmaller", ViewerTexts.Smaller, key: ""), B("subBigger", ViewerTexts.Bigger, key: ""),
            ], Subtitles),
            new(ViewerTexts.RowSubtitleTiming, [
                B("subEarlier", ViewerTexts.Earlier), B("subLater", ViewerTexts.Later), B("subReset", ViewerTexts.Reset, once: true),
            ], Subtitles),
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
                B("aiLagDiagnose", AiConnectTexts.LagButton, stays: false, once: true, tip: AiConnectTexts.LagTip, enabled: Motion, key: ""),
                B("reportProblem", ReportTexts.Menu, stays: false, once: true),
            ]),
        ];
    }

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
