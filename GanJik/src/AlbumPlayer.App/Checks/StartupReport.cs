using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AlbumPlayer.App.Checks;

/// <summary>
/// "--check startup --out file": how long this copy took from the start of the process to its first frame on
/// screen, and how much memory it holds once it has been idle for two seconds. Then it closes. Only the program
/// itself can know when its first frame was drawn, so this lives in the app; everything else that is measured
/// is in tests\checks.
/// </summary>
public static class StartupReport {
    public static void Begin(Window window, string? outFile, Action close) {
        var start = Process.GetCurrentProcess().StartTime;
        double shownMs = (DateTime.Now - start).TotalMilliseconds;
        // The frame after Show() is the first one with the window's content in it.
        window.RequestAnimationFrame(_ => window.RequestAnimationFrame(_ => {
            double firstFrameMs = (DateTime.Now - start).TotalMilliseconds;
            DispatcherTimer.RunOnce(() => {
                var process = Process.GetCurrentProcess();
                process.Refresh();
                string line = string.Create(CultureInfo.InvariantCulture,
                    $"shown_ms={shownMs:F0} first_frame_ms={firstFrameMs:F0} working_set_mb={process.WorkingSet64 / 1048576.0:F1} private_mb={process.PrivateMemorySize64 / 1048576.0:F1} settings_loaded={AppState.Loaded} pending_path=[{AlbumPlayerApp.PendingPath}]");
                Task.Run(() => {
                    try { if (outFile != null) File.WriteAllText(outFile, line); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }).ContinueWith(_ => Dispatcher.UIThread.Post(close), TaskScheduler.Default);
            }, TimeSpan.FromSeconds(2));
        }));
    }
}
