namespace GanJik.Core;

/// <summary>What one choice of a setting does to how smoothly things move: playing, scrolling, opening a window. Told
/// by following the value to where it is used, to the end, never by a number someone made up: nothing more is done →
/// <see cref="None"/>; more is done only while something is made, and it rests while a video plays or nothing waits
/// for it → <see cref="Making"/>; more is done while things move, and how much is not plain from the code → <see
/// cref="MayLag"/>, with when. Each non-none mark also carries a plain, concrete reason (<see cref="Why"/>) shown in
/// its tooltip (200 &amp).</summary>
public enum LagKind { None, Making, MayLag, Note }

/// <summary>Which way a number weighs more.</summary>
public enum Heavier { Neither, Bigger, Smaller }

/// <summary>The mark of a choice: its kind, for <see cref="LagKind.Making"/> what is being done (null for general file/thumbnail making
/// that runs in the saved queue), for <see cref="LagKind.MayLag"/> when and why in plain concrete words, and for both a detailed
/// reason (<see cref="Why"/>) shown on hover.</summary>
public sealed record Lag(LagKind Kind, LocalText? When = null, LocalText? Why = null) {
    public static readonly Lag None = new(LagKind.None);
    public static Lag Making(LocalText? doing = null, LocalText? why = null) => new(LagKind.Making, doing, why);
    public static Lag May(LocalText when, LocalText? why = null) => new(LagKind.MayLag, when, why);
    /// <summary>Not about lag at all: what the person would rather know of this choice, said in the mark's place (a choice
    /// that sends an original to the Recycle Bin says it can be put back).</summary>
    public static Lag Saying(LocalText words) => new(LagKind.Note, words);

    /// <summary>The mark in words: "렉 없음", making-only queue notice, or "렉이 걸리는 경우 이것 때문일 수 있어요: …".</summary>
    public string Words => In(L.Current);

    /// <summary>The same in one language whatever the screen's is (the guide for a person's own AI is written in either).</summary>
    public string In(bool korean) => In(korean ? AppLanguage.Korean : AppLanguage.English);

    public string In(AppLanguage language) {
        static string Of(LocalText text, AppLanguage lang) => text.In(lang);
        return Kind switch {
            LagKind.None => Of(LagTexts.None, language),
            LagKind.Note => Of(When ?? LagTexts.None, language),
            LagKind.Making => When == null
                ? Of(LagTexts.MakingQueue, language)
                : string.Format(L.CultureOf(language), Of(LagTexts.Making, language), Of(When, language)),
            _ => string.Format(L.CultureOf(language), Of(LagTexts.May, language), When == null ? "" : Of(When, language)),
        };
    }

    /// <summary>The same with which way a number weighs more.</summary>
    public string WordsWith(Heavier heavier) => WordsWith(heavier, L.Current);

    // (187 &: a number that only makes something take longer says so, not that it may lag.)
    public string WordsWith(Heavier heavier, bool korean) => WordsWith(heavier, korean ? AppLanguage.Korean : AppLanguage.English);

    public string WordsWith(Heavier heavier, AppLanguage language) {
        if (Kind is LagKind.None or LagKind.Note || heavier == Heavier.Neither) return In(language);
        LocalText way = Kind == LagKind.Making ? heavier == Heavier.Bigger ? LagTexts.BiggerLonger : LagTexts.SmallerLonger
            : heavier == Heavier.Bigger ? LagTexts.Bigger : LagTexts.Smaller;
        return In(language) + LagTexts.Then.In(language) + way.In(language);
    }

    /// <summary>The detailed reason shown in the tooltip on hover (null for <see cref="LagKind.None"/> and <see cref="LagKind.Note"/>).</summary>
    public string? Tip(Heavier heavier) => Tip(heavier, L.Current);

    public string? Tip(Heavier heavier, bool korean) => Tip(heavier, korean ? AppLanguage.Korean : AppLanguage.English);

    public string? Tip(Heavier heavier, AppLanguage language) {
        if (Kind is LagKind.None or LagKind.Note) return null;
        string? baseTip = Why?.In(language);
        if (heavier == Heavier.Neither) return baseTip;
        LocalText way = Kind == LagKind.Making
            ? (heavier == Heavier.Bigger ? LagTexts.BiggerLongerWhy : LagTexts.SmallerLongerWhy)
            : (heavier == Heavier.Bigger ? LagTexts.BiggerWhy : LagTexts.SmallerWhy);
        string wayText = way.In(language);
        return string.IsNullOrEmpty(baseTip) ? wayText : baseTip + " " + wayText;
    }
}

public static class LagTexts {
    public static readonly LocalText None = new("렉 없음", "No lag");
    public static readonly LocalText NoMarkMeansNoLag = new(
        "별도 안내가 없는 설정은 영상 재생이나 화면 속도에 렉을 주지 않아요.",
        "Settings without a lag note do not slow down video playback or scrolling.");
    public static readonly LocalText MakingQueue = new(
        "영상을 볼 때 렉이 아니라 만드는 동안만 부담이 생겨요. 이 경우에도 작업이 대기열에 쌓여 저장되므로 컴퓨터를 사용하지 않을 때 얼마든지 할 수 있어요.",
        "This only adds work while making, not while watching. Jobs are saved in the queue, so you can let them run anytime you are not using the computer.");
    public static readonly LocalText Making = new(
        "{0} 때만 시간이 더 걸려요. 영상을 보거나 화면을 움직일 때는 렉이 없어요.",
        "Takes longer only while {0}. Video playback and scrolling stay smooth.");
    public static readonly LocalText Make = new("만들", "making");
    public static readonly LocalText May = new(
        "렉이 걸리는 경우 이것 때문일 수 있어요: {0}",
        "If it lags, this may be why: {0}");
    public static readonly LocalText Then = new(" ", " ");
    public static readonly LocalText Bigger = new(
        "값이 클수록 한 번에 처리할 양이 늘어나서 렉이 더 잘 느껴질 수 있어요.",
        "The bigger the value, the more work is done at once and the more noticeable lag can be.");
    public static readonly LocalText Smaller = new(
        "값이 작을수록 더 자주 일하거나 미리 준비하는 여유가 줄어들어 렉이 더 잘 느껴질 수 있어요.",
        "The smaller the value, the more often it works or the less room it keeps ahead, so lag can be more noticeable.");
    public static readonly LocalText BiggerLonger = new(
        "값이 클수록 처리할 양이 늘어 만드는 데 시간이 더 걸려요.",
        "The bigger the value, the more work there is and the longer making takes.");
    public static readonly LocalText SmallerLonger = new(
        "값이 작을수록 다시 만들거나 더 자주 처리해 시간이 더 걸려요.",
        "The smaller the value, the more work is repeated and the longer it takes.");
    public static readonly LocalText BiggerWhy = new(
        "기본값보다 크게 올리면 한 번에 처리할 양이 늘어나서 렉이 더 잘 느껴질 수 있어요.",
        "Raising this above the default increases the work done at once, making lag more noticeable.");
    public static readonly LocalText SmallerWhy = new(
        "기본값보다 작게 내리면 더 자주 일하거나 미리 준비하는 여유가 줄어들어 렉이 더 잘 느껴질 수 있어요.",
        "Lowering this below the default means working more often or keeping less room ahead, making lag more noticeable.");
    public static readonly LocalText BiggerLongerWhy = new(
        "값이 클수록 처리할 양이 늘어 만드는 데 시간이 더 걸려요.",
        "A bigger value means more to process, so making takes longer.");
    public static readonly LocalText SmallerLongerWhy = new(
        "값이 작을수록 다시 만들거나 더 자주 처리해 시간이 더 걸려요.",
        "A smaller value means more work to repeat, so making takes longer.");
    // The overview of the settings.
    public static readonly LocalText OnlyLag = new("렉이 걸릴 때 살펴볼 설정만", "Settings to check if it lags");
    public static readonly LocalText AllAgain = new("모두 보기", "Show all");
    public static readonly LocalText OnlyLagTitle = new("렉이 걸리는 경우 이것 때문일 수 있는 설정", "Settings that may be why if it lags");
    public static readonly LocalText OnlyLagAbout = new(
        "지금 고른 값 때문에 렉이 걸릴 수 있는 설정을 맨 위에 모았어요. 사용하다가 렉이 느껴지면 위쪽 설정부터 기본값이나 가벼운 값으로 바꿔 보세요.",
        "Settings whose current value may cause lag are listed at the top. If you feel lag while using the app, try changing them from the top back to their defaults or lighter values.");
    public static readonly LocalText ChosenMay = new("지금 고른 값: {0}", "Chosen now: {0}");
}

