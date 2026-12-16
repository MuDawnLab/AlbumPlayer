using System.Globalization;
using System.Text;

namespace AlbumPlayer.Core;

/// <summary>
/// The guide a person gives their own AI ([Ask my AI]). Made when it is asked for, from the same places the program
/// works from: the settings' declarations with their lag marks (<see cref="AppSettings"/>), the commands and the keys
/// the person has (<see cref="Commands"/>, <see cref="KeyMap"/>), and the words written by hand in <see
/// cref="AiGuideWords"/>, which point at settings and commands by their names in the code: what is gone from the
/// program can't stay in the guide, it would not build. Never in it: names or paths of files and folders, tags, names
/// of drives, of the computer or of the person. A setting that holds a folder says only that one is chosen.
/// </summary>
public static class AiGuide {
    /// <summary>"AlbumPlayer.exe --ai-guide &lt;folder&gt;": the guide with the first values, Korean and English, into that folder.</summary>
    public const string WriteSwitch = "--ai-guide";
    public const string FileKo = "앨범 플레이어 사용법 (AI용).md", FileEn = "앨범 플레이어 사용법 (AI용).en.md";

    /// <summary>What is said of this person's own program (null: the guide with the first values, for anyone).</summary>
    public sealed record Mine(SettingsSnapshot Settings, string Version);

    /// <summary>The guide in Korean or English. With <paramref name="mine"/>, the person's keys and their own part at the end.</summary>
    public static string Write(bool korean, Mine? mine) {
        var w = new GuideWriter(korean, mine?.Settings.ViewerKeys() ?? KeyMap.Defaults, mine?.Settings ?? SettingsSnapshot.From([]));
        var text = new StringBuilder();
        AiGuideWords.Introduce(w, text);
        Keys(w, text);
        AiGuideWords.Tasks(w, text);
        Settings(w, text);
        AiGuideWords.CannotDo(w, text);
        if (mine != null) Own(w, text, mine);
        return text.ToString().Replace("\r\n", "\n");
    }

