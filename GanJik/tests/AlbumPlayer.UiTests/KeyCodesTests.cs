using Avalonia.Input;
using AlbumPlayer.App.Shell;

namespace AlbumPlayer.UiTests;

public class KeyCodesTests {
    [Theory]
    [InlineData(PhysicalKey.A, KeyCode.A)]
    [InlineData(PhysicalKey.K, KeyCode.K)]
    [InlineData(PhysicalKey.Z, KeyCode.Z)]
    [InlineData(PhysicalKey.Digit0, KeyCode.D0)]
    [InlineData(PhysicalKey.Digit4, KeyCode.D4)]
    [InlineData(PhysicalKey.Digit9, KeyCode.D9)]
    [InlineData(PhysicalKey.NumPad0, KeyCode.NumPad0)]
    [InlineData(PhysicalKey.NumPad5, KeyCode.NumPad5)]
    [InlineData(PhysicalKey.NumPad9, KeyCode.NumPad9)]
    [InlineData(PhysicalKey.F1, KeyCode.F1)]
    [InlineData(PhysicalKey.F4, KeyCode.F4)]
    [InlineData(PhysicalKey.F11, KeyCode.F11)]
    [InlineData(PhysicalKey.F12, KeyCode.F12)]
    [InlineData(PhysicalKey.Slash, KeyCode.Slash)]
    [InlineData(PhysicalKey.NumPadDivide, KeyCode.NumPadDivide)]
    [InlineData(PhysicalKey.NumPadEnter, KeyCode.Enter)]
    [InlineData(PhysicalKey.Backslash, KeyCode.Backslash)]
    [InlineData(PhysicalKey.ArrowLeft, KeyCode.Left)]
    [InlineData(PhysicalKey.Equal, KeyCode.Equal)]
    [InlineData(PhysicalKey.None, KeyCode.None)]
    public void A_key_is_known_by_where_it_sits(PhysicalKey key, KeyCode expected) {
        Assert.Equal(expected, KeyCodes.From(key));
    }

    [Fact]
    public void Every_letter_digit_and_function_key_lines_up() {
        // The toolkit's names are matched one by one, so a gap in its numbering can't shift a whole row of keys.
        foreach (var name in Enum.GetNames<KeyCode>()) {
            string theirs = name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1]) ? "Digit" + name[1]
                : name is "Left" or "Right" or "Up" or "Down" ? "Arrow" + name : name;
            if (!Enum.TryParse(theirs, out PhysicalKey key)) continue;
            Assert.Equal(Enum.Parse<KeyCode>(name), KeyCodes.From(key));
        }
    }

    [Fact]
    public void Shift_ctrl_and_alt_are_carried_over_and_a_press_finds_its_command() {
        Assert.Equal(KeyMods.Ctrl | KeyMods.Alt, KeyCodes.From(KeyModifiers.Control | KeyModifiers.Alt));
        Assert.Equal(KeyMods.Shift, KeyCodes.From(KeyModifiers.Shift));
        var press = new KeyEventArgs { PhysicalKey = PhysicalKey.ArrowLeft, KeyModifiers = KeyModifiers.Control | KeyModifiers.Alt };
        Assert.Equal("back300", KeyCodes.CommandFor(KeyMap.Defaults, press)!.Id);
        // Korean being typed changes the letter a key gives, not the key: V is still "2x speed".
        var hangul = new KeyEventArgs { PhysicalKey = PhysicalKey.V, Key = Key.ImeProcessed };
        Assert.Equal("double", KeyCodes.CommandFor(KeyMap.Defaults, hangul)!.Id);
    }
}
