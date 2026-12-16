namespace AlbumPlayer.Core;

/// <summary>Which window a command belongs to.</summary>
public enum CommandScope { Viewer, Folder }

/// <summary>Where a command sits in the right-click controls window. Every command has a place there,
/// so everything a key does can also be done with the mouse.</summary>
public enum CommandGroup { Files, Playback, Adjust, Speed, View, Sound, Subtitles, Capture, Window }

/// <summary>
/// One command: its name in both languages, its first key, and the window it works in. Shortcuts, the controls
/// window, menus, the shortcut table in the guide and "change shortcuts" all come from this one list.
/// </summary>
public sealed class CommandDef {
    public required string Id { get; init; }
    public required LocalText Name { get; init; }
    /// <summary>The first key with the Shift, Ctrl or Alt that go with it, as one whole. <see cref="KeyChord.None"/>
    /// for a command that starts without a key (it is in the controls window, and the person may give it one).</summary>
    public required KeyChord Default { get; init; }
    /// <summary>Other keys that do the same thing while the command still has its first key (the number pad's /).</summary>
    public KeyChord[] Also { get; init; } = [];
    /// <summary>The first key the command had in an earlier version. Where a key the person gave to another command back
    /// then is this command's first key now, this command has that earlier key instead (none when that is taken too).</summary>
    public KeyChord Former { get; init; }
    /// <summary>The command had no key in an earlier version. Where a key the person gave to another command back then is
    /// this command's first key now, the person's key stays and this command goes on without one.</summary>
    public bool FormerNone { get; init; }
    public CommandScope Scope { get; init; } = CommandScope.Viewer;
    public required CommandGroup Group { get; init; }
    /// <summary>Done once per press; a held key does not repeat it.</summary>
    public bool OncePerPress { get; init; }
}

