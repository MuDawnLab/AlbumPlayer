using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

// What "Reduce lag for 4K videos?" does, each a card of its own, '알아서' first, every number with its box. They
// are not for everyone: they open under the 4K card with [자세히 정하기], and one that is not at its first value shows by
// itself.
public sealed partial class OptionsWindow {
    static readonly LocalText FourKMore = new("자세히 정하기", "More choices");
    // (Kept while the window is open: the fold stays as the person left it when another setting is changed.)
    bool fourKOpen;

    static readonly string[] FourKFoldIds = [AppSettings.DrawSize.Key, AppSettings.DrawSizePercent.Key, AppSettings.DrawScaler.Key, AppSettings.PlayFps.Key,
        AppSettings.PlayFpsLeast.Key, AppSettings.PlayCopy.Key, AppSettings.PlayCopyRoom.Key, AppSettings.PlayCopySize.Key, AppSettings.PlayKinds.Key,
        AppSettings.RestOthers.Key, AppSettings.TwoVideos.Key];

    static bool LightOn => AppState.Settings.Get(AppSettings.LightDrawing);
    static bool Moved(ChoiceSetting def) => AppState.Settings.Get(def) != def.Default;
    static bool Moved(NumberSetting def) => Math.Abs(AppState.Settings.Get(def) - def.Default) > 0.0001;

