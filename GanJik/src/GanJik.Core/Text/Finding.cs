namespace GanJik.Core;

/// <summary>
/// Words looked for in the settings window. Spaces don't count on either side, nor big and small letters. A Korean
/// first sound alone stands for every syllable that begins with it (ㅂㄱ finds 밝기). The last letter may be one still
/// being typed: 바 and 발 find 밝, 고 finds 과, and 봊 finds 보정 (the ㅈ will be the next syllable's). A name that was another
/// before, typed whole, finds the name of now too (폴더 창 finds 앨범창).
/// </summary>
public sealed class Finding {
    // Former Korean UI names (spaces stripped) mapped to current names so settings search still finds them.
    // Excludes generic old English labels like "soft" to avoid false matches.
    static readonly (string Before, string Now)[] Renamed = [
        ("폴더창", "앨범창"), ("재생창", "뷰어창"), ("folderwindow", "albumwindow"),
        ("부드럽게", "환하게"), ("깔끔하게", "날림없이"), ("고르게", "어두운곳은그대로"), ("그늘은그대로", "어두운곳은그대로"),
        ("어두운곳보기", "어두운곳자세히보기"), ("썸네일만들기", "썸네일및새파일만들기"),
        // .
        ("화면보다큰영상", "4k영상"), ("큰영상", "4k영상"), ("videosbiggerthanthescreen", "4kvideos"), ("bigvideo", "4kvideo"),
        // Lag marks ("렉이 걸리는 경우 이것 때문일 수 있어요") found by "렉", "느려", "lag", "slow".
        ("느려질수있어요", "렉이걸리는경우"), ("느려질수있는", "렉이걸리는경우"), ("느려질수", "렉이걸리는경우"), ("느려", "렉"),
        ("렉걸릴수있음", "렉이걸리는경우"), ("렉이걸릴수있는", "렉이걸리는경우"),
        ("mayslowdown", "ifitlags"), ("slowdown", "ifitlags"), ("slow", "lag"), ("maylag", "ifitlags"),
        // 210-3: Japanese & Chinese lag and common synonyms (katakana normalized to hiragana).
        ("重い", "かくつき"), ("遅い", "かくつき"), ("らぐ", "かくつき"), ("ふぉるだ", "ふぉるだー"),
        ("变慢", "卡顿"), ("慢", "卡顿"), ("掉帧", "卡顿"),
        ("變慢", "卡頓"), ("慢", "卡頓"), ("掉幀", "卡頓"),
    ];

    readonly string letters;
    // What is looked for: the letters, and the same with an old name put as it is called now.
    readonly string[] patterns;

    Finding(string letters) {
        this.letters = letters;
        var all = new List<string> { letters };
        foreach (var (before, now) in Renamed)
            if (letters.Contains(before, StringComparison.Ordinal)) all.Add(letters.Replace(before, now, StringComparison.Ordinal));
        patterns = all.Distinct().ToArray();
    }

    /// <summary>What is looked for; null when there is nothing in it but spaces.</summary>
    public static Finding? Of(string? words) {
        if (string.IsNullOrEmpty(words)) return null;
        var kept = new System.Text.StringBuilder(words.Length);
        foreach (char c in words) if (Counts(c)) kept.Append(Normalize(c));
        return kept.Length == 0 ? null : new Finding(kept.ToString());
    }

    /// <summary>The words with nothing of the spaces in them, in small letters: two findings are the same when these are.</summary>
    public string Letters => letters;

    /// <summary>The text has it somewhere.</summary>
    public bool In(string? text) => !string.IsNullOrEmpty(text) && Where(text, first: true).Count > 0;

    /// <summary>Where it is in the text, each place once (start, length); the spaces inside a place are part of it.</summary>
    public List<(int Start, int Length)> Where(string? text) => string.IsNullOrEmpty(text) ? [] : Where(text, first: false);

    List<(int Start, int Length)> Where(string text, bool first) {
        var found = new List<(int Start, int Length)>();
        // The letters that count, and where each stands in the text.
        var at = new List<int>(text.Length);
        var seen = new List<char>(text.Length);
        for (int i = 0; i < text.Length; i++)
            if (Counts(text[i])) { at.Add(i); seen.Add(Normalize(text[i])); }
        foreach (string pattern in patterns) {
            for (int start = 0; start < seen.Count;) {
                int end = Matched(pattern, seen, start);
                if (end < 0) { start++; continue; }
                found.Add((at[start], at[end - 1] - at[start] + 1));
                if (first) return found;
                start = end;
            }
        }
        if (patterns.Length == 1) return found;
        // (Places of the old name and of the new one, in order, none over another.)
        found.Sort((a, b) => a.Start.CompareTo(b.Start));
        var kept = new List<(int Start, int Length)>(found.Count);
        foreach (var place in found)
            if (kept.Count == 0 || place.Start >= kept[^1].Start + kept[^1].Length) kept.Add(place);
        return kept;
    }

