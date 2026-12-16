using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiWorkWindow : AppWindow {
    readonly Catalog catalog;
    readonly string[] roots;
    readonly bool folders;
    readonly ViewerWindow? viewer;
    string target;
    bool English => target == "en";
    internal string CostText => price.Text ?? "";
    readonly TextBox fps = new() { Text = "60", Width = 96, HorizontalAlignment = HorizontalAlignment.Left };
    readonly ComboBox editor = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly CheckBox nested = new() { Content = L.P("하위 폴더 포함", "Include subfolders") };
    readonly TextBlock summary = Words(), notice = Words(), price = Words();
    readonly Button start = new() { Classes = { "plain", "chosen" } };
    readonly Connection speech = new(true), translation = new(false);
    CancellationTokenSource scan = new();
    internal AiBatch? Batch { get; private set; }
    internal BatchTask Selected { get; private set; }
    internal int ReadyCount => Batch?.Videos.Count(Eligible) ?? 0;
    bool submitting;
    internal string[] Submitted { get; private set; } = [];
    readonly Dictionary<string, double?> lengths = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, double?> freshAudio = new(StringComparer.OrdinalIgnoreCase);
    readonly ListBox amounts = new() { MaxHeight = 160 };
    readonly Expander breakdown = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    internal Button Help { get; }
    internal int Measured => lengths.Count;
    internal string Notice => notice.Text ?? "";
    internal string Summary => summary.Text ?? "";
    internal string DescriptionForChat => DescriptionOf(Selected);
    internal Task Ready { get; private set; } = Task.CompletedTask;
    internal void UseErase() => photoMode = PhotoAiMode.Erase;
    VideoPlan? retryVideo;
    string? retryOriginal;
    internal void RestoreOptions(AiRecord record) {
        if (record.ResumeTranslation() && !folders && roots.Length == 1) retryOriginal = record.Original;
        if (record.FramesPerSecond is { } rate) fps.Text = rate.ToString();
        retryVideo = record.Video;
        if (record.SpeechProvider is { } stt) speech.Apply(stt, record.SpeechModel ?? "");
        if (record.TranslationProvider is { } ai) translation.Apply(ai, record.TranslationModel ?? "");
    }
    readonly AiSource[]? expected;
    readonly QueueWindow? queueHost;
    AppWindow Host => (AppWindow?)queueHost ?? this;
    internal Action? DraftStarted { get; set; }
    internal Control ReviewInQueue() {
        if (queueHost == null || Body == null) throw new InvalidOperationException();
        var panel = Body;
        Body = null;
        Ready = Read(true);
        return panel;
    }
    internal void RefreshInQueue() {
        if (queueHost == null || lifetime.IsCancellationRequested || submitting) return;
        speech.Refresh();
        translation.Refresh();
        Update();
        CheckDevice();
    }
    internal AiDraft[]? DraftSelection { get; init; }
    bool CheckSelection() {
        if (DraftSelection == null) return true;
        var ids = DraftSelection.Select(x => x.Id).ToHashSet();
        if (catalog.AiDrafts.Snapshot.Where(x => ids.Contains(x.Id)).SequenceEqual(DraftSelection)) return true;
        notice.Text = L.P("미리 담은 목록이 바뀌었습니다. 대기열에서 파일을 다시 확인하세요.",
            "The prepared selection changed. Review the files in the queue again.");
        return false;
    }
    void MarkQueued(IEnumerable<string> submitted) {
        if (DraftSelection == null) return;
        var paths = submitted.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (paths.Count == 0) return;
        catalog.AiDrafts.Select(DraftSelection.Where(x => paths.Contains(x.Source.Path)).Select(x => x.Id).ToHashSet(), false);
        QueueWindow.Current?.ShowActivity();
        DraftStarted?.Invoke();
    }
    internal static string Changed => L.P("처음 고른 파일이 달라졌거나 연결이 끊겼습니다. 파일을 다시 골라 주세요.", "The selected file changed or disconnected. Select it again.");

    static TextBlock Words(string text = "") => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 };
    static Button Press(string title, Action action) {
        var button = new Button { Content = title, Classes = { "plain" } };
        button.Click += (_, _) => action();
        return button;
    }

    public AiWorkWindow(Catalog catalog, string[] roots, bool folders, ViewerWindow? viewer = null, BatchTask? initial = null,
        ClipRange? part = null, AiSource[]? expected = null, bool recursive = false, string? subtitleTarget = null,
        (string Path, ClipRange Part)[]? marks = null, QueueWindow? queueHost = null) {
        this.queueHost = queueHost;
        var after = SubtitleMakePlan.AfterMake(AppState.Settings);
        target = subtitleTarget ?? (after == SubtitleAiMode.ToEnglish ? "en" : "ko");
        this.expected = expected;
        this.marks = marks ?? [];
        (this.catalog, this.roots, this.folders, this.viewer) = (catalog, roots, folders, viewer);
        var firstTask = initial ?? (!folders && roots.All(p => FileKinds.Of(p) == MediaKind.Photo) ? BatchTask.Edit : after == null ? BatchTask.Recognise : BatchTask.Both);
        Selected = firstTask.Supported() ? firstTask : throw new ArgumentOutOfRangeException(nameof(initial));
        SetBaseSize(680, 615, 390, 340);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        nested.IsVisible = folders;
        nested.IsChecked = folders && recursive;
        nested.IsCheckedChanged += (_, _) => { Ready = Read(); };
        location.MaxLines = 2;
        location.TextTrimming = TextTrimming.CharacterEllipsis;
        location.FontWeight = FontWeight.SemiBold;
        location.FontSize = 17;
        location.LineHeight = 26;
        summary.FontSize = 14;
        summary.LineHeight = 22;
        price.LineHeight = 21;
        editor.SelectionChanged += (_, _) => { if (Selected == BatchTask.Edit || Selected == BatchTask.VideoScale) Update(); };
        start.Click += async (_, _) => await Start();
        var actions = ActionBar();
        notice.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) notice.IsVisible = !string.IsNullOrEmpty(notice.Text); };
        notice.IsVisible = false;
        var footer = new StackPanel { Spacing = 6, Children = { notice, actions } };

        speech.Changed = translation.Changed = Update;
        breakdown.Content = amounts;
        Help = AiHelp.Guide(() => Selected == BatchTask.Edit && editor.SelectedIndex >= 0
            && Batch is { } list && editor.SelectedIndex < list.Files.Length && FileKinds.IsVideo(list.Files[editor.SelectedIndex])
            ? AiHelp.Topic.Video : AiHelp.For(Selected), L.P("모델 비교와 요금", "Models and costs"));
        PreparePanel();
        var fields = new StackPanel { Spacing = 8, Margin = new Thickness(16, 10, 16, 14), Children = {
            SelectionHeader(), searchPane, TaskPicker(), options } };
        foreach (var field in new Control[] { editor, summary, fps, preparation, fileReview,
            speech, translation, price, breakdown }) options.Children.Add(field);
        if (queueHost != null) {
            fields.Margin = new Thickness(0, 5, 6, 4);
            searchBar.IsVisible = false;
        }
        DockPanel.SetDock(footer, Dock.Bottom);
        footer.Margin = queueHost == null ? new Thickness(18, 8, 18, 14) : new Thickness(0, 5, 0, 0);
        Body = new DockPanel { Children = { footer, new ScrollViewer { Content = fields } } };
        Opened += (_, _) => Ready = Read(initial != null);
        Closed += (_, _) => { scan.Cancel(); lifetime.Cancel(); };
        Activated += (_, _) => { speech.Refresh(); translation.Refresh(); Update(); CheckDevice(); };
        Update();
    }

    async Task Read(bool fromChat = false) {
        if (submitting) return;
        scan.Cancel();
        scan = new();
        var token = scan.Token;
        lengths.Clear();
        channels.Clear();
        var selection = filtered;
        var paths = selection?.Select(x => x.Path).ToArray() ?? roots;
        bool useFolders = folders && selection == null;
        bool recursive = useFolders && nested.IsChecked == true;
        string language = target;
        Batch = null;
        ClearSearch();
        ShowTargets(paths, useFolders);
        freshAudio.Clear();
        notice.Text = "";
        Update();
        try {
            var ledger = catalog.SubtitlesMade;
            var result = await Task.Run(() => {
                var values = AiBatch.Scan(paths, useFolders, recursive, ledger, token, language);
                if ((selection ?? expected)?.Any(e => values.Sources.GetValueOrDefault(e.Path) != e || !e.Current()) == true) return null;
                return values;
            }, token);
            if (token.IsCancellationRequested) return;
            if (result == null) { summary.Text = notice.Text = Changed; return; }
            if (retryOriginal != null && result.Videos.Any(v => !v.TargetFound && (v.Original == null || !PathText.Same(v.Original, retryOriginal)))) {
                summary.Text = L.P("이전에 쓴 원문 자막을 찾지 못했습니다. 파일 위치와 이름을 확인하세요.",
                    "Could not find the previous transcript. Check the file location and name.");
                return;
            }
            Batch = result;
            byPath = result.Videos.ToDictionary(v => v.Path, StringComparer.OrdinalIgnoreCase);
            editor.ItemsSource = result.Files.Select(f => $"{Path.GetFileName(f)}   ·   {Path.GetDirectoryName(f)}").ToArray();
            editor.SelectedIndex = result.Files.Length > 0 ? 0 : -1;
            if (!fromChat && result.Files.Length > 0 && !result.Files.Any(p => IsForFile(Selected, p))) Selected = BatchTask.Edit;
            ShowTargets(paths, useFolders);
            Measurements = MeasureVideos(result, token);
            Update();
            CheckDevice();
        } catch (OperationCanceledException) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) summary.Text = FriendlyError.Explain(ex); }
    }

    async Task MeasureVideos(AiBatch result, CancellationToken token) {
        try {
            if (catalog.FfprobePath is { } probe) {
                var last = Environment.TickCount64;
                var ledger = catalog.SubtitlesMade;
                var partial = result.Videos.Where(v => v.Partial && v.Original == null).Select(v => v.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var path in result.Files.Where(FileKinds.IsVideo)) {
                    var (seconds, sound) = await Task.Run(() => ProbeVideo(probe, path, token), token);
                    double? fresh = seconds;
                    if (seconds is { } length && partial.Contains(path))
                        fresh = await Task.Run(() => SubtitleMaking.Reusable(path, length, ledger) is { } data
                            ? SubtitleMaking.Remaining(length, data.Mark.Covered) : length, token);
                    if (token.IsCancellationRequested || Batch != result) return;
                    lengths[path] = seconds;
                    freshAudio[path] = fresh;
                    channels[path] = sound;
                    if (Environment.TickCount64 - last > 500) { Update(); last = Environment.TickCount64; }
                }
                Update();
            }
        } catch (OperationCanceledException) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) notice.Text = FriendlyError.Explain(ex); }
    }

    bool Eligible(BatchVideo video) => video.Needed(Selected)
        && (video.Original != null || channels.GetValueOrDefault(video.Path) != 0)
        && !catalog.IsMakingSubtitles(video.Path) && !catalog.IsTranslatingSubtitle(video.Original);
    void Update() {
        if (Help == null) return;
        UpdatePicker();
        UpdateTask();
        ShowPreparation();
        if (searchPane.IsVisible) start.IsEnabled = false;
    }
    void UpdateTask() {
        bool edit = Selected == BatchTask.Edit;
        fps.IsVisible = Selected == BatchTask.Smooth;
        if (Selected >= BatchTask.Restore) { UpdateMedia(); return; }
        price.IsVisible = true;
        var items = Batch?.Videos ?? [];
        var ready = items.Where(Eligible).ToArray();
        int existing = items.Count(v => v.TargetFound), failed = (Batch?.Failed ?? 0) + items.Count(v => v.Unreadable);
        int recognising = ready.Count(v => v.Original == null);
        speech.IsVisible = !edit && recognising > 0;
        translation.IsVisible = !edit && ready.Length > 0 && Selected != BatchTask.Recognise;
        editor.IsVisible = edit && Batch?.Files.Length > 1;
        start.Content = edit ? L.P("편집 창 열기", "Open editor") : L.PF("작업 시작 ({0}개)", "Start ({0})", ready.Length);
        start.IsEnabled = !submitting && (edit ? editor.SelectedIndex >= 0 : ready.Length > 0);
        summary.Text = Batch == null ? L.P("파일과 자막을 확인하고 있습니다.", "Checking files and subtitles…")
            : edit && Batch.Files.Length == 0 ? L.P("편집할 사진이나 영상을 찾지 못했습니다.", "No photo or video to edit.")
            : edit && editor.SelectedIndex >= 0 && editor.SelectedIndex < Batch.Files.Length && FileKinds.IsVideo(Batch.Files[editor.SelectedIndex])
                ? L.P("영상에서 지울 부분과 구간을 편집 창에서 정합니다.", "In the editor, select the area to erase and the time range.")
            : edit ? L.P("사진 확대   Real-ESRGAN\n글자나 물체 지우기   LaMa", "Enlarge a photo   Real-ESRGAN\nRemove text or objects   LaMa")
            : SubtitleSummary();
        if (edit) summary.Text = TextRules.KeepWords(summary.Text);

        string SubtitleSummary() {
            if (items.Length == 0 && failed == 0) return L.P("자막을 만들 영상이 없습니다.", "No videos found for subtitles.");
            var parts = new List<string>();
            if (recognising > 0) parts.Add(L.PF("음성 인식 {0}개", "Transcribe {0}", recognising));
            if (ready.Length > recognising) parts.Add(L.PF("기존 원문 번역 {0}개", "Translate {0} existing subtitles", ready.Length - recognising));
            if (existing > 0) parts.Add(English ? L.PF("영어 자막 있음 {0}개", "Already in English {0}", existing) : L.PF("한국어 자막 있음 {0}개", "Already in Korean {0}", existing));
            int missing = Selected == BatchTask.Translate ? items.Count(v => !v.Unreadable && !v.TargetFound && v.Original == null) : 0;
            if (missing > 0)
                parts.Add(L.PF("완성된 원문 자막이 없는 영상 {0}개는 번역할 수 없습니다. 음성은 보내지 않습니다.", "Missing complete original subtitles ({0}). No audio will be sent.", missing));
            int silent = Selected == BatchTask.Translate ? 0 : items.Count(v => !v.Unreadable && !v.TargetFound &&
                v.Original == null && channels.GetValueOrDefault(v.Path) == 0);
            if (silent > 0) parts.Add(L.PF("소리가 없는 영상 {0}개는 음성을 인식할 수 없습니다.", "No audio to transcribe ({0}).", silent));
            int skipped = items.Count(v => !v.TargetFound && !v.Unreadable && !Eligible(v)) - missing - silent;
            if (skipped > 0) parts.Add(L.PF("건너뜀 {0}개", "Skipped {0}", skipped));
            if (failed > 0) parts.Add(L.PF("확인 실패 {0}건", "Unreadable {0}", failed));
            return string.Join(" · ", parts);
        }
        if (!edit && ready.Any(v => v.Partial && v.Original == null)) summary.Text += L.P("\n원문은 비어 있는 구간부터 채웁니다.", "\nOnly missing speech segments are recognized.");
        if (translation.IsVisible && ready.Sum(v => v.Resumed) is > 0 and var saved)
            summary.Text += L.PF("\n기존 번역 {0}줄을 유지하고 남은 줄만 번역합니다.", "\nKeeps {0} translated lines and translates only the rest.", saved);
        if (translation.IsVisible && translation.UsesGeneral)
            summary.Text += L.P("\n번역 AI를 따로 고르지 않아 기본 AI를 씁니다.", "\nUsing the general AI because no separate translator was chosen.");

        breakdown.IsVisible = ready.Length > 0 && !edit;
        price.Text = edit ? TextRules.KeepWords(L.P("편집 창을 열 때는 파일을 보내지 않습니다.\n내 PC에서 편집하면 무료입니다. 외부 서비스 요금은 확인되지 않았습니다.",
            "Opening the editor sends no files.\nEditing on your PC is free. External service fees are unknown.")) : "";
        if (!breakdown.IsVisible) { price.IsVisible = edit; return; }
        var rows = ready.Select(v => {
            var duration = lengths.GetValueOrDefault(v.Path);
            var cost = AiEstimate.For(duration, v.Original == null ? speech.Provider : null, speech.Model,
                translation.IsVisible ? translation.Provider : null, translation.Model, freshAudio.GetValueOrDefault(v.Path), v.OriginalCharacters, v.AllCharacters) with {
                    Review = translation.IsVisible && AppState.Settings.Get(AppSettings.SubReview)
                };
            var minutes = duration is > 0 ? L.PF("{0:0.##}분", "{0:0.##} min", duration / 60) : "—";
            return (cost, line: $"{Path.GetFileName(v.Path)} · {minutes} · {cost.Describe()}");
        }).ToArray();
        var audio = rows.Where(x => x.cost.Listen).ToArray();
        var total = new AiEstimate(audio.All(x => x.cost.Speech != null) ? audio.Sum(x => x.cost.Speech) : null,
            rows.All(x => x.cost.Translation != null) ? rows.Sum(x => x.cost.Translation) : null, audio.Length > 0, translation.IsVisible) {
            SpeechSeconds = audio.All(x => x.cost.SpeechSeconds.HasValue) ? audio.Sum(x => x.cost.SpeechSeconds) : null,
            Characters = rows.All(x => x.cost.Characters.HasValue) ? rows.Sum(x => x.cost.Characters) : null,
            Context = rows.Sum(x => x.cost.Context),
            FullReview = rows.Where(x => x.cost.Review).Sum(x => x.cost.FullReview),
            Batch = AppState.Settings.Get(AppSettings.SubChunkLines),
            Review = rows.Any(x => x.cost.Review)
        };
        var explain = total.Listen && total.Speech != null || total.Translate && total.Translation != null || total.Review;
        breakdown.Header = explain ? L.P("영상별 비용과 계산 근거", "Cost by video and calculation details")
            : L.P("영상별 비용과 길이", "Costs and duration by video");
        var costLines = rows.Select(x => x.line);
        amounts.ItemsSource = (explain ? costLines.Append(total.Basis()) : costLines).ToArray();
        string sending = speech.IsVisible && translation.IsVisible ? L.P("음성과 자막", "audio and subtitles") :
            speech.IsVisible ? L.P("음성만", "audio only") : L.P("원문 자막만", "original subtitles only");
        if (total.Review) sending = speech.IsVisible ? L.P("음성, 원문과 초벌 번역", "audio, transcript and draft") : L.P("원문과 초벌 번역", "transcript and draft");
        ToolTip.SetTip(price, new TextBlock { Text = total.Basis(), MaxWidth = 420, TextWrapping = TextWrapping.Wrap });
        price.Text = total.Describe() + "\n" +
            L.PF("보낼 자료 · {0}\n영상 옆에 SRT로 저장합니다. 기존 파일은 그대로 둡니다.", "To send · {0}\nNew SRT files go beside the video. Existing files stay unchanged.", sending);
        if (speech.IsVisible) {
            var settings = AppState.Settings;
            price.Text += "\n" + (settings.Get(AppSettings.SubStart) == AppSettings.SubCurrent
                ? L.P("열어 둔 영상은 지금 보는 곳부터, 나머지는 처음부터", "From the current position for open videos, otherwise from the start")
                : L.P("영상 처음부터", "From the beginning")) +
                (translation.IsVisible && settings.AdaptiveSubtitles
                    ? L.PF(" · 말이 이어지면 처음 최대 {0}초, 이후 최대 {1}분", " · up to {0} s of continuous sound initially, then up to {1} min", settings.Get(AppSettings.SubOpeningSeconds), AppSettings.SttPieceMinutes.Default)
                    : L.PF(" · 처음 {0}분, 이후 {1}분씩", " · first {0} min, then {1} min", settings.Get(AppSettings.SttFirstPieceMinutes), settings.Get(AppSettings.SttPieceMinutes)));
            if (translation.IsVisible) price.Text += settings.Get(AppSettings.SubKeepOriginal)
                ? L.P("\n새로 만든 원문도 함께 남깁니다.", "\nNew originals are kept.")
                : L.P("\n번역이 모두 끝나면 이번에 만든 원문만 지웁니다.", "\nNew originals are removed only after full translation.");
        }
    }

    internal async Task Start() {
        if (submitting || Batch == null || AppState.Paths is not { } paths || !CheckSelection()) return;
        if (Selected == BatchTask.Voice || speech.IsVisible) {
            var before = Batch;
            var kind = Selected;
            await Measurements;
            if (before != Batch || submitting || kind != Selected || lifetime.IsCancellationRequested) return;
        }
        Update();
        if (!start.IsEnabled) return;
        submitting = true;
        LockChoices(true);
        start.IsEnabled = false;
        notice.Text = "";
        try {
            if (Selected == BatchTask.Edit) {
                if (editor.SelectedIndex < 0 || !await Task.Run(Batch.Sources[Batch.Files[editor.SelectedIndex]].Current)) { notice.Text = Changed; return; }
                lifetime.Token.ThrowIfCancellationRequested();
            }
            if (Selected >= BatchTask.Restore) { await StartMedia(); return; }
            if (Selected == BatchTask.Edit) {
                if (editor.SelectedIndex < 0) return;
                string path = Batch.Files[editor.SelectedIndex];
                if (FileKinds.Of(path) == MediaKind.Photo) new PhotoAiEditWindow(catalog, path, photoMode).Show(this);
                else if (viewer?.SubtitleVideo is { } on && PathText.Same(on, path)) viewer.OpenVideoAiEdit();
                else {
                    var token = scan.Token;
                    var facts = await Task.Run(() => catalog.FfprobePath is { } tool ? Ffmpeg.Probe(tool, path, token) : null);
                    if (token.IsCancellationRequested) return;
                    if (facts is not { DurationMs: > 0 }) { notice.Text = L.P("영상 길이를 확인할 수 없습니다.", "Could not read the video duration."); return; }
                    var saved = retryVideo?.EraseMethod == null ? null : retryVideo;
                    var dialog = new VideoAiEditWindow(catalog, path, saved?.StartSec ?? 0, facts.DurationMs,
                        saved?.StartSec * 1000, saved?.EndSec * 1000, request => _ = catalog.EraseVideo(request));
                    if (saved != null) dialog.Resume(saved);
                    dialog.Show(this);
                }
                return;
            }
            if ((speech.IsVisible && speech.Unsaved) || (translation.IsVisible && translation.Unsaved)) {
                notice.Text = AiConnectTexts.SaveKey.Now;
                return;
            }
            var settings = AppState.Settings;
            var stt = speech.IsVisible ? SttClient.CurrentConfig(settings, paths, speech.Provider, speech.Model) : new SttConfig(AppSettings.SttOff, "", "", "", "");
            if (speech.IsVisible && (!stt.IsReady || !SttClient.ModelFits(stt.Provider, stt.Model))) { notice.Text = L.P("음성 인식 키와 모델을 확인하세요.", "Check the speech key and model."); return; }
            AiConfig? ai = null;
            if (translation.IsVisible) {
                ai = translation.Ai;
                if (!ai.IsReady) { notice.Text = L.P("번역 서비스 연결을 확인하세요.", "Check the translation connection."); return; }
            }
            var pending = Batch.Videos.Where(Eligible).ToDictionary(v => v.Path, StringComparer.OrdinalIgnoreCase);
            if (!await ConfirmPlan(pending.Count, stt, ai)) return;
            var ledger = catalog.SubtitlesMade;
            var stop = scan.Token;
            var current = await Task.Run(() => AiBatch.Scan(pending.Keys, false, false, ledger, stop, target), stop);
            if (!CheckSelection()) return;
            using var results = new AiHistory.ResultGroup(catalog.AiHistory);
            var queued = new List<string>();
            int count = 0;
            foreach (var video in current.Videos) {
                stop.ThrowIfCancellationRequested();
                if (!Eligible(video) || video != pending[video.Path] || current.Sources[video.Path] != Batch.Sources[video.Path]) continue;
                var windows = ViewerWindows.Open_.Where(w => w.SubtitleVideo is { } p && PathText.Same(p, video.Path)).ToList();
                var active = windows.FirstOrDefault(w => w == viewer) ?? windows.LastOrDefault();
                var display = windows.Select(w => w.BatchSubtitleDisplay(video.Path)).ToArray();
                var plan = new SubtitleMakePlan(video.Path) { Stt = stt, Ai = ai, PreviewSeconds = lengths.GetValueOrDefault(video.Path), FromOriginal = video.Original, PreserveExisting = true,
                    Results = results,
                    PreviewSpeech = freshAudio.GetValueOrDefault(video.Path), PreviewCharacters = video.OriginalCharacters,
                    ExpectedInput = current.Sources[video.Path], ExpectedSubtitleHash = video.SubtitleHash, ExpectedBatch = video, ExpectedLanguage = target,
                    StartAtCurrent = settings.Get(AppSettings.SubStart) == AppSettings.SubCurrent, Position = () => active?.SubtitlePosition(video.Path),
                    Speed = () => active?.SubtitleSpeed ?? 1,
                    Adaptive = settings.AdaptiveSubtitles, OpeningSeconds = settings.Get(AppSettings.SubOpeningSeconds),
                    Review = settings.Get(AppSettings.SubReview),
                    FirstMinutes = settings.Get(AppSettings.SttFirstPieceMinutes), NextMinutes = settings.Get(AppSettings.SttPieceMinutes),
                    PreScan = settings.Get(AppSettings.SubPreScan), Translate = ai == null ? null : English ? SubtitleAiMode.ToEnglish : SubtitleAiMode.ToKorean,
                    KeepOriginal = settings.Get(AppSettings.SubKeepOriginal),
                    Preview = windows.Count == 0 ? null : file => { foreach (var show in display) show(file.Path, file); },
                    OnCorrection = (path, edits) => { foreach (var show in display) show(path, null, edits); },
                    OnShow = path => { foreach (var show in display) show(path, null); } };
                _ = catalog.MakeSubtitles(plan);
                queued.Add(video.Path);
                if (++count % 32 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
            }
            notice.Text = L.PF("{0}개 등록 · 상태가 바뀌어 제외한 영상 {1}개", "Queued {0} · changed and skipped {1}", count, pending.Count - count);
            Submitted = queued.ToArray();
            MarkQueued(queued);
            Batch = null;
        } catch (OperationCanceledException) { }
        catch (Exception ex) { notice.Text = FriendlyError.Explain(ex); }
        finally {
            submitting = false;
            LockChoices(false);
            Update();
            if (Batch == null) summary.Text = L.P("대기열에서 진행 상황을 볼 수 있습니다.", "See progress in the queue.");
        }
    }

    internal Connection Speech => speech;
    internal Connection Translation => translation;
    internal sealed class Connection : StackPanel {
        public Action? Changed;
        readonly bool speech;
        readonly ComboBox provider = new();
        readonly TextBox model = new() { MinWidth = 165 };
        readonly TextBox key = new() { PasswordChar = '●', MinWidth = 150, PlaceholderText = "API Key" };
        readonly TextBlock state = Words();
        readonly ComboBox models = new() { IsVisible = false, MaxWidth = 280, PlaceholderText = AiConnectTexts.ModelPickHint.Now };
        readonly Button verify, reuse;
        int revision;
        bool checking;
        (string Id, string Model) defaults;
        internal string Status => state.Text ?? "";
        readonly Expander credentials = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        (string Id, LocalText Label)[] Choices => speech ? SubtitleGenDialog.Providers : SubtitleGenDialog.TranslateAis;
        public string Provider => Choices[Math.Max(0, provider.SelectedIndex)].Id;
        public bool Unsaved => !string.IsNullOrWhiteSpace(key.Text);
        internal bool UsesGeneral => UseGeneral && Model == AppState.Settings.Get(AppSettings.AiModel);
        bool UseGeneral => AppState.Settings.Get(AppSettings.SubAiProvider) == AppSettings.SubAiNone && Provider == AppState.Settings.Get(AppSettings.AiProvider);
        public string Endpoint => speech ? AppState.Settings.Get(AppSettings.SttEndpoint) :
            AppState.Settings.Get(UseGeneral ? AppSettings.AiEndpoint : AppSettings.SubAiEndpoint);
        internal AiConfig Ai => new(Provider, Provider == AppSettings.AiChatGpt ? "" : AiClient.LoadKey(AppState.Paths, Provider), Model,
            Provider == AppSettings.AiCustom ? Endpoint : "", AppState.Settings.Get(UseGeneral ? AppSettings.AiEffort : AppSettings.SubAiEffort), AppState.Paths);
        bool HasConnection => AppState.Paths != null && !Unsaved && Target(Provider, Endpoint).Length > 0 &&
            (speech ? SttClient.IsProviderReady(AppState.Settings, AppState.Paths, Provider) : Ai.IsReady);
        internal bool Configured => HasConnection && (!speech || SttClient.ModelFits(Provider, Model));
        internal static string Describe(AiConfig cfg) => cfg.Provider switch {
            AppSettings.AiChatGpt => cfg.IsReady ? L.P("구독 로그인 저장됨 · 사용 한도 미확인", "Sign-in saved · Usage limits unknown") :
                L.P("ChatGPT 구독 로그인 필요", "Sign in with ChatGPT"),
            AppSettings.AiCustom when cfg.ApiKey.Length == 0 => L.P("주소만 입력됨 · 인증 필요 여부 미확인", "Address only · Authentication unknown"),
            _ => L.P("키 저장됨 · 권한과 잔액 미확인", "Key saved · Permissions and balance unknown")
        };
        public string Model => model.Text?.Trim() ?? "";
        public void Apply(string id, string name) {
            if (id != "") provider.SelectedIndex = Array.FindIndex(Choices, x => x.Id == id);
            if (name != "") model.Text = name == "default" ? "" : name;
        }
        string KeyFile => speech ? AppState.Paths!.SttKeyFileFor(Provider) : AppState.Paths!.AiKeyFileFor(Provider);
        string Alternate => speech ? AppState.Paths!.AiKeyFileFor(Provider) : AppState.Paths!.SttKeyFileFor(Provider);
        internal void Reuse() {
            if (Provider != AppSettings.AiOpenAi || Unsaved || AiSecretStore.HasKey(KeyFile)) return;
            var saved = AiSecretStore.LoadKey(Alternate);
            if (saved.Length == 0 || !AiSecretStore.SaveKey(KeyFile, saved)) { state.Text = AiConnectTexts.KeySaveFailed.Now; return; }
            Refresh();
            Changed?.Invoke();
        }
        (string Id, string Model) Defaults() {
            var s = AppState.Settings;
            if (speech) return (s.Get(AppSettings.SttProvider), s.Get(AppSettings.SttModel));
            return s.Get(AppSettings.SubAiProvider) == AppSettings.SubAiNone
                ? (s.Get(AppSettings.AiProvider), s.Get(AppSettings.AiModel)) : (s.Get(AppSettings.SubAiProvider), s.Get(AppSettings.SubAiModel));
        }
        public Connection(bool speech) {
            this.speech = speech;
            Spacing = 4;
            defaults = Defaults();
            string initial = defaults.Id;
            provider.ItemsSource = Choices.Select(p => p.Label.Now).ToArray();
            provider.SelectedIndex = Math.Max(0, Array.FindIndex(Choices, p => p.Id == initial));
            provider.SelectionChanged += (_, _) => SelectModel();
            var label = Words(speech ? L.P("음성 인식", "Speech recognition") : L.P("번역", "Translation"));
            label.FontWeight = FontWeight.SemiBold;
            label.VerticalAlignment = VerticalAlignment.Center;
            key.MaxWidth = 260;
            var save = Press(AiConnectTexts.SaveKey.Now, () => {
                if (string.IsNullOrWhiteSpace(key.Text) || !AiSecretStore.SaveKey(KeyFile, key.Text.Trim())) { state.IsVisible = true; state.Text = AiConnectTexts.KeySaveFailed.Now; return; }
                key.Text = "";
                Refresh();
                Changed?.Invoke();
                credentials.IsExpanded = false;
            });
            credentials.Content = new WrapPanel { ItemSpacing = 6, Children = { key, save } };
            var options = Press(L.P("연결 설정", "Connection settings"), () => {
                if (TopLevel.GetTopLevel(this) is Window owner)
                    OptionsWindow.Open(owner, speech ? "ai.stt" : Provider == AppSettings.AiChatGpt ? "ai.chat" : "ai.subtitle",
                        speech ? AppSettings.SttProvider.Key : Provider == AppSettings.AiChatGpt ? AppSettings.AiProvider.Key : AppSettings.SubAiProvider.Key);
            });
            verify = Press(L.P("모델 조회", "List models"), async () => await Verify());
            reuse = Press(speech ? L.P("기본 AI의 OpenAI 키 사용", "Use OpenAI text key") : L.P("음성 인식의 OpenAI 키 사용", "Use OpenAI speech key"), Reuse);
            ToolTip.SetTip(verify, L.P("선택한 서비스에서 모델 목록만 요청합니다. 파일은 보내지 않습니다.", "Request the model list only, without sending files."));
            models.SelectionChanged += (_, _) => { if (models.SelectedItem is string value) model.Text = value; };
            Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 4, Children = { label, provider, model, options, verify, models, reuse } });
            Children.Add(credentials);
            Children.Add(state);
            SelectModel();
            model.TextChanged += (_, _) => { if (speech && !models.IsVisible) Refresh(); Changed?.Invoke(); };
            key.TextChanged += (_, _) => { Refresh(); Changed?.Invoke(); };
        }
        void SelectModel() {
            key.Text = "";
            credentials.IsExpanded = false;
            var s = AppState.Settings;
            string id = Provider;
            ToolTip.SetTip(model, AiConnectTexts.ModelPickHint.Now);
            model.PlaceholderText = speech ? AppSettings.DefaultSttModelFor(id) : AppSettings.DefaultAiModelFor(id);
            model.Text = speech ? (id == s.Get(AppSettings.SttProvider) ? s.Get(AppSettings.SttModel) : "")
                : id == s.Get(AppSettings.SubAiProvider) ? s.Get(AppSettings.SubAiModel) : id == s.Get(AppSettings.AiProvider) ? s.Get(AppSettings.AiModel) : "";
            Refresh();
            Changed?.Invoke();
        }
        internal void Refresh() {
            if (AppState.Paths == null) return;
            var next = Defaults();
            if (next != defaults && !Unsaved) {
                bool follow = Provider == defaults.Id && Model == defaults.Model.Trim() ||
                    defaults.Id == "off" && provider.SelectedIndex == 0 && Model.Length == 0;
                defaults = next;
                if (follow) {
                    int index = Array.FindIndex(Choices, x => x.Id == next.Id);
                    if (index >= 0) {
                        provider.SelectedIndex = index;
                        model.Text = next.Model;
                    }
                }
            }
            revision++;
            models.IsVisible = false;
            verify.IsEnabled = HasConnection && !checking;
            credentials.IsVisible = Provider != AppSettings.AiChatGpt;
            bool ready = speech ? AiSecretStore.HasKey(KeyFile) : AiClient.HasKey(AppState.Paths, Provider);
            reuse.IsVisible = !ready && Provider == AppSettings.AiOpenAi && !Unsaved && AiSecretStore.HasKey(Alternate);
            credentials.Header = ready ? L.P("API 키 저장됨 · 변경", "API key saved · change") : L.P("API 키 입력", "Enter API key");
            state.Text = Unsaved ? AiConnectTexts.SaveKey.Now : Provider == AppSettings.AiChatGpt ? Describe(Ai)
                : Provider == AppSettings.AiCustom ? (Target(Provider, Endpoint) is { Length: > 0 } host
                    ? host + " · " + (ready ? L.P("키 저장됨 · 권한 미확인", "Key saved · Access unknown") : L.P("주소만 입력됨 · 키 없이 조회 가능 여부 미확인", "Address only · Keyless access unknown"))
                    : L.P("연결 설정에서 서비스 주소를 확인하세요.", "Check the service URL in settings."))
                : ready ? L.P("사용 권한과 잔액은 아직 확인하지 않았습니다.", "Permissions and balance have not been checked.")
                : L.P("이 기능에 사용할 API 키가 필요합니다.", "An API key is needed for this task.");
            if (!speech && AiConnectTexts.ModelVersion(Provider, Model) is { Length: > 0 } version) state.Text = version + " · " + state.Text;
            if (speech && !SttClient.ModelFits(Provider, Model)) state.Text = L.P("이 회사의 음성 인식 모델을 선택하세요.", "Choose this provider’s speech model.");
        }
        internal async Task Verify() {
            if (checking || !HasConnection) return;
            int stamp = revision;
            checking = true;
            verify.IsEnabled = false;
            state.Text = L.P("선택한 서비스에서 모델을 조회합니다.", "Requesting models from the selected service.");
            try {
                var result = speech ? await SttClient.ListModelsAsync(SttClient.CurrentConfig(AppState.Settings, AppState.Paths, Provider, Model))
                    : await AiClient.ListModelsAsync(Ai);
                if (revision != stamp) return;
                bool online = result.Ok && result.Note.Length == 0;
                models.IsVisible = result.Ok && result.Models.Count > 0;
                models.ItemsSource = result.Models;
                state.Text = online ? L.P("모델 조회 확인 · 실제 작업 권한과 잔액은 미확인", "Model list received · Task access and balance unknown")
                    : result.Status is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden
                        ? L.P("서비스가 조회를 거절했습니다. 키와 조회 권한을 확인하세요.", "Access denied. Check your key and model list permission.")
                    : result.Ok ? L.P("조회하지 못해 기본 목록을 표시합니다.", "Showing built-in models. Service not verified.")
                    : result.Error.Length > 0 ? (speech ? L.P("음성 인식 · ", "Speech · ") : L.P("번역 · ", "Translation · ")) + result.Error
                    : L.P("모델을 조회하지 못했습니다. 주소와 연결을 확인하세요.", "Could not list models. Check your address and connection.");
            } finally { checking = false; verify.IsEnabled = HasConnection; }
        }
    }
}
