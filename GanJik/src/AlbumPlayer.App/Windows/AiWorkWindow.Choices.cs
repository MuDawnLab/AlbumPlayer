using System.IO;
using AlbumPlayer.App.Background;
using AlbumPlayer.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiWorkWindow {
    readonly (string Path, ClipRange Part)[] marks;
    readonly TextBlock location = Words(), heading = Words();
    readonly StackPanel picker = new() { Spacing = 5 }, options = new() { Spacing = 8 };
    Button? moreToggle;
    bool moreOpen;
    readonly WrapPanel language = new() { ItemSpacing = 5, LineSpacing = 4 };
    readonly Dictionary<BatchTask, Button> buttons = [];
    readonly List<WrapPanel> groups = [];
    readonly Button addDraft = new() { Classes = { "plain" } };
    Button korean = null!, english = null!;
    bool hasPhotos, hasVideos;

    string DescriptionOf(BatchTask kind) => kind switch {
        BatchTask.Both => English ? P("자막 만들고 영어로 번역", "Make subtitles and translate to English")
            : P("자막 만들고 한국어로 번역", "Make subtitles and translate to Korean"),
        BatchTask.Recognise => P("원문 자막만 만들기", "Make original subtitles"),
        BatchTask.Translate => English ? P("영어로 번역만 하기", "Translate to English only") : P("한국어로 번역만 하기", "Translate to Korean only"),
        BatchTask.Edit => P("사진·영상 AI 편집", "Edit a photo or video with AI"),
        BatchTask.Restore => P("내 PC · 바랜 사진 색 보정", "PC · Restore faded colors"),
        BatchTask.Enlarge => P("내 PC · 사진 2배 확대", "PC · Enlarge photos 2×"),
        BatchTask.Smooth => P("내 PC · 영상 보간", "PC · Interpolate video"),
        BatchTask.Voice => P("내 PC · 대화 소리 추출", "PC · Extract dialogue"),
        BatchTask.Summary => P("연결한 AI · 영상 자막 요약", "Connected AI · Summarize subtitles"),
        BatchTask.VideoScale => P("영상 확대 · 내 PC 또는 외부 서비스", "Upscale video · PC or service"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    static bool AppliesTo(BatchTask kind, bool photo, bool video) => kind switch {
        BatchTask.Restore or BatchTask.Enlarge => photo,
        BatchTask.Edit => photo || video,
        _ => video
    };
    internal static bool IsForFile(BatchTask kind, string path) => AppliesTo(kind, !FileKinds.IsVideo(path), FileKinds.IsVideo(path));

    static Button Compact(Button b) {
        b.MinWidth = 0;
        b.MinHeight = 27;
        b.Padding = new Thickness(8, 3);
        b.FontSize = 13;
        return b;
    }
    static TextBlock Label(string text) {
        var label = Words(text);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.FontWeight = FontWeight.SemiBold;
        return label;
    }

    Control TaskPicker() {
        void Group(string title, params (BatchTask Kind, string Name)[] choices) {
            var line = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
            foreach (var (kind, name) in choices) {
                var button = Compact(Press(name, () => {
                    if (submitting) return;
                    SelectMedia(kind);
                }));
                buttons[kind] = button;
                line.Children.Add(button);
            }
            var label = Label(title);
            label.Width = 68;
            DockPanel.SetDock(label, Dock.Left);
            groups.Add(line);
            var row = new DockPanel { Children = { label, line } };
            picker.Children.Add(row);
        }

        Group(P("자막", "Subtitles"),
            (BatchTask.Both, P("만들고 번역", "Make & translate")),
            (BatchTask.Recognise, P("원문만", "Original only")),
            (BatchTask.Translate, P("번역만", "Translate only")),
            (BatchTask.Summary, P("요약", "Summarize")));
        Group(P("편집", "Edit"),
            (BatchTask.Edit, P("지우기·확대", "Erase or enlarge")),
            (BatchTask.VideoScale, P("영상 확대", "Upscale video")),
            (BatchTask.Smooth, P("영상 보간", "Interpolate")),
            (BatchTask.Voice, P("대화 소리 추출", "Extract dialogue")),
            (BatchTask.Restore, P("사진 색 보정", "Restore colors")),
            (BatchTask.Enlarge, P("사진 2배", "Photo 2×")));
        // The tasks most people do not need wait behind [더 보기 ▾] (a chosen one always shows).
        moreToggle = Compact(Press("", () => { moreOpen = !moreOpen; UpdatePicker(); }));
        moreToggle.HorizontalAlignment = HorizontalAlignment.Left;
        moreToggle.Margin = new Thickness(68, 0, 0, 0);
        picker.Children.Add(moreToggle);
        heading.FontWeight = FontWeight.SemiBold;
        heading.FontSize = 15;
        heading.LineHeight = 23;
        heading.VerticalAlignment = VerticalAlignment.Center;
        Compact(Help);
        DockPanel.SetDock(Help, Dock.Right);
        picker.Children.Add(new DockPanel { Margin = new Thickness(0,6,0,0), Children = { Help, heading } });
        korean = Compact(Press(P("한국어", "Korean"), () => ChangeLanguage("ko")));
        english = Compact(Press(P("영어", "English"), () => ChangeLanguage("en")));
        language.Children.Add(Label(P("번역할 언어", "Translate to")));
        language.Children.Add(korean);
        language.Children.Add(english);
        picker.Children.Add(language);
        return picker;
    }
    internal void SelectMedia(BatchTask kind) {
        if (submitting || !kind.Supported()) return;
        Selected = kind;
        notice.Text = "";
        Update();
    }
    void ChangeLanguage(string next) {
        if (submitting || target == next) return;
        target = next;
        Ready = Read(true);
    }
    static bool Folded(BatchTask kind) => kind is BatchTask.Summary or BatchTask.Edit or BatchTask.VideoScale or BatchTask.Smooth or
        BatchTask.Voice or BatchTask.Restore or BatchTask.Enlarge;

    void UpdatePicker() {
        bool anyFolded = false;
        foreach (var (kind, button) in buttons) {
            bool applies = kind == Selected || AppliesTo(kind, hasPhotos, hasVideos);
            if (applies && Folded(kind) && kind != Selected) anyFolded = true;
            button.IsVisible = applies && (moreOpen || !Folded(kind) || kind == Selected);
            button.Classes.Set("chosen", kind == Selected);
            var label = DescriptionOf(kind);
            if (!Equals(ToolTip.GetTip(button), label)) {
                ToolTip.SetTip(button, label);
                Avalonia.Automation.AutomationProperties.SetName(button, label);
            }
        }
        buttons[BatchTask.Edit].Content = hasPhotos ? P("지우기·확대", "Erase or enlarge") : P("영상 일부 지우기", "Erase in video");
        foreach (var line in groups) ((DockPanel)line.Parent!).IsVisible = line.Children.Any(b => b.IsVisible);
        if (moreToggle != null) {
            moreToggle.Content = moreOpen ? P("접기 ▴", "Less ▴") : P("더 보기 ▾", "More ▾");
            moreToggle.IsVisible = anyFolded && queueHost == null;
        }
        if (queueHost != null) foreach (var line in groups) ((DockPanel)line.Parent!).IsVisible = false;
        heading.Text = DescriptionForChat;
        language.IsVisible = Selected == BatchTask.Both || Selected == BatchTask.Translate && queueHost == null;
        korean.Classes.Set("chosen", !English);
        english.Classes.Set("chosen", English);
        picker.IsVisible = options.IsVisible = !searchPane.IsVisible;
        addDraft.IsEnabled = !submitting && !searchPane.IsVisible && Batch?.Files.Length > 0;
    }

    void ShowTargets(string[] paths, bool useFolders) {
        nested.IsVisible = useFolders;
        restore.IsVisible = filtered != null;
        var files = Batch?.Files is { Length: > 0 } found ? found : paths;
        int videos = files.Count(FileKinds.IsVideo);
        hasVideos = videos > 0 || useFolders && Batch == null;
        hasPhotos = files.Length > videos || useFolders && Batch == null;
        string name = paths.Length == 0 ? "" : Path.GetFileName(Path.TrimEndingDirectorySeparator(paths[0]));
        if (paths.Length == 1 && name.Length == 0) name = paths[0];
        string count = useFolders ? PF("폴더 {0}개", "{0} folders", paths.Length)
            : videos == 0 ? PF("사진 {0}장", "{0} photos", files.Length)
            : videos == files.Length ? PF("영상 {0}개", "{0} videos", videos)
            : PF("사진 {0}장 · 영상 {1}개", "{0} photos · {1} videos", files.Length - videos, videos);
        location.Text = paths.Length == 1 ? name : count + "  ·  " + name + " …";
        ToolTip.SetTip(location, string.Join("\n", paths.Take(20)));
        Title = AiConnectTexts.Work.Now + " · " + (paths.Length == 1 ? name : count);
    }

    Control ActionBar() {
        addDraft.Content = P("미리 담기", "Add for later");
        ToolTip.SetTip(addDraft, P("선택한 사진과 영상만 목록에 담습니다. 파일을 보내거나 작업을 시작하지 않습니다.",
            "Save selected photos and videos to the list without uploading or starting a job."));
        addDraft.Click += (_, _) => {
            if (Batch is { } batch && CheckSelection()) QueueWindow.Prepare(catalog, batch.Files.Select(f => batch.Sources[f]).ToArray());
        };
        if (queueHost != null) return Compact(start);
        var progress = Press(QueueWindow.ProgressLabel, () => QueueWindow.OpenProgress(catalog, Batch?.Files ?? Submitted));
        var row = new WrapPanel { ItemSpacing = 5, LineSpacing = 4, Children = {
            Compact(start), Compact(addDraft), QueueWindow.PreparedListButton(catalog, this), Compact(progress)
        } };
        return row;
    }
}
