using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class MpvProbe {
    // Visible checks send Windows pointer input only over the test window.
    internal static async Task PointerAction(nint hwnd, PointD start, PointD? end = null, int wheel = 0, int clicks = 1) {
        GetCursorPos(out var prior);
        var bounds = WindowTools.WindowRect(hwnd);
        int X(double x) => bounds.Left + (int)Math.Round(x);
        int Y(double y) => bounds.Top + (int)Math.Round(y);
        async Task Move(double x, double y) {
            MouseTo(X(x), Y(y));
            await Task.Delay(30);
            GetCursorPos(out var p);
            if (WindowFromPoint(p) != hwnd) throw new IOException($"Pointer outside expected window at {p.X},{p.Y} for {X(x)},{Y(y)} in {bounds}.");
        }
        try {
            await Move(start.X, start.Y);
            if (wheel != 0) { MouseButton(Wheel, wheel); return; }
            for (int n = 0; n < clicks; n++) {
                MouseButton(LeftDown);
                try {
                    await Task.Delay(38);
                    if (end is { } to) for (int i = 1; i <= 6; i++)
                        await Move(start.X + (to.X - start.X) * i / 6, start.Y + (to.Y - start.Y) * i / 6);
                } finally { MouseButton(LeftUp); }
                await Task.Delay(35);
            }
        } finally { SetCursorPos(prior.X, prior.Y); }
    }
}

