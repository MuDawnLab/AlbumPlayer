namespace AlbumPlayer.Core;

/// <summary>Finding people by face (the old app's words, where the same thing is said).</summary>
public static class FaceTexts {
    public static readonly LocalText Menu = new("얼굴로 사람 찾기…", "Find people by face…");
    public static readonly LocalText Title = new("얼굴로 사람 찾기", "Find people by face");
    public static readonly LocalText JobTitle = new("얼굴 찾기", "Finding faces"), Doing = new("얼굴 찾는 중", "Finding faces");
    public static readonly LocalText JobDetail = new("그림 {0:N0}장 중 {1:N0}장 · 얼굴 {2:N0}개", "{1:N0} of {0:N0} pictures · {2:N0} faces");

    public static readonly LocalText About = new(
        "사용자님이 설정한 썸네일에서 얼굴을 찾아 닮은 얼굴끼리 모아요. 묶음에 이름을 붙이면 그 썸네일의 원본에 같은 이름의 태그가 붙어요. 사용자님이 설정한 썸네일이 없는 파일은 자동으로 설정된 썸네일에서 찾아요. 사진은 이 컴퓨터 밖으로 나가지 않아요.",
        "Album Player looks for faces on your thumbnails and puts faces that look alike together. Give a group a name, and that name becomes a tag on the originals of those thumbnails. For files without one of your thumbnails it looks at their automatic thumbnail. The pictures never leave this computer.");
    public static readonly LocalText Help = new(
        "한 사람이 여러 묶음으로 나뉘어 있으면 왼쪽으로, 다른 사람이 한 묶음에 섞여 있으면 오른쪽으로 옮겨 보세요. 얼굴을 클릭해서 선택한 뒤, 누구인지 또는 누가 아닌지 알려 주세요. 얼굴을 두 번 누르면 그 파일이 열려요.",
        "If one person is split into several groups, move it left. If different people are in one group, move it right. Click faces to choose them, then say who they are or aren't. Double-click a face to open its file.");

    public static readonly LocalText Find = new("얼굴 찾기", "Find faces");
    public static readonly LocalText FindNew = new("새 그림에서 얼굴 찾기", "Find faces in new pictures");
    public static readonly LocalText Stop = new("멈추기", "Stop");
    public static readonly LocalText Reset = new("원래대로", "Reset"), ResetBack = new("되돌리기", "Undo reset");
    public static readonly LocalText ResetBackTip = new("원래대로 누르기 바로 전 값으로 돌아가요.", "Brings back the value from just before Reset.");
    public static readonly LocalText Question = new("얼마나 닮아야 같은 사람으로 볼까요?", "How alike must two faces be to count as one person?");
    public static readonly LocalText Loose = new("← 느슨하게 (더 합쳐요)", "← Loose (joins more)"), Strict = new("엄격하게 (더 나눠요) →", "Strict (splits more) →");
    public static readonly LocalText Grouping = new("얼굴을 묶고 있어요…", "Grouping the faces…");

    public static readonly LocalText Loading = new("읽는 중…", "Loading…");
    public static readonly LocalText Busy = new("얼굴 찾는 중: 그림 {1:N0}장 중 {0:N0}장 · 지금까지 얼굴 {2:N0}개. 그동안 앱을 계속 써도 돼요.",
        "Looking for faces: {0:N0} of {1:N0} pictures · {2:N0} faces so far. You can keep using the app meanwhile.");
    public static readonly LocalText BusyTiles = new("자동으로 설정된 썸네일 만드는 중: 파일 {1:N0}개 중 {0:N0}개", "Making automatic thumbnails: {0:N0} of {1:N0} files");
    public static readonly LocalText Resting = new("영상을 보는 동안 쉬고 있어요. 영상이 멈추면 이어서 찾아요. 지금까지 그림 {1:N0}장 중 {0:N0}장 · 얼굴 {2:N0}개",
        "Resting while a video plays; it goes on when the video stops. So far {0:N0} of {1:N0} pictures · {2:N0} faces");
    public static readonly LocalText None = new("아직 볼 그림이 없어요. 썸네일을 만들거나 [간직하기]에 폴더를 추가해 주세요.", "There are no pictures to look at yet. Make some thumbnails, or add a folder to Album Player.");
    public static readonly LocalText AllRead = new("그림 {0:N0}장을 모두 봤어요 · 얼굴 {1:N0}개", "All {0:N0} pictures were looked at · {1:N0} faces");
    public static readonly LocalText NotRead = new("아직 보지 않은 그림이 {0:N0}장 있어요. [얼굴 찾기]를 눌러 시작해요.", "{0:N0} pictures haven't been looked at yet. Click [Find faces] to start.");
    public static readonly LocalText SomeNotRead = new("새 그림 {0:N0}장을 아직 보지 않았어요 · 나머지에서 얼굴 {1:N0}개", "{0:N0} new pictures haven't been looked at yet · {1:N0} faces from the others");

