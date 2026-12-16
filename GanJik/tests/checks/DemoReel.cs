using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Demo videos of the app's features, recorded from the screen while the app's own windows are used with a visible pointer
/// and the keys. Not a check. The windows show (GANJIK_CHECK_SHOW=1), English and light, with records in a folder of the
/// run's own. The media, the plan of which media each video uses and the videos are under the folder named by
/// DEMOREEL_ROOT: Library\ (the media, in topic folders), plan.json, and Candidates\&lt;feature&gt;\v&lt;n&gt;_&lt;name&gt;.mp4.
/// DEMOREEL_ONLY limits the run to features ("02,03"), DEMOREEL_VARIANTS to versions ("1,2").
/// </summary>
public static partial class DemoReel {
    // The window: 1138 x 640 at 225% is 2560 x 1440 dots, recorded and scaled to 1920 x 1080.
    const double Wide = 1138, High = 640;
    static Task<bool> Until(Func<bool> done, int ms = 20000) => MadeUp.Until(done, ms);

    public sealed record Variant(int V, string Name, string[] Files, double[] At, string Note = "");
    sealed record Plan(Dictionary<string, Variant[]> Features);

    static string Root = "", Library = "", Candidates = "", WorkData = "";
    static Catalog catalog = null!;
    static readonly List<string> report = [];

    static string Full(string relative) => Path.Combine(Library, relative.Replace('/', '\\'));

