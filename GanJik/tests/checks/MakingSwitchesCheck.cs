using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

/// <summary>
/// The switches for a new video's sound and subtitles where it is made: the list of added parts (with a subtitle file beside the video,
/// so the subtitle switch shows) and the Make a GIF window making an MP4 with its sound. Pictures in light and dark, at a half-screen width.
/// </summary>
public static partial class MovingFeelCheck {
    public static async Task Switches() {
        Say("== the sound and subtitle switches where a new video is made ==");
        await Open("ko");
        try {
            string video = Path.Combine(media, "자막 영상.mp4");
            if (!File.Exists(video)) File.Copy(Video("wide.mp4"), video);
            File.WriteAllText(Path.ChangeExtension(video, ".srt"), "1\n00:00:00,000 --> 00:00:06,000\n자막 넣기 시험\n");
            foreach (bool dark in new[] { false, true }) {
                AppState.Change(AppSettings.Theme, dark ? AppSettings.ThemeDark : AppSettings.ThemeLight);
                AppState.Change(AppSettings.NewSoundEven, dark ? "1" : "0");
                string look = dark ? "dark" : "light";

                // The list of added parts.
                var view = ViewerWindows.Open(catalog, [new ViewerItem(video, "자막 영상.mp4", FileKinds.Of(video), new FileInfo(video).Length)], 0, null)!;
                Place(view, 960, 663);
                Check(await Until(() => view.Status is { Showing: true, Motion: true }, 10000), look + ": the video plays");
                await Until(() => view.Status.PositionMs >= 800, 5000);
                view.Run("partStart", button: true);
                await Until(() => view.Status.PartStartMs != null, 3000);
                await Until(() => view.Status.PositionMs >= (view.Status.PartStartMs ?? 0) + 1500, 5000);
                view.Run("partEnd", button: true);
                await Until(() => view.Status.PartEndMs != null, 3000);
                view.Engine!.PickPartForChecks();
                Check(await Until(() => view.Status.PickedParts.Count == 1, 3000), look + ": a part is added");
                view.Engine!.SetPaused(true);
                view.ShowPickedPartsForChecks(new PixelPoint(view.Position.X + 400, view.Position.Y + 560));
                Check(await Until(() => view.PickedPartsForChecks is { IsVisible: true }, 3000), look + ": the list of added parts opens");
                var list = view.PickedPartsForChecks!;
                await Settle(list, 300);
                var boxes = list.GetVisualDescendants().OfType<CheckBox>().Where(c => c.IsEffectivelyVisible).Select(c => (c.Content?.ToString() ?? "") + (c.IsChecked == true ? " ✓" : "")).ToList();
                Say("      " + look + " list: " + string.Join(", ", boxes));
                Check(boxes.Count == 3, look + ": the list has the three switches (the subtitle one, as subtitles show)");
                Check(boxes.Any(b => b.StartsWith(EditTexts.SoundEven.Now) && b.EndsWith("✓") == dark), look + ": the even-sound switch follows the setting");
                await Snap(list, "making-switches-list-" + look);
                list.Close();

                // A second part, then [하나씩 따로 저장]: a new file for each part (in dark, with the subtitles burned in).
                string[] Made() => new[] { media, ViewerSetup.NewFilesFolderForChecks ?? media }.Distinct().Where(Directory.Exists)
                    .SelectMany(d => Directory.GetFiles(d, "자막 영상_구간*")).ToArray();
                foreach (string old in Made()) File.Delete(old);
                AppState.Change(AppSettings.NewSubtitlesBurn, dark ? "1" : "0");
                view.Engine!.SetPaused(false);
                await Until(() => view.Status.PositionMs >= 2600 && view.Status.PositionMs < 4000, 8000);
                view.Run("partStart", button: true);
                await Until(() => view.Status.PartStartMs != null, 3000);
                await Until(() => view.Status.PositionMs >= (view.Status.PartStartMs ?? 0) + 1200, 5000);
                view.Run("partEnd", button: true);
                await Until(() => view.Status.PartEndMs != null, 3000);
                view.Engine!.PickPartForChecks();
                Check(await Until(() => view.Status.PickedParts.Count == 2, 3000), look + ": a second part is added");
                var parts = view.Status.PickedParts.ToList();
                view.Engine!.SplitPickedParts();
                Check(await Until(() => view.Status.PickedParts.Count == 0, 3000), look + ": the list of added parts is empty after");
                // (With the first settings the making waits until no video is open in the viewer.)
                view.Close();
                bool made = await Until(() => Made().Length == 2 && Made().All(f => new FileInfo(f).Length > 0 && (File.GetAttributes(f) & FileAttributes.Hidden) == 0), 90000);
                await Task.Delay(500);
                var files = Made().OrderBy(f => f, StringComparer.Ordinal).ToArray();
                var lengths = await Task.Run(() => files.Select(f => Ffmpeg.Probe(ffprobe, f)?.DurationMs ?? 0).ToArray());
                Say($"      {look} one by one: " + string.Join(", ", files.Select((f, i) => Path.GetFileName(f) + " " + (lengths[i] / 1000).ToString("F2") + " s")) +
                    " for parts " + string.Join(", ", parts.Select(p => ((p.EndMs - p.StartMs) / 1000).ToString("F2") + " s")));
                Check(made && files.Length == 2 && lengths.Zip(parts).All(x => Math.Abs(x.First - (x.Second.EndMs - x.Second.StartMs)) < 120),
                    look + ": [하나씩 따로 저장] made one file a part, named _구간1 and _구간2, each as long as its part");
                if (dark && files.Length > 0)
                    await Task.Run(() => Ffmpeg.Run(ffmpeg, "-v error -nostdin -y -ss 0.5 -i " + Ffmpeg.Quote(files[0]) + " -frames:v 1 " +
                        Ffmpeg.Quote(Path.Combine(AppContext.BaseDirectory, "out", "making-switches-burned.png")), 60000));
                foreach (string old in Made()) File.Delete(old);
                AppState.Change(AppSettings.NewSubtitlesBurn, "0");
                await Task.Delay(400);

                // The Make a GIF window making an MP4 with its sound.
                var w = await Window("wide.mp4", 2000, 1280, 672);
                w.ChangeForChecks(o => o with { Format = AppSettings.MovingMp4, Sound = true, Play = MovingPlay.Forward });
                await Settle(w, 300);
                w.Shell!.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => c.Content?.ToString() == EditTexts.SoundEven.Now)?.BringIntoView();
                await Settle(w, 300);
                var shown = w.Shell!.GetVisualDescendants().OfType<CheckBox>().Where(c => c.IsEffectivelyVisible).Select(c => c.Content?.ToString() ?? "").ToList();
                var o = w.OptionsForChecks;
                Say($"      {look} gif: format {o.Format}, sound {o.Sound}, play {o.Play}; switches " + string.Join(", ", w.Shell!.GetVisualDescendants().OfType<CheckBox>().Select(c => (c.Content?.ToString() ?? "?") + (c.IsEffectivelyVisible ? "" : " (hidden)"))));
                Check(shown.Contains(EditTexts.SoundEven.Now) && shown.Contains(EditTexts.SoundQuiet.Now), look + ": the GIF window shows both sound switches under the sound");
                await Snap(w, "making-switches-gif-" + look);
                w.ChangeForChecks(o => o with { Sound = false });
                await Settle(w, 150);
                shown = w.Shell!.GetVisualDescendants().OfType<CheckBox>().Where(c => c.IsEffectivelyVisible).Select(c => c.Content?.ToString() ?? "").ToList();
                Check(!shown.Contains(EditTexts.SoundEven.Now), look + ": without the sound they hide");
                await Close(w);
            }
        } finally {
            AppState.Change(AppSettings.Theme, AppSettings.ThemeLight);
            AppState.Change(AppSettings.NewSoundEven, "0");
            await End();
        }
    }
}
