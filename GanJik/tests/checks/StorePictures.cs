using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Covers;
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
/// The pictures of the Store's page, Korean and English, light: the brightness side by side, the player, the album,
/// making a thumbnail, making a GIF and taking a drive out, and for the site a WebP the GIF window made and a few
/// seconds of the album while a tile plays. Not a check. The files are copies of the photos and videos directly in
/// the local sample media folder (demo collection); subfolders are ignored.
/// Each copy is named by scene; missing samples are skipped gracefully.
/// Temporary copies live in a scratch folder under C:\ that is deleted afterwards; drives are virtual,
/// and no drive of this PC is looked at. Pictures go to out\store-ko and out\store-en.
/// </summary>
public static class StorePictures {
    const double Wide = 1280, High = 720;
    static Task<bool> Until(Func<bool> done, int ms = 20000) => MadeUp.Until(done, ms);

    sealed record Media(string Path, int Width, int Height, double LengthMs, string Key) { public bool Tall => Height > Width; }

    // "14851392_1080_1920_30fps.mp4" is 14851392; a name the person gave stays as it is.
    static string KeyOf(string file) {
        string stem = Path.GetFileNameWithoutExtension(file);
        int cut = stem.IndexOf('_');
        return cut > 0 && stem[..cut].All(char.IsAsciiDigit) ? stem[..cut] : stem;
    }

    // Demo clip display names keyed by Pexels file ID. The copies
    // are named so, and the windows' titles say it (the ferry window was called "산책길"). One not here gets a plain name.
    static readonly Dictionary<string, (string Ko, string En)> Names = new(StringComparer.OrdinalIgnoreCase) {
        ["14241330"] = ("장미와 운동화", "Roses and sneakers"),
        ["14851392"] = ("배 창가", "Ferry window"),
        ["15030955"] = ("눈 오는 날", "Snow day"),
        ["15307802"] = ("삼색 고양이", "Calico cat"),
        ["16850078"] = ("해 질 녘 숲길", "Forest path at sunset"),
        ["17099251"] = ("도시 광장", "City square"),
        ["17210614"] = ("얼룩 고양이", "Tabby cat"),
        ["17215069"] = ("허스키", "Husky"),
        ["17711111"] = ("바이올린 공방", "Violin workshop"),
        ["17720944"] = ("시장 가게", "Market stall"),
        ["17722882"] = ("우동 가게", "Udon shop"),
        ["11212682"] = ("노을 해변", "Sunset beach"),
        ["7824430"] = ("시장 구경", "Market walk"),
        ["4299005"] = ("가족사진 찍는 날", "Family photo day"),
        ["7143731"] = ("아이들", "The kids"),
        ["39963258"] = ("강가의 보더 콜리", "Border collie by the river"),
        ["35510144"] = ("햇살 속 고양이", "Cat in the sun"),
        ["38429903"] = ("강 계곡", "River valley"),
        ["30710329"] = ("밤거리", "City at night"),
        ["34293818"] = ("촛불", "Candlelight"),
        ["7425581"] = ("서핑", "Surfing"),
        ["5961557"] = ("들판의 가족", "Family in the field"),
        ["1940532"] = ("우리 셋", "The three of us"),
        ["7389836"] = ("빨간 옷 아이", "Girl in red"),
        ["35077185"] = ("풍선 든 가족", "Family with balloons"),
        ["8926070"] = ("웃는 아이들", "Laughing kids"),
        ["29583502"] = ("숲속 두 사람", "Two in the woods"),
        ["41022559"] = ("바르샤바 광장", "Warsaw square"),
        ["41317026"] = ("베라트 구시가지", "Berat old town"),
        ["3770090"] = ("비행기 날개", "Plane wing"),
        ["15583215"] = ("창밖 구름", "Window seat"),
        ["18872862"] = ("좁은 골목", "Narrow alley"),
        ["11227827"] = ("엔젤 비치", "Angel Beach"),
        ["3757994"] = ("빵과 치즈", "Bread and cheese"),
        ["6025821"] = ("케이크 한 조각", "Slice of cake"),
        ["6950752"] = ("친구들 모임", "Get-together"),
        ["33033812"] = ("체리 디저트", "Cherry dessert"),
        ["37678306"] = ("초콜릿 프로피테롤", "Chocolate profiteroles"),
        ["41338533"] = ("빵집 진열대", "Bakery shelf"),
        ["7211205"] = ("소파 위 고양이", "Cat on the sofa"),
        ["34762928"] = ("강아지 둘", "Two puppies"),
        ["41517054"] = ("정원의 고양이", "Cat in the garden"),
        ["30002390"] = ("벵갈 고양이", "Bengal cat"),
        ["39199811"] = ("흑백 강아지", "Black and white puppy"),
        ["14264901"] = ("강아지", "Puppy"),
        ["39540165"] = ("리장 설산", "Snowy peaks in Lijiang"),
        ["41186672"] = ("통가리로 일출", "Tongariro sunrise"),
        ["36273873"] = ("겨울 호수", "Winter lake"),
        ["5970336"] = ("산", "Mountains"),
        ["41100111"] = ("베트남 바다 노을", "Sunset in Vietnam"),
        ["14316627"] = ("파도", "Waves"),
    };
    const int MostPhotos = 40;
    // Files in the sample folder whose source is not known are left out of the pictures (they would be shown on public pages).
    static readonly HashSet<string> NoSource = new(["커플과 바다", "정장", "black-and-white-portrait-mens-fashion"], StringComparer.OrdinalIgnoreCase);

