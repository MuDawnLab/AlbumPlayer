using System.Globalization;

namespace GanJik.Core;

/// <summary>The words about drives: how much room is left, taking one out, how fast it is connected.</summary>
public static class DriveTexts {
    public static readonly LocalText Room = new("{0} 남음 · 전체 {1}", "{0} left · {1} in all");
    public static readonly LocalText SeenOn = new("{0}에 본 용량", "as of {0}");
    public static readonly LocalText LocalDisk = new("로컬 디스크", "Local Disk");
    public static readonly LocalText NetworkFolders = new("네트워크 폴더", "Network folders");
    public static readonly LocalText AwayDrive = new("빠진 드라이브", "Unplugged drive");

    // Taking a drive out
    public static readonly LocalText Eject = new("꺼내기", "Eject");
    public static readonly LocalText EjectTogether = new("꺼내기 ({0} 함께)", "Eject ({0} together)");
    public static readonly LocalText EjectAll = new("모두 꺼내기", "Eject all");
    public static readonly LocalText EjectList = new("외장하드 꺼내기", "Eject drives");
    public static readonly LocalText EjectListMenu = new("외장하드 꺼내기 목록…", "Eject drives…");
    public static readonly LocalText Together = new("{0} 드라이브가 함께 빠져요", "{0} go out together");
    public static readonly LocalText NothingToEject = new("꺼낼 수 있는 드라이브가 없어요", "There is no drive to eject");
    public static readonly LocalText Ejecting = new("꺼내는 중이에요…", "Ejecting…");
    public static readonly LocalText Ejected = new("이제 뽑아도 돼요", "You can unplug it now");
    public static readonly LocalText EjectedNamed = new("{0} · 이제 뽑아도 돼요", "{0} · you can unplug it now");
    public static readonly LocalText NotEjected = new("꺼내지 못했어요", "It could not be ejected");
    public static readonly LocalText EjectSending = new("이 하드의 파일을 복사하거나 옮기는 중이에요. 끝나면 꺼내 주세요.", "Files of this drive are being copied or moved. Eject it when that is done.");
    public static readonly LocalText EjectMaking = new("이 하드의 파일로 썸네일이나 움짤을 만들고 있어요. 다 만들거나 만들기를 닫으면 꺼낼 수 있어요.", "A thumbnail or a moving picture is being made from a file of this drive. It can be ejected once that is done or closed.");
    public static readonly LocalText EjectSimilar = new("비슷한 사진을 찾거나 비교하는 중이에요. 끝나면 꺼내 주세요.", "Similar photos are being found or compared. Eject it when that is done.");
    public static readonly LocalText EjectScanning = new("컴퓨터 전체에서 사진 있는 폴더를 찾는 중이에요. 끝나거나 멈추면 꺼낼 수 있어요.", "The whole computer is being looked through for photos. It can be ejected when that is done or stopped.");
    public static readonly LocalText EjectSubtitle = new("고친 자막이 아직 저장되지 않았어요. 자막을 저장하고 꺼내 주세요.", "A changed subtitle is not saved yet. Save it, then eject.");
    public static readonly LocalText EjectReading = new("이 하드를 읽는 일이 아직 끝나지 않았어요. 잠시 뒤에 꺼내 주세요.", "Reading this drive is not done yet. Eject it in a moment.");
    public static readonly LocalText EjectInUse = new("다른 프로그램이 이 하드의 파일을 쓰고 있어요. 그 프로그램을 닫고 다시 꺼내 주세요.", "Another program is using files on this drive. Close it and eject again.");
    public static readonly LocalText EjectNoRights = new("Windows가 꺼내기를 허락하지 않았어요.", "Windows did not allow it.");
    public static readonly LocalText EjectRefused = new("Windows가 지금은 꺼낼 수 없다고 해요.", "Windows says it can't be ejected now.");
    public static readonly LocalText EjectChanged = new("드라이브 연결이 바뀌었어요. 목록을 확인하고 다시 꺼내 주세요.", "The drive's connection has changed. Look at the list and eject again.");

