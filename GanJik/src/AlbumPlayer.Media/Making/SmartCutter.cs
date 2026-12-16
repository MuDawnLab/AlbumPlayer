using System.Globalization;
using System.Text;
using System.Text.Json;
using AlbumPlayer.Core;

namespace AlbumPlayer.Media;

/// <summary>How a fast and exact cut went: made; not made because this video or this PC can't be cut that way (it is then made exactly,
/// and the person told so in one line); or failed.</summary>
public enum SmartEnd { Made, Fallback, Failed }

/// <param name="Why">Why it fell back (for the error log): "kind", "keys", "clock", "encoder", "copy", "join", "check".</param>
/// <param name="Pieces">Where each part really begins and ends in the original (milliseconds), in order.</param>
/// <param name="SubtitlesLeft">The original's subtitles could not be joined, so they were left out.</param>
public sealed record SmartOutcome(SmartEnd End, string Why, IReadOnlyList<Part> Pieces, bool SubtitlesLeft = false) {
    public static SmartOutcome Back(string why) => new(SmartEnd.Fallback, why, []);
}

/// <summary>
/// Runs the fast and exact cut (<see cref="SmartCut"/>): reads the original's packets around each cut, makes the stretches before the
/// first and after the last key picture of each part again with the same kind of video, copies the rest, checks every stretch as it is
/// written, and joins them with the sound made again in one piece. When this video or this PC can't do it the same way (another kind of video,
/// no encoder that makes a matching stretch, a stretch that does not come out right), it says so and the caller makes the part exactly.
/// What it writes goes only into the hidden files it is handed (beside the new file, in the list of cuts being written).
/// </summary>
public sealed class SmartCutter {
    readonly string ffmpeg, ffprobe;
    // The HEVC encoder that made a matching stretch last in this run (tried first next time).
    static SmartCut.Encoder? lastHevc;
    const int StepTimeoutMs = 6 * 3600 * 1000;

    public SmartCutter(string ffmpeg, string ffprobe) {
        this.ffmpeg = ffmpeg;
        this.ffprobe = ffprobe;
    }

    /// <summary>What the original is, read once.</summary>
    sealed record Facts(double Start, SmartCodec Codec, string? Tag, int TbNum, int TbDen, int Width, int Height, int Rotation, int SoundTracks, bool Subtitles);

