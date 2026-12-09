namespace GanJik.Core;

/// <summary>
/// First-use contextual tips shown near key features until dismissed (207-6).
/// Dismissed tip IDs are stored in <c>ui.tipsHidden</c> as a comma-separated list.
/// </summary>
public sealed record FirstTip(string Id, LocalText Title, LocalText Body);

public static class FirstTipTexts {
    public const string HiddenUiKey = "tipsHidden";

    public static readonly LocalText DontShowAgain = new("이 설명 다시 안 보기", "Don't show this tip again");
    public static readonly LocalText TurnOffAll = new("처음 안내 모두 끄기", "Turn off all first-use tips");
    public static readonly LocalText CloseTip = new("닫기 (다음에 다시 볼 수 있어요)", "Close (can show again next time)");

    public static readonly LocalText ResetButton = new("숨긴 설명 다시 보이기", "Show hidden tips again");
    public static readonly LocalText ResetDone = new("숨긴 처음 설명을 모두 다시 보이게 했어요", "All hidden first-use tips will show again");
    public static readonly LocalText ResetNone = new("숨긴 설명이 아직 없어요", "No tips have been hidden yet");

    public static readonly FirstTip AlbumTags = new(
        "albumTags",
        new("태그와 모아 보기", "Tags and collections"),
        new("맨 위 줄에서 [전체 모음]·[썸네일 O/X 모음]으로 바로 갈 수 있어요. 태그를 누르면 그 태그가 붙은 파일만 모이고, 여러 개를 함께 고를 수도 있어요.",
            "Jump straight to [Everything] or [With / No thumbnail] from the top row. Click a tag to filter by it, or select several tags together."));

    public static readonly FirstTip AlbumTogether = new(
        "albumTogether",
        new("여러 폴더를 한 화면에", "View multiple folders together"),
        new("다른 폴더를 골라 지금 폴더와 한 화면에 섞어 볼 수 있어요. 자주 보는 조합은 주소창의 [이 조합 저장]으로 저장해 두고, 왼쪽 트리에서 Ctrl+클릭으로도 바로 추가해요.",
            "Pick other folders to view together with this one on a single page. Use [Save this set] in the address bar to keep favorite groups, or Ctrl+click folders in the tree."));

    public static readonly FirstTip AlbumSearch = new(
        "albumSearch",
        new("빠른 파일·폴더·태그 검색", "Fast file, folder, and tag search"),
        new("띄어쓰기를 무시하고 파일 이름과 아래 깊은 폴더까지 한 번에 찾아요. '#태그'를 치면 태그로 거르고, 찾은 폴더는 [찾은 폴더 모두 모아 보기]로 묶어 볼 수 있어요.",
            "Searches file names and deep subfolders at once, ignoring spaces. Type '#tag' to filter by tag, and click [View all found folders] to open matching folders together."));

    public static readonly FirstTip ViewerCutVideo = new(
        "viewerCutVideo",
        new("동영상 구간 설정과 이어 붙이기", "Set video parts and join clips"),
        new("시작과 끝을 고르면 [이 구간 버리기]·[이 구간만 새 파일로]를 바로 할 수 있어요. [이 구간 담기]로 여러 장면을 담아 [이어서 새 파일로] 한 번에 합칠 수도 있어요.",
            "Mark a start and end to [Throw this part away] or [Keep only this part as a new file]. Use [Add this part] to collect multiple clips and join them into one video."));

    public static readonly FirstTip ViewerCutPhoto = new(
        "viewerCutPhoto",
        new("사진 네모로 자르기", "Crop photo to a box"),
        new("네모 모서리를 끌어 남길 부분을 맞추고, 아래 줄에서 [이 네모만 새 파일로] 또는 [원본을 이 네모로 자르기]를 고르세요. 비율 버튼으로 9:16·1:1 등 원하는 비율도 맞출 수 있어요.",
            "Drag the box edges to frame what to keep, then pick [Keep only this box as a new file] or [Crop the original to this box] below. Click the ratio button for presets like 9:16 or 1:1."));

    public static readonly FirstTip ViewerMoving = new(
        "viewerMoving",
        new("움짤 만들기", "Making a GIF or clip"),
        new("가운데 영상에서 구간을 반복해 보며 아래 장면 띠로 시작·끝을 맞추고, 오른쪽 칸에서 보정·크기·속도를 바로 조절해요. [만들기]를 누르면 작업 대기열에 쌓이고, 처음 설정에서는 뷰어창에서 영상을 닫으면 차례로 만들어져요.",
            "Adjust start and end on the scene strip below while the video loops in the center, and tune look, size, and speed on the right. Clicking [Make] queues the job; with the first setting it is made once no video is open in the viewer."));

    public static readonly FirstTip ViewerCover = new(
        "viewerCover",
        new("썸네일 만들기", "Making a thumbnail"),
        new("원하는 장면에서 구도·회전·보정을 맞춰 앨범에 보일 썸네일을 만들어요. 원본 파일은 건드리지 않고, 만든 썸네일은 이 앱 기록 폴더에만 따로 저장돼요.",
            "Frame the scene, rotate, and adjust the look for the album thumbnail. Your original file is never modified—thumbnails are stored separately in the app's records folder."));

    public static readonly FirstTip ViewerAdjust = new(
        "viewerAdjust",
        new("밝기 종류와 화면 보정", "Brightness styles and look"),
        new("4 키로 밝기 종류(환하게·어두운 곳은 그대로 등)를 바로 비교해 고를 수 있어요. 보정 창에서는 밝기·대비·생동감과 일부 영역 보정을 원본 손상 없이 조절해요.",
            "Press 4 to preview and pick a brightness style (such as Bright or Keep shadows). The Adjust window lets you tune brightness, contrast, vibrance, and spot edits without touching the original."));

    public static readonly FirstTip SimilarCompare = new(
        "similarCompare",
        new("비슷한 사진·똑같은 파일 정리", "Review similar and exact copies"),
        new("양쪽을 함께 확대·이동하며 비교하고, 남길 쪽을 고르거나 1·2 키로 빠르게 정리해요. 지운 파일은 Windows 휴지통으로 가고, Ctrl+Z로 방금 고른 것을 되돌릴 수 있어요.",
            "Zoom and pan both sides together, then pick which file to keep (or press 1 / 2). Removed files go to the Windows Recycle Bin, and Ctrl+Z undoes your last choice."));

    public static bool IsHidden(SettingsSnapshot settings, string id) {
        if (string.IsNullOrEmpty(id)) return true;
        string raw = settings.Ui(HiddenUiKey);
        if (string.IsNullOrEmpty(raw)) return false;
        foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (string.Equals(part, id, StringComparison.Ordinal)) return true;
        return false;
    }

    public static int HiddenCount(SettingsSnapshot settings) {
        string raw = settings.Ui(HiddenUiKey);
        if (string.IsNullOrEmpty(raw)) return 0;
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            set.Add(part);
        return set.Count;
    }

    public static string AddHidden(SettingsSnapshot settings, string id) {
        var list = new List<string>();
        string raw = settings.Ui(HiddenUiKey);
        if (!string.IsNullOrEmpty(raw)) {
            foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (!list.Contains(part, StringComparer.Ordinal)) list.Add(part);
        }
        if (!string.IsNullOrEmpty(id) && !list.Contains(id, StringComparer.Ordinal)) list.Add(id);
        return string.Join(',', list);
    }
}
