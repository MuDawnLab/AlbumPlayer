using AlbumPlayer.Media;
using AlbumPlayer.Media.Ai;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.Tests;

[Collection("shared state")]
public class FormulaTests {
    [Fact]
    public void Face_exclusions_survive_threshold_changes_and_the_exact_members_return() {
        var numbers = new FaceNumbers();
        int Add(float a, float b) {
            var row = new float[FaceNumbers.PerFace];
            row[0] = a;
            row[1] = b;
            return numbers.Add(row);
        }
        var q = new FaceQuestion {
            Numbers = numbers,
            Rows = [Add(1,0), Add(1,0), Add(1,0), Add(1,0), Add(0.6f,0.8f), Add(-1,0)],
            Names = ["A", "", "", "", "", ""],
            Nots = [[], [], ["a"], ["*"], [], []]
        };
        foreach (double t in new[] {0.36, 0.7, 0.36}) {
            var grouped = FaceGroups.Build(q,t,1,default);
            var person = Assert.Single(grouped.Groups,g => g.Name == "A");
            Assert.Equal(new[] {0},person.Faces);
            Assert.Equal(t == 0.36 ? new[] {1,4} : new[] {1}, person.New);
            Assert.Contains(2, grouped.Singles);
            Assert.Contains(3, grouped.Singles);
            Assert.Contains(5, grouped.Singles);
            Assert.Equal(t == 0.7, grouped.Singles.Contains(4));
        }
    }