/// <summary>The marks the settings use, each written once with full concrete wording on the card and a detailed tooltip reason (200 &amp).</summary>
public static class Lags {
    static LocalText T(string ko, string en) => new(ko, en);

    public static readonly Lag None = Lag.None;

    public static readonly Lag Making = Lag.Making(
        why: T(
            "영상을 다시 인코딩해 새 파일이나 썸네일의 움직이는 구간을 만들어요. 만드는 경우에만 부담이 생길 수 있고, 영상을 재생하는 동안은 쉬도록 기본 설정되어 있어서 보는 중에는 렉이 없어요. 이 경우에도 작업이 대기열에 쌓여 저장되고 앱을 껐다 켜도 이어서 진행되므로, 컴퓨터를 사용하지 않을 때 얼마든지 처리할 수 있어요. 만드는 시간이 길면 ‘움짤·자르기 같은 파일을 만드는 때’나 ‘썸네일이 움직이는 시간’을 살펴보세요.",
            "Re-encodes the video to make a new file or a thumbnail's moving clip. It only adds work while making, and pauses by default while a video plays, so watching stays smooth. Jobs are saved in the queue and resume even after restarting the app, so you can run them anytime you are not using the computer. If making takes long, check ‘When files such as GIFs and cuts are made’ or ‘How long a thumbnail moves’."));

    public static readonly Lag CoverMaking = Lag.Making(
        why: T(
            "썸네일 그림(긴 변 최대 2,400px)에 더해 원본 크기의 그림을 한 장 더 뒤에서 저장해요. 앨범을 보거나 영상을 재생할 때는 렉이 없고, 썸네일을 만드는 동안에만 C 드라이브 쓰기와 처리가 조금 늘어요. 이 경우에도 작업이 대기열에 쌓여 저장되므로 컴퓨터를 사용하지 않을 때 얼마든지 처리할 수 있어요. C 드라이브 용량이 부담되면 ‘알맞은 크기’로 언제든 돌아올 수 있어요.",
            "Saves an extra full-resolution copy of the original in the background alongside the thumbnail (up to 2,400 px on the long side). Browsing and watching stay smooth; extra work only happens while making the thumbnail. Jobs are queued so they can run anytime you are not using the computer. You can switch back to ‘A fitting size’ anytime if C: drive space is tight."));

    public static readonly Lag Copying = Lag.Making(
        T("복사할", "copying"),
        T(
            "파일을 다시 인코딩하지 않고 그대로 복사하거나, 복사한 파일을 한 번 더 읽어 원본과 처음부터 끝까지 똑같은지 대조해요. 영상 재생이나 화면 움직임에는 렉이 없고, 복사·자르기가 끝나는 시간만 늘어나요. 너무 오래 걸리면 ‘복사한 뒤 원본과 똑같은지 확인하기’를 꺼 보세요.",
            "Copies files directly without re-encoding, or reads the copy back from start to finish to verify it matches the original. Playback and scrolling stay smooth; only copying or cutting takes longer. If it takes too long, turn off ‘Check each copy against its original’."));

    public static readonly Lag Cooling = Lag.Making(
        T("큰 파일을 옮길", "sending large files"),
        T(
            "다른 드라이브로 파일을 오래 옮기거나 복사할 때 파일과 파일 사이에서 잠시 쉬어 하드의 열을 줄여 줘요. 영상 재생이나 화면 움직임에는 렉이 없고, 큰 옮기기가 끝나는 시간만 쉬는 만큼 늘어나요. 쉬지 않고 바로 보내려면 ‘큰 옮기기 중간에 하드를 식혀 줄까요?’를 끄거나 대기열에서 [바로 이어서]를 누르세요.",
            "Rests between files during long cross-drive moves or copies to lower drive heat. Playback and scrolling stay smooth; only large transfers take longer by the rest time. To send without resting, turn off ‘Pause during large transfers to let the drive cool?’ or click [Resume now] in the queue."));

    public static readonly Lag WholeComputer = Lag.May(
        T("컴퓨터 전체 드라이브의 폴더를 백그라운드에서 훑는 동안(기본 1개 드라이브씩, 드라이브당 작업 4개) 영상을 재생해도 쉬지 않아 같은 하드의 영상을 틀 때 버벅일 수 있어요.",
          "Scanning folders across selected drives in the background (1 drive at a time and 4 helpers per drive by default) does not pause while a video plays, so playing from the same drive may stutter."),
        T("선택한 모든 드라이브의 폴더를 백그라운드에서 훑어요(기본 1개 드라이브씩, 드라이브당 작업 4개). 영상을 재생하는 동안에도 쉬지 않아 같은 하드의 영상을 틀거나 앨범을 열 때 렉이 느껴질 수 있어요. 렉이 걸리면 ‘썸네일 X 모음이 보는 곳’을 ‘추가한 폴더만’으로 바꾸거나 동시에 찾는 드라이브 수와 작업 수를 줄여 보세요.",
          "Scans folders across every selected drive in the background (1 drive at a time and 4 helpers per drive by default). It does not pause while a video plays, so lag may be felt when playing from or browsing the same drive. If it lags, set ‘Where the No-thumbnail collection looks’ to ‘Added folders only’ or lower the drive and helper counts."));

