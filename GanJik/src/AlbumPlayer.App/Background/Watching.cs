using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

/// <summary>
/// Which large views play a video that someone watches or hears now. While one does and '다른 프로그램이 바쁠 때 영상을 먼저' is on,
/// the program goes first (<see cref="VideoFirst"/>), and while '영상을 보는 동안 고른 프로그램이 양보하기' is on the programs chosen
/// there go one step lower (<see cref="GiveWay"/>); the moment none does, or the setting is turned off, each is back
/// as it was. A view counts while it plays a video (not paused, not failed) and is on the screen (not minimized), or
/// makes a sound (it has one, not muted, not at 0).
/// </summary>
public static class Watching {
    static readonly Lock gate = new();
    static readonly HashSet<object> views = new(ReferenceEqualityComparer.Instance);
    static bool following;

    /// <summary>A large view says whether it plays a video someone watches or hears. Screen thread.</summary>
    public static void Set(object who, bool on) {
        if (!following) { following = true; AppState.SettingsChanged += Apply; }
        lock (gate) { if (on) views.Add(who); else views.Remove(who); }
        Apply();
    }

    static void Apply() {
        bool any;
        lock (gate) any = views.Count > 0;
        // (Off: never asked at all, as before the setting was there.)
        VideoFirst.Set(any && AppState.Settings.Get(AppSettings.VideoFirst));
        GiveWay.Set(any && AppState.Settings.Get(AppSettings.GiveWay), AppSettings.GiveWayNames(AppState.Settings.Get(AppSettings.GiveWayPrograms)));
    }
}
