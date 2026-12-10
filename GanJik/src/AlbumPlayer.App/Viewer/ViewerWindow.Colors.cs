using Avalonia;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AlbumPlayer.App.Viewer;

/// <summary>
/// The large view's own colors: its title bar, the bar under the picture, the columns beside it and its small windows
/// are light or dark by their own setting, the folder window by its own. The picture and the black around it are black
/// either way; what floats over the video in full screen is dark either way (the floating columns in their dark scope,
/// the bars drawn by the player). A change shows at once on every large view.
/// </summary>
public sealed partial class ViewerWindow {
    // Null until the first time; then whether the colors are light now.
    bool? lightColors;

    /// <summary>Light or dark by the setting now. "Follow Windows" asks Windows itself: the folder window may have chosen otherwise.</summary>
    static bool LightNow() =>
        AppState.Settings.ViewerLightTheme ?? Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant != PlatformThemeVariant.Dark;

    void UseColors() {
        bool light = LightNow();
        if (light == lightColors) return;
        bool first = lightColors == null;
        lightColors = light;
        var variant = light ? ThemeVariant.Light : ThemeVariant.Dark;
        RequestedThemeVariant = variant;
        TitleBar.UseDark(!light);
        foreach (var tool in tools) tool.RequestedThemeVariant = variant;
        if (!first) {
            // What draws itself with the colors of the moment (a thumbnail's ground, the strip of the part) is drawn again now,
            // not at its next change. (Only when the colors change: a setting that is changed seldom.)
            foreach (var visual in this.GetVisualDescendants()) visual.InvalidateVisual();
            foreach (var tool in tools) foreach (var visual in tool.GetVisualDescendants()) visual.InvalidateVisual();
        }
        Tell();
    }

    void WatchWindowsColors() {
        if (Application.Current?.PlatformSettings is not { } platform) return;
        platform.ColorValuesChanged += WindowsColorsChanged;
        Closed += (_, _) => platform.ColorValuesChanged -= WindowsColorsChanged;
    }

    // Windows' own colors changed: with "Follow Windows" the large view follows them.
    void WindowsColorsChanged(object? sender, PlatformColorValues values) => Dispatcher.UIThread.Post(() => { if (!gone) UseColors(); });
}
