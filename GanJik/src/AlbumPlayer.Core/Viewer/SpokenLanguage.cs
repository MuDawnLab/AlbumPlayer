namespace AlbumPlayer.Core;

/// <summary>The language a video is spoken in: its code ("ja"), and the short word a subtitle file's name wears for it ("jap").</summary>
public static class SpokenLanguage {
    /// <summary>"japanese", "JA", "ja-JP" → "ja"; "" for what is not known.</summary>
    public static string Code(string? said) {
        string s = (said ?? "").Trim().ToLowerInvariant();
        int cut = s.IndexOfAny(['-', '_']);
        if (cut > 0) s = s[..cut];
        return s switch {
            "japanese" or "jpn" or "jap" => "ja",
            "korean" or "kor" => "ko",
            "english" or "eng" => "en",
            "chinese" or "mandarin" or "cantonese" or "yue" or "chi" or "zho" => "zh",
            "spanish" => "es", "french" => "fr", "german" => "de", "russian" => "ru", "italian" => "it", "portuguese" => "pt",
            "thai" => "th", "vietnamese" => "vi", "indonesian" => "id", "arabic" => "ar", "hindi" => "hi", "turkish" => "tr",
            _ => s.Length == 2 && s.All(char.IsAsciiLetterLower) ? s : "",
        };
    }

    /// <summary>What the file's name wears: "video (jap).srt".</summary>
    public static string Tag(string code) => code switch {
        "ja" => "jap", "ko" => "kor", "en" => "eng", "zh" => "chi",
        "es" => "spa", "fr" => "fre", "de" => "ger", "ru" => "rus", "it" => "ita", "pt" => "por",
        "th" => "tha", "vi" => "vie", "id" => "ind", "ar" => "ara", "hi" => "hin", "tr" => "tur",
        "" => "orig",
        _ => code,
    };

    /// <summary>The words a name may wear, the ones read first in front.</summary>
    public static readonly IReadOnlyList<string> Tags = ["kor", "eng", "jap", "chi", "spa", "fre", "ger", "rus", "ita", "por", "tha", "vie", "ind", "ara", "hin", "tur", "orig"];

    /// <summary>What the letters themselves say: hangul → ko, kana → ja, Chinese characters alone → zh, Latin letters → "" (many
    /// languages share them).</summary>
    public static string ByLetters(IEnumerable<string> lines) {
        int hangul = 0, kana = 0, han = 0, latin = 0;
        foreach (string line in lines)
            foreach (char c in line) {
                if (c is >= '가' and <= '힣') hangul++;
                else if (c is >= '぀' and <= 'ヿ') kana++;
                else if (c is >= '一' and <= '鿿') han++;
                else if (char.IsAsciiLetter(c)) latin++;
            }
        int all = hangul + kana + han + latin;
        if (all == 0) return "";
        if (hangul * 2 > all) return "ko";
        if (kana * 10 > all) return "ja";
        if (han * 2 > all) return "zh";
        return "";
    }
}
