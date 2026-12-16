namespace AlbumPlayer.Core;

/// <summary>The folder window's words. Korean first, the way people say it; the English follows it closely.</summary>
public static class FolderTexts {
    // The album window's way to [내 컴퓨터에서 재 보기].
    public static readonly LocalText MeasureLag = new("이 영상으로 렉 재 보기", "Measure lag with this video");
    public static readonly LocalText MeasureLagAbout = new("이 영상을 7초쯤 틀어서 이 컴퓨터의 그래픽 카드가 얼마나 그리는지 재요. 결과는 설정의 ‘내 컴퓨터에서 재 보기’에 나와요.",
        "Plays this video for about 7 seconds to measure how much this computer's graphics card draws. The result shows under ‘Measure on my computer’ in the settings.");
    // The top row
    public static readonly LocalText Back = new("뒤로 (Alt+←)", "Back (Alt+←)");
    public static readonly LocalText Forward = new("앞으로 (Alt+→)", "Forward (Alt+→)");
    public static readonly LocalText Up = new("위 폴더로 (Alt+↑)", "Up to the folder above (Alt+↑)");
    public static readonly LocalText Refresh = new("새로 고침 (F5)", "Refresh (F5)");
    public static readonly LocalText Tree = new("폴더 트리 (Ctrl+T)", "Folder tree (Ctrl+T)");
    public static readonly LocalText Search = new("검색 (Ctrl+F)", "Search (Ctrl+F)");
    public static readonly LocalText SearchScopeCurrent = new("현재 폴더", "This folder");
    public static readonly LocalText SearchScopeCurrentShort = new("폴더", "Folder");
    public static readonly LocalText SearchScopeCurrentAbout = new("지금 보고 있는 폴더와 하위 폴더 안에서 찾아요.", "Search inside the current folder and its subfolders.");
    public static readonly LocalText SearchScopeAdded = new("추가한 폴더", "Added folders");
    public static readonly LocalText SearchScopeAddedMenu = new("추가한 폴더 전체", "All added folders");
    public static readonly LocalText SearchScopeAddedShort = new("등록 폴더", "Saved folders");
    public static readonly LocalText SearchScopeAddedAbout = new("[간직하기]에 추가한 모든 폴더의 기억된 목록에서 찾아요. 잠든 외장 하드는 깨우지 않아요.", "Search remembered lists of all folders added to Album Player without waking sleeping drives.");
    public static readonly LocalText SearchScopeWholePc = new("내 PC 전체", "Whole PC");
    public static readonly LocalText SearchScopeWholePcShort = new("PC", "PC");
    public static readonly LocalText SearchRemembered = new("기억한 폴더만", "Remembered folders only");
    public static readonly LocalText SearchRememberedShort = new("기억한 곳", "Remembered");
    public static readonly LocalText SearchScopeWholePcAbout = new("Everything에 등록된 사진·영상·폴더 이름을 찾아요. 응답이 없으면 기억한 폴더에서만 찾아요. #으로 시작하는 태그도 기억한 목록에서 찾아요.", "Search names of photos, videos and folders indexed by Everything. If it doesn't respond, only remembered folders are searched. Tag searches starting with # also use remembered lists.");
    public static readonly LocalText WholePcFallbackNote = new("Everything의 응답이 없어 기억한 폴더에서만 찾았어요", "Everything didn't respond. Only remembered folders were searched.");
    public static readonly LocalText WholePcSearching = new("내 PC 전체에서 찾는 중이에요…", "Searching whole PC…");
    public static readonly LocalText Format = new("형식", "Format");
    public static readonly LocalText FormatCount = new("형식 {0}", "{0} formats");
    public static readonly LocalText FormatTip = new("보여 줄 파일 형식 고르기", "Choose which file formats to show");
    public static readonly LocalText AllFormats = new("모든 형식", "All formats");
    public static readonly LocalText WithSubtitles = new("자막 있는 파일", "With subtitles");
    public static readonly LocalText NoSubtitles = new("자막 있는 영상이 없어요", "No videos with subtitles");
    public static readonly LocalText CheckingTracks = new("영상 안의 자막 확인 중…", "Checking embedded subtitles…");
    public static readonly LocalText ClearSubtitleFilter = new("자막 조건 풀기", "Clear subtitle filter");
    public static readonly LocalText SubtitleOrderTip = new(
        "여러 자막이 있으면 최근순은 가장 새 자막, 오래된순은 가장 오래된 자막을 기준으로 해요. 자막 파일의 만든 날짜를 알 수 없는 영상과 내장 자막만 있는 영상은 그 뒤에, 자막이 없는 파일은 맨 뒤에 보여요.",
        "With multiple subtitle files, the most recent or earliest creation date counts, depending on the direction. Undated or embedded-only subtitles follow. Files without subtitles come last.");
    public static readonly LocalText Photos = new("사진", "Photos");
    public static readonly LocalText Videos = new("영상", "Videos");
    public static readonly LocalText NewWindowTip = new("새 창 (Ctrl+N)", "New window (Ctrl+N)");
    public static readonly LocalText Options = new("설정 및 설명", "Settings & Guide");
    public static readonly LocalText AddressTip = new("여기를 눌러 경로를 직접 적을 수 있어요 (Ctrl+L)", "Click here to type a path (Ctrl+L)");
    public static readonly LocalText ShowAbove = new("위쪽 폴더 보기", "Show the folders above");
    public static readonly LocalText NoFoldersInside = new("안에 폴더가 없어요", "No folders inside");

