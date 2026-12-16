using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App;

public partial class AlbumPlayerApp : Application {
    /// <summary>Set by Program before the toolkit starts: what was asked on the command line and what is being read.</summary>
    internal static StartArgs Args = new();
    internal static Task<Startup.Result>? Loading;
    internal static SingleInstance? Single;

    /// <summary>A file or folder handed over from File Explorer or a second start, kept until a window can open it (step 2).</summary>
    public static string? PendingPath { get; private set; }

    FolderWindow? main;

    /// <summary>The program is ending, or finishing with no window: the last window's close is not held up.</summary>
    internal static bool Leaving => Current is AlbumPlayerApp app && (app.closing || app.suppressFinishing || app.finishing != null);

    /// <summary>The person chose to stop what goes on and quit: the last window's close ends the program at once.</summary>
    internal static void StopWorkWhenClosed() {
        if (Current is AlbumPlayerApp app) app.suppressFinishing = true;
    }
    ImportingWindow? importing;
    DispatcherTimer? importWatch;
    bool closing, afterFirst, suppressFinishing;
    IDisposable? lagWatch, hangWatch;
    // The windows were closed while what the person asked for goes on.
    Finishing? finishing;

    public override void Initialize() {
        AvaloniaXamlLoader.Load(this);
        OwnDecorations.Use(this);
    }

    public override void OnFrameworkInitializationCompleted() {
        ContrastColors.Watch(this);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.UIThread.UnhandledException += (_, e) => Program.Crashed(e.Exception);
            // Windows is shutting down or the person is signing out (WM_QUERYENDSESSION; the old app's SessionEnding, UI.cs 278): not
            // a sudden end, so this run's mark goes (behind; Windows may end the program before the windows have closed).
            desktop.ShutdownRequested += (_, _) => Task.Run(Report.MarkClosed);
            PendingPath = Args.OpenPath;

            // The settings are usually read by now (the toolkit took longer to start than the records to open): then
            // the very first frame is drawn with them. If not, the window shows as soon as they come, or after a
            // short while with the first values, whichever is sooner. Nothing here waits.
            // The folder window shows what is remembered, so it is made once the records are in memory. That is
            // nearly always before the toolkit is ready; if not, it is made the moment they arrive. Nothing waits.
            // The program ends when its last window is gone: the last folder window and the last large view.
            void LastWindowClosed() {
                if (FolderWindows.Open_.Count == 0 && AlbumPlayer.App.Viewer.ViewerWindows.Open_.Count == 0 &&
                    AlbumPlayer.App.Viewer.PlaylistWindow.Editors.Count == 0) BeginShutdown(desktop);
            }
            FolderWindows.AllClosed += LastWindowClosed;
            AlbumPlayer.App.Viewer.ViewerWindows.AllClosed += LastWindowClosed;
            AlbumPlayer.App.Viewer.PlaylistWindow.AllClosed += LastWindowClosed;
            if (Loading is { IsCompletedSuccessfully: true }) { AppState.Arrive(Loading.Result); OpenFirst(desktop); }
            else if (Loading == null) OpenFirst(desktop);
            else {
                if (Startup.BringsFromGitHub(Args)) WatchImport();
                Loading.ContinueWith(task => Dispatcher.UIThread.Post(() => {
                    EndImportWatch();
                    if (task.IsCompletedSuccessfully) AppState.Arrive(task.Result);
                    else if (task.Exception != null) ErrorLog.Serious("Start-up reading failed", task.Exception);
                    OpenFirst(desktop);
                }), TaskScheduler.Default);
            }

            Single?.Listen(text => Dispatcher.UIThread.Post(() => OpenFromOutside(text)));
            lagWatch = StartLagWatch();
            // ③ The screen stopped answering for as long as Windows waits before it says "not responding", and came back: said
            // once in a run, with [Report it]. Nothing opens by itself, and nothing is paused.
            if (Report.KeepCrashes)
                hangWatch = new HangWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input), (held, doing) => Dispatcher.UIThread.Post(() => {
                    if (!closing) ProblemBox.Say(new Notice(ReportTexts.Froze.Now, null, NoticeKind.Warning) { Seconds = 6, Report = ProblemCase.Froze(held, doing) });
                }));
        }
        base.OnFrameworkInitializationCompleted();
    }

    // Development builds write every stall of the screen thread over 50 ms to errors.txt, with what was going on.
    static IDisposable? StartLagWatch() {
#if DEBUG
        return new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input), logOverMs: 50);
