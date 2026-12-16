using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

internal sealed record ClipRange(double Start, double Duration) {
    public static readonly ClipRange Full = new(0, 0);
    public static ClipRange FromMs(double start, double end) =>
        new(Math.Round(start) / 1000, Math.Max(1, Math.Round(end) - Math.Round(start)) / 1000);
    [System.Text.Json.Serialization.JsonIgnore] public bool Valid => this == Full || Start is >= 0 and <= int.MaxValue && Duration is > 0 and <= int.MaxValue
        && Math.Round(Start, 3) == Start && Math.Round(Duration, 3) == Duration;
    [System.Text.Json.Serialization.JsonIgnore] public string Label => this == Full ? L.P("전체 영상", "Full video") :
        L.PF("{0:0.###}초부터 {1:0.###}초까지", "{0:0.###}s to {1:0.###}s", Start, Start + Duration);
    [System.Text.Json.Serialization.JsonIgnore] public string Arguments => this == Full ? "" : FormattableString.Invariant($"-ss {Start:0.###} -t {Duration:0.###} ");
    public static string Unnumbered(string name) => Regex.Replace(Path.GetFileNameWithoutExtension(name), @" \(\d+\)$", "");
    public static bool IsResult(string name) => false;
}

internal sealed record AiSource(string Path, FileStamp Stamp, string Identity) {
    public bool Current() => FileIdentity.Of(Path) is { } now && now.Matches(Stamp) && now.CreatedFt == Stamp.CreatedFt;
    public static AiSource? Read(string path) {
        if (FileIdentity.Of(path) is not { IsFolder: false } stamp) return null;
        var id = stamp.FileId != 0 && stamp.VolumeSerial != 0 && FileIdentity.IdsTrusted(path)
            ? $"{stamp.VolumeSerial:X}:{stamp.FileId:X}" : Volumes.RealPath(path);
        return new(path, stamp, id);
    }
}

internal enum AiIntent { Search, Plan, Help, Status, Retry, Explain, Settings, Unknown }

