using Avalonia.Controls;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

/// <summary>
/// [Make a GIF] in the large view: its key, and the line of a thumbnail's menu (the bar's button for it is gone, 129):
/// that a photo opens nothing, that a key held a little long does nothing in the window it opened. Made-up files;
/// pictures in out.
/// </summary>
public static class BarMovingCheck {
    static Task<bool> Until(Func<bool> done, int ms = 15000) => MadeUp.Until(done, ms);
    const int BracketLeft = 0xDB;

    public static async Task Run() {
        Say("== [Make a GIF] in the large view: its key, a thumbnail's menu ==");
        Keys();
        var made = await Task.Run(() => (Video: TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20), Photo: TestMedia.Photo("night-photo.jpg", 1600, 1200, 7)));
        if (made.Video == null) { Fail("no test video"); return; }
        if (await NightCheck.Open() is not { } room) return;
        try {
            string file = Path.Combine(room.Media, "영상.mp4"), photo = Path.Combine(room.Media, "사진.jpg");
            await Task.Run(() => { File.Copy(made.Video, file); File.Copy(made.Photo, photo); });
            ViewerWindow Open(string path) => ViewerWindows.Open(room.Catalog, [new ViewerItem(path, Path.GetFileName(path), FileKinds.Of(path), new FileInfo(path).Length)], 0, null)!;
            async Task CloseMoving() {
                foreach (var w in MovingPane.OpenForChecks.ToList()) w.Close();
                await Until(() => MovingPane.OpenForChecks.Count == 0, 3000);
            }

            // ----- the key, a key held on
            var view = Open(file);
            Place(view, 1280, 672);
            await Until(() => view.Status is { Showing: true, Motion: true }, 10000);
            await Task.Delay(900);
            var engine = view.Engine!;
            // The key, held: the first press opens the window; what comes after it, while it is still down, is not the new window's.
            var hand = new Hand(view);
            MovingPane.KeysDownForChecks = () => true;   // (the keys of the check are messages: Windows itself sees none down)
            hand.KeyDown(BracketLeft);
            Check(await Until(() => MovingPane.OpenForChecks.Count == 1, 3000), "[ opens it");
            if (MovingPane.OpenForChecks.Count == 1) {
                var w = MovingPane.OpenForChecks[0];
                Place(w, 1138, 663);
                var into = new Hand(w);
                // (Before it can be used, and after.)
                for (int i = 0; i < 6; i++) { into.KeyDown(BracketLeft); await Task.Delay(33); }
                await Until(() => w.ReadyForChecks, 20000);
                await Settle(w, 200);
                double start = w.ModelForChecks.Start, end = w.ModelForChecks.End;
                for (int i = 0; i < 12; i++) { into.KeyDown(BracketLeft); await Task.Delay(33); }
                await Settle(w, 100);
                Check(w.ModelForChecks.Start == start && w.ModelForChecks.End == end, $"[ still held: the part of the new window is as it was ({start:F0}–{end:F0})");
                into.KeyUp(BracketLeft);
                await Task.Delay(60);
                await into.Key(BracketLeft);
                await Settle(w, 150);
                Check(w.ModelForChecks.Start != start, $"let go and pressed again: the start comes to the scene shown ({w.ModelForChecks.Start:F0})");
            }
            await CloseMoving();
            // Let go in the large view before the new window has the keyboard: the next press is the new window's own.
            hand.KeyUp(BracketLeft);
            await Task.Delay(100);
            hand.KeyDown(BracketLeft);
            hand.KeyUp(BracketLeft);
            if (Check(await Until(() => MovingPane.OpenForChecks.Count == 1, 3000), "[ pressed and let go opens it")) {
                var w = MovingPane.OpenForChecks[0];
                await Until(() => w.ReadyForChecks, 20000);
                await Settle(w, 200);
                double start = w.ModelForChecks.Start;
                await new Hand(w).Key(BracketLeft);
                await Settle(w, 150);
                Check(w.ModelForChecks.Start != start, "and its first [ there moves the start");
            }
            await CloseMoving();

            // ----- a thumbnail's menu in the column
            engine.Seek(6000);
            await Task.Delay(700);
            engine.Command("makeCover");
            if (Check(await Until(() => view.StripForChecks.CountForChecks == 1, 30000), "/ makes a thumbnail, and the column shows it")) {
                await Task.Delay(400);
                engine.Seek(12000);
                await Task.Delay(500);
                view.StripForChecks.MenuForChecks(0);
                await Settle(view, 350);
                var lines = view.LastStripMenuForChecks ?? [];
                Say("      the menu: " + string.Join(" | ", lines.Select(l => l.IsDivider ? "-" : l.Label)));
                if (AlbumPlayer.App.Shell.MenuFrame.LastForChecks is { } menu) {
                    if (TopLevel.GetTopLevel(menu) is { } top) await Snap(top, "108-strip-menu");
                    menu.Close();
                }
                var line = lines.FirstOrDefault(l => l.Label == CoverTexts.MenuMovingFromCover.Now);
                if (Check(line != null, "the thumbnail's menu has [" + CoverTexts.MenuMovingFromCover.Now + "]")) {
                    var cover = view.LastCoverForChecks!.Cover!;
                    line!.Run!();
                    if (Check(await Until(() => MovingPane.OpenForChecks.Count == 1, 3000), "it opens the window")) {
                        var w = MovingPane.OpenForChecks[0];
                        // (The window stands in the large view and the video itself is its preview: it plays the part around the scene.)
                        Check(Math.Abs(w.StartForChecks.PositionMs - (cover.SceneMs ?? -1)) < 1 && w.StartForChecks.Crop == cover.Crop && w.StartForChecks.Turn == cover.Rotation,
                            $"at the thumbnail's scene ({w.StartForChecks.PositionMs:F0} ms, the video is at {view.Status.PositionMs:F0}), with its cut (paused {view.Status.Paused})");
                        Place(w, 1138, 663);
                        await Until(() => w.ReadyForChecks, 20000);
                        await Settle(w, 400);
                        await Snap(w, "108-window-from-menu");
                    }
                    await CloseMoving();
                }
            }
            view.Close();
            await Until(() => !ViewerWindows.Open_.Contains(view), 5000);

            // ----- a photo: the key does nothing
            var still = Open(photo);
            Place(still, 1280, 672);
            await Until(() => still.Status.Showing, 10000);
            await Task.Delay(700);
            new Hand(still).KeyDown(BracketLeft);
            new Hand(still).KeyUp(BracketLeft);
            await Task.Delay(500);
            Check(MovingPane.OpenForChecks.Count == 0, "[ opens nothing");
            still.Close();
            await Until(() => !ViewerWindows.Open_.Contains(still), 5000);
        } finally { await NightCheck.Close(room); }
    }

    // The first key, and a [ the person had given to something else.
    static void Keys() {
        var moving = Commands.Find("movingWindow")!;
        var bracket = new KeyChord(KeyCode.BracketLeft);
        Check(KeyMap.Defaults.ChordOf(moving) == bracket && KeyMap.Defaults.CommandFor(bracket) == moving, "the first key of the command is [");
        var mute = Commands.Find("mute")!;
        var gave = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> { ["mute"] = bracket, ["play"] = new KeyChord(KeyCode.P) });
        Check(gave.CommandFor(bracket) == mute && gave.ChordOf(moving).IsNone && gave.ChordOf(Commands.Find("play")!) == new KeyChord(KeyCode.P), "[ given to another command before: it stays there with the other changes, and this command has no key");
        var second = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> { ["mute" + KeyMap.SecondMark] = bracket });
        Check(second.CommandFor(bracket) == mute && second.ChordOf(moving).IsNone && second.ChordOf(mute) == mute.Default, "given as a second key: the same");
        var own = new KeyMap(Commands.Viewer, new Dictionary<string, KeyChord> { ["movingWindow"] = new KeyChord(KeyCode.G) });
        Check(own.ChordOf(moving) == new KeyChord(KeyCode.G) && own.CommandFor(bracket) == null, "and it can be given another key");
        var rows = ControlsList.Rows(SettingsSnapshot.Empty);
        var button = rows.SelectMany(r => r.Buttons).First(b => b.Command == "movingWindow");
        Check(ControlsList.KeyOf(button, KeyMap.Defaults) == "[" && ControlsList.KeyOf(button, gave) == "", "the controls window writes the key behind its button's words, or none");
    }
}
