using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static class SubtitleViewCheck {
    public static async Task Run() {
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", Guid.NewGuid().ToString("N"));
        string media = Path.Combine(root, "media"), data = Path.Combine(root, "data");
        string In(string name) => Path.Combine(media, name);
        const string cue = "1\n00:00:00,100 --> 00:00:00,900\nhello\n";
        string other = Path.Combine(root, "linked.srt");
        var date = new DateTime(2020, 2, 4, 0, 0, 0, DateTimeKind.Utc);
        await Task.Run(async () => {
            Directory.CreateDirectory(media);
            string[] samples = TestMedia.RealFolder() is { } folder ? Directory.GetFiles(folder, "*.mp4").OrderBy(f => new FileInfo(f).Length).Take(3).ToArray() : [];
            if (samples.Length == 0) samples = [TestMedia.Videos()[0]];
            File.Copy(samples[0], In("A.mp4"));
            File.Copy(samples[1 % samples.Length], In("B.mp4"));
            File.Copy(samples[2 % samples.Length], In("C.mp4"));
            File.WriteAllText(In("A.ko.srt"), cue);
            File.WriteAllText(In("A.en.srt"), cue);
            File.WriteAllText(In("B (kor).srt"), cue);
            File.WriteAllText(other, cue);
            File.SetCreationTimeUtc(In("A.ko.srt"), date);
            File.SetCreationTimeUtc(In("A.en.srt"), date.AddDays(-1));
            File.SetCreationTimeUtc(In("B (kor).srt"), date.AddDays(1));
            var ledger = new SubtitleLedger(Path.Combine(root, "marks"));
            var output = new SubtitleOut(ledger, _ => In("A.ko.srt"));
            output.Adopt(In("A.ko.srt"));
            await output.SaveAsync(cue.Replace("hello", "new text"), new(false, true, "ko", 1, [(0, 1)]));
            Check(File.GetCreationTimeUtc(In("A.ko.srt")) == date, "continuing subtitles preserves creation time");
            AiAssistant.WriteAllTextAtomic(In("A.ko.srt"), cue);
            Check(File.GetCreationTimeUtc(In("A.ko.srt")) == date, "translation edit preserves creation time");
            var copy = Ffmpeg.Run(TestMedia.Ffmpeg()!, "-v error -i " + Ffmpeg.Quote(In("A.mp4")) + " -i " + Ffmpeg.Quote(other) +
                " -map 0:v:0 -map 1:0 -c copy -t 1 " + Ffmpeg.Quote(In("D.mkv")));
            Check(copy.ExitCode == 0, "created a clip with an embedded track");
        });
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var opened = await MadeUp.Open(data, before: c => MadeCheck.OnlyOwnDrive(c, data));
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => catalog.UseToolsForChecks(TestMedia.Ffmpeg(), TestMedia.Ffprobe()));
        var window = new FolderWindow(catalog, AlbumPlayer.Core.Place.Folder(media));
        var view = window.View;
        async Task Choose(Button button, string field, string label, string? image = null) {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(window);
            var flyout = (Flyout)typeof(FolderWindow).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
            var content = (Control)flyout.Content!;
            if (image != null) await Snap(TopLevel.GetTopLevel(content)!, image);
            var match = content.GetVisualDescendants().OfType<Button>().First(b => b.Content is DockPanel panel &&
                panel.Children.OfType<TextBlock>().Any(t => t.Text == label));
            match.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await MadeUp.Until(() => !view.Busy && !view.CheckingTracks, 15000), label);
        }
        string Names() => string.Join(",", view.Result.Tiles.Select(t => t.Name));
        try {
            window.Show();
            Harness.Place(window, 960, 620);
            Check(await MadeUp.Until(() => view.Result.Originals == 4, 15000), "temporary folder opened");
            window.Tiles.SelectOnly([0, 2]);
            await Choose(window.FormatButton, "formatList", FolderTexts.WithSubtitles.Now, "subview-format");
            Check(view.Result.Originals == 3 && window.Tiles.SelectedCount == 1 && !Names().Contains("C.mp4"), "subtitle filter and selection");
            await Choose(window.SortButton, "sortList", FolderTexts.SortSubtitle.Now);
            Check(Names() == "B.mp4,A.mp4,D.mkv", "newest and undated last " + Names());
            await Settle(window, 300);
            await Snap(window, "subview-album");
            var open = FolderWindow.Opener;
            try {
                var playback = Array.Empty<string>();
                FolderWindow.Opener = (_, items, _, _) => playback = items.Select(x => Path.GetFileName(x.Path)).ToArray();
                window.OpenTileForChecks(view.Result.Tiles[0]);
                Check(playback.SequenceEqual(["B.mp4", "A.mp4", "D.mkv"]), "viewer receives only filtered files in order");
            } finally {
                FolderWindow.Opener = open;
            }
            await Choose(window.SortButton, "sortList", FolderTexts.Direction(SortKind.SubtitleOrder, false).Now, "subview-sort");
            Check(Names() == "A.mp4,B.mp4,D.mkv", "oldest and undated last " + Names());
            await Choose(window.FormatButton, "formatList", FolderTexts.WithSubtitles.Now);
            Check(Names() == "A.mp4,B.mp4,D.mkv,C.mp4", "filter off and no subtitle last " + Names());
            await catalog.AddFolder(media);
            var album = new FolderWindow(catalog, AlbumPlayer.Core.Place.Everything);
            try {
                album.Show();
                Harness.Place(album, 960, 620);
                Check(await MadeUp.Until(() => !album.View.Busy && album.View.Result.Originals == 4, 15000), "second window collection");
                Check(album.View.Query is { Sort: SortKind.SubtitleOrder, Descending: false }, "sort restored");
                album.View.SetQuery(album.View.Query with { SubtitlesOnly = true });
                Check(await MadeUp.Until(() => !album.View.Busy && album.View.Result.Originals == 3, 15000), "filter in collection");
                await Settle(album);
                await Snap(album, "subview-collection");
                album.View.SetQuery(album.View.Query with { SubtitlesOnly = false });
                Check(await MadeUp.Until(() => !album.View.Busy && album.View.Result.Originals == 4, 15000), "clear collection filter");
            } finally {
                album.Close();
            }
            catalog.LinkSubtitle(In("C.mp4"), other);
            Check(await MadeUp.Until(() => view.Result.Tiles.Last().Name == "D.mkv", 10000), "manually linked file");
            await Task.Run(() => File.Delete(In("B (kor).srt")));
            view.Refresh();
            Check(await MadeUp.Until(() => !view.Busy && !view.CheckingTracks && view.Result.Tiles.Last().Name == "B.mp4", 10000), "subtitle deleted");
            await Task.Run(() => File.WriteAllText(In("B.srt"), cue));
            view.Refresh();
            Check(await MadeUp.Until(() => !view.Busy && !view.CheckingTracks && view.Result.Tiles.Last().Name == "D.mkv", 10000), "subtitle added");
            Check(await Task.Run(() => File.ReadAllText(In("A.ko.srt")) == cue && File.ReadAllText(other) == cue), "subtitle contents intact");
        } finally {
            window.Close();
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(root);
        }
    }
}