    // The bottom row
    public static readonly LocalText All = new("전체", "All");
    public static readonly LocalText Covered = new("썸네일 O", "With thumbnail");
    public static readonly LocalText Uncovered = new("썸네일 X", "No thumbnail");
    public static readonly LocalText CoveredShort = new("O", "With");
    public static readonly LocalText UncoveredShort = new("X", "None");
    public static readonly LocalText Count = new("{0:N0}개", "{0:N0} items");
    public static readonly LocalText CountOf = new("{1:N0}개 중 {0:N0}개", "{0:N0} of {1:N0}");
    public static readonly LocalText SelectedCount = new("{0:N0}개 골랐어요", "{0:N0} selected");
    public static readonly LocalText SelectedShort = new("{0:N0}개", "{0:N0}");
    public static readonly LocalText Select = new("선택하기", "Select");
    public static readonly LocalText SelectTip = new(
        "켜 두면 한 번 눌러 고르고, 다시 눌러 풀어요. 끄려면 한 번 더 누르거나 Esc를 눌러요.",
        "While on, one click chooses a tile and another lets it go. Press it again or Esc to turn it off.");
    public static readonly LocalText Sort = new("정렬: {0}", "Sort: {0}");
    public static readonly LocalText SortShuffled = new("정렬: 섞음", "Sort: shuffled");
    public static readonly LocalText SortName = new("파일 이름", "Name");
    public static readonly LocalText SortModified = new("수정한 날짜", "Date modified");
    public static readonly LocalText SortSize = new("크기", "Size");
    public static readonly LocalText SortType = new("종류", "Type");
    public static readonly LocalText SortCover = new("썸네일 만든 순서", "Order thumbnails were made");
    public static readonly LocalText SortSubtitle = new("자막 만든 순서", "Subtitle creation date");
    public static readonly LocalText SortRelevance = new("관련도순", "Relevance");
    public static readonly LocalText SortRecent = new("최근 본 순서", "Recently viewed");
    /// <summary>Which end comes first, in words that fit what is sorted by (the old app's DirectionName).</summary>
    public static LocalText Direction(SortKind kind, bool descending) => kind switch {
        SortKind.Modified => descending ? NewestFirst : OldestFirst,
        SortKind.Size => descending ? LargestFirst : SmallestFirst,
        SortKind.CoverOrder => descending ? LatestCoverFirst : FirstCoverFirst,
        SortKind.SubtitleOrder => descending ? LatestSubtitleFirst : FirstSubtitleFirst,
        SortKind.Type => descending ? TypeBackward : TypeForward,
        SortKind.Relevance => descending ? RelevanceHigh : RelevanceLow,
        SortKind.RecentlyViewed => descending ? ViewedLatest : ViewedEarliest,
        _ => descending ? NameBackward : NameForward,
    };
    static readonly LocalText NewestFirst = new("최신순", "Newest first"), OldestFirst = new("오래된순", "Oldest first"),
        LargestFirst = new("큰 것부터", "Largest first"), SmallestFirst = new("작은 것부터", "Smallest first"),
        LatestCoverFirst = new("최근에 만든 썸네일부터", "Latest thumbnail first"), FirstCoverFirst = new("먼저 만든 썸네일부터", "First thumbnail first"),
        LatestSubtitleFirst = new("최근에 만든 자막부터", "Newest subtitles first"), FirstSubtitleFirst = new("오래전에 만든 자막부터", "Oldest subtitles first"),
        TypeForward = new("종류순", "Type A → Z"), TypeBackward = new("종류 역순", "Type Z → A"),
        RelevanceHigh = new("관련도 높은 순", "Most relevant"), RelevanceLow = new("관련도 낮은 순", "Least relevant"),
        ViewedLatest = new("최근에 본 것부터", "Viewed most recently first"), ViewedEarliest = new("오래전에 본 것부터", "Viewed longest ago first"),
        NameForward = new("이름순", "A → Z"), NameBackward = new("이름 역순", "Z → A");
    public static readonly LocalText Shuffle = new("섞기", "Shuffle");
    public static readonly LocalText CoverSize = new("썸네일 크기", "Thumbnail size");
    public static readonly LocalText SizeSmall = new("작은 칸", "Small tiles");
    public static readonly LocalText SizeMedium = new("보통 칸", "Medium tiles");
    public static readonly LocalText SizeLarge = new("큰 칸", "Large tiles");
    public static readonly LocalText SizeExtraLarge = new("아주 큰 칸", "Extra large tiles");
    public static readonly LocalText SizeOwn = new("직접:", "Your own:");
    public static readonly LocalText Apply = new("적용", "Apply");
    public static readonly LocalText SizeRange = new(
        "{0}~{1}px까지 돼요. 칸 너비를 이 값에 맞추고, 줄이 꽉 차게 조금씩 늘려요.",
        "From {0} to {1} px. The width a cell aims for; the cells fill the row.");
    public static readonly LocalText Jobs = new("뒤에서 하는 일", "Background work");
    public static readonly LocalText JobsMany = new("작업 {0}개", "{0} jobs"), JobsTip = new("누르면 목록이 나와요.", "Click to see the list.");
    public static readonly LocalText JobsAfterPlay = new("재생 후 진행 {0}건", "After playback ({0})");
    public static readonly LocalText JobsAfterClose = new("영상을 닫으면 진행 {0}건", "After the video is closed ({0})");
    public static readonly LocalText JobsWaiting = new("대기 중 {0}건", "{0} waiting");
    public static readonly LocalText JobsWaitingShort = new("대기 {0}", "Wait {0}");
    public static readonly LocalText JobsError = new("작업 오류 {0}건", "{0} job error(s)");
    public static readonly LocalText JobsErrorShort = new("오류 {0}", "{0} err");
    public static readonly LocalText JobsErrorTip = new("오류가 난 작업이 있어요. 누르면 대기열에서 자세한 원인을 볼 수 있어요.", "Some jobs failed. Click to see the full error in the queue.");
    public static readonly LocalText JobsRecent = new("최근 작업 {0}건", "{0} recent job(s)");
    public static readonly LocalText JobsRecentShort = new("완료 {0}", "{0} done");
    public static readonly LocalText JobsRecentTip = new("최근 끝난 작업 기록이 있어요. 누르면 대기열에서 결과를 보거나 비울 수 있어요.", "Recent finished jobs are kept here. Click to view or clear them in the queue.");
    public static readonly LocalText JobSecondsLeft = new("약 {0}초 남음", "about {0} s left"), JobMinutesLeft = new("약 {0}분 남음", "about {0} min left");
    public static readonly LocalText DoingGif = new("움짤 만드는 중", "Making GIF"), DoingClip = new("움직이는 부분 만드는 중", "Making the moving part"), DoingNewFile = new("새 파일로 저장 중", "Saving a new file"),
        DoingRemember = new("폴더 기억하는 중", "Remembering a folder"), DoingCrawl = new("사진 폴더 찾는 중", "Finding photo folders"), DoingSimilar = new("비슷한 사진 찾는 중", "Finding similar photos");
    public static readonly LocalText NewFileJob = new("‘{0}’ 새 파일로 저장", "Saving a new file of ‘{0}’");
    public static readonly LocalText QueueWord = new("대기열", "Queue"), QueueSendingTip = new("파일을 보내고 있어요. 누르면 파일 대기열이 열려요.", "Files are being sent. Click to open the file queue."),
        QueuePausedTip = new("파일 대기열을 멈춰 뒀어요. 누르면 파일 대기열이 열려요.", "The file queue is paused. Click to open the file queue.");
    public static readonly LocalText JobStop = new("멈추기", "Stop");
    public static readonly LocalText JobsClear = new("끝난 일 지우기", "Clear finished");
    public static readonly LocalText JobDone = new("끝났어요", "Done");
    public static readonly LocalText JobStopped = new("멈췄어요", "Stopped");
    public static readonly LocalText JobFailed = new("안 됐어요", "Failed");
    public static readonly LocalText JobRunning = new("하는 중이에요", "Running");
    public static readonly LocalText NoJobs = new("지금 뒤에서 하는 일이 없어요", "Nothing is running in the background right now");

