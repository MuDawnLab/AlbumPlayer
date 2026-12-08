using System.Globalization;

namespace GanJik.Core;

/// <summary>A kind of video as this computer plays it: its size as stored, its scenes a second (whole) and its format
/// as the player names it ("av1", "vp9", "hevc").</summary>
public readonly record struct PlayKind(int Width, int Height, int Fps, string Codec) {
    public override string ToString() => Width.ToString(CultureInfo.InvariantCulture) + "x" + Height.ToString(CultureInfo.InvariantCulture) + "@" +
        Fps.ToString(CultureInfo.InvariantCulture) + ":" + Codec;
}

/// <summary>What a kind of video needed on this computer to play without stutters, as it was when its file was left: at most
/// <paramref name="Fps"/> scenes a second (0: all), the decoder leaving out the scenes no other scene is made from (<paramref name="Skip"/>)
/// and the scenes it is late for (<paramref name="Late"/>), drawn at <paramref name="Part"/> of its size (1: as the light drawing says).
/// <paramref name="Stuttered"/>: it stuttered, so a copy to play from is worth making (①).</summary>
public sealed record PlayHelp(double Fps, bool Skip, bool Late, double Part, bool Stuttered) {
    public static readonly PlayHelp None = new(0, false, false, 1, false);
    public bool Any => Fps > 0 || Skip || Late || Part < 1;
}

/// <summary>
/// ② What helped each kind of video on this computer, so the next of that kind starts with it from its first scene.
/// Kept in play-kinds.txt beside the database, on this computer only: the program that carries the records between the
/// two laptops (album-player.ps1) carries only the files it names, and this is not one, as draw-power.txt is not. A
/// kind that played without stutters at full is forgotten, so a computer that got faster gets everything back.
/// </summary>
public static class PlayKinds {
    const string Head = "# Album Player: what helped each kind of video (and each file, file:) on this computer. kind, scenes a second, skip, late, part, stuttered";
    const string FileKey = "file:";
    const int Most = 500;
    static readonly Lock Gate = new();
    static readonly Dictionary<string, (PlayHelp Help, long Order)> kinds = new(StringComparer.Ordinal);
    static string file = "";
    static long order;

    /// <summary>Reads the file once at start (nothing there: nothing known).</summary>
    public static void Load(string path) {
        lock (Gate) {
            file = path;
            kinds.Clear();
            try {
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path)) {
                    if (line.StartsWith('#')) continue;
                    string[] parts = line.Split('\t');
                    if (parts.Length < 6) continue;
                    var inv = CultureInfo.InvariantCulture;
                    if (!double.TryParse(parts[1], NumberStyles.Float, inv, out double fps) || !double.TryParse(parts[4], NumberStyles.Float, inv, out double part)) continue;
                    kinds[parts[0]] = (new PlayHelp(Math.Max(0, fps), parts[2] == "1", parts[3] == "1", Math.Clamp(part, 0.25, 1), parts[5] == "1"), ++order);
                }
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
    }

    /// <summary>What helped this kind last time (null: nothing is known of it).</summary>
    public static PlayHelp? Of(PlayKind kind) => OfKey(kind.ToString());

    /// <summary>What helped this very file last time (null: nothing is known of it). Its place is kept on this computer only.</summary>
    public static PlayHelp? OfFile(string path) => OfKey(FileKey + path.ToLowerInvariant());

    static PlayHelp? OfKey(string key) { lock (Gate) return kinds.TryGetValue(key, out var known) ? known.Help : null; }

    /// <summary>What this kind needed when its file was left. Nothing needed and no stutter: it is forgotten. Written behind.</summary>
    public static void Learned(PlayKind kind, PlayHelp help) => LearnedKey(kind.ToString(), help);

    /// <summary>What this very file needed when it was left (as <see cref="Learned"/>).</summary>
    public static void LearnedFile(string path, PlayHelp help) => LearnedKey(FileKey + path.ToLowerInvariant(), help);

    static void LearnedKey(string key, PlayHelp help) {
        string path;
        lock (Gate) {
            bool had = kinds.TryGetValue(key, out var was);
            if (!help.Any && !help.Stuttered) { if (!had) return; kinds.Remove(key); }
            else {
                if (had && was.Help == help) return;
                kinds[key] = (help, ++order);
                // (The kinds not played for longest go first.)
                while (kinds.Count > Most) kinds.Remove(kinds.MinBy(k => k.Value.Order).Key);
            }
            path = file;
        }
        if (path.Length > 0) Task.Run(() => Write(path));
    }

    static void Write(string path) {
        var lines = new List<string> { Head };
        var inv = CultureInfo.InvariantCulture;
        lock (Gate) foreach (var (key, (help, _)) in kinds.OrderBy(k => k.Value.Order))
            lines.Add(string.Join('\t', key, help.Fps.ToString("0.###", inv), help.Skip ? "1" : "0", help.Late ? "1" : "0", help.Part.ToString("0.###", inv), help.Stuttered ? "1" : "0"));
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".new";
            File.WriteAllLines(temp, lines);
            File.Move(temp, path, true);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }
}

/// <summary>The scenes a second a video may be lowered to: evenly, two of every three, one of every two, one of every
/// three …, never below what the person allows; where the even ones jump past it, that number itself.</summary>
public static class PlaySteps {
    /// <summary>From the most to the fewest, the video's own first (nothing lowered).</summary>
    public static IReadOnlyList<double> For(double fps, double least) {
        var steps = new List<double> { fps };
        if (fps <= 0 || least <= 0 || fps <= least + 0.5) return steps;
        foreach (double share in new[] { 2 / 3.0, 1 / 2.0, 1 / 3.0, 1 / 4.0, 1 / 6.0 }) {
            double next = fps * share;
            if (next < least - 0.01) break;
            if (steps[^1] - next >= 1) steps.Add(next);
        }
        if (steps[^1] > least + 0.5) steps.Add(least);
        return steps;
    }
}