    // Eject blocked: finding and safely closing blockers
    public static readonly LocalText FindBlockers = new("잡고 있는 프로그램 찾기…", "Find what's using it…");
    public static readonly LocalText BlockedTitle = new("외장하드 꺼내기 방해 항목", "What's blocking eject");
    public static readonly LocalText BlockedHeadingFound = new("{0}를 잡고 있는 항목을 찾았어요", "Found items using {0}");
    public static readonly LocalText BlockedHeadingScanning = new("{0}를 잡고 있는 항목을 찾는 중이에요…", "Looking for items using {0}…");
    public static readonly LocalText BlockedHeadingNone = new("{0}를 잡고 있는 프로그램을 찾지 못했어요", "No specific program was found for {0}");
    public static readonly LocalText BlockedNoneBody = new(
        "Windows가 이름을 알려 주지 않은 백그라운드 작업(검색 인덱싱·백신·네트워크 공유 등)이 잡고 있을 수 있어요. [다시 찾기]를 누르거나 [공유 연결 끊기 (관리자)]를 시도해 보세요.",
        "A background task that Windows did not name (such as search indexing, antivirus, or a network share) may be using it. Try [Refresh] or [Disconnect shares (Admin)].");
    public static readonly LocalText BlockerExplorer = new("Windows 탐색기", "File Explorer");
    public static readonly LocalText BlockerExplorerClose = new("이 창 닫기", "Close this window");
    public static readonly LocalText BlockerProcessLine = new("{0} (PID {1})", "{0} (PID {1})");
    public static readonly LocalText BlockerClose = new("닫기", "Close");
    public static readonly LocalText BlockerForceKill = new("강제 종료", "Force close");
    public static readonly LocalText BlockerNetworkTitle = new("네트워크 공유 (다른 PC에서 연결 중)", "Network share (connected from another PC)");
    public static readonly LocalText BlockerNetworkHint = new("다른 PC가 네트워크 공유로 연결 중일 수 있어요.", "Another PC may be connected over a network share.");
    public static readonly LocalText BlockerNetworkShareName = new("공유 이름: {0}", "Share: {0}");
    public static readonly LocalText BlockerNetworkOpenFiles = new("열린 파일 {0}개 · {1}", "{0} open files · {1}");
    public static readonly LocalText BlockerDisconnectShare = new("공유 연결 끊기 (관리자)", "Disconnect shares (Admin)");
    public static readonly LocalText BlockerDisconnectShareAnyway = new("그래도 끊기 (관리자)", "Disconnect anyway (Admin)");
    public static readonly LocalText BlockerShareWarn = new(
        "공유를 끊으면 다른 컴퓨터에서 이 드라이브의 파일을 열어 둔 프로그램이 저장하지 않은 내용을 잃을 수 있어요. 그 컴퓨터에서 먼저 저장하고 닫은 뒤 끊는 게 안전해요.",
        "Disconnecting closes files that another PC has open on this drive, and any unsaved changes there may be lost. It is safer to save and close them on that PC first.");
    public static readonly LocalText BlockerSystemTitle = new("보호된 시스템 항목 · {0} (PID {1})", "Protected system item · {0} (PID {1})");
    public static readonly LocalText BlockerSystemNote = new("Windows 핵심 프로그램이라 안전을 위해 여기서 닫지 않아요.", "Protected Windows system component; cannot be closed here.");
    public static readonly LocalText BlockerStatusClosing = new("닫는 중…", "Closing…");
    public static readonly LocalText BlockerStatusClosed = new("닫았어요", "Closed");
    public static readonly LocalText BlockerStatusStillRunning = new("바로 닫히지 않았어요. 저장하지 않은 작업이 없는지 확인한 뒤 [강제 종료]를 눌러 주세요.", "Did not close right away. Make sure nothing is unsaved, then click [Force close].");
    public static readonly LocalText BlockerStatusDenied = new("권한이 없어 닫지 못했어요. 해당 프로그램에서 직접 닫아 주세요.", "Permission denied. Please close it directly.");
    public static readonly LocalText BlockerStatusFailed = new("닫지 못했어요.", "Could not close it.");
    public static readonly LocalText BlockerShareDisconnected = new("네트워크 공유 연결을 끊었어요. 이제 다시 꺼내 보세요.", "Disconnected network shares. Try ejecting again.");
    public static readonly LocalText BlockerShareCancelled = new("관리자 권한 요청을 취소했어요.", "Administrator permission request was cancelled.");
    public static readonly LocalText BlockerShareFailed = new("공유 연결을 끊지 못했어요.", "Could not disconnect network shares.");
    public static readonly LocalText BlockerRefresh = new("다시 찾기", "Refresh");
    public static readonly LocalText BlockerRetryEject = new("다시 안전하게 꺼내기", "Try ejecting again");
    public static readonly LocalText BlockerRetryEjecting = new("꺼내는 중…", "Ejecting…");