    public static async Task Run() {
        Root = Environment.GetEnvironmentVariable("DEMOREEL_ROOT") ?? "";
        if (Root.Length == 0 || !Directory.Exists(Root)) { Fail("DEMOREEL_ROOT is not a folder"); return; }
        Root = Path.GetFullPath(Root).TrimEnd('\\');
        Library = Path.GetFullPath(Environment.GetEnvironmentVariable("DEMOREEL_LIBRARY") is { Length: > 0 } lib ? lib : Path.Combine(Root, "Library"));
        Candidates = Path.Combine(Root, "Candidates");
        string planFile = Path.Combine(Root, "plan.json");
        var plan = JsonSerializer.Deserialize(File.ReadAllText(planFile), DemoReelJson.Default.DictionaryStringVariantArray)!;
        var only = (Environment.GetEnvironmentVariable("DEMOREEL_ONLY") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
        var versions = (Environment.GetEnvironmentVariable("DEMOREEL_VARIANTS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(int.Parse).ToHashSet();
        WorkData = Environment.GetEnvironmentVariable("DEMOREEL_DATA") is { Length: > 0 } data ? Path.GetFullPath(data)
            : Path.Combine(Root, "Work", "data-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(WorkData);

        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.ViewerTheme, AppSettings.ThemeLight)
            .With(AppSettings.Language, AppSettings.LanguageEnglish)
            .With(AppSettings.LagAutoHint, false).With(AppSettings.FirstTips, false).With(AppSettings.PlayCopy, AppSettings.FourKNone);
        AppState.UseForChecks(basic);
        // The library's drive is the only one there is, under a plain name; a network letter is taken as the local drive
        // it stands for (as for the Store's pictures), so the album treats the media as on an ordinary drive.
        string letter = Path.GetPathRoot(Library)![..1].ToUpperInvariant();
        LetterAsLocal(letter, true);
        var plugged = new List<MountedVolume> { new() { Letter = letter, Serial = 7, TotalBytes = 931L << 30, FreeBytes = 402L << 30, FileSystem = "NTFS", Label = "Demo", Kind = DriveKind.Fixed } };
        var opened = await MadeUp.Open(WorkData, before: c => {
            MadeUp.NoDrives(c);
            c.DriveLetters = () => plugged.Select(d => d.Letter).ToList();
            c.DriveSignature = () => letter + "=7;";
            c.ReadDrives = answered => { foreach (var d in plugged) answered(d); return Task.CompletedTask; };
            c.ReadDrive = l => plugged.FirstOrDefault(d => d.Letter == l);
            var real = c.ReadFolder;
            c.ReadFolder = (path, ids, stop) => path.StartsWith(Library, StringComparison.OrdinalIgnoreCase) || path.StartsWith(Root, StringComparison.OrdinalIgnoreCase) ? real(path, ids, stop) : MadeUp.BigListing(path, 0);
            c.ShellPlacesForChecks = _ => [];
        });
        catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        AppState.Remember("marqueeUses", "3");
        AppState.Remember("albumShown", "1");
        ErrorLog.Use(WorkData);
        string ffmpeg = TestMedia.Ffmpeg()!;
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(ffmpeg, TestMedia.Ffprobe()!); });
        // (Made files go into the library unless the run names another folder for them.)
        ViewerSetup.NewFilesFolderForChecks = Environment.GetEnvironmentVariable("DEMOREEL_MADE") is { Length: > 0 } madeHere ? madeHere : Path.Combine(Library, "Made");
        Directory.CreateDirectory(ViewerSetup.NewFilesFolderForChecks);
        AppState.Change(AppSettings.MakeWhen, AppSettings.MakeAfterPlay);
        ViewerWindow.StartMutedForChecks = true;
        ViewerWindow.TreatAsActive = true;
        try {
            await catalog.AddFolder(Library);
            await Until(() => catalog.Jobs.Summary().Open == 0, 600000);
            catalog.Jobs.ClearFinished();
            // A plain light sheet over the whole screen, under the app's windows: between two windows the recording shows it, not other programs.
            backdrop = new Window {
                WindowDecorations = WindowDecorations.None, ShowInTaskbar = false, CanResize = false,
                Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xF3, 0xF3, 0xF3)),
                Width = Wide + 40, Height = High + 120, Position = new PixelPoint(0, 0),
            };
            backdrop.Show();
            StartNeutral(Library);
            await FirstThumbnails(plan);
            await Settle(backdrop, 300);
            foreach (var (feature, variants) in plan.OrderBy(p => p.Key, StringComparer.Ordinal)) {
                string number = feature[..2];
                if (only.Count > 0 && !only.Contains(number)) continue;
                if (!Scenes.TryGetValue(number, out var scene)) { Say("      no scene for " + feature); continue; }
                foreach (var v in variants) {
                    if (versions.Count > 0 && !versions.Contains(v.V)) continue;
                    string file = Path.Combine(Candidates, feature, $"v{v.V}_{v.Name}.mp4");
                    if (File.Exists(file) && Environment.GetEnvironmentVariable("DEMOREEL_AGAIN") != "1") { Say("      there already: " + file); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    Say($"== {feature} v{v.V} {v.Name}");
                    var clock = Stopwatch.StartNew();
                    try { await scene(v, file); } catch (Exception problem) { Fail(feature + " v" + v.V + ": " + problem); }
                    finally { await CloseAll(); }
                    Say($"      {(File.Exists(file) ? "made" : "NOT made")} in {clock.Elapsed.TotalSeconds:0} s");
                    report.Add($"{feature}\tv{v.V}\t{v.Name}\t{(File.Exists(file) ? "made" : "missing")}");
                }
            }
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            StopNeutral();
            await CloseAll();
            backdrop?.Close();
            ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            if (Environment.GetEnvironmentVariable("DEMOREEL_KEEP") != "1") MadeUp.Remove(WorkData);
            File.AppendAllLines(Path.Combine(Root, "run-report.txt"), report);
        }
    }

