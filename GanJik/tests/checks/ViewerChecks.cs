using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// The large view with the real player, in a real window nobody sees: what a person does (open, next file, D / F,
/// the part, turning, zoom, adjust, the box, save as JPG, subtitles, the small windows, close), with the screen
/// thread's stalls measured throughout and pictures of what the player draws saved to be looked at.
/// Only made-up videos and pictures are used.
/// </summary>
public static class ViewerChecks {
    static async Task<bool> Until(Func<bool> done, int ms = 8000) => await MadeUp.Until(done, ms);

    internal static Task<RawFrame?> Shot(ViewerWindow window) {
        var done = new TaskCompletionSource<RawFrame?>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Engine!.WindowShot(frame => done.TrySetResult(frame));
        return done.Task;
    }

    internal static async Task<RawFrame?> Save(ViewerWindow window, string name) {
        await Task.Delay(140);
        var frame = await Shot(window);
        if (frame == null) { Fail("no picture for " + name); return null; }
        string file = Path.Combine(OutFolder, name + ".png");
        await Task.Run(() => {
            Directory.CreateDirectory(OutFolder);
            using var bitmap = new SKBitmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            for (int y = 0; y < frame.Height; y++) System.Runtime.InteropServices.Marshal.Copy(frame.Data, y * frame.Stride, bitmap.GetPixels() + y * bitmap.RowBytes, frame.Width * 4);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(file);
            data.SaveTo(stream);
        });
        return frame;
    }

    // How far two pictures of the window are apart in the middle of the video area (the bar, the title and the
    // corner notes are not there): the average difference of a color number, 0..255.
    internal static double Apart(RawFrame? a, RawFrame? b) {
        if (a == null || b == null || a.Width != b.Width || a.Height != b.Height) return 999;
        long sum = 0, count = 0;
        for (int y = a.Height / 4; y < a.Height * 13 / 20; y++)
            for (int x = a.Width / 4; x < a.Width * 3 / 4; x++) {
                int at = y * a.Stride + x * 4;
                sum += Math.Abs(a.Data[at] - b.Data[at]) + Math.Abs(a.Data[at + 1] - b.Data[at + 1]) + Math.Abs(a.Data[at + 2] - b.Data[at + 2]);
                count += 3;
            }
        return count == 0 ? 999 : (double)sum / count;
    }

    static (int R, int G, int B) Pixel(RawFrame frame, int x, int y) {
        int i = Math.Clamp(y, 0, frame.Height - 1) * frame.Stride + Math.Clamp(x, 0, frame.Width - 1) * 4;
        return (frame.Data[i + 2], frame.Data[i + 1], frame.Data[i]);
    }

    // A small window is as big as what it shows, at the scale of the monitor it is on.
    static void SizedRight(ToolWindow tool, string name) {
        var rect = WindowTools.WindowRect(Handle(tool));
        var client = WindowTools.ClientRect(Handle(tool));
        double scale = tool.RenderScaling;
        var wants = tool.WantsForChecks;
        bool ok = Math.Abs(client.Width - wants.Width * scale) <= 3 && Math.Abs(client.Height - wants.Height * scale) <= 3 && Math.Abs(WindowTools.ScaleOf(Handle(tool)) - scale) < 0.01;
        Check(ok, $"{name} fits its content (client {client.Width}x{client.Height}, outer {rect.Width}x{rect.Height} px at {rect.Left},{rect.Top}; wants {wants.Width:F0}x{wants.Height:F0} at scale {scale:F2}, Windows says {WindowTools.ScaleOf(Handle(tool)):F2})");
    }

    static void Move(ViewerWindow w, double x, double y) => w.Engine!.Mouse(new HostMouseEvent(HostMouse.Move, (int)x, (int)y));
    static void Down(ViewerWindow w, double x, double y) => w.Engine!.Mouse(new HostMouseEvent(HostMouse.LeftDown, (int)x, (int)y));
    static void Up(ViewerWindow w, double x, double y) => w.Engine!.Mouse(new HostMouseEvent(HostMouse.LeftUp, (int)x, (int)y));

    static async Task Click(ViewerWindow w, RectD at) {
        var p = at.Middle;
        Move(w, p.X, p.Y); await Task.Delay(30);
        Down(w, p.X, p.Y); await Task.Delay(30);
        Up(w, p.X, p.Y); await Task.Delay(60);
    }

