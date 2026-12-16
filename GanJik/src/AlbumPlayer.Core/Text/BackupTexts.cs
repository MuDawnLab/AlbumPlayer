namespace AlbumPlayer.Core;

/// <summary>Screen text for the records backup and restore card and window.</summary>
public static class BackupTexts {
    // ----- Options [Records] card -----
    public static readonly LocalText CardTitle = new("기록 백업과 복원", "Back up and restore records");
    public static readonly LocalText CardLead = new(
        "만든 썸네일과 태그, 추가한 폴더 목록, 설정을 .zip 파일 하나로 백업해 두고 다른 컴퓨터나 Windows를 새로 깐 뒤에도 그대로 되돌릴 수 있어요.",
        "Back up your thumbnails, tags, added folders, and settings into a single .zip file so you can move them to another PC or bring them back after reinstalling Windows.");
    public static readonly LocalText StoreWarning = new(
        "Microsoft Store 판은 앱을 제거하면 이 컴퓨터의 기록 폴더도 함께 지워져요. 썸네일을 많이 만들었다면 외장하드나 USB, 클라우드에 가끔 백업해 두세요.",
        "Uninstalling the Microsoft Store edition also removes the records folder on this PC. If you have made many thumbnails, save a backup to an external drive, USB stick, or cloud folder now and then.");
    public static readonly LocalText SafeOriginals = new(
        "원본 사진과 영상은 백업에 넣지 않아 용량이 가볍고, 앱을 지우거나 복원해도 원본 파일은 건드리지 않아요.",
        "Original photos and videos are never copied into the backup, keeping the file light, and originals are never modified or deleted.");
    public static readonly LocalText SafeSecrets = new(
        "API 키와 ChatGPT 로그인 정보는 이 컴퓨터에 묶인 암호화 파일이라 보안을 위해 백업에 넣지 않아요.",
        "API keys and ChatGPT sign-in tokens are encrypted to this PC and are excluded from backups for security.");

    public static readonly LocalText SummaryTitle = new("지금 이 컴퓨터에 쌓인 기록", "Records currently on this PC");
    public static readonly LocalText Measuring = new("기록 크기를 계산하는 중…", "Calculating record sizes…");
    public static readonly LocalText SummaryCounts = new("폴더 {0}개  ·  썸네일 {1}개  ·  태그 {2}개", "{0} folders  ·  {1} thumbnails  ·  {2} tags");
    public static readonly LocalText SummaryCountsWithFaces = new("폴더 {0}개  ·  썸네일 {1}개  ·  태그 {2}개  ·  얼굴 분류 {3}명", "{0} folders  ·  {1} thumbnails  ·  {2} tags  ·  {3} people by face");
    public static readonly LocalText SummarySizes = new("기록 파일 {0}  ·  썸네일 그림 {1}  ·  움직이는 영상 {2}", "Database {0}  ·  Thumbnail images {1}  ·  Moving clips {2}");
    public static readonly LocalText SummarySizesWithFaces = new("기록 파일 {0}  ·  썸네일 그림 {1}  ·  움직이는 영상 {2}  ·  얼굴 기록 {3}", "Database {0}  ·  Thumbnail images {1}  ·  Moving clips {2}  ·  Face records {3}");

    public static readonly LocalText OpenBackupButton = new("백업 만들기…", "Create backup…");
    public static readonly LocalText OpenRestoreButton = new("백업에서 복원…", "Restore from backup…");

    public static readonly LocalText PendingBanner = new(
        "백업 시점으로 되돌릴 준비가 끝나 있어요. 앱을 다시 켜면 바로 적용되고, 지금 기록은 backup-before-restore 폴더에 따로 보관돼요.",
        "A full restore is staged and ready. Restart the app to apply it; your current records will be kept in backup-before-restore.");
    public static readonly LocalText RestartNow = new("지금 다시 켜기", "Restart now");
    public static readonly LocalText RestartLater = new("나중에 직접 다시 켜기", "Restart later");
    public static readonly LocalText CancelStaged = new("준비 취소", "Cancel staged restore");
    public static readonly LocalText StagedCancelled = new("대기 중이던 완전 복원 준비를 취소했어요.", "Cancelled the pending full restore.");
    public static readonly LocalText StagedCancelFailed = new(
        "완전 복원 예약을 취소하지 못했어요. 이대로 두면 다음에 켤 때 백업 시점으로 되돌아가요. 잠시 뒤에 다시 눌러 주세요.",
        "Could not cancel the pending full restore. If left as is, the app will go back to the backup the next time it starts. Please try again in a moment.");

