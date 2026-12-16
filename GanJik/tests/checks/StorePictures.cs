using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
using AlbumPlayer.App.Faces;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;
using SkiaSharp;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;
using CorePlace = AlbumPlayer.Core.Place;

namespace AlbumPlayer.Checks;

/// <summary>
/// The pictures of the README and the Store's page, Korean and English, light: the album, making a thumbnail, the player,
/// the brightness side by side, a part of a video marked, making a GIF, similar photos, faces, tags, the queue, taking a
/// drive out, and the settings' formulas and AI chapters; for the README a few seconds of the album while a tile plays,
/// and the WebP the GIF window made. Not a check.
/// The files are a demo collection of Pexels photos and videos kept outside the repository (see <see cref="DemoRoot"/>),
/// in topic folders. A run links them (or copies them) into an album folder of its own beside them, under the topic's
/// Korean or English name, and keeps the app's records there too; both are deleted afterwards. Drives are virtual, and
/// no other drive of this PC is looked at. Pictures go to out\store-ko and out\store-en.
/// </summary>
public static partial class StorePictures {
    const double Wide = 1280, High = 720;
    static Task<bool> Until(Func<bool> done, int ms = 20000) => MadeUp.Until(done, ms);

    sealed record Media(string Path, int Width, int Height, double LengthMs, string Key, string Topic) { public bool Tall => Height > Width; }

    // "14851392_1080_1920_30fps.mp4" is 14851392; a name the person gave stays as it is.
    static string KeyOf(string file) {
        string stem = Path.GetFileNameWithoutExtension(file);
        int cut = stem.IndexOf('_');
        return cut > 0 && stem[..cut].All(char.IsAsciiDigit) ? stem[..cut] : stem;
    }