    // Pages without tiles
    public static readonly LocalText Loading = new("불러오는 중이에요…", "Loading…");
    public static readonly LocalText Empty = new("이 폴더에는 사진이나 영상이 없어요", "There are no photos or videos in this folder");
    public static readonly LocalText EmptyCollection = new("여기에 보여 줄 것이 아직 없어요", "There is nothing to show here yet");
    public static readonly LocalText FoldersFolded = new("안에 폴더가 {0:N0}개 있는데, 지금은 접혀 있어요.", "There are {0:N0} folders inside, but they are folded right now."),
        ShowFolders = new("폴더 {0:N0}개 보기", "Show folders ({0:N0})"), DrivesFolded = new("드라이브가 {0:N0}개 있는데, 지금은 접혀 있어요.", "There are {0:N0} drives, but they are folded right now."),
        ShowDrives = new("드라이브 {0:N0}개 보기", "Show drives ({0:N0})");
    public static readonly LocalText NothingFound = new("‘{0}’ 검색 결과가 없어요", "Nothing found for ‘{0}’");
    public static readonly LocalText AllCovered = new("모든 파일에 썸네일이 있어요", "Every file has a thumbnail");
    public static readonly LocalText NoneCovered = new("아직 썸네일이 없어요", "No thumbnails yet");
    public static readonly LocalText PressAll = new("왼쪽 아래의 [전체]를 누르면 모두 볼 수 있어요.", "Click [All] at the bottom left to see everything.");
    public static readonly LocalText OtherFormats = new("고른 형식의 파일이 없어요", "No files of the chosen formats");
    public static readonly LocalText ShowAllFormats = new("모든 형식 보기", "Show all formats");
    public static readonly LocalText Missing = new("이 폴더를 찾을 수 없어요", "This folder can't be found");
    public static readonly LocalText MissingBody = new("이름이 바뀌었거나 다른 곳으로 옮겨졌을 수 있어요.", "It may have been renamed or moved somewhere else.");
    public static readonly LocalText NoSuchPlace = new("그 위치를 찾을 수 없어요", "Can’t find that place");
    public static readonly LocalText NoSuchPlaceBody = new("‘{0}’ 위치를 찾을 수 없어요. 주소를 확인하고 다시 입력해 주세요.", "Can’t find the location “{0}”. Check the address and type it again.");
    public static readonly LocalText NoAccess = new("이 폴더를 열 권한이 없어요", "You don't have permission to open this folder");
    public static readonly LocalText DriveGone = new("연결되지 않은 드라이브예요", "This drive is not connected");
    public static readonly LocalText DriveGoneBody = new("드라이브를 연결하면 바로 보여요.", "It shows as soon as the drive is connected.");
    public static readonly LocalText Problem = new("이 폴더를 읽지 못했어요", "This folder could not be read");
    public static readonly LocalText ProblemBody = new("무슨 일이 있었는지는 errors.txt에 적어 두었어요.", "What happened is written in errors.txt.");
    public static readonly LocalText NoFoldersAdded = new("사진과 영상을 모아 볼 폴더를 고르세요", "Choose a folder of photos and videos");
    public static readonly LocalText NoFoldersAddedBody = new(
        "고른 폴더는 [간직하기]에 추가됩니다. 파일은 원래 자리에 그대로 있습니다.",
        "The folder will appear in Album Player. Your files stay where they are.");
    public static readonly LocalText NoFoldersUncovered = new("[간직하기]에 폴더를 추가하면 여기에 모여요", "Add a folder to Album Player and its files gather here");
    public static readonly LocalText ChooseFolderToAdd = new("폴더 추가", "Add folder");
    public static readonly LocalText TurnOnRecent = new("최근 본 것 켜기", "Turn on Recently viewed");
    public static readonly LocalText ChooseSimilarFolders = new("찾을 폴더 고르기", "Choose folders to search");
    public static readonly LocalText ShowAllItems = new("전체 보기", "Show all");
    public static readonly LocalText ClearSearch = new("검색 지우기", "Clear search");
    public static readonly LocalText RefreshNow = new("새로 고침", "Refresh");

