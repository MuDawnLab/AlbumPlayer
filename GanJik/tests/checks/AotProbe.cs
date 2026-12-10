using System.Diagnostics;
using System.Runtime.CompilerServices;
using AlbumPlayer.App;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Windows.Shell;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Measure first, step 1, number 1: which way of publishing can do everything the program needs? This same
/// program is published twice (ReadyToRun and compiled ahead of time) and each copy runs these on the real
/// paths: a Windows thumbnail, File Explorer's menu and a submenu, SQLite written and opened again, Skia reading
/// and saving a picture, ONNX on the processor and on the graphics card, and the four places the old code
/// reaches Windows in a way ahead-of-time compiling does not have (the share window, the folders under This PC,
/// the Windows Search index, and our listener handed to a Windows file operation).
///   AlbumPlayer.Checks probe [--onnx &lt;folder with onnxruntime.dll, DirectML.dll, model.onnx&gt;]
/// Only made-up files are used; the one file it deletes is one it made.
/// </summary>
public static class AotProbe {
    public static int Run(string[] args) {
        string? onnx = null;
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--onnx") onnx = args[i + 1];
        return Harness.Run(() => Scenario(onnx ?? OldAppsOnnxFolder()));
    }

    // The old app keeps onnxruntime.dll, DirectML.dll and a model in its upscale folder; they are only read from there.
    static string? OldAppsOnnxFolder() {
        for (string? folder = AppContext.BaseDirectory; folder != null; folder = Path.GetDirectoryName(folder)) {
            if (!File.Exists(Path.Combine(folder, "Directory.Packages.props"))) continue;
            string? parent = Path.GetDirectoryName(folder);
            string candidate = parent == null ? "" : Path.Combine(parent, "LoveMyShelf", "upscale");
            return File.Exists(Path.Combine(candidate, "onnxruntime.dll")) ? candidate : null;
        }
        return null;
    }

