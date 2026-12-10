using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

// "How big should a cover's picture be saved?": the card's two drawings, how much room the covers take now, four
// lines about what the choice means, and the button that takes the saved original-size pictures away again.
public sealed partial class OptionsWindow {
    Setting FullSetting() {
        var setting = OnOff(AppSettings.CoverFull, AppSettings.CoverFull.Title.Now,
            new Choice(T("원본 크기도 함께", "The original size too"),
                T("줄이지 않고 자른 그림을 하나 더 저장해요. 썸네일을 복사하거나 크게 볼 때 이 그림을 써요.", "One more picture is saved, cut without being made smaller. It is used when you copy a thumbnail or look at it large.") + "\n" +
                T("썸네일 1,000개에 2.7GB쯤", "About 2.7GB for 1,000 thumbnails")) { Picture = () => FullDrawing(both: true) },
            new Choice(T("알맞은 크기", "A fitting size"),
                T("긴 쪽 2,400픽셀까지. 휴대폰과 모니터에 꽉 차게 보이고, 채팅이나 글에 올리기에 충분해요.", "Up to 2,400 pixels on the long side. It fills a phone or a monitor, and is enough to post in a chat or on a page.") + "\n" +
                T("썸네일 1,000개에 0.4GB쯤", "About 0.4GB for 1,000 thumbnails")) { Picture = () => FullDrawing(both: false) },
            offFirst: true);
        setting.Columns = 1;
        setting.Gist = T("원본 크기도 남기면 확대·인쇄에 좋고 C: 용량을 썸네일 1,000개당 약 2.7GB(알맞은 크기 약 0.4GB) 써요. 볼 때 렉이 아니라 만들 때만 부담이 생기고 대기열에 쌓여 안 쓸 때 할 수 있어요.",
            "Keeping the original size is great for zooming or printing and uses ~2.7 GB per 1,000 thumbnails on C: (vs ~0.4 GB). Extra work happens only while making—not while watching—and jobs are queued to run anytime you are not using the computer.");
        setting.Lines = [T("썸네일을 만들면 원본에서 자른 그림이 앱 안(C:)에 저장돼요. 원본 파일은 바뀌지 않아요.", "When you make a thumbnail, the picture cut from the original is saved inside the app (on C:). The original file is not changed.")];
        setting.Extra = FullMore;
        return setting;
    }