    /// <summary>Both languages with the first values into a folder; true when both were written.</summary>
    public static bool WriteFirstValues(string folder) {
        try {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, FileKo), Write(true, null), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, FileEn), Write(false, null), new UTF8Encoding(false));
            return true;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            ErrorLog.Quiet(problem);
            return false;
        }
    }

    // ----- the keys of the large view, as the person has them -----

    internal static void Keys(GuideWriter w, StringBuilder text) {
        text.Append("\n## ").Append(w.L("뷰어창 단축키 (지금 키)", "Keys of the viewer (as they are now)")).Append('\n');
        text.Append(w.L("뷰어창에서 오른쪽 클릭하면 한 줄짜리 메뉴가 열려요. 키는 줄 오른쪽 끝에 적혀 있고, › 줄(재생, 자막, 소리, 화면 · 보정, 만들기 · 자르기, 파일 · 창, 더 보기)에 마우스를 올리면 그 안의 메뉴가 열려요. 배속·볼륨·목소리 세기·싱크·밝기·회전·확대는 그 안의 [숫자로 넣기]에 숫자를 넣고 Enter. 처음에 숨겨진 건너뛰기와 이동 줄은 뷰어창 설정에서 켤 수 있어요. ‘설정 및 설명 › 단축키 › 단축키 모아보기’에서 키를 줄 수 있어요. 키 옆의 [+]를 누르면 같은 일에 키를 하나 더 줄 수 있어요. Esc, F1, F11은 바꿀 수 없고, Ctrl+Z(되돌리기)는 다른 일에 줄 수 없어요. 건너뛰기는 처음에 6칸이고, 그 장의 [" + w.T(SkipTexts.Add) + "]로 10칸까지 늘려요. 건너뛰기의 이름은 그 칸의 시간이에요. 같은 일을 하는 키가 둘 이상이면 모두 적었어요.",
            "Right-click the picture for a one-column menu. Keys are at the right end of each line; point at a › line (Playback, Subtitles, Sound, Picture · adjust, Create · crop, File · window, More) to open its own menu. Speed, volume, voice strength, sync, brightness, rotation and zoom take a number in [Type a number] there, then Enter. Enable the hidden skip and navigation rows in viewer settings. Assign keys in Settings & Guide › Shortcuts › All shortcuts. [+] beside a key gives the same job one more key. Esc, F1 and F11 can't be changed, and Ctrl+Z (undo) can't be given to another job. There are six skips at first; [" + w.T(SkipTexts.Add) + "] on that page adds more, up to ten. A skip is named by its time. Where more than one key does the same job, all of them are written.")).Append('\n');
        foreach (var group in Enum.GetValues<CommandGroup>()) {
            // (Only the skips that are there, by the names the program gives them:, 9.)
            var all = Commands.Viewer.Where(c => c.Group == group && SkipSlots.Exists(c, w.Settings)).ToList();
            if (all.Count == 0) continue;
            text.Append("- ").Append(w.GroupName(group)).Append(": ");
            text.Append(string.Join("; ", all.Select(c => w.Name(c) + " " + w.AllKeys(c)))).Append('\n');
        }
    }

    // ----- every setting: its chapter, its name, what can be chosen, the first value, the lag mark, one line about it -----

    static void Settings(GuideWriter w, StringBuilder text) {
        text.Append("\n## ").Append(w.L("설정 모두", "Every setting")).Append('\n');
        text.Append(w.L("‘설정 및 설명’(F1) 창의 장마다 있어요. 고르는 순간 저장되고 바로 적용돼요. " + w.T(LagTexts.NoMarkMeansNoLag) + " 렉이 걸릴 수 있거나 만드는 동안 시간이 더 걸리는 설정에만 안내가 붙어요(‘영상을 볼 때 렉이 아니라 만드는 동안만 부담이 생겨요…’, ‘렉이 걸리는 경우 이것 때문일 수 있어요: …’).",
            "In the chapters of the Settings & Guide window (F1). A choice is saved and applied the moment it is made. " + w.T(LagTexts.NoMarkMeansNoLag) + " Only settings that may lag or take extra time while making show a note (making-only queue notice, or ‘If it lags, this may be why: …’).")).Append('\n');
        foreach (var (heading, settings) in AppSettings.Sections) {
            text.Append("\n### ").Append(w.T(heading)).Append('\n');
            foreach (var setting in settings) {
                // (The skips are ten of one kind: said once.)
                if (setting is DecimalSetting skip && AppSettings.SkipTimes.Contains(skip) && skip != AppSettings.SkipTimes[0]) continue;
                text.Append("- **").Append(Title(w, setting, listed: true)).Append("**: ").Append(Choices(w, setting));
                if (setting.Description is { } about) text.Append(' ').Append(w.T(about));
                if (setting.Weight is { } weight) text.Append(' ').Append(w.T(weight));
                foreach (string why in LagTips(w, setting)) text.Append(' ').Append(why);
                text.Append('\n');
            }
        }
    }

    static string Choices(GuideWriter w, SettingDef setting) {
        string first = w.L("처음 값", "first value");
        switch (setting) {
            case ChoiceSetting choice:
                return string.Join(" / ", choice.Choices.Select(c => w.T(c.Label) + (c.Value == choice.Default ? " (" + first + ")" : "") + LagSuffix(w, c.Lag))) + ".";
            case ToggleSetting toggle:
                return w.L("켬", "on") + (toggle.Default ? " (" + first + ")" : "") + LagSuffix(w, toggle.On) + " / "
                    + w.L("끔", "off") + (toggle.Default ? "" : " (" + first + ")") + LagSuffix(w, toggle.Off) + ".";
            case NumberSetting number:
                return (Seconds(number) ? w.L("초", "seconds") + " " + Plain(number.Min / 1000.0) + "–" + Plain(number.Max / 1000.0) + ", " + first + " " + Plain(number.Default / 1000.0)
                    : Plain(number.Min) + "–" + Plain(number.Max) + (number.Unit is { } unit ? " " + w.T(unit) : "") + ", " + first + " " + Plain(number.Default))
                    + NumberLagSuffix(w, number.Lag, number.Heavier) + ".";
            case DecimalSetting point when AppSettings.SkipTimes.Contains(point):
                return w.L("건너뛰기 시간 10개(처음에는 6개를 씀): 5초, 30초, 1분, 5분, 0.5초, 1초, 2초, 3초, 10초, 15초. 0.1초–1시간",
                    "Ten skip times (six are used at first): 5 s, 30 s, 1 min, 5 min, 0.5 s, 1 s, 2 s, 3 s, 10 s, 15 s. From 0.1 s to an hour") + LagSuffix(w, point.Lag) + ".";
            case DecimalSetting point:
                return Plain(point.Min) + "–" + Plain(point.Max) + (point.Unit is { } pointUnit ? " " + w.T(pointUnit) : "") + ", " + first + " " + Plain(point.Default)
                    + NumberLagSuffix(w, point.Lag, point.Heavier) + ".";
            case TextSetting programs when programs == AppSettings.GiveWayPrograms:
                return w.L("양보할 프로그램 이름들(설정 카드의 [지금 켜져 있는 프로그램에서 고르기]로 골라요. 처음에는 없음)",
                    "the names of the programs that give way (chosen with [Choose from the programs running now] on its card; none at first)") + LagSuffix(w, programs.Lag) + ".";
            case TextSetting folder when folder == AppSettings.NewFilesFolder:
                return w.L("폴더 하나를 골라요(처음에는 사진 폴더의 ‘앨범 플레이어 편집’)", "a folder to choose (at first ‘Album Player edits’ in Pictures)") + LagSuffix(w, folder.Lag) + ".";
            case TextSetting text:
                return w.L("직접 입력(처음에는 비어 있음)", "free text input (blank at first)") + LagSuffix(w, text.Lag) + ".";
            case LightCycleSetting cycle: {
                string cycleBase = w.L("밝기 종류 다섯(환하게, 어두운 곳 보기, 뽀얗게, 날림 없이, 어두운 곳은 그대로) 가운데 4 키로 돌 것을 켜고 끄는 칸(처음 값: 다섯 모두)",
                    "a tile for each of the five brightness types (Bright, See in the dark, Milky, Keep highlights, Keep shadows) the 4 key may go through (first value: all five)");
                if (cycle.Lag.Kind == LagKind.None && cycle.LagWithEven.Kind == LagKind.None) return cycleBase + ".";
                return cycleBase + " — " + w.L("어두운 곳은 그대로가 들어 있으면 ", "with Keep shadows among them, ") + InSentence(w, cycle.LagWithEven) + w.L(", 빠져 있으면 ", "; without it, ") + InSentence(w, cycle.Lag) + ".";
            }
            default:
                return w.L("밝기 식의 숫자(환하게·어두운 곳 보기의 다섯 개, 날림 없이의 A, 어두운 곳은 그대로의 세기, 어두운 곳은 그대로의 ", "the numbers of the brightness formula (the five of Bright and See in the dark, Keep highlights' A, Keep shadows' strength, and Keep shadows' ")
                    + w.B(LightTexts.Ends) + w.L(" 켬/끔과 +100일 때 더하는 L. 설정 › 뷰어창의 [밝기 식 직접 고치기], 뷰어창 오른쪽 밝기 식 칸)",
                    " on or off with the L added at +100; Settings › Viewer, [Change the brightness formula yourself], and the formula column of the viewer)")
                    + LagSuffix(w, setting.LagOf(setting.DefaultText)) + ".";
        }
    }

    // A setting's name; the skips' times say which one they are (they share one name:, 9). (Listed once for all of them:
    // each skip's time.)
    static string Title(GuideWriter w, SettingDef setting, bool listed = false) {
        int slot = setting is DecimalSetting point ? AppSettings.SkipTimes.ToList().IndexOf(point) : -1;
        return slot < 0 ? w.T(setting.Title) : listed ? w.L("건너뛰기 칸마다의 시간", "Each skip's time") : w.L("건너뛰기 " + (slot + 1) + "번 칸의 시간", "Skip " + (slot + 1) + "'s time");
    }

    // Omit lag note when LagKind.None; only lag-bearing items display a note.
    static string LagSuffix(GuideWriter w, Lag lag) =>
        lag.Kind == LagKind.None ? "" : " — " + lag.In(w.Ko);

    // Number/Decimal settings carry no lag mark at their default; when changed heavier, explain why.
    static string NumberLagSuffix(GuideWriter w, Lag lag, Heavier heavier) {
        if (lag.Kind == LagKind.None) return "";
        if (lag.Kind != LagKind.MayLag) return " — " + lag.WordsWith(heavier, w.Ko);
        string dir = heavier == Heavier.Bigger ? w.L("기본값보다 크게 바꾼 경우: ", "if raised above the default: ")
            : heavier == Heavier.Smaller ? w.L("기본값보다 작게 바꾼 경우: ", "if lowered below the default: ")
            : w.L("기본값에서 바꾼 경우: ", "if changed from the default: ");
        return " — " + dir + lag.WordsWith(heavier, w.Ko);
    }

    // A lag mark inside an English sentence starts small ("…, may slow down …"); Korean has no capitals.
    static string InSentence(GuideWriter w, Lag lag) {
        string words = lag.In(w.Ko);
        return w.Ko || words.Length == 0 ? words : char.ToLowerInvariant(words[0]) + words[1..];
    }

    // Distinct concrete reasons for any non-none lag marks on a setting.
    static IEnumerable<string> LagTips(GuideWriter w, SettingDef setting) {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        IEnumerable<(Lag Lag, Heavier Heavier)> marks = setting switch {
            ChoiceSetting choice => choice.Choices.Select(c => (c.Lag, Heavier.Neither)),
            ToggleSetting toggle => [(toggle.On, Heavier.Neither), (toggle.Off, Heavier.Neither)],
            NumberSetting number => [(number.Lag, number.Heavier)],
            DecimalSetting point => [(point.Lag, point.Heavier)],
            TextSetting text => [(text.Lag, Heavier.Neither)],
            LightCycleSetting cycle => [(cycle.Lag, Heavier.Neither), (cycle.LagWithEven, Heavier.Neither)],
            _ => [(setting.LagOf(setting.DefaultText), Heavier.Neither)],
        };
        foreach (var (lag, heavier) in marks) {
            if (lag.Tip(heavier, w.Ko) is { Length: > 0 } tip && seen.Add(tip)) yield return tip;
        }
    }

    // Kept in thousandths of a second, shown in seconds.
    static bool Seconds(NumberSetting number) =>
        number == AppSettings.PictureStep || number == AppSettings.SceneStep || number == AppSettings.MovingDelay || number == AppSettings.MovingPreviewStep;

    static string Plain(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    // ----- this person's own: the version, the keys they changed, the settings that are not the first values -----

    static void Own(GuideWriter w, StringBuilder text, Mine mine) {
        text.Append("\n## ").Append(w.L("이 사람의 앱", "This person's app")).Append('\n');
        text.Append("- ").Append(w.L("판", "Version")).Append(": ").Append(mine.Version).Append('\n');
        var keys = mine.Settings.ViewerKeys();
        var changed = Commands.Viewer.Where(c => keys.ChordOf(c) != c.Default || !keys.SecondOf(c).IsNone).ToList();
        text.Append("- ").Append(w.L("바꾼 키", "Keys changed")).Append(": ");
        text.Append(changed.Count == 0 ? w.L("없음 (모두 처음 키)", "none (all first keys)")
            : string.Join("; ", changed.Select(c => w.Name(c) + " " + w.Key(c) + (keys.SecondOf(c).IsNone ? "" : " + " + "`" + KeyNames.Label(keys.SecondOf(c)) + "`") + " (" + w.L("처음", "first") + " " + (c.Default.IsNone ? w.L("키 없음", "no key") : "`" + KeyNames.Label(c.Default) + "`") + ")")));
        text.Append('\n');
        var other = AppSettings.All.Where(s => !AppSettings.IsConnection(s) && mine.Settings.IsChanged(s)).ToList();
        text.Append("- ").Append(w.L("처음 값과 다른 설정", "Settings that are not the first value")).Append(": ");
        text.Append(other.Count == 0 ? w.L("없음", "none") : string.Join("; ", other.Select(s => Title(w, s) + " = " + Value(w, s, mine.Settings))));
        text.Append('\n');
    }

    static string Value(GuideWriter w, SettingDef setting, SettingsSnapshot settings) {
        string now = settings.Text(setting);
        return setting switch {
            ChoiceSetting choice => choice.Choices.FirstOrDefault(c => c.Value == now) is { } c ? w.T(c.Label) : now,
            ToggleSetting => now == "1" ? w.L("켬", "on") : w.L("끔", "off"),
            NumberSetting number when Seconds(number) => Plain(int.Parse(now, CultureInfo.InvariantCulture) / 1000.0) + w.L("초", " s"),
            NumberSetting number => now + (number.Unit is { } unit ? " " + w.T(unit) : ""),
            DecimalSetting { Unit: { } pointUnit } => now + " " + w.T(pointUnit),
            // (A folder's name or path is never said.)
            TextSetting => w.L("정해 둠", "chosen"),
            _ => now.Replace(";", " · ", StringComparison.Ordinal),
        };
    }
}

