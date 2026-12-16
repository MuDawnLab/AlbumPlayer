using System.Diagnostics;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Files;
using AlbumPlayer.Windows;

namespace AlbumPlayer.CrashRunner;

// AlbumPlayer.CrashRunner <data folder> <what> [arguments] [switches]
//   move <file> <folder> | copy <file> <folder> | movefolder <folder> <folder>
//   rename <file> <new name> | renamefolder <folder> <new name> | recycle <file> | recover
// Switches: --kill-at <point>   end this process on the spot when the work reaches that point
//           --pause-at <point>  pause everything at that point, then close the ordinary way
//           --across            every move goes the long way, as if to another drive
//           --notrust           file numbers count as not lasting (as on exFAT)
//           --replace | --keepboth   the answer to "a file with this name is already there"
// Exit code: 0 done, 3 the point to stop at was never reached, 1 a problem (written to the error stream).
static partial class Program {
    [LibraryImport("kernel32.dll")] private static partial uint SetErrorMode(uint mode);

    static int Main(string[] args) {
        SetErrorMode(3);   // no error windows, whatever happens
        try { return Run(args); }
        catch (Exception problem) {
            Console.Error.WriteLine(problem);
            return 1;
        }
    }

    static int Run(string[] args) {
        var words = new List<string>();
        string killAt = "", pauseAt = "";
        bool across = false, noTrust = false, replace = false, keepBoth = false;
        for (int i = 0; i < args.Length; i++) {
            switch (args[i]) {
                case "--kill-at": killAt = args[++i]; break;
                case "--pause-at": pauseAt = args[++i]; break;
                case "--across": across = true; break;
                case "--notrust": noTrust = true; break;
                case "--replace": replace = true; break;
                case "--keepboth": keepBoth = true; break;
                default: words.Add(args[i]); break;
            }
        }
        string data = words[0], what = words[1];
        ErrorLog.Use(data);
        var library = new LibraryStore(Path.Combine(data, "library.sqlite"));
        if (library.Opened.GetAwaiter().GetResult() != DbOpenState.Ready) throw new IOException("The records could not be opened.");
        string bin = Path.Combine(data, "$Recycle.Bin");
        var host = new StandaloneHost(library, data) {
            // A folder plays the Recycle Bin.
            RecycleWith = path => {
                Directory.CreateDirectory(bin);
                File.Move(path, Path.Combine(bin, Guid.NewGuid().ToString("N")[..8] + "-" + Path.GetFileName(path)));
            },
        };
        var drive = Volumes.Read(VolumeTable.LetterOf(Path.GetFullPath(data))!) ?? throw new IOException("The drive could not be read.");
        host.Use([drive]).GetAwaiter().GetResult();

        TransferEngine? engine = null;
        bool reached = false;
        var options = new FileWorkOptions {
            AlwaysCopyAcross = across,
            TrustIds = noTrust ? _ => false : FileIdentity.IdsTrusted,
            Checkpoint = (point, _) => {
                if (killAt.Length > 0 && point == killAt) {
                    // Gone on the spot: nothing is flushed, closed or tidied.
                    Process.GetCurrentProcess().Kill();
                    Thread.Sleep(Timeout.Infinite);
                }
                if (pauseAt.Length > 0 && point == pauseAt && !reached) { reached = true; engine!.PauseAll(); }
            },
        };
        engine = new TransferEngine(library, host, new EditGuard(), null, options);

        void WaitIdle() {
            var watch = Stopwatch.StartNew();
            while (engine.Busy) {
                if (watch.ElapsedMilliseconds > 120000) throw new TimeoutException("The file work did not end.");
                Thread.Sleep(10);
            }
        }

        switch (what) {
            case "move":
            case "copy":
            case "movefolder": {
                string from = words[2], folder = words[3];
                var item = new TransferItem { From = from, TargetFolder = folder, WholeFolder = what == "movefolder" };
                string there = Path.Combine(folder, Path.GetFileName(from));
                if (replace && FileIdentity.Of(there) is { } seen)
                    item = item with { Decided = ConflictChoice.Replace, SeenSize = seen.Size, SeenModifiedFt = seen.ModifiedFt };
                if (keepBoth) item = item with { Decided = ConflictChoice.KeepBoth };
                var result = engine.Enqueue(new TransferRequest { Items = [item], Copy = what == "copy" }).GetAwaiter().GetResult();
                foreach (string rejected in result.Rejected) Console.Error.WriteLine(rejected);
                WaitIdle();
                break;
            }
            case "rename": engine.RenameFile(words[2], words[3]).GetAwaiter().GetResult(); break;
            case "swap": engine.RenameFiles([(words[2], Path.GetFileName(words[3])), (words[3], Path.GetFileName(words[2]))]).GetAwaiter().GetResult(); break;
            case "renamefolder": engine.RenameFolder(words[2], words[3]).GetAwaiter().GetResult(); break;
            case "recycle": engine.Recycle([words[2]]).GetAwaiter().GetResult(); break;
            case "recover":
                engine.Recover().GetAwaiter().GetResult();
                engine.ResumeAll();
                WaitIdle();
                break;
            default: throw new ArgumentException("Unknown: " + what);
        }
        engine.Shutdown().GetAwaiter().GetResult();
        library.Close();
        library.Closed.GetAwaiter().GetResult();
        ErrorLog.Flush();
        if (killAt.Length > 0) return 3;
        if (pauseAt.Length > 0 && !reached) return 3;
        return 0;
    }
}
