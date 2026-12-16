using System.Text;

namespace AlbumPlayer.Core;

/// <summary>One folder matched by a search in the album window: carries its drive and parent path, and whether its
/// drive is currently unplugged.</summary>
public sealed record FoundFolder(
    string Path,
    string Name,
    string DriveKey,
    string DriveName,
    string LocationLine,
    long ModifiedFt,
    bool Offline,
    StoredPath? Stored = null);

/// <summary>Parsed search terms for album file and folder search: splits on whitespace for order-independent AND
/// matching, and ignores separators (-, _, ., whitespace) so "abc123" or "abc 123" matches "ABC-123", "ABC_123", and
/// "ABC 123".</summary>
public readonly struct SearchTerms {
    public readonly struct Term {
        public readonly string Raw;
        public readonly string Compact;
        public Term(string raw, string compact) { Raw = raw; Compact = compact; }
    }

    readonly Term[]? terms;

    internal SearchTerms(Term[]? terms) { this.terms = terms; }

    public bool IsEmpty => terms == null || terms.Length == 0;
    public int Count => terms?.Length ?? 0;
    internal ReadOnlySpan<Term> Terms => terms;

    /// <summary>True when every term matches <paramref name="text"/>.</summary>
    public bool Matches(string? text) {
        if (terms == null || terms.Length == 0) return true;
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < terms.Length; i++)
            if (!MatchesTerm(text, terms[i])) return false;
        return true;
    }

    /// <summary>True when every term matches either <paramref name="name"/> (unless <paramref name="tagsOnly"/>) or any tag in <paramref name="tags"/>.</summary>
    public bool MatchesFile(string? name, IReadOnlyList<string> tags, bool tagsOnly) {
        if (terms == null || terms.Length == 0) return !tagsOnly || tags.Count > 0;
        for (int i = 0; i < terms.Length; i++) {
            var term = terms[i];
            bool hit = !tagsOnly && !string.IsNullOrEmpty(name) && MatchesTerm(name, term);
            if (!hit && tags.Count > 0) {
                for (int t = 0; t < tags.Count; t++) {
                    if (MatchesTerm(tags[t], term)) { hit = true; break; }
                }
            }
            if (!hit) return false;
        }
        return true;
    }

    static bool MatchesTerm(string text, Term term) {
        string compact = term.Compact;
        if (compact.Length == 0) return text.Contains(term.Raw, StringComparison.OrdinalIgnoreCase);
        int qLen = compact.Length;
        for (int start = 0; start < text.Length; start++) {
            char first = text[start];
            if (FolderSearch.IsSeparator(first) || char.ToLowerInvariant(first) != compact[0]) continue;
            int qi = 1, ni = start + 1;
            while (qi < qLen && ni < text.Length) {
                char c = text[ni++];
                if (FolderSearch.IsSeparator(c)) continue;
                if (char.ToLowerInvariant(c) != compact[qi]) break;
                qi++;
            }
            if (qi == qLen) return true;
        }
        return false;
    }
}

/// <summary>
/// Matching and formatting folders and files found by searching in the album window (188 &amp): splits on spaces for
/// order-independent AND matching, ignores case and separators (-, _, ., spaces) on both sides ("abc123" or "abc 123"
/// finds "ABC-123", "ABC_123", "ABC 123"; "여름 휴가" finds "여름휴가" and vice versa), formats drive + parent path under each
/// folder, and gathers the outermost connected folders for [View all found together]. Pure in-memory helpers; never
/// touches a disk.
/// </summary>
public static class FolderSearch {
    /// <summary>True for whitespace (including full-width space) and common code/filename separators (-, _, .).</summary>
    public static bool IsSeparator(char c) => char.IsWhiteSpace(c) || c is '-' or '_' or '.' or '－' or '＿' or '．' or '–' or '—';

    /// <summary>Parses a search query into whitespace-separated terms, each with a separator-stripped lowercase key.</summary>
    public static SearchTerms Parse(string? query) {
        if (string.IsNullOrWhiteSpace(query)) return default;
        var list = new List<SearchTerms.Term>(4);
        int i = 0, len = query.Length;
        var sb = new StringBuilder(16);
        while (i < len) {
            while (i < len && char.IsWhiteSpace(query[i])) i++;
            if (i >= len) break;
            int start = i;
            sb.Clear();
            while (i < len && !char.IsWhiteSpace(query[i])) {
                char c = query[i++];
                if (!IsSeparator(c)) sb.Append(char.ToLowerInvariant(c));
            }
            list.Add(new SearchTerms.Term(query[start..i], sb.ToString()));
        }
        return list.Count == 0 ? default : new SearchTerms(list.ToArray());
    }

