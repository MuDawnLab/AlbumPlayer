namespace AlbumPlayer.Core;

/// <summary>
/// The keys of the old app (LoveMyShelf) whose meaning is another one here, for hands that are used to them: Enter saves the
/// part as a GIF, / saves the scene as a JPG, , . ; are the subtitles' timing and \ [ ] Backspace are the part (the old app's
/// ViewerKeys). A command here that had one of these keys gets another key; all the rest stays as it is.
/// </summary>
public static class OldAppKeys {
    /// <summary>What a key of the old app's does here, in the order it is shown.</summary>
    public static readonly IReadOnlyList<(string Id, KeyChord Key)> Meant = [
        ("saveGif", new(KeyCode.Enter)), ("saveJpg", new(KeyCode.Slash)),
        ("partCycle", new(KeyCode.Backslash)), ("partStart", new(KeyCode.BracketLeft)), ("partEnd", new(KeyCode.BracketRight)), ("partClear", new(KeyCode.Backspace)),
        ("subEarlier", new(KeyCode.Comma)), ("subLater", new(KeyCode.Period)), ("subReset", new(KeyCode.Semicolon)),
    ];

    // The old app's / was the number pad's / as well.
    static readonly KeyChord NumPadSlash = new(KeyCode.NumPadDivide);

    // Who loses a key to them gets one of these, the first that is free: the two of the thumbnails side by side, as they were.
    static readonly string[] First = ["coverWindow", "makeCover", "movingWindow"];
    // (5 is the brightness formula's first key since.)
    static readonly KeyCode[] Spare = [KeyCode.D1, KeyCode.D2, KeyCode.D3, KeyCode.D6, KeyCode.D7, KeyCode.D8, KeyCode.D9, KeyCode.D0,
        KeyCode.Quote, KeyCode.G, KeyCode.H, KeyCode.J, KeyCode.B, KeyCode.Minus, KeyCode.Backquote, KeyCode.Insert, KeyCode.Home, KeyCode.End, KeyCode.PageUp, KeyCode.PageDown,
        KeyCode.F2, KeyCode.F3, KeyCode.F5, KeyCode.F6, KeyCode.F7, KeyCode.F8, KeyCode.F9, KeyCode.F10, KeyCode.F12];

    /// <summary>Do all of them have the old app's keys?</summary>
    public static bool InForce(KeyMap now) => Meant.All(m => Commands.Find(m.Id) is { } c && now.ChordOf(c) == m.Key);

    /// <summary>These keys with the old app's laid over them.</summary>
    public static KeyMap Over(KeyMap now) {
        var commands = Commands.Viewer;
        var keys = new Dictionary<string, KeyChord>(StringComparer.Ordinal);
        var taken = new HashSet<KeyChord>();
        foreach (var (id, key) in Meant) { keys[id] = key; taken.Add(key); }
        var moved = new List<CommandDef>();
        foreach (var c in commands) {
            if (keys.ContainsKey(c.Id)) continue;
            var chord = now.ChordOf(c);
            if (!chord.IsNone && !taken.Add(chord)) moved.Add(c); else keys[c.Id] = chord;
        }
        // The second keys the person gave stay, except where the old app needs the key.
        var next = new Dictionary<string, KeyChord>(StringComparer.Ordinal);
        foreach (var c in commands) {
            var second = now.SecondOf(c);
            if (!second.IsNone && taken.Add(second)) next[c.Id + KeyMap.SecondMark] = second;
        }
        if (!next.ContainsKey("saveJpg" + KeyMap.SecondMark) && taken.Add(NumPadSlash)) next["saveJpg" + KeyMap.SecondMark] = NumPadSlash;
        foreach (var c in moved.OrderBy(c => Array.IndexOf(First, c.Id) is >= 0 and var i ? i : First.Length)) {
            var key = !c.Default.IsNone && taken.Add(c.Default) ? c.Default : Spare.Select(k => new KeyChord(k)).FirstOrDefault(k => !taken.Contains(k));
            taken.Add(key);
            keys[c.Id] = key;
        }
        foreach (var c in commands) if (!keys[c.Id].IsNone && keys[c.Id] != c.Default) next[c.Id] = keys[c.Id];
        return new KeyMap(commands, next);
    }

    /// <summary>The commands whose key is another one in the second map: first the old app's, then those that made room.</summary>
    public static IReadOnlyList<(CommandDef Command, KeyChord Before, KeyChord After)> Changes(KeyMap before, KeyMap after) {
        var all = Commands.Viewer.Select(c => (c, before.ChordOf(c), after.ChordOf(c))).Where(x => x.Item2 != x.Item3).ToList();
        int Place(CommandDef c) { for (int i = 0; i < Meant.Count; i++) if (Meant[i].Id == c.Id) return i; return Meant.Count + (Array.IndexOf(First, c.Id) is >= 0 and var f ? f : First.Length); }
        return all.OrderBy(x => Place(x.c)).ToList();
    }

    /// <summary>The name under which the keys from before are kept, so that [Undo] gives them back (also another day).</summary>
    public const string BeforeUi = "keysBeforeOld";

    /// <summary>Changed keys as one line of text ("-": none are changed).</summary>
    public static string Write(KeyMap map) =>
        map.Changed.Count == 0 ? "-" : string.Join(';', map.Changed.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value.ToStored()));

    /// <summary>Null for a text that is none of these (nothing is given back then).</summary>
    public static KeyMap? Read(string text) {
        if (text.Length == 0) return null;
        var changed = new Dictionary<string, KeyChord>(StringComparer.Ordinal);
        if (text != "-")
            foreach (string part in text.Split(';')) {
                int at = part.IndexOf('=');
                if (at <= 0 || !KeyChord.TryParse(part[(at + 1)..], out var chord)) return null;
                changed[part[..at]] = chord;
            }
        return new KeyMap(Commands.Viewer, changed);
    }
}