    public static readonly LocalText SearchKeywords = new(
        "백업 복원 이사 새 컴퓨터 새 PC 포맷 스토어 삭제 기록 옮기기 내보내기 가져오기",
        "backup restore migrate move new pc computer format store uninstall export import");

    // ----- BackupRestoreWindow -----
    public static readonly LocalText WindowTitle = new("기록 백업과 복원", "Back up and restore records");
    public static readonly LocalText TabBackup = new("백업 만들기", "Create backup");
    public static readonly LocalText TabRestore = new("백업에서 복원", "Restore from backup");

    // Backup step 1
    public static readonly LocalText BackupStep1Title = new("1단계 · 백업에 넣을 항목 확인", "Step 1 · Choose what to include");
    public static readonly LocalText ItemCoreName = new("썸네일 그림·태그·폴더 목록·설정 (필수)", "Thumbnail images, tags, folder list, and settings (required)");
    public static readonly LocalText ItemCoreHint = new("재생 목록, 이어 보기 위치, 원본과 만든 파일의 연결도 저장합니다. 별도 사진으로 지정한 썸네일은 표시용 이미지만 저장하므로 복원 후 다시 편집하려면 원본 사진이 필요합니다.", "Includes playlists, playback positions and links to originals. For thumbnails made from separate pictures, only the display image is saved. Keep the original picture for later edits.");
    public static readonly LocalText ItemClipsName = new("움직이는 썸네일 영상 (clip)", "Moving thumbnail clips");
    public static readonly LocalText ItemClipsHint = new("끄면 백업 파일이 작아져요. 복원한 뒤 필요할 때 다시 만들 수 있어요.", "Turn off for a smaller backup. Clips can be made again later if needed.");
    public static readonly LocalText ItemFacesName = new("얼굴 분류 기록", "Face grouping records");
    public static readonly LocalText ItemFacesHint = new("얼굴을 찾고 묶어 둔 정보예요. 다른 사람에게 줄 백업이라면 끄는 것이 좋아요.", "Face scan and grouping data. Turn off if you plan to share this backup file.");
    public static readonly LocalText EstimatedTotal = new("예상 백업 크기 (압축 전)", "Estimated backup size (uncompressed)");
    public static readonly LocalText BackupExcludedNote = new(
        "원본과 만든 파일 자체는 백업에 넣지 않아요. 앱에서만 자른 범위와 빈 곳 표시, JPG로 따로 저장한 이력, 작업 기록은 옮겨지지 않아요. 임시 파일, AI 모델, API 키와 ChatGPT 로그인 정보도 제외해요.",
        "Originals and files you created are excluded. In-app trims, gap markers, separate JPG export history and job history don't transfer. Temporary files, AI models, API keys and ChatGPT sign-in details are also excluded.");

    // Backup step 2
    public static readonly LocalText BackupStep2Title = new("2단계 · 저장 위치 고르고 시작", "Step 2 · Choose where to save and start");
    public static readonly LocalText BackupStep2Hint = new(
        "한 개의 .zip 파일로 저장해요. 외장하드나 USB, 클라우드 폴더처럼 이 컴퓨터 밖의 저장소에 두면 Windows를 새로 깔아도 그대로 복원할 수 있어요.",
        "Saves everything into a single .zip file. Keeping a copy on an external drive, USB stick, or cloud folder lets you restore even after reinstalling Windows.");
    public static readonly LocalText StartBackupButton = new("저장 위치 고르고 백업 시작", "Choose folder and start backup");
    public static readonly LocalText SaveDialogTitle = new("백업 파일 저장 위치 고르기", "Choose where to save the backup file");
    public static readonly LocalText ZipFileType = new("앨범 플레이어 백업 파일 (.zip)", "Album Player backup (.zip)");