#else
        return null;
#endif
    }

    // The Store's copy bringing over the GitHub copy's records: the first window waits for them, and while files are
    // being copied a small window says so. Looked at twice a second, so one that is over at once shows nothing.
    void WatchImport() {
        importWatch = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => {
            if (importWatch == null || closing || !AlbumPlayer.Data.StoreImport.Busy) return;
            // Shown once: closed by the person, it does not come back.
            importWatch.Stop();
            var window = new ImportingWindow();
            window.Closed += (_, _) => { if (importing == window) importing = null; };
            importing = window;
            window.Show();
        });
        importWatch.Start();
    }

    void EndImportWatch() {
        importWatch?.Stop();
        importWatch = null;
        importing?.Close();
        importing = null;
    }

    // What bringing over did, said once in the first folder window. It came over: a card with [OK] (six seconds, and longer while the
    // mouse is on it). It could not: the card stays until [OK], because it says what to do. The marker remembers that it was told.
    static void TellImport(FolderWindow window) {
        if (AlbumPlayer.Data.StoreImport.Last is not { } import || AppState.Paths is not { } paths) return;
        string wait = Texts.ImportWaitNote.Now;
        (string Title, string Body, bool Problem)? say = import.Outcome switch {
            AlbumPlayer.Data.ImportOutcome.Imported => (Texts.ImportedTitle.Now, Texts.ImportedBody.Now, false),
            AlbumPlayer.Data.ImportOutcome.KeptOwn => (Texts.ImportKeptTitle.Now, Texts.ImportKeptBody.Now, false),
            AlbumPlayer.Data.ImportOutcome.OtherRunning => (Texts.ImportRunningTitle.Now, Texts.ImportRunningBody.Now + " " + wait, true),
            AlbumPlayer.Data.ImportOutcome.NoRoom => (Texts.ImportRoomTitle.Format(import.Drive),
                Texts.ImportRoomBody.Format(FileTexts.Bytes(import.Needed), FileTexts.Bytes(import.Free)) + " " + wait, true),
            AlbumPlayer.Data.ImportOutcome.Stopped => (Texts.ImportStoppedTitle.Now, Texts.ImportStoppedBody.Format(wait), true),
            _ => null,
        };
        if (say is not { } it) return;
        window.Notices.Show(new Notice(it.Title, it.Body, it.Problem ? NoticeKind.Warning : NoticeKind.Done) {
            Seconds = NoticeRules.WithButtons, Stays = it.Problem, Actions = [new NoticeAction(Texts.Ok.Now, () => { })],
        });
        if (import.Outcome is AlbumPlayer.Data.ImportOutcome.Imported or AlbumPlayer.Data.ImportOutcome.KeptOwn) {
            string root = paths.Root;
            _ = Task.Run(() => AlbumPlayer.Data.StoreImport.Told(root));
        }
    }

    // One-time notice after startup applied (or safely rolled back) a staged full backup restore.
    static void TellRestore(FolderWindow window) {
        if (AppState.Paths is not { } paths) return;
        string root = paths.Root;
        _ = Task.Run(() => AlbumPlayer.Data.BackupEngine.TakeStartupNotice(root)).ContinueWith(task => {
            if (!task.IsCompletedSuccessfully || task.Result is not { } notice) return;
            Dispatcher.UIThread.Post(() => {
                if (!window.IsVisible) return;
                if (notice.Success) {
                    window.Notices.Show(new Notice(
                        BackupTexts.StartupRestoredTitle.Now,
                        BackupTexts.StartupRestoredBody.Format(notice.FolderCount, notice.CoverCount, notice.TagCount),
                        NoticeKind.Done) {
                        Seconds = NoticeRules.WithButtons,
                        Actions = [new NoticeAction(Texts.Ok.Now, () => { })],
                    });
                } else {
                    window.Notices.Show(new Notice(
                        BackupTexts.StartupRolledBackTitle.Now,
                        BackupTexts.StartupRolledBackBody.Now,
                        NoticeKind.Warning) {
                        Seconds = NoticeRules.WithButtons,
                        Stays = true,
                        Actions = [new NoticeAction(Texts.Ok.Now, () => { })],
                    });
                }
            });
        }, TaskScheduler.Default);
    }

    // The first folder window: on the folder that was on screen last (from what is remembered on C:), or on what
    // was handed over on the command line, or, the very first time, on This PC with the folder tree open.
    void OpenFirst(IClassicDesktopStyleApplicationLifetime desktop) {
        if (closing || main != null) return;
        var catalog = AppState.Catalog;
        if (catalog == null) {
            // The records could not be opened at all: said plainly, and the program ends when the box is closed.
            ErrorLog.Flush(500);
            if (!Args.NoFocus) Dialogs.Error(L.P(AppInfo.NameKo, AppInfo.Name), WhyNoRecords(AppState.Library?.Problem ?? Loading?.Exception?.GetBaseException()));
            BeginShutdown(desktop);
            return;
        }
        // A photo or a video handed over: only its own window comes up. (Told by its name; the disk is not asked here.)
        if (PendingPath is { } file && Args.Check == null && FileKinds.IsMedia(PathText.NameOf(file)) && PathText.Parent(file) != null) {
            if (AppState.Paths is { } p) { _ = ViewerSetup.Begin(p); AppUpdater.ReportStarted(p.Root); }
            OpenAlone(catalog, file);
            afterFirst = true;
            DispatcherTimer.RunOnce(() => { _ = catalog.AfterFirstScreen(); AskAboutLastCrash(); NewVersionNotice.Begin(); }, TimeSpan.FromSeconds(2));
            return;
        }
        // (The very first time: the empty album, with [Choose a folder] in its middle.)
        var start = Place.Parse(AppState.Settings.Ui("lastPlace")) ?? (catalog.Model.Shelf.IsEmpty ? Place.Everything : Place.ThisPc);
        var window = new FolderWindow(catalog, start);
        main = window;
        if (Args.Width > 0 && Args.Height > 0) { window.Width = Args.Width; window.Height = Args.Height; }
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FolderWindows.Track(window);
        window.Show();
        if (AppState.Paths is { } startedPaths) AppUpdater.ReportStarted(startedPaths.Root);
        if (Args.Check == null && !Args.NoFocus) {
            // After an update one notice says there is something new (the very first start says nothing).
            bool fresh = AppState.Settings.Ui("newsSeen").Length == 0 && catalog.Model.Shelf.IsEmpty;
            if (!fresh && AppState.Settings.Ui("newsSeen") != AppInfo.Version)
                DispatcherTimer.RunOnce(() => { if (!closing && window.IsVisible) window.Notices.Show(new Notice(GuideTexts.NewsNotice.Format(AppInfo.Version)) { Seconds = 6, Actions = [new NoticeAction(GuideTexts.NewsSee.Now, () => NewsWindow.Open(window))] }); }, TimeSpan.FromSeconds(1));
            AppState.Remember("newsSeen", AppInfo.Version);
        }
        if (PendingPath is { } path) window.OpenFromOutside(path);
        if (Args.Check == null && !Args.NoFocus) { TellImport(window); TellRestore(window); }
        if (AppState.LibraryState == AlbumPlayer.Data.DbOpenState.ReadOnlyNewer)
            window.Notices.Show(new Notice(Texts.RecordsNewerTitle.Now, Texts.RecordsNewerBody.Now, NoticeKind.Warning) { Seconds = 6 });
        // What comes after the first screen: asking the drives, reading the rest of what is remembered. It starts
        // when every tile in view has its picture (or its name), or after two seconds, so one broken picture
        // can't hold it up.
        void After() {
            if (afterFirst) return;
            afterFirst = true;
            _ = catalog.AfterFirstScreen();
            if (AppState.Paths is { } paths) _ = ViewerSetup.Begin(paths);
            AskAboutLastCrash();
            // The copy from GitHub asks behind whether a newer version is out.
            NewVersionNotice.Begin();
            // The first right-click menu of a run costs more than the ones after it: one is opened ahead, where
            // nobody sees it, a moment after the first screen and when nothing else is waiting.
            DispatcherTimer.RunOnce(() => Dispatcher.UIThread.Post(() => {
                if (!closing && window.IsVisible && window.WindowState != WindowState.Minimized) MenuFrame.OpenOneAhead(window.Tiles, window.LinesForAhead());
            }, DispatcherPriority.Background), TimeSpan.FromMilliseconds(600));
        }
        window.Tiles.Settled += After;
        DispatcherTimer.RunOnce(After, TimeSpan.FromSeconds(2));
        if (Args.Check == "startup") Checks.StartupReport.Begin(window, Args.CheckOut, () => window.Close());
    }

    // ① The last run ended suddenly: asked once, after the first screen (the note is read and taken behind). Over a folder window the
    // box opens by itself; over a large view alone, its corner says it with [Report it], because nothing may cover the video.
    void AskAboutLastCrash() {
        if (!Report.KeepCrashes || ErrorLog.Folder is not { } folder) return;
        Task.Run(() => Report.TakeLastEnd(folder)).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            if (closing || !task.IsCompletedSuccessfully || task.Result is not { } problem) return;
            if (FolderWindows.Front is { IsVisible: true } window && window.WindowState != WindowState.Minimized) ProblemBox.Open(window, problem);
            else ProblemBox.Say(new Notice(problem.Title.Now, null, NoticeKind.Warning) { Seconds = 6, Report = problem });
        }), TaskScheduler.Default);
    }

    /// <summary>What is said when the records could not be opened, and what to do about it.</summary>
    internal static string WhyNoRecords(Exception? problem) {
        // A full restore failed and its rollback did not finish: the records were deliberately not opened.
        if (problem is AlbumPlayer.Data.RestoreUndoBlockedException blocked)
            return BackupTexts.UndoBlockedTitle.Now + "\n\n" + BackupTexts.UndoBlockedBody.Format(blocked.SafetyDir);
        if (problem is not AlbumPlayer.Data.RecordsCopyException copy) return Texts.RecordsClosedTitle.Now + "\n\n" + Texts.RecordsClosedBody.Now;
        // (The copy is as big as the records. A little more is named, for what is written besides.)
        const long Ten = 10L * 1024 * 1024;
        string needs = FileTexts.Bytes((copy.Size / Ten + 2) * Ten);
        string why = !copy.NoRoom ? Texts.RecordsCopyOther.Now
            : copy.Free < 0 ? Texts.RecordsCopyRoomUnknown.Format(copy.Drive, needs) : Texts.RecordsCopyRoom.Format(copy.Drive, needs, FileTexts.Bytes(copy.Free));
        return Texts.RecordsCopyTitle.Now + "\n\n" + why + "\n\n" + Texts.RecordsCopyKept.Now;
    }

    internal static void OpenAlone(Catalog catalog, string file) {
        var item = new AlbumPlayer.Media.Mpv.ViewerItem(file, PathText.NameOf(file), FileKinds.Of(PathText.NameOf(file)));
        // One window for what Windows opens: the one that is up takes the next file.
        var viewers = AlbumPlayer.App.Viewer.ViewerWindows.Open_;
        var up = viewers.LastOrDefault(w => w.CanTake && w.IsActive)
            ?? viewers.LastOrDefault(w => w.CanTake && w.IsVisible && w.WindowState != WindowState.Minimized)
            ?? viewers.LastOrDefault(w => w.CanTake);
        if (up != null) { up.TakeOther(item); ComeUp(up); return; }
        var window = AlbumPlayer.App.Viewer.ViewerWindows.Open(catalog, [item], 0, null);
        window?.StandAlone();
        window?.FollowFolder(PathText.Parent(file)!);
        if (window != null) ComeUp(window);
    }

    /// <summary>
    /// What the person opened from outside (an icon, a double-clicked file) is always a window they can see, however this copy
    /// was started (hidden, or small in the taskbar for a job): shown for real, not minimized, in front.
    /// </summary>
    internal static void ComeUp(Window window) {
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        if (window.TryGetPlatformHandle()?.Handle is { } handle) WindowTools.ShowForReal(handle, small: false);
        window.Activate();
    }

    // A second start handed something over: a folder window comes forward and opens it.
    void OpenFromOutside(string text) {
        if (text != SingleInstance.ComeForward) PendingPath = text;
        if (closing) return;
        // Started again while it finishes with no window: it goes on as before, with its window (no second copy).
        if (finishing is { } going) { finishing = null; going.Cancel(); }
        // Still starting: what came last is what opens.
        if (main == null && AppState.Catalog == null) { if (text != SingleInstance.ComeForward) PendingPath = text; return; }
        if (text != SingleInstance.ComeForward && AppState.Catalog is { } catalog && FileKinds.IsMedia(PathText.NameOf(text)) && PathText.Parent(text) != null) {
            OpenAlone(catalog, text);
            return;
        }
        // Started again while only a large view is up: the folder window comes.
        var window = FolderWindows.Front ?? (AppState.Catalog == null ? null : FolderWindows.Open(Place.Parse(AppState.Settings.Ui("lastPlace")) ?? Place.ThisPc));
        if (window == null) return;
        ComeUp(window);
        if (text != SingleInstance.ComeForward) window.OpenFromOutside(text);
    }

    /// <summary>Closes every open window and exits cleanly so the update helper or restart handoff can take over.</summary>
    internal static void RequestUpdateShutdown() {
        if (Current is not AlbumPlayerApp app || app.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        app.suppressFinishing = true;
        if (app.finishing is { } going) { app.finishing = null; going.Cancel(); }
        foreach (var w in desktop.Windows.ToArray()) {
            try { w.Close(); } catch (Exception) { }
        }
        app.EndNow(desktop);
    }

    // The last window was closed. What the person asked for that is still being done (GIFs, parts being cut, files being
    // moved or copied) goes on with no window, and a Windows notification says so and says when it is over; then the
    // program ends. Nothing is asked: what was stopped or kept does not keep it here. (The checks and hidden runs end at
    // once, as before.)
    void BeginShutdown(IClassicDesktopStyleApplicationLifetime desktop) {
        if (closing || finishing != null) return;
        if (desktop.Windows.FirstOrDefault(w => w.IsVisible && w.ShowInTaskbar && w is not FolderWindow && w is not AlbumPlayer.App.Viewer.ViewerWindow) is { } remaining) {
            remaining.Closed += (_, _) => Dispatcher.UIThread.Post(() => {
                if (FolderWindows.Open_.Count == 0 && AlbumPlayer.App.Viewer.ViewerWindows.Open_.Count == 0)
                    BeginShutdown(desktop);
            }, DispatcherPriority.Background);
            return;
        }
        if (AlbumPlayer.App.Shell.AppWindow.PendingInput is { } pending) {
            _ = pending.ContinueWith(_ => Dispatcher.UIThread.Post(() => {
                if (FolderWindows.Open_.Count == 0 && AlbumPlayer.App.Viewer.ViewerWindows.Open_.Count == 0)
                    BeginShutdown(desktop);
            }), TaskScheduler.Default);
            return;
        }
        if (!suppressFinishing && Args.Check == null && !Args.NoFocus && AppState.Catalog is { } catalog && Finishing.Begin(catalog, () => { finishing = null; EndNow(desktop); }, () => OpenFromOutside(SingleInstance.ComeForward)) is { } going) {
            finishing = going;
            return;
        }
        EndNow(desktop);
    }

    // Closing: the windows are gone at once, the screen thread keeps handling messages, and the program ends when
    // the records have been closed behind (never waited for here).
    void EndNow(IClassicDesktopStyleApplicationLifetime desktop) {
        if (closing) return;
        closing = true;
        lagWatch?.Dispose();
        hangWatch?.Dispose();
        // The programs lowered for a video go back now.
        AlbumPlayer.Windows.GiveWay.End();
        // What is still on the line of makings stops, and stays in its list: it is made at the next start.
        AppState.Catalog?.Leave();
        // A choice made in a compare window that is still on its way to the Recycle Bin finishes first (8 s at most):
        // the records must not close between handing a copy's covers over and sending the copy.
        var pending = Task.WhenAll(AlbumPlayer.App.Windows.SimilarCompareWindow.PendingWork, AppState.Catalog?.MovingWork ?? Task.CompletedTask, AppState.Catalog?.FullWork ?? Task.CompletedTask,
            AppState.Catalog?.LeaveWork ?? Task.CompletedTask);
        var done = Task.WhenAny(pending, Task.Delay(8000)).ContinueWith(async _ => {
            if (AppState.Catalog is { } catalog) await Task.WhenAll(catalog.AiHistory.Saved, catalog.AiDrafts.Saved).ConfigureAwait(false);
            await Startup.Close(Loading, AppState.Library, AppState.Cache, AppState.Catalog).ConfigureAwait(false);
        }, TaskScheduler.Default).Unwrap();
        // Closed as it should: the next start does not ask (the mark goes before the "only one copy" lock is let go).
        done.ContinueWith(_ => Report.MarkClosed(), TaskScheduler.Default).ContinueWith(_ => Dispatcher.UIThread.Post(() => {
            Single?.Dispose();
            desktop.TryShutdown(0);
        }), TaskScheduler.Default);
    }
}
