namespace AlbumPlayer.Core;

/// <summary>
/// Keys by where they sit on the keyboard, not by the letter they type. So Z, X, C and V keep working while
/// Korean is being typed.
/// </summary>
public enum KeyCode {
    None = 0,
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    NumPad0, NumPad1, NumPad2, NumPad3, NumPad4, NumPad5, NumPad6, NumPad7, NumPad8, NumPad9,
    NumPadAdd, NumPadSubtract, NumPadMultiply, NumPadDivide, NumPadDecimal,
    Left, Right, Up, Down,
    Space, Enter, Tab, Backspace, Delete, Insert, Home, End, PageUp, PageDown, Escape,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    Minus, Equal, BracketLeft, BracketRight, Backslash, IntlBackslash, Semicolon, Quote, Comma, Period, Slash, Backquote,
}

[Flags]
public enum KeyMods { None = 0, Shift = 1, Ctrl = 2, Alt = 4 }

/// <summary>A key together with the Shift, Ctrl and Alt held with it: what a command is given, as one whole.</summary>
public readonly record struct KeyChord(KeyCode Key, KeyMods Mods = KeyMods.None) {
    /// <summary>No key at all.</summary>
    public static readonly KeyChord None = default;
    public bool IsNone => Key == KeyCode.None;

    /// <summary>How it is stored: "Ctrl+Alt+Left", "Shift+Slash", "G". Names, not signs, so it reads back the same
    /// whatever the keyboard or language.</summary>
    public string ToStored() =>
        ((Mods & KeyMods.Ctrl) != 0 ? "Ctrl+" : "") + ((Mods & KeyMods.Alt) != 0 ? "Alt+" : "") +
        ((Mods & KeyMods.Shift) != 0 ? "Shift+" : "") + Key;

    /// <summary>Reads what <see cref="ToStored"/> wrote. False for anything else (the stored value is then ignored).</summary>
    public static bool TryParse(string? stored, out KeyChord chord) {
        chord = None;
        if (string.IsNullOrEmpty(stored)) return false;
        var mods = KeyMods.None;
        string[] parts = stored.Split('+');
        for (int i = 0; i < parts.Length - 1; i++) {
            KeyMods one = parts[i] switch { "Ctrl" => KeyMods.Ctrl, "Alt" => KeyMods.Alt, "Shift" => KeyMods.Shift, _ => KeyMods.None };
            if (one == KeyMods.None || (mods & one) != 0) return false;
            mods |= one;
        }
        string name = parts[^1];
        // Only the names of the list: a number ("12") would also parse as an enum value, and is not a key.
        if (name.Length == 0 || char.IsAsciiDigit(name[0]) || name[0] == '-') return false;
        if (!Enum.TryParse(name, out KeyCode key) || !Enum.IsDefined(key) || key == KeyCode.None) return false;
        chord = new KeyChord(key, mods);
        return true;
    }
}

public static class KeyNames {
    /// <summary>How a key is written on its chip: the same signs as on the keyboard and in the guide.</summary>
    public static string Label(KeyCode key) {
        switch (key) {
            case KeyCode.Left: return "←";
            case KeyCode.Right: return "→";
            case KeyCode.Up: return "↑";
            case KeyCode.Down: return "↓";
            case KeyCode.Slash: return "/";
            case KeyCode.NumPadDivide: return "Num /";
            case KeyCode.NumPadMultiply: return "Num *";
            case KeyCode.NumPadSubtract: return "Num −";
            case KeyCode.NumPadAdd: return "Num +";
            case KeyCode.NumPadDecimal: return "Num .";
            case KeyCode.BracketLeft: return "[";
            case KeyCode.BracketRight: return "]";
            case KeyCode.Backslash:
            case KeyCode.IntlBackslash: return "\\";
            case KeyCode.Comma: return ",";
            case KeyCode.Period: return ".";
            case KeyCode.Semicolon: return ";";
            case KeyCode.Quote: return "'";
            case KeyCode.Minus: return "-";
            case KeyCode.Equal: return "=";
            case KeyCode.Backquote: return "`";
        }
        if (key >= KeyCode.D0 && key <= KeyCode.D9) return ((int)(key - KeyCode.D0)).ToString();
        if (key >= KeyCode.NumPad0 && key <= KeyCode.NumPad9) return "Num " + (int)(key - KeyCode.NumPad0);
        return key.ToString();
    }

    /// <summary>The key with the Shift / Ctrl / Alt that go with it: "Ctrl+Alt+←". Empty for no key.</summary>
    public static string Label(KeyChord chord) => chord.IsNone ? "" :
        ((chord.Mods & KeyMods.Ctrl) != 0 ? "Ctrl+" : "") + ((chord.Mods & KeyMods.Alt) != 0 ? "Alt+" : "") +
        ((chord.Mods & KeyMods.Shift) != 0 ? "Shift+" : "") + Label(chord.Key);

    /// <summary>The key a command has now (its own, not a second one); empty for none.</summary>
    public static string Of(KeyMap keys, string command) => Commands.Find(command) is { } known ? Label(keys.ChordOf(known)) : "";

    /// <summary>A key written behind the words of a button: in brackets right after them, with no space, "원래대로(Z)". Every
    /// button that writes its key writes it this one way. Empty for no key, and then no brackets either.</summary>
    public static string Behind(string key) => key.Length == 0 ? "" : "(" + key + ")";

    /// <summary>The key a command has now behind the words of a button: "(4)"; empty for none.</summary>
    public static string After(KeyMap keys, string command) => Behind(Of(keys, command));

    /// <summary>Both assigned keys, including a secondary key used on its own.</summary>
    public static string Assigned(KeyMap keys, string command) {
        if (Commands.Find(command) is not { } known) return "";
        string first = Label(keys.ChordOf(known)), second = Label(keys.SecondOf(known));
        return first.Length == 0 ? second : second.Length == 0 || second == first ? first : first + " / " + second;
    }

    /// <summary>The current bindings behind the words of a tip.</summary>
    public static string InTip(KeyMap keys, string command) => Assigned(keys, command) is { Length: > 0 } key ? " (" + key + ")" : "";

    /// <summary>The keys of the commands of one line, one after another: "W E".</summary>
    public static string Pair(KeyMap keys, params string[] commands) => string.Join(' ', commands.Select(c => Of(keys, c)).Where(k => k.Length > 0));
}
