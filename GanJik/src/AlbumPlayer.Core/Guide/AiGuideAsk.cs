using System.Text;

namespace AlbumPlayer.Core;

/// <summary>
/// The guide sent with a question asked of the connected AI inside the app ([Ask AI directly]). The whole guide is long,
/// most of it the tasks (one line each), and it goes with every question at the person's own cost. So what goes is the part
/// every answer may need (what the AI is told, the windows, the keys, what the program can't do, and the names of all the
/// tasks), and written out in full only the tasks the question is about.
/// A task is matched by pieces of words: two Hangul (or Chinese/Japanese) letters, three Latin letters or digits, so
/// "자르고" finds "자르기" and "cutting" finds "cut". The last two letters of a Korean word that ends in a particle or a
/// verb ending ("르고" of "자르고", "이는" of "붙이는") and the words of asking ("어떻게") are left out: they are in
/// many tasks and say nothing of which. A piece found in few tasks counts for more than one found in many, and one in a
/// task's name counts three times one in its steps. When a question in the guide's own language matches no task ("what can
/// this app do?"), the list of names answers it and no task is written out; a question in another language (the guide is
/// in Korean or English, the question may be in Japanese or Chinese) can't be matched, so every task goes.
/// The settings themselves are sent beside this, as a list of keys and values (AiAssistant), so the guide's chapter of
/// every setting is not repeated here.
/// </summary>
public static class AiGuideAsk {
    /// <summary>The guide in two parts: what stays the same from one question to the next (it can lead the request), and
    /// the tasks written out for this question.</summary>
    public sealed record Parts(string Fixed, string Tasks, int TasksPicked, int TasksAll);

    // At most this many tasks written out, and about this many characters of them (the best match goes whatever its
    // length); tasks that score under this share of the best one are left to the list of names.
    const int MostTasks = 8, MostTaskChars = 9000;
    const double NearTop = 0.35;

    public static Parts For(bool korean, SettingsSnapshot settings, string question) {
        var w = new GuideWriter(korean, settings.ViewerKeys(), settings);
        var fixedPart = new StringBuilder();
        AiGuideWords.Introduce(w, fixedPart);
        AiGuide.Keys(w, fixedPart);

        var written = new StringBuilder();
        AiGuideWords.Tasks(w, written);
        string heading = "";
        var items = new List<(string Name, string Line)>();
        var between = new StringBuilder();
        foreach (string line in written.ToString().Replace("\r\n", "\n").Split('\n')) {
            if (line.StartsWith("## ", StringComparison.Ordinal) && heading.Length == 0) { heading = line; continue; }
            if (line.StartsWith("- **", StringComparison.Ordinal)) {
                int end = line.IndexOf("**", 4, StringComparison.Ordinal);
                items.Add((end > 4 ? line[4..end] : line, line));
                continue;
            }
            if (line.Trim().Length > 0) between.Append(line).Append('\n');
        }

        var picked = Pick(items, question, korean);
        bool all = picked.Count == items.Count;
        fixedPart.Append("\n## ").Append(w.L("할 수 있는 일 (이름)", "What the app can do (names)")).Append('\n');
        fixedPart.Append(w.L(
            "아래는 이 앱으로 할 수 있는 일의 이름이에요. 하는 법은 질문과 관계있는 것만 질문과 함께 보내요. 하는 법이 오지 않은 일은 있다는 것과 어느 창에서 하는지만 말하고, 그 이름으로 다시 물어보면 자세히 알려 줄 수 있다고 해 주세요.",
            "These are the names of what the app can do. How to do them is sent with the question, only for the ones related to it. For one whose steps were not sent, say that it exists and in which window, and that asking about it by name gets the steps.")).Append('\n');
        fixedPart.Append(string.Join(" · ", items.Select(i => i.Name))).Append('\n');
        if (between.Length > 0) fixedPart.Append(between);
        AiGuideWords.CannotDo(w, fixedPart);

        var tasks = new StringBuilder();
        tasks.Append(heading.Length > 0 ? heading : "## " + w.L("하고 싶은 일 → 하는 법", "What you want to do → how"));
        if (!all) tasks.Append(w.L(" (질문과 관계있는 것)", " (the ones related to the question)"));
        tasks.Append('\n');
        foreach (int i in picked) tasks.Append(items[i].Line).Append('\n');
        if (picked.Count == 0) tasks.Append(w.L("(질문과 바로 이어지는 일이 없어요. 위의 할 수 있는 일 이름으로 답해 주세요.)",
            "(No task matches the question directly; answer from the names of what the app can do, above.)")).Append('\n');
        return new Parts(fixedPart.ToString(), tasks.ToString(), picked.Count, items.Count);
    }

