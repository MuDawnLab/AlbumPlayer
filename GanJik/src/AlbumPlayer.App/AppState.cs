using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;
using AlbumPlayer.Data;

namespace AlbumPlayer.App;

/// <summary>
/// What the running program knows, as the screen sees it: the settings (a snapshot that never changes; a change
/// swaps in a new one) and the stores behind them. The screen reads from here and never from the database;
/// a change is applied on screen at once and its saving is handed to the store's own thread.
/// </summary>
public static class AppState {
    public static AppPaths? Paths { get; private set; }
    public static LibraryStore? Library { get; private set; }
    public static CacheStore? Cache { get; private set; }
    public static DbOpenState LibraryState { get; private set; } = DbOpenState.Failed;
    public static bool Loaded { get; private set; }
    /// <summary>Everything behind the folder windows (lists, drives, tile pictures, work behind). Null until the
    /// records have been opened.</summary>
    public static Catalog? Catalog { get; private set; }

    public static SettingsSnapshot Settings { get; private set; } = SettingsSnapshot.Empty;
    /// <summary>Raised on the screen thread after the settings changed (by the person, or when they were read at start).</summary>
    public static event Action? SettingsChanged;
    /// <summary>Raised on the screen thread once, when the records have been opened and read (or could not be).</summary>
    public static event Action? LoadedChanged;

    static readonly WeakFollowers Followers = new();
    // What the person changed before the records had been read (the window may show a moment before they are).
    static readonly HashSet<string> changedBeforeLoad = new(StringComparer.Ordinal);

    /// <summary>
    /// Runs <paramref name="update"/> whenever a setting changes, for as long as the control lives. The control is
    /// followed weakly: a closed window's controls are let go with it.
    /// </summary>
    public static void Follow(Control control, Action update) => Followers.Add(control, update);

    /// <summary>The start-up worker's result arrives: the stores and the settings read from them.</summary>
    public static void Arrive(Startup.Result result) {
        IoGuard.AssertOnUi();
        Paths = result.Paths;
        Library = result.Library;
        Cache = result.Cache;
        LibraryState = result.LibraryState;
        Catalog = result.Catalog;
        Loaded = true;
        // What the person chose while the records were still being read wins over what was read, and is saved now.
        var settings = result.Settings;
        foreach (string key in changedBeforeLoad) settings = settings.WithStored(key, Settings.Stored(key));
        // Until 0.3.0 the cells began as 3:4, and a first value is never written down: whoever used those keeps 3:4.
        bool keepShape = settings.Stored(AppSettings.TileShape.Key) == null && !changedBeforeLoad.Contains(AppSettings.TileShape.Key) &&
            settings.Ui("newsSeen").StartsWith("0.", StringComparison.Ordinal) && !settings.UiFlag("shapeKept");
        if (keepShape) {
            settings = settings.With(AppSettings.TileShape, AppSettings.Shape34).WithStored(AppSettings.UiPrefix + "shapeKept", "1");
            changedBeforeLoad.Add(AppSettings.TileShape.Key);
            changedBeforeLoad.Add(AppSettings.UiPrefix + "shapeKept");
        }
        Use(settings);
        foreach (string key in changedBeforeLoad) Save(key);
        changedBeforeLoad.Clear();
        LoadedChanged?.Invoke();
    }

    /// <summary>The person changed a setting: shown at once, saved behind.</summary>
    public static void Change(SettingDef setting, string value) {
        IoGuard.AssertOnUi();
        var next = Settings.With(setting, value);
        if (next.Text(setting) == Settings.Text(setting)) return;
        if (setting == AppSettings.MathFaceLikeness) {
            next = next.WithStored(setting.Key, next.Text(setting));
            if (Paths != null) _ = FaceSearch.SaveLikeness(Paths, next.Get(AppSettings.MathFaceLikeness));
        }
        Use(next);
        if (Loaded) Save(setting.Key); else changedBeforeLoad.Add(setting.Key);
    }

