using System.Globalization;
using System.Text;

namespace AlbumPlayer.Core;

public sealed record SttWord(string Word, double StartSec, double EndSec);

public sealed record SttSegment(string Text, double StartSec, double EndSec, double NoSpeechProb);

public sealed record SttChunkResult(
    IReadOnlyList<SttWord> Words,
    IReadOnlyList<SttSegment> Segments,
    string FullText) {
    /// <summary>The language the service heard ("ja", "ko", …), "" when it did not say.</summary>
    public string Language { get; init; } = "";
}

public sealed record SttSplitOptions(int MaxChars = 35, double MaxSeconds = 4.5, double PauseSeconds = 0.45) {
    public int EffectiveMaxChars => Math.Max(1, MaxChars);
    public double EffectiveMaxSeconds => Math.Max(0.1, MaxSeconds);
    public double EffectivePauseSeconds => Math.Max(0.0, PauseSeconds);
    // Disabling pause-based wrapping does not establish that two fragments across silence are one word.
    public double JoinGapSeconds => EffectivePauseSeconds > 0 ? EffectivePauseSeconds : AppSettings.SttPauseSeconds.Default;

    public static SttSplitOptions From(SettingsSnapshot settings) => new(
        settings.Get(AppSettings.SttMaxChars),
        settings.Get(AppSettings.SttMaxSeconds),
        settings.Get(AppSettings.SttPauseSeconds));
}

public sealed record SrtEntry(int StartMs, int EndMs, string Text);

/// <summary>
/// Turns Whisper verbose_json word/segment timestamps into short, readable .srt subtitle cues.
/// Handles sentence punctuation, word pauses, max characters/duration, CJK/segment fallback,
/// and Whisper silence hallucination filtering.
/// </summary>
public static class SubtitleSplitter {
    const double HallucinationNoSpeechThreshold = 0.85;

    static readonly char[] SentenceEndChars = ['.', '?', '!', '。', '？', '！', '…'];
    static readonly char[] SoftSplitChars = ['。', '？', '！', '.', '?', '!', '、', ',', '，', ';', '；'];

    static readonly string[] KnownHallucinations = [
        "시청해 주셔서 감사합니다", "시청해주셔서 감사합니다", "구독과 좋아요",
        "mbc 뉴스", "이덕영입니다", "자막 제공", "한글자막",
        "thank you for watching", "thanks for watching", "subtitles by",
        "amara.org", "ご視聴ありがとうございました",
    ];

    public static List<SrtEntry> SplitChunk(SttChunkResult chunk, double offsetSec, SttSplitOptions options) {
        var entries = new List<SrtEntry>();
        var droppedRanges = new List<(double Start, double End)>();
        var keptSegments = new List<SttSegment>();

        foreach (var seg in chunk.Segments) {
            if (IsHallucination(seg)) {
                droppedRanges.Add((seg.StartSec, seg.EndSec));
            } else if (!string.IsNullOrWhiteSpace(seg.Text)) {
                keptSegments.Add(seg);
            }
        }

        // Filter out words falling inside hallucinated silence segments
        var words = new List<SttWord>(chunk.Words.Count);
        foreach (var w in chunk.Words) {
            if (string.IsNullOrWhiteSpace(w.Word)) continue;
            double mid = (w.StartSec + w.EndSec) * 0.5;
            if (InAnyRange(mid, droppedRanges)) continue;
            words.Add(w);
        }

        if (words.Count > 0 && (ShouldUseWords(words, options) || keptSegments.Count == 0)) {
            var replies = keptSegments.Where(s => Bare(s.Text.Trim()) is "네" or "예" or "응")
                .Select(s => ToMs(s.StartSec)).ToHashSet();
            SplitFromWords(WholeWords(words, chunk.FullText, keptSegments, options), replies, offsetSec, options, entries);
        } else if (keptSegments.Count > 0) {
            SplitFromSegments(keptSegments, offsetSec, options, entries);
        } else if (!string.IsNullOrWhiteSpace(chunk.FullText) && chunk.Segments.Count == 0) {
            // Last-resort fallback if a custom server only returned plain text
            SplitSegmentText(chunk.FullText.Trim(), offsetSec, offsetSec + Math.Max(3.0, options.EffectiveMaxSeconds), options, entries);
        }

        JoinEndings(entries, options);
        // A recognizer may give multiple cues the exact same starting timestamp. Preserve the
        // order and divide the available span instead of letting the player display them on top of one another.
        for (int i = 0; i < entries.Count;) {
            int start = entries[i].StartMs, end = entries[i].EndMs;
            int after = i + 1;
            while (after < entries.Count && entries[after].StartMs == start)
                end = Math.Max(end, entries[after++].EndMs);
            if (after < entries.Count && entries[after].StartMs > start) end = Math.Min(end, entries[after].StartMs);
            if (after > i + 1 || entries[i].EndMs != end) {
                long span = Math.Max(after - i, end - start);
                for (int j = i; j < after; j++) entries[j] = entries[j] with {
                    StartMs = start + (int)(span * (j - i) / (after - i)),
                    EndMs = start + (int)(span * (j + 1 - i) / (after - i))
                };
            }
            i = after;
        }
        return entries;
    }

