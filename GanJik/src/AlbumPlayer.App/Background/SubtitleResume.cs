using System.IO;
using System.Text;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Background;

// The transcript stays in the user's subtitle file. The index contains only hashes, times and completion flags.
// Keying each row separately allows earlier speech to be inserted without shifting the translated lines.
internal sealed class SubtitleResume {
    readonly Dictionary<string, string> done = new(StringComparer.Ordinal);
    internal string? Output { get; private set; }
    internal string? Hash { get; private set; }
    internal bool Modified { get; private set; }
    readonly HashSet<string> manual = [];
    internal bool Manual(SrtEntry line) => manual.Contains(Key(line));
    internal int Count => done.Count;
    internal string? Text(SrtEntry line) => done.GetValueOrDefault(Key(line));
    static string Digest(string text) => SubtitleLedger.HashOf(Encoding.UTF8.GetBytes(text));
    static string Key(SrtEntry line) => Digest(FormattableString.Invariant($"{line.StartMs}/{line.EndMs}/{line.Text.Trim().Replace("\r\n", "\n")}"));
    static string Name(string path) => Digest(Path.GetFileName(path).ToUpperInvariant());

    // Find a supplied original again after its partial translation has replaced it on screen.
    internal static string? Supplied(SubtitleLedger ledger, string video, string target, string shown) {
        try {
            var path = ledger.ResumeFile(video, target);
            if (!File.Exists(path)) return null;
            var fields = File.ReadLines(path).FirstOrDefault()?.Split('\t');
            if (fields is not { Length: 5 } || fields[0] != Name(shown) || fields[2] != SubtitleMark.Key(video)) return null;
            return Directory.EnumerateFiles(Path.GetDirectoryName(video) ?? "")
                .FirstOrDefault(p => Name(p) == fields[3] && SubtitleLedger.HashOfFile(p) == fields[4]);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal static SubtitleResume Read(SubtitleLedger ledger, string source, string target, IEnumerable<string> candidates) {
        var result = new SubtitleResume();
        var path = ledger.ResumeFile(source, target);
        if (!File.Exists(path)) return result;
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2) return result;
        var fields = lines[0].Split('\t');
        if (fields.Length is not (2 or 3 or 5) || fields.Length >= 3 && SubtitleMark.Key(source) is { Length: > 0 } key && fields[2] != key ||
            candidates.FirstOrDefault(p => Name(p) == fields[0]) is not { } output) return result;
        if (new FileInfo(output).Length > 64L * 1024 * 1024) throw new IOException(FileTexts.NotThere.Now);
        var bytes = File.ReadAllBytes(output);
        result.Output = output;
        result.Hash = SubtitleLedger.HashOf(bytes);
        result.Modified = result.Hash != fields[1];
        var rows = SubtitleFile.Parse(output, bytes)?.Cues.OrderBy(c => c.StartMs).ToArray() ?? [];
        // A manual correction is reusable at the same timestamp, including a previously untranslated line.
        var byTime = rows.ToLookup(c => (c.StartMs, c.EndMs));
        for (int i = 1; i < lines.Length; i++) {
            var bits = lines[i].Split('\t');
            if (bits.Length is not (4 or 5) || !int.TryParse(bits[1], out var start) || !int.TryParse(bits[2], out var end)) continue;
            var cue = i <= rows.Length && rows[i - 1].StartMs == start && rows[i - 1].EndMs == end ? rows[i - 1] :
                byTime[(start, end)].Take(2).ToArray() is [var only] ? only : null;
            if (cue == null || string.IsNullOrWhiteSpace(cue.Text)) continue;
            if (bits[3] is "1" or "m" || result.Modified && bits[0] != Key(new(start, end, cue.Text))) {
                result.done[bits[0]] = cue.Text;
                if (bits[3] == "m" || result.Modified && (bits.Length == 4 || bits[4] != Digest(cue.Text.Trim().Replace("\r\n", "\n"))))
                    result.manual.Add(bits[0]);
            }
        }
        return result;
    }

    internal static void Write(SubtitleLedger ledger, string source, string target, string output, string hash,
        IEnumerable<(SrtEntry Line, bool Done, string Text, bool Manual)> saved, bool complete, string videoKey = "", string? supplied = null, string? suppliedHash = null) {
        string path = ledger.ResumeFile(source, target);
        if (complete) { if (File.Exists(path)) File.Delete(path); return; }
        var text = new StringBuilder().Append(Name(output)).Append('\t').Append(hash);
        if (videoKey.Length > 0) {
            text.Append('\t').Append(videoKey);
            if (supplied != null && suppliedHash is { Length: > 0 }) text.Append('\t').Append(Name(supplied)).Append('\t').Append(suppliedHash);
        }
        text.Append('\n');
        foreach (var (line, finished, translation, edited) in saved)
            text.Append(Key(line)).Append('\t').Append(line.StartMs).Append('\t').Append(line.EndMs).Append('\t').Append(edited ? 'm' : finished ? '1' : '0')
                .Append('\t').Append(Digest(translation.Trim().Replace("\r\n", "\n"))).Append('\n');
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AiAssistant.WriteAllTextAtomic(path, text.ToString());
    }
}
