namespace AlbumPlayer.Core;

public static class AppEdition {
#if PERSONAL_BUILD
    public static bool IsPersonal => true;
#else
    public static bool IsPersonal => false;
#endif
    public static readonly LocalText PersonalBadge = new("개인용", "Personal");
    public static readonly LocalText PersonalCardTitle = new("개인용 판 전용 공간", "Personal edition tools");
    public static readonly LocalText PersonalCardBody = new(
        "이 실행 파일은 개인용 판(AlbumPlayer-Personal)이에요. 썸네일·태그·설정은 기존 기록 폴더(%LOCALAPPDATA%\\AlbumPlayer)를 함께 써서 그대로 이어지고, 개인 전용 설정과 실험 도구를 여기에 깔끔하게 추가할 수 있어요. 배포용 판에는 이 카드가 보이지 않아요.",
        "This build is the Personal edition (AlbumPlayer-Personal). It shares your records folder (%LOCALAPPDATA%\\AlbumPlayer) so thumbnails, tags and settings carry over, and provides a clean place for personal-only tools. This card is hidden in the distribution build.");

    public static string DecorateTitle(string title) =>
        IsPersonal ? (string.IsNullOrEmpty(title) ? "[" + PersonalBadge.Now + "]" : title + "  [" + PersonalBadge.Now + "]") : title;
}

public static class AppInfo {
    public const string Name = "Album Player";
    /// <summary>Legacy records folder name used for one-time migration on first run.</summary>
    public const string OldDataName = "GanJik";
    /// <summary>Previous name of this copy's records folder, migrated automatically to <see cref="DataName"/> on first run.</summary>
    public const string LegacyDataName = "PyeongsaengAlbum";
    /// <summary>The application's own records folder name under %LOCALAPPDATA%.</summary>
    public const string DataName = "AlbumPlayer";
    public const string NameKo = "앨범 플레이어";
    /// <summary>The one version number. A release on GitHub is tagged "v" and this ("v1.0.5").</summary>
    public const string Version = "1.0.5";
    public const string Maker = "Mu Dawn Lab";

    /// <summary>
    /// Is <paramref name="candidate"/> a later version than <paramref name="current"/>? Compared as numbers ("1.0.10" is after
    /// "1.0.9"), a "v" in front allowed, a part that isn't there counted as 0 ("1.0" is "1.0.0"). False when either can't be read.
    /// (The old app's AppInfo.IsNewer, Updates.cs 72.)
    /// </summary>
    public static bool IsNewer(string candidate, string current) =>
        Read(candidate) is { } a && Read(current) is { } b && a > b;

    static System.Version? Read(string text) {
        string trimmed = text.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V')) trimmed = trimmed[1..];
        if (!System.Version.TryParse(trimmed, out var version)) return null;
        return new System.Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
    }
}
