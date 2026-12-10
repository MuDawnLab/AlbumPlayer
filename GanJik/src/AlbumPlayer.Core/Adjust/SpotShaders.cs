using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace AlbumPlayer.Core;

/// <summary>
/// The shader that puts the spots on the picture while it is watched. There is none while there is no spot: the list of
/// shaders, their numbers and their text are then those of <see cref="Shaders"/> and nothing else.
///
/// A spot's adjustments are the very lines of the whole picture's shaders (<see cref="Shaders.Look"/> and
/// <see cref="Shaders.Sharp"/>) with names of their own, so the colors are worked out the same way to the last step; its weight
/// is <see cref="SpotPlace"/>'s, line for line. All of it is one pass over the picture, and the whole picture's look is in
/// that pass too where nothing has to come between (its sharpness). Only a spot that is sharpened needs passes of its own
/// (two small ones more), because sharpening looks at the dots around.
///
/// Where a dot is on the stored picture: the player cuts off what lies outside the room before a shader gets it, so the shader is
/// told which piece of the picture it has (<see cref="PlayerCrop"/>) and goes by how far across the piece a dot is. That is
/// the same whether it runs on the stored picture, on one that was made smaller first (<see cref="Drawing"/>) or after the last
/// scaling (mpv's input_size and tex_offset differ across these stages). A rotated picture is handed over whole; where it has them after the turn (only HDR) the turn's own arithmetic says it.
///
/// What is dragged and typed only changes numbers (glsl-shader-opts). The text is made anew when there is one spot more or
/// less, when one is sharpened that was not, and when the picture is drawn another way (smaller, turned).
/// </summary>
public static class SpotShaders {
    /// <summary>Where it runs: on the stored picture, after the last scaling, or there on a turned picture.</summary>
    public enum Stage { Early, Late, LateTurned }

    static string N(double v) => v.ToString("0.##########", CultureInfo.InvariantCulture);
    static string I(int v) => v.ToString(CultureInfo.InvariantCulture);

    static Stage StageOf(bool turned, bool late, bool hdr) {
        late = hdr || late && !turned;
        return !late ? Stage.Early : turned ? Stage.LateTurned : Stage.Late;
    }

    /// <summary>The shader files to load, in order: <see cref="Shaders.Files"/> with the spots put in. With no spot it is that very list.</summary>
    public static List<string> Files(AdjustValues whole, IReadOnlyList<AdjustSpot> spots, bool turned, bool late, bool hdr) {
        var files = Shaders.Files(whole, turned, late, hdr);
        if (spots.Count == 0) return files;
        var stage = StageOf(turned, late, hdr);
        // The whole picture's look goes into the spots' pass where its sharpness does not come between.
        bool look = whole.Sharpness <= 0 && files.Count > 0 && files[0] is Shaders.LookFile or Shaders.LookLateFile or Shaders.LookLateTurnedFile;
        if (look) files.RemoveAt(0);
        files.Insert(files.Count > 0 && files[^1] == Shaders.TurnFile ? files.Count - 1 : files.Count, NameOf(stage, look, spots));
        return files;
    }

    /// <summary>The name of the file of these spots: what its text is made from is in it (which of them are sharpened).</summary>
    public static string NameOf(Stage stage, bool look, IReadOnlyList<AdjustSpot> spots) =>
        "spots-1-" + (stage == Stage.Early ? "early" : stage == Stage.Late ? "late" : "turned") + (look ? "-look-" : "-") + string.Concat(spots.Select(s => s.Values.Sharpness > 0 ? 's' : 'p')) + ".glsl";

    /// <summary>The text of a file by its name; null for a name that is none of these.</summary>
    public static string? TextOf(string name) {
        if (!name.StartsWith("spots-1-", StringComparison.Ordinal) || !name.EndsWith(".glsl", StringComparison.Ordinal)) return null;
        var parts = name["spots-1-".Length..^".glsl".Length].Split('-');
        var stage = parts[0] switch { "early" => Stage.Early, "late" => Stage.Late, _ => Stage.LateTurned };
        return made.GetOrAdd(name, _ => Text(stage, parts.Length == 3, parts[^1]));
    }

    static readonly ConcurrentDictionary<string, string> made = new();