    // Adding a folder to GanJik
    public static readonly LocalText AddToGanJik = new("[간직하기]에 추가", "Add to Album Player");
    public static readonly LocalText RemoveFromGanJik = new("[간직하기]에서 제거", "Remove from Album Player");
    public static readonly LocalText AddHint = new(
        "[간직하기]에 추가하면 다음에 열 때 파일 목록을 먼저 볼 수 있어요",
        "Add this folder to see the saved file list next time it opens");
    public static readonly LocalText Added = new("‘{0}’ 폴더를 [간직하기]에 추가했어요", "Added the folder ‘{0}’ to Album Player");
    public static readonly LocalText AddedBody = new(
        "안에 있는 폴더까지 이름을 한 번 읽어 둬요. 뒤에서 하니까 그냥 써도 돼요.",
        "The names of everything inside are read once, in the background. You can carry on.");
    public static readonly LocalText Removed = new("‘{0}’ 폴더를 [간직하기]에서 제거했어요", "Removed the folder ‘{0}’ from Album Player");
    public static readonly LocalText RemovedBody = new("썸네일과 태그는 그대로 있어요.", "Its thumbnails and tags stay.");
    public static readonly LocalText CouldNotAdd = new("이 폴더는 [간직하기]에 추가하지 못했어요", "This folder could not be added to Album Player");
    public static readonly LocalText CouldNotAddBody = new(
        "드라이브가 응답하지 않거나, 똑같이 복제된 드라이브가 함께 꽂혀 있으면 추가할 수 없어요.",
        "A folder can't be added while its drive does not answer, or while a drive cloned from it is plugged in as well.");

