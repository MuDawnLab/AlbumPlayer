using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

/// <summary>
/// Making subtitles from a video's sound, from the press to the file. A made-up server on this computer stands for the
/// speech-to-text service and the translation AI: it really listens (it finds the beeps in the sound it is sent), so a
/// line's time in the finished file is right only when every piece was cut at its place. The video is 40 minutes long with
/// a beep every five seconds. No real service is asked for anything.
/// </summary>
public static partial class SubtitleMakeCheck {
    const int Seconds = 2400, Every = 5, Lines = Seconds / Every;
    static Task<bool> Until(Func<bool> done, int ms = 60000) => MadeUp.Until(done, ms);

    static string? Beeps() => TestMedia.Made("beeps-2400.mp4",
        $"-f lavfi -i testsrc2=size=320x180:rate=5:duration={Seconds} -f lavfi -i \"aevalsrc='if(between(mod(t,{Every}),1,2),0.6*sin(2*PI*440*t),0)':s=16000:d={Seconds}\" -c:v h264_mf -hw_encoding 0 -b:v 200k -pix_fmt nv12 -c:a aac -b:a 48k");

    public static async Task Run(bool picturesOnly = false, bool playbackOnly = false) {
        Say("== making subtitles: pieces, translation as they come, names, several videos (a made-up server) ==");
        string? beeps = await Task.Run(Beeps);
        if (beeps == null) { Fail("no test video"); return; }
        if (await NightCheck.Open() is not { } room) return;
        MadeUp.NoDrives(room.Catalog);
        using var server = new Server(room.Ffmpeg);
        string bin = Path.Combine(room.Data, "bin");
        Directory.CreateDirectory(bin);
        SubtitleOut.RecycleForChecks = path => File.Move(path, Path.Combine(bin, Guid.NewGuid().ToString("N")[..6] + " " + Path.GetFileName(path)));
        RateLimits.Scale = 0.2;
        AppState.Change(AppSettings.SttProvider, AppSettings.SttCustom);
        AppState.Change(AppSettings.SttEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiProvider, AppSettings.AiCustom);
        AppState.Change(AppSettings.SubAiEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiModel, "fake-model");
        try {
            if (picturesOnly) { await Pictures(room, beeps); return; }
            Check(AppState.Settings.Get(AppSettings.SubStart) == AppSettings.SubBeginning, "default starts at the beginning");
            AppState.Change(AppSettings.SubStart, AppSettings.SubBeginning);
            await Pressed(room, server, beeps, false);
            AppState.Change(AppSettings.SubStart, AppSettings.SubCurrent);
            await Pressed(room, server, beeps, true);
            AppState.Change(AppSettings.SubStart, AppSettings.SubBeginning);
            if (playbackOnly) return;
            await Protection(room, server, beeps, bin);
            await Names(room, server, beeps, bin);
            await Endings(room, server, beeps);
            await InTimeOrder(room, server, beeps);
            await Stopped(room, server, beeps);
            await Together(room, server, beeps);
            await Pictures(room, beeps);
        } finally {
            RateLimits.Scale = 1;
            SubtitleOut.RecycleForChecks = null;
            await NightCheck.Close(room);
        }
    }

    static int folders;
    static string NewVideo(NightCheck.Room room, string beeps, string name = "영상") {
        string folder = Path.Combine(room.Media, "m" + ++folders);
        Directory.CreateDirectory(folder);
        string video = Path.Combine(folder, name + ".mp4");
        File.Copy(beeps, video);
        return video;
    }
    static string Files(string video) => string.Join(", ", Directory.GetFiles(Path.GetDirectoryName(video)!, "*.srt").Select(Path.GetFileName).Order(StringComparer.Ordinal));

    static SubtitleMakePlan Plan(string video) => SubtitleMakePlan.FromSettings(video, AppState.Settings, AppState.Paths!);

    // Every beep once, at its own time, translated or not.
    static void Whole(string path, bool translated, string what) {
        var cues = File.Exists(path) ? SubtitleFile.Parse(path, File.ReadAllBytes(path))?.Cues.OrderBy(c => c.StartMs).ToList() ?? [] : [];
        int wrong = 0;
        double worst = 0;
        for (int i = 0; i < Math.Min(cues.Count, Lines); i++) {
            double off = Math.Abs(cues[i].StartMs / 1000.0 - (i * Every + 1));
            worst = Math.Max(worst, off);
            if (off > 0.3) wrong++;
        }
        int korean = cues.Count(c => c.Text.StartsWith("한국어", StringComparison.Ordinal));
        Check(cues.Count == Lines && wrong == 0 && korean == (translated ? Lines : 0), $"{what}: {cues.Count} of {Lines} lines, {wrong} at a wrong time (worst {worst:F2} s), {korean} translated");
    }

