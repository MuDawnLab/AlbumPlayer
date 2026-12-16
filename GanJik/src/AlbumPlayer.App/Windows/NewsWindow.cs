using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using static AlbumPlayer.Core.L;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

/// <summary>What is new in each version, all of it open (nothing to unfold).</summary>
public sealed class NewsWindow : AppWindow {
    static NewsWindow? open;

    public static void Open(Window? owner) {
        if (open != null) { if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal; open.Activate(); return; }
        open = new NewsWindow();
        open.Closed += (_, _) => open = null;
        if (owner != null) { open.WindowStartupLocation = WindowStartupLocation.CenterOwner; open.Show(owner); } else open.Show();
    }

    public NewsWindow() : base(false) {
        Tx.Follow(this, w => w.Title = GuideTexts.NewsOpen.Now);
        SetBaseSize(640, 600, 380, 300);
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Close(); } };
        var page = new StackPanel { Spacing = 24, Margin = new Thickness(26, 16, 26, 28) };
        page.Children.Add(NewsPage.Current(this));
        foreach (var news in GuideTexts.AllNews) page.Children.Add(NewsPage.History(news));
        Body = new ScrollViewer { Content = page, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }
}

internal static class NewsPage {
    static TextBlock Words(string text, double size, bool bold = false) => new() {
        Text = TextRules.KeepWords(text), TextWrapping = TextWrapping.Wrap, FontSize = size, LineHeight = size * 1.55,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal
    };

    internal static TextBlock Section(string title) {
        var heading = Words(title, 14, true);
        heading.Classes.Add("accent");
        heading.Margin = new Thickness(0, 8, 0, 0);
        return heading;
    }