    // The folder tree
    public static readonly LocalText HiddenArrivals = new("넣은 {0:N0}개가 형식 거르기 때문에 안 보여요", "{0:N0} added files are hidden by the type filter"),
        HiddenArrivalsBody = new("[같이 보기]를 누르면 보이게 돼요.", "Click [Show them too] and they show up."), HiddenArrivalsShow = new("같이 보기", "Show them too");
    public static readonly LocalText InTopFolder = new("맨 위 폴더에 있음", "In the top folder");
    public static readonly LocalText ScopeHere = new("하위 폴더까지 한 번에 보기", "Show subfolders too, in one page");
    public static readonly LocalText OffUncovered = new("썸네일 X 모음에서 빼기", "Leave out of No thumbnail yet");
    public static readonly LocalText OnUncovered = new("썸네일 X 모음에 다시 넣기", "Put back into No thumbnail yet");
    public static readonly LocalText OpenInNewWindow = new("새 창에서 열기", "Open in a new window");
    public static readonly LocalText HideFolder = new("숨기기", "Hide");
    public static readonly LocalText ShowHidden = new("숨긴 폴더 다시 표시 ({0})", "Show hidden folders again ({0})");
    public static readonly LocalText Pinned = new("고정한 폴더", "Pinned folders");
    public static readonly LocalText OneDrive = new("OneDrive", "OneDrive");
    public static readonly LocalText ChooseFolder = new("폴더 열기 (Ctrl+O)", "Open folder (Ctrl+O)");