    public static readonly Lag ComputerAgain = Lag.May(
        T("썸네일 X 모음을 열 때마다 정한 분(기본 30분)이 지났으면 컴퓨터 전체 폴더를 다시 훑어서 같은 하드를 쓸 때 버벅일 수 있어요.",
          "Whenever No thumbnail yet opens after this many minutes (30 min by default), it scans the whole computer's folders again, which may stutter on the same drive."),
        T("썸네일 X 모음을 열었을 때 지난 검색 뒤 정한 분(기본 30분)이 지났으면 컴퓨터 전체 폴더를 다시 훑어요. 같은 하드의 영상을 보거나 폴더를 열 때 렉이 느껴질 수 있어요. 렉이 걸리면 이 시간을 기본값(30분) 이상으로 늘리거나 0분으로 두어 필요할 때만 [다시 확인]으로 찾아 보세요.",
          "When No thumbnail yet opens after this many minutes since the last scan (30 min by default), it scans the whole computer's folders again. Lag may be felt when using the same drive. If it lags, raise this time back to 30 min or more, or set it to 0 so it only scans when you press [Check again]."));

    public static readonly Lag MakingWhilePlaying = Lag.May(
        T("영상을 재생하는 동안에도 뒤에서 FFmpeg로 파일을 만들어요(기본 CPU 상한 5%, 전체 CPU 70% 넘으면 일시 정지). CPU를 나눠 쓰므로 영상이 끊길 수 있어요.",
          "Runs FFmpeg in the background while a video plays (5% CPU cap by default, pausing above 70% total CPU), sharing CPU with playback."),
        T("영상을 보는 동안에도 뒤에서 FFmpeg로 파일을 인코딩해요(기본 CPU 상한 5%, 전체 CPU 70% 넘으면 잠시 멈춤). 크기·1초 장 수·화질이 높을수록 CPU를 더 써서 영상이 끊길 수 있어요. 렉이 걸리면 ‘움짤·자르기 같은 파일을 만드는 때’를 ‘재생하지 않을 때 만들기’로 두거나 CPU 상한을 낮춰 보세요. 작업은 대기열에 쌓여 저장되므로 컴퓨터를 사용하지 않을 때 얼마든지 만들 수 있어요.",
          "Runs FFmpeg in the background to encode files even while a video plays (5% CPU cap by default, pausing above 70% total CPU). Larger size, higher frame rate or quality uses more CPU and may stutter playback. If it lags, set ‘When files such as GIFs and cuts are made’ to ‘When no video is playing’ or lower the CPU cap. Jobs stay saved in the queue so you can run them anytime you are not using the computer."));

    public static readonly Lag Hovering = Lag.May(
        T("마우스를 올린 썸네일 하나를 작은 재생기로 소리 없이 재생해요(썸네일이 없는 짧은 영상은 원본을 최대 96MB까지 읽음). 기본값(15초)보다 길게 올리면 원본 읽기가 늘어요.",
          "Plays the hovered thumbnail silently in a small player (reading up to 96 MB of the original for short videos without a thumbnail). Raising the limit above 15 s reads more originals."),
        T("마우스를 올린 썸네일 하나를 작은 재생기로 소리 없이 재생해요. 썸네일이 없는 짧은 영상은 원본을 최대 96MB까지 읽어와요. 썸네일 위를 빠르게 오갈 때 렉이 느껴질 수 있어요. 렉이 걸리면 움직일 영상 최대 길이를 기본값(15초) 이하로 줄이거나 ‘썸네일에 마우스를 올리면 움직이기’를 꺼 보세요.",
          "Plays the one thumbnail under the mouse silently in a small player; for a short video without a thumbnail, up to 96 MB of the original is read. Lag may be felt when moving quickly across thumbnails. If it lags, lower the max video length back to 15 s or less, or turn off ‘Move a thumbnail while the mouse is on it’."));

    public static readonly Lag ManyScenes = Lag.May(
        T("정한 간격(기본 0.2초, 최소 0.03초)마다 영상에서 장면을 뽑아 보여 줘요. 기본값보다 간격을 좁히면 같은 구간에서 뽑는 장면 수가 늘어 디코딩과 읽기가 많아져요.",
          "Extracts a scene every interval (0.2 s by default, down to 0.03 s). Setting it shorter than 0.2 s decodes and reads more scenes for the same span."),
        T("정한 간격(기본 0.2초, 최소 0.03초)마다 영상에서 장면을 뽑아 보여 줘요. 간격이 짧을수록 같은 구간에서 뽑는 장면 수가 늘어 디코딩과 읽기가 많아져요. 장면 고르기나 재생바에 마우스를 올릴 때 렉이 느껴지면 이 간격을 기본값(0.2초) 이상으로 늘려 보세요.",
          "Extracts a scene every interval (0.2 s by default, down to 0.03 s). A shorter interval means more scenes decoded and read for the same span. If picking scenes or hovering the playback bar feels laggy, raise this interval back to 0.2 s or higher."));

    public static readonly Lag GifOpen = Lag.May(
        T("움짤 만들기를 열 때 장면 띠의 그림(기본 4초 구간, 높이 72px, 최대 320px)과 앞뒤 구간(기본 1초)을 한꺼번에 뽑아요. 기본값보다 늘리면 처음 열릴 때 더 걸려요.",
          "When Make a GIF opens, it extracts the scene strip (4 s by default, 72 px tall, up to 320 px) and the initial span (1 s before/after by default) at once. Raising this takes longer to open."),
        T("움짤 만들기를 열면 장면 띠의 그림(기본 4초 구간, 높이 72px, 최대 320px)과 앞뒤 구간(기본 1초)을 한꺼번에 뽑아요. 구간이 길거나 그림 높이가 클수록 처음 열릴 때 멈칫하거나 더 걸려요. 렉이 느껴지면 처음 보이는 시간이나 장면 띠 그림 높이를 기본값으로 줄여 보세요.",
          "When Make a GIF opens, it extracts the scene strip (4 s by default, 72 px tall, up to 320 px) and the span around the scene (1 s by default) at once. A longer span or taller strip takes longer to open. If it feels laggy, lower the initial span or strip height back to the default."));