    static async Task Pressed(NightCheck.Room room, Server server, string beeps, bool current) {
        Say("   one press in the viewer, 20 minutes in");
        string video = NewVideo(room, beeps);
        server.Reset();
        server.PauseSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(video, Path.GetFileName(video), MediaKind.Video, new FileInfo(video).Length)], 0, null)!;
        Place(view, 1280, 672);
        await Until(() => view.Status is { Showing: true, Motion: true, DurationMs: > 0 }, 15000);
        view.Engine!.Seek(1200_000);
        Check(await Until(() => Math.Abs(view.Status.PositionMs - 1200_000) < 5000, 10000), "20 minutes in");
        var before = WindowCount();
        view.Run("aiGenerateSubtitles", button: true);
        await Until(() => room.Catalog.IsMakingSubtitles(video), 3000);
        Check(WindowCount() == before, "no window asks anything");
        view.Run("aiGenerateSubtitles", button: true);
        Check(await Until(() => view.Status.Subtitle != null), "subtitles come on screen");
        string plain = Path.ChangeExtension(video, ".srt");
        var shown = view.Status.Subtitle!;
        Check(PathText.Same(shown.Path, plain) && room.Catalog.IsMakingSubtitles(video), $"while it still goes on ({Path.GetFileName(shown.Path)}, {server.Heard.Count} piece(s) asked for)");
        Check(shown.Cues.Count > 0 && shown.Cues.All(c => c.Text.StartsWith("한국어", StringComparison.Ordinal)), $"only translated lines show ({shown.Cues.Count})");
        double firstAt = shown.Cues.Min(c => c.StartMs) / 1000.0;
        Check(current ? firstAt is > 1180 and < 1215 : Math.Abs(firstAt - 1) < 0.3, $"first subtitle at {firstAt:F0} s (current position: {current})");
        await Settle(view, 400);
        await Snap(view, current ? "submake-viewer-current" : "submake-viewer-first");
        view.Run("subtitlesShow", button: true);
        Check(await Until(() => !view.Status.SubtitlesVisible), "hidden while making");
        server.PauseSecond.TrySetResult();
        Check(await Until(() => !room.Catalog.IsMakingSubtitles(video), 180000), "it ends");
        await Until(() => view.Status.Subtitle?.Cues.Count == Lines, 5000);
        Check(!view.Status.SubtitlesVisible, "later previews and saves respect a manual hide");
        view.Run("aiGenerateSubtitles", button: true);
        Check(await Until(() => view.Status.SubtitlesVisible), "first display enables previously hidden subtitles");
        var sizes = server.Heard.ToList();
        Say("      pieces, seconds of sound: " + string.Join(", ", sizes.Select(s => s.ToString("F0", CultureInfo.InvariantCulture))));
        Check(sizes.Count > 2 && sizes[0] < Plan(video).OpeningSeconds, "first clip ends during a pause");
        Check(Math.Abs(sizes.Sum() - Seconds) < 10, $"nothing is heard twice ({sizes.Sum():F0} s in all)");
        Check(Files(video) == "영상.srt", "left beside the video: " + Files(video));
        Whole(plain, true, "the finished file");
        Check(server.Memos == 0 && server.Reviewed.SequenceEqual(Enumerable.Range(0, Lines)), "all originals and drafts reviewed after translation without delaying the first cue");
        // The current sentence, the earlier lead-in and the start of the video can each open a run without prior context.
        int starts = current ? 3 : 2;
        Check(server.WithContext >= server.Batches - starts, $"prior context accompanies subsequent requests ({server.WithContext}/{server.Batches})");
        Check(view.Status.Subtitle?.Cues.Count == Lines, $"all of it is on screen ({view.Status.Subtitle?.Cues.Count})");
        await Task.Run(() => Check(PathText.Same(FolderListing.SubtitleOnDisk(video) ?? "", plain), "it is found again when the video is opened"));
        view.Close();
        await Until(() => ViewerWindows.Open_.Count == 0, 5000);
    }

    static int WindowCount() => Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime life ? life.Windows.Count : 0;

    public static async Task Watch() {
        if (await NightCheck.Open() is not { } room) return;
        MadeUp.NoDrives(room.Catalog);
        using var server = new Server(room.Ffmpeg);
        AppState.Change(AppSettings.SttProvider, AppSettings.SttCustom);
        AppState.Change(AppSettings.SttEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiProvider, AppSettings.AiCustom);
        AppState.Change(AppSettings.SubAiEndpoint, server.Url);
        AppState.Change(AppSettings.SubAiModel, "fake-model");
        AppState.Change(AppSettings.Theme, AppSettings.ThemeLight);
        AppState.Change(AppSettings.ViewerTheme, AppSettings.ThemeLight);
        string? sample = await Task.Run(() => TestMedia.Made("subwatch-sound.mp4",
            "-f lavfi -i testsrc2=size=640x360:rate=15:duration=13 -f lavfi -i \"aevalsrc='if(between(t,4,5),0,0.6*sin(2*PI*440*t))':s=16000:d=13\" -c:v h264_mf -hw_encoding 0 -b:v 400k -pix_fmt nv12 -c:a aac"));
        if (sample == null) { Fail("no sample"); await NightCheck.Close(room); return; }
        string video = NewVideo(room, sample);
        var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(video, Path.GetFileName(video), MediaKind.Video, new FileInfo(video).Length)], 0, null)!;
        try {
            Place(view, 960, 600);
            if (!Check(await Until(() => view.Status is { Showing: true, Motion: true, DurationMs: > 0 }, 15000), "viewer opened")) return;
            async Task<bool> Displayed(string text) {
                string? actual = null;
                return await Until(() => {
                    view.Engine!.AskForChecks("sub-text", value => Volatile.Write(ref actual, (value as string)?.Trim()));
                    return Volatile.Read(ref actual) == text;
                }, 5000);
            }
            view.Engine!.SetPaused(true);
            view.Engine.Seek(1800);
            Check(await Until(() => view.Status.Paused && Math.Abs(view.Status.PositionMs - 1800) < 100, 5000), "paused inside the first line");
            server.Reset(sttDelay: 100, chatDelay: 100);
            server.Hear = n => n == 1
                ? """{"language":"ja","segments":[{"start":0,"end":4,"text":"こんにちは。"},{"start":4,"end":4.15,"text":"늦었거"}]}"""
                : n > 2 ? """{"language":"ja","segments":[],"text":""}""" : """{"language":"ja","segments":[{"start":0,"end":0.2,"text":"든."},{"start":0.4,"end":2,"text":"はい。"}]}""";
            server.Translate = t => t == "こんにちは。" ? "안녕하세요." : "네.";
            server.PauseSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Run("aiGenerateSubtitles", button: true);
            if (!Check(await Until(() => view.Status.Subtitle?.Cues.FirstOrDefault()?.Text == "안녕하세요."), "first Korean cue in viewer with the next speech request held")) return;
            Check(server.Heard.Count == 1 && server.Heard[0] is > 4 and < 5 && server.Wav && server.Memos == 0 && server.Reviewed.IsEmpty &&
                server.Requested.SequenceEqual(["こんにちは。"]) && room.Catalog.IsMakingSubtitles(video), "first audio slice, no style scan or unresolved ending sent");
            Check(await Displayed("안녕하세요."), "the playback engine renders the first Korean line while the next request is held");
            await Settle(view, 400);
            await Snap(view, "subwatch-first");
            server.Revise = (first, last) => """{"first":0,"last":1,"edits":[{"i":0,"was":"안녕하세요.","t":"안녕하십니까."},{"i":1,"was":"네.","t":"네, 맞아요."}]}""";
            server.PauseSecond.TrySetResult();
            Check(await Until(() => !room.Catalog.IsMakingSubtitles(video)), "job completes");
            Say(File.ReadAllLines(Path.Combine(AppState.Paths!.Root, "subtitle-timing.txt"))[^1]);
            Check(server.Connections < server.Requests, $"{server.Connections} connections for {server.Requests} requests");
            Check(server.Plain, "translation and review JSON use literal text");
            Check(await Until(() => view.Status.Subtitle?.Cues.Count == 3, 5000) &&
                view.Status.Subtitle?.Cues[1].Text == "늦었거든." && server.Requested.SequenceEqual(["こんにちは。", "はい。"]),
                "joined Korean ending stays intact and only Japanese lines are sent");
            await Settle(view, 400);
            Check(view.Status.Subtitle?.Cues.FirstOrDefault()?.Text == "안녕하세요." && await Displayed("안녕하세요.") &&
                File.ReadAllText(Path.ChangeExtension(video, ".srt")).Contains("안녕하십니까."),
                "a correction on disk leaves the current line alone while it is being read");
            view.Engine.Seek(5100);
            Check(await Until(() => view.Status.Subtitle?.Cues.LastOrDefault()?.Text == "네, 맞아요.", 5000) &&
                view.Status.Subtitle?.Cues.FirstOrDefault()?.Text == "안녕하십니까." &&
                view.Status.Subtitle?.Cues[1].Text == "늦었거든." && server.Reviewed.SequenceEqual([0,1]),
                "both corrections appear after leaving the active line, keeping the Korean cue");
            Check(await Displayed("네, 맞아요."), "the playback engine renders the corrected line");
            await Settle(view, 400);
            await Snap(view, "subwatch-complete");
            await Middle(room, server);
        } finally {
            server.PauseSecond?.TrySetResult();
            view.Close();
            await NightCheck.Close(room);
        }
    }

    static async Task Middle(NightCheck.Room room, Server server) {
        var sample = await Task.Run(() => ToneVideo("subwatch-middle.mp4", 0, 30));
        if (sample == null) { Fail("no sample"); return; }
        string video = NewVideo(room, sample);
        server.Reset();
        server.Hear = n => n == 1
            ? """{"language":"ja","segments":[{"start":0,"end":1,"text":"前。"},{"start":3,"end":9,"text":"今。"}]}"""
            : """{"language":"ja","segments":[],"text":""}""";
        server.Translate = t => t == "今。" ? "지금." : "이전.";
        var hold = server.PauseSecond = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(video, Path.GetFileName(video), MediaKind.Video, new FileInfo(video).Length)], 0, null)!;
        try {
            if (!Check(await Until(() => view.Status is { Motion: true, DurationMs: > 0 }, 15000), "middle sample opened")) return;
            view.Engine!.Seek(14000);
            view.Engine.SetPaused(false);
            if (!Check(await Until(() => !view.Status.Paused && view.Status.PositionMs is >= 14000 and < 16000, 5000), "playing in the middle")) return;
            view.Run("aiGenerateSubtitles", button: true);
            string? actual = null;
            Check(await Until(() => {
                view.Engine.AskForChecks("sub-text", value => Volatile.Write(ref actual, (value as string)?.Trim()));
                return Volatile.Read(ref actual) == "지금.";
            }, 5000) && server.Requested.FirstOrDefault() == "今。", "the playing scene is translated and drawn before the earlier cue");
            hold.TrySetResult();
            Check(await Until(() => !room.Catalog.IsMakingSubtitles(video)), "middle job completes");
        } finally { hold.TrySetResult(); view.Close(); }
    }

    static async Task Endings(NightCheck.Room room, Server server, string beeps) {
        Say("   Korean word endings in the source and translation");
        static List<SrtEntry> Read(string? path) => path == null ? [] : SubtitleFile.Parse(path, File.ReadAllBytes(path))!.Cues
            .Select(c => new SrtEntry(c.StartMs, c.EndMs, c.Text)).ToList();
        const string earlier = """{"language":"ko","segments":[{"text":"조금 늦었거","start":1198,"end":1200.04}]}""";
        const string later = """{"language":"ko","segments":[{"text":"든.","start":0,"end":0.2},{"text":"네.","start":0.3,"end":0.7}]}""";
        SrtEntry[] expected = [new(1198000, 1200200, "조금 늦었거든."), new(1200300, 1200700, "네.")];
        var settings = AppState.Settings;
        AppState.Change(AppSettings.SubPieceMode, AppSettings.SubSizeFixed);
        AppState.Change(AppSettings.SttFirstPieceMinutes, "20");
        AppState.Change(AppSettings.SttPieceMinutes, "20");
        AppState.Change(AppSettings.SubChunkLines, "20");
        try {
            foreach (bool reverse in new[] { false, true }) {
                server.Reset();
                server.Hear = n => (n == 1) != reverse ? earlier : later;
                string path = NewVideo(room, beeps);
                var plan = Plan(path) with { StartAtCurrent = reverse, Position = () => 1204, KeepOriginal = true, Translate = SubtitleAiMode.ToEnglish };
                if (!reverse) {
                    server.DeafAfter = 1;
                    var partial = await room.Catalog.MakeSubtitles(plan with { Translate = null });
                    Check(!partial.Ok && Read(partial.Original).Single().EndMs == 1200000, "stopped at the cut, before encoder padding");
                    server.DeafAfter = -1;
                }
                var done = await room.Catalog.MakeSubtitles(plan);
                Check(done.Ok && Read(done.Original).SequenceEqual(expected) && server.Heard.Count == 2,
                    $"one whole word across the cut, {(reverse ? "later piece first" : "after resuming")}: {done.Error}");
                Check(server.Requested.Order().SequenceEqual(expected.Select(e => e.Text).Order()), "the translator was sent the whole word and the separate reply");
            }

            server.Reset();
            string first = string.Join(",", Enumerable.Range(1, 19).Select(n => $"{{\"text\":\"台詞\",\"start\":{n},\"end\":{n + 1}}}"));
            server.Hear = n => n == 1
                ? $$$"""{"language":"ja","segments":[{{{first}}},{"text":"遅れ","start":30,"end":31},{"text":"ました","start":31,"end":31.3},{"text":"遅れ","start":1198,"end":1200}]}"""
                : """{"language":"ja","segments":[{"text":"ました","start":0,"end":0.2},{"text":"はい","start":0.3,"end":0.7}]}""";
            server.Translate = text => text switch { "遅れ" => "조금 늦었거", "ました" => "든.", "はい" => "네.", _ => "대사" };
            var outcome = await room.Catalog.MakeSubtitles(Plan(NewVideo(room, beeps)) with { KeepOriginal = true, PreScan = false });
            var result = Read(outcome.Path);
            Check(outcome.Ok && Read(outcome.Original).Count == 24 && server.Requested.Count == 24
                && result.Count == 22 && result[19] == new SrtEntry(30000, 31300, "조금 늦었거든.")
                && result.Skip(20).SequenceEqual(expected), $"across a translation batch and an audio cut: {result.Count} cues, {outcome.Error}");

            string video = NewVideo(room, beeps);
            string source = Path.ChangeExtension(video, ".ja.srt");
            const string manual = "1\r\n00:00:01,000 --> 00:00:01,090\r\n遅れ\r\n\r\n2\r\n00:00:01,100 --> 00:00:01,180\r\nました\r\n\r\n";
            File.WriteAllText(source, manual);
            var given = await room.Catalog.MakeSubtitles(Plan(video) with { FromOriginal = source });
            Check(given.Ok && File.ReadAllText(source) == manual && server.Heard.Count == 2 &&
                Read(given.Path).SequenceEqual([new SrtEntry(1000, 1090, "조금 늦었거"), new(1100, 1180, "든.")]), "translation alone kept the supplied file and both precise timings");
        } finally {
            server.Reset();
            AppState.Change(AppSettings.SubPieceMode, settings.Get(AppSettings.SubPieceMode));
            foreach (var setting in new[] { AppSettings.SttFirstPieceMinutes, AppSettings.SttPieceMinutes, AppSettings.SubChunkLines })
                AppState.Change(setting, settings.Get(setting).ToString(CultureInfo.InvariantCulture));
        }
    }

    // From the beginning: hearing and translation both go from 0 s in time order, even while the viewer is in the middle.
    static async Task InTimeOrder(NightCheck.Room room, Server server, string beeps) {
        Say("   from the beginning, in time order, while watching the middle");
        var settings = AppState.Settings;
        AppState.Change(AppSettings.SubPieceMode, AppSettings.SubSizeFixed);
        AppState.Change(AppSettings.SttFirstPieceMinutes, "10");
        AppState.Change(AppSettings.SttPieceMinutes, "10");
        AppState.Change(AppSettings.SubChunkLines, "20");
        try {
            server.Reset();
            server.Hear = n => $$"""{"language":"ja","segments":[{"text":"P{{n}}a","start":10,"end":11},{"text":"P{{n}}b","start":300,"end":301}]}""";
            server.Translate = text => "T" + text;
            double watching = 1500;
            string video = NewVideo(room, beeps, "order");
            var plan = Plan(video) with { StartAtCurrent = false, Position = () => Volatile.Read(ref watching), KeepOriginal = true,
                Translate = SubtitleAiMode.ToEnglish, PreScan = false };
            var making = room.Catalog.MakeSubtitles(plan);
            await Until(() => server.Heard.Count >= 2, 60000);
            Volatile.Write(ref watching, 2100);
            var done = await making;
            var heard = SubtitleFile.Parse(done.Original!, File.ReadAllBytes(done.Original!))!.Cues.OrderBy(c => c.StartMs).Select(c => c.Text).ToArray();
            var asked = server.Requested.ToArray();
            static int Piece(string text) => int.Parse(text.AsSpan(1, text.Length - 2), CultureInfo.InvariantCulture);
            Check(done.Ok && heard.Length == 8 && heard.Select(Piece).SequenceEqual([1, 1, 2, 2, 3, 3, 4, 4]),
                $"heard from 0 s in order: {string.Join(" ", heard)} {done.Error}");
            Check(asked.Length == 8 && asked.Select(Piece).Zip(asked.Select(Piece).Skip(1)).All(p => p.First <= p.Second),
                $"translated in time order: {string.Join(" ", asked)}");
        } finally {
            server.Reset();
            AppState.Change(AppSettings.SubPieceMode, settings.Get(AppSettings.SubPieceMode));
            foreach (var setting in new[] { AppSettings.SttFirstPieceMinutes, AppSettings.SttPieceMinutes, AppSettings.SubChunkLines })
                AppState.Change(setting, settings.Get(setting).ToString(CultureInfo.InvariantCulture));
        }
    }

    static async Task Protection(NightCheck.Room room, Server server, string beeps, string bin) {
        server.Reset();
        string video = NewVideo(room, beeps, "protect");
        string plain = Path.ChangeExtension(video, ".srt"), prior = Path.ChangeExtension(video, null) + " (kor).srt";
        string working = Path.ChangeExtension(video, null) + " (kor 2).srt";
        var ledger = room.Catalog.SubtitlesMade;
        string source = SubtitleSplitter.BuildSrt([new(1000, 2000, "日本語です"), new(124000, 125000, "次です")]);
        string old = SubtitleSplitter.BuildSrt([new(1000, 2000, "기존 번역")]);
        File.WriteAllText(plain, source);
        File.WriteAllText(prior, old);
        int before = Directory.GetFiles(bin).Length;
        var plan = Plan(video) with { Review = false, PreScan = false, NextMinutes = 1 };
        var parsed = SubtitleFile.Parse(plain, File.ReadAllBytes(plain))!;
        await Task.Run(() => {
            ledger.Put(SubtitleLedger.HashOfFile(prior), new(false, true, "ko", Seconds, [(0, Seconds)], SubtitleMark.Key(video)));
            string other = Path.ChangeExtension(video, ".mkv");
            File.Copy(video, other);
            Check(SubtitleMaking.Finished(plan with { VideoPath = other }, ledger, null, default) == null, "different extension with same duration");
            Check(SubtitleMaking.WithShown(plan, parsed, ledger, Seconds).FromOriginal == plain, "shown original chosen for translation");
            parsed.Extracted = true;
            Check(SubtitleMaking.WithShown(plan, parsed, ledger, Seconds).FromOriginal == null, "temporary track ignored");
            parsed.Extracted = false;
        });
        using var stop = new CancellationTokenSource();
        var remake = plan with { FromOriginal = plain, ReuseFinished = false };
        var part = await room.Catalog.MakeSubtitles(remake with { OnShow = _ => stop.Cancel() }, stop.Token);
        bool Safe() => File.ReadAllText(plain) == source && File.ReadAllText(prior) == old && Directory.GetFiles(bin).Length == before;
        Check(part.Cancelled && part.Path == working && Safe(), "cancel after first save leaves the finished file and the original in place");
        server.Reset();
        var partial = SubtitleFile.Parse(working, File.ReadAllBytes(working))!;
        var resumed = await Task.Run(() => SubtitleMaking.WithShown(plan, partial, ledger, Seconds));
        Check(resumed.FromOriginal == plain, "the partial translation leads back to the supplied original");
        var done = await room.Catalog.MakeSubtitles(resumed);
        Check(done.Ok && done.Path == prior && File.ReadAllText(plain) == source && File.ReadAllText(prior) != old &&
            Directory.GetFiles(bin).Length == before + 1 && !File.Exists(working) && server.Requested.SequenceEqual(["次です"]),
            "resume the working file, then recycle only the old translation: " + done.Error);
        old = File.ReadAllText(prior);
        before++;
        Directory.CreateDirectory(working);
        var failed = await room.Catalog.MakeSubtitles(remake);
        Check(!failed.Ok && Safe(), "a blocked output path leaves the finished file intact");
        Directory.Delete(working);
        server.Reset();
        var manual = room.Catalog.TranslateSubtitles(parsed, SubtitleAiMode.ToKorean);
        AppState.Change(AppSettings.SubAiModel, "fake-model-mini");
        var result = await manual;
        AppState.Change(AppSettings.SubAiModel, "fake-model");
        Check(result.Ok && server.LastModel == "fake-model", "translation keeps the model selected when pressed");

        server.Reset();
        string timed = NewVideo(room, beeps, "preview");
        string given = Path.ChangeExtension(timed, ".ja.srt");
        File.WriteAllText(given, SubtitleSplitter.BuildSrt(Enumerable.Range(0, 21)
            .Select(i => new SrtEntry(i * 1000, i * 1000 + 900, $"台詞です{i}")).ToList()));
        var previews = new ConcurrentQueue<int>();
        var release = server.PauseTranslation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int previous = AppState.Settings.Get(AppSettings.SubChunkLines);
        AppState.Change(AppSettings.SubChunkLines, "20");
        var frozen = Plan(timed) with { FromOriginal = given, PreScan = false, Review = false,
            Preview = file => previews.Enqueue(file.Cues.Count), OnShow = _ => previews.Enqueue(-1) };
        AppState.Change(AppSettings.SubChunkLines, previous.ToString(CultureInfo.InvariantCulture));
        var translating = room.Catalog.MakeSubtitles(frozen);
        try {
            Check(await Until(() => translating.IsCompleted || server.Batches == 2 && previews.Contains(20)) &&
                !translating.IsCompleted && previews.FirstOrDefault() == 1 && previews.LastOrDefault() == 20,
                "first cue and remaining cues shown while the next batch is held");
        } finally { release.TrySetResult(); }
        Check((await translating).Ok && previews.LastOrDefault() == -1, "the saved file follows the last preview");

        server.Reset();
        server.MissingAfter = 1;
        string another = NewVideo(room, beeps, "missing");
        var missing = await room.Catalog.MakeSubtitles(frozen with { VideoPath = another, Preview = null, OnShow = null });
        Check(!missing.Ok && missing.Issue == AiServiceIssue.Model && missing.Error.Contains("fake-model") &&
            server.Batches == 1 && server.MissingReplies == 1 && missing.Original == given && File.Exists(given) &&
            missing.Path != null && File.ReadAllText(missing.Path).Contains("한국어 대사"),
            "missing model stops after one refusal and keeps the source and translated lines · " + missing.Error);
        server.Reset();
        var screen = NewVideo(room, beeps, "shown");
        var sub = Path.ChangeExtension(screen, ".srt");
        AppState.Change(AppSettings.SttProvider, AppSettings.SttOff);
        var viewer = ViewerWindows.Open(room.Catalog, [new ViewerItem(screen, Path.GetFileName(screen), MediaKind.Video, new FileInfo(screen).Length)], 0, null)!;
        try {
            Place(viewer, 960, 600);
            if (!Check(await Until(() => viewer.Status is { Showing: true, Motion: true, DurationMs: > 0 } && viewer.Engine != null),
                "video ready before opening the source")) return;
            // Keep automatic discovery from racing the explicit load of the same file.
            File.WriteAllText(sub, source);
            viewer.Engine!.OpenSubtitle(sub);
            if (!Check(await Until(() => viewer.Status.Subtitle?.Path == sub), "source open in viewer")) return;
            var words = new List<string>();
            SubtitleMakeOutcome? outcome = null;
            viewer.StartMakeSubtitles(said: words.Add, ended: o => outcome = o);
            Check(await Until(() => outcome != null && viewer.Status.Subtitle?.Path == outcome.Path) &&
                outcome is { Ok: true, Translated: true } && server.Asked == 0 && server.Requested.Count == 2 &&
                words.Any(s => s.Contains(AiConnectTexts.SttChooseButton.Now)) && File.ReadAllText(sub) == source,
                $"translate the open file with speech disabled and keep the original · {outcome?.Error} {words.FirstOrDefault()} ({server.Requested.Count})");
        } finally {
            viewer.Close();
            AppState.Change(AppSettings.SttProvider, AppSettings.SttCustom);
        }
    }

    static async Task Names(NightCheck.Room room, Server server, string beeps, string bin) {
        Say("   the files' names");
        server.Reset();
        string kept = NewVideo(room, beeps);
        AppState.Change(AppSettings.SubKeepOriginal, "1");
        var a = await room.Catalog.MakeSubtitles(Plan(kept));
        AppState.Change(AppSettings.SubKeepOriginal, "0");
        Check(a.Ok && Files(kept) == "영상 (jap).srt, 영상.srt", "keeping the original: " + Files(kept) + a.Error);
        Whole(Path.Combine(Path.GetDirectoryName(kept)!, "영상 (jap).srt"), false, "the original");

        // Made again: the old translation, the program's own, goes to the bin; the kept original is taken over.
        int heard = server.Heard.Count, binned = Directory.GetFiles(bin).Length;
        int requests = server.Batches;
        string? shown = null;
        var reused = await room.Catalog.MakeSubtitles(Plan(kept) with { OnShow = p => shown = p });
        Check(reused.Ok && reused.Path == a.Path && shown == a.Path && reused.Note.Contains(AiConnectTexts.SttChooseButton.Now) &&
            server.Batches == requests && server.Heard.Count == heard && Directory.GetFiles(bin).Length == binned, "finished translation shown without requests");
        var again = await room.Catalog.MakeSubtitles(Plan(kept) with { ReuseFinished = false });
        Check(again.Ok && Files(kept) == "영상.srt" && server.Heard.Count == heard, $"made again: {Files(kept)}, {server.Heard.Count - heard} pieces heard again, {Directory.GetFiles(bin).Length - binned} file(s) to the bin {again.Error}");
        Check(Directory.GetFiles(bin).Length - binned == 2, "the old translation and the original taken over went to the bin, not away for good");

        // A file of the person's is there.
        string own = NewVideo(room, beeps), text = "1\r\n00:00:01,000 --> 00:00:02,000\r\nmine\r\n";
        File.WriteAllText(Path.ChangeExtension(own, ".srt"), text);
        var b = await room.Catalog.MakeSubtitles(Plan(own));
        Check(b.Ok && Files(own) == "영상 (kor).srt, 영상.srt" && File.ReadAllText(Path.ChangeExtension(own, ".srt")) == text, "a file of the person's stays: " + Files(own));
        Check(b.Note == AiConnectTexts.MakeKeptYours.Format("영상 (kor).srt"), "and one line says so: " + b.Note);

        // No translation wanted.
        string raw = NewVideo(room, beeps);
        AppState.Change(AppSettings.SubAfterMake, AppSettings.SubAfterNone);
        var c = await room.Catalog.MakeSubtitles(Plan(raw));
        AppState.Change(AppSettings.SubAfterMake, AppSettings.SubAfterAuto);
        Check(c.Ok && Files(raw) == "영상.srt", "without translation: " + Files(raw) + c.Error);
        Whole(Path.ChangeExtension(raw, ".srt"), false, "it");
        // Then wanted after all: only translated.
        heard = server.Heard.Count;
        var d = await room.Catalog.MakeSubtitles(Plan(raw));
        Check(d.Ok && server.Heard.Count == heard && Files(raw) == "영상.srt", $"translated later, nothing heard again: {Files(raw)} {d.Error}");
        Whole(Path.ChangeExtension(raw, ".srt"), true, "it");

        // Korean speech is not translated into Korean.
        server.Korean = true;
        string korean = NewVideo(room, beeps);
        int batches = server.Batches;
        var e = await room.Catalog.MakeSubtitles(Plan(korean));
        server.Korean = false;
        Check(e.Ok && server.Batches == batches && Files(korean) == "영상.srt" && e.Note == AiConnectTexts.MakeSkipTranslate.Now, "Korean speech: " + Files(korean) + " · " + e.Note + e.Error);

        server.Reset();
        string mixed = NewVideo(room, beeps);
        var languages = new ConcurrentQueue<string>();
        var previews = new ConcurrentQueue<string>();
        server.Hear = n => n == 1
            ? """{"language":"ko","segments":[{"start":1,"end":2,"text":"여기는 한국입니다."},{"start":5,"end":6,"text":"Alex"}]}"""
            : """{"language":"ja","segments":[{"start":1,"end":2,"text":"こんにちは。"},{"start":5,"end":6,"text":"그대로 둡니다."}]}""";
        var mixedPlan = Plan(mixed) with {
            Adaptive = false, FirstMinutes = 20, NextMinutes = 20, KeepOriginal = true,
            Preview = file => previews.Enqueue(file.Cues[0].Text),
            Transcribe = (cfg, file, stop) => {
                languages.Enqueue(cfg.Language);
                return SttClient.TranscribeAsync(cfg, file, stop);
            }
        };
        var both = await room.Catalog.MakeSubtitles(mixedPlan);
        Check(both.Ok && languages.SequenceEqual(["", ""]) && server.Requested.SequenceEqual(["こんにちは。"]) &&
            server.LastSource?.Contains("한국입니다") == false && previews.TryPeek(out var preview) && preview == "여기는 한국입니다." &&
            SubtitleFile.Parse(both.Path!, File.ReadAllBytes(both.Path!))!.Cues.Select(c => c.Text)
                .SequenceEqual(["여기는 한국입니다.", "Alex", "한국어 대사", "그대로 둡니다."]),
            $"automatic language on both clips, only Japanese translated: {both.Error} {server.LastSource}");
        server.Reset();
        var replay = await room.Catalog.MakeSubtitles(mixedPlan with { ReuseFinished = false });
        Check(replay.Ok && server.Asked == 0 && server.Requested.SequenceEqual(["こんにちは。"]), "reused mixed original");
        server.Reset();
        var supplied = await room.Catalog.MakeSubtitles(Plan(NewVideo(room, beeps)) with { FromOriginal = both.Original });
        Check(supplied.Ok && server.Asked == 0 && server.Requested.SequenceEqual(["こんにちは。"]), "supplied mixed original");
        server.Reset();

        // Another language's file beside it is translated without hearing anything; the source stays.
        string given = NewVideo(room, beeps), source = Path.Combine(Path.GetDirectoryName(given)!, "영상.en.srt");
        File.WriteAllText(source, text);
        var f = await room.Catalog.MakeSubtitles(Plan(given) with { FromOriginal = source });
        Check(f.Ok && Files(given) == "영상.en.srt, 영상.srt", "from a file that was there: " + Files(given) + f.Error);
    }

    static async Task Stopped(NightCheck.Room room, Server server, string beeps) {
        Say("   stopped halfway");
        server.Reset();
        string video = NewVideo(room, beeps);
        server.NoMoneyAfter = 2;
        var a = await room.Catalog.MakeSubtitles(Plan(video));
        Check(!a.Ok && a.Error.Length > 0 && Files(video) == "영상 (jap).srt, 영상.srt", $"the AI's balance ran out: {Files(video)} · {a.Error}");
        Check(a.Issue == AiServiceIssue.Credit && server.Batches == 2 &&
            await Task.Run(() => room.Catalog.SubtitlesMade.Of(a.Original!) is { Whole: false, Original: true }),
            "credit failure stops speech and preserves partial coverage");
        server.NoMoneyAfter = -1;
        var b = await room.Catalog.MakeSubtitles(Plan(video));
        Check(b.Ok && Math.Abs(server.Heard.Sum() - Seconds) < 10 && server.Requested.Count == Lines &&
            Files(video) == "영상.srt", $"resume pending speech and translations only ({Files(video)}) {b.Error}");
        Whole(Path.ChangeExtension(video, ".srt"), true, "it");

        // Hearing fails after the first piece, then goes on from there.
        string half = NewVideo(room, beeps);
        server.Reset();
        server.DeafAfter = 1;
        var c = await room.Catalog.MakeSubtitles(Plan(half));
        double first = server.Heard.Sum();
        Check(!c.Ok && Files(half) == "영상 (jap).srt, 영상.srt", $"speech recognition refused: {Files(half)} · {c.Error}");
        server.DeafAfter = -1;
        var d = await room.Catalog.MakeSubtitles(Plan(half));
        Check(d.Ok && Math.Abs(server.Heard.Sum() - Seconds) < 10 && Files(half) == "영상.srt", $"pressed again: {first:F0} s were there, {server.Heard.Sum() - first:F0} s more heard, {Files(half)} {d.Error}");
        Whole(Path.ChangeExtension(half, ".srt"), true, "it");

        // Taken off the line while it runs.
        string off = NewVideo(room, beeps);
        server.Reset(sttDelay: 700, chatDelay: 300);
        var going = room.Catalog.MakeSubtitles(Plan(off));
        await Until(() => server.Batches >= 2);
        var entry = room.Catalog.Line.Snapshot().First();
        room.Catalog.Jobs.Cancel(entry.Id);
        var e = await going;
        Check(e.Cancelled && Files(off).Contains("(jap)"), "taken off: what was heard stays: " + Files(off));
        Check(room.Catalog.Line.Snapshot().Count == 0 && !room.Catalog.IsMakingSubtitles(off), "the line is empty");

        // Paused with the others, and on again.
        string paused = NewVideo(room, beeps);
        server.Reset(sttDelay: 500, chatDelay: 200);
        var waits = room.Catalog.MakeSubtitles(Plan(paused));
        await Until(() => server.Batches >= 1);
        room.Catalog.Line.HoldAll();
        await Task.Delay(1500);
        int at = server.Batches, pieces = server.Asked;
        await Task.Delay(1500);
        Check(server.Batches == at && server.Asked == pieces, "[stop all] holds it: nothing more is sent");
        room.Catalog.Line.StartAll();
        var held = room.Catalog.Line.Snapshot().Single(x => x.Beside);
        Check(room.Catalog.Line.StoppedFor(held), "starting local work leaves paused service requests alone");
        room.Catalog.Line.ResumeExternal(held.Id);
        var f = await waits;
        Check(f.Ok && Files(paused) == "영상.srt", "and it goes on: " + Files(paused) + f.Error);

        // Too many requests: it waits as long as it is told and sends the same piece again.
        string busy = NewVideo(room, beeps);
        server.Reset();
        server.BusyTimes = 2;
        server.ChatBusyTimes = 2;
        var says = new ConcurrentQueue<string>();
        var g = await room.Catalog.MakeSubtitles(Plan(busy) with { OnProgress = says.Enqueue });
        Check(g.Ok && server.BusyTimes == 0 && server.ChatBusyTimes == 0, "429 from both: sent again " + g.Error);
        Check(says.Any(s => s.Contains("한도")), "and says so: " + says.FirstOrDefault(s => s.Contains("한도")));
        Whole(Path.ChangeExtension(busy, ".srt"), true, "it");
    }

    static async Task Together(NightCheck.Room room, Server server, string beeps) {
        Say("   several videos at once");
        AppState.Change(AppSettings.SubAtOnce, "2");
        server.Reset(sttDelay: 200, chatDelay: 2500);
        var videos = Enumerable.Range(0, 3).Select(i => NewVideo(room, beeps, "영상" + i)).ToList();
        var all = videos.Select(v => room.Catalog.MakeSubtitles(Plan(v))).ToList();
        await Until(() => server.Batches >= 1);
        if (QueueWindow.Show(room.Catalog, null, true) is { } queue) {
            Place(queue, 900, 420);
            await Settle(queue, 600);
            await Snap(queue, "submake-queue");
            queue.Close();
        } else Fail("no queue window");
        int most = 0;
        while (!all.All(t => t.IsCompleted)) {
            most = Math.Max(most, room.Catalog.Line.Snapshot().Count(e => e.Running));
            await Task.Delay(30);
        }
        Check(all.All(t => t.Result.Ok), "all three are made: " + string.Join(" / ", all.Select(t => t.Result.Error)));
        foreach (string v in videos) Whole(Path.ChangeExtension(v, ".srt"), true, Path.GetFileName(v));
        Check(most == 2, $"two at a time, as set ({most})");
        Check(server.MostHearing == 1, $"a server on this computer gets one piece at a time ({server.MostHearing})");
        Check(server.MostTranslating >= 2, $"translated side by side ({server.MostTranslating})");
        AppState.Change(AppSettings.SubAtOnce, "3");
    }


    static async Task Pictures(NightCheck.Room room, string beeps) {
        Say("   the windows");
        await EndingPictures(room);
        string video = NewVideo(room, beeps, "여름 휴가 브이로그 2편");
        foreach (bool korean in new[] { true, false }) {
            string tag = korean ? "ko" : "en";
            AppState.Change(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish);
            var dialog = new SubtitleGenDialog(Plan(video));
            dialog.Show();
            await Settle(dialog, 400);
            await Snap(dialog, "submake-choose-" + tag);
            foreach (var fold in dialog.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && (b.Content as string ?? "").StartsWith(AiConnectTexts.SttDialogChangeModel.Now, StringComparison.Ordinal)).ToList())
                fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            foreach (var load in dialog.GetVisualDescendants().OfType<Button>().Where(b => b.Content as string == AiConnectTexts.LoadModels.Now).ToList())
                load.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle(dialog, 800);
            await Snap(dialog, "submake-choose-models-" + tag);
            dialog.Close();

            var options = new OptionsWindow();
            Place(options, 960, 672);
            options.Show();
            await Settle(options, 400);
            options.Go("ai.make", null);
            await Settle(options, 300);
            await Snap(options, "submake-options-" + tag);
            var more = options.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => ToolTip.GetTip(b) as string == AiConnectTexts.MakeFoldOpen.Now && b.IsEffectivelyVisible);
            if (Check(more != null, tag + ": the fold with the numbers is there")) {
                more!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Settle(options, 200);
                foreach (var scroll in options.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.Extent.Height > s.Viewport.Height)) scroll.ScrollToEnd();
                await Settle(options, 200);
                await Snap(options, "submake-options-more-" + tag);
            }
            options.Go("ai.stt", null);
            await Settle(options);
            var details = options.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => ToolTip.GetTip(b) as string == AiConnectTexts.SttStep4FoldOpen.Now && b.IsEffectivelyVisible);
            if (Check(details != null, tag + ": line splitting details are available")) {
                details!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Settle(options);
                foreach (var scroll in options.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.Extent.Height > s.Viewport.Height)) scroll.ScrollToEnd();
                await Settle(options);
                await Snap(options, "submake-split-" + tag);
                var chars = options.GetVisualDescendants().OfType<Border>().FirstOrDefault(b =>
                    b.IsEffectivelyVisible && b.Tag as string == AppSettings.SttMaxChars.Key);
                if (Check(chars != null, tag + ": character setting shown")) {
                    chars!.BringIntoView();
                    await Settle(options);
                    await Snap(options, "submake-characters-" + tag);
                }
            }
            options.Close();
        }
        AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);

        // The subtitle window with nothing in it, and the right-click controls.
        var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(video, Path.GetFileName(video), MediaKind.Video, new FileInfo(video).Length)], 0, null)!;
        Place(view, 1100, 620);
        await Until(() => view.Status is { Showing: true, Motion: true }, 15000);
        view.Run("openSubtitles", button: true);
        await Until(() => view.ExplorerForChecks?.IsVisible == true, 3000);
        if (view.ExplorerForChecks is { IsVisible: true, Owner: null, ShowInTaskbar: true } explorer) {
            await Settle(explorer, 400);
            await Snap(explorer, "submake-explorer");
            explorer.Close();
        } else Fail($"subtitle window visible={view.ExplorerForChecks?.IsVisible}, owner={view.ExplorerForChecks?.Owner?.GetType().Name}, taskbar={view.ExplorerForChecks?.ShowInTaskbar}, viewer={view.IsVisible}");
        view.Close();
        await Until(() => ViewerWindows.Open_.Count == 0, 5000);
    }

    static async Task EndingPictures(NightCheck.Room room) {
        var sample = Environment.GetEnvironmentVariable("GANJIK_REAL") is { Length: > 0 } folder
            ? Path.Combine(folder, "sample.mp4") : null;
        string? clip = File.Exists(sample) ? sample : await Task.Run(() => TestMedia.Video("clip-small-20.mp4", 1280, 720, 30, 20));
        if (clip == null) { Fail("no video for subtitle timing"); return; }
        string video = NewVideo(room, clip, "여행");
        var lines = SubtitleSplitter.SplitChunk(new SttChunkResult(
            [new("조금", 1, 2), new("늦었거", 2, 5.5), new("든.", 5.5, 5.9), new("네.", 6, 6.3)], [], "조금 늦었거든. 네."),
            0, SttSplitOptions.From(AppState.Settings));
        string srt = SubtitleSplitter.BuildSrt(lines);
        Say("      " + srt.Replace("\r\n", " "));
        await Task.Run(() => File.WriteAllText(Path.ChangeExtension(video, ".srt"), srt));
        string home = Path.GetDirectoryName(video)!;
        room.Catalog.Open(home, WorkRank.OnScreen, fresh: true);
        await Until(() => room.Catalog.Listings.Find(home) is { Subtitles.Count: > 0 }, 5000);
        var view = ViewerWindows.Open(room.Catalog, [new ViewerItem(video, "여행.mp4", MediaKind.Video, new FileInfo(video).Length)], 0, null)!;
        Place(view, 960, 615);
        Check(await Until(() => view.Status is { Showing: true, Motion: true, Subtitle: not null }, 10000), "reopened the saved subtitles");
        view.Engine!.SetPaused(true);
        view.Engine.Seek(5700);
        Check(await Until(() => view.Status is { Paused: true, PositionMs: >= 5500 and < 5900 }, 5000), "paused at the ending");
        await Settle(view);
        // A hidden window's desktop bitmap can still hold the first frame. Read the displayed player frame.
        await ViewerChecks.Save(view, "submake-ending");
        var visible = view.Status.Subtitle?.Cues.SingleOrDefault(c => c.StartMs <= 5700 && c.EndMs > 5700)?.Text;
        Check(visible?.EndsWith("늦었거든.", StringComparison.Ordinal) == true, "viewer at the ending: " + visible);
        view.Run("openSubtitles", button: true);
        await Until(() => view.ExplorerForChecks is { IsVisible: true, RowCountForChecks: > 0 }, 5000);
        if (view.ExplorerForChecks is { } explorer) {
            Place(explorer, 650, 400);
            await Settle(explorer, 250);
            Check(explorer.RowCountForChecks == lines.Count, "the explorer has the same number of cues");
            await Snap(explorer, "submake-ending-explorer");
            explorer.Close();
        } else Fail("no subtitle explorer");
        view.Close();
        await Until(() => ViewerWindows.Open_.Count == 0, 5000);
    }

    /// <summary>Speech to text and a translation AI, both made up. What it hears are the beeps of the sound it is sent.</summary>
    internal sealed class Server : IDisposable {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly string ffmpeg;
        readonly Lock gate = new();
        public string Url { get; }
        public List<double> Heard { get; } = new();
        public int MissingAfter = -1, MissingReplies;
        public int Batches, Memos, WithMemo, WithContext, MostHearing, MostTranslating, Asked;
        public int NoMoneyAfter = -1, DeafAfter = -1, BusyTimes, ChatBusyTimes;
        public bool Korean, Wav, Plain = true;
        public bool DropStream, OmitMiddle;
        public string? RejectLine;
        public TaskCompletionSource? HoldStream;
        public int Connections, Requests;
        readonly ConcurrentDictionary<TcpClient, byte> clients = new();
        public Func<int, string>? Hear;
        public Func<string, string>? Translate;
        public string? MemoResponse;
        public TaskCompletionSource? PauseSecond, PauseTranslation;
        public Func<int, int, string>? Revise;
        public bool RejectReview;
        public ConcurrentQueue<int> Reviewed { get; } = new();
        public string? LastModel, LastSource;
        public int MemoLines;
        public ConcurrentQueue<string> Requested { get; } = new();
        public string? PlanReply;
        public bool RejectModelList;
        public string? LastPlan;
        int hearing, translating, sttDelay, chatDelay, sinceReset;

        public Server(string ffmpeg) {
            this.ffmpeg = ffmpeg;
            listener.Start();
            Url = $"http://{listener.LocalEndpoint}/v1";
            _ = Task.Run(async () => {
                while (true) {
                    TcpClient client;
                    try { client = await listener.AcceptTcpClientAsync(); }
                    catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException) { return; }
                    Interlocked.Increment(ref Connections);
                    clients.TryAdd(client, 0);
                    _ = Task.Run(() => Serve(client));
                }
            });
        }

        // The local clients send requests with a known length. Keep idle connections open until the client or server shuts down.
        async Task Serve(TcpClient client) {
            using (client) try {
                using var stream = client.GetStream();
                byte[] first = new byte[1];
                while (await stream.ReadAsync(first) != 0) {
                    using var header = new MemoryStream();
                    header.WriteByte(first[0]);
                    int end = 0;
                    while (end != 0x0d0a0d0a && header.Length < 16384) {
                        int b = stream.ReadByte();
                        if (b < 0) return;
                        header.WriteByte((byte)b);
                        end = (end << 8) | b;
                    }
                    if (end != 0x0d0a0d0a) return;
                    var lines = Encoding.ASCII.GetString(header.ToArray()).Split("\r\n");
                    string? length = lines.FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                    int size = length == null ? 0 : int.Parse(length[15..], CultureInfo.InvariantCulture);
                    if (size < 0 || size > 64 * 1024 * 1024) return;
                    byte[] body = new byte[size];
                    await stream.ReadExactlyAsync(body);
                    Interlocked.Increment(ref Requests);
                    await Answer(stream, lines[0].Split(' ')[1].Split('?')[0], body);
                }
            } catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (Exception problem) { Say("      (server: " + problem.Message + ")"); }
        }

        public void Reset(int sttDelay = 0, int chatDelay = 0) {
            lock (gate) {
                Heard.Clear();
                HoldStream = null;
                DropStream = OmitMiddle = false;
                RejectLine = null;
                Wav = false;
                Hear = null;
                Translate = null;
                MemoResponse = LastModel = LastSource = null;
                MemoLines = 0;
                Requested.Clear();
                PauseSecond = PauseTranslation = null;
                Reviewed.Clear();
                Revise = null;
                RejectReview = false;
                Batches = Memos = WithMemo = WithContext = MostHearing = MostTranslating = Asked = sinceReset = BusyTimes = ChatBusyTimes = 0;
                MissingAfter = NoMoneyAfter = DeafAfter = -1;
                MissingReplies = 0;
            }
            (this.sttDelay, this.chatDelay) = (sttDelay, chatDelay);
        }

        async Task Answer(NetworkStream ctx, string path, byte[] body) {
            if (path.EndsWith("/models", StringComparison.Ordinal)) {
                if (RejectModelList) Reply(ctx, 401, "{\"error\":{\"message\":\"test-denied\"}}");
                else Reply(ctx, 200, "{\"data\":[{\"id\":\"fake-model\"},{\"id\":\"fake-model-large\"},{\"id\":\"fake-model-mini\"}]}");
                return;
            }
            if (path.EndsWith("/audio/transcriptions", StringComparison.Ordinal)) {
                lock (gate) {
                    Asked++;
                    if (BusyTimes > 0) { BusyTimes--; Busy(ctx); return; }
                    if (DeafAfter >= 0 && Heard.Count >= DeafAfter) { Reply(ctx, 401, "{\"error\":{\"message\":\"bad key\"}}"); return; }
                    MostHearing = Math.Max(MostHearing, ++hearing);
                }
                try {
                    var (seconds, beeps) = Listen(body);
                    if (Heard.Count == 1 && PauseSecond != null) await PauseSecond.Task;
                    await Task.Delay(sttDelay);
                    lock (gate) Heard.Add(seconds);
                    if (Hear != null) { Reply(ctx, 200, Hear(Heard.Count)); return; }
                    var inv = CultureInfo.InvariantCulture;
                    string line = Korean ? "안녕하세요 여기는 한국입니다" : "これは日本語の台詞です";
                    Reply(ctx, 200, "{\"language\":\"" + (Korean ? "korean" : "japanese") + "\",\"text\":\"x\",\"segments\":[" + string.Join(",", beeps.Select(b =>
                        $"{{\"start\":{b.ToString("F2", inv)},\"end\":{(b + 1).ToString("F2", inv)},\"text\":\"{line}\"}}")) + "]}");
                } finally { lock (gate) hearing--; }
                return;
            }
            using var doc = JsonDocument.Parse(body);
            LastModel = doc.RootElement.GetProperty("model").GetString();
            string system = "", user = "";
            foreach (var m in doc.RootElement.GetProperty("messages").EnumerateArray()) {
                string content = m.GetProperty("content").ToString();
                if (m.GetProperty("role").GetString() == "system") system = content; else user = content;
            }
            if (user.Contains("\\u", StringComparison.Ordinal)) Plain = false;
            if (system.StartsWith("Summarize the video dialogue", StringComparison.Ordinal)) {
                Said(ctx, user == "안녕하세요" ? "인사" : "");
                return;
            }
            if (system.Contains("AlbumPlayer task planner", StringComparison.Ordinal)) {
                LastPlan = system + "\n" + user;
                Said(ctx, PlanReply ?? "{}");
                return;
            }
            if (system.StartsWith("Subtitle continuity notes.", StringComparison.Ordinal)) {
                Said(ctx, """{"notes":"두 사람이 존댓말로 대화합니다."}""");
                return;
            }
            if (system.StartsWith("Subtitle continuity review.", StringComparison.Ordinal)) {
                if (RejectReview) { Reply(ctx, 402, "{\"error\":{\"message\":\"Insufficient Balance\"}}"); return; }
                using var request = JsonDocument.Parse(user);
                int first = request.RootElement.GetProperty("first").GetInt32();
                int last = request.RootElement.GetProperty("last").GetInt32();
                foreach (var row in request.RootElement.GetProperty("lines").EnumerateArray()) {
                    int i = row.GetProperty("i").GetInt32();
                    if (i >= first && i <= last && row.GetProperty("source").GetString()?.Length > 0 && row.GetProperty("draft").GetString()?.Length > 0)
                        Reviewed.Enqueue(i);
                }
                Said(ctx, Revise?.Invoke(first, last) ?? $$$"""{"first":{{{first}}},"last":{{{last}}},"edits":[]}""");
                return;
            }
            if (system.Contains("style guide", StringComparison.OrdinalIgnoreCase)) {
                lock (gate) Memos++;
                MemoLines = user.Count(c => c == '\n');
                await Task.Delay(chatDelay);
                Said(ctx, MemoResponse ?? "- 하나: 주인공, 존댓말\n- 둘: 하나의 친구, 반말\n- 전체적으로 가벼운 말투");
                return;
            }
            lock (gate) {
                if (ChatBusyTimes > 0) { ChatBusyTimes--; Busy(ctx); return; }
                if (MissingAfter >= 0 && sinceReset >= MissingAfter) {
                    MissingReplies++;
                    Reply(ctx, 404, """{"error":{"message":"Model not found"}}""");
                    return;
                }
                if (NoMoneyAfter >= 0 && sinceReset >= NoMoneyAfter) { Reply(ctx, 402, "{\"error\":{\"message\":\"Insufficient Balance\"}}"); return; }
                sinceReset++;
                Batches++;
                if (system.Contains("하나: 주인공", StringComparison.Ordinal) || user.Contains("하나: 주인공", StringComparison.Ordinal)) WithMemo++;
                MostTranslating = Math.Max(MostTranslating, ++translating);
            }
            try {
                if (Batches == 2 && PauseTranslation != null) await PauseTranslation.Task;
                LastSource = user;
                using var input = JsonDocument.Parse(user);
                if (input.RootElement.TryGetProperty("context", out var said) && said.EnumerateArray().Any(c => c.GetProperty("done").GetString() == "한국어 대사")) lock (gate) WithContext++;
                await Task.Delay(chatDelay);
                var rows = input.RootElement.GetProperty("lines").EnumerateArray().ToArray();
                if (RejectLine != null && rows.Any(l => l.GetProperty("t").GetString() == RejectLine)) {
                    Reply(ctx, 400, """{"error":{"message":"content rejected"}}""");
                    return;
                }
                if (Batches == 1 && (DropStream || OmitMiddle)) {
                    foreach (var row in rows) Requested.Enqueue(row.GetProperty("t").GetString()!);
                    string partial = """{"lines":[{"i":2,"t":"셋"},{"i":0,"t":"하나"}]}""";
                    if (OmitMiddle) { Said(ctx, partial); return; }
                    string data = "data: " + "{\"choices\":[{\"delta\":{\"content\":\"" + JsonEncodedText.Encode(partial[..^2]) + "\"}}]}" + "\n\n";
                    ctx.Write(Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: 10000\r\n\r\n" + data));
                    if (HoldStream != null) await HoldStream.Task;
                    ctx.Close();
                    return;
                }
                Said(ctx, "{\"lines\":[" + string.Join(",", rows.Select(l => {
                    string text = l.GetProperty("t").GetString() ?? "";
                    Requested.Enqueue(text);
                    string answer = Translate?.Invoke(text) ?? "한국어 대사";
                    return $"{{\"i\":{l.GetProperty("i").GetInt32()},\"t\":\"{JsonEncodedText.Encode(answer)}\"}}";
                })) + "]}");
            } finally { lock (gate) translating--; }
        }

        // The sound in the request: how long it is, and when each beep begins.
        (double Seconds, List<double> Beeps) Listen(byte[] body) {
            string text = Encoding.Latin1.GetString(body);
            Wav |= text.Contains("audio/wav", StringComparison.OrdinalIgnoreCase);
            int name = text.IndexOf("filename=", StringComparison.Ordinal), start = text.IndexOf("\r\n\r\n", name, StringComparison.Ordinal) + 4;
            string boundary = text[..text.IndexOf("\r\n", StringComparison.Ordinal)];
            int end = text.IndexOf("\r\n" + boundary, start, StringComparison.Ordinal);
            string file = Path.Combine(Path.GetTempPath(), "submake-" + Guid.NewGuid().ToString("N") + ".mp3");
            File.WriteAllBytes(file, body[start..(end < 0 ? body.Length : end)]);
            try {
                var (_, pcm, _) = Ffmpeg.Run(ffmpeg, "-v error -i " + Ffmpeg.Quote(file) + " -f s16le -ac 1 -ar 8000 -", 120000);
                var found = new List<double>();
                const int step = 80;   // 10 ms
                int quiet = 100;
                for (int i = 0; i + step * 2 <= pcm.Length; i += step * 2) {
                    int loud = 0;
                    for (int k = 0; k < step; k++) loud = Math.Max(loud, Math.Abs((int)BitConverter.ToInt16(pcm, i + k * 2)));
                    if (loud < 2000) { quiet++; continue; }
                    if (quiet > 50) found.Add(i / 16000.0);
                    quiet = 0;
                }
                return (pcm.Length / 16000.0, found);
            } finally { try { File.Delete(file); } catch (IOException) { } }
        }

        static void Busy(NetworkStream ctx) {
            Reply(ctx, 429, "{\"error\":{\"message\":\"Rate limit reached\"}}");
        }

        static void Said(NetworkStream ctx, string content) =>
            Reply(ctx, 200, "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"" + JsonEncodedText.Encode(content) + "\"}}]}");

        static void Reply(NetworkStream ctx, int status, string json) {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            string retry = status == 429 ? "Retry-After: 3\r\n" : "";
            ctx.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {((HttpStatusCode)status)}\r\n{retry}Content-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: keep-alive\r\n\r\n"));
            ctx.Write(bytes);
        }

        public void Dispose() {
            HoldStream?.TrySetResult();
            listener.Stop();
            foreach (var client in clients.Keys) client.Dispose();
        }
    }
}
