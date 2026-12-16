using System.Globalization;
using System.Text;
using AlbumPlayer.Core;
using SkiaSharp;

namespace AlbumPlayer.Media;

/// <summary>What a moving picture is made from.</summary>
public sealed record MovingRequest {
    public required string Source { get; init; }
    public required Part Part { get; init; }
    /// <summary>The source's upright size.</summary>
    public required int Width { get; init; }
    public required int Height { get; init; }
    public CropFraction Crop { get; init; } = CropFraction.Whole;
    public double Turn { get; init; }
    public AdjustValues Adjust { get; init; }
    /// <summary>The spots adjusted on their own, as parts of the upright picture.</summary>
    public AdjustSpots Spots { get; init; } = AdjustSpots.None;
    public required MovingOptions Options { get; init; }
    /// <summary>How hard a webp is worked on: 0 carefully (the smallest file), 1 quickly, 2 very quickly.</summary>
    public int WebpWork { get; init; }
    /// <summary>An MP4's sound goes through these filters too (<see cref="SoundRules"/>; "": none).</summary>
    public string SoundChain { get; init; } = "";

    /// <summary>The same original, part, cut, look and choices give the same text: a file that was made is used again only then.</summary>
    public string Key => string.Join("|", Source.ToLowerInvariant(), N(Part.StartMs), N(Part.EndMs), N(Crop.X), N(Crop.Y), N(Crop.Width), N(Crop.Height), N(Turn), Adjust.LookKey(), Spots.LookKey(), WebpWork.ToString(CultureInfo.InvariantCulture), Options.Clamped().ToStored(), Options.Text, SoundChain);

    static string N(double v) => Math.Round(v, 5).ToString("R", CultureInfo.InvariantCulture);
}

/// <param name="Over">How big it is when it could not be made as small as asked (it is the smallest that was made); 0 when it is.</param>
public sealed record MovingResult(bool Made, string File, string Problem = "", long Over = 0) {
    public int EncodedRate { get; init; }
    public bool HasAudio { get; init; }
}

/// <summary>Makes GIF, WebP and MP4 files of a part of a video, with FFmpeg and lower priority than the screen.</summary>
public sealed class MovingMaker(string ffmpeg, string? ffprobe, string workFolder, ClipMaker clips) {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string N(double v) => v.ToString("0.######", Inv);

    // What playing it backward keeps in memory while it is made, at most.
    const double MostReversed = 1.5e9;

