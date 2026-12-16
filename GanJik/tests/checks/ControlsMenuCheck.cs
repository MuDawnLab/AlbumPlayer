using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Input;
using AlbumPlayer.App;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// The large view's right-click menu: a thin column with submenus. In pictures at 1280 and 960 wide (the menu, each of its
/// submenus, and the menu opened at the bottom right corner of the screen), with its lines checked against the commands, the
/// keyboard walked through it, and how long opening it holds the screen.
/// </summary>
static partial class ControlsMenuCheck {
    static Task<bool> Until(Func<bool> done, int ms = 20000) => MadeUp.Until(done, ms);

    public static async Task Run() {
        Say("== the right-click menu ==");
        var made = await Task.Run(() => (Video: TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20), Photo: TestMedia.Photo("night-photo.jpg", 1600, 1200, 7)));
        if (made.Video == null || made.Photo == null) { Fail("no test media"); return; }
        if (await NightCheck.Open() is not { } room) return;
        using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
        try {
            string video = Path.Combine(room.Media, "영상.mp4"), photo = Path.Combine(room.Media, "사진.jpg");
            await Task.Run(() => { File.Copy(made.Video, video); File.Copy(made.Photo, photo); });
            AppState.UseForChecks(AppState.Settings.With(AppSettings.ViewerTheme, AppSettings.ThemeLight));
            var items = new[] { video, photo }.Select(p => new ViewerItem(p, Path.GetFileName(p), FileKinds.Of(p), new FileInfo(p).Length)).ToList();
            foreach (int width in new[] { 1280, 960 }) {
                const int height = 672;
                double opened = LagWatch.Now;
                var viewer = ViewerWindows.Open(room.Catalog, items, 0, null)!;
                Place(viewer, width, height);
                await Until(() => viewer.Status is { Showing: true, Motion: true }, 10000);
                double showing = LagWatch.Now;
                await Until(() => viewer.ControlsReadyForChecks, 5000);
                await Settle(viewer, 600);
                Say($"{width}: put up ahead once the video shows: the screen stood still at most {watch.Between(showing, LagWatch.Now).LongestMs:F0} ms then (from opening the viewer: {watch.Between(opened, LagWatch.Now).LongestMs:F0} ms)");
                viewer.Engine!.SetPaused(true);
                await Settle(viewer, 300);

                // A real click on the video (twice quickly: a double click plays or pauses) closes the menu, and is nothing else (no play or pause): in a window, and in full screen.
                foreach (bool full in width == 1280 ? new[] { false, true } : new[] { false }) {
                    if (full != viewer.IsFullScreen) { viewer.ToggleFullScreen(); await Settle(viewer, 900); }
                    var host = viewer.Video!.Host!;
                    var hostEdges = WindowTools.WindowRect(host.Handle);
                    var shown = viewer.Screens.ScreenFromWindow(viewer)!.Bounds.Intersect(new PixelRect(hostEdges.Left, hostEdges.Top, hostEdges.Width, hostEdges.Height));
                    bool pausedBefore = viewer.Status.Paused;
                    int closedBefore = viewer.MenuClosedOnVideoForChecks;
                    viewer.OpenControlsForChecks(new PixelPoint(shown.X + 120, shown.Y + 90));
                    await Until(() => viewer.ControlsForChecks is { IsOpen: true }, 5000);
                    await Settle(viewer, 300);
                    string where = full ? "full screen" : "window";
                    if (viewer.ControlsForChecks?.WindowForChecks is { } up) await Grab(Rect(Handle(up)), $"menu-{width}-{(full ? "full" : "window")}-before-click");
                    var clickAt = new PixelPoint(shown.X + (int)(shown.Width * 0.72), shown.Y + (int)(shown.Height * 0.35));
                    if (!await RealClick(host.Handle, clickAt)) {
                        // (When this computer does not let a program move the pointer, as while it is locked, the click is handed to the
                        // video's window as the very messages Windows sends it on a click.)
                        Say($"{width} {where}: the pointer could not be moved here; the click is handed to the video's window as its messages");
                        MessageClick(host.Handle, clickAt);
                    }
                    await Until(() => viewer.ControlsForChecks == null, 2000);
                    await Settle(viewer, 700);
                    Check(viewer.ControlsForChecks == null && viewer.MenuClosedOnVideoForChecks == closedBefore + 1, $"{width} {where}: a click on the video closes the menu");
                    Check(viewer.Status.Paused == pausedBefore, $"{width} {where}: that click, made twice quickly, does not also play or pause (paused before {pausedBefore}, after {viewer.Status.Paused})");
                    // (With no menu up, the same double click is the video's own again: it plays.)
                    await Task.Delay((int)WindowTools.DoubleClickMs + 100);
                    MessageClick(host.Handle, clickAt);
                    await Until(() => viewer.Status.Paused != pausedBefore, 2000);
                    Check(viewer.MenuClosedOnVideoForChecks == closedBefore + 1 && viewer.Status.Paused != pausedBefore, $"{width} {where}: with no menu up the same double click plays or pauses (paused now {viewer.Status.Paused})");
                    viewer.Engine!.SetPaused(pausedBefore);
                    await Settle(viewer, 300);
                }
                if (viewer.IsFullScreen) { viewer.ToggleFullScreen(); await Settle(viewer, 900); Place(viewer, width, height); await Settle(viewer, 500); }
                viewer.Engine!.SetPaused(true);
                await Settle(viewer, 300);
                var screen = viewer.Screens.ScreenFromWindow(viewer)!.WorkingArea;
                var origin = viewer.Video!.Host!.ScreenOrigin();
                var at = new PixelPoint(Math.Max(origin.X, screen.X) + 120, Math.Max(origin.Y, screen.Y) + 90);

                // Opened: how long it takes and how long the screen stands still.
                var times = new List<string>();
                for (int i = 0; i < 5; i++) {
                    double from = LagWatch.Now;
                    viewer.OpenControlsForChecks(at);
                    await Until(() => viewer.ControlsForChecks is { IsOpen: true }, 5000);
                    await Settle(viewer, 250);
                    times.Add($"{ControlsMenu.LastOpenMsForChecks:F0} ms (screen still {watch.Between(from, LagWatch.Now).LongestMs:F0} ms; {ControlsMenu.LastOpenPartsForChecks})");
                    if (i < 4) { viewer.ControlsForChecks!.Close(); await Task.Delay(300); }
                }
                Say($"{width}: opening the menu five times: " + string.Join(", ", times));
                var menu = viewer.ControlsForChecks!;
                var top = TopLevel.GetTopLevel(menu.MenuForChecks)!;
                var rect = Rect(Handle(top));
                Say($"{width}: the menu is {rect.Width}×{rect.Height} px ({rect.Width / top.RenderScaling:F0}×{rect.Height / top.RenderScaling:F0} at scale {top.RenderScaling})");
                Check(rect.Height <= screen.Height && rect.Width < screen.Width / 3, $"{width}: one thin column, on the screen");

                // Every command of the rows is somewhere in it, and lines with a key say it.
                var commands = menu.LinesForChecks.Where(l => l.Node.Kind == MenuNodeKind.Command).Select(l => l.Node.Button!.Command).ToHashSet();
                var rows = ControlsList.Rows(AppState.Settings).SelectMany(r => r.Buttons).Select(b => b.Command).Distinct().ToList();
                var missing = rows.Where(c => !commands.Contains(c)).ToList();
                Check(missing.Count == 0, $"{width}: every command of the old window is in the menu ({rows.Count} commands" + (missing.Count > 0 ? "; missing " + string.Join(", ", missing) : "") + ")");
                var keys = AppState.Settings.ViewerKeys();
                var noKey = menu.LinesForChecks.Where(l => l.Node.Kind == MenuNodeKind.Command && l.Item.IsVisible
                    && ControlsList.KeyOf(l.Node.Button!, keys).Length > 0 && !menu.KeyForChecks(l.Node.Button!.Command).Contains(ControlsList.KeyOf(l.Node.Button!, keys))).Select(l => l.Node.Button!.Command).ToList();
                Check(noKey.Count == 0, $"{width}: each line with a key says it at its right end" + (noKey.Count > 0 ? " (not: " + string.Join(", ", noKey) + ")" : ""));
                var firstLines = menu.MenuForChecks.Items.OfType<MenuItem>().Where(i => i.IsVisible).Select(Said).ToList();
                Say($"{width}: its lines: " + string.Join(" | ", firstLines));

                await Grab(rect, $"menu-{width}-main");
                // Each submenu, in turn.
                var subs = menu.MenuForChecks.Items.OfType<MenuItem>().Where(i => i.IsVisible && i.ItemCount > 0).ToList();
                Check(subs.Count == 7, $"{width}: seven submenus ({subs.Count})");
                foreach (var sub in subs) {
                    sub.IsSubMenuOpen = true;
                    await Settle(viewer, 350);
                    var inner = sub.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsVisible);
                    if (inner != null && TopLevel.GetTopLevel(inner) is { } subTop) {
                        var subRect = Rect(Handle(subTop));
                        Check(subRect.X >= screen.X && subRect.Right <= screen.Right && subRect.Y >= screen.Y && subRect.Bottom <= screen.Bottom && subRect.X >= rect.Right - 16,
                            $"{width}: '{Said(sub)}' opens beside the menu, all on the screen ({subRect.X},{subRect.Y} {subRect.Width}×{subRect.Height}; the menu {rect.X},{rect.Y} {rect.Width}×{rect.Height})");
                        await Grab(Union(rect, subRect), $"menu-{width}-sub-{subs.IndexOf(sub) + 1}");
                    } else Fail($"{width}: '{Said(sub)}' did not open");
                    sub.IsSubMenuOpen = false;
                    await Settle(viewer, 150);
                }
                // A line that turns something on and off says ✓ while it is on: 소리 켜짐.
                string soundMark = (menu.LineForChecks("mute")?.Icon as TextBlock)?.Text ?? "?";
                Check(soundMark == (viewer.Status.Muted ? "" : "✓"), $"{width}: '소리 켜짐' says ✓ while the sound is on ('{soundMark}', muted {viewer.Status.Muted})");
                // A submenu inside a submenu, with its number line: 재생 › 배속.
                var play = subs[0];
                play.IsSubMenuOpen = true;
                await Settle(viewer, 300);
                if (play.Items.OfType<MenuItem>().FirstOrDefault(i => Said(i).Contains(ControlsList.MenuSpeed.Now, StringComparison.Ordinal)) is { } speed) {
                    speed.IsSubMenuOpen = true;
                    await Settle(viewer, 350);
                    var number = speed.Items.OfType<MenuItem>().LastOrDefault();
                    var box = number?.Below<TextBox>().FirstOrDefault();
                    Check(box != null, $"{width}: 재생 › 배속 has a box to type the speed in ({box?.Text})");
                    if (box != null) {
                        // As a person does it: the arrow keys choose the number line, then 1.5 and Enter.
                        var typer = new Hand(viewer);
                        number!.IsSelected = true;
                        number.Focus();
                        await Task.Delay(100);
                        await typer.Type("1.5");
                        await Task.Delay(100);
                        Check(box.Text == "1.5", $"{width}: the typed number shows in the box ({box.Text})");
                        await typer.Key(0x0D);
                        await Until(() => Math.Abs(viewer.Status.Speed - 1.5) < 0.01, 3000);
                        Check(Math.Abs(viewer.Status.Speed - 1.5) < 0.01 && menu.IsOpen, $"{width}: typing 1.5 and Enter sets the speed ({viewer.Status.Speed}×) and the menu stays");
                        await Settle(viewer, 300);
                        Check(Said(speed).Contains("1.5"), $"{width}: the 배속 line says the speed now ({Said(speed)})");
                        if (TopLevel.GetTopLevel(number!) is { } t3 && TopLevel.GetTopLevel(speed) is { } t2)
                            await Grab(Union(Union(rect, Rect(Handle(t2))), Rect(Handle(t3))), $"menu-{width}-play-speed");
                    }
                    speed.IsSubMenuOpen = false;
                } else Fail($"{width}: no 배속 line under 재생");
                play.IsSubMenuOpen = false;
                menu.Close();
                await Task.Delay(300);
                Check(viewer.ControlsForChecks == null, $"{width}: closed, nothing of it is left");
                viewer.Engine!.Command("speedReset");

                // The keyboard: down to 재생, right opens it, Esc closes it, Esc closes the menu.
                viewer.OpenControlsForChecks(at);
                await Until(() => viewer.ControlsForChecks is { IsOpen: true }, 5000);
                await Settle(viewer, 300);
                menu = viewer.ControlsForChecks!;
                var hand = new Hand(viewer);
                var firstSub = menu.MenuForChecks.Items.OfType<MenuItem>().First(i => i.IsVisible && i.ItemCount > 0);
                for (int i = 0; i < 12 && !firstSub.IsSelected; i++) { await hand.Down_(); await Task.Delay(60); }
                await hand.Right();
                await Settle(viewer, 300);
                Check(firstSub.IsSubMenuOpen, $"{width}: the down arrow reaches '{Said(firstSub)}' and the right arrow opens it");
                await hand.Key(0x1B);
                await Settle(viewer, 200);
                Check(!firstSub.IsSubMenuOpen && menu.IsOpen, $"{width}: Esc closes the submenu first");
                await hand.Key(0x1B);
                await Settle(viewer, 300);
                Check(!menu.IsOpen, $"{width}: and then the menu");

                // At the bottom right corner of the screen: it opens up and to the left, and so do its submenus.
                // (The viewer is moved there first: a right-click is always on the video.)
                var frame = Rect(Handle(viewer));
                viewer.Position = new PixelPoint(viewer.Position.X + screen.Right - frame.Right, viewer.Position.Y + screen.Bottom - frame.Bottom);
                await Settle(viewer, 300);
                var windowEnd = viewer.PointToScreen(new Point(viewer.Bounds.Width, viewer.Bounds.Height));
                var corner = new PixelPoint(Math.Min(screen.Right, windowEnd.X) - 40, Math.Min(screen.Bottom, windowEnd.Y) - 40);
                viewer.OpenControlsForChecks(corner);
                await Until(() => viewer.ControlsForChecks is { IsOpen: true }, 5000);
                await Settle(viewer, 300);
                menu = viewer.ControlsForChecks!;
                top = TopLevel.GetTopLevel(menu.MenuForChecks)!;
                rect = Rect(Handle(top));
                Check(rect.Right <= screen.Right && rect.Bottom <= screen.Bottom && rect.X >= screen.X && rect.Y >= screen.Y, $"{width}: at the corner the menu stays on the screen ({rect.X},{rect.Y} {rect.Width}×{rect.Height})");
                var last = menu.MenuForChecks.Items.OfType<MenuItem>().Last(i => i.IsVisible && i.ItemCount > 0);
                last.IsSubMenuOpen = true;
                await Settle(viewer, 350);
                if (last.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsVisible) is { } lastInner && TopLevel.GetTopLevel(lastInner) is { } lastTop) {
                    var subRect = Rect(Handle(lastTop));
                    Check(subRect.Right <= rect.X + 16 && subRect.X >= screen.X && subRect.Bottom <= screen.Bottom, $"{width}: its submenu opens to the left ({subRect.X},{subRect.Y} {subRect.Width}×{subRect.Height})");
                    await Grab(Union(rect, subRect), $"menu-{width}-corner");
                }
                menu.Close();
                await Task.Delay(200);