    // Where a match from this letter of the text ends (the letter after it), or -1.
    static int Matched(string letters, List<char> seen, int start) {
        int p = start;
        for (int k = 0; k < letters.Length; k++) {
            if (p >= seen.Count) return -1;
            char q = letters[k], t = seen[p];
            bool last = k == letters.Length - 1;
            if (Same(q, t) || (last && Begun(q, t))) { p++; continue; }
            if (last && p + 1 < seen.Count && Split(q, t, seen[p + 1])) { p += 2; continue; }
            return -1;
        }
        return p;
    }

    // Spaces and the joins put between letters to keep words whole don't count.
    static bool Counts(char c) => !char.IsWhiteSpace(c) && c is not ('⁠' or '​' or '­' or '﻿');

    // Normalize full-width ASCII to half-width lowercase, and Japanese Katakana (ァ..ヶ) to Hiragana (ぁ..ゖ)
    // so Japanese and Chinese queries match regardless of kana script or full-width alphanumeric input.
    static char Normalize(char c) {
        if (c is >= '\uFF01' and <= '\uFF5E') c = (char)(c - 0xFEE0);
        if (c is >= '\u30A1' and <= '\u30F6') return (char)(c - 0x60);
        return char.ToLowerInvariant(c);
    }

    // ----- Korean letters -----

    const string Firsts = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
    const string Middles = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ";
    const string Lasts = "\0ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";

    static bool Syllable(char c) => c is >= '가' and <= '힣';

    static (char First, char Middle, char Last) Parts(char c) {
        int n = c - '가';
        return (Firsts[n / (21 * 28)], Middles[n / 28 % 21], Lasts[n % 28]);
    }

    // The same letter, or a first sound alone and a syllable that begins with it.
    static bool Same(char q, char t) => q == t || (Firsts.Contains(q) && Syllable(t) && Parts(t).First == q);

    // The last letter as it stands while it is typed: 바 or 발 on the way to 밝, 고 on the way to 과.
    static bool Begun(char q, char t) {
        if (!Syllable(q) || !Syllable(t)) return false;
        var (qf, qm, ql) = Parts(q);
        var (tf, tm, tl) = Parts(t);
        if (qf != tf) return false;
        if (qm == tm) return ql == '\0' || ql == tl || FirstOf(tl) == ql;
        return ql == '\0' && MiddleStarts(tm) == qm;
    }

    // 봊 on the way to 보정: the last sound typed is the next syllable's first.
    static bool Split(char q, char t, char next) {
        if (!Syllable(q) || !Syllable(t) || !Syllable(next)) return false;
        var (qf, qm, ql) = Parts(q);
        var (tf, tm, tl) = Parts(t);
        if (ql == '\0' || qf != tf || qm != tm) return false;
        char nf = Parts(next).First;
        if (tl == '\0') return ql == nf;
        // (밝 on the way to 발견: the second half of a double last sound.)
        return FirstOf(ql) == tl && SecondOf(ql) == nf;
    }

    static char FirstOf(char last) => last switch {
        'ㄳ' => 'ㄱ', 'ㄵ' or 'ㄶ' => 'ㄴ', 'ㄺ' or 'ㄻ' or 'ㄼ' or 'ㄽ' or 'ㄾ' or 'ㄿ' or 'ㅀ' => 'ㄹ', 'ㅄ' => 'ㅂ', _ => '\0',
    };

    static char SecondOf(char last) => last switch {
        'ㄳ' or 'ㄽ' or 'ㅄ' => 'ㅅ', 'ㄵ' => 'ㅈ', 'ㄶ' or 'ㅀ' => 'ㅎ', 'ㄺ' => 'ㄱ', 'ㄻ' => 'ㅁ', 'ㄼ' => 'ㅂ', 'ㄾ' => 'ㅌ', 'ㄿ' => 'ㅍ', _ => '\0',
    };

    static char MiddleStarts(char middle) => middle switch {
        'ㅘ' or 'ㅙ' or 'ㅚ' => 'ㅗ', 'ㅝ' or 'ㅞ' or 'ㅟ' => 'ㅜ', 'ㅢ' => 'ㅡ', _ => '\0',
    };
}