/// <summary>
/// The large view's commands, in the order of the shortcut list in the guide. Standard media-player defaults are kept
/// where familiar; app-specific defaults use a single key (or Shift+key). All shortcuts are user-customizable.
///
/// A and S rotate the picture slightly left/right by the configured step. / creates a thumbnail of the current scene in the background
/// while the video plays on. What used to be "capture" saves the scene as a new JPG file, on. (period) (the two
/// changed places, so, saves the JPG,. opens the thumbnail column and / sets the thumbnail, in the order of the
/// keyboard). The part has one key, ' (start → end → clear); its start and end keep their commands (the controls
/// window has them) but start without a key.; saves the part as a new GIF file, Enter is full screen, and subtitle
/// timing has no keys. The names of these four are the direction only; the exact words are settled later.
/// </summary>
public static class Commands {
    // Each command by its name, so what refers to one (the guide for a person's own AI) does not build once it is gone.
    // Their order is the list's below.
    public static readonly CommandDef Previous = A("previous", "이전 파일", "Previous file", KeyCode.K, CommandGroup.Files);
    public static readonly CommandDef Next = A("next", "다음 파일", "Next file", KeyCode.L, CommandGroup.Files);
    public static readonly CommandDef Play = Once("play", "재생 / 일시정지", "Play / pause", KeyCode.Space, CommandGroup.Playback);
    public static readonly CommandDef Back = A("back", "뒤로 건너뛰기", "Skip back", KeyCode.Left, CommandGroup.Playback);
    public static readonly CommandDef Forward = A("forward", "앞으로 건너뛰기", "Skip forward", KeyCode.Right, CommandGroup.Playback);
    public static readonly CommandDef Back30 = M("back30", "30초 뒤로", "30 seconds back", KeyMods.Ctrl, KeyCode.Left, CommandGroup.Playback);
    public static readonly CommandDef Forward30 = M("forward30", "30초 앞으로", "30 seconds forward", KeyMods.Ctrl, KeyCode.Right, CommandGroup.Playback);
    public static readonly CommandDef Back60 = M("back60", "1분 뒤로", "1 minute back", KeyMods.Shift, KeyCode.Left, CommandGroup.Playback);
    public static readonly CommandDef Forward60 = M("forward60", "1분 앞으로", "1 minute forward", KeyMods.Shift, KeyCode.Right, CommandGroup.Playback);
    public static readonly CommandDef Back300 = M("back300", "5분 뒤로", "5 minutes back", KeyMods.Ctrl | KeyMods.Alt, KeyCode.Left, CommandGroup.Playback);
    public static readonly CommandDef Forward300 = M("forward300", "5분 앞으로", "5 minutes forward", KeyMods.Ctrl | KeyMods.Alt, KeyCode.Right, CommandGroup.Playback);
    public static readonly CommandDef Skip5back = A("skip5back", "건너뛰기 5: 뒤로", "Skip 5: back", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip5forward = A("skip5forward", "건너뛰기 5: 앞으로", "Skip 5: forward", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip6back = A("skip6back", "건너뛰기 6: 뒤로", "Skip 6: back", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip6forward = A("skip6forward", "건너뛰기 6: 앞으로", "Skip 6: forward", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip7back = A("skip7back", "건너뛰기 7: 뒤로", "Skip 7: back", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip7forward = A("skip7forward", "건너뛰기 7: 앞으로", "Skip 7: forward", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip8back = A("skip8back", "건너뛰기 8: 뒤로", "Skip 8: back", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip8forward = A("skip8forward", "건너뛰기 8: 앞으로", "Skip 8: forward", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip9back = A("skip9back", "건너뛰기 9: 뒤로", "Skip 9: back", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip9forward = A("skip9forward", "건너뛰기 9: 앞으로", "Skip 9: forward", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip10back = A("skip10back", "건너뛰기 10: 뒤로", "Skip 10: back", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef Skip10forward = A("skip10forward", "건너뛰기 10: 앞으로", "Skip 10: forward", KeyCode.None, CommandGroup.Playback);
    public static readonly CommandDef SceneBack = A("sceneBack", "한 장면 뒤로", "One scene back", KeyCode.D, CommandGroup.Playback);
    public static readonly CommandDef SceneForward = A("sceneForward", "한 장면 앞으로", "One scene forward", KeyCode.F, CommandGroup.Playback);
    public static readonly CommandDef BrightnessReset = Once("brightnessReset", "보정 모두 원래대로 (한 번 더: 되돌리기)", "All adjustments back to normal (again: undo)", KeyCode.Q, CommandGroup.Adjust);
    public static readonly CommandDef Darker = A("darker", "어둡게", "Darker", KeyCode.W, CommandGroup.Adjust);
    public static readonly CommandDef Brighter = A("brighter", "밝게", "Brighter", KeyCode.E, CommandGroup.Adjust);
    public static readonly CommandDef ContrastDown = A("contrastDown", "대비 낮게", "Less contrast", KeyCode.R, CommandGroup.Adjust);
    public static readonly CommandDef ContrastUp = A("contrastUp", "대비 높게", "More contrast", KeyCode.T, CommandGroup.Adjust);
    public static readonly CommandDef SaturationDown = A("saturationDown", "채도 낮게", "Less saturation", KeyCode.Y, CommandGroup.Adjust);
    public static readonly CommandDef SaturationUp = A("saturationUp", "채도 높게", "More saturation", KeyCode.U, CommandGroup.Adjust);
    public static readonly CommandDef Cooler = A("cooler", "색 온도 차갑게", "Cooler color", KeyCode.I, CommandGroup.Adjust);
    public static readonly CommandDef Warmer = A("warmer", "색 온도 따뜻하게", "Warmer color", KeyCode.O, CommandGroup.Adjust);
    public static readonly CommandDef Sharpen = M("sharpen", "선명하게 켜기 / 끄기", "Sharpen on / off", KeyMods.Ctrl, KeyCode.R, CommandGroup.Adjust, once: true);
    public static readonly CommandDef AutoAdjust = Once("autoAdjust", "이 장면 기준 자동 보정 (한 번 더: 되돌리기)", "Auto adjust from this scene (again: undo)", KeyCode.Equal, CommandGroup.Adjust);
    public static readonly CommandDef BrightnessStyle = Once("brightnessStyle", "밝기 종류 고르기: 환하게, 어두운 곳 보기, 뽀얗게, 날림 없이, 어두운 곳은 그대로", "Brightness type: Bright, See in the dark, Milky, Keep highlights, Keep shadows", KeyCode.D4, CommandGroup.Adjust, KeyCode.NumPad4);
    // (had no key for it; 135 → 5, beside the brightness type's 4. Whoever gave 5 to another command before keeps it, and
    // this one goes on without a key.)
    public static readonly CommandDef LightFormula = WasNone(Once("lightFormula", "밝기 식 열기 / 닫기", "Brightness formula: open / close", KeyCode.D5, CommandGroup.Adjust));
    // (the first of its five: the adjustments on screen kept, to be pasted on thumbnails from their menu ([Paste
    // adjustments]). Shift+C was free in every key list and in the old app's; C alone is faster. Whoever gave Shift+C to
    // another command before keeps it, and this one goes on without a key.)
    public static readonly CommandDef CopyLook = WasNone(M("copyLook", "지금 화면의 보정 복사", "Copy the adjustments on screen", KeyMods.Shift, KeyCode.C, CommandGroup.Adjust, once: true));
    public static readonly CommandDef SpeedReset = A("speedReset", "원래 속도", "Normal speed", KeyCode.Z, CommandGroup.Speed);
    public static readonly CommandDef Slower = A("slower", "느리게", "Slower", KeyCode.X, CommandGroup.Speed);
    public static readonly CommandDef Faster = A("faster", "빠르게", "Faster", KeyCode.C, CommandGroup.Speed);
    public static readonly CommandDef Double = Once("double", "2배속 켜기 / 끄기", "2× speed and back", KeyCode.V, CommandGroup.Speed);
    public static readonly CommandDef TurnLeft = A("turnLeft", "왼쪽으로 조금 돌리기", "Turn a little to the left", KeyCode.A, CommandGroup.View);
    public static readonly CommandDef TurnRight = A("turnRight", "오른쪽으로 조금 돌리기", "Turn a little to the right", KeyCode.S, CommandGroup.View);
    public static readonly CommandDef Turn90 = M("turn90", "오른쪽으로 90도 돌리기", "Turn a quarter to the right", KeyMods.Alt, KeyCode.K, CommandGroup.View, once: true);
    public static readonly CommandDef Turn90left = Once("turn90left", "왼쪽으로 90도 돌리기", "Turn a quarter to the left", KeyCode.None, CommandGroup.View);
    // (the fourth of its five: a line drawn along a tilted horizon or wall turns the picture as A and S do, so it lies
    // level. G was free in every key list and in the old app's. Whoever gave G to another command before keeps it, and
    // this one goes on without a key.)
    public static readonly CommandDef LevelLine = WasNone(Once("levelLine", "선을 그어 기울기 맞추기", "Draw a line to level the picture", KeyCode.G, CommandGroup.View));
    public static readonly CommandDef ZoomIn = A("zoomIn", "확대", "Zoom in", KeyCode.NumPadAdd, CommandGroup.View, KeyCode.NumPad9);
    public static readonly CommandDef ZoomOut = A("zoomOut", "축소", "Zoom out", KeyCode.NumPadSubtract, CommandGroup.View, KeyCode.NumPad1);
    public static readonly CommandDef ZoomReset = Once("zoomReset", "확대 원래대로", "Zoom back to normal", KeyCode.NumPad5, CommandGroup.View);
    public static readonly CommandDef PanLeft = M("panLeft", "화면 왼쪽으로", "Move the picture left", KeyMods.Ctrl, KeyCode.NumPad4, CommandGroup.View);
    public static readonly CommandDef PanRight = M("panRight", "화면 오른쪽으로", "Move the picture right", KeyMods.Ctrl, KeyCode.NumPad6, CommandGroup.View);
    public static readonly CommandDef PanUp = M("panUp", "화면 위로", "Move the picture up", KeyMods.Ctrl, KeyCode.NumPad8, CommandGroup.View);
    public static readonly CommandDef PanDown = M("panDown", "화면 아래로", "Move the picture down", KeyMods.Ctrl, KeyCode.NumPad2, CommandGroup.View);
    public static readonly CommandDef PanReset = M("panReset", "화면 가운데로", "Picture back to the middle", KeyMods.Ctrl, KeyCode.NumPad5, CommandGroup.View, once: true);
    public static readonly CommandDef VolumeUp = A("volumeUp", "볼륨 올리기", "Volume up", KeyCode.Up, CommandGroup.Sound);
    public static readonly CommandDef VolumeDown = A("volumeDown", "볼륨 내리기", "Volume down", KeyCode.Down, CommandGroup.Sound);
    public static readonly CommandDef Mute = Once("mute", "소리 끄기 / 켜기", "Sound off / on", KeyCode.M, CommandGroup.Sound);
    public static readonly CommandDef ClearVoice = Once("clearVoice", "목소리 또렷하게 켜기 / 끄기", "Clear voice on / off", KeyCode.N, CommandGroup.Sound);
    public static readonly CommandDef SubtitlesShow = WasNone(M("subtitlesShow", "자막 켜기 / 끄기", "Toggle subtitles", KeyMods.Alt, KeyCode.S, CommandGroup.Subtitles, once: true));
    public static readonly CommandDef GenerateSubtitles = WasNone(M("aiGenerateSubtitles", "자막 만들기 (AI)", "Generate subtitles (AI)", KeyMods.Ctrl | KeyMods.Shift, KeyCode.S, CommandGroup.Subtitles, once: true));
    public static readonly CommandDef SubEarlier = A("subEarlier", "자막 0.5초 빠르게", "Subtitles 0.5 s earlier", KeyCode.None, CommandGroup.Subtitles);
    public static readonly CommandDef SubLater = A("subLater", "자막 0.5초 느리게", "Subtitles 0.5 s later", KeyCode.None, CommandGroup.Subtitles);
    public static readonly CommandDef SubReset = Once("subReset", "자막 싱크 원래대로", "Subtitle timing back to normal", KeyCode.None, CommandGroup.Subtitles);
    public static readonly CommandDef AudioEarlier = M("audioEarlier", "소리 0.1초 빠르게", "Sound 0.1 s earlier", KeyMods.Shift, KeyCode.Comma, CommandGroup.Sound);
    public static readonly CommandDef AudioLater = M("audioLater", "소리 0.1초 느리게", "Sound 0.1 s later", KeyMods.Shift, KeyCode.Period, CommandGroup.Sound);
    public static readonly CommandDef AudioReset = M("audioReset", "소리 싱크 원래대로", "Sound timing back to normal", KeyMods.Shift, KeyCode.Slash, CommandGroup.Sound, once: true);
    public static readonly CommandDef SaveJpg = Was(KeyCode.Period, Once("saveJpg", "지금 장면을 jpg로 새로 저장", "Save this scene as a new JPG", KeyCode.Comma, CommandGroup.Capture));
    public static readonly CommandDef CoverWindow = Was(KeyCode.Comma, Once("coverWindow", "썸네일 만들기", "Make a thumbnail", KeyCode.Period, CommandGroup.Capture));
    public static readonly CommandDef MakeCover = Once("makeCover", "지금 화면 썸네일로 설정", "Set what shows as the thumbnail", KeyCode.Slash, CommandGroup.Capture, KeyCode.NumPadDivide);
    public static readonly CommandDef PartStart = Once("partStart", "움짤 구간 시작", "Start of the GIF part", KeyCode.None, CommandGroup.Capture);
    public static readonly CommandDef PartEnd = Once("partEnd", "움짤 구간 끝", "End of the GIF part", KeyCode.None, CommandGroup.Capture);
    public static readonly CommandDef PartCycle = Once("partCycle", "구간: 시작 → 끝(바로 반복) → 지우기", "Part: start → end (repeats) → clear", KeyCode.Quote, CommandGroup.Capture);
    public static readonly CommandDef PartClear = Once("partClear", "움짤 구간 지우기", "Clear the GIF part", KeyCode.None, CommandGroup.Capture);
    public static readonly CommandDef SaveGif = Once("saveGif", "구간을 움짤로 새로 저장 (뒤에서)", "Save the part as a new GIF (in the background)", KeyCode.Semicolon, CommandGroup.Capture);
    // (the key above ' and;.)
    public static readonly CommandDef MovingWindow = WasNone(Once("movingWindow", "움짤 만들기", "Make a GIF", KeyCode.BracketLeft, CommandGroup.Capture));
    // Saves the selected range as a new video file (] sits beside [ for GIF and above ' and ; for range controls).
    // keys. Whoever gave ] to another command before keeps it.)
    public static readonly CommandDef CutPart = WasNone(Once("cutPart", CutTexts.Button.Ko, CutTexts.Button.En, KeyCode.BracketRight, CommandGroup.Capture));
    // (the part set is thrown away, the new file taking the original's place. \ was free (the old app's part key, which
    // goes back to the part when the old app's keys are chosen; this one then gets a spare key), beside ] and ' on the
    // keyboard. Shift+\ made the file of the parts taken out before, which went with them.)
    public static readonly CommandDef RemovePart = WasNone(Once("removePart", CutTexts.Discard.Ko, CutTexts.Discard.En, KeyCode.Backslash, CommandGroup.Capture));
    // Crops the photo to the selected box in place (P is unbound in other command groups).
    // app was P. Ctrl+Z, the large view's own key for bringing back what was just taken away (a cleared box), puts it
    // back too while the old photo is in the bin: ViewerEngine "areaRestore". On a video the same key keeps the box in a
    // new file, the original staying as it is.)
    public static readonly CommandDef CutOriginal = WasNone(Once("cutOriginal", EditTexts.BoxCommand.Ko, EditTexts.BoxCommand.En, KeyCode.P, CommandGroup.Capture));
    public static readonly CommandDef PhotoUpscale = Once("photoUpscale", "화질 높이기 (업스케일)", "Upscale photo", KeyCode.None, CommandGroup.Capture);
    public static readonly CommandDef PhotoErase = Once("photoErase", "글자·물체 지우기", "Erase text or objects", KeyCode.None, CommandGroup.Capture);
    public static readonly CommandDef Info = Once("info", "파일 정보", "File information", KeyCode.Tab, CommandGroup.Files);
    public static readonly CommandDef OnTop = M("onTop", "항상 위 켜기 / 끄기", "Always on top on / off", KeyMods.Ctrl, KeyCode.T, CommandGroup.Window, once: true);
    public static readonly CommandDef FullScreen = Once("fullScreen", "전체 화면 켜기 / 끄기", "Full screen on / off", KeyCode.Enter, CommandGroup.Window);
    public static readonly CommandDef Close = Once("close", "닫기", "Close", KeyCode.F4, CommandGroup.Window);
    // (the box for telling the makers, from anywhere. B was free in the large view's keys and in the folder window, and
    // no key of the old app was B. The F keys were passed over: on many keyboards they are media keys first.)
    public static readonly CommandDef ReportProblem = WasNone(Once("reportProblem", "잘 안 되는 것 알리기", "Report something that isn't working", KeyCode.B, CommandGroup.Window));
    public static readonly CommandDef Recycle = Once("recycle", "원본을 휴지통으로 보내기", "Move the original to the Recycle Bin", KeyCode.Delete, CommandGroup.Files);

    public static readonly IReadOnlyList<CommandDef> Viewer = [
        Previous, Next, Play, Back, Forward, Back30, Forward30, Back60, Forward60, Back300, Forward300, Skip5back, Skip5forward, Skip6back,
        Skip6forward, Skip7back, Skip7forward, Skip8back, Skip8forward, Skip9back, Skip9forward, Skip10back, Skip10forward, SceneBack, SceneForward,
        BrightnessReset, Darker, Brighter, ContrastDown, ContrastUp, SaturationDown, SaturationUp, Cooler, Warmer, Sharpen, AutoAdjust,
        BrightnessStyle, LightFormula, CopyLook, SpeedReset, Slower, Faster, Double, TurnLeft, TurnRight, Turn90, Turn90left, LevelLine, ZoomIn, ZoomOut, ZoomReset,
        PanLeft, PanRight, PanUp, PanDown, PanReset, VolumeUp, VolumeDown, Mute, ClearVoice, SubtitlesShow, GenerateSubtitles, SubEarlier, SubLater, SubReset, AudioEarlier,
        AudioLater, AudioReset, SaveJpg, CoverWindow, MakeCover, PartStart, PartEnd, PartCycle, PartClear, SaveGif, MovingWindow, CutPart, RemovePart, CutOriginal, PhotoUpscale, PhotoErase, Info, OnTop,
        FullScreen, Close, ReportProblem, Recycle,
    ];

    /// <summary>Keys that always keep their own job in the large view, so nobody can lose the way out or the guide.</summary>
    public static readonly IReadOnlyList<KeyCode> Fixed = [KeyCode.Escape, KeyCode.F1, KeyCode.F11];

    /// <summary>Can a command be given this? Any key, alone or with any of Shift, Ctrl and Alt, except the keys that
    /// keep their own job (with or without Shift, Ctrl, Alt) and "no key at all" (Shift, Ctrl or Alt pressed alone).</summary>
    public static bool CanUse(KeyChord chord) => chord.Key != KeyCode.None && !Fixed.Contains(chord.Key) && !IsWindowsOwn(chord) && !IsUndo(chord);

    /// <summary>Ctrl+Z: the large view takes it for undo before it looks at the keys (ViewerWindow.HandleKey), so a
    /// command given it would never get it.</summary>
    public static bool IsUndo(KeyChord chord) => chord.Key == KeyCode.Z && chord.Mods == KeyMods.Ctrl;

    /// <summary>The ones Windows keeps for itself: Alt+F4 closes the window, Alt+Space opens its menu, Alt+Tab goes to another
    /// window (the old app's ViewerKeys.CanUse). A command given one of them would never get it.</summary>
    public static bool IsWindowsOwn(KeyChord chord) => chord.Mods == KeyMods.Alt && chord.Key is KeyCode.F4 or KeyCode.Space or KeyCode.Tab;

    public static CommandDef? Find(string id) {
        foreach (var command in Viewer) if (command.Id == id) return command;
        return null;
    }

    static KeyChord[] Chords(KeyCode[] keys, KeyMods mods = KeyMods.None) => keys.Select(k => new KeyChord(k, mods)).ToArray();

    static CommandDef A(string id, string ko, string en, KeyCode key, CommandGroup group, params KeyCode[] also) =>
        new() { Id = id, Name = new LocalText(ko, en), Default = new KeyChord(key), Group = group, Also = Chords(also) };
    static CommandDef Once(string id, string ko, string en, KeyCode key, CommandGroup group, params KeyCode[] also) =>
        new() { Id = id, Name = new LocalText(ko, en), Default = new KeyChord(key), Group = group, Also = Chords(also), OncePerPress = true };
    static CommandDef Was(KeyCode former, CommandDef c) =>
        new() { Id = c.Id, Name = c.Name, Default = c.Default, Group = c.Group, Also = c.Also, OncePerPress = c.OncePerPress, Scope = c.Scope, Former = new KeyChord(former) };
    static CommandDef WasNone(CommandDef c) =>
        new() { Id = c.Id, Name = c.Name, Default = c.Default, Group = c.Group, Also = c.Also, OncePerPress = c.OncePerPress, Scope = c.Scope, FormerNone = true };
    static CommandDef M(string id, string ko, string en, KeyMods mods, KeyCode key, CommandGroup group, bool once = false) =>
        new() { Id = id, Name = new LocalText(ko, en), Default = new KeyChord(key, mods), Group = group, OncePerPress = once };
}

/// <summary>
/// The map a window reads: key with its Shift / Ctrl / Alt → command. Made again whenever the person changes a key.
/// It never changes after it is made, so any thread may read it.
///
/// A command's key is one whole: the key together with whatever Shift, Ctrl and Alt go with it. Changing it replaces
/// the whole thing with what the person pressed, so "Alt+K" can become "G", "Shift+G" or "Ctrl+Alt+G" alike.
/// </summary>
public sealed class KeyMap {
    readonly Dictionary<KeyChord, CommandDef> map = new();
    readonly IReadOnlyDictionary<string, KeyChord> changed;
    // Commands whose first key the person had given to another command before it became theirs: the key they have instead.
    readonly Dictionary<string, KeyChord> gaveWay = new(StringComparer.Ordinal);
    readonly IReadOnlyList<CommandDef> commands;

    public static readonly KeyMap Defaults = new(Commands.Viewer, new Dictionary<string, KeyChord>());

    public KeyMap(IReadOnlyList<CommandDef> commands, IReadOnlyDictionary<string, KeyChord> changed) {
        this.commands = commands;
        this.changed = Clean(commands, changed, gaveWay);
        foreach (var command in commands) {
            var chord = ChordOf(command);
            if (chord.Key != KeyCode.None) map[chord] = command;
        }
        foreach (var command in commands) {
            var second = SecondOf(command);
            if (!second.IsNone) map[second] = command;
        }
        // The extra keys only while the command has its own first key and nothing else took them.
        foreach (var command in commands) {
            if (ChordOf(command) != command.Default) continue;
            foreach (var also in command.Also) map.TryAdd(also, command);
        }
    }

    /// <summary>The keys the person changed (command id → key with its Shift / Ctrl / Alt); empty means all first keys.</summary>
    public IReadOnlyDictionary<string, KeyChord> Changed => changed;

    public CommandDef? CommandFor(KeyChord chord) => map.GetValueOrDefault(chord);
    public CommandDef? CommandFor(KeyCode key, KeyMods mods) => map.GetValueOrDefault(new KeyChord(key, mods));

    /// <summary>The command's key now. <see cref="KeyChord.None"/> while it has none.</summary>
    public KeyChord ChordOf(CommandDef command) => changed.TryGetValue(command.Id, out var chord) ? chord : gaveWay.TryGetValue(command.Id, out var other) ? other : command.Default;

    /// <summary>A second key the person gave the command is kept under its id with this after it.</summary>
    public const string SecondMark = "#2";

    /// <summary>The second key the person added. <see cref="KeyChord.None"/> when there is none.</summary>
    public KeyChord SecondOf(CommandDef command) => changed.GetValueOrDefault(command.Id + SecondMark);

    /// <summary>Gives a command a second key beside its own; none takes it away.</summary>
    public KeyMap WithSecond(CommandDef command, KeyChord chord) {
        var next = new Dictionary<string, KeyChord>(changed);
        if (Commands.CanUse(chord)) next[command.Id + SecondMark] = chord; else next.Remove(command.Id + SecondMark);
        return new KeyMap(commands, next);
    }

    /// <summary>The command that already uses this key (other than the one being changed), or null. Counts the
    /// extra keys still working (the number pad's /), so taking one of them asks first too.</summary>
    public CommandDef? UsedBy(KeyChord chord, CommandDef except) {
        var owner = CommandFor(chord);
        return owner == except ? null : owner;
    }

    /// <summary>Gives a command the key the person pressed, exactly as pressed. A key equal to its first key is not
    /// kept, so only real changes are stored; a key that can't be used leaves the command with its first key.</summary>
    public KeyMap With(CommandDef command, KeyChord chord) {
        var next = new Dictionary<string, KeyChord>(changed);
        if (chord == command.Default || !Commands.CanUse(chord)) next.Remove(command.Id); else next[command.Id] = chord;
        return new KeyMap(commands, next);
    }

    /// <summary>True when this is one of the command's first keys.</summary>
    public static bool IsFirstKey(CommandDef command, KeyChord chord) => command.Default == chord || command.Also.Contains(chord);

    // Unknown commands, unusable keys and keys equal to the first key are dropped. Two commands on one key can only
    // come from a damaged record: then every key goes back to the first ones.
    static Dictionary<string, KeyChord> Clean(IReadOnlyList<CommandDef> commands, IReadOnlyDictionary<string, KeyChord> changed, Dictionary<string, KeyChord> gaveWay) {
        var result = new Dictionary<string, KeyChord>(StringComparer.Ordinal);
        foreach (var command in commands)
            if (changed.TryGetValue(command.Id, out var chord) && Commands.CanUse(chord) && chord != command.Default) result[command.Id] = chord;
        // A first key that was another one in an earlier version, and that the person gave to another command back then: the
        // person's key stays, and this command has its earlier key. (A key the person gave a command as its second key is
        // theirs just the same.)
        var chosen = result.Values.ToHashSet();
        foreach (var command in commands)
            if (changed.TryGetValue(command.Id + SecondMark, out var also) && Commands.CanUse(also)) chosen.Add(also);
        // (A command that had no key back then has none now either: the person's key is not taken from where they put it.)
        var moved = commands.Where(c => (!c.Former.IsNone || c.FormerNone) && !result.ContainsKey(c.Id) && chosen.Contains(c.Default)).ToList();
        var used = new HashSet<KeyChord>();
        foreach (var command in commands) {
            if (moved.Contains(command)) continue;
            var chord = result.TryGetValue(command.Id, out var own) ? own : command.Default;
            if (chord.Key == KeyCode.None) continue;   // a command without a key shares nothing
            if (!used.Add(chord)) { result.Clear(); return result; }
        }
        foreach (var command in moved) gaveWay[command.Id] = !command.Former.IsNone && used.Add(command.Former) ? command.Former : KeyChord.None;
        // A second key only where no command has it already.
        foreach (var command in commands)
            if (changed.TryGetValue(command.Id + SecondMark, out var second) && Commands.CanUse(second) && used.Add(second)) result[command.Id + SecondMark] = second;
        return result;
    }
}