    /// <summary>Lowercased query with all separators removed; empty when nothing searchable was typed.</summary>
    public static string Normalize(string? query) {
        if (string.IsNullOrWhiteSpace(query)) return "";
        var sb = new StringBuilder(query.Length);
        foreach (char c in query)
            if (!IsSeparator(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>True when <paramref name="name"/> matches every term in <paramref name="query"/>, ignoring case and separators.</summary>
    public static bool Matches(string? name, string query) {
        var terms = Parse(query);
        return !terms.IsEmpty && terms.Matches(name);
    }

    /// <summary>
    /// Relevance + exponential half-life recency score for an already-matched item:
    /// Score = (S_match + S_tag) × (1 + w_recency · 2^(-Δt / H)).
    /// Offline/unknown dates (modifiedFt &lt;= 0) receive a 0 decay term.
    /// Call only on items that have already passed matching (never on the full unfiltered list).
    /// </summary>
    public static double Score(string? name, IReadOnlyList<string>? tags, long modifiedFt, DateTime nowUtc, SearchTerms terms) =>
        Score(name, tags, modifiedFt, nowUtc.ToFileTimeUtc(), terms);

    /// <summary>Overload accepting pre-computed <paramref name="nowUtcFt"/> (<see cref="DateTime.ToFileTimeUtc"/>).</summary>
    public static double Score(string? name, IReadOnlyList<string>? tags, long modifiedFt, long nowUtcFt, SearchTerms terms) {
        if (terms.IsEmpty) return 0;
        var span = terms.Terms;
        int n = span.Length;
        double matchSum = 0, tagSum = 0;

        string stem = "";
        if (!string.IsNullOrEmpty(name)) {
            int dot = name.LastIndexOf('.');
            stem = dot > 0 ? name[..dot] : name;
        }

        for (int i = 0; i < n; i++) {
            var term = span[i];
            if (!string.IsNullOrEmpty(name)) {
                double m = ScoreText(name, stem, term);
                matchSum += m;
            }
            if (tags is { Count: > 0 }) {
                double bestTag = 0;
                for (int t = 0; t < tags.Count; t++) {
                    double ts = ScoreText(tags[t], tags[t], term);
                    double bonus = ts >= 100 ? 40 : ts >= 50 ? 25 : ts > 0 ? 15 : 0;
                    if (bonus > bestTag) bestTag = bonus;
                    if (bestTag >= 40) break;
                }
                tagSum += bestTag;
            }
        }

        double sMatch = matchSum / n;
        // Full stem exact match across multi-word query (e.g. "abc 123" vs "ABC-123.mp4") scores full 100.
        if (n > 1 && stem.Length > 0 && sMatch < 100) {
            string normStem = Normalize(stem);
            int totalCompact = 0;
            for (int i = 0; i < n; i++) totalCompact += span[i].Compact.Length;
            if (normStem.Length == totalCompact && normStem.Length > 0) {
                int offset = 0;
                foreach (var term in span) {
                    if (term.Compact.Length == 0 || !normStem.AsSpan(offset).StartsWith(term.Compact, StringComparison.Ordinal)) { offset = -1; break; }
                    offset += term.Compact.Length;
                }
                if (offset == normStem.Length) sMatch = 100;
            }
        }
        double sTag = tagSum / n;

        double recency = 0;
        if (modifiedFt > 0 && nowUtcFt > 0) {
            var mp = MathParams.Current;
            double weight = Math.Max(0.0, mp.SearchRecencyWeight);
            if (weight > 0) {
                double halfLife = Math.Max(1.0, mp.SearchHalfLifeDays);
                double ageDays = Math.Max(0.0, (nowUtcFt - modifiedFt) / (double)TimeSpan.TicksPerDay);
                recency = weight * Math.Pow(2.0, -ageDays / halfLife);
            }
        }
        return (sMatch + sTag) * (1.0 + recency);
    }

    static double ScoreText(string text, string stem, SearchTerms.Term term) {
        string compact = term.Compact;
        if (compact.Length == 0) {
            if (string.Equals(text, term.Raw, StringComparison.OrdinalIgnoreCase) || string.Equals(stem, term.Raw, StringComparison.OrdinalIgnoreCase)) return 100;
            int idx = text.IndexOf(term.Raw, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return 0;
            if (idx == 0) return 70;
            return IsSeparator(text[idx - 1]) ? 50 : 30;
        }
        int qLen = compact.Length;
        double best = 0;
        int leadingNonSep = 0;
        while (leadingNonSep < text.Length && IsSeparator(text[leadingNonSep])) leadingNonSep++;

        for (int start = 0; start < text.Length; start++) {
            char first = text[start];
            if (IsSeparator(first) || char.ToLowerInvariant(first) != compact[0]) continue;
            int qi = 1, ni = start + 1;
            while (qi < qLen && ni < text.Length) {
                char c = text[ni++];
                if (IsSeparator(c)) continue;
                if (char.ToLowerInvariant(c) != compact[qi]) break;
                qi++;
            }
            if (qi != qLen) continue;

            // Check exact match against stem or full text (no non-separator characters before start or after ni).
            if (start == leadingNonSep) {
                bool restStemEmpty = true;
                for (int k = ni; k < stem.Length; k++) { if (!IsSeparator(stem[k])) { restStemEmpty = false; break; } }
                if (ni <= stem.Length && restStemEmpty) return 100;
                bool restAllEmpty = true;
                for (int k = ni; k < text.Length; k++) { if (!IsSeparator(text[k])) { restAllEmpty = false; break; } }
                if (restAllEmpty) return 100;
                if (best < 70) best = 70;
            } else {
                char prev = text[start - 1];
                bool boundary = IsSeparator(prev)
                    || (char.IsLower(prev) && char.IsUpper(first))
                    || (char.IsLetter(prev) != char.IsLetter(first));
                double score = boundary ? 50 : 30;
                if (score > best) best = score;
            }
        }
        return best;
    }

    /// <summary>Short location line shown under a matched folder: "외장 1 (E:) › 영상 › 배우" (just the drive when directly under root).</summary>
    public static string LocationOf(string path, string driveName) {
        string? parent = PathText.Parent(path);
        if (string.IsNullOrEmpty(parent) || PathText.IsRoot(parent)) return driveName;
        string rel;
        if (parent.StartsWith(@"\\", StringComparison.Ordinal))
            rel = parent.TrimStart('\\').Replace("\\", " › ");
        else if (parent.Length >= 2 && parent[1] == ':')
            rel = parent[2..].Trim('\\').Replace("\\", " › ");
        else
            rel = parent.Replace("\\", " › ");
        if (rel.Length == 0) return driveName;
        return driveName.Length > 0 ? driveName + " › " + rel : rel;
    }

    /// <summary>A stable key for the drive a folder is on, used to count distinct drives in the search summary.</summary>
    public static string DriveKeyOf(string path, VolumeTable volumes, StoredPath? stored = null) {
        if (stored is { } s) return s.VolumeId == StoredPath.NoVolume ? "net" : "vol:" + s.VolumeId;
        if (volumes.TryStore(path, out var known, throughDoors: false))
            return known.VolumeId == StoredPath.NoVolume ? "net" : "vol:" + known.VolumeId;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return "net";
        if (path.Length >= 2 && path[1] == ':') return "letter:" + char.ToUpperInvariant(path[0]);
        return "other";
    }

    /// <summary>Display name of an unplugged drive from what the app remembers ("외장 1 (E:)", or "빠진 드라이브 (E:)").</summary>
    public static string OfflineDriveName(StoredPath place, VolumeTable volumes) {
        if (place.VolumeId == StoredPath.NoVolume) return DriveTexts.NetworkFolders.Now;
        var record = volumes.Find(place.VolumeId);
        if (record == null) return DriveTexts.AwayDrive.Now;
        string label = record.Label.Length > 0 ? record.Label : DriveTexts.AwayDrive.Now;
        return record.LastLetter.Length > 0 ? label + " (" + record.LastLetter.ToUpperInvariant() + ":)" : label;
    }

    /// <summary>Path of a remembered folder on an unplugged drive under the letter it last had.</summary>
    public static string OfflineFullPath(StoredPath place, VolumeTable volumes) {
        if (place.VolumeId == StoredPath.NoVolume) return PathText.TrimEnd(place.Path);
        string letter = volumes.Find(place.VolumeId)?.LastLetter is { Length: > 0 } l ? l.ToUpperInvariant() : "?";
        return PathText.TrimEnd(letter + ":" + place.Path);
    }

    /// <summary>The connected folders among <paramref name="found"/> that are not inside another connected found folder,
    /// so opening them together with subfolders includes every matched folder's files without duplicate chips.</summary>
    public static List<string> OutermostConnected(IReadOnlyList<FoundFolder> found) {
        var connected = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in found)
            if (!f.Offline && seen.Add(PathText.TrimEnd(f.Path))) connected.Add(PathText.TrimEnd(f.Path));
        if (connected.Count <= 1) return connected;
        var result = new List<string>(connected.Count);
        foreach (string path in connected) {
            bool inside = false;
            for (string? parent = PathText.Parent(path); parent != null; parent = PathText.Parent(parent))
                if (seen.Contains(parent)) { inside = true; break; }
            if (!inside) result.Add(path);
        }
        return result;
    }
}