    public static void Change(NumberSetting setting, int value) =>
        Change(setting, value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static void Change(DecimalSetting setting, double value) => Change(setting, setting.WriteValue(setting.Clamp(value)));

    static readonly FontFamily FontKorean = new("avares://AlbumPlayer/Assets/Fonts#Pretendard, Segoe UI, Malgun Gothic, Yu Gothic UI, Meiryo, Microsoft YaHei UI, Microsoft JhengHei UI");
    static readonly FontFamily FontJapanese = new("Segoe UI, Yu Gothic UI, Meiryo, avares://AlbumPlayer/Assets/Fonts#Pretendard, Malgun Gothic, Microsoft YaHei UI, Microsoft JhengHei UI");
    static readonly FontFamily FontChineseSimplified = new("Segoe UI, Microsoft YaHei UI, Yu Gothic UI, Meiryo, Microsoft JhengHei UI, avares://AlbumPlayer/Assets/Fonts#Pretendard, Malgun Gothic");
    static readonly FontFamily FontChineseTraditional = new("Segoe UI, Microsoft JhengHei UI, Microsoft YaHei UI, Yu Gothic UI, Meiryo, avares://AlbumPlayer/Assets/Fonts#Pretendard, Malgun Gothic");

    static void Use(SettingsSnapshot next) {
        Settings = next;
        MathParams.Apply(next);
        var app = Application.Current;
        if (app != null) {
            app.RequestedThemeVariant = next.LightTheme switch { true => ThemeVariant.Light, false => ThemeVariant.Dark, null => ThemeVariant.Default };
            app.Resources["AppFont"] = next.Language switch {
                AppLanguage.Japanese => FontJapanese,
                AppLanguage.ChineseSimplified => FontChineseSimplified,
                AppLanguage.ChineseTraditional => FontChineseTraditional,
                _ => FontKorean,
            };
        }
        L.Use(next.Language);
        UiScale.Set(next.UiScale);
        Followers.Raise();
        SettingsChanged?.Invoke();
    }

    /// <summary>Applies a refreshed settings snapshot loaded from disk (e.g. after merging a backup).</summary>
    internal static void ReloadSettings(SettingsSnapshot next) {
        IoGuard.AssertOnUi();
        Use(next);
    }

    /// <summary>The person changed the large view's keys.</summary>
    public static void ChangeKeys(KeyMap map) {
        IoGuard.AssertOnUi();
        var before = Settings;
        var next = Settings.WithViewerKeys(map);
        Use(next);
        foreach (string id in Commands.Viewer.SelectMany(c => new[] { c.Id, c.Id + KeyMap.SecondMark })) {
            string key = AppSettings.ShortcutPrefix + id;
            if (before.Stored(key) == next.Stored(key)) continue;
            if (Loaded) Save(key); else changedBeforeLoad.Add(key);
        }
    }

    static void Save(string key) {
        if (Library == null || LibraryState != DbOpenState.Ready) return;
        // Not awaited: the store's thread writes it. A failure is written down, and the setting stays as chosen for this run.
        Library.SaveSetting(key, Settings.Stored(key)).ContinueWith(
            task => ErrorLog.Quiet(task.Exception!), TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>For the tests and checks: back to a fresh start.</summary>
    internal static void ResetForChecks() {
        Paths = null; Library = null; Cache = null; LibraryState = DbOpenState.Failed; Loaded = false; Catalog = null;
        changedBeforeLoad.Clear();
        Use(SettingsSnapshot.Empty);
    }

    /// <summary>For the tests and checks: settings without any store behind them.</summary>
    internal static void UseForChecks(SettingsSnapshot settings) => Use(settings);

    /// <summary>For the tests and checks: records folders of their own.</summary>
    internal static void UseForChecks(AppPaths? paths) => Paths = paths;

    /// <summary>For the tests and checks: a catalog of their own making.</summary>
    internal static void UseForChecks(Catalog? catalog) => Catalog = catalog;

    /// <summary>
    /// Something a window remembers by itself (the width of the folder tree, the last place): kept like a setting,
    /// shown as none. Null or the fallback's own text forgets it.
    /// </summary>
    public static void Remember(string name, string? value) {
        IoGuard.AssertOnUi();
        string key = AppSettings.UiPrefix + name;
        if (Settings.Stored(key) == value) return;
        Settings = Settings.WithStored(key, value);
        if (Loaded) Save(key); else changedBeforeLoad.Add(key);
    }

    // A default used at payment confirmation must not be acknowledged before the write succeeds.
    internal static async Task<bool> RememberAfterSave(string name, string value) {
        IoGuard.AssertOnUi();
        if (!Loaded || Library is not { } store || LibraryState != DbOpenState.Ready) return false;
        string key = AppSettings.UiPrefix + name;
        try { await store.SaveSetting(key, value); }
        catch { return false; }
        if (store != Library) return false;
        Settings = Settings.WithStored(key, value);
        return true;
    }

    /// <summary>For the checks: how many controls follow the settings.</summary>
    internal static int Followed => Followers.Count;
}