    public static readonly LocalText Missing = new("아직 자동으로 설정된 썸네일이 없는 파일 {0:N0}개. 하드에서 읽어 그 썸네일을 만들면서 찾아요. 잠든 하드는 깨워요.", "{0:N0} files have no automatic thumbnail yet. They are read from their drives to make it; a sleeping drive wakes up.");
    public static readonly LocalText MissingFind = new("이것도 찾기", "Look at these too");
    public static readonly LocalText MissingTip = new("하드에서 파일을 읽어 자동으로 설정된 썸네일을 만들면서 얼굴을 찾아요. 잠든 하드는 깨워요. 영상을 보는 동안에는 쉬어요.",
        "Reads the files from their drives, makes their automatic thumbnails and looks for faces in them. A sleeping drive wakes up. It rests while a video plays.");
    public static readonly LocalText MissingAway = new("연결되지 않은 하드의 파일 {0:N0}개는 하드를 연결한 뒤에 찾을 수 있어요.", "{0:N0} files on drives that aren't connected can be looked at once the drive is connected.");

    public static readonly LocalText NoFiles = new("얼굴 찾기에 필요한 파일이 없어요. 앱을 다시 설치해 주세요.", "The files for finding faces are missing. Please install the app again.");
    public static readonly LocalText Stopped = new("얼굴을 찾다가 중간에 멈췄어요. 다시 누르면 남은 그림부터 이어서 찾아요.", "It stopped in the middle of looking for faces. Click again and it goes on with the pictures that are left.");
    public static readonly LocalText CantOpen = new("얼굴 정보를 열지 못했어요. 더 새로운 버전에서 만들었거나 파일이 손상된 것 같아요. 지우고 다시 찾을 수 있어요.", "The face information can't be opened. It may be from a newer version, or damaged. You can delete it and look again.");
    public static readonly LocalText CantDelete = new("얼굴 정보를 지우지 못했어요. 앱을 다시 켜고 한 번 더 해 주세요.", "The face information couldn't be deleted. Please start the app again and try once more.");
    public static readonly LocalText CantGroup = new("이번에는 얼굴을 묶지 못했어요. 슬라이더를 조금 옮기면 다시 해 봐요.", "The faces couldn't be grouped this time. Move the slider a little and it tries again.");
    public static readonly LocalText NoFaces = new("본 그림에서 얼굴을 찾지 못했어요.", "No faces were found in the pictures that were looked at.");

    public static readonly LocalText Faces = new("얼굴 {0:N0}개", "{0:N0} faces");
    public static readonly LocalText Person = new("사람 {0}", "Person {0}");
    public static readonly LocalText Alike = new("이 사람과 닮은 얼굴을 {0:N0}개 찾았어요", "{0:N0} faces that look like this person were found");
    public static readonly LocalText Yes = new("네, ‘{0}’ 맞아요", "Yes, they are {0}");
    public static readonly LocalText YesTip = new("선택한 얼굴에만 적용해요. 선택한 얼굴이 없으면 새로 찾은 얼굴 모두에 적용해요.", "Chosen faces only, or all of the new ones when none is chosen.");
    public static readonly LocalText No = new("선택한 얼굴은 ‘{0}’ 아니에요", "The chosen faces are not {0}");
    public static readonly LocalText ChooseFirst = new("먼저 얼굴을 클릭해서 선택해 주세요.", "Click the faces first to choose them.");
    public static readonly LocalText Once = new("한 번만 나온 얼굴 {0:N0}개 (눌러서 보기)", "Faces that appear only once: {0:N0} (click to see)");
    public static readonly LocalText NameHint = new("이 사람의 이름", "Name of this person");
    public static readonly LocalText NameAll = new("이름 붙이고 태그 달기", "Name them and tag");
    public static readonly LocalText NameAllTip = new("선택한 얼굴에만 적용해요. 선택한 얼굴이 없으면 묶음 전체에 적용해요.", "Chosen faces only, or the whole group when none is chosen.");
    public static readonly LocalText NameChosen = new("선택한 얼굴에 이름 붙이고 태그 달기", "Name the chosen faces and tag");
    public static readonly LocalText TakeOut = new("선택한 얼굴 빼기", "Take the chosen faces out");
    public static readonly LocalText TakeOutTip = new("뺀 얼굴은 혼자 남고, 어느 묶음에도 들어가지 않아요.", "A face taken out stays on its own and joins no group.");
    public static readonly LocalText MoreGroups = new("묶음 {0:N0}개 더 보기", "Show {0:N0} more groups");
    public static readonly LocalText MoreFaces = new("얼굴 더 보기", "Show more faces");

    public static readonly LocalText Forget = new("얼굴 정보 모두 지우기…", "Delete all face information…");
    public static readonly LocalText ForgetAsk = new("앨범 플레이어가 얼굴에 대해 알아낸 것을 모두 지울까요?", "Delete everything Album Player worked out about faces?");
    public static readonly LocalText ForgetBody = new("이미 붙인 태그는 그대로 남아요. 썸네일과 원본은 건드리지 않아요.", "The tags you already gave stay. The thumbnails and originals are not touched.");
    public static readonly LocalText ForgetYes = new("모두 지우기", "Delete all"), Cancel = new("취소", "Cancel");

    public static readonly LocalText PictureGone = new("자동으로 설정된 썸네일이 C:에서 지워졌어요", "The automatic thumbnail was removed from C:");
    public static readonly LocalText FileAway = new("이 파일이 있는 하드가 연결되어 있지 않아요.", "The drive this file is on isn't connected.");
}
