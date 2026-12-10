using System.Globalization;
using AlbumPlayer.App;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

// After `mpvlight` (plain bilinear instead of the fine scaler cuts the work to a third or a quarter, but below half
// size it skips dots): can the picture be made smaller before anything else is done with it? The shader of
// AlbumPlayer.Core.Drawing on the brightness part of the stored picture (LUMA), so the color step, the look, the turn
// and the last scaling all work on fewer dots. And a turned picture: the turn drawn straight at the size it shows
// at ("fit": tried here, not taken into the program). Each is measured against the usual way, plain, with the
// look, and turned. No sound, hidden windows. What came of it is written at AlbumPlayer.Core.Drawing.
public static partial class MpvProbe {
    public static async Task Smaller() {
        string? file = Environment.GetEnvironmentVariable("GANJIK_SCENE_FILE") is { Length: > 0 } asked ? asked
            : TestMedia.RealFile("4K60p 테스트.mp4");
        if (file == null) { Say("      (no sample video: skipped)"); return; }
        Say($"== made smaller first: {Path.GetFileName(file)} ==");
        if (!await Task.Run(() => File.Exists(file)) || !await Task.Run(MpvLibrary.EnsureLoaded)) { Fail("no such file, or no libmpv"); return; }
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight));
        var look = new AdjustValues(AlbumPlayer.Core.Light.Encode(18, LightStyle.Soft), 8, 0, 0, 0);
        string folder = TempFolder();
        string Text(string name, string text) { string path = Path.Combine(folder, name); File.WriteAllText(path, text.Replace("\r\n", "\n")); return path; }
        var (lateLook, mainLook, turnFile, smaller) = await Task.Run(() => (
            Text(Shaders.LookLateFile, Shaders.Texts[Shaders.LookLateFile]),
            Text(Shaders.LookFile, Shaders.Texts[Shaders.LookFile]),
            Text(Shaders.TurnFile, Shaders.Texts[Shaders.TurnFile]),
            Text(Drawing.SmallerFile, Shaders.Texts[Drawing.SmallerFile])));
        string only = Environment.GetEnvironmentVariable("GANJIK_LIGHT_ONLY") ?? "";
        static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        const double storedW = 3840, storedH = 2160;

        (string Name, int W, int H)[] areas = [("fhd", 1920, 1080), ("laptop", 2560, 1440), ("window", 1280, 720)];
        foreach (var (name, pixelsWide, pixelsHigh) in areas) {
            if (only.Length > 0 && !only.Contains(name)) continue;
            var player = new Player();
            await player.Open(pixelsWide / 2.25, pixelsHigh / 2.25 + 31, false, new("mute", "yes"), new("audio-channels", "stereo"), new("sws-allow-zimg", "no"), new("cscale", "bilinear"));
            await player.Events.Ready.Task;
            for (int i = 0; i < 400 && !player.Events.VoConfigured; i++) await Task.Delay(5);
            await player.Load(file, "start=30");
            await Task.Delay(1500);
            double areaW = player.Events.OsdW, areaH = player.Events.OsdH;
            Say($"   -- {name}: the video area is {areaW}x{areaH}");

            foreach (var (state, withLook, degrees) in new[] { ("plain", false, 0), ("look", true, 0), ("turned 20", true, 20), ("turned 5", true, 5) }) {
                if (name == "window" && degrees != 0) continue;
                // (Turned, it stays as big as it was.)
                var layout = new ViewLayout(new SizeD(areaW, areaH), storedW / storedH, new ViewPose(degrees));
                var place = layout.ForPlayer();
                double scale = layout.Picture.Width / storedW;
                string numbers = Shaders.Options(withLook ? look : AdjustValues.None, place);
                double part = scale <= 0.51 ? 0.5 : scale <= 0.625 ? 0.625 : scale <= 0.75 ? 0.75 : 0.875;
                Say($"      {state}: one stored dot is shown {scale:F3} wide");
                (int W, int H, int Stride, byte[] Data)? usual = null;

                foreach (string way in new[] { "usual", "bilinear", "smaller" }) {
                    bool plain = way == "usual", small = way == "smaller";
                    if (small && scale > 0.9) continue;
                    var files = new List<string>();
                    string opts = numbers;
                    if (small) { files.Add(smaller); opts += (opts.Length > 0 ? "," : "") + "gj_f=" + N(part); }
                    if (withLook) files.Add(degrees == 0 ? lateLook : mainLook);
                    if (degrees != 0) files.Add(turnFile);
                    await player.Do(s => {
                        s.Set("dscale", plain ? "hermite" : "bilinear"); s.Set("correct-downscaling", plain); s.Set("linear-downscaling", plain);
                        s.Set("keepaspect", degrees == 0);
                        if (opts.Length > 0) s.Set("glsl-shader-opts", opts);
                        s.Set("glsl-shaders", string.Join(";", files));
                        s.Set("pause", false);
                    });
                    await Task.Delay(1500);
                    double before = Number(await Soon(player.Get("frame-drop-count")));
                    await Task.Delay(2500);
                    double dropped = Number(await Soon(player.Get("frame-drop-count"))) - before;
                    double ms = 0;
                    string top = "";
                    if (await Soon(player.Get("vo-passes")) is Dictionary<string, object?> all && all.GetValueOrDefault("fresh") is List<object?> fresh) {
                        var parts = fresh.OfType<Dictionary<string, object?>>().Select(p => (Name: p.GetValueOrDefault("desc") as string ?? "?", Ms: Number(p.GetValueOrDefault("avg")) / 1e6)).ToList();
                        ms = parts.Sum(p => p.Ms);
                        top = string.Join(", ", parts.OrderByDescending(p => p.Ms).Take(4).Select(p => $"{p.Name} {p.Ms:F1}"));
                    }
                    // The same paused scene (without the look: it is the same in every way), against the usual way.
                    string apart = "";
                    if (state != "look") {
                        await player.Do(s => { s.Set("glsl-shaders", string.Join(";", files.Where(f => f != lateLook && f != mainLook))); s.Set("pause", true); });
                        for (int attempt = 0; attempt < 2; attempt++) {
                            await Soon(player.Ask("seek", "40", "absolute+exact"));
                            await Task.Delay(1500);
                            var shot = await Soon(player.Shot());
                            if (shot is not { } now) { apart = "; no picture"; continue; }
                            if (plain) { usual = now; await SavePicture(now, $"small-{name}-{state.Replace(" ", "")}-{way}"); break; }
                            if (usual is not { } u || u.Data.Length != now.Data.Length) { apart = "; not the same size as the usual picture"; break; }
                            long sum = 0; int over8 = 0, most = 0;
                            for (int k = 0; k < u.Data.Length; k++) { if ((k & 3) == 3) continue; int d = Math.Abs(u.Data[k] - now.Data[k]); sum += d; if (d > 8) over8++; if (d > most) most = d; }
                            double mean = sum / (u.Data.Length * 0.75);
                            apart = $"; from the usual picture {mean:F2} of 255 on average, {over8 * 100.0 / (u.Data.Length * 0.75):F2}% by more than 8, {most} at most";
                            if (mean < 20 || attempt == 1) { await SavePicture(now, $"small-{name}-{state.Replace(" ", "")}-{way.Replace("+", "")}"); break; }
                        }
                    }
                    Say($"         {way,-12}{(small ? $" (to {part})" : "")}: {ms:F1} ms, {dropped:F0} of 150 left out ({top}){apart}");
                }
            }
            await Soon(player.Close().ContinueWith(_ => (object?)null), 8000);
            await Task.Delay(1500);
        }
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }
}
