using AlbumPlayer.App;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

// A 4K video on a screen that is not 4K: how can it be drawn with less work for the graphics card, and what does
// the picture lose? Measured on the real player with a local 4K sample file (or GANJIK_SCENE_FILE),
// in video areas of several sizes. For each way: what the graphics card spends on one scene (16.7 ms is all there
// is at 60 scenes a second), scenes left out in three seconds, and how far a paused scene is from the same scene
// drawn the usual way. No sound, hidden windows.
public static partial class MpvProbe {
    public static async Task Lighter() {
        string? file = Environment.GetEnvironmentVariable("GANJIK_SCENE_FILE") is { Length: > 0 } asked ? asked
            : TestMedia.RealFile("4K60p 테스트.mp4");
        if (file == null) { Say("      (no sample video: skipped)"); return; }
        Say($"== lighter ways to draw {Path.GetFileName(file)} on a smaller screen ==");
        if (!await Task.Run(() => File.Exists(file)) || !await Task.Run(MpvLibrary.EnsureLoaded)) { Fail("no such file, or no libmpv"); return; }
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight));
        // The brightness-and-contrast shader as the large view loads it while the picture is shown smaller than stored.
        var look = new AdjustValues(AlbumPlayer.Core.Light.Encode(18, LightStyle.Soft), 8, 0, 0, 0);
        string lateShader = await Task.Run(() => {
            string late = Path.Combine(TempFolder(), Shaders.LookLateFile);
            File.WriteAllText(late, Shaders.Texts[Shaders.LookLateFile].Replace("\r\n", "\n"));
            return late;
        });
        string lookOptions = Shaders.Options(look, PlayerPlacement.Plain);
        string only = Environment.GetEnvironmentVariable("GANJIK_LIGHT_ONLY") ?? "";

        (string Name, int W, int H)[] areas = [("fhd", 1920, 1080), ("laptop", 2560, 1440), ("window", 1280, 720), ("small", 960, 540)];
        foreach (var (name, pixelsWide, pixelsHigh) in areas) {
            if (only.Length > 0 && !only.Contains(name)) continue;
            var player = new Player();
            await player.Open(pixelsWide / 2.25, pixelsHigh / 2.25 + 31, false, new("mute", "yes"), new("audio-channels", "stereo"), new("sws-allow-zimg", "no"), new("cscale", "bilinear"));
            await player.Events.Ready.Task;
            for (int i = 0; i < 400 && !player.Events.VoConfigured; i++) await Task.Delay(5);
            await player.Load(file, "start=30");
            await Task.Delay(1500);
            Say($"   -- {name}: the video area is {player.Events.OsdW}x{player.Events.OsdH}");
            (int W, int H, int Stride, byte[] Data)? usual = null;

            async Task Try(string what, string words, (string Name, string Value)[] set, bool keep = false) {
                foreach (var (option, value) in set) await player.Do(s => s.Set(option, value));
                var lines = new List<string>();
                foreach (bool withLook in new[] { false, true }) {
                    await player.Do(s => { s.Set("glsl-shader-opts", lookOptions); s.Set("glsl-shaders", withLook ? lateShader : ""); });
                    await player.Do(s => s.Set("pause", false));
                    await Task.Delay(1800);
                    double before = Number(await Soon(player.Get("frame-drop-count")));
                    await Task.Delay(3000);
                    double dropped = Number(await Soon(player.Get("frame-drop-count"))) - before;
                    double ms = 0;
                    string top = "";
                    if (await Soon(player.Get("vo-passes")) is Dictionary<string, object?> all && all.GetValueOrDefault("fresh") is List<object?> fresh) {
                        var parts = fresh.OfType<Dictionary<string, object?>>().Select(p => (Name: p.GetValueOrDefault("desc") as string ?? "?", Ms: Number(p.GetValueOrDefault("avg")) / 1e6)).ToList();
                        ms = parts.Sum(p => p.Ms);
                        top = string.Join(", ", parts.OrderByDescending(p => p.Ms).Take(3).Select(p => $"{p.Name} {p.Ms:F1}"));
                    }
                    lines.Add($"{(withLook ? "with the look" : "as it is")} {ms:F1} ms, {dropped:F0} of 180 left out ({top})");
                }
                // The same paused scene, to see what the picture loses.
                await player.Do(s => s.Set("glsl-shaders", ""));
                await player.Do(s => s.Set("pause", true));
                await Soon(player.Ask("seek", "40", "absolute+exact"));
                await Task.Delay(1200);
                var shot = await Soon(player.Shot());
                string apart = "";
                if (shot is { } now) {
                    if (keep) usual = now;
                    else if (usual is { } u && u.Data.Length == now.Data.Length) {
                        long sum = 0; int over8 = 0, most = 0;
                        for (int k = 0; k < u.Data.Length; k++) { if ((k & 3) == 3) continue; int d = Math.Abs(u.Data[k] - now.Data[k]); sum += d; if (d > 8) over8++; if (d > most) most = d; }
                        apart = $"; from the usual picture {sum / (u.Data.Length * 0.75):F2} of 255 on average, {over8 * 100.0 / (u.Data.Length * 0.75):F2}% by more than 8, {most} at most";
                    }
                    await SavePicture(now, $"light-{name}-{what}");
                }
                Say($"      {what} ({words}): {string.Join("; ", lines)}{apart}");
                await player.Do(s => s.Set("pause", false));
            }

            (string, string)[] usualWay = [("dscale", "hermite"), ("correct-downscaling", "yes"), ("linear-downscaling", "yes")];
            await Try("usual", "hermite, corrected, in linear light", usualWay, keep: true);
            await Try("notlinear", "hermite, corrected", [("dscale", "hermite"), ("correct-downscaling", "yes"), ("linear-downscaling", "no")]);
            await Try("bare", "hermite alone", [("dscale", "hermite"), ("correct-downscaling", "no"), ("linear-downscaling", "no")]);
            await Try("bilinear", "bilinear alone", [("dscale", "bilinear"), ("correct-downscaling", "no"), ("linear-downscaling", "no")]);
            await Try("box", "box, corrected", [("dscale", "box"), ("correct-downscaling", "yes"), ("linear-downscaling", "no")]);
            await Try("again", "the usual way once more", usualWay);
            await Soon(player.Close().ContinueWith(_ => (object?)null), 8000);
            await Task.Delay(1500);
        }
        AppState.UseForChecks(SettingsSnapshot.Empty);
    }

    // An answer that does not come is not waited for: one unanswered question must not hold the whole measurement.
    static async Task<T?> Soon<T>(Task<T> task, int ms = 6000) => await Task.WhenAny(task, Task.Delay(ms)) == task ? await task : default;

    static double Number(object? value) => value switch { double d => d, long l => l, _ => -1 };

    static async Task SavePicture((int W, int H, int Stride, byte[] Data) shot, string name) {
        string file = Path.Combine(OutFolder, name + ".png");
        await Task.Run(() => {
            Directory.CreateDirectory(OutFolder);
            using var bitmap = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(shot.W, shot.H, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque));
            for (int y = 0; y < shot.H; y++) System.Runtime.InteropServices.Marshal.Copy(shot.Data, y * shot.Stride, bitmap.GetPixels() + y * bitmap.RowBytes, shot.W * 4);
            using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(file);
            data.SaveTo(stream);
        });
    }
}
