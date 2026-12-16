using System.Globalization;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.Tests;

/// <summary>
/// The quick and exact cut (<see cref="SmartCut"/>, <see cref="SmartCutter"/>): its plan from made-up packets, and real cuts of made-up
/// videos (a moving test picture with a clock and a tone, a key picture every 2 seconds) with the bundled FFmpeg. A cut must begin and
/// end on the chosen pictures, decode without a single error across its joins, and keep its sound as long as its pictures. On a PC
/// without the tools, or without an encoder for that kind of video, the real cuts are skipped.
/// </summary>
[Collection("shared state")]
public class QuickCutTests {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly (string? Ffmpeg, string? Ffprobe) Tools = Locate();
    const int Rate = 30;

    static (string?, string?) Locate() {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent) {
            string bin = Path.Combine(folder.FullName, ".ffmpeg", "bin");
            if (File.Exists(Path.Combine(bin, "ffmpeg.exe"))) return Ffmpeg.Find(bin);
        }
        return (null, null);
    }

    static (string Ffmpeg, string Ffprobe) Need() {
        if (Tools.Ffmpeg == null || Tools.Ffprobe == null) Assert.Skip(@"FFmpeg is not on this PC (App\.ffmpeg\bin).");
        return (Tools.Ffmpeg!, Tools.Ffprobe!);
    }

    static readonly SmartCut.Encoder[] H264s = [SmartCut.Encoder.H264WindowsHardware, SmartCut.Encoder.H264WindowsSoftware, SmartCut.Encoder.H264OpenH264];

    // ----- the plan, from made-up packets -----

    // Pictures every 1/30 s, a key picture every 2 s, stored in showing order.
    static List<VideoPacket> Steady(double from, double to) {
        var list = new List<VideoPacket>();
        for (int i = (int)Math.Round(from * Rate); i < to * Rate; i++) list.Add(new VideoPacket(i / (double)Rate, i / (double)Rate, i % (2 * Rate) == 0));
        return list;
    }

    [Fact]
    public void A_part_is_made_again_only_up_to_the_first_and_from_the_last_key_picture() {
        var packets = Steady(0, 12);
        var plan = SmartCut.Plan(packets, packets, 2.5, 9.3, 30)!;
        Assert.NotNull(plan);
        Assert.Equal(3, plan.Pieces.Count);
        Assert.True(plan.Pieces[0].Made && !plan.Pieces[1].Made && plan.Pieces[2].Made);
        Assert.Equal(2.5, plan.Pieces[0].From, 6);
        Assert.Equal(4.0, plan.Pieces[1].From, 6);
        Assert.Equal(8.0, plan.Pieces[2].From, 6);
        Assert.Equal(9.3, plan.End, 6);
        Assert.Equal(45, plan.Pieces[0].Frames);
        Assert.Equal(39, plan.Pieces[2].Frames);
        // A part that begins on a key picture is copied from its very start.
        var onKey = SmartCut.Plan(packets, packets, 4, 9.3, 30)!;
        Assert.False(onKey.Pieces[0].Made);
        // No key picture inside: a short part is made again whole, a long one can't be cut this way.
        var sparse = Steady(0, 12).Select(p => p with { Key = p.Pts == 0 }).ToList();
        Assert.Single(SmartCut.Plan(sparse, sparse, 2.5, 5, 30)!.Pieces);
        Assert.Null(SmartCut.Plan(sparse, sparse, 2.5, 11, 3));
        // One key picture inside and nothing between to copy: one made stretch, not two side by side.
        var one = Steady(0, 12).Select(p => p with { Key = p.Pts == 0 || Math.Abs(p.Pts - 6) < 1e-9 }).ToList();
        var single = SmartCut.Plan(one, one, 2.5, 9.3, 30)!;
        Assert.Single(single.Pieces);
        Assert.True(single.Pieces[0].Made);
        Assert.Equal(2.5, single.Pieces[0].From, 6);
        Assert.Equal(204, single.Pieces[0].Frames);
    }

    [Fact]
    public void A_key_picture_that_a_picture_stored_before_it_is_shown_after_is_not_cut_on() {
        // Stored order with B pictures: the key at 2.0 is stored after a picture shown at 2.033.
        var packets = new List<VideoPacket> {
            new(1.9, 1.85, false), new(2.033, 1.9, false), new(2.0, 1.95, true), new(2.1, 2.0, false),
            new(4.0, 3.9, true), new(4.033, 3.95, false), new(4.066, 4.0, false),
        };
        var keys = SmartCut.CleanKeys(packets);
        Assert.DoesNotContain(2.0, keys);
        Assert.Contains(4.0, keys);
    }

    [Fact]
    public void The_sound_switches_make_the_filters_and_the_setting_picks_the_way() {
        Assert.Equal("", SoundRules.Chain(false, -16, false, 12));
        Assert.Equal("afftdn=nr=12:tn=1,loudnorm=I=-16:TP=-1.5:LRA=11,aresample=48000", SoundRules.Chain(true, -16, true, 12));
        Assert.Equal("", SoundRules.CopyOrMake("", "a.mp4"));
        Assert.Contains("-c:a aac", SoundRules.CopyOrMake("anull", "a.mp4"));
        Assert.Contains("-c:a libopus", SoundRules.CopyOrMake("anull", "a.webm"));
        Assert.Equal("[0:V:0]x[v];[0:a:0]afftdn[a]", EditRules.ExactGraph(1, true, "x", "afftdn"));
        Assert.Equal("[0:V:0][0:a:0][1:V:0][1:a:0]concat=n=2:v=1:a=1[j][ja];[j]x[v];[ja]afftdn[a]", EditRules.ExactGraph(2, true, "x", "afftdn"));
        Assert.Equal(CutHow.Quick, AppSettings.CutHowOf(AppSettings.CutWay.Default));
        Assert.Equal(CutHow.Copy, AppSettings.CutHowOf(AppSettings.CutCopy));
        Assert.Equal(CutHow.Exact, AppSettings.CutHowOf(AppSettings.CutExact));
    }

    // ----- real cuts of made-up videos -----

    // A made-up video: a moving picture with a clock on it, a tone, a key picture every 2 seconds. Null when this PC can't make it.
    static string? MadeUp(string tools, string into, string encoder, double seconds) {
        string arguments = "-v error -nostdin -y -f lavfi -i testsrc2=size=640x360:rate=" + Rate + " -f lavfi -i sine=frequency=440:sample_rate=48000 -t " +
            seconds.ToString(Inv) + " " + encoder + " -g " + (2 * Rate) + " -c:a aac -b:a 128k -shortest " + Ffmpeg.Quote(into);
        var (exit, _, _) = Ffmpeg.Run(tools, arguments, 120000, default, quiet: true);
        return exit == 0 && new FileInfo(into).Length > 0 ? into : null;
    }

    static SmartOutcome Cut(string ffmpeg, string ffprobe, string source, IReadOnlyList<Part> parts, string into, string sound = "") {
        File.WriteAllBytes(into, []);
        int n = 0;
        return new SmartCutter(ffmpeg, ffprobe).Make(source, parts, into, count => Enumerable.Range(0, count).Select(_ => {
            string file = into + ".w" + (n++).ToString(Inv);
            File.WriteAllBytes(file, []);
            return file;
        }).ToList(), H264s, 90, 30, sound, default, _ => { });
    }

    // Every picture, small and grey, in order.
    static List<byte[]> Pictures(string ffmpeg, string file) {
        var (exit, output, errors) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -i " + Ffmpeg.Quote(file) + " -map 0:v:0 -vf scale=64:36,format=gray -fps_mode passthrough -f rawvideo pipe:1", 120000);
        Assert.True(exit == 0, errors);
        var list = new List<byte[]>();
        for (int at = 0; at + 64 * 36 <= output.Length; at += 64 * 36) list.Add(output[at..(at + 64 * 36)]);
        return list;
    }

    static double Apart(byte[] a, byte[] b) {
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / (double)a.Length;
    }

    // The picture is the source's picture there, nearer to it than to the pictures just before and after.
    static void SamePicture(List<byte[]> source, int at, byte[] made, string where) {
        double here = Apart(source[at], made);
        Assert.True(here < 6, $"{where}: {here:F2} apart from source picture {at}");
        if (at > 0) Assert.True(here < Apart(source[at - 1], made), $"{where}: nearer to picture {at - 1}");
        if (at + 1 < source.Count) Assert.True(here < Apart(source[at + 1], made), $"{where}: nearer to picture {at + 1}");
    }

    static void DecodesClean(string ffmpeg, string file) {
        var (exit, _, errors) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -i " + Ffmpeg.Quote(file) + " -map 0 -f null -", 120000);
        Assert.True(exit == 0 && errors.Trim().Length == 0, "decoding: " + errors);
    }

    static (double Video, double Sound) Lengths(string ffprobe, string file) {
        var (_, output, _) = Ffmpeg.Run(ffprobe, "-v error -show_entries stream=codec_type,duration -of csv=p=0 " + Ffmpeg.Quote(file), 30000);
        double video = 0, sound = 0;
        foreach (string line in Encoding.UTF8.GetString(output).Split('\n')) {
            string[] p = line.Trim().Split(',');
            if (p.Length < 2 || !double.TryParse(p[1], NumberStyles.Float, Inv, out double d)) continue;
            if (p[0] == "video") video = d; else if (p[0] == "audio") sound = d;
        }
        return (video, sound);
    }

    static void Checked(string ffmpeg, string ffprobe, string source, string made, IReadOnlyList<(int From, int To)> pictures) {
        DecodesClean(ffmpeg, made);
        var all = Pictures(ffmpeg, source);
        var got = Pictures(ffmpeg, made);
        Assert.Equal(pictures.Sum(p => p.To - p.From), got.Count);
        int at = 0;
        foreach (var (from, to) in pictures) {
            SamePicture(all, from, got[at], "first picture of a part");
            SamePicture(all, (from + to) / 2, got[at + (to - from) / 2], "middle of a part");
            SamePicture(all, to - 1, got[at + to - from - 1], "last picture of a part");
            at += to - from;
        }
        var (video, sound) = Lengths(ffprobe, made);
        Assert.True(Math.Abs(video - got.Count / (double)Rate) < 0.02, $"the pictures last {video} s");
        Assert.True(Math.Abs(sound - video) < 0.05, $"the sound lasts {sound} s, the pictures {video} s");
    }

    [Fact]
    public void An_H264_part_begins_and_ends_on_the_chosen_pictures() {
        var (ffmpeg, ffprobe) = Need();
        using var temp = new TempFolder();
        string source = MadeUp(ffmpeg, temp.File("in.mp4"), "-c:v libopenh264 -b:v 2M", 12) ?? throw new InvalidOperationException("no H.264 source");
        var outcome = Cut(ffmpeg, ffprobe, source, [new Part(2500, 9300)], temp.File("out.mp4"));
        Assert.True(outcome.End == SmartEnd.Made, outcome.Why);
        Checked(ffmpeg, ffprobe, source, temp.File("out.mp4"), [(75, 279)]);
        Assert.Equal(2500, outcome.Pieces[0].StartMs, 1);
        Assert.Equal(9300, outcome.Pieces[0].EndMs, 1);
    }

    [Fact]
    public void Picked_H264_parts_are_joined_without_a_broken_picture_and_with_the_sound_made_even() {
        var (ffmpeg, ffprobe) = Need();
        using var temp = new TempFolder();
        string source = MadeUp(ffmpeg, temp.File("in.mp4"), "-c:v libopenh264 -b:v 2M", 12) ?? throw new InvalidOperationException("no H.264 source");
        var outcome = Cut(ffmpeg, ffprobe, source, [new Part(1200, 3700), new Part(6100, 8900), new Part(400, 1000)], temp.File("out.mp4"),
            SoundRules.Chain(true, -16, true, 12));
        Assert.True(outcome.End == SmartEnd.Made, outcome.Why);
        Checked(ffmpeg, ffprobe, source, temp.File("out.mp4"), [(36, 111), (183, 267), (12, 30)]);
    }

    [Fact]
    public void An_HEVC_part_begins_and_ends_on_the_chosen_pictures() {
        var (ffmpeg, ffprobe) = Need();
        using var temp = new TempFolder();
        string? source = MadeUp(ffmpeg, temp.File("in.mp4"), "-vf format=nv12 -c:v hevc_mf -hw_encoding 1 -bf 0 -b:v 2M", 10)
            ?? MadeUp(ffmpeg, temp.File("in.mp4"), "-vf format=nv12 -c:v hevc_qsv -global_quality 25", 10);
        if (source == null) Assert.Skip("This PC has no HEVC encoder.");
        var outcome = Cut(ffmpeg, ffprobe, source, [new Part(1300, 7700)], temp.File("out.mp4"));
        if (outcome.End == SmartEnd.Fallback && outcome.Why == "encoder") Assert.Skip("No HEVC encoder here makes a matching stretch.");
        Assert.True(outcome.End == SmartEnd.Made, outcome.Why);
        Checked(ffmpeg, ffprobe, source, temp.File("out.mp4"), [(39, 231)]);
    }

    [Fact]
    public void A_kind_of_video_it_cannot_make_falls_back_and_leaves_nothing() {
        var (ffmpeg, ffprobe) = Need();
        using var temp = new TempFolder();
        string source = MadeUp(ffmpeg, temp.File("in.mkv"), "-c:v mpeg4 -q:v 4", 6) ?? throw new InvalidOperationException("no MPEG-4 source");
        var outcome = Cut(ffmpeg, ffprobe, source, [new Part(1000, 3000)], temp.File("out.mkv"));
        Assert.Equal(SmartEnd.Fallback, outcome.End);
        Assert.Equal(0, new FileInfo(temp.File("out.mkv")).Length);
    }
}
