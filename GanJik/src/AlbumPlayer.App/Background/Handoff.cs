using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Background;

/// <summary>A second start: it hands its file or folder to the copy already running and leaves. No window is made.</summary>
public static class Handoff {
    public static int ToRunningCopy(SingleInstance single, string? openPath) {
        WindowTools.LetOthersComeForward();
        // No screen thread exists in this process, so waiting here holds nothing up.
        bool sent = Task.Run(() => single.Send(openPath ?? SingleInstance.ComeForward)).GetAwaiter().GetResult();
        single.Dispose();
        return sent ? 0 : 3;
    }
}

/// <summary>Worker child processes (--faces, --similar) launched alongside the main app.</summary>
public static class ChildJobs {
    public const int NotThereYet = 64;

    // The helper and any decoder it starts use the same records and scratch area as the calling catalog.
    internal static void UsePaths(System.Diagnostics.ProcessStartInfo start, AppPaths paths) {
        System.IO.Directory.CreateDirectory(paths.WorkDir);
        start.ArgumentList.Add("--data");
        start.ArgumentList.Add(paths.Root);
        start.Environment["TEMP"] = paths.WorkDir;
        start.Environment["TMP"] = paths.WorkDir;
    }

    public static int Run(StartArgs args) {
        switch (args.Child) {
            case ChildJob.Similar when args.ChildArgs.Count >= 2: {
                // --similar <list> <output> [threads] [flatStdDev]: reads the listed pictures' fingerprints (below normal priority).
                try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; }
                catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                int threads = args.ChildArgs.Count > 2 && int.TryParse(args.ChildArgs[2], out int t) ? t : 1;
                if (args.ChildArgs.Count > 3 && double.TryParse(args.ChildArgs[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double flatStd) && double.IsFinite(flatStd) && flatStd >= 1 && flatStd <= 20)
                    MathParams.SetForChild(MathParams.Current with { SimilarFlatStd = flatStd });
                var (ffmpeg, ffprobe) = AlbumPlayer.Media.Ffmpeg.Find();
                return AlbumPlayer.Media.SimilarReader.RunChild(args.ChildArgs[0], args.ChildArgs[1], threads, ffmpeg, ffprobe);
            }
            case ChildJob.Faces when args.ChildArgs.Count >= 1: {
                // --faces <folder of the models> [minScore] [overlap] [minFace]: looks for faces in the pictures it is handed, one at a time, behind everything.
                try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.Idle; }
                catch (Exception problem) when (problem is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                if (args.ChildArgs.Count >= 4) {
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var mp = MathParams.Current;
                    if (double.TryParse(args.ChildArgs[1], System.Globalization.NumberStyles.Float, inv, out double ms) && double.IsFinite(ms)) mp = mp with { FaceMinScore = Math.Clamp(ms, 0.3, 0.99) };
                    if (double.TryParse(args.ChildArgs[2], System.Globalization.NumberStyles.Float, inv, out double ov) && double.IsFinite(ov)) mp = mp with { FaceOverlap = Math.Clamp(ov, 0.1, 0.8) };
                    if (int.TryParse(args.ChildArgs[3], System.Globalization.NumberStyles.Integer, inv, out int px)) mp = mp with { FaceMinPx = Math.Clamp(px, 8, 128) };
                    MathParams.SetForChild(mp);
                }
                using var behind = new WorkBehind();
                return AlbumPlayer.Media.Ai.FaceChild.Run(args.ChildArgs[0]);
            }
            // Nothing is written anywhere: a helper that does not exist yet has nothing to say but its exit code.
            default: return NotThereYet;
        }
    }
}