internal static partial class EditCheck {
    static bool Pointer => Environment.GetEnvironmentVariable("GANJIK_CHECK_SHOW") == "1";
    static async Task Press(Hand hand, Control control) {
        control.BringIntoView();
        if (TopLevel.GetTopLevel(control) is { } top) await Settle(top, 120);
        if (Pointer && TopLevel.GetTopLevel(control) is ViewerWindow viewer && viewer.Moving != null) {
            var point = control.PointToScreen(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2));
            var bounds = WindowTools.WindowRect(Handle(viewer));
            await MpvProbe.PointerAction(Handle(viewer), new PointD(point.X - bounds.Left, point.Y - bounds.Top));
            await Task.Delay(160);
        } else await hand.Click(control);
    }
    static async Task Number(Hand hand, TextBox box, string text) {
        await Press(hand, box);
        box.SelectAll();
        await hand.Type(text);
        await hand.Key(13);
        await Task.Delay(130);
    }

    static async Task Drag(ViewerWindow viewer, PointD start, PointD end) {
        if (Pointer) {
            WindowTools.BringForward(Handle(viewer));
            await Task.Delay(180);
            await MpvProbe.PointerAction(viewer.Video.Host!.Handle, start, end);
        }
        else {
            void Mouse(HostMouse kind, PointD at) => viewer.Engine!.Mouse(new HostMouseEvent(kind, (int)at.X, (int)at.Y));
            Mouse(HostMouse.Move, start);
            Mouse(HostMouse.LeftDown, start);
            Mouse(HostMouse.Move, end);
            Mouse(HostMouse.LeftUp, end);
        }
        await Task.Delay(150);
    }

    static async Task Screen(Catalog catalog, string video, string photo) {
        Say("Windows pointer input: " + Pointer);
        AppState.Change(AppSettings.NewFileOriginal, AppSettings.OriginalKept);
        var viewer = ViewerWindows.Open(catalog, [new ViewerItem(video, "01.mp4", MediaKind.Video), new ViewerItem(photo, "02.jpg", MediaKind.Photo)], 0, null)!;
        Place(viewer, 960, 610);
        if (Pointer) viewer.Topmost = true;
        viewer.Activate();
        if (!await Until(() => viewer.Status is { Showing: true, AreaAvailable: true, Motion: true })) throw new IOException("video");
        var engine = viewer.Engine!;
        engine.SetPaused(true);
        await Settle(viewer, 400);
        if (Environment.GetEnvironmentVariable("ALBUM_EDIT_MOTION") == "1") {
            await Animation(catalog, viewer, video);
            return;
        }
        await ViewerChecks.Save(viewer, "edits-before");
        for (int index = 0; index < 2; index++) {
            engine.Show(index);
            if (!await Until(() => viewer.Status is { Showing: true, AreaAvailable: true } && viewer.Status.Index == index)) throw new IOException("not ready");
            if (index == 0) engine.SetPaused(false);
            viewer.Run("areaEdit");
            if (!await Until(() => viewer.Status.AreaEditing && viewer.Status.Area != null)) throw new IOException("no area");
            engine.AreaRatio(0);
            engine.AreaPixels(viewer.Status.PictureWidth / 2, viewer.Status.PictureHeight / 2, 'w');
            await Task.Delay(300);
            foreach (var (x, y) in new[] { (0,1), (1,0), (0,-1), (-1,0), (-1,-1), (1,-1), (1,1), (-1,1) }) {
                var bounds = (await engine.HandlesForChecks()).Area;
                var first = new PointD(bounds.Middle.X + x * bounds.Width / 2, bounds.Middle.Y + y * bounds.Height / 2);
                var prior = viewer.Status.Area;
                await Drag(viewer, first, new PointD(first.X - x * 14, first.Y - y * 14));
                Check(viewer.Status.Area != prior, $"file {index}, drag edge {x},{y}");
            }
            await ViewerChecks.Save(viewer, "edits-edges-" + index);
            engine.SetPaused(true);
            viewer.Topmost = false;
            viewer.Run("edgeNumbers");
            if (!await Until(() => viewer.BoxSizeForChecks != null)) throw new IOException("no size popup");
            var box = viewer.BoxSizeForChecks!;
            await Settle(box);
            var hand = new Hand(box);
            var entries = box.GetVisualDescendants().OfType<TextBox>().ToArray();
            await Press(hand, box.GetVisualDescendants().OfType<Button>().First(b => b.Content?.ToString() == "1:1"));
            Check(await Until(() => viewer.Status.AreaLocked && viewer.Status.AreaShape == 1), "square selected");
            await Number(hand, entries[0], "600");
            await Number(hand, entries[1], "480");
            Check(viewer.Status.Area is { } selected && Math.Round(selected.Crop.Width * viewer.Status.PictureWidth) == 480 &&
                Math.Round(selected.Crop.Height * viewer.Status.PictureHeight) == 480, "both pixel fields resize the locked box " + viewer.Status.Area);
            await Snap(box, "edits-dimensions-" + index);
            box.Close();
            if (Pointer) viewer.Topmost = true;
            viewer.Activate();
            await Task.Delay(350);
            var p = engine.PlaceOf(OsdHit.LocalCrop).Middle;
            await Drag(viewer, p, p);
            Check(await Until(() => viewer.Status.AreaEnlarged), "in-app only applied");
            await Task.Delay(300);
            var path = index == 0 ? video : photo;
            Check((await catalog.ReadSelection(path)).Crop != null, "local crop saved");
            engine.Show(1-index);
            await Until(() => viewer.Status.Showing && viewer.Status.Index != index);
            engine.Show(index);
            Check(await Until(() => viewer.Status.Index == index && viewer.Status.AreaEnlarged), "local crop reapplied on return");
            viewer.Run("areaClear");
            await Task.Delay(350);
            Check(!viewer.Status.AreaEnlarged && (await catalog.ReadSelection(path)).Crop == null, "reset removes only the local crop");
        }
        engine.Show(0);
        await Until(() => viewer.Status is { Index: 0, Showing: true, Motion: true });
        engine.SetPaused(true);
        engine.Seek(500);
        await Settle(viewer, 400);
        viewer.Topmost = false;
        viewer.Run("selectRange");
        if (!await Until(() => viewer.TimesForChecks != null)) throw new IOException("no times");
        var times = viewer.TimesForChecks!;
        await Settle(times);
        var h = new Hand(times);
        var inputs = times.GetVisualDescendants().OfType<TextBox>().ToArray();
        await Number(h, inputs[0], "0.6");
        await Number(h, inputs[1], "2.4");
        Check(viewer.Status is { PartStartMs: 600, PartEndMs: 2400 }, "entered start and end " + viewer.Status.PartStartMs + "/" + viewer.Status.PartEndMs);
        await Press(h, times.GetVisualDescendants().OfType<Button>().First(b => b.Content?.ToString() == "›"));
        await Task.Delay(180);
        Check(viewer.Status.PartStartMs > 600, "one frame forward to " + viewer.Status.PartStartMs);
        viewer.Run("partRepeat");
        await Task.Delay(250);
        Check(viewer.Status.PartRepeat, "repeat on");
        await Snap(times, "edits-range");
        times.Close();
        if (Pointer) viewer.Topmost = true;
        await Settle(viewer);
        engine.SetPaused(false);
        foreach (var (start, target) in new[] { (true, 900d), (false, 1800d) }) {
            var line = engine.SeekLine;
            PointD At(double ms) => new(line.Left + line.Width * ms / viewer.Status.DurationMs, line.Middle.Y);
            double at = (start ? viewer.Status.PartStartMs : viewer.Status.PartEndMs)!.Value;
            await Drag(viewer, At(at), At(target));
            double? changed = start ? viewer.Status.PartStartMs : viewer.Status.PartEndMs;
            Check(changed != at && changed.HasValue, "part handle " + start + " at " + changed);
        }
        await ViewerChecks.Save(viewer, "edits-handles");
        engine.SetPaused(true);
        var firstPart = viewer.Status.PartStartMs;
        engine.PickCurrent();
        await Until(() => viewer.Status.PickedParts.Count == 1);
        async Task Pick() {
            viewer.Run("selectRange");
            if (!await Until(() => viewer.TimesForChecks != null && viewer.Status.PartEndMs != null)) throw new IOException("no next part");
            engine.SetEdge(true, 2200);
            engine.SetEdge(false, 3300);
            engine.PickCurrent();
            await Until(() => viewer.Status.PickedParts.Count >= 1 && viewer.Status.PartStartMs == null);
        }
        await Pick();
        engine.MovePickedPart(1, 0);
        Check(await Until(() => viewer.Status.PickedParts.Count == 2 && viewer.Status.PickedParts[0].StartMs == 2200 &&
             viewer.Status.PickedParts[1].StartMs == firstPart), "two parts reordered");
        var saves = ViewerSetup.NewFilesFolderForChecks!;
        int Count(string ext) => Directory.Exists(saves) ? new DirectoryInfo(saves).EnumerateFiles(ext)
            .Count(f => !f.Name.StartsWith("~", StringComparison.Ordinal) && !f.Attributes.HasFlag(FileAttributes.Hidden) && f.Length > 0) : 0;
        async Task<bool> Saved(string extension, int count) {
            // An export may still be waiting for or using the encoder. Check the outputs when it is done.
            bool Done() => Count(extension) == count;
            bool Making() => catalog.Jobs.Snapshot().Any(j => j.IsOpen);
            if (!await Until(() => Done() || Making())) return false;
            while (!Done() && Making()) await Task.Delay(150);
            return await Until(Done);
        }
        engine.SplitPickedParts();
        Check(await Saved("*.mp4", 2), "two separate videos from the selection " + engine.NoteForChecks);
        await Pick();
        await Pick();
        engine.JoinPickedParts();
        Check(await Saved("*.mp4", 3), "joined video from the selection " + engine.NoteForChecks);
        engine.Command("saveJpg");
        Check(await Saved("*.jpg", 1), "scene image saved " + engine.NoteForChecks);
        await Animation(catalog, viewer, video);
    }

    static async Task Animation(Catalog catalog, ViewerWindow viewer, string video) {
        var engine = viewer.Engine!;
        engine.SetPaused(true);
        engine.Seek(2300);
        await Settle(viewer, 500);
        var w = MovingHere.Open(viewer, catalog, new MovingStart { Path = video, PositionMs = 2300, Part = new Part(1500, 3100) });
        if (!await Until(() => w.ReadyForChecks, 18000)) throw new IOException("preview did not load");
        await Settle(viewer, 320);
        Check(w.AdjustForChecks.IsOpen && !w.StyleForChecks.IsOpen && w.LiveVideoForChecks, "video editor starts with adjustments visible and text folded");
        await Snap(viewer, "edits-motion-before");
        var hand = new Hand(w);
        var strip = w.StripForChecks;
        var m = w.ModelForChecks;
        async Task StripAction(double from, double? to = null, int wheel = 0, int clicks = 1) {
            Point At(double ms) => new(m.X(ms), StripModel.TopRail + strip.PictureHeight / 2);
            if (Pointer) {
                PointD Pixel(double ms) {
                    var desktop = strip.PointToScreen(At(ms));
                    var bounds = WindowTools.WindowRect(Handle(viewer));
                    return new PointD(desktop.X - bounds.Left, desktop.Y - bounds.Top);
                }
                await MpvProbe.PointerAction(Handle(viewer), Pixel(from), to is { } target ? Pixel(target) : null, wheel, clicks);
            } else if (to != null) await hand.Pull(strip, At(from), At(to.Value));
            else if (wheel != 0) await hand.Wheel(strip, At(from), wheel / 120);
            else await hand.DoubleClick(strip, At(from));
            await Task.Delay(120);
        }
        double end = m.End;
        await StripAction(end, end-400);
        Check(m.End < end, "motion handle dragged");
        await StripAction(m.Start-400, clicks: 2);
        Check(m.Start < 1500, "double click extends the motion selection");
        double view = m.ViewStart;
        await StripAction(m.Start+500, wheel: -120);
        Check(m.ViewStart != view, "wheel scrolls the scene strip");
        if (w.ArrangedForChecks.Folded) await Press(hand, w.ButtonsForChecks.Fold);
        await Settle(viewer, 300);
        await Snap(viewer, "edits-motion-settings");
        await Press(hand, w.SpeedForChecks.Double);
        await Press(hand, w.LoopForChecks[1]);
        Check(w.OptionsForChecks.Speed == 2 && w.OptionsForChecks.Play == MovingPlay.ThereAndBack, "double speed and there-and-back");
        if (!w.StyleForChecks.IsOpen) await Press(hand, w.StyleForChecks.OpenerForChecks);
        await Settle(viewer, 230);
        await Press(hand, w.TextForChecks);
        await hand.Type("산책");
        Check(w.OptionsForChecks.Text == "산책", "motion text entered " + w.OptionsForChecks.Text);
        await Task.Delay(700);
        var text = (await engine.HandlesForChecks()).Text;
        if (!text.IsEmpty) await Drag(viewer, text.Middle, new PointD(text.Middle.X, text.Middle.Y - 70));
        Check(!text.IsEmpty && w.OptionsForChecks.TextY < .88, "text dragged on the video " + w.OptionsForChecks.TextY);
        await Press(hand, w.CropButton);
        if (await Until(() => w.CropReadyForChecks)) {
            await Press(hand, w.CropBar!.Children.OfType<Button>().First(b => b.Content?.ToString() == "1:1"));
            await Press(hand, w.CropUseForChecks!);
        }
        Check(w.CutForChecks.Crop != CropFraction.Whole, "motion crop");
        await Snap(viewer, "edits-motion-edited");
        await Press(hand, w.ButtonsForChecks.See);
        await Until(() => w.StateForChecks.Preparing >= 0 || w.StateForChecks.Own);
        while (w.StateForChecks.Preparing >= 0 && !w.StateForChecks.Own) await Task.Delay(150);
        Check(await Until(() => w.StateForChecks.Own && w.PreparedFileForChecks != null), "real result file " + w.PreparedFileForChecks);
        await Settle(viewer, 250);
        await Snap(viewer, "edits-motion-result");
        await hand.Key(27);
        Check(await Until(() => w.LiveVideoForChecks && viewer.Moving == w), "Esc returns to the live video");
        w.Close();
        Check(await Until(() => viewer.Moving == null && viewer.Status.Showing), "closing editor restores the viewer");
        await Settle(viewer, 350);
        await ViewerChecks.Save(viewer, "edits-motion-closed");
    }
}
