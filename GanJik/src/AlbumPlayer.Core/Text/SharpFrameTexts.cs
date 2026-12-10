namespace AlbumPlayer.Core;

/// <summary>Texts for the Sharpest Frame Finder and Multi-Frame Stacking feature.</summary>
public static class SharpFrameTexts {
    // Viewer menu entry
    public static readonly LocalText MenuOpen = new(
        "선명한 장면 뽑기 · 겹쳐 저장…",
        "Sharp frame & multi-frame stack…");
    public static readonly LocalText MenuOpenTip = new(
        "현재 시점 앞뒤에서 가장 또렷한 장면을 찾거나, 여러 장면을 겹쳐 노이즈가 적은 깨끗한 사진 한 장을 만들어요. 100% 오프라인으로 동작해요.",
        "Find the sharpest frame around the current timestamp or stack multiple neighboring frames into one cleaner low-noise photo. Runs 100% offline.");

    // Thumbnail-making pane quick button
    public static readonly LocalText CoverFindBtn = new("가장 선명한 장면", "Sharpest scene");
    public static readonly LocalText CoverFindTip = new(
        "현재 시점 앞뒤에서 흔들림이 가장 적은 또렷한 장면을 자동으로 찾아 그 시점으로 옮겨요.",
        "Automatically finds the least-blurred frame around the current timestamp and jumps to it.");
    public static readonly LocalText CoverSearching = new(
        "앞뒤에서 가장 선명한 장면을 찾는 중…",
        "Finding the sharpest frame nearby…");
    public static readonly LocalText CoverMovedAhead = new(
        "{0}초 뒤 더 선명한 장면으로 옮겼어요 (+{1}%)",
        "Moved {0} s forward to a sharper frame (+{1}%)");
    public static readonly LocalText CoverMovedBehind = new(
        "{0}초 앞 더 선명한 장면으로 옮겼어요 (+{1}%)",
        "Moved {0} s back to a sharper frame (+{1}%)");
    public static readonly LocalText CoverAlreadyBest = new(
        "지금 장면이 앞뒤 구간에서 가장 선명해요",
        "Current frame is already the sharpest in this range");
    public static readonly LocalText CoverFindFailed = new(
        "장면을 읽지 못했어요. 잠시 뒤 다시 눌러 주세요.",
        "Could not analyze frames. Please try again.");

    // Dedicated window
    public static readonly LocalText WindowTitle = new(
        "선명한 장면 뽑기 · 겹쳐 저장",
        "Sharp frame & multi-frame stack");
    public static readonly LocalText ModeFind = new(
        "가장 선명한 장면 찾기",
        "Find sharpest frame");
    public static readonly LocalText ModeStack = new(
        "여러 장면 겹쳐 깨끗한 한 장",
        "Stack frames for cleaner photo");

    public static readonly LocalText RadiusLabel = new("앞뒤 탐색 범위 (초)", "Search range ±(s)");
    public static readonly LocalText RadiusTip = new(
        "현재 시점 앞뒤로 몇 초 안에서 가장 또렷한 장면을 찾을지 정해요 (0.1–3.0초).",
        "Seconds before and after the current timestamp to search (0.1–3.0 s).");
    public static readonly LocalText RunFindBtn = new("가장 선명한 장면 찾기", "Find sharpest frame");

    public static readonly LocalText StackCountLabel = new("겹칠 장면 수", "Frames to stack");
    public static readonly LocalText StackCountTip = new(
        "기준 시점 앞뒤에서 겹칠 연속 장면 수예요 (3–25장). 많을수록 노이즈가 더 줄어들어요.",
        "Number of neighboring frames to stack (3–25). More frames reduce noise further.");
    public static readonly LocalText FramesUnit = new("장", "frames");
    public static readonly LocalText RunStackBtn = new("겹쳐서 만들기", "Stack frames");

