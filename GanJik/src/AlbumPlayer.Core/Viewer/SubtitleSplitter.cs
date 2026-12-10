using System.Globalization;
using System.Text;

namespace AlbumPlayer.Core;

public sealed record SttWord(string Word, double StartSec, double EndSec);

public sealed record SttSegment(string Text, double StartSec, double EndSec, double NoSpeechProb);

public sealed record SttChunkResult(
    IReadOnlyList<SttWord> Words,
    IReadOnlyList<SttSegment> Segments,
    string FullText);

public sealed record SttSplitOptions(int MaxChars = 35, double MaxSeconds = 4.5, double PauseSeconds = 0.45) {
    public int EffectiveMaxChars => Math.Max(1, MaxChars);
    public double EffectiveMaxSeconds => Math.Max(0.1, MaxSeconds);
    public double EffectivePauseSeconds => Math.Max(0.0, PauseSeconds);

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

        if (ShouldUseWords(words, options)) {
            SplitFromWords(words, offsetSec, options, entries);
        } else if (keptSegments.Count > 0) {
            SplitFromSegments(keptSegments, offsetSec, options, entries);
        } else if (!string.IsNullOrWhiteSpace(chunk.FullText) && chunk.Segments.Count == 0) {
            // Last-resort fallback if a custom server only returned plain text
            SplitSegmentText(chunk.FullText.Trim(), offsetSec, offsetSec + Math.Max(3.0, options.EffectiveMaxSeconds), options, entries);
        }

        return entries;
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

    static void SplitFromWords(List<SttWord> words, double offsetSec, SttSplitOptions options, List<SrtEntry> entries) {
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
                int eMs = Math.Max(sMs + 200, ToMs(offsetSec + Math.Max(cueStart, cueEnd)));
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

            // If adding this word would exceed maxChars and we already have a substantial cue, flush before it
            if (buf.Length > 0 && buf.Length + trimmed.Length + 1 > maxChars && buf.Length >= maxChars * 0.55) {
                Flush();
            }

            if (cueStart < 0) cueStart = Math.Max(0, w.StartSec);
            cueEnd = Math.Max(cueEnd, Math.Max(w.StartSec, w.EndSec));

            AppendWord(buf, raw, trimmed);

            bool endsSentence = EndsWithAny(trimmed, SentenceEndChars);
            bool hasNext = i + 1 < words.Count;
            double gapToNext = hasNext ? (words[i + 1].StartSec - w.EndSec) : 0;
            bool pauseBreak = hasNext && pauseSec > 0 && gapToNext >= pauseSec;
            bool charBreak = buf.Length >= maxChars;
            bool timeBreak = (cueEnd - cueStart) >= maxSec;

            if (endsSentence || pauseBreak || charBreak || timeBreak) {
                Flush();
            }
        }
        Flush();
    }

    static void AppendWord(StringBuilder buf, string raw, string trimmed) {
        if (buf.Length == 0) {
            buf.Append(trimmed);
            return;
        }
        char prev = buf[buf.Length - 1];
        char next = trimmed[0];
        // Don't insert space before punctuation or between CJK characters without explicit leading whitespace
        bool startsWithSpace = raw.Length > 0 && char.IsWhiteSpace(raw[0]);
        bool nextIsPunct = IsClosingOrPunct(next);
        bool bothCjk = IsCjk(prev) && IsCjk(next);

        if (!nextIsPunct && (startsWithSpace || !bothCjk)) {
            buf.Append(' ');
        }
        buf.Append(trimmed);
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
            SplitSegmentText(text, offsetSec + Math.Max(0, seg.StartSec), offsetSec + Math.Max(seg.StartSec + 0.2, seg.EndSec), options, entries);
        }
    }

    static void SplitSegmentText(string text, double startSec, double endSec, SttSplitOptions options, List<SrtEntry> entries) {
        int maxChars = options.EffectiveMaxChars;
        double maxSec = options.EffectiveMaxSeconds;
        double totalDur = Math.Max(0.2, endSec - startSec);

        if (text.Length <= maxChars && totalDur <= maxSec) {
            int sMs = ToMs(startSec);
            int eMs = Math.Max(sMs + 200, ToMs(endSec));
            entries.Add(new SrtEntry(sMs, eMs, text));
            return;
        }

        // First split by punctuation, then wrap long pieces to maxChars
        var pieces = new List<string>();
        int pos = 0;
        while (pos < text.Length) {
            int remaining = text.Length - pos;
            if (remaining <= maxChars) {
                string tail = text[pos..].Trim();
                if (tail.Length > 0) pieces.Add(tail);
                break;
            }
            // Look for punctuation within [maxChars/3 .. maxChars]
            int bestCut = -1;
            int searchEnd = Math.Min(text.Length - 1, pos + maxChars);
            int searchStart = pos + Math.Max(1, maxChars / 3);
            for (int i = searchEnd; i >= searchStart; i--) {
                if (Array.IndexOf(SoftSplitChars, text[i]) >= 0) {
                    bestCut = i + 1;
                    break;
                }
            }
            // Otherwise look for a whitespace boundary
            if (bestCut < 0) {
                for (int i = searchEnd; i >= searchStart; i--) {
                    if (char.IsWhiteSpace(text[i])) {
                        bestCut = i + 1;
                        break;
                    }
                }
            }
            if (bestCut <= pos) bestCut = Math.Min(text.Length, pos + maxChars);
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
            int eMs = Math.Max(sMs + 200, ToMs(nextSec));
            entries.Add(new SrtEntry(sMs, eMs, pieces[i]));
            curSec = nextSec;
        }
    }

    static int ToMs(double seconds) => Math.Max(0, (int)Math.Round(seconds * 1000.0));

    public static string BuildSrt(IReadOnlyList<SrtEntry> entries) {
        if (entries.Count == 0) return "";
        var sb = new StringBuilder(entries.Count * 56);
        int num = 1;
        for (int i = 0; i < entries.Count; i++) {
            var cur = entries[i];
            string text = (cur.Text ?? "").Trim();
            if (text.Length == 0) continue;
            int start = Math.Max(0, cur.StartMs);
            int end = Math.Max(start + 200, cur.EndMs);
            if (i + 1 < entries.Count) {
                int nextStart = Math.Max(0, entries[i + 1].StartMs);
                if (end > nextStart && nextStart > start + 100) end = nextStart;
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