    public static readonly Lag GifPreview = Lag.May(
        T("정한 간격(기본 0.05초, 최소 0.001초)마다 미리보기 장면을 뽑아 메모리에 담아 둬요. 기본값보다 간격을 좁히면 뽑는 장면 수와 메모리 사용량이 크게 늘어요.",
          "Extracts preview scenes at this interval (0.05 s by default, down to 0.001 s) and holds them in memory. Setting it shorter than 0.05 s greatly increases scene count and memory use."),
        T("정한 간격(기본 0.05초, 최소 0.001초)마다 미리보기 장면을 뽑아 메모리에 담아 둬요. 간격이 짧을수록 뽑는 장면 수와 메모리 사용량이 크게 늘어요. 미리보기가 버벅이면 ‘미리보기 장면을 뽑는 간격’을 기본값(0.05초) 이상으로 늘려 보세요.",
          "Extracts preview scenes at this interval (0.05 s by default, down to 0.001 s) and holds them in memory. A shorter interval means many more scenes decoded and held. If the preview stutters, raise ‘How far apart the preview reads scenes’ back to 0.05 s or higher."));

    public static readonly Lag GifBehind = Lag.May(
        T("구간 손잡이를 놓은 뒤 정한 시간(기본 0.7초)이 지나면 뒤에서 실제 움짤 파일을 자동으로 인코딩하기 시작해요. 손잡이를 자주 옮길 때 CPU를 써서 버벅일 수 있어요.",
          "Starts encoding the real GIF in the background after you release a handle (0.7 s wait by default), using CPU while you are still adjusting handles."),
        T("구간 손잡이를 놓은 뒤 정한 시간(기본 0.7초)이 지나면 뒤에서 실제 움짤 파일을 자동으로 인코딩하기 시작해요. 손잡이를 자주 옮길 때 CPU를 써서 렉이 느껴질 수 있어요. 렉이 걸리면 ‘실제 파일을 만드는 시점’을 ‘만들기를 눌렀을 때만 만들기’로 바꾸거나 기다리는 시간을 기본값(0.7초) 이상으로 늘려 보세요.",
          "Starts encoding the real GIF file in the background after you release a handle and wait (0.7 s by default). Lag may be felt while adjusting handles often. If it lags, switch to ‘Only when Make is clicked’ or raise the wait time back to 0.7 s or more."));

    public static readonly Lag AdjustedThumbnail = Lag.May(
        T("영상을 재생하는 동안 매 장면마다 회전·보정 셰이더를 돌려요. 4K 영상(한 장에 점 약 830만 개)에서 그래픽 카드가 바쁠 때 버벅일 수 있어요.",
          "Runs the rotation and adjustment shader on every frame during playback, which may stutter on 4K videos (~8.3 million pixels per frame) when the graphics card is busy."),
        T("영상을 재생하는 동안 매 장면마다 화면을 돌려서 그리거나 보정 셰이더를 돌려요. 4K처럼 큰 영상에서 그래픽 카드가 바쁠 때 렉이 느껴질 수 있어요. 렉이 걸리면 ‘썸네일의 회전도 뷰어창에 적용하기’를 꺼 보세요.",
          "Rotates every frame or runs the adjustment shader during playback. Lag may be felt on 4K videos when the graphics card is busy. If it lags, turn off ‘Put a thumbnail's turn on the viewer too’."));

    // The bright areas, the dark areas and vibrance: one more pass of the picture on every scene while one is on.
    public static readonly Lag MoreLooks = Lag.May(
        T("밝은 곳·어두운 곳·생동감 중 하나라도 0이 아니면 4K 영상(한 장에 점 약 830만 개)을 재생할 때 매 장면마다 보정 셰이더(look-4)를 한 번 더 계산해요.",
          "When any of Bright areas, Dark areas, or Vibrance is not 0, an extra shader pass (look-4) runs on every frame of a 4K video (~8.3 million pixels per frame)."),
        T("밝은 곳·어두운 곳·생동감 가운데 하나라도 0이 아니면 매 장면마다 보정 셰이더(look-4)가 한 번 더 계산해요. 4K 영상은 한 장에 점이 약 830만 개라 약한 그래픽 카드에서 끊길 수 있어요. 렉이 걸리면 세 값을 모두 0으로 돌려 보세요(셋 다 0이면 추가 계산을 전혀 하지 않아요).",
          "When any of Bright areas, Dark areas or Vibrance is not 0, an extra shader pass (look-4) runs on every frame. A 4K frame has about 8.3 million pixels, which can stutter on weaker graphics cards. If it lags, set all three back to 0 (at 0, no extra pass runs)."));

    // The brightness type Even: kept here for completeness; not shown on Keep shadows since 206 ㉤.
    public static readonly Lag EvenStyle = Lag.May(
        T("‘어두운 곳은 그대로’로 밝기를 바꾸고 4K 영상(한 장에 점 약 830만 개)을 재생할 때 점마다 L* 거듭제곱 계산이 ‘환하게’의 3배예요.",
          "While a 4K video (~8.3 million pixels per frame) plays with ‘Keep shadows’ brightness, per-pixel L* power math takes 3× the work of ‘Bright’."),
        T("점마다 밝기를 눈이 느끼는 밝기(L*)로 바꿨다가 되돌려서 거듭제곱 계산이 ‘환하게’의 세 배예요. 4K 영상은 한 장에 점이 약 830만 개라 약한 그래픽 카드에서는 끊길 수 있어요. 끊기면 다른 밝기 종류로 바꿔 보세요.",
          "Converts each pixel's brightness to perceptual L* and back, using three times as many power calculations as ‘Bright’. A 4K frame has about 8.3 million pixels, which can stutter on weaker graphics cards. If it stutters, switch to another brightness type."));

    public static readonly Lag BigVideo = Lag.May(
        T("4K 영상(3840×2160, 한 장에 점 약 830만 개)처럼 모니터보다 큰 영상을 줄이지 않거나 곱게 그리면 그래픽 카드 작업량이 가볍게 그릴 때의 약 3배로 늘어나요.",
          "Drawing a 4K video (3840×2160, ~8.3 million pixels per frame) at full size or with fine downscaling takes about 3× the graphics card work of light scaling."),
        T("4K(3840×2160, 약 830만 개 점)처럼 모니터보다 큰 영상을 줄이지 않거나 곱게(hermite) 그리면 그래픽 카드 작업량이 가볍게(bilinear) 그릴 때의 약 3배예요. 노트북 내장 그래픽에서 끊길 수 있어요. 렉이 걸리면 ‘4K 영상의 렉 줄이기’를 켜고 세부 항목을 기본값(‘알아서’나 ‘가볍게’)으로 돌려 보세요.",
          "Drawing a 4K video (3840×2160, ~8.3 million pixels) at full size or with fine (hermite) downscaling takes about three times the graphics card work of light (bilinear) scaling. It may stutter on integrated graphics. If it lags, turn on ‘Reduce lag for 4K videos’ and reset its options to the defaults (‘Automatically’ or ‘Lightly’)."));

