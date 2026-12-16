using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace AlbumPlayer.Core;

public enum SubtitleKind { Smi, Srt, Vtt, Ass }

/// <summary>One time written in a subtitle file. Saving replaces only these numbers, so tags, styles and line
/// endings stay as they were.</summary>
public sealed class SubtitleSlot {
    public int Offset, Length, Original, Ms;
    public string Token = "";
}

public sealed class SubtitleCue {
    public const int LastLineHold = 4000;   // an SMI file has no end time for its very last line
    public string Group = "";
    public required SubtitleSlot Start;
    public SubtitleSlot? End;
    public int TextOffset, TextLength;
    public string Text = "", OriginalText = "", RawText = "", PlayerText = "";
    public bool Edited;
    public int StartMs => Start.Ms;
    public int EndMs => End?.Ms ?? Start.Ms + LastLineHold;
}

/// <summary>
/// A subtitle file read into lines (SMI, SRT, VTT, ASS / SSA): the player can show them, but can't list their
/// lines, move them all at once or write them back. This is the old app's Subtitles.cs without the disk: it is
/// given the file's bytes and gives back bytes to write. Everything the person does not change is kept exactly.
/// </summary>
public sealed class SubtitleFile {
    public string Path { get; }
    public SubtitleKind Kind { get; }
    public string Raw { get; private set; } = "";
    public List<SubtitleSlot> Slots { get; } = new();
    public List<SubtitleCue> AllCues { get; } = new();
    public List<string> Groups { get; } = new();
    public Dictionary<string, string> GroupNames { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string ActiveGroup { get; set; } = "";
    /// <summary>The file's size and time when it was read, to notice someone else changing it before a save.</summary>
    public long StampLength { get; set; }
    public long StampTime { get; set; }
    public bool Extracted { get; set; }

    Encoding encoding = new UTF8Encoding(false, true);
    byte[] prefix = [];
    readonly Stack<(int[] Times, string[] Texts)> history = new();

    public List<SubtitleCue> Cues => AllCues.Where(c => c.Group == ActiveGroup).ToList();
    public bool Dirty => Slots.Any(s => s.Ms != s.Original) || AllCues.Any(c => c.Edited);
    public bool CanUndo => history.Count > 0;
    public string EncodingName => encoding.WebName;

    SubtitleFile(string path, SubtitleKind kind) { Path = path; Kind = kind; }

    public static SubtitleKind KindOf(string path) {
        string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return ext is ".smi" or ".sami" ? SubtitleKind.Smi : ext == ".vtt" ? SubtitleKind.Vtt : ext is ".ass" or ".ssa" ? SubtitleKind.Ass : SubtitleKind.Srt;
    }

    /// <summary>Reads a subtitle from its bytes. Null when no line was found in it.</summary>
    public static SubtitleFile? Parse(string path, byte[] bytes, long stampTime = 0) {
        var file = new SubtitleFile(path, KindOf(path)) { StampLength = bytes.Length, StampTime = stampTime };
        file.Decode(bytes);
        if (file.Kind == SubtitleKind.Smi) file.ParseSmi();
        else if (file.Kind == SubtitleKind.Ass) file.ParseAss();
        else file.ParseTimed();
        return file.AllCues.Count == 0 ? null : file;
    }

    static bool providerReady;

    void Decode(byte[] bytes) {
        Encoding? marked = null;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) { marked = new UTF8Encoding(false, true); prefix = bytes[..3]; }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) { marked = new UnicodeEncoding(false, false, true); prefix = bytes[..2]; }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) { marked = new UnicodeEncoding(true, false, true); prefix = bytes[..2]; }
        if (marked != null) {
            encoding = marked;
            try { Raw = marked.GetString(bytes, prefix.Length, bytes.Length - prefix.Length); return; } catch (ArgumentException) { prefix = []; }
        }
        try {
            encoding = new UTF8Encoding(false, true);
            Raw = encoding.GetString(bytes);
        } catch (ArgumentException) {
            // Older Korean subtitles. Saving must never replace a character it can't write with "?".
            if (!providerReady) { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); providerReady = true; }
            encoding = Encoding.GetEncoding(949, new EncoderExceptionFallback(), new DecoderReplacementFallback("�"));
            Raw = encoding.GetString(bytes);
        }
    }

    SubtitleSlot Slot(int offset, int length, int ms) {
        var slot = new SubtitleSlot { Offset = offset, Length = length, Original = ms, Ms = ms, Token = Raw.Substring(offset, length) };
        Slots.Add(slot);
        return slot;
    }

    void Finish() {
        foreach (string group in AllCues.Select(c => c.Group).Distinct()) Groups.Add(group);
        // The language with the most Korean in it first; else the first one in the file.
        ActiveGroup = Groups.OrderByDescending(g => AllCues.Where(c => c.Group == g).Sum(c => c.Text.Count(IsHangul))).ThenBy(g => Groups.IndexOf(g)).FirstOrDefault() ?? "";
    }

    static bool IsHangul(char c) => c >= 0xAC00 && c <= 0xD7A3;

    // SRT and WebVTT share their shape: a time line, then text until a blank line.
    static readonly Regex TimeLine = new(@"^[ \t]*((?:\d+:)?\d{1,2}:\d{2}[,.]\d{1,3})[ \t]*-->[ \t]*((?:\d+:)?\d{1,2}:\d{2}[,.]\d{1,3})[^\r\n]*(?:\r?\n|\z)", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    void ParseTimed() {
        foreach (Match m in TimeLine.Matches(Raw)) {
            var start = Slot(m.Groups[1].Index, m.Groups[1].Length, Clock(m.Groups[1].Value));
            var end = Slot(m.Groups[2].Index, m.Groups[2].Length, Clock(m.Groups[2].Value));
            int from = m.Index + m.Length, at = from, last = from;
            while (at < Raw.Length) {
                int stop = at;
                while (stop < Raw.Length && Raw[stop] != '\n' && Raw[stop] != '\r') stop++;
                if (string.IsNullOrWhiteSpace(Raw.Substring(at, stop - at))) break;
                last = stop;
                at = stop;
                if (at < Raw.Length && Raw[at] == '\r') at++;
                if (at < Raw.Length && Raw[at] == '\n') at++;
            }
            string body = Raw.Substring(from, last - from), text = Plain(body);
            AllCues.Add(new SubtitleCue { Start = start, End = end, TextOffset = from, TextLength = last - from, RawText = body, Text = text, OriginalText = text, PlayerText = OwnFont(body.Replace("\r\n", "\n")) });
        }
        Finish();
    }

    static readonly Regex Tag = new(@"<[^>]*>", RegexOptions.CultureInvariant);
    static readonly Regex AssOverride = new(@"\{\\[^}]*\}", RegexOptions.CultureInvariant);

    static string Plain(string body) {
        string text = AssOverride.Replace(Tag.Replace(body.Replace("\r\n", "\n"), ""), "");
        return string.Join("\n", WebUtility.HtmlDecode(text).Split('\n').Select(l => l.Replace(' ', ' ').Trim()).Where(l => l.Length > 0));
    }

    static int Clock(string token) {
        double seconds = 0;
        foreach (string part in token.Replace(',', '.').Split(':')) seconds = seconds * 60 + double.Parse(part, CultureInfo.InvariantCulture);
        return (int)Math.Round(seconds * 1000);
    }

    // ASS keeps its fields in the order given by the Format line of [Events].
    static readonly Regex AssLine = new(@"^Dialogue:[ \t]*([^\r\n]*)", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    static readonly Regex AssEvents = new(@"\[Events\][\s\S]*?^Format:[ \t]*([^\r\n]*)", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    void ParseAss() {
        int startField = 1, endField = 2, textField = 9;
        var events = AssEvents.Match(Raw);
        if (events.Success) {
            var names = events.Groups[1].Value.Split(',').Select(n => n.Trim().ToLowerInvariant()).ToList();
            if (names.Contains("start") && names.Contains("end") && names.Contains("text")) {
                startField = names.IndexOf("start"); endField = names.IndexOf("end"); textField = names.IndexOf("text");
            }
        }
        foreach (Match m in AssLine.Matches(Raw)) {
            int at = m.Groups[1].Index, stop = at + m.Groups[1].Length;
            var offsets = new List<int> { at };
            for (int i = at; i < stop && offsets.Count <= textField; i++) if (Raw[i] == ',') offsets.Add(i + 1);
            if (offsets.Count <= textField) continue;
            (int Begin, int Length) Field(int n) {
                int begin = offsets[n], finish = n + 1 < offsets.Count ? offsets[n + 1] - 1 : stop;
                while (begin < finish && Raw[begin] == ' ') begin++;
                while (finish > begin && Raw[finish - 1] == ' ') finish--;
                return (begin, finish - begin);
            }
            var a = Field(startField);
            var b = Field(endField);
            int startMs, endMs;
            try { startMs = Clock(Raw.Substring(a.Begin, a.Length)); endMs = Clock(Raw.Substring(b.Begin, b.Length)); } catch (FormatException) { continue; }
            var start = Slot(a.Begin, a.Length, startMs);
            var end = Slot(b.Begin, b.Length, endMs);
            int from = offsets[textField];
            string body = Raw.Substring(from, stop - from);
            string text = Plain(body.Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " "));
            AllCues.Add(new SubtitleCue { Start = start, End = end, TextOffset = from, TextLength = stop - from, RawText = body, Text = text, OriginalText = text });
        }
        Finish();
    }

    static readonly Regex SyncTag = new(@"<SYNC\b[^>]*?\bStart\s*=\s*[""']?(-?\d+)[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex ParaTag = new(@"<P\b([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex ClassName = new(@"\bClass\s*=\s*[""']?([\w-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex StyleName = new(@"\.([\w-]+)\s*\{[^}]*?\bName\s*:\s*([^;}]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    sealed class SmiPart { public required SubtitleSlot Slot; public int Offset, Length; public string Body = ""; }

    void ParseSmi() {
        foreach (Match style in StyleName.Matches(Raw)) GroupNames[style.Groups[1].Value] = style.Groups[2].Value.Trim();
        var syncs = SyncTag.Matches(Raw);
        int close = Raw.LastIndexOf("</BODY", StringComparison.OrdinalIgnoreCase);
        var parts = new Dictionary<string, List<SmiPart>>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        for (int i = 0; i < syncs.Count; i++) {
            var sync = syncs[i];
            if (!int.TryParse(sync.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms)) continue;
            var slot = Slot(sync.Groups[1].Index, sync.Groups[1].Length, ms);
            int from = sync.Index + sync.Length, to = i + 1 < syncs.Count ? syncs[i + 1].Index : close > from ? close : Raw.Length;
            string body = Raw.Substring(from, to - from);
            var paragraphs = ParaTag.Matches(body);
            void Add(string name, int offset, int length) {
                while (length > 0 && char.IsWhiteSpace(Raw[offset + length - 1])) length--;
                if (!parts.TryGetValue(name, out var list)) { parts[name] = list = new List<SmiPart>(); order.Add(name); }
                list.Add(new SmiPart { Slot = slot, Offset = offset, Length = length, Body = Raw.Substring(offset, length) });
            }
            if (paragraphs.Count == 0) { Add("", from, to - from); continue; }
            for (int p = 0; p < paragraphs.Count; p++) {
                var c = ClassName.Match(paragraphs[p].Groups[1].Value);
                int begin = from + paragraphs[p].Index + paragraphs[p].Length;
                int finish = p + 1 < paragraphs.Count ? from + paragraphs[p + 1].Index : to;
                Add(c.Success ? c.Groups[1].Value : "", begin, finish - begin);
            }
        }
        foreach (string name in order) {
            var list = parts[name];
            for (int i = 0; i < list.Count; i++) {
                string text = SmiText(list[i].Body);
                if (text.Length == 0) continue;
                var next = list.Skip(i + 1).FirstOrDefault(n => n.Slot.Original > list[i].Slot.Original);
                AllCues.Add(new SubtitleCue {
                    Group = name, Start = list[i].Slot, End = next?.Slot, TextOffset = list[i].Offset, TextLength = list[i].Length,
                    RawText = list[i].Body, Text = text, OriginalText = text, PlayerText = SmiPlayerText(list[i].Body),
                });
            }
        }
        Finish();
    }

    static readonly Regex BreakTag = new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex OtherTags = new(@"</?(?!(?:font|b|i|u)\b)[a-z][^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static string SmiText(string body) => Plain(BreakTag.Replace(body.Replace("\r", "").Replace("\n", " "), "\n"));

    // Color, bold, italics and underline survive on screen; other SMI tags mean nothing to the player.
    static string SmiPlayerText(string body) {
        string text = OtherTags.Replace(BreakTag.Replace(body.Replace("\r", "").Replace("\n", " "), "\n"), "");
        return string.Join("\n", WebUtility.HtmlDecode(OwnFont(text)).Split('\n').Select(l => l.Replace(' ', ' ').Trim()).Where(l => l.Length > 0));
    }

    // A font name or size written in the subtitle is left out on screen (the file keeps it), so every subtitle
    // shows in GanJik's font at the size the person chose. Colors stay.
    static readonly Regex FontTag = new(@"<font\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex FontLook = new(@"\s+(?:face|size)\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static string OwnFont(string text) => FontTag.Replace(text, m => FontLook.Replace(m.Value, ""));

    /// <summary>How a language of an SMI file is called in the list.</summary>
    public string GroupLabel(string group) {
        string name = GroupNames.GetValueOrDefault(group, group), both = (group + " " + name).ToUpperInvariant();
        if (both.Contains("KOREAN") || both.Contains("KRCC") || both.Contains("KOCC")) return L.P("한국어", "Korean");
        if (both.Contains("ENGLISH") || both.Contains("ENCC") || both.Contains("EGCC")) return L.P("영어", "English");
        return name.Length == 0 ? L.P("자막", "Subtitles") : name;
    }

    // ----- changing -----

    void Remember() => history.Push((Slots.Select(s => s.Ms).ToArray(), AllCues.Select(c => c.Text).ToArray()));

    /// <summary>The chosen line starts at this moment of the video. Everything moves with it, or only this line and what follows.</summary>
    public bool SyncTo(SubtitleCue cue, double videoMs, bool onlyFromHere) {
        int delta = (int)Math.Round(videoMs) - cue.StartMs;
        return Shift(delta, onlyFromHere ? cue.StartMs : null);
    }

    /// <summary>Moves every time (or those from a moment on) by this many milliseconds.</summary>
    public bool Shift(int delta, int? from = null) {
        if (delta == 0) return false;
        Remember();
        if (from == null) {
            foreach (var slot in Slots) slot.Ms += delta;
            return true;
        }
        // From a line on: the lines that start there or later move, start and end. A line that started earlier and
        // is still up keeps its own end (two lines may be up at once).
        var moving = new HashSet<SubtitleSlot>(ReferenceEqualityComparer.Instance);
        foreach (var cue in AllCues) {
            if (cue.StartMs < from) continue;
            moving.Add(cue.Start);
            if (cue.End != null) moving.Add(cue.End);
        }
        foreach (var slot in moving) slot.Ms += delta;
        return true;
    }

    public void SetText(SubtitleCue cue, string? text) {
        text = string.Join("\n", (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        if (text.Length == 0 || text == cue.Text) return;
        Remember();
        ApplyText(cue, text);
    }

    void ApplyText(SubtitleCue cue, string text) {
        cue.Text = text;
        cue.Edited = text != cue.OriginalText;
        cue.PlayerText = cue.Edited ? text : Kind == SubtitleKind.Smi ? SmiPlayerText(cue.RawText) : OwnFont(cue.RawText.Replace("\r\n", "\n"));
    }

    string EncodedText(SubtitleCue cue) {
        var lines = cue.Text.Split('\n');
        return Kind switch {
            SubtitleKind.Smi => string.Join("<br>", lines.Select(WebUtility.HtmlEncode)),
            SubtitleKind.Ass => string.Join("\\N", lines),
            _ => string.Join(Raw.Contains("\r\n") ? "\r\n" : "\n", lines),
        };
    }

    public void Undo() {
        if (history.Count == 0) return;
        var (times, texts) = history.Pop();
        for (int i = 0; i < Slots.Count; i++) Slots[i].Ms = times[i];
        for (int i = 0; i < AllCues.Count; i++) if (AllCues[i].Text != texts[i]) ApplyText(AllCues[i], texts[i]);
    }

    public void Revert() {
        foreach (var slot in Slots) slot.Ms = slot.Original;
        foreach (var cue in AllCues) if (cue.Edited) ApplyText(cue, cue.OriginalText);
        history.Clear();
    }

    /// <summary>How far the whole subtitle was moved from the file, in milliseconds (0 when lines were moved differently).</summary>
    public int MovedMs {
        get {
            int? moved = null;
            foreach (var slot in Slots) {
                int d = slot.Ms - slot.Original;
                if (moved == null) moved = d; else if (moved != d) return 0;
            }
            return moved ?? 0;
        }
    }

    /// <summary>The lines pushed to before the video starts: saved, they would all start at its very beginning.</summary>
    public int LinesBeforeZero => Cues.Count(c => c.StartMs < 0);

    // ----- writing -----

    string TimeOf(SubtitleSlot slot) {
        int ms = Math.Max(0, slot.Ms);
        var inv = CultureInfo.InvariantCulture;
        if (Kind == SubtitleKind.Smi) return ms.ToString(inv);
        var t = TimeSpan.FromMilliseconds(ms);
        int hours = (int)t.TotalHours;
        if (Kind == SubtitleKind.Ass) {
            long centis = (long)Math.Round(ms / 10.0);
            return string.Create(inv, $"{centis / 360000}:{centis / 6000 % 60:00}:{centis / 100 % 60:00}.{centis % 100:00}");
        }
        char mark = slot.Token.Contains(',') ? ',' : '.';
        bool showHours = hours > 0 || slot.Token.Count(c => c == ':') == 2;
        return (showHours ? hours.ToString("00", inv) + ":" : "") + string.Create(inv, $"{(showHours ? t.Minutes : (int)t.TotalMinutes):00}:{t.Seconds:00}{mark}{t.Milliseconds:000}");
    }

    /// <summary>The original text with only the changed times and lines replaced.</summary>
    public string Render() {
        var changes = new List<(int Offset, int Length, string Text)>();
        foreach (var slot in Slots) if (slot.Ms != slot.Original) changes.Add((slot.Offset, slot.Length, TimeOf(slot)));
        foreach (var cue in AllCues) if (cue.Edited) changes.Add((cue.TextOffset, cue.TextLength, EncodedText(cue)));
        var output = new StringBuilder(Raw.Length + changes.Count * 2);
        int at = 0;
        foreach (var change in changes.OrderBy(c => c.Offset)) {
            if (change.Offset < at) continue;
            output.Append(Raw, at, change.Offset - at).Append(change.Text);
            at = change.Offset + change.Length;
        }
        return output.Append(Raw, at, Raw.Length - at).ToString();
    }

    /// <summary>The bytes to write over the file. Throws when a typed character can't be written in the file's encoding.</summary>
    public byte[] Bytes() {
        byte[] body = encoding.GetBytes(Render());
        byte[] all = new byte[prefix.Length + body.Length];
        Buffer.BlockCopy(prefix, 0, all, 0, prefix.Length);
        Buffer.BlockCopy(body, 0, all, prefix.Length, body.Length);
        return all;
    }

    /// <summary>What the player shows right now, before anything is saved: a copy with the current times and lines
    /// (UTF-8; SRT for everything but ASS, which keeps its styles).</summary>
    public (string Text, string Extension) ForPlayer() {
        if (Kind == SubtitleKind.Ass) return (Render(), System.IO.Path.GetExtension(Path));
        var output = new StringBuilder();
        int number = 1;
        foreach (var cue in Cues.OrderBy(c => c.StartMs)) {
            int start = Math.Max(0, cue.StartMs), end = Math.Max(start + 1, cue.EndMs);
            if (cue.EndMs <= 0) continue;
            output.Append(number++).Append('\n').Append(SrtTime(start)).Append(" --> ").Append(SrtTime(end)).Append('\n').Append(cue.PlayerText).Append("\n\n");
        }
        return (output.ToString(), ".srt");
    }

    static string SrtTime(int ms) {
        var t = TimeSpan.FromMilliseconds(ms);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}");
    }
}
