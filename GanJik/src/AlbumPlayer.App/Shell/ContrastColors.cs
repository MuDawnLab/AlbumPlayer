using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace AlbumPlayer.App.Shell;

/// <summary>System contrast takes precedence over both window themes while enabled.
/// Remove the overrides on exit so the album and viewer keep their independent choices.</summary>
internal static partial class ContrastColors {
    [LibraryImport("user32.dll")]
    private static partial uint GetSysColor(int index);

    internal readonly record struct Palette(Color Paper, Color Ink, Color Highlight, Color HighlightText, Color Gray);

    static Color SystemColor(int index) {
        uint bgr = GetSysColor(index);
        return Color.FromRgb((byte)bgr, (byte)(bgr >> 8), (byte)(bgr >> 16));
    }

    public static void Watch(Application app) {
        if (app.PlatformSettings is not { } platform || !OperatingSystem.IsWindows()) return;
        void Refresh() {
            // COLOR_WINDOW, WINDOWTEXT, HIGHLIGHT, HIGHLIGHTTEXT and GRAYTEXT.
            Apply(app, platform.GetColorValues().ContrastPreference == ColorContrastPreference.High
                ? new Palette(SystemColor(5), SystemColor(8), SystemColor(13), SystemColor(14), SystemColor(17))
                : null);
        }
        Refresh();
        platform.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(Refresh);
    }

    internal static void Apply(Application app, Palette? palette) {
        if (palette == null && !app.Resources.ContainsKey("Paper")) return;
        var colors = palette.GetValueOrDefault();
        void Set(Color color, params string[] names) {
            var brush = new SolidColorBrush(color);
            foreach (string key in names) {
                if (palette == null) app.Resources.Remove(key);
                else app.Resources[key] = brush;
            }
        }
        // Selected rows have text and icons of their own. Keep them on the window
        // surface and use a check or edge for selection. Solid buttons use the highlight pair.
        Set(colors.Paper, "Paper", "Panel", "CardBack", "TileBand", "Field", "Action", "Selected", "DisabledBack", "Raised", "Pressed");
        Set(colors.Ink, "Text", "Subtle", "Line", "CardLine", "StrongLine", "ActionLine", "ScrollThumb", "FocusLine", "Warning", "Error", "Success", "OnSelection", "Found");
        Set(colors.Highlight, "Accent", "AccentHover", "AccentPressed", "CloseHover");
        Set(colors.HighlightText, "OnAccent", "OnClose");
        Set(colors.Gray, "Disabled");
    }
}
