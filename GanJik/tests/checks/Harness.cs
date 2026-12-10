using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using SkiaSharp;

namespace AlbumPlayer.Checks;

/// <summary>
/// Runs a scenario on a real screen thread with real windows that nobody sees: every top-level window made on this
/// thread is see-through and click-through, has no taskbar button and is never activated, and no error box opens.
/// </summary>
public static class Harness {
    static int failures;
    public static string OutFolder = Path.Combine(AppContext.BaseDirectory, "out");

    public static int Run(Func<Task> scenario, bool keepAppWindows = false) {
        NoFocusHook.QuietErrors();
        if (Environment.GetEnvironmentVariable("GANJIK_CHECK_SHOW") != "1" && !NoFocusHook.Install(keepAppWindows)) {
            // The windows could not be hidden: nothing is opened, so nothing shows on the person's screen.
            Console.WriteLine("FAIL  the windows could not be hidden; no check was run");
            return 1;
        }
        AlbumPlayer.App.Windows.FolderPickerWindow.OwnForChecks = true;   // (Windows' own window would show on the person's screen)
        IoGuard.Strict = true;
        IoGuard.MarkUiThread();
        Program.BuildAvaloniaApp().SetupWithoutStarting();
        using var stop = new CancellationTokenSource();
        Dispatcher.UIThread.UnhandledException += (_, e) => { Fail("unhandled: " + e.Exception); e.Handled = true; };
        Dispatcher.UIThread.Post(async () => {
            try { await scenario(); } catch (Exception problem) { Fail(problem.ToString()); }
            stop.Cancel();
        });
        Dispatcher.UIThread.MainLoop(stop.Token);
        return failures;
    }

    /// <summary>How many checks have failed so far (an error nobody caught counts as one).</summary>
    public static int FailuresForChecks => failures;

    public static void Say(string line) => Console.WriteLine(line);
    public static void Fail(string what) { failures++; Console.WriteLine("FAIL  " + what); }
    public static bool Check(bool ok, string what) {
        if (ok) Console.WriteLine("ok    " + what); else Fail(what);
        return ok;
    }

    public static nint Handle(TopLevel top) => top.TryGetPlatformHandle()?.Handle ?? 0;

    /// <summary>Lets the screen thread draw this many frames.</summary>
    public static async Task Frames(TopLevel top, int count = 2) {
        var done = new TaskCompletionSource();
        void Next(TimeSpan _) { if (--count <= 0) done.TrySetResult(); else top.RequestAnimationFrame(Next); }
        top.RequestAnimationFrame(Next);
        // A screen that stops drawing fails the check; it must not hang it.
        if (await Task.WhenAny(done.Task, Task.Delay(5000)) != done.Task) Fail("no frame was drawn within 5 s");
    }

    /// <summary>Returns once the screen thread has nothing left to do (layout and drawing included).</summary>
    public static async Task Settle(TopLevel top, int ms = 120) {
        await Frames(top, 2);
        await Task.Delay(ms);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        await Frames(top, 2);
    }

    /// <summary>Places a window at the top left of the primary screen's work area, at a size in screen-independent units.</summary>
    public static void Place(Window window, double width, double height) {
        var screen = window.Screens.Primary;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        if (screen != null) {
            // A window bigger than the primary screen (1280 wide at 225% is wider than the laptop's) spills off its
            // left and top edges, where no monitor is, never onto the monitor the person uses beside it.
            var area = screen.WorkingArea;
            int w = (int)Math.Ceiling(width * screen.Scaling) + 32, h = (int)Math.Ceiling(height * screen.Scaling) + 32;
            window.Position = new PixelPoint(Math.Min(area.X, area.Right - w), Math.Min(area.Y, area.Bottom - h));
        }
        window.Width = width;
        window.Height = height;
    }

    /// <summary>Saves what Windows draws for a window as a PNG (written off the screen thread) and returns the picture.</summary>
    public static async Task<WindowPicture?> Snap(TopLevel top, string name) {
        var picture = WindowTools.Capture(Handle(top));
        if (picture == null) return null;
        string file = Path.Combine(OutFolder, name + ".png");
        await Task.Run(() => SavePng(picture, file));
        return picture;
    }

    static void SavePng(WindowPicture picture, string file) {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var info = new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var bitmap = new SKBitmap(info);
        System.Runtime.InteropServices.Marshal.Copy(picture.Bgra, 0, bitmap.GetPixels(), picture.Bgra.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(file);
        data.SaveTo(stream);
    }

    public static bool Near(uint argb, uint want, int tolerance = 3) {
        int dr = Math.Abs((int)(argb >> 16 & 255) - (int)(want >> 16 & 255)), dg = Math.Abs((int)(argb >> 8 & 255) - (int)(want >> 8 & 255)),
            db = Math.Abs((int)(argb & 255) - (int)(want & 255));
        return dr <= tolerance && dg <= tolerance && db <= tolerance;
    }

    public static string Hex(uint argb) => "#" + (argb & 0xFFFFFF).ToString("X6");
}