    // Picture 1: the same paused scene twice, side by side, as the player shows it at 0 and with the brightness raised.
    // Both are taken: the backlit ferry window (bright outside, nearly black inside) is "1 brightness", the forest path
    // at sunset keeps its number in its name. The scene of each, in ms.
    static readonly (string Key, double SceneMs)[] Bright = [("14851392", 2000), ("16850078", 2500)];
    // The type and level of the right one: [See in the dark] brings out the dark inside and leaves the bright window as it is
    // ([Bright] blew out the window); 80 keeps highlights balanced across both demo clips.
    const LightStyle BrightStyle = LightStyle.Dark;
    const int Lift = 80;
    // The player and making a thumbnail: the kids (wide, not 4K, long enough).
    const string PlayerKey = "7143731";
    // Making a GIF, and the WebP for the site: the husky, 1.5 to 4.5 s (the 3 seconds that move the most of the 12, as the meeting
    // room measured), 480 high, the window's first values otherwise.
    const string GifKey = "17215069";
    const double GifFrom = 1500, GifTo = 4500;
    // Where the preview stands still in picture 5: the husky looking up, sharp (playing, the picture once caught it mid-move and blurred).
    const double GifStill = 3000;
    const int GifSide = 480;
    // These go into a folder of their own, which picture 6 shows (not the album of picture 3, which gathers everything).
    static readonly string[] TripKeys = ["14851392", "16850078", "17099251", "17720944", "17722882", "38429903", "30710329", "7425581", "11212682"];
    static readonly (string Ko, string En) TripFolder = ("여행", "Trips");
    // One thumbnail each, at that scene and that many cells wide (two of one file side by side looked like the same picture twice):
    // wide videos two cells, tall ones one. The album shows the newest first: after these come the WebP and the two photos, so
    // they are in its first rows with the husky's video.
    static readonly (string Key, double SceneMs, int Cells)[] Thumbnails = [
        ("7143731", 3000, 2), ("4299005", 3000, 2), ("7425581", 3000, 2), ("38429903", 3000, 2),
        ("39963258", 2500, 1), ("35510144", 3000, 1), (GifKey, 2500, 1), ("11212682", 4000, 1)];
    static readonly string[] PhotoKeys = ["5961557", "34762928"];