    // True while a program has the file open (a player reading it): nobody else can then have it to themselves.
    static bool Held(string path) {
        try { using var alone = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None); return false; }
        catch (IOException) { return File.Exists(path); }
    }

    /// <summary>
    /// Delete in the large view, with the real player holding the files. The Recycle Bin is played by a folder
    /// (the file is moved there the way Windows moves a file to its bin: given another place on the same drive),
    /// except for the last file, which goes to the real Recycle Bin and is taken out of it again. Only copies of
    /// made-up videos, in a temporary folder of their own.
    /// </summary>
    static async Task Recycling(Catalog catalog, LagWatch watch, IReadOnlyList<string> videos) {
        Say("-- Delete in the large view (the real player holds the files) --");
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "viewer-delete-" + Guid.NewGuid().ToString("N")[..10]);
        string folder = Path.Combine(root, "지울 것"), bin = Path.Combine(root, "휴지통 흉내");
        string realName = "간직 검사 " + Guid.NewGuid().ToString("N")[..8] + ".mp4";
        var made = await Task.Run(() => {
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(bin);
            var list = new List<ViewerItem>();
            void Take(string source, string name) {
                string target = Path.Combine(folder, name);
                File.Copy(source, target);
                list.Add(new ViewerItem(target, name, FileKinds.Of(target), new FileInfo(target).Length));
            }
            Take(videos[0], "지울 영상 1.mp4");
            Take(videos[1], "지울 영상 2.mp4");
            Take(videos[3], "지울 영상 3.mp4");
            Take(videos[0], "혼자 있는 영상.mp4");
            Take(videos[1], realName);
            return list;
        });
        // What the pretend bin was handed: which file, when, whether a program still had it open, and which file
        // the large view was showing by then.
        var sent = new List<(string Path, double AtMs, bool Held, string OnScreen)>();
        ViewerWindow? window = null;
        long pressed = 0;
        void PlayBin(string path) {
            double at = Stopwatch.GetElapsedTime(Interlocked.Read(ref pressed)).TotalMilliseconds;
            bool held = Held(path);
            string onScreen = window?.Status.Item?.Name ?? "";
            File.Move(path, Path.Combine(bin, Path.GetFileName(path)));
            lock (sent) sent.Add((path, at, held, onScreen));
        }
        int Sent() { lock (sent) return sent.Count; }
        try {
            catalog.Open(folder);
            await Until(() => catalog.Listings.Find(folder) is { Files.Count: >= 5 });

            // ----- several files: the list loses the file and the next one is on screen, then the file goes -----
            catalog.RecycleForChecks = PlayBin;
            var three = made.Take(3).ToList();
            window = ViewerWindows.Open(catalog, three, 1, null)!;
            Place(window, 1138, 663);
            bool up = await Until(() => window.Status is { Showing: true, Motion: true, Index: 1 }, 10000);
            await Task.Delay(500);
            var engine = window.Engine!;
            bool heldBefore = await Task.Run(() => Held(three[1].Path));
            double from = LagWatch.Now;
            var clock = Stopwatch.StartNew();
            Interlocked.Exchange(ref pressed, Stopwatch.GetTimestamp());
            engine.Command("recycle");
            bool movedOn = await Until(() => window.Status is { Count: 2, Showing: true } && window.Status.Item?.Path == three[2].Path, 6000);
            double movedOnMs = clock.Elapsed.TotalMilliseconds;
            bool binned = await Until(() => Sent() == 1, 8000);
            bool said = await Until(() => engine.NoteForChecks == WorkTexts.RecycledCorner.Now, 3000);
            await Task.Delay(250);
            var lag = watch.Between(from, LagWatch.Now);
            var first = Sent() > 0 ? sent[0] : default;
            bool really = await Task.Run(() => File.Exists(Path.Combine(bin, three[1].Name)) && !File.Exists(three[1].Path));
            bool listLost = catalog.Listings.Find(folder) is { } listing && listing.Files.All(f => f.Name != three[1].Name) && !catalog.AnyGoing;
            Check(up && heldBefore && movedOn && binned && really && first.OnScreen == three[2].Name && said && listLost,
                $"Delete with three files: the player held the file ({heldBefore}); the next file (\"{window.Status.Item?.Name}\", {window.Status.Index + 1} of {window.Status.Count}) was on screen after {movedOnMs:F0} ms; " +
                $"the file went to the bin after {first.AtMs:F0} ms, when \"{first.OnScreen}\" was the file on screen (still held then: {first.Held}); the folder's list lost it ({listLost}); the corner says \"{engine.NoteForChecks}\"; {lag}");

            // ----- it can't be sent: the list and the screen go back, and the corner says why -----
            int tries = 0;
            catalog.RecycleForChecks = _ => { Interlocked.Increment(ref tries); throw new IOException("다른 프로그램이 쓰고 있어요"); };
            from = LagWatch.Now;
            clock.Restart();
            engine.Command("recycle");
            bool wentOn = await Until(() => window.Status.Count == 1 && window.Status.Item?.Path == three[0].Path, 4000);
            bool cameBack = await Until(() => window.Status is { Count: 2, Index: 1, Showing: true } && window.Status.Item?.Path == three[2].Path, 10000);
            double backMs = clock.Elapsed.TotalMilliseconds;
            // (Why is said in the corner for a few seconds, as a line that goes by itself.)
            bool why = await Until(() => engine.NoteForChecks.StartsWith(WorkTexts.NotRecycled.Now, StringComparison.Ordinal), 3000);
            string line = engine.NoteForChecks;
            await Task.Delay(700);
            bool stays = engine.NoteForChecks == line;
            lag = watch.Between(from, LagWatch.Now);
            bool stillThere = await Task.Run(() => File.Exists(three[2].Path));
            bool listed = catalog.Listings.Find(folder) is { } after && after.Files.Any(f => f.Name == three[2].Name) && !catalog.AnyGoing;
            await Save(window, "viewer-21-delete-refused");
            Check(wentOn && cameBack && why && stays && stillThere && listed,
                $"Delete that can't be done (the bin refused {tries} times): the view went on, then came back to \"{window.Status.Item?.Name}\" ({window.Status.Index + 1} of {window.Status.Count}) after {backMs:F0} ms; " +
                $"the file is where it was ({stillThere}, listed {listed}); the corner keeps saying \"{line}\" ({stays}); {lag}");

            // ----- one file only: it goes while the player holds it, and then the window closes -----
            var over = engine.Ended;
            window.Close();
            await Task.WhenAny(over, Task.Delay(5000));
            await Until(() => ViewerWindows.Open_.Count == 0, 3000);
            catalog.RecycleForChecks = PlayBin;
            lock (sent) sent.Clear();
            var alone = made[3];
            var one = ViewerWindows.Open(catalog, [alone], 0, null)!;
            window = one;
            Place(one, 1138, 663);
            up = await Until(() => one.Status is { Showing: true, Motion: true }, 10000);
            await Task.Delay(500);
            bool heldAlone = await Task.Run(() => Held(alone.Path));
            over = one.Engine!.Ended;
            from = LagWatch.Now;
            clock.Restart();
            Interlocked.Exchange(ref pressed, Stopwatch.GetTimestamp());
            one.Engine.Command("recycle");
            binned = await Until(() => Sent() == 1, 8000);
            bool closed = await Until(() => !ViewerWindows.Open_.Contains(one), 8000);
            double closedMs = clock.Elapsed.TotalMilliseconds;
            await Task.WhenAny(over, Task.Delay(5000));
            await Task.Delay(200);
            lag = watch.Between(from, LagWatch.Now);
            var only = Sent() > 0 ? sent[0] : default;
            really = await Task.Run(() => File.Exists(Path.Combine(bin, alone.Name)) && !File.Exists(alone.Path));
            Check(up && heldAlone && binned && really && closed,
                $"Delete with one file only: the player held the file ({heldAlone}); it went to the bin after {only.AtMs:F0} ms (still held then: {only.Held}) and the window closed after {closedMs:F0} ms" +
                (closed ? "" : "; the corner says \"" + one.Engine?.StatusLineForChecks + "\"") + $"; {lag}");

            // ----- one file only, and the real Windows Recycle Bin -----
            catalog.RecycleForChecks = null;
            var real = made[4];
            one = ViewerWindows.Open(catalog, [real], 0, null)!;
            window = one;
            Place(one, 1138, 663);
            up = await Until(() => one.Status is { Showing: true, Motion: true }, 10000);
            await Task.Delay(500);
            bool heldReal = await Task.Run(() => Held(real.Path));
            over = one.Engine!.Ended;
            from = LagWatch.Now;
            clock.Restart();
            one.Engine.Command("recycle");
            closed = await Until(() => !ViewerWindows.Open_.Contains(one), 12000);
            closedMs = clock.Elapsed.TotalMilliseconds;
            await Task.WhenAny(over, Task.Delay(5000));
            await Task.Delay(200);
            lag = watch.Between(from, LagWatch.Now);
            bool left = await Task.Run(() => !File.Exists(real.Path));
            int tidied = await Task.Run(() => FileWorkChecks.TakeOutOfBin(real.Path));
            Check(up && heldReal && left && closed && tidied >= 1,
                $"Delete with one file only, the real Windows Recycle Bin: the player held the file ({heldReal}); it left its folder ({left}) and the window closed after {closedMs:F0} ms; taken out of the bin again ({tidied})" +
                (closed ? "" : "; the corner says \"" + one.Engine?.StatusLineForChecks + "\"") + $"; {lag}");
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            catalog.RecycleForChecks = null;
            foreach (var open in ViewerWindows.Open_.ToArray()) {
                var ending = open.Engine?.Ended;
                open.Close();
                if (ending != null) await Task.WhenAny(ending, Task.Delay(4000));
            }
            await Task.Delay(200);
            await Task.Run(() => {
                FileWorkChecks.TakeOutOfBin(Path.Combine(folder, realName));
                MadeUp.Remove(root);
            });
        }
    }

    public static async Task Slides() {
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "slides-" + Guid.NewGuid().ToString("N"));
        ErrorLog.Use(data);
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight)
            .With(AppSettings.ViewerTheme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var opened = await MadeUp.Open(data, before: c => MadeCheck.OnlyOwnDrive(c, data));
        AppState.UseForChecks(opened.Paths);
        opened.Catalog.BinForChecks = _ => throw new IOException("Playback checks cannot recycle a file.");
        ViewerWindow.TreatAsActive = true;
        try {
            var files = await Task.Run(() => {
                ViewerSetup.PutFonts(opened.Paths);
                MpvLibrary.EnsureLoaded();
                string? folder = Environment.GetEnvironmentVariable("ALBUM_SLIDE_CHECK");
                var sources = folder != null ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(Path.GetFileName).ToArray()
                    : new[] { TestMedia.Photo("p-12mp-a.jpg", 4000, 3000, 3), TestMedia.Videos()[0], TestMedia.Photo("slide-last.jpg", 1200, 800, 1) };
                return sources.Select((source, index) => {
                    string copy = Path.Combine(Directory.CreateDirectory(Path.Combine(data, "slides", index.ToString())).FullName, Path.GetFileName(source));
                    File.Copy(source, copy);
                    return copy;
                }).ToArray();
            });
            var hashes = await Task.Run(() => files.Select(EditCheck.Hash).ToArray());
            var items = files.Select(p => new ViewerItem(p, Path.GetFileName(p), FileKinds.Of(p))).ToArray();
            var window = ViewerWindows.Open(opened.Catalog, items, 0, null)!;
            Check(await Until(() => window.Status.Showing), "first photo visible");
            var list = new AlbumPlayer.Data.SavedPlaylist("산책", 1.5m, [files[1], files[0], files[2]]);
            await opened.Library.SavePlaylist(list);
            var editor = window.OpenPlaylists();
            Place(editor, 480, 500);
            await Task.Delay(500);
            editor.LoadList((await opened.Library.Playlists()).Single());
            await Settle(editor);
            var rows = editor.GetVisualDescendants().OfType<ListBox>().Single();
            Point Center(int index) {
                var row = rows.ContainerFromIndex(index)!;
                return row.TranslatePoint(new Rect(row.Bounds.Size).Center, editor)!.Value;
            }
            var pointer = new Pointer(1, PointerType.Mouse, true);
            var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            rows.RaiseEvent(new PointerPressedEventArgs(rows, pointer, editor, Center(1), 1, left, KeyModifiers.None, 1));
            rows.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, rows, pointer, editor, Center(0), 2, left, KeyModifiers.None));
            rows.RaiseEvent(new PointerReleasedEventArgs(rows, pointer, editor, Center(0), 3, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left));
            Check(rows.Items[0]?.ToString() == files[0], "dragging the second row to the first reorders the list");
            editor.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == SlideTexts.Save.Now)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await Until(() => editor.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text?.Replace("\u2060", "") == SlideTexts.Done.Now)),
                "save reordered list");
            await Snap(editor, "slide-saved");
            editor.Close();
            editor = window.OpenPlaylists();
            Place(editor, 480, 500);
            await Settle(editor);
            var restored = (await opened.Library.Playlists(opened.Catalog.PlaybackVolumes)).Single();
            Check(restored.Files.SequenceEqual(files) && restored.Originals is { Length: 3 } && restored.Seconds == 1.5m, "saved order and original identities survive reopening");
            var chooser = editor.GetVisualDescendants().OfType<ComboBox>().Single();
            Check(await Until(() => chooser.ItemCount == 1), "saved playlist appears in the dropdown");
            chooser.SelectedIndex = 0;
            await Task.Delay(400);
            Directory.CreateDirectory(OutFolder);
            using (var picture = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)editor.Bounds.Width, (int)editor.Bounds.Height), new Vector(96, 96))) {
                picture.Render(editor);
#pragma warning disable CS0618
                picture.Save(Path.Combine(OutFolder, "slides.png"));
#pragma warning restore CS0618
            }
            window.WindowState = WindowState.Minimized;
            editor.Play();
            Check(await Until(() => window.WindowState != WindowState.Minimized && window.IsVisible), "starting playback restores a minimized viewer");
            await Task.Delay(550);
            Check(window.Status.Item?.Path == files[0], "drag order starts with photo");
            await Save(window, "slide-photo");
            Check(await Until(() => window.Status is { Index: 1, Showing: true, Motion: true }), "photo followed by video");
            await Save(window, "slide-video");
            double furthest = 0;
            bool last = await Until(() => {
                if (window.Status.Index == 1) furthest = Math.Max(furthest, window.Status.PositionMs);
                return window.Status is { Index: 2, Showing: true };
            }, 90000);
            Check(last && furthest > 1500, $"video followed by still photo, observed {furthest} ms");
            Check(window.StartSlides(null, 1), "play folder");
            Check(await Until(() => window.Status is { Index: 0, Showing: true }), "folder restarted");
            window.Engine!.StopSlideshow();
            await Task.Delay(1400);
            Check(window.Status.Index == 0, "stop leaves photo on screen");
            if (restored.Originals is { } stamps) {
                var missing = items[0] with { PlaylistOriginal = stamps[0] with { Size = stamps[0].Size + 1 } };
                window.StartSlides([missing], 1);
                Check(await Until(() => window.Status.Failed && !window.Status.Showing && window.Status.OpenedFile == null),
                    "a different file at the saved path is not played");
            }
            window.Hide();
            AlbumPlayerApp.OpenAlone(opened.Catalog, files[1]);
            Check(await Until(() => window.IsVisible && window.Status is { Showing: true, Motion: true } && window.Status.Item?.Path == files[1]),
                "opening a file from outside restores the hidden viewer");
            await SeekAndReturn(window);
            await OtherWindow(window, data);
            Check(await Task.Run(() => files.Select(EditCheck.Hash).SequenceEqual(hashes)), "playback leaves each file byte-for-byte intact");
            var done = window.Engine.Ended;
            window.Close();
            await done;
        } finally {
            ViewerWindow.TreatAsActive = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(data);
        }
    }

    static async Task SeekAndReturn(ViewerWindow window) {
        var engine = window.Engine!;
        engine.SetPaused(true);
        Place(window, 960, 600);
        await Settle(window);
        Move(window, 100, engine.AreaSize.Height - 2);
        Check(await Until(() => window.Status.Paused && !engine.SeekLine.IsEmpty), "seek bar visible when paused");
        var bar = engine.SeekLine;
        double At(double f) => bar.Left + f * bar.Width;
        Move(window, At(.25), bar.Top);
        Check(await Until(() => engine.PreviewReadyForChecks), "hover displays a preview");
        await Save(window, "slide-preview");
        bar = engine.SeekLine;
        Down(window, At(.25), bar.Top);
        Move(window, At(1.1), bar.Top - 100);
        Move(window, At(.2), bar.Top);
        Move(window, At(.7), bar.Top);
        Up(window, At(.7), bar.Top);
        Check(await Until(() => !engine.PreviewReadyForChecks && Math.Abs(window.Status.PositionMs / window.Status.DurationMs - .7) < .02),
            $"reversal lands where released ({window.Status.PositionMs}/{window.Status.DurationMs}, {bar} to {engine.SeekLine})");
        await Task.Delay(400);
        double kept = window.Status.PositionMs;
        foreach (bool key in new[] { false, true }) {
            bar = engine.SeekLine;
            Down(window, At(.65), bar.Top);
            Move(window, At(.1), bar.Top);
            if (key) engine.Command("escape");
            else engine.Mouse(new HostMouseEvent(HostMouse.CaptureLost, 0, 0));
            await Task.Delay(450);
            Check(window.IsVisible && window.Status.Paused && !engine.PreviewReadyForChecks && Math.Abs(kept - window.Status.PositionMs) < 100,
                $"cancel seek with {(key ? "Esc" : "lost capture")} leaves the viewer on the original scene");
        }
        if (window.Engine == null) return;
        window.ToggleFullScreen();
        await Settle(window);
        Move(window, engine.AreaSize.Width / 2, engine.AreaSize.Height / 2);
        Check(await Until(() => window.Video.Host?.Cursor == HostCursor.None && engine.PlaceOf(OsdHit.Play).IsEmpty),
            "pointer and controls hide in full screen");
        Move(window, engine.AreaSize.Width / 2, 8);
        Check(await Until(() => !engine.PlaceOf(OsdHit.TitleClose).IsEmpty && !window.TitleBar.IsVisible && window.Video.Host?.Cursor != HostCursor.None),
            "moving to the top shows the full-screen title and pointer");
        window.ToggleFullScreen();
        Check(await Until(() => window.TitleBar.IsVisible), "normal title returns");
        engine.SetPaused(false);
        Check(await Until(() => !window.Status.Paused && window.Status.PositionMs > kept), "play resumes after scrubbing");
    }

    static async Task OtherWindow(ViewerWindow first, string data) {
        first.Engine!.SetPaused(true);
        var files = await Task.Run(() => {
            string folder = Directory.CreateDirectory(Path.Combine(data, "test-view")).FullName;
            string source = TestMedia.Video("two-window.mp4", 640, 360, 30, 5, codec: "mpeg4")!;
            var paths = new[] { Path.Combine(folder, "1.mp4"), Path.Combine(folder, "2.mp4") };
            foreach (var path in paths) File.Copy(source, path);
            File.WriteAllText(Path.ChangeExtension(paths[0], ".srt"), "1\n00:00:00,000 --> 00:00:04,800\n산책\n");
            return paths;
        });
        var items = files.Select(p => new ViewerItem(p, Path.GetFileName(p), MediaKind.Video)).ToArray();
        var other = ViewerWindows.Open(first.Catalog, items, 0, null)!;
        try {
            Place(first, 500, 420);
            Place(other, 500, 420);
            other.Position = new PixelPoint(first.Position.X + (int)(520 * first.RenderScaling), first.Position.Y);
            Check(await Until(() => other.Status is { Showing: true, HasSound: true, Subtitle: not null } && first.Status.Paused),
                "a second viewer opens with its own audio and subtitles");
            other.Engine!.SetPaused(true);
            await Until(() => other.Status.Paused);
            other.ToggleFullScreen();
            await Settle(other);
            other.ToggleFullScreen();
            await Settle(other);
            Check(other.Status is { Subtitle: not null, SubtitlesVisible: true } && other.TitleBar.IsVisible, "subtitle and title after restoring the second viewer");
            other.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space, PhysicalKey = PhysicalKey.Space, Source = other });
            Check(await Until(() => !other.Status.Paused && first.Status.Paused), "Space resumes only the addressed player");
            other.Engine.Seek(4300);
            Check(await Until(() => other.Status.PositionMs >= 4000) && await Until(() => other.Status.PositionMs < 3000 && other.Status.Index == 0),
                "short video repeats in normal playback");
            AppState.Change(AppSettings.GifEnd, AppSettings.EndNext);
            other.Engine.EndsChanged();
            other.Engine.Seek(4300);
            Check(await Until(() => other.Status is { Showing: true, Index: 1 }), "short video advances when next file is selected");
            other.WindowState = WindowState.Minimized;
            await Until(() => other.WindowState == WindowState.Minimized);
            first.Activate();
            AlbumPlayerApp.OpenAlone(first.Catalog, files[0]);
            Check(await Until(() => first.Status.Item?.Path == files[0] && first.Status.Showing && other.Status.Item?.Path == files[1]),
                "outside file uses the visible viewer instead of the minimized one");
        } finally {
            var ended = other.Engine?.Ended;
            other.Close();
            if (ended != null) await ended;
        }
    }

    public static async Task Run() {
        Say("== the large view (real player, hidden window) ==");
        var videos = await Task.Run(TestMedia.Videos);
        if (videos.Count < 5) { Fail("the made-up videos could not be made"); return; }
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "data-" + Guid.NewGuid().ToString("N"));
        string media = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "viewer-media-2");
        // A folder as a person has it: videos, a photo, a moving picture, and subtitles named after a video.
        var files = await Task.Run(() => {
            Directory.CreateDirectory(media);
            var list = new List<string>();
            void Take(string source, string name) {
                string target = Path.Combine(media, name);
                if (!File.Exists(target)) File.Copy(source, target);
                list.Add(target);
            }
            Take(videos[0], "강아지 산책.mp4");
            Take(videos[1], "세로 영상.mp4");
            Take(TestMedia.Photo("p-12mp-a.jpg", 4000, 3000, 3), "사진 하나.jpg");
            Take(videos[3], "빠른 영상 60.mp4");
            string? gif = TestMedia.Made("m-moving.gif", "-f lavfi -i testsrc2=size=480x360:rate=10:duration=3 -loop 0");
            if (gif != null) Take(gif, "움짤.gif");
            string? slow = TestMedia.Video("v8-5fps.mp4", 1280, 720, 5, 8, sound: false);
            if (slow != null) Take(slow, "느린 영상 5.mp4");
            // A video stored lying on its side (a phone held upright).
            string? side = TestMedia.Made("v9-sideways.mp4", "-display_rotation 90 -i " + AlbumPlayer.Media.Ffmpeg.Quote(videos[2].Replace("v3-square-1080", "v1-1080p30")) + " -t 6 -c copy");
            if (side != null) Take(side, "옆으로 저장된 영상.mp4");
            // A video stored bigger than any window here shows it (last, so the others keep their places).
            Take(videos[4], "큰 영상 4K.mp4");
            File.WriteAllText(Path.Combine(media, "강아지 산책.srt"),
                "1\n00:00:00,500 --> 00:00:03,000\n첫 번째 줄이에요\n\n2\n00:00:03,500 --> 00:00:06,000\n두 번째 줄 {괄호}와 \\백슬래시\n\n3\n00:00:07,000 --> 00:00:09,500\n세 번째 줄\n둘째 행\n\n");
            return list;
        });
        // (A scene is saved the other way than at first, its own picture at its own size: that is what is looked at below.)
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.ViewerTheme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean).With(AppSettings.SaveAsShown, false);
        AppState.UseForChecks(basic);
        var opened = await MadeUp.Open(data);
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); });
        using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
        // The ordinary check build is translated while it runs: its first seconds are slower than the real program's.
        bool measured = !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
        ViewerWindow.TreatAsActive = true;
        try {
            // The folder's list in memory, as it is when a large view is opened from a folder window.
            catalog.Open(media);
            await Until(() => catalog.Listings.Find(media) is { Files.Count: > 0 });
            var items = files.Select(f => new ViewerItem(f, Path.GetFileName(f), FileKinds.Of(f), new FileInfo(f).Length)).ToList();

            // A plain window first, so what the first window of a program costs is not counted as the large view's.
            var plain = new Window { Width = 300, Height = 200, Content = new TextBlock { Text = "warm-up" } };
            plain.Show();
            await Settle(plain, 400);

            // ----- opening -----
            double from = LagWatch.Now;
            var clock = Stopwatch.StartNew();
            var window = ViewerWindows.Open(catalog, items, 0, null)!;
            Place(window, 1138, 663);
            double shownMs = clock.Elapsed.TotalMilliseconds;
            bool first = await Until(() => window.Status is { Showing: true, Motion: true }, 10000);
            double firstMs = clock.Elapsed.TotalMilliseconds;
            await Task.Delay(300);
            var open = watch.Between(from, LagWatch.Now);
            // (Making a window is the one thing that takes the screen thread about 50 ms; nothing else may.)
            Check(first, $"open: window shown after {shownMs:F0} ms, first scene playing after {firstMs:F0} ms; {open}{(measured ? "" : " (these numbers count in the ahead-of-time build)")}");
            var engine = window.Engine!;
            var area = engine.AreaSize;
            Say($"      video area {area.Width}x{area.Height}; \"{window.Title}\"");
            Check(window.Title == "강아지 산책.mp4", "the window's title is the file's name");

            // ----- the bar -----
            var hidden = await Save(window, "viewer-1-playing");
            Move(window, area.Width / 2, area.Height - 20);
            await Until(() => !engine.PlaceOf(OsdHit.Play).IsEmpty, 2000);
            var bar = await Save(window, "viewer-2-bar");
            if (hidden != null && bar != null) {
                var low = Pixel(bar, 6, bar.Height - 4);
                Check(!engine.PlaceOf(OsdHit.Play).IsEmpty && !engine.SeekLine.IsEmpty, $"the pointer near the bottom brings the bar up (its corner is #{low.R:X2}{low.G:X2}{low.B:X2})");
            }
            // Its buttons do what they say: pause with the bar's button, the bar stays (a paused video in a window).
            await Click(window, engine.PlaceOf(OsdHit.Play));
            Check(await Until(() => window.Status.Paused, 2000), "the bar's play button pauses");
            Move(window, area.Width / 2, area.Height / 3);
            await Task.Delay(150);
            Check(!engine.PlaceOf(OsdHit.Play).IsEmpty, "paused in a window, the bar stays up though the pointer left it");

            // Subtitles: the file named after the video was found in the folder's list and is shown.
            Check(await Until(() => window.Status.Subtitle != null, 4000), $"the subtitle file was found from the list in memory and read ({window.Status.Subtitle?.Cues.Count} lines)");
            engine.Seek(1200);
            await Task.Delay(400);
            await Save(window, "viewer-3-paused-subtitle");

            // ----- dragging the seek bar -----
            var line = engine.SeekLine;
            from = LagWatch.Now;
            Move(window, line.Left + line.Width * 0.2, line.Top);
            Down(window, line.Left + line.Width * 0.2, line.Top);
            for (int i = 0; i <= 20; i++) { Move(window, line.Left + line.Width * (0.2 + i * 0.03), line.Top + 2); await Task.Delay(16); }
            Up(window, line.Left + line.Width * 0.8, line.Top);
            double wanted = 0.8 * window.Status.DurationMs;
            bool landed = await Until(() => Math.Abs(window.Status.PositionMs - wanted) < 300, 3000);
            var dragging = watch.Between(from, LagWatch.Now);
            Check(landed, $"dragging the seek bar ends at the place let go ({window.Status.PositionMs / 1000:F2} s of {window.Status.DurationMs / 1000:F0} s, wanted {wanted / 1000:F2}); {dragging}");

            // ----- D and F by a time (0.2 s here; one picture at a time, the first value, is in StepCheck), never past the ends -----
            AppState.Change(AppSettings.PictureStep, 200);
            engine.Seek(5000);
            await Task.Delay(350);
            var seen = new List<double>();
            engine.SetPaused(true);
            await Task.Delay(250);
            seen.Add(Math.Round(window.Status.PositionMs));
            for (int i = 0; i < 5; i++) { engine.Command("sceneForward"); await Task.Delay(200); seen.Add(Math.Round(window.Status.PositionMs)); }
            bool forward = seen.Zip(seen.Skip(1), (a, b) => Math.Abs(b - a - 200) < 3).All(x => x);
            for (int i = 0; i < 3; i++) { engine.Command("sceneBack"); await Task.Delay(200); seen.Add(Math.Round(window.Status.PositionMs)); }
            Check(forward && Math.Abs(seen[^1] - seen[2]) < 3, $"F five times then D three times, 0.2 s a step: {string.Join(", ", seen)} ms");
            engine.Seek(window.Status.DurationMs - 250);
            await Task.Delay(350);
            for (int i = 0; i < 6; i++) { engine.Command("sceneForward"); await Task.Delay(110); }
            await Task.Delay(250);
            double atEnd = window.Status.PositionMs, length = window.Status.DurationMs;
            Check(atEnd > length - 100 && atEnd <= length, $"F hammered at the end stays on the last scene ({atEnd / 1000:F3} of {length / 1000:F3} s)");
            engine.Seek(0);
            await Task.Delay(300);
            for (int i = 0; i < 3; i++) { engine.Command("sceneBack"); await Task.Delay(100); }
            Check(window.Status.PositionMs < 1, $"D at the first scene stays there ({window.Status.PositionMs:F1} ms)");
            engine.Command("play");
            Check(await Until(() => !window.Status.Paused && window.Status.PositionMs > 100, 3000), "play after stepping runs again");

            // ----- the part: \ start, \ end (repeats), \ clear -----
            engine.Seek(2000);
            await Task.Delay(300);
            engine.Command("partCycle");
            await Task.Delay(1200);
            engine.Command("partCycle");
            await Until(() => window.Status.PartEndMs.HasValue, 2000);
            double partFrom = window.Status.PartStartMs ?? -1, partTo = window.Status.PartEndMs ?? -1;
            var places = new List<double>();
            for (int i = 0; i < 26; i++) { await Task.Delay(100); places.Add(window.Status.PositionMs); }
            bool inside = places.Skip(3).All(p => p >= partFrom - 300 && p <= partTo + 300), wrapped = places.Zip(places.Skip(1), (a, b) => b < a - 200).Any(x => x);
            Check(partTo > partFrom && inside && wrapped, $"the part {partFrom / 1000:F2}–{partTo / 1000:F2} s repeats by itself (it went back to its start: {wrapped}; stayed inside: {inside})");
            Move(window, area.Width / 2, area.Height - 20);
            await Save(window, "viewer-4-part");
            engine.Command("partCycle");
            Check(await Until(() => window.Status.PartStartMs == null, 2000), "\\ a third time clears the part");

            // ----- subtitle changes that are not saved -----
            engine.EditSubtitle((file, _) => file.Shift(500));
            Check(await Until(() => window.Status.SubtitleDirty, 2000), "a moved subtitle counts as not saved");
            engine.Command("next");
            Check(await Until(() => window.SaveAskForChecks != null, 2000) && window.Status.Index == 0, "leaving the file asks first, and the file stays until the answer");
            if (window.SaveAskForChecks is { } question) { await Settle(question, 150); await Snap(question, "viewer-20-save-subtitle"); }
            window.SaveAskForChecks?.AnswerForChecks(LeaveChoice.Stay);
            await Task.Delay(250);
            Check(window.Status.Index == 0 && window.Status.SubtitleDirty && window.SaveAskForChecks == null, "\"keep editing\" stays on the file, with the changes");
            engine.Command("next");
            await Until(() => window.SaveAskForChecks != null, 2000);
            window.SaveAskForChecks?.AnswerForChecks(LeaveChoice.Discard);
            Check(await Until(() => window.Status.Index == 1 && window.Status.Showing, 5000), "\"drop them and go on\" goes on to the next file");
            engine.Show(0);
            await Until(() => window.Status.Index == 0 && window.Status.Showing && window.Status.Subtitle != null, 5000);
            Check(!window.Status.SubtitleDirty && window.Status.Subtitle?.Cues[0].StartMs == 500, "and the subtitle file itself was not touched");

            // ----- the next file, six times, and K / L hammered -----
            from = LagWatch.Now;
            var times = new List<double>();
            // Twice round the folder (videos with sound, a photo, a moving picture and a silent video between them),
            // first staying 200 ms on each file, then 900 ms.
            bool speakerStayed = true, ownSoundOnly = true;
            for (int i = 1; i <= 12; i++) {
                int to = i % items.Count;
                clock.Restart();
                engine.Show(to);
                await Until(() => window.Status.Index == to && window.Status.Showing, 6000);
                times.Add(clock.Elapsed.TotalMilliseconds);
                speakerStayed &= engine.SpeakerAtLoadForChecks;
                await Task.Delay(i > 6 ? 900 : 200);
                if (items[to].Kind != MediaKind.Video || items[to].Name.StartsWith("느린", StringComparison.Ordinal)) ownSoundOnly &= !window.Status.HasSound;
                else ownSoundOnly &= window.Status.HasSound;
            }
            Check(speakerStayed, $"through files with and without sound the speaker stays open, so no file waits for it (longest {times.Max():F0} ms)");
            Check(ownSoundOnly, "only a file's own sound counts as its sound (a photo, a moving picture and a silent video have none)");
            var next = watch.Between(from, LagWatch.Now);
            Say($"      another file twelve times: on screen after {string.Join(", ", times.Select(t => t.ToString("F0")))} ms; {next}");
            from = LagWatch.Now;
            engine.Show(0);
            await Task.Delay(300);
            for (int i = 0; i < 12; i++) { engine.Command(i < 8 ? "next" : "previous"); await Task.Delay(35); }
            int expected = Math.Min(items.Count - 1, 8) - 4;
            bool settled = await Until(() => window.Status.Index == expected && window.Status.Loaded, 6000);
            var hammer = watch.Between(from, LagWatch.Now);
            Check(settled, $"L eight times and K four times, 35 ms apart, ends on file {window.Status.Index + 1} (\"{window.Status.Item?.Name}\"); {hammer}");

            // ----- a photo, and a moving picture -----
            int photo = items.FindIndex(i => i.Kind == MediaKind.Photo);
            engine.Show(photo);
            await Until(() => window.Status.Index == photo && window.Status.Loaded, 5000);
            await Task.Delay(300);
            Check(!window.Status.Motion && window.Status.UprightAspect > 1.3, $"a photo shows without a seek bar (shape {window.Status.UprightAspect:F2})");
            Move(window, area.Width / 2, area.Height - 20);
            await Save(window, "viewer-5-photo");
            int gif = items.FindIndex(i => i.Name.EndsWith(".gif", StringComparison.Ordinal));
            if (gif >= 0) {
                engine.Show(gif);
                Check(await Until(() => window.Status.Index == gif && window.Status.Motion, 5000), "a GIF plays like a video (it has a length and a seek bar)");
            }

            // ----- turning, zoom, the look -----
            engine.Show(0);
            await Until(() => window.Status.Index == 0 && window.Status.Motion && window.Status.Showing, 5000);
            engine.SetPaused(true);
            engine.Seek(3000);
            await Task.Delay(300);
            Move(window, area.Width / 2, area.Height / 2);
            from = LagWatch.Now;
            for (int i = 0; i < 3; i++) { engine.Command("turnRight"); await Task.Delay(120); }
            Check(window.Status.Turn == 30, $"S three times turns the picture 30° to the right (now {window.Status.Turn}°)");
            var turned = await Save(window, "viewer-6-turned-30");
            if (turned != null) {
                // The picture is turned inside the room and its corners are clear of the edges: the room's corners are black.
                var corner = Pixel(turned, 6, 6);
                var middle = Pixel(turned, turned.Width / 2, turned.Height / 2);
                Check(corner.R + corner.G + corner.B < 30 && middle.R + middle.G + middle.B > 30, $"turned, the picture sits whole inside the room (room corner #{corner.R:X2}{corner.G:X2}{corner.B:X2}, middle #{middle.R:X2}{middle.G:X2}{middle.B:X2})");
            }
            for (int i = 0; i < 4; i++) { engine.Command("turnLeft"); await Task.Delay(100); }
            Check(window.Status.Turn == 350, $"A four times goes back past upright to the left (now {window.Status.Turn}°, said as -10°)");
            engine.Command("turnReset");
            await Task.Delay(150);
            engine.Mouse(new HostMouseEvent(HostMouse.Wheel, (int)(area.Width * 0.7), (int)(area.Height * 0.3), 360));
            await Until(() => window.Status.Zoom > 1.6, 2000);
            Check(Math.Abs(window.Status.Zoom - 1.728) < 0.01, $"three wheel steps zoom to {window.Status.Zoom:F3}× about the pointer");
            // Dragging moves a picture that sticks out of the room.
            Down(window, area.Width / 2, area.Height / 2);
            Move(window, area.Width / 2 - 200, area.Height / 2 - 80);
            Up(window, area.Width / 2 - 200, area.Height / 2 - 80);
            await Task.Delay(150);
            await Save(window, "viewer-7-zoomed");
            engine.Command("zoomReset");
            for (int i = 0; i < 8; i++) engine.Command("brighter");
            engine.Command("contrastUp");
            engine.Command("warmer");
            await Until(() => window.Status.Adjust.Brightness == 24, 2000);
            var look = watch.Between(from, LagWatch.Now);
            Check(window.Status.Adjust is { Brightness: 24, Contrast: 3, Temperature: 3 }, $"E eight times, T and O once: brightness {Light.Level(window.Status.Adjust.Brightness)}, contrast {window.Status.Adjust.Contrast}, color {window.Status.Adjust.Temperature}; {look}");
            await Save(window, "viewer-8-brighter");
            engine.Command("brightnessReset");
            await Until(() => window.Status.Adjust.IsIdentity, 2000);
            bool undo = window.Status.CanUndoLook;
            engine.Command("brightnessReset");
            await Until(() => window.Status.Adjust.Brightness == 24, 2000);
            Check(undo && window.Status.Adjust.Brightness == 24, "Q puts every adjustment back to normal, and Q again brings them back");
            engine.Command("brightnessReset");

            // ----- the "where to cut" box -----
            Move(window, area.Width * 0.5, area.Height - 20);
            await Task.Delay(300);
            var setPlace = engine.PlaceOf(OsdHit.SetCover);
            var albumPlace = engine.PlaceOf(OsdHit.Album);
            engine.Command("areaEdit");
            await Until(() => window.Status.AreaEditing, 2000);
            Down(window, area.Width * 0.30, area.Height * 0.25);
            for (int i = 1; i <= 10; i++) { Move(window, area.Width * (0.30 + 0.03 * i), area.Height * (0.25 + 0.035 * i)); await Task.Delay(12); }
            Up(window, area.Width * 0.60, area.Height * 0.60);
            Check(await Until(() => window.Status.Area != null, 2000), $"dragging on the video draws the box ({window.Status.Area?.Fraction.Width * 100:F1}% × {window.Status.Area?.Fraction.Height * 100:F1}% of the picture)");
            Move(window, area.Width * 0.5, area.Height * 0.45);
            await Save(window, "viewer-9-box-drawing");
            Check(window.Video.Host!.Cursor == HostCursor.SizeAll, "inside the box the pointer is the four-way arrow");
            // The selected shape can extend past the drag position. Probe its actual right edge.
            var box = (await engine.HandlesForChecks()).Area;
            Move(window, box.Right, box.Middle.Y);
            Check(!box.IsEmpty && await Until(() => window.Video.Host.Cursor == HostCursor.SizeWE, 2000), $"the right edge at {box.Right:F0} has the left-right arrow");
            await Click(window, engine.PlaceOf(OsdHit.AreaDone));
            Check(await Until(() => !window.Status.AreaEditing, 2000), "[✓ 다 그렸어요] ends drawing");
            Move(window, area.Width * 0.5, area.Height - 20);
            await Task.Delay(300);
            Check(window.Status.BoxReady && engine.PlaceOf(OsdHit.SetCover) == setPlace && engine.PlaceOf(OsdHit.Album) == albumPlace, $"with the box drawn the button that sets the thumbnail says the box, and nothing moved ({setPlace})");
            await Save(window, "viewer-10-box-done");
            engine.Command("areaLarge");
            await Until(() => window.Status.AreaEnlarged, 2000);
            await Save(window, "viewer-11-box-large");
            engine.Command("escape");
            await Until(() => !window.Status.AreaEnlarged, 2000);
            engine.Command("escape");
            Check(await Until(() => window.Status.Area == null, 2000), "Esc leaves the large box view, and Esc again clears the box");
            engine.Command("areaRestore");
            Check(await Until(() => window.Status.Area != null, 2000), "Ctrl+Z puts the cleared box back");
            engine.Command("areaClear");
            // A box cleared in one file is not brought back in another.
            await Until(() => window.Status.Area == null, 2000);
            engine.Show(1);
            await Until(() => window.Status.Index == 1 && window.Status.Showing, 5000);
            engine.Command("areaRestore");
            await Task.Delay(250);
            Check(window.Status.Area == null, "Ctrl+Z in another file does not bring the last file's box into it");
            engine.Show(0);
            await Until(() => window.Status.Index == 0 && window.Status.Showing, 5000);
            engine.SetPaused(true);
            engine.Seek(3000);
            await Task.Delay(300);

            // ----- save as a new JPG -----
            from = LagWatch.Now;
            engine.Command("saveJpg");
            Check(await Until(() => engine.LastSaved != null, 8000), "] saves the scene: " + (engine.LastSaved == null ? "" : Path.GetFileName(Path.GetDirectoryName(engine.LastSaved)) + "\\" + Path.GetFileName(engine.LastSaved)));
            if (engine.LastSaved is { } saved) {
                var size = await Task.Run(() => { using var codec = SKCodec.Create(saved); return (codec.Info.Width, codec.Info.Height); });
                Check(size == (1920, 1080) && saved.StartsWith(media, StringComparison.OrdinalIgnoreCase), $"the saved JPG is the video's own scene ({size.Width}x{size.Height}) in a folder inside the video's folder");
            }
            var saving = watch.Between(from, LagWatch.Now);
            Say($"      the screen while saving: {saving}");

            // ----- file information, and a picture of it -----
            engine.Command("info");
            await Until(() => window.Status.InfoOn, 2000);
            await Task.Delay(1300);
            Move(window, area.Width / 2, area.Height - 20);
            await Save(window, "viewer-12-info");
            engine.Command("info");

            // ----- the seek bar's small picture -----
            line = engine.SeekLine;
            Move(window, line.Left + line.Width * 0.5, line.Top);
            await Task.Delay(900);
            await Save(window, "viewer-13-seek-preview");

            // ----- the small windows -----
            var stalls = new List<string>();
            from = LagWatch.Now;
            void Stall(string name) { stalls.Add($"{name} {watch.Between(from, LagWatch.Now).LongestMs:F0} ms"); from = LagWatch.Now; }
            var origin = window.Video.Host.ScreenOrigin();
            from = LagWatch.Now;
            window.OpenControlsForChecks(new PixelPoint(origin.X + 200, origin.Y + 60));
            await Settle(window, 250);
            Stall("the right-click menu, the first time");
            var controls = window.ControlsForChecks!;
            await Snap(controls.WindowForChecks!, "viewer-14-controls");
            var expectedButtons = ControlsList.Rows(AppState.Settings).SelectMany(r => r.Buttons).Select(b => b.Command).ToHashSet();
            var shown = controls.LinesForChecks.Where(l => l.Node.Kind == MenuNodeKind.Command).Select(l => l.Node.Button!.Command).ToHashSet();
            Check(expectedButtons.SetEquals(shown) && shown.Contains("openAdjust") && shown.Contains("movingWindow"),
                $"the menu has every command of the enabled rows and opens the separate adjustment and motion tools ({shown.Count} lines)");
            var screen = window.Screens.ScreenFromWindow(window)!;
            var rect = WindowTools.WindowRect(Handle(controls.WindowForChecks!));
            Check(rect.Height <= screen.WorkingArea.Height && rect.Width > 100, $"the menu is no taller than the work area ({rect.Width}x{rect.Height} px of {screen.WorkingArea.Height})");
            controls.Close();
            await Task.Delay(300);
            from = LagWatch.Now;
            window.OpenControlsForChecks(new PixelPoint(origin.X + 200, origin.Y + 60));
            await Settle(window, 250);
            Stall("again");
            Say($"opening the menu itself took {ControlsMenu.LastOpenMsForChecks:F0} ms");
            window.ControlsForChecks!.Close();
            await Task.Delay(200);
            from = LagWatch.Now;
            // (The three lines under [More], open at first, are folded here: with them open the panel scrolls inside its half of the work area.)
            AppState.Remember("adjustMore", "0");
            window.Run("openAdjust");
            await Until(() => window.AdjustForChecks != null, 2000);
            await Settle(window.AdjustForChecks!, 250);
            Stall("the adjust panel");
            await Snap(window.AdjustForChecks!, "viewer-15-adjust");
            SizedRight(window.AdjustForChecks!, "the adjust panel");
            var adjustRect = WindowTools.WindowRect(Handle(window.AdjustForChecks!));
            // (What is over that scrolls inside, rather than cover more of the video.)
            Check(adjustRect.Height <= screen.WorkingArea.Height / 2 + 8, $"the adjust panel is at most half the work area tall ({adjustRect.Width}x{adjustRect.Height} px of {screen.WorkingArea.Height})");
            window.AdjustForChecks!.Close();
            await Task.Delay(200);
            from = LagWatch.Now;
            window.Run("openSubtitles");
            await Until(() => window.ExplorerForChecks != null, 2000);
            await Settle(window.ExplorerForChecks!, 300);
            Stall("the subtitle explorer");
            await Snap(window.ExplorerForChecks!, "viewer-17-subtitles");
            Check(window.ExplorerForChecks!.RowCountForChecks == 3, $"the subtitle explorer lists the file's lines ({window.ExplorerForChecks.RowCountForChecks})");
            window.ExplorerForChecks.Close();
            Say($"      the longest the screen stood still while each small window opened: {string.Join("; ", stalls)}");

            // ----- a video stored lying on its side -----
            int side = items.FindIndex(i => i.Name.StartsWith("옆으로", StringComparison.Ordinal));
            if (side >= 0) {
                engine.Show(side);
                bool up = await Until(() => window.Status.Index == side && window.Status.Motion && window.Status.Showing, 6000);
                Check(up && window.Status.UprightAspect is > 0.1 and < 0.7, $"a video stored lying on its side shows upright (shape {window.Status.UprightAspect:F3})");
                engine.SetPaused(true);
                for (int i = 0; i < 2; i++) { engine.Command("turnRight"); await Task.Delay(120); }
                Move(window, area.Width / 2, area.Height / 2);
                await Save(window, "viewer-18-sideways-turned-20");
                engine.Command("turnReset");
            }

            // ----- a video stored bigger than it is shown: "draw big videos the light way" -----
            int big = items.FindIndex(i => i.Name.StartsWith("큰 영상", StringComparison.Ordinal));
            if (big >= 0) {
                engine.Show(big);
                bool bigUp = await Until(() => window.Status.Index == big && window.Status.Motion && window.Status.Showing, 10000);
                engine.SetPaused(true);
                engine.Seek(2000);
                await Task.Delay(700);
                Move(window, area.Width / 2, area.Height / 2);
                // The same paused scene drawn the light way and the fine way.
                async Task<(DrawPlan Plan, double Apart)> Both() {
                    await Task.Delay(500);
                    var plan = engine.DrawPlanForChecks;
                    var light = await Shot(window);
                    AppState.UseForChecks(AppState.Settings.With(AppSettings.LightDrawing, false));
                    await Until(() => engine.DrawPlanForChecks == DrawPlan.Fine, 3000);
                    await Task.Delay(500);
                    var fine = await Shot(window);
                    AppState.UseForChecks(AppState.Settings.With(AppSettings.LightDrawing, true));
                    await Until(() => engine.DrawPlanForChecks.Plain, 3000);
                    return (plan, Apart(light, fine));
                }
                var upright = await Both();
                Check(bigUp && upright.Plan is { Plain: true, Smaller: false } && upright.Apart < 4,
                    $"a 3840x2160 video in this window is drawn the light way (plain scaler {upright.Plan.Plain}, made smaller first {upright.Plan.Smaller}); the picture is {upright.Apart:F2} of 255 from the fine way's");
                for (int i = 0; i < 2; i++) { engine.Command("turnRight"); await Task.Delay(120); }
                await Until(() => engine.DrawPlanForChecks.Smaller, 3000);
                var turnedBig = await Both();
                Check(turnedBig.Plan.Smaller && turnedBig.Apart < 4, $"turned 20°, it is made {turnedBig.Plan.Part} of its size before it is turned; {turnedBig.Apart:F2} of 255 from the fine way's");
                await Save(window, "viewer-19-big-turned-light");
                engine.Command("turnReset");
                await Until(() => !engine.DrawPlanForChecks.Smaller, 3000);
                // In a small window one stored dot is shown less than half as wide: halved first.
                Place(window, 520, 360);
                await Until(() => engine.DrawPlanForChecks.Smaller, 3000);
                var small = await Both();
                Check(small.Plan == new DrawPlan(true, 0.5) && small.Apart < 4, $"in a small window ({engine.AreaSize.Width:F0}x{engine.AreaSize.Height:F0}) it is halved first (made {small.Plan.Part} of its size); {small.Apart:F2} of 255 from the fine way's");
                await Save(window, "viewer-20-big-small-window-light");
                // Saved as a JPG while it is drawn halved: the file gets the stored scene at its own size, and what is
                // on screen afterwards is as before.
                var beforeSave = await Shot(window);
                string? lastSaved = engine.LastSaved;
                clock.Restart();
                engine.Command("saveJpg");
                bool savedBig = await Until(() => engine.LastSaved != null && engine.LastSaved != lastSaved, 10000);
                double saveMs = clock.Elapsed.TotalMilliseconds;
                var bigSize = savedBig ? await Task.Run(() => { using var codec = SKCodec.Create(engine.LastSaved!); return (codec.Info.Width, codec.Info.Height); }) : (0, 0);
                await Task.Delay(300);
                var shotAfter = await Shot(window);
                double afterSave = Apart(beforeSave, shotAfter);
                // (The JPG is tied to its original, so the column of files made from it comes up beside the picture the first
                // time: then the picture is narrower, and only its being drawn halved still is looked at.)
                bool columnCame = window.MadeForChecks.IsVisible && shotAfter?.Width < beforeSave?.Width;
                Check(bigSize == (3840, 2160) && engine.DrawPlanForChecks.Smaller && (afterSave < 1 || columnCame),
                    $"saved as a JPG while drawn halved: the file is the stored scene ({bigSize.Item1}x{bigSize.Item2}) after {saveMs:F0} ms, and the screen is as before ({afterSave:F2} of 255 apart; shots {beforeSave?.Width}x{beforeSave?.Height}, {shotAfter?.Width}x{shotAfter?.Height})");
                Place(window, 1138, 663);
                await Until(() => !engine.DrawPlanForChecks.Smaller, 3000);
                // A photo is never drawn the light way, however big it is.
                int still = items.FindIndex(i => i.Kind == MediaKind.Photo);
                engine.Show(still);
                await Until(() => window.Status.Index == still && window.Status.Showing, 6000);
                await Task.Delay(300);
                Check(engine.DrawPlanForChecks == DrawPlan.Fine, "a photo bigger than the window is still drawn the fine way");
            }

            // ----- full screen: the title bar is drawn inside the video -----
            engine.Show(0);
            await Until(() => window.Status.Index == 0 && window.Status.Loaded, 5000);
            from = LagWatch.Now;
            window.ToggleFullScreen();
            await Settle(window, 500);
            await Until(() => engine.AreaSize.Width > area.Width, 3000);
            var full = engine.AreaSize;
            Move(window, full.Width / 2, 10);
            await Until(() => !engine.PlaceOf(OsdHit.TitleClose).IsEmpty, 2000);
            await Save(window, "viewer-19-fullscreen-title");
            Check(!engine.PlaceOf(OsdHit.TitleClose).IsEmpty && !window.TitleBar.IsVisible, $"in full screen ({full.Width}x{full.Height}) the pointer at the top brings the title bar up inside the video");
            window.ToggleFullScreen();
            await Settle(window, 400);
            var fullScreen = watch.Between(from, LagWatch.Now);
            Say($"      into full screen and back: {fullScreen}");

            // ----- a second large view beside the first -----
            from = LagWatch.Now;
            var second = ViewerWindows.Open(catalog, items, 1, null)!;
            await Until(() => second.Status.Showing, 6000);
            await Task.Delay(300);
            var two = watch.Between(from, LagWatch.Now);
            var a = WindowTools.WindowRect(Handle(window));
            var b = WindowTools.WindowRect(Handle(second));
            Say($"      a second large view while the first plays: {two}; first at {a}, second at {b}");

            // ----- closing -----
            from = LagWatch.Now;
            clock.Restart();
            var gone = second.Engine!.Ended;
            second.Close();
            await gone;
            double closeMs = clock.Elapsed.TotalMilliseconds;
            await Task.Delay(150);
            var closing = watch.Between(from, LagWatch.Now);
            Check(!ViewerWindows.Open_.Contains(second), $"closing: the player was gone after {closeMs:F0} ms and the window with it; {closing}");
            var done = engine.Ended;
            window.Close();
            await done;
            await Task.Delay(200);
            Check(ViewerWindows.Open_.Count == 0 && MpvSessions.AliveCount <= 1, $"both closed: no large view left ({MpvSessions.AliveCount} player still stopping)");

            await Recycling(catalog, watch, videos);
            plain.Close();
        } finally {
            ViewerWindow.TreatAsActive = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(data);
        }
    }
}