    [Fact]
    public async Task Uneven_frame_spacing_keeps_both_ends_the_outside_pixels_and_sound() {
        string? bin = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent) {
            var path = Path.Combine(d.FullName, ".ffmpeg", "bin");
            if (File.Exists(Path.Combine(path, "ffmpeg.exe"))) { bin = path; break; }
        }
        if (bin == null) Assert.Skip("FFmpeg not installed");
        var (ff, probe) = Ffmpeg.Find(bin!);
        using var temp = new TempFolder();
        string input = temp.File("in.mkv"), output = temp.File("out.mp4");
        // The first second has ten frames, the second twenty. The tone extends across the change.
        var (exit, _, error) = Ffmpeg.Run(ff!, "-v error -nostdin -f lavfi -i \"nullsrc=size=320x240:rate=20:duration=2,geq=lum='64+128*gte(N,20)':cb=128:cr=128,select='gte(n,20)+not(mod(n,2))'\" "
            + "-f lavfi -i sine=frequency=440:sample_rate=48000:duration=2 -fps_mode vfr -c:v ffv1 -c:a aac " + Ffmpeg.Quote(input));
        Assert.True(exit == 0,error);
        var req = new VideoEraseRequest {
            Method = VideoEraseMethod.TemporalMedian, SourcePath = input, OutputTempPath = output,
            StartSec = 0.2, EndSec = 1.8, WindowRadius = 3, FeatherPx = 0,
            Boxes = [new(0.1, 0.1, 0.3, 0.3)]
        };
        var result = await VideoEraser.RunAsync(ff!, probe!, new H264Chooser(ff!, temp.File("state"), ""), req, null, default);
        Assert.True(result.Ok,result.Error);
        foreach (double time in new[] {0.0,1.45}) {
            using var saved = VideoEraser.ExtractFrameBitmap(ff!, output, time, default);
            Assert.NotNull(saved);
            foreach (int x in new[] {70,250}) {
                var red = saved.GetPixel(x,50).Red;
                Assert.True(time == 0 ? red < 128 : red > 128, $"at {time} and {x}: {red}");
            }
            var tone = Ffmpeg.Run(ff!, $"-v error -nostdin -ss {time.ToString(System.Globalization.CultureInfo.InvariantCulture)} -t 0.1 -i {Ffmpeg.Quote(output)} -map 0:a:0 -f s16le -");
            Assert.True(tone.ExitCode == 0,tone.Errors);
            Assert.Contains(tone.Output, b => b != 0);
        }
    }

    [Fact]
    public void Cooling_target_uses_the_room_and_the_active_threshold() {
        Assert.Equal(37, AlbumPlayer.Files.DriveCooler.CoolingTarget(30, 35, 40));
        Assert.Equal(38, AlbumPlayer.Files.DriveCooler.CoolingTarget(50, 35, 40));
        Assert.Equal(42, AlbumPlayer.Files.DriveCooler.CoolingTarget(42, 25, 50));
    }

    [Fact]
    public void All_nine_light_numbers_respect_the_open_and_closed_limits() {
        var first = LightNumbers.First;
        double[] allowed = [1, 0, 0, 1, 0.01, 0.51, 0, 0, 0.01];
        double[] invalid = [0, 1, -1, 0, 0, 0.5, -1, -1, 0];
        for (int i = 0; i < LightNumbers.Count; i++) {
            Assert.Null(first.WhyNot(i,allowed[i]));
            Assert.NotNull(first.WhyNot(i,invalid[i]));
            Assert.NotNull(first.WhyNot(i,double.NaN));
        }
        foreach (int i in new[] {2,6,7}) {
            int max = i == 7 ? 100 : 1;
            Assert.Null(first.WhyNot(i,max));
            Assert.NotNull(first.WhyNot(i,max + 1));
        }
        foreach (int i in new[] {5,8}) Assert.NotNull(first.WhyNot(i,1));
    }

    [Fact]
    public void Combined_terms_must_match_the_name_for_an_exact_score() {
        var terms = FolderSearch.Parse("cat dog");
        Assert.True(terms.MatchesFile("catcat.mp4", ["dog"], false));
        Assert.True(FolderSearch.Score("catcat.mp4", ["dog"], 0, 0, terms) < FolderSearch.Score("cat-dog.mp4", ["dog"], 0, 0, terms));
        Assert.Equal(100, FolderSearch.Score("여름-바다.mp4", [], 0, 0, FolderSearch.Parse("여름 바다")));
        Assert.True(FolderSearch.Parse("바다 여름").Matches("여름-바다.mp4"));
        Assert.True(FolderSearch.Score("여름-여름.mp4", ["바다"], 0, 0, FolderSearch.Parse("여름 바다")) < 100);
    }

    [Fact]
    public void Changing_flat_threshold_reclassifies_cached_images_without_changing_hash_or_rank() {
        var values = new double[32,32];
        for (int i = 0; i < 32; i++) for (int j = 0; j < 32; j++) values[i,j] = i % 2 == 0 ? 92 : 108;
        ulong hash = SimilarFiles.Fingerprint(values, out bool flat, out double spread);
        Assert.Equal(8, spread);
        var read = new SimilarRead(256,256,hash,true,flat,false,false,spread);
        Assert.Equal(read, SimilarReader.Parse(SimilarReader.Line(1, read))!.Value.Read);
        var a = new SimilarFile { Name="a", Folder="", Path="a", ItemId=1, BrightnessSpread=spread, HasHash=true,Hash=hash,Sha=new string('1',64) };
        var b = new SimilarFile { Name="b", Folder="", Path="b", ItemId=2 };
        Assert.True(SimilarCache.Unpack(SimilarCache.Pack(a), b));
        Assert.Equal(a.Sha,b.Sha);
        Assert.Equal(spread,b.BrightnessSpread);
        b.Sha = new string('2',64);
        var c = new SimilarFile { Name="c", Folder="", Path="c", ItemId=3 };
        SimilarCache.Take(b,c);
        Assert.Equal(spread,c.BrightnessSpread);
        try {
            foreach (double threshold in new[] { 8d, 9d, 7d }) {
                MathParams.Apply(SettingsSnapshot.Empty.With(AppSettings.MathSimilarFlatStd, threshold));
                var groups = SimilarGroups.Near([b,a], 1, new HashSet<(long,long)>());
                if (threshold > spread) Assert.Empty(groups);
                else Assert.Equal(new[] { "a", "b" }, Assert.Single(groups).Files.Select(f => f.Name));
            }
        } finally { MathParams.Apply(SettingsSnapshot.Empty); }
        Assert.Equal(hash,b.Hash);
    }

    [Fact]
    public void Player_repairs_truncated_and_same_size_corrupt_files_and_does_not_replace_matching_content() {
        using var temp = new TempFolder();
        foreach (var bytes in new[] { SilentSound.Wav(.2), System.Text.Encoding.UTF8.GetBytes("uniform float sample;") }) {
            string path = temp.File("payload");
            File.WriteAllBytes(path,bytes[..3]);
            ViewerEngine.EnsurePlayerFile(path,bytes,Path.GetDirectoryName(path)!);
            Assert.Equal(bytes,File.ReadAllBytes(path));
            var damaged = bytes.ToArray();
            damaged[^1] ^= 1;
            File.WriteAllBytes(path,damaged);
            Parallel.For(0, 4, _ => ViewerEngine.EnsurePlayerFile(path,bytes,Path.GetDirectoryName(path)!));
            Assert.Equal(bytes,File.ReadAllBytes(path));
            using var held = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            ViewerEngine.EnsurePlayerFile(path,bytes,Path.GetDirectoryName(path)!);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
    }

    [Fact]
    public void Brightness_and_tone_limits_survive_all_five_curves_and_old_values() {
        var old = SettingsSnapshot.Empty.WithStored(AppSettings.MathShadowsPos.Key,"4").WithStored(AppSettings.MathHighlightsNeg.Key,"4")
            .With(AppSettings.MathContrastCoeff, .02).With(AppSettings.MathSaturationCoeff, .02).With(AppSettings.MathSharpnessCoeff, .04);
        try {
            MathParams.Apply(old);
            foreach (var style in Enum.GetValues<LightStyle>())
                foreach (int level in new[] {-100, -30, 30, 100})
                    foreach (int h in new[] {-100, 100})
                        foreach (int s in new[] {-100, 100}) {
                            var table = Light.Table(Light.Encode(level, style), null, h, s);
                            Assert.Equal(table.Order(),table);
                        }
            Assert.Equal(1.8, ColorAdjust.ContrastFactor(100));
            Assert.Equal(2, ColorAdjust.SaturationFactor(100));
            Assert.Equal(2, ColorAdjust.SharpnessAmount(100));
        } finally { MathParams.Apply(SettingsSnapshot.Empty); }
    }
}