    /// <summary>
    /// The demo collection: the folder named by the ALBUMPLAYER_DEMO environment variable, or else by the first line of
    /// App\.demo-media.txt (kept out of the repository, so no one's own folder is written into the source). Under it,
    /// pexels\사진\&lt;topic&gt; and pexels\영상\&lt;topic&gt; hold the photos and videos. Null when there is none.
    /// </summary>
    static string? DemoRoot() {
        string? asked = Environment.GetEnvironmentVariable("ALBUMPLAYER_DEMO");
        if (string.IsNullOrWhiteSpace(asked)) {
            string note = Path.Combine(TestMedia.Root(), ".demo-media.txt");
            if (File.Exists(note)) asked = File.ReadLines(note).Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0);
        }
        return !string.IsNullOrWhiteSpace(asked) && Directory.Exists(Path.Combine(asked, "pexels")) ? Path.GetFullPath(asked) : null;
    }

    // The topic folders of the collection, in Korean, and their English names in the English album.
    static readonly Dictionary<string, string> TopicNames = new(StringComparer.OrdinalIgnoreCase) {
        ["여행"] = "Travel", ["바다"] = "Sea", ["산"] = "Mountains", ["풍경"] = "Landscapes", ["도시"] = "City", ["밤 풍경"] = "Night",
        ["꽃"] = "Flowers", ["음식"] = "Food", ["카페"] = "Cafes", ["반려동물"] = "Pets", ["운동"] = "Sports", ["축제"] = "Festivals",
        ["친구들"] = "Friends", ["결혼식"] = "Wedding", ["스냅 사진"] = "Portrait shoots", ["집"] = "Home",
    };
    static string TopicName(string topic, bool korean) => korean ? topic : TopicNames.TryGetValue(topic, out var en) ? en : topic;

    // Names for the files whose names show in the pictures (window titles, the compare window, the queue), by Pexels number.
    // Every other file keeps its downloaded name.
    static readonly Dictionary<string, (string Ko, string En)> Names = new(StringComparer.OrdinalIgnoreCase) {
        ["17637888"] = ("사바나의 저녁", "Savanna evening"),
        ["16573252"] = ("막대기 물고 뛰는 강아지", "Dog with a stick"),
        ["4029316"] = ("밤의 창문", "Window at night"),
        ["12570193"] = ("비 오는 밤길", "Rainy night road"),
        ["4995327"] = ("시골길 자전거", "Country bike ride"),
        ["18757923"] = ("바위산", "Rocky mountain"),
        ["19224196"] = ("밤 드라이브", "Night drive"),
        ["9806390"] = ("위에서 본 파도", "Waves from above"),
        ["6950167"] = ("커피 내리기", "Pouring coffee"),
        ["13668983"] = ("세수하는 고양이", "Cat washing up"),
        ["11677590"] = ("도시의 밤", "City at night"),
        ["17086197"] = ("해변 파도", "Beach waves"),
        ["8416261"] = ("바람에 흔들리는 꽃", "Flowers in the wind"),
    };

    // ----- which file each picture shows (Pexels numbers) -----
    // 1: the same paused scene twice, at 0 and with the brightness raised: a dark scene with a bright part. The first is
    // "1 brightness", the second keeps its number in its name. The scene of each, in ms.
    static readonly (string Key, double SceneMs)[] Bright = [("12570193", 6000), ("4029316", 13000)];
    // The type and level of the right one: [See in the dark] brings out the dark and leaves the bright part as it is.
    const LightStyle BrightStyle = LightStyle.Dark;
    const int Lift = 80;
    // 2: the player, with thumbnails of its own in the right column. 4: making a thumbnail of the same file.
    const string PlayerKey = "17637888";
    static readonly double[] PlayerCovers = [9000, 17500, 26500];
    // 5: making a GIF, and the WebP for the README: a short scene that moves a lot, from and to (ms), where the preview stands still.
    const string GifKey = "16573252";
    const double GifFrom = 2636, GifTo = 4938, GifStill = 3000;
    const int GifSide = 480;
    // 7: a part of a video marked (from, to, and where the picture stands), a video whose scenes change.
    const string EditKey = "4995327";
    const double EditFrom = 7000, EditTo = 18000, EditAt = 15000;
    // 3 and 8: the album; the newest files first. These come first, in this order, then the topics take turns.
    static readonly string[] AlbumFirst = [
        "8416261", "17657612", "11385490", "31399346", "17637888", "1207513", "13668983", "12913663", "16922421", "16573252",
        "11015089", "18231765", "6950167", "12018676", "17512580", "18757923", "1503520", "11677590", "10397064"];
    // One thumbnail each, at that scene and that many cells wide: wide videos two cells, tall ones one; photos two or one.
    static readonly (string Key, double SceneMs, int Cells)[] Thumbnails = [
        ("16573252", 4900, 3), ("13668983", 3000, 1), ("6950167", 26000, 2), ("18757923", 4000, 2), ("11677590", 6000, 2),
        ("17086197", 3000, 1), ("31399346", 0, 2), ("16922421", 0, 2), ("8416261", 9600, 3)];
    const int AlbumTile = 88;
    // The part a thumbnail moves in, chosen by looking at the video: no cut, no shake, and where it goes back to its start the
    // picture goes on as if it had not (the flowers sway on in the wind from where they were). From, in ms; seconds.
    static readonly Dictionary<string, (double FromMs, double Seconds)> MovingParts = new() {
        ["16573252"] = (2636, 2.302),
        ["8416261"] = (7640, 4.07),
    };
    // 8: the tile the mouse rests on in the moving album: a still camera and a part that loops without a jump. (The dog's camera
    // follows it, so the bushes behind jump back where its part starts again.)
    const string HoverKey = "8416261";
    // 6: taking a drive out, over this topic folder.
    const string EjectTopic = "여행";
    // 11: tags: this topic folder, these tiles chosen, and the tags already there.
    const string TagTopic = "바다";
    static readonly (string Ko, string En)[] Tags = [("바다", "Sea"), ("여름 휴가", "Summer trip"), ("노을", "Sunset"), ("가 보고 싶은 곳", "Places to go")];
    // 15: these two topic folders seen together on one page.
    static readonly (string First, string Second) Together = ("꽃", "반려동물");
    // 9 and 10: similar photos and faces look in this folder (the photo shoots: the same people, one place, many pictures).
    const string ShootTopic = "스냅 사진";
    // 12: the queue: these videos are copied to a backup folder, and the copying is paused.
    static readonly string[] QueueKeys = ["9806390", "18757923", "19224196", "11677590"];

    // What is in the collection's topic folders, in the order of the names; a file that can't be read is left out.
    static List<(string File, string Topic)> Collection(string root) {
        var list = new List<(string, string)>();
        foreach (string kind in new[] { "사진", "영상" }) {
            string folder = Path.Combine(root, "pexels", kind);
            if (!Directory.Exists(folder)) continue;
            foreach (string topic in Directory.GetDirectories(folder).OrderBy(d => d, NaturalNameComparer.Instance))
                foreach (string file in Directory.GetFiles(topic).OrderBy(f => Path.GetFileName(f), NaturalNameComparer.Instance))
                    if (FileKinds.Of(file) is MediaKind.Photo or MediaKind.Video or MediaKind.Animation) list.Add((file, Path.GetFileName(topic)));
        }
        return list;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string newName, string existing, nint security);

    // A second name for the same file where the drive allows it (no second copy), or else a copy.
    static bool Linked(string from, string to) {
        try {
            if (!CreateHardLink(to, from, 0)) File.Copy(from, to, true);
            return true;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { Say("      not linked: " + Path.GetFileName(from) + " " + problem.Message); return false; }
    }

    /// <summary>
    /// Every file of the collection in the album, in its topic's folder, under the name of what is on it where that is known.
    /// The dates the files were last changed are set so that, newest first, <see cref="AlbumFirst"/> come first and then the
    /// topics take turns: the album's first rows show a bit of everything. Returns every video and photo with its facts.
    /// </summary>
    static List<Media> Build(string root, string album, bool korean) {
        var taken = new List<Media>();
        string ffmpeg = TestMedia.Ffmpeg()!, ffprobe = TestMedia.Ffprobe()!;
        foreach (var (file, topic) in Collection(root)) {
            string key = KeyOf(file);
            string folder = Path.Combine(album, TopicName(topic, korean));
            Directory.CreateDirectory(folder);
            string name = Names.TryGetValue(key, out var n) ? (korean ? n.Ko : n.En) + Path.GetExtension(file) : Path.GetFileName(file);
            string to = Path.Combine(folder, name);
            if (File.Exists(to) || !Linked(file, to)) continue;
            try {
                if (AlbumPlayer.Media.MediaFactsReader.Read(to, ffmpeg, ffprobe) is { Width: > 0, Height: > 0 } facts)
                    taken.Add(new Media(to, facts.Width, facts.Height, facts.DurationMs, key, topic));
            } catch (Exception problem) { Say("      passed over: " + name + " " + problem.Message); }
        }
        // Copies such as a PC gathers, in the shoot's folder: one photo copied as it is, two saved again smaller. They make
        // the groups of [Similar photos] (the shoot's own pictures are all different shots).
        string shoot = Path.Combine(album, TopicName(ShootTopic, korean));
        var shots = taken.Where(m => m.Topic == ShootTopic && FileKinds.Of(m.Path) == MediaKind.Photo).Take(3).ToList();
        for (int i = 0; i < shots.Count; i++) {
            var m = shots[i];
            string to = Path.Combine(shoot, Path.GetFileNameWithoutExtension(m.Path) + (i == 0 ? (korean ? " - 복사본" : " - Copy") : (korean ? " (작게)" : " (small)")) + ".jpg");
            try {
                int wide = m.Width, high = m.Height;
                if (i == 0) File.Copy(m.Path, to, true);
                else {
                    using var whole = SKBitmap.Decode(m.Path);
                    wide = whole.Width * 3 / 5; high = whole.Height * 3 / 5;
                    using var small = whole.Resize(new SKImageInfo(wide, high), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                    using var encoded = small.Encode(SKEncodedImageFormat.Jpeg, 82);
                    File.WriteAllBytes(to, encoded.ToArray());
                }
                taken.Add(m with { Path = to, Width = wide, Height = high, Key = KeyOf(to) + (i == 0 ? "-copy" : "-small") });
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { Say("      no copy of " + Path.GetFileName(m.Path) + " " + problem.Message); }
        }
        // Newest first: the ones asked for, then one of each topic in turn.
        var order = new List<Media>();
        foreach (string key in AlbumFirst) if (taken.FirstOrDefault(m => m.Key == key) is { } first) order.Add(first);
        var queues = taken.Except(order).GroupBy(m => m.Topic).Select(g => new Queue<Media>(g)).ToList();
        while (queues.Any(q => q.Count > 0))
            foreach (var q in queues) if (q.Count > 0) order.Add(q.Dequeue());
        var newest = new DateTime(2026, 11, 30, 18, 0, 0, DateTimeKind.Local);
        for (int i = 0; i < order.Count; i++) {
            try { File.SetLastWriteTime(order[i].Path, newest.AddMinutes(-37 * i)); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
        }
        Say($"      the album: {taken.Count(m => FileKinds.Of(m.Path) == MediaKind.Video)} videos and {taken.Count(m => FileKinds.Of(m.Path) != MediaKind.Video)} photos in {taken.Select(m => m.Topic).Distinct().Count()} folders");
        return taken;
    }

    static MountedVolume Drive(string letter, uint serial, string label, double total, double free) => new() {
        Letter = letter, Serial = serial, TotalBytes = (long)(total * (1L << 30)), FreeBytes = (long)(free * (1L << 30)), FileSystem = "NTFS", Label = label, Kind = DriveKind.Fixed };

    // The window as it is, with the lists that are open over it, without the see-through edge around it. The caller disposes it.
    static async Task<SKBitmap?> Picture(Window window) {
        nint main = Handle(window);
        var picture = WindowTools.Capture(main);
        if (picture == null) return null;
        var rect = WindowTools.WindowRect(main);
        var client = WindowTools.ClientRect(main);
        var over = new List<(WindowPicture Picture, int X, int Y)>();
        foreach (nint other in WindowTools.ThreadWindows()) {
            if (other == main || !WindowTools.IsShownToWindows(other)) continue;
            if (WindowTools.ClassOf(other).Contains("tooltip", StringComparison.OrdinalIgnoreCase)) continue;
            var theirs = WindowTools.WindowRect(other);
            if (theirs.Width < 60 || theirs.Height < 60 || theirs.Right <= client.Left || theirs.Left >= client.Right || theirs.Bottom <= client.Top || theirs.Top >= client.Bottom) continue;
            if (WindowTools.Capture(other) is { } popup) over.Add((popup, theirs.Left - client.Left, theirs.Top - client.Top));
        }
        double scaling = window.RenderScaling;
        if (over.Count > 0) Say($"      lists over it: {over.Count}");
        return await Task.Run(() => {
            var surface = new SKBitmap(new SKImageInfo(client.Width, client.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(surface)) {
                void Put(WindowPicture p, int x, int y, SKAlphaType alpha) {
                    using var bitmap = new SKBitmap(new SKImageInfo(p.Width, p.Height, SKColorType.Bgra8888, alpha));
                    System.Runtime.InteropServices.Marshal.Copy(p.Bgra, 0, bitmap.GetPixels(), p.Bgra.Length);
                    canvas.DrawBitmap(bitmap, x, y);
                }
                Put(picture, rect.Left - client.Left, rect.Top - client.Top, SKAlphaType.Opaque);
                // (The corners of a list are round and come back black.)
                foreach (var (p, x, y) in over) {
                    float round = (float)(10 * scaling);
                    canvas.Save();
                    canvas.ClipRoundRect(new SKRoundRect(new SKRect(x, y, x + p.Width, y + p.Height), round), antialias: true);
                    Put(p, x, y, SKAlphaType.Opaque);
                    canvas.Restore();
                }
            }
            return surface;
        });
    }

    static async Task Save(SKBitmap picture, string name) {
        string file = Path.Combine(OutFolder, name + ".png");
        await Task.Run(() => {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var image = SKImage.FromBitmap(picture);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(file);
            data.SaveTo(stream);
        });
        Say($"      {name}.png {picture.Width}x{picture.Height}");
    }

    static async Task Take(Window window, string name) {
        if (window is FolderWindow folder) Shown(name, TilesShown(folder));
        using var picture = await Picture(window);
        if (picture == null) { Fail("no picture: " + name); return; }
        await Save(picture, name);
    }

    // A column as it stands when the window opens (not scrolled), without the line its bottom edge cuts in half: in the
    // picture only, what is from that line down is left out, and the column's own background is there. A line is a word,
    // a button, a box, a picture; the edge goes up until it cuts none.
    static async Task NoHalfRows(ScrollViewer side, TopLevel window) {
        if (side.Content is not Control inside || side.Viewport.Height <= 0) return;
        double view = side.Viewport.Height;
        var lines = new List<(double Top, double Bottom)>();
        void Walk(Visual parent) {
            foreach (var child in parent.GetVisualChildren()) {
                if (child is not Control c || !c.IsVisible || c.Bounds.Height < 1) continue;
                bool whole = c is TextBlock or Button or ToggleButton or ComboBox or Slider or TextBox or Image or ProgressBar or Avalonia.Controls.Shapes.Shape
                    || !c.GetVisualChildren().Any();
                if (!whole) { Walk(c); continue; }
                if (c.TranslatePoint(default, side) is { } at) lines.Add((at.Y, at.Y + c.Bounds.Height));
            }
        }
        Walk(inside);
        double edge = view;
        for (bool moved = true; moved;) {
            moved = false;
            foreach (var (top, bottom) in lines)
                if (top < edge - 0.5 && bottom > edge + 0.5) { edge = top - 3; moved = true; }
        }
        Say($"      the column: {view:0} of {side.Extent.Height:0} high, {(edge >= view ? "no line cut" : $"left out from {edge:0} down")}");
        if (edge >= view || inside.TranslatePoint(default, side) is not { } from) return;
        inside.Clip = new Avalonia.Media.RectangleGeometry(new Rect(-from.X, -from.Y, side.Bounds.Width, Math.Max(0, edge)));
        await Settle(window, 300);
    }

    // Picture 1: the same paused scene twice, side by side in the middle of the video's room, as big as the player shows it: at the
    // left as it is, at the right with the brightness raised (both as the player drew them). A thin line between them and two words.
    // Where the video is: the rows and columns inside the video's room where most dots changed (the brightness lifts the dark, and
    // nothing else on the window changes with it). Null when nothing changed.
    static SKBitmap? TwoOfOne(SKBitmap plain, SKBitmap lit, SKRectI area, double scaling, string leftWords, string rightWords) {
        if (plain.Width != lit.Width || plain.Height != lit.Height) return null;
        int width = plain.Width, height = plain.Height, stride = plain.RowBytes;
        area.Intersect(new SKRectI(0, 0, width, height));
        if (area.IsEmpty) return null;
        byte[] a = plain.Bytes, b = lit.Bytes;
        bool Changed(int x, int y) {
            int i = y * stride + x * 4;
            return Math.Abs(a[i] - b[i]) > 3 || Math.Abs(a[i + 1] - b[i + 1]) > 3 || Math.Abs(a[i + 2] - b[i + 2]) > 3;
        }
        var rows = new int[height];
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++) if (Changed(x, y)) rows[y]++;
        int most = rows.Max();
        if (most == 0) return null;
        int top = Array.FindIndex(rows, r => r * 2 >= most), bottom = Array.FindLastIndex(rows, r => r * 2 >= most) + 1;
        var columns = new int[width];
        for (int x = area.Left; x < area.Right; x++) for (int y = top; y < bottom; y++) if (Changed(x, y)) columns[x]++;
        most = columns.Max();
        int left = Array.FindIndex(columns, c => c * 2 >= most), right = Array.FindLastIndex(columns, c => c * 2 >= most) + 1;
        int across = right - left, tall = bottom - top;
        // (A wide video is made smaller until the two fit side by side.)
        double fit = Math.Min(1, area.Width / (2.0 * across));
        float w = (float)Math.Floor(across * fit), h = (float)Math.Floor(tall * fit), middle = (float)Math.Round((area.Left + area.Right) / 2.0);
        float from = (float)Math.Round((top + bottom) / 2.0 - h / 2);
        Say($"      the video: {left},{top} to {right},{bottom}; the two {w}x{h} each, the line at {middle}");

        var both = plain.Copy();
        using var canvas = new SKCanvas(both);
        if (fit < 1)
            using (var back = new SKPaint { Color = plain.GetPixel(area.Left + 1, area.Top + 1) })
                canvas.DrawRect(new SKRect(left, top, right, bottom), back);
        var source = new SKRect(left, top, right, bottom);
        var sampling = new SKSamplingOptions(SKCubicResampler.Mitchell);
        using (var first = SKImage.FromBitmap(plain)) canvas.DrawImage(first, source, new SKRect(middle - w, from, middle, from + h), sampling);
        using (var second = SKImage.FromBitmap(lit)) canvas.DrawImage(second, source, new SKRect(middle, from, middle + w, from + h), sampling);
        float s = (float)scaling, line = (float)Math.Max(2, Math.Round(2 * scaling));
        using (var paint = new SKPaint { Color = new SKColor(255, 255, 255, 230) })
            canvas.DrawRect(new SKRect(middle - line / 2, from, middle + line / 2, from + h), paint);
        // The words as the player writes in its corner: white on a dark see-through band, in the app's own letters.
        string fontFile = Path.Combine(TestMedia.Root(), "src", "AlbumPlayer.App", "Assets", "Fonts", "Pretendard-SemiBold.otf");
        using var face = File.Exists(fontFile) ? SKTypeface.FromFile(fontFile) : SKTypeface.Default;
        using var font = new SKFont(face, 16 * s);
        using var ink = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var band = new SKPaint { Color = new SKColor(0, 0, 0, 150), IsAntialias = true };
        var metrics = font.Metrics;
        float padX = 9 * s, padY = 5 * s, gap = 10 * s, wordsTop = from + 14 * s, high = metrics.Descent - metrics.Ascent;
        void Words(string words, bool onLeft) {
            float boxWidth = font.MeasureText(words) + 2 * padX;
            float x = onLeft ? middle - gap - boxWidth : middle + gap;
            canvas.DrawRoundRect(new SKRect(x, wordsTop, x + boxWidth, wordsTop + high + 2 * padY), 6 * s, 6 * s, band);
            canvas.DrawText(words, x + padX, wordsTop + padY - metrics.Ascent, font, ink);
        }
        Words(leftWords, true);
        Words(rightWords, false);
        return both;
    }

    static async Task BrightnessPicture(Catalog catalog, Media video, double sceneMs, string name) {
        Shown(name, [video.Path]);
        var item = new ViewerItem(video.Path, Path.GetFileName(video.Path), MediaKind.Video, new FileInfo(video.Path).Length);
        var viewer = ViewerWindows.Open(catalog, [item], 0, null)!;
        Harness.Place(viewer, Wide, High);
        double scene = Math.Min(sceneMs, video.LengthMs * 0.45);
        await Until(() => viewer.Status is { Showing: true } s && s.PositionMs >= scene);
        viewer.Engine!.SetPaused(true);
        await Until(() => viewer.Status.Paused);
        // The type, as its key changes it; the note it writes in the corner is gone before the pictures.
        for (int i = 0; i < 3 && viewer.Status.Style != BrightStyle; i++) {
            viewer.Engine!.Command("brightnessStyle");
            await Until(() => viewer.Status.Style == BrightStyle, 1500);
        }
        if (viewer.Status.Style != BrightStyle) Fail("the type of brightness did not change: " + viewer.Status.Style);
        await Task.Delay((int)(NoticeRules.CornerLine * 1000) + 800);
        await Settle(viewer, 600);
        var plain = await Picture(viewer);
        viewer.Engine!.SetAdjust(0, Lift);
        await Settle(viewer, 1500);
        var lit = await Picture(viewer);
        double scaling = viewer.RenderScaling;
        var at = viewer.Video.TranslatePoint(new Point(0, 0), viewer) ?? default;
        var area = new SKRectI((int)Math.Round(at.X * scaling), (int)Math.Round(at.Y * scaling),
            (int)Math.Round((at.X + viewer.Video.Bounds.Width) * scaling), (int)Math.Round((at.Y + viewer.Video.Bounds.Height) * scaling));
        viewer.Engine!.SetAdjust(0, 0);
        if (plain == null || lit == null) Fail("no picture: " + name);
        else {
            string leftWords = ViewerTexts.Brightness.Now + " 0", rightWords = ViewerTexts.StyleName(BrightStyle).Now + " +" + Lift;
            var both = await Task.Run(() => TwoOfOne(plain, lit, area, scaling, leftWords, rightWords));
            if (both == null) Fail("the brightness changed nothing on the picture");
            else { await Save(both, name); both.Dispose(); }
        }
        plain?.Dispose();
        lit?.Dispose();
        var ended = viewer.Engine!.Ended;
        viewer.Close();
        await Task.WhenAny(ended, Task.Delay(4000));
    }

    static async Task Cover(Catalog catalog, string path, double? scene, Action<ViewerEngine> shape, (double FromMs, double Seconds)? part = null) {
        var window = ViewerWindows.MakeCover(catalog, new CoverRequest { Path = path, SceneMs = scene }, null, null);
        if (window == null) return;
        Harness.Place(window, 1000, 640);
        if (!await Until(() => window.Status.Cover != null && window.PaneForChecks.IsOn)) { Fail("no frame for " + path); window.Close(); return; }
        shape(window.Engine!);
        if (part is { } p) {
            // As if the part were drawn on the band under the picture.
            var pane = window.PaneForChecks;
            const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            pane.GetType().GetField("partFrom", Own)!.SetValue(pane, (double?)p.FromMs);
            pane.GetType().GetField("partSeconds", Own)!.SetValue(pane, p.Seconds);
            pane.GetType().GetField("partTouched", Own)!.SetValue(pane, true);
        }
        await Task.Delay(500);
        window.PaneForChecks.Save(false);
        await Until(() => !ViewerWindows.Open_.Contains(window));
    }

    // For the site ('s 162): the album while the mouse rests on a video's tile and the tile plays, as a WebP. The album is
    // taken once whole. The tile's moving thumbnail (the clip the app made for it) is read at 25 pictures a second, at the size
    // the tile's player hands its pictures over, and each picture is given to the grid in place of the player's and drawn by
    // the grid's own drawing, for the tile and a little around it only; that is put back on the whole one. (Catching the
    // player's pictures as they came on screen gave 5 to 9 a second: the check's window, 2564 dots wide with small cells, is
    // drawn without the graphics card, and each new picture held it about 100 ms.) One round of the clip, which plays round
    // and round in the tile. Made 1600 dots wide so it stays sharp at 150%.
    const int HoverFps = 25, HoverWide = 1600;

    static async Task Hover(Catalog catalog, FolderWindow album, Media? video, string tag) {
        var grid = album.Tiles;
        var tiles = grid.Tiles;
        int tile = -1;
        for (int i = 0; video != null && i < tiles.Count && tile < 0; i++) if (PathText.Same(tiles[i].Path, video.Path)) tile = i;
        if (tile < 0) { Say("      no tile to rest on: no moving album"); return; }
        var cover = tiles[tile].Cover;
        string? clip = cover is { HasClip: true } ? catalog.Paths.ClipFile(cover.Id, cover.Revision) : null;
        if (clip == null || !File.Exists(clip)) { Say("      the tile has no moving thumbnail made: no moving album"); return; }
        grid.HoverForChecks(tile);
        if (!await Until(() => grid.MovingTileForChecks == tile, 10000)) { Say("      no moving tile: no moving album"); grid.HoverForChecks(-1); return; }
        await Task.Delay(400);
        var pictureField = typeof(AlbumPlayer.App.Grid.TileGrid).GetField("movingPicture", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        if (pictureField.GetValue(grid) is not Avalonia.Media.Imaging.WriteableBitmap playing) { Say("      the tile shows no picture of its own: no moving album"); grid.HoverForChecks(-1); return; }
        int clipWide = playing.PixelSize.Width, clipHigh = playing.PixelSize.Height;
        // Where the tile's picture is drawn, in the window's dots, with 6 dots around it.
        var surface = grid.DrawingSurface;
        var box = (RectD)typeof(AlbumPlayer.App.Grid.TileGrid).GetMethod("PictureBoxOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(grid, [tile])!;
        double scaling = album.RenderScaling;
        if (surface.TransformToVisual(album) is not { } toWindow) { Say("      the tile's place is not known: no moving album"); grid.HoverForChecks(-1); return; }
        var from = new Point(box.X, box.Y).Transform(toWindow);
        var to = new Point(box.X + box.Width, box.Y + box.Height).Transform(toWindow);
        var whole = await Picture(album);
        if (whole == null) { grid.HoverForChecks(-1); return; }
        int x0 = Math.Max(0, (int)Math.Floor(from.X * scaling) - 6), y0 = Math.Max(0, (int)Math.Floor(from.Y * scaling) - 6);
        int x1 = Math.Min(whole.Width, (int)Math.Ceiling(to.X * scaling) + 6), y1 = Math.Min(whole.Height, (int)Math.Ceiling(to.Y * scaling) + 6);
        int wide = x1 - x0, high = y1 - y0;
        if (wide < 8 || high < 8) { Say("      the tile is too small: no moving album"); grid.HoverForChecks(-1); whole.Dispose(); return; }
        string folder = Path.Combine(OutFolder, tag, "hover");
        string made = Path.Combine(OutFolder, tag, "8 album hover.webp");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        // The clip's pictures, 25 a second, as big as the player gives them to the tile.
        string raw = Path.Combine(folder, "clip.raw");
        var (readExit, _, readErrors) = await Task.Run(() => AlbumPlayer.Media.Ffmpeg.Run(TestMedia.Ffmpeg()!, "-hide_banner -y -i " + AlbumPlayer.Media.Ffmpeg.Quote(clip)
            + $" -an -vf fps={HoverFps},scale={clipWide}:{clipHigh}:flags=bicubic,format=bgra -f rawvideo " + AlbumPlayer.Media.Ffmpeg.Quote(raw), 120000, quiet: true));
        int frameBytes = clipWide * clipHigh * 4;
        byte[] all = readExit == 0 && File.Exists(raw) ? File.ReadAllBytes(raw) : [];
        int count = all.Length / frameBytes;
        if (count < 2) { Fail("the moving thumbnail was not read: " + readErrors[^Math.Min(readErrors.Length, 600)..]); grid.HoverForChecks(-1); whole.Dispose(); return; }
        // (Reading the clip takes a few seconds, and the tile had stopped playing by then: it is set going again, and drawn at once.)
        grid.HoverForChecks(tile);
        if (!await Until(() => grid.MovingTileForChecks == tile && pictureField.GetValue(grid) is Avalonia.Media.Imaging.WriteableBitmap again
                && again.PixelSize.Width == clipWide && again.PixelSize.Height == clipHigh, 10000)) {
            Say("      the tile did not play again: no moving album"); grid.HoverForChecks(-1); whole.Dispose(); return;
        }
        playing = (Avalonia.Media.Imaging.WriteableBitmap)pictureField.GetValue(grid)!;
        var parts = new List<byte[]>();
        var given = new List<Avalonia.Media.Imaging.WriteableBitmap>();
        try {
            using var drawn = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(wide, high), new Vector(96 * scaling, 96 * scaling));
            var place = toWindow * Matrix.CreateTranslation(-x0 / scaling, -y0 / scaling);
            byte[] Draw() {
                using (var context = drawn.CreateDrawingContext()) using (context.PushTransform(place)) surface.Render(context);
                var pixels = new byte[wide * high * 4];
                var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
                try { drawn.CopyPixels(new PixelRect(0, 0, wide, high), pin.AddrOfPinnedObject(), pixels.Length, wide * 4); } finally { pin.Free(); }
                return pixels;
            }
            // (Each picture is a bitmap of its own, so nothing drawn before is used again; none is let go until the player's own
            // is back. No waiting in between: the player's next picture can't come in halfway.)
            for (int k = 0; k < count; k++) {
                var one = new Avalonia.Media.Imaging.WriteableBitmap(new PixelSize(clipWide, clipHigh), new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque);
                given.Add(one);
                using (var locked = one.Lock())
                    for (int row = 0; row < clipHigh; row++)
                        System.Runtime.InteropServices.Marshal.Copy(all, k * frameBytes + row * clipWide * 4, locked.Address + row * locked.RowBytes, clipWide * 4);
                pictureField.SetValue(grid, one);
                parts.Add(Draw());
            }
            pictureField.SetValue(grid, playing);
        } finally {
            if (!ReferenceEquals(pictureField.GetValue(grid), playing)) pictureField.SetValue(grid, playing);
            grid.HoverForChecks(-1);
            foreach (var one in given) one.Dispose();
        }
        try {
            int differ = 0;
            for (int i = 1; i < parts.Count; i++) if (!parts[i].AsSpan().SequenceEqual(parts[i - 1])) differ++;
            bool round = !parts[^1].AsSpan().SequenceEqual(parts[0]);
            Say($"      the album while a tile plays: its moving thumbnail, {count} pictures ({clipWide}x{clipHigh}), drawn by the grid at {wide}x{high} dots; {differ} differ from the one before");
            if (differ < count / 2) { Fail("the grid's drawing did not take the pictures given: no moving album"); return; }
            int outHigh = (int)Math.Round(whole.Height * (double)HoverWide / whole.Width / 2) * 2;
            await Task.Run(() => {
                var list = new System.Text.StringBuilder();
                using var piece = new SKBitmap(new SKImageInfo(wide, high, SKColorType.Bgra8888, SKAlphaType.Premul));
                using var full = whole.Copy();
                double step = 1000.0 / HoverFps;
                for (int k = 0; k < parts.Count; k++) {
                    System.Runtime.InteropServices.Marshal.Copy(parts[k], 0, piece.GetPixels(), parts[k].Length);
                    using (var canvas = new SKCanvas(full)) canvas.DrawBitmap(piece, x0, y0);
                    using var small = full.Resize(new SKImageInfo(HoverWide, outHigh, SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKCubicResampler.Mitchell));
                    string name = k.ToString("000") + ".png";
                    using (var image = SKImage.FromBitmap(small)) using (var data = image.Encode(SKEncodedImageFormat.Png, 100)) using (var stream = File.Create(Path.Combine(folder, name))) data.SaveTo(stream);
                    list.Append("file '").Append(name).Append("'\nduration ").Append((step / 1000).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                }
                File.WriteAllText(Path.Combine(folder, "list.txt"), list.ToString());
                var (exit, _, errors) = AlbumPlayer.Media.Ffmpeg.Run(TestMedia.Ffmpeg()!, "-hide_banner -y -f concat -safe 0 -i " + AlbumPlayer.Media.Ffmpeg.Quote(Path.Combine(folder, "list.txt"))
                    + " -fps_mode vfr -c:v libwebp_anim -q:v 75 -loop 0 -an " + AlbumPlayer.Media.Ffmpeg.Quote(made), 180000, quiet: true);
                if (exit != 0 || !File.Exists(made)) Fail("the moving album was not made: " + errors[^Math.Min(errors.Length, 600)..]);
                else Say($"      8 album hover.webp {new FileInfo(made).Length / 1024} KB, {HoverWide}x{outHigh}, {parts.Count} pictures of {step / 1000:0.00} s{(round ? "" : " (the last is the first again)")}");
            });
        } finally {
            whole.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    /// <summary>One language in one run: some words are made once for the whole run.</summary>
    public static async Task Run(bool korean) {
        if (DemoRoot() is not { } root) { Say("      (no demo collection: skipped)"); return; }
        await One(root, korean);
    }

    // A collection on a network letter would show as a network folder, which the album leaves out of [Everything], similar
    // photos and faces. For the pictures the letter is taken as the local drive it stands in for: Windows' answer about it
    // is remembered as "an ordinary drive" for this run only, and forgotten again afterwards.
    static void LetterAsLocal(string letter, bool local) {
        if (AlbumPlayer.Windows.Volumes.StandsFor(letter) == null && local) return;
        var field = typeof(AlbumPlayer.Windows.Volumes).GetField("doors", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        if (field?.GetValue(null) is not Dictionary<string, (long Tick, string? Target)> doors) { Say("      (the letter's answer can't be set aside)"); return; }
        lock (doors) {
            if (local) doors[letter.ToUpperInvariant()] = (Environment.TickCount64 + 24L * 3600 * 1000, null);
            else doors.Remove(letter.ToUpperInvariant());
        }
    }

    static async Task One(string root, bool korean) {
        string tag = korean ? "store-ko" : "store-en";
        Say("== " + tag + " ==");
        // (Which files each picture shows is written anew each run: the credits are made from it.)
        File.Delete(Path.Combine(OutFolder, tag, "shown.txt"));
        string onLetter = Path.GetPathRoot(root)![..1];
        LetterAsLocal(onLetter, true);
        string media = Path.Combine(root, korean ? "우리집 앨범" : "Family album");
        string data = Path.Combine(root, "records", "store-" + Guid.NewGuid().ToString("N")[..8]);
        // An empty folder of that name left by a run that was stopped is used and left as it was found (only what this run put
        // in it is taken out again); one with anything in it is never touched.
        bool wasThere = Directory.Exists(media);
        if (wasThere && Directory.EnumerateFileSystemEntries(media).Any()) { Fail("already there: " + media); return; }
        var all = new List<Media>();
        await Task.Run(() => { Directory.CreateDirectory(media); all = Build(root, media, korean); });
        var videos = all.Where(m => FileKinds.Of(m.Path) == MediaKind.Video).ToList();
        Media? Find(string key) => all.FirstOrDefault(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase));
        var player = Find(PlayerKey) ?? videos.FirstOrDefault(v => !v.Tall) ?? videos.FirstOrDefault();
        var gif = Find(GifKey) ?? videos.FirstOrDefault(v => v.Tall && v != player) ?? player;
        string Topic(string ko) => Path.Combine(media, TopicName(ko, korean));
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.ViewerTheme, AppSettings.ThemeLight).With(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish)
            .With(AppSettings.NewFilePlace, AppSettings.NewFileTogether).With(AppSettings.ClipSeconds, 1)
            // (The pictures show the windows as they are used, not what a busy run leaves on them: no copies to play 4K videos
            // made meanwhile, no [Reduce lag] window when a scene is missed while they are made, no first-use tips over the work.)
            .With(AppSettings.PlayCopy, AppSettings.FourKNone).With(AppSettings.LagAutoHint, false).With(AppSettings.FirstTips, false);
        AppState.UseForChecks(basic);
        // The album's own drive is the one the collection is on, under the name the pictures give it.
        string letter = Path.GetPathRoot(media)![..1].ToUpperInvariant();
        var plugged = new List<MountedVolume> {
            Drive(letter, 1, korean ? "사진" : "Photos", 931.5, 402), Drive("Q", 2, korean ? "여행" : "Travel", 1863, 812), Drive("R", 3, korean ? "백업" : "Backup", 3726, 1290) };
        string Sign() => string.Concat(plugged.Select(d => d.Letter + "=" + d.Serial + ";"));
        var devices = new[] { new DriveDevice { Id = "A", Letters = ["Q"], Speed = ConnectionSpeed.Fast }, new DriveDevice { Id = "B", Letters = ["R"], Speed = ConnectionSpeed.Fast } };
        var opened = await MadeUp.Open(data, before: c => {
            MadeUp.NoDrives(c);
            c.DriveLetters = () => plugged.Select(d => d.Letter).ToList();
            c.DriveSignature = Sign;
            c.ReadDrives = answered => { foreach (var d in plugged) answered(d); return Task.CompletedTask; };
            c.ReadDrive = l => plugged.FirstOrDefault(d => d.Letter == l);
            var real = c.ReadFolder;
            c.ReadFolder = (path, ids, stop) => path.StartsWith(media, StringComparison.OrdinalIgnoreCase) || path.StartsWith(data, StringComparison.OrdinalIgnoreCase) ? real(path, ids, stop) : MadeUp.BigListing(path, 0);
            c.ShellPlacesForChecks = _ => [];
            c.ReadDevices = () => devices;
            c.EjectDevice = _ => EjectAnswer.Done;
        });
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        AppState.Remember("marqueeUses", "3");   // (the note about the right button is not in the pictures)
        AppState.Remember("sort", nameof(SortKind.Modified));
        AppState.Remember("sortDown", "1");
        ErrorLog.Use(data);
        string ffmpeg = TestMedia.Ffmpeg()!;
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); catalog.UseToolsForChecks(ffmpeg, TestMedia.Ffprobe()!); });
        ViewerSetup.NewFilesFolderForChecks = Path.Combine(data, "saves");
        ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = true;
        AppState.Remember("albumShown", "1");
        MovingPane.ForgetForChecks();
        try {
            await catalog.AddFolder(media);
            foreach (string f in korean ? new[] { @"Q:\제주도", @"Q:\부산", @"R:\옛날 사진" } : [@"Q:\Island trip", @"Q:\City trip", @"R:\Old photos"]) await catalog.AddFolder(f);
            await Until(() => catalog.Jobs.Summary().Open == 0, 240000);
            foreach (var (key, at, cells) in Thumbnails)
                if (Find(key) is { } m) await Cover(catalog, m.Path, FileKinds.Of(m.Path) == MediaKind.Video ? Math.Min(at, m.LengthMs * 0.7) : null, e => e.FrameFill(cells),
                    MovingParts.TryGetValue(key, out var part) ? part : null);
            if (player != null)
                foreach (double at in PlayerCovers) await Cover(catalog, player.Path, Math.Min(at, player.LengthMs * 0.9), e => e.FrameFill(player.Tall ? 1 : 2));
            if (videos.Count == 0) Fail("no video to take the pictures of");
            await Until(() => catalog.Jobs.Summary().Open == 0, 600000);
            foreach (var job in catalog.Jobs.Snapshot().Where(j => j.IsOpen)) Say("      still working: " + job.Kind + " " + job.Title + " " + job.Detail);
            catalog.Jobs.ClearFinished();

            // 5. Making a GIF, first. The WebP it makes is kept for the README only: in the album it stood beside its own video,
            // the same dog twice.
            if (gif != null) {
                var moving = MovingHere.Open(null, catalog, new MovingStart { Path = gif.Path, PositionMs = GifFrom });
                Harness.Place(moving.Shell!, Wide, High);
                await Until(() => moving.ReadyForChecks, 30000);
                moving.SetPartForChecks(GifFrom, Math.Min(GifTo, gif.LengthMs));
                await Until(() => moving.StripForChecks.MissingExactForChecks == 0 && !double.IsNaN(moving.StateForChecks.At), 15000);
                await Settle(moving, 800);
                typeof(MovingPane).GetMethod("Look", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(moving, [GifStill]);
                await Settle(moving, 800);
                // The card beside the preview ('지금은 미리보기예요') has nothing that closes it: it is left out of the picture.
                moving.LayoutForChecks.LeftCard.IsVisible = false;
                // The column opens on the brightness and colors (the README shows them with the player): here it is folded, so
                // what the GIF itself is made with shows (speed, play style, file type, size limit).
                moving.AdjustForChecks.SetOpen(false);
                // The camera follows the dog, so where the GIF starts again the grass behind jumps back: [끝과 처음 잇기] melts the
                // last 0.4 s into the first.
                moving.ChangeForChecks(o => o with { Blend = 0.4 });
                await NoHalfRows(moving.SideForChecks, moving.Shell!);
                await Settle(moving, 500);
                Shown(Path.Combine(tag, "5 gif"), [gif.Path]);
                await Take(moving.Shell!, Path.Combine(tag, "5 gif"));
                if (moving.SideForChecks.Content is Control column) column.Clip = null;
                moving.ChangeForChecks(o => o with { Side = GifSide, SideOriginal = false });
                await moving.HoldForMaking();
                moving.MakeForChecks();
                if (!await Until(() => moving.LastMadeForChecks != null, 180000) || moving.LastMadeForChecks is not { Length: > 0 } made || !File.Exists(made))
                    Fail("the WebP was not made");
                else {
                    File.Copy(made, Path.Combine(OutFolder, tag, "5 gif " + gif.Key + Path.GetExtension(made)), true);
                    Say($"      made: {Path.GetFileName(made)} {new FileInfo(made).Length / 1024} KB, {moving.EffectiveForChecks.Side} on the long side; kept for the README, not in the album");
                    File.Delete(made);
                    string? madeIn = Path.GetDirectoryName(made);
                    if (madeIn != null && !PathText.Same(madeIn, Path.GetDirectoryName(gif.Path)) && Directory.Exists(madeIn) && !Directory.EnumerateFileSystemEntries(madeIn).Any()) Directory.Delete(madeIn);
                }
                moving.Close();
                await Task.Delay(400);
                await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
            }
            // The GIF's folder read again (the WebP came after it was read), then the WebP's thumbnail.
            if (gif != null) {
                string folder = Path.GetDirectoryName(gif.Path)!;
                catalog.Open(folder, WorkRank.OnScreen, fresh: true);
                await Task.Delay(500);
                await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
                foreach (string file in Directory.EnumerateFiles(folder, "*.webp")) await Cover(catalog, file, 0, e => e.FrameFill(1));
                await Until(() => catalog.Jobs.Summary().Open == 0, 120000);
            }

            // 1. Brightness.
            for (int i = 0; i < Bright.Length; i++) {
                if (Find(Bright[i].Key) is not { } video) { Say("      not there: " + Bright[i].Key); continue; }
                await BrightnessPicture(catalog, video, Bright[i].SceneMs, Path.Combine(tag, i == 0 ? "1 brightness" : "1 brightness " + video.Key));
            }

            // 2. The player.
            if (player != null) await PlayerPicture(catalog, player, videos, Path.Combine(tag, "2 player"));

            // 7. A part of a video marked.
            if (Find(EditKey) is { } edit) await EditPicture(catalog, edit, Path.Combine(tag, "7 edit"));

            // 3. The album, and the moving one for the README.
            // (Smaller cells than at first, 88: more of the album's topics on the page. Nothing is made meanwhile, so the moving
            // tile plays as it does on an idle PC.)
            await Until(() => catalog.Jobs.Summary().Open == 0, 600000);
            var album = await Album(catalog, CorePlace.Everything, AlbumTile);
            await Take(album, Path.Combine(tag, "3 album"));
            await Hover(catalog, album, Find(HoverKey) ?? gif, tag);
            album.Close();

            // 4. Making a thumbnail, three cells wide: '내 바둑판에서는 이렇게 보여요' shows it filling the three, not one cell beside two
            // empty frames. The file already has thumbnails of its own: they are in the strip.
            if (player != null) await ThumbnailPicture(catalog, player, Path.Combine(tag, "4 thumbnail"));

            // 6. Taking a drive out, from a topic's folder.
            var eject = await Album(catalog, Directory.Exists(Topic(EjectTopic)) ? CorePlace.Folder(Topic(EjectTopic)) : CorePlace.Everything, GridRules.DefaultTile);
            eject.EjectButtonForChecks.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => eject.EjectListForChecks is { } l && l.RowsForChecks.Count == 2);
            await Settle(eject, 500);
            await Take(eject, Path.Combine(tag, "6 eject"));
            eject.Close();

            // 11. Tags.
            if (Directory.Exists(Topic(TagTopic))) await TagsPicture(catalog, Topic(TagTopic), korean, Path.Combine(tag, "11 tags"));
            // 15. Two folders seen together.
            if (Directory.Exists(Topic(Together.First)) && Directory.Exists(Topic(Together.Second)))
                await TogetherPicture(catalog, Topic(Together.First), Topic(Together.Second), Path.Combine(tag, "15 together"));
            // 9. Similar photos. 10. Faces.
            if (Directory.Exists(Topic(ShootTopic))) {
                await SimilarPicture(catalog, Topic(ShootTopic), Path.Combine(tag, "9 similar"));
                await FacesPicture(catalog, Topic(ShootTopic), Path.Combine(tag, "10 faces"));
            }
            // 12. The queue.
            await QueuePicture(catalog, QueueKeys.Select(Find).OfType<Media>().ToList(), Path.Combine(data, korean ? "외장하드 백업" : "Drive backup"), Path.Combine(tag, "12 queue"));
            // 13. The formulas. 14. AI.
            await OptionsPicture("math.color", null, Path.Combine(tag, "13 formulas"));
            await OptionsPicture("ai.media", null, Path.Combine(tag, "14 ai"));

        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            OptionsWindow.OpenForChecks?.Close();
            QueueWindow.CloseIfOpen();
            FaceWindow.OpenForChecks?.Close();
            foreach (var left in ViewerWindows.Open_.ToList()) { left.PaneForChecks.Off(); left.Engine?.EndCover(false); await Task.Delay(200); left.Close(); }
            foreach (var left in FolderWindows.Open_.ToList()) left.Close();
            ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(data);
            await Task.Run(() => { try { if (!wasThere) Directory.Delete(media, true); else foreach (string inside in Directory.EnumerateFileSystemEntries(media).ToList()) { if (Directory.Exists(inside)) Directory.Delete(inside, true); else File.Delete(inside); } } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { Fail("left behind: " + media + " " + problem.Message); } });
            LetterAsLocal(onLetter, false);
        }
    }
}