    public static readonly Lag OthersBusy = Lag.May(
        T("다른 프로그램이 CPU나 오디오를 많이 쓸 때 영상 재생 우선순위나 소리 버퍼(최소 0.2초, 기본 최대 0.5초) 여유가 줄어들어 화면이나 소리가 끊길 수 있어요.",
          "When other programs keep CPU or audio busy, lower priority or a smaller sound buffer (0.2 s min, 0.5 s max by default) can cause video stutter or audio dropouts."),
        T("다른 프로그램이 CPU나 오디오를 많이 쓸 때 영상 재생 우선순위나 소리 버퍼(최소 0.2초, 기본 최대 0.5초) 여유가 줄어들어 화면이나 소리가 끊길 수 있어요. 렉이 걸리면 ‘다른 프로그램이 바쁠 때 영상 재생 우선’과 ‘소리를 미리 넉넉히 불러 두기’를 켜거나 소리 버퍼 시간을 기본값(0.5초) 이상으로 늘려 보세요.",
          "When other programs keep the CPU or audio busy, having lower priority or a smaller sound buffer (0.2 s minimum, 0.5 s max by default) can cause stuttering or audio dropouts. If it lags, turn on ‘Put the video first when other programs are busy’ and ‘Hold more sound’, or raise the max sound buffer back to 0.5 s or higher."));

    // K 렉: a 4K video drawn always at a size the person chose (the bigger the size, the more work).
    public static readonly Lag DrawFixedBig = Lag.May(
        T("4K 영상을 버벅여도 낮추지 않고 늘 정한 비율(25~100%, 기본 50%) 그대로 그려요. 비율이 높을수록 그래픽 카드가 처리할 점 수가 늘어나요.",
          "Always draws 4K videos at the chosen percent (25–100%, 50% by default) without stepping down on stutter. Higher percent means more pixels for the graphics card."),
        T("4K 영상을 버벅여도 낮추지 않고 늘 정한 비율(25~100%, 기본 50%) 그대로 그려요. 비율이 높을수록 그래픽 카드가 처리할 점 수가 늘어나요. 끊기면 ‘4K 영상을 그릴 크기’를 기본값인 ‘알아서’로 두거나 아래 %를 낮춰 보세요.",
          "Always draws 4K videos at the chosen percent (25–100%, 50% by default) without stepping down when stuttering. A higher percent means more pixels for the graphics card. If it lags, set ‘The size 4K videos are drawn at’ back to ‘Automatically’ or lower the percent below."));

    // The scenes a second change: the player's filter is put in again (not measured).
    public static readonly Lag FpsChanges = Lag.May(
        T("4K 영상이 버벅여 1초 장 수를 줄이거나(예: 60→40→30장, 기본 최소 30장) 다시 늘릴 때 재생기 필터를 다시 걸어 바뀌는 순간 잠깐 움찔할 수 있어요.",
          "Re-applies the player's frame-rate filter whenever 4K playback steps down (e.g. 60→40→30 fps, 30 fps floor by default) or back up, which may cause a brief hitch."),
        T("4K 영상이 버벅여 1초 장 수를 줄이거나(예: 60→40→30장, 기본 최소 30장) 다시 늘릴 때 재생기의 필터를 다시 걸어요. 바뀌는 그 순간 잠깐 움찔할 수 있어요. 신경 쓰이면 ‘늘 아래 장 수까지’나 ‘줄이지 않기’로 바꿔 보세요.",
          "Re-applies the player's frame-rate filter whenever 4K playback steps down (e.g. 60→40→30 fps, 30 fps floor by default) or steps back up. A brief hitch may be felt at that moment. If it bothers you, switch to ‘Always up to the number below’ or ‘Never fewer’."));

    public static readonly Lag AppBusyWith4K = Lag.May(
        T("4K 영상을 트는 동안에도 앨범창 썸네일 움직임, 재생바·장면 미리 읽기, 뒤에서 파일 만들기를 멈추지 않아 CPU·그래픽 카드·하드를 나눠 써요.",
          "Keeps moving thumbnails, seek/scene read-ahead and background file making running during 4K playback, sharing CPU, GPU and drive bandwidth."),
        T("4K 영상을 보는 동안에도 앨범창 썸네일 재생, 재생바·장면 미리 읽기, 뒤에서 파일 만들기를 멈추지 않고 함께 돌려요. CPU·그래픽 카드·하드를 나눠 써서 4K 영상이 끊길 수 있어요. 렉이 걸리면 ‘4K 영상을 트는 동안 앱의 다른 일’을 기본값인 ‘알아서’로 두세요.",
          "Keeps running moving album thumbnails, seek/scene read-ahead and background file making while a 4K video plays, sharing CPU, GPU and drive bandwidth. If 4K playback lags, set ‘The program's other work while a 4K video plays’ back to ‘Automatically’."));

    public static readonly Lag TwoVideos = Lag.May(
        T("영상 두 개를 함께 틀 때 버벅이면 마지막에 누른 창을 먼저 챙기지 않고 버벅인 창부터 화질·장 수를 낮춰 보고 있는 창이 끊길 수 있어요.",
          "When two videos play at once and stutter, whichever window stutters is lowered first instead of protecting the one clicked last."),
        T("뷰어창 두 개에서 영상을 함께 틀 때 버벅이면 마지막에 누른 창을 따로 챙기지 않고 버벅인 창부터 화질이나 장 수를 낮춰요. 보고 있는 창이 흐려지거나 끊길 수 있어요. 불편하면 ‘영상 두 개를 함께 틀 때’를 기본값인 ‘알아서’로 두세요.",
          "When two viewers play at once and stutter, whichever window stutters is lowered first instead of protecting the one clicked last. The window you are watching may soften or stutter. If that bothers you, set ‘Two videos playing at once’ back to ‘Automatically’."));

    // ·3·4: off, a video too heavy for the card is drawn as it is; on, the size it is drawn at changes now and then while it plays.
    public static readonly Lag HeavyDrawing = Lag.May(
        T("그래픽 카드가 제때 못 그려 장면을 놓치기 시작해도 화질을 낮추지 않거나, 낮추는 한계(기본 50%)·기준(기본 80%)이 높으면 버벅임이 그대로 남아요.",
          "When the graphics card starts missing frames, leaving easing off—or raising the floor (50% default) or threshold (80% default)—lets stuttering continue."),
        T("그래픽 카드가 제때 못 그려 장면을 놓치기 시작해도 화질을 낮추지 않거나, 낮추는 한계(기본 50%)·기준(기본 80%)이 높으면 버벅임이 그대로 남아요. 렉이 걸리면 ‘버벅이면 화질을 잠시 낮춰 재생하기’를 켜고 가장 낮은 해상도와 시작 기준을 기본값(50%·80%) 이하로 낮춰 보세요.",
          "When the graphics card starts missing frames, leaving easing off—or setting the floor (50% by default) or threshold (80% by default) high—lets stuttering continue. If it lags, turn on ‘Draw lighter when a video stutters’ and lower the smallest size and threshold back to 50% / 80% or less."));

