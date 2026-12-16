using System.Collections.Immutable;
using System.Globalization;

namespace AlbumPlayer.Core;

/// <summary>
/// A setting is declared once: its name, first value, range and explanation. The cards and number boxes of
/// "Settings and guide" are made from these declarations, and only values the person changed are stored.
/// </summary>
public abstract class SettingDef {
    public required string Key { get; init; }
    public required LocalText Title { get; init; }
    public LocalText? Description { get; init; }
    /// <summary>What it costs in memory or in reading a drive, shown separately from lag; null:
    /// nothing to say.</summary>
    public LocalText? Weight { get; init; }
    /// <summary>The lag mark of a value. Every kind of setting says it, each value or each number: one that does not does
    /// not build.</summary>
    public abstract Lag LagOf(string value);
    /// <summary>Which way a number weighs more (Neither for what is no number).</summary>
    public virtual Heavier Weighs => Heavier.Neither;
    /// <summary>The first value, as it is stored.</summary>
    public abstract string DefaultText { get; }
    /// <summary>Whatever text comes back from storage is turned into a value that is allowed.</summary>
    public abstract string Normalize(string? stored);
}

public sealed record SettingChoice(string Value, LocalText Label, Lag Lag);

/// <summary>One of a few named values. A friendly chooser, not a bare list.</summary>
public sealed class ChoiceSetting : SettingDef {
    public required IReadOnlyList<SettingChoice> Choices { get; init; }
    public required string Default { get; init; }
    public override string DefaultText => Default;
    public override string Normalize(string? stored) {
        foreach (var choice in Choices) if (choice.Value == stored) return choice.Value;
        return Default;
    }
    public override Lag LagOf(string value) => Choices.FirstOrDefault(c => c.Value == Normalize(value))?.Lag ?? Lag.None;
}

