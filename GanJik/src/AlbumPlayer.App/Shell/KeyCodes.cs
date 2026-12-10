using Avalonia.Input;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// From the toolkit's keys to the command list's. Commands go by where a key sits on the keyboard (the physical
/// key), so Z, X, C and V do their job while Korean is being typed.
/// </summary>
public static class KeyCodes {
    public static KeyCode From(PhysicalKey key) => key switch {
        >= PhysicalKey.A and <= PhysicalKey.Z => KeyCode.A + (key - PhysicalKey.A),
        >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 => KeyCode.D0 + (key - PhysicalKey.Digit0),
        >= PhysicalKey.NumPad0 and <= PhysicalKey.NumPad9 => KeyCode.NumPad0 + (key - PhysicalKey.NumPad0),
        >= PhysicalKey.F1 and <= PhysicalKey.F12 => KeyCode.F1 + (key - PhysicalKey.F1),
        PhysicalKey.NumPadAdd => KeyCode.NumPadAdd,
        PhysicalKey.NumPadSubtract => KeyCode.NumPadSubtract,
        PhysicalKey.NumPadMultiply => KeyCode.NumPadMultiply,
        PhysicalKey.NumPadDivide => KeyCode.NumPadDivide,
        PhysicalKey.NumPadDecimal => KeyCode.NumPadDecimal,
        PhysicalKey.NumPadEnter => KeyCode.Enter,
        PhysicalKey.ArrowLeft => KeyCode.Left,
        PhysicalKey.ArrowRight => KeyCode.Right,
        PhysicalKey.ArrowUp => KeyCode.Up,
        PhysicalKey.ArrowDown => KeyCode.Down,
        PhysicalKey.Space => KeyCode.Space,
        PhysicalKey.Enter => KeyCode.Enter,
        PhysicalKey.Tab => KeyCode.Tab,
        PhysicalKey.Backspace => KeyCode.Backspace,
        PhysicalKey.Delete => KeyCode.Delete,
        PhysicalKey.Insert => KeyCode.Insert,
        PhysicalKey.Home => KeyCode.Home,
        PhysicalKey.End => KeyCode.End,
        PhysicalKey.PageUp => KeyCode.PageUp,
        PhysicalKey.PageDown => KeyCode.PageDown,
        PhysicalKey.Escape => KeyCode.Escape,
        PhysicalKey.Minus => KeyCode.Minus,
        PhysicalKey.Equal => KeyCode.Equal,
        PhysicalKey.BracketLeft => KeyCode.BracketLeft,
        PhysicalKey.BracketRight => KeyCode.BracketRight,
        PhysicalKey.Backslash => KeyCode.Backslash,
        PhysicalKey.IntlBackslash => KeyCode.IntlBackslash,
        PhysicalKey.Semicolon => KeyCode.Semicolon,
        PhysicalKey.Quote => KeyCode.Quote,
        PhysicalKey.Comma => KeyCode.Comma,
        PhysicalKey.Period => KeyCode.Period,
        PhysicalKey.Slash => KeyCode.Slash,
        PhysicalKey.Backquote => KeyCode.Backquote,
        _ => KeyCode.None,
    };

    public static KeyMods From(KeyModifiers mods) =>
        ((mods & KeyModifiers.Shift) != 0 ? KeyMods.Shift : 0) | ((mods & KeyModifiers.Control) != 0 ? KeyMods.Ctrl : 0) |
        ((mods & KeyModifiers.Alt) != 0 ? KeyMods.Alt : 0);

    /// <summary>The command a key press means in the large view, with the Shift, Ctrl and Alt held; null for none.</summary>
    public static CommandDef? CommandFor(KeyMap map, KeyEventArgs e) => map.CommandFor(From(e.PhysicalKey), From(e.KeyModifiers));
}