    static void LetterAsLocal(string letter, bool local) {
        if (AlbumPlayer.Windows.Volumes.StandsFor(letter) == null && local) return;
        var field = typeof(AlbumPlayer.Windows.Volumes).GetField("doors", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        if (field?.GetValue(null) is not Dictionary<string, (long Tick, string? Target)> doors) { Say("      (the letter's answer can't be set aside)"); return; }
        lock (doors) {
            if (local) doors[letter.ToUpperInvariant()] = (Environment.TickCount64 + 24L * 3600 * 1000, null);
            else doors.Remove(letter.ToUpperInvariant());
        }
    }

    static Window? backdrop;

    static async Task CloseAll() {
        OptionsWindow.OpenForChecks?.Close();
        QueueWindow.CloseIfOpen();
        foreach (var left in ViewerWindows.Open_.ToList()) {
            try { left.PaneForChecks.Off(); left.Engine?.EndCover(false); } catch { }
            await Task.Delay(150);
            left.Close();
        }
        foreach (var left in FolderWindows.Open_.ToList()) left.Close();
        if (backdrop != null) { backdrop.Activate(); SetForegroundWindow(Handle(backdrop)); }
        await Task.Delay(300);
    }

    // ----- placing, the pointer, keys -----

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetCursorPos(int x, int y);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out POINT p);
    [LibraryImport("user32.dll")] private static partial uint SendInput(uint count, [In] INPUT[] inputs, int size);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint window);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public nint extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public nint extra; }
    [StructLayout(LayoutKind.Explicit)] struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public INPUTUNION u; }
    const uint LEFTDOWN = 2, LEFTUP = 4, RIGHTDOWN = 8, RIGHTUP = 16, WHEEL = 0x800;

    static void Mouse(uint flags, uint data = 0) {
        var input = new INPUT { type = 0, u = new INPUTUNION { mi = new MOUSEINPUT { dwFlags = flags, mouseData = data } } };
        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    static void KeyInput(ushort vk, bool up, bool extended = false) {
        var input = new INPUT { type = 1, u = new INPUTUNION { ki = new KEYBDINPUT { vk = vk, flags = (up ? 2u : 0u) | (extended ? 1u : 0u) } } };
        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    /// <summary>The window placed where it is recorded, on top, and given the keys.</summary>
    static async Task Front(Window window) {
        Harness.Place(window, Wide, High);
        if (!window.IsVisible) window.Show();
        window.Topmost = true;
        await Settle(window, 200);
        // A window may take back a size it kept from before, just after it shows: placed again then.
        for (int i = 0; i < 3 && (Math.Abs(window.ClientSize.Width - Wide) > 2 || Math.Abs(window.ClientSize.Height - High) > 2); i++) {
            if (window.WindowState != WindowState.Normal) window.WindowState = WindowState.Normal;
            Harness.Place(window, Wide, High);
            await Settle(window, 250);
        }
        // The client area at the screen's top left corner (the title bar goes above the screen).
        var client = WindowTools.ClientRect(Handle(window));
        window.Position = new PixelPoint(window.Position.X - client.Left, window.Position.Y - client.Top);
        await Settle(window, 200);
        window.Activate();
        SetForegroundWindow(Handle(window));
        await Settle(window, 200);
        // In front now; not kept on top, so the windows it opens (panels, dialogs) come over it.
        window.Topmost = false;
    }

    /// <summary>Where a point of a control is on the screen, in dots.</summary>
    static PixelPoint Spot(Visual control, Point? at = null) {
        var top = TopLevel.GetTopLevel(control)!;
        var p = at ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        return top.PointToScreen(control.TranslatePoint(p, top) ?? default);
    }

    /// <summary>The pointer goes there the way a hand moves it: quick at first, slow at the end.</summary>
    static async Task Glide(PixelPoint to, int ms = 450) {
        GetCursorPos(out var from);
        int steps = Math.Max(1, ms / 15);
        for (int i = 1; i <= steps; i++) {
            double t = (double)i / steps, e = 1 - Math.Pow(1 - t, 3);
            SetCursorPos((int)Math.Round(from.X + (to.X - from.X) * e), (int)Math.Round(from.Y + (to.Y - from.Y) * e));
            await Task.Delay(15);
        }
    }

    static Task Glide(Visual control, Point? at = null, int ms = 450) => Glide(Spot(control, at), ms);

    /// <summary>The point is inside the window the control is in (never the taskbar or another program).</summary>
    static bool OnItsWindow(Visual control, Point? at = null) {
        if (TopLevel.GetTopLevel(control) is not { } top) return false;
        var p = Spot(control, at);
        var r = WindowTools.ClientRect(Handle(top));
        return p.X > r.Left + 1 && p.X < r.Right - 1 && p.Y > r.Top + 1 && p.Y < r.Bottom - 1;
    }

    static async Task Click(Visual control, Point? at = null, int ms = 450) {
        if (!OnItsWindow(control, at) && control is Control c) { c.BringIntoView(); await Task.Delay(400); }
        if (!OnItsWindow(control, at)) { Say("      not on its window, not clicked: " + control.GetType().Name); return; }
        await Glide(control, at, ms);
        await Task.Delay(120);
        Mouse(LEFTDOWN); await Task.Delay(60); Mouse(LEFTUP);
        await Task.Delay(250);
    }

    static async Task DoubleClick(Visual control, Point? at = null) {
        await Glide(control, at);
        await Task.Delay(120);
        Mouse(LEFTDOWN); Mouse(LEFTUP); await Task.Delay(70); Mouse(LEFTDOWN); Mouse(LEFTUP);
        await Task.Delay(300);
    }

    static async Task RightClick(Visual control, Point? at = null) {
        await Glide(control, at);
        await Task.Delay(120);
        Mouse(RIGHTDOWN); await Task.Delay(60); Mouse(RIGHTUP);
        await Task.Delay(350);
    }

    static async Task Drag(Visual control, Point from, Point to, int ms = 700) {
        await Glide(control, from);
        await Task.Delay(100);
        Mouse(LEFTDOWN);
        await Glide(Spot(control, to), ms);
        await Task.Delay(100);
        Mouse(LEFTUP);
        await Task.Delay(250);
    }

    /// <summary>A key pressed on the window the way the keyboard does (the window is given the keys first).</summary>
    static async Task Key(TopLevel window, int vk, int holdMs = 60) {
        var hand = new Hand(window);
        hand.KeyDown(vk);
        await Task.Delay(holdMs);
        hand.KeyUp(vk);
        await Task.Delay(120);
    }

    static async Task Keys(TopLevel window, int vk, int times, int gapMs = 90) {
        for (int i = 0; i < times; i++) { await Key(window, vk, 40); await Task.Delay(gapMs); }
    }

    static async Task Type(TopLevel window, string letters) {
        var hand = new Hand(window);
        foreach (char c in letters) { await hand.Type(c.ToString()); await Task.Delay(55); }
    }

    // Virtual keys.
    const int VK_SPACE = 0x20, VK_E = 0x45, VK_W = 0x57, VK_Q = 0x51, VK_SLASH = 0xBF, VK_PERIOD = 0xBE, VK_G = 0x47, VK_F1 = 0x70,
        VK_RETURN = 0x0D, VK_ESCAPE = 0x1B, VK_5 = 0x35, VK_4 = 0x34, VK_RIGHT = 0x27, VK_LEFT = 0x25, VK_DELETE = 0x2E, VK_OEM7 = 0xDE,
        VK_CONTROL = 0x11, VK_F = 0x46, VK_SEMICOLON = 0xBA;

    // ----- recording -----

    /// <summary>The screen recorded where a window is, from now until it is disposed: H.264, 30 a second, 1920 wide.</summary>
    sealed class Recording : IAsyncDisposable {
        readonly Process process;
        readonly string file, temp;
        public Recording(Window window, string file) {
            this.file = file;
            temp = file + ".part.mp4";
            var r = WindowTools.ClientRect(Handle(window));
            int w = r.Width / 2 * 2, h = r.Height / 2 * 2;
            int outW = 1920, outH = (int)Math.Round(h * 1920.0 / w / 2) * 2;
            string filter = $"gfxcapture=monitor_idx=0:max_framerate=30:capture_cursor=1,hwdownload,format=bgra";
            string vf = $"fps=30,crop={w}:{h}:{r.Left}:{r.Top},scale={outW}:{outH}:flags=lanczos,format=nv12";
            var psi = new ProcessStartInfo(TestMedia.Ffmpeg()!) {
                UseShellExecute = false, RedirectStandardInput = true, StandardInputEncoding = new System.Text.UTF8Encoding(false), RedirectStandardError = true, CreateNoWindow = true,
            };
            foreach (string a in new[] { "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", filter, "-vf", vf,
                "-c:v", "h264_qsv", "-global_quality", "18", "-bf", "0", "-g", "30", "-movflags", "+frag_keyframe+empty_moov+default_base_moof", "-frag_duration", "500000", temp }) psi.ArgumentList.Add(a);
            Say($"      recording {r} as {outW}x{outH}");
            process = Process.Start(psi)!;
            process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Say("      ffmpeg: " + e.Data); };
            process.BeginErrorReadLine();
        }
        public static async Task<Recording> Start(Window window, string file) {
            var r = new Recording(window, file);
            await Task.Delay(1200);   // (the capture takes a moment to start)
            return r;
        }
        public async ValueTask DisposeAsync() {
            // The capture gives a picture only when the screen changes: the pointer is moved a dot to and fro meanwhile,
            // so the last moments are there and the recorder reads that it is to stop.
            GetCursorPos(out var was);
            using var stopWiggle = new CancellationTokenSource();
            var wiggle = Task.Run(async () => {
                for (int i = 0; !stopWiggle.IsCancellationRequested; i++) { SetCursorPos(was.X + (i % 2), was.Y); await Task.Delay(33); }
                SetCursorPos(was.X, was.Y);
            });
            await Task.Delay(400);
            try { await process.StandardInput.WriteAsync("q"); await process.StandardInput.FlushAsync(); process.StandardInput.Close(); } catch { }
            await Task.Run(() => { if (!process.WaitForExit(15000)) process.Kill(); });
            stopWiggle.Cancel();
            await wiggle;
            Say($"      recorder ended {process.ExitCode}, {(File.Exists(temp) ? new FileInfo(temp).Length / 1024 : -1)} KB");
            // The first moment (the capture starting) is cut.
            if (File.Exists(temp)) {
                var (exit, _, errors) = await Task.Run(() => AlbumPlayer.Media.Ffmpeg.Run(TestMedia.Ffmpeg()!,
                    "-hide_banner -y -ss 0.6 -i " + AlbumPlayer.Media.Ffmpeg.Quote(temp) + " -c copy -movflags +faststart " + AlbumPlayer.Media.Ffmpeg.Quote(file), 120000, quiet: true));
                if (exit != 0) Say("      trimming failed: " + errors[^Math.Min(errors.Length, 300)..]);
                File.Delete(temp);
            }
        }
    }

    // ----- the scenes -----

    static readonly Dictionary<string, Func<Variant, string, Task>> Scenes = new() {
        ["01"] = AlbumOverview,
        ["02"] = SceneSave,
        ["03"] = SceneReturn,
        ["04"] = SceneHover,
        ["05"] = WideTurn,
        ["06"] = SeekbarThumb,
        ["07"] = ContextMenuScene,
        ["08"] = Curves,
        ["09"] = Curves,
        ["10"] = Curves,
        ["11"] = AdjustPartial,
        ["12"] = EditTrim,
        ["13"] = GifMake,
        ["14"] = GifMade,
        ["15"] = ShareMotionThumb,
        ["16"] = ThumbTrashRestore,
        ["17"] = TogetherFolders,
        ["18"] = SimilarPhotos,
        ["19"] = FacesGrouping,
        ["20"] = TagsSearch,
        ["21"] = PlaylistSlideshow,
        ["22"] = SubtitleOptions,
        ["23"] = QueueProgress,
        ["24"] = SettingsFormulas,
        ["25"] = FastTranslation,
        ["31"] = PilotSceneThumb,
    };

    static ViewerItem ItemOf(string path) => new(path, Path.GetFileName(path), FileKinds.Of(path), new FileInfo(path).Length);

    /// <summary>The folder read, as when it is opened in the album: a file's thumbnails are kept with its folder's list.</summary>
    static async Task Listed(string path) {
        string folder = Path.GetDirectoryName(path)!;
        if (catalog.Listings.Find(folder) != null) return;
        catalog.Open(folder, WorkRank.OnScreen, fresh: true);
        await Until(() => catalog.Listings.Find(folder) != null, 30000);
        await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
    }

    static async Task<ViewerWindow> OpenViewer(string path, double atMs, bool paused) {
        await Listed(path);
        var viewer = ViewerWindows.Open(catalog, [ItemOf(path)], 0, null)!;
        await Front(viewer);
        await Until(() => viewer.Status is { Showing: true }, 30000);
        viewer.Engine!.Seek(atMs);
        await Task.Delay(500);
        if (paused) { viewer.Engine!.SetPaused(true); await Until(() => viewer.Status.Paused); }
        await Settle(viewer, 600);
        return viewer;
    }

    // 02: one video, two scenes: paused, brighter, saved; moved on, adjustments reset, saved again. The thumbnails gather at the right.
    static async Task SceneSave(Variant v, string file) {
        string path = Full(v.Files[0]);
        double first = v.At.ElementAtOrDefault(0), second = v.At.Length > 1 ? v.At[1] : first + 4000;
        int lift = v.At.Length > 2 ? (int)v.At[2] : 6;
        var viewer = await OpenViewer(path, Math.Max(0, first - 1500), paused: false);
        await Glide(viewer, new Point(Wide * 0.55, High * 0.45), 300);
        await using (var rec = await Recording.Start(viewer, file)) {
            await Until(() => viewer.Status.PositionMs >= first, 8000);
            await Key(viewer, VK_SPACE);
            await Task.Delay(700);
            await Keys(viewer, VK_E, lift, 140);
            await Task.Delay(900);
            await Key(viewer, VK_SLASH);
            await Task.Delay(1800);
            viewer.Engine!.Seek(second);
            await Task.Delay(1000);
            await Key(viewer, VK_Q);
            await Task.Delay(900);
            await Key(viewer, VK_SLASH);
            await Task.Delay(2200);
        }
    }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(Dictionary<string, DemoReel.Variant[]>))]