    internal static Control Story(string title, string body, string tip = "", string[]? keys = null, bool lead = false) {
        var stack = new StackPanel { Spacing = 5 };
        stack.Children.Add(Words(title, lead ? 21 : 16, true));
        if (body.Length > 0) stack.Children.Add(Words(body, 14));
        if (tip.Length > 0) {
            var line = Words(tip, 13, true);
            line.Classes.Add("accent");
            stack.Children.Add(line);
        }
        if (keys is { Length: > 0 }) {
            var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 4 };
            foreach (string key in keys) row.Children.Add(OptionsWindow.KeyChip(key));
            stack.Children.Add(row);
        }
        return lead ? new Border { Classes = { "card" }, Child = stack, Padding = new Thickness(18, 13) } : stack;
    }

    public static Control Current(Window owner) {
        var page = new StackPanel { Spacing = 11 };
        Button Go(string caption, string section) {
            var button = new Button { Content = caption + "   ↗", Classes = { "plain" } };
            button.Click += (_, _) => OptionsWindow.Open(owner, section);
            return button;
        }
        page.Children.Add(Words(P("가로로 돌린 장면, 앨범에서도 세 칸으로", "Frame a rotated scene across three cells"), 20, true));
        page.Children.Add(Words(P("세로 영상을 가로로 돌린 뒤 썸네일을 세 칸으로 저장해 보세요. 앨범을 다시 정렬할 필요 없이 그 자리에서 넓게 보입니다.",
            "A rotated thumbnail could appear one cell wide until you sorted again. The album now shows your chosen width when you save."), 14));
        var examples = new Avalonia.Controls.Grid { ColumnDefinitions = new ColumnDefinitions("*,2*,3*"), ColumnSpacing = 12,
            MaxWidth = 460, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, Margin = new Thickness(0, 4) };
        void Example(int cells, string label) {
            var caption = Words(label, 13, true);
            caption.TextAlignment = TextAlignment.Center;
            var example = new StackPanel { Spacing = 4, Children = {
                new Avalonia.Controls.Viewbox { Child = new ThumbnailDiagram(cells) }, caption
            }};
            Avalonia.Controls.Grid.SetColumn(example, cells - 1);
            examples.Children.Add(example);
        }
        Example(1, P("한 칸", "One cell"));
        Example(2, P("두 칸", "Two cells"));
        Example(3, P("세 칸", "Three cells"));
        page.Children.Add(examples);
        page.Children.Add(Story(P("썸네일 너비 바꾸기", "Choose how much of one scene to keep"),
            P("영상을 멈추고 오른쪽 클릭한 뒤 [썸네일 영역 그리기]에서 [3]을 누르세요. 원하는 곳을 끌어 그린 뒤 [⋯]에서 저장합니다. 앨범이 좁으면 창을 넓히고 여러 칸 보기가 켜져 있는지 확인하세요.",
              "Pause, right-click and choose [Draw a thumbnail box] → [3]. Drag to frame it and save from [⋯]. If space is tight, widen the album and check that multi-cell display is on.")));
        page.Children.Add(Section(GuideTexts.UpdateGroupNew.Now));
        page.Children.Add(Story(P("움직이는 썸네일만 채팅에 보내기", "Send just a moving thumbnail"),
            P("마우스를 올려 움직임을 미리 확인하세요. 선택한 장면 중 준비된 움직이는 썸네일만 복사합니다. 원본은 포함되지 않습니다.",
              "Hover to check which previews are ready. Only ready animations from your selection are copied. The original stays on your PC."),
            P("오른쪽 클릭 → [복사] → [움직이는 썸네일] → 채팅에서 Ctrl+V", "Right-click → [Copy] → [Moving thumbnail] → Ctrl+V in chat")));
        page.Children.Add(Go(P("공유할 파일 설정", "Sharing settings"), "share"));
        page.Children.Add(Story(P("파일 이름으로 영상 찾아 자막 만들기", "Find a video by filename to start subtitles"),
            P("앨범에서 Ctrl+I를 누른 뒤 파일 이름의 일부를 입력하고 검색 결과를 고르세요. [직접 작업 선택]에서 자막 만들기와 번역을 고르면 파일별로 보낼 자료와 예상 요금을 확인할 수 있습니다.",
              "Press Ctrl+I in the album, enter part of a filename and select a match. Use [Choose task] to select transcription and translation, then check what will be sent and the estimate for each file."),
            P("설정 → AI 연결 → 기본 AI → [대화 모델 비교]에서 회사와 모델별 요금 비교", "Settings → AI connections → General AI → [Compare chat models] to compare provider and model costs"), ["Ctrl+I"]));
        page.Children.Add(AiHelp.Guide(() => AiHelp.Topic.Both, P("자막 모델과 요금 비교", "Compare subtitle costs")));
        page.Children.Add(Section(GuideTexts.UpdateGroupBetter.Now));
        page.Children.Add(Story(P("첫 대사부터 자막 만들기", "Transcribe from the first line"),
            P("중간부터 보다가 자막을 만들면 앞부분을 기다려야 했습니다. 이제 기본은 영상 처음부터입니다. 현재 장면이 더 급하면 [지금 보는 곳부터]를 고르세요. 끝에 도달하면 앞부분도 채웁니다.",
              "If you started mid-video you had to wait for the opening lines. Transcription now starts at the beginning by default. Choose [From the current position] to prioritize the current scene and fill the beginning afterward.")));
        page.Children.Add(Go(P("자막 시작 위치 설정", "Subtitle start settings"), "ai.make"));
        page.Children.Add(Story(P("어느 영상까지 번역됐는지 확인하기", "See which videos finished translating"),
            P("작업창을 닫아도 영상별로 결과와 남은 일을 볼 수 있습니다. 영상에서 만들던 자막이 일부 빠졌다면 원문과 기존 번역을 확인한 뒤 남은 줄만 이어서 번역할 수 있습니다.",
              "Reopen progress by video after closing the task window. If subtitles made from video are incomplete and previous files match, resume just the missing lines."),
            P("[AI 대기열] → 영상 선택 → [결과 열기] 또는 [다시 시작…]", "[AI queue] → Select a video → [Open result] or [Restart…]")));
        page.Children.Add(Story(P("단축키를 찾은 자리에서 바꾸기", "Change a shortcut where you found it"),
            P("키를 확인한 뒤 다른 목록에서 같은 명령을 다시 찾을 필요가 없습니다. [단축키 모아보기]에서 뷰어 명령의 키를 누르고 새 키를 입력하세요. [+]로 두 번째 키도 더할 수 있습니다.",
              "You can now change a viewer key directly in [All shortcuts]. Select the current key and press its replacement. Use [+] to add a second one.")));
        page.Children.Add(Go(P("단축키 모아보기", "All shortcuts"), "keys"));
        page.Children.Add(Story(P("검은 띠를 빼고 감상하기", "Watch without black bars"),
            P("영상 둘레의 검은 띠에 맞춰 자른 뒤 이 앱에서만 크게 볼 수 있습니다. 다음에 열 때도 같은 부분이 보입니다.",
                "Trim the black bars for playback here. The player remembers the crop when you reopen the video."),
            P("[가장자리 자르기] → [검은 띠 맞추기] → [앱에서만]", "[Crop edges] → [Trim black bars] → [In app only]")));
        page.Children.Add(Section(GuideTexts.UpdateGroupFixed.Now));
        page.Children.Add(Story(P("말끝이 다음 자막에 홀로 남을 때", "Keep split word endings together"),
            P("‘나왔거’가 사라진 뒤 ‘든’만 보이는 경우가 있었습니다. 자막을 만들 때 말이 이어진 시각과 띄어쓰기를 살펴 연결합니다. 직접 고친 자막의 시각은 그대로 둡니다.",
              "A Korean word ending could flash by itself after the rest of the word disappeared. New subtitles use timing and spacing to join split endings. Manually edited timings stay intact.")));
        page.Children.Add(Story(P("이름을 바꿔도 보던 자리에", "Keep your place after a rename"),
            P("이름을 바꾼 파일을 다시 찾느라 목록을 훑지 않아도 됩니다. 새 이름 순서로 보려면 앨범 오른쪽 아래 정렬 메뉴에서 [다시 정렬]을 누르세요.",
              "Files stay in place after you rename them. To see the new order, open the sort menu at the bottom right of the album and choose [Sort again].")));
        return page;
    }

    public static Control History(GuideTexts.News news) {
        var page = new StackPanel { Spacing = 10 };
        page.Children.Add(Section(L.P("버전 ", "Version ") + news.Version + "    " + news.Date));
        page.Children.Add(Words(news.Highlight.Now, 17, true));
        foreach (string paragraph in news.Body.Now.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            page.Children.Add(Words(paragraph.TrimStart('●', ' '), 14));
        return page;
    }
}