    // Blinking a drive's activity light
    public static readonly LocalText Blink = new("깜빡이기", "Blink");
    public static readonly LocalText BlinkStop = new("멈추기", "Stop");
    public static readonly LocalText BlinkTip = new(
        "이 하드를 짧게 읽었다 쉬었다 해서 불빛을 깜빡여요. 잠든 하드는 깨어나고, 불빛이 없거나 전원 불만 있는 하드는 안 보일 수 있어요. 파일에는 아무것도 쓰지 않아요.",
        "Reads this drive in short bursts to blink its light. A sleeping drive will wake up, and a drive without an activity light won't blink. Nothing is written.");
    public static readonly LocalText Blinking = new(
        "불빛을 깜빡이고 있어요… (불이 없거나 전원 불만 있는 하드는 안 보일 수 있어요)",
        "Blinking the drive light… (a drive without an activity light won't show it)");
    public static readonly LocalText BlinkBusySending = new(
        "이 하드의 파일을 옮기거나 복사하는 중이라 깜빡이지 않았어요.",
        "Didn't blink: files on this drive are being moved or copied.");
    public static readonly LocalText BlinkBusyPlaying = new(
        "이 하드의 영상을 재생하는 중이라 깜빡이지 않았어요.",
        "Didn't blink: a video on this drive is playing.");
    public static readonly LocalText BlinkNoFile = new(
        "읽을 파일이 없어 불빛을 깜빡이지 못했어요.",
        "Could not blink: no readable file was found on this drive.");

    // How fast a drive is connected
    public static readonly LocalText Fast = new("빠르게 연결됨", "Connected fast");
    public static readonly LocalText Slow = new("느리게 연결됨", "Connected slowly");
    public static readonly LocalText SlowTip = new("누르면 빠르게 만드는 방법을 하나씩 알려 줘요", "Press to be told what to try, one thing at a time");
    public static readonly LocalText TryPort = new("먼저 [꺼내기]를 누르고, 다른 USB 구멍에 꽂아 보세요. 꽂으면 여기에 결과가 바로 나와요.", "First press [Eject], then plug it into another USB port. The result shows here at once.");
    public static readonly LocalText TryCable = new("아직 느려요. 이번에는 다른 케이블로 꽂아 보세요.", "Still slow. Now try another cable.");
    public static readonly LocalText TryNoHub = new("아직 느려요. 허브를 쓰고 있으면 허브 없이 컴퓨터에 바로 꽂아 보세요.", "Still slow. If it is on a hub, plug it straight into the computer.");
    public static readonly LocalText TriedAll = new("구멍, 케이블, 허브를 다 바꿔도 느려요. 하드나 컴퓨터 쪽 문제일 수 있어요.", "It is slow with another port, cable and without a hub. The drive or the computer may be the reason.");
    public static readonly LocalText WasPort = new("빠르게 연결됐어요. 앞서 꽂았던 구멍이 느렸던 것 같아요.", "It is connected fast now. The port it was in before seems to have been the reason.");
    public static readonly LocalText WasCable = new("빠르게 연결됐어요. 앞서 쓴 케이블이 느렸던 것 같아요.", "It is connected fast now. The cable used before seems to have been the reason.");
    public static readonly LocalText WasHub = new("빠르게 연결됐어요. 허브가 느렸던 것 같아요.", "It is connected fast now. The hub seems to have been the reason.");
    public static readonly LocalText NowFast = new("빠르게 연결됐어요.", "It is connected fast now.");
    public static readonly LocalText StillSlow = new("해 봤는데 느려요", "Tried it, still slow");
    public static readonly LocalText CloseGuide = new("닫기", "Close");

