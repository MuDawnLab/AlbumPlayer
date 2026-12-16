using Avalonia;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App;

internal static class Program {
    [STAThread]
    public static int Main(string[] argv) {
        // From here on, whatever ends the program without warning leaves its reason in errors.txt (the helpers too).
        ErrorLog.WatchCrashes();
        // Ending on a problem: the file queue stops where it is and is kept, as it is when the program is closed (the old
        // app's ErrorLog.BeforeCrash = TransferQueue.StopForCrash). Before the window that says so, and five seconds at most.
        ErrorLog.BeforeCrash = () => AppState.Catalog?.Files?.StopForCrash();
        // Restart handoff after staging a full backup restore: wait until the previous instance closes all SQLite files
        // and releases its SingleInstance mutex, then continue cleanly into normal startup with the remaining arguments.
        if (argv.Length >= 1 && argv[0] == AlbumPlayer.Data.BackupEngine.RestartWaitSwitch) {
            argv = argv[1..];
            var waitArgs = StartArgs.Parse(argv);
            string waitRoot = Packaging.DataRoot(waitArgs.DataRoot);
            WaitForPreviousInstanceExit(waitRoot);
        }

        var args = StartArgs.Parse(argv);
#if STORE_PREVIEW
        // Keep preview runs outside normal migration, shell registration and update flows.
        if (string.IsNullOrWhiteSpace(args.DataRoot)) {
            var root = Packaging.IsPackaged ? Packaging.DataRoot(null)
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            args = args with { DataRoot = System.IO.Path.Combine(root, "AlbumPlayer.StorePreview") };
        }
#endif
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

        // Started on a desktop nobody sees (some tools start programs that way): this copy starts again on the person's desktop
        // and leaves, so its windows, and those of every later start handed to it, can be seen. Not for the checks.
        bool offScreen = args.Check == null && !args.NoFocus && SeenDesktop.IsOffScreen();
        bool startSmall = false;
        if (offScreen && SeenDesktop.StartAgainOnSeen(startSmall)) return 0;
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
        // When it can not be done, the program ends here: going on would start empty records in the new folder and leave the
        // person's own behind in the old one.
        if (!Packaging.IsPackaged && args.DataRoot == null) {
            var moved = Packaging.MigrateLegacyDataFolder(out string? problem);
            if (moved is Packaging.LegacyMove.OldRunning or Packaging.LegacyMove.Failed) {
                TellLegacyMove(moved, paths.Root, problem);
                single.Dispose();
                ErrorLog.Flush(1000);
                return 4;
            }
        }
        // Only the program itself, as the person runs it, notes a sudden end for its next start to ask about.
        Report.KeepCrashes = !args.NoFocus && args.Check == null;
        // A run that ends any other way than closing (Task Manager, the player taking it down) is asked about too, next time (behind).
        Report.MarkRunning();
        // The copy from GitHub goes into the [Open with] list of photos and videos and puts [Open with Album Player] in File
        // Explorer's right-click menu from its first start, and points them here when the folder they opened has moved. A
        // few seconds in, on a worker, so the writing never holds up the first window. Not for a second records folder or
        // the checks.
        if (!Packaging.IsPackaged && args.DataRoot == null && args.Check == null && !args.NoFocus) {
            string exe = Environment.ProcessPath ?? "";
            _ = Task.Run(async () => {
                await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                VideoApp.Settle(exe);
                ExplorerMenu.Settle(exe);
            });
        }

        // Reading starts now, on a worker, while the screen toolkit gets ready.
        AlbumPlayerApp.Args = args;
        AlbumPlayerApp.Single = single;
        AlbumPlayerApp.Loading = Startup.Begin(paths, Startup.WhereOldAppIs(args, paths), Startup.BringsFromGitHub(args));

        if (args.NoFocus) {
            // The checks: windows are see-through and click-through, never take the keyboard, and no error box opens.
            NoFocusHook.QuietErrors();
            // If the windows can't be hidden, none is opened: a check never flashes on the person's screen.
            if (!NoFocusHook.Install()) { single.Dispose(); return 90; }
        }
        // Only the program itself, as the person runs it, may ask Windows to take a drive out.
        AlbumPlayer.Windows.DriveDevices.RealEjectAllowed = !args.NoFocus;
        IoGuard.MarkUiThread();
        try {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(argv);
        } catch (Exception problem) {
            Crashed(problem);
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<AlbumPlayerApp>()
            .UseWin32()
            .UseSkia()
            .UseHarfBuzz()
            // Pop-ups are real windows of their own, so they show above the native video area. (Drawn inside the
            // window instead, they would be hidden behind the video.)
            .With(new Win32PlatformOptions { OverlayPopups = false });

    /// <summary>The box for a move of the records that could not be done. In the language Windows is in: the one chosen in the app
    /// is in the records.</summary>
    static void TellLegacyMove(Packaging.LegacyMove moved, string newRoot, string? problem) {
        L.Use(L.WindowsLanguage());
        if (moved == Packaging.LegacyMove.OldRunning) {
            Dialogs.Tell(L.P("이전 판이 켜져 있어요", "An earlier version is running"), L.P(
                "앨범 플레이어의 이전 판이 아직 켜져 있어서 기록(썸네일·태그·설정)을 새 폴더로 옮기지 못했어요. 기록은 그대로 있어요.\n\n" +
                "이전 판을 끈 다음 앨범 플레이어를 다시 켜 주세요.",
                "An earlier version of Album Player is still running, so your records (thumbnails, tags, settings) could not be moved to the new folder. Your records are untouched.\n\n" +
                "Close the earlier version, then start Album Player again."));
            return;
        }
        Dialogs.Error(L.P("기록을 옮기지 못했어요", "Could not move your records"), L.P(
            "기록(썸네일·태그·설정)을 새 폴더로 옮기다가 막혔어요. 기록은 옛 폴더에 그대로 있고, 새 기록은 만들지 않았어요.\n\n" +
            "옛 폴더 안의 파일을 다른 프로그램이 쓰고 있을 수 있어요. 컴퓨터를 다시 켠 다음 앨범 플레이어를 켜면 이어서 옮겨요.",
            "Moving your records (thumbnails, tags, settings) to the new folder did not finish. They are still in the old folder, and no new records were made.\n\n" +
            "Another program may be using a file in the old folder. Restart the computer, then start Album Player again to finish the move.") +
            "\n\n" + L.P("옛 폴더", "Old folder") + ": " + AppPaths.LegacyRoot() +
            "\n" + L.P("새 폴더", "New folder") + ": " + newRoot +
            (string.IsNullOrWhiteSpace(problem) ? "" : "\n" + L.P("까닭", "Reason") + ": " + problem));
    }

    // Runs before the first window, so nothing on screen waits.
    static void WaitForPreviousInstanceExit(string dataRoot) {
        IoGuard.AssertOffUi();
        try {
            using var mutex = new Mutex(false, SingleInstance.MutexNameFor(dataRoot));
            bool taken = false;
            try { taken = mutex.WaitOne(TimeSpan.FromSeconds(30)); }
            catch (AbandonedMutexException) { taken = true; }
            if (taken) {
                try { mutex.ReleaseMutex(); } catch (ApplicationException) { }
            }
            Thread.Sleep(250);
        } catch (Exception quiet) {
            ErrorLog.Quiet(quiet);
            Thread.Sleep(500);
        }
    }

    /// <summary>Launches a fresh copy of this executable that waits for the current instance to exit, then starts normally.</summary>
    internal static bool LaunchRestartProcess() {
        IoGuard.AssertOffUi();
        try {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return false;
            var psi = new System.Diagnostics.ProcessStartInfo(exe) {
                UseShellExecute = false,
                WorkingDirectory = System.IO.Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
            };
            psi.ArgumentList.Add(AlbumPlayer.Data.BackupEngine.RestartWaitSwitch);
            if (!string.IsNullOrWhiteSpace(AlbumPlayerApp.Args.DataRoot)) {
                psi.ArgumentList.Add("--data");
                psi.ArgumentList.Add(AlbumPlayerApp.Args.DataRoot);
            }
            System.Diagnostics.Process.Start(psi);
            return true;
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            return false;
        }
    }

    /// <summary>A problem nothing was ready for. Written down in full; told to the person unless a check is running.</summary>
    internal static void Crashed(Exception problem) {
        ErrorLog.Serious("Crash", problem);
        Report.NoteCrash("Crash", problem);
        ErrorLog.RunBeforeCrash();
        // If an update helper is waiting for the first window, exit immediately without a blocking dialog so it can roll back.
        string dataRoot = Packaging.DataRoot(AlbumPlayerApp.Args.DataRoot);
        if (!AlbumPlayerApp.Args.NoFocus && !AppUpdater.HelperWaiting(dataRoot)) {
            Dialogs.Error(L.P(AppInfo.NameKo, AppInfo.Name), Texts.CrashMessage.Format(problem.Message, ErrorLog.FilePath));
        }
        Environment.Exit(1);
    }
}
