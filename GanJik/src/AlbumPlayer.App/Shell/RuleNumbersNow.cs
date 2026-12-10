using Avalonia.Threading;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// Shared live brightness-rule parameters across all open viewer and formula windows.
/// While a slider is being dragged they update many times a second: every open large view and every
/// formula shows each change at once, and the setting is saved once the line rests (a saved setting makes every window
/// look at the settings again, which is no work to do many times a second).
/// </summary>
public static class RuleNumbersNow {
    static LightNumbers? current = AppState.Settings.RuleNumbers;
    static bool drafting;
    static readonly DispatcherTimer rest = new() { Interval = TimeSpan.FromMilliseconds(350) };

    static RuleNumbersNow() {
        rest.Tick += (_, _) => Save();
        AppState.SettingsChanged += () => {
            if (drafting) return;
            var saved = AppState.Settings.RuleNumbers;
            if (saved == current) return;
            current = saved;
            Changed?.Invoke();
        };
    }

    /// <summary>The numbers now; null: the first ones.</summary>
    public static LightNumbers? Current => current;

    /// <summary>The numbers changed (on the screen thread).</summary>
    public static event Action? Changed;

    /// <summary>The person set other numbers. <paramref name="resting"/>: false while a line is still moving (saved a moment after it
    /// rests); true saves them now.</summary>
    public static void Set(LightNumbers? numbers, bool resting = true) {
        IoGuard.AssertOnUi();
        if (numbers is { IsFirst: true }) numbers = null;
        if (numbers != current) { current = numbers; Changed?.Invoke(); }
        if (resting) Save();
        else { drafting = true; rest.Stop(); rest.Start(); }
    }

    static void Save() {
        rest.Stop();
        drafting = false;
        AppState.Change(AppSettings.LightRule, LightNumbers.Stored(current));
    }
}