    Control FourKFold(Setting setting, Page on) {
        var diagnose = new Button { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Left }.Label(AiConnectTexts.LagButton);
        ToolTip.SetTip(diagnose, TextRules.KeepWords(AiConnectTexts.LagTip.Now));
        diagnose.Click += (_, _) => LagDiagnoseWindow.Open(this, AiAssistant.CollectLagInfo(null, null));
        return new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 12, 0, 0), Children = { diagnose } };
    }

    /// <summary>Going to one of the cards under the fold (from the settings search): the fold opens first.</summary>
    void OpenFourKFor(string settingId) {
        if (fourKOpen || !LightOn || !FourKFoldIds.Contains(settingId)) return;
        fourKOpen = true;
        Update();
    }

    List<object> FourKDetailItems() {
        var large = new List<object>();
        var size = Of(AppSettings.DrawSize, T("4K 영상을 얼마나 작게 그릴까요?", "How small should 4K videos be drawn?"), 3,
            T("모니터에 보이는 크기에 맞춰 줄여서 그려요. 보이는 크기보다 작게는 줄이지 않아서 눈으로는 차이가 없어요. 버벅이면 ‘화질을 낮출 때 가장 낮은 해상도’까지 더 줄였다가, 여유가 생기면 다시 키워요.",
                "Drawn as big as it shows on the screen, never smaller than that, so the eye sees no difference. While it stutters it is drawn smaller, down to ‘How far may the quality go down?’, and bigger again once there is room."),
            T("4K 영상을 늘 아래에서 정한 크기로 그려요. 화면에 보이는 크기보다 작으면 흐려 보여요.", "A 4K video is always drawn at the size set below. Smaller than it shows on the screen, it looks soft."),
            T("줄이지 않고 원래 크기로 그린 뒤 화면 크기에 맞춰요. 그래픽 카드가 할 일이 가장 많아요.", "Drawn at its own size, then fitted to the screen. The graphics card has the most to do."));
        size.Gist = T("작게 그릴수록 4K 버벅임이 줄지만, 모니터 크기보다 작아지면 흐려져요.", "Drawing smaller reduces 4K stutter, but looks softer below screen size.");
        size.Shown = () => LightOn;
        size.Under = AppSettings.LightDrawing.Key;
        large.Add(size);
        var percent = Number(AppSettings.DrawSizePercent, T("4K 영상을 늘 원래 크기의 몇 %로 그릴까요?", "At what percent of its size should a 4K video always be drawn?"),
            [25, 50, 75, 100], 4, "%", v => Plain(v) + "%", v => v == 25 ? T("가장 가볍게 · 가장 흐려요", "Lightest · softest") : v == 50 ? T("FHD 모니터에 맞는 크기", "Right for an FHD monitor") : v == 100 ? T("줄이지 않기", "Its own size") : "");
        percent.Lines = [T("4K 영상은 50%면 1920×1080으로 그려요. 50%보다 작으면 두 번에 나눠 줄여서 빠지는 점이 없어요.", "At 50% a 4K video is drawn at 1920×1080. Below 50% it is made smaller in two steps, so no dot is skipped.")];
        percent.Shown = () => LightOn && AppState.Settings.Get(AppSettings.DrawSize) == AppSettings.FourKFixed;
        percent.Under = AppSettings.DrawSize.Key;
        large.Add(percent);
        var scaler = Of(AppSettings.DrawScaler, T("4K 영상을 화면 크기로 줄일 때 어떻게 줄일까요?", "How should 4K videos be made smaller for the screen?"), 3,
            T("가볍게 줄여요. 눈으로 보기에는 차이가 거의 없고, 그래픽 카드가 할 일이 적어요.", "Made smaller the light way. The eye sees hardly any difference, and the graphics card has less to do."),
            T("처음에는 곱게 줄이다가, 버벅이면 가볍게 바꿔요.", "Finely at first, the light way once it stutters."),
            T("늘 곱게 줄여요. 그래픽 카드가 할 일이 늘어요.", "Always finely. The graphics card has more to do."));
        scaler.Gist = T("가볍게는 그래픽 카드 일이 3분의 1쯤이고 색 차이는 255 중 평균 0.3~0.5라 눈에 안 보여요.", "Lightly uses about a third of the GPU work with an invisible 0.3–0.5/255 color difference.");
        scaler.Shown = () => LightOn;
        scaler.Under = AppSettings.LightDrawing.Key;
        large.Add(scaler);
        var fps = Of(AppSettings.PlayFps, T("4K 영상이 버벅이면 1초에 보여 주는 장 수를 줄일까요?", "Show fewer scenes a second when a 4K video stutters?"), 3,
            T("버벅이면 1초에 보여 주는 장 수를 고르게 줄여요(60장 영상이면 40장, 30장…). 아래에서 정한 수보다 적게는 줄이지 않고, 30초 동안 버벅이지 않으면 한 단계씩 다시 늘려요. 그래픽 카드가 풀지 못하는 영상은 늦은 장면부터 건너뛰어요.",
                "While it stutters, fewer scenes a second are shown, evenly (a video of 60: 40, then 30…). Never fewer than set below, and one step more again after 30 seconds without a stutter. A video the graphics card can't decode skips the late scenes first."),
            T("4K 영상은 처음부터 1초에 아래에서 정한 장 수까지만 보여 줘요.", "A 4K video shows no more than the number below from its first scene."),
            T("장 수를 줄이지 않아요. 버벅이면 장면이 끊겨 보여요.", "Never fewer. A stuttering video looks choppy."));
        fps.Gist = T("장 수를 줄이면 4K 끊김이 줄지만, 움직임이 덜 매끄러워 보여요(소리는 그대로).", "Fewer scenes a second reduces 4K stutter, but motion looks less smooth (sound stays as is).");
        fps.Lines = [T("움직임이 조금 덜 부드러워 보이지만 소리와 재생 속도는 그대로예요. 파일은 그대로예요.", "Movement looks a little less smooth, but the sound and the speed stay as they are. The file stays as it is.")];
        fps.Shown = () => LightOn;
        fps.Under = AppSettings.LightDrawing.Key;
        large.Add(fps);
        var least = Number(AppSettings.PlayFpsLeast, T("1초에 가장 적게 몇 장까지 줄일까요?", "Down to how few scenes a second?"),
            [15, 20, 30, 60], 4, T("장", " scenes"), v => Plain(v) + T("장", ""), v => v == 15 ? T("가장 가볍게", "Lightest") : v == 60 ? T("줄이지 않기", "Never fewer") : "");
        least.Lines = [T("영상이 원래 이보다 적으면 줄이지 않아요. 30이면 60장 영상을 30장까지 줄여요.", "A video that has fewer to begin with is not lowered. At 30, a video of 60 goes down to 30.")];
        least.Shown = () => LightOn && AppState.Settings.Get(AppSettings.PlayFps) != AppSettings.FourKNone;
        least.Under = AppSettings.PlayFps.Key;
        large.Add(least);
        var copy = Of(AppSettings.PlayCopy, T("4K 영상이 버벅이면 재생용 사본을 만들까요?", "Make a copy to play from when a 4K video stutters?"), 2,
            T("이 컴퓨터에서 버벅인 4K 영상은, 영상을 보지 않는 동안 뒤에서 모니터 크기의 가벼운 사본을 만들어 둬요. 다음부터는 사본으로 틀어요. 원본은 그대로예요.",
                "A 4K video that stuttered on this computer gets a light copy at the monitor's size, made behind while no video plays. From then on the copy plays. The original stays as it is."),
            T("사본을 만들지 않아요. 이미 만든 사본은 다음에 앱을 켤 때 지워요.", "No copies. The ones made already are deleted the next time the app opens."));
        copy.Gist = T("버벅인 4K가 다음부터 가볍게 열리지만, C: 용량(사본당 수백 MB)을 쓰고 약간 흐릴 수 있어요.", "Stuttering 4K videos play lightly next time, but use C: space (hundreds of MB each) and may look slightly softer.");
        copy.Lines = [T("사본은 C 드라이브의 앱 폴더에 따로 모아 둬요. 원본 파일이 바뀌면 그 사본은 쓰지 않고 지워요. 썸네일, 움짤, 자르기는 늘 원본에서 만들어요.",
                "The copies are kept apart in the app's folder on drive C:. Once an original changes, its copy is no longer used and is deleted. Thumbnails, GIFs and cuts are always made from the original."),
            T("사본은 모니터 크기라서 크게 확대하거나 더 큰 모니터로 옮기면 원본보다 흐려 보여요. 사본을 만드는 동안 CPU와 그래픽 카드를 조금 써요. HDR 영상과 옆으로 누운 채 저장된 영상은 사본을 만들지 않아요.",
                "A copy is the monitor's size, so zoomed far in or moved to a bigger monitor it looks softer than the original. Making one uses a little of the processor and the graphics card. HDR videos and videos stored on their side get no copy.")];
        copy.Shown = () => LightOn;
        copy.Under = AppSettings.LightDrawing.Key;
        large.Add(copy);
        var room = Number(AppSettings.PlayCopyRoom, T("재생용 사본에 C 드라이브를 얼마나 쓸까요?", "How much of drive C: may the copies use?"),
            [5120, 10240, 20480, 51200], 4, "MB", v => Plain(Math.Round(v / 1024, 1)) + "GB");
        room.Lines = [T("넘으면 가장 오래 틀지 않은 사본부터 지워요.", "Past it, the copies not played for longest are deleted first.")];
        room.Found = () => Task.Run(() => AppState.Catalog is { } catalog
            ? T("지금 쓰는 공간: 사본 ", "In use now: ") + catalog.Copies.Count.ToString("N0", L.Culture) + T("개, ", " copies, ") + Plain(Math.Round(catalog.Copies.Bytes / 1073741824.0, 1)) + "GB"
            : "");
        room.Shown = () => LightOn && AppState.Settings.Get(AppSettings.PlayCopy) == AppSettings.FourKAuto;
        room.Under = AppSettings.PlayCopy.Key;
        large.Add(room);
        var copySize = Number(AppSettings.PlayCopySize, T("재생용 사본을 모니터 크기의 몇 %로 만들까요?", "How big should the copies be, in percent of the monitor?"),
            [50, 75, 100, 150], 4, "%", v => Plain(v) + "%", v => v == 50 ? T("가장 가볍게", "Lightest") : v == 100 ? T("모니터 크기", "The monitor's size") : "");
        copySize.Lines = [T("FHD 모니터에서 100%면 가로 4K 영상은 1920×1080, 세로 4K 영상은 1080×1920으로 만들어요. 클수록 선명하고 사본도 커져요. 원본보다 크게는 만들지 않아요.",
            "On an FHD monitor at 100%, a landscape 4K video is copied at 1920×1080 and a vertical one at 1080×1920. Bigger is sharper and takes more room. Never bigger than the original.")];
        copySize.Shown = () => LightOn && AppState.Settings.Get(AppSettings.PlayCopy) == AppSettings.FourKAuto;
        copySize.Under = AppSettings.PlayCopy.Key;
        large.Add(copySize);
        var kinds = Of(AppSettings.PlayKinds, T("버벅인 4K 영상은 다음부터 처음부터 가볍게 틀까요?", "Start 4K videos that stuttered before lighter from the first scene?"), 2,
            T("버벅였을 때 무엇을 줄였는지 기억해 뒀다가, 같은 영상이나 같은 종류의 영상(크기, 1초에 몇 장, 형식이 같은 영상)을 다음에 열면 처음부터 그만큼 줄여서 틀어요. 끝까지 잘 나오면 잊어요.",
                "What was lowered when it stuttered is remembered, and the same video, or one of the same kind (the same size, scenes a second and format), starts lowered that much the next time. Once one plays well to the end, it is forgotten."),
            T("기억하지 않아요. 열 때마다 원래대로 시작해요.", "Nothing is remembered. Every video starts as it is."));
        kinds.Lines = [T("기억한 것은 이 컴퓨터에만 저장되고, 다른 컴퓨터로 옮기지 않아요.", "What is remembered stays on this computer and is not carried to another one.")];
        kinds.Shown = () => LightOn;
        kinds.Under = AppSettings.LightDrawing.Key;
        large.Add(kinds);
        var rest = Of(AppSettings.RestOthers, T("4K 영상을 트는 동안 앱의 다른 일을 쉴까요?", "Rest the app's other work while a 4K video plays?"), 2,
            T("4K 영상을 트는 동안 앨범창의 움직이는 썸네일을 멈추고, 재생바 미리보기와 앞뒤 장면을 미리 읽어 두지 않고, 뒤에서 파일을 만드는 일은 쉬어요. 영상 창을 내려 두면 영상은 1초에 1장만 그리고 소리는 그대로 내요.",
                "While a 4K video plays, the album's moving thumbnails stop, the playback bar's preview and the scenes around are not read ahead, and making files behind rests. While the video's window is minimized, the video is drawn once a second and its sound goes on."),
            T("다른 영상을 틀 때와 똑같이 해요.", "As with any other video."));
        rest.Gist = T("4K 재생 중 다른 일을 쉬어 끊김이 줄지만, 그사이 앨범 움직임과 파일 만들기는 잠시 멈춰요.", "Keeps 4K playback smoother, but pauses moving thumbnails and background making meanwhile.");
        rest.Shown = () => LightOn;
        rest.Under = AppSettings.LightDrawing.Key;
        large.Add(rest);
        var two = Of(AppSettings.TwoVideos, T("영상 두 개를 함께 틀 때 마지막에 누른 창을 먼저 챙길까요?", "With two videos playing, look after the window clicked last first?"), 2,
            T("4K 영상 두 개를 함께 틀다가 버벅이면, 먼저 누른 창의 화질과 장 수부터 낮추고 마지막에 누른 창은 그대로 둬요.", "When two 4K videos play at once and one stutters, the window clicked earlier is lowered first, and the one clicked last stays as it is."),
            T("두 창을 똑같이 다뤄요. 버벅이는 창이 스스로 낮춰요.", "Both windows are treated alike. The one that stutters lowers itself."));
        two.Shown = () => LightOn;
        two.Under = AppSettings.LightDrawing.Key;
        large.Add(two);
        return large;
    }

    Setting LagAutoHintSetting() {
        var lagHint = OnOff(AppSettings.LagAutoHint, T("버벅일 때 [렉 줄이기] 작은 창을 띄울까요?", "Show a small [Reduce lag] window when a video stutters?"),
            T("영상이 버벅이면 화면 오른쪽 아래, 재생바 바로 위에 작은 창이 떠요. [렉 줄이기]를 누르면 설정을 한 번에 맞출 수 있고, X를 누르면 그 영상에서는 다시 뜨지 않아요.",
                "When a video stutters, a small window comes up at the bottom right, just above the playback bar. Press [Reduce lag] to set things up in one go, or X and it won't come up again for that video."),
            T("버벅여도 작은 창을 띄우지 않아요. 영상을 오른쪽 클릭하면 [렉 줄이기]가 늘 있어요.", "No small window, even when it stutters. [Reduce lag] is always there when you right-click the video."));
        lagHint.Gist = T("영상을 열거나 옮길 때 잠깐 놓치는 장면이나 사진에서는 뜨지 않아요.", "It doesn't come up for scenes missed for a moment while a video opens or jumps, nor for photos.");
        return lagHint;
    }
}
