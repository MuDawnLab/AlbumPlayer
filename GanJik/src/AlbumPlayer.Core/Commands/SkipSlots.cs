namespace AlbumPlayer.Core;

public static class SkipTexts {
    public static readonly LocalText Title = new("건너뛰기", "Skipping");
    // (How many there are: a name of its own,, 9 and 24.)
    public static readonly LocalText CountTitle = new("건너뛰기 칸 수", "How many skips");
    public static readonly LocalText Note = new(
        "칸마다 시간과 단축키를 따로 정해요. 0.5초처럼 소수점도 돼요.",
        "Each line has its own time and its own keys. Parts of a second, such as 0.5, work too.");
    public static readonly LocalText Seconds = new("초", "s");
    public static readonly LocalText InSeconds = new("{0}초", "{0} s");
    public static readonly LocalText InMinutes = new("{0}분", "{0} min");
    public static readonly LocalText Back = new("{0} 뒤로", "{0} back");
    public static readonly LocalText Forward = new("{0} 앞으로", "{0} forward");
    public static readonly LocalText Add = new("건너뛰기 칸 더 만들기", "Add a skip");
    public static readonly LocalText Remove = new("빼기", "Remove");
    public static readonly LocalText NoKey = new("키 없음", "No key");
    public static readonly LocalText ClearKey = new("키 빼기", "Take the key off");
}

/// <summary>The skips of the large view: which command goes which way by which time.</summary>
public static class SkipSlots {
    public static readonly IReadOnlyList<(string Back, string Forward)> Ids = [
        ("back", "forward"), ("back30", "forward30"), ("back60", "forward60"), ("back300", "forward300"), ("skip5back", "skip5forward"),
        ("skip6back", "skip6forward"), ("skip7back", "skip7forward"), ("skip8back", "skip8forward"), ("skip9back", "skip9forward"), ("skip10back", "skip10forward"),
    ];

    /// <summary>The skip a command belongs to and its way (-1 back, 1 forward); null for any other command.</summary>
    public static (int Slot, int Direction)? Of(string id) {
        for (int i = 0; i < Ids.Count; i++) {
            if (Ids[i].Back == id) return (i, -1);
            if (Ids[i].Forward == id) return (i, 1);
        }
        return null;
    }

    public static string Time(double seconds) =>
        seconds >= 60 && seconds % 60 == 0 ? SkipTexts.InMinutes.Format(DecimalSetting.Write(seconds / 60)) : SkipTexts.InSeconds.Format(DecimalSetting.Write(seconds));

    /// <summary>False for a skip the person has not added.</summary>
    public static bool Exists(CommandDef command, SettingsSnapshot settings) =>
        Of(command.Id) is not { } skip || skip.Slot < settings.Get(AppSettings.SkipCount);

    /// <summary>The command's name now: a skip says its own time.</summary>
    public static string NameOf(CommandDef command, SettingsSnapshot settings) =>
        Of(command.Id) is { } skip ? (skip.Direction < 0 ? SkipTexts.Back : SkipTexts.Forward).Format(Time(settings.Get(AppSettings.SkipTimes[skip.Slot]))) : command.Name.Now;
}