    // Backup progress & result
    public static readonly LocalText StageSnapshot = new("기록 스냅샷을 안전하게 만드는 중…", "Creating a clean snapshot of records…");
    public static readonly LocalText StagePacking = new("백업 파일에 담는 중… {0} / {1} ({2} / {3})", "Packing backup… {0} / {1} ({2} / {3})");
    public static readonly LocalText StageVerifying = new("백업 파일을 확인하는 중…", "Verifying backup archive…");
    public static readonly LocalText BackupDoneTitle = new("백업 파일을 만들었어요", "Backup created");
    public static readonly LocalText BackupDoneDetail = new("파일 크기 {0}  ·  폴더 {1}개  ·  썸네일 {2}개  ·  태그 {3}개", "File size {0}  ·  {1} folders  ·  {2} thumbnails  ·  {3} tags");
    public static readonly LocalText OpenBackupLocation = new("백업 파일 위치 열기", "Show backup file in Explorer");
    public static readonly LocalText BackupAgain = new("다른 위치에 한 번 더 백업", "Create another backup");

    // Restore step 1
    public static readonly LocalText RestoreStep1Title = new("1단계 · 백업 파일(.zip) 고르기", "Step 1 · Choose a backup file (.zip)");
    public static readonly LocalText PickBackupButton = new("백업 파일(.zip) 고르기", "Choose backup file (.zip)");
    public static readonly LocalText PickDialogTitle = new("복원할 백업 파일 고르기", "Choose a backup file to restore");
    public static readonly LocalText NoBackupPicked = new("아직 고른 백업 파일이 없어요.", "No backup file selected yet.");
    public static readonly LocalText InspectingBackup = new("백업 파일 내용을 확인하는 중…", "Inspecting backup file…");
    public static readonly LocalText ManifestCreated = new("만든 날짜: {0}  ·  앨범 플레이어 {1}", "Created: {0}  ·  Album Player {1}");
    public static readonly LocalText ManifestIncludes = new("움직이는 썸네일 영상: {0}  ·  얼굴 기록: {1}  ·  풀었을 때 약 {2}", "Moving clips: {0}  ·  Face records: {1}  ·  Unpacked ~{2}");
    public static readonly LocalText Included = new("포함", "Included");
    public static readonly LocalText NotIncluded = new("미포함", "Not included");
    public static readonly LocalText OlderSchemaNote = new(
        "이전 버전에서 만든 백업이에요. 복원할 때 지금 버전에 맞게 자동으로 변환해요.",
        "This backup was made with an older version. It will be upgraded automatically during restore.");

    // Restore step 2
    public static readonly LocalText RestoreStep2Title = new("2단계 · 복원 방식 고르기", "Step 2 · Choose how to restore");
    public static readonly LocalText ModeMergeTitle = new("지금 기록과 합치기 (안전 기본값)", "Merge with current records (safe default)");
    public static readonly LocalText ModeMergeDesc = new(
        "지금 이 컴퓨터에 있는 폴더·썸네일·태그는 하나도 지우지 않고, 백업에만 있는 내용을 덧붙여요. 같은 백업을 두 번 합쳐도 중복되지 않아요.",
        "Keeps every folder, thumbnail, and tag currently on this PC and adds only what is missing from the backup. Merging the same backup twice creates no duplicates.");
    public static readonly LocalText OverwriteSettingsCheck = new("설정도 백업 값으로 덮어쓰기", "Also replace settings with the backup's settings");
    public static readonly LocalText OverwriteSettingsHint = new(
        "끄면 지금 화면·단축키·재생 설정은 그대로 유지돼요.",
        "Leave unchecked to keep your current screen, shortcut, and playback settings.");

    public static readonly LocalText ModeFullTitle = new("백업 시점으로 완전히 되돌리기", "Restore completely to the backup point");
    public static readonly LocalText ModeFullDesc = new(
        "새 컴퓨터로 옮겼거나 Windows를 새로 깐 뒤에 쓰기 좋아요. 지금 기록을 안전 사본 폴더에 먼저 보관한 뒤 백업 상태로 통째로 바꿔요.",
        "Best for moving to a new PC or after reinstalling Windows. Saves a copy of your current records first, then replaces them with the backup.");
    public static readonly LocalText ModeFullSafetyNote = new(
        "지금 기록은 지우지 않고 기록 폴더 안 backup-before-restore 폴더에 먼저 보관해요. 이 컴퓨터의 AI API 키와 내려받은 로컬 AI 모델은 건드리지 않아요.",
        "Your current records are moved to backup-before-restore inside the records folder before replacement. Local AI API keys and downloaded models are left untouched.");

