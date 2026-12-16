using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// The last window (a folder window, a large view or a playlist editor) is being closed while files are being made, moved or
/// copied, or AI work is running. Depending on <see cref="AppSettings.CloseWhileWorking"/> the window closes and the work goes
/// on in the tray (<see cref="Finishing"/>), or the work stops and the program ends, or the person is asked first. Windows
/// shutting down or signing out, the program closing itself, and runs for the checks are never held up.
/// </summary>
internal static class LastWindowGuard {
    static Window? passing;
    static bool asking;

    /// <summary>For the checks: asked even in a check run, and answered by this instead of a window when set.</summary>
    internal static bool OnForChecks { get; set; }
    internal static Func<Window, string, Task<(string? Choice, bool Remember)>>? AnswerForChecks { get; set; }

    /// <summary>Called first thing when one of those windows would close. True: the close was held (e.Cancel is set).</summary>
    public static bool Holds(Window window, WindowClosingEventArgs e) {
        if (e.Cancel) return false;
        if (ReferenceEquals(passing, window)) return false;
        if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return false;
        if (AlbumPlayerApp.Leaving || AppState.Catalog is not { } catalog) return false;
        if (!OnForChecks && (AlbumPlayerApp.Args.Check != null || AlbumPlayerApp.Args.NoFocus)) return false;
        if (!IsLast(window)) return false;
        if (Finishing.GoingOn(catalog) is not { } going) return false;
        string choice = AppState.Settings.Get(AppSettings.CloseWhileWorking);
        if (choice == AppSettings.CloseToTray) return false;
        if (choice == AppSettings.CloseStop) { AlbumPlayerApp.StopWorkWhenClosed(); return false; }
        e.Cancel = true;
        if (!asking) _ = Ask(window, going);
        return true;
    }

    static bool IsLast(Window window) {
        int open = FolderWindows.Open_.Count(w => w.IsVisible) + ViewerWindows.Open_.Count(w => w.IsVisible) + PlaylistWindow.Editors.Count(w => w.IsVisible);
        bool mine = window is FolderWindow or ViewerWindow or PlaylistWindow;
        return mine && open <= 1;
    }

    static async Task Ask(Window window, string going) {
        asking = true;
        try {
            var (choice, remember) = AnswerForChecks is { } answer ? await answer(window, going) : await CloseWorkWindow.Ask(window, going);
            if (choice == null || !window.IsVisible) return;
            if (remember) AppState.Change(AppSettings.CloseWhileWorking, choice);
            if (choice == AppSettings.CloseStop) AlbumPlayerApp.StopWorkWhenClosed();
            passing = window;
            window.Closed += (_, _) => { if (ReferenceEquals(passing, window)) passing = null; };
            Dispatcher.UIThread.Post(window.Close);
        } finally {
            asking = false;
        }
    }
}

/// <summary>'작업이 아직 진행 중이에요': keep going in the tray, stop and quit, or stay.</summary>
public sealed class CloseWorkWindow : AskingWindow {
    readonly CheckBox remember = new() { Margin = new Avalonia.Thickness(0, 12, 0, 0), IsChecked = true };

    /// <summary>The chosen <see cref="AppSettings.CloseWhileWorking"/> value; null when the window stays.</summary>
    public string? Choice { get; private set; }
    public bool Remember { get; private set; }

    public CloseWorkWindow(string going) : base(new LocalText(AppInfo.NameKo, AppInfo.Name), 460) {
        Line(MakeTexts.StillRunning.Now, 15, top: 0).FontWeight = FontWeight.SemiBold;
        Line(going, 13);
        Line(MakeTexts.TrayNote.Now, 12.5, subtle: true);
        remember.Content = new TextBlock { Text = MakeTexts.RememberChoice.Now, TextWrapping = TextWrapping.Wrap };
        remember.HorizontalAlignment = HorizontalAlignment.Left;
        Page.Children.Add(remember);
        void Choose(string value) { Choice = value; Remember = remember.IsChecked == true; Close(); }
        Action(WorkTexts.Cancel.Now, Close);
        Action(MakeTexts.StopAndQuit.Now, () => Choose(AppSettings.CloseStop));
        Action(MakeTexts.KeepInTray.Now, () => Choose(AppSettings.CloseToTray), main: true);
        Finish();
    }

    public static async Task<(string? Choice, bool Remember)> Ask(Window owner, string going) {
        var window = new CloseWorkWindow(going);
        await window.ShowDialog(owner);
        return (window.Choice, window.Remember);
    }

    // For the checks.
    internal CheckBox RememberForChecks => remember;
}