    // Without reliable spacing, accept only the two halves of a known Korean ending.
    // A short reply such as 네 is a complete utterance in its own right.
    static readonly (string Left, string Right)[] Endings = [
        ("거", "든"), ("거", "든요"), ("거든", "요"), ("잖아", "요"),
        ("잖", "아요"), ("잖", "아"), ("했어", "요"), ("했는", "데"),
        ("습니", "다"), ("입니", "다"), ("합니", "다"), ("됩니", "다"),
        ("습니", "까"), ("입니", "까"), ("합니", "까"), ("됩니", "까"),
        ("습", "니다"), ("입", "니다"), ("합", "니다"), ("됩", "니다"),
        ("습", "니까"), ("입", "니까"), ("합", "니까"), ("됩", "니까"),
    ];

    public static bool MayNeedEnding(string left) =>
        Endings.Any(pair => left.EndsWith(pair.Left, StringComparison.Ordinal));

    static string Bare(string right) {
        int end = right.Length;
        while (end > 0 && (IsClosingOrPunct(right[end - 1]) || right[end - 1] is '"' or '”' or '’')) end--;
        return right[..end];
    }

    public static bool MayBeEnding(string right) {
        string bare = Bare(right);
        return Endings.Any(pair => pair.Right == bare);
    }

    static bool Continues(string left, string right) {
        if (left.Length == 0 || right.Length == 0 || !Hangul(left[^1]) || !Hangul(right[0])) return false;
        string bare = Bare(right);
        return Endings.Any(pair => pair.Right == bare && left.EndsWith(pair.Left, StringComparison.Ordinal));
    }

    static bool Hangul(char c) => c is >= '가' and <= '힣';

    public static SrtEntry? JoinEnding(SrtEntry left, SrtEntry right, SttSplitOptions options) =>
        right.StartMs >= left.StartMs && right.StartMs - left.EndMs < options.JoinGapSeconds * 1000 &&
        Continues(left.Text.TrimEnd(), right.Text.TrimStart())
            ? new(left.StartMs, Math.Max(left.EndMs, right.EndMs), left.Text.TrimEnd() + right.Text.TrimStart())
            : null;

    // Only for generated lines in chronological order, never a file with manually specified timings.
    public static List<SrtEntry> JoinEndings(List<SrtEntry> entries, SttSplitOptions options) {
        int count = 0;
        for (int i = 0; i < entries.Count; i++) {
            var next = entries[i];
            if (count > 0 && JoinEnding(entries[count - 1], next, options) is { } joined) entries[count - 1] = joined;
            else entries[count++] = next;
        }
        if (count < entries.Count) entries.RemoveRange(count, entries.Count - count);
        return entries;
    }

    // Some services strip spaces from every token, others return syllables of the same word.
    // Use the transcript's spaces only if the tokens align, including any punctuation.
    static bool[]? JoinedInText(List<SttWord> words, string text) {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var joined = new bool[words.Count];
        int at = 0;
        for (int i = 0; i < words.Count; i++) {
            int before = at;
            while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
            var token = words[i].Word.AsSpan().Trim();
            if (!text.AsSpan(at).StartsWith(token, StringComparison.Ordinal)) return null;
            joined[i] = i > 0 && at == before;
            at += token.Length;
        }
        return text.AsSpan(at).Trim().IsEmpty ? joined : null;
    }