    // One small picture, or the small one and a big one beside it: lines and faces drawn here, in the colors of the words
    // around them, so they read on the light and on the dark ground alike.
    static Control FullDrawing(bool both) {
        const string small = "M 5,13 L 15,13 A 2,2 0 0 1 17,15 L 17,33 A 2,2 0 0 1 15,35 L 5,35 A 2,2 0 0 1 3,33 L 3,15 A 2,2 0 0 1 5,13 Z";
        const string smallInside = "M 4.5,30.5 L 8.5,25 L 11.5,28.5 L 13.3,26.8 L 15.6,30 M 12.6,18.2 A 1.4,1.4 0 1 1 12.59,18.2";
        const string big = "M 26,3 L 48,3 A 3,3 0 0 1 51,6 L 51,34 A 3,3 0 0 1 48,37 L 26,37 A 3,3 0 0 1 23,34 L 23,6 A 3,3 0 0 1 26,3 Z";
        const string bigInside = "M 25.5,29.5 L 33,19.5 L 38,25.5 L 41,22.5 L 48.5,30 M 42,10.2 A 2.6,2.6 0 1 1 41.99,10.2";
        var box = new Canvas { Width = 54, Height = 40, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
        void Add(string data, bool face) {
            var path = new Path { Data = Geometry.Parse(data), StrokeThickness = 1.4, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round };
            if (face) { path[!Shape.FillProperty] = path.GetResourceObservable("Subtle").ToBinding(); path.Opacity = 0.13; }
            else path[!Shape.StrokeProperty] = path.GetResourceObservable("Subtle").ToBinding();
            box.Children.Add(path);
        }
        Add(small, face: true);
        Add(small, face: false);
        Add(smallInside, face: false);
        if (both) {
            Add(big, face: true);
            Add(big, face: false);
            Add(bigInside, face: false);
        }
        return box;
    }

    // "40.2GB", "8.7MB", "512KB": short, the way a drive's room is written.
    static string Room(long bytes) {
        const double MB = 1048576.0, GB = MB * 1024;
        var plain = System.Globalization.CultureInfo.InvariantCulture;
        if (bytes >= GB) return (Math.Floor(bytes / GB * 10) / 10).ToString("0.#", plain) + "GB";
        if (bytes >= MB * 100) return Math.Floor(bytes / MB).ToString("0", plain) + "MB";
        if (bytes >= MB) return (Math.Floor(bytes / MB * 10) / 10).ToString("0.#", plain) + "MB";
        return bytes <= 0 ? "0MB" : Math.Max(1, bytes / 1024).ToString("0", plain) + "KB";
    }

    internal static string UsageWords(CoverUsage usage) {
        string drive = usage.Drive.Length > 0 ? usage.Drive : "C:";
        string words = usage.FreeBytes >= 0
            ? L.PF("{0}에 {1} 남아 있어요 · 지금 썸네일이 쓰는 용량 {2}", "{1} left on {0} · thumbnails use {2} now", drive, Room(usage.FreeBytes), Room(usage.CoverBytes))
            : L.PF("지금 썸네일이 쓰는 용량 {0}", "Thumbnails use {0} now", Room(usage.CoverBytes));
        if (usage.FullCount > 0) words += L.PF(" (원본 크기 그림은 따로 {0})", " (original-size pictures another {0})", Room(usage.FullBytes));
        return words;
    }

    internal CoverUsage? FullUsageForChecks { get; private set; }
    internal Button? FullDeleteForChecks { get; private set; }
    /// <summary>For the checks: the question before the pictures are deleted is answered with this, without a window.</summary>
    internal static bool? FullAnswerForChecks { get; set; }

    Control FullMore(Setting setting, Page on) {
        var usage = Words("", 13, true);
        usage.Margin = new Thickness(0, 12, 0, 0);
        usage.IsVisible = false;
        var lines = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Spacing = 6, IsVisible = false };
        foreach (var (icon, words) in new[] {
            (Icons.Search, T("썸네일을 인쇄하거나 다시 편집하거나 크게 확대해서 보는 분, C 드라이브가 넉넉한 분은 [[원본 크기도 함께]]가 좋아요.", "If you print thumbnails, edit them again or look at them much enlarged, and C: has plenty of room, [[The original size too]] is the one for you.")),
            (Icons.Grid4, T("앨범이 뜨는 속도와 스크롤은 같아요. 앨범은 언제나 알맞은 크기의 그림을 써요.", "The album opens and scrolls just as fast. The album always uses the picture of the fitting size.")),
            (Icons.Recent, T("영상을 볼 때 렉이 아니라 썸네일을 만드는 동안만 부담이 생겨요. 이 경우에도 작업이 대기열에 쌓여 저장되므로 컴퓨터를 사용하지 않을 때 얼마든지 처리할 수 있어요.", "Extra work only happens while making thumbnails, not while watching videos. Jobs are saved in the queue, so you can run them anytime you are not using the computer.")),
            (Icons.Forward, T("지금부터 만들거나 고치는 썸네일부터예요. 이미 만든 것은 [[썸네일 수정]]에서 다시 저장하면 원본 크기도 생겨요.", "It starts with the thumbnails you make or change from now on. One you already have gets its original size too when you save it again in [[Change the thumbnail]].")),
            (Icons.Back, T("언제든 [[알맞은 크기]]로 돌아올 수 있어요. 저장해 둔 원본 크기 그림은 그대로 남아요.", "You can go back to [[A fitting size]] at any time. The original-size pictures already saved stay as they are.")),
        }) {
            var drawing = Icons.Draw(icon, 15, "Subtle");
            drawing.VerticalAlignment = VerticalAlignment.Top;
            drawing.Margin = new Thickness(1, 3, 10, 0);
            DockPanel.SetDock(drawing, Dock.Left);
            lines.Children.Add(new DockPanel { Children = { drawing, Rich(words, 13, false) } });
        }
        bool detailOpen = false;
        var detailBtn = new Button {
            Classes = { "plain" },
            Content = T("자세히 알아보기", "Learn more") + "  ▾",
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
        };
        detailBtn.Click += (_, _) => {
            detailOpen = !detailOpen;
            lines.IsVisible = detailOpen;
            detailBtn.Content = T("자세히 알아보기", "Learn more") + (detailOpen ? "  ▴" : "  ▾");
            detailBtn.Classes.Set("chosen", detailOpen);
            if (detailOpen) Layouts.Renew(lines);
        };
        var said = Words("", 13, true);
        said.Margin = new Thickness(0, 8, 0, 0);
        said.IsVisible = false;
        var delete = new Button { Classes = { "plain" }, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
        FullDeleteForChecks = delete;
        long counted = 0;
        bool counting = false, again = false;
        // Counted behind (a folder for every cover is gone through); the card says it when it is known, and never waits for it.
        void Count() {
            if (closed || AppState.Catalog is not { } catalog) return;
            if (counting) { again = true; return; }
            counting = true;
            counted = Environment.TickCount64;
            Task.Run(catalog.CoverUsage).ContinueWith(task => Dispatcher.UIThread.Post(() => {
                counting = false;
                if (closed) return;
                if (task.IsCompletedSuccessfully) {
                    var now = task.Result;
                    FullUsageForChecks = now;
                    usage.Text = TextRules.KeepWords(UsageWords(now));
                    usage.IsVisible = true;
                    delete.IsVisible = now.FullCount > 0;
                    delete.Content = L.PF("저장해 둔 원본 크기 그림 모두 지우기 ({0})", "Delete all saved original-size pictures ({0})", Room(now.FullBytes));
                }
                if (again) { again = false; Count(); }
            }), TaskScheduler.Default);
        }
        delete.Click += async (_, _) => {
            try {
                if (AppState.Catalog is not { } catalog) return;
                bool yes = FullAnswerForChecks ?? await AskWindow.Ask(this, new LocalText("원본 크기 그림 지우기", "Delete original-size pictures"),
                    T("저장해 둔 원본 크기 그림을 모두 지울까요?", "Delete all the original-size pictures that are saved?"),
                    T("원본 크기 그림만 지워요. 썸네일과 원본 파일은 그대로예요.", "Only the original-size pictures are deleted. The thumbnails and the original files stay as they are."),
                    T("모두 지우기", "Delete all"));
                if (!yes || closed) return;
                delete.IsEnabled = false;
                int gone = await Task.Run(catalog.DeleteAllFull);
                if (closed) return;
                delete.IsEnabled = true;
                said.Text = TextRules.KeepWords(L.PF("원본 크기 그림 {0}개를 지웠어요. 썸네일은 그대로예요.", "{0} original-size pictures were deleted. The thumbnails are as they were.", gone.ToString("N0", L.Culture)));
                said.IsVisible = true;
                Count();
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
        };
        // Counted again whenever the page is come back to or something on it changes, a few seconds apart at the least.
        void Show() { if (Environment.TickCount64 - counted > 3000) Count(); }
        Count();
        on.Updates.Add(Show);
        return new StackPanel { Children = { usage, detailBtn, lines, delete, said } };
    }
}