    /// <param name="parts">The parts to keep, in order (milliseconds on the player's clock).</param>
    /// <param name="temp">The new file (hidden, there already; its ending says its kind, the original's).</param>
    /// <param name="work">Makes this many hidden files beside the new one for the stretches.</param>
    /// <param name="h264Order">The H.264 encoders in the order they are tried (the one found to work here first).</param>
    /// <param name="quality">The made stretches' quality, 0..100.</param>
    /// <param name="searchSeconds">How far after a part's start (and before its end) a key picture is looked for.</param>
    /// <param name="soundChain">The sound's filters ("" for none).</param>
    public SmartOutcome Make(string source, IReadOnlyList<Part> parts, string temp, Func<int, IReadOnlyList<string>> work,
        IReadOnlyList<SmartCut.Encoder> h264Order, int quality, double searchSeconds, string soundChain, CancellationToken stop, Action<double> share) {
        if (parts.Count == 0) return SmartOutcome.Back("kind");
        var facts = Read(source, stop);
        if (facts == null || facts.Codec == SmartCodec.None || !SmartCut.FileKindFits(temp)) return SmartOutcome.Back("kind");
        var headers = Trace(source, stop) is { } htrace ? SmartCut.HeadersOf(htrace, facts.Codec) : null;
        if (headers == null || !SmartCut.CanMake(facts.Codec, headers)) { Note("kind: " + (headers?.ToString() ?? "headers not read")); return SmartOutcome.Back("kind"); }

        // The plan of each part, from the packets around its ends.
        var plans = new List<SmartPlan>();
        foreach (var part in parts) {
            stop.ThrowIfCancellationRequested();
            double a = facts.Start + part.StartMs / 1000, b = facts.Start + part.EndMs / 1000;
            List<VideoPacket> nearStart, nearEnd;
            if (b - a <= 2 * searchSeconds) nearStart = nearEnd = Packets(source, a - 20, b + 5, stop);
            else { nearStart = Packets(source, a - 20, a + searchSeconds, stop); nearEnd = Packets(source, b - searchSeconds, b + 5, stop); }
            var plan = SmartCut.Plan(nearStart, nearEnd, a, b, searchSeconds);
            if (plan == null) { Note("keys: no plan for " + part); return SmartOutcome.Back("keys"); }
            plans.Add(plan);
        }
        if (SmartCut.LeadFor(plans) is not { } lead) { Note("clock: the lead does not fit"); return SmartOutcome.Back("clock"); }
        long leadTicks = (long)Math.Round(lead * facts.TbDen / Math.Max(1, facts.TbNum));
        string filters = SmartCut.StretchFilters(facts.Codec, headers, leadTicks);

        int stretches = plans.Sum(p => p.Pieces.Count);
        bool subtitlePieces = facts.Subtitles && plans.Count > 1;
        var files = work(stretches + (subtitlePieces ? plans.Count : 0));
        string list = Path.Combine(Path.GetTempPath(), "albumplayer-smart-" + Guid.NewGuid().ToString("N")[..12] + ".txt");
        string subtitleList = list[..^4] + "-subs.txt";
        try {
            // How far it is: the stretches are the first 70 parts in a hundred (a copied second counts a tenth of a made one), the join the rest.
            double weight = Math.Max(1e-6, plans.SelectMany(p => p.Pieces).Sum(p => p.Seconds * (p.Made ? 1 : 0.1)));
            double done = 0;
            var encoders = facts.Codec == SmartCodec.H264 ? h264Order.ToList() : SmartCut.HevcOrder(headers.BitDepth).ToList();
            if (facts.Codec == SmartCodec.Hevc && lastHevc is { } known && encoders.Remove(known)) encoders.Insert(0, known);
            if (Ffmpeg.Making?.SoftOnly() == true) encoders = encoders.Where(e => !SmartCut.IsHardware(e)).Concat(encoders.Where(SmartCut.IsHardware)).ToList();
            var joined = new List<(string, double)>();
            int n = 0;
            foreach (var plan in plans) {
                foreach (var piece in plan.Pieces) {
                    stop.ThrowIfCancellationRequested();
                    string into = files[n++];
                    double from = done;
                    Action<string> along = line => {
                        if (CutRules.Written(line) is { } s) share(0.7 * (from + Math.Min(s, piece.Seconds) * (piece.Made ? 1 : 0.1)) / weight);
                    };
                    if (piece.Made) {
                        bool made = false;
                        for (int e = 0; e < encoders.Count && !made; e++) {
                            stop.ThrowIfCancellationRequested();
                            var encoder = encoders[e];
                            string arguments = SmartCut.MakeArguments(source, piece.From - facts.Start, plan.FrameSeconds, piece.Frames,
                                SmartCut.PictureChain(encoder, headers), SmartCut.EncoderArguments(encoder, headers, quality, facts.Width, facts.Height), filters, into);
                            var (exit, errors) = Ffmpeg.RunLines(ffmpeg, arguments, StepTimeoutMs, stop, along);
                            string why = exit != 0 ? "exit " + exit + ": " + Last(errors) : MadeWrong(into, piece.Frames, facts.Codec, headers, stop);
                            if (why.Length == 0) {
                                made = true;
                                // (The encoder that worked is tried first for the next stretch.)
                                if (e > 0) { encoders.RemoveAt(e); encoders.Insert(0, encoder); }
                                if (facts.Codec == SmartCodec.Hevc) lastHevc = encoder;
                                break;
                            }
                            Note(encoder + ": " + why);
                            Empty(into);
                        }
                        if (!made) return SmartOutcome.Back("encoder");
                    } else {
                        var (exit, errors) = Ffmpeg.RunLines(ffmpeg, SmartCut.CopyArguments(source, facts.Start, piece.From, piece.To, plan.FrameSeconds, facts.Codec, into),
                            StepTimeoutMs, stop, along);
                        var written = exit == 0 ? Written(into, stop) : [];
                        if (exit != 0 || !SmartCut.CopiedRight(written, piece, plan.LastBeforeEndKey, plan.FrameSeconds)) {
                            Note("copy " + piece + ": exit " + exit + ", " + written.Count + " packets " + Last(errors));
                            return SmartOutcome.Back("copy");
                        }
                    }
                    joined.Add((into, piece.Seconds));
                    done += piece.Seconds * (piece.Made ? 1 : 0.1);
                    share(0.7 * done / weight);
                }
            }
            File.WriteAllText(list, SmartCut.ListText(joined), new UTF8Encoding(false));

            // The parts' subtitles, each into a file of the original's kind, joined beside the pictures.
            bool subtitles = facts.Subtitles;
            if (subtitlePieces) {
                string kind = Path.GetExtension(source).ToLowerInvariant() switch { ".mkv" => "matroska", ".mov" => "mov", _ => "mp4" };
                var subs = new List<(string, double)>();
                for (int i = 0; i < plans.Count && subtitles; i++) {
                    string into = files[stretches + i];
                    var (exit, _, errors) = Ffmpeg.Run(ffmpeg, SmartCut.SubtitleArguments(source, plans[i].Start - facts.Start, plans[i].End - plans[i].Start, into, kind), StepTimeoutMs, stop, quiet: true);
                    if (exit != 0) { Note("subtitles: " + Last(errors)); subtitles = false; }
                    subs.Add((into, plans[i].End - plans[i].Start));
                }
                if (subtitles) File.WriteAllText(subtitleList, SmartCut.ListText(subs), new UTF8Encoding(false));
            }

            double total = plans.Sum(p => p.End - p.Start);
            var spans = plans.Select(p => (p.Start - facts.Start, p.End - p.Start)).ToList();
            bool madeAny = plans.Any(p => p.Pieces.Any(x => x.Made));
            int timescale = facts.TbNum == 1 ? facts.TbDen : 0;
            Action<string> joining = line => { if (CutRules.Written(line) is { } s) share(0.7 + 0.3 * Math.Clamp(s / Math.Max(0.001, total), 0, 1)); };
            bool left = false;
            for (int attempt = 0; attempt < 2; attempt++) {
                bool withSubs = subtitles && attempt == 0;
                if (attempt == 1) { if (!subtitles) break; left = true; Empty(temp); }
                string arguments = SmartCut.JoinArguments(list, source, spans, facts.SoundTracks, withSubs, subtitlePieces ? subtitleList : null, facts.Rotation,
                    facts.Codec, madeAny, facts.Tag, timescale, soundChain, temp);
                var (exit, errors) = Ffmpeg.RunLines(ffmpeg, arguments, StepTimeoutMs, stop, joining);
                if (exit == 0) {
                    var probed = Ffmpeg.Probe(ffprobe, temp, stop);
                    if (probed is { DurationMs: > 0 } && Math.Abs(probed.DurationMs / 1000 - total) <= Math.Max(0.5, 3 * plans[0].FrameSeconds)) {
                        if (facts.Subtitles && !withSubs) left = true;
                        var pieces = plans.Select(p => new Part((p.Start - facts.Start) * 1000, (p.End - facts.Start) * 1000)).ToList();
                        return new SmartOutcome(SmartEnd.Made, "", pieces, left);
                    }
                    Note("join: the new video is " + (probed?.DurationMs / 1000) + " s, not " + total);
                } else Note("join: " + Last(errors));
                if (!withSubs) break;
            }
            return SmartOutcome.Back("join");
        } finally {
            foreach (string file in new[] { list, subtitleList })
                try { File.Delete(file); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
        }
    }

    // Why a made stretch is not right ("" when it is): its pictures, and its headers against the original's.
    string MadeWrong(string file, int frames, SmartCodec codec, SmartCut.Headers wanted, CancellationToken stop) {
        var packets = Written(file, stop);
        if (!SmartCut.MadeRight(packets, frames)) return packets.Count + " packets for " + frames + " pictures, or out of order";
        var got = Trace(file, stop) is { } trace ? SmartCut.HeadersOf(trace, codec) : null;
        if (got == null) return "headers not read";
        return got.Fits(wanted) ? "" : "headers " + got + " for " + wanted;
    }

    // The headers written out field by field. Every line is kept (a run's error text is cut short, and the fields that matter come late).
    string? Trace(string file, CancellationToken stop) {
        var lines = new StringBuilder();
        bool ok = Ffmpeg.Read(ffmpeg, SmartCut.HeadersArguments(file), stop, read: output => output.CopyTo(Stream.Null), quiet: true,
            said: line => { lock (lines) if (lines.Length < 4_000_000) lines.Append(line).Append('\n'); });
        lock (lines) return ok ? lines.ToString() : null;
    }

    List<VideoPacket> Written(string file, CancellationToken stop) {
        var (exit, output, _) = Ffmpeg.Run(ffprobe, SmartCut.WrittenArguments(file), 120000, stop, quiet: true);
        return exit == 0 ? SmartCut.Packets(Encoding.UTF8.GetString(output)) : [];
    }

    List<VideoPacket> Packets(string source, double from, double to, CancellationToken stop) {
        var (exit, output, _) = Ffmpeg.Run(ffprobe, SmartCut.PacketArguments(source, from, to), 120000, stop, quiet: true);
        return exit == 0 ? SmartCut.Packets(Encoding.UTF8.GetString(output)) : [];
    }

    Facts? Read(string source, CancellationToken stop) {
        try {
            var (exit, output, _) = Ffmpeg.Run(ffprobe, SmartCut.FactsArguments(source), 60000, stop, quiet: true);
            if (exit != 0) return null;
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            double start = 0;
            if (root.TryGetProperty("format", out var format) && format.TryGetProperty("start_time", out var st) &&
                double.TryParse(st.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && double.IsFinite(s)) start = s;
            JsonElement? video = null;
            int sounds = 0;
            bool subtitles = false;
            if (root.TryGetProperty("streams", out var streams))
                foreach (var stream in streams.EnumerateArray()) {
                    string type = stream.TryGetProperty("codec_type", out var t) ? t.GetString() ?? "" : "";
                    bool picture = stream.TryGetProperty("disposition", out var d) && d.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1;
                    if (type == "video" && video == null && !picture) video = stream.Clone();
                    else if (type == "audio") sounds++;
                    else if (type == "subtitle") subtitles = true;
                }
            if (video is not { } v) return null;
            string codec = v.TryGetProperty("codec_name", out var c) ? c.GetString() ?? "" : "";
            string? tag = v.TryGetProperty("codec_tag_string", out var tg) ? tg.GetString() : null;
            int tbNum = 1, tbDen = 1;
            if (v.TryGetProperty("time_base", out var tb) && tb.GetString() is { } tbs && tbs.Split('/') is [var top, var under]) {
                int.TryParse(top, NumberStyles.Integer, CultureInfo.InvariantCulture, out tbNum);
                int.TryParse(under, NumberStyles.Integer, CultureInfo.InvariantCulture, out tbDen);
            }
            int width = v.TryGetProperty("width", out var w) ? w.GetInt32() : 0, height = v.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
            int rotation = 0;
            if (v.TryGetProperty("side_data_list", out var sides))
                foreach (var side in sides.EnumerateArray())
                    if (side.TryGetProperty("rotation", out var r) && r.ValueKind == JsonValueKind.Number) rotation = (int)Math.Round(r.GetDouble());
            if (tbNum <= 0 || tbDen <= 0 || width <= 0 || height <= 0) return null;
            return new Facts(start, SmartCut.CodecOf(codec), tag, tbNum, tbDen, width, height, rotation, sounds, subtitles);
        } catch (Exception problem) when (problem is JsonException or InvalidOperationException or IOException or TimeoutException or System.ComponentModel.Win32Exception) {
            ErrorLog.Quiet(problem);
            return null;
        }
    }

    // What one try wrote goes before the next writes (the file is hidden and stays: "-truncate 0").
    static void Empty(string file) {
        try { using var stream = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.None); stream.SetLength(0); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { ErrorLog.Quiet(problem); }
    }

    static void Note(string what) => ErrorLog.Note("Cutting quickly and exactly", what);

    static string Last(string errors) => string.Join(" / ", errors.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(3));
}