    static List<SttWord> WholeWords(List<SttWord> words, string text, List<SttSegment> segments, SttSplitOptions options) {
        if (words.Count < 2) return words;
        var joins = JoinedInText(words, text) ?? JoinedInText(words, string.Join(' ', segments.Select(s => s.Text)));
        var whole = new List<SttWord>(words.Count);
        for (int i = 0; i < words.Count; i++) {
            var word = words[i];
            string right = word.Word.Trim();
            if (whole.Count > 0) {
                var prior = whole[^1];
                string left = prior.Word.TrimEnd();
                bool oneWord = joins?[i] == true && Hangul(left[^1]) && Hangul(right[0]);
                if (ToMs(word.StartSec) - ToMs(prior.EndSec) < options.JoinGapSeconds * 1000 &&
                    (oneWord || Continues(left, right) || right.All(IsClosingOrPunct))) {
                    whole[^1] = new(left + right, prior.StartSec, Math.Max(prior.EndSec, word.EndSec));
                    continue;
                }
            }
            whole.Add(word);
        }
        return whole;
    }

    static bool IsHallucination(SttSegment seg) {
        string trimmed = (seg.Text ?? "").Trim();
        if (trimmed.Length == 0) return true;
        if (seg.NoSpeechProb < HallucinationNoSpeechThreshold) return false;

        double dur = Math.Max(0, seg.EndSec - seg.StartSec);
        string lower = trimmed.ToLowerInvariant();
        foreach (string phrase in KnownHallucinations) {
            if (lower.Contains(phrase, StringComparison.Ordinal)) return true;
        }
        // Very short or repetitive text under high no_speech_prob (>= 0.85)
        if (trimmed.Length <= 30 || dur <= 3.0) return true;
        if (LooksRepetitive(trimmed)) return true;
        return false;
    }

    static bool LooksRepetitive(string text) {
        var parts = text.Split([' ', '\t', ',', '.', '!', '?', '。', '、'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4) return false;
        int same = 0;
        for (int i = 1; i < parts.Length; i++) {
            if (string.Equals(parts[i], parts[i - 1], StringComparison.OrdinalIgnoreCase)) same++;
        }
        return same >= parts.Length / 2;
    }

    static bool InAnyRange(double sec, List<(double Start, double End)> ranges) {
        for (int i = 0; i < ranges.Count; i++) {
            var (s, e) = ranges[i];
            if (sec >= s - 0.05 && sec <= e + 0.05) return true;
        }
        return false;
    }

    static bool ShouldUseWords(List<SttWord> words, SttSplitOptions options) {
        if (words.Count == 0) return false;
        // Detect CJK unspaced giant blobs where word timestamps collapsed whole sentences into huge tokens
        int maxTokenLen = 0;
        int totalLen = 0;
        foreach (var w in words) {
            int len = w.Word.Trim().Length;
            if (len > maxTokenLen) maxTokenLen = len;
            totalLen += len;
        }
        double avgLen = (double)totalLen / words.Count;
        if (maxTokenLen > options.EffectiveMaxChars * 2 && avgLen > 18) return false;
        return true;
    }

    static void SplitFromWords(List<SttWord> words, HashSet<int> replies, double offsetSec, SttSplitOptions options, List<SrtEntry> entries) {
        int maxChars = options.EffectiveMaxChars;
        double maxSec = options.EffectiveMaxSeconds;
        double pauseSec = options.EffectivePauseSeconds;

        var buf = new StringBuilder(maxChars + 16);
        double cueStart = -1;
        double cueEnd = -1;

        void Flush() {
            string text = buf.ToString().Trim();
            if (text.Length > 0 && cueStart >= 0) {
                int sMs = ToMs(offsetSec + cueStart);
                int eMs = ToMs(offsetSec + Math.Max(cueStart, cueEnd));
                if (eMs <= sMs) eMs = sMs + 200;
                entries.Add(new SrtEntry(sMs, eMs, text));
            }
            buf.Clear();
            cueStart = -1;
            cueEnd = -1;
        }

        for (int i = 0; i < words.Count; i++) {
            var w = words[i];
            string raw = w.Word;
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) continue;

            bool reply = replies.Contains(ToMs(w.StartSec)) && Bare(trimmed) is "네" or "예" or "응";
            bool space = buf.Length > 0 && NeedsSpace(buf[^1], raw, trimmed);
            if (buf.Length > 0 && (reply || buf.Length + trimmed.Length + (space ? 1 : 0) > maxChars ||
                Math.Max(w.StartSec, w.EndSec) - cueStart > maxSec)) Flush();

            // A service may give a whole phrase one timestamp.
            if (buf.Length == 0 && (trimmed.Length > maxChars || w.EndSec - w.StartSec > maxSec) &&
                (trimmed.Any(char.IsWhiteSpace) || trimmed.Length > maxChars && !trimmed.All(Hangul))) {
                SplitSegmentText(trimmed, offsetSec + Math.Max(0, w.StartSec), offsetSec + w.EndSec, options, entries);
                continue;
            }

            if (cueStart < 0) cueStart = Math.Max(0, w.StartSec);
            cueEnd = Math.Max(cueEnd, Math.Max(w.StartSec, w.EndSec));

            if (space && buf.Length > 0) buf.Append(' ');
            buf.Append(trimmed);

            bool endsSentence = EndsWithAny(trimmed, SentenceEndChars);
            bool hasNext = i + 1 < words.Count;
            bool pauseBreak = hasNext && pauseSec > 0 && ToMs(words[i + 1].StartSec) - ToMs(w.EndSec) >= pauseSec * 1000;
            bool charBreak = buf.Length >= maxChars;
            bool timeBreak = (cueEnd - cueStart) >= maxSec;

            if (reply || endsSentence || pauseBreak || charBreak || timeBreak) {
                Flush();
            }
        }
        Flush();
    }