// Clip the same scene to the selected number of adjacent cells.
internal sealed class ThumbnailDiagram : Control {
    public ThumbnailDiagram() : this(2) { Width = 117; Height = 78; }

    public ThumbnailDiagram(int cells) {
        Height = 120;
        Width = Height * CoverShapes.Cells(0.75, cells);
        IsHitTestVisible = false;
    }

    public override void Render(DrawingContext context) {
        static IBrush Ink(string color) => new SolidColorBrush(Color.Parse(color));
        var paper = Ink("#FFF4D9");
        var charcoal = Ink("#293844");
        var pink = Ink("#DA8073");
        var gold = Ink("#DE803A");
        using var clip = context.PushClip(new Rect(Bounds.Size));
        context.FillRectangle(Ink("#C4DFDC"), new Rect(Bounds.Size));
        using var scale = context.PushTransform(Matrix.CreateScale(Bounds.Height / 120, Bounds.Height / 120));
        var rail = Ink("#E9F1E8");
        for (int i = 0; i < 4; i++) context.FillRectangle(rail, new Rect(8 + 77 * i, 0, 5, 88));
        context.FillRectangle(rail, new Rect(0, 19, 270, 5));
        context.FillRectangle(Ink("#926245"), new Rect(0, 88, 270, 32));
        context.FillRectangle(Ink("#CF996E"), new Rect(0, 88, 270, 19));
        Cat(45, 61, gold, false);
        Cat(135, 53, Ink("#536579"), true);
        Cat(225, 64, Ink("#A67555"), false);

        void Cat(double x, double y, IBrush coat, bool sleepy) {
            void Oval(IBrush ink, double dx, double dy, double w, double h) =>
                context.DrawEllipse(ink, null, new Point(x + dx, y + dy), w, h);
            void Stroke(IBrush ink, double ax, double ay, double bx, double by, double width) =>
                context.DrawLine(new Pen(ink, width), new Point(x + ax, y + ay), new Point(x + bx, y + by));
            Oval(coat, 0, 82 - y, 26, 14);
            Oval(paper, 0, 82 - y, 16, 14);
            foreach (int side in new[] { -1, 1 }) {
                void Ear(IBrush ink, double left, double right, double tip) {
                    var shape = new StreamGeometry();
                    using (var path = shape.Open()) {
                        path.BeginFigure(new Point(x + left * side, y - 10), true);
                        path.LineTo(new Point(x + 24 * side, y - tip));
                        path.LineTo(new Point(x + right * side, y - 9));
                        path.EndFigure(true);
                    }
                    context.DrawGeometry(ink, null, shape);
                }
                Ear(coat, 3, 29, 35);
                Ear(pink, 10, 25, 27);
                Oval(paper, side * 19, 94 - y, 11, 6);
            }
            Oval(coat, 0, 0, 31, 22);
            Oval(paper, -6, 10, 12, 9);
            Oval(paper, 6, 10, 12, 9);
            if (!sleepy) {
                for (int i = -1; i <= 1; i++) Oval(Ink("#AD5227"), i * 7, -17, 2, 5);
            }
            foreach (int side in new[] { -1, 1 }) {
                if (sleepy) {
                    Stroke(charcoal, side * 7, -1, side * 12, 1, 2);
                    Stroke(charcoal, side * 12, 1, side * 17, -1, 2);
                } else {
                    Oval(charcoal, side * 12, -1, 3, 4.5);
                    Oval(paper, side * 12 + 1, -3, 1, 1);
                }
                Stroke(charcoal, 0, 8, side * 4, 11, 1.3);
                Stroke(charcoal, side * 20, 6, side * 37, 3, 1);
                Stroke(charcoal, side * 20, 9, side * 36, 11, 1);
            }
            Oval(pink, 0, 6, 3.5, 2.5);
        }
    }
}