    // off, read only when there; on, the place ahead is read too.
    public static readonly Lag LeadSeekOff = Lag.May(
        T("재생바에서 갈 곳을 미리 읽지 않고 손이 닿은 뒤에야 읽어서, 느린 외장하드에서 재생바를 빠르게 끌거나 ← →를 누르고 있으면 잠깐 멈칫할 수 있어요.",
          "Does not read ahead along the seek bar, so dragging fast or holding ← → on a slow external drive may pause briefly."),
        T("재생바에서 가리키는 곳을 미리 읽지 않고 손이 닿은 뒤에야 읽어요. 느린 외장하드에서는 미리보기나 장면이 따라오는 데 잠깐 멈칫할 수 있어요. 답답하면 ‘재생바를 끌 때 갈 곳을 미리 불러 두기’를 켜 보세요.",
          "Reads the preview and scene only after the pointer or ← → arrives there, without reading ahead. On a slow external drive, seeking may pause briefly. Turn on ‘Read ahead where the seek bar is heading’ if it feels sluggish."));

    public static readonly Lag LeadSeekOn = Lag.May(
        T("재생바를 끄는 동안 현재 위치에 더해 곧 갈 곳의 미리보기와 파일 조각(한 번에 최대 16MB)을 함께 읽어요. 아주 느린 하드에서는 읽기 요청이 겹칠 수 있어요.",
          "Reads both the current spot and up to 16 MB ahead while dragging the seek bar, which may compete on a very slow drive."),
        T("재생바를 끄는 동안 현재 위치에 더해 곧 갈 곳의 미리보기와 파일 조각(한 번에 최대 16MB)을 함께 읽어요. 하드가 아주 느리면 읽기 요청이 겹칠 수 있어요. 오히려 버벅이면 ‘재생바를 끌 때 갈 곳을 미리 불러 두기’를 꺼 보세요.",
          "Reads both the current spot and the predicted spot ahead (up to 16 MB at a time) while dragging the seek bar. On a very slow drive, extra reads may compete. If dragging feels worse, turn off ‘Read ahead where the seek bar is heading’."));

    // off, one screenful below; on, up to four screenfuls ahead in the scroll direction.
    public static readonly Lag LeadScrollOff = Lag.May(
        T("지금 보이는 화면 바로 아래 한 화면 분량만 미리 읽어서, 앨범을 빠르게 스크롤하면 가는 쪽 썸네일이 늦게 떠 잠깐 빈칸이 보일 수 있어요.",
          "Reads only one screenful below what is in view, so scrolling the album fast may leave thumbnails ahead blank for a moment."),
        T("지금 보이는 화면 바로 아래 한 화면 분량만 미리 읽어요. 빠르게 스크롤하면 가는 쪽 썸네일이 늦게 떠서 잠깐 빈칸이 보일 수 있어요. 답답하면 ‘스크롤하는 쪽의 썸네일을 더 미리 불러오기’를 켜 보세요.",
          "Reads only one screenful below what is in view. When scrolling fast, thumbnails ahead may arrive late and look blank for a moment. Turn on ‘Read further ahead the way the album is scrolled’ if thumbnails lag behind."));

    public static readonly Lag LeadScrollOn = Lag.May(
        T("스크롤하는 속도에 맞춰 가는 쪽 썸네일을 최대 4화면 분량까지 미리 읽어 메모리에 담아 둬요. 빠르게 오갈 때 CPU와 읽기 작업이 잠시 늘 수 있어요.",
          "Reads up to 4 screenfuls of thumbnails ahead into memory while scrolling, briefly raising CPU and disk reads during fast scrolling."),
        T("스크롤하는 속도에 맞춰 가는 쪽 썸네일을 최대 4화면 분량까지 미리 읽어 메모리에 담아 둬요. 빠르게 오갈 때 CPU와 읽기 작업이 잠시 늘 수 있어요. 스크롤이 무겁게 느껴지면 ‘스크롤하는 쪽의 썸네일을 더 미리 불러오기’를 꺼 보세요.",
          "Reads up to 4 screenfuls of thumbnails ahead in the scroll direction into memory. CPU and disk reads may rise briefly during fast scrolling. If scrolling feels heavy, turn off ‘Read further ahead the way the album is scrolled’."));

    // ·2: vo-passes is asked once a second while a video plays.
    public static readonly Lag AskDrawTime = Lag.May(
        T("재생하는 동안 1초에 한 번 그래픽 카드가 장면을 그리는 데 걸린 시간을 확인해서, 재생이 아주 잠깐 기다릴 수 있어요.",
          "Checks once a second how long the graphics card took to draw each frame, which may cause a tiny wait during playback."),
        T("화면이 버벅이는 정도를 재려고 재생 중 1초마다 그래픽 카드가 장면을 그리는 데 걸린 시간을 한 번 확인해요. 확인하는 순간 재생이 아주 잠깐 기다릴 수 있어요. 신경 쓰이면 ‘소리를 미리 넉넉히 불러 두기’를 꺼 보세요.",
          "Checks once every second during playback how long drawing each frame took so it can measure jitter, which can cause a brief wait. If you notice a periodic hitch, turn off ‘Hold more sound so it does not break up’."));

    // memory hold on vs off.
    public static readonly Lag HeldForVideo = Lag.May(
        T("남은 메모리가 기준선(기본 1,024MB) 아래로 내려갈 것 같으면 재생 중인 영상의 메모리(수십~수백 MB)를 지켜서 그동안 다른 프로그램이 느려질 수 있어요.",
          "Locks the playing video's read-ahead (tens to hundreds of MB) before free memory falls below 1,024 MB, which may slow other programs while memory is tight."),
        T("1초마다 남은 메모리를 보고 기준선(기본 1,024MB) 아래로 내려갈 것 같으면 재생 중인 영상이 미리 불러 둔 메모리(수십~수백 MB)를 Windows가 가져가지 못하게 지켜요. 그동안 다른 프로그램이 메모리를 쓰느라 느려질 수 있어요. 불편하면 ‘재생 중인 영상 보호하기’를 끄거나 기준선을 낮춰 보세요.",
          "Checks free memory every second and locks the playing video's read-ahead (tens to hundreds of MB) before free memory drops below the safety line (1,024 MB by default). Other programs may slow down while memory is tight. Turn off ‘Hold the playing video’ or lower the safety line."));