internal partial class DemoReelJson : JsonSerializerContext { }

public static partial class DemoReel {
    // A video with no thumbnail is laid out in one cell until its shape is known, so the album would show it small between
    // grey bands. Before recording, every video gets one automatic thumbnail (as the app makes them), except the videos whose
    // thumbnails the scenes themselves make on camera.
    static async Task FirstThumbnails(Dictionary<string, Variant[]> plan) {
        string[] ownScenes = ["02", "03", "04", "05", "15", "16", "31"];
        var skip = plan.Where(p => ownScenes.Contains(p.Key[..2])).SelectMany(p => p.Value).SelectMany(v => v.Files)
            .Where(f => f.Contains('/') || f.Contains('\\') || File.Exists(Full(f))).Select(Full).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var videos = Directory.EnumerateFiles(Library, "*.mp4", SearchOption.AllDirectories)
            .Where(f => !f.Contains("Album Player edits", StringComparison.OrdinalIgnoreCase) && !skip.Contains(f)).ToList();
        foreach (var v in videos) await Listed(v);
        var run = catalog.QueueAutoCovers(videos, 1, skipExisting: true, straight: true);
        var (madeNow, missed) = await run.Ended;
        await Until(() => catalog.Jobs.Summary().Open == 0, 600000);
        catalog.Jobs.ClearFinished();
        Say($"      first thumbnails: {videos.Count} videos, {madeNow} made, {missed} missed, {skip.Count} left to the scenes");
        await WarmAlbums();
    }