    /// <summary>Makes the file in the work folder; whoever asked moves it to its place and deletes it.</summary>
    public MovingResult Make(MovingRequest request, string fontsFolder, Action<double>? progress, CancellationToken stop) {
        IoGuard.AssertOffUi();
        var o = request.Options.Clamped();
        // (Programs show a GIF evenly only up to 50 pictures a second.)
        if (o.Format == AppSettings.MovingGif && o.Rate > MovingOptions.GifRate) o = o with { Rate = MovingOptions.GifRate };
        Directory.CreateDirectory(workFolder);
        string id = "moving-" + Guid.NewGuid().ToString("N")[..10];
        string whole = Path.Combine(workFolder, id + "-whole.mp4"), chain = Path.Combine(workFolder, id + ".txt"), words = Path.Combine(workFolder, id + ".png"),
            made = Path.Combine(workFolder, id + "." + o.Format);
        bool ok = false;
        SpotMasks? masks = null;
        try {
            double seconds = request.Part.LengthMs / 1000, start = request.Part.StartMs / 1000;
            if (seconds <= 0) return new MovingResult(false, "", "an empty part");
            string source = request.Source;
            // A moving WebP is read by our own reader: the part is made a video first, uncut.
            if (source.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) {
                var plain = CoverPlan.From(request.Width, request.Height, CropFraction.Whole, 0, 4096);
                var clip = clips.Make(new ClipRequest { Source = source, StartMs = request.Part.StartMs, Seconds = seconds, Plan = plain, Target = whole, Quality = 95 }, stop);
                if (!clip.Made) return new MovingResult(false, "", clip.Problem);
                source = whole;
                start = 0;
                seconds = Math.Min(seconds, clip.LengthMs / 1000.0);
            }
            string? untagged = clips.Untagged(source, stop);
            bool sound = o.TakesSound && !ReferenceEquals(source, whole) && HasSound(source, stop);
            int side = o.Side, soundRate = 160;
            long most = (long)(o.LimitMb * 1024 * 1024);
            // The sound takes a quarter of what is allowed at the most.
            if (o.LimitMb > 0) soundRate = (int)Math.Clamp(most * 8.0 / 1000 / Math.Max(0.1, o.Length(seconds)) / 4, 16, 160);
            for (int attempt = 0; ; attempt++) {
                var plan = CoverPlan.From(request.Width, request.Height, request.Crop, request.Turn, side);
                // (A cut smaller than the size asked for stays as it is: nothing is blown up.)
                var (w, h) = o.Format == AppSettings.MovingMp4 ? plan.ClipSize : (plan.Width, plan.Height);
                if (o.Play != MovingPlay.Forward && (double)w * h * 1.5 * seconds / o.Speed * o.Rate > MostReversed)
                    return new MovingResult(false, "", "long");
                bool text = o.Text.Trim().Length > 0;
                if (text) WriteText(o, w, h, fontsFolder, words);
                masks?.Dispose();
                masks = request.Spots.Shows ? new SpotMasks(request.Spots, SpotMap.Of(plan, w, h), w, h, workFolder) : null;
                var encoders = o.Format == AppSettings.MovingMp4 ? H264Chooser.ToTry(clips.Encoders.Choose(stop)).DefaultIfEmpty(H264Encoder.None).ToArray() : [H264Encoder.None];
                string problem = "";
                bool wrote = false;
                foreach (var encoder in encoders) {
                    if (o.Format == AppSettings.MovingMp4 && encoder == H264Encoder.None) return new MovingResult(false, "", "no encoder works on this PC");
                    File.WriteAllText(chain, Graph(request, o, plan, w, h, seconds, untagged, text, sound, masks?.Cuts(text ? 2 : 1, request.Adjust.Numbers)), new UTF8Encoding(false));
                    // (A hair before the part's own start, so its first picture is the one it begins with.)
                    string input = "-ss " + N(Math.Max(0, start - 0.0005)) + " -t " + N(seconds) + " -i " + Ffmpeg.Quote(source) + (text ? " -i " + Ffmpeg.Quote(words) : "") + (masks is { Count: > 0 } ? " " + masks.Inputs.TrimEnd() : "");
                    string output = o.Format switch {
                        AppSettings.MovingGif => "-loop " + (o.Plays == 0 ? "0" : o.Plays == 1 ? "-1" : (o.Plays - 1).ToString(Inv)) + " -f gif",
                        AppSettings.MovingWebp => "-c:v libwebp_anim -quality " + o.WebpQuality.ToString(Inv) + " -compression_level " + (request.WebpWork switch { 1 => "2", >= 2 => "0", _ => "4" }) + " -loop " + o.Plays.ToString(Inv) + " -f webp",
                        _ => H264.Arguments(encoder, H264.QualityForCrf(o.Mp4Crf), w, h, o.Rate) + (sound ? " -map [sound] -c:a aac -b:a " + soundRate.ToString(Inv) + "k" : " -an") + " -movflags +faststart -f mp4",
                    };
                    // How far it is: the pictures written so far. A GIF's pictures come only once its palette is made, so
                    // until the first number it creeps on by the clock and never past nine tenths.
                    int expected = Math.Max(1, o.Pictures(seconds) + (int)Math.Ceiling(o.Hold * o.Rate));
                    string arguments = "-v error -nostdin -y -nostats " + (progress != null ? "-progress pipe:1 " : "") + input + " -/filter_complex " + Ffmpeg.Quote(chain) + " -map [out] " + output + " " + Ffmpeg.Quote(made);
                    int exit;
                    string errors;
                    using (var told = new Telling(progress, expected)) (exit, errors) = Ffmpeg.RunLines(ffmpeg, arguments, 1800000, stop, told.Line);
                    stop.ThrowIfCancellationRequested();
                    if (exit == 0 && File.Exists(made) && new FileInfo(made).Length > 60) { wrote = true; break; }
                    problem = errors;
                    ErrorLog.Note("Making a moving picture", string.Join(" / ", errors.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(3)));
                }
                if (!wrote) return new MovingResult(false, "", problem);
                progress?.Invoke(1);
                long bytes = new FileInfo(made).Length;
                if (o.LimitMb <= 0 || bytes <= most) { ok = true; return new MovingResult(true, made) { EncodedRate = o.Rate, HasAudio = sound }; }
                // Smaller first; where that is as small as it makes sense, fewer pictures and a lower quality.
                if (side > 120 && attempt < 8) side = Math.Max(120, (int)(Math.Min(side, Math.Max(w, h)) * Math.Clamp(Math.Sqrt(most / (double)bytes) * 0.95, 0.3, 0.95)));
                else if (o.Rate > 4 || o.Quality > 10 || side > 64 || sound && soundRate > 16) {
                    // (Never more than the person chose: fewer than 4 pictures a second or a quality under 10 stay as they are.)
                    o = o with { Rate = Math.Min(o.Rate, Math.Max(4, (int)(o.Rate * 0.65))), Quality = Math.Min(o.Quality, Math.Max(10, (int)(o.Quality * 0.6))) };
                    if (o.Rate <= 8) side = Math.Max(64, (int)(Math.Min(side, Math.Max(w, h)) * 0.8));
                    soundRate = Math.Max(16, soundRate / 2);
                } else { ok = true; return new MovingResult(true, made, "", bytes) { EncodedRate = o.Rate, HasAudio = sound }; }
            }
        } catch (OperationCanceledException) { throw; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            return new MovingResult(false, "", problem.Message);
        } finally {
            foreach (string file in new[] { whole, chain, words }) Delete(file);
            masks?.Dispose();
            if (!ok) Delete(made);
        }
    }