    // What is directly in the folder, in the order of the names; a file that can't be read (or is gone by now) is left out.
    static List<Media> Found(string tests, MediaKind kind) {
        var list = new List<Media>();
        string ffmpeg = TestMedia.Ffmpeg()!, ffprobe = TestMedia.Ffprobe()!;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(tests, "*", new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true }).ToList(); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return list; }
        foreach (string file in files.OrderBy(f => Path.GetFileName(f), NaturalNameComparer.Instance)) {
            if (FileKinds.Of(file) != kind || NoSource.Contains(KeyOf(file))) continue;
            try {
                if (AlbumPlayer.Media.MediaFactsReader.Read(file, ffmpeg, ffprobe) is { Width: > 0, Height: > 0 } facts) list.Add(new Media(file, facts.Width, facts.Height, facts.DurationMs, KeyOf(file)));
            } catch (Exception problem) { Say("      passed over: " + Path.GetFileName(file) + " " + problem.Message); }
        }
        return list;
    }

    // A file that went away meanwhile is passed over.
    static bool Copied(string from, string to) {
        try { File.Copy(from, to, true); Say("      " + Path.GetFileName(from) + " -> " + Path.GetRelativePath(Path.GetPathRoot(to)!, to)); return true; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { Say("      gone: " + Path.GetFileName(from)); return false; }
    }

    // Every video and photo, under the name of what is on it (a plain one with a number where that is not known).
    static List<Media> TakeAll(string tests, string media, bool korean) {
        var taken = new List<Media>();
        int plainVideos = 0, plainPhotos = 0;
        string NameFor(Media m, bool video) => Names.TryGetValue(m.Key, out var n) ? (korean ? n.Ko : n.En)
            : video ? (korean ? "영상 " : "Video ") + (++plainVideos).ToString("00") : (korean ? "사진 " : "Photo ") + (++plainPhotos).ToString("00");
        foreach (var v in Found(tests, MediaKind.Video)) {
            string folder = TripKeys.Contains(v.Key, StringComparer.OrdinalIgnoreCase) ? Path.Combine(media, korean ? TripFolder.Ko : TripFolder.En) : media;
            Directory.CreateDirectory(folder);
            string to = Path.Combine(folder, NameFor(v, true) + Path.GetExtension(v.Path));
            if (!File.Exists(to) && Copied(v.Path, to)) taken.Add(v with { Path = to });
        }
        foreach (var p in Found(tests, MediaKind.Photo).Concat(Found(tests, MediaKind.Animation)).Take(MostPhotos)) {
            string to = Path.Combine(media, NameFor(p, false) + Path.GetExtension(p.Path));
            if (!File.Exists(to)) Copied(p.Path, to);
        }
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

    static async Task Cover(Catalog catalog, string path, double? scene, Action<ViewerEngine> shape) {
        var window = ViewerWindows.MakeCover(catalog, new CoverRequest { Path = path, SceneMs = scene }, null, null);
        if (window == null) return;
        Harness.Place(window, 1000, 640);
        if (!await Until(() => window.Status.Cover != null && window.PaneForChecks.IsOn)) { Fail("no frame for " + path); window.Close(); return; }
        shape(window.Engine!);
        await Task.Delay(500);
        window.PaneForChecks.Save(false);
        await Until(() => !ViewerWindows.Open_.Contains(window));
    }

    // For the site ('s 162): the album for a few seconds while the mouse rests on a video's tile and the tile plays, as a
    // WebP. The album is taken once whole. Then, each time the tile puts a new picture on screen, the album's own drawing
    // is drawn again for the tile and a little around it only, and that is put back on the whole one. (Reading the whole
    // window each time took about 100 ms a picture, so only every second to fourth picture of the tile was caught and the
    // WebP stuttered.) The WebP has even steps of 1/25 s, each showing the tile's picture of
    // that moment. Captured at 1600 px width so it stays sharp at 150% DPI. 5 s are taken and the WebP uses the
    // steadiest 4 s to avoid initial capture hiccups.
    const int HoverFps = 25, HoverWide = 1600, HoverLong = 4000, HoverTaken = 5000;

    static async Task Hover(FolderWindow album, Media? video, string tag) {
        var grid = album.Tiles;
        var tiles = grid.Tiles;
        int tile = -1;
        for (int i = 0; video != null && i < tiles.Count && tile < 0; i++) if (PathText.Same(tiles[i].Path, video.Path)) tile = i;
        if (tile < 0) { Say("      no tile to rest on: no moving album"); return; }
        grid.HoverForChecks(tile);
        if (!await Until(() => grid.MovingTileForChecks == tile, 10000)) { Say("      no moving tile: no moving album"); grid.HoverForChecks(-1); return; }
        await Task.Delay(400);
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
        var parts = new List<(byte[] Pixels, double At)>();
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
            // (The first drawing makes what it needs and holds the window for about 300 ms, which showed as the tile standing still at
            // the WebP's start: it is done before the clock starts, and the tile is given time to go on.)
            Draw();
            await Task.Delay(500);
            int shownBefore = grid.MovingPicturesShown, seen = shownBefore;
            var clock = Stopwatch.StartNew();
            parts.Add((Draw(), 0));
            while (clock.ElapsedMilliseconds < HoverTaken) {
                await Task.Delay(1);
                int now = grid.MovingPicturesShown;
                if (now == seen) continue;
                seen = now;
                parts.Add((Draw(), clock.Elapsed.TotalMilliseconds));
            }
            int shown = grid.MovingPicturesShown - shownBefore;
            long took = clock.ElapsedMilliseconds;
            grid.HoverForChecks(-1);
            int differ = 0;
            double widest = 0;
            for (int i = 1; i < parts.Count; i++) {
                if (!parts[i].Pixels.AsSpan().SequenceEqual(parts[i - 1].Pixels)) differ++;
                widest = Math.Max(widest, parts[i].At - parts[i - 1].At);
            }
            Say($"      the album while a tile plays: the tile put {shown} pictures on screen in {took} ms; {parts.Count - 1} of them caught ({wide}x{high} dots), {differ} differ from the one before, at most {widest:0} ms apart");
            if (parts.Count < 2 || differ == 0) { Say("      the tile's playing does not show in its drawing: no moving album"); return; }
            // The 4 s whose longest wait between two pictures caught is the shortest (counting the wait after the last one in them).
            int first = 0;
            double steadiest = double.MaxValue;
            for (int s = 0; s < parts.Count && parts[s].At + HoverLong <= parts[^1].At; s++) {
                double gap = 0, end = parts[s].At + HoverLong;
                for (int i = s + 1; i < parts.Count; i++) {
                    gap = Math.Max(gap, Math.Min(parts[i].At, end) - parts[i - 1].At);
                    if (parts[i].At >= end) break;
                }
                if (gap < steadiest) { steadiest = gap; first = s; }
            }
            if (steadiest == double.MaxValue) { Say("      fewer than 4 s were taken: no moving album"); return; }
            Say($"      the WebP is the 4 s from {parts[first].At:0} ms on, at most {steadiest:0} ms apart there");
            string folder = Path.Combine(OutFolder, tag, "hover");
            string made = Path.Combine(OutFolder, tag, "8 album hover.webp");
            int outHigh = (int)Math.Round(whole.Height * (double)HoverWide / whole.Width / 2) * 2;
            await Task.Run(() => {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                Directory.CreateDirectory(folder);
                var list = new System.Text.StringBuilder();
                using var piece = new SKBitmap(new SKImageInfo(wide, high, SKColorType.Bgra8888, SKAlphaType.Premul));
                using var full = whole.Copy();
                // Even steps: at each 1/25 s, the tile's last picture by then.
                double step = 1000.0 / HoverFps, start = parts[first].At;
                int count = 0;
                for (int k = 0, i = first; k * step < HoverLong; k++) {
                    while (i + 1 < parts.Count && parts[i + 1].At <= start + k * step) i++;
                    System.Runtime.InteropServices.Marshal.Copy(parts[i].Pixels, 0, piece.GetPixels(), parts[i].Pixels.Length);
                    using (var canvas = new SKCanvas(full)) canvas.DrawBitmap(piece, x0, y0);
                    using var small = full.Resize(new SKImageInfo(HoverWide, outHigh, SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKCubicResampler.Mitchell));
                    string name = k.ToString("000") + ".png";
                    using (var image = SKImage.FromBitmap(small)) using (var data = image.Encode(SKEncodedImageFormat.Png, 100)) using (var stream = File.Create(Path.Combine(folder, name))) data.SaveTo(stream);
                    list.Append("file '").Append(name).Append("'\nduration ").Append((step / 1000).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                    count = k + 1;
                }
                // (Each picture keeps its own 1/25 s, the last one too. Giving the last one again, as before, made the WebP's last
                // picture 80 ms, a small hold where it loops.)
                File.WriteAllText(Path.Combine(folder, "list.txt"), list.ToString());
                var (exit, _, errors) = AlbumPlayer.Media.Ffmpeg.Run(TestMedia.Ffmpeg()!, "-hide_banner -y -f concat -safe 0 -i " + AlbumPlayer.Media.Ffmpeg.Quote(Path.Combine(folder, "list.txt"))
                    + " -fps_mode vfr -c:v libwebp_anim -q:v 75 -loop 0 -an " + AlbumPlayer.Media.Ffmpeg.Quote(made), 180000, quiet: true);
                if (exit != 0 || !File.Exists(made)) Fail("the moving album was not made: " + errors[^Math.Min(errors.Length, 600)..]);
                else Say($"      8 album hover.webp {new FileInfo(made).Length / 1024} KB, {HoverWide}x{outHigh}, {count} pictures of {step / 1000:0.00} s");
                Directory.Delete(folder, true);
            });
        } finally { grid.HoverForChecks(-1); whole.Dispose(); }
    }

    /// <summary>One language in one run: some words are made once for the whole run.</summary>
    public static async Task Run(bool korean) {
        if (TestMedia.RealFolder() is not { } tests) { Say("      (no sample media folder: skipped)"); return; }
        await One(tests, korean);
    }

    static async Task One(string tests, bool korean) {
        string tag = korean ? "store-ko" : "store-en";
        Say("== " + tag + " ==");
        string media = korean ? @"C:\우리집 앨범" : @"C:\Family album";
        string trips = Path.Combine(media, korean ? TripFolder.Ko : TripFolder.En);
        string data = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "store-" + Guid.NewGuid().ToString("N")[..8]);
        // An empty folder of that name left by a run that was stopped is used and left as it was found (only what this run put
        // in it is taken out again); one with anything in it is never touched.
        bool wasThere = Directory.Exists(media);
        if (wasThere && Directory.EnumerateFileSystemEntries(media).Any()) { Fail("already there: " + media); return; }
        var videos = new List<Media>();
        await Task.Run(() => { Directory.CreateDirectory(media); videos = TakeAll(tests, media, korean); });
        foreach (var v in videos) Say($"      {Path.GetFileName(v.Path)}: {v.Width}x{v.Height}, {v.LengthMs / 1000:0.0} s");
        Media? Video(string key) => videos.FirstOrDefault(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase));
        var player = Video(PlayerKey) ?? videos.FirstOrDefault(v => !v.Tall) ?? videos.FirstOrDefault();
        var gif = Video(GifKey) ?? videos.FirstOrDefault(v => v.Tall && v != player) ?? player;
        var basic = SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish)
            .With(AppSettings.NewFilePlace, AppSettings.NewFileTogether).With(AppSettings.ClipSeconds, 1)
            // (The pictures show the windows as they are used, not what a busy run leaves on them: no copies to play 4K videos
            // made meanwhile, no [Reduce lag] window when a scene is missed while they are made, no first-use tips over the work.)
            .With(AppSettings.PlayCopy, AppSettings.FourKNone).With(AppSettings.LagAutoHint, false).With(AppSettings.FirstTips, false);
        AppState.UseForChecks(basic);
        var plugged = new List<MountedVolume> {
            Drive("C", 1, korean ? "사진" : "Photos", 931.5, 402), Drive("Q", 2, korean ? "여행" : "Travel", 1863, 812), Drive("R", 3, korean ? "백업" : "Backup", 3726, 1290) };
        string Sign() => string.Concat(plugged.Select(d => d.Letter + "=" + d.Serial + ";"));
        var devices = new[] { new DriveDevice { Id = "A", Letters = ["Q"], Speed = ConnectionSpeed.Fast }, new DriveDevice { Id = "B", Letters = ["R"], Speed = ConnectionSpeed.Fast } };
        var opened = await MadeUp.Open(data, before: c => {
            MadeUp.NoDrives(c);
            c.DriveLetters = () => plugged.Select(d => d.Letter).ToList();
            c.DriveSignature = Sign;
            c.ReadDrives = answered => { foreach (var d in plugged) answered(d); return Task.CompletedTask; };
            c.ReadDrive = l => plugged.FirstOrDefault(d => d.Letter == l);
            var real = c.ReadFolder;
            c.ReadFolder = (path, ids, stop) => path.StartsWith(media, StringComparison.OrdinalIgnoreCase) ? real(path, ids, stop) : MadeUp.BigListing(path, 0);
            c.ShellPlacesForChecks = _ => [];
            c.ReadDevices = () => devices;
            c.EjectDevice = _ => EjectAnswer.Done;
        });
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        AppState.Remember("marqueeUses", "3");   // (the note about the right button is not in the pictures)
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
            await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
            foreach (var (key, at, cells) in Thumbnails)
                if (Video(key) is { } v) await Cover(catalog, v.Path, Math.Min(at, v.LengthMs * 0.7), e => e.FrameFill(cells));
            if (videos.Count == 0) Fail("no video to take the pictures of");
            await Until(() => catalog.Jobs.Summary().Open == 0, 240000);
            foreach (var job in catalog.Jobs.Snapshot().Where(j => j.IsOpen)) Say("      still working: " + job.Kind + " " + job.Title + " " + job.Detail);
            catalog.Jobs.ClearFinished();

            // 5. Making a GIF, first: the WebP it makes goes into the album of picture 3.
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
                await NoHalfRows(moving.SideForChecks, moving.Shell!);
                await Settle(moving, 500);
                await Take(moving.Shell!, Path.Combine(tag, "5 gif"));
                if (moving.SideForChecks.Content is Control column) column.Clip = null;
                moving.ChangeForChecks(o => o with { Side = GifSide, SideOriginal = false });
                await moving.HoldForMaking();
                moving.MakeForChecks();
                if (!await Until(() => moving.LastMadeForChecks != null, 180000) || moving.LastMadeForChecks is not { Length: > 0 } made || !File.Exists(made))
                    Fail("the WebP was not made");
                else {
                    string copy = Path.Combine(media, (korean ? "허스키 움짤" : "Husky loop") + Path.GetExtension(made));
                    File.Copy(made, copy, true);
                    File.Copy(made, Path.Combine(OutFolder, tag, "5 gif " + GifKey + Path.GetExtension(made)), true);
                    Say($"      made: {Path.GetFileName(made)} {new FileInfo(made).Length / 1024} KB, {moving.EffectiveForChecks.Side} on the long side; in the album as {Path.GetFileName(copy)}");
                }
                moving.Close();
                await Task.Delay(400);
                await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
            }
            // The album's folder read again (the WebP came after it was read), then the thumbnails of the WebP and of the photos.
            catalog.Open(media, WorkRank.OnScreen, fresh: true);
            await Task.Delay(500);
            await Until(() => catalog.Jobs.Summary().Open == 0, 60000);
            var lastOnes = Directory.EnumerateFiles(media, "*.webp").Concat(PhotoKeys.Select(k => Names.TryGetValue(k, out var n) ? (korean ? n.Ko : n.En) : k)
                .SelectMany(name => Directory.EnumerateFiles(media, name + ".*"))).ToList();
            foreach (string file in lastOnes) {
                bool photo = FileKinds.Of(file) == MediaKind.Photo;
                await Cover(catalog, file, photo ? null : 0, e => e.FrameFill(photo ? 2 : 1));
            }
            await Until(() => catalog.Jobs.Summary().Open == 0, 120000);

            // 1. Brightness, of both videos.
            for (int i = 0; i < Bright.Length; i++) {
                if (Video(Bright[i].Key) is not { } video) { Say("      not there: " + Bright[i].Key); continue; }
                await BrightnessPicture(catalog, video, Bright[i].SceneMs, Path.Combine(tag, i == 0 ? "1 brightness" : "1 brightness " + video.Key));
            }

            // 2. The player.
            if (player != null) {
                // (The one it shows has others before and after it.)
                var others = videos.Where(v => v != player).ToList();
                var items = others.Take(1).Append(player).Concat(others.Skip(1).Take(3)).Select(v => new ViewerItem(v.Path, Path.GetFileName(v.Path), MediaKind.Video, new FileInfo(v.Path).Length)).ToList();
                var viewer = ViewerWindows.Open(catalog, items, items.FindIndex(i => i.Path == player.Path), null)!;
                Harness.Place(viewer, Wide, High);
                await Until(() => viewer.Status is { Showing: true } s && s.PositionMs > Math.Min(4200, player.LengthMs * 0.7));
                viewer.Engine!.Command("play");
                await Task.Delay(400);
                viewer.Engine!.Mouse(new HostMouseEvent(HostMouse.Move, 900, (int)(High * viewer.RenderScaling - 90), 0, false));
                await Settle(viewer, 700);
                viewer.Engine!.Mouse(new HostMouseEvent(HostMouse.Move, 902, (int)(High * viewer.RenderScaling - 92), 0, false));
                await Settle(viewer, 400);
                await Take(viewer, Path.Combine(tag, "2 player"));
                var ended = viewer.Engine!.Ended;
                viewer.Close();
                await Task.WhenAny(ended, Task.Delay(4000));
            }

            // 3. The album, and the moving one for the site.
            async Task<FolderWindow> Album(CorePlace place, int tile) {
                var window = new FolderWindow(catalog, place);
                Harness.Place(window, Wide, High);
                window.Tiles.TileSize = tile;
                window.Show();
                await Settle(window, 400);
                await Until(() => window.Tiles.IsSettled);
                await Settle(window, 400);
                return window;
            }
            // (The size a new album has, 120: the person sees it first, and the pictures are bigger.)
            var album = await Album(CorePlace.Everything, GridRules.DefaultTile);
            await Take(album, Path.Combine(tag, "3 album"));
            await Hover(album, gif, tag);
            album.Close();

            if (player != null) {
                // 4. Making a thumbnail, three cells wide: '내 바둑판에서는 이렇게 보여요' shows it filling the three, not one cell beside two
                // empty frames.
                var make = ViewerWindows.MakeCover(catalog, new CoverRequest { Path = player.Path, SceneMs = Math.Min(3000, player.LengthMs * 0.7) }, null, null)!;
                Harness.Place(make, Wide, High);
                await Until(() => make.Status.Cover != null && make.PaneForChecks.IsOn);
                make.Engine!.FrameFill(3);
                await Settle(make, 1500);
                await NoHalfRows(make.PaneForChecks.SideForChecks, make);
                await Settle(make, 400);
                await Take(make, Path.Combine(tag, "4 thumbnail"));
                make.PaneForChecks.Off();
                make.Engine!.EndCover(false);
                await Task.Delay(300);
                var ended = make.Engine!.Ended;
                make.Close();
                await Task.WhenAny(ended, Task.Delay(4000));
            }

            // 6. Taking a drive out, from another folder than the album's.
            var eject = await Album(Directory.Exists(trips) ? CorePlace.Folder(trips) : CorePlace.Everything, GridRules.DefaultTile);
            eject.EjectButtonForChecks.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => eject.EjectListForChecks is { } l && l.RowsForChecks.Count == 2);
            await Settle(eject, 500);
            await Take(eject, Path.Combine(tag, "6 eject"));
            eject.Close();

        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            foreach (var left in ViewerWindows.Open_.ToList()) { left.PaneForChecks.Off(); left.Engine?.EndCover(false); await Task.Delay(200); left.Close(); }
            foreach (var left in FolderWindows.Open_.ToList()) left.Close();
            ViewerWindow.StartMutedForChecks = ViewerWindow.TreatAsActive = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(data);
            await Task.Run(() => { try { if (!wasThere) Directory.Delete(media, true); else foreach (string inside in Directory.EnumerateFileSystemEntries(media).ToList()) { if (Directory.Exists(inside)) Directory.Delete(inside, true); else File.Delete(inside); } } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { Fail("left behind: " + media + " " + problem.Message); } });
        }
    }
}