    public static readonly Lag ShortOfMemory = Lag.May(
        T("다른 프로그램이 메모리를 많이 써서 부족해지면 Windows가 영상의 미리 불러 둔 부분을 비워, 하드에서 다시 읽느라 영상이 잠깐 멈출 수 있어요.",
          "When other programs use up memory, Windows may reclaim the video's buffer, causing a brief pause while reading from the drive again."),
        T("메모리가 부족해지면 Windows가 영상의 미리 불러 둔 부분을 비울 수 있어, 재생기가 하드에서 다시 읽느라 잠깐 멈출 수 있어요. 렉이 걸리면 ‘메모리가 부족해지기 전에 재생 중인 영상 보호하기’를 켜거나 ‘메모리 보호 기준선’을 기본값(1,024MB) 이상으로 높여 보세요.",
          "When memory runs short, Windows may reclaim the video's buffered data so the player has to read it from the drive again and pause briefly. If it lags, turn on ‘Hold the playing video before memory runs short’ or raise the ‘Memory safety line’ back to 1,024 MB or higher."));

    public static readonly Lag SizeChanges = Lag.May(
        T("버벅임에 맞춰 그리는 크기나 줄이는 방식을 바꿀 때(최대 1초에 한 번) 그래픽 카드가 새 크기로 다시 준비하느라 바뀌는 순간 잠깐 움찔할 수 있어요.",
          "When drawing size or scaling switches to match load (at most once a second), re-initializing the graphics card may cause a brief hitch."),
        T("버벅임에 맞춰 그리는 크기나 줄이는 방식을 바꿀 때(최대 1초에 한 번) 그래픽 카드가 새 크기로 다시 준비해요. 바뀌는 그 순간 잠깐 움찔할 수 있어요. 신경 쓰이면 ‘4K 영상을 그릴 크기’나 ‘4K 영상을 모니터 크기로 줄이는 방식’을 고정해 보세요.",
          "When the drawing size or downscaling method changes to match load (at most once a second), the graphics card re-initializes for the new size, which may cause a brief hitch. If it bothers you, fix the drawing size or downscaling method."));

    // : sleeping drive after pause or going back.
    public static readonly Lag AfterPause = Lag.May(
        T("외장하드가 절전 상태에 들어간 뒤 다시 재생하면, 미리 불러 둔 분량이 없거나 하드를 미리 깨우지 않아 하드가 도는 몇 초 동안 영상이 멈춰 있을 수 있어요.",
          "After an external drive sleeps, resuming without enough read-ahead or mouse wake-up can pause playback for a few seconds while the drive spins up."),
        T("외장하드가 절전 상태에 들어간 뒤 다시 재생하면, 미리 불러 둔 분량이 없거나 하드를 미리 깨우지 않아 하드가 도는 몇 초 동안 영상이 멈춰 있을 수 있어요. 답답하면 ‘일시정지한 동안에도 미리 불러 두기’와 ‘마우스를 움직이면 하드를 미리 깨우기’를 켜 보세요.",
          "After an external drive goes to sleep, resuming without enough read-ahead or mouse wake-up can pause playback for a few seconds while the drive spins up. Turn on ‘Read ahead while a video is paused’ and ‘Wake the drive when the mouse moves’."));

    public static readonly Lag WakesLonger = Lag.May(
        T("일시정지한 동안 이어서 볼 부분을 정한 시간(기본 10초)만큼만 미리 불러 둬서, 하드가 깨어나는 데 이보다 오래 걸리면 불러 둔 부분이 먼저 끝나 잠깐 멈출 수 있어요.",
          "Reads ahead only this many seconds (10 s default) while paused; if the drive takes longer to spin up, playback pauses briefly."),
        T("일시정지한 동안 이어서 볼 부분을 적어도 정한 시간(기본 10초)만큼 미리 불러 둬요. 하드가 깨어나는 시간이 이보다 길면 불러 둔 부분이 먼저 끝나 잠깐 멈출 수 있어요. 멈추면 ‘일시정지한 동안 적어도 미리 불러 둘 시간’을 기본값(10초) 이상으로 늘려 보세요.",
          "Reads at least this many seconds ahead (10 s by default) while paused. If your drive takes longer than this to spin up, the buffer runs out and playback pauses briefly. Raise ‘How much to read ahead while paused, at least’ back to 10 s or more."));

    public static readonly Lag GoingBack = Lag.May(
        T("방금 본 부분을 정한 시간(기본 60초)만큼만 메모리에 남겨 둬서, 그보다 더 앞쪽으로 되감으면 하드에서 다시 읽느라 잠깐 멈출 수 있어요.",
          "Keeps only this many seconds (60 s default) of recently played video in memory; seeking further back reads from the drive again and may pause briefly."),
        T("방금 본 부분을 정한 시간(기본 60초)만큼만 메모리에 남겨 둬요. 그보다 더 앞쪽으로 되감으면 하드에서 다시 읽어야 해서 잠깐 멈출 수 있어요. 자주 멀리 되감으면 ‘되감을 때 쓰려고 남겨 둘 시간’을 기본값(60초) 이상으로 늘려 보세요.",
          "Keeps only this much recently played video (60 s by default) in memory. Seeking further back reads from the drive again and may pause briefly. Raise ‘How much just-played video to keep for going back’ back to 60 s or more."));

    // : seek bar preview width.
    public static readonly Lag SeekPreview = Lag.May(
        T("재생바 위 작은 그림을 정한 가로 크기(기본 320px, 최대 960px, 화면 배율 적용)로 뽑아 최대 64장까지 메모리에 담아 둬요. 기본값보다 키우면 뽑는 시간과 메모리가 늘어나요.",
          "Decodes seek bar previews at this width (320 px default, up to 960 px, DPI-scaled) and caches up to 64 pictures. Raising it above 320 px uses more decode time and memory."),
        T("재생바 위 작은 그림을 정한 가로 크기(기본 320px, 최대 960px, 화면 배율 적용)로 뽑아 최대 64장까지 메모리에 담아 둬요. 클수록 뽑는 시간과 메모리가 늘어나요. 미리보기가 늦게 뜨면 ‘재생바 미리보기 크기’를 기본값(320px) 이하로 줄여 보세요.",
          "Decodes seek bar previews at this width (320 px by default, up to 960 px, scaled by display DPI) and caches up to 64 pictures in memory. Bigger previews take longer to decode and more memory. Lower ‘Size of the seek bar's preview’ back to 320 px or less if it lags."));