    static async Task Scenario(string? onnxFolder) {
        Say("== can this build do everything? ==");
        Say("      built " + (RuntimeFeature.IsDynamicCodeSupported ? "with a JIT (ReadyToRun or plain)" : "ahead of time (no JIT)"));
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight));
        var window = new ProbeWindow();
        Place(window, 960, 600);
        window.Show();
        await Settle(window, 300);
        nint handle = Handle(window);
        Check(handle != 0, "a real window with compiled XAML, fonts and styles");

        string folder = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Probe", Guid.NewGuid().ToString("N"));
        string picture = Path.Combine(folder, "made up.jpg");

        await Step("Skia: make, save and read back a picture", async () => {
            var size = await Task.Run(() => {
                using var made = Pictures.MadeUp(1600, 900, 7);
                Pictures.SaveJpeg(made, picture);
                Pictures.SavePng(made, Path.Combine(folder, "made up.png"));
                using var read = Pictures.Read(picture);
                return read == null ? (0, 0) : (read.Width, read.Height);
            });
            return size == (1600, 900) ? "1600x900 JPEG and PNG" : throw new InvalidOperationException("read back " + size);
        });

        await Step("Windows thumbnail of that picture", async () => {
            var (w, h) = await StaWorker.Run(() => ShellCalls.Thumbnail(picture, 256));
            return w > 0 && h > 0 ? $"{w}x{h}" : throw new InvalidOperationException("no picture");
        });

        await Step("File Explorer menu and a submenu", async () => {
            var (rows, sub) = await StaWorker.Run(() => ShellCalls.ExplorerMenu(picture));
            return rows > 0 && sub > 0 ? $"{rows} rows, a submenu with {sub} rows" : throw new InvalidOperationException($"{rows} rows, submenu {sub}");
        });

        await Step("SQLite: write, close, open again", async () => {
            string file = Path.Combine(folder, "library.sqlite");
            var store = new LibraryStore(file);
            if (await store.Opened != DbOpenState.Ready) throw new InvalidOperationException("not opened");
            await store.SaveSetting("uiScale", "150");
            var item = await store.EnsureItem(new ItemRecord { Place = new StoredPath(StoredPath.NoVolume, @"\\nas\a.mp4") });
            await store.AddCover(new CoverRecord { ItemId = item.Id, Width = 1350, Height = 2400, SceneMs = 12.5 });
            store.Close();
            await store.Closed;
            store = new LibraryStore(file);
            await store.Opened;
            int scale = (await store.LoadSettings()).Get(AppSettings.UiScale);
            int covers = (await store.LoadCovers()).Count;
            string? version = await store.Worker.Read(conn => conn.Text("SELECT sqlite_version()"));
            store.Close();
            await store.Closed;
            return scale == 150 && covers == 1 ? "read back, SQLite " + version : throw new InvalidOperationException($"scale {scale}, covers {covers}");
        });

        if (onnxFolder != null) {
            string library = Path.Combine(onnxFolder, "onnxruntime.dll"), model = Path.Combine(onnxFolder, "model.onnx");
            foreach (bool gpu in new[] { false, true }) {
                await Step(gpu ? "ONNX on the graphics card (DirectML)" : "ONNX on the processor", async () => {
                    var (shape, first, ms) = await Task.Run(() => {
                        var clock = Stopwatch.StartNew();
                        using var session = new OnnxSession(library, model, 4, gpu);
                        var input = new float[3 * 64 * 64];
                        for (int i = 0; i < input.Length; i++) input[i] = (i % 64) / 64f;
                        var (outShape, firstValue) = session.Run("pixel_values", "reconstruction", input, [1, 3, 64, 64]);
                        return (outShape, firstValue, clock.ElapsedMilliseconds);
                    });
                    // The picture came out four times as large, and its first value is a real number in a picture's range.
                    return shape.Length == 4 && shape[2] == 256 && shape[3] == 256 && first is { } value && float.IsFinite(value) && value > -1 && value < 2
                        ? $"64x64 in, {shape[3]}x{shape[2]} out, first value {value:F3} ({ms} ms with loading)"
                        : throw new InvalidOperationException(string.Join("x", shape) + ", first value " + first);
                });
            }
        } else Say("skip  ONNX (no --onnx folder given)");

        await Step("share window: get it for our window and listen", () => {
            // On the window's own thread, as Windows requires. Nothing is shown.
            bool ok = ShellCalls.ConnectShareWindow(handle, () => { });
            return Task.FromResult(ok ? "connected" : throw new InvalidOperationException("no manager"));
        });

        await Step("folders under This PC", async () => {
            var names = await StaWorker.Run(() => ShellCalls.Children("shell:MyComputerFolder", 40));
            return names.Count > 0 ? names.Count + " entries" : throw new InvalidOperationException("none");
        });

        await Step("pinned folders (Quick access)", async () => {
            var names = await StaWorker.Run(() => ShellCalls.Children("shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}", 60));
            return names.Count + " entries";
        });

        await Step("Network folder (opened, not searched)", async () => {
            // Listing the network can take many seconds; being able to open the folder is what is being asked,
            // and that must really have happened (a failure, or no answer in ten seconds, fails this step).
            await StaWorker.Run(() => { ShellCalls.OpenFolder("shell:NetworkPlacesFolder"); return true; }).WaitAsync(TimeSpan.FromSeconds(10));
            return "opened";
        });

        await Step("Windows Search index", async () => {
            // Only the number of rows is looked at: file names of the person's are never printed. A failure while
            // asking or reading throws; an index that is switched off shows up as a failure to connect.
            var rows = await StaWorker.Run(() => ShellCalls.SearchIndex("SELECT TOP 5 System.ItemPathDisplay FROM SYSTEMINDEX WHERE System.Size > 0", 5));
            return rows.Count > 0 && rows.All(r => r.Length > 0)
                ? rows.Count + " rows, each with a path"
                : throw new InvalidOperationException(rows.Count + " rows (the index answered with nothing; is it empty?)");
        });

        await Step("our listener handed to a Windows file operation", async () => {
            string victim = Path.Combine(folder, "to delete.txt");
            await Task.Run(() => File.WriteAllText(victim, "made by the GanJik check, deleted by it"));
            // Deleted for good, not sent to the Recycle Bin: the person's Recycle Bin is left as it is.
            var listener = await StaWorker.Run(() => ShellCalls.DeleteForGood(victim));
            bool gone = await Task.Run(() => !File.Exists(victim));
            return gone && listener.Started == 1 && listener.BeforeDelete == 1 && listener.AfterDelete == 1 && listener.Finished == 1
                ? "told start, before, after and finish; the file is gone"
                : throw new InvalidOperationException($"gone {gone}, start {listener.Started}, before {listener.BeforeDelete}, after {listener.AfterDelete}, finish {listener.Finished}, result 0x{listener.LastResult:X}");
        });

        var process = Process.GetCurrentProcess();
        process.Refresh();
        Say($"      memory now: working set {process.WorkingSet64 / 1048576} MB, private {process.PrivateMemorySize64 / 1048576} MB");
        window.Close();
        await Task.Run(() => { try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } });
    }

    static async Task Step(string name, Func<Task<string>> work) {
        var clock = Stopwatch.StartNew();
        try {
            string detail = await work();
            Check(true, $"{name}: {detail} [{clock.ElapsedMilliseconds} ms]");
        } catch (Exception problem) {
            Fail($"{name}: {problem.GetType().Name}: {problem.Message}");
        }
    }
}
