using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Windows;
using AlbumPlayer.Core;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiHelp : AppWindow {
    internal enum Topic { Both, Speech, Translate, Summary, Chat, Edit, Video, Restore, Enlarge, Smooth, Voice, Setup }
    internal static Topic For(BatchTask task) => task switch {
        BatchTask.Both => Topic.Both, BatchTask.Recognise => Topic.Speech, BatchTask.Translate => Topic.Translate,
        BatchTask.Edit => Topic.Edit, BatchTask.VideoScale => Topic.Video,
        BatchTask.Restore => Topic.Restore, BatchTask.Enlarge => Topic.Enlarge,
        BatchTask.Smooth => Topic.Smooth, BatchTask.Voice => Topic.Voice, BatchTask.Summary => Topic.Summary,
        _ => throw new ArgumentOutOfRangeException(nameof(task))
    };

    static AiHelp? current;
    internal static Button Guide(Func<Topic> topic, string? caption = null) => ButtonFor(caption ?? P("AI 사용 안내   ·   모델 비교와 요금   ↗", "AI guide   ·   Compare models and costs   ↗"), () => {
        if (current == null) {
            current = new AiHelp(topic());
            current.Closed += (_, _) => current = null;
            current.Show();
        } else {
            current.Select(topic());
            if (current.WindowState == WindowState.Minimized) current.WindowState = WindowState.Normal;
            current.Activate();
        }
    });

    readonly StackPanel page = new() { Spacing = 10, Margin = new Thickness(24, 16, 25, 24) };
    readonly StackPanel menu = new() { Spacing = 2, Margin = new Thickness(10, 5, 13, 16) };
    readonly ScrollViewer scroll = new();
    readonly Dictionary<Topic, Button> entries = new();
    readonly ComboBox compact = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(12, 8) };
    internal Topic Active { get; private set; }
    internal static AiHelp? OpenGuide => current;

    internal AiHelp(Topic initial) {
        Title = P("AI 사용 안내", "AI guide");
        SetBaseSize(920, 620, 370, 320);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        void Group(string label) => menu.Children.Add(Label(label, 13, true, true, 11));
        void Item(Topic topic, string name) {
            var item = ButtonFor(name, () => Select(topic));
            item.BorderThickness = new Thickness(0);
            item.HorizontalAlignment = HorizontalAlignment.Stretch;
            item.HorizontalContentAlignment = HorizontalAlignment.Left;
            entries.Add(topic, item);
            menu.Children.Add(item);
        }
        Group(P("자막과 대화", "Speech and text"));
        Item(Topic.Both, P("자막 만들고 번역하기", "Transcribe and translate"));
        Item(Topic.Speech, P("원문 자막 만들기", "Transcribe audio"));
        Item(Topic.Translate, P("한국어로 번역하기", "Translate to Korean"));
        Item(Topic.Summary, P("영상 자막 요약하기", "Summarize subtitles"));
        Item(Topic.Chat, P("대화 모델 비교", "Compare chat models"));
        Group(P("사진과 영상 편집", "Editing"));
        Item(Topic.Edit, P("사진 확대와 지우기", "Enlarge and erase"));
        Item(Topic.Video, P("영상 확대와 지우기", "Edit video"));
        Group(P("내 PC에서 처리", "On this PC"));
        Item(Topic.Restore, P("바랜 사진 색 보정", "Restore faded colors"));
        Item(Topic.Enlarge, P("사진 2배 확대", "Enlarge photos 2×"));
        Item(Topic.Smooth, P("영상 보간", "Interpolate video"));
        Item(Topic.Voice, P("대화 소리 추출", "Extract dialogue"));
        Group(P("연결 도움말", "Connections"));
        Item(Topic.Setup, P("가입과 결제, 오류 해결", "Setup and errors"));
        compact.ItemsSource = entries.Values.Select(x => x.Content).ToArray();
        compact.SelectionChanged += (_, _) => {
            if (compact.SelectedIndex >= 0 && compact.SelectedIndex != (int)Active) Select((Topic)compact.SelectedIndex);
        };
        var side = new ScrollViewer { Width = 216, Content = menu };
        scroll.Content = page;
        var surface = new Border { Child = scroll };
        surface[!Border.BackgroundProperty] = surface.GetResourceObservable("Panel").ToBinding();
        DockPanel.SetDock(side, Dock.Left);
        DockPanel.SetDock(compact, Dock.Top);
        var body = new DockPanel { Children = { side, compact, surface } };
        body.SizeChanged += (_, _) => {
            compact.IsVisible = body.Bounds.Width < 720;
            side.IsVisible = !compact.IsVisible;
            if (side.IsVisible) entries[Active].BringIntoView();
        };
        Body = body;
        Select(initial);
        Opened += (_, _) => entries[Active].BringIntoView();
    }

    internal void Select(Topic topic) {
        Active = topic;
        compact.SelectedIndex = (int)topic;
        foreach (var (id, button) in entries) button.Classes.Set("chosen", id == topic);
        page.Children.Clear();
        scroll.Offset = default;
        if (topic == Topic.Setup) Setup();
        else {
            if (topic <= Topic.Chat) TextGuide(topic);
            else if (topic <= Topic.Voice) Editing(topic);
            Jump(P("가입과 결제, 오류 해결", "Setup, billing and errors"), Topic.Setup);
        }
        entries[topic].BringIntoView();
    }

    static TextBlock Label(string text, double size = 14, bool bold = false, bool ink = false, int top = 0) {
        var block = new TextBlock { Text = TextRules.KeepWords(text), TextWrapping = TextWrapping.Wrap, FontSize = size, LineHeight = size + 8,
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, Margin = new Thickness(0, top, 0, 0) };
        if (ink) block[!TextBlock.ForegroundProperty] = block.GetResourceObservable("Found").ToBinding();
        return block;
    }
    static Button ButtonFor(string label, Action click) {
        var b = new Button { Content = label, Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => click();
        return b;
    }
    void Header(string where, string title, string lead) {
        page.Children.Add(Card(new StackPanel { Spacing = 5, Children = {
            Label(where, 13, true, true), Label(title, 21, true), Label(lead)
        }}));
    }
    static Border Card(Control content) => new() { Classes = { "card" }, Padding = new Thickness(16, 12), Child = content };

    void Say(string body) => page.Children.Add(Label(body));
    void Head(string title) => page.Children.Add(Label(title, 17, true, top: 7));
    void Row(string key, string value) {
        var left = Label(key, 14, true, true);
        left.Width = 98;
        DockPanel.SetDock(left, Dock.Left);
        page.Children.Add(new DockPanel { Children = { left, Label(value) } });
    }
    void Jump(string name, Topic target) => page.Children.Add(ButtonFor(name + "   →", () => Select(target)));
    Button SettingsButton(string title, string section) {
        var b = ButtonFor(title + "   ↗", () => OptionsWindow.Open(this, section));
        b.Classes.Add("primary");
        return b;
    }
    void Settings(string title, string section) => page.Children.Add(SettingsButton(title, section));
    void More(string label, string body, params (string Name, string Url)[] links) {
        if (links.Length > 0) Expand(label, Label(body), Links(links));
        else Expand(label, Label(body));
    }
    void Expand(string label, params Control[] steps) {
        var detail = new StackPanel { Spacing = 8, Margin = new Thickness(8, 4, 0, 10) };
        foreach (var step in steps) detail.Children.Add(step);
        var toggle = new Button { Classes = { "plain" }, BorderThickness = new Thickness(0, 0, 0, 1) };
        toggle.Content = Label("＋   " + label, 14, true);
        toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
        toggle.HorizontalContentAlignment = HorizontalAlignment.Left;
        detail.IsVisible = false;
        toggle.Click += (_, _) => {
            detail.IsVisible = !detail.IsVisible;
            toggle.Content = Label((detail.IsVisible ? "−    " : "＋   ") + label, 14, true, detail.IsVisible);
            if (detail.IsVisible) Avalonia.Threading.Dispatcher.UIThread.Post(() => {
                if (detail.IsVisible) toggle.BringIntoView(new Rect(0, 0, toggle.Bounds.Width, Math.Min(scroll.Viewport.Height, toggle.Bounds.Height + detail.Bounds.Height)));
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        };
        page.Children.Add(new StackPanel { Children = { toggle, detail } });
    }
    static WrapPanel Links(params (string Name, string Url)[] links) {
        var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 5 };
        foreach (var (name, url) in links) {
            var link = ButtonFor(name + "   ↗", () => _ = Feedback.Open(url));
            link.Classes.Add("lined");
            ToolTip.SetTip(link, url);
            row.Children.Add(link);
        }
        return row;
    }
}