    public static readonly LocalText StartRestoreButton = new("복원 시작", "Start restore");
    public static readonly LocalText ConfirmFullTitle = new("백업 시점으로 되돌리기", "Restore to backup point");
    public static readonly LocalText ConfirmFullLead = new("백업 시점으로 완전히 되돌릴까요?", "Replace current records with this backup?");
    public static readonly LocalText ConfirmFullBody = new(
        "지금 이 컴퓨터의 기록(폴더·썸네일·태그·설정)은 backup-before-restore 폴더에 먼저 보관한 뒤 백업 파일의 기록으로 바꿔요. 복원 준비가 끝나면 앱을 다시 켤 때 적용돼요.",
        "Your current records (folders, thumbnails, tags, settings) are saved in backup-before-restore first, then replaced by the backup when the app restarts.");
    public static readonly LocalText ConfirmFullYes = new("안전 사본 남기고 준비하기", "Keep safety copy and prepare");

    // Restore progress & result
    public static readonly LocalText StageValidating = new("백업 파일 안전성을 확인하는 중…", "Checking backup integrity…");
    public static readonly LocalText StageExtracting = new("백업 파일을 꺼내는 중… {0} / {1} ({2} / {3})", "Extracting backup… {0} / {1} ({2} / {3})");
    public static readonly LocalText StageSafetyCopy = new("지금 기록의 안전 사본을 만드는 중…", "Saving a safety copy of current records…");
    public static readonly LocalText StageMerging = new("기록을 합치는 중…", "Merging records…");
    public static readonly LocalText StageStaging = new("재시작 시 적용할 파일을 준비하는 중…", "Preparing files for restart…");

    public static readonly LocalText MergeDoneTitle = new("백업 내용을 합쳤어요", "Merged backup records");
    public static readonly LocalText MergeDoneAdded = new("새로 더해진 항목: 폴더 {0}개  ·  파일 {1}개  ·  썸네일 {2}개  ·  태그 {3}개", "Added: {0} folders  ·  {1} items  ·  {2} thumbnails  ·  {3} tags");
    public static readonly LocalText MergeDoneNothingNew = new("백업에 있는 내용이 이미 모두 들어 있어서 새로 추가된 항목은 없어요.", "Everything in this backup was already present, so no new items were added.");
    public static readonly LocalText MergeDoneSettings = new("설정도 백업 값으로 적용했어요.", "Settings were updated from the backup.");
    public static readonly LocalText MergeDoneFacesAdopted = new("이 컴퓨터에 얼굴 기록이 비어 있어서 백업의 얼굴 분류 기록도 함께 가져왔어요.", "Imported face grouping records because this PC had none.");
    public static readonly LocalText MergeDoneFacesKept = new("이 컴퓨터에 이미 얼굴 분류 기록이 있어 기존 얼굴 기록을 그대로 유지했어요.", "Kept existing face grouping records on this PC.");
    public static readonly LocalText MergeMissedCovers = new(
        "썸네일 그림 {0}개는 제자리로 옮기지 못했어요. 같은 백업 파일로 한 번 더 합치면 빠진 그림만 채워요.",
        "{0} thumbnail picture files could not be moved into place. Merging the same backup file again fills in only the missing pictures.");
    public static readonly LocalText MergeFacesFailed = new(
        "기록은 합쳤지만 얼굴 분류 기록은 가져오지 못했어요. 얼굴 분류 말고는 모두 들어왔어요.",
        "The records were merged, but the face grouping records could not be brought in. Everything else came in.");
    public static readonly LocalText SafetyCopySavedNote = new("합치기 전 기록 사본을 backup-before-restore 폴더에 보관했어요.", "A safety copy before merging was saved in backup-before-restore.");

    public static readonly LocalText FullStagedTitle = new("복원 준비를 마쳤어요", "Ready to finish restore");
    public static readonly LocalText FullStagedBody = new(
        "[지금 다시 켜기]를 누르면 앱이 잠깐 꺼졌다가 백업 시점의 기록으로 다시 열려요. 이전 기록은 기록 폴더 안 backup-before-restore 폴더에 보관돼요.",
        "Click [Restart now] to close and reopen the app with the restored records. Your previous records will be kept in backup-before-restore.");