internal sealed record AiRequest(AiIntent Intent, string Title = "", BatchTask? Work = null,
    ClipRange? Range = null, bool? Recursive = null, bool UseMarked = false) {
    internal string? SubtitleTarget { get; init; }
    // Only these locally identified actions can be sent to a planner. The original sentence stays here.
    public string Action => Intent switch { AiIntent.Explain => "explain", AiIntent.Retry => "retry", _ => "plan" };
    public string Scope => Recursive switch { true => "recursive", false => "direct", _ => "keep" };
    public string Description => $"action={Action}, task={Work?.ToString() ?? "keep"}, scope={Scope}";
    public static string Fold(string text) => string.Concat(text.Normalize(NormalizationForm.FormKC)
        .Where(char.IsLetterOrDigit)).ToUpperInvariant();

    public static AiRequest Parse(string text) {
        const RegexOptions opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        var input = text.Trim();
        var quoted = Regex.Match(input, "[‘“\"「]([^’”\"」]+)[’”\"」]");
        string title = quoted.Success ? quoted.Groups[1].Value : "";
        if (quoted.Success) input = input.Remove(quoted.Index, quoted.Length).Trim();
        bool Has(string pattern) => Regex.IsMatch(input, pattern, opt);
        if (Has(@"실패.*(왜|이유|원인)|왜.*실패|explain.*fail")) return new(AiIntent.Explain);
        if (Has(@"^(작업\s*)?(진행(률|상황)?|상태|대기열|어디까지|다\s*됐|status|queue)")) return new(AiIntent.Status);
        if (Has(@"^(?:(?:ai|자막|음성|번역)\s*)?(연결|설정|settings)")) return new(AiIntent.Settings);
        if (Has(@"^(최근\s*)?실패.*(다시|재시도)|^retry|^재시도")) return new(AiIntent.Retry);
        if (Has(@"[?？]|어떻게|알려|사용법|방법|가능해|도움말|how to|help")) return new(AiIntent.Help);
        if (Has(@"하지\s*마|안\s*해|취소|말고|don'?t|cancel|제외하고|삭제|덮어|하지\s*않|빼\s*줘") ||
            Regex.Replace(input, @"하위\s*폴더(는|를)?\s*빼고|한글\s*자막은\s*빼고", "").Contains("빼고"))
            return new(AiIntent.Unknown);

        bool? recursive = Has(@"하위\s*폴더(는|를)?\s*(빼고|제외)|exclude subfolders") ? false :
            Has(@"하위\s*폴더|subfolders|recursive") ? true : null;
        bool marked = Has(@"(선택한|현재|이|지금|고른|표시한)\s*구간|marked range");
        ClipRange? range = Has(@"전체\s*(영상|복원|로)|full video") ? ClipRange.Full : null;
        const string pos = @"(?:\d{1,6}:)?\d{1,6}(?::\d{1,2})?(?:\.\d{1,3})?";
        var seconds = Regex.Match(input, $@"(?<![\d:.-])(?<s>{pos})\s*(?:초|s)?\s*(?<sep>부터|에서|[-–~]|to)\s*(?<d>{pos})(?![\d:.])\s*(?:초|s)?\s*(?<end>까지|동안)?", opt);
        if (seconds.Success && seconds.Groups["sep"].Value is "-" or "–" or "~" &&
            seconds.Value.IndexOfAny([':', '초', 's', 'S']) < 0) seconds = Match.Empty;
        if (seconds.Success) {
            static double Sec(string value) => value.Split(':').Aggregate(0d, (n, v) => n * 60 + double.Parse(v, CultureInfo.InvariantCulture));
            double s = Sec(seconds.Groups["s"].Value), d = Sec(seconds.Groups["d"].Value);
            if (seconds.Groups["end"].Value == "까지" || seconds.Groups["sep"].Value != "부터" && seconds.Groups["end"].Value != "동안") d -= s;
            range = new(s, Math.Round(d, 3));
            if (d <= 0 || !range.Valid || marked) return new(AiIntent.Unknown);
            input = input.Remove(seconds.Index, seconds.Length);
        }
        if (Has(@"\d\s*(초|분|시간|:)|\d+\s*[-–~]\s*\d+\s*초|일부만|일부분") ||
            !marked && Has(@"구간") && range == null) return new(AiIntent.Unknown);

        string query = input;
        bool Take(string regex) {
            var updated = Regex.Replace(query, regex, " ", opt);
            if (query == updated) return false;
            query = updated;
            return true;
        }
        Take(@"하위\s*폴더(는|를)?\s*(까지|포함|빼고|제외|도)?|(?:exclude |including )?subfolders|recursive|한글\s*자막은\s*빼고");
        Take(@"(선택한|현재|이|지금|고른|표시한)\s*구간(만|을)?|marked range|전체\s*(영상|로)|full video");
        bool personalTask = false;
        bool summary = Take(@"(?:자막\s*)?요약|summari[sz]e");
        string? lang = Take(@"영어로\s*(?=번역)|(?<=translate)\s*(?:into|to)\s*English") ? "en" :
            Take(@"(?:한국어|한글)로\s*(?=번역)|(?<=translate)\s*(?:into|to)\s*Korean") ? "ko" : null;
        bool both = Take(@"자막\s*(?:만들고|생성하고|생성\s*및|만들어서|만들기와|만들어\s*서)\s*(?:한국어로\s*)?번역");
        bool translate = Take(@"(?:기존\s*)?(?:원문\s*)?(?:자막(?:만|을)?\s*)?(?:한글로\s*|한국어로\s*)?번역|translate");
        bool hear = Take(@"(?:원문\s*)?자막(?:만)?(?:\s*만들(?:어|기|고)?)?(?:\s*생성)?|음성\s*인식|transcribe|subtitles");
        bool voice = Take(@"(?:대화|목소리)\s*(?:소리)?\s*(?:추출|뽑아)|extract dialogue");
        bool smooth = Take(@"(?:영상\s*)?(?:프레임\s*)?보간|interpolate");
        bool color = Take(@"(?:사진\s*)?색\s*보정|restore colors");
        bool remote = false;
        bool classify = Take(@"사진\s*분류|classify photos?");
        bool person = Take(@"(?:인물\s*)?배경\s*(?:지우기|지워|제거)|remove background");
        bool erase = Take(@"(?:사진에\s*있는\s*)?(?:글자|물체|일부|선택\s*영역)(?:를|을)?\s*지(?:우(?:고\s*싶어|기|세요)?|워)|erase");
        bool scale = Take(@"영상\s*확대|upscale video");
        bool enlarge = Take(@"사진\s*2배\s*확대|enlarge photo");
        bool videoNoise = Take(@"영상\s*노이즈\s*(?:완화|줄이기|제거)|denoise video");
        bool videoDouble = Take(@"영상\s*2배\s*확대|enlarge video 2x");
        bool denoise = Take(@"(?:사진\s*)?노이즈\s*(?:완화|줄이기|제거)|denoise photo");
        bool quad = Take(@"사진\s*4배\s*확대");
        if (remote || personalTask || person || classify || videoNoise || videoDouble || denoise || quad || range != null || marked) return new(AiIntent.Unknown);
        var kinds = new List<BatchTask>();
        if (summary) kinds.Add(BatchTask.Summary);
        if (both || translate && hear) kinds.Add(BatchTask.Both);
        else if (translate) kinds.Add(BatchTask.Translate);
        else if (hear) kinds.Add(BatchTask.Recognise);
        if (voice) kinds.Add(BatchTask.Voice);
        if (smooth) kinds.Add(BatchTask.Smooth);
        if (color) kinds.Add(BatchTask.Restore);
        if (erase) kinds.Add(BatchTask.Edit);
        if (scale) kinds.Add(BatchTask.VideoScale);
        if (enlarge) kinds.Add(BatchTask.Enlarge);
        if (kinds.Count > 1 || (range != null || marked) && kinds.Count > 0 && !personalTask) return new(AiIntent.Unknown);

        Take(@"^(?:선택한|고른|현재|이|지금\s*보는|보고\s*있는)\s*(?:파일|사진|영상|동영상|작품)(?:으로|을|에서|의)?\s*|^(?:이거|선택한\s*것|이걸|파일\s*이름|파일명|제목|작품명)\s*");
        Take(@"(?:찾아(?:서)?|검색(?:해서)?)\s*(?:해\s*)?(?:줘|주세요)?\s*$");
        if (kinds.Count > 0 || range != null || marked) {
            Take(@"(?<!\S)(?:\s*(?>만|을|를|으로|로|복원|해줘|해|줘|주세요|부탁해요|부탁해|시작|진행|바꿔|변경|only|please|[.!]))+\s*$");
        }
        query = query.Trim(' ', '\'', '"', '‘', '’', '“', '”', '「', '」', ',', '.');
        if (title.Length != 0) {
            if (query.Length != 0) return new(AiIntent.Unknown);
            query = title;
        }
        if (FileKinds.Of(query) is MediaKind.Video or MediaKind.Photo) query = Path.GetFileNameWithoutExtension(query);
        return new(kinds.Count > 0 || range != null || marked || recursive != null ? AiIntent.Plan : AiIntent.Search,
            query, kinds.Count == 1 ? kinds[0] : null, range, recursive, marked) { SubtitleTarget = lang };
    }
}
