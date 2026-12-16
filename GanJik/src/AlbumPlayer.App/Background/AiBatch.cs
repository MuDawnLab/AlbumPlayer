using System.IO;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Background;

// Stored as numbers in drafts and history: keep every value. Retired values (4, 5, 12-21) load as unsupported.
internal enum BatchTask { Both = 0, Recognise = 1, Translate = 2, Edit = 3, Restore = 6, Enlarge = 7, Smooth = 8, Voice = 9, Summary = 10, VideoScale = 11 }
internal static class BatchTaskSupport {
    internal static bool Supported(this BatchTask task) => task is BatchTask.Both or BatchTask.Recognise
        or BatchTask.Translate or BatchTask.Edit or BatchTask.Restore or BatchTask.Enlarge or BatchTask.Smooth
        or BatchTask.Voice or BatchTask.Summary or BatchTask.VideoScale;
}
internal sealed record BatchVideo(string Path, string? Original, bool TargetFound, bool Partial, bool Unreadable) {
    internal string? SubtitleHash { get; init; }
    internal string? TargetFile { get; init; }
    internal int? OriginalCharacters { get; init; }
    internal int? AllCharacters { get; init; }
    internal string? ResumeHash { get; init; }
    internal int Resumed { get; init; }
    internal string? PartialSourceHash { get; init; }
    public bool Needed(BatchTask task) => !Unreadable && !TargetFound && task switch {
        BatchTask.Recognise => Original == null,
        BatchTask.Translate => Original != null,
        BatchTask.Both => true,
        _ => false
    };
}