    // A tile's shape is learned when its picture is first made, and an album keeps the shape it first laid a tile out with.
    // So each folder is opened once before recording and gone through to the end, every picture made, and closed again:
    // the albums in the videos open with every tile in its own shape (no picture small between grey bands).
    static async Task WarmAlbums() {
        var most = typeof(AlbumPlayer.App.Grid.TileGrid).GetProperty("MostOffset", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var view = typeof(AlbumPlayer.App.Grid.TileGrid).GetProperty("ViewHeight", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var folders = Directory.EnumerateDirectories(Library, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains("Album Player edits", StringComparison.OrdinalIgnoreCase)).Prepend(Library).ToList();
        int missingLeft = 0;
        foreach (string folder in folders) {
            var album = await OpenAlbum(AlbumPlayer.Core.Place.Folder(folder), 0);
            double at = 0;
            for (int step = 0; step < 60; step++) {
                await Until(() => album.Tiles.MissingInViewForChecks().Missing == 0, 20000);
                double end = most?.GetValue(album.Tiles) is double m ? m : 0, page = view?.GetValue(album.Tiles) is double h ? h : 400;
                if (at >= end - 1) break;
                at = Math.Min(end, at + page * 0.9);
                album.Tiles.ScrollForChecks(at);
                await Task.Delay(250);
            }
            missingLeft += album.Tiles.MissingInViewForChecks().Missing;
            album.Close();
            await Task.Delay(200);
        }
        await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
        catalog.Jobs.ClearFinished();
        Say($"      albums gone through once: {folders.Count} folders, {missingLeft} pictures not made");
    }
}