    /// <summary>The numbers of the spots, after those of <see cref="Shaders.Options"/>; "" for no spot.</summary>
    /// <param name="piece">The piece of the stored picture the player draws, in parts of it.</param>
    /// <param name="numbers">The brightness rule's numbers: the whole picture's (null: the first ones).</param>
    public static string Options(IReadOnlyList<AdjustSpot> spots, int metaRotate, double uprightAspect, RectD piece, LightNumbers? numbers = null) {
        if (spots.Count == 0) return "";
        var parts = new List<string>(4 + spots.Count * 28) { "gj_ox=" + N(piece.X), "gj_oy=" + N(piece.Y), "gj_ow=" + N(piece.Width), "gj_oh=" + N(piece.Height) };
        var map = SpotMap.Stored(metaRotate, uprightAspect);
        for (int i = 0; i < spots.Count; i++) {
            string id = "s" + I(i + 1) + "_";
            var spot = spots[i];
            var p = SpotPlace.Of(spot, map);
            parts.Add(id + "ax=" + N(p.Ax)); parts.Add(id + "ay=" + N(p.Ay)); parts.Add(id + "a0=" + N(p.A0));
            parts.Add(id + "bx=" + N(p.Bx)); parts.Add(id + "by=" + N(p.By)); parts.Add(id + "b0=" + N(p.B0));
            parts.Add(id + "hx=" + N(p.Hx)); parts.Add(id + "hy=" + N(p.Hy)); parts.Add(id + "so=" + N(p.Soft)); parts.Add(id + "el=" + (p.Ellipse ? "1" : "0"));
            // The five values, as the whole picture's are said. All of them: a spot's numbers are always there.
            var own = Shaders.Options(spot.Values with { Numbers = numbers }, PlayerPlacement.Plain);
            foreach (string text in own.Length == 0 ? [] : own.Split(',')) parts.Add(id + text["gj_".Length..]);
            if (!own.Contains("gj_light=", StringComparison.Ordinal)) { parts.Add(id + "light=0"); parts.Add(id + "tone=0"); }
        }
        return string.Join(",", parts);
    }

    // ----- the text -----

