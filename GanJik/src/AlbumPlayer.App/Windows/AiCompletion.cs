using System.IO;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;
using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal static class AiCompletion {
    internal static bool NeedsAttention(this AiRecord row) => row.Phase == JobPhase.Failed ||
        row.Review is ReviewResult.Failed or ReviewResult.Cancelled or ReviewResult.Changed;

    internal static bool ResumeTranslation(this AiRecord row) => row.CanRetry && row.RetryTask() == BatchTask.Translate &&
        row.Subtitles is { OriginalComplete: true, Target: "ko" or "en" };

    internal static string ResumeLabel => P("번역만 이어 하기…", "Resume translation…");

    static string Problem(this AiRecord row) {
        var reason = row.Issue switch {
            AiServiceIssue.Access => P("키·권한 확인", "Check key and permissions"),
            AiServiceIssue.Credit => P("잔액 부족", "Insufficient credit"),
            AiServiceIssue.Limit => P("요청 한도 초과", "Rate limit reached"),
            AiServiceIssue.Model => P("모델·주소 확인", "Check model and address"),
            _ => ""
        };
        if (reason.Length == 0) return "";
        var name = row.Subtitles is not { OriginalComplete: true } && row.SpeechProvider is { } stt
            ? SubtitleMaking.ServiceName(stt) : row.TranslationProvider == AppSettings.AiCustom
            ? AiConnectTexts.MakeOwnServer.Now : AiClient.ProviderShortName(row.TranslationProvider ?? "");
        return (name + " " + reason).Trim();
    }

    internal static string Result(this AiRecord row) {
        bool done = row.Phase == JobPhase.Done;
        if (row.Phase == JobPhase.Cancelled) return P("작업 취소", "Cancelled");
        var label = row.Review switch {
            ReviewResult.Failed => P("번역 완료 · 교정 실패", "Translated · Review failed"),
            ReviewResult.Changed => P("자막이 바뀌어 교정 중단", "Subtitles changed · Review stopped"),
            ReviewResult.Cancelled => P("번역 완료 · 교정 취소", "Translated · Review cancelled"),
            ReviewResult.Complete => P("번역·교정 완료", "Translated and reviewed"),
            _ => row.Operation switch {
                AiOperation.Polish => done ? P("교정 완료", "Review complete") : P("교정 실패", "Review failed"),
                AiOperation.Korean or AiOperation.English or AiOperation.Translate =>
                    done ? P("자막 번역 완료", "Subtitles translated") : P("자막 번역 실패", "Translation failed"),
                AiOperation.Listen or AiOperation.Both or AiOperation.HearEnglish when done =>
                    row.Subtitles?.Target == null ? P("원문 자막 완료", "Transcript ready") :
                        P("원문·번역 완료", "Transcribed and translated"),
                AiOperation.Both or AiOperation.HearEnglish when row.Subtitles is { OriginalComplete: true, Target: not null } =>
                    P("원문 완료 · 번역 실패", "Transcript ready · Translation failed"),
                AiOperation.Listen or AiOperation.Both or AiOperation.HearEnglish =>
                    row.Subtitles is { Lines: > 0 } ? P("원문 일부만 완료", "Partial transcript") : P("원문 자막 실패", "Transcription failed"),
                _ => done ? P("AI 작업 완료", "AI job complete") : P("AI 작업 실패", "AI job failed")
            }
        };
        return row.Problem() is { Length: > 0 } reason ? label + " · " + reason : label;
    }

    internal static string Advice(this AiRecord row) {
        if (row.Active || !row.NeedsAttention()) return "";
        string next = row.Issue switch {
            AiServiceIssue.Credit => P("서비스 계정의 잔액과 결제 한도를 확인하세요.", "Check your service account balance and spending limit."),
            AiServiceIssue.Access => P("설정에서 API 키와 모델 사용 권한을 확인하세요.", "Check the API key and model permissions in Settings."),
            AiServiceIssue.Limit => P("잠시 뒤 다시 시도하세요.", "Try again later."),
            _ => ""
        };
        if (row.ResumeTranslation()) next += P(" 원문은 그대로 두고 남은 줄만 번역할 수 있습니다.", " Resume only missing lines from the saved transcript.");
        if (row.Review is ReviewResult.Failed or ReviewResult.Cancelled or ReviewResult.Changed)
            next += P(" [결과 열기]에서 저장한 번역을 확인하세요.", " Open the saved translation to check the result.");
        return next.Trim();
    }

    internal static string Summary(AiRecord[] rows) {
        if (rows.Length == 1) return rows[0].Result() + " · " + Path.GetFileName(rows[0].Source);
        int failed = rows.Count(r => r.NeedsAttention()), stopped = rows.Count(r => r.Phase == JobPhase.Cancelled && !r.NeedsAttention());
        var parts = new List<string> { PF("AI 작업 {0}개 중 {1}개 완료", "AI jobs · {1} of {0} complete", rows.Length, rows.Length - stopped - failed) };
        if (failed > 0) {
            var warnings = rows.Where(r => r.NeedsAttention()).Select(r => r.Result()).Distinct().Take(2).ToArray();
            parts.Add(warnings.Length == 1 ? warnings[0] : PF("확인 필요 {0}개", "{0} need attention", failed));
        }
        if (stopped > 0) parts.Add(PF("취소 {0}개", "{0} cancelled", stopped));
        return string.Join(" · ", parts);
    }
}