    static bool NeedsSpace(char prev, string raw, string trimmed) {
        char next = trimmed[0];
        // Don't insert space before punctuation or between CJK characters without explicit leading whitespace
        bool startsWithSpace = raw.Length > 0 && char.IsWhiteSpace(raw[0]);
        bool nextIsPunct = IsClosingOrPunct(next);
        bool bothCjk = IsCjk(prev) && IsCjk(next);

        return !nextIsPunct && (startsWithSpace || !bothCjk);
    }

    static bool IsClosingOrPunct(char c) =>
        c is '.' or ',' or '?' or '!' or ':' or ';' or ')' or ']' or '}' or '。' or '、' or '？' or '！' or '，' or '」' or '』' or '）' or '…';

    static bool IsCjk(char c) =>
        (c >= 0x3040 && c <= 0x30FF) || // Hiragana & Katakana
        (c >= 0x4E00 && c <= 0x9FFF) || // CJK Unified Ideographs
        (c >= 0x3400 && c <= 0x4DBF) || // CJK Extension A
        (c >= 0xFF00 && c <= 0xFFEF);   // Fullwidth forms

    static bool EndsWithAny(string s, char[] chars) {
        if (s.Length == 0) return false;
        char last = s[s.Length - 1];
        // Also check one character before closing quote/bracket
        if (last is '"' or '\'' or '”' or '’' or '」' or '』' or ')' && s.Length >= 2)
            last = s[s.Length - 2];
        for (int i = 0; i < chars.Length; i++) if (last == chars[i]) return true;
        return false;
    }

    static void SplitFromSegments(List<SttSegment> segments, double offsetSec, SttSplitOptions options, List<SrtEntry> entries) {
        foreach (var seg in segments) {
            string text = (seg.Text ?? "").Replace("\r\n", " ").Replace('\n', ' ').Trim();
            if (text.Length == 0) continue;
            SplitSegmentText(text, offsetSec + Math.Max(0, seg.StartSec), offsetSec + seg.EndSec, options, entries);
        }
    }