    // The folders area
    public static readonly LocalText Folders = new("폴더 ({0:N0})", "Folders ({0:N0})");
    public static readonly LocalText Drives = new("드라이브 ({0:N0})", "Drives ({0:N0})");
    public static readonly LocalText FoundFolders = new("찾은 폴더 {0:N0}개 · 드라이브 {1:N0}개", "Found {0:N0} folders · {1:N0} drives");
    public static readonly LocalText FoundFoldersOneDrive = new("찾은 폴더 {0:N0}개 · 드라이브 1개", "Found {0:N0} folders · 1 drive");
    public static readonly LocalText FoundFolderOne = new("찾은 폴더 1개 · 드라이브 1개", "Found 1 folder · 1 drive");
    public static readonly LocalText GatherFound = new("찾은 폴더 모두 모아 보기", "View all found together");
    public static readonly LocalText GatherFoundShort = new("모두 모아 보기", "View all");
    public static readonly LocalText GatherFoundTip = new(
        "찾은 폴더와 그 안의 하위폴더 파일을 한 화면에 모아 봐요. 주소창의 [이 조합 저장]으로 트리에 저장해 둘 수도 있어요.",
        "Opens the files of all found folders (and their subfolders) on one page. You can also save them to the tree with [Save this set] in the address bar.");
    public static readonly LocalText OfflineFolder = new("연결 안 됨 · 꽂으면 열려요", "Not connected · plug in to open");
    public static readonly LocalText OfflineFolderTitle = new("‘{0}’ 하드가 연결되어 있지 않아요", "‘{0}’ is not connected");
    public static readonly LocalText OfflineFolderBody = new("하드를 꽂으면 바로 열 수 있어요.", "Plug in the drive to open this folder.");
    public static readonly LocalText GatherAllOffline = new("찾은 폴더가 모두 연결 안 된 하드에 있어요", "All found folders are on unplugged drives");
    public static readonly LocalText GatherAllOfflineBody = new("하드를 꽂은 뒤 다시 눌러 주세요.", "Plug in a drive and try again.");
    public static readonly LocalText GatherSkippedOffline = new("연결 안 된 하드의 폴더 {0:N0}개는 빼고 열었어요", "Opened without {0:N0} folders on unplugged drives");
    public static readonly LocalText GatherSkippedOfflineBody = new("{0}: 하드를 꽂으면 함께 볼 수 있어요.", "{0}: plug in the drive to include them.");
    // Choosing many with the right button: it is not the usual way, so it is told of until it was used a few times.
    public static readonly LocalText RangeTip = new("여러 개를 한 번에 선택하려면", "To select many at once"),
        RangeTipBody = new("마우스 오른쪽 버튼을 누른 채 썸네일 위로 끌어 보세요. 사각형에 닿은 썸네일이 모두 선택돼요. (빈 곳에서 시작하면 왼쪽 버튼으로도 돼요.)",
            "Hold the right mouse button and drag over the thumbnails. Every thumbnail the rectangle touches is selected. (Starting from an empty spot, the left button works too.)"),
        RangeInstead = new("범위 선택은 오른쪽 버튼으로 해요", "To choose a range, use the right button"),
        RangeInsteadBody = new("마우스 오른쪽 버튼을 누른 채 썸네일 위로 끌어 보세요. 왼쪽 버튼으로 끌면 파일이 옮겨져요.", "Hold the right mouse button and drag over the thumbnails. Dragging with the left button moves the files."),
        RangeCorner = new("오른쪽 버튼을 누른 채 끌면 여러 개가 선택돼요", "Hold the right button and drag to select many"),
        RangeLine = new("여러 개 선택: 오른쪽 버튼을 누른 채 끌기", "Select many: hold the right button and drag");
    public static readonly LocalText FoldersLine = new("폴더", "Folders"), FoldersAbove = new("폴더를 사진 위에", "Folders above the photos"), FoldersUnder = new("폴더를 사진 아래에", "Folders below the photos");
    public static readonly LocalText View = new("보기", "View");
    public static readonly LocalText ViewTip = new("폴더가 보이는 모양 바꾸기", "Change how the folders look");
    public static readonly LocalText ViewExtraLarge = new("아주 큰 아이콘", "Extra large icons");
    public static readonly LocalText ViewLarge = new("큰 아이콘", "Large icons");
    public static readonly LocalText ViewMedium = new("보통 아이콘", "Medium icons");
    public static readonly LocalText ViewSmall = new("작은 아이콘", "Small icons");
    public static readonly LocalText ViewList = new("목록", "List");
    public static readonly LocalText ViewDetails = new("자세히", "Details");
    public static readonly LocalText ViewTiles = new("타일", "Tiles");
    public static readonly LocalText ViewContent = new("내용", "Content");
    public static readonly LocalText ColumnName = new("이름", "Name");
    public static readonly LocalText ColumnModified = new("수정한 날짜", "Date modified");
    public static readonly LocalText FileFolder = new("파일 폴더", "File folder");
    public static readonly LocalText Drive = new("드라이브", "Drive");

    // Right-click menus
    public static readonly LocalText Open = new("열기", "Open");
    public static readonly LocalText Details = new("정보 보기", "Details");
    public static readonly LocalText OpenItsFolder = new("이 파일이 있는 폴더 열기", "Open the folder this file is in");
    public static readonly LocalText SelectAll = new("모두 선택 (Ctrl+A)", "Select all (Ctrl+A)");
    public static readonly LocalText MoreLoading = new("불러오는 중…", "Loading…");
    public static readonly LocalText ExplorerMenuSubmenu = new("Windows 탐색기 메뉴", "Windows Explorer menu");
    public static readonly LocalText MoreEmpty = new("표시할 항목 없음", "No items");