/// <summary>What the words of the guide are written with: the language, and the person's keys.</summary>
public sealed class GuideWriter(bool korean, KeyMap keys, SettingsSnapshot settings) {
    public bool Ko => korean;
    public KeyMap Keys => keys;
    /// <summary>The person's settings (the first values for the guide that is for anyone).</summary>
    public SettingsSnapshot Settings => settings;

    /// <summary>A command's name as the program gives it: a skip says its time.</summary>
    public string Name(CommandDef command) {
        if (SkipSlots.Of(command.Id) is not { } skip) return T(command.Name);
        double seconds = settings.Get(AppSettings.SkipTimes[skip.Slot]);
        string time = seconds >= 60 && seconds % 60 == 0 ? L(DecimalSetting.Write(seconds / 60) + "분", DecimalSetting.Write(seconds / 60) + " min")
            : L(DecimalSetting.Write(seconds) + "초", DecimalSetting.Write(seconds) + " s");
        return skip.Direction < 0 ? L(time + " 뒤로", time + " back") : L(time + " 앞으로", time + " forward");
    }

    /// <summary>Every key that does a command now: its key, the one more the person gave it, and the other first keys that
    /// still go to it (the number pad's:, 33).</summary>
    public string AllKeys(CommandDef command) {
        var all = new List<KeyChord>();
        foreach (var chord in new[] { keys.ChordOf(command), keys.SecondOf(command) }.Concat(command.Also))
            if (!chord.IsNone && !all.Contains(chord) && keys.CommandFor(chord) == command) all.Add(chord);
        return all.Count == 0 ? L("(키 없음)", "(no key)") : string.Join(" · ", all.Select(c => "`" + KeyNames.Label(c) + "`"));
    }