    static List<int> Pick(IReadOnlyList<(string Name, string Line)> items, string question, bool korean) {
        int n = items.Count;
        var everything = Enumerable.Range(0, n).ToList();
        // (Only a question in the guide's own language can be trusted to match nothing.)
        string q = question.ToLowerInvariant();
        bool ownLanguage = korean ? q.Any(c => Kind(c) == 2) : q.Any(c => Kind(c) == 1) && !q.Any(c => Kind(c) is 2 or 3);
        var none = ownLanguage ? new List<int>() : everything;
        var pieces = Pieces(question);
        if (n == 0 || pieces.Count == 0) return none;
        var names = items.Select(i => i.Name.ToLowerInvariant()).ToArray();
        var lines = items.Select(i => i.Line.ToLowerInvariant()).ToArray();
        var scores = new double[n];
        foreach (string piece in pieces) {
            int found = lines.Count(l => l.Contains(piece, StringComparison.Ordinal));
            if (found == 0) continue;
            double weight = Math.Log((n + 1.0) / (found + 0.5));
            if (weight <= 0) continue;
            for (int i = 0; i < n; i++) {
                if (names[i].Contains(piece, StringComparison.Ordinal)) scores[i] += 3 * weight;
                else if (lines[i].Contains(piece, StringComparison.Ordinal)) scores[i] += weight;
            }
        }
        double top = scores.Max();
        if (top <= 0) return none;
        var picked = new List<int>();
        int chars = 0;
        foreach (int i in Enumerable.Range(0, n).Where(i => scores[i] >= top * NearTop).OrderByDescending(i => scores[i])) {
            if (picked.Count >= MostTasks) break;
            if (picked.Count > 0 && chars + lines[i].Length > MostTaskChars) continue;
            picked.Add(i);
            chars += lines[i].Length;
        }
        // (In the guide's own order, which goes from the commonest tasks.)
        picked.Sort();
        return picked;
    }

    // The pieces a text is matched by: every two letters in a run of Hangul or Chinese/Japanese letters, every three in a
    // run of Latin letters and digits (a run of two, such as "4k" or "ai", whole).
    static HashSet<string> Pieces(string text) {
        var pieces = new HashSet<string>(StringComparer.Ordinal);
        string s = text.ToLowerInvariant();
        int at = 0;
        while (at < s.Length) {
            int kind = Kind(s[at]);
            if (kind == 0) { at++; continue; }
            int end = at;
            while (end < s.Length && Kind(s[end]) == kind) end++;
            int size = kind == 1 ? 3 : 2;
            int length = end - at;
            // (A Korean word of three letters or more loses its ending: "자르고" is matched by "자르" alone.)
            int last = kind == 2 && length >= 3 && Endings.Contains(s[end - 1]) ? end - 1 : end;
            if (length >= size) {
                for (int k = at; k + size <= last; k++) pieces.Add(s.Substring(k, size));
            } else if (kind == 1 && length == 2) pieces.Add(s.Substring(at, 2));
            at = end;
        }
        pieces.ExceptWith(Asking);
        return pieces;
    }

    // The last letters of Korean words that are particles or verb endings, and the pieces of words of asking.
    const string Endings = "고는게서요해를을이가은의에로도만와과랑어아지면며다니까줘여기";
    static readonly string[] Asking = ["어떻", "어디", "무엇", "어떤", "알려", "싶어", "있어", "없어", "하려", "하면"];

    static int Kind(char c) =>
        c is >= 'a' and <= 'z' or >= '0' and <= '9' ? 1
        : c is >= '가' and <= '힣' ? 2
        : c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿' ? 3
        : 0;
}