internal sealed record AiBatch(string[] Files, BatchVideo[] Videos, int Failed) {
    static readonly string[] Outputs = [".restored.png", ".enlarged.png", ".smooth.mp4", ".dialogue.flac", ".summary.txt",
        ".lama.png", ".denoised.png", ".denoised.mkv", ".esrgan2x.mkv", ".esrgan2x.png", ".esrgan4x.png", ".person.png", ".labels.txt"];
    internal Dictionary<string, AiSource> Sources { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<string> Neighbors { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    internal bool Current(IEnumerable<string> paths) => paths.All(p => Sources.TryGetValue(p, out var s) && s.Current());
    internal static bool Related(string stem, string name) {
        if (name.Equals(stem, StringComparison.OrdinalIgnoreCase)) return true;
        if (!name.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) return false;
        var suffix = name[stem.Length..];
        if (suffix.Equals(".ko.ai", StringComparison.OrdinalIgnoreCase) || suffix.Equals(".en.ai", StringComparison.OrdinalIgnoreCase)) return true;
        if (suffix.StartsWith(" (") && suffix.EndsWith(')')) suffix = suffix[2..^1].Split(' ')[0];
        else if (suffix.StartsWith('.') || suffix.StartsWith('_') || suffix.StartsWith('-')) suffix = suffix[1..];
        else return false;
        return SpokenLanguage.Tags.Contains(suffix, StringComparer.OrdinalIgnoreCase) || SpokenLanguage.Code(suffix).Length > 0;
    }

    static IEnumerable<(string Stem, string File)> Index(string file) {
        string name = Path.GetFileNameWithoutExtension(file);
        yield return (name, file);
        int cut = name.EndsWith(".ko.ai", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".en.ai", StringComparison.OrdinalIgnoreCase) ? name.Length - 6
            : name.EndsWith(')') ? name.LastIndexOf(" (", StringComparison.Ordinal) : name.LastIndexOfAny(['.', '_', '-']);
        if (cut > 0 && Related(name[..cut], name)) yield return (name[..cut], file);
    }

    static BatchVideo Inspect(string video, IEnumerable<string> sidecars, SubtitleLedger ledger, CancellationToken stop, string target) {
        string? original = null, originalHash = null, partialSourceHash = null;
        SubtitleResume resume;
        try { resume = SubtitleResume.Read(ledger, video, target, sidecars); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(video, null, false, true, true); }
        int? originalCharacters = null, allCharacters = null;
        bool partial = false, unreadable = false;
        string stem = Path.GetFileNameWithoutExtension(video);
        foreach (var path in sidecars) {
            stop.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(path);

            try {
                if (new FileInfo(path).Length > 64L * 1024 * 1024) { unreadable = true; continue; }
                var bytes = File.ReadAllBytes(path);
                var hash = SubtitleLedger.HashOf(bytes);
                var mark = ledger.OfHash(hash);
                if (mark is { Whole: false } || resume.Output != null && PathText.Same(resume.Output, path)) {
                    partial = true;
                    if (mark is { Original: true }) partialSourceHash = hash;
                    continue;
                }
                var cues = SubtitleFile.Parse(path, bytes)?.Cues;
                if (cues == null || cues.Count == 0) { unreadable = true; continue; }
                var letters = SpokenLanguage.ByLetters(cues.Take(400).Select(c => c.Text));
                if (mark?.Language == target || target == "ko" && letters == "ko" ||
                    target == "en" && letters.Length == 0 && (name.EndsWith(" (eng)", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".en", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".en.ai", StringComparison.OrdinalIgnoreCase)))
                    return new(video, null, true, partial, false) { TargetFile = path, SubtitleHash = hash };
                if (mark is not { Original: false } && (original == null || name.Equals(stem, StringComparison.OrdinalIgnoreCase)))
                    (original, originalHash, allCharacters, originalCharacters) = (path, hash, cues.Sum(c => c.Text.Length), cues.Where(c =>
                        !string.IsNullOrWhiteSpace(c.Text) && (resume.Count == 0 || resume.Text(new(c.StartMs, c.EndMs, c.Text)) == null)).Sum(c => c.Text.Length));
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { unreadable = true; }
        }
        return new(video, original, false, partial, unreadable) { SubtitleHash = originalHash, OriginalCharacters = originalCharacters, AllCharacters = allCharacters,
            ResumeHash = resume.Hash, Resumed = resume.Count, PartialSourceHash = partialSourceHash };
    }

    public static AiBatch Scan(IEnumerable<string> roots, bool folders, bool recursive, SubtitleLedger ledger, CancellationToken stop, string target = "ko") {
        var files = new List<string>();
        var sources = new Dictionary<string, AiSource>(StringComparer.OrdinalIgnoreCase);
        var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(roots.Reverse());
        int failed = 0;
        void Add(string file) {
            if (FileKinds.Of(file) is not (MediaKind.Video or MediaKind.Photo)) return;
            file = Path.GetFullPath(file);
            if (AiSource.Read(file) is not { } source) { failed++; return; }
            if (!identities.Add(source.Identity) || sources.ContainsKey(file)) return;
            files.Add(file);
            sources.Add(file, source);
        }
        while (pending.TryPop(out string? root)) {
            stop.ThrowIfCancellationRequested();
            if (!seen.Add(Path.GetFullPath(root))) continue;
            try {
                if (!folders) { if (File.Exists(root)) Add(root); else failed++; continue; }
                foreach (var file in Directory.EnumerateFiles(root)) { stop.ThrowIfCancellationRequested(); Add(file); }
                if (recursive) foreach (var dir in Directory.EnumerateDirectories(root)) {
                    stop.ThrowIfCancellationRequested();
                    if (!File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint)) pending.Push(dir);
                }
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed++; }
        }
        var videos = new Dictionary<string, BatchVideo>(StringComparer.OrdinalIgnoreCase);
        var neighbors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in files.GroupBy(f => Path.GetDirectoryName(f)!, StringComparer.OrdinalIgnoreCase)) {
            stop.ThrowIfCancellationRequested();
            try {
                var siblings = Directory.EnumerateFiles(group.Key).ToArray();
                foreach (var path in siblings) {
                    if (FileKinds.IsVideo(path) && ClipRange.IsResult(path)) {
                        neighbors.Add(Path.Combine(group.Key, ClipRange.Unnumbered(path) + ".mkv"));
                        continue;
                    }
                    foreach (var ending in Outputs)
                        if (path.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) { neighbors.Add(path); break; }
                }
                if (!group.Any(FileKinds.IsVideo)) continue;
                var subs = siblings.Where(p => Path.GetExtension(p).ToLowerInvariant() is ".srt" or ".smi" or ".ass" or ".ssa" or ".vtt")
                    .SelectMany(Index).ToLookup(s => s.Stem, s => s.File, StringComparer.OrdinalIgnoreCase);
                var sameStem = siblings.Where(FileKinds.IsVideo).ToLookup(v => Path.GetFileNameWithoutExtension(v), StringComparer.OrdinalIgnoreCase);
                foreach (var video in group.Where(FileKinds.IsVideo)) {
                    stop.ThrowIfCancellationRequested();
                    string stem = Path.GetFileNameWithoutExtension(video);
                    if (sameStem[stem].Skip(1).Any()) { failed++; continue; }
                    videos.Add(video, Inspect(video, subs[stem], ledger, stop, target));
                }
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { failed += group.Count(); }
        }
        return new(files.ToArray(), files.Where(videos.ContainsKey).Select(f => videos[f]).ToArray(), failed) { Sources = sources, Neighbors = neighbors };
    }
}