    public static readonly LocalText FormatLabel = new("저장 형식", "Format");
    public static readonly LocalText CancelBtn = new("취소", "Cancel");
    public static readonly LocalText CloseBtn = new("닫기", "Close");
    public static readonly LocalText JumpToSceneBtn = new(
        "뷰어창을 이 장면으로 옮기기",
        "Jump viewer to this frame");
    public static readonly LocalText SaveThisFrameBtn = new(
        "이 장면 새 파일로 저장",
        "Save this frame as new file");
    public static readonly LocalText SaveStackedBtn = new(
        "새 파일로 저장",
        "Save as new file");

    public static readonly LocalText FindHint = new(
        "현재 시점({0}) 앞뒤에서 흔들림이 가장 적은 또렷한 장면을 찾아요. 100% 오프라인으로 동작해요.",
        "Searches around {0} for the crispest frame with least motion blur. Runs 100% offline.");
    public static readonly LocalText StackHint = new(
        "현재 시점({0}) 앞뒤 여러 장면을 흔들림 정렬 후 잔상 없이 겹쳐 노이즈를 줄여요. 100% 확대해서 비교해 보세요.",
        "Aligns and stacks neighboring frames around {0} without motion ghosting to reduce noise. Zoom to 100% to compare.");
    public static readonly LocalText FindingProgress = new(
        "앞뒤 장면을 분석하는 중… {0}%",
        "Analyzing nearby frames… {0}%");
    public static readonly LocalText StackingProgress = new(
        "여러 장면을 정렬하고 겹치는 중… {0}%",
        "Aligning and stacking frames… {0}%");
    public static readonly LocalText FindDoneSummary = new(
        "최적 장면 {0} (선명도 {1}, {2}장 비교) · 가운데 선을 끌어 비교하거나 휠로 확대해 보세요.",
        "Best frame {0} (sharpness {1}, {2} frames) · Drag the divider to compare or scroll to zoom.");
    public static readonly LocalText FindSameSummary = new(
        "지금 시점({0})이 이미 가장 선명해요 ({1}장 비교).",
        "Current frame ({0}) is already the sharpest ({1} frames checked).");
    public static readonly LocalText StackDoneSummary = new(
        "{0}장 겹침 완료 ({1}×{2}, 평균 정렬 {3}px · 잔상 제외 {4}%) · 100% 확대해 노이즈 감소를 확인해 보세요.",
        "Stacked {0} frames ({1}×{2}, avg shift {3} px · ghost-masked {4}%) · Zoom to 100% to inspect noise reduction.");

    public static readonly LocalText LabelOriginal = new("원본 시점", "Original");
    public static readonly LocalText LabelBest = new("찾은 선명 장면", "Sharpest");
    public static readonly LocalText LabelSingle = new("원본 1장", "Single frame");
    public static readonly LocalText LabelStacked = new("겹쳐 만든 1장", "Stacked");

    public static readonly LocalText SuffixSharp = new("선명", "sharp");
    public static readonly LocalText SavedNotice = new(
        "새 파일로 저장했어요: {0}",
        "Saved as new file: {0}");
    public static readonly LocalText JumpedNotice = new(
        "뷰어창을 가장 선명한 장면({0})으로 옮겼어요.",
        "Moved viewer to the sharpest frame ({0}).");
    public static readonly LocalText CancelledNotice = new("취소했어요.", "Cancelled.");
    public static readonly LocalText VideoOnly = new(
        "동영상에서만 쓸 수 있는 기능이에요.",
        "This feature is available for videos only.");
    public static readonly LocalText FfmpegMissing = new(
        "내장 영상 도구(FFmpeg)를 찾지 못했어요. 프로그램을 다시 풀어 설치해 주세요.",
        "Bundled video tool (FFmpeg) was not found. Please reinstall the app.");
    public static readonly LocalText NoFramesFound = new(
        "이 시점에서 장면을 읽어오지 못했어요.",
        "Could not extract frames at this timestamp.");
}