    // Drive locking guide (VeraCrypt / BitLocker)
    public static readonly LocalText LockDriveGuide = new("이 하드 잠그는 방법", "How to lock this drive");
    public static readonly LocalText LockDriveGuideAbout = new(
        "VeraCrypt(무료)나 Windows BitLocker로 외장하드를 잠그고 여는 방법을 안내해요. 비밀번호는 앱에 입력하거나 저장하지 않아요.",
        "Shows how to lock and unlock an external drive with VeraCrypt (free) or Windows BitLocker. Passwords are never entered or stored in this app.");

    /// <summary>"3.64TB", "812GB", "4.5GB", "320MB": short, for a narrow column.</summary>
    public static string Size(long bytes) {
        const double GB = 1073741824.0, TB = GB * 1024;
        var culture = CultureInfo.InvariantCulture;
        if (bytes >= TB) return (bytes / TB).ToString("0.##", culture) + "TB";
        if (bytes >= GB * 100) return Math.Floor(bytes / GB).ToString("0", culture) + "GB";
        if (bytes >= GB) return (Math.Floor(bytes / GB * 10) / 10).ToString("0.#", culture) + "GB";
        return Math.Floor(bytes / 1048576.0).ToString("0", culture) + "MB";
    }

    /// <summary>"51.8GB / 931GB", "163GB / 4.55TB": what is left and the whole size, each with its unit ("402 / 931GB"
    /// beside "812GB / 1.82TB" read as two ways of writing; LoveMyShelf never showed a drive's room).</summary>
    public static string Room2(long free, long total) => Size(free) + " / " + Size(total);

    /// <summary>What a drive is called, as File Explorer writes it: "WD (H:)".</summary>
    public static string Name(string label, string letter) =>
        (label.Length > 0 ? label : LocalDisk.Now) + (letter.Length > 0 ? " (" + letter + ":)" : "");

    /// <summary>
    /// The drive a file or folder is on, named as the folder tree names it: "External (E:)", "로컬 디스크 (C:)" for one without
    /// a name, "네트워크 폴더" for a network path, the name an unplugged drive had (or "빠진 드라이브"), and the bare letter ("Z:")
    /// for a letter that is no disk of its own (a network letter, a substituted one). Only from what the app already knows
    /// about the drives: no drive is asked (196).
    /// </summary>
    public static string OfPath(string path, IReadOnlyList<MountedVolume> drives, VolumeTable volumes) {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return NetworkFolders.Now;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return NetworkFolders.Now;
        if (path.Length < 2 || path[1] != ':' || !char.IsAsciiLetter(path[0])) return "";
        string letter = char.ToUpperInvariant(path[0]).ToString();
        foreach (var drive in drives)
            if (string.Equals(drive.Letter, letter, StringComparison.OrdinalIgnoreCase)) return Name(drive.Label, letter);
        // (Before the drives have answered, the table takes each known one to be where it was last seen.)
        foreach (var (_, drive) in volumes.PluggedIn)
            if (string.Equals(drive.Letter, letter, StringComparison.OrdinalIgnoreCase)) return Name(drive.Label, letter);
        // A drive unplugged since: the name it had, as the tree's heading for it says.
        VolumeRecord? away = null;
        foreach (var record in volumes.Known)
            if (string.Equals(record.LastLetter, letter, StringComparison.OrdinalIgnoreCase) && !volumes.IsPluggedIn(record.Id) && (away == null || record.LastSeenUtc > away.LastSeenUtc))
                away = record;
        if (away != null) return away.Label.Length > 0 ? away.Label : AwayDrive.Now;
        return letter + ":";
    }
}