    /// <summary>Takes away a file this made (a try that was only looked at).</summary>
    public static void Delete(string file) { try { File.Delete(file); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { } }

    bool HasSound(string source, CancellationToken stop) {
        if (ffprobe == null) return false;
        var (exit, output, _) = Ffmpeg.Run(ffprobe, "-v error -select_streams a:0 -show_entries stream=index -of csv=p=0 " + Ffmpeg.Quote(source), 30000, stop, quiet: true);
        return exit == 0 && Encoding.ASCII.GetString(output).Trim().Length > 0;
    }

    /// <summary>The whole filter text (a function of its own so a test can read it).</summary>
    public static string Graph(MovingRequest request, MovingOptions o, CoverPlan plan, int w, int h, double seconds, string? untagged, bool text, bool sound, IReadOnlyList<SpotCut>? spots = null) {
        // The pictures that are kept are chosen first (by their times only), so that the ones left out are not cut, made
        // smaller and brightened for nothing. What comes out is the same, value for value: every step after it works on
        // one picture at a time and leaves its time alone.
        var steps = new List<string>();
        if (Math.Abs(o.Speed - 1) > 0.0001) steps.Add("setpts=PTS/" + N(o.Speed));
        steps.Add("fps=" + o.Rate.ToString(Inv));
        steps.AddRange(FilterText.Cut(plan, w, h));
        var tone = FilterText.Adjust(request.Adjust);
        bool rgb = request.Source.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
        steps.AddRange(FilterText.ToRgb(untagged, rgb ? 0 : w, h));
        if (tone.Count > 0) steps.AddRange(tone);
        // (The spots lie on the picture as it is stored: before it is mirrored.)
        string before = "";
        if (spots is { Count: > 0 }) {
            before = "[0:V:0]" + FilterText.Chain(steps) + "[whole]" + FilterText.Spots(spots, w, h, "whole", "spotted") + ";";
            steps.Clear();
        }
        if (o.FlipX) steps.Add("hflip");
        if (o.FlipY) steps.Add("vflip");
        steps.Add("setpts=PTS-STARTPTS");
        var g = new StringBuilder(before + (before.Length > 0 ? "[spotted]" : "[0:V:0]") + FilterText.Chain(steps) + "[a]");
        string now = "a";
        if (o.Play == MovingPlay.Backward) { g.Append($";[{now}]reverse[b]"); now = "b"; }
        else if (o.Play == MovingPlay.ThereAndBack) {
            // There, then back without the two turning pictures a second time (the old app's graph): the way back leaves out
            // the last picture, which was just shown, and the first, which the next round begins with.
            string back = MovingOptions.TurnsOnce(o.OneWay(seconds)) ? "trim=start_frame=1,setpts=PTS-STARTPTS,reverse,trim=start_frame=1,setpts=PTS-STARTPTS" : "reverse";
            g.Append($";[{now}]split[b1][b2];[b2]{back}[b3];[b1][b3]concat=n=2:v=1:a=0[b]");
            now = "b";
        }
        // The end melts into the beginning, as in the old app (AppendBlend): of exactly `all` pictures the first k go to the end,
        // where start picture j-1 shows by j/(k+1) (j = 1..k). The head has one more copy of its first picture in front, which
        // the fade shows at 0 (it shows its first picture unmixed). A short read is padded with its last picture, a long one cut.
        int all = o.Whole(seconds), k = o.Melt(all, o.Rate);
        if (k >= 1) {
            string rate = o.Rate.ToString(Inv);
            g.Append($";[{now}]settb=1/{rate},setpts=N,fps={rate},tpad=stop_mode=clone:stop=3,trim=end_frame={all},setpts=PTS-STARTPTS,split[c1][c2];" +
                $"[c1]trim=start_frame={k},setpts=PTS-STARTPTS,fps={rate},settb=AVTB[c3];" +
                $"[c2]trim=end_frame={k},setpts=PTS-STARTPTS,fps={rate},tpad=start=1:start_mode=clone,settb=AVTB[c4];" +
                $"[c3][c4]xfade=transition=fade:duration={N((k + 1) / (double)o.Rate)}:offset={N((all - 2 * k - 1) / (double)o.Rate)}[c]");
            now = "c";
        }
        if (o.Hold > 0) { g.Append($";[{now}]tpad=stop_mode=clone:stop_duration={N(o.Hold)}[d]"); now = "d"; }
        if (text) { g.Append($";[{now}]format=gbrp[e1];[1:v]format=rgba[e2];[e1][e2]overlay=0:0:format=gbrp[e]"); now = "e"; }
        if (o.Format == AppSettings.MovingGif) {
            // Fewer colors at a lower quality; the palette is made of the whole of every picture (the old app's
            // "palettegen=stats_mode=full"; it was made of what moves only).
            int colors = o.GifColors;
            g.Append($";[{now}]split[p1][p2];[p1]palettegen=stats_mode=full{(colors < 256 ? ":max_colors=" + colors.ToString(Inv) : "")}[p];[p2][p]paletteuse=dither={o.GifDither}:diff_mode=rectangle[out]");
        } else if (o.Format == AppSettings.MovingMp4) g.Append($";[{now}]" + FilterText.Chain(FilterText.ForH264(w, h)) + "[out]");
        else g.Append($";[{now}]format=yuv420p[out]");
        if (sound) g.Append(";[0:a:0]" + Tempo(o.Speed) + (request.SoundChain.Length > 0 ? "," + request.SoundChain : "") + "[sound]");
        return g.ToString();
    }

    // One step changes the pace by half at the least: slower takes several.
    static string Tempo(double speed) {
        var steps = new List<string>();
        while (speed < 0.5) { steps.Add("atempo=0.5"); speed /= 0.5; }
        steps.Add("atempo=" + N(speed));
        return string.Join(",", steps) + ",asetpts=PTS-STARTPTS";
    }

    // How far FFmpeg is, told one step at a time and never backward.
    sealed class Telling : IDisposable {
        readonly Action<double>? tell;
        readonly int expected;
        readonly Lock gate = new();
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        readonly Timer? creep;
        double shown;
        bool over;

        public Telling(Action<double>? tell, int expected) {
            this.tell = tell;
            this.expected = expected;
            if (tell == null) return;
            tell(0);
            double guess = Math.Max(1000, expected * 25.0);
            creep = new Timer(_ => Say(0.9 * (1 - Math.Exp(-clock.ElapsedMilliseconds / guess)), 0.01), null, 500, 500);
        }

        public void Line(string line) {
            if (tell != null && line.StartsWith("frame=", StringComparison.Ordinal) && int.TryParse(line.AsSpan(6).Trim(), NumberStyles.Integer, Inv, out int frame) && frame > 0)
                Say(Math.Min(0.99, frame / (double)expected), 1e-9);
        }

        void Say(double share, double least) {
            lock (gate) {
                if (over || share < shown + least) return;
                shown = share;
                try { tell!(share); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
            }
        }

        public void Dispose() { lock (gate) over = true; creep?.Dispose(); }
    }

    static void WriteText(MovingOptions o, int w, int h, string fontsFolder, string file) {
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap)) {
            canvas.Clear(SKColors.Transparent);
            MovingText.Draw(canvas, o, w, h, fontsFolder);
        }
        Pictures.SavePng(bitmap, file);
    }