    // & 3: waking drive and reading around thumbnail scenes.
    public static readonly Lag JumpToScene = Lag.May(
        T("썸네일 장면 앞뒤를 미리 읽어 두지 않아, 썸네일을 눌러 그 장면으로 건너뛸 때 하드에서 새로 읽느라 잠깐 기다릴 수 있어요.",
          "Does not read ahead around thumbnail scenes, so clicking a thumbnail to jump there waits for the drive."),
        T("썸네일 장면 앞뒤를 미리 읽어 두지 않아, 썸네일을 눌러 그 장면으로 건너뛸 때 하드에서 새로 읽느라 잠깐 기다릴 수 있어요. 답답하면 ‘썸네일 장면 앞뒤를 미리 불러 두기’를 켜 보세요.",
          "Does not read around thumbnails' scenes ahead of time, so clicking a thumbnail to jump there waits for the drive. Turn on ‘Read ahead around thumbnails' scenes’ if jumps feel slow."));

    public static readonly Lag ScenesWhilePlaying = Lag.May(
        T("재생 중 하드에 여유가 있을 때 썸네일 장면 최대 16곳의 앞 1초·뒤 6초를 2MB씩(장면당 최대 48MB, 영상당 최대 512MB) 미리 읽어요. 아주 느린 하드에서는 재생과 읽기가 겹칠 수 있어요.",
          "Reads 1 s before and 6 s after up to 16 thumbnail scenes in 2 MB chunks (up to 48 MB each, 512 MB per video) during playback, which may compete on a very slow drive."),
        T("재생 중 하드에 여유가 있을 때 썸네일 장면 최대 16곳의 앞 1초·뒤 6초를 2MB씩(장면당 최대 48MB, 영상당 최대 512MB) 미리 읽어요. 아주 느린 하드에서는 재생과 읽기가 겹칠 수 있어요. 재생이 버벅이면 ‘썸네일 장면 앞뒤를 미리 불러 두기’를 꺼 보세요.",
          "Reads 1 s before and 6 s after up to 16 thumbnail scenes in 2 MB chunks (up to 48 MB each, 512 MB per video) when the drive is free during playback. On a very slow drive this may compete with playback. Turn off ‘Read ahead around thumbnails' scenes’ if playback stutters."));

    public static readonly Lag OpenSleeping = Lag.May(
        T("절전 중인 외장하드를 미리 깨우지 않거나 기다리는 시간(기본 0.3초)이 길면, 파일을 누른 뒤에야 하드가 돌기 시작해 몇 초 기다릴 수 있어요.",
          "Without waking a sleeping external drive on hover—or with a hover wait longer than 0.3 s—the drive only spins up after you click, waiting a few seconds."),
        T("썸네일에 마우스를 올려 하드를 미리 깨우지 않거나 기다리는 시간(기본 0.3초)이 길면, 절전 중인 외장하드의 파일을 누른 뒤에야 하드가 돌기 시작해 몇 초 기다릴 수 있어요. 답답하면 ‘마우스를 올리면 절전 중인 하드를 미리 깨우기’를 켜고 기다리는 시간을 기본값(0.3초) 이하로 줄여 보세요.",
          "Without waking the drive on hover—or with a long hover delay (0.3 s by default)—a sleeping external drive only spins up after you click the file, waiting a few seconds. Turn on ‘Wake a file's drive when the mouse rests on its thumbnail’ and lower the wait time back to 0.3 s or less."));

    // : wider tile and gap look.
    public static readonly Lag WiderTile = Lag.May(
        T("줄 끝 빈칸을 없애려고 넓힌 썸네일이 C 드라이브에 저장된 그림보다 커지면 원본에서 더 큰 그림을 다시 불러와서 스크롤할 때 잠깐 멈칫할 수 있어요.",
          "When a thumbnail widened to fill a row end is larger than the C: cached copy, a bigger picture is read from the original, which may pause briefly while scrolling."),
        T("줄 끝 빈칸을 없애려고 넓힌 썸네일이 C 드라이브에 저장된 그림보다 커지면 원본에서 더 큰 그림을 다시 불러와요. 앨범을 스크롤할 때 잠깐 렉이 느껴질 수 있어요. 렉이 걸리면 ‘줄 끝 빈칸’을 기본값인 ‘빈칸 그대로’나 ‘자리를 바꿔 채우기’로 바꿔 보세요.",
          "When a thumbnail widened to fill the end of a row is larger than the copy cached on C:, a bigger picture is read from the original. Scrolling the album may lag briefly. Switch ‘Empty cells at the end of a row’ back to ‘Leave it empty’ or ‘Swap places to fill it’."));

    public static readonly Lag GapLook = Lag.May(
        T("줄 끝 빈칸에 흐린 배경·날짜·무늬·다른 장면을 추가로 그려서, 빈칸이 많은 앨범을 빠르게 스크롤할 때 그리기가 조금 늘어날 수 있어요(하드는 읽지 않아요).",
          "Draws the blurred background, date, pattern, or another scene in empty row-end cells, adding a little drawing work while scrolling fast (never reads the drive)."),
        T("줄 끝 빈칸에 흐린 배경·날짜·무늬·앞 파일의 다른 장면을 추가로 그려요. 이미 메모리에 있는 자료만 써서 하드를 읽지는 않지만, 빈칸이 많은 앨범을 빠르게 스크롤할 때 그리기가 조금 늘 수 있어요. 렉이 걸리면 ‘남은 빈칸에 보일 것’을 기본값인 ‘리넨 천’이나 ‘아무것도 없음’으로 바꿔 보세요.",
          "Draws the blurred background, date, pattern or another scene of the previous file in empty row-end cells. It uses only data already in memory and never reads the drive, but adds a little drawing work while scrolling fast. If it lags, switch ‘What shows in empty cells’ to ‘Linen cloth’ or ‘Nothing’."));

    // : let go under full screen.
    public static readonly Lag AfterFullScreen = Lag.May(
        T("전체 화면 뒤에 앨범창이 가려져 5초쯤 지나면 썸네일을 메모리에서 비워서, 전체 화면에서 나올 때 C 드라이브에서 다시 불러오느라 잠깐 빈칸이 보일 수 있어요.",
          "Clears thumbnails from memory about 5 s after an album window is hidden behind full screen, so cells may look blank for a moment when reading back from C:."),
        T("전체 화면 뒤에 앨범창이 가려져 5초쯤 지나면 메모리를 아끼려고 썸네일을 비워요. 전체 화면에서 나오면 C 드라이브에서 썸네일을 다시 불러와서 잠깐 빈칸이 보이거나 렉이 느껴질 수 있어요. 싫으면 ‘전체 화면으로 볼 때 가려진 앨범창의 메모리 비우기’를 꺼 보세요.",
          "About 5 seconds after an album window is hidden behind full screen, its thumbnails are cleared from memory. When full screen ends they are read back from C:, so cells may look blank or lag for a moment. Turn off ‘Let a hidden album window's memory go while a video is full screen’ if you prefer."));
}
