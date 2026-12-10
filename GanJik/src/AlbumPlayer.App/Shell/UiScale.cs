namespace AlbumPlayer.App.Shell;

/// <summary>
/// "Text and button size": one number for every window. Each window has a layout transform around everything
/// it shows; text, buttons, icons and spacing grow together and text is drawn again at the new size, so it is
/// never blurry. Pop-ups take the scale from whatever opened them (Popup.InheritsTransform in App.axaml).
/// What is not scaled by it: the size of photo tiles (they have their own "cover size") and the native video
/// area, which sits outside the transform.
/// </summary>
public static class UiScale {
    public const double Min = 0.7, Max = 2.0;

    public static double Current { get; private set; } = 1.0;
    public static event Action? Changed;

    public static void Set(double scale) {
        scale = Math.Clamp(scale, Min, Max);
        if (Math.Abs(scale - Current) < 0.0001) return;
        Current = scale;
        Changed?.Invoke();
    }
}
