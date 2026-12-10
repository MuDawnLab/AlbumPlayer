using System.Runtime.InteropServices;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows.Shell;

/// <summary>Windows' own color window, where a color can be picked or typed as numbers. It waits for the person, so it
/// runs on a thread of its own (<see cref="StaWorker"/>).</summary>
public static unsafe partial class ColorWindow {
    [StructLayout(LayoutKind.Sequential)]
    struct CHOOSECOLOR {
        public uint Size;
        public nint Owner, Instance;
        public uint Result;
        public uint* Custom;
        public uint Flags;
        public nint Data, Hook, Template;
    }

    [LibraryImport("comdlg32.dll", EntryPoint = "ChooseColorW")]
    private static partial int ChooseColor(CHOOSECOLOR* choice);

    static readonly uint[] Custom = [.. Enumerable.Repeat(0xFFFFFFu, 16)];

    /// <param name="argb">The color it begins with.</param>
    /// <returns>The one picked, solid; null when the window was cancelled.</returns>
    public static uint? Ask(uint argb, nint owner) {
        IoGuard.AssertOffUi();
        const uint CC_RGBINIT = 1, CC_FULLOPEN = 2, CC_ANYCOLOR = 0x100;
        fixed (uint* custom = Custom) {
            var choice = new CHOOSECOLOR { Size = (uint)sizeof(CHOOSECOLOR), Owner = owner, Result = Swap(argb), Custom = custom, Flags = CC_RGBINIT | CC_FULLOPEN | CC_ANYCOLOR };
            return ChooseColor(&choice) == 0 ? null : 0xFF000000 | Swap(choice.Result);
        }
    }

    // Windows writes blue first.
    static uint Swap(uint color) => (color & 0xFF) << 16 | color & 0xFF00 | color >> 16 & 0xFF;
}