    // The details window
    public static readonly LocalText DetailsTitle = new("정보", "Details");
    public static readonly LocalText Location = new("위치", "Location");
    public static readonly LocalText FileType = new("파일 형식", "File type");
    public static readonly LocalText SizeOnDisk = new("크기", "Size");
    public static readonly LocalText Resolution = new("해상도", "Resolution");
    public static readonly LocalText Length = new("길이", "Length");
    public static readonly LocalText Modified = new("수정한 날짜", "Date modified");
    public static readonly LocalText Covers = new("썸네일 수", "Thumbnails");
    public static readonly LocalText OriginalGone = new("원본 파일을 찾을 수 없어요", "The original file is unavailable");
    public static readonly LocalText DriveLocked = new("BitLocker로 잠긴 하드예요", "This drive is locked with BitLocker");
    public static readonly LocalText DriveLockedBody = new(
        "Windows 잠금 해제 창에서 암호를 넣어 잠금을 풀어 주세요. 잠금을 푼 뒤 F5를 누르면 파일이 보여요.\n앨범 플레이어는 비밀번호를 묻거나 저장하지 않아요.",
        "Enter your password in the Windows unlock window, then press F5 to see your files.\nAlbum Player never asks for or stores passwords.");
    public static readonly LocalText OpenBitLockerUnlock = new("Windows 잠금 해제 창 열기", "Open Windows unlock window");

    // Choosing a folder
    public static readonly LocalText PickerTitle = new("폴더 고르기", "Choose a folder");
    public static readonly LocalText PickThis = new("이 폴더 고르기", "Choose this folder");
    public static readonly LocalText Cancel = new("취소", "Cancel");

    // What is not here yet

    // The "no cover yet" collection looking through the whole computer
    public static readonly LocalText RangeAdded = new("추가한 폴더만", "Added folders only");
    public static readonly LocalText RangeComputer = new("컴퓨터 전체 · 폴더 {0:N0}개", "Whole computer · {0:N0} folders");
    public static readonly LocalText RangeComputerPlain = new("컴퓨터 전체", "Whole computer");
    public static readonly LocalText RangeNote = new(
        "[컴퓨터 전체]를 고르면 설정에서 허용한 드라이브에서 썸네일이 없는 사진과 영상을 찾아요. Everything이 응답하지 않으면 폴더를 직접 훑어요. 이때 렉이 걸릴 수 있어요. [멈추기]로 중단할 수 있어요.",
        "Whole computer looks for photos and videos without thumbnails on drives allowed in Settings. If Everything doesn't respond, the app scans folders directly. This may slow your PC. Select Stop to end the scan.");
    public static readonly LocalText RangeShort = new("범위", "Range");
    public static readonly LocalText Crawling = new("훑는 중이에요. 폴더 {0:N0}개를 봤고, 사진이 있는 폴더는 {1:N0}개예요.", "Looking. {0:N0} folders seen, {1:N0} of them with photos.");
    public static readonly LocalText CrawlDone = new("사진이 있는 폴더 {0:N0}개를 찾았어요.", "Found {0:N0} folders with photos.");
    public static readonly LocalText CrawlFromEverything = new("Everything이 알려 준 목록이에요.", "This list came from Everything.");
    public static readonly LocalText CrawlStop = new("멈추기", "Stop");
    public static readonly LocalText CrawlAgain = new("다시 확인", "Check again");
    public static readonly LocalText CrawlJob = new("컴퓨터 전체에서 사진 있는 폴더 찾기", "Finding folders with photos on the whole computer");
    public static readonly LocalText MoreSettings = new("자세한 설정…", "More settings…");
}