// Only the front window shows the result. Move it when the viewer closes, without changing the tile or video area.
internal sealed class AiResultNotice(Catalog catalog) {
    readonly DispatcherTimer hide = new();
    AiRecord[] rows = [];
    AppWindow? host;
    int revision;
    bool compact;
    int queued;

    internal void RefreshAttention() {
        if (Interlocked.Exchange(ref queued, 1) != 0) return;
        Dispatcher.UIThread.Post(() => {
            Interlocked.Exchange(ref queued, 0);
            if (AppState.Catalog != catalog || AppWindow.Up.Count == 0) return;
            var pending = catalog.AiHistory.Snapshot().Where(r => r.UnreadProblem).ToArray();
            if (pending.Length == 0) {
                if (rows.Any(r => r.UnreadProblem)) Clear();
                return;
            }
            var visible = rows.Select(r => r.Id).ToHashSet();
            if (pending.Any(p => !visible.Contains(p.Id))) compact = false;
            else if (rows.All(r => r.UnreadProblem) && rows.Length == pending.Length) return;
            Show(pending);
        });
    }

    void Show(AiRecord[] latest) {
        if (rows.Length == 0) {
            AppWindow.Rearranged += Move;
            hide.Tick += Expire;
        }
        rows = latest;
        Display();
    }

    internal void Finished(AiRecord[] batch) {
        // These editors already offer actions specific to the output, such as replacing the original.
        if (batch.All(r => !r.HasResultNotice)) return;
        Dispatcher.UIThread.Post(() => {
            if (AppState.Catalog != catalog || AppWindow.Up.Count == 0) return;
            compact = false;
            // A failure may already have appeared while the rest of the batch was running.
            var latest = batch.Where(r => !r.NeedsAttention() || r.UnreadProblem).ToArray();
            if (latest.Length > 0) Show(latest.Concat(rows).DistinctBy(r => r.Id).ToArray());
        });
    }

    AppWindow? Front() => AppWindow.Up.Where(w => w.IsVisible && w.WindowState != Avalonia.Controls.WindowState.Minimized)
        .OrderBy(w => w.FrontNumber).LastOrDefault();

    void Move() {
        if (AppWindow.Up.Count == 0 || AppState.Catalog != catalog) { Clear(); return; }
        if (host != Front() || host != null && host.TitleBar.IsVisible != (host.TitleBar.ResultButton != null)) Display();
    }

    void Display() {
        Detach();
        host = Front();
        if (host == null) return;
        var item = rows.FirstOrDefault(r => r.NeedsAttention()) ?? rows[^1];
        bool resume = rows.Length == 1 && item.ResumeTranslation();
        string summary = !compact ? AiCompletion.Summary(rows)
            : rows.All(r => r.ResumeTranslation()) ? PF("번역 실패 {0}건", "{0} translations failed", rows.Length)
            : PF("확인 필요 {0}건", "{0} to check", rows.Length);
        string action = resume ? AiCompletion.ResumeLabel : P("결과 보기", "View results");
        string tip = string.Join("\n", rows.Take(8).Select(r => Path.GetFileName(r.Source) + " · " + r.Result()));
        if (rows.Length == 1 && item.Advice() is { Length: > 0 } next) tip += "\n" + next;
        hide.Interval = TimeSpan.FromSeconds(item.NeedsAttention() ? 2 * NoticeRules.WithButtons : NoticeRules.WithButtons);
        int current = revision;
        void Open() {
            if (revision != current) return;
            Clear();
            catalog.AiHistory.Acknowledge(item.Id);
            if (resume) AiQueueWindow.Resume(catalog, item);
            else AiQueueWindow.Open(catalog, item.Id);
        }
        if (!host.TitleBar.IsVisible && host is ViewerWindow { Engine: { } engine }) {
            engine.ResultTitle(summary + "   › " + action,
                () => Dispatcher.UIThread.Post(() => { if (revision == current && !compact) hide.Start(); }),
                () => Dispatcher.UIThread.Post(Open));
        } else {
            host.TitleBar.ShowResult(summary, action, tip, Open);
            if (!compact) hide.Start();
        }
    }

    void Expire(object? sender, EventArgs args) {
        if (host?.TitleBar.ResultButton?.IsPointerOver == true) return;
        var pending = catalog.AiHistory.Snapshot().Where(r => r.UnreadProblem).ToArray();
        if (pending.Length == 0) { Clear(); return; }
        compact = true;
        Show(pending);
    }
    void Detach() {
        ++revision;
        hide.Stop();
        host?.TitleBar.ClearResult();
        if (host is ViewerWindow { Engine: { } engine }) engine.ResultTitle("", null, null);
        host = null;
    }
    void Clear() {
        Detach();
        rows = [];
        hide.Tick -= Expire;
        AppWindow.Rearranged -= Move;
    }
}
