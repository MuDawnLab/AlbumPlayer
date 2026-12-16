using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Faces;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class FaceCheck {
    static IEnumerable<T> All<T>(Visual root) where T : Visual => root.GetVisualDescendants().OfType<T>();
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static Button? Named(Visual root, string label) => All<Button>(root).FirstOrDefault(b => b.IsEffectivelyVisible && b.Content is string s && s == label);
    static Border CardWith(FaceWindow w, Func<string, bool> title) => All<Border>(w.ListForChecks).First(b => b.Classes.Contains("card") && All<TextBlock>(b).Any(t => title(Plain(t))));
    static string Plain(TextBlock t) => (t.Inlines is { Count: > 0 } lines ? string.Concat(lines.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : t.Text ?? "").Replace("⁠", "");

    static async Task Grouped(FaceWindow w) {
        await Until(() => !w.SearchForChecks.Loading && !w.SearchForChecks.Busy && !w.GroupingForChecks, 120000);
        await Settle(w, 250);
    }

    static async Task Pictures4(FaceWindow w, string name, (double W, double H)[] sizes, Action? before = null) {
        foreach (bool dark in new[] { false, true })
            foreach (bool korean in new[] { true, false }) {
                AppState.Change(AppSettings.Theme, dark ? AppSettings.ThemeDark : AppSettings.ThemeLight);
                AppState.Change(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish);
                foreach (var (width, height) in sizes) {
                    Place(w, width, height);
                    await Settle(w, 200);
                    before?.Invoke();
                    await Until(() => All<FaceGrid>(w).All(g => !g.IsEffectivelyVisible) || w.PicturesForChecks.CountForChecks > 0, 3000);
                    await Settle(w, 350);
                    await Snap(w, $"face-{name}-{width:0}-{(korean ? "ko" : "en")}-{(dark ? "dark" : "light")}");
                }
            }
        AppState.Change(AppSettings.Theme, AppSettings.ThemeLight);
        AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);
        Place(w, 900, 650);
        await Settle(w, 200);
    }

    /// <summary>The window about faces as it is used: looked at, named, yes and no, taken out, the slider, opened, deleted; at the
    /// sizes the person uses, Korean and English, light and dark.</summary>
    public static async Task Screens() {
        Say("== the window about faces ==");
        if (TestMedia.RealFolder() == null) { Say("      (no sample media folder: skipped)"); return; }
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        MadeCheck.OnlyOwnDrive(catalog, room.Data);
        await catalog.AfterFirstScreen();
        await Task.Run(() => catalog.UseToolsForChecks(room.Ffmpeg, room.Ffprobe));
        FaceSearch.ModelFolder = Models;
        AppState.Change(AppSettings.PremakeTiles, "0");
        ViewerWindow.TreatAsActive = true;
        ViewerWindow.StartMutedForChecks = true;
        (double, double)[] sizes = [(1280, 672), (1138, 663), (960, 672), (900, 650)];
        string media = room.Media, inner = Path.Combine(media, "안쪽"), noTile = Path.Combine(media, "칸 그림 없음");
        try {
            await Task.Run(() => Media(media, room.Ffmpeg));
            await catalog.AddFolder(media);
            await Until(() => catalog.Listings.Find(media) != null && catalog.Listings.Find(inner) != null && catalog.Listings.Find(noTile) != null);
            await Tiles(catalog, media);
            await Tiles(catalog, inner);
            var folder = FolderWindows.Open(AlbumPlayer.Core.Place.Folder(media))!;
            Place(folder, 1280, 672);
            await Settle(folder, 400);

            // ----- where it is opened: the list of tags, also while there are none -----
            string Rows(Control at) => string.Join(" / ", All<TextBlock>(at).Where(t => t.IsEffectivelyVisible).Select(Plain));
            async Task List(string name) {
                folder.OpenTagsForChecks();
                await Settle(folder, 300);
                var list = folder.TagRowsForChecks!;
                Check(Rows(list).Contains(FaceTexts.Menu.Now), name + ": " + Rows(list));
                if (TopLevel.GetTopLevel(list) is { } top) await Snap(top, "face-0-" + name);
            }
            await List("no tags");
            await catalog.SetTag([new Tile { Folder = media, File = catalog.Listings.Find(media)!.Files[0] }], "강아지", true);
            await catalog.RecordsLineForChecks;
            await List("tags");
            Click(All<Button>(folder.TagRowsForChecks!).First(b => All<TextBlock>(b).Any(t => Plain(t) == FaceTexts.Menu.Now)));
            await Settle(folder, 300);
            var w = FaceWindow.OpenForChecks!;
            Check(w != null, "its row opens the window");
            catalog.DeleteTag("강아지");
            await catalog.RecordsLineForChecks;
            Place(w!, 900, 650);
            await Grouped(w!);
            Say("      " + w!.StatusForChecks + " | " + w.MissingTextForChecks);
            Check(ReferenceEquals(FaceWindow.Open(catalog, folder), w) && w.StatusForChecks.Contains("19") && w.StartForChecks is { IsVisible: true, IsEnabled: true } && !w.StopForChecks.IsVisible && !w.MissingForChecks.IsEffectivelyVisible, "opened: what there is to look at, nothing begun, one window only");
            Check(FaceSearch.ChildrenForChecks == 0 && !File.Exists(room.Paths.FacesDb), "no copy of the program, no file");
            await Pictures4(w, "1-first", sizes);
            // ----- looking -----
            var playing = new object();
            catalog.Playing.Set(playing, true);
            Click(w.StartForChecks);
            await Until(() => w.SearchForChecks.Resting, 5000);
            await Settle(w, 200);
            Check(w.StopForChecks.IsVisible && !w.StartForChecks.IsVisible && w.StatusForChecks.StartsWith("영상을 보는 동안"), "while a video plays: " + w.StatusForChecks);
            await Snap(w, "face-2-resting");
            Check(catalog.Jobs.Snapshot().Any(j => j.IsOpen && j.Kind == JobKind2.Faces), "it is among the work behind, where it can be stopped too");
            catalog.Playing.Set(playing, false);
            await Until(() => w.SearchForChecks.Done > 0 || !w.SearchForChecks.Busy, 20000);
            Say("      " + w.StatusForChecks);
            await Grouped(w);
            Say("      " + w.StatusForChecks);
            Check(w.StatusForChecks == "그림 19장을 모두 봤어요 · 얼굴 16개" && !w.StartForChecks.IsEnabled && (string?)w.StartForChecks.Content == FaceTexts.FindNew.Ko, "done: how many pictures and faces, and nothing more to find");
            Check(w.MissingForChecks.IsEffectivelyVisible && w.MissingTextForChecks.Contains("3개"), "then it says what has no tile picture yet: " + w.MissingTextForChecks);
            Check(w.GroupsForChecks.Count == 2 && w.SinglesForChecks.Count == 1, $"{w.GroupsForChecks.Count} groups, {w.SinglesForChecks.Count} alone");
            await Until(() => w.PicturesForChecks.CountForChecks >= 12, 5000);
            await Pictures4(w, "3-groups", sizes, () => w.ScrollerForChecks.Offset = default);
            // ----- the mouse on a face, two clicks -----
            FaceGrid GridOf(Border card, int which = 0) => All<FaceGrid>(card).ElementAt(which);
            var violin = CardWith(w, t => t.StartsWith("사람 1"));
            var grid = GridOf(violin);
            ((FaceGrid.IOwner)w).Hover(grid, grid.FacesForChecks[1], grid.PlaceForChecks(1));
            await Until(() => w.NamesForChecks.Shown != null, 2000);
            await Settle(w, 200);
            Check(w.NamesForChecks.Shown == grid.FacesForChecks[1].Picture.Name, "the mouse on a face: " + w.NamesForChecks.Shown);
            await Snap(w, "face-4-name");
            ((FaceGrid.IOwner)w).Hover(grid, null, default);
            ((FaceGrid.IOwner)w).Open(grid.FacesForChecks.First(f => f.Picture.Name.EndsWith(".jpg")));
            Check(await Until(() => ViewerWindows.Open_.Count == 1 && ViewerWindows.Open_[0].Status is { Showing: true }, 10000), "two clicks open the file in the large view");
            var ending = ViewerWindows.Open_[0].Engine!.Ended;
            ViewerWindows.Open_[0].Close();
            await Task.WhenAny(ending, Task.Delay(4000));
            // ----- naming a group, the name typed -----
            var box = All<TextBox>(violin).First();
            box.Text = "장인";
            Click(Named(violin, FaceTexts.NameAll.Ko)!);
            await catalog.RecordsLineForChecks;
            Click(Named(w, "다시 정렬")!);
            await Grouped(w);
            Check(w.GroupsForChecks[0] is { Name: "장인", Faces.Count: 9 } && catalog.Model.Tags.CountOf("장인") == 9, $"named: \"{w.GroupsForChecks[0].Name}\" with {w.GroupsForChecks[0].Faces.Count} faces, {catalog.Model.Tags.CountOf("장인")} files carry the tag");
            // ----- the missing ones: found and offered, not tagged -----
            Click(w.MissingForChecks);
            await Until(() => w.SearchForChecks.Busy, 3000);
            await Grouped(w);
            var person = w.GroupsForChecks[0];
            Check(w.SearchForChecks.Missing == 0 && person.New.Count == 2 && catalog.Model.Tags.CountOf("장인") == 9 && !w.MissingForChecks.IsVisible, $"[이것도 찾기]: {person.New.Count} more face that looks like them is offered, and not tagged");
            await Pictures4(w, "5-offered", [(1138, 663), (900, 650)], () => w.ScrollerForChecks.Offset = default);
            Click(Named(CardWith(w, t => t.StartsWith("장인")), FaceTexts.Yes.Format("장인"))!);
            await catalog.RecordsLineForChecks;
            Click(Named(w, "다시 정렬")!);
            await Grouped(w);
            Check(w.GroupsForChecks[0] is { Faces.Count: 11, New.Count: 0 } && catalog.Model.Tags.CountOf("장인") == 11, "[네, ‘장인’ 맞아요]");
            // ----- not them: choose first -----
            var card = CardWith(w, t => t.StartsWith("장인"));
            Click(Named(card, FaceTexts.No.Format("장인"))!);
            await Settle(w, 150);
            Check(w.Notices.Showing?.Title == FaceTexts.ChooseFirst.Ko && w.GroupsForChecks[0].Faces.Count == 11, "with none chosen it says to choose first");
            await Snap(w, "face-6-choose-first");
            grid = GridOf(card);
            grid.ClickForChecks(0);
            grid.ClickForChecks(2);
            Check(w.ChosenForChecks.Count == 2, "two are chosen");
            await Settle(w, 150);
            await Snap(w, "face-7-chosen");
            grid.ClickForChecks(2);
            var left = w.ChosenForChecks.Single();
            var positions = grid.FacesForChecks.ToArray();
            var offsetBefore = w.ScrollerForChecks.Offset;
            var roundsBefore = w.RoundsForChecks;
            Click(Named(card, FaceTexts.No.Format("장인"))!);
            await catalog.RecordsLineForChecks;
            await Settle(w, 150);
            Check(w.RoundsForChecks == roundsBefore && w.ScrollerForChecks.Offset == offsetBefore &&
                grid.FacesForChecks.SequenceEqual(positions) && ((FaceGrid.IOwner)w).IsExcluded(left),
                "remaining faces keep their slots without scrolling or regrouping");
            await Snap(w, "face-7-excluded");
            Click(Named(w, "다시 정렬")!);
            await Grouped(w);
            Check(w.GroupsForChecks[0].Faces.Count == 10 && left.IsNot("장인") && catalog.Model.Tags.CountOf("장인") == 10, "[선택한 얼굴은 ‘장인’ 아니에요]: it leaves, and its file is not tagged any more");
            // ----- take one out -----
            card = CardWith(w, t => t.StartsWith("사람 1"));
            grid = GridOf(card);
            int there = grid.FacesForChecks.Count;
            grid.ClickForChecks(1);
            Click(Named(card, FaceTexts.TakeOut.Ko)!);
            Click(Named(w, "다시 정렬")!);
            await Grouped(w);
            Check(w.GroupsForChecks.First(g => g.Name == null).Faces.Count == there - 1 && w.SinglesForChecks.Any(f => f.Alone), "[선택한 얼굴 빼기]: it stands alone");
            // ----- one name for one chosen face of the singles -----
            w.ScrollerForChecks.ScrollToEnd();
            await Settle(w, 300);
            var unfold = All<Button>(w.ListForChecks).First(b => b.Content is string s && s.StartsWith("한 번만 나온"));
            Click(unfold);
            await Settle(w, 300);
            w.ScrollerForChecks.ScrollToEnd();
            await Until(() => w.PicturesForChecks.CountForChecks >= 14, 4000);
            await Pictures4(w, "8-alone", [(1138, 663), (960, 672)], () => w.ScrollerForChecks.ScrollToEnd());
            var alone = All<Border>(w.ListForChecks).First(b => b.Classes.Contains("card") && All<Button>(b).Any(x => x.Content is string s && s.StartsWith("한 번만 나온")));
            All<TextBox>(alone).First().Text = "정장 입은 사람";
            Click(Named(alone, FaceTexts.NameChosen.Ko)!);
            await Settle(w, 100);
            Check(!catalog.Model.Tags.Has("정장 입은 사람"), "of those that stand alone nobody is named without being chosen");
            All<FaceGrid>(alone).First().ClickForChecks(0);
            Click(Named(alone, FaceTexts.NameChosen.Ko)!);
            await catalog.RecordsLineForChecks;
            Click(Named(w, "다시 정렬")!);
            await Grouped(w);
            Check(catalog.Model.Tags.CountOf("정장 입은 사람") == 1 && w.GroupsForChecks.Count(g => g.Name != null) == 2, "and one that is chosen is");
            // ----- the slider, the number, [Reset] and back -----
            int rounds = w.RoundsForChecks;
            w.LikenessForChecks.Value = 0.5;
            w.LikenessForChecks.Value = 0.62;
            await Task.Delay(600);
            await Grouped(w);
            Check(w.RoundsForChecks == rounds + 1 && w.NumberForChecks.Text == "0.62", $"the slider: grouped once when it rests ({w.RoundsForChecks - rounds}), and the number follows ({w.NumberForChecks.Text})");
            Click(w.ResetForChecks);
            await Task.Delay(500);
            await Grouped(w);
            Check(w.LikenessForChecks.Value == 0.36 && (string?)w.ResetForChecks.Content == FaceTexts.ResetBack.Ko, "[원래대로]: 0.36, and the button takes it back");
            Click(w.ResetForChecks);
            await Task.Delay(500);
            await Grouped(w);
            Check(Math.Abs(w.LikenessForChecks.Value - 0.62) < 1e-9 && (string?)w.ResetForChecks.Content == FaceTexts.Reset.Ko, "[되돌리기]: what it was");
            await Task.Delay(300);
            Check((await File.ReadAllTextAsync(room.Paths.FaceLikenessFile)).Trim() == "0.62", "it is remembered, outside the records");
            // ----- a picture that is not on C: any more -----
            var gone = w.SearchForChecks.Faces().First(f => f.Picture.Name == "남자.avif");
            await Task.Run(() => File.Delete(gone.Picture.File));
            w.Close();
            await Settle(folder, 300);
            Check(FaceWindow.OpenForChecks == null, "closed");
            w = FaceWindow.Open(catalog, folder);
            Place(w, 900, 650);
            await Grouped(w);
            await Until(() => w.PicturesForChecks.IsMissing(w.SearchForChecks.Faces().First(f => f.Picture.Name == "남자.avif")), 5000);
            Check(Math.Abs(w.LikenessForChecks.Value - 0.62) < 1e-9 && w.GroupsForChecks.Count(g => g.Name != null) == 2, "opened again: how alike, and the names, are as they were");
            gone = w.SearchForChecks.Faces().First(f => f.Picture.Name == "남자.avif");
            w.LikenessForChecks.Value = 0.36;
            await Task.Delay(500);
            await Grouped(w);
            card = All<Border>(w.ListForChecks).First(b => b.Classes.Contains("card") && All<FaceGrid>(b).Any(g => g.FacesForChecks.Contains(gone)));
            card.BringIntoView();
            await Settle(w, 500);
            await Snap(w, "face-9-no-picture");
            Check(!File.Exists(gone.Picture.File), "a face whose picture is gone from C: shows the file's name, and nothing is made again for it");
            // ----- everything deleted -----
            w.ScrollerForChecks.ScrollToEnd();
            await Settle(w, 200);
            Click(Named(w, FaceTexts.Forget.Ko)!);
            await Until(() => All<Window>(w).Any() || w.OwnedWindows.Count > 0, 3000);
            var ask = w.OwnedWindows.OfType<AskWindow>().First();
            await Settle(ask, 200);
            await Snap(ask, "face-10-ask");
            Click(Named(ask, FaceTexts.ForgetYes.Ko)!);
            await Until(() => !File.Exists(room.Paths.FacesDb), 5000);
            await Grouped(w);
            Check(!File.Exists(room.Paths.FacesDb) && w.GroupsForChecks.Count == 0 && w.StartForChecks.IsEnabled && catalog.Model.Tags.Has("장인"), "[얼굴 정보 모두 지우기]: all gone, the tags stay");
            await Snap(w, "face-11-forgotten");
            w.Close();
            folder.Close();
            ErrorLog.Flush(500);
            string errors = Path.Combine(room.Data, "errors.txt");
            if (File.Exists(errors)) Say("      errors.txt: " + await Task.Run(() => File.ReadAllText(errors)));
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            FaceWindow.OpenForChecks?.Close();
            foreach (var v in ViewerWindows.Open_.ToArray()) v.Close();
            foreach (var f in FolderWindows.Open_.ToArray()) f.Close();
            ViewerWindow.TreatAsActive = false;
            ViewerWindow.StartMutedForChecks = false;
            await MpvSessions.ShutdownAll(4000);
            await NightCheck.Close(room);
        }
    }

    /// <summary>What is said of it elsewhere: the guide's card and the licenses (and how long those hold the window up).</summary>
    public static async Task Words() {
        Say("== what is said of finding faces ==");
        if (await NightCheck.Open() is not { } room) return;
        try {
            foreach (bool korean in new[] { true, false }) {
                AppState.Change(AppSettings.Language, korean ? AppSettings.LanguageKorean : AppSettings.LanguageEnglish);
                foreach (var (width, height) in new[] { (1138.0, 663.0), (960.0, 672.0) }) {
                    var options = OptionsWindow.Open(null, "tidy");
                    Place(options, width, height);
                    await Settle(options, 600);
                    var card = All<Border>(options.PageForChecks()).FirstOrDefault(b => b.Classes.Contains("card") && All<TextBlock>(b).Any(t => Plain(t) == (korean ? "얼굴로 사람 찾기" : "Finding people by face")));
                    Check(card != null, "the guide has its card");
                    card?.BringIntoView();
                    await Settle(options, 400);
                    await Snap(options, $"face-guide-{width:0}-{(korean ? "ko" : "en")}");
                    options.Close();
                    await Task.Delay(200);
                }
            }
            AppState.Change(AppSettings.Language, AppSettings.LanguageKorean);
            using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
            var licenses = new LicensesWindow();
            Place(licenses, 860, 620);
            licenses.Show();
            await Settle(licenses, 500);
            foreach (var part in LicensesWindow.Parts.Where(p => p.Name.StartsWith("ONNX") || p.Name.StartsWith("YuNet") || p.Name.StartsWith("SFace") || p.Name.StartsWith("SkiaSharp: third"))) {
                double from = LagWatch.Now;
                Click(All<Button>(licenses).First(b => b.Content is TextBlock t && t.Text == part.Name));
                await Settle(licenses, 400);
                string words = await Task.Run(() => LicensesWindow.Read(part.File));
                Check(words.Length > 500, $"{part.Name}: {words.Length:N0} letters; {watch.Between(from, LagWatch.Now)}");
            }
            await Snap(licenses, "face-licenses");
            string whole = await Task.Run(() => LicensesWindow.Read("onnxruntime-notices.txt"));
            Check(string.Concat(await Task.Run(() => Enumerable.Range(1, 3).Select(i => LicensesWindow.Read($"onnxruntime-notices.txt#{i}/3")).ToList())) == whole, "the three parts are the whole");
            licenses.Close();
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            OptionsWindow.OpenForChecks?.Close();
            await NightCheck.Close(room);
        }
    }

    /// <summary>The window with very many faces: opening, scrolling, the slider, naming, and the memory given back.</summary>
    public static async Task Screen() {
        int count = int.TryParse(Environment.GetEnvironmentVariable("GANJIK_FACES"), out int asked) ? asked : 10000;
        Say($"== the window with {count:N0} faces ==");
        if (await NightCheck.Open() is not { } room) return;
        var catalog = room.Catalog;
        MadeCheck.OnlyOwnDrive(catalog, room.Data);
        await catalog.AfterFirstScreen();
        FaceSearch.ModelFolder = Models;
        try {
            // Some real tile pictures to cut faces from.
            var tiles = await Task.Run(() => Scenes().Take(20).Select((f, i) => {
                string to = Path.Combine(room.Data, $"t{i}.jpg");
                using var picture = SkiaSharp.SKBitmap.Decode(f);
                using var small = picture.Resize(new SkiaSharp.SKImageInfo(picture.Width * 448 / Math.Max(picture.Width, picture.Height), picture.Height * 448 / Math.Max(picture.Width, picture.Height)), new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear));
                Pictures.SaveJpeg(small, to, 86);
                return to;
            }).ToList());
            var (numbers, faces) = await Task.Run(() => Made(count, Math.Max(40, count / 12), 11, 1.0, named: 0.12));
            var random = new Random(3);
            var pictures = new List<FacePicture>();
            for (int i = 0; i < faces.Count; i++) {
                var p = new FacePicture { Id = i + 1, Kind = FacePictureKind.Tile, Place = new StoredPath(1, @"\사진 " + i + ".jpg"), Current = true, Name = $"사진 {i:00000}.jpg", File = tiles[i % tiles.Count], Owner = 0 };
                p.Faces.Add(new FaceInfo { Id = i + 1, Picture = p, X = 0.2f + 0.3f * (float)random.NextDouble(), Y = 0.1f + 0.3f * (float)random.NextDouble(), W = 0.2f, H = 0.2f, Score = 0.9f, Row = faces[i].Row, Name = faces[i].Name });
                pictures.Add(p);
            }
            var folder = FolderWindows.Open(AlbumPlayer.Core.Place.Everything)!;
            Place(folder, 1280, 672);
            await Settle(folder, 600);
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            long Mb() { using var me = Process.GetCurrentProcess(); me.Refresh(); return me.PrivateMemorySize64 >> 20; }
            long before = Mb();
            using var watch = new LagWatch(work => Dispatcher.UIThread.Post(work, DispatcherPriority.Input));
            var w = FaceWindow.Open(catalog, folder);
            Place(w, 1138, 663);
            await Grouped(w);
            double from = LagWatch.Now;
            w.SearchForChecks.UseForChecks(pictures, numbers);
            await Until(() => w.GroupsForChecks.Count > 0, 300000);
            await Settle(w, 300);
            Say($"      {w.GroupsForChecks.Count:N0} groups ({w.GroupsForChecks.Count(g => g.Name != null)} named), {w.SinglesForChecks.Count:N0} alone; grouped and shown in {(LagWatch.Now - from) / 1000:F1} s; the screen meanwhile: {watch.Between(from, LagWatch.Now)}");
            // All the groups, scrolled from end to end and by jumps.
            await Until(() => Named(w.ListForChecks, FaceTexts.MoreGroups.Format(w.GroupsForChecks.Count - 40)) != null || w.GroupsForChecks.Count <= 40 || !Scrolled(), 8000);
            bool Scrolled() { w.ScrollerForChecks.Offset = w.ScrollerForChecks.Offset.WithY(w.ScrollerForChecks.Extent.Height); return true; }
            var more = Named(w.ListForChecks, FaceTexts.MoreGroups.Format(w.GroupsForChecks.Count - 40));
            if (more != null) {
                from = LagWatch.Now;
                Click(more);
                await Settle(w, 300);
                Say($"      [묶음 더 보기]: {watch.Between(from, LagWatch.Now)}; {w.ListForChecks.Cards.Count:N0} cards, {w.ListForChecks.MadeForChecks} made, {w.ScrollerForChecks.Extent.Height:N0} high");
            }
            foreach (double speed in new[] { 2000.0, 8000.0 }) {
                var gaps = new List<double>();
                double last = LagWatch.Now, start = last, y = 0;
                bool going = true;
                int most = 0;
                void Step(TimeSpan _) {
                    double now = LagWatch.Now;
                    gaps.Add(now - last);
                    y = (y + speed * (now - last) / 1000) % Math.Max(1, w.ScrollerForChecks.Extent.Height - w.ScrollerForChecks.Viewport.Height);
                    w.ScrollerForChecks.Offset = new Vector(0, y);
                    most = Math.Max(most, w.ListForChecks.MadeForChecks);
                    last = now;
                    if (going) w.RequestAnimationFrame(Step);
                }
                w.RequestAnimationFrame(Step);
                await Task.Delay(4000);
                going = false;
                gaps.Sort();
                Say($"      scrolling {speed:N0} a second: {gaps.Count} frames in 4 s, gap median {gaps[gaps.Count / 2]:F1}, 99% {gaps[(int)(gaps.Count * 0.99)]:F1}, longest {gaps[^1]:F1} ms; {watch.Between(start, LagWatch.Now)}; {most} cards at most, {w.PicturesForChecks.CountForChecks} face pictures, {Mb()} MB");
                await Settle(w, 300);
            }
            await Snap(w, "face-many-scrolled");
            // The slider pulled along: grouped once, when it rests.
            from = LagWatch.Now;
            int rounds = w.RoundsForChecks;
            for (double v = 0.36; v < 0.5; v += 0.01) { w.LikenessForChecks.Value = v; await Task.Delay(30); }
            Say($"      pulling the slider: {watch.Between(from, LagWatch.Now)}");
            await Until(() => w.RoundsForChecks > rounds && !w.GroupingForChecks, 300000);
            await Settle(w, 200);
            Say($"      grouped again after {(LagWatch.Now - from) / 1000:F1} s; {watch.Between(from, LagWatch.Now)}");
            // A group named: the screen at once, the grouping behind.
            w.ScrollerForChecks.Offset = default;
            await Settle(w, 400);
            var first = w.GroupsForChecks.First(g => g.Name == null);
            from = LagWatch.Now;
            _ = w.SearchForChecks.Name(first.Faces.ToList(), "새 사람");
            await Task.Delay(200);
            Say($"      naming {first.Faces.Count} faces: {watch.Between(from, LagWatch.Now)}");
            await Until(() => !w.GroupingForChecks, 300000);
            // Closed: given back.
            string Heap() => $"{GC.GetTotalMemory(false) >> 20} MB of objects, {GC.GetGCMemoryInfo().TotalCommittedBytes >> 20} MB kept for them";
            string open = $"{Mb()} MB ({Heap()})";
            from = LagWatch.Now;
            w.Close();
            await Settle(folder, 800);
            string closing = watch.Between(from, LagWatch.Now).ToString();
            first = default;
            w = null!;
            await Task.Delay(1500);
            string closed = $"{Mb()} MB ({Heap()})";
            (pictures, faces, numbers) = (null!, null!, null!);
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            await Task.Delay(300);
            Say($"      memory: {before} MB before, {open} with the window open, {closed} after it was closed, {Mb()} MB ({Heap()}) when the check lets go of its own; closing: {closing}");
            // The album's own grid, scrolled in the same way, to compare with.
            {
                string photos = await Task.Run(() => MadeUp.PhotoFolder("얼굴 창과 견주기", 400, 0));
                await catalog.AddFolder(photos);
                await Until(() => catalog.Listings.Find(photos) is { Files.Count: >= 400 }, 30000);
                folder.Go(AlbumPlayer.Core.Place.Folder(photos));
                await Until(() => folder.Tiles.Tiles.Count >= 400, 10000);
                folder.Tiles.TileSize = 160;
                await Settle(folder, 800);
                foreach (int round in new[] { 1, 2 }) {
                    var gaps = new List<double>();
                    double last = LagWatch.Now, start = last, y = 0;
                    bool going = true;
                    void Step(TimeSpan _) {
                        double now = LagWatch.Now;
                        gaps.Add(now - last);
                        y = (y + 2000 * (now - last) / 1000) % Math.Max(1, folder.Tiles.Layout.Height - folder.Tiles.Bounds.Height);
                        folder.Tiles.ScrollForChecks(y);
                        last = now;
                        if (going) folder.RequestAnimationFrame(Step);
                    }
                    folder.RequestAnimationFrame(Step);
                    await Task.Delay(4000);
                    going = false;
                    gaps.Sort();
                    Say($"      (the album's grid, to compare with, round {round}: {gaps.Count} frames in 4 s, gap median {gaps[gaps.Count / 2]:F1}, 99% {gaps[(int)(gaps.Count * 0.99)]:F1} ms; {watch.Between(start, LagWatch.Now)})");
                }
            }
            folder.Close();
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            FaceWindow.OpenForChecks?.Close();
            foreach (var f in FolderWindows.Open_.ToArray()) f.Close();
            await NightCheck.Close(room);
        }
    }
}