    static string Plain(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    // The numbers a shader of the whole picture takes (everything before its first pass).
    static string Numbers(string shader) => shader[..shader.IndexOf("//!HOOK", StringComparison.Ordinal)];
    // Its code (everything after the notes of a pass; which: the first pass or the second).
    static string Code(string shader, int which) {
        var passes = shader[shader.IndexOf("//!HOOK", StringComparison.Ordinal)..].Split("//!HOOK", StringSplitOptions.RemoveEmptyEntries);
        var lines = passes[which].Split('\n').Skip(1).SkipWhile(l => l.StartsWith("//!", StringComparison.Ordinal));
        return string.Join("\n", lines);
    }

    static string Number(string name, string first) => "//!PARAM " + name + "\n//!TYPE float\n" + first + "\n";

    static string Text(Stage stage, bool look, string marks) {
        string whole = Plain(Shaders.Look), sharp = Plain(Shaders.Sharp), hook = stage == Stage.Early ? "MAIN" : "PREOUTPUT";
        var text = new StringBuilder();
        text.Append(Number("gj_ox", "0.0")).Append(Number("gj_oy", "0.0")).Append(Number("gj_ow", "1.0")).Append(Number("gj_oh", "1.0"));
        if (stage == Stage.LateTurned) text.Append(Plain(Shaders.Where));
        if (look) text.Append(Numbers(whole));
        for (int i = 1; i <= marks.Length; i++) {
            string id = "s" + I(i) + "_";
            foreach (string n in new[] { "ax", "ay", "a0", "bx", "by", "b0" }) text.Append(Number(id + n, "0.0"));
            foreach (string n in new[] { "hx", "hy", "so" }) text.Append(Number(id + n, "1.0"));
            text.Append(Number(id + "el", "0.0"));
            text.Append(Numbers(whole).Replace("gj_", id, StringComparison.Ordinal));
            if (marks[i - 1] == 's') text.Append(Numbers(sharp).Replace("gj_", id, StringComparison.Ordinal));
        }

        // One pass after another: each takes the spots up to the next one that is sharpened, and that one's own come before the
        // pass that lays it on.
        int at = 0;
        bool first = true;
        while (first && (look || marks[0] == 'p') || at < marks.Length) {
            bool sharpened = !(first && (look || marks[0] == 'p'));
            var lines = new StringBuilder();
            var functions = new StringBuilder();
            string binds = "";
            if (sharpened) {
                string id = "s" + I(at + 1) + "_", toned = "GJS" + I(at + 1) + "T", blurred = "GJS" + I(at + 1) + "B";
                string Own(string code) => code.Replace("GJBLUR", blurred, StringComparison.Ordinal).Replace("HOOKED_", toned + "_", StringComparison.Ordinal).Replace("gj_", id, StringComparison.Ordinal);
                text.Append("//!HOOK ").Append(hook).Append("\n//!BIND HOOKED\n//!SAVE ").Append(toned).Append("\n//!DESC GanJik spot ").Append(I(at + 1)).Append(" (colors)\n")
                    .Append(Look(whole, id)).Append("vec4 hook() { return ").Append(id).Append("look(HOOKED_texOff(0)); }\n");
                text.Append("//!HOOK ").Append(hook).Append("\n//!BIND HOOKED\n//!BIND ").Append(toned).Append("\n//!SAVE ").Append(blurred).Append("\n//!COMPONENTS 1\n//!DESC GanJik spot ").Append(I(at + 1)).Append(" (across)\n")
                    .Append(Own(Code(sharp, 0)));
                binds = "//!BIND " + toned + "\n//!BIND " + blurred + "\n";
                functions.Append(Own(Code(sharp, 1)).Replace("vec4 hook() {", "vec4 " + id + "sharp() {", StringComparison.Ordinal));
                lines.Append("    w = ").Append(id).Append("weight(uv)").Append(stage == Stage.LateTurned ? " * gj_part(3.0)" : "").Append(";\n    if (w > 0.0) color = mix(color, ").Append(id).Append("sharp(), w);\n");
                functions.Append(Weight(id));
                at++;
            }
            for (; at < marks.Length && marks[at] == 'p'; at++) {
                string id = "s" + I(at + 1) + "_";
                functions.Append(Look(whole, id)).Append(Weight(id));
                lines.Append("    w = ").Append(id).Append("weight(uv);\n    if (w > 0.0) color = mix(color, ").Append(id).Append("look(color), w);\n");
            }
            bool withLook = first && look;
            text.Append("//!HOOK ").Append(hook).Append("\n//!BIND HOOKED\n").Append(binds).Append("//!DESC GanJik spots\n");
            if (stage == Stage.LateTurned) text.Append(Plain(Shaders.WhereTurned));
            text.Append(stage == Stage.LateTurned ? PlaceTurned : PlaceUpright).Append(Shared);
            if (withLook) text.Append(Code(whole, 0).Replace("vec4 hook() {", "vec4 gj_whole() {", StringComparison.Ordinal));
            text.Append(functions).Append("vec4 hook() {\n    vec4 color = HOOKED_texOff(0);\n");
            if (stage == Stage.LateTurned) text.Append("    vec4 before = color;\n    float part = gj_part(0.0);\n    if (part <= 0.0) return before;\n");
            if (withLook) text.Append("    color = gj_whole();\n");
            if (lines.Length > 0) text.Append("    vec2 uv = gj_uv();\n    float w;\n").Append(lines);
            text.Append(stage == Stage.LateTurned ? "    return mix(before, color, part);\n}\n" : "    return color;\n}\n");
            first = false;
        }
        return text.ToString();
    }

    // The whole picture's look as a function of a color, with the spot's own numbers.
    static string Look(string whole, string id) => Code(whole, 0).Replace("gj_", id, StringComparison.Ordinal)
        .Replace("vec4 hook() {\n    vec4 color = HOOKED_texOff(0);\n", "vec4 " + id + "look(vec4 color) {\n", StringComparison.Ordinal);

    static string Weight(string id) => "float " + id + "weight(vec2 uv) {\n" +
        "    return gj_weight(vec2(" + id + "ax * uv.x + " + id + "ay * uv.y + " + id + "a0, " + id + "bx * uv.x + " + id + "by * uv.y + " + id + "b0), vec2(" + id + "hx, " + id + "hy), " + id + "so, " + id + "el);\n}\n";

    // The place of this dot in parts of the stored picture.
    const string PlaceUpright = "vec2 gj_uv() { return vec2(gj_ox, gj_oy) + HOOKED_pos * vec2(gj_ow, gj_oh); }\n";
    // (The same lines as gj_part's.)
    const string PlaceTurned = "vec2 gj_uv() {\n" +
        "    vec2 pic = max(vec2(gj_pw, gj_ph), vec2(1.0));\n" +
        "    vec2 p = (HOOKED_pos - 0.5 - vec2(gj_px, gj_py)) * abs(target_size);\n" +
        "    return vec2(gj_cos * p.x + gj_sin * p.y, -gj_sin * p.x + gj_cos * p.y) / pic + 0.5;\n}\n";

    // SpotPlace.Edge and SpotPlace.Weight, line for line.
    const string Shared = "float gj_edge(float d, float soft) {\n" +
        "    float s = clamp(d / soft, -1.0, 1.0) * 1.5, t = abs(s);\n" +
        "    if (t <= 0.5) return 0.5 + s * (0.75 - s * s / 3.0);\n" +
        "    t = 1.5 - t;\n" +
        "    float e = t * t * t / 6.0;\n" +
        "    return s > 0.0 ? 1.0 - e : e;\n}\n" +
        "float gj_weight(vec2 q, vec2 h, float soft, float ellipse) {\n" +
        "    if (ellipse > 0.5) {\n" +
        "        vec2 n = q / h;\n" +
        "        float k0 = length(n), k1 = length(n / h);\n" +
        "        return gj_edge(k1 > 1e-6 ? k0 * (1.0 - k0) / k1 : soft, soft);\n" +
        "    }\n" +
        "    return gj_edge(h.x - abs(q.x), soft) * gj_edge(h.y - abs(q.y), soft);\n}\n";
}