    static void SplitSegmentText(string text, double startSec, double endSec, SttSplitOptions options, List<SrtEntry> entries) {
        int maxChars = options.EffectiveMaxChars;
        double maxSec = options.EffectiveMaxSeconds;
        if (endSec <= startSec) endSec = startSec + 0.2;
        double totalDur = endSec - startSec;

        if (text.Length <= maxChars && totalDur <= maxSec) {
            int sMs = ToMs(startSec);
            int eMs = Math.Max(sMs + 1, ToMs(endSec));
            entries.Add(new SrtEntry(sMs, eMs, text));
            return;
        }

        // No word clock: apportion the segment by text length, preferring complete words.
        int target = totalDur <= maxSec ? maxChars :
            Math.Min(maxChars, Math.Max(1, (int)Math.Ceiling(text.Length * maxSec / totalDur)));
        var pieces = new List<string>();
        int pos = 0;
        while (pos < text.Length) {
            int remaining = text.Length - pos;
            if (remaining <= target) {
                string tail = text[pos..].Trim();
                if (tail.Length > 0) pieces.Add(tail);
                break;
            }
            // Prefer a punctuation break in the latter part of the available space.
            int bestCut = -1;
            int searchEnd = Math.Min(text.Length - 1, pos + target);
            int searchStart = pos + Math.Max(1, target / 3);
            for (int i = searchEnd; i >= searchStart; i--) {
                if (Array.IndexOf(SoftSplitChars, text[i]) >= 0) {
                    bestCut = i + 1;
                    break;
                }
            }
            // Otherwise look for a whitespace boundary
            if (bestCut < 0) {
                for (int i = searchEnd; i > pos; i--) {
                    if (char.IsWhiteSpace(text[i])) {
                        bestCut = i + 1;
                        break;
                    }
                }
            }
            if (bestCut <= pos) {
                bestCut = Math.Min(text.Length, pos + target);
                // A single Korean word may outgrow either target. For scripts using spaces, a
                // long duration alone is also insufficient reason to cut a word in half.
                static bool Letter(char c) => char.IsLetter(c) && !IsCjk(c);
                if (bestCut < text.Length && Letter(text[bestCut - 1]) && Letter(text[bestCut]))
                    while (bestCut < text.Length && Letter(text[bestCut])) bestCut++;
                if (bestCut < text.Length && char.IsLowSurrogate(text[bestCut])) bestCut++;
                while (bestCut < text.Length && IsClosingOrPunct(text[bestCut])) bestCut++;
            }
            string part = text[pos..bestCut].Trim();
            if (part.Length > 0) pieces.Add(part);
            pos = bestCut;
            while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++;
        }

        if (pieces.Count == 0) return;
        int totalChars = 0;
        foreach (string p in pieces) totalChars += Math.Max(1, p.Length);

        double curSec = startSec;
        for (int i = 0; i < pieces.Count; i++) {
            double share = (double)Math.Max(1, pieces[i].Length) / totalChars;
            double nextSec = i == pieces.Count - 1 ? endSec : curSec + totalDur * share;
            int sMs = ToMs(curSec);
            int eMs = Math.Max(sMs + 1, ToMs(nextSec));
            entries.Add(new SrtEntry(sMs, eMs, pieces[i]));
            curSec = nextSec;
        }
    }

    static int ToMs(double seconds) => Math.Max(0, (int)Math.Round(seconds * 1000.0));

    public static string BuildSrt(IReadOnlyList<SrtEntry> entries, bool preserveTimes = false) {
        if (entries.Count == 0) return "";
        var sb = new StringBuilder(entries.Count * 56);
        int num = 1;
        for (int i = 0; i < entries.Count; i++) {
            var cur = entries[i];
            string text = (cur.Text ?? "").Trim();
            if (text.Length == 0) continue;
            int start = Math.Max(0, cur.StartMs);
            int end = Math.Max(start + 1, cur.EndMs);
            if (!preserveTimes && i + 1 < entries.Count) {
                int nextStart = Math.Max(0, entries[i + 1].StartMs);
                if (end > nextStart && nextStart > start) end = nextStart;
            }
            sb.Append(num++).Append("\r\n")
              .Append(FormatSrtTime(start)).Append(" --> ").Append(FormatSrtTime(end)).Append("\r\n")
              .Append(text.Replace("\r\n", "\n").Replace("\n", "\r\n")).Append("\r\n\r\n");
        }
        return sb.ToString();
    }

    public static string FormatSrtTime(int ms) {
        var t = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}");
    }
}
