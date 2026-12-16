using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Avalonia.Threading;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using AlbumPlayer.Media;
using AlbumPlayer.Windows.Shell;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Two thousand thumbnails dragged at once: the drag begins in the very call (nothing is copied before it), the copies for
/// another program are made behind, and a program that asks for them before they are there waits while this program's screen
/// goes on. The program that asks is played by another thread, through Windows' own marshalling; no mouse is used.
/// </summary>
public static class DragManyCheck {
    [DllImport("ole32.dll")] static extern int CoMarshalInterThreadInterfaceInStream(in Guid id, nint unknown, out nint stream);
    [DllImport("ole32.dll")] static extern int CoGetInterfaceAndReleaseStream(nint stream, in Guid id, out nint unknown);
    [DllImport("ole32.dll")] static extern int CoInitializeEx(nint reserved, uint kind);
    [DllImport("ole32.dll")] static extern unsafe void ReleaseStgMedium(STGMEDIUM* medium);
    [DllImport("kernel32.dll")] static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint memory);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFileW(nint drop, uint index, char[]? name, uint size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint GetPropW(nint window, string name);

    // The drag over one of the program's own windows, as Windows tells the window of it (no mouse): in, over, out.
    static unsafe int OverOwn(nint window, OleDrag.FileData data, int x, int y, out uint effect) {
        effect = OleDrag.Copy | OleDrag.Link;
        nint target = GetPropW(window, "OleDropTargetInterface");
        if (target == 0) return -1;
        nint mine = (nint)ComInterfaceMarshaller<IOleDataObject>.ConvertToUnmanaged(data);
        void** calls = *(void***)target;
        long point = (uint)x | ((long)y << 32);
        uint says = effect;
        int entered = ((delegate* unmanaged[Stdcall]<nint, nint, uint, long, uint*, int>)calls[3])(target, mine, 1, point, &says);
        uint over = OleDrag.Copy | OleDrag.Link;
        ((delegate* unmanaged[Stdcall]<nint, uint, long, uint*, int>)calls[4])(target, 1, point, &over);
        ((delegate* unmanaged[Stdcall]<nint, int>)calls[5])(target);
        effect = over;
        return entered;
    }

    static readonly Guid DataObject = new("0000010e-0000-0000-C000-000000000046");

    /// <summary>Another program asks a dragged object what files it holds (on a thread of its own, in an apartment of its own).</summary>
    static unsafe Task<(int Result, List<string> Files, double Ms)> AskAsAnother(OleDrag.FileData data) {
        nint mine = (nint)ComInterfaceMarshaller<IOleDataObject>.ConvertToUnmanaged(data);
        int marshalled = CoMarshalInterThreadInterfaceInStream(DataObject, mine, out nint stream);
        if (marshalled != 0) return Task.FromResult((marshalled, new List<string>(), 0.0));
        var done = new TaskCompletionSource<(int, List<string>, double)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => {
            CoInitializeEx(0, 2 /* apartment */);
            var clock = Stopwatch.StartNew();
            var files = new List<string>();
            int got = CoGetInterfaceAndReleaseStream(stream, DataObject, out nint theirs);
            if (got == 0) {
                var format = new FORMATETC { Format = 15, Aspect = 1, Index = -1, Medium = 1 };
                var medium = new STGMEDIUM();
                // (IDataObject::GetData is the fourth call of the object's table.)
                got = ((delegate* unmanaged[Stdcall]<nint, FORMATETC*, STGMEDIUM*, int>)(*(void***)theirs)[3])(theirs, &format, &medium);
                if (got == 0) {
                    uint count = DragQueryFileW(medium.Handle, 0xFFFFFFFF, null, 0);
                    var name = new char[1024];
                    for (uint i = 0; i < count; i++) { uint length = DragQueryFileW(medium.Handle, i, name, 1024); files.Add(new string(name, 0, (int)length)); }
                    ReleaseStgMedium(&medium);
                }
                Marshal.Release(theirs);
            }
            done.TrySetResult((got, files, clock.Elapsed.TotalMilliseconds));
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    public static async Task Run() {
        Say("== two thousand thumbnails dragged at once ==");
        const int Count = 2000;
        if (await NightCheck.Open(AlbumPlayer.Core.Place.Covered) is not { } room) return;
        var catalog = room.Catalog;
        try {
            MadeCheck.OnlyOwnDrive(catalog, room.Data);
            string media = Path.Combine(room.Data, "media");
            await catalog.AddFolder(media);
            string letter = room.Data[..1];
            long volume = (await room.Library.LoadVolumes()).First(v => string.Equals(v.LastLetter, letter, StringComparison.OrdinalIgnoreCase)).Id;
            // Thumbnails of 2,400 (some originals have several), as thumbnails are: two to four hundred kilobytes.
            var pictures = await Task.Run(() => Enumerable.Range(0, 8).Select(i => {
                using var bitmap = Pictures.MadeUp(2400, 1350, i + 1);
                string file = Path.Combine(room.Data, $"cover-{i}.jpg");
                Pictures.SaveJpeg(bitmap, file, 92);
                return file;
            }).ToList());
            string under = media[2..];
            await room.Library.Worker.Write(conn => {
                for (int i = 0; i < Count; i++) {
                    int original = i / 3;
                    long item = i % 3 == 0
                        ? conn.Insert("INSERT INTO item(volume_id, path, size, modified_ft, kind, width, height, duration_ms, added_utc) VALUES($v, $p, 1, 1, 2, 3840, 2160, 600000, 1)", ("$v", volume), ("$p", $@"{under}\영상 {original:0000}.mp4"))
                        : conn.Long("SELECT MAX(id) FROM item");
                    conn.Insert("INSERT INTO cover(item_id, scene_ms, width, height, created_utc, updated_utc) VALUES($i, $s, 2400, 1350, 1, 1)", ("$i", item), ("$s", i * 1000.0));
                }
            }, durable: true);
            var covers = await room.Library.LoadCovers();
            await Task.Run(() => {
                int n = 0;
                foreach (var cover in covers) {
                    string file = room.Paths.CoverFile(cover.Id, cover.Revision);
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.Copy(pictures[n % pictures.Count], file, true);
                    // (Old thumbnails: a copy has the time of what it was copied from.)
                    File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-30).AddSeconds(n++));
                    File.Copy(file, room.Paths.FullFile(cover.Id, cover.Revision));
                }
            });
            await Task.Run(() => catalog.LoadFirst(AlbumPlayer.Core.Place.Covered));
            var folder = FolderWindows.Open(AlbumPlayer.Core.Place.Covered)!;
            Place(folder, 1280, 672);
            await MadeUp.Until(() => folder.Tiles.Tiles.Count == Count, 20000);
            Check(folder.Tiles.Tiles.Count == Count, $"{folder.Tiles.Tiles.Count} thumbnails, {pictures.Average(p => new FileInfo(p).Length) / 1024:F0} KB each");
            await Settle(folder, 500);
            folder.Tiles.SelectForChecks(Enumerable.Range(0, Count).ToArray());
            IReadOnlyList<string>? inApp = null;
            double began = 0;
            FolderWindow.DragForChecks = paths => { inApp = paths; began = LagWatch.Now; };

            double pressed = LagWatch.Now;
            folder.Tiles.DragForChecks(folder.Tiles.Tiles[5]);
            double start = began - pressed;
            var coming = folder.LastComingForChecks;
            Check(inApp != null && coming is { Begun: false }, $"the drag of {Count} thumbnails begins {start:F1} ms after the press (in the same call), and nothing has been copied: the {inApp?.Count} originals are what a folder of the program takes");
            if (coming == null) return;

            // Over the program's own folder: the originals, and nothing is copied for it.
            var own = new OleDrag.FileData(coming);
            var dragging = typeof(FolderWindow).GetProperty("DraggingNow", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            folder.Go(AlbumPlayer.Core.Place.Folder(media));
            await MadeUp.Until(() => folder.View.Place.Path == media && !folder.View.Busy, 8000);
            await Settle(folder, 300);
            dragging.SetValue(null, (IReadOnlyList<string>)[Path.Combine(room.Data, "elsewhere", "영상 0000.mp4")]);
            int entered = OverOwn(Handle(folder), own, folder.Position.X + (int)(folder.Bounds.Width * folder.RenderScaling * 0.7), folder.Position.Y + (int)(folder.Bounds.Height * folder.RenderScaling * 0.6), out uint effect);
            dragging.SetValue(null, null);
            Check(entered == 0 && !coming.Begun && effect == OleDrag.Link, $"over a folder of the program itself: it would take the originals (effect {effect}), and still nothing is copied");
            folder.Go(AlbumPlayer.Core.Place.Covered);
            await MadeUp.Until(() => folder.Tiles.Tiles.Count == Count, 20000);
            folder.Tiles.SelectForChecks(Enumerable.Range(0, Count).ToArray());
            await Settle(folder, 300);

            // Another program asks at once, before a single file is there: it waits, and this program's screen goes on.
            using (var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input))) {
                var data = new OleDrag.FileData(coming);
                double asked = LagWatch.Now;
                var (result, files, ms) = await AskAsAnother(data);
                double answered = LagWatch.Now;
                Check(result == 0 && files.Count == Count && coming.Given, $"another program that asks at once is handed {files.Count} files, after {ms:F0} ms (0x{result:X8})");
                int whole = await Task.Run(() => files.Count(f => File.Exists(f) && new FileInfo(f).Length == new FileInfo(pictures[0]).Length || pictures.Any(p => File.Exists(f) && new FileInfo(p).Length == new FileInfo(f).Length)));
                Check(whole == Count && files.Distinct(StringComparer.OrdinalIgnoreCase).Count() == Count, $"every one of them is there and whole ({whole}), each under a name of its own");
                Check(Path.GetFileName(files[0]).StartsWith("영상", StringComparison.Ordinal) && Path.GetFileName(files[1]).Contains("(2)", StringComparison.Ordinal), "named after their originals: " + string.Join(", ", files.Take(3).Select(Path.GetFileName)));
                Say($"      the program's screen meanwhile: {watch.Between(asked, answered)}");
                Check(catalog.ShareLooksForChecks == 1, $"the folder of copies was gone through {catalog.ShareLooksForChecks} time");
            }
            // The same again: the same copies.
            folder.Tiles.DragForChecks(folder.Tiles.Tiles[5]);
            var again = folder.LastComingForChecks!;
            var clock = Stopwatch.StartNew();
            again.Begin();
            await Task.Run(() => again.Done.WaitOne());
            Check(again.Files!.Count == Count && again.Files.SequenceEqual(coming.Files!), $"dragged again, the same copies are handed over ({clock.Elapsed.TotalMilliseconds:F0} ms)");
            Check(Directory.GetFiles(Path.Combine(room.Paths.WorkDir, "share")).Length == Count, "and no file was made twice");
            // Given up before anybody asked: nothing more is copied.
            foreach (string f in await Task.Run(() => Directory.GetFiles(Path.Combine(room.Paths.WorkDir, "share")))) File.Delete(f);
            folder.Tiles.DragForChecks(folder.Tiles.Tiles[5]);
            var third = folder.LastComingForChecks!;
            third.Begin();
            third.Stop();
            await Task.Run(() => third.Done.WaitOne());
            int left = Directory.GetFiles(Path.Combine(room.Paths.WorkDir, "share")).Length;
            Check(left < Count && third.Files!.Count == 0, $"cancelled drag copied {left} of {Count} files and did not hand over any originals");
            folder.Close();
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            FolderWindow.DragForChecks = null;
            foreach (var w in FolderWindows.Open_.ToArray()) w.Close();
            await NightCheck.Close(room);
        }
    }
}
