using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace AlbumPlayer.Checks;

/// <summary>
/// A hand for windows nobody sees: presses, double presses, drags, wheel turns and keys are handed to the window as the
/// very messages Windows sends it (the window's own procedure takes them), so what happens is what happens under a real
/// mouse and keyboard. The person's mouse and keyboard are not touched.
/// </summary>
sealed partial class Hand {
    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")] private static partial nint SendMessage(nint window, uint message, nint w, nint l);
    [LibraryImport("user32.dll")] private static partial uint MapVirtualKeyW(uint code, uint kind);
    [LibraryImport("user32.dll")] private static partial short VkKeyScanW(ushort letter);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetKeyboardState(Span<byte> state);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetKeyboardState(ReadOnlySpan<byte> state);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ClientToScreen(nint window, ref POINT point);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    const uint MOVE = 0x200, LDOWN = 0x201, LUP = 0x202, WHEEL = 0x20A, KEYDOWN = 0x100, KEYUP = 0x101, CHAR = 0x102;
    const int MK_LBUTTON = 1, MK_SHIFT = 4, MK_CONTROL = 8;

    readonly TopLevel window;
    nint Handle => Harness.Handle(window);
    KeyModifiers held;
    public Hand(TopLevel window) { this.window = window; }
    public Hand(AlbumPlayer.App.Making.MovingPane pane) : this(pane.Shell!) { }

    /// <summary>Keys held while the next things are done.</summary>
    public IDisposable With(KeyModifiers mods) {
        held = mods;
        Span<byte> state = stackalloc byte[256];
        GetKeyboardState(state);
        byte[] before = state.ToArray();
        if (mods.HasFlag(KeyModifiers.Shift)) state[0x10] = state[0xA0] = 0x80;
        if (mods.HasFlag(KeyModifiers.Control)) state[0x11] = state[0xA2] = 0x80;
        if (mods.HasFlag(KeyModifiers.Alt)) state[0x12] = state[0xA4] = 0x80;
        SetKeyboardState(state);
        return new Let(() => { held = default; SetKeyboardState(before); });
    }

    sealed class Let(Action go) : IDisposable { public void Dispose() => go(); }

    int Flags(bool down) => (down ? MK_LBUTTON : 0) | (held.HasFlag(KeyModifiers.Shift) ? MK_SHIFT : 0) | (held.HasFlag(KeyModifiers.Control) ? MK_CONTROL : 0);

    (int X, int Y) At(Visual control, Point p) {
        var at = control.TranslatePoint(p, window) ?? default;
        return ((int)Math.Round(at.X * window.RenderScaling), (int)Math.Round(at.Y * window.RenderScaling));
    }

    static nint Pack(int x, int y) => (nint)(uint)((y & 0xFFFF) << 16 | x & 0xFFFF);
    static Point Middle(Visual control) => new(control.Bounds.Width / 2, control.Bounds.Height / 2);

    void Say(uint message, int flags, Visual control, Point p) { var (x, y) = At(control, p); SendMessage(Handle, message, flags, Pack(x, y)); }

    /// <summary>Time that passes between two separate presses (so they are not taken for a double one).</summary>
    public static Task Apart() => Task.Delay(650);

    public async Task Move(Visual control, Point p) { Say(MOVE, Flags(false), control, p); await Task.Delay(1); }

    /// <summary>The pointer is on it, and nothing after that: what lights up stays (Windows would say at once that the real
    /// pointer is elsewhere).</summary>
    public void MoveNow(Visual control, Point p) => Say(MOVE, Flags(false), control, p);

    public async Task Down(Visual control, Point p) { Say(MOVE, Flags(false), control, p); Say(LDOWN, Flags(true), control, p); await Task.Delay(1); }
    public async Task Drag(Visual control, Point p) { Say(MOVE, Flags(true), control, p); await Task.Delay(5); }
    public async Task Up(Visual control, Point p) { Say(LUP, Flags(false), control, p); await Task.Delay(1); }

    public async Task Click(Visual control, Point? at = null) {
        var p = at ?? Middle(control);
        await Down(control, p);
        await Up(control, p);
        await Task.Delay(30);
    }

    public async Task DoubleClick(Visual control, Point? at = null) {
        var p = at ?? Middle(control);
        await Down(control, p); await Up(control, p); await Down(control, p); await Up(control, p);
        await Task.Delay(30);
    }

    /// <summary>Pressed, moved there in steps, let go.</summary>
    public async Task Pull(Visual control, Point from, Point to, int steps = 8) {
        await Down(control, from);
        for (int i = 1; i <= steps; i++) await Drag(control, from + (to - from) * ((double)i / steps));
        await Up(control, to);
        await Task.Delay(30);
    }

    public async Task Wheel(Visual control, Point p, int notches) {
        var (x, y) = At(control, p);
        var at = new POINT { X = x, Y = y };
        ClientToScreen(Handle, ref at);
        Say(MOVE, Flags(false), control, p);
        SendMessage(Handle, WHEEL, (nint)(uint)((short)(notches * 120) << 16 | Flags(false)), Pack(at.X, at.Y));
        await Task.Delay(5);
    }

    public void KeyDown(int virtualKey, bool extended = false, uint scan = 0) => SendMessage(Handle, KEYDOWN, virtualKey, (nint)(1 | (scan != 0 ? scan : MapVirtualKeyW((uint)virtualKey, 0)) << 16 | (extended ? 1u << 24 : 0)));
    public void KeyUp(int virtualKey, bool extended = false) => SendMessage(Handle, KEYUP, virtualKey, unchecked((nint)(uint)(1 | (int)(MapVirtualKeyW((uint)virtualKey, 0) << 16) | (extended ? 1 << 24 : 0) | 3 << 30)));

    /// <summary>A key pressed and let go.</summary>
    public async Task Key(int virtualKey, bool extended = false) { KeyDown(virtualKey, extended); KeyUp(virtualKey, extended); await Task.Delay(20); }
    public Task Left() => Key(0x25, true);
    public Task Up() => Key(0x26, true);
    public Task Right() => Key(0x27, true);
    public Task Down_() => Key(0x28, true);

    /// <summary>Letters as they are typed: each with its key (a letter that has no key of its own: F24, which nothing uses).</summary>
    public async Task Type(string letters) {
        foreach (char c in letters) {
            short known = VkKeyScanW(c);
            int key = known == -1 || (known & 0xFF00) != 0 ? 0x87 : known & 0xFF;
            KeyDown(key);
            SendMessage(Handle, CHAR, c, 1);
            KeyUp(key);
            await Task.Delay(1);
        }
    }
}
