using System.Globalization;

namespace GanJik.Core;

/// <summary>Supported display languages (210-3).</summary>
public enum AppLanguage {
    Korean,
    English,
    Japanese,
    ChineseSimplified,
    ChineseTraditional,
}

/// <summary>The language on screen. Changing it tells every open window at once.</summary>
public static class L {
    static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en-US");
    static readonly CultureInfo KoreanCulture = CultureInfo.GetCultureInfo("ko-KR");
    static readonly CultureInfo JapaneseCulture = CultureInfo.GetCultureInfo("ja-JP");
    static readonly CultureInfo ChineseSimplifiedCulture = CultureInfo.GetCultureInfo("zh-CN");
    static readonly CultureInfo ChineseTraditionalCulture = CultureInfo.GetCultureInfo("zh-TW");

    public static AppLanguage Current { get; private set; } = WindowsLanguage();
    public static bool Korean => Current == AppLanguage.Korean;
    public static bool IsKorean => Current == AppLanguage.Korean;
    public static bool IsEnglish => Current == AppLanguage.English;

    public static string Code => Current switch {
        AppLanguage.Korean => "ko",
        AppLanguage.Japanese => "ja",
        AppLanguage.ChineseSimplified => "zh-Hans",
        AppLanguage.ChineseTraditional => "zh-Hant",
        _ => "en",
    };

    public static CultureInfo Culture => CultureOf(Current);

    public static CultureInfo CultureOf(AppLanguage language) => language switch {
        AppLanguage.Korean => KoreanCulture,
        AppLanguage.Japanese => JapaneseCulture,
        AppLanguage.ChineseSimplified => ChineseSimplifiedCulture,
        AppLanguage.ChineseTraditional => ChineseTraditionalCulture,
        _ => EnglishCulture,
    };

    /// <summary>Raised on the thread that changed the language (the screen thread).</summary>
    public static event Action? Changed;

    public static void Use(AppLanguage language) {
        if (Current == language) return;
        Current = language;
        Changed?.Invoke();
    }

    public static void Use(bool korean) => Use(korean ? AppLanguage.Korean : AppLanguage.English);

    /// <summary>Both sentences given where they are used; translates to Japanese/Chinese when active.</summary>
    public static string Pick(string korean, string english) => Current switch {
        AppLanguage.Korean => korean,
        AppLanguage.English => english,
        _ => string.Equals(korean, english, StringComparison.Ordinal) ? korean : Translations.Lookup(Current, korean, english),
    };

    public static string P(string korean, string english) => Pick(korean, english);
    public static string PF(string korean, string english, params object?[] args) =>
        string.Format(Culture, Pick(korean, english), args);

    /// <summary>The language Windows is in, used until the person picks one.</summary>
    public static AppLanguage WindowsLanguage() => FromWindowsCulture(CultureInfo.CurrentUICulture);

    public static AppLanguage FromWindowsCulture(CultureInfo? culture) {
        if (culture == null) return AppLanguage.English;
        string name = culture.Name;
        string two = culture.TwoLetterISOLanguageName;
        if (two.Equals("ko", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ko", StringComparison.OrdinalIgnoreCase))
            return AppLanguage.Korean;
        if (two.Equals("ja", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
            return AppLanguage.Japanese;
        if (two.Equals("zh", StringComparison.OrdinalIgnoreCase) || name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) {
            if (name.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase)
                || name.Equals("zh-TW", StringComparison.OrdinalIgnoreCase)
                || name.Equals("zh-HK", StringComparison.OrdinalIgnoreCase)
                || name.Equals("zh-MO", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-TW", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-HK", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-MO", StringComparison.OrdinalIgnoreCase))
                return AppLanguage.ChineseTraditional;
            return AppLanguage.ChineseSimplified;
        }
        return AppLanguage.English;
    }

    public static bool WindowsIsKorean() => WindowsLanguage() == AppLanguage.Korean;
}

/// <summary>
/// One piece of screen text in Korean and English, with Japanese and Chinese looked up from <see cref="Translations"/>.
/// Korean is written first, the way people say it; the English follows it closely.
/// Every text made is remembered, so a test can check that none is missing a language.
/// </summary>
public sealed class LocalText {
    static readonly List<LocalText> Made = new();
    readonly Func<AppLanguage, string>? compute;

    public string Ko { get; }
    public string En { get; }

    public LocalText(string ko, string en) {
        Ko = ko;
        En = en;
        lock (Made) Made.Add(this);
    }

    LocalText(string ko, string en, Func<AppLanguage, string> compute) {
        Ko = ko;
        En = en;
        this.compute = compute;
    }

    public static LocalText Bound(LocalText template, params object?[] args) =>
        new(string.Format(CultureInfo.InvariantCulture, template.Ko, args),
            string.Format(CultureInfo.InvariantCulture, template.En, args),
            lang => string.Format(L.Culture, template.In(lang), args));

    public static LocalText Combine(LocalText a, LocalText b, string sep = " ") =>
        new(a.Ko + sep + b.Ko, a.En + sep + b.En, lang => a.In(lang) + sep + b.In(lang));

    public string Now => compute != null ? compute(L.Current) : L.Pick(Ko, En);
    public string In(AppLanguage language) => compute != null ? compute(language) : language switch {
        AppLanguage.Korean => Ko,
        AppLanguage.English => En,
        _ => string.Equals(Ko, En, StringComparison.Ordinal) ? Ko : Translations.Lookup(language, Ko, En),
    };
    public string Format(params object?[] args) => string.Format(L.Culture, Now, args);
    public override string ToString() => Now;

    public static IReadOnlyList<LocalText> All { get { lock (Made) return Made.ToArray(); } }
}

public static class TextRules {
    const char WordJoiner = '⁠';

    /// <summary>
    /// Line breaking may split Korean between any two syllables. This joins the letters of each word with
    /// U+2060 (WORD JOINER) so lines wrap only at spaces, the way people read Korean.
    /// </summary>
    public static string KeepWords(string? value) {
        if (string.IsNullOrEmpty(value)) return value ?? "";
        var result = new System.Text.StringBuilder(value.Length * 2);
        for (int i = 0; i < value.Length; i++) {
            char c = value[i];
            result.Append(c);
            if (i + 1 >= value.Length) break;
            char next = value[i + 1];
            if (IsHangul(c) && !char.IsWhiteSpace(next)) result.Append(WordJoiner);
            else if (!char.IsWhiteSpace(c) && IsHangul(next)) result.Append(WordJoiner);
        }
        return result.ToString();
    }

    static bool IsHangul(char c) => (c >= '가' && c <= '힣') || (c >= 'ㄱ' && c <= 'ㆎ');
}