    /// <summary>The words in the guide's language.</summary>
    public string L(string ko, string en) => korean ? ko : en;
    public string T(LocalText text) => korean ? text.Ko : text.En;

    /// <summary>A button by its name on the screen: [그 이름].</summary>
    public string B(LocalText button) => "[" + T(button) + "]";

    /// <summary>A command's key as it is now (`5`), or that it has none.</summary>
    public string Key(CommandDef command) {
        var chord = keys.ChordOf(command);
        return chord.IsNone ? L("(키 없음)", "(no key)") : "`" + KeyNames.Label(chord) + "`";
    }

    /// <summary>A command: its name and its key now.</summary>
    public string C(CommandDef command) => "‘" + T(command.Name) + "’ " + Key(command);

    /// <summary>A setting: its name and where it is (Settings › its chapter).</summary>
    public string S(SettingDef setting) {
        var chapter = AppSettings.Sections.FirstOrDefault(s => s.Settings.Contains(setting)).Heading;
        // A title that already quotes a command (‘One scene back / forward’) is not quoted again around it.
        string title = T(setting.Title);
        return (title.Contains('‘') ? title : "‘" + title + "’") + " (" + L("설정", "Settings") + (chapter != null ? " › " + T(chapter) : "") + ")";
    }

    public string GroupName(CommandGroup group) => group switch {
        CommandGroup.Files => L("파일", "Files"), CommandGroup.Playback => L("재생", "Playback"), CommandGroup.Adjust => L("보정", "Adjusting"),
        CommandGroup.Speed => L("속도", "Speed"), CommandGroup.View => L("보기", "View"), CommandGroup.Sound => L("소리", "Sound"),
        CommandGroup.Subtitles => L("자막", "Subtitles"), CommandGroup.Capture => L("만들기", "Making"), _ => L("창", "Window"),
    };
}
