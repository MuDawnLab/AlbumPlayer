using Avalonia;
using GanJik.App.Background;
using GanJik.Core;
using GanJik.Windows;

namespace GanJik.App;

internal static class Program {
    [STAThread]
    public static int Main(string[] argv) {
        // From here on, whatever ends the program without warning leaves its reason in errors.txt (the helpers too).
        ErrorLog.WatchCrashes();
        // Ending on a problem: the file queue stops where it is and is kept, as it is when the program is closed (the old
        // app's ErrorLog.BeforeCrash = TransferQueue.StopForCrash). Before the window that says so, and five seconds at most.
        ErrorLog.BeforeCrash = () => AppState.Catalog?.Files?.StopForCrash();
        var args = StartArgs.Parse(argv);
        // The records folder is only named here; nothing touches the disk on this thread.
        var paths = new AppPaths(Packaging.DataRoot(args.DataRoot));
        ErrorLog.Use(paths.Root);

        // A heavy helper (upscaling, faces, similar photos, AI fill) is this same exe started with a switch. It is told
        // apart before the "only one copy" check, because helpers run beside the app.
        if (args.Child != ChildJob.None) return ChildJobs.Run(args);

        // One-click update applier: copied to the staging folder as AlbumPlayer-apply.exe and launched right before exit.
        if (argv.Length >= 4 && argv[0] == AppUpdater.ApplySwitch) return AppUpdater.RunApply(argv[1], argv[2], argv[3]);

        if (argv.Length == 1 && argv[0] == VideoApp.RegisterSwitch) {
            bool done = VideoApp.Register(Environment.ProcessPath!);
            if (done) VideoApp.OpenSettingsNow();
            return done ? 0 : 1;
        }
        if (argv.Length == 1 && argv[0] == VideoApp.UnregisterSwitch) { VideoApp.Unregister(); return 0; }
        if (argv.Length == 1 && argv[0] == ExplorerMenu.RegisterSwitch) return ExplorerMenu.Register(Environment.ProcessPath!) ? 0 : 1;
        if (argv.Length == 1 && argv[0] == ExplorerMenu.UnregisterSwitch) { ExplorerMenu.Unregister(); return 0; }
        // "AlbumPlayer.exe --ai-guide <folder>": the guide for a person's own AI with the first values, Korean and English,
        // into that folder (for the site). No window opens.
        if (argv.Length >= 2 && argv[0] == AiGuide.WriteSwitch) return AiGuide.WriteFirstValues(argv[1]) ? 0 : 1;

        var single = new SingleInstance(paths.Root, holdSetupMutex: !Packaging.IsPackaged && args.DataRoot == null && !AppEdition.IsPersonal);
        if (!single.IsFirst) return Handoff.ToRunningCopy(single, args.OpenPath);
        // The copy from GitHub started from inside the ZIP, or without the files beside it: a box says how to unpack it. After the
        // one-copy check, as in the old app (UI.cs 250): started twice from the ZIP it says so once, and a file goes on to the copy
        // that is running. Not for the Store's copy, nor the checks.
        if (!Packaging.IsPackaged && args.DataRoot == null && args.Check == null && !args.NoFocus && !Unpacked.AllThere()) {
            Unpacked.Tell();
            single.Dispose();
            return 3;
        }
        // First-run migration from %LOCALAPPDATA%\PyeongsaengAlbum to %LOCALAPPDATA%\AlbumPlayer before anything creates the folder.
        if (!Packaging.IsPackaged && args.DataRoot == null) {
            Packaging.MigrateLegacyDataFolder();
        }
        // Only the program itself, as the person runs it, notes a sudden end for its next start to ask about.
        Report.KeepCrashes = !args.NoFocus && args.Check == null;
        // A run that ends any other way than closing (Task Manager, the player taking it down) is asked about too, next time (behind).
        Report.MarkRunning();

        // Reading starts now, on a worker, while the screen toolkit gets ready.
        GanJikApp.Args = args;
        GanJikApp.Single = single;
        GanJikApp.Loading = Startup.Begin(paths, Startup.WhereOldAppIs(args, paths), Startup.BringsFromGitHub(args));

        if (args.NoFocus) {
            // The checks: windows are see-through and click-through, never take the keyboard, and no error box opens.
            NoFocusHook.QuietErrors();
            // If the windows can't be hidden, none is opened: a check never flashes on the person's screen.
            if (!NoFocusHook.Install()) { single.Dispose(); return 90; }
        }
        // Only the program itself, as the person runs it, may ask Windows to take a drive out.
        GanJik.Windows.DriveDevices.RealEjectAllowed = !args.NoFocus;
        IoGuard.MarkUiThread();
        try {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(argv);
        } catch (Exception problem) {
            Crashed(problem);
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<GanJikApp>()
            .UseWin32()
            .UseSkia()
            .UseHarfBuzz()
            // Pop-ups are real windows of their own, so they show above the native video area. (Drawn inside the
            // window instead, they would be hidden behind the video.)
            .With(new Win32PlatformOptions { OverlayPopups = false });

    /// <summary>A problem nothing was ready for. Written down in full; told to the person unless a check is running.</summary>
    internal static void Crashed(Exception problem) {
        ErrorLog.Serious("Crash", problem);
        Report.NoteCrash("Crash", problem);
        ErrorLog.RunBeforeCrash();
        // If an update helper is waiting for the first window, exit immediately without a blocking dialog so it can roll back.
        string dataRoot = Packaging.DataRoot(GanJikApp.Args.DataRoot);
        if (!GanJikApp.Args.NoFocus && !AppUpdater.HelperWaiting(dataRoot)) {
            Dialogs.Error(L.P(AppInfo.NameKo, AppInfo.Name), Texts.CrashMessage.Format(problem.Message, ErrorLog.FilePath));
        }
        Environment.Exit(1);
    }
}