/// <summary>"특정폴더만 모아 보기": the words of choosing folders to show together and of the named sets.</summary>
public static class TogetherTexts {
    public static readonly LocalText Add = new("이 폴더도 함께 보기", "Show this folder here too");
    public static readonly LocalText TakeOut = new("함께 보기에서 빼기", "Take it out of this view");
    /// <summary>Beside the two above, lightly: the same with the mouse and a key.</summary>
    public static readonly LocalText CtrlClick = new("Ctrl+클릭", "Ctrl+click");
    public static readonly LocalText TakeOutOne = new("‘{0}’ 빼기", "Take out ‘{0}’");
    public static readonly LocalText Save = new("이 조합 저장", "Save this set");
    public static readonly LocalText SaveTip = new("지금 모아 본 폴더들에 이름을 붙여 트리에 넣어요. 누르면 다시 이 폴더들로 열려요.",
        "Names the folders shown together now and puts them in the tree. Clicking it opens these folders again.");
    public static readonly LocalText NameTitle = new("이 조합의 이름", "A name for this set");
    public static readonly LocalText RenameTitle = new("조합의 새 이름", "A new name for the set");
    public static readonly LocalText NameNote = new("트리의 [간직하기] 아래에 생겨요. 나중에 지워도 폴더와 파일은 그대로예요.",
        "It goes into the tree under [Album Player]. Deleting it later leaves the folders and files as they are.");
    public static readonly LocalText SaveButton = new("저장", "Save");
    public static readonly LocalText Cancel = new("취소", "Cancel");
    public static readonly LocalText Saved = new("‘{0}’ 조합을 트리에 넣었어요", "Put the set ‘{0}’ in the tree");
    public static readonly LocalText NotSaved = new("이 조합은 저장할 수 없어요", "This set can’t be saved");
    public static readonly LocalText NotSavedBody = new("폴더 가운데 하나가 아직 알지 못하는 하드에 있어요. 그 하드의 폴더를 [간직하기]에 추가한 뒤 다시 해 보세요.",
        "One of the folders is on a drive the app doesn’t know yet. Add a folder of that drive to Album Player and try again.");
    public static readonly LocalText Rename = new("이름 바꾸기", "Rename");
    public static readonly LocalText Delete = new("조합 지우기 (폴더와 파일은 그대로)", "Delete the set (folders and files stay)");
    public static readonly LocalText Deleted = new("‘{0}’ 조합을 지웠어요", "Deleted the set ‘{0}’");
    public static readonly LocalText DeletedBody = new("트리에서 빠지기만 했어요. 폴더와 파일은 그대로예요.", "It only left the tree. The folders and files are as they were.");
    public static readonly LocalText Undo = new("되돌리기", "Undo");
    public static readonly LocalText SomeLeft = new("조합 속 폴더 {0}개를 빼고 보여 줘요", "Showing the set without {0} of its folders");
    public static readonly LocalText LeftBody = new("{0}: 하드가 빠졌거나 폴더가 없어졌어요.", "{0}: the drive is unplugged or the folder is gone.");
    public static readonly LocalText NoneLeft = new("이 조합의 폴더를 하나도 찾을 수 없어요", "None of this set’s folders can be found");
    public static readonly LocalText Gone = new("‘{0}’ 폴더가 없어져서 함께 보기에서 뺐어요", "‘{0}’ is gone, so it left this view");

    // The ways in that can be seen: at the end of the address bar of a folder of the app's own, and beside the names
    // while folders are shown together. Narrow (half a screen) they are the sign alone, and the tip says it.
    public static readonly LocalText Join = new("＋ 함께 보기", "＋ View together");
    public static readonly LocalText JoinShort = new("＋", "＋");
    public static readonly LocalText JoinTip = new("[간직하기]에 추가한 다른 폴더의 파일도 이 화면에 모아 봐요. 트리에서 폴더를 Ctrl+클릭해도 돼요.",
        "Shows the files of another folder added to Album Player here too. Ctrl+click a folder in the tree does the same.");
    public static readonly LocalText MoreTip = new("함께 볼 폴더를 더하거나 빼요", "Add a folder to this view, or take one out");
    public static readonly LocalText ListTitle = new("함께 볼 폴더", "Folders to view together");
    public static readonly LocalText ListNote = new("목록에 없는 폴더는 트리에서 Ctrl+클릭해요", "For a folder not listed, Ctrl+click it in the tree");
    public static readonly LocalText ListNone = new("[간직하기]에 추가한 다른 폴더가 없어요", "No other folder is added to Album Player");
    public static readonly LocalText Deep = new("하위 폴더 포함", "With subfolders");
    public static readonly LocalText DeepShort = new("하위", "Sub");
    public static readonly LocalText DeepTip = new("켜면 고른 폴더 안의 하위 폴더에 있는 파일도 함께 보여요. 새로 모을 때 켤지는 설정에서 정해요.",
        "On: the files in the chosen folders' subfolders show too. Whether it starts on is set in Settings.");
}