    /// <summary>Hands the pictures of a moving WebP to FFmpeg, as plain pictures one after the other.</summary>
    internal static void Feed(Mpv.MovingPicture picture, long first, long count, Stream to, CancellationToken stop) {
        using var reader = picture.NewReader();
        if (reader == null) return;
        reader.Seek(first * picture.TickBytes);
        byte[] block = new byte[1 << 20];
        long left = count * picture.TickBytes;
        while (left > 0 && !stop.IsCancellationRequested) {
            int got = reader.Read(block.AsSpan(0, (int)Math.Min(block.Length, left)));
            if (got <= 0) break;
            to.Write(block, 0, got);
            left -= got;
        }
    }

    /// <summary>
    /// The pictures of a part, small and upright, for the window's preview: at most <paramref name="most"/> of them,
    /// evenly spread. Read by FFmpeg behind; a moving WebP by our own reader.
    /// </summary>
    public static List<SKBitmap> Preview(string ffmpeg, string source, Part part, int width, int height, int side, int most, double wantedRate, out double rate, CancellationToken stop) {
        IoGuard.AssertOffUi();
        double seconds = Math.Max(0.02, part.LengthMs / 1000), scale = Math.Min(1, (double)side / Math.Max(width, height));
        int w = Math.Max(2, (int)Math.Round(width * scale)), h = Math.Max(2, (int)Math.Round(height * scale));
        double r = rate = Math.Max(0.1, Math.Min(wantedRate, most / seconds));
        var list = new List<SKBitmap>();
        string arguments;
        Mpv.MovingPicture? moving = null;
        Action<Stream>? feed = null;
        if (source.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) {
            moving = Mpv.MovingPicture.Open(File.ReadAllBytes(source));
            if (moving == null) return list;
            var picture = moving;
            long first = Math.Clamp((long)(part.StartMs / 1000 * picture.TicksPerSecond), 0, Math.Max(0, picture.Ticks - 1)), count = Math.Max(1, Math.Min(picture.Ticks - first, (long)Math.Ceiling(seconds * picture.TicksPerSecond)));
            arguments = $"-f rawvideo -pix_fmt bgr0 -s {picture.Width}x{picture.Height} -r {N(picture.TicksPerSecond)} -i pipe:0";
            feed = to => Feed(picture, first, count, to, stop);
        } else arguments = "-ss " + N(Math.Max(0, part.StartMs / 1000 - 0.0005)) + " -t " + N(seconds) + " -i " + Ffmpeg.Quote(source);
        try {
            string arg = "-v error " + (feed == null ? "-nostdin " : "") + arguments + $" -an -sn -map 0:V:0 -vf fps={N(r)},scale={w}:{h}:flags=area -frames:v {most} -f rawvideo -pix_fmt bgra pipe:1";
            int bytes = w * h * 4;
            Ffmpeg.Read(ffmpeg, arg, stop, from => {
                while (list.Count < most) {
                    var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
                    int got = 0;
                    unsafe {
                        var into = new Span<byte>((void*)bitmap.GetPixels(), bytes);
                        while (got < bytes) { int n = from.Read(into[got..]); if (n <= 0) break; got += n; }
                    }
                    if (got < bytes) { bitmap.Dispose(); break; }
                    list.Add(bitmap);
                }
            }, feed);
            return list;
        } finally { moving?.Dispose(); }
    }
}