    // Startup notices after full restore
    public static readonly LocalText StartupRestoredTitle = new("백업 시점으로 복원했어요", "Restored records from backup");
    public static readonly LocalText StartupRestoredBody = new(
        "폴더 {0}개 · 썸네일 {1}개 · 태그 {2}개를 불러왔어요. 이전 기록은 기록 폴더 안 backup-before-restore 폴더에 보관되어 있어요.",
        "Loaded {0} folders, {1} thumbnails, and {2} tags. Your previous records are kept in backup-before-restore inside the records folder.");
    public static readonly LocalText StartupRolledBackTitle = new("복원에 실패해 원래 기록으로 되돌렸어요", "Restore failed — original records kept");
    public static readonly LocalText StartupRolledBackBody = new(
        "백업 파일을 적용하는 중 문제가 생겨 원래 있던 기록을 그대로 복구했어요. 데이터는 손상되지 않았어요.",
        "A problem occurred while applying the backup, so your original records were automatically restored without data loss.");

    public static readonly LocalText UndoBlockedTitle = new("원래 기록을 제자리에 돌려놓지 못했어요", "Your original records could not be put back");
    public static readonly LocalText UndoBlockedBody = new(
        "백업 시점으로 되돌리다 문제가 생겼고, 원래 기록을 제자리로 옮기는 것도 끝내지 못했어요. 빈 기록이 새로 생기지 않도록 앱을 열지 않았어요.\n\n" +
        "원래 기록은 이 폴더에 그대로 있어요:\n{0}\n\n" +
        "컴퓨터를 다시 켠 다음 앨범 플레이어를 켜면 다시 옮겨 봐요.",
        "Something went wrong while restoring a backup, and moving your original records back did not finish either. The app did not open, so that no empty records are made in their place.\n\n" +
        "Your original records are still in this folder:\n{0}\n\n" +
        "Restart the computer, then start Album Player to try moving them back again.");

    // Friendly error messages (never raw English exceptions)
    public static readonly LocalText ErrNotZip = new(
        "올바른 .zip 백업 파일이 아니거나 파일이 손상되었어요. 앨범 플레이어에서 만든 백업 파일을 골라 주세요.",
        "This file is not a valid .zip backup or appears damaged. Choose a backup file created by Album Player.");
    public static readonly LocalText ErrUnsafeZip = new(
        "안전하지 않은 경로가 들어 있는 압축 파일이라 열지 않았어요. 앨범 플레이어에서 만든 백업 파일인지 확인해 주세요.",
        "Blocked because the archive contains an unsafe path. Make sure this backup was created by Album Player.");
    public static readonly LocalText ErrMissingManifest = new(
        "앨범 플레이어 백업 파일이 아니에요(manifest.json 또는 library.sqlite가 없어요).",
        "This is not an Album Player backup file (manifest.json or library.sqlite is missing).");
    public static readonly LocalText ErrNewerVersion = new(
        "더 새 버전의 앨범 플레이어(기록 형식 {0})에서 만든 백업이에요. 앱을 최신 버전으로 업데이트한 뒤 복원해 주세요.",
        "This backup was created by a newer version of Album Player (schema {0}). Please update the app first and try again.");
    public static readonly LocalText ErrWrongDatabase = new(
        "백업 안의 library.sqlite가 앨범 플레이어 기록 파일이 아니거나 손상되었어요.",
        "The library.sqlite inside this backup is not a valid Album Player database or is damaged.");
    public static readonly LocalText ErrDiskSpace = new(
        "{0} 드라이브의 여유 공간이 부족해요. 약 {1}가 필요하지만 지금 남은 공간은 {2}예요.",
        "Not enough free space on drive {0}. About {1} is needed, with {2} available.");
    public static readonly LocalText ErrReadOnlyRecords = new(
        "지금 열린 기록 파일이 읽기 전용 상태라 복원할 수 없어요. 앱을 최신 버전으로 업데이트해 주세요.",
        "Cannot restore while records are open read-only. Please update the app to the latest version.");
    public static readonly LocalText ErrCancelled = new("작업을 취소했어요. 기존 기록은 바뀌지 않았어요.", "Operation cancelled. Your existing records were not changed.");
    public static readonly LocalText ErrRestartFailed = new(
        "자동으로 다시 켜지 못했어요. 앱을 직접 닫았다가 다시 켜면 복원이 바로 적용돼요.",
        "Could not restart automatically. Close and open the app manually to apply the staged restore.");
}