/// <summary>A number the person can also type exactly (never presets alone).</summary>
public sealed class NumberSetting : SettingDef {
    public required int Min { get; init; }
    public required int Max { get; init; }
    public required int Default { get; init; }
    public int Step { get; init; } = 1;
    public LocalText? Unit { get; init; }
    /// <summary>Shown under the box while the number is more than the first one.</summary>
    public LocalText? NoteWhenMore { get; init; }
    /// <summary>True when 0 is the lightest value even if <see cref="Heavier"/> is <see cref="Heavier.Smaller"/> (e.g. 0 = never re-scan).</summary>
    public bool ZeroIsLight { get; init; }
    /// <summary>The lag mark when changed heavier than <see cref="Default"/>, and which way it weighs more (defaults never carry a lag mark).</summary>
    public required Lag Lag { get; init; }
    public required Heavier Heavier { get; init; }
    public override Lag LagOf(string value) {
        if (Lag.Kind != LagKind.MayLag) return Lag;
        int n = int.TryParse(Normalize(value), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : Default;
        if (ZeroIsLight && n == 0) return Lags.None;
        return Heavier switch {
            Heavier.Bigger => n > Default ? Lag : Lags.None,
            Heavier.Smaller => n < Default ? Lag : Lags.None,
            _ => n == Default ? Lags.None : Lag,
        };
    }
    public override Heavier Weighs => Heavier;
    public override string DefaultText => Default.ToString(CultureInfo.InvariantCulture);
    public int Clamp(int value) => Math.Max(Min, Math.Min(Max, value));
    public override string Normalize(string? stored) =>
        (int.TryParse(stored, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? Clamp(value) : Default)
            .ToString(CultureInfo.InvariantCulture);
}

/// <summary>A number with a part after the point (0.5 seconds).</summary>
public sealed class DecimalSetting : SettingDef {
    /// <summary>What the number counts, said after it ("초").</summary>
    public LocalText? Unit { get; init; }
    public required double Min { get; init; }
    public required double Max { get; init; }
    public required double Default { get; init; }
    public double Step { get; init; } = 1;
    /// <summary>Decimal places kept when normalizing and storing (default 2; use 3 for constants like 0.008 or 0.125).</summary>
    public int Digits { get; init; } = 2;
    /// <summary>The lag mark when changed heavier than <see cref="Default"/>, and which way it weighs more (defaults never carry a lag mark).</summary>
    public required Lag Lag { get; init; }
    public required Heavier Heavier { get; init; }
    public override Lag LagOf(string value) {
        if (Lag.Kind != LagKind.MayLag) return Lag;
        double n = double.TryParse(Normalize(value), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : Default;
        return Heavier switch {
            Heavier.Bigger => n > Default + 1e-9 ? Lag : Lags.None,
            Heavier.Smaller => n < Default - 1e-9 ? Lag : Lags.None,
            _ => Math.Abs(n - Default) <= 1e-9 ? Lags.None : Lag,
        };
    }
    public override Heavier Weighs => Heavier;
    public override string DefaultText => WriteValue(Default);
    public double Clamp(double value) => double.IsFinite(value) ? Math.Clamp(Math.Round(value, Digits), Min, Max) : Default;
    public string WriteValue(double value) => value.ToString(Digits switch { <= 0 => "0", 1 => "0.#", 2 => "0.##", 3 => "0.###", _ => "0.####" }, CultureInfo.InvariantCulture);
    public static string Write(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    public override string Normalize(string? stored) =>
        WriteValue(double.TryParse(stored, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? Clamp(value) : Default);
}

public sealed class ToggleSetting : SettingDef {
    public required bool Default { get; init; }
    /// <summary>The lag marks of on and of off.</summary>
    public required Lag On { get; init; }
    public required Lag Off { get; init; }
    public override Lag LagOf(string value) => Normalize(value) == "1" ? On : Off;
    public override string DefaultText => Default ? "1" : "0";
    public override string Normalize(string? stored) => stored == "1" ? "1" : stored == "0" ? "0" : DefaultText;
}

/// <summary>A piece of text the person chose (a folder). Empty is the first value: what the program uses by itself.</summary>
public sealed class TextSetting : SettingDef {
    public required Lag Lag { get; init; }
    public override Lag LagOf(string value) => Lag;
    public override string DefaultText => "";
    public override string Normalize(string? stored) => (stored ?? "").Trim() is { Length: <= 2000 } text ? text : "";
}

/// <summary>The settings that exist so far. Later steps add theirs here.</summary>
public static class AppSettings {
    public static bool IsConnection(SettingDef setting) =>
        setting == AiProvider || setting == AiModel || setting == AiEndpoint || setting == AiEffort ||
        setting == SubAiProvider || setting == SubAiModel || setting == SubAiEndpoint || setting == SubAiEffort ||
        setting == SttProvider || setting == SttModel || setting == SttEndpoint ||
        setting == ImgEditProvider || setting == ImgEditUpscaleModel || setting == ImgEditEraseModel;

    public const string ThemeSystem = "system", ThemeLight = "light", ThemeDark = "dark";
    public const string LanguageWindows = "", LanguageKorean = "ko", LanguageEnglish = "en",
        LanguageJapanese = "ja", LanguageChineseSimplified = "zh-Hans", LanguageChineseTraditional = "zh-Hant";

    /// <summary>The colors of the folder window and of every window that is not a large view (the settings, the questions).</summary>
    public static readonly ChoiceSetting Theme = new() {
        Key = "theme",
        Title = new LocalText("앨범창 색", "Album window colors"),
        Description = new LocalText("설정 창처럼 뷰어창이 아닌 창도 이 색이에요.", "The windows other than the viewer, such as Settings, have these colors too."),
        Default = ThemeSystem,
        Choices = [
            new(ThemeSystem, new LocalText("Windows 설정 따르기", "Follow Windows"), Lags.None),
            new(ThemeLight, new LocalText("밝게", "Light"), Lags.None),
            new(ThemeDark, new LocalText("어둡게", "Dark"), Lags.None),
        ],
    };

    /// <summary>The large view's own colors: its title bar, the bar under the video, its columns and its small windows.
    /// Dark at first, as it was. The picture and the black around it are the same either way, and what comes over the
    /// video in full screen (its title bar, the bar, the columns) stays dark.</summary>
    public static readonly ChoiceSetting ViewerTheme = new() {
        Key = "viewerTheme",
        Title = new LocalText("뷰어창 색", "Viewer colors"),
        Description = new LocalText("영상과 사진 둘레는 어느 쪽이든 검은색이에요. 전체 화면에서 영상 위에 뜨는 막대와 칸은 늘 어두워요.", "Around the video or photo it is black either way. In full screen, the bars and columns that come over the video are always dark."),
        Default = ThemeDark,
        Choices = [
            new(ThemeSystem, new LocalText("Windows 설정 따르기", "Follow Windows"), Lags.None),
            new(ThemeLight, new LocalText("밝게", "Light"), Lags.None),
            new(ThemeDark, new LocalText("어둡게", "Dark"), Lags.None),
        ],
    };

    public static readonly ChoiceSetting Language = new() {
        Key = "language",
        Title = new LocalText("언어", "Language"),
        Default = LanguageWindows,
        Choices = [
            new(LanguageWindows, new LocalText("Windows 언어 따르기", "Follow Windows"), Lags.None),
            new(LanguageKorean, new LocalText("한국어", "한국어"), Lags.None),
            new(LanguageEnglish, new LocalText("English", "English"), Lags.None),
            new(LanguageJapanese, new LocalText("日本語", "日本語"), Lags.None),
            new(LanguageChineseSimplified, new LocalText("简体中文", "简体中文"), Lags.None),
            new(LanguageChineseTraditional, new LocalText("繁體中文", "繁體中文"), Lags.None),
        ],
    };

    /// <summary>Unified UI scale for text, buttons, icons, and spacing; tile size is configured separately.</summary>
    public static readonly NumberSetting UiScale = new() {
        Key = "uiScale",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("글자·버튼 크기", "Text and button size"),
        Description = new LocalText(
            "글자, 버튼, 아이콘, 간격이 같은 비율로 커져요. 썸네일 크기는 [썸네일 크기]로 따로 바꿔요.",
            "Text, buttons, icons and spacing grow by the same ratio. The size of thumbnails is changed separately with [Thumbnail size]."),
        Min = 70, Max = 200, Default = 100, Step = 5,
        Unit = Texts.Percent,
    };

    /// <summary>Contextual first-use tips near key features. On at first; each tip can be dismissed individually or all turned off.</summary>
    public static readonly ChoiceSetting HdrCurve = new() {
        Key = "hdrCurve", Title = new("밝은 부분을 화면에 맞추는 방법", "How to fit highlights to the screen"), Default = "spline",
        Choices = [
            new("spline", new("부드럽게 (Spline)", "Smooth (Spline)"), Lags.None),
            new("bt.2390", new("밝은 곳 위주로 (BT.2390)", "Highlights (BT.2390)"), Lags.None),
            new("mobius", new("중간색 유지 (Mobius)", "Keep midtones (Mobius)"), Lags.None),
            new("clip", new("최대 밝기에서 자르기", "Clip at peak brightness"), Lags.None),
        ],
    };
    public static readonly ChoiceSetting HdrTarget = new() {
        Key = "hdrTarget", Title = new("최대 밝기를 어떻게 정할까요?", "How should peak brightness be set?"), Default = "auto",
        Choices = [
            new("auto", new("화면에 맞추기", "Use display settings"), Lags.None),
            new("manual", new("아래 값 사용", "Use the value below"), Lags.None),
        ],
    };
    public static readonly ChoiceSetting HdrMeasure = new() {
        Key = "hdrMeasure", Title = new("장면마다 밝기를 다시 잴까요?", "Measure brightness for each scene?"), Default = "no",
        Choices = [
            new("no", new("영상에 기록된 밝기 사용", "Use video metadata"), Lags.None),
            new("yes", new("장면마다 측정", "Measure each scene"), Lag.May(new("장면마다 밝기를 재면 그래픽 카드에 부담이 늘어 영상이 끊길 수 있습니다.", "Measuring scene brightness adds GPU work and may cause stutter."), new("장면마다 밝기를 재면 그래픽 카드에 부담이 늘어 영상이 끊길 수 있습니다.", "Measuring scene brightness adds GPU work and may cause stutter."))),
        ],
    };
    public static readonly NumberSetting HdrPeak = new() {
        Key = "hdrPeak", Title = new("화면의 최대 밝기 (니트)", "Peak brightness (nits)"), Lag = Lags.None, Heavier = Heavier.Neither,
        Min = 10, Max = 10000, Default = 203,
    };
    public static readonly NumberSetting GapDb = new() {
        Key = "gapDb", Title = new("무음 기준 (dB)", "Silence threshold (dB)"), Lag = Lags.None, Heavier = Heavier.Neither, Min = -100, Max = 0, Default = -40,
    };
    public static readonly NumberSetting GapQuiet = new() {
        Key = "gapQuiet", Title = new("무음 길이 (ms)", "Minimum silence (ms)"), Lag = Lags.None, Heavier = Heavier.Neither, Min = 1, Max = 3600000, Default = 800,
    };
    public static readonly NumberSetting GapBlack = new() {
        Key = "gapBlack", Title = new("검은 화면 밝기 (%)", "Black pixel threshold (%)"), Lag = Lags.None, Heavier = Heavier.Neither, Min = 0, Max = 100, Default = 10,
    };
    public static readonly NumberSetting GapDark = new() {
        Key = "gapDark", Title = new("검은 화면 길이 (ms)", "Minimum black duration (ms)"), Lag = Lags.None, Heavier = Heavier.Neither, Min = 1, Max = 3600000, Default = 500,
    };
    public static readonly NumberSetting GapChange = new() {
        Key = "gapScene", Title = new("장면 전환 기준 (%)", "Scene change threshold (%)"), Lag = Lags.None, Heavier = Heavier.Neither, Min = 1, Max = 100, Default = 10,
    };
    public static readonly TextSetting MenuRows = new() {
        Key = "menuRows", Title = new("오른쪽 클릭 메뉴에 보일 항목", "Items in the right-click menu"), Lag = Lags.None,
    };
    public static readonly NumberSetting IdlePointer = new() {
        Key = "idlePointer", Title = new("전체 화면에서 마우스 포인터 숨기기 (0초면 계속 표시)", "Hide the full-screen pointer after inactivity (0 keeps it visible)"),
        Min = 0, Max = 3600, Default = 2, Lag = Lags.None, Heavier = Heavier.Neither,
    };
    public static readonly NumberSetting PressCpu = new() {
        Key = "pressCpu", Title = new("모두 시작 후 재생 중 CPU 상한", "CPU limit during playback after Start all"),
        Min = 1, Max = 100, Default = 15, Lag = Lags.MakingWhilePlaying, Heavier = Heavier.Bigger, Unit = Texts.Percent,
    };
    public static readonly ToggleSetting FirstTips = new() {
        Key = "firstTips",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("처음 쓸 때 기능 근처에 설명 보이기", "Show tips near features on first use"),
        Description = new LocalText(
            "주요 기능을 처음 열 때 버튼 근처에 짧은 설명 말풍선을 띄워 줘요. 말풍선에서 하나씩 다시 안 보거나 한 번에 모두 끌 수 있어요.",
            "Shows a short tip near the button the first time you open a key feature. You can hide each tip or turn them all off right from the popup."),
        Default = true,
    };

    public const string UpdatesOn = "on", UpdatesOff = "off";

    public const string ExplorerMenuSubmenu = "submenu", ExplorerMenuWait = "wait";

    /// <summary>How File Explorer's right-click menu entries join Album Player's menu: tucked into a fixed submenu
    /// so the open menu never resizes or jumps (default), or loaded first and shown together in one list.</summary>
    public static readonly ChoiceSetting ExplorerMenuStyle = new() {
        Key = "explorerMenuStyle",
        Title = new LocalText("오른쪽 클릭 메뉴의 Windows 탐색기 메뉴", "Windows Explorer menu in right-click menu"),
        Description = new LocalText(
            "오른쪽 클릭 메뉴에서 Windows 탐색기 항목(연결 프로그램, 압축, 속성 등)을 어떻게 보여 줄지 정해요.",
            "Choose how File Explorer items (Open with, Compress, Properties, etc.) appear in the right-click menu."),
        Default = ExplorerMenuSubmenu,
        Choices = [
            new(ExplorerMenuSubmenu, new LocalText("Windows 탐색기 메뉴 ▸ 하위 메뉴로 보기 (기본 · 바로 뜸)", "Windows Explorer menu ▸ submenu (default · opens at once)"), Lags.None),
            new(ExplorerMenuWait, new LocalText("불러온 뒤 한 번에 펼치기 (약간 늦게 뜸)", "Load first and show all at once (opens slightly later)"), Lags.None),
        ],
    };

    /// <summary>The copy from GitHub only (the old app's CheckUpdates, Options.cs 71, Guide.cs 1763): whether it asks
    /// GitHub once at each start if a newer version is out. On at first. The Store's copy has no such setting: the Store
    /// brings new versions.</summary>
    public static readonly ChoiceSetting CheckUpdates = new() {
        Key = "checkUpdates",
        Title = new LocalText("새 버전 알림", "New version notices"),
        Description = new LocalText(
            "GitHub 판은 켤 때 새 버전이 있는지 확인해요. 자동 업데이트가 준비되면 새 소식을 먼저 보거나 바로 업데이트할 수 있어요. 준비되지 않았거나 이전 버전으로 돌아오면 다운로드 페이지에서 직접 받을 수 있어요. Microsoft Store 판은 스토어에서 업데이트해요.",
            "The GitHub build checks for updates on startup. When an automatic update is ready, read the notes or update now. If unavailable or rolled back, use the download page. Microsoft Store builds update through the Store."),
        Default = UpdatesOn,
        Choices = [
            new(UpdatesOn, new LocalText("알림 받기", "Get notices"), Lags.None),
            new(UpdatesOff, new LocalText("알림 끄기", "Turn notices off"), Lags.None),
        ],
    };

    // ----- the grid of the folder window -----

    public const string Shape916 = "9:16", Shape34 = "3:4", Shape11 = "1:1";

    /// <summary>The shape of one cell. A cover keeps its own shape and is fitted whole inside (one that would leave only a thin
    /// line empty fills it: GridRules.Fills); what has no cover fills its cells or is fitted whole, as <see cref="FillTiles"/> says.</summary>
    public static readonly ChoiceSetting TileShape = new() {
        Key = "tileShape",
        Title = new LocalText("칸 모양", "Shape of the cells"),
        Description = new LocalText(
            "바둑판 한 칸의 모양이에요. 만든 썸네일은 칸 안에 다 보여요. 칸과 모양이 거의 같은 것만 조금 키워서 칸을 꽉 채워요.",
            "The shape of one cell of the grid. The thumbnails you made are shown whole inside their cells. Only one that has almost the shape of its cells is shown a little bigger and fills them."),
        Default = Shape916,
        Choices = [
            new(Shape916, new LocalText("9:16 세로", "9:16 tall"), Lags.None),
            new(Shape34, new LocalText("3:4 세로", "3:4 tall"), Lags.None),
            new(Shape11, new LocalText("1:1 정사각형", "1:1 square"), Lags.None),
        ],
    };

    /// <summary>Whether photos or videos without a custom thumbnail crop to fill their grid cells (GridRules.Fills, MostCutPlain) or show whole.</summary>
    public static readonly ToggleSetting FillTiles = new() {
        Key = "fillTiles",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("썸네일을 안 만든 것은 칸에 꽉 채우기", "What has no thumbnail yet fills its cells"),
        Description = new LocalText(
            "썸네일을 아직 안 만든 사진과 영상이 빈 띠 없이 칸을 꽉 채워요. 가장자리가 조금 안 보여요. 아주 길쭉한 것은 다 보여 줘요.",
            "A photo or video without a thumbnail fills its cells, with no empty band. A little of its edges is not seen. A very long one is shown whole."),
        Default = true,
    };

    /// <summary>Whether wide pictures span 1 to 3 grid cells to best match their aspect ratio.</summary>
    public static readonly ToggleSetting ShowHideThumbnail = new() {
        Key = "showHideThumbnail", Default = false,
        Title = new LocalText("썸네일 숨기기 메뉴 표시", "Show the Hide thumbnail command"),
        Description = new LocalText("앨범창과 뷰어창에서 썸네일을 오른쪽 클릭하면 숨기기 메뉴가 나타나요. 꺼도 숨긴 썸네일은 다시 표시할 수 있어요.",
            "Right-click a thumbnail in the album or viewer to hide it. You can still restore hidden thumbnails when this is off."),
        On = Lags.None, Off = Lags.None,
    };

    public static readonly ToggleSetting WideTiles = new() {
        Key = "wideTiles",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("가로로 긴 것은 칸 여러 개로 보기", "Wide pictures take more cells"),
        Description = new LocalText(
            "가로로 긴 사진·영상·썸네일은 가장 꽉 차는 칸 수(1~3칸)를 차지해요. 한 줄에 칸이 3개보다 적으면 한 칸씩만 써요.",
            "A wide photo, video or thumbnail takes the number of cells (1 to 3) it fills best. With fewer than 3 cells in a row every picture takes one."),
        Default = true,
    };

    public const string GapsSwap = "swap", GapsNext = "1", GapsNone = "0", GapsCrop = "crop";

    /// <summary>How empty cells at the end of a grid row are handled (default: leave empty; shuffled view always swaps to fill).</summary>
    public static readonly ChoiceSetting FillGaps = new() {
        Key = "fillGaps",
        Title = new LocalText("줄 끝 빈칸", "Empty cells at the end of a row"),
        Description = new LocalText(
            "넓은 칸이 줄 끝에 다 안 들어가면 다음 줄로 내려가고 그 자리가 빌 수 있어요. 잘라서 맞추면 순서를 그대로 두고 칸 하나를 좁히거나 넓혀서 줄 끝을 채워요. 순서를 섞었을 때는 늘 자리를 바꿔 채워요.",
            "A wide tile that does not fit at the end of a row goes to the next row and can leave empty cells. Cut to fit keeps the order and makes one tile narrower or wider to fill the row. In a shuffled order places are always swapped to fill them."),
        Default = GapsNone,
        Choices = [
            new(GapsSwap, new LocalText("자리를 바꿔 채우기", "Swap places to fill it"), Lags.None),
            new(GapsNext, new LocalText("뒤 파일로 채우기", "Fill it with the next one"), Lags.None),
            new(GapsNone, new LocalText("빈칸 그대로", "Leave it empty"), Lags.None),
            // (The tile that is made wider shows a part of its picture bigger: a bigger picture of it is read, from the original
            // where what is kept on C: is too small. Not measured.)
            new(GapsCrop, new LocalText("잘라서 맞추기", "Cut to fit"), Lags.WiderTile),
        ],
    };

    public const string GapPlain = "none", GapBlur = "blur", GapDate = "date", GapPattern = "pattern", GapScene = "scene", GapLinen = "linen";

    /// <summary>What is drawn in empty cells at the end of a grid row. Rendered purely from in-memory patterns/metadata;
    /// non-interactive (skipped by clicks, arrow keys, and marquee selection). Default is linen cloth.</summary>
    public static readonly ChoiceSetting GapLook = new() {
        Key = "gapLook",
        Title = new LocalText("남은 빈칸에 보일 것", "What shows in empty cells"),
        Description = new LocalText(
            "줄 끝에 남은 빈칸에 무엇을 그릴지예요. 맨 아래 줄의 빈칸은 늘 비워 둬요. 빈칸을 눌러도 파일이 열리거나 골라지지 않아요.",
            "What is drawn in the empty cells left at the end of a row. The last row's empty cells always stay empty. Clicking one opens or chooses no file."),
        Default = GapLinen,
        Choices = [
            new(GapPlain, new LocalText("아무것도 없음", "Nothing"), Lags.None),
            new(GapBlur, new LocalText("흐린 배경", "Blurred background"), Lags.GapLook),
            new(GapDate, new LocalText("날짜", "Date"), Lags.GapLook),
            new(GapPattern, new LocalText("옅은 무늬", "Faint pattern"), Lags.GapLook),
            new(GapScene, new LocalText("앞 파일의 다른 장면", "Another scene of the file before"), Lags.GapLook),
            new(GapLinen, new LocalText("리넨 천", "Linen cloth"), Lags.None),
        ],
    };

    public const string GapDateMonth = "month", GapDateDay = "day", GapDateTime = "time";

    /// <summary>Granularity of the date shown in empty cells (Linen cloth or Date) when sorted by date modified.</summary>
    public static readonly ChoiceSetting GapDateUnit = new() {
        Key = "gapDateUnit",
        Title = new LocalText("빈칸 날짜에 무엇까지 보일까요?", "How detailed should the empty-cell date be?"),
        Description = new LocalText(
            "리넨 천이나 날짜 빈칸에 날짜를 적을 때 달·날·시간 가운데 어디까지 보여 줄지 정해요.",
            "Choose whether empty cells (Linen cloth or Date) show up to the month, day or time."),
        Default = GapDateDay,
        Choices = [
            new(GapDateMonth, new LocalText("달 (예: 2026년 12월)", "Month (e.g. Dec 2026)"), Lags.None),
            new(GapDateDay, new LocalText("날 (예: 2026년 12월 6일)", "Day (e.g. Dec 6, 2026)"), Lags.None),
            new(GapDateTime, new LocalText("시간 (예: 2026년 12월 6일 14:30)", "Time (e.g. Dec 6, 2026 14:30)"), Lags.None),
        ],
    };

    public const string ShuffleHeap = "heap", ShuffleTurns = "turns";

    /// <summary>: with only certain folders shown together and the order shuffled, a big folder can fill the page. In
    /// turns, one of each folder comes after another. Worked out where the plain shuffle is (one sort of the files and one
    /// pass over them, on the worker for a big page, see ViewSession), so neither lags.</summary>
    public static readonly ChoiceSetting ShuffleTogether = new() {
        Key = "shuffleTogether",
        Title = new LocalText("특정폴더만 모아 볼 때 섞는 법", "Shuffling certain folders viewed together"),
        Description = new LocalText(
            "순서를 섞었을 때만 쓰여요. 폴더마다 고르게 하면 파일이 많은 폴더만 잔뜩 나오지 않고 폴더마다 하나씩 돌아가며 나와요.",
            "Used only in a shuffled order. Evenly from each folder takes one file of each folder in turn, so the folder with the most files doesn't fill the page."),
        Default = ShuffleHeap,
        Choices = [
            new(ShuffleHeap, new LocalText("그냥 섞기", "Just shuffle"), Lags.None),
            new(ShuffleTurns, new LocalText("폴더마다 고르게", "Evenly from each folder"), Lags.None),
        ],
    };

    /// <summary>A page of chosen folders, when it is begun, shows what is under them too. Begun from a page that showed
    /// the subfolders, it shows them whatever this is (as before). A saved set opens as it was saved; the switch in the
    /// address bar changes the page on screen.</summary>
    public static readonly ToggleSetting TogetherDeep = new() {
        Key = "togetherDeep",
        // (The same way as [Everything]: the files are gathered from what the app already holds in memory.)
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("특정폴더만 모아 볼 때 하위 폴더도 함께 보기", "Subfolders too when certain folders are viewed together"),
        Description = new LocalText(
            "폴더를 새로 모을 때 처음에 하위 폴더까지 볼지 정해요. 모아 보는 중에는 주소창의 [하위 폴더 포함]으로 바로 바꿀 수 있어요. 저장한 조합은 저장할 때 모습대로 열려요.",
            "Whether folders gathered anew show their subfolders at first. While they are shown, [With subfolders] in the address bar changes it at once. A saved set opens as it was saved."),
        Default = true,
    };

    /// <summary>: each page of the album keeps its shuffle and the file looked at last in a large view, and opening it
    /// again (after a restart too) shows the same shuffle and that file, scrolled to and chosen. Kept in the records on C:
    /// (format 10), sent nowhere. On at first, as the brief says; what it does is what the person does by hand (a shuffle,
    /// a file chosen), so nothing more moves.</summary>
    public static readonly ToggleSetting ResumeOn = new() {
        Key = "resumeOn",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("껐다 켜도 폴더마다 보던 곳 이어 보기", "Pick up where you left off in each folder"),
        Description = new LocalText(
            "폴더마다(특정폴더만 모아 보기와 전체 모음 같은 모음도) 순서를 섞은 차례와 뷰어창에서 마지막으로 본 파일을 기억해요. 앱을 다시 켜고 그 폴더를 열면 같은 차례로 섞여 있고, 마지막에 본 파일까지 내려가 그 파일이 골라져 있어요. 이 컴퓨터에만 저장하고 어디에도 보내지 않아요. 끄면 기억하지도 되살리지도 않아요.",
            "Each folder (and each collection, such as certain folders viewed together or Everything) remembers its shuffled order and the file you viewed last in the viewer. Open it again, after restarting the app too, and it is shuffled the same way, scrolled down to that file with it chosen. Kept on this computer only and sent nowhere. Off: nothing is remembered or put back."),
        Weight = new LocalText("C 드라이브: 폴더마다 기록에 한 줄을 적어요.", "Drive C: one line in the records for each folder."),
        Default = true,
    };

    public static readonly NumberSetting ResumePlaces = new() {
        Key = "resumePlaces",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("이어 보기를 기억하는 폴더 수", "How many folders to remember"),
        Description = new LocalText("넘으면 가장 오래전에 본 폴더부터 잊어요.", "Past this, the folders looked at longest ago are forgotten first."),
        Min = 10, Max = 5000, Default = 200, Step = 10,
        Unit = new LocalText("개", "folders"),
    };

    /// <summary>The files opened in a large view, the newest first, seen like an album from one line of the folder
    /// tree (최근 본 것). Kept in the records on C: and sent nowhere. On at first; the page is made from what is in memory, as
    /// the tag pages are.</summary>
    public static readonly ToggleSetting RecentOn = new() {
        Key = "recentOn",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("최근 본 것 기억하기", "Remember what you viewed"),
        Description = new LocalText(
            "뷰어창에서 연 파일을 최근 것부터 기억해요. 앨범창 왼쪽 [간직하기] 아래 [최근 본 것]을 누르면 앨범처럼 다시 볼 수 있어요. 이 컴퓨터에만 저장하고 어디에도 보내지 않아요. 끄면 더 기억하지 않고 [최근 본 것] 줄도 숨어요. 이미 기억한 것은 [최근 본 것 지우기]로 지워요.",
            "Files opened in the viewer are remembered, the newest first. Click [Recently viewed] under [Album Player] at the left of the album to see them again like an album. Kept on this computer only and sent nowhere. Off: nothing more is remembered and the [Recently viewed] line is hidden. To delete what was remembered, use [Clear recently viewed]."),
        Weight = new LocalText("C 드라이브: 파일을 열 때마다 기록에 한 줄을 적어요.", "Drive C: one line in the records each time a file is opened."),
        Default = true,
    };

    public static readonly NumberSetting RecentCount = new() {
        Key = "recentCount",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최근 본 것을 기억하는 개수", "How many viewed files to remember"),
        Description = new LocalText("넘으면 가장 오래전에 본 파일부터 잊어요.", "Past this, the files viewed longest ago are forgotten first."),
        Min = 10, Max = 2000, Default = 100, Step = 10,
        Unit = new LocalText("개", "files"),
    };

    public const string NamesNone = "none", NamesOne = "one", NamesTwo = "two", NamesWhole = "whole";

    public static readonly ChoiceSetting TileNames = new() {
        Key = "tileNames",
        Title = new LocalText("썸네일 아래 파일 이름", "File names under the thumbnails"),
        Description = new LocalText(
            "어느 쪽이든 썸네일에 마우스를 올리면 이름 전체가 보여요.",
            "Either way, the whole name shows when the mouse is on a thumbnail."),
        Default = NamesNone,
        Choices = [
            new(NamesNone, new LocalText("안 보이기", "None"), Lags.None),
            new(NamesOne, new LocalText("한 줄", "One line"), Lags.None),
            new(NamesTwo, new LocalText("두 줄", "Two lines"), Lags.None),
            new(NamesWhole, new LocalText("전체", "Whole name"), Lags.None),
        ],
    };

    public const string MarkFormat = "format", MarkVideo = "video", MarkNone = "none";

    /// <summary>Badge shown at the bottom-right corner of a tile (file format extension, video icon, or none).</summary>
    public static readonly ChoiceSetting TileMark = new() {
        Key = "tileMark",
        Title = new LocalText("썸네일 오른쪽 아래", "The bottom right of a thumbnail"),
        Description = new LocalText(
            "원본의 파일 형식을 썸네일 오른쪽 아래에 작게 보여 줘요. 아주 작은 썸네일에는 안 나와요.",
            "The original's file type, small, at the bottom right of its thumbnail. Very small thumbnails don't show it."),
        Default = MarkFormat,
        Choices = [
            new(MarkFormat, new LocalText("파일 형식", "File type"), Lags.None),
            new(MarkVideo, new LocalText("동영상 표시만", "Video mark only"), Lags.None),
            new(MarkNone, new LocalText("안 보이기", "None"), Lags.None),
        ],
    };

    public static readonly ToggleSetting FoldersBelow = new() {
        Key = "foldersBelow",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("하위폴더 영역을 사진 아래에 두기", "Put the subfolders area below the photos"),
        Default = false,
    };

    // ----- remembering on C: -----

    /// <summary>Tile pictures of added folders are kept on C: so a folder opens at once; the oldest go first.</summary>
    public static readonly NumberSetting TileCacheMb = new() {
        Key = "tileCacheMb",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Weight = new LocalText("C 드라이브: 자동으로 설정된 썸네일을 이만큼까지 저장해요. 작게 하면 지운 것을 다시 만들려고 원본 하드를 더 자주 읽어요.", "Drive C: automatic thumbnails are kept up to this size. Smaller, the original's drive is read more often to make removed ones again."),
        Title = new LocalText("자동으로 설정된 썸네일 저장 용량 (C 드라이브)", "Room on drive C: for automatic thumbnails"),
        Description = new LocalText(
            "[간직하기]에 추가한 폴더의 자동으로 설정된 썸네일을 C 드라이브에 저장해 두면, 하드가 절전 중이어도 폴더를 열 때 바로 보여요. 이 용량을 넘으면 오래 안 본 자동으로 설정된 썸네일부터 지워요. 사용자님이 설정한 썸네일은 이 용량과 상관없이 지우지 않아요.",
            "Automatic thumbnails of folders added to Album Player are kept on C:, so they show at once even while the drive is asleep. Past this size the automatic ones not seen for longest are removed. Your thumbnails are never removed, whatever this size."),
        Min = 200, Max = 200000, Default = 4000, Step = 100,
        Unit = new LocalText("MB", "MB"),
    };

    public static readonly ToggleSetting PremakeTiles = new() {
        Key = "premakeTiles",
        On = Lags.None, Off = Lags.None,
        Weight = new LocalText("하드: 켜면 30초쯤 아무 작업도 안 할 때 깨어 있는 하드를 읽어요. 영상을 재생하는 동안에는 쉬어요.", "Drives: on, an awake drive is read after about 30 seconds of nothing being done. It rests while a video plays."),
        Title = new LocalText("아무 작업도 안 할 때 자동으로 설정된 썸네일 미리 만들어 두기", "Make automatic thumbnails ahead while idle"),
        Description = new LocalText(
            "[간직하기]에 추가한 폴더의 자동으로 설정된 썸네일을, 30초쯤 아무 작업도 안 하고 그 하드가 깨어 있을 때 조금씩 미리 만들어 둬요. 영상을 볼 때는 쉬고 절전 중인 하드를 깨우지 않으며, 작업은 컴퓨터를 사용하지 않을 때 차례대로 진행돼요.",
            "Automatic thumbnails of added folders are made a few at a time while nothing has been done for about 30 seconds and their drive is awake. It pauses while a video plays, never wakes a sleeping drive, and works in order while you are not using the computer."),
        Default = true,
    };

    /// <summary> while the album is scrolled, the screenful it is going to is read instead of the one below, and past it
    /// as many rows as the hand will pass while the pictures asked for come: speed (the α-β filter, Lead) × what they take
    /// (TileSupply.PictureMs) ÷ row height, a row at a time, four screenfuls at most; those rows only from C: or a drive
    /// that is turning. Off, or while the album rests: one screenful below, as before.</summary>
    public static readonly ToggleSetting LeadScroll = new() {
        Key = "leadScroll",
        On = Lags.None, Off = Lags.LeadScrollOff,
        Weight = new LocalText("메모리: 켜면 빠르게 스크롤할 때 그쪽 썸네일을 메모리에 더 담아 둬요(화면 4개 분량까지). 절전 중인 하드는 깨우지 않아요.",
            "Memory: on, more thumbnails ahead are held while scrolling fast (up to four screenfuls). A sleeping drive is never woken for it."),
        Title = new LocalText("스크롤하는 쪽의 썸네일을 더 미리 불러오기", "Read further ahead the way the album is scrolled"),
        Description = new LocalText(
            "스크롤하는 동안 위로 가면 위쪽을, 아래로 가면 아래쪽 썸네일을 미리 불러와요. 빠르게 스크롤할수록 더 멀리까지 불러와요. C 드라이브에 저장된 썸네일과 지금 깨어 있는 하드에서만 불러오고, 절전 중인 하드는 깨우지 않아요. 멈추면 원래대로 아래 한 화면만 불러와요.",
            "While the album is scrolled, what is ahead is read the way it goes, up or down, and the faster it goes the further ahead. Only thumbnails kept on C: and drives that are turning are read; a sleeping drive is never woken. When it rests, one screenful below is read as usual."),
        Default = true,
    };

    /// <summary>: the mouse resting on a tile wakes the drive its file is on (one small block of the file read past
    /// Windows' memory, nothing written, the file let go of at once: Catalog.WakeDrive), so that a drive that was asleep
    /// is turning by the time the file is opened. Off: the drive wakes when the file is opened, as before.</summary>
    public static readonly ToggleSetting WakeOnHover = new() {
        Key = "wakeOnHover",
        On = Lags.None, Off = Lags.OpenSleeping,
        Weight = new LocalText("하드: 켜면 썸네일에 마우스를 올리기만 해도 절전 중인 하드가 깨어나요.", "Drives: on, a sleeping drive wakes and starts turning when the mouse only rests on a thumbnail."),
        Title = new LocalText("썸네일에 마우스를 올리면 절전 중인 하드를 미리 깨우기", "Wake a file's drive when the mouse rests on its thumbnail"),
        Description = new LocalText(
            "하드가 절전 중이면 파일을 열 때 하드가 깨어나느라 몇 초 기다려요. 썸네일에 마우스가 머물면 그 파일을 아주 조금 읽어서 하드를 미리 깨워 둬요. 누를 때쯤에는 하드가 깨어나 있어요. 읽기만 하고 아무것도 쓰지 않아요. 같은 하드는 10초에 한 번만 읽고, 파일을 옮기거나 복사하는 중인 하드와 SSD는 건드리지 않아요.",
            "When an external drive is asleep, opening a file waits a few seconds for the drive to wake. When the mouse rests on a thumbnail, a tiny bit of its file is read to wake the drive ahead, so it is turning by the time you click. It only reads and never writes. The same drive is read at most once every 10 seconds, and a drive that files are being moved or copied on, or an SSD, is left alone."),
        Default = true,
    };

    /// <summary>How long the mouse rests on a tile before its drive is woken (<see cref="WakeOnHover"/>): a mouse passing over the tiles on
    /// its way does not wake every drive it crosses.</summary>
    public static readonly DecimalSetting WakeHoverSeconds = new() {
        Key = "wakeHoverSeconds",
        Lag = Lags.OpenSleeping, Heavier = Heavier.Bigger,
        Title = new LocalText("하드를 깨우기 전에 썸네일에 마우스를 올려 두는 시간", "How long the mouse rests on a thumbnail before its drive is woken"),
        Description = new LocalText(
            "짧을수록 하드가 일찍 깨어나요. 길게 하면 마우스가 썸네일 위를 지나가기만 할 때는 깨우지 않아요. 0이면 마우스가 썸네일에 오자마자 깨워요.",
            "The shorter, the sooner the drive wakes. Longer, a mouse that only passes over the thumbnails wakes nothing. At 0 the drive is woken as soon as the mouse comes onto the thumbnail."),
        Min = 0, Max = 5, Default = 0.3, Step = 0.1,
        Unit = new LocalText("초", "s"),
    };

    // ----- the large view -----

    /// <summary>Rotation increment in degrees for fine left/right rotation (1 to 45, default 10).</summary>
    public static readonly NumberSetting RotateStep = new() {
        Key = "rotateStep",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("한 번에 돌리는 각도", "Angle of one small turn"),
        Description = new LocalText(
            "뷰어창에서 왼쪽으로·오른쪽으로 조금 돌릴 때 한 번에 도는 각도예요.",
            "How far the picture turns each time it is turned a little to the left or to the right in the viewer."),
        Min = 1, Max = 45, Default = 10, Step = 1,
        Unit = new LocalText("도", "°"),
    };

    static DecimalSetting Skip(string key, double seconds) => new() {
        Key = key, Title = SkipTexts.Title, Min = 0.1, Max = 3600, Default = seconds, Step = 0.5, Lag = Lags.None, Heavier = Heavier.Neither,
        Unit = SkipTexts.Seconds,
    };

    /// <summary>The skips, in the order of <see cref="SkipSlots"/>: each has its own time and its own two keys.</summary>
    public static readonly IReadOnlyList<DecimalSetting> SkipTimes = [
        Skip("skipSeconds", 5), Skip("skip2", 30), Skip("skip3", 60), Skip("skip4", 300), Skip("skip5", 0.5), Skip("skip6", 1),
        Skip("skip7", 2), Skip("skip8", 3), Skip("skip9", 10), Skip("skip10", 15),
    ];
    public static readonly DecimalSetting SkipSeconds = SkipTimes[0];

    /// <summary>How many of them are there: six at first, and more when the person adds them.</summary>
    public static readonly NumberSetting SkipCount = new() {
        Key = "skipCount", Lag = Lags.None, Heavier = Heavier.Neither, Title = SkipTexts.CountTitle, Min = 6, Max = SkipTimes.Count, Default = 6,
        Unit = new LocalText("칸", "skips"),
    };

    /// <summary>Step size for D and F keys. 0 steps one video frame at a time (default); otherwise milliseconds (at least one frame).</summary>
    public static readonly NumberSetting PictureStep = new() {
        Key = "pictureStep",
        Lag = Lags.None, Heavier = Heavier.Neither,
        // (No key in it: the AI guide says it to people who changed their keys. The options page says D and F:, 13.)
        Title = new LocalText("‘한 장면 뒤로·앞으로’는 얼마나 움직일까요?", "How far should ‘One scene back / forward’ move?"),
        Description = new LocalText(
            "0이면 한 장씩 움직여요. 영상은 여러 장의 그림으로 되어 있어서, 한 장보다 작게는 움직일 수 없어요.",
            "At 0 it moves one picture at a time. A video is made of many pictures, so it can't move by less than one of them."),
        Min = 0, Max = 2000, Default = 0, Step = 10,   // thousandths of a second; shown in seconds
    };

    /// <summary>How far apart the scenes are where several are shown: the list of scenes to choose from, the GIF
    /// window's scene strip, the small picture over the seek bar. A part is at least this long. (It was D and F's
    /// step previously; D/F now use <see cref="PictureStep"/>.)</summary>
    public static readonly NumberSetting SceneStep = new() {
        Key = "sceneStep",
        Lag = Lags.ManyScenes, Heavier = Heavier.Smaller,
        Title = new LocalText("장면 고르기와 미리보기에서 장면을 얼마마다 보여 줄까요?", "How far apart should scene picking and the previews show scenes?"),
        Description = new LocalText(
            "썸네일 만들기의 장면 고르기, 움짤 만들기의 장면 띠와 손잡이, 재생바에 마우스를 올렸을 때 나오는 작은 그림이 이 간격으로 장면을 보여 줘요. 반복 구간도 이보다 짧게는 정할 수 없어요.",
            "The list of scenes for a thumbnail, the scene strip and the handles of Make a GIF, and the small picture over the playback bar show scenes this far apart. A part can't be shorter than this either."),
        Min = 30, Max = 2000, Default = 200, Step = 10,   // thousandths of a second; shown in seconds
    };

    public static readonly NumberSetting BrightnessStep = new() {
        Key = "brightnessStep",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("보정 키 한 번의 크기", "Size of one adjust step"),
        Description = new LocalText(
            "밝기, 대비, 채도, 색 온도 키를 한 번 누를 때 바뀌는 양이에요. 꾹 누르고 있으면 더 빨리 바뀌어요.",
            "How much one press of the brightness, contrast, saturation and color temperature keys changes. Held down, it speeds up."),
        Min = 1, Max = 20, Default = 3, Step = 1,
    };

    /// <summary>The five numeric parameters of the brightness curve. Empty: default values.
    /// Changed in the options' "Large view" under the brightness types, and in the column at the right of the large
    /// view.</summary>
    public static readonly LightNumbersSetting LightRule = new() {
        Key = "lightNumbers",
        Lag = Lags.None,
        Title = new LocalText("밝기 식의 숫자", "The numbers of the brightness formula"),
    };

    public const string LightKeyList = "list", LightKeyCycle = "cycle";

    /// <summary>What the 4 key and the [밝기 종류] button do: open the list of the five types under the button, in the column
    /// at the right (at first), or go on to the next type as before. With no column shown, the list takes the playback
    /// bar's row; with no bar (full screen, the bar out of sight) it is never put over the picture: the type goes on to
    /// the next, as before.</summary>
    public static readonly ChoiceSetting LightKey = new() {
        Key = "lightKey",
        Title = new LocalText("4 키를 누르면", "When the 4 key is pressed"),
        Description = new LocalText(
            "목록 열기: 다섯 종류가 펼쳐져요(썸네일 만들기 칸에서는 [밝기 종류] 버튼 아래, 그냥 볼 때는 재생바 줄). 차례로 바꾸기: 누를 때마다 다음 종류로 바뀌어요.",
            "Open the list: the five types open (under the [Brightness type] button in the thumbnail column, in the playback bar's row while just watching). Go to the next type: each press goes on to the next one."),
        Default = LightKeyList,
        Choices = [
            new(LightKeyList, new LocalText("목록 열기", "Open the list"), Lags.None),
            new(LightKeyCycle, new LocalText("차례로 바꾸기", "Go to the next type"), Lags.None),
        ],
    };

    /// <summary>Brightness types cycled by the 4 key and the brightness style button (empty means all five).</summary>
    public static readonly LightCycleSetting LightCycle = new() {
        Key = "lightCycle",
        Lag = Lags.None, LagWithEven = Lags.None,
        Title = new LocalText("4 키로 차례로 볼 밝기 종류", "The brightness types the 4 key goes through"),
        Description = new LocalText(
            "4 키와 [밝기 종류] 버튼은 고른 종류로만 차례로 바뀌어요. 처음에는 다섯 종류 모두이고, 적어도 하나는 남아요.",
            "The 4 key and the [Brightness type] button go only through the types chosen. At first all five; at least one stays."),
    };

    /// <summary>The old app's "how much should one wheel step zoom" (1 to 50 %), for the large view: 20 is what it was.</summary>
    public static readonly NumberSetting ViewWheel = new() {
        Key = "viewWheel",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("뷰어창에서 휠 한 칸에 확대하는 폭", "How much one wheel step zooms in the viewer"),
        Min = 1, Max = 50, Default = 20, Step = 1,
        Unit = Texts.Percent,
    };

    public static readonly NumberSetting SubtitleScale = new() {
        Key = "subtitleScale",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자막 크기", "Subtitle size"),
        Min = 50, Max = 300, Default = 100, Step = 10,
        Unit = Texts.Percent,
    };

    public static readonly NumberSetting SubtitleExplorerFontSize = new() {
        Key = "subExplorerFontSize",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자막 탐색기 글자 크기", "Subtitle explorer font size"),
        Description = new LocalText(
            "자막 탐색기 목록의 글자 크기예요. 자막 탐색기 위쪽의 [가−]·[가+] 버튼이나 목록 위에서 Ctrl + 마우스 휠로도 바로 바꿀 수 있어요.",
            "Font size of the subtitle explorer list. You can also change it right in the subtitle explorer with [A−] / [A+] or Ctrl + mouse wheel over the list."),
        Min = 10, Max = 36, Default = 14, Step = 1,
        Unit = new LocalText("px", "px"),
    };

    /// <summary>How long the subtitle explorer stops following the line being said after the person moved the list themself.</summary>
    public static readonly NumberSetting SubtitleExplorerFollowPause = new() {
        Key = "subExplorerFollowPause",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자막 탐색기를 직접 움직인 뒤 다시 따라가기까지", "Before the subtitle explorer follows again after you scroll it"),
        Description = new LocalText(
            "영상이 재생되는 동안 자막 탐색기 목록은 지금 나오는 줄을 가운데쯤에 두고 따라가요. 휠·스크롤바·끌기로 목록을 직접 움직이면 이 시간만큼 따라가기를 쉬고, 그 뒤 다시 지금 줄로 돌아가요. 마우스를 목록 위에 올려 두기만 해서는 멈추지 않아요.",
            "While a video plays, the subtitle explorer list keeps the line being said near its middle. When you move the list yourself with the wheel, the scroll bar or by dragging, it stops following for this long, then goes back to the current line. Just resting the mouse on the list does not stop it."),
        Min = 1, Max = 600, Default = 3, Step = 1,
        Unit = new LocalText("초", "s"),
    };

    /// <summary>Reduces GPU load when playing videos larger than the display (e.g., 4K on a 1080p screen). See <see cref="Drawing"/>.</summary>
    public static readonly ToggleSetting LightDrawing = new() {
        Key = "lightDrawing",
        On = Lags.None, Off = Lags.BigVideo,
        Title = new LocalText("4K 영상의 렉 줄이기", "Reduce lag for 4K videos"),
        Description = new LocalText(
            "4K 영상처럼 모니터보다 큰 영상(FHD 모니터에서 4K·1440p 영상)을 줄여서 보여 줄 때 그래픽 카드가 할 일을 3분의 1쯤으로 줄여서 렉이 줄어요. 색 차이는 255 가운데 평균 0.3~0.5라서 사람 눈에는 안 보여요. 파일은 그대로예요. 끄면 4K 영상에서 렉이 걸릴 수 있어요.",
            "When a 4K video, or another one bigger than the screen shows it (4K or 1440p on an FHD screen), plays, the graphics card gets about a third of the work, so there is less lag. Colors differ by 0.3 to 0.5 out of 255 on average, which the eye can't see. The file stays as it is. Off, 4K videos may lag."),
        Default = true,
    };

    // ----- 4K lag reduction settings -----
    // Fine-grained controls for LightDrawing when playing videos larger than the display or 4K (PlayLoad).
    // Each option defaults to Auto with manual numeric overrides. See ViewerEngine.Busy, Drawing, PlayKinds, PlayCopies.

    public const string FourKAuto = "auto", FourKFixed = "fixed", FourKNone = "none";
    public const string ScalerPlain = "plain", ScalerFine = "fine";

    /// <summary>How big a 4K video is drawn. 알아서: as big as it shows (the steps of Drawing), and smaller while it stutters, down to
    /// <see cref="EaseFloor"/> (with <see cref="EaseWhenBusy"/> on). 늘: at <see cref="DrawSizePercent"/> of its size. 원래: at its own
    /// size.</summary>
    public static readonly ChoiceSetting DrawSize = new() {
        Key = "drawSize",
        Title = new LocalText("4K 영상을 그릴 크기", "The size 4K videos are drawn at"),
        Description = new LocalText(
            "알아서: 모니터에 보이는 크기에 맞춰 줄여서 그려요(보이는 크기보다 작게는 줄이지 않아서 눈으로는 차이가 없어요). 버벅이면 ‘화질을 낮출 때 가장 낮은 해상도’까지 더 줄였다가 여유가 생기면 다시 키워요. 늘 아래 크기로: 4K 영상을 늘 아래 %의 크기로 그려요. 원래 크기로: 줄이지 않아요.",
            "Automatically: drawn as big as it shows on the screen (never smaller than that, so the eye sees no difference). While it stutters it is drawn smaller, down to ‘How far may the quality go down?’, and bigger again once there is room. Always the size below: a 4K video is always drawn at the percent below. At its own size: never smaller."),
        Default = FourKAuto,
        Choices = [
            new(FourKAuto, new LocalText("알아서", "Automatically"), Lags.None),
            new(FourKFixed, new LocalText("늘 아래 크기로", "Always the size below"), Lags.DrawFixedBig),
            new(FourKNone, new LocalText("원래 크기로", "At its own size"), Lags.BigVideo),
        ],
    };

    /// <summary>The size of <see cref="DrawSize"/>'s "늘 아래 크기로", in percent of the stored size. Below 50 the picture is halved
    /// first and then made smaller again (Drawing.Options), so no stored dot is skipped.</summary>
    public static readonly NumberSetting DrawSizePercent = new() {
        Key = "drawSizePercent",
        Lag = Lags.BigVideo, Heavier = Heavier.Bigger,
        Weight = new LocalText("화질: 작을수록 흐려져요. 50%면 4K 영상을 FHD 크기로 그려요.", "Picture: the smaller, the softer. At 50% a 4K video is drawn at FHD size."),
        Title = new LocalText("4K 영상을 늘 그릴 크기", "The size 4K videos are always drawn at"),
        Description = new LocalText("4K 영상을 원래 해상도의 몇 %로 그릴지 정해요. 작을수록 그래픽 카드가 할 일이 줄고 흐려져요.",
            "How big 4K videos are drawn, in percent of their size. The smaller, the less the graphics card has to do and the softer the picture."),
        Min = 25, Max = 100, Default = 50, Step = 5,
        Unit = Texts.Percent,
    };

    /// <summary>The last making-smaller of a video shown smaller than it is stored: plain (bilinear) or fine (hermite, corrected, in
    /// linear light: Drawing.ScalerOptions). 알아서: fine until the video stutters, then plain for the rest of the file.</summary>
    public static readonly ChoiceSetting DrawScaler = new() {
        Key = "drawScaler",
        Title = new LocalText("4K 영상을 모니터 크기로 줄이는 방식", "How 4K videos are made smaller for the screen"),
        Description = new LocalText(
            "가볍게: 그래픽 카드가 할 일이 3분의 1쯤이에요. 색 차이는 255 가운데 평균 0.3~0.5라서 눈에는 안 보여요. 알아서: 곱게 줄이다가 버벅이면 가볍게 바꿔요. 곱게: 점을 더 고르게 섞어서 줄여요(그래픽 카드가 할 일이 3배쯤).",
            "Lightly: about a third of the work for the graphics card; colors differ by 0.3 to 0.5 out of 255 on average, which the eye can't see. Automatically: finely until the video stutters, then lightly. Finely: the dots are mixed more evenly (about three times the work)."),
        Default = ScalerPlain,
        Choices = [
            new(ScalerPlain, new LocalText("가볍게", "Lightly"), Lags.None),
            new(FourKAuto, new LocalText("알아서", "Automatically"), Lags.SizeChanges),
            new(ScalerFine, new LocalText("곱게", "Finely"), Lags.BigVideo),
        ],
    };

    /// <summary>How many scenes a second of a 4K video are shown. 알아서: all, and when it stutters fewer, evenly (two of every three,
    /// one of every two, …), down to <see cref="PlayFpsLeast"/>, and more again after a while without stutters. 늘: never more than
    /// PlayFpsLeast. A video the graphics card can't decode also has the decoder leave out scenes it is late for, and scenes no other
    /// scene is made from (ViewerEngine.Busy).</summary>
    public static readonly ChoiceSetting PlayFps = new() {
        Key = "playFps",
        Title = new LocalText("4K 영상을 1초에 보여 줄 장 수", "Scenes a second of 4K videos"),
        Description = new LocalText(
            "알아서: 다 보여 주다가 버벅이면 1초에 보여 주는 장 수를 고르게 줄이고(60장이면 40장, 30장…), 한동안 괜찮으면 다시 늘려요. 그래픽 카드가 풀지 못하는 영상은 늦은 장면을 건너뛰고 풀어요. 늘 아래 장 수까지: 4K 영상은 늘 1초에 아래 장 수까지만 보여 줘요. 줄이지 않기: 늘 다 보여 줘요. 소리는 어느 쪽이든 그대로예요.",
            "Automatically: every scene, and when it stutters fewer a second, evenly (40 of 60, 30 …), and more again after a while without stutters. A video the graphics card can't decode skips the scenes it is late for. Always up to the number below: 4K videos never show more scenes a second than that. Never fewer: every scene, always. The sound is as it is either way."),
        Default = FourKAuto,
        Choices = [
            new(FourKAuto, new LocalText("알아서", "Automatically"), Lags.None),
            new(FourKFixed, new LocalText("늘 아래 장 수까지", "Always up to the number below"), Lags.None),
            new(FourKNone, new LocalText("줄이지 않기", "Never fewer"), Lags.BigVideo),
        ],
    };

    /// <summary><see cref="PlayFps"/>'s number: 알아서 goes no lower; 늘 shows no more.</summary>
    public static readonly NumberSetting PlayFpsLeast = new() {
        Key = "playFpsLeast",
        Lag = Lags.BigVideo, Heavier = Heavier.Bigger,
        Weight = new LocalText("움직임: 작을수록 움직임이 덜 매끄러워 보여요. 30이면 1초에 60장인 영상을 두 장에 한 장씩 보여 줘요.",
            "Motion: the smaller, the less smooth it looks. At 30, a video of 60 scenes a second shows one of every two."),
        Title = new LocalText("4K 영상을 1초에 보여 줄 가장 적은 장 수", "The fewest scenes a second for 4K videos"),
        Description = new LocalText("‘알아서’일 때는 버벅여도 1초에 이보다 적게 줄이지 않아요. ‘늘 아래 장 수까지’일 때는 1초에 이만큼까지만 보여 줘요.",
            "With ‘Automatically’, a stuttering video never goes below this many scenes a second. With ‘Always up to the number below’, no more than this many are shown."),
        Min = 10, Max = 60, Default = 30, Step = 5,
        Unit = new LocalText("장", " scenes"),
    };

    /// <summary>① A copy to play: a 4K video this computer stuttered on gets, while nothing plays and the computer is
    /// free, a copy at the screen's size in a format its graphics card decodes (H.264 by Windows' own encoder), kept on C:
    /// and played from the next time instead of the original. The original is never touched; thumbnails, GIFs and JPGs are
    /// made from the original. Off: none are made, and those made are not played.</summary>
    public static readonly ChoiceSetting PlayCopy = new() {
        Key = "playCopy",
        Weight = new LocalText("C 드라이브: 사본 하나가 보통 수백 MB예요. 아래 한도를 넘으면 오래 안 본 것부터 지워요.",
            "C: drive: a copy is usually a few hundred MB. Past the limit below, the ones not played for longest are deleted."),
        Title = new LocalText("4K 영상의 재생용 사본", "Copies to play 4K videos from"),
        Description = new LocalText(
            "알아서: 이 컴퓨터에서 버벅인 4K 영상만, 영상을 안 볼 때 뒤에서 모니터 크기의 가벼운 사본을 만들어 두고 다음부터는 사본을 틀어요. 원본은 그대로예요. 사본은 다시 압축한 것이라 원본보다 조금 흐릴 수 있고, 썸네일·움짤·jpg는 늘 원본에서 만들어요. 원본이 바뀌면(크기나 고친 시각) 그 사본은 쓰지 않아요.",
            "Automatically: only for 4K videos that stuttered on this computer, a light copy at the screen's size is made behind while no video plays, and played from the next time. The original stays as it is. A copy is compressed again, so it may be a little softer than the original; thumbnails, GIFs and JPGs are always made from the original. If the original changes (its size or the time it was changed), its copy is not used."),
        Default = FourKAuto,
        Choices = [
            new(FourKAuto, new LocalText("알아서", "Automatically"), Lags.Making),
            new(FourKNone, new LocalText("만들지 않기", "Never"), Lags.BigVideo),
        ],
    };

    /// <summary>How much room the copies may take on C:, in MB; past it the ones not played for longest go first.</summary>
    public static readonly NumberSetting PlayCopyRoom = new() {
        Key = "playCopyRoom",
        Lag = Lags.BigVideo, Heavier = Heavier.Smaller,
        Weight = new LocalText("C 드라이브: 사본이 많아도 이 크기까지만 써요.", "C: drive: the copies never take more than this."),
        Title = new LocalText("재생용 사본에 쓸 공간", "Room for the copies"),
        Description = new LocalText("넘으면 오래 안 본 사본부터 지워요. 작을수록 사본이 적게 남아서 원본 4K를 트는 일이 많아져요.",
            "Past it, the copies not played for longest are deleted. The smaller, the fewer copies stay, and the more often the 4K original plays."),
        Min = 1024, Max = 512000, Default = 10240, Step = 1024,
        Unit = new LocalText("MB", "MB"),
    };

    /// <summary>The copy's size, in percent of the screen's (a vertical 4K video on an FHD screen: 1080 × 1920 at 100).</summary>
    public static readonly NumberSetting PlayCopySize = new() {
        Key = "playCopySize",
        Lag = Lags.BigVideo, Heavier = Heavier.Bigger,
        Weight = new LocalText("화질: 작을수록 사본이 흐려져요. 100%면 모니터와 같은 크기예요. C 드라이브: 클수록 사본이 커요.",
            "Picture: the smaller, the softer the copy. At 100% it is as big as the screen. C: drive: the bigger, the bigger the copies."),
        Title = new LocalText("재생용 사본의 크기", "The size of the copies"),
        Description = new LocalText("모니터 크기의 몇 %로 만들지 정해요. 세로 4K 영상이면 FHD 모니터에서 100%는 1080×1920이에요. 원본보다 크게는 만들지 않아요.",
            "In percent of the screen's size. For a vertical 4K video on an FHD screen, 100% is 1080×1920. Never bigger than the original."),
        Min = 50, Max = 200, Default = 100, Step = 10,
        Unit = Texts.Percent,
    };

    /// <summary>②: what helped a kind of video (its size, scenes a second and format) on this computer is remembered
    /// (play-kinds.txt beside the database, on this computer only), and the next of that kind starts with
    /// it.</summary>
    public static readonly ChoiceSetting PlayKinds = new() {
        Key = "playKinds",
        Title = new LocalText("버벅인 4K 영상의 종류 기억하기", "Remember the kinds of 4K videos that stuttered"),
        Description = new LocalText(
            "알아서: 이 컴퓨터에서 버벅인 4K 영상과 크기·1초에 몇 장·형식이 같은 영상은 다음부터 첫 장면부터 알맞게 낮춰서 틀어요. 다른 컴퓨터와 주고받지 않아요. 기억하지 않기: 영상마다 처음에는 원래대로 틀고, 버벅이면 그때 낮춰요.",
            "Automatically: a video of the same size, scenes a second and format as a 4K video that stuttered on this computer starts lowered as needed from its first scene. It is not shared with other computers. Never: each video starts as it is and is lowered only once it stutters."),
        Default = FourKAuto,
        Choices = [
            new(FourKAuto, new LocalText("알아서", "Automatically"), Lags.None),
            new(FourKNone, new LocalText("기억하지 않기", "Never"), Lags.BigVideo),
        ],
    };

    /// <summary>③: while a 4K video plays, the program's other work rests: the album's moving thumbnails, the seek bar's
    /// pictures and the scenes around read ahead, and making files behind. A large view that is minimized draws a scene a
    /// second meanwhile (its sound goes on).</summary>
    public static readonly ChoiceSetting RestOthers = new() {
        Key = "restOthers",
        Title = new LocalText("4K 영상을 트는 동안 앱의 다른 일", "The program's other work while a 4K video plays"),
        Description = new LocalText(
            "알아서: 4K 영상을 트는 동안 앨범창의 움직이는 썸네일을 멈추고, 재생바 미리보기를 미리 읽거나 마우스를 멈춘 곳을 정확한 장면으로 다시 읽지 않고, 앞뒤 장면을 미리 읽어 두지 않고, 뒤에서 파일을 만드는 일은 쉬어요. 영상 창을 내려 두면 영상은 1초에 1장만 그리고 소리는 그대로 내요. 쉬지 않기: 다른 영상과 똑같이 해요.",
            "Automatically: while a 4K video plays, the album's moving thumbnails stop, the playback bar's preview is neither read ahead nor read again exactly where the mouse rests, the scenes around are not read ahead, and making files behind rests. While the video's window is minimized, the video is drawn once a second and its sound goes on. Never: as with other videos."),
        Default = FourKAuto,
        Choices = [
            new(FourKAuto, new LocalText("알아서", "Automatically"), Lags.None),
            new(FourKNone, new LocalText("쉬지 않기", "Never"), Lags.AppBusyWith4K),
        ],
    };

    /// <summary>④: with videos playing in two large views at once, the one clicked last stays as it is and the others are
    /// lowered first.</summary>
    public static readonly ChoiceSetting TwoVideos = new() {
        Key = "twoVideos",
        Title = new LocalText("영상 두 개를 함께 틀 때", "Two videos playing at once"),
        Description = new LocalText(
            "알아서: 버벅이면 마지막으로 누른 창은 그대로 두고 다른 창부터 화질과 장 수를 낮춰요. 똑같이: 버벅인 창부터 낮춰요.",
            "Automatically: when they stutter, the window clicked last stays as it is and the other is lowered first. Evenly: the one that stuttered is lowered first."),
        Default = FourKAuto,
        Choices = [
            new(FourKAuto, new LocalText("알아서", "Automatically"), Lags.None),
            new(FourKNone, new LocalText("똑같이", "Evenly"), Lags.TwoVideos),
        ],
    };

    /// <summary>When a lag is judged while a video plays (not the scenes missed as it opens or goes to a place), a small window with
    /// [Reduce lag] and X comes up in the corner just above the playback bar; its X keeps it away for that video. Off: it never
    /// comes up, and [Reduce lag] stays in the controls window (right-click).</summary>
    public static readonly ToggleSetting LagAutoHint = new() {
        Key = "lagAutoHint",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("버벅일 때 [렉 줄이기] 작은 창 띄우기", "Show a small [Reduce lag] window when a video stutters"),
        Description = new LocalText(
            "영상이 재생 중에 버벅이면 화면 오른쪽 아래, 재생바 바로 위에 작은 창이 떠요. [렉 줄이기]를 누르면 까닭을 보고 설정을 한 번에 바꿀 수 있어요. X를 누르면 그 영상에서는 다시 뜨지 않아요. 영상을 열거나 다른 곳으로 옮길 때 잠깐 놓치는 장면으로는 뜨지 않아요. 꺼 두어도 영상을 오른쪽 클릭하면 [렉 줄이기]가 있어요.",
            "When a video stutters while it plays, a small window comes up at the bottom right, just above the playback bar. Press [Reduce lag] to see why and change the settings in one go. Press X and it won't come up again for that video. Scenes missed for a moment while a video opens or jumps to another place don't bring it up. Even with this off, [Reduce lag] is there when you right-click the video."),
        Default = false,
    };

    /// <summary>A video the graphics card can't keep up with is drawn smaller and stretched
    /// to the screen, as much smaller as the card needs, and back up slowly when it has room again; one heavier than [내
    /// 컴퓨터에서 재 보기] measured starts smaller. The formulas: <see cref="DrawPower"/>. Off: drawn as before.</summary>
    public static readonly ToggleSetting EaseWhenBusy = new() {
        Key = "easeWhenBusy",
        On = Lags.None, Off = Lags.HeavyDrawing,
        Weight = new LocalText("화질: 켜면 그래픽 카드가 버거울 때 영상이 조금 흐려져요. 여유가 생기면 천천히 다시 선명해져요.",
            "Picture: on, a video gets a little softer while the graphics card can't keep up, and slowly sharp again once it can."),
        Title = new LocalText("버벅이면 화질을 잠시 낮춰 재생하기", "Draw lighter when a video stutters"),
        Description = new LocalText(
            "그래픽 카드가 영상을 제때 못 그려서 영상이 끊기기 시작하면, 영상을 더 작게 그려서 화면 크기로 늘려 보여 줘요(화질을 잠시 낮춰요). 그래픽 카드가 할 일이 확 줄고, 그동안 조금 흐려져요. 여유가 생기면 천천히 다시 원래 화질로 올려요. [내 컴퓨터에서 재 보기]로 재 두었으면 이 컴퓨터에 무거운 영상은 처음부터 화질을 낮춰 재생해요. 파일은 그대로예요. 끄면 버벅여도 원래 화질 그대로 재생해요.",
            "When the graphics card can't draw a video in time and scenes begin to be missed, the video is drawn smaller and stretched to the screen. The card gets much less work, and the picture is a little softer meanwhile. Once the card has room again it is drawn bigger again, slowly. If you measured with [Measure on my computer], a video too heavy for this computer is drawn lighter from the start. The file stays as it is. Off: drawn as it is, stutter or not."),
        Default = true,
    };

    /// <summary>How small <see cref="EaseWhenBusy"/> may draw a video, in percent of its size (100: never smaller). Down
    /// to 25 sinceK 렉: below half the making-smaller is done in two passes (Drawing.Smaller), so no dot is
    /// skipped.</summary>
    public static readonly NumberSetting EaseFloor = new() {
        Key = "easeFloor",
        Lag = Lags.HeavyDrawing, Heavier = Heavier.Bigger,
        Weight = new LocalText("화질: 작을수록 버벅일 때 더 흐려질 수 있어요.", "Picture: the smaller, the softer a stuttering video may get."),
        Title = new LocalText("화질을 낮출 때 가장 낮은 해상도", "The smallest size when drawing lighter"),
        Description = new LocalText(
            "버벅일 때 원래 해상도의 몇 %까지 낮출지 정해요. 작을수록 버벅임이 덜하고 더 흐려질 수 있어요. 100이면 낮추지 않아요.",
            "How small a stuttering video may be drawn, in percent of its size. The smaller, the less it stutters and the softer it may get. At 100 it is never drawn smaller."),
        Min = 25, Max = 100, Default = 50, Step = 5,
        Unit = Texts.Percent,
    };

    /// <summary>: with <see cref="EaseWhenBusy"/> on, a video is drawn a step lighter before scenes are missed, once what
    /// a scene is expected to take the graphics card (SRTT + 4·RTTVAR of each scene's time, DrawJitter) is more than this
    /// part of a scene's time. Behind it is the waiting line's formula (M/M/1): with the card busy ρ of the time, a scene
    /// waits about ρ ÷ (1 − ρ) times its drawing, 4 at 0.8, 9 at 0.9, so it is eased while there is still room. 100: only
    /// when a scene is expected to take the whole of its time.</summary>
    public static readonly NumberSetting EaseAhead = new() {
        Key = "easeAhead",
        Lag = Lags.HeavyDrawing, Heavier = Heavier.Bigger,
        Weight = new LocalText("화질: 작을수록 일찍 화질을 낮춰서 조금 더 자주 흐려질 수 있어요.", "Picture: the smaller, the sooner it is drawn lighter, so it may be a little softer more often."),
        Title = new LocalText("미리 화질을 낮추기 시작하는 기준", "When to draw lighter before scenes are missed"),
        Description = new LocalText(
            "한 장면을 그리는 데 걸릴 것 같은 시간이 한 장면에 쓸 수 있는 시간의 이만큼을 넘으면, 영상이 끊기기 전에 화질을 한 단계 낮춰요. 걸릴 것 같은 시간은 지금까지 걸린 시간의 평균에, 들쭉날쭉한 정도의 4배를 더해서 어림해요. 100이면 한 장면 시간을 다 쓸 것 같을 때만 낮춰요.",
            "When a scene is expected to take more than this part of the time a scene has, the video is drawn a step lighter before scenes are missed. The expected time is the average time scenes took plus four times how much it varied. At 100 it is drawn lighter only when a scene is expected to take the whole of its time."),
        Min = 50, Max = 100, Default = 80, Step = 5,
        Unit = Texts.Percent,
    };

    /// <summary>: the speaker of a large view is opened with a sound buffer of twice the jump of the drawing (DrawJitter:
    /// SRTT + 4·RTTVAR of what a scene took the graphics card, as last seen), at least mpv's own 0.2 seconds and at most
    /// <see cref="SoundAheadMost"/>. Little's law (the people in a shop = how fast they come × how long they stay) for the
    /// sound: what must wait in the buffer = what is played a second × the longest the player may be held up. mpv takes
    /// the buffer when it opens the speaker, so a change is used from the next large view (the speaker stays open from
    /// file to file). The scenes' queue (vd-queue) is not used: mpv's manual says of it "This should not be used with
    /// hardware decoding". Off: mpv's 0.2 seconds, as before.</summary>
    public static readonly ToggleSetting SoundAhead = new() {
        Key = "soundAhead",
        On = Lags.None, Off = Lags.OthersBusy,
        Weight = new LocalText("소리: 켜면 소리를 키우고 줄인 것이 미리 불러 둔 만큼(가장 길면 아래 시간) 늦게 들릴 수 있어요. 메모리는 1초에 400KB쯤이라 거의 안 써요.",
            "Sound: on, turning the sound up or down may be heard up to as late as what is held (at most the time below). The memory is about 400 KB a second, next to nothing."),
        Title = new LocalText("소리가 끊기지 않게 소리를 미리 넉넉히 불러 두기", "Hold more sound so it does not break up"),
        Description = new LocalText(
            "그래픽 카드가 장면을 그리는 시간이 들쭉날쭉한 컴퓨터에서는, 다음에 여는 뷰어창의 소리를 그만큼 넉넉히 미리 불러 두고 틀어요. 미리 불러 두는 시간은 그리는 시간이 들쭉날쭉한 정도의 2배이고, 적어도 0.2초예요. 소리는 장면 하나가 늦는 것보다 끊기는 것이 더 잘 들려요. 끄면 늘 0.2초예요.",
            "On a computer where the graphics card takes now longer, now shorter to draw a scene, the next viewer holds that much more sound before it plays. What is held is twice the jump of the drawing, and at least 0.2 seconds. A break in the sound is heard more easily than one late scene. Off: always 0.2 seconds."),
        Default = true,
    };

    /// <summary>The most sound <see cref="SoundAhead"/> holds, in seconds. mpv's manual: a bigger buffer "may make soft-volume and other
    /// filters react slower".</summary>
    public static readonly DecimalSetting SoundAheadMost = new() {
        Key = "soundAheadMost",
        Lag = Lags.OthersBusy, Heavier = Heavier.Smaller,
        Weight = new LocalText("소리: 클수록 소리를 키우고 줄인 것이 늦게 들릴 수 있어요.", "Sound: the bigger, the later turning the sound up or down may be heard."),
        Title = new LocalText("소리를 미리 불러 두는 가장 긴 시간", "The most sound to hold"),
        Description = new LocalText(
            "소리를 이보다 길게 미리 불러 두지는 않아요. 길수록 덜 끊기고, 소리 크기를 바꾼 것이 늦게 들릴 수 있어요.",
            "No more sound than this is held. The longer, the harder it is to break up, and a change of volume may be heard later."),
        Min = 0.2, Max = 2, Default = 0.5, Step = 0.1,
        Unit = new LocalText("초", "s"),
    };

    /// <summary>: while a large view plays a video that is seen or heard, the program goes one class above other programs
    /// and Windows does not slow it down to save power (<c>VideoFirst</c>), its own work behind steps down so that it
    /// stays where it was (<see cref="BehindThreads"/>), and once the video has played on for a moment a little more of it
    /// is read ahead (the large view's read-ahead). Off: none of it, as before.</summary>
    public static readonly ToggleSetting VideoFirst = new() {
        Key = "videoFirst",
        On = Lags.None, Off = Lags.OthersBusy,
        Title = new LocalText("다른 프로그램이 바쁠 때 영상 재생 우선", "Put the video first when other programs are busy"),
        Description = new LocalText(
            "영상을 재생하는 동안 앨범 플레이어가 다른 프로그램보다 먼저 일하고, 영상을 조금 더 미리 불러 둬요. 다른 프로그램이 바빠도 영상이 덜 끊겨요. 대신 그동안 다른 프로그램은 조금 느려질 수 있어요. 영상을 멈추거나, 창을 내려 두고 소리도 안 나면 바로 원래대로 돌아가요.",
            "While a video plays, Album Player works ahead of other programs and reads a little more of the video ahead. The video stutters less when other programs are busy. Other programs may be a little slower meanwhile. When the video is paused, or its window is minimized and makes no sound, everything goes back at once."),
        Default = true,
    };

    /// <summary>: while a large view plays a video that is seen or heard, the programs the person chose (<see
    /// cref="GiveWayPrograms"/>) go one priority class lower, and back the moment it is paused, hidden and silent, or
    /// closed (GiveWay). Off at first: it slows down programs that are not this one.</summary>
    public static readonly ToggleSetting GiveWay = new() {
        Key = "giveWay",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("영상을 보는 동안 고른 프로그램의 우선순위 낮추기", "Chosen programs give way while a video plays"),
        Description = new LocalText(
            "영상을 재생하는 동안 고른 프로그램(AI 코딩 앱처럼 컴퓨터를 많이 쓰는 것)의 우선순위를 한 단계 낮춰서, 그 프로그램이 바빠도 영상이 덜 끊기게 해요. 그동안 그 프로그램은 조금 느려질 수 있어요. 영상을 멈추거나 창을 닫으면 바로 원래대로 돌아가요.",
            "While a video plays, the programs you choose (busy ones, such as an AI coding app) go one priority step lower, so the video stutters less while they work. They may be a little slower meanwhile. Pause the video or close its window and they go back at once."),
        Default = false,
    };

    /// <summary>The programs that give way (<see cref="GiveWay"/>): their names as Task Manager's Details shows them, without ".exe",
    /// one after another with "|" between. Empty at first: none.</summary>
    public static readonly TextSetting GiveWayPrograms = new() {
        Key = "giveWayPrograms",
        Lag = Lags.None,
        Title = new LocalText("영상을 보는 동안 우선순위를 낮출 프로그램", "Programs that give way while a video plays"),
    };

    /// <summary>The names in <see cref="GiveWayPrograms"/>.</summary>
    public static IReadOnlyList<string> GiveWayNames(string stored) =>
        stored.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>While a large view's video is paused, enough of what comes next is read once, before the
    /// drive goes to sleep, and when it plays on that is what plays while the drive wakes; how long each drive keeps the
    /// video waiting is learned (DriveWaits, the formula of RFC 6298) and a slow one gets more, paused or playing. Off:
    /// paused, mpv's own one second, as before.</summary>
    public static readonly ToggleSetting AheadWhilePaused = new() {
        Key = "aheadWhilePaused",
        On = Lags.None, Off = Lags.AfterPause,
        Weight = new LocalText("메모리: 멈춘 동안 이어서 볼 부분을 메모리에 더 담아 둬요(20Mbps 영상의 10초면 25MB쯤). 남은 메모리가 적으면 덜 불러 둬요.",
            "Memory: while paused, more of what comes next is held (10 seconds of a 20 Mbps video is about 25 MB). With little memory free, less is read."),
        Title = new LocalText("일시정지한 동안에도 이어서 볼 부분을 미리 불러 두기", "Read ahead while a video is paused"),
        Description = new LocalText(
            "영상을 멈추면 하드가 절전 상태에 들어가기 전에 이어서 볼 부분을 넉넉히 불러 두고, 그다음에는 더 불러오지 않아요. 다시 재생하면 하드가 깨어나는 동안 불러 둔 부분이 이어서 나와요. 하드마다 영상이 하드를 기다린 시간을 기억해 두고, 느리거나 깨어나는 데 오래 걸리는 하드는 더 많이 불러 둬요.",
            "When a video is paused, enough of what comes next is read before the drive goes to sleep, and then nothing more. When it plays on, what was read plays while the drive wakes up. How long each drive kept the video waiting is remembered, and more is read for a drive that is slow or takes long to wake."),
        Default = true,
    };

    /// <summary>The least a paused video reads ahead with <see cref="AheadWhilePaused"/> on; a drive that has been seen to
    /// take longer gets more by itself.</summary>
    public static readonly NumberSetting PausedAheadSeconds = new() {
        Key = "pausedAheadSeconds",
        Lag = Lags.WakesLonger, Heavier = Heavier.Smaller,
        Weight = new LocalText("메모리: 클수록 멈춘 동안 메모리를 더 써요.", "Memory: the bigger, the more is held while paused."),
        Title = new LocalText("일시정지한 동안 적어도 미리 불러 둘 시간", "How much to read ahead while paused, at least"),
        Description = new LocalText(
            "외장하드는 깨어나는 데 보통 몇 초가 걸려요. 하드가 이보다 오래 걸린 적이 있으면 그 하드는 저절로 더 불러 둬요.",
            "An external drive usually takes a few seconds to wake. A drive that has taken longer than this gets more read by itself."),
        Min = 1, Max = 120, Default = 10, Step = 1,
        Unit = new LocalText("초", "s"),
    };

    /// <summary> ②: the large view keeps this much of what was just played in memory (mpv's seekable cache with its back
    /// buffer), so going back to it does not read the drive again. 0: nothing is kept, as before.</summary>
    public static readonly NumberSetting BackSeconds = new() {
        Key = "backSeconds",
        Lag = Lags.GoingBack, Heavier = Heavier.Smaller,
        Weight = new LocalText("메모리: 방금 본 부분을 이만큼 메모리에 남겨 둬요(20Mbps 영상의 60초면 150MB쯤). 남은 메모리가 적으면 덜 남겨요.",
            "Memory: this much of what was played is held (60 seconds of a 20 Mbps video is about 150 MB). With little memory free, less is kept."),
        Title = new LocalText("되감을 때 쓰려고 남겨 둘 시간", "How much just-played video to keep for going back"),
        Description = new LocalText(
            "방금 본 부분을 메모리에 남겨 둬서, 되감거나 구간이 다시 돌 때 하드에서 다시 불러오지 않고 바로 나와요. 0이면 남기지 않아요.",
            "What was just played stays in memory, so going back to it, or a part going round, shows at once without reading the drive again. At 0 nothing is kept."),
        Min = 0, Max = 600, Default = 60, Step = 10,
        Unit = new LocalText("초", "s"),
    };

    /// <summary>: while a large view plays a video, the memory free is followed once a second with Holt's trend
    /// (MemoryHold), and when it would reach <see cref="MemorySafety"/> sooner than the seconds read ahead, or Windows
    /// says memory is low, what the video holds read ahead and of its scenes is kept from being taken by Windows until it
    /// is paused or closed. Off: Windows takes from it as from any program, as before.</summary>
    public static readonly ToggleSetting MemoryHoldOn = new() {
        Key = "memoryHold",
        On = Lags.None, Off = Lags.ShortOfMemory,
        Weight = new LocalText("메모리: 보호하는 동안에는 영상이 미리 불러 둔 만큼(보통 수십~수백 MB)을 Windows가 다른 프로그램에 내주지 않아요.",
            "Memory: while it holds, what the video read ahead (usually tens to hundreds of MB) is not given to other programs by Windows."),
        Title = new LocalText("메모리가 부족해지기 전에 재생 중인 영상 보호하기", "Hold the playing video before memory runs short"),
        Description = new LocalText(
            "영상을 재생하는 동안 1초마다 남은 메모리가 줄어드는 빠르기를 봐요. 이대로 가면 미리 불러 둔 시간보다 빨리 기준선까지 줄어들 것 같거나 Windows가 메모리가 부족하다고 하면, 영상이 미리 불러 둔 것과 장면을 Windows가 가져가지 못하게 지켜요. 그래서 다른 프로그램이 메모리를 많이 써도 영상이 하드에서 다시 불러오느라 멈추지 않아요. 영상을 멈추거나 창을 닫으면 바로 풀어요. 끄면 Windows가 다른 프로그램처럼 메모리를 가져가요.",
            "While a video plays, how fast the free memory goes down is looked at every second. If at that pace it would reach the safety line sooner than what was read ahead lasts, or Windows says memory is low, what the video read ahead and its scenes are held so that Windows can't take them. Then the video does not stop to read them from the drive again while other programs use a lot of memory. Pause the video or close its window and it lets go at once. Off: Windows takes memory from it as from any program."),
        Default = true,
    };

    /// <summary>The safety line of <see cref="MemoryHoldOn"/>: the free memory it should not be expected to fall under, in MB.</summary>
    public static readonly NumberSetting MemorySafety = new() {
        Key = "memorySafety",
        Lag = Lags.ShortOfMemory, Heavier = Heavier.Smaller,
        Weight = new LocalText("메모리: 클수록 일찍 보호해요.", "Memory: the bigger, the sooner it holds."),
        Title = new LocalText("메모리 보호 기준선", "Memory safety line"),
        Description = new LocalText(
            "남은 메모리가 이만큼 아래로 내려가기 전에 재생 중인 영상을 보호해요. 클수록 일찍 보호해요.",
            "The playing video is held before the free memory goes under this. The bigger, the sooner."),
        Min = 256, Max = 8192, Default = 1024, Step = 256,
        Unit = new LocalText("MB", "MB"),
    };

    /// <summary>: while a large view's video plays, the places of its thumbnails' scenes are read ahead into Windows'
    /// memory of the file, a piece at a time while the player has all it wants (ViewerEngine.Around), so that a jump to
    /// one does not wait for the drive. Off: nothing is read for them, as before.</summary>
    public static readonly ToggleSetting ReadAroundScenes = new() {
        Key = "readAroundScenes",
        On = Lags.None, Off = Lags.JumpToScene,
        Weight = new LocalText("하드·메모리: 영상마다 썸네일 장면 앞뒤를 불러 둬요(장면마다 수십 MB까지, 영상 하나에 512MB까지). 불러 둔 것은 Windows가 기억해 두고, 메모리가 필요하면 Windows가 바로 비워요.",
            "Drives and memory: around each thumbnail's scene is read (up to tens of MB a scene, 512 MB a video). Windows keeps what was read, and lets it go at once when memory is wanted."),
        Title = new LocalText("썸네일 장면 앞뒤를 미리 불러 두기", "Read ahead around thumbnails' scenes"),
        Description = new LocalText(
            "영상을 재생하는 동안 하드에 여유가 있을 때, 그 영상의 썸네일 장면 앞뒤를 조금씩 미리 불러 둬요. 썸네일을 눌러 그 장면으로 건너뛰면 하드를 기다리지 않고 바로 나와요. 재생에 필요한 읽기가 늘 먼저이고, 오래 멈춰 둔 동안에는 불러오지 않아요. SSD에 있는 영상은 원래 빨라서 불러오지 않아요.",
            "While a video plays and its drive has nothing else to do, a little around each of its thumbnails' scenes is read ahead. Click a thumbnail to jump to its scene and it shows at once without waiting for the drive. What playing needs is always read first, and nothing is read while a video stays paused for long. Videos on an SSD are fast already and are not read."),
        Default = true,
    };

    /// <summary> while the hand moves on the seek bar or holds ← →, where it is going is guessed (the α-β filter, Lead)
    /// and read before it gets there: the bar's small picture of that place after the one under the pointer, and the part
    /// of the file the player will read there once the player shows the place it was sent to (ViewerEngine.Lead). Off: as
    /// before.</summary>
    public static readonly ToggleSetting LeadSeek = new() {
        Key = "leadSeek",
        On = Lags.None, Off = Lags.LeadSeekOff,
        Weight = new LocalText("하드: 켜면 재생바를 끄는 동안 갈 곳을 조금 더 읽어요(한 번에 16MB까지). 재생 중인 하드에서만 읽어요.",
            "Drives: on, a little more is read where the bar is heading while it is dragged (16 MB at a time at most), only from the drive the video plays from."),
        Title = new LocalText("재생바를 끌 때 갈 곳을 미리 불러 두기", "Read ahead where the seek bar is heading"),
        Description = new LocalText(
            "재생바 위에서 마우스를 움직이거나 끌 때, ← →를 누르고 있을 때 움직이는 방향을 보고 곧 갈 곳의 미리보기와 장면을 먼저 불러 둬요. 지금 가리키는 곳을 늘 먼저 불러오고, 손을 멈추거나 되돌리면 바로 그만 불러와요. SSD에 있는 영상은 원래 빨라서 미리보기만 먼저 불러오고 장면은 미리 불러오지 않아요. 재생바에 마우스를 가까이 가져가면 첫 미리보기를 먼저 불러 둬요.",
            "While the mouse moves over or drags the seek bar, or ← → is held, the way the hand is going is followed and the preview and scene of where it is about to be are read first. Where it points now is always read first, and reading stops as soon as the hand rests or turns back. On an SSD, fast already, only the preview is read first, not the scene. Moving the mouse near the seek bar reads the first preview before it gets there."),
        Default = true,
    };

    /// <summary>: how wide the small picture above the seek bar is, in pixels at 100% (the screen's scale is put on it),
    /// and the scene is read that wide too. Its height goes with it as before (300 for 320), and it is never more than
    /// about half of the window. Up to <see cref="SeekPreviewsKept"/> are kept.</summary>
    public static readonly NumberSetting SeekPreviewWidth = new() {
        Key = "seekPreviewWidth", Lag = Lags.SeekPreview, Heavier = Heavier.Bigger,
        Weight = new LocalText("메모리: 클수록 많이 써요. 64장 × 가로 × 세로 × 4바이트(가로 320, 16:9 영상, 화면 배율 100%면 약 14MB, 150%면 약 32MB).",
            "Memory: the bigger, the more. 64 pictures × width × height × 4 bytes (320 wide, a 16:9 video, the screen at 100%: about 14 MB; at 150%: about 32 MB)."),
        Title = new LocalText("재생바 미리보기 크기", "Size of the seek bar's preview"),
        Description = new LocalText(
            "재생바에 마우스를 올렸을 때 뜨는 작은 그림의 가로 크기예요(화면 배율 100% 기준, 배율만큼 커져요). 그림도 이 크기로 불러와서, 크게 하면 불러오는 데 조금 더 걸리고 메모리를 더 써요. 창의 절반쯤보다는 커지지 않아요.",
            "How wide the small picture above the seek bar is when the mouse is over it (at a screen scale of 100%; it grows with the scale). The scene is read this wide too, so a bigger one takes a little longer to read and uses more memory. It never grows past about half of the window."),
        Min = 160, Max = 960, Default = 320, Step = 10, Unit = new LocalText("px", "px"),
    };

    /// <summary>How many of the seek bar's small pictures are kept for the file that is on (a place pointed at again shows at once).</summary>
    public const int SeekPreviewsKept = 64;

    /// <summary> ③: in a large view whose video has stood still for half a minute or more (paused, or at its end), the
    /// mouse moving over the view wakes the video's drive the same way as <see cref="WakeOnHover"/>, so that it is turning
    /// when the video plays on. Never while it plays.</summary>
    public static readonly ToggleSetting WakeOnMouse = new() {
        Key = "wakeOnMouse",
        On = Lags.None, Off = Lags.AfterPause,
        Weight = new LocalText("하드: 켜면 오래 멈춘 영상 위에서 마우스를 움직이기만 해도 절전 중인 하드가 깨어나요.", "Drives: on, a sleeping drive wakes when the mouse only moves over a video paused for long."),
        Title = new LocalText("오래 멈춘 영상 위에서 마우스를 움직이면 하드를 미리 깨우기", "Wake the drive when the mouse moves over a video paused for long"),
        Description = new LocalText(
            "영상을 30초 넘게 멈춰 두었다가 뷰어창 위에서 마우스를 움직이면, 그 영상을 아주 조금 읽어서 하드를 미리 깨워 둬요. 재생을 누를 때쯤에는 하드가 깨어나 있어요. 읽기만 하고 아무것도 쓰지 않아요. 재생하는 동안에는 하지 않아요.",
            "When a video has been paused for more than 30 seconds and the mouse moves over the viewer, a tiny bit of the video is read to wake its drive ahead, so it is turning by the time you press play. It only reads and never writes. Nothing is done while the video plays."),
        Default = true,
    };

    /// <summary>: a folder window that a large view in full screen covers on the same monitor counts as minimized, so its
    /// tiles' pictures are let go after five seconds as they are for minimized ones, and read back from C: once it can be
    /// seen again. Off: only minimized ones, as before.</summary>
    public static readonly ToggleSetting LetGoUnderFullScreen = new() {
        Key = "letGoUnderFullScreen",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("전체 화면으로 볼 때 가려진 앨범창의 메모리 비우기", "Let a hidden album window's memory go while a video is full screen"),
        Description = new LocalText(
            "영상을 전체 화면으로 보는 동안 열린 앨범창이 모두 가려져 있으면(최소화했거나 전체 화면 뒤에 있으면), 최소화했을 때처럼 5초쯤 뒤에 썸네일을 메모리에서 비워요. 전체 화면에서 나오면 썸네일을 다시 불러와서, 잠깐 빈칸이 보일 수 있어요. 다른 모니터에 앨범창이 하나라도 보이면 모두 그대로예요.",
            "While a video is full screen and every open album window is hidden (minimized or behind the full screen), about 5 seconds later they let go of the thumbnails in memory, as when minimized. When full screen ends the thumbnails are read again, so the cells may be blank for a moment. If any album window shows on another monitor, they all stay as they are."),
        Default = true,
    };

    /// <summary>Whether opening a custom thumbnail applies its saved brightness/color adjustments in the viewer.</summary>
    public static readonly ToggleSetting LookOnOpen = new() {
        Key = "lookOnOpen",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("썸네일을 누르면 썸네일에 적용한 보정 그대로 열기", "Open a thumbnail with its own adjustments"),
        Description = new LocalText(
            "썸네일을 누르면 그 썸네일의 밝기, 색, 일부만 보정한 곳을 적용한 채로 열려요. 회전은 ‘썸네일의 회전도 뷰어창에 적용하기’를 따라요. 파일은 그대로예요. 끄면 원래 모습으로 열려요.",
            "A thumbnail opens with its brightness, colors and the parts adjusted on their own. Its turn follows ‘Put a thumbnail's turn on the viewer too’. The file stays as it is. Off: it opens as the file is."),
        Default = true,
    };

    /// <summary>Action when playback reaches the end of a file (loop, pause, next file, or close viewer).
    /// Distinguishes short clips from full videos by duration rather than container (an MP4 may be a short loop
    /// picture): see <see cref="GifUnder"/>. Going round is what the viewer always did; the other three only tell the
    /// player not to go round, so none of them does more while a video plays.</summary>
    public const string EndLoop = "loop", EndStop = "stop", EndNext = "next", EndClose = "close";

    static IReadOnlyList<SettingChoice> EndChoices() => [
        new(EndLoop, new LocalText("반복", "Repeat"), Lags.None),
        new(EndStop, new LocalText("멈춤", "Stop"), Lags.None),
        new(EndNext, new LocalText("다음 파일", "Next file"), Lags.None),
        new(EndClose, new LocalText("뷰어창 닫기", "Close the viewer"), Lags.None),
    ];

    public static readonly ChoiceSetting VideoEnd = new() {
        Key = "videoEnd",
        Title = new LocalText("영상이 끝나면", "When a video ends"),
        Description = new LocalText(
            "움짤보다 긴 영상이 끝까지 재생되면 할 일이에요. 다음 파일은 앨범창의 지금 순서(정렬, 순서 섞기, 특정폴더만 모아 보기)대로 K, L로 넘기는 것과 같이 넘어가고, 사진은 건너뛰어요. 마지막 파일이면 멈춰요.",
            "What happens when a video longer than a GIF plays to its end. Next file goes on in the album's order as it is now (sorted, shuffled, certain folders viewed together), as K and L do, skipping photos. At the last file it stops."),
        Default = EndNext,
        Choices = EndChoices(),
    };

    public static readonly ChoiceSetting GifEnd = new() {
        Key = "gifEnd",
        Title = new LocalText("움짤이 끝나면", "When a GIF ends"),
        Description = new LocalText(
            "짧은 영상, GIF, 움직이는 WebP가 끝까지 재생되면 할 일이에요. 처음 값은 지금처럼 반복이에요.",
            "What happens when a short video, a GIF or a moving WebP plays to its end. At first it repeats, as it always did."),
        Default = EndLoop,
        Choices = EndChoices(),
    };

    public static readonly DecimalSetting GifUnder = new() {
        Key = "gifUnder",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("이 길이보다 짧은 영상은 움짤로 봐요", "Videos shorter than this count as GIFs"),
        Description = new LocalText(
            "파일 형식이 아니라 길이로 나눠요. MP4라도 이보다 짧으면 ‘움짤이 끝나면’을 따르고, 길면 ‘영상이 끝나면’을 따라요. GIF와 움직이는 WebP는 길이와 상관없이 움짤이에요. 0이면 영상은 모두 ‘영상이 끝나면’을 따라요.",
            "It goes by length, not by the kind of file: even an MP4 shorter than this follows ‘When a GIF ends’, and a longer one ‘When a video ends’. GIFs and moving WebPs count as GIFs whatever their length. At 0 every video follows ‘When a video ends’."),
        Min = 0, Max = 60, Default = 3, Step = 0.5,
        Unit = new LocalText("분", "min"),
    };

    /// <summary>: whether a thumbnail's turn goes on its original too, wherever its adjustments do (<see
    /// cref="LookOnOpen"/>, <see cref="LookOnNext"/>, a thumbnail chosen in the viewer's column). Off at first: the
    /// original's own angle, as the user wants, and a turned video is more work for the graphics card
    /// (Drawing.cs).</summary>
    public static readonly ToggleSetting LookTurn = new() {
        Key = "lookTurn",
        On = Lags.AdjustedThumbnail, Off = Lags.None,
        Title = new LocalText("썸네일의 회전도 뷰어창에 적용하기", "Put a thumbnail's turn on the viewer too"),
        Description = new LocalText(
            "썸네일을 돌려서 만들었으면 뷰어창도 그 각도로 열려요. 끄면 밝기·색·일부만 보정한 곳은 그대로 적용하고, 회전만 빼서 원래 각도로 열려요. 뷰어창에서 A, S로 직접 돌리는 것은 그대로 돼요.",
            "If a thumbnail was made turned, the viewer opens at that angle too. Off, its brightness, colors and the parts adjusted on their own still go on, and only the turn is left out, so it opens at its own angle. Turning it yourself with A and S in the viewer works as ever."),
        Default = false,
    };

    /// <summary>Whether a thumbnail's crop/zoom is also applied to the original in the viewer whenever its adjustments are
    /// (<see cref="LookOnOpen"/>, <see cref="LookOnNext"/>, a thumbnail chosen in the viewer's column). Off at first: the whole picture shows.</summary>
    public static readonly ToggleSetting LookZoom = new() {
        Key = "lookZoom",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("썸네일의 확대도 뷰어창에 적용하기", "Put a thumbnail's zoom on the viewer too"),
        Description = new LocalText(
            "썸네일을 확대하거나 잘라서 만들었으면 뷰어창도 그 확대와 위치 그대로 열려요. 끄면 자른 곳은 적용하지 않고 화면 전체를 보여 줘요. 뷰어창에서 휠로 확대·축소하거나 원래 크기로 되돌리는 것은 그대로 돼요.",
            "If a thumbnail was made zoomed or cropped, the viewer opens at that zoom and position too. Off, the cut is left out and the whole picture shows. Zooming with the wheel or resetting to 100% in the viewer works as ever."),
        Default = false,
    };

    /// <summary>Whether navigating to another file in the viewer applies its first thumbnail's adjustments.</summary>
    public static readonly ToggleSetting LookOnNext = new() {
        Key = "lookOnNext",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("다른 파일로 넘길 때도 첫 번째 썸네일의 보정 적용하기", "Go to another file with its first thumbnail's adjustments"),
        Description = new LocalText(
            "다음 파일이나 이전 파일로 넘기면 그 파일의 첫 번째 썸네일에 적용한 보정 그대로 열려요. 회전과 확대는 바로 위 설정을 따라요. 썸네일이 없으면 원래 모습이에요. 끄면 늘 원래 모습으로 열려요.",
            "The file after or before opens with its first thumbnail's adjustments; its turn and zoom follow the settings just above. Without a thumbnail it opens as it is. Off: files always open as they are."),
        Default = true,
    };

    /// <summary>A file without a thumbnail has a card in the column at the right of the large view: the picture its tile
    /// shows in the grid, cut the same way.</summary>
    public static readonly ToggleSetting PlainCard = new() {
        Key = "plainCard",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("뷰어창 오른쪽에 자동으로 설정된 썸네일도 보기", "Show automatic thumbnails at the right of the viewer too"),
        Description = new LocalText(
            "사용자님이 설정한 썸네일이 없는 파일도 뷰어창 오른쪽 칸에 자동으로 설정된 썸네일이 나와요. 끄면 사용자님이 설정한 썸네일이 있는 파일에만 오른쪽 칸이 나와요.",
            "Files without one of your thumbnails also show their automatic thumbnail at the right of the viewer. Off: only files with your thumbnails have the column at the right."),
        Default = true,
    };

    /// <summary>"Save as a new JPG": the video's own scene, or what is on screen (size, turn, zoom, adjustments).</summary>
    public static readonly ToggleSetting SaveAsShown = new() {
        Key = "saveAsShown",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("장면 새로 저장: 화면에 보이는 그대로", "Save scene as new photo: just as it shows"),
        Description = new LocalText(
            "끄면 영상의 원래 장면을 원래 크기로 저장해요. 켜면 화면에 보이는 크기, 회전, 확대, 보정 그대로 저장해요.",
            "Off: the video's own scene at its own size. On: the size, turn, zoom and adjustments that are on screen."),
        Default = true,
    };

    public const string SaveJpg = "jpg", SavePng = "png";

    /// <summary>The old app's captureFormat (Options.cs 128, Guide.cs 1395): JPG (smaller, default as before) or PNG (lossless, bigger).</summary>
    public static readonly ChoiceSetting SaveFormat = new() {
        Key = "saveFormat",
        Title = new LocalText("장면을 저장할 파일 형식", "File format for saved scenes"),
        Description = new LocalText(
            "뷰어창에서 , 키나 [jpg 새로 저장]으로 장면을 사진으로 저장할 때의 파일 형식이에요. JPG는 파일이 작고, PNG는 화질 손실이 없지만 파일이 커요.",
            "The file format when saving a scene in the viewer with , or [Save as new JPG]. JPG makes a small file; PNG keeps the picture quality as it is with a bigger file."),
        Default = SaveJpg,
        Choices = [
            new(SaveJpg, new LocalText("JPG", "JPG"), Lags.None),
            new(SavePng, new LocalText("PNG", "PNG"), Lags.None),
        ],
    };

    public const string OpenDouble = "double", OpenSingle = "single";

    /// <summary>The old app's OpenByDoubleClick (Options.cs 165, Guide.cs 1661): double-click to open (like File Explorer, default) or one click.</summary>
    public static readonly ChoiceSetting OpenBy = new() {
        Key = "openBy",
        Title = new LocalText("썸네일을 어떻게 클릭하면 뷰어창으로 열까요?", "How should clicking a thumbnail open the viewer?"),
        Description = new LocalText(
            "더블클릭은 파일 탐색기처럼 한 번 누르면 선택, 두 번 누르면 열려요. 한 번 클릭은 누르면 바로 열리고, 여러 개 고를 때는 Ctrl·Shift를 누른 채 클릭하거나 [선택하기]를 써요. 어느 쪽이든 Enter로 열 수 있어요.",
            "Double-click selects on one click and opens on two, like File Explorer. One click opens right away; hold Ctrl or Shift, or use [Select], to select thumbnails. Enter opens either way."),
        Default = OpenDouble,
        Choices = [
            new(OpenDouble, new LocalText("더블클릭", "Double-click"), Lags.None),
            new(OpenSingle, new LocalText("한 번 클릭", "One click"), Lags.None),
        ],
    };

    public const string ViewOriginal = "original", ViewCover = "cover";

    /// <summary>The old app's OpenPhotoOriginal (Options.cs 163, Guide.cs 1666): when opening a photo tile with a thumbnail, open the original (default) or the thumbnail.</summary>
    public static readonly ChoiceSetting OpenPhotoView = new() {
        Key = "openPhotoView",
        Title = new LocalText("사진 썸네일을 열면 무엇을 크게 볼까요?", "What should open large from a photo thumbnail?"),
        Description = new LocalText(
            "사용자님이 설정한 썸네일이 있는 사진은 원본을 먼저 열지, 만든 썸네일을 먼저 크게 열지 골라요. 썸네일이 없는 사진은 늘 원본이 열려요. 뷰어창에서 [원본 보기]·[썸네일 보기]로 언제든 바꿀 수 있어요.",
            "For a photo with your thumbnail, choose whether the original or the thumbnail opens first. A photo without a thumbnail always opens the original. You can switch any time in the viewer with [Show the original] and [Show the thumbnail]."),
        Default = ViewOriginal,
        Choices = [
            new(ViewOriginal, new LocalText("원본 크게 보기", "Show the original"), Lags.None),
            new(ViewCover, new LocalText("썸네일 크게 보기", "Show the thumbnail"), Lags.None),
        ],
    };

    /// <summary>The old app's OpenMotionOriginal (Options.cs 163, Guide.cs 1669): when opening a video, GIF or WebP tile with a thumbnail, open the original (default) or the thumbnail.</summary>
    public static readonly ChoiceSetting OpenMotionView = new() {
        Key = "openMotionView",
        Title = new LocalText("영상·GIF·WebP 썸네일을 열면 무엇을 크게 볼까요?", "What should open large from a video, GIF or WebP thumbnail?"),
        Description = new LocalText(
            "원본 크게 보기를 고르면 영상이 바로 재생돼요. 썸네일 크게 보기를 고르면 만든 썸네일 그림이 먼저 크게 열리고, [원본 보기]를 누르면 영상이 재생돼요.",
            "Show the original plays the video right away. Show the thumbnail opens the thumbnail picture first, and [Show the original] plays the video."),
        Default = ViewOriginal,
        Choices = [
            new(ViewOriginal, new LocalText("원본 크게 보기", "Show the original"), Lags.None),
            new(ViewCover, new LocalText("썸네일 크게 보기", "Show the thumbnail"), Lags.None),
        ],
    };

    public const string CutCopy = "copy", CutExact = "exact", CutQuick = "quick";

    /// <summary>How the setting's value makes a part (the quick and exact way by default).</summary>
    public static CutHow CutHowOf(string value) => value switch { CutCopy => CutHow.Copy, CutExact => CutHow.Exact, _ => CutHow.Quick };

    /// <summary>Video trim mode. The first (the default) makes again only the few pictures from the chosen start to the next key picture
    /// and from the last key picture to the chosen end, with the original's own kind of video, and copies everything between: it ends
    /// where it was chosen and the file stays of the original's kind (<see cref="Lags.MakingWhilePlaying"/>, as it makes pictures). The
    /// second copies the part's bytes as they are (nothing is made: <see cref="Lags.Copying"/>); the third makes the whole part again
    /// while the video may play on (<see cref="Lags.MakingWhilePlaying"/>, as Make a GIF's making).</summary>
    public static readonly ChoiceSetting CutWay = new() {
        Key = "cutWay",
        Title = new LocalText("구간을 자를 때", "When a part is cut"),
        Description = new LocalText(
            "뷰어창에서 구간을 새 동영상 파일로 만들거나 버릴 때의 방법이에요. '빠르고 정확하게'는 고른 자리에서 딱 맞게 자르면서도, 자른 자리 근처 몇 초만 다시 만들고 나머지는 그대로 옮겨서 빨리 끝나요. 화질과 파일 형식도 원본 그대로예요. 이 컴퓨터나 이 영상으로는 그렇게 할 수 없으면 '정확히'로 만들고 알림에 한 줄 적어요. '화질 그대로 바로'는 다시 만들지 않고 그대로 옮겨서 몇 초면 끝나요. 대신 시작이 조금 앞으로 당겨질 수 있어요(재생바에 옅게 보여요). '정확히'는 고른 곳에서 딱 맞게 자르지만 영상 전체를 다시 만들어서 오래 걸리고, 화질이 조금 바뀌고, mp4로 저장해요.",
            "How the viewer makes a part into a new video file or throws it away. 'Quick and exact' cuts right where you chose, yet makes again only a few seconds near each cut and copies the rest, so it is done quickly; the quality and the kind of file stay the original's. When this computer or this video can't be cut that way, it is made 'Exactly' and the notice says so in one line. 'Quality as is, right away' copies it without making it again and is done in seconds, but the start may come a little earlier (it shows pale on the playback bar). 'Exactly' cuts right where you chose, but makes the whole video again: it takes long, the picture changes a little, and it is saved as MP4."),
        Default = CutQuick,
        Choices = [
            new(CutQuick, new LocalText("빠르고 정확하게", "Quick and exact"), Lags.MakingWhilePlaying),
            new(CutCopy, new LocalText("화질 그대로 바로", "Quality as is, right away"), Lags.Copying),
            new(CutExact, new LocalText("정확히 (다시 만듦, 오래 걸림)", "Exactly (made again, takes long)"), Lags.MakingWhilePlaying),
        ],
    };

    /// <summary>A new video's sound made even in loudness (FFmpeg's loudnorm, EBU R128), off by default: the pictures are copied or made as
    /// the cut way says, only the sound is made again.</summary>
    public static readonly ToggleSetting NewSoundEven = new() {
        Key = "newSoundEven",
        On = Lags.MakingWhilePlaying, Off = Lags.None,
        Title = new LocalText("새 동영상 소리 고르게", "Even out the sound of new videos"),
        Description = new LocalText(
            "구간을 새 파일로 만들거나 버리거나, 담은 구간을 이어 붙이거나 따로 저장하거나, 움짤을 MP4로 만들 때 소리 크기를 고르게 맞춰요. 너무 작은 곳은 키우고 너무 큰 곳은 줄여요. 화면은 그대로 두고 소리만 다시 만들어요.",
            "When a part is made into a new file or thrown away, picked parts are joined or saved one by one, or a GIF is made as MP4, the loudness is evened out: quiet places get louder and loud places quieter. The picture stays as it is; only the sound is made again."),
        Default = false,
    };
    public static readonly NumberSetting NewSoundEvenTarget = new() {
        Key = "newSoundEvenTarget", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("소리 고르게: 맞출 크기", "Even sound: target loudness"),
        Description = new LocalText(
            "소리를 고르게 맞출 때 목표로 하는 크기예요(LUFS). 0에 가까울수록 커요. 유튜브는 −14, 방송은 −23 근처예요.",
            "The loudness the sound is evened out to (LUFS). Closer to 0 is louder: YouTube plays near −14, broadcast near −23."),
        Min = -30, Max = -9, Default = -16, Step = 1,
        Unit = new LocalText("LUFS", " LUFS"),
    };
    /// <summary>A new video's sound with its steady noise lowered (FFmpeg's afftdn), off by default.</summary>
    public static readonly ToggleSetting NewSoundQuiet = new() {
        Key = "newSoundQuiet",
        On = Lags.MakingWhilePlaying, Off = Lags.None,
        Title = new LocalText("새 동영상 잡음 줄이기", "Reduce noise in new videos"),
        Description = new LocalText(
            "새 동영상을 만들 때 바람 소리, 에어컨 소리처럼 계속 깔리는 잡음을 줄여요. 세게 할수록 목소리가 조금 먹먹하게 들릴 수 있어요. 화면은 그대로 두고 소리만 다시 만들어요.",
            "When a new video is made, steady noise such as wind or an air conditioner is lowered. The stronger it is, the more voices may sound a little muffled. The picture stays as it is; only the sound is made again."),
        Default = false,
    };
    public static readonly NumberSetting NewSoundQuietStrength = new() {
        Key = "newSoundQuietStrength", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("잡음 줄이기: 세기", "Noise reduction: strength"),
        Description = new LocalText(
            "잡음을 얼마나 줄일지예요(dB). 클수록 잡음이 더 줄지만 목소리가 먹먹해질 수 있어요.",
            "How much the noise is lowered (dB). Higher lowers more noise, but voices may sound muffled."),
        Min = 1, Max = 40, Default = 12, Step = 1,
        Unit = new LocalText("dB", " dB"),
    };
    /// <summary>The subtitles shown in the viewer burned into a new video's pictures, off by default (the parts are then made again whole).</summary>
    public static readonly ToggleSetting NewSubtitlesBurn = new() {
        Key = "newSubtitlesBurn",
        On = Lags.MakingWhilePlaying, Off = Lags.None,
        Title = new LocalText("자막 넣어 만들기", "Burn subtitles into new videos"),
        Description = new LocalText(
            "뷰어창에서 자막을 켜고 본 동영상으로 새 파일을 만들 때, 그 자막을 화면에 새겨 넣어요. 글꼴·크기·위치·자막 시간 조정은 뷰어창 자막 설정 그대로예요. 화면을 모두 다시 만들어야 해서 더 오래 걸리고 MP4로 저장해요.",
            "When a new file is made from a video watched in the viewer with subtitles on, those subtitles are burned into the picture, with the viewer's subtitle font, size, place and delay. Every picture must be made again, so it takes longer and is saved as MP4."),
        Default = false,
    };

    // The quick and exact cut's numbers (the formula chapter's card shows how they are used).
    public static readonly NumberSetting MathQuickCutQuality = new() {
        Key = "mathQuickCutQuality", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("다시 만드는 조각의 화질 (q)", "Quality of the remade stretches (q)"),
        Description = new LocalText("'빠르고 정확하게' 자를 때 자른 자리 근처에서 다시 만드는 몇 초의 화질이에요. 높을수록 원본과 가깝고 파일이 조금 커져요.", "The quality of the few seconds made again near each cut in 'Quick and exact'. Higher is closer to the original, with a slightly bigger file."),
        Min = 50, Max = 100, Default = 90, Step = 1,
    };
    public static readonly NumberSetting MathQuickCutReach = new() {
        Key = "mathQuickCutReach", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("기준 장면 찾는 범위 (R)", "Key picture search range (R)"),
        Description = new LocalText("자른 자리에서 이만큼 안쪽까지 통째로 저장된 장면(키프레임)을 찾아요. 이 안에 없으면 '정확히'로 만들어요.", "How far inside each cut a picture stored whole (key frame) is looked for. With none inside it, the part is made 'Exactly'."),
        Min = 2, Max = 120, Default = 30, Step = 1,
        Unit = new LocalText("초", " s"),
    };

    public const string OriginalToBin = "bin", OriginalKept = "keep";

    /// <summary>: what [Throw this part away] does to the original. The first value puts the new file in the original's
    /// place under its name and sends the original to the Windows Recycle Bin, without asking (Ctrl+Z puts it back); the
    /// other leaves the original as it is.</summary>
    public static readonly ChoiceSetting DiscardOriginal = new() {
        Key = "discardOriginal",
        Title = new LocalText("필요 없는 구간을 버린 뒤 원본은?", "After a part is thrown away, the original?"),
        Description = new LocalText(
            "뷰어창에서 [이 구간 버리기]를 누르면 그 구간을 뺀 새 동영상을 만들어요. 처음 값은 새 동영상을 원본 자리에 같은 이름으로 두고 원본은 Windows 휴지통으로 보내요. 묻지 않고 하고, Ctrl+Z나 알림의 [되돌리기]로 되돌릴 수 있어요. 휴지통이 없는 드라이브(USB 메모리, 네트워크 드라이브)에서는 원본을 건드리지 않고 새 파일을 '새로 만든 파일을 둘 곳'에 둬요.",
            "[Throw this part away] in the viewer makes a new video without that part. The first value puts the new video in the original's place under the same name and sends the original to the Windows Recycle Bin. Nothing is asked; Ctrl+Z or [Undo] on the notice puts it back. On a drive with no Recycle Bin (a USB stick, a network drive) the original is not touched and the new file goes where new files go."),
        Default = OriginalToBin,
        Choices = [
            new(OriginalToBin, new LocalText("휴지통으로 보내고 그 자리에 저장", "To the Recycle Bin, the new file in its place"), Lag.Saying(new LocalText("되돌릴 수 있어요 (Ctrl+Z)", "Can be undone (Ctrl+Z)"))),
            new(OriginalKept, new LocalText("그대로 두기 (새 파일로 저장)", "Leave it (saved as a new file)"), Lag.Saying(new LocalText("원본은 그대로예요", "The original stays as it is"))),
        ],
    };

    /// <summary>Original file handling after [Keep only this part
    /// as a new file] or [Keep only this box as a new file] the notice has [Send the original to the Recycle Bin]; this
    /// does it every time without the button.</summary>
    public static readonly ChoiceSetting NewFileOriginal = new() {
        Key = "newFileOriginal",
        Title = new LocalText("새 파일로 남긴 뒤 원본은?", "After a new file is kept, the original?"),
        Description = new LocalText(
            "[이 구간만 새 파일로]나 [이 네모만 새 파일로]로 새 파일을 만든 뒤 원본을 어떻게 할지예요. 처음 값은 원본을 그대로 두고, 다 만든 알림에 [원본을 휴지통으로] 버튼을 보여 줘요. 그 버튼을 누르거나 '휴지통으로 보내고 새 파일로 바꾸기'를 고르면 원본은 Windows 휴지통으로 가고, 새 파일이 원본 자리와 이름을 이어받아요. 썸네일과 태그도 새 파일로 옮겨요. Ctrl+Z나 [되돌리기]로 되돌릴 수 있어요.",
            "What happens to the original after [Keep only this part as a new file] or [Keep only this box as a new file]. The first value leaves it as it is and shows [Send the original to the Recycle Bin] on the notice. That button, or 'To the Recycle Bin, the new file takes its place', sends the original to the Windows Recycle Bin, and the new file takes the original's place and name, with its thumbnails and tags. Ctrl+Z or [Undo] puts it back."),
        Default = OriginalKept,
        Choices = [
            new(OriginalKept, new LocalText("그대로 두기", "Leave it"), Lag.Saying(new LocalText("원본은 그대로예요", "The original stays as it is"))),
            new(OriginalToBin, new LocalText("휴지통으로 보내고 새 파일로 바꾸기", "To the Recycle Bin, the new file takes its place"), Lag.Saying(new LocalText("되돌릴 수 있어요 (Ctrl+Z)", "Can be undone (Ctrl+Z)"))),
        ],
    };

    public const string NewFileSubfolder = "subfolder", NewFileBeside = "beside", NewFileTogether = "together";

    /// <summary>Destination for newly created files (default: subfolder inside the original folder).</summary>
    public static readonly ChoiceSetting NewFilePlace = new() {
        Key = "newFilePlace",
        Title = new LocalText("새로 만든 파일을 둘 곳", "Where new files go"),
        Description = new LocalText(
            "jpg 새로 저장처럼 새로 만든 파일을 두는 자리예요. 거기에 쓸 수 없으면 한곳에 모으는 폴더에 저장하고 알려 줘요.",
            "Where a newly made file (Save as new JPG and the like) is put. If that place can't be written to, it goes to the one folder for everything and you are told."),
        Default = NewFileSubfolder,
        Choices = [
            new(NewFileSubfolder, new LocalText("그 폴더의 하위 폴더", "A folder inside that folder"), Lags.None),
            new(NewFileBeside, new LocalText("그 파일 옆", "Beside the file"), Lags.None),
            new(NewFileTogether, new LocalText("한곳에 다 모으기", "All in one folder"), Lags.None),
        ],
    };

    /// <summary>Shared output folder when "all in one folder" is selected, and fallback folder when the
    /// folder used instead when the place asked for can't be written to. Empty: "Album Player edits" in the person's Pictures.</summary>
    public static readonly TextSetting NewFilesFolder = new() {
        Key = "newFilesFolder",
        Lag = Lags.None,
        Title = new LocalText("새 파일을 모으는 폴더", "The folder new files gather in"),
    };

    public const string MadeColumnWhenAny = "whenAny", MadeColumnAlways = "always", MadeColumnNever = "never";

    /// <summary>Visibility of the left column in the viewer showing newly created files derived from the current file. The
    /// column at the left of the large view with the new files made from the file that is on.</summary>
    public static readonly ChoiceSetting MadeColumn = new() {
        Key = "madeColumn",
        Weight = new LocalText("하드: 만든 파일의 자동으로 설정된 썸네일이 C:에 없으면 깨어 있는 하드에서 읽어요. 절전 중인 하드는 깨우지 않아요.", "Drives: where a made file's automatic thumbnail is not on C:, it is read from its drive while that is awake. A resting drive is not woken."),
        Title = new LocalText("뷰어창 왼쪽의 '이 파일로 새로 만든 파일' 칸", "The 'New files made from this file' column at the left of the viewer"),
        Description = new LocalText(
            "보고 있는 파일로 만든 jpg와 움짤을 뷰어창 왼쪽에 작게 보여 주는 칸이에요. 누르면 그 자리에서 보이고, 끌면 카카오톡이나 폴더로 복사돼요.",
            "A column at the left of the viewer with the JPGs and GIFs made from the file you are looking at. Click one to see it there; drag it out to copy it to a chat or a folder."),
        Default = MadeColumnWhenAny,
        Choices = [
            new(MadeColumnWhenAny, new LocalText("만든 파일이 있을 때만", "Only when there are some"), Lags.None),
            new(MadeColumnAlways, new LocalText("늘 보이기", "Always"), Lags.None),
            new(MadeColumnNever, new LocalText("안 보이기", "Never"), Lags.None),
        ],
    };

    public const string DragCoverAndMoving = "coverAndMoving", DragCover = "cover", DragOriginal = "original", DragAll = "all";

    public static readonly ToggleSetting CoverExport = new() {
        Key = "coverExport", Default = false, On = Lags.CoverExport, Off = Lags.None,
        Title = new LocalText("썸네일을 만들 때 원본 화질 그림도 새 파일로 저장", "Also save a full-resolution picture when making a thumbnail"),
        Description = new LocalText("새로 만든 파일을 둘 곳에 같은 모양의 그림을 저장해요.", "Save the same crop in the new files folder."),
        Weight = new LocalText("저장하는 동안 원본을 다시 읽을 수 있어요.", "Saving may read the original again."),
    };

    public static readonly ToggleSetting CoverReplace = new() {
        Key = "coverReplace", Default = false, On = Lags.None, Off = Lags.None,
        Title = new LocalText("썸네일을 고치면 함께 저장한 그림 덮어쓰기", "Replace the exported picture when editing a thumbnail"),
        Description = new LocalText("원본은 그대로 두고, 함께 저장한 그림만 바꿔요.", "Only replace the exported copy, leaving the original unchanged."),
    };

    public const string DragBoth = "both", DragClip = "clip";
    public static readonly ChoiceSetting DragOut = new() {
        Key = "dragOut",
        Title = new LocalText("복사·공유·끌어다 놓기에 보낼 파일", "Files to copy, share or drag"),
        Description = new LocalText("오른쪽 클릭으로 이번에 보낼 파일만 바꿀 수 있어요.", "Right-click to choose what to send just this time."),
        Default = DragCover,
        Choices = [
            new(DragBoth, new LocalText("썸네일과 원본", "Thumbnail and original"), Lags.None),
            new(DragCover, new LocalText("썸네일만", "Thumbnail only"), Lags.None),
            new(DragOriginal, new LocalText("원본만", "Original only"), Lags.None),
            new(DragClip, new LocalText("움직이는 썸네일", "Moving thumbnail"), Lags.None),
            new(DragCoverAndMoving, new LocalText("썸네일과 움짤", "Thumbnail and GIFs"), Lags.None),
            new(DragAll, new LocalText("썸네일과 움짤, 원본", "Thumbnail, GIFs and original"), Lags.None),
        ],
    };

    public static readonly NumberSetting ShareLimit = new() {
        Key = "shareLimit", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("이 용량을 넘는 영상을 보내기 전에 묻기", "Ask before sending videos larger than this"),
        Min = 0, Max = 1000000, Default = 20, Unit = new LocalText("MB", "MB"),
    };

    public static readonly NumberSetting ShareSeconds = new() {
        Key = "shareSeconds", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("썸네일 장면 앞뒤로 보낼 시간", "Time to send on each side of the thumbnail"),
        Min = 1, Max = 86400, Default = 10, Unit = new LocalText("초", "s"),
    };

    /// <summary>The small marks on a thumbnail's tile for the new files made from its original ([jpg] [webp]); a mark can be
    /// dragged out by itself.</summary>
    public static readonly ToggleSetting MadeMarks = new() {
        Key = "madeMarks",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("썸네일에 새로 만든 파일 표시", "Marks for new files on a thumbnail"),
        Description = new LocalText(
            "그 파일로 만든 jpg나 움짤이 있으면 썸네일 왼쪽 아래에 작은 표시가 나와요. 표시를 끌어다 놓으면 그 파일만 보내요.",
            "When JPGs or GIFs were made from the file, small marks show at the bottom left of its thumbnail. Drag a mark and only that file goes."),
        Default = true,
    };

    /// <summary>Whether the cover files the old app (LoveMyShelf) saved show as tiles of their own. Only those that are tied to
    /// their original, which is so for who brought things over from it (and only they see this setting).</summary>
    public static readonly ToggleSetting OldCoverTiles = new() {
        Key = "oldCoverTiles",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("LoveMyShelf의 표지 파일", "LoveMyShelf's cover files"),
        Description = new LocalText(
            "LoveMyShelf가 원본 옆이나 표지 폴더에 저장한 jpg·움짤 표지를 앨범에서 칸으로 따로 보일지 정해요. 원본에 붙어 있는 것만이고, 뷰어창 왼쪽 칸을 켜 두었으면 거기서는 늘 볼 수 있어요.",
            "Whether the JPG and GIF covers LoveMyShelf saved beside originals or in its cover folder show as tiles of their own. Only those tied to their original; with the column at the left of the viewer on, it always has them."),
        Default = false,
    };

    public const string MadeShownNotUncovered = "notUncovered", MadeShownEverywhere = "everywhere", MadeShownFolders = "folders", MadeShownCustom = "custom";
    public const string MadeAll = "all", MadeMoving = "moving", MadePictures = "pictures", MadeNone = "none";

    /// <summary>Whether the new files made from an original show as tiles of their own in the album. The files themselves
    /// are never touched, and one whose original is gone always shows.</summary>
    public static readonly ChoiceSetting MadeShown = new() {
        Key = "madeShown",
        Title = new LocalText("앨범에 새로 만든 파일을 보여 줄까요?", "Show new files in the album?"),
        Description = new LocalText(
            "앨범 플레이어가 어느 원본에서 만들었는지 알고 있는 jpg와 움짤을 앨범에서 칸으로 따로 보일지 정해요. 파일은 그대로 있고, 뷰어창 왼쪽 칸을 켜 두었으면 거기서는 늘 볼 수 있어요. ‘썸네일 X 모음에서만 빼기’는 비슷한 사진 모음에서도 빼요.",
            "Whether the JPGs and GIFs Album Player knows the original of show as tiles of their own in the album. The files stay as they are, and with the column at the left of the viewer on, it always has them. ‘Leave them out of the no-thumbnail collection only’ leaves them out of finding similar photos too."),
        Default = MadeShownNotUncovered,
        Choices = [
            new(MadeShownNotUncovered, new LocalText("썸네일 X 모음에서만 빼기", "Leave them out of the no-thumbnail collection only"), Lags.None),
            new(MadeShownEverywhere, new LocalText("모두 보이기", "Show them everywhere"), Lags.None),
            new(MadeShownFolders, new LocalText("모아 보는 곳에서는 빼기", "Leave them out where folders are gathered"), Lags.None),
            new(MadeShownCustom, new LocalText("내가 하나씩 고르기", "I choose place by place"), Lags.None),
        ],
    };

    // (7: these six are read only when 'I choose place by place' is chosen.)
    static readonly LocalText MadeInWords = new("새로 만든 파일을 이곳에서 어떻게 보일지 정해요. ‘앨범에 새로 만든 파일을 보여 줄까요?’에서 ‘내가 하나씩 고르기’를 골랐을 때만 써요.",
        "How new files show in this place. Used only when ‘I choose place by place’ is chosen in ‘Show new files in the album?’.");

    static readonly IReadOnlyList<SettingChoice> MadeChoices = [
        new(MadeAll, new LocalText("모두", "All"), Lags.None),
        new(MadeMoving, new LocalText("움짤만", "GIFs only"), Lags.None),
        new(MadePictures, new LocalText("사진만", "Pictures only"), Lags.None),
        new(MadeNone, new LocalText("안 보이기", "None"), Lags.None),
    ];

    public static readonly ChoiceSetting MadeInEverything = new() {
        Key = "madeInEverything",
        Title = new LocalText("전체 모음", "Everything"),
        Description = MadeInWords,
        Default = MadeAll,
        Choices = MadeChoices,
    };
    public static readonly ChoiceSetting MadeInCovered = new() {
        Key = "madeInCovered",
        Title = new LocalText("썸네일 O 모음", "The collection of thumbnails"),
        Description = MadeInWords,
        Default = MadeAll,
        Choices = MadeChoices,
    };
    public static readonly ChoiceSetting MadeInUncovered = new() {
        Key = "madeInUncovered",
        Title = new LocalText("썸네일 X 모음", "The no-thumbnail collection"),
        Description = MadeInWords,
        Default = MadeNone,
        Choices = MadeChoices,
    };
    public static readonly ChoiceSetting MadeInScope = new() {
        Key = "madeInScope",
        Title = new LocalText("하위 폴더까지 볼 때", "A folder shown with its subfolders"),
        Description = MadeInWords,
        Default = MadeAll,
        Choices = MadeChoices,
    };
    public static readonly ChoiceSetting MadeInFolder = new() {
        Key = "madeInFolder",
        Title = new LocalText("폴더를 직접 열 때", "A folder opened by itself"),
        Description = MadeInWords,
        Default = MadeAll,
        Choices = MadeChoices,
    };
    public static readonly ChoiceSetting MadeInSimilar = new() {
        Key = "madeInSimilar",
        Title = new LocalText("비슷한 사진 모음", "Finding similar photos"),
        Description = MadeInWords,
        Default = MadeNone,
        Choices = MadeChoices,
    };

    public const string MovingGif = "gif", MovingWebp = "webp", MovingMp4 = "mp4";

    /// <summary>What a moving picture begins as: in its window, and with the; key. The person's own first values: webp,
    /// high quality, 30 pictures a second, 1280, a second before and after, four seconds of the strip, the file only when
    /// [Make] is clicked.</summary>
    public static readonly ChoiceSetting MovingFormat = new() {
        Key = "movingFormat",
        Title = new LocalText("움짤의 형식", "The GIF's format"),
        Description = new LocalText(
            "움짤 만들기가 이 형식으로 시작하고, 뷰어창에서 ' 로 구간을 정하고 ; 를 누르면 이 형식으로 바로 저장해요. webp가 gif보다 화질이 좋고 작아요. mp4에는 소리도 들어가요.",
            "Make a GIF starts as this format, and in the viewer a part marked with ' is saved as it with ;. A webp looks better and is smaller than a gif. An mp4 has its sound too."),
        Default = MovingWebp,
        Choices = [
            new(MovingGif, new LocalText("gif", "gif"), Lags.Making),
            new(MovingWebp, new LocalText("webp", "webp"), Lags.Making),
            new(MovingMp4, new LocalText("mp4", "mp4"), Lags.Making),
        ],
    };

    public static readonly NumberSetting MovingSide = new() {
        Key = "movingSide",
        Lag = Lags.Making, Heavier = Heavier.Bigger,
        Title = new LocalText("움짤의 크기(긴 변)", "The GIF's size (its long side)"),
        Description = new LocalText("가장 크게는 ‘큰 크기 허용’을 켜면 3840px, 끄면 1280px예요. 더 크게 적으면 그만큼으로 줄여요.",
            "At most 3840 px with ‘Allow large sizes’ on, 1280 px with it off. A bigger number is cut down to that."),
        Min = 240, Max = 3840, Default = 1280, Step = 10,
        Unit = new LocalText("px", "px"),
    };

    public static readonly NumberSetting MovingRate = new() {
        Key = "movingRate",
        Lag = Lags.Making, Heavier = Heavier.Bigger,
        Title = new LocalText("움짤의 1초 장 수", "The GIF's pictures a second"),
        Description = new LocalText("가장 많게는 ‘높은 프레임 허용’을 켜면 60장, 끄면 30장이에요. 더 많이 적으면 그만큼으로 줄여요.",
            "At most 60 with ‘Allow high frame rates’ on, 30 with it off. A bigger number is cut down to that."),
        Min = 1, Max = 60, Default = 30, Step = 1,
        Unit = new LocalText("장", "fps"),
    };

    public static readonly NumberSetting MovingQuality = new() {
        Key = "movingQuality",
        Lag = Lags.Making, Heavier = Heavier.Bigger,
        Title = new LocalText("움짤의 화질", "The GIF's quality"),
        Min = 1, Max = 100, Default = 90, Step = 5,
    };

    public static readonly ToggleSetting MovingHighRate = new() {
        Key = "movingHighRate",
        On = Lags.MakingWhilePlaying, Off = Lags.None,
        Title = new LocalText("높은 프레임 허용 (1초에 60장까지)", "Allow high frame rates (up to 60 a second)"),
        Default = false,
    };

    public static readonly ToggleSetting MovingLargeSide = new() {
        Key = "movingLargeSide",
        On = Lags.MakingWhilePlaying, Off = Lags.None,
        Title = new LocalText("큰 크기 허용 (3840px, 4K까지)", "Allow large sizes (up to 3840 px, 4K)"),
        Default = false,
    };

    /// <summary>How far each handle is from the scene the window was opened at.</summary>
    public static readonly DecimalSetting MovingAround = new() {
        Key = "movingAround",
        Lag = Lags.GifOpen, Heavier = Heavier.Bigger,
        Title = new LocalText("처음에 앞뒤로 몇 초", "Seconds before and after at first"),
        Min = 0.1, Max = 30, Default = 1, Step = 0.1,
    };

    public static readonly NumberSetting MovingStripSeconds = new() {
        Key = "movingStripSeconds",
        Lag = Lags.GifOpen, Heavier = Heavier.Bigger,
        Title = new LocalText("장면 띠에 처음 보이는 시간", "What the scene strip shows at first"),
        Min = 2, Max = 120, Default = 4, Step = 1,
        Unit = new LocalText("초", "s"),
    };

    public const string MovingAsk = "ask", MovingAuto = "auto";

    /// <summary>When the file itself is made while the window is open.</summary>
    public static readonly ChoiceSetting MovingReal = new() {
        Key = "movingReal",
        Title = new LocalText("실제 파일을 만드는 시점", "When the real file is made"),
        Default = MovingAsk,
        Choices = [
            new(MovingAuto, new LocalText("구간을 정하면 자동으로 미리 만들기", "By itself in the background once the part is set"), Lags.GifBehind),
            new(MovingAsk, new LocalText("‘만들기’를 눌렀을 때만 만들기", "Only when ‘Make’ is clicked"), Lags.None),
        ],
    };

    public static readonly NumberSetting MovingDelay = new() {
        Key = "movingDelay",
        Lag = Lags.GifBehind, Heavier = Heavier.Smaller,
        Title = new LocalText("실제 파일을 만들기 전에 기다리는 시간", "The wait before the real file is made"),
        Min = 200, Max = 10000, Default = 700, Step = 100,   // thousandths of a second; shown in seconds
    };

    public const string MakeWhenClosed = "closed", MakeAfterPlay = "after", MakeOnPress = "press", MakeSlowly = "slow";

    /// <summary>
    /// When background export tasks run (GIFs, hover clips, trimmed videos):
    /// out, moving pictures made smaller. One at a time always, what the person asked for before what is made by itself.
    /// First: they rest while a large view has a video open, paused or not, and go on once none has (only the value that
    /// differs from the first one is stored, so an earlier first value that was never changed follows this one).
    /// </summary>
    public static readonly ChoiceSetting MakeWhen = new() {
        Key = "makeWhen",
        Title = new LocalText("움짤·자르기 같은 파일을 만드는 때", "When files such as GIFs and cuts are made"),
        Description = new LocalText(
            "움짤, 썸네일이 움직이는 몇 초, 구간 자르기, 움짤 용량 줄이기처럼 파일을 만드는 일은 한 번에 하나씩 순서대로 해요. 직접 시킨 것이 저절로 만드는 것보다 먼저예요.",
            "Making files, such as GIFs, a thumbnail's few moving seconds, cut parts and smaller moving pictures, is done one at a time, in order. What you asked for comes before what is made by itself."),
        Default = MakeWhenClosed,
        Choices = [
            new(MakeWhenClosed, new LocalText("뷰어창에서 영상을 닫으면 만들기", "Once no video is open in the viewer"), Lags.Making),
            new(MakeAfterPlay, new LocalText("재생하지 않을 때 만들기", "When no video is playing"), Lags.Making),
            new(MakeOnPress, new LocalText("쌓아 두고 내가 누를 때만 만들기", "Keep them until I start them"), Lags.Making),
            new(MakeSlowly, new LocalText("재생하는 동안에도 천천히 만들기", "Slowly, even while a video plays"), Lags.MakingWhilePlaying),
        ],
    };

    public const string CloseAsk = "ask", CloseToTray = "tray", CloseStop = "stop";

    /// <summary>What closing the last window does while files are being made, moved or copied, or AI work is running.</summary>
    public static readonly ChoiceSetting CloseWhileWorking = new() {
        Key = "closeWhileWorking",
        Title = new LocalText("작업이 진행 중일 때 마지막 창을 닫으면", "When you close the last window while work is running"),
        Description = new LocalText(
            "트레이로 가면 작업이 끝난 뒤 앱이 저절로 꺼져요. 중단한 움짤·자르기는 다음에 켤 때 이어서 만들고, 자막 만들기 같은 AI 작업은 다음에 다시 눌러야 해요.",
            "In the tray, the app quits by itself once the work is done. Stopped GIFs and cuts are made the next time you start the app; AI work such as subtitle making has to be started again."),
        Default = CloseAsk,
        Choices = [
            new(CloseAsk, new LocalText("매번 물어보기", "Ask every time"), Lags.None),
            new(CloseToTray, new LocalText("트레이에서 계속 진행 후 자동 종료", "Keep going in the tray, then quit"), Lags.None),
            new(CloseStop, new LocalText("작업 중단하고 바로 종료", "Stop the work and quit now"), Lags.None),
        ],
    };

    /// <summary>Maximum CPU share used by background encoding while a video plays (default 5%).
    /// Only applies when <see cref="MakeSlowly"/> is enabled.</summary>
    public static readonly NumberSetting MakeCpu = new() {
        Key = "makeCpu",
        Lag = Lags.MakingWhilePlaying, Heavier = Heavier.Bigger,
        Title = new LocalText("재생하면서 파일을 만들 때 쓸 CPU", "How much of the processor making may use while a video plays"),
        Description = new LocalText(
            "컴퓨터 전체 CPU 가운데 몇 %까지 쓸지 정해요. 작을수록 영상이 덜 끊기고, 만드는 데 오래 걸려요. 영상을 멈추거나 창을 닫으면 다시 빨라져요.",
            "The share of the whole computer's processor it may use. The smaller, the less the video stutters and the longer making takes. Pause the video or close its window and it speeds up again."),
        Min = 1, Max = 100, Default = 5, Step = 1,
        Unit = Texts.Percent,
    };

    /// <summary>: while the whole computer is busier than this (every program together), a making that goes on slowly
    /// beside a video stands still where it is, and goes on once it has been under it for a while (70 chosen by the AI, as
    /// <see cref="MakeCpu"/>).</summary>
    public static readonly NumberSetting MakeRestAbove = new() {
        Key = "makeRestAbove",
        Lag = Lags.MakingWhilePlaying, Heavier = Heavier.Bigger,
        Title = new LocalText("CPU 사용량이 이만큼 넘으면 만들기를 잠시 멈추기", "Rest while the computer is this busy"),
        Description = new LocalText(
            "다른 프로그램까지 합친 컴퓨터 전체 CPU 사용량이 이 값을 넘으면, 만들던 자리에서 멈춰 두었다가 한동안 내려가 있으면 이어서 만들어요. 100이면 멈추지 않아요.",
            "When the whole computer's processor use, every program together, goes over this, making stands still where it is, and goes on once it has stayed lower for a while. At 100 it never rests."),
        Min = 10, Max = 100, Default = 70, Step = 5,
        Unit = Texts.Percent,
    };

    public static readonly NumberSetting MovingPreviewStep = new() {
        Key = "movingPreviewStep",
        Lag = Lags.GifPreview, Heavier = Heavier.Smaller,
        Weight = new LocalText("메모리: 짧을수록 미리보기 장면을 메모리에 더 많이 담아 둬요.", "Memory: shorter, more of the preview's scenes are held."),
        Title = new LocalText("미리보기 장면을 뽑는 간격", "How far apart the preview reads scenes"),
        Min = 1, Max = 2000, Default = 50, Step = 10,   // thousandths of a second; shown in seconds
    };

    public static readonly NumberSetting MovingStripHeight = new() {
        Key = "movingStripHeight",
        Lag = Lags.GifOpen, Heavier = Heavier.Bigger,
        Title = new LocalText("장면 띠 그림 높이", "The height of the scene strip's pictures"),
        Min = StripModel.Low, Max = StripModel.High, Default = StripModel.Usual, Step = 4,
        Unit = new LocalText("px", "px"),
    };

    public const string WebpCareful = "careful", WebpQuick = "quick", WebpQuickest = "quickest";

    public static readonly ChoiceSetting MovingWebpWork = new() {
        Key = "movingWebpWork",
        Title = new LocalText("webp를 압축하는 정도", "How carefully webp is compressed"),
        Default = WebpCareful,
        Choices = [
            new(WebpCareful, new LocalText("꼼꼼하게 (용량이 가장 작아요)", "Carefully (the smallest size)"), Lags.Making),
            new(WebpQuick, new LocalText("빠르게", "Quickly"), Lags.Making),
            new(WebpQuickest, new LocalText("아주 빠르게", "Very quickly"), Lags.Making),
        ],
    };

    /// <summary>Optional maximum output file size (MB) for animated GIF/WebP export. 0 means unlimited.</summary>
    public static readonly DecimalSetting MovingLimit = new() {
        Key = "movingLimit",
        Lag = Lags.Making, Heavier = Heavier.Smaller,
        Title = new LocalText("움짤의 최대 용량 (MB, 0은 제한 없음)", "The GIF's biggest size (MB, 0: no limit)"),
        Description = new LocalText("0이면 다시 만들지 않아서 가장 가벼워요.", "At 0 nothing is made again, which is the lightest."),
        Min = 0, Max = 1000, Default = 0, Step = 0.5,
    };

    // ----- moving files -----

    public const string DropAsk = "ask", DropCopy = "copy", DropMove = "move";

    /// <summary>Files dropped on another drive without Ctrl or Shift: ask each time (the start), copy, or move.</summary>
    public static readonly ChoiceSetting DropAcross = new() {
        Key = "dropAcross",
        Title = new LocalText("다른 드라이브로 끌어다 놓을 때", "When files are dropped on another drive"),
        Description = new LocalText(
            "같은 드라이브 안에서는 늘 옮겨요. Ctrl을 누른 채 놓으면 복사, Shift를 누른 채 놓으면 옮기기로 바로 넘어가요.",
            "Inside one drive files always move. Hold Ctrl while dropping to copy, or Shift to move, whatever is chosen here."),
        Default = DropAsk,
        Choices = [
            new(DropAsk, new LocalText("그때마다 물어보기", "Ask each time"), Lags.None),
            new(DropCopy, new LocalText("복사", "Copy"), Lags.None),
            new(DropMove, new LocalText("옮기기", "Move"), Lags.None),
        ],
    };

    /// <summary>After each copy, read it back from the drive and compare it with the original.</summary>
    public static readonly ToggleSetting VerifyCopies = new() {
        Key = "verifyCopies",
        On = Lags.Copying, Off = Lags.None,
        Weight = new LocalText("하드: 켜면 복사한 파일을 한 번 더 읽어요.", "Drives: on, each copy is read once more."),
        Title = new LocalText("복사한 뒤 원본과 똑같은지 확인하기", "Check each copy against its original"),
        Description = new LocalText(
            "다른 드라이브로 보내거나 복사한 파일을 다시 읽어서 원본과 완전히 같은지 봐요. 시간이 두 배쯤 걸려요. 옮길 때 원본은 확인이 끝난 뒤에 지워요.",
            "Reads each file sent to another drive, or copied, back and compares it with the original, byte by byte. It takes about twice as long. When files are moved, the original is deleted only after the check."),
        Default = false,
    };

    /// <summary>36 &amp; 172-: pause between files during long cross-drive transfers to let drives cool.</summary>
    public static readonly ToggleSetting CoolDrive = new() {
        Key = "coolDrive",
        On = Lags.Cooling, Off = Lags.None,
        Weight = new LocalText("하드: 켜면 큰 옮기기 중간에 파일과 파일 사이에서 잠시 쉬어 열을 줄여요.", "Drives: on, rests between files during long transfers to reduce heat."),
        Title = new LocalText("큰 옮기기 중간에 하드를 식혀 줄까요?", "Pause during large transfers to let the drive cool?"),
        Description = new LocalText(
            "다른 드라이브로 파일을 오래 옮기거나 복사할 때 파일과 파일 사이에서 잠시 쉬어 하드의 열을 줄여 줘요. 고장을 막아 주는 것은 아니지만 과열 부담을 덜어 줘요. 온도를 읽을 수 있는 하드는 실제 온도로, 못 읽는 외장하드는 옮긴 양과 시간으로 어림해 뉴턴 냉각 식(t = τ × ln((지금 − 25) ÷ (목표 − 25)))으로 쉴 시간을 정해요.",
            "Rests between files during long cross-drive moves or copies to reduce drive heat. It doesn't prevent hardware failure, but lowers thermal load. Drives that report temperature use the reading; external drives that don't estimate temperature from transferred volume and time, and compute the rest duration with Newton's law of cooling (t = τ × ln((now − 25) ÷ (target − 25)))."),
        Default = true,
    };

    public static readonly NumberSetting CoolStartTemp = new() {
        Key = "coolStartTemp",
        Lag = Lags.Cooling, Heavier = Heavier.Smaller,
        Title = new LocalText("몇 도가 되면 쉬기 시작할까요?", "At what temperature should it start resting?"),
        Description = new LocalText(
            "하드 온도(또는 어림한 온도)가 이 값에 이르면 다음 파일을 보내기 전에 쉬기 시작해요. 하드가 자체 경고 온도를 알려 주면 그보다 3°C 낮은 값도 함께 살펴요.",
            "When the drive's temperature (real or estimated) reaches this value, it rests before the next file. If the drive reports its own warning temperature, 3°C below that is also respected."),
        Min = 40, Max = 75, Default = 55, Step = 1,
        Unit = new LocalText("°C", "°C"),
    };

    public static readonly NumberSetting CoolTargetTemp = new() {
        Key = "coolTargetTemp",
        Lag = Lags.Cooling, Heavier = Heavier.Smaller,
        Title = new LocalText("몇 도까지 식힌 뒤 이어서 할까요?", "Cool down to what temperature before going on?"),
        Description = new LocalText(
            "뉴턴 냉각 식으로 이 온도까지 식는 데 걸릴 시간을 계산해 쉬고, 시간이 지나면 저절로 이어서 보내요. 쉬는 동안에도 대기열에서 [바로 이어서]를 누르면 바로 계속해요.",
            "Newton's cooling formula computes how long it takes to cool down to this temperature, then resumes automatically. You can also click [Resume now] in the queue to continue right away."),
        Min = 30, Max = 65, Default = 45, Step = 1,
        Unit = new LocalText("°C", "°C"),
    };

    public static readonly NumberSetting CoolTauMinutes = new() {
        Key = "coolTauMinutes",
        Lag = Lags.Cooling, Heavier = Heavier.Bigger,
        Title = new LocalText("하드가 식는 속도 기준", "Drive cooling speed reference"),
        Description = new LocalText(
            "하드가 천천히 식을수록 큰 값을 적어요 (계산식 값 τ). 예: 방 온도 25°C, 기준 20분, 55°C → 45°C면 약 8분 쉬어요.",
            "Use a larger value for a drive that cools slowly (formula constant τ). Example: at 25°C room temperature, reference 20 min, cooling 55°C → 45°C rests about 8 min."),
        Min = 5, Max = 60, Default = 20, Step = 1,
        Unit = new LocalText("분", "min"),
    };

    // ----- covers -----

    /// <summary>Default hover-preview clip duration in seconds for video/animated thumbnails (customizable per thumbnail).</summary>
    public static readonly NumberSetting ClipSeconds = new() {
        Key = "clipSeconds",
        Lag = Lags.Making, Heavier = Heavier.Bigger,
        Title = new LocalText("썸네일이 움직이는 시간", "How long a thumbnail moves"),
        Description = new LocalText(
            "영상이나 움짤의 썸네일에 마우스를 올리면 썸네일 장면부터 이만큼 움직여요. 썸네일을 만들 때 이 길이로 같이 저장해 두니까, 바꾼 값은 새로 만드는 썸네일부터 써요. 이미 만든 썸네일은 오른쪽 클릭해서 [움직이는 길이…]로 바꿔요. 길수록 C 드라이브 용량과 만드는 시간이 늘지만 영상을 볼 때 렉이 아니라 만드는 동안만 부담이 생겨요. 작업이 대기열에 쌓여 저장되므로 컴퓨터를 사용하지 않을 때 얼마든지 할 수 있어요.",
            "The thumbnail of a video or a moving picture moves for this long, from its own scene, while the mouse is on it. The seconds are saved with the thumbnail when it is made, so a new value is used from the next thumbnail on. For a thumbnail you already have, right-click it and choose [How long it moves…]. Longer clips use more C: space and take longer to make, but only while making, not while watching. Jobs are saved in the queue so you can run them anytime you are not using the computer."),
        Min = 1, Max = 3600, Default = 5, Step = 1,
        Unit = new LocalText("초", "s"),
    };

    /// <summary>Off: store only the thumbnail (max long side 2,400 px). On: also keep a full-resolution copy
    /// beside it, the same cut at the original's own size. The grid reads the thumbnail either way.</summary>
    public static readonly ToggleSetting CoverFull = new() {
        Key = "coverFull",
        On = Lags.CoverMaking, Off = Lags.None,
        Weight = new LocalText("C: 드라이브: 켜면 썸네일마다 원본 크기 그림을 하나 더 저장해요.", "Drive C: on, one more picture at the original's size is kept for each thumbnail."),
        Title = new LocalText("썸네일 그림을 얼마나 크게 저장할까요?", "How big should a thumbnail's picture be saved?"),
        Description = new LocalText(
            "앱 안에 보관할 그림의 크기를 정해요. 원본 크기도 보관하면 장면마다 저장 공간이 더 필요해요. 별도 JPG를 저장할 곳은 새 파일 설정에서 정해요.",
            "Choose the size stored inside the app. Keeping a full-size image takes extra space for each scene. Choose the location of exported JPEGs in the new file settings."),
        Default = false,
    };

    public static readonly ToggleSetting HoverPlay = new() {
        Key = "hoverPlay",
        On = Lags.None, Off = Lags.None,
        Weight = new LocalText("메모리: 켜면 움직이는 썸네일 하나만큼 더 써요.", "Memory: on, as much more as the one moving thumbnail needs."),
        Title = new LocalText("썸네일에 마우스를 올리면 움직이기", "Move a thumbnail while the mouse is on it"),
        Description = new LocalText(
            "마우스를 올린 썸네일 하나만 소리 없이 움직여요. 마우스를 떼거나 클릭·스크롤하면 멈춘 그림으로 돌아가요.",
            "Only the one thumbnail under the mouse moves, without sound. It goes back to the still picture when the mouse leaves, or on a click or a scroll."),
        Default = true,
    };

    /// <summary>: a tile without a thumbnail moves by its original when that is a moving GIF or WebP, or a video no longer
    /// than this. 0: no video moves (GIFs and WebPs do).</summary>
    public static readonly NumberSetting HoverVideoSeconds = new() {
        Key = "hoverVideoSeconds",
        Lag = Lags.Hovering, Heavier = Heavier.Bigger,
        Weight = new LocalText("메모리·하드: 움직일 원본을 통째로 불러 둬요(96MB까지).", "Memory and drives: the original that moves is read whole (up to 96 MB)."),
        Title = new LocalText("썸네일을 안 만든 영상 가운데 움직일 영상의 최대 길이", "How long a video without a thumbnail may be to move"),
        Description = new LocalText(
            "썸네일을 안 만든 GIF와 움직이는 WebP, 그리고 이보다 짧은 영상은 마우스를 올리면 처음부터 소리 없이 움직여요. 아주 큰 파일, 1분 넘게 쓰지 않은 하드의 파일, 뷰어창에서 영상을 보는 동안에는 움직이지 않아요. 썸네일을 움직이려고 하드를 깨우지는 않아요.",
            "A GIF or a moving WebP without a thumbnail, and a video shorter than this, moves from its beginning without sound when the mouse is on it. Very big files, files on a drive nothing has been read from for over a minute, and anything while a video plays in the viewer do not move. No drive is woken to make a thumbnail move."),
        Min = 0, Max = 600, Default = 15, Step = 1,
        Unit = new LocalText("초", "s"),
    };

    public static readonly ToggleSetting CoverTimes = new() {
        Key = "coverTimes",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("썸네일에 장면 시간 보이기", "Show the scene's time on thumbnails"),
        Description = new LocalText(
            "영상에서 만든 썸네일에 그 장면의 시간(12:34)을 작게 보여 줘요.",
            "A thumbnail made from a video shows the time of its scene (12:34), small."),
        Default = false,
    };

    /// <summary>The old app's snapPixels (a number box, 0 to 100, 0 = never, 20 first).</summary>
    public static readonly NumberSetting SnapPixels = new() {
        Key = "snapPixels",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("틀이 사진 가장자리에 붙는 거리", "How near the frame sticks to the picture's edge"),
        Description = new LocalText(
            "썸네일 만들기에서 틀을 끌다가 사진 가장자리에 이만큼 가까워지면 딱 붙어요. 0이면 안 붙어요.",
            "While a thumbnail is made, a frame dragged this near an edge of the picture sticks to it. At 0 it never sticks."),
        Min = 0, Max = 100, Default = 20, Step = 1,
        Unit = new LocalText("px", "px"),
    };

    /// <summary>The old app's wheelZoomPercent (1 to 50, 7 first): the frame of a thumbnail and of a GIF's cut.</summary>
    public static readonly NumberSetting FrameWheel = new() {
        Key = "frameWheel",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("썸네일 만들기에서 휠 한 칸에 바뀌는 폭", "How much one wheel step changes while a thumbnail is made"),
        Min = 1, Max = 50, Default = 7, Step = 1,
        Unit = Texts.Percent,
    };

    public static readonly ToggleSetting PinTopOnWheel = new() {
        Key = "pinTopOnWheel",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("휠로 틀 크기를 바꿀 때 윗선은 그대로 두기", "Keep the frame's top line while the wheel changes its size"),
        Description = new LocalText(
            "틀 윗선에 맞춰 둔 머리끝이 크기를 바꿔도 그대로 맞아요. 끄면 틀 가운데를 기준으로 커지고 작아져요.",
            "The top of a head set against the frame's top line stays there while the size changes. Off: the frame grows and shrinks around its middle."),
        Default = true,
    };

    /// <summary>How many automatic thumbnails one video gets from the album window's right-click menu (asked only for a whole folder).</summary>
    public static readonly NumberSetting AutoCoverCount = new() {
        Key = "autoCoverCount", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자동 썸네일을 영상 하나에 몇 장 만들까요?", "How many automatic thumbnails per video?"),
        Description = new LocalText(
            "앨범창에서 고른 영상을 오른쪽 클릭하고 [내용 파악 도와주는 자동 썸네일 만들기]를 누르면 묻지 않고 이만큼 만들어요. 2장 이상이면 서로 다른 장면에서 골라요.",
            "Right-click chosen videos in the album window and choose [Auto-create thumbnails to preview content]: this many are made without asking. With 2 or more, they come from different scenes."),
        Min = 1, Max = 4, Default = 1, Step = 1,
    };

    public const string AutoShapeVideo = "video", AutoShapeOne = "one";

    /// <summary>The shape an automatic thumbnail is cut in: the number of cells (1–3) nearest the video's own shape, or always one cell.</summary>
    public static readonly ChoiceSetting AutoCoverShape = new() {
        Key = "autoCoverShape",
        Title = new LocalText("자동 썸네일은 어떤 모양으로 자를까요?", "What shape should automatic thumbnails be cut in?"),
        Description = new LocalText(
            "영상 모양에 맞추면 바둑판 칸 1~3개 가운데 영상과 가장 비슷한 모양으로 잘라서 장면이 덜 잘려요. 세로 영상은 칸 하나예요.",
            "Fitted to the video, it is cut in the shape of 1 to 3 grid cells nearest the video's own, so less of the scene is cut off. A tall video takes one cell."),
        Default = AutoShapeVideo,
        Choices = [
            new(AutoShapeVideo, new LocalText("영상 모양에 맞추기", "Fit the video's shape"), Lags.None),
            new(AutoShapeOne, new LocalText("칸 하나로 자르기", "Cut to one cell"), Lags.None),
        ],
    };

    // ----- the "no cover yet" collection looking through the whole computer -----

    public const string UncoveredAdded = "added", UncoveredComputer = "computer";

    /// <summary>Scope for the uncovered-files collection (default: added folders only). The whole computer is never scanned
    /// through unless it was chosen ("automatic", the first value until then, reads as the added folders).</summary>
    public static readonly ChoiceSetting UncoveredRange = new() {
        Key = "uncoveredRange",
        Weight = new LocalText("하드: 컴퓨터 전체는 모든 드라이브의 폴더를 읽어요. 그동안 영상을 재생해도 쉬지 않아요.", "Drives: the whole computer means reading the folders of every drive. It does not rest while a video plays."),
        Title = new LocalText("썸네일 X 모음이 보는 곳", "Where the No-thumbnail collection looks"),
        Description = new LocalText(
            "컴퓨터 전체는 모든 드라이브에서 찾아서 처음에는 시간이 걸려요. 백그라운드에서 하니까 그동안 다른 일을 해도 돼요.",
            "The whole computer means going through every drive, which takes a while the first time. It runs in the background, so you can do other things meanwhile."),
        Default = UncoveredAdded,
        Choices = [
            new(UncoveredAdded, new LocalText("추가한 폴더만", "Added folders only"), Lags.None),
            new(UncoveredComputer, new LocalText("컴퓨터 전체", "The whole computer"), Lags.WholeComputer),
        ],
    };

    public static readonly ToggleSetting UncoveredRemovable = new() {
        Key = "uncoveredRemovable",
        On = Lags.None, Off = Lags.None,
        Weight = new LocalText("하드: 켜면 외장 드라이브도 읽어요.", "Drives: on, external drives are read too."),
        Title = new LocalText("컴퓨터 전체에 외장 드라이브도 넣기", "Whole computer: include external drives"),
        Default = true,
    };
    public static readonly ToggleSetting UncoveredNetwork = new() {
        Key = "uncoveredNetwork",
        On = Lags.None, Off = Lags.None,
        Weight = new LocalText("네트워크: 켜면 네트워크 드라이브도 읽어요.", "Network: on, network drives are read too."),
        Title = new LocalText("컴퓨터 전체에 네트워크 드라이브도 넣기", "Whole computer: include network drives"),
        Default = false,
    };
    public static readonly ToggleSetting UncoveredHidden = new() {
        Key = "uncoveredHidden",
        On = Lags.None, Off = Lags.None,
        Weight = new LocalText("하드: 켜면 숨김 폴더도 읽어요.", "Drives: on, hidden folders are read too."),
        Title = new LocalText("컴퓨터 전체에 숨김 폴더도 넣기", "Whole computer: include hidden folders"),
        Default = false,
    };
    public static readonly ToggleSetting UncoveredSkipSystem = new() {
        Key = "uncoveredSkipSystem",
        On = Lags.None, Off = Lags.None,
        Weight = new LocalText("하드: 끄면 Windows와 프로그램 폴더도 읽어요.", "Drives: off, the Windows and program folders are read too."),
        Title = new LocalText("컴퓨터 전체에서 Windows·프로그램 폴더는 빼기", "Whole computer: leave out Windows and program folders"),
        Default = true,
    };
    /// <summary>The old app's minSizeKb (0 to 10 GB; 0, the first value, shows everything). Looked at when the page is made,
    /// so it needs no new look through the computer.</summary>
    public static readonly NumberSetting UncoveredMinSizeKb = new() {
        Key = "uncoveredMinSize",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("컴퓨터 전체에서 이 크기보다 작은 파일은 빼기", "Whole computer: leave out files smaller than this"),
        Min = 0, Max = 10485760, Default = 0, Step = 10,
        Unit = new LocalText("KB", "KB"),
    };
    /// <summary>The old app's drivesAtOnce (1 to 8; 1 first: hard disks fighting over one head only slow each other).</summary>
    public static readonly NumberSetting UncoveredDrives = new() {
        Key = "uncoveredDrives",
        Lag = Lags.WholeComputer, Heavier = Heavier.Bigger,
        Title = new LocalText("컴퓨터 전체에서 찾을 때 동시에 찾는 드라이브 수", "Whole computer: drives read at once"),
        Min = 1, Max = 8, Default = 1, Step = 1,
        Unit = new LocalText("개", "drives"),
    };
    /// <summary>The old app's workersPerDrive (1 to 32; 4 first).</summary>
    public static readonly NumberSetting UncoveredWorkers = new() {
        Key = "uncoveredWorkers",
        Lag = Lags.WholeComputer, Heavier = Heavier.Bigger,
        Title = new LocalText("컴퓨터 전체에서 찾을 때 드라이브 하나를 나누는 작업 수", "Whole computer: helpers reading each drive"),
        Min = 1, Max = 32, Default = 4, Step = 1,
        Unit = new LocalText("개", "helpers"),
    };
    public static readonly NumberSetting UncoveredRecheckMinutes = new() {
        Key = "uncoveredRecheck",
        Lag = Lags.ComputerAgain, Heavier = Heavier.Smaller, ZeroIsLight = true,
        Title = new LocalText("썸네일 X 모음을 열 때 다시 찾을 만큼 지난 시간", "How long after the last look opening No thumbnail yet looks again"),
        Description = new LocalText("정해진 시간마다 찾지 않고, 썸네일 X 모음을 열었을 때 지난번에 찾은 뒤로 이만큼 지났으면 백그라운드에서 다시 찾아요. 0이면 열 때는 찾지 않고 [다시 확인]이나 새로 고침을 누를 때만 찾아서 가장 가벼워요.",
            "Not by the clock: when No thumbnail yet is opened and this long has passed since the last look, it looks through everything again in the background. At 0 opening it does not look again, only [Check again] or refreshing does, which is the lightest."),
        Min = 0, Max = 1440, Default = 30, Step = 5,
        Unit = new LocalText("분", "min"),
    };

    // ----- Optional external AI connection (default is completely offline) -----

    public const string AiOff = "off", AiChatGpt = "chatgpt", AiGemini = "gemini", AiOpenAi = "openai", AiAnthropic = "anthropic", AiDeepSeek = "deepseek", AiGrok = "grok", AiOpenRouter = "openrouter", AiCustom = "custom";
    /// <summary>No translation AI chosen (the first value): the general AI translates when it is connected, and says so.
    /// The old first value "same" is read as this one.</summary>
    public const string SubAiNone = "none";
    public const string EffortAuto = "auto", EffortLow = "low", EffortMedium = "medium", EffortHigh = "high", EffortMax = "max", EffortOff = "off";

    public static readonly ChoiceSetting AiProvider = new() {
        Key = "aiProvider",
        Title = new LocalText("외부 AI 연결", "External AI connection"),
        Description = new LocalText(
            "처음에는 AI를 연결하지 않습니다. 사진과 영상을 보는 데는 API 키가 필요 없습니다.",
            "AI starts disconnected. Viewing photos and videos requires no API key."),
        Default = AiOff,
        Choices = [
            new(AiOff, new LocalText("끄기 (기본 · 오프라인)", "Off (default · offline)"), Lags.None),
            new(AiChatGpt, new LocalText("ChatGPT 구독 로그인", "Sign in with ChatGPT"), Lags.None),
            new(AiAnthropic, new LocalText("Anthropic (Claude)", "Anthropic (Claude)"), Lags.None),
            new(AiOpenAi, new LocalText("OpenAI (API 키)", "OpenAI (API key)"), Lags.None),
            new(AiGemini, new LocalText("Google Gemini", "Google Gemini"), Lags.None),
            new(AiDeepSeek, new LocalText("DeepSeek (번역·가성비 추천)", "DeepSeek (recommended for translation & value)"), Lags.None),
            new(AiGrok, new LocalText("Grok (xAI)", "Grok (xAI)"), Lags.None),
            new(AiOpenRouter, new LocalText("OpenRouter", "OpenRouter"), Lags.None),
            new(AiCustom, new LocalText("직접 입력 (OpenAI 호환 · 로컬 Ollama 등)", "Custom (OpenAI-compatible · local Ollama, etc.)"), Lags.None),
        ],
    };

    public static readonly ChoiceSetting AiEffort = new() {
        Key = "aiEffort",
        Title = new LocalText("추론 수준", "Reasoning effort"),
        Description = new LocalText(
            "추론을 지원하는 모델에서 얼마나 깊게 생각할지 정해요. 기본값은 ‘자동’이며, 추론 수준을 지원하지 않는 모델에서는 자동으로 건너뛰어요.",
            "Controls how deeply reasoning-capable models think. Default is Auto; safely skipped on models that do not support reasoning effort."),
        Default = EffortAuto,
        Choices = [
            new(EffortAuto, new LocalText("자동 (기본)", "Auto (default)"), Lags.None),
            new(EffortLow, new LocalText("낮음", "Low"), Lags.None),
            new(EffortMedium, new LocalText("보통", "Medium"), Lags.None),
            new(EffortHigh, new LocalText("높음", "High"), Lags.None),
            new(EffortMax, new LocalText("가장 높게", "Max"), Lags.None),
            new(EffortOff, new LocalText("끄기", "Off"), Lags.None),
        ],
    };

    public static readonly TextSetting AiModel = new() {
        Key = "aiModel",
        Lag = Lags.None,
        Title = new LocalText("사용할 모델 이름", "Model name to use"),
        Description = new LocalText(
            "API 키를 저장하거나 [내 키로 모델 불러오기]를 누르면 쓸 수 있는 최신 모델을 자동으로 불러와 채워요. 원하면 다른 모델 이름을 직접 입력할 수 있어요.",
            "Saving your API key or clicking [Load models with my key] automatically loads and fills the latest model available for your key. You can also type any model name."),
    };

    public static readonly TextSetting AiEndpoint = new() {
        Key = "aiEndpoint",
        Lag = Lags.None,
        Title = new LocalText("직접 입력 주소 (OpenAI 호환)", "Custom endpoint URL (OpenAI-compatible)"),
        Description = new LocalText(
            "로컬 Ollama(예: http://localhost:11434/v1/chat/completions)나 OpenAI 호환 서버 주소를 적어요.",
            "Address of a local Ollama server (e.g. http://localhost:11434/v1/chat/completions) or another OpenAI-compatible server."),
    };

    public static string DefaultAiModelFor(string provider) => provider switch {
        AiDeepSeek => "deepseek-flash",
        _ => "",
    };

    /// <summary>The name a saved model goes by now: the names DeepSeek took away (or only still accepts) are read as the model
    /// that took their place.</summary>
    public static string CurrentAiModelName(string provider, string model) {
        string name = model.Trim();
        if (provider != AiDeepSeek) return name;
        return name.ToLowerInvariant() is "deepseek-chat" or "deepseek-reasoner" or "deepseek-v4-flash" ? "deepseek-flash" : name;
    }

    public static readonly ChoiceSetting SubAiProvider = new() {
        Key = "subAiProvider",
        Title = new LocalText("자막 번역에 쓸 AI", "AI for subtitle translation"),
        Description = new LocalText(
            "자막 번역에만 쓸 AI예요. 기본 AI(질문·요약)와 따로 골라요. 고르지 않았을 때 기본 AI가 연결돼 있으면 그 AI로 대신 번역하고 한 줄로 알려요.",
            "The AI used only for subtitle translation, chosen apart from the general AI (questions and summaries). When none is chosen and a general AI is connected, that one translates instead and a line says so."),
        Default = SubAiNone,
        Choices = [
            new(SubAiNone, new LocalText("고르지 않음", "Not chosen"), Lags.None),
            new(AiChatGpt, new LocalText("ChatGPT 구독", "ChatGPT subscription"), Lags.None),
            new(AiDeepSeek, new LocalText("DeepSeek (번역·가성비 추천)", "DeepSeek (recommended for translation & value)"), Lags.None),
            new(AiAnthropic, new LocalText("Anthropic (Claude)", "Anthropic (Claude)"), Lags.None),
            new(AiOpenAi, new LocalText("OpenAI (API 키)", "OpenAI (API key)"), Lags.None),
            new(AiGemini, new LocalText("Google Gemini", "Google Gemini"), Lags.None),
            new(AiGrok, new LocalText("Grok (xAI)", "Grok (xAI)"), Lags.None),
            new(AiOpenRouter, new LocalText("OpenRouter", "OpenRouter"), Lags.None),
            new(AiCustom, new LocalText("직접 입력 (OpenAI 호환 · 로컬 Ollama 등)", "Custom (OpenAI-compatible · local Ollama, etc.)"), Lags.None),
        ],
    };

    public static readonly ChoiceSetting SubAiEffort = new() {
        Key = "subAiEffort",
        Title = new LocalText("자막 번역 추론 수준", "Subtitle translation reasoning effort"),
        Description = new LocalText(
            "DeepSeek는 처음에 생각하기를 끕니다. 켜면 첫 자막이 늦어지고 요금이 늘 수 있습니다.",
            "DeepSeek thinking is off by default. Enabling it may delay the first subtitle and cost more."),
        Default = EffortAuto,
        Choices = [
            new(EffortAuto, new LocalText("자동 (기본)", "Auto (default)"), Lags.None),
            new(EffortLow, new LocalText("낮음", "Low"), Lags.None),
            new(EffortMedium, new LocalText("보통", "Medium"), Lags.None),
            new(EffortHigh, new LocalText("높음", "High"), Lags.None),
            new(EffortMax, new LocalText("가장 높게", "Max"), Lags.None),
            new(EffortOff, new LocalText("끄기", "Off"), Lags.None),
        ],
    };

    public static readonly TextSetting SubAiModel = new() {
        Key = "subAiModel",
        Lag = Lags.None,
        Title = new LocalText("자막 번역 AI 모델 이름", "Subtitle translation AI model name"),
        Description = new LocalText(
            "자막 번역에 따로 쓸 모델 이름이에요. 비워 두면 선택한 제공자의 최신 모델을 자동으로 불러와 써요.",
            "Model name used for subtitle translation. If left blank, the latest available model for the chosen provider is fetched automatically."),
    };

    public static readonly TextSetting SubAiEndpoint = new() {
        Key = "subAiEndpoint",
        Lag = Lags.None,
        Title = new LocalText("자막 번역 직접 입력 주소 (OpenAI 호환)", "Subtitle translation custom endpoint URL (OpenAI-compatible)"),
        Description = new LocalText(
            "자막 번역에 따로 쓸 로컬 Ollama나 OpenAI 호환 서버 주소를 적어요.",
            "Address of a local Ollama or OpenAI-compatible server used for subtitle translation."),
    };

    public static readonly ToggleSetting SubPreScan = new() {
        Key = "subPreScan",
        On = Lags.None, Off = Lags.None,
        Title = AiConnectTexts.SubPreScanTitle,
        Description = AiConnectTexts.SubPreScanTip,
        Default = false,
    };

    public static readonly NumberSetting SubChunkLines = new() {
        Key = "subChunkLines",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("한 번에 번역할 최대 줄 수", "Maximum lines per translation batch"),
        Description = new LocalText(
            "기본은 최대 80줄입니다. 준비된 줄이 적으면 그만큼만 바로 보냅니다. 클수록 문맥이 넓고 요청 횟수가 줄지만, 한 번에 처리하는 시간이 길어져요.",
            "Send up to 80 lines by default. If fewer are ready, send them immediately. Larger batches preserve wider context with fewer requests, while each batch takes longer."),
        Min = 20, Max = 200, Default = 80, Step = 10,
        Unit = new LocalText("줄", "lines"),
    };

    // ----- optional speech-to-text (subtitle auto-generation: Deepgram / Groq / OpenAI / custom) -----

    public const string SttOff = "off", SttDeepgram = "deepgram", SttGroq = "groq", SttOpenAi = "openai", SttCustom = "custom";
    public const string SttLangAuto = "", SttLangKo = "ko", SttLangEn = "en", SttLangJa = "ja", SttLangZh = "zh";

    // ----- optional photo/video AI editing API (fal.ai / Replicate / reuse OpenAI or Gemini) -----

    public const string ImgEditOff = "off", ImgEditReuse = "reuse", ImgEditFal = "fal", ImgEditReplicate = "replicate";

    public static readonly ChoiceSetting ImgEditProvider = new() {
        Key = "imgEditProvider",
        Title = new LocalText("사진·영상 AI 편집 API (선택)", "Photo & video AI editing API (optional)"),
        Description = new LocalText(
            "기본값은 ‘사용 안 함’으로 100% 오프라인이에요. 무료 로컬 AI 모델로 충분하며, 더 빠른 클라우드 처리나 고급 지우기가 필요할 때만 선택해 연결하세요.",
            "Off (100% offline) by default. Free local AI models work offline; connect a cloud API only if you want faster processing or cloud-based inpainting."),
        Default = ImgEditOff,
        Choices = [
            new(ImgEditOff, new LocalText("사용 안 함 (기본 · 오프라인)", "Off (default · offline)"), Lags.None),
            new(ImgEditReuse, new LocalText("이미 연결한 OpenAI / Gemini 키 쓰기", "Reuse connected OpenAI / Gemini key"), Lags.None),
            new(ImgEditFal, new LocalText("fal.ai", "fal.ai"), Lags.None),
            new(ImgEditReplicate, new LocalText("Replicate", "Replicate"), Lags.None),
        ],
    };

    public static readonly TextSetting ImgEditUpscaleModel = new() {
        Key = "imgEditUpscaleModel",
        Lag = Lags.None,
        Title = new LocalText("화질 높이기(업스케일) API 모델", "Upscale API model"),
        Description = new LocalText(
            "비워 두면 선택한 제공자의 추천 기본 업스케일 모델을 써요.",
            "Leave blank to use the recommended default upscale model for the selected provider."),
    };

    public static readonly TextSetting ImgEditEraseModel = new() {
        Key = "imgEditEraseModel",
        Lag = Lags.None,
        Title = new LocalText("글자·물체 지우기 API 모델", "Erase / inpainting API model"),
        Description = new LocalText(
            "비워 두면 선택한 제공자의 추천 기본 지우기 모델을 써요.",
            "Leave blank to use the recommended default inpainting model for the selected provider."),
    };

    public static string DefaultImgEditUpscaleModelFor(string provider) => provider switch {
        ImgEditFal => "fal-ai/esrgan",
        ImgEditReplicate => "nightmareai/real-esrgan",
        _ => "",
    };

    public static string DefaultImgEditEraseModelFor(string provider) => provider switch {
        ImgEditFal => "fal-ai/bria/eraser",
        ImgEditReplicate => "allenhooo/lama",
        AiOpenAi => "gpt-image-1",
        AiGemini => "gemini-2.5-flash-image",
        _ => "",
    };

    public static readonly ChoiceSetting SttProvider = new() {
        Key = "sttProvider",
        Title = new LocalText("자막 만들기 음성 인식 제공자 (선택)", "Subtitle speech-to-text provider (optional)"),
        Description = new LocalText(
            "처음에는 꺼져 있습니다. 음성 인식을 시작하면 선택한 서비스에 영상에서 추출한 소리만 보냅니다. 번역도 고르면 자막과 번역 지시는 번역 서비스에 따로 보냅니다.",
            "Off initially. Starting transcription sends extracted audio to the selected service. Translation separately sends subtitles and instructions to the translation service."),
        Default = SttOff,
        Choices = [
            new(SttOff, new LocalText("사용 안 함 (기본 · 완전 오프라인)", "Off (default · 100% offline)"), Lags.None),
            new(SttDeepgram, new LocalText("Deepgram (nova-3 / nova-2 / Whisper Large)", "Deepgram (nova-3 / nova-2 / Whisper Large)"), Lags.None),
            new(SttGroq, new LocalText("Groq (whisper-large-v3-turbo)", "Groq (whisper-large-v3-turbo)"), Lags.None),
            new(SttOpenAi, new LocalText("OpenAI Whisper (whisper-1)", "OpenAI Whisper (whisper-1)"), Lags.None),
            new(SttCustom, new LocalText("직접 입력 (OpenAI 호환 · 로컬 whisper.cpp 등)", "Custom (OpenAI-compatible · local whisper.cpp, etc.)"), Lags.None),
        ],
    };

    public static readonly TextSetting SttModel = new() {
        Key = "sttModel",
        Lag = Lags.None,
        Title = new LocalText("자막 음성 인식 모델 이름", "Subtitle speech-to-text model name"),
        Description = new LocalText(
            "비워 두면 선택한 제공자의 추천 기본 모델(Deepgram: nova-3, Groq: whisper-large-v3-turbo, OpenAI: whisper-1)을 써요.",
            "Leave blank to use the recommended default model (Deepgram: nova-3, Groq: whisper-large-v3-turbo, OpenAI: whisper-1)."),
    };

    public static readonly TextSetting SttEndpoint = new() {
        Key = "sttEndpoint",
        Lag = Lags.None,
        Title = new LocalText("자막 음성 인식 서버 주소 (OpenAI 호환)", "Subtitle speech-to-text endpoint URL (OpenAI-compatible)"),
        Description = new LocalText(
            "로컬 whisper.cpp 서버나 호환 음성 인식 서버 주소를 적어요.",
            "Address of a local whisper.cpp server or any compatible speech-to-text server."),
    };

    public static readonly ChoiceSetting SttLanguage = new() {
        Key = "sttLanguage",
        Title = new LocalText("영상 음성 언어 힌트", "Spoken language hint"),
        Description = new LocalText(
            "자동 감지를 기본으로 두고, 영상 속 언어가 분명하면 지정해 두면 인식이 더 정확해져요.",
            "Auto-detect works for most videos; choosing the spoken language can improve accuracy."),
        Default = SttLangAuto,
        Choices = [
            new(SttLangAuto, new LocalText("자동 감지", "Auto detect"), Lags.None),
            new(SttLangKo, new LocalText("한국어 (ko)", "Korean (ko)"), Lags.None),
            new(SttLangEn, new LocalText("영어 (en)", "English (en)"), Lags.None),
            new(SttLangJa, new LocalText("일본어 (ja)", "Japanese (ja)"), Lags.None),
            new(SttLangZh, new LocalText("중국어 (zh)", "Chinese (zh)"), Lags.None),
        ],
    };

    public static readonly NumberSetting SttMaxChars = new() {
        Key = "sttMaxChars",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자막 한 줄 최대 글자 수", "Max characters per subtitle cue"),
        Description = new LocalText(
            "띄어쓰기까지 세어 자막을 나눠요(기본 35자). 한 단어가 더 길면 말끝까지 함께 보여요.",
            "Spaces count toward the limit (35 characters by default). A longer word can stay together in one cue."),
        Min = 1, Max = 10000, Default = 35, Step = 5,
        Unit = new LocalText("자", "chars"),
    };

    public static readonly DecimalSetting SttMaxSeconds = new() {
        Key = "sttMaxSeconds",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자막 한 줄 최대 표시 시간", "Max duration per subtitle cue"),
        Description = new LocalText(
            "이 시간보다 길어지면 단어 사이에서 나눠요(기본 4.5초). 단어별 시간이 없으면 글자 수에 따라 시간을 나눠요.",
            "Split at word boundaries using a 4.5-second limit by default. Without word timestamps, time is divided by text length."),
        Min = 0.1, Max = 3600, Default = 4.5, Step = 0.5,
        Unit = new LocalText("초", "s"),
    };

    public static readonly DecimalSetting SttPauseSeconds = new() {
        Key = "sttPauseSeconds",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("숨 틈(말 멈춤) 기준 시간", "Pause threshold between words"),
        Description = new LocalText(
            "말이 이만큼 멈추면 새 자막으로 넘어가요(기본 0.45초). 0초로 두면 쉬는 시간으로 나누지 않아요.",
            "Start a new cue after a pause of at least this long (0.45 seconds by default). Set to 0 to ignore pauses when splitting."),
        Min = 0, Max = 3600, Default = 0.45, Step = 0.05,
        Unit = new LocalText("초", "s"),
    };

    // ----- what one press of [Make subtitles] does -----

    public const string SubBeginning = "beginning", SubCurrent = "current";

    public static readonly ChoiceSetting SubStart = new() {
        Key = "subStart",
        Title = new LocalText("자막을 만들 때 시작할 곳", "Where to start making subtitles"),
        Description = new LocalText("이미 만든 구간은 건너뛰고 남은 부분을 채워요.", "Skips completed sections and fills in missing subtitles."),
        Default = SubBeginning,
        Choices = [
            new(SubBeginning, new LocalText("영상 처음부터 (시간순)", "From the beginning (in order)"), Lags.None),
            new(SubCurrent, new LocalText("지금 보는 곳부터", "From the current position"), Lags.None),
        ],
    };

    public const string SubAfterAuto = "auto", SubAfterKo = "ko", SubAfterEn = "en", SubAfterNone = "none";

    public static readonly ChoiceSetting SubAfterMake = new() {
        Key = "subAfterMake",
        Title = new LocalText("자막을 만들 때 번역할 언어", "Language to translate new subtitles into"),
        Description = new LocalText(
            "[자막 만들기]를 누르면 묻는 창 없이 바로 시작해요. 만들어지는 자막을 어느 말로 번역할지 여기서 정해 둬요. ‘자동’은 앱 화면이 한국어면 한국어, 다른 언어면 영어예요. 영상의 말이 이미 그 언어면 번역하지 않아요.",
            "[Generate subtitles] starts at once, without a window that asks. Choose here which language the subtitles are translated into. Auto means Korean when the app is in Korean, and English otherwise. Nothing is translated when the video is already in that language."),
        Default = SubAfterAuto,
        Choices = [
            new(SubAfterAuto, new LocalText("자동 (앱 언어에 맞춰)", "Auto (follows the app language)"), Lags.None),
            new(SubAfterKo, new LocalText("한국어로 번역", "Translate to Korean"), Lags.None),
            new(SubAfterEn, new LocalText("영어로 번역", "Translate to English"), Lags.None),
            new(SubAfterNone, new LocalText("번역 안 함", "Do not translate"), Lags.None),
        ],
    };

    public static readonly ToggleSetting SubKeepOriginal = new() {
        Key = "subKeepOriginal",
        On = Lags.None, Off = Lags.None,
        Title = new LocalText("번역 전 원문 자막 남기기", "Keep the subtitles from before translation"),
        Description = new LocalText(
            "끄면 번역이 끝난 뒤 ‘영상이름.srt’ 하나만 남아요. 켜면 원문도 ‘영상이름 (jap).srt’처럼 옆에 남아요. 번역을 다 하지 못했을 때는 꺼 두어도 원문을 남겨서, 다시 누르면 음성 인식을 또 하지 않고 이어서 해요.",
            "Off: only ‘video name.srt’ is left once the translation is done. On: the original is kept beside it, such as ‘video name (jap).srt’. If the translation could not be finished, the original is kept even when this is off, so pressing again goes on without paying for speech recognition twice."),
        Default = false,
    };

    public const string SubSizeAuto = "auto", SubSizeAdaptive = "adaptive", SubSizeFixed = "fixed";
    public static readonly ChoiceSetting SubPieceMode = new() {
        Key = "subPieceMode", Default = SubSizeAuto,
        Title = new LocalText("번역할 때 보낼 음성 길이", "Audio length for translated subtitles"),
        Description = new LocalText("자동은 앞부분을 짧게 듣고 재생 배속과 번역 속도에 맞춥니다. 분 단위로 지정할 때만 아래 값을 씁니다.",
            "Auto starts with a short clip and adapts to playback and translation speed. Only fixed mode uses the minute values below."),
        Choices = [
            new(SubSizeAuto, new LocalText("자동", "Auto"), Lags.None),
            new(SubSizeAdaptive, new LocalText("재생에 맞추기", "Adapt to playback"), Lags.None),
            new(SubSizeFixed, new LocalText("한 번에 들을 길이를 분 단위로 직접 정하기", "Set clip lengths in minutes"), Lags.None),
        ],
    };

    public static readonly NumberSetting SubOpeningSeconds = new() {
        Key = "subOpeningSeconds", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("말이 이어질 때 처음 들을 최대 길이", "Maximum opening length without a pause"),
        Description = new LocalText("첫 대사 뒤에 쉼이 있으면 그곳에서 나눕니다. 소리가 계속되면 소리가 시작된 때부터 이 길이까지만 듣습니다. 앞의 조용한 부분도 함께 보냅니다.",
            "Split at the first pause. If sound continues, listen for at most this long from its onset. Any quiet lead-in is included."),
        Min = 1, Max = 60, Default = 10, Step = 1,
        Unit = new LocalText("초", "s"),
    };

    public static readonly ToggleSetting SubReview = new() {
        Key = "subReview", On = Lags.None, Off = Lags.None, Default = true,
        Title = new LocalText("번역을 마친 뒤 전체 문맥에 맞게 교정하기", "Review the full translation in context"),
        Description = new LocalText("원문과 초벌 번역을 선택한 번역 서비스에 다시 보내므로 추가 요금이 들 수 있습니다. 이어 만들 때도 번역이 끝나면 전체를 한 번 교정합니다.",
            "Sends the original and draft to the selected translator again. Extra charges may apply. Resumed translations also get one full review."),
    };

    public static readonly NumberSetting SttFirstPieceMinutes = new() {
        Key = "sttFirstPieceMinutes",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("처음 들을 길이", "First clip in fixed mode"),
        Description = new LocalText(
            "원문만 만들거나 분 단위로 지정하면 선택한 위치부터 이만큼 먼저 듣습니다.",
            "Used for transcription without translation and for fixed-length clips."),
        Min = 1, Max = 40, Default = 10, Step = 1,
        Unit = new LocalText("분", "min"),
    };

    public static readonly NumberSetting SttPieceMinutes = new() {
        Key = "sttPieceMinutes",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("그다음부터 들을 길이", "Length of subsequent clips"),
        Description = new LocalText(
            "원문만 만들거나 분 단위로 지정할 때 씁니다. 중간부터 시작하면 끝까지 만든 뒤 앞부분도 채웁니다.",
            "Used for transcription alone or in fixed mode. Starting partway through also fills the beginning after reaching the end."),
        Min = 1, Max = 40, Default = 15, Step = 1,
        Unit = new LocalText("분", "min"),
    };

    public static readonly NumberSetting SubAtOnce = new() {
        Key = "subAtOnce",
        Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자막을 동시에 만들 영상 수", "Videos to make subtitles for at once"),
        Description = new LocalText(
            "움짤·영상 만들기와 별도로 동시에 처리할 영상 수입니다. Groq와 직접 입력한 음성 인식 서버에는 한 편씩 차례로 보냅니다.",
            "Number of videos to process separately from GIF and video creation. Groq and custom speech servers receive one video at a time."),
        Min = 1, Max = 20, Default = 3, Step = 1,
        Unit = new LocalText("편", "videos"),
    };

    public static string DefaultSttModelFor(string provider) => provider switch {
        SttOff => "",
        SttDeepgram => "nova-3",
        SttGroq => "whisper-large-v3-turbo",
        SttOpenAi => "whisper-1",
        SttCustom => "whisper-1",
        _ => "nova-3",
    };

    // ----- 계산식 수치 조정 (14개 수학 카드 상수, 기본값 = 기존 코드와 100% 동일) -----

    // ② 밝은 곳 · 어두운 곳 보정 (하이라이트 · 그림자)
    public static readonly DecimalSetting MathShadowsPos = new() {
        Key = "mathShadowsPos", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("어두운 곳 올리기 세기", "Dark-area lift strength"),
        Description = new LocalText("어두운 곳(그림자)을 양수로 올릴 때의 계수 배수예요. 기본 2는 어두운 곳 ÷ 50과 같아요.", "Multiplier when lifting shadows (positive). Default 2 equals shadows ÷ 50."),
        Min = 0.2, Max = 3, Default = 2, Step = 0.1, Digits = 2,
    };
    public static readonly DecimalSetting MathShadowsNeg = new() {
        Key = "mathShadowsNeg", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("어두운 곳 내리기 세기", "Dark-area deepen strength"),
        Description = new LocalText("어두운 곳(그림자)을 음수로 내릴 때의 계수 배수예요. 기본 1은 어두운 곳 ÷ 100과 같아요.", "Multiplier when deepening shadows (negative). Default 1 equals shadows ÷ 100."),
        Min = 0.2, Max = 1, Default = 1, Step = 0.1, Digits = 2,
    };
    public static readonly DecimalSetting MathHighlightsNeg = new() {
        Key = "mathHighlightsNeg", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("밝은 곳 내리기 세기", "Bright-area recover strength"),
        Description = new LocalText("밝은 곳(하이라이트)을 음수로 내릴 때의 계수 배수예요. 기본 2는 밝은 곳 ÷ 50과 같아요.", "Multiplier when pulling down highlights (negative). Default 2 equals highlights ÷ 50."),
        Min = 0.2, Max = 3, Default = 2, Step = 0.1, Digits = 2,
    };
    public static readonly DecimalSetting MathHighlightsPos = new() {
        Key = "mathHighlightsPos", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("밝은 곳 올리기 세기", "Bright-area lift strength"),
        Description = new LocalText("밝은 곳(하이라이트)을 양수로 올릴 때의 계수 배수예요. 기본 1은 밝은 곳 ÷ 100과 같아요.", "Multiplier when lifting highlights (positive). Default 1 equals highlights ÷ 100."),
        Min = 0.2, Max = 1, Default = 1, Step = 0.1, Digits = 2,
    };

    // ③ 생동감 · 대비 · 채도 · 선명하게
    public static readonly DecimalSetting MathVibranceSkin = new() {
        Key = "mathVibranceSkin", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("살색 보호 강도 (s)", "Skin-tone protection (s)"),
        Description = new LocalText("생동감을 올릴 때 살색 채도를 덜 키우는 비율이에요. 0이면 보호 없음, 1이면 살색을 거의 유지해요.", "How strongly skin tones are held back when raising vibrance. 0 = no protection, 1 = maximum protection."),
        Min = 0, Max = 1, Default = 0.7, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathContrastCoeff = new() {
        Key = "mathContrastCoeff", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("대비 계수", "Contrast coefficient"),
        Description = new LocalText("대비 슬라이더 1칸당 배수 변화량이에요(대비 = 1 + 값 × 계수).", "Multiplier change per contrast step (contrast = 1 + value × coeff)."),
        Min = 0.001, Max = 0.02, Default = 0.008, Step = 0.001, Digits = 3,
    };
    public static readonly DecimalSetting MathSaturationCoeff = new() {
        Key = "mathSaturationCoeff", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("채도 계수", "Saturation coefficient"),
        Description = new LocalText("채도 슬라이더 1칸당 배수 변화량이에요(채도 = 1 + 값 × 계수).", "Multiplier change per saturation step (saturation = 1 + value × coeff)."),
        Min = 0.001, Max = 0.03, Default = 0.01, Step = 0.001, Digits = 3,
    };
    public static readonly DecimalSetting MathSharpnessCoeff = new() {
        Key = "mathSharpnessCoeff", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("선명하게 계수", "Sharpness coefficient"),
        Description = new LocalText("선명하게 슬라이더 1칸당 강도 변화량이에요(선명하게 = 값 × 계수).", "Strength change per sharpness step (sharpness = value × coeff)."),
        Min = 0.002, Max = 0.06, Default = 0.02, Step = 0.002, Digits = 3,
    };

    // ④ 그래픽 카드 힘(C)과 영상 부담(L)
    public static readonly DecimalSetting MathDrawRoom = new() {
        Key = "mathDrawRoom", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("여유 비율 (Room)", "Headroom ratio (Room)"),
        Description = new LocalText("한 장면 시간 중 그래픽 카드가 쓸 목표 비율이에요. 기본 0.75(¾)로 25% 여유를 둬요.", "Target share of each frame's time used by the GPU. Default 0.75 leaves 25% headroom."),
        Min = 0.3, Max = 0.95, Default = 0.75, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathDrawLookWork = new() {
        Key = "mathDrawLookWork", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("보정 배수", "Adjustment load multiplier"),
        Description = new LocalText("밝기·색 보정을 켰을 때 영상 부담(L)에 곱하는 가중치예요.", "Load multiplier applied to L when color/brightness adjustments are active."),
        Min = 1, Max = 4, Default = 1.4, Step = 0.1, Digits = 2,
    };
    public static readonly DecimalSetting MathDrawTurnWork = new() {
        Key = "mathDrawTurnWork", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("회전 배수", "Rotation load multiplier"),
        Description = new LocalText("화면 회전 셰이더가 켜졌을 때 영상 부담(L)에 곱하는 가중치예요.", "Load multiplier applied to L when the rotation shader is active."),
        Min = 1, Max = 10, Default = 4, Step = 0.2, Digits = 2,
    };

    // ⑤ 재생 중 동적 해상도와 AIMD 회복
    public static readonly DecimalSetting MathAimdCut = new() {
        Key = "mathAimdCut", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("끊김 시 즉시 축소 비율", "Immediate cut ratio on frame drop"),
        Description = new LocalText("장면이 끊길 때 현재 해상도 비율에 곱하는 값이에요. 기본 0.71은 면적(일)을 절반으로 줄여요.", "Multiplier applied to scale on frame drops. Default 0.71 halves the GPU pixel area."),
        Min = 0.4, Max = 0.95, Default = 0.71, Step = 0.02, Digits = 2,
    };
    public static readonly DecimalSetting MathAimdQuietSecs = new() {
        Key = "mathAimdQuietSecs", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("회복 대기 시간", "Quiet wait before recovery"),
        Description = new LocalText("끊김 없이 이 시간(초)을 버틴 뒤부터 해상도를 조금씩 다시 올려요.", "Quiet seconds without drops required before scaling resolution back up."),
        Min = 0.5, Max = 30, Default = 3, Step = 0.5, Digits = 1,
        Unit = new LocalText("초", "s"),
    };
    public static readonly DecimalSetting MathAimdRise = new() {
        Key = "mathAimdRise", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("초당 회복 폭", "Recovery step per second"),
        Description = new LocalText("여유가 맞을 때 1초마다 해상도 비율을 올리는 폭이에요.", "Additive scale increase per second once the quiet wait has passed."),
        Min = 0.01, Max = 0.3, Default = 0.05, Step = 0.01, Digits = 2,
    };

    // ⑥ 놓치기 전에 미리 낮추기 — M/M/1 · RFC 6298
    public static readonly DecimalSetting MathJitterAlpha = new() {
        Key = "mathJitterAlpha", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("평균 반영 비율 (α_SRTT)", "Mean smoothing ratio (α_SRTT)"),
        Description = new LocalText("새 장면 그리는 시간(R)을 평균(SRTT)에 반영하는 비율이에요. 기본 0.125(⅛).", "Weight of each new frame draw time in SRTT. Default 0.125 (1/8)."),
        Min = 0.02, Max = 0.5, Default = 0.125, Step = 0.025, Digits = 3,
    };
    public static readonly DecimalSetting MathJitterBeta = new() {
        Key = "mathJitterBeta", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("변동 반영 비율 (β_RTTVAR)", "Variance smoothing ratio (β_RTTVAR)"),
        Description = new LocalText("평균과의 차이를 변동(RTTVAR)에 반영하는 비율이에요. 기본 0.25(¼).", "Weight of each deviation in RTTVAR. Default 0.25 (1/4)."),
        Min = 0.05, Max = 0.5, Default = 0.25, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathJitterK = new() {
        Key = "mathJitterK", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("변동 가중 배수 (K)", "Variance weight multiplier (K)"),
        Description = new LocalText("예상 최대 시간(SRTT + K·RTTVAR)에서 변동에 곱하는 배수예요. 기본 4.", "Multiplier on RTTVAR in expected peak (SRTT + K·RTTVAR). Default 4."),
        Min = 1, Max = 8, Default = 4, Step = 0.5, Digits = 2,
    };

    // ⑦ 소리 버퍼 크기 계산
    public static readonly DecimalSetting MathSoundJumpMult = new() {
        Key = "mathSoundJumpMult", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("튐 배수", "Spike multiplier"),
        Description = new LocalText("예상 그리는 시간 튐(SRTT + K·RTTVAR)에 곱해 소리 버퍼를 잡는 배수예요.", "Multiplier on the expected draw-time spike when sizing the audio buffer."),
        Min = 1, Max = 5, Default = 2, Step = 0.25, Digits = 2,
    };
    public static readonly DecimalSetting MathSoundMinSecs = new() {
        Key = "mathSoundMinSecs", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최소 소리 버퍼", "Minimum audio buffer"),
        Description = new LocalText("소리 버퍼가 이 시간(초) 아래로는 내려가지 않아요.", "Lower bound in seconds for the audio buffer."),
        Min = 0.05, Max = 1, Default = 0.2, Step = 0.05, Digits = 2,
        Unit = new LocalText("초", "s"),
    };

    // ⑧ 재생바 · 앨범 스크롤 예측 — α-β 필터
    public static readonly DecimalSetting MathLeadAlpha = new() {
        Key = "mathLeadAlpha", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("위치 반영 (α)", "Position gain (α)"),
        Description = new LocalText("새 입력 위치를 얼마나 빠르게 따를지 정해요. 속도 반영 β = α² ÷ (2 − α)가 자동으로 맞춰져요.", "How quickly the filter follows new input positions; velocity gain β = α² ÷ (2 − α) updates automatically."),
        Min = 0.1, Max = 0.95, Default = 0.6, Step = 0.05, Digits = 2,
    };
    public static readonly NumberSetting MathLeadStillMs = new() {
        Key = "mathLeadStillMs", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("멈춤 판정 시간", "Still timeout"),
        Description = new LocalText("이 시간(ms) 넘게 입력이 없으면 멈춘 것으로 보고 미리 읽기 예측을 중단해요.", "Stops predicting ahead after this many milliseconds with no movement."),
        Min = 50, Max = 1000, Default = 150, Step = 25,
        Unit = new LocalText("ms", "ms"),
    };

    // ⑨ 남은 메모리 추세 예측 — 홀트(Holt) 평활
    public static readonly DecimalSetting MathHoltAlpha = new() {
        Key = "mathHoltAlpha", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("수준 반영 (α)", "Level smoothing (α)"),
        Description = new LocalText("매초 남은 메모리 측정값을 현재 수준(L)에 반영하는 비율이에요.", "Weight of each second's free-memory sample in the smoothed level (L)."),
        Min = 0.05, Max = 0.95, Default = 0.5, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathHoltBeta = new() {
        Key = "mathHoltBeta", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("추세 반영 (β)", "Trend smoothing (β)"),
        Description = new LocalText("메모리 변화 속도를 추세(b)에 반영하는 비율이에요.", "Weight of level changes in the smoothed trend (b)."),
        Min = 0.05, Max = 0.95, Default = 0.3, Step = 0.05, Digits = 2,
    };
    public static readonly NumberSetting MathHoltMaxMb = new() {
        Key = "mathHoltMaxMb", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최대 보호 용량", "Maximum held memory"),
        Description = new LocalText("재생 중인 영상 메모리를 보호할 때 잡을 수 있는 최대 용량(MB)이에요.", "Upper limit in MB on the minimum working set held for playing videos."),
        Min = 256, Max = 8192, Default = 2048, Step = 256,
        Unit = new LocalText("MB", "MB"),
    };

    // ⑩ 하드 기다림 · 깨우기 학습 — RFC 6298
    public static readonly DecimalSetting MathDriveK = new() {
        Key = "mathDriveK", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("변동 가중 배수 (K)", "Variance weight multiplier (K)"),
        Description = new LocalText("드라이브별 미리 읽을 시간(SRTT + K·RTTVAR)에서 변동에 곱하는 배수예요.", "Multiplier on RTTVAR in learned drive read-ahead time (SRTT + K·RTTVAR)."),
        Min = 1, Max = 8, Default = 4, Step = 0.5, Digits = 2,
    };
    public static readonly DecimalSetting MathDriveWakeMult = new() {
        Key = "mathDriveWakeMult", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("일시정지 깨우기 배수", "Paused wake-time multiplier"),
        Description = new LocalText("일시정지 중 미리 읽을 시간을 정할 때 하드 깨우기 시간에 곱하는 배수예요.", "Multiplier applied to learned drive wake time when reading ahead while paused."),
        Min = 1, Max = 5, Default = 2, Step = 0.25, Digits = 2,
    };
    public static readonly DecimalSetting MathDriveWakeDecay = new() {
        Key = "mathDriveWakeDecay", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("깨우기 감소 비율", "Wake-time decay ratio"),
        Description = new LocalText("1분 이상 쉰 뒤 더 빨리 깨어났을 때 기억해 둔 깨우기 시간을 줄이는 비율이에요. 기본 0.125(⅛).", "Fraction by which remembered wake time decreases after a faster wake from a 1+ minute rest. Default 0.125 (1/8)."),
        Min = 0.02, Max = 0.5, Default = 0.125, Step = 0.025, Digits = 3,
    };

    // ⑪ 큰 옮기기 하드 식히기 — 뉴턴 냉각 식
    public static readonly NumberSetting MathCoolRoomTemp = new() {
        Key = "mathCoolRoomTemp", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("기준 방 온도", "Reference room temperature"),
        Description = new LocalText("뉴턴 냉각 식에서 주변 공기 온도로 쓰는 값(°C)이에요.", "Ambient room temperature (°C) used in Newton's law of cooling."),
        Min = 10, Max = 35, Default = 25, Step = 1,
        Unit = new LocalText("°C", "°C"),
    };
    public static readonly NumberSetting MathCoolEqTemp = new() {
        Key = "mathCoolEqTemp", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("연속 부하 평형 온도", "Sustained load equilibrium temp"),
        Description = new LocalText("센서가 없는 USB 하드에서 연속 전송 시 수렴하는 어림 최고 온도(°C)예요.", "Estimated equilibrium temperature (°C) under sustained I/O for drives without a sensor."),
        Min = 45, Max = 80, Default = 60, Step = 1,
        Unit = new LocalText("°C", "°C"),
    };
    public static readonly DecimalSetting MathCoolBaseGbMin = new() {
        Key = "mathCoolBaseGbMin", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("전송량 기준 속도", "Transfer volume baseline"),
        Description = new LocalText("전송한 용량을 가열 유효 시간으로 환산할 때 기준이 되는 속도(GB/분)예요.", "Baseline transfer rate (GB/min) used to convert transferred bytes into effective heating time."),
        Min = 1, Max = 30, Default = 6, Step = 0.5, Digits = 1,
        Unit = new LocalText("GB/분", "GB/min"),
    };

    // ⑫ 재생바 미리보기 메모리 계산 · 근접도·최신성 교체
    public static readonly NumberSetting MathSeekPreviewsKept = new() {
        Key = "mathSeekPreviewsKept", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최대 보관 장 수", "Max cached preview frames"),
        Description = new LocalText("재생바 위에 마우스를 올렸을 때 띄우는 미리보기 그림을 메모리에 최대 몇 장까지 보관할지 정해요.", "Maximum number of seek-bar preview thumbnails kept in memory."),
        Min = 8, Max = 200, Default = SeekPreviewsKept, Step = 8,
        Unit = new LocalText("장", " frames"),
    };
    public static readonly DecimalSetting MathPreviewDistRatio = new() {
        Key = "mathPreviewDistRatio", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("근접도 거리 비율 (r)", "Proximity distance ratio (r)"),
        Description = new LocalText("영상 전체 길이 대비 현재 마우스 위치 주변 몇 % 범위를 가까운 장면으로 우선 남길지 정해요.", "Fraction of video duration around the cursor treated as nearby when keeping preview frames."),
        Min = 0.02, Max = 0.50, Default = 0.10, Step = 0.02, Digits = 2,
    };
    public static readonly DecimalSetting MathPreviewRecencyWeight = new() {
        Key = "mathPreviewRecencyWeight", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최근 확인 가중치 (w_r)", "Recency weight (w_r)"),
        Description = new LocalText("최근에 확인한 미리보기 장면을 멀리 떨어져 있어도 얼마나 더 오래 남길지 정해요.", "Weight given to recently viewed preview frames compared to cursor proximity."),
        Min = 0.0, Max = 2.0, Default = 0.8, Step = 0.1, Digits = 1,
    };

    // ⑬ 비슷한 사진 지문(pHash · 2D DCT)과 해밍 거리
    public static readonly NumberSetting MathSimilarStrict = new() {
        Key = "mathSimilarStrict", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("엄격 기준 해밍 거리", "Strict Hamming threshold"),
        Description = new LocalText("비슷한 사진 ‘엄격’ 단계에서 허용하는 최대 지문 비트 차이예요.", "Maximum 64-bit pHash difference allowed in 'Strict' mode."),
        Min = 0, Max = 16, Default = 2, Step = 1,
    };
    public static readonly NumberSetting MathSimilarNormal = new() {
        Key = "mathSimilarNormal", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("보통 기준 해밍 거리", "Normal Hamming threshold"),
        Description = new LocalText("비슷한 사진 ‘보통’ 단계에서 허용하는 최대 지문 비트 차이예요.", "Maximum 64-bit pHash difference allowed in 'Normal' mode."),
        Min = 0, Max = 20, Default = 4, Step = 1,
    };
    public static readonly NumberSetting MathSimilarLoose = new() {
        Key = "mathSimilarLoose", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("느슨 기준 해밍 거리", "Loose Hamming threshold"),
        Description = new LocalText("비슷한 사진 ‘느슨’ 단계에서 허용하는 최대 지문 비트 차이예요.", "Maximum 64-bit pHash difference allowed in 'Loose' mode."),
        Min = 0, Max = 24, Default = 6, Step = 1,
    };
    public static readonly DecimalSetting MathSimilarFlatStd = new() {
        Key = "mathSimilarFlatStd", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("단색 판정 표준편차 기준", "Flat-image std-dev threshold"),
        Description = new LocalText("32×32 밝기 표준편차가 이 값보다 작으면 단색(평탄함)으로 보고 비슷한 사진 묶음에서 빼요.", "Images with 32×32 luminance std dev below this value are marked flat and excluded from near-duplicate grouping."),
        Min = 1, Max = 20, Default = 6, Step = 0.5, Digits = 1,
    };

    // ⑭ 얼굴 닮은 정도 — 코사인 유사도 · YuNet
    public static readonly DecimalSetting MathFaceMinScore = new() {
        Key = "mathFaceMinScore", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("얼굴 검출 최소 신뢰도", "Minimum face detection score"),
        Description = new LocalText("YuNet 얼굴 검출 점수가 이 값 이상일 때만 얼굴로 인정해요.", "Minimum YuNet confidence score required to accept a detected face."),
        Min = 0.3, Max = 0.99, Default = 0.8, Step = 0.02, Digits = 2,
    };
    public static readonly DecimalSetting MathFaceOverlap = new() {
        Key = "mathFaceOverlap", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("중복 제거 겹침(IoU) 기준", "NMS overlap (IoU) threshold"),
        Description = new LocalText("두 얼굴 네모가 이 비율 넘게 겹치면 같은 얼굴의 중복 검출로 보고 하나만 남겨요.", "Boxes overlapping by more than this IoU ratio are merged as duplicates."),
        Min = 0.1, Max = 0.8, Default = 0.3, Step = 0.05, Digits = 2,
    };
    public static readonly NumberSetting MathFaceMinPx = new() {
        Key = "mathFaceMinPx", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최소 얼굴 크기", "Minimum face size"),
        Description = new LocalText("가로·세로 중 작은 쪽이 이 크기(px)보다 작은 얼굴은 건너뛰어요.", "Detected faces smaller than this many pixels on the shorter side are skipped."),
        Min = 8, Max = 128, Default = 24, Step = 4,
        Unit = new LocalText("px", "px"),
    };
    public static readonly DecimalSetting MathFaceLikeness = new() {
        Key = "mathFaceLikeness", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("같은 사람 묶기 코사인 유사도 기준", "Same-person cosine similarity threshold"),
        Description = new LocalText("두 얼굴의 128차원 벡터 코사인 유사도가 이 값 이상이면 같은 사람으로 묶어요.", "Minimum 128-D cosine similarity required to group two faces as the same person."),
        Min = 0.15, Max = 0.85, Default = 0.36, Step = 0.02, Digits = 2,
    };

    // ⑮ 내용 파악 자동 썸네일 장면 점수·상반신 구도
    public static readonly DecimalSetting MathAutoWeightFace = new() {
        Key = "mathAutoWeightFace", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("얼굴 가중치", "Face score weight"),
        Description = new LocalText("얼굴이 잡힌 장면의 최종 점수에서 얼굴 점수가 차지하는 비중이에요.", "Weight of face score when a face is detected in a candidate frame."),
        Min = 0, Max = 1, Default = 0.55, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathAutoWeightSharp = new() {
        Key = "mathAutoWeightSharp", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("선명도 가중치", "Sharpness score weight"),
        Description = new LocalText("최종 점수에서 라플라시안 선명도 점수가 차지하는 비중이에요.", "Weight of Laplacian sharpness score in candidate frame ranking."),
        Min = 0, Max = 1, Default = 0.3, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathAutoWeightBright = new() {
        Key = "mathAutoWeightBright", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("밝기 가중치", "Brightness score weight"),
        Description = new LocalText("최종 점수에서 밝기 적정성 점수가 차지하는 비중이에요.", "Weight of brightness suitability score in candidate frame ranking."),
        Min = 0, Max = 1, Default = 0.15, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathAutoHeadMargin = new() {
        Key = "mathAutoHeadMargin", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("머리 위 여백 배수", "Headroom margin multiplier"),
        Description = new LocalText("얼굴 위쪽으로 얼굴 높이의 몇 배만큼 여백을 둘지 정해요.", "Headroom above the face as a multiple of face height."),
        Min = 0.1, Max = 2, Default = 0.6, Step = 0.05, Digits = 2,
    };
    public static readonly NumberSetting MathAutoRangeStart = new() {
        Key = "mathAutoRangeStart", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("탐색 시작 %", "Search range start %"),
        Description = new LocalText("오프닝을 피하기 위해 영상 전체 길이의 몇 % 지점부터 후보 장면을 찾을지 정해요.", "Start percentage of video duration for candidate scene sampling (avoids intros)."),
        Min = 0, Max = 40, Default = 10, Step = 5,
        Unit = Texts.Percent,
    };
    public static readonly NumberSetting MathAutoRangeEnd = new() {
        Key = "mathAutoRangeEnd", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("탐색 끝 %", "Search range end %"),
        Description = new LocalText("엔딩을 피하기 위해 영상 전체 길이의 몇 % 지점까지 후보 장면을 찾을지 정해요.", "End percentage of video duration for candidate scene sampling (avoids outros)."),
        Min = 60, Max = 100, Default = 90, Step = 5,
        Unit = Texts.Percent,
    };
    public static readonly NumberSetting MathAutoKeyWidth = new() {
        Key = "mathAutoKeyWidth", Lag = Lags.None, Heavier = Heavier.Bigger,
        Title = new LocalText("작은 그림 가로", "Small picture width"),
        Description = new LocalText("장면을 나누고 빈 장면을 뺄 때 영상에서 받는 작은 그림의 가로 크기예요. 중요한 곳 따라 자르기도 이 크기에서 계산해요.", "The width of the small pictures read from a video to split it into scenes and leave out blank ones. Where to cut is worked out at this size too."),
        Min = 64, Max = 320, Default = 160, Step = 16,
        Unit = new LocalText("px", "px"),
    };
    public static readonly NumberSetting MathAutoKeyMin = new() {
        Key = "mathAutoKeyMin", Lag = Lags.None, Heavier = Heavier.Bigger,
        Title = new LocalText("작은 그림 최소 장 수", "Fewest small pictures"),
        Description = new LocalText("키프레임이 이보다 적은 영상은 고르게 뽑은 장면으로 이만큼 채워요.", "A video with fewer keyframes than this is filled up to it with evenly spread scenes."),
        Min = 8, Max = 60, Default = 24, Step = 2,
        Unit = new LocalText("장", " pictures"),
    };
    public static readonly NumberSetting MathAutoKeyMax = new() {
        Key = "mathAutoKeyMax", Lag = Lags.None, Heavier = Heavier.Bigger,
        Title = new LocalText("작은 그림 최대 장 수", "Most small pictures"),
        Description = new LocalText("키프레임이 이보다 많은 긴 영상은 고르게 솎아서 이만큼까지만 받아요.", "A long video with more keyframes than this is thinned evenly to this many."),
        Min = 60, Max = 1000, Default = 300, Step = 20,
        Unit = new LocalText("장", " pictures"),
    };
    public static readonly DecimalSetting MathAutoSceneCut = new() {
        Key = "mathAutoSceneCut", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("장면이 바뀐 것으로 볼 색 차이", "Color difference that starts a new scene"),
        Description = new LocalText("앞뒤 그림의 색 분포 차이 d(0 같음 – 1 완전히 다름)가 이보다 크면 새 장면으로 봐요. 낮추면 장면을 더 잘게 나눠요.", "When the color distributions of two pictures in a row differ by more than this (d: 0 the same – 1 nothing alike), a new scene starts. Lower splits into more scenes."),
        Min = 0.1, Max = 0.8, Default = 0.35, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathAutoSceneAlpha = new() {
        Key = "mathAutoSceneAlpha", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("장면 몫 지수 α", "Scene share exponent α"),
        Description = new LocalText("점수에 곱하는 장면 몫 w^α의 α예요. 0이면 장면 길이를 안 보고, 클수록 오래 나오는 장면을 더 골라요.", "The α of the scene share w^α the score is multiplied by. 0 ignores how long a scene is; higher prefers scenes that last longer."),
        Min = 0, Max = 2, Default = 0.5, Step = 0.1, Digits = 2,
    };
    public static readonly DecimalSetting MathAutoMmrLambda = new() {
        Key = "mathAutoMmrLambda", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("서로 다른 장면 λ", "Different scenes λ"),
        Description = new LocalText("2장 이상 만들 때 이미 고른 장면과 비슷한 장면에서 빼는 점수의 크기예요. 0이면 비슷해도 점수만 봐요.", "With two or more, how much is taken off a scene that looks like one chosen already. 0 looks at the score only."),
        Min = 0, Max = 1.5, Default = 0.5, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathAutoBlankEntropy = new() {
        Key = "mathAutoBlankEntropy", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("빈 장면 기준 H", "Blank scene limit H"),
        Description = new LocalText("장면 색의 고르기 H(0 한 가지 색 – 6 64가지 색이 고르게)가 이보다 작으면 검은 화면·흰 화면 같은 빈 장면으로 보고 빼요.", "A scene whose color spread H (0 one color – 6 all 64 colors evenly) is below this is taken as blank, such as a black or white screen, and left out."),
        Min = 0, Max = 5, Default = 2, Step = 0.25, Digits = 2,
    };
    public static readonly NumberSetting MathAutoScenesScored = new() {
        Key = "mathAutoScenesScored", Lag = Lags.None, Heavier = Heavier.Bigger,
        Title = new LocalText("자세히 볼 장면 수", "Scenes looked at closely"),
        Description = new LocalText("오래 나오는 장면부터 이만큼 골라 얼굴·선명도·밝기 점수를 매겨요(만들 장 수보다 하나 이상 많게).", "This many scenes, the longest first, get a face, sharpness and brightness score (at least one more than the thumbnails to make)."),
        Min = 2, Max = 16, Default = 6, Step = 1,
        Unit = new LocalText("개", " scenes"),
    };
    public static readonly NumberSetting MathAutoFramesPerScene = new() {
        Key = "mathAutoFramesPerScene", Lag = Lags.None, Heavier = Heavier.Bigger,
        Title = new LocalText("장면마다 다시 받을 장 수", "Pictures per scene"),
        Description = new LocalText("자세히 볼 장면마다 이만큼을 영상 크기로 다시 받아 점수를 매겨요.", "For each scene looked at closely, this many pictures are read again at the video's size and scored."),
        Min = 1, Max = 4, Default = 2, Step = 1,
        Unit = new LocalText("장", " pictures"),
    };
    public static readonly DecimalSetting MathAutoLeadBonus = new() {
        Key = "mathAutoLeadBonus", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("주인공 점수", "Main person bonus"),
        Description = new LocalText("가장 자주 나오는 사람(얼굴 기록에서 이름을 붙인 사람이 있으면 그 사람)이 든 장면에 더하는 점수예요.", "Added to a scene with the person seen most often (a person you named in the face records first)."),
        Min = 0, Max = 0.5, Default = 0.15, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathAutoSalFace = new() {
        Key = "mathAutoSalFace", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자르기: 얼굴 비중", "Cutting: face weight"),
        Description = new LocalText("어디를 남길지 정하는 중요도에서 얼굴이 차지하는 비중이에요.", "The share of faces in the importance that decides where to cut."),
        Min = 0, Max = 1, Default = 0.5, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathAutoSalMotion = new() {
        Key = "mathAutoSalMotion", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자르기: 움직임 비중", "Cutting: motion weight"),
        Description = new LocalText("어디를 남길지 정하는 중요도에서 움직이는 곳이 차지하는 비중이에요.", "The share of what moves in the importance that decides where to cut."),
        Min = 0, Max = 1, Default = 0.3, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathAutoSalEdge = new() {
        Key = "mathAutoSalEdge", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자르기: 윤곽 비중", "Cutting: outline weight"),
        Description = new LocalText("어디를 남길지 정하는 중요도에서 윤곽(밝기가 크게 바뀌는 곳)이 차지하는 비중이에요.", "The share of outlines (where the brightness changes sharply) in the importance that decides where to cut."),
        Min = 0, Max = 1, Default = 0.2, Step = 0.05, Digits = 2,
    };
    public static readonly NumberSetting MathAutoMotionGapMs = new() {
        Key = "mathAutoMotionGapMs", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("움직임 비교 간격", "Motion compared over"),
        Description = new LocalText("고른 장면과 이만큼 뒤의 장면을 견주어 움직이는 곳을 찾아요.", "The chosen scene is compared with the one this long after it to find what moves."),
        Min = 40, Max = 1000, Default = 200, Step = 20,
        Unit = new LocalText("ms", "ms"),
    };

    // ⑯ 썸네일 캐시 교체 — GDSF
    public static readonly DecimalSetting MathGdsfAlpha = new() {
        Key = "mathGdsfAlpha", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("자주 봄 지수 (α)", "Frequency exponent (α)"),
        Description = new LocalText("자주 본 썸네일에 얼마나 큰 점수를 줄지 정해요. 0이면 최근성·크기만 보고, 클수록 자주 본 썸네일이 오래 남아요.", "Exponent on access count in GDSF priority. 0 ignores frequency; higher values keep frequently viewed thumbnails longer."),
        Min = 0.0, Max = 2.0, Default = 1.0, Step = 0.1, Digits = 2,
    };
    public static readonly DecimalSetting MathGdsfBeta = new() {
        Key = "mathGdsfBeta", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("크기 페널티 지수 (β)", "Size penalty exponent (β)"),
        Description = new LocalText("용량이 큰 썸네일보다 작은 썸네일을 얼마나 더 오래 남길지 정해요. 0이면 크기를 따지지 않아요.", "Exponent on thumbnail size (KB) in GDSF priority. Higher values favor keeping more smaller thumbnails."),
        Min = 0.0, Max = 2.0, Default = 1.0, Step = 0.1, Digits = 2,
    };

    // ⑰ 적응형 썸네일 RAM 캐시 한도
    public static readonly NumberSetting MathTileRamMinMb = new() {
        Key = "mathTileRamMinMb", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최소 메모리 한도 (M_min)", "Minimum RAM limit (M_min)"),
        Description = new LocalText("컴퓨터 여유 메모리가 1GB 이하일 때도 썸네일 캐시로 최소한 유지할 메모리(MB)예요.", "Minimum RAM (MB) kept for the thumbnail cache even when free system memory is 1 GB or less."),
        Min = 32, Max = 256, Default = 64, Step = 16,
        Unit = new LocalText("MB", " MB"),
    };
    public static readonly NumberSetting MathTileRamMaxMb = new() {
        Key = "mathTileRamMaxMb", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최대 메모리 한도 (M_max)", "Maximum RAM limit (M_max)"),
        Description = new LocalText("여유 메모리가 4GB 이상으로 넉넉할 때 썸네일 캐시로 쓸 수 있는 최대 메모리(MB)예요.", "Maximum RAM (MB) allowed for the thumbnail cache when free system memory is 4 GB or more."),
        Min = 128, Max = 1024, Default = 384, Step = 32,
        Unit = new LocalText("MB", " MB"),
    };
    public static readonly DecimalSetting MathTileRamPlayYield = new() {
        Key = "mathTileRamPlayYield", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("영상 재생 중 양보 비율 (k_play)", "Playback yield factor (k_play)"),
        Description = new LocalText("뷰어창에서 영상을 트는 동안 썸네일 메모리 한도에 곱하는 비율이에요. 낮을수록 영상 쪽에 메모리를 더 양보해요.", "Multiplier applied to the thumbnail RAM limit while a video is playing, yielding memory to playback."),
        Min = 0.25, Max = 1.0, Default = 0.5, Step = 0.05, Digits = 2,
    };

    // ⑱ 다중 창 GPU 가중 공정 배분 (워터필링)
    public static readonly DecimalSetting MathGpuFocusWeight = new() {
        Key = "mathGpuFocusWeight", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최근 클릭 창 가중치 (W_focus)", "Focused window weight (W_focus)"),
        Description = new LocalText("영상을 여러 창에 틀 때 마지막으로 누른 창에 그래픽 카드 여유를 몇 배 우선 배분할지 정해요.", "Priority weight multiplier given to the most recently clicked video window when sharing GPU capacity."),
        Min = 1.0, Max = 5.0, Default = 2.0, Step = 0.2, Digits = 1,
    };
    public static readonly DecimalSetting MathGpuAudioBoost = new() {
        Key = "mathGpuAudioBoost", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("소리 켠 창 가중치 (W_audio)", "Audible window boost (W_audio)"),
        Description = new LocalText("소리가 켜진 영상 창에 그래픽 카드 여유를 추가로 몇 배 더 배분할지 정해요.", "Additional priority weight multiplier for video windows with audio unmuted."),
        Min = 1.0, Max = 2.0, Default = 1.3, Step = 0.1, Digits = 1,
    };

    // ⑲ 다중 창 리드어헤드 메모리 워터필링 배분
    public static readonly NumberSetting MathReadAheadFreeShare = new() {
        Key = "mathReadAheadFreeShare", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("여유 메모리 나눔 수 (FreeShare)", "Free memory divisor (FreeShare)"),
        Description = new LocalText("전체 뷰어창의 미리 읽기 메모리 합을 컴퓨터 여유 메모리의 1/N 이내로 제한할 때의 N 값이에요.", "Divisor limiting total read-ahead memory across all viewer windows to 1/N of free system memory."),
        Min = 4, Max = 16, Default = 8, Step = 1,
    };
    public static readonly DecimalSetting MathReadAheadFocusBoost = new() {
        Key = "mathReadAheadFocusBoost", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("활성 창 우선 배수 (W_focus)", "Active window boost (W_focus)"),
        Description = new LocalText("여러 뷰어창이 미리 읽기 메모리를 나눌 때 현재 보고 있는 창에 부여하는 우선 배수예요.", "Priority multiplier for the currently active viewer window when dividing read-ahead memory."),
        Min = 1.0, Max = 3.0, Default = 1.5, Step = 0.1, Digits = 1,
    };

    // ⑳ 드라이브별 동시 읽기 개수 자동 학습
    public static readonly NumberSetting MathDiskConcMaxHdd = new() {
        Key = "mathDiskConcMaxHdd", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("HDD·외장 최대 동시 읽기 (N_max_hdd)", "Max HDD/external concurrency (N_max_hdd)"),
        Description = new LocalText("회전식 하드나 외장하드에서 자동 학습이 올릴 수 있는 최대 동시 읽기 개수예요.", "Maximum concurrent reads learned automatically on spinning HDDs and external drives."),
        Min = 1, Max = 6, Default = 3, Step = 1,
    };
    public static readonly NumberSetting MathDiskConcMaxSsd = new() {
        Key = "mathDiskConcMaxSsd", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("SSD 최대 동시 읽기 (N_max_ssd)", "Max SSD concurrency (N_max_ssd)"),
        Description = new LocalText("SSD에서 자동 학습이 올릴 수 있는 최대 동시 읽기 개수예요.", "Maximum concurrent reads learned automatically on SSDs."),
        Min = 2, Max = 12, Default = 6, Step = 1,
    };
    public static readonly DecimalSetting MathDiskConcMinGain = new() {
        Key = "mathDiskConcMinGain", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최소 처리량 개선 비율 (MinGain)", "Minimum throughput gain (MinGain)"),
        Description = new LocalText("동시 읽기 개수를 하나 늘렸을 때 처리량이 이 비율 이상 빨라져야 유지하거나 더 늘려요.", "Minimum relative throughput improvement required to keep or raise concurrency by one."),
        Min = 0.02, Max = 0.25, Default = 0.08, Step = 0.01, Digits = 2,
    };

    // ㉑ 외장하드 절전 직전 다음 영상 선제 읽기
    public static readonly DecimalSetting MathSleepPreloadRatio = new() {
        Key = "mathSleepPreloadRatio", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("절전 직전 읽기 시점 비율 (r_sleep)", "Pre-sleep preload ratio (r_sleep)"),
        Description = new LocalText("학습된 드라이브 절전 예상 시간의 이 비율에 도달하면 다음 영상 앞부분을 딱 한 번만 미리 읽어요.", "Fraction of the learned drive sleep time at which the next video head is preloaded once."),
        Min = 0.50, Max = 0.95, Default = 0.80, Step = 0.05, Digits = 2,
    };
    public static readonly NumberSetting MathNextVideoPreloadMb = new() {
        Key = "mathNextVideoPreloadMb", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("다음 영상 선제 읽기 크기 (MB)", "Next video preload size (MB)"),
        Description = new LocalText("외장하드가 잠들기 직전이나 현재 영상 종료 15초 전에 다음 영상 앞부분을 운영체제 캐시에 읽어 둘 크기예요. 0이면 끄고 읽지 않아요.", "Amount (MB) of the next video's head read once into the OS file cache before drive sleep or 15 s before end. 0 disables it."),
        Min = 0, Max = 64, Default = 16, Step = 4,
        Unit = new LocalText("MB", " MB"),
    };

    // ㉒ 영상 재생 중 백그라운드 인코딩 PI 폐루프 CPU 상한 제어
    public static readonly NumberSetting MathMakeCpuTargetMargin = new() {
        Key = "mathMakeCpuTargetMargin", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("목표 CPU 여유분 (U_margin)", "Target CPU margin (U_margin)"),
        Description = new LocalText("전체 CPU 사용률이 '쉬기 기준'보다 이 여유분만큼 아래에 머물도록 백그라운드 인코딩 상한을 연속 조절해요.", "Headroom kept below the busy-CPU limit when the PI controller adjusts background encoding CPU cap."),
        Min = 5, Max = 25, Default = 10, Step = 1,
        Unit = new LocalText("%", "%"),
    };
    public static readonly DecimalSetting MathMakePiKp = new() {
        Key = "mathMakePiKp", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("비례 이득 (K_p)", "Proportional gain (K_p)"),
        Description = new LocalText("현재 CPU 여유 오차에 얼마나 빠르게 반응해 인코딩 CPU 상한을 올리거나 내릴지 정해요.", "How quickly the background encoding CPU cap responds to the current CPU headroom error."),
        Min = 0.1, Max = 1.0, Default = 0.4, Step = 0.05, Digits = 2,
    };
    public static readonly DecimalSetting MathMakePiKi = new() {
        Key = "mathMakePiKi", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("적분 이득 (K_i)", "Integral gain (K_i)"),
        Description = new LocalText("지속되는 CPU 여유 오차를 누적해 상한을 목표점에 안착시키는 세기예요. 0이면 비례 제어만 써요.", "Weight on accumulated CPU headroom error to settle steady-state cap. 0 uses proportional control only."),
        Min = 0.0, Max = 0.5, Default = 0.1, Step = 0.05, Digits = 2,
    };

    // ㉓ 검색 결과 관련도 + 지수 반감기 최신성 가중
    public static readonly NumberSetting MathSearchHalfLifeDays = new() {
        Key = "mathSearchHalfLifeDays", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최신성 반감기 (H)", "Recency half-life (H)"),
        Description = new LocalText("검색 관련도 점수에서 최근 파일 보너스가 절반으로 줄어드는 기간(일)이에요.", "Days after which the recency bonus in search relevance drops to half."),
        Min = 1, Max = 365, Default = 30, Step = 1,
        Unit = new LocalText("일", " days"),
    };
    public static readonly DecimalSetting MathSearchRecencyWeight = new() {
        Key = "mathSearchRecencyWeight", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최신성 가중치 (w_recency)", "Recency weight (w_recency)"),
        Description = new LocalText("관련도순 정렬에서 최근 수정한 파일에 최대 몇 배의 추가 점수를 더할지 정해요. 0이면 이름·태그 일치도만 봐요.", "Maximum extra recency multiplier in relevance sort. 0 ranks purely by name and tag match."),
        Min = 0.0, Max = 2.0, Default = 0.5, Step = 0.1, Digits = 2,
    };

    // ㉔ 동영상 글자 지우기 — 앞뒤 장면 배경 복원 (시간축 중앙값)
    public static readonly NumberSetting MathVideoEraseWindow = new() {
        Key = "mathVideoEraseWindow", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("탐색 반경 프레임 수 (R)", "Temporal search radius (R)"),
        Description = new LocalText("고정된 글자·워터마크 뒤의 배경을 복원할 때 현재 장면의 앞뒤로 몇 장면을 함께 볼지 정해요. 값이 클수록 천천히 움직이는 배경에 유리해요.", "How many frames before and after the current frame are sampled to compute the temporal median background. Higher values help slower camera motion."),
        Min = 3, Max = 60, Default = 15, Step = 1,
        Unit = new LocalText("장면", " frames"),
    };
    public static readonly NumberSetting MathVideoEraseFeather = new() {
        Key = "mathVideoEraseFeather", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("경계 부드러움 (F)", "Edge feathering (F)"),
        Description = new LocalText("복원한 영역과 원본 화면의 경계를 몇 픽셀에 걸쳐 코사인 곡선으로 부드럽게 섞을지 정해요. 0이면 경계를 그대로 붙여요.", "Width in pixels over which the restored region blends smoothly into the original video using a cosine curve. 0 disables blending."),
        Min = 0, Max = 24, Default = 6, Step = 1,
        Unit = new LocalText("px", " px"),
    };

    // ㉕ 가장 선명한 장면 찾기 — 라플라시안 분산 · 앞뒤 탐색 범위
    public static readonly DecimalSetting MathSharpSearchRadius = new() {
        Key = "mathSharpSearchRadius", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("앞뒤 탐색 범위 (r)", "Search radius around timestamp (r)"),
        Description = new LocalText("현재 시점의 앞뒤 몇 초 안에서 가장 또렷한 장면을 찾을지 정해요.", "Seconds before and after the current timestamp searched to find the sharpest frame."),
        Min = 0.1, Max = 3.0, Default = 0.5, Step = 0.1, Digits = 1,
        Unit = new LocalText("초", " s"),
    };
    public static readonly NumberSetting MathSharpMaxSamples = new() {
        Key = "mathSharpMaxSamples", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("표본 장면 수 (N)", "Sampled frames (N)"),
        Description = new LocalText("탐색 구간 안에서 선명도를 비교할 최대 장면 수예요. 많을수록 세밀하지만 조금 더 걸려요.", "Maximum number of frames sampled across the search window for sharpness scoring."),
        Min = 5, Max = 45, Default = 15, Step = 1,
        Unit = new LocalText("장", " frames"),
    };

    // ㉖ 여러 장면 겹쳐 깨끗한 한 장 — 미세 흔들림 정렬 · 잔상 방지 가중 합성
    public static readonly NumberSetting MathSharpStackCount = new() {
        Key = "mathSharpStackCount", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("기본 겹칠 장면 수 (K)", "Default frames to stack (K)"),
        Description = new LocalText("노이즈를 줄일 때 기준 시점 앞뒤에서 기본으로 몇 장을 겹칠지 정해요. 창에서 바로 바꿀 수도 있어요.", "Default number of neighboring frames stacked to reduce noise. Can also be changed directly in the window."),
        Min = 3, Max = 25, Default = 7, Step = 1,
        Unit = new LocalText("장", " frames"),
    };
    public static readonly NumberSetting MathSharpGhostThreshold = new() {
        Key = "mathSharpGhostThreshold", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("잔상 방지 차이 기준 (τ)", "Ghost rejection threshold (τ)"),
        Description = new LocalText("기준 장면과 색 차이가 이 값(0–255) 이상 벌어지면 움직이는 물체로 보고 겹치지 않아 잔상을 막아요.", "Channel-mean color difference (0–255) above which a pixel is treated as motion and excluded from stacking to prevent ghosting."),
        Min = 5, Max = 80, Default = 22, Step = 1,
    };
    public static readonly NumberSetting MathSharpAlignRadius = new() {
        Key = "mathSharpAlignRadius", Lag = Lags.None, Heavier = Heavier.Neither,
        Title = new LocalText("최대 정렬 반경 (R_align)", "Max alignment radius (R_align)"),
        Description = new LocalText("겹치기 전에 손떨림·미세 흔들림을 상하좌우 최대 몇 픽셀까지 맞출지 정해요. 0이면 정렬 없이 바로 겹쳐요.", "Maximum pixel shift in X/Y searched when aligning minor camera shake before stacking. 0 disables alignment."),
        Min = 0, Max = 24, Default = 8, Step = 1,
        Unit = new LocalText("px", " px"),
    };

    /// <summary>Every setting, in the order the options show them (chapter by chapter).</summary>
    public static readonly IReadOnlyList<SettingDef> All = [
        DropAcross, ExplorerMenuStyle, FoldersBelow, TileNames, TileMark, TileShape, FillTiles, WideTiles, FillGaps, GapLook, GapDateUnit, ShuffleTogether, TogetherDeep, ResumeOn, ResumePlaces, RecentOn, RecentCount, TileCacheMb, PremakeTiles, LeadScroll, WakeOnHover, WakeHoverSeconds,
        MakeWhen, PressCpu, MakeCpu, MakeRestAbove, CloseWhileWorking, VerifyCopies, CoolDrive, CoolStartTemp, CoolTargetTemp, CoolTauMinutes,
        UncoveredRange, UncoveredRemovable, UncoveredNetwork, UncoveredHidden, UncoveredSkipSystem, UncoveredMinSizeKb, UncoveredDrives, UncoveredWorkers, UncoveredRecheckMinutes,
        CoverFull, CoverTimes, HoverPlay, HoverVideoSeconds, ClipSeconds, SnapPixels, FrameWheel, PinTopOnWheel, AutoCoverCount, AutoCoverShape,
        ShowHideThumbnail, DragOut, ShareLimit, ShareSeconds, NewFilePlace, NewFilesFolder, SaveAsShown, SaveFormat, CutWay, NewSoundEven, NewSoundEvenTarget, NewSoundQuiet, NewSoundQuietStrength, NewSubtitlesBurn, DiscardOriginal, NewFileOriginal, MadeColumn, CoverExport, CoverReplace, MadeMarks,
        MadeShown, MadeInEverything, MadeInCovered, MadeInUncovered, MadeInScope, MadeInFolder, MadeInSimilar, OldCoverTiles,
        PictureStep, SceneStep,
        SkipCount, .. SkipTimes,
        MovingFormat, MovingQuality, MovingRate, MovingSide, MovingHighRate, MovingLargeSide, MovingAround, MovingStripSeconds, MovingLimit, MovingReal, MovingDelay, MovingPreviewStep, MovingStripHeight, MovingWebpWork,
        HdrCurve, HdrTarget, HdrPeak, HdrMeasure, GapDb, GapQuiet, GapBlack, GapDark, GapChange, MenuRows, IdlePointer, VideoEnd, GifEnd, GifUnder, LookOnOpen, LookTurn, LookZoom, LookOnNext, PlainCard, BrightnessStep, LightRule, LightKey, LightCycle, RotateStep, ViewWheel, OpenBy, OpenPhotoView, OpenMotionView, SubtitleScale, SubtitleExplorerFontSize, SubtitleExplorerFollowPause, LightDrawing, DrawSize, DrawSizePercent, DrawScaler, PlayFps, PlayFpsLeast, PlayCopy, PlayCopyRoom, PlayCopySize, PlayKinds, RestOthers, TwoVideos, LagAutoHint, EaseWhenBusy, EaseFloor, EaseAhead, SoundAhead, SoundAheadMost, VideoFirst, GiveWay, GiveWayPrograms, AheadWhilePaused, PausedAheadSeconds, BackSeconds, MemoryHoldOn, MemorySafety, WakeOnMouse, ReadAroundScenes, LeadSeek, SeekPreviewWidth, LetGoUnderFullScreen,
        Theme, ViewerTheme, Language, UiScale, FirstTips, CheckUpdates,
        AiProvider, AiModel, AiEndpoint, AiEffort, SubAiProvider, SubAiModel, SubAiEndpoint, SubAiEffort, SubPreScan, SubChunkLines,
        SttProvider, SttModel, SttEndpoint, SttLanguage, SttMaxChars, SttMaxSeconds, SttPauseSeconds, SubStart, SubAfterMake, SubKeepOriginal, SubReview, SubPieceMode, SubOpeningSeconds, SttFirstPieceMinutes, SttPieceMinutes, SubAtOnce, ImgEditProvider, ImgEditUpscaleModel, ImgEditEraseModel,
        MathShadowsPos, MathShadowsNeg, MathHighlightsNeg, MathHighlightsPos,
        MathVibranceSkin, MathContrastCoeff, MathSaturationCoeff, MathSharpnessCoeff,
        MathDrawRoom, MathDrawLookWork, MathDrawTurnWork,
        MathAimdCut, MathAimdQuietSecs, MathAimdRise,
        MathJitterAlpha, MathJitterBeta, MathJitterK,
        MathSoundJumpMult, MathSoundMinSecs,
        MathLeadAlpha, MathLeadStillMs,
        MathHoltAlpha, MathHoltBeta, MathHoltMaxMb,
        MathDriveK, MathDriveWakeMult, MathDriveWakeDecay,
        MathCoolRoomTemp, MathCoolEqTemp, MathCoolBaseGbMin,
        MathSeekPreviewsKept, MathPreviewDistRatio, MathPreviewRecencyWeight,
        MathSimilarStrict, MathSimilarNormal, MathSimilarLoose, MathSimilarFlatStd,
        MathFaceMinScore, MathFaceOverlap, MathFaceMinPx, MathFaceLikeness,
        MathAutoWeightFace, MathAutoWeightSharp, MathAutoWeightBright, MathAutoHeadMargin, MathAutoRangeStart, MathAutoRangeEnd,
        MathAutoKeyWidth, MathAutoKeyMin, MathAutoKeyMax, MathAutoSceneCut, MathAutoSceneAlpha, MathAutoMmrLambda, MathAutoBlankEntropy, MathAutoScenesScored, MathAutoFramesPerScene, MathAutoLeadBonus, MathAutoSalFace, MathAutoSalMotion, MathAutoSalEdge, MathAutoMotionGapMs,
        MathGdsfAlpha, MathGdsfBeta,
        MathTileRamMinMb, MathTileRamMaxMb, MathTileRamPlayYield,
        MathGpuFocusWeight, MathGpuAudioBoost,
        MathReadAheadFreeShare, MathReadAheadFocusBoost,
        MathDiskConcMaxHdd, MathDiskConcMaxSsd, MathDiskConcMinGain,
        MathSleepPreloadRatio, MathNextVideoPreloadMb,
        MathMakeCpuTargetMargin, MathMakePiKp, MathMakePiKi,
        MathSearchHalfLifeDays, MathSearchRecencyWeight,
        MathVideoEraseWindow, MathVideoEraseFeather,
        MathQuickCutQuality, MathQuickCutReach,
        MathSharpSearchRadius, MathSharpMaxSamples,
        MathSharpStackCount, MathSharpGhostThreshold, MathSharpAlignRadius,
    ];

    /// <summary>The same settings under the names of the chapters they are in (each setting is in the chapter it belongs
    /// to: the large view's keys and wheel in "Large view", how a tile moves in "Making a cover").</summary>
    public static readonly IReadOnlyList<(LocalText Heading, IReadOnlyList<SettingDef> Settings)> Sections = [
        (new LocalText("파일 둘러보기", "Browsing files"), [DropAcross, ExplorerMenuStyle, FoldersBelow, TileNames, TileMark, TileShape, FillTiles, WideTiles, FillGaps, GapLook, GapDateUnit, ShuffleTogether, TogetherDeep, ResumeOn, ResumePlaces, RecentOn, RecentCount, TileCacheMb, PremakeTiles, LeadScroll, WakeOnHover, WakeHoverSeconds]),
        (new LocalText("대기열", "Queue"), [MakeWhen, PressCpu, MakeCpu, MakeRestAbove, CloseWhileWorking, VerifyCopies, CoolDrive, CoolStartTemp, CoolTargetTemp, CoolTauMinutes]),
        (new LocalText("썸네일 X 모음", "No-thumbnail collection"),
            [UncoveredRange, UncoveredRemovable, UncoveredNetwork, UncoveredHidden, UncoveredSkipSystem, UncoveredMinSizeKb, UncoveredDrives, UncoveredWorkers, UncoveredRecheckMinutes]),
        (new LocalText("썸네일 및 새 파일 만들기", "Making thumbnails & new files"), [CoverFull, CoverTimes, HoverPlay, HoverVideoSeconds, ClipSeconds, SnapPixels, FrameWheel, PinTopOnWheel, AutoCoverCount, AutoCoverShape]),
        (new LocalText("정리하기", "Tidying up"), [ShowHideThumbnail]),
        (new LocalText("공유하기", "Sharing"), [DragOut, ShareLimit, ShareSeconds]),
        (new LocalText("새로 만든 파일 저장하기", "Saving new files"), [NewFilePlace, NewFilesFolder, SaveAsShown, SaveFormat, CutWay, NewSoundEven, NewSoundEvenTarget, NewSoundQuiet, NewSoundQuietStrength, NewSubtitlesBurn, DiscardOriginal, NewFileOriginal, MadeColumn, CoverExport, CoverReplace, MadeMarks, MadeShown, MadeInEverything, MadeInCovered, MadeInUncovered, MadeInScope, MadeInFolder, MadeInSimilar, OldCoverTiles]),
        (new LocalText("영상에서 장면 고르기", "Scenes from videos"), [PictureStep, SceneStep]),
        (new LocalText("건너뛰기", "Skipping"), [SkipCount, .. SkipTimes]),
        (new LocalText("움짤 만들기", "Making GIFs"), [MovingFormat, MovingQuality, MovingRate, MovingSide, MovingHighRate, MovingLargeSide, MovingAround, MovingStripSeconds, MovingLimit, MovingReal, MovingDelay, MovingPreviewStep, MovingStripHeight, MovingWebpWork]),
        (new LocalText("뷰어창", "Viewer"), [HdrCurve, HdrTarget, HdrPeak, HdrMeasure, GapDb, GapQuiet, GapBlack, GapDark, GapChange, MenuRows, IdlePointer, VideoEnd, GifEnd, GifUnder, LookOnOpen, LookTurn, LookZoom, LookOnNext, PlainCard, BrightnessStep, LightRule, LightKey, LightCycle, RotateStep, ViewWheel, OpenBy, OpenPhotoView, OpenMotionView, SubtitleScale, SubtitleExplorerFontSize, SubtitleExplorerFollowPause, LightDrawing, DrawSize, DrawSizePercent, DrawScaler, PlayFps, PlayFpsLeast, PlayCopy, PlayCopyRoom, PlayCopySize, PlayKinds, RestOthers, TwoVideos, LagAutoHint, EaseWhenBusy, EaseFloor, EaseAhead, SoundAhead, SoundAheadMost, VideoFirst, GiveWay, GiveWayPrograms, AheadWhilePaused, PausedAheadSeconds, BackSeconds, MemoryHoldOn, MemorySafety, WakeOnMouse, ReadAroundScenes, LeadSeek, SeekPreviewWidth, LetGoUnderFullScreen]),
        (new LocalText("화면·언어", "Screen, language"), [Theme, ViewerTheme, Language, UiScale, FirstTips, CheckUpdates]),
        (new LocalText("자막 만들기·번역", "Make & translate subtitles"), [SubStart, SubAfterMake, SubKeepOriginal, SubReview, SubPieceMode, SubOpeningSeconds, SttFirstPieceMinutes, SttPieceMinutes, SubAtOnce, SttProvider, SttModel, SttEndpoint, SttLanguage, SttMaxChars, SttMaxSeconds, SttPauseSeconds, SubAiProvider, SubAiModel, SubAiEndpoint, SubAiEffort, SubPreScan, SubChunkLines]),
        (new LocalText("AI 연결 (선택)", "AI connection (optional)"), [AiProvider, AiModel, AiEndpoint, AiEffort, ImgEditProvider, ImgEditUpscaleModel, ImgEditEraseModel]),
        (new LocalText("계산식", "Formulas"), [
            MathShadowsPos, MathShadowsNeg, MathHighlightsNeg, MathHighlightsPos,
            MathVibranceSkin, MathContrastCoeff, MathSaturationCoeff, MathSharpnessCoeff,
            MathDrawRoom, MathDrawLookWork, MathDrawTurnWork,
            MathAimdCut, MathAimdQuietSecs, MathAimdRise,
            MathJitterAlpha, MathJitterBeta, MathJitterK,
            MathSoundJumpMult, MathSoundMinSecs,
            MathLeadAlpha, MathLeadStillMs,
            MathHoltAlpha, MathHoltBeta, MathHoltMaxMb,
            MathDriveK, MathDriveWakeMult, MathDriveWakeDecay,
            MathCoolRoomTemp, MathCoolEqTemp, MathCoolBaseGbMin,
            MathSeekPreviewsKept, MathPreviewDistRatio, MathPreviewRecencyWeight,
            MathSimilarStrict, MathSimilarNormal, MathSimilarLoose, MathSimilarFlatStd,
            MathFaceMinScore, MathFaceOverlap, MathFaceMinPx, MathFaceLikeness,
            MathAutoWeightFace, MathAutoWeightSharp, MathAutoWeightBright, MathAutoHeadMargin, MathAutoRangeStart, MathAutoRangeEnd,
            MathAutoKeyWidth, MathAutoKeyMin, MathAutoKeyMax, MathAutoSceneCut, MathAutoSceneAlpha, MathAutoMmrLambda, MathAutoBlankEntropy, MathAutoScenesScored, MathAutoFramesPerScene, MathAutoLeadBonus, MathAutoSalFace, MathAutoSalMotion, MathAutoSalEdge, MathAutoMotionGapMs,
            MathGdsfAlpha, MathGdsfBeta,
            MathTileRamMinMb, MathTileRamMaxMb, MathTileRamPlayYield,
            MathGpuFocusWeight, MathGpuAudioBoost,
            MathReadAheadFreeShare, MathReadAheadFocusBoost,
            MathDiskConcMaxHdd, MathDiskConcMaxSsd, MathDiskConcMinGain,
            MathSleepPreloadRatio, MathNextVideoPreloadMb,
            MathMakeCpuTargetMargin, MathMakePiKp, MathMakePiKi,
            MathSearchHalfLifeDays, MathSearchRecencyWeight,
            MathVideoEraseWindow, MathVideoEraseFeather,
            MathQuickCutQuality, MathQuickCutReach,
            MathSharpSearchRadius, MathSharpMaxSamples,
            MathSharpStackCount, MathSharpGhostThreshold, MathSharpAlignRadius,
        ]),
    ];

    /// <summary>Changed shortcut keys are stored beside the settings as "key.&lt;command id&gt;".</summary>
    public const string ShortcutPrefix = "key.";

    /// <summary>What the windows remember by themselves (not shown as a setting): "ui.&lt;name&gt;".</summary>
    public const string UiPrefix = "ui.";
}

/// <summary>
/// The settings as they are at one moment. It never changes, so the screen reads it without asking the
/// database; a change makes a new one. Holds only what differs from the first values.
/// </summary>
public sealed class SettingsSnapshot {
    public static readonly SettingsSnapshot Empty = new(ImmutableDictionary<string, string>.Empty);

    readonly ImmutableDictionary<string, string> changed;
    SettingsSnapshot(ImmutableDictionary<string, string> changed) { this.changed = changed; }

    /// <summary>From what the database holds. Unknown keys are kept (a newer version may have written them).</summary>
    public static SettingsSnapshot From(IEnumerable<KeyValuePair<string, string>> stored) =>
        new(ImmutableDictionary.CreateRange(StringComparer.Ordinal, stored));

    public IReadOnlyDictionary<string, string> Changed => changed;

    public string Text(SettingDef setting) => setting.Normalize(changed.GetValueOrDefault(setting.Key, setting.DefaultText));
    public string Get(ChoiceSetting setting) => Text(setting);
    public int Get(NumberSetting setting) => int.Parse(Text(setting), CultureInfo.InvariantCulture);
    public double Get(DecimalSetting setting) => double.Parse(Text(setting), CultureInfo.InvariantCulture);
    public bool Get(ToggleSetting setting) => Text(setting) == "1";
    public string Get(TextSetting setting) => Text(setting);
    public bool IsChanged(SettingDef setting) => Text(setting) != setting.DefaultText;
    public bool AdaptiveSubtitles => Get(AppSettings.SubPieceMode) != AppSettings.SubSizeFixed;

    /// <summary>A new snapshot with this value. A value equal to the first one is not kept.</summary>
    public SettingsSnapshot With(SettingDef setting, string value) {
        string clean = setting.Normalize(value);
        return clean == setting.DefaultText ? new(changed.Remove(setting.Key)) : new(changed.SetItem(setting.Key, clean));
    }
    public SettingsSnapshot With(NumberSetting setting, int value) => With(setting, value.ToString(CultureInfo.InvariantCulture));
    public SettingsSnapshot With(DecimalSetting setting, double value) => With(setting, setting.WriteValue(setting.Clamp(value)));
    public SettingsSnapshot With(ToggleSetting setting, bool value) => With(setting, value ? "1" : "0");

    /// <summary>What to store for a key after a change: null means "delete the row".</summary>
    public string? Stored(string key) => changed.GetValueOrDefault(key);

    /// <summary>A new snapshot with one stored value put in as it is (null: back to the first value). Used to lay
    /// what the person chose over what was read from the disk a moment later.</summary>
    public SettingsSnapshot WithStored(string key, string? value) =>
        value == null ? new(changed.Remove(key)) : new(changed.SetItem(key, value));

    // ----- what the settings mean -----

    /// <summary>True, false, or null to follow Windows.</summary>
    public bool? LightTheme => Get(AppSettings.Theme) switch { AppSettings.ThemeLight => true, AppSettings.ThemeDark => false, _ => null };

    /// <summary>The large view's: true, false, or null to follow Windows.</summary>
    public bool? ViewerLightTheme => Get(AppSettings.ViewerTheme) switch { AppSettings.ThemeLight => true, AppSettings.ThemeDark => false, _ => null };

    public AppLanguage Language => Get(AppSettings.Language) switch {
        AppSettings.LanguageKorean => AppLanguage.Korean,
        AppSettings.LanguageEnglish => AppLanguage.English,
        AppSettings.LanguageJapanese => AppLanguage.Japanese,
        AppSettings.LanguageChineseSimplified => AppLanguage.ChineseSimplified,
        AppSettings.LanguageChineseTraditional => AppLanguage.ChineseTraditional,
        _ => L.WindowsLanguage(),
    };

    public bool Korean => Language == AppLanguage.Korean;

    /// <summary>1.0 at 100%.</summary>
    public double UiScale => Get(AppSettings.UiScale) / 100.0;

    /// <summary>The numbers of the brightness rule set in the options; null: the first ones.</summary>
    public LightNumbers? RuleNumbers => LightNumbers.Parse(Text(AppSettings.LightRule));

    /// <summary>The brightness types the 4 key and the "밝기 종류 : …" button go through, in their order (all five at first).</summary>
    public IReadOnlyList<LightStyle> LightCycle => LightCycleSetting.Read(Text(AppSettings.LightCycle));

    /// <summary>The 4 key opens the list of types.</summary>
    public bool LightList => Get(AppSettings.LightKey) == AppSettings.LightKeyList;

    /// <summary>The types the 4 key goes on through where it goes to the next one: those of <see cref="LightCycle"/> for whoever chose
    /// that; with the list chosen (where the list can't open, the 4 key goes on as before) all five, as the setting that picks
    /// them is not shown then (null: all of them).</summary>
    public IReadOnlyList<LightStyle>? KeyCycle => LightList ? null : LightCycle;

    /// <summary>The cells' shape, width over height.</summary>
    public double CellShape => Get(AppSettings.TileShape) switch {
        AppSettings.Shape34 => 3.0 / 4, AppSettings.Shape11 => 1.0, _ => 9.0 / 16
    };

    /// <summary>Lines of file name under a tile: 0, 1, 2, or -1 for the whole name.</summary>
    public int NameLines => Get(AppSettings.TileNames) switch {
        AppSettings.NamesOne => 1, AppSettings.NamesTwo => 2, AppSettings.NamesWhole => -1, _ => 0
    };

    // What the windows remember by themselves. Stored like settings, never shown as one.
    public string Ui(string name, string fallback = "") => changed.GetValueOrDefault(AppSettings.UiPrefix + name, fallback);
    public bool UiFlag(string name, bool fallback = false) => Ui(name, fallback ? "1" : "0") == "1";
    public int UiNumber(string name, int fallback, int min, int max) =>
        int.TryParse(Ui(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? Math.Clamp(value, min, max) : fallback;

    /// <summary>The large view's keys with the person's changes laid over the first keys. Each stored value is a
    /// whole key ("Ctrl+Alt+Left", "G"); one that can't be read is left out and that command keeps its first key.</summary>
    public KeyMap ViewerKeys() {
        var keys = new Dictionary<string, KeyChord>(StringComparer.Ordinal);
        foreach (var pair in changed) {
            if (!pair.Key.StartsWith(AppSettings.ShortcutPrefix, StringComparison.Ordinal)) continue;
            if (KeyChord.TryParse(pair.Value, out var chord)) keys[pair.Key[AppSettings.ShortcutPrefix.Length..]] = chord;
        }
        return new KeyMap(Commands.Viewer, keys);
    }

    /// <summary>A new snapshot holding exactly the changed keys of this map.</summary>
    public SettingsSnapshot WithViewerKeys(KeyMap map) {
        var next = changed;
        foreach (var key in changed.Keys)
            if (key.StartsWith(AppSettings.ShortcutPrefix, StringComparison.Ordinal)) next = next.Remove(key);
        foreach (var pair in map.Changed) next = next.SetItem(AppSettings.ShortcutPrefix + pair.Key, pair.Value.ToStored());
        return new(next);
    }
}

/// <summary>
/// [Reset] pressed once gives the first value; pressed again right away it gives back the value from before
/// (the button then reads [Undo]). Changing the value in between forgets it.
/// </summary>
public sealed class ResetToggle<T> where T : notnull {
    readonly T first;
    T? before;
    bool armed;

    public ResetToggle(T first) { this.first = first; }

    public bool OffersUndo => armed;

    /// <summary>The value to use after the button was pressed.</summary>
    public T Press(T current) {
        if (armed) { armed = false; return before!; }
        if (EqualityComparer<T>.Default.Equals(current, first)) return current;
        before = current;
        armed = true;
        return first;
    }

    /// <summary>The person changed the value by hand: nothing to give back any more.</summary>
    public void Changed() { armed = false; }
}
