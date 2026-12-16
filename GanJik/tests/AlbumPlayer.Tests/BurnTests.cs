using System.Globalization;
using System.Text;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.Tests;

/// <summary>
/// Subtitles drawn into a new video (<see cref="BurnRules"/>): the filter's text, and real cuts of a made-up video with a Korean
/// subtitle file, in a folder whose name has the characters a filter graph must escape. The subtitles must show on the pictures
/// whose time they cover (moved by the player's delay), and nowhere else. On a PC without FFmpeg the real cuts are skipped.
/// </summary>
[Collection("shared state")]
public class BurnTests {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly (string? Ffmpeg, string? Ffprobe) Tools = Locate();

    static (string?, string?) Locate() {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent) {
            string bin = Path.Combine(folder.FullName, ".ffmpeg", "bin");
            if (File.Exists(Path.Combine(bin, "ffmpeg.exe"))) return Ffmpeg.Find(bin);
        }
        return (null, null);
    }

    static string Fonts() {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent) {
            string fonts = Path.Combine(folder.FullName, "src", "AlbumPlayer.App", "Assets", "Fonts");
            if (Directory.Exists(fonts)) return fonts;
        }
        return "";
    }

    static string Need() {
        if (Tools.Ffmpeg == null) Assert.Skip(@"FFmpeg is not on this PC (App\.ffmpeg\bin).");
        return Tools.Ffmpeg!;
    }

    [Fact]
    public void A_folder_name_is_escaped_for_the_option_and_for_the_graph() {
        Assert.Equal(@"C\\:/a b/it\\\'s\, \[1\]\;x.srt", BurnRules.Escape(@"C:\a b\it's, [1];x.srt"));
    }

    [Fact]
    public void Plain_subtitles_get_the_players_look_and_styled_ones_keep_theirs() {
        Assert.Equal("FontName=" + Ass.Font + ",Bold=1,FontSize=15.2,Outline=1.2,Shadow=0,MarginV=8.8", BurnRules.Style(false, 100));
        Assert.Equal("FontName=" + Ass.Font + ",Bold=1,FontSize=22.8,Outline=1.8,Shadow=0,MarginV=8.8", BurnRules.Style(false, 150));
        Assert.Equal("", BurnRules.Style(true, 100));
        Assert.Equal("ScaleX=120,ScaleY=120", BurnRules.Style(true, 120));
        var burn = new SubtitleBurn { File = "x.srt", DelaySeconds = 0.5 };
        // Read from 3 s with a delay of half a second: the pictures' clock is moved by 2.5 s while they are drawn.
        string filter = BurnRules.Filter("x.srt", burn, "", 3);
        Assert.StartsWith("setpts=PTS+2.5/TB,subtitles=filename=x.srt:force_style=", filter);
        Assert.EndsWith(",setpts=PTS-2.5/TB", filter);
        Assert.Equal("subtitles=filename=x.srt:force_style=" + BurnRules.Escape(BurnRules.Style(false, 100)), BurnRules.Filter("x.srt", burn, "", 0.5));
    }

    [Fact]
    public void What_is_drawn_in_is_kept_in_one_line_and_read_back() {
        var burn = new SubtitleBurn { Stream = -1, Styled = true, DelaySeconds = -1.25, ScalePercent = 130, Ending = ".ass", File = @"C:\a, b\burn-1.ass" };
        Assert.Equal(burn, SubtitleBurn.Parse(burn.ToStored()));
        var own = new SubtitleBurn { Stream = 2, DelaySeconds = 0, ScalePercent = 100 };
        Assert.Equal(own, SubtitleBurn.Parse(own.ToStored()));
        Assert.Null(SubtitleBurn.Parse("x"));
    }

    // ----- real cuts -----

    const int Rate = 30;
    const string Encoder = "-c:v libopenh264 -b:v 2M";

    // A made-up video of 10 s and a subtitle file: one line from 1 to 4 s, another from 6 to 9 s.
    static (string Video, string Subtitles) MadeUp(string ffmpeg, string folder) {
        string video = Path.Combine(folder, "in.mp4"), subtitles = Path.Combine(folder, "in.srt");
        var (exit, _, errors) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -y -f lavfi -i testsrc2=size=640x360:rate=" + Rate + " -f lavfi -i sine=frequency=440:sample_rate=48000 -t 10 " +
            Encoder + " -g 60 -c:a aac -shortest " + Ffmpeg.Quote(video), 120000);
        if (exit != 0) Assert.Skip("This PC can't make the made-up video: " + errors);
        File.WriteAllText(subtitles, "1\n00:00:01,000 --> 00:00:04,000\n첫 번째 자막입니다\n\n2\n00:00:06,000 --> 00:00:09,000\n두 번째 줄, 한글 확인\n\n", new UTF8Encoding(false));
        return (video, subtitles);
    }

    // The bottom fifth of every picture, small and grey, in order.
    static List<byte[]> Bottoms(string ffmpeg, string file) {
        const int w = 160, h = 18;
        var (exit, output, errors) = Ffmpeg.Run(ffmpeg, "-v error -nostdin -i " + Ffmpeg.Quote(file) + " -map 0:v:0 -vf crop=iw:ih/5:0:ih*4/5,scale=" + w + ":" + h + ",format=gray -fps_mode passthrough -f rawvideo pipe:1", 120000);
        Assert.True(exit == 0, errors);
        var list = new List<byte[]>();
        for (int at = 0; at + w * h <= output.Length; at += w * h) list.Add(output[at..(at + w * h)]);
        return list;
    }

    static double Apart(byte[] a, byte[] b) {
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / (double)a.Length;
    }

    // Each picture of the made one either has a subtitle drawn on it (far from the same picture made without) or not.
    static void Shows(List<byte[]> plain, List<byte[]> drawn, IEnumerable<int> with, IEnumerable<int> without) {
        Assert.Equal(plain.Count, drawn.Count);
        foreach (int i in with) Assert.True(Apart(plain[i], drawn[i]) > 3, $"picture {i} should have a subtitle ({Apart(plain[i], drawn[i]):F2})");
        foreach (int i in without) Assert.True(Apart(plain[i], drawn[i]) < 0.5, $"picture {i} should have none ({Apart(plain[i], drawn[i]):F2})");
    }

    static void Run(string ffmpeg, string arguments) {
        var (exit, _, errors) = Ffmpeg.Run(ffmpeg, arguments, 120000);
        Assert.True(exit == 0, errors);
    }

    [Fact]
    public void A_part_gets_its_subtitles_at_their_times_moved_by_the_delay() {
        string ffmpeg = Need();
        using var temp = new TempFolder();
        string folder = Path.Combine(temp.Path, "자막 it's, [a]");
        Directory.CreateDirectory(folder);
        var (video, subtitles) = MadeUp(ffmpeg, folder);
        var burn = new SubtitleBurn { File = subtitles, DelaySeconds = 0.5 };
        string chain = "format=yuv420p";
        // From 3 to 8 s, shown half a second late: the first line until 1.5 s in, the second from 3.5 s in.
        Run(ffmpeg, CutRules.ExactArguments(video, Path.Combine(folder, "plain.mp4"), 3000, 8000, chain, Encoder));
        Run(ffmpeg, CutRules.ExactArguments(video, Path.Combine(folder, "drawn.mp4"), 3000, 8000, BurnRules.Filter(subtitles, burn, Fonts(), 3) + "," + chain, Encoder));
        Shows(Bottoms(ffmpeg, Path.Combine(folder, "plain.mp4")), Bottoms(ffmpeg, Path.Combine(folder, "drawn.mp4")), [0, 20, 42], [48, 70, 100]);
        Shows(Bottoms(ffmpeg, Path.Combine(folder, "plain.mp4")), Bottoms(ffmpeg, Path.Combine(folder, "drawn.mp4")), [108, 130, 149], []);
    }

    [Fact]
    public void Joined_parts_each_get_their_own_subtitles_and_the_videos_own_can_be_taken_out() {
        string ffmpeg = Need();
        using var temp = new TempFolder();
        var (video, subtitles) = MadeUp(ffmpeg, temp.Path);
        // The same lines as the video's own subtitles, taken out again as a file to draw.
        string own = temp.File("own.mkv"), taken = temp.File("taken.srt");
        Run(ffmpeg, "-v error -nostdin -y -i " + Ffmpeg.Quote(video) + " -i " + Ffmpeg.Quote(subtitles) + " -map 0 -map 1 -c copy -c:s srt " + Ffmpeg.Quote(own));
        Run(ffmpeg, BurnRules.TakeOutArguments(own, 0, false, taken));
        Assert.Contains("두 번째 줄", File.ReadAllText(taken, Encoding.UTF8));
        var burn = new SubtitleBurn { Stream = 0 };
        // 4.5–5.5 s has no line, 6–7 s has the second.
        Part[] kept = [new Part(4500, 5500), new Part(6000, 7000)];
        var burns = kept.Select(p => BurnRules.Filter(taken, burn, Fonts(), p.StartMs / 1000)).ToList();
        Run(ffmpeg, EditRules.ExactArguments(video, temp.File("plain.mp4"), kept, true, "format=yuv420p", Encoder));
        Run(ffmpeg, EditRules.ExactArguments(video, temp.File("drawn.mp4"), kept, true, "format=yuv420p", Encoder, "", burns));
        Shows(Bottoms(ffmpeg, temp.File("plain.mp4")), Bottoms(ffmpeg, temp.File("drawn.mp4")), [32, 45, 58], [0, 15, 28]);
    }
}