                // A photo: no playing lines.
                viewer.Run("next");
                await Until(() => viewer.Status is { Showing: true, Motion: false }, 8000);
                await Settle(viewer, 400);
                viewer.OpenControlsForChecks(at);
                await Until(() => viewer.ControlsForChecks is { IsOpen: true }, 5000);
                await Settle(viewer, 300);
                menu = viewer.ControlsForChecks!;
                rect = Rect(Handle(TopLevel.GetTopLevel(menu.MenuForChecks)!));
                var photoLines = menu.MenuForChecks.Items.OfType<MenuItem>().Where(i => i.IsVisible).Select(Said).ToList();
                Check(!photoLines.Any(l => l.Contains(ControlsList.MenuPlayPause.Now, StringComparison.Ordinal) || l == ControlsList.MenuSound.Now),
                    $"{width}: for a photo there is no play or sound line ({string.Join(" | ", photoLines)})");
                await Grab(rect, $"menu-{width}-photo");
                menu.Close();
                viewer.Close();
                await Task.Delay(400);
            }
            Say("pictures in " + OutFolder);
        } finally {
            await NightCheck.Close(room);
        }
    }

    // A real left click of the mouse (the person's pointer is taken for it and put back): only over that window.
    static async Task<bool> RealClick(nint window, PixelPoint at) {
        GetCursorPos(out var prior);
        try {
            SetCursorPos(at.X, at.Y);
            await Task.Delay(60);
            GetCursorPos(out var now);
            nint under = WindowFromPoint(now);
            if (under != window) {
                string name = ClassOf(under);
                Say($"under the pointer at {now.X},{now.Y}: {under} '{name}' (the video {window}, its parent {GetParent(under)})");
                return false;
            }
            for (int i = 0; i < 2; i++) {
                mouse_event(0x0002, 0, 0, 0, 0);
                await Task.Delay(40);
                mouse_event(0x0004, 0, 0, 0, 0);
                await Task.Delay(40);
            }
            return true;
        } finally { SetCursorPos(prior.X, prior.Y); }
    }

    static void MessageClick(nint window, PixelPoint at) {
        var e = WindowTools.WindowRect(window);
        nint where = ((at.Y - e.Top) << 16) | ((at.X - e.Left) & 0xFFFF);
        // (Twice, quickly: the second press comes as a double click, as Windows sends it.)
        SendMessageW(window, 0x0201, 1, where);
        SendMessageW(window, 0x0202, 0, where);
        SendMessageW(window, 0x0203, 1, where);
        SendMessageW(window, 0x0202, 0, where);
    }

    [LibraryImport("user32.dll")] private static partial nint SendMessageW(nint window, uint message, nint w, nint l);

    static unsafe string ClassOf(nint window) {
        char* name = stackalloc char[128];
        int n = GetClassNameW(window, name, 128);
        return new string(name, 0, Math.Max(0, n));
    }

    [StructLayout(LayoutKind.Sequential)] struct CursorPoint { public int X, Y; }
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out CursorPoint point);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetCursorPos(int x, int y);
    [LibraryImport("user32.dll")] private static partial nint WindowFromPoint(CursorPoint point);
    [LibraryImport("user32.dll")] private static partial nint GetParent(nint window);
    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")] private static unsafe partial int GetClassNameW(nint window, char* name, int size);
    [LibraryImport("user32.dll")] private static partial void mouse_event(uint flags, int dx, int dy, int data, nint extra);

    static PixelRect Rect(nint handle) { var e = WindowTools.WindowRect(handle); return new PixelRect(e.Left, e.Top, e.Width, e.Height); }

    static string Said(MenuItem item) => string.Join("  ", item.Below<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)));

    static PixelRect Union(PixelRect a, PixelRect b) {
        int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new PixelRect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }

    // What is around the menu: this program's own windows there (the large view, the menu, its submenu), each painted by
    // itself and laid one over the other as they stand, so another program in front never gets in the picture.
    static async Task Grab(PixelRect around, string name) {
        await Task.Delay(120);
        var r = new PixelRect(around.X - 140, around.Y - 60, around.Width + 280, around.Height + 120);
        var mine = new List<nint>();
        int self = Environment.ProcessId;
        EnumWindows((w, _) => {
            GetWindowThreadProcessId(w, out int pid);
            if (pid == self && IsWindowVisible(w)) mine.Add(w);
            return true;
        }, 0);
        mine.Reverse();   // (Bottom first.)
        var info = new SKImageInfo(r.Width, r.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvasBitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(canvasBitmap)) {
            canvas.Clear(new SKColor(0x40, 0x40, 0x40));
            foreach (var w in mine) {
                var e = WindowTools.WindowRect(w);
                if (e.Right <= r.X || e.Left >= r.Right || e.Bottom <= r.Y || e.Top >= r.Bottom) continue;
                if (WindowTools.Capture(w) is not { } picture) continue;
                using var one = new SKBitmap(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
                Marshal.Copy(picture.Bgra, 0, one.GetPixels(), picture.Bgra.Length);
                canvas.DrawBitmap(one, e.Left - r.X, e.Top - r.Y);
            }
        }
        string file = Path.Combine(OutFolder, name + ".png");
        await Task.Run(() => {
            Directory.CreateDirectory(OutFolder);
            using var image = SKImage.FromBitmap(canvasBitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(file);
            data.SaveTo(stream);
        });
    }

    delegate bool EnumProc(nint window, nint data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, nint data);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant; }
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleBitmap(nint dc, int w, int h);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint obj);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool BitBlt(nint dc, int x, int y, int w, int h, nint from, int fx, int fy, uint rop);
    [LibraryImport("gdi32.dll")] private static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFOHEADER info, uint usage);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint obj);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint dc);
}

static class MenuVisuals {
    public static IEnumerable<T> Below<T>(this Avalonia.Visual visual) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(visual).OfType<T>();
}
