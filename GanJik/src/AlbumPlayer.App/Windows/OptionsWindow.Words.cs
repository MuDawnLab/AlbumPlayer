using Avalonia.Controls;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.App.Folder;
using AlbumPlayer.App.Making;
using AlbumPlayer.App.Shell;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Windows;

// The chapters, their words and their settings: the old app's, with what this program does differently changed.
// Written in Korean first, so that someone who has never used a computer much can follow it.
// The names in [[ ]] are the buttons' own.
public sealed partial class OptionsWindow {
    static string T(string ko, string en) => L.P(ko, en);
    sealed class Shortcut(string what, string[] labels, CommandDef[]? bindings = null) {
        public string What => what;
        public CommandDef[]? Bindings => bindings;
        public string[] Keys => bindings == null ? labels : bindings.Select(c =>
            KeyNames.Assigned(AppState.Settings.ViewerKeys(), c.Id) is { Length: > 0 } key ? key : SkipTexts.NoKey.Now).ToArray();
    }
    static Shortcut K(string what, params string[] keys) => new(what, keys);
    static Shortcut Bound(string what, params CommandDef[] commands) => new(what, [], commands);

    // ----- settings made from their declarations -----

    static Setting Of(ChoiceSetting def, string title, int columns, params string[] details) => new() {
        Id = def.Key, Title = title, Of = [def], Columns = columns, LagAt = i => def.Choices[i].Lag, Weight = def.Weight?.Now,
        Choices = def.Choices.Select((c, i) => new Choice(c.Label.Now, i < details.Length ? details[i] : "")).ToArray(),
        Default = def.Choices.ToList().FindIndex(c => c.Value == def.Default),
        Get = () => { string now = AppState.Settings.Get(def); return def.Choices.ToList().FindIndex(c => c.Value == now); },
        Set = i => AppState.Change(def, def.Choices[i].Value),
    };

    static Setting OnOff(ToggleSetting def, string title, Choice on, Choice off, bool offFirst = false) => new() {
        Id = def.Key, Title = title, Of = [def], Columns = 2, Choices = offFirst ? [off, on] : [on, off], Default = def.Default != offFirst ? 0 : 1,
        LagAt = i => i == 0 != offFirst ? def.On : def.Off, Weight = def.Weight?.Now,
        Get = () => AppState.Settings.Get(def) != offFirst ? 0 : 1,
        Set = i => AppState.Change(def, i == 0 != offFirst ? "1" : "0"),
    };

    static Setting OnOff(ToggleSetting def, string title, string on, string off) => OnOff(def, title, new Choice(Texts.On.Now, on), new Choice(Texts.Off.Now, off));

    // A number: a few values to choose from, and a box to type any other. perUnit: how many stored units make one shown (1000: kept
    // in thousandths, shown in seconds).
    static Setting Number(NumberSetting def, string title, int[] values, int columns, string unit, Func<double, string> name, Func<int, string>? detail = null, int perUnit = 1) => new() {
        Id = def.Key, Title = title, Of = [def], Columns = columns, Unit = unit, Name = name, LagAt = _ => def.LagOf(AppState.Settings.Text(def)), LagPerChoice = false, Heavier = def.Heavier, Weight = def.Weight?.Now,
        Choices = values.Select(v => new Choice(name(v / (double)perUnit), detail?.Invoke(v) ?? "")).ToArray(),
        Default = Array.IndexOf(values, def.Default),
        Get = () => Array.IndexOf(values, AppState.Settings.Get(def)),
        Set = i => AppState.Change(def, values[i]),
        Number = () => AppState.Settings.Get(def) / (double)perUnit,
        SetNumber = v => AppState.Change(def, def.Clamp((int)Math.Round(v * perUnit))),
        Min = def.Min / (double)perUnit, Max = def.Max / (double)perUnit, Step = def.Step / (double)perUnit, Grain = 1.0 / perUnit,
        NoteWhenMore = def.NoteWhenMore?.Now,
    };

    // A number with a point in it, kept as it is shown.
    static Setting Number(DecimalSetting def, string title, double[] values, int columns, string unit, Func<double, string> name, Func<double, string>? detail = null) => new() {
        Id = def.Key, Title = title, Of = [def], Columns = columns, Unit = unit, Name = name, LagAt = _ => def.LagOf(AppState.Settings.Text(def)), LagPerChoice = false, Heavier = def.Heavier, Weight = def.Weight?.Now,
        Choices = values.Select(v => new Choice(name(v), detail?.Invoke(v) ?? "")).ToArray(),
        Default = Array.IndexOf(values, def.Default),
        Get = () => Array.IndexOf(values, AppState.Settings.Get(def)),
        Set = i => AppState.Change(def, values[i]),
        Number = () => AppState.Settings.Get(def),
        SetNumber = v => AppState.Change(def, v),
        Min = def.Min, Max = def.Max, Step = def.Step,
    };

    static string Seconds(double v) => L.PF("{0}초", "{0} s", Plain(v));

    // [최근 본 것 지우기]: asked once, then the list and the file looked at last on every page go.
    void ClearRecent() => _ = ClearingRecent();

    async Task ClearingRecent() {
        if (AppState.Catalog is not { } catalog) return;
        if (!await AskWindow.Ask(this, PlaceTexts.ClearRecent, PlaceTexts.ClearRecentAsk.Now, PlaceTexts.ClearRecentBody.Now, PlaceTexts.ClearRecentYes.Now)) return;
        catalog.Watched.Forget();
    }

    // A size in MB with commas, and in GB too from 1,000 MB on ("200,000 MB (200 GB)").
    static string MbAndGb(double v) => v.ToString("N0", L.Culture) + " MB" + (v >= 1000 ? " (" + Plain(v / 1000) + " GB)" : "");

    // What the seek bar's kept small pictures take at most: so many pictures × width × height × 4 bytes, for a 16:9 video, the width
    // grown by the screen's scale as it is read.
    static string PreviewMemory(int wide, double scale) {
        int w = (int)Math.Round(wide * scale), h = (int)Math.Round(w * 9 / 16.0), count = AppState.Settings.Get(AppSettings.MathSeekPreviewsKept);
        string mb = Plain(Math.Round(count * (double)w * h * 4 / (1024 * 1024))), percent = Plain(Math.Round(scale * 100));
        return L.PF("메모리: 클수록 많이 써요. {0}장 × 가로 {1} × 세로 {2} × 4바이트 = 약 {3}MB(16:9 영상, 화면 배율 {4}%). 재생바에 마우스를 올렸을 때 불러온 만큼만 쓰고, 다른 파일로 넘어가면 비워요.",
            "Memory: the bigger, the more. {0} pictures × {1} wide × {2} tall × 4 bytes = about {3} MB (a 16:9 video, the screen at {4}%). Only what was read while the mouse was over the bar is used, and it is emptied when another file opens.",
            count, w, h, mb, percent);
    }

    static bool WholeComputer => AppState.Settings.Get(AppSettings.UncoveredRange) == AppSettings.UncoveredComputer;

    static string SkipNow() => string.Join(", ", AppSettings.SkipTimes.Take(AppState.Settings.Get(AppSettings.SkipCount)).Select(t => SkipSlots.Time(AppState.Settings.Get(t))));

    static int At(string[] values, string now) => Math.Max(0, Array.IndexOf(values, now));

    // ----- the chapters -----

    List<Section> BuildSections() {
        var list = new List<Section>();
        Section Add(string id, string name) { var s = new Section(id, name); list.Add(s); return s; }

        // ----- Getting started -----
        var gettingStarted = Add("start", T("처음 시작하기", "Getting started"));
        var start = gettingStarted.Child("start.album", T("폴더 열기·첫 썸네일", "Open a folder and make a thumbnail"));
        start.Add(new Card { Title = T("폴더를 추가하거나 잠깐 열어 보기", "Add a folder or open it once"), Lines = [
            T("첫 화면의 [[폴더 추가]]를 누르면 다음에도 [간직하기]에서 볼 수 있습니다. 한 번만 둘러보려면 {{Ctrl}} + {{O}}로 폴더를 여세요. 썸네일을 만들면 해당 폴더가 [간직하기]에 추가됩니다.",
              "Use [[Add folder]] on the first screen to keep a folder in your collection. Press {{Ctrl}} + {{O}} to browse it once. Making a thumbnail adds that folder to your collection."),
            T("썸네일은 원본과 따로 저장합니다. 앨범을 보거나 썸네일을 만들 때는 사진과 영상을 보내지 않습니다. 외부 AI를 선택하면 작업에 필요한 자료를 해당 서비스에 보냅니다.",
              "Thumbnails are saved separately. Browsing and making thumbnails stay on this PC. If you choose an external AI service, it receives the data needed for that task.")] });
        start.Add(new Card { Title = T("영상에서 첫 썸네일 만들기", "Create a thumbnail from a video"), Steps = [
            T("왼쪽 폴더 트리에서 사진이나 영상이 들어 있는 폴더를 눌러요. 자주 보는 폴더는 오른쪽 클릭하고 [[[간직하기]에 추가]]를 눌러 두면 다음에 [간직하기]에서 찾을 수 있어요.",
              "In the folder tree on the left, click a folder that has photos or videos. Right-click a folder you often look at and choose [[Add to Album Player]]: you can find it there next time."),
            T("사진과 영상이 작은 그림(썸네일)으로 바둑판처럼 나타나요. 마음에 드는 썸네일을 두 번 눌러 크게 열어요. 영상이면 재생하다가 마음에 드는 장면에서 {{Space}}를 눌러 멈춰요.",
              "Photos and videos appear as small pictures (thumbnails) in a grid. Double-click one you like to open it large. For a video, press {{Space}} to pause at the scene you like."),
            T("아래 줄의 [[지금 화면 썸네일로 설정]]을 누르거나 {{/}}를 눌러요. 보이는 그대로 썸네일이 돼요.",
              "Click [[Set this as the thumbnail]] in the bottom row, or press {{/}}. What shows becomes the thumbnail."),
            T("모양이나 장면을 골라서 만들고 싶으면 [[썸네일 만들기]]를 누르거나 {{.}}를 눌러요. 틀을 맞추고 [[썸네일 저장]]을 누르면 끝이에요.",
              "To choose the shape or the scene, click [[Make a thumbnail]] or press {{.}}. Fit the frame and click [[Save thumbnail]].")] });
        gettingStarted.Child("start.guide", T("설정 찾기·바꾸기", "Find and change settings")).Add(new Card { Title = T("이 창 사용법", "How to use this window"), Lines = [
            T("왼쪽 목록에서 궁금한 항목을 누르면 오른쪽에 설명이 나와요. 앞에 ▸ 표시가 있는 큰 항목을 누르면 세부 항목이 펼쳐져 길게 스크롤하지 않고 바로 볼 수 있어요.", "Click an item you're curious about in the list on the left, and its explanation appears on the right. Items with ▸ unfold into sub-items so you don't have to scroll far."),
            // (the box that finds a setting.)
            T("찾는 설정이 있으면 왼쪽 맨 위 검색 칸에 찾을 말을 입력해요({{Ctrl}} + {{F}}). 왼쪽 목록의 모든 항목에서 그 말이 들어 있는 카드만 모아서 보여 주고, 찾은 글자는 색으로 보여요. 카드에서 바로 고르면 저장돼요. 띄어쓰기는 신경 쓰지 않아도 되고, ‘ㅂㄱ’처럼 초성만 쳐도 ‘밝기’를 찾아요. {{Esc}}를 누르면 칸이 비고 보던 곳으로 돌아가요.",
              "To find a setting, type in the box at the top left ({{Ctrl}} + {{F}}). Only the cards with those words show, from every chapter, and the letters found are in color. Choose right on a card and it is saved. Spaces don't matter. {{Esc}} empties the box and takes you back to where you were."),
            T("색 테두리에 ‘여기서 바로 설정해요’라고 적힌 상자는 설정이에요. 고르는 순간 저장되고 바로 적용돼요. 저장 버튼을 따로 누를 필요가 없어요.",
              "A box with a colored border that says ‘Set it right here’ is a setting. The moment you choose, it is saved and applied right away. There is no need to press a separate Save button."),
            T("‘기본값’이라고 적힌 것은 처음에 정해져 있던 값이에요. 잘 모르겠으면 기본값 그대로 두면 돼요.",
              "The one marked ‘Default’ is the setting that was chosen from the start. If you're not sure, just leave it at the default."),
            T("모든 설정을 한곳에서 보려면 왼쪽 목록의 [[설정 한눈에 보기]]를 눌러요.", "To see every setting in one place, click [[All settings at a glance]] in the list on the left."),
            T("앨범창, 뷰어창, 썸네일 만들기, 움짤 만들기에서 {{F1}}을 누르면 그 화면에 맞는 설명이 바로 열려요.",
              "Press {{F1}} in an album window, the viewer, or while making a thumbnail or a GIF, and the explanation for that screen opens right away.")] });

        gettingStarted.Child("start.ask", AskAiTexts.Ask.Now).Add(new Part(_ => AskAiCard(),
            () => [AskAiTexts.Ask.Now, AskAiTexts.About.Now, AskAiTexts.AboutConnected.Now]));
        Add("all", T("설정 한눈에 보기", "All settings at a glance"));

        // ----- Browsing -----
        var browseGroup = Add("browse", T("파일 둘러보기", "Browsing files"));
        // (The chapter whose settings change most of what is seen comes first.)
        var browseLayout = browseGroup.Child("browse.layout", T("칸 모양·정렬·이어 보기", "Cell shape, sorting & resume"));
        var browseBasic = browseGroup.Child("browse.basic", T("기본 보기·선택·검색", "Browsing, selection & search"));
        var browseMove = browseGroup.Child("browse.move", T("옮기기·외장하드 꺼내기", "Moving & ejecting drives"));
        var browseSpeed = browseGroup.Child("browse.speed", T("미리 읽기·하드 깨우기", "Read-ahead & waking drives"));

        // ----- The queue: what is made or sent behind (moves, copies, GIFs, cuts, moving thumbnails, subtitles, AI edits) -----
        // A chapter of its own right after browsing; its cards are written below, among the browsing ones they came from.
        var queueGroup = Add("queue", T("대기열", "Queue"));
        var queueMake = queueGroup.Child("queue.make", T("언제·얼마나 빨리 만들지", "When & how fast to make"));
        var queueSend = queueGroup.Child("queue.send", T("파일 옮기기·복사", "Moving & copying files"));
        var queueCool = queueGroup.Child("queue.cool", T("하드 식히기", "Drive cooling"));
        // Where files are asked for: one line and a way to the chapter that decides when they are made.
        Card QueueLink() => new() {
            Title = T("언제 만들지는 대기열에서 정해요", "When they are made is set under Queue"),
            Lines = [T("영상을 보는 동안 쉴지, 보면서 천천히 만들지 고를 수 있어요.", "You can choose whether making rests while a video plays, or goes on slowly as you watch.")],
            Buttons = [(T("대기열 설정으로 이동", "Go to queue settings") + "  ›", () => Go("queue.make", AppSettings.MakeWhen.Key))],
        };

        var browse = browseBasic;
        browse.Add(new Card { Title = T("폴더를 열면 썸네일이 나타나요", "Open a folder and the thumbnails appear"), Lines = [
            T("폴더의 사진과 영상이 썸네일로 바둑판처럼 늘어서요. 위쪽 줄은 파일 탐색기와 같아요. ← 뒤로, → 앞으로, ↑ 위 폴더, ⟳ 새로 고침이 있고, 주소창에는 지금 위치가 보여요.",
              "A folder's photos and videos line up as thumbnails in a grid. The top row is the same as File Explorer: ← back, → forward, ↑ the folder above and ⟳ refresh, and the address bar shows where you are now."),
            T("주소창에서 폴더 이름을 누르면 그 폴더로 가고, 이름 뒤의 ›를 누르면 그 안의 폴더 목록이 나와요. 주소창의 빈 곳을 누르면(또는 {{Ctrl}} + {{L}}) 경로를 직접 입력하거나 붙여 넣을 수 있어요. {{Enter}}를 누르면 이동하고 {{Esc}}를 누르면 취소돼요.",
              "In the address bar, click a folder name to go to that folder, or click the › after a name to see the list of folders inside it. Click the empty part of the address bar (or press {{Ctrl}} + {{L}}) to type or paste a path. {{Enter}} goes there and {{Esc}} cancels."),
            T("썸네일에 마우스를 올리면 파일 이름 전체가 나와요.", "Point the mouse at a thumbnail and the whole file name appears."),
            T("썸네일을 만든 파일은 칸에 썸네일이 보여요.", "A file with a thumbnail shows the thumbnail in its tile."),
            T("폴더를 볼 때 왼쪽 아래의 [[전체]]는 모든 썸네일을, [[썸네일 O]]는 사용자님이 설정한 썸네일만, [[썸네일 X]]는 자동으로 설정된 썸네일만 보여 줘요. 여기서 X는 오류가 아니라 ‘아직 사용자님이 설정한 썸네일이 없다’는 뜻이에요.",
              "In a folder, [[All]] at the bottom left shows every thumbnail, [[With thumbnail]] shows only your thumbnails, and [[No thumbnail]] shows only automatic thumbnails."),
            T("아래쪽 가운데의 [[전체 모음]]은 [간직하기]에 추가한 폴더와 그 하위 폴더의 사진·영상을 썸네일이 있든 없든 모두 모아 보여 줘요. 그 옆의 [[썸네일 O 모음]]은 썸네일을 한곳에 모아 보여 주고, [[썸네일 X 모음]]은 아직 썸네일이 없는 파일만 모아 보여 줘요. 썸네일 X 모음은 추가한 폴더에서만 찾을지, 컴퓨터 전체에서 찾을지 고를 수 있어요.",
              "[[Everything]] at the bottom middle gathers every photo and video in the folders you added and their subfolders, with a thumbnail or not. Next to it, one collection gathers the thumbnails and one gathers only the files that have no thumbnail yet. You choose whether that last one looks only in the folders you added or on the whole computer."),
            T("전체 모음에서는 왼쪽 아래의 [[전체]]·[[썸네일 O]]·[[썸네일 X]] 대신 가운데의 세 버튼으로 나눠 봐요. 썸네일 O 모음에는 추가하지 않은 폴더에서 만든 썸네일도 함께 나와요.",
              "In Everything, the three buttons in the middle take the place of [[All]], [[With thumbnail]] and [[No thumbnail]] at the bottom left. The collection of thumbnails also shows thumbnails made in folders you have not added."),
            T("창 두 개를 나란히 띄울 때처럼 창이 좁아지면 아래쪽 버튼 이름이 짧아지거나 아이콘으로 바뀌어요. 마우스를 올리면 원래 이름이 나와요.",
              "When the window gets narrow, as when two windows are side by side, the names of the buttons at the bottom get shorter or turn into icons. Point the mouse at one to see its full name."),
            T("오른쪽 아래의 [[썸네일 크기]]를 누르면 고를 수 있는 크기가 펼쳐져요. 작은 칸·보통 칸·큰 칸·아주 큰 칸 중 지금 크기에 ✓가 있고, 아래 칸에 숫자를 직접 넣어도 돼요.",
              "Click [[Thumbnail size]] at the bottom right and the sizes open: small, medium, large and extra large, with a check on the one in use. You can also type any size in the box below them.")] });
        browse.Add(new Card { Title = T("파일 탐색기처럼 키보드로 움직여요", "Move around with the keyboard, like File Explorer"),
            Lines = [T("썸네일을 한 번 클릭하면 선택되고, 더블클릭하면 크게 열려요. 파일 탐색기와 같아요. 방향키를 누르면 아무것도 열지 않고 썸네일 사이를 이동해요.",
                "Click a thumbnail once to select it, and double-click to open it large. It is the same as File Explorer. The arrow keys move between thumbnails without opening anything.")],
            Keys = [K(T("썸네일 사이 이동", "Move between thumbnails"), "←", "→", "↑", "↓"), K(T("선택한 썸네일을 뷰어창으로 열기", "Open the selected thumbnail in the viewer"), "Enter"),
                K(T("맨 앞 썸네일 / 맨 끝 썸네일", "First / last thumbnail"), "Home", "End"), K(T("한 화면씩 위로 / 아래로", "One screen up / down"), "PageUp", "PageDown"),
                K(T("새로 고침: 폴더를 다시 읽어요", "Refresh: reads the folder again"), "F5")] });
        browse.Add(new Card { Title = T("여러 개를 한 번에 선택해요", "Select several at once"),
            Lines = [T("여러 썸네일을 선택한 다음 그중 하나를 오른쪽 클릭하면 복사, 태그 붙이기, 휴지통으로 보내기를 한꺼번에 할 수 있어요.",
                "Select several thumbnails, then right-click one of them to copy, tag or move them to the Recycle Bin all at once."),
                T("마우스만 쓸 때는 아래 줄의 [[선택하기]]를 누르면 돼요. 켜 두면 한 번 눌러 고르고, 다시 눌러 풀어요. 끄려면 한 번 더 누르거나 {{Esc}}를 눌러요.",
                  "With the mouse alone, click [[Select]] in the bottom row. While it is on, one click chooses a tile and another lets it go. Click it again or press {{Esc}} to turn it off.")],
            Keys = [K(T("썸네일을 하나씩 추가하거나 빼기", "Add or remove one thumbnail at a time"), "Ctrl+", T("클릭", "Click")), K(T("마지막에 선택한 썸네일부터 이 썸네일까지 모두 선택", "Select everything from the last selected thumbnail to this one"), "Shift+", T("클릭", "Click")),
                K(T("모두 선택", "Select all"), "Ctrl+", "A"), K(T("선택 해제", "Clear selection"), "Esc")] });
        browse = browseMove;
        browse.Add(new Card { Title = T("다른 폴더로 파일 옮기기", "Move files to another folder"),
            Lines = [T("그 파일의 썸네일과 태그도 함께 따라가서 원본과 이어진 그대로예요. {{Ctrl}}을 누른 채 놓으면 옮기지 않고 복사해요.",
                "The thumbnails and tags of a file go along with it, so their link to the original stays as it is. Hold {{Ctrl}} as you let go to copy instead of move."),
                T("옮길 폴더에 같은 이름의 파일이 이미 있으면 어떻게 할지 물어봐요. 바꾸기를 고르면 그 폴더에 있던 파일은 먼저 휴지통으로 가요. [[기존 파일 유지]]나 [[둘 다 남기기]]를 고를 수도 있어요. 묻지 않고 덮어쓰는 일은 없어요.",
                  "If the folder already has a file with the same name, you are asked what to do. Replacing sends the file that was there to the Recycle Bin first. You can also choose [[Keep the existing file]] or [[Keep both]]. Nothing is ever overwritten without asking."),
                T("잘못 옮겼다면 {{Ctrl}} + {{Z}}를 누르세요. 파일이 원래 자리로 돌아가요.", "If you moved something by mistake, press {{Ctrl}} + {{Z}}. The files go back to where they were.")],
            Steps = [T("{{Ctrl}} + {{N}}을 누르거나 위쪽 줄의 새 창 아이콘을 눌러요(좁은 창에서는 빈 곳을 오른쪽 클릭해 [[새 창]]). 지금 창 옆에 창이 하나 더 열려요.", "Press {{Ctrl}} + {{N}} or click the new window icon in the top row (in a narrow window, right-click an empty spot and choose [[New window]]). One more window opens next to this one."),
                T("새 창에서 파일을 옮겨 넣을 폴더를 열어요.", "In the new window, open the folder you want to move the files into."),
                T("처음 창에서 썸네일을 선택해 새 창으로 끌어다 놓아요. 놓기 전에 몇 개가 어디로 가는지 알려 줘요.", "In the first window, select thumbnails and drag them onto the new window. Before you let go it tells you how many go where.")],
            Keys = [K(T("창 하나 더 열기", "Open one more window"), "Ctrl+", "N"), K(T("방금 옮긴 것 되돌리기", "Undo the last move"), "Ctrl+", "Z")] });
        queueSend.Add(new Card { Title = T("파일 대기열: 다른 드라이브로 많이 보낼 때", "The file queue: sending a lot to another drive"), Lines = [
            T("옮기기와 복사는 모두 파일 대기열에 줄을 서요. 같은 하드에서 두 작업을 동시에 하면 둘 다 느려지기만 해서, 대기열은 같은 하드의 작업을 하나씩 차례로 해요. 보내는 동안에는 아래 줄에 [[⇄ 대기열]] 버튼이 보여요. 그 버튼을 누르면 파일 대기열이 열려요. 보내는 중에 마지막 창을 닫아도 창만 닫히고, 앱이 남은 파일을 마저 보낸 뒤 꺼져요. [[지금 그만두기]]를 눌렀거나 Windows가 꺼져서 끝내지 못한 작업은 다음에 켤 때 멈춘 채로 기다리고 있고, [[이어서]]를 누르면 멈춘 곳부터 계속해요.",
              "Every move and copy lines up in the file queue. Two jobs on the same hard drive at once only make both slow, so the queue never does that. While something is being sent, a [[⇄ Queue]] button shows in the bottom bar. Click it and the file queue opens. If you close the last window while files are being sent, only the windows close: the app finishes sending with no window, then ends. Jobs left unfinished because [[Stop now]] was clicked or Windows shut down wait there, paused, the next time you start it, and [[Go on]] continues them from where they stopped."),
            T("파일 대기열에서는 작업마다 얼마나 보냈는지, 속도가 얼마인지, 대략 얼마나 남았는지 볼 수 있어요. [[일시정지]]를 누르면 그 자리에서 멈추고, [[이어서]]를 누르면 같은 곳부터 계속해요. 기다리는 작업의 순서를 바꿀 수 있고, 아직 시작하지 않은 작업은 복사와 옮기기를 서로 바꿀 수 있어요.",
              "In the file queue you can see how far each job is, how fast it is going and about how long is left. [[Pause]] stops a job where it is and [[Go on]] continues from the same place. The order of jobs that are waiting can be changed, and a job that has not started can be changed between copy and move."),
            T("폴더도 안에 든 것까지 통째로 보낼 수 있어요. 안에 든 파일의 썸네일과 태그도 함께 따라가요.", "Folders go too, with everything inside them. The thumbnails and tags of the files inside follow them."),
            T("다른 드라이브로 옮길 때는 파일이 통째로 도착하고 썸네일과 태그까지 따라간 뒤에야 원본을 지워요. 중간에 드라이브가 빠지거나 프로그램이 꺼져도 원본은 원래 자리에 온전히 남아 있어요.",
              "When a file is moved to another drive, the original is deleted only after the whole file has arrived and its thumbnails and tags have followed. If the drive comes loose or the program closes in the middle, the original is still whole in its old place.")] });
        var drop = Of(AppSettings.DropAcross, T("다른 드라이브로 끌어다 놓으면 복사할까요, 옮길까요?", "When files are dragged to another drive, copy or move?"), 1,
            T("놓는 순간 작은 창이 [[복사]]할지 [[옮기기]]할지 물어봐요.", "A small window asks [[Copy]] or [[Move]] when you let go."),
            T("원본을 그 자리에 그대로 둬요. 파일 탐색기와 같은 방식이에요.", "The originals stay where they are. This is what File Explorer does."),
            T("다 도착한 파일부터 원본을 지우고, 썸네일과 태그도 함께 따라가요.", "Each original is deleted after it has arrived whole, and its thumbnails and tags go with it."));
        drop.Lines = [T("아무 키도 누르지 않고 끌어다 놓을 때의 설정이에요. 같은 드라이브 안에서는 언제나 옮겨요. 여기서 무엇을 고르든 {{Ctrl}}을 누른 채 놓으면 복사, {{Shift}}를 누른 채 놓으면 옮기기예요.",
            "This is for dragging without a key held. Within one drive, files always move. {{Ctrl}} held always copies and {{Shift}} held always moves, whatever is chosen here.")];
        browse.Add(drop);
        var verify = OnOff(AppSettings.VerifyCopies, T("보낸 파일이 원본과 똑같은지 확인할까요?", "Check that each copy is the same as the original?"),
            new Choice(T("하나하나 확인하기", "Check every copy"), T("보내는 시간이 두 배쯤 걸려요. 오래된 드라이브나 헐거운 케이블이 걱정될 때, 잃으면 안 되는 파일을 보낼 때 좋아요.", "Sending takes about twice as long. Good for an old drive, a loose cable, or files you can't afford to lose.")),
            new Choice(T("확인하지 않기", "Don't check"), T("평소 속도로 보내요.", "Files are sent at the usual speed.")), offFirst: true);
        verify.Gist = T("원본과 한 바이트씩 맞춰 안심되지만, 보내는 시간이 약 2배 걸려요.", "Compares every byte for safety, but sending takes about twice as long.");
        verify.Lines = [T("켜 두면 파일 대기열로 보낸 파일을 도착한 드라이브에서 다시 읽어, 원본과 한 바이트씩 비교해요. 옮기는 파일은 이 확인을 통과한 뒤에야 원래 자리에서 지워요. 복사본이 원본과 다르면 복사본을 버리고 원본은 그대로 두고 알려 줘요.",
            "When this is on, every file sent through the file queue is read back from the drive it went to and compared with the original, byte by byte. A file that is moved is deleted from its old place only after it has passed. If a copy is not the same, it is thrown away, the original stays, and you are told.")];
        queueSend.Add(verify);
        var cool = OnOff(AppSettings.CoolDrive, T("큰 옮기기 중간에 하드를 식혀 줄까요?", "Pause during large transfers to let the drive cool?"),
            new Choice(T("중간에 쉬어 식히기", "Rest to cool down"), T("파일과 파일 사이에서만 쉬어요. 반쯤 옮긴 파일은 남기지 않아요.", "Rests only between files. Never leaves a half-copied file.")),
            new Choice(T("쉬지 않고 보내기", "Don't rest"), T("끝날 때까지 쉬지 않고 계속 보내요.", "Keeps sending without resting.")));
        cool.Gist = T("큰 옮기기 중간에 하드의 열을 줄여 주지만, 쉬는 만큼 끝나는 시간이 늘어요.", "Lowers drive heat during long transfers, but finishing takes longer by the rest time.");
        cool.Lines = [AppSettings.CoolDrive.Description!.Now,
            T("쉬는 동안에는 파일 대기열에 남은 시간이 한 줄로 나오고, [[바로 이어서]]를 누르면 기다리지 않고 바로 계속해요. 쉬는 동안에도 영상을 보는 것은 막지 않아요.",
              "While resting, the file queue shows the time left on one line, and [[Resume now]] continues right away. Watching videos is not blocked during a rest.")];
        queueCool.Add(cool);
        var coolStart = Number(AppSettings.CoolStartTemp, T("몇 도가 되면 쉬기 시작할까요?", "At what temperature should it start resting?"), [50, 55, 60, 65], 4, "°C", v => Plain(v) + "°C",
            v => v == 50 ? T("더 자주 쉬어요", "Rests more often") : v == 65 ? T("덜 쉬어요", "Rests less often") : "");
        coolStart.Lines = [AppSettings.CoolStartTemp.Description!.Now];
        coolStart.Shown = () => AppState.Settings.Get(AppSettings.CoolDrive);
        coolStart.Under = AppSettings.CoolDrive.Key;
        queueCool.Add(coolStart);
        var coolTarget = Number(AppSettings.CoolTargetTemp, T("몇 도까지 식힌 뒤 이어서 할까요?", "Cool down to what temperature before going on?"), [40, 45, 50], 3, "°C", v => Plain(v) + "°C",
            v => v == 40 ? T("더 오래 식혀요", "Cools longer") : v == 50 ? T("짧게 쉬어요", "Shorter rest") : "");
        coolTarget.Lines = [AppSettings.CoolTargetTemp.Description!.Now];
        coolTarget.Shown = () => AppState.Settings.Get(AppSettings.CoolDrive);
        coolTarget.Under = AppSettings.CoolDrive.Key;
        queueCool.Add(coolTarget);
        var coolTau = Number(AppSettings.CoolTauMinutes, T("하드가 식는 속도 기준", "Drive cooling speed reference"), [10, 15, 20, 30], 4, T("분", "min"), v => T(Plain(v) + "분", Plain(v) + " min"),
            v => v == 10 ? T("빨리 식는 하드 · 짧게 쉬어요", "Cools fast · shorter rest") : v == 30 ? T("천천히 식는 하드 · 길게 쉬어요", "Cools slowly · longer rest") : "");
        coolTau.Lines = [AppSettings.CoolTauMinutes.Description!.Now];
        coolTau.Shown = () => AppState.Settings.Get(AppSettings.CoolDrive);
        coolTau.Under = AppSettings.CoolDrive.Key;
        queueCool.Add(coolTau);
        // When the files queued behind are made, and how much of the processor they may take while a video plays.
        var when = Of(AppSettings.MakeWhen, T("움짤·자르기 같은 파일은 언제 만들까요?", "When should files such as GIFs and cuts be made?"), 1,
            T("뷰어창에 영상이 열려 있으면 멈춰 두어도 새로 시작하지 않고, 만들던 것도 그 자리에 멈춰 둬요. 뷰어창을 닫거나 사진으로 넘기면 이어서 만들어요.",
                "While a video is open in the viewer, even paused, nothing new starts and what is being made stands still where it is. Close the viewer, or go on to a photo, and making goes on."),
            T("영상을 재생하는 동안에는 새로 시작하지 않고, 만들던 것도 그 자리에 멈춰 둬요. 영상을 멈추거나 창을 닫으면 이어서 만들어요.",
                "While a video plays nothing new starts, and what is being made stands still where it is. Pause the video or close its window and making goes on."),
            T("{{;}}나 [[만들기]]를 눌러도 바로 만들지 않고 대기열에 쌓아 둬요. 대기열 창의 [[모두 시작]]을 누르면 차례대로 만들어요. 재생 중에는 CPU를 조금씩 쓰고, 영상을 멈추거나 닫으면 제 속도로 만들어요.",
                "{{;}} or [[Make]] keeps it instead of making it at once. [[Start all]] in the queue window makes them in order. They run slowly during playback and at normal speed when paused or closed."),
            T("영상을 재생하는 동안에도 아래에서 정한 만큼만 CPU를 써서 천천히 만들어요. 그래픽 카드는 쓰지 않아요. 재생 중인 영상과 같은 하드에 있는 원본은 영상을 멈출 때까지 기다려요.",
                "Even while a video plays it is made slowly, using no more of the processor than set below, and without the graphics card. An original on the same drive as the video playing waits until the video is paused."));
        when.Gist = T("재생 중 쉬면 영상이 안 끊기고, 천천히 만들면 보는 중에도 진행되지만 CPU를 나눠 써요.", "Resting while playing keeps videos smooth; making slowly progresses during playback but shares CPU.");
        when.Lines = [AppSettings.MakeWhen.Description!.Now,
            T("아래 줄의 ‘만들 것 3개 · 45%’ 같은 글이 적힌 버튼을 누르고 [[대기열 열기]]를 누르면 대기열 창이 열려요. 거기서 하나씩 [[지금 만들기]], [[위로]]·[[아래로]], [[취소]]를 할 수 있어요. [[지금 만들기]]는 영상을 보는 중이어도 바로 만들어요. 앱을 꺼도 쌓아 둔 움짤과 자르기는 다음에 켤 때 이어서 만들어요.",
                "Click the button in the bottom row that reads something like ‘3 to make · 45%’, then [[Open the file queue]], and the queue window opens. There each one has [[Make now]], [[Earlier]] and [[Later]], and [[Cancel]]. [[Make now]] makes it at once even while a video plays. GIFs and cuts that wait are made the next time the app opens, if it was closed meanwhile."),
            T("움짤·자르기·파일 옮기기나 복사가 남은 채로 마지막 창을 닫으면 아래 ‘작업이 진행 중일 때 마지막 창을 닫으면’에서 고른 대로 해요.",
                "Closing the last window while GIFs, cuts, or files being moved or copied are still going does what is chosen below under ‘When you close the last window while work is running’.")];
        queueMake.Add(when);
        var closeWorking = Of(AppSettings.CloseWhileWorking, T("작업이 진행 중일 때 마지막 창을 닫으면 어떻게 할까요?", "What should happen when you close the last window while work is running?"), 1,
            T("닫을 때마다 트레이에서 계속할지, 작업을 중단하고 끝낼지, 창을 그대로 둘지 물어봐요.", "Each time, asks whether to keep going in the tray, stop the work and quit, or keep the window."),
            T("창은 바로 닫히고 작업 표시줄 오른쪽 아이콘으로 남아요. 아이콘을 누르면 진행을 보거나 [[창 다시 열기]], [[지금 그만두기]]를 누를 수 있어요. 다 끝나면 앱이 저절로 꺼져요. 처음 한 번만 Windows 알림으로 알려요.",
                "The windows go at once and the app stays as an icon at the right of the taskbar. Click it to see the progress, [[Open the window again]] or [[Stop now]]. The app quits by itself when everything is done. A Windows notification says so the first time only."),
            T("하던 작업을 멈추고 앱을 바로 꺼요.", "Stops the work and quits the app at once."));
        closeWorking.Gist = T("물어보면 한 번 더 누르지만, 트레이나 바로 종료로 정해 두면 묻지 않아요.", "Asking takes one more click; choosing the tray or quitting skips the question.");
        closeWorking.Lines = [AppSettings.CloseWhileWorking.Description!.Now,
            T("작업이 없으면 묻지 않고 바로 꺼져요. Windows를 끄거나 로그아웃할 때도 묻지 않아요.", "With no work running, the app quits without asking. Shutting down or signing out of Windows never asks either.")];
        queueMake.Add(closeWorking);
        var cpu = Number(AppSettings.MakeCpu, T("영상을 재생하면서 파일을 만들 때 CPU를 몇 %까지 쓸까요?", "How much of the processor may making use while a video plays?"), [2, 5, 10, 25], 4, "%", v => Plain(v) + "%",
            v => v == 2 ? T("가장 가볍게 · 가장 오래 걸려요", "Lightest · takes the longest") : v == 25 ? T("빨리 만들어요 · 영상이 끊길 수 있어요", "Made sooner · the video may stutter") : "");
        cpu.Gist = T("작을수록 영상이 덜 끊기지만, 파일 만드는 데 오래 걸려요.", "Smaller keeps playback smoother, but making files takes longer.");
        cpu.Lines = [AppSettings.MakeCpu.Description!.Now,
            T("컴퓨터 전체 CPU를 100%로 봤을 때의 값이에요. 예를 들어 CPU 작업 칸(코어·스레드)이 16개인 컴퓨터에서는 6%쯤이 한 칸만큼이에요.", "It is a share of the whole computer: on a 16-way CPU, about 6% is roughly one lane's worth.")];
        cpu.Shown = () => AppState.Settings.Get(AppSettings.MakeWhen) is AppSettings.MakeSlowly or AppSettings.MakeOnPress;
        cpu.Under = AppSettings.MakeWhen.Key;
        queueMake.Add(cpu);
        var press = Number(AppSettings.PressCpu, AppSettings.PressCpu.Title.Now, [5, 10, 15, 25], 4, "%", v => Plain(v) + "%");
        press.Shown = () => AppState.Settings.Get(AppSettings.MakeWhen) == AppSettings.MakeOnPress;
        press.Under = AppSettings.MakeWhen.Key;
        press.Lines = [T("처음에는 시작값과 상한 중 작은 값으로 시작해요. 장면을 놓치면 절반으로 줄이고, 매초 1%p씩 다시 올려요.", "Start at the lower of the initial share and the limit. Halve on a dropped frame and add one percentage point per second.")];
        queueMake.Add(press);
        var rest = Number(AppSettings.MakeRestAbove, T("전체 CPU 사용량이 몇 %를 넘으면 만들기를 잠시 멈출까요?", "Rest making while the whole computer is busier than what?"), [50, 70, 90, 100], 4, "%", v => Plain(v) + "%",
            v => v == 100 ? T("멈추지 않아요", "Never rests") : "");
        rest.Lines = [AppSettings.MakeRestAbove.Description!.Now];
        rest.Shown = () => AppState.Settings.Get(AppSettings.MakeWhen) is AppSettings.MakeSlowly or AppSettings.MakeOnPress;
        rest.Under = AppSettings.MakeWhen.Key;
        queueMake.Add(rest);
        browse = browseBasic;
        browse.Add(new Card { Title = T("이름 바꾸기, 삭제, 검색", "Rename, delete, search"), Lines = [
            T("오른쪽 위의 돋보기를 누르면(또는 {{Ctrl}} + {{F}}) 검색창이 열려요. 글자를 입력하면 이름에 그 글자가 들어간 파일만 남아요. #태그로도 찾을 수 있어요. {{Esc}}를 누르면 검색이 지워지고 검색창이 닫혀요.",
              "Click the magnifier at the top right (or press {{Ctrl}} + {{F}}) and the search box opens. Type something and only the files whose names contain it stay. #tag works too. Press {{Esc}} to clear the search and close the box."),
            T("돋보기 옆에 [[형식]]이 있어요. 누르면 이 폴더에 있는 파일 형식(JPG, PNG, MP4 …)과 개수가 보여요. 형식 하나를 누르면 그 형식만 보이고, 다른 형식을 누르면 더해지고, 다시 누르면 빠져요. [[모든 형식]]을 누르면 다시 전부 보여요.",
              "Next to the magnifier is [[Format]]. Click it to see the file types in this folder and how many of each (JPG, PNG, MP4 …). Click a type and only that type shows; click another to add it, and click it again to take it out. [[All formats]] shows everything again."),
            T("썸네일을 오른쪽 클릭하면 나오는 [[정보 보기]]는 크기·날짜 같은 정보를 보여 줘요.", "[[Details]] in a thumbnail's right-click menu shows information such as its size and date.")],
            Keys = [K(T("선택한 파일의 이름을 바꿔요. 썸네일과 태그는 그대로 따라가요.", "Renames the selected file. Its thumbnails and tags stay with it."), "F2"),
                K(T("휴지통으로 보내요. 휴지통에서 복원할 수 있어요.", "Moves it to the Recycle Bin. You can restore it from the Recycle Bin."), "Delete")] });
        browse.Add(new Card { Title = T("여러 개 한 번에 선택하기: 오른쪽 버튼을 누른 채 끌기", "Select many at once: hold the right button and drag"), Lines = [
            T("마우스 오른쪽 버튼을 누른 채 썸네일 위로 끌어 보세요. 사각형이 생기고, 사각형에 닿은 썸네일이 모두 선택돼요. 썸네일끼리 붙어 있어서 썸네일 위에서 바로 시작해도 돼요. (앨범 플레이어만의 방식이에요. 파일 탐색기처럼 빈 곳에서 왼쪽 버튼으로 끌어도 돼요.)",
              "Hold the right mouse button and drag over the thumbnails. A rectangle appears, and every thumbnail it touches is selected. The thumbnails sit close together, so you can start right on a thumbnail. (This is Album Player's own way. Dragging with the left button from an empty spot, as in File Explorer, works too.)"),
            T("{{Ctrl}}을 누른 채 끌면 이미 선택한 것에 추가돼요. 위쪽이나 아래쪽 끝으로 끌면 화면이 따라서 스크롤돼요. 끌지 않고 오른쪽 클릭만 하면 평소처럼 메뉴가 나와요.",
              "Hold {{Ctrl}} while dragging to add to what is already selected. Drag to the top or bottom edge and the screen scrolls along. A right-click without dragging opens the menu as usual.")] });
        browse.Add(new Card { Title = T("파일 복사·잘라내기·붙여넣기", "Copy, cut and paste files"), Lines = [
            T("{{Ctrl}} + {{C}}는 선택한 파일 복사, {{Ctrl}} + {{X}}는 잘라내기, {{Ctrl}} + {{V}}는 지금 보고 있는 폴더에 붙여넣기예요. 파일 탐색기와 방식이 같아서 탐색기나 다른 창과도 파일을 주고받을 수 있어요. 파일을 옮기면 썸네일과 태그도 따라가고, {{Ctrl}} + {{Z}}로 되돌릴 수 있어요.",
              "{{Ctrl}} + {{C}} copies the selected files, {{Ctrl}} + {{X}} cuts them, and {{Ctrl}} + {{V}} pastes into the folder you're looking at. It works the same way as File Explorer, so you can pass files back and forth with File Explorer and other windows. When files move, their thumbnails and tags go along, and {{Ctrl}} + {{Z}} undoes it.")] });
        browse.Add(new Card { Title = T("오른쪽 클릭 메뉴", "The right-click menu"), Lines = [
            T("파일이나 폴더를 오른쪽 클릭하면 앨범 플레이어 메뉴가 먼저 나오고, 구분선 아래에 파일 탐색기의 메뉴가 나와요(연결 프로그램, 압축, 속성 등). 빈 곳을 오른쪽 클릭하면 그 폴더의 메뉴가 나와요. 새로 고침, 썸네일 크기, 정렬, 붙여넣기 등이 있어요.",
              "Right-click a file or folder and Album Player's menu comes first, then, below a dividing line, File Explorer's menu (Open with, Compress, Properties and so on). Right-click an empty spot and the folder's menu appears: Refresh, the thumbnail size, sorting, Paste and so on.")] });
        var explorerMenuStyle = Of(AppSettings.ExplorerMenuStyle,
            T("오른쪽 클릭 메뉴에서 Windows 탐색기 메뉴를 어떻게 보여 줄까요?", "How should the Windows Explorer menu appear on right-click?"), 1,
            T("앨범 플레이어 메뉴가 바로 열리고, 아래의 [Windows 탐색기 메뉴 ▸]에 마우스를 올리면 탐색기 항목들이 옆으로 펼쳐져요. 메뉴가 열린 뒤 크기나 위치가 갑자기 바뀌지 않아요.",
              "Album Player's menu opens right away, and hovering over [Windows Explorer menu ▸] opens File Explorer's items to the side. The open menu never jumps or resizes."),
            T("Windows 탐색기 메뉴를 다 불러온 뒤 한 번에 펼쳐서 보여 줘요. 열릴 때 잠깐(0.5~1초쯤) 기다릴 수 있지만, 열린 뒤 갑자기 길어지지 않아요.",
              "Waits until File Explorer's menu is ready and shows everything together in one list. Opening may take about 0.5–1 second, and the menu never resizes after opening."));
        explorerMenuStyle.Lines = [
            T("Windows 탐색기의 오른쪽 클릭 메뉴(연결 프로그램, 압축, 속성 등)는 다른 프로그램들이 끼어들어 불러오는 데 잠깐 시간이 걸려요. 기본 방식은 하위 메뉴 안에 넣어 두어 메뉴가 바로 뜨면서도 크기가 흔들리지 않게 해요.",
              "File Explorer's right-click menu (Open with, Compress, Properties, etc.) takes a moment to load because other programs hook into it. By default it is tucked into a submenu so the menu opens right away without jumping.")];
        browse.Add(explorerMenuStyle);
        browse.Add(new Card { Title = T("파일 탐색기 같은 왼쪽 폴더 트리", "A folder tree on the left, like File Explorer"), Lines = [
            T("맨 왼쪽 위 버튼을 누르면(또는 {{Ctrl}} + {{T}}) 폴더 트리가 열리고 닫혀요. 맨 위에는 [간직하기]에 추가한 폴더들이 하드별로 모여 있고, 그 아래는 파일 탐색기와 같아요. 고정한 폴더, 내 PC와 드라이브, 네트워크가 있어요.",
              "Click the button at the very top left (or press {{Ctrl}} + {{T}}) to open and close the folder tree. The folders you added are at the top, drive by drive, and below them is the same as File Explorer: your pinned folders, This PC with its drives, and the network."),
            T("폴더를 누르면 그 폴더가 열리고, ▸를 누르면 안의 폴더가 펼쳐져요. [간직하기]에 추가하지 않은 폴더도 이렇게 바로 열 수 있어요. 파일을 트리의 폴더 위로 끌어다 놓으면 그 폴더로 보내요.",
              "Click a folder to open it, and click ▸ to unfold the folders inside. Folders you haven't added can be opened this way too. Drag files onto a folder in the tree to send them there."),
            T("추가한 폴더를 오른쪽 클릭하고 [[하위 폴더까지 한 번에 보기]]를 누르면, 그 폴더와 그 안의 모든 폴더에 있는 사진·영상이 한 화면에 모여요.",
              "Right-click a folder you added and click [[Show subfolders too, in one page]]: the photos and videos of that folder and of every folder inside it show together on one screen."),
            T("특정폴더만 모아 보기: [간직하기] 아래 폴더를 보다가 주소창 끝의 [[＋ 함께 보기]]에서 다른 폴더를 고르거나, 트리의 다른 폴더를 {{Ctrl}}을 누른 채 클릭하면 두 폴더의 파일이 한 화면에 모여요. 더 고를수록 늘고, 다른 하드의 폴더도 섞을 수 있어요. 같은 폴더를 다시 {{Ctrl}} + 클릭하거나 주소창의 이름 옆 ✕를 누르면 빠지고, 하나만 남으면 보통 폴더 보기로 돌아가요. 오른쪽 클릭 메뉴의 [[이 폴더도 함께 보기]]도 같아요. 모아 보는 중에는 주소창의 [[하위 폴더 포함]]으로 하위 폴더의 파일까지 볼지 바로 바꿔요(처음 모을 때는 켜져 있어요. 아래 설정에서 바꿔요). 정렬과 섞기가 다 되고, 주소창의 [[이 조합 저장]]으로 이름을 붙이면 트리에서 다시 열 수 있어요. 조합을 지워도 폴더와 파일은 그대로예요.",
              "View only certain folders together: while you're looking at a folder under [Album Player], choose another folder from [[＋ View together]] at the end of the address bar, or hold {{Ctrl}} and click another folder in the tree, and the files of both show on one screen. Each one you add joins them, and folders on other drives can be mixed in. {{Ctrl}} + click the same folder again, or click ✕ beside its name in the address bar, to take it out; with one left it's a plain folder view again. [[Show this folder here too]] in the right-click menu does the same. While they are shown, [[With subfolders]] in the address bar switches the files of their subfolders in or out at once (it starts on; change that in the setting below). Every sort works, shuffle too, and [[Save this set]] in the address bar gives the set a name so you can open it again from the tree. Deleting a set leaves the folders and files as they are."),
            T("트리의 오른쪽 경계선을 끌면 너비가 바뀌어요. 열어 뒀는지, 너비, 접어 둔 항목은 다음에 켜도 그대로예요.",
              "Drag the right border of the tree to change its width. Whether it is open, its width and the groups you folded stay the same the next time you start.")] });
        browse = browseMove;
        browse.Add(new Card { Title = T("외장하드 남은 용량과 꺼내기", "External drives: room left and taking them out"), Lines = [
            T("추가한 폴더는 하드별로 모이고, 하드마다 남은 용량이 보여요. 하드 줄을 누르면 추가한 폴더가 펼쳐지고, 줄을 끌면 하드 순서를 바꿀 수 있어요. 외장하드 꺼내기 목록에는 빠르게 연결됐는지 느리게 연결됐는지도 나와요.", "The folders you added are grouped by drive, each with the room it has left. Click a drive to unfold its folders, and drag it to change the order of the drives. The list of drives to eject also says whether a drive is connected fast or slowly."),
            T("위쪽 줄의 꺼내기 버튼을 누르면 꺼낼 수 있는 외장하드 목록이 나와요. [[꺼내기]]로 하나씩, [[모두 꺼내기]]로 한꺼번에 꺼내요. ‘이제 뽑아도 돼요’가 나온 다음 뽑으면 돼요. 아직 쓰는 중이면 무엇 때문인지 알려 줘요.",
              "The eject button in the top row opens the list of drives that can be taken out: [[Eject]] for one, [[Eject all]] for all of them. Unplug a drive once it says ‘You can unplug it now’. If it is still in use, it says what for."),
            T("비슷하게 생긴 외장하드가 여러 개일 때는 목록의 [[깜빡이기]]를 눌러 보세요. 그 하드를 읽기 전용으로 짧게 읽었다 쉬었다 해서 불빛을 깜빡여 어느 하드인지 알려 줘요. 잠든 하드는 깨어나고, 불빛이 없거나 전원 불만 있는 하드는 안 보일 수 있어요. 그 하드에서 영상을 재생하거나 파일을 옮기는 중에는 동작하지 않아요.",
              "When you have several similar-looking drives, click [[Blink]] in the list: it reads the drive in short read-only bursts so its light blinks. A sleeping drive wakes up, and a drive with no activity light won't show it. It does not run while a video is playing or files are being moved on that drive.")] });
        browse = browseLayout;
        browse.Add(OnOff(AppSettings.FoldersBelow, T("하위폴더는 어디에 보여 줄까요?", "Where should the subfolders be shown?"),
            new Choice(T("사진 아래", "Below the photos"), T("사진이 먼저 나오고, 하위폴더는 아래에 있어요.", "Photos come first, and the subfolders are below.")),
            new Choice(T("사진 위", "Above the photos"), T("파일 탐색기처럼 하위폴더가 먼저 나와요.", "Subfolders come first, like File Explorer.")), offFirst: true));
        ((Setting)browse.Items[^1]).Lines = [T("폴더 안의 하위폴더는 사진과 섞이지 않고, 가로줄로 구분된 폴더 영역에 따로 모여요. 그 줄의 [[보기]]를 누르면 파일 탐색기처럼 보기 방식을 바꿀 수 있어요.",
            "The subfolders in a folder are not mixed with the photos; they gather in their own folders area, set apart by a horizontal line. Click [[View]] on that line to change how they look, as in File Explorer.")];
        browse.Add(new Setting { Id = "folderView", LagAt = _ => Lags.None, Title = T("하위폴더를 어떤 방식으로 보여 줄까요?", "In what view should the subfolders be shown?"), Columns = 2, Default = 1,
            Lines = [T("파일 탐색기의 [보기] 메뉴와 같은 방식들이에요.", "These are the same views as File Explorer's [View] menu.")],
            Choices = [new(FolderTexts.ViewExtraLarge.Now), new(FolderTexts.ViewLarge.Now), new(FolderTexts.ViewMedium.Now), new(FolderTexts.ViewSmall.Now), new(FolderTexts.ViewList.Now),
                new(FolderTexts.ViewDetails.Now, T("이름과 수정한 날짜가 열로 나뉘어 보여요.", "The name and the date modified show in columns.")), new(FolderTexts.ViewTiles.Now), new(FolderTexts.ViewContent.Now)],
            Get = () => AppState.Settings.UiNumber("folderView", 1, 0, 7),
            Set = i => { AppState.Remember("folderView", i.ToString(System.Globalization.CultureInfo.InvariantCulture)); foreach (var window in FolderWindows.Open_) window.Pane.ViewChanged(); } });
        string[] sorts = [nameof(SortKind.Name), nameof(SortKind.Modified), nameof(SortKind.Size), nameof(SortKind.Type), nameof(SortKind.CoverOrder), nameof(SortKind.SubtitleOrder), nameof(SortKind.RecentlyViewed)];
        browse.Add(new Setting { Id = "sort", LagAt = _ => Lags.None, Title = T("썸네일을 어떤 순서로 정렬할까요?", "In what order should the thumbnails be sorted?"), Default = 4,
            Lines = [T("오른쪽 아래의 정렬 버튼으로도 똑같이 바꿀 수 있어요.", "The sort button at the bottom right changes it in the same way.")],
            Choices = [
                new(FolderTexts.SortName.Now, T("이름의 가나다·ABC 순서예요. 이름 속 숫자는 크기대로 비교해서 2가 10보다 앞에 와요.", "In alphabetical order of the names. Numbers in a name are compared by size, so 2 comes before 10.")),
                new(FolderTexts.SortModified.Now, T("파일이 마지막으로 저장되거나 수정된 날짜 순서예요. 파일 탐색기의 ‘수정한 날짜’와 같아요.", "In order of the date each file was last saved or changed. It is the same as ‘Date modified’ in File Explorer.")),
                new(FolderTexts.SortSize.Now, T("파일 용량(MB) 순서예요.", "In order of file size (MB).")),
                new(FolderTexts.SortType.Now, T("같은 종류끼리 모여요. GIF는 GIF끼리, JPG는 JPG끼리, MP4는 MP4끼리 모여 있어요.", "Files of the same kind gather together: GIFs with GIFs, JPGs with JPGs, MP4s with MP4s.")),
                new(FolderTexts.SortCover.Now, T("썸네일을 만든 시간 순서예요. 자동으로 설정된 썸네일은 맨 뒤에 와요.", "In order of the time each thumbnail was made. Automatic thumbnails come last.")),
                new(FolderTexts.SortSubtitle.Now, FolderTexts.SubtitleOrderTip.Now),
                new(FolderTexts.SortRecent.Now, T("뷰어창에서 최근에 본 파일이 앞에 와요. 보지 않은 파일은 그 뒤에 이름순으로 놓여요.", "The files you viewed most recently come first. Files not viewed follow in order of name."))],
            Get = () => At(sorts, FolderWindow.ReadSort().Sort.ToString()),
            Set = i => { var kind = Enum.Parse<SortKind>(sorts[i]); if (kind != FolderWindow.ReadSort().Sort) FolderWindow.SortAll(kind, ViewQuery.NaturalDirection(kind)); },
            Tips = [T("[[섞기]]는 정렬 메뉴 맨 아래에 있어요. 섞으면 그 창에서는 다른 폴더로 가도 섞인 순서로 보이고, 정렬을 고르면 풀려요.", "[[Shuffle]] is at the very bottom of the sort menu. That window then shows other folders shuffled too, until a sort is chosen."),
                T("정렬은 모든 폴더에 똑같이 적용돼요.", "The sort applies to every folder in the same way.")] });
        browse.Add(new Setting { Id = "direction", LagAt = _ => Lags.None, Title = T("어느 쪽부터 보여 줄까요?", "Which end should come first?"), Columns = 2, Default = 1,
            Lines = [T("아래 선택지는 위에서 고른 정렬 기준에 맞춰 바뀌어요.", "The choices below change to fit the sort chosen above.")],
            Choices = [new(FolderTexts.Direction(FolderWindow.ReadSort().Sort, false).Now), new(FolderTexts.Direction(FolderWindow.ReadSort().Sort, true).Now)],
            TitleOf = i => FolderTexts.Direction(FolderWindow.ReadSort().Sort, i == 1).Now,
            Get = () => FolderWindow.ReadSort().Descending ? 1 : 0,
            Set = i => FolderWindow.SortAll(FolderWindow.ReadSort().Sort, i == 1),
            Tips = [T("위에서 정렬 기준을 바꾸면 그 기준에 맞는 쪽으로 같이 바뀌어요.", "Changing the sort above also changes this to the side that suits it.")] });
        var even = Of(AppSettings.ShuffleTogether, T("특정폴더만 모아 볼 때 어떻게 섞을까요?", "How should certain folders viewed together be shuffled?"), 2,
            T("모든 파일을 한데 섞어요. 파일이 많은 폴더가 많이 나와요.", "All the files are shuffled as one heap. A folder with many files shows up a lot."),
            T("폴더마다 하나씩 돌아가며 나와요. 파일이 적은 폴더도 앞쪽에 고르게 보여요.", "One file of each folder comes in turn, so a folder with few files shows up near the top too."));
        even.Lines = [T("순서를 섞었을 때만 쓰여요. 섞은 다음에는 정렬 버튼의 목록에서도 바로 고를 수 있어요.", "Used only when the order is shuffled. Once it is, you can also choose this right in the sort button's list.")];
        var deep = OnOff(AppSettings.TogetherDeep, T("특정폴더만 모아 볼 때 하위 폴더도 함께 볼까요?", "When certain folders are viewed together, show their subfolders too?"),
            T("고른 폴더 안의 하위 폴더에 있는 파일도 함께 모여요.", "The files in the subfolders of the chosen folders gather too."),
            T("고른 폴더에 바로 들어 있는 파일만 모여요.", "Only the files right in the chosen folders gather."));
        deep.Lines = [T("폴더를 새로 모을 때 처음 모습이에요. 모아 보는 중에는 주소창의 [하위 폴더 포함]으로 바로 바꿀 수 있어요. 저장한 조합은 저장할 때 모습대로 열려요.",
            "This is how folders gathered anew start. While they are shown, [With subfolders] in the address bar changes it at once. A saved set opens as it was saved.")];
        browse.Add(even);
        browse.Add(deep);
        // (picking up where a folder was left, and the files looked at.)
        var resume = OnOff(AppSettings.ResumeOn, T("껐다 켜도 폴더마다 보던 곳을 이어서 볼까요?", "Pick up where you left off in each folder, after a restart too?"),
            T("섞은 폴더는 같은 차례로 섞여 있고, 뷰어창에서 마지막으로 본 파일까지 내려가 그 파일이 골라져 있어요.", "A shuffled folder is shuffled the same way, scrolled down to the file you viewed last in the viewer, with it chosen."),
            T("기억하지 않아요. 앱을 켜면 정렬한 순서로 처음부터 보여요.", "Nothing is remembered. After a restart folders show sorted, from the top."));
        resume.Gist = T("껐다 켜도 폴더별 섞은 순서와 마지막 파일을 이어 보지만, C: 기록에 폴더마다 한 줄씩 남아요.", "Picks up each folder's shuffle and last file after a restart; keeps one line per folder on C:.");
        resume.Lines = [AppSettings.ResumeOn.Description!.Now,
            T("섞은 폴더는 다른 폴더에 갔다 와도 그 폴더의 섞은 차례로 보여요. 거기서 정렬을 고르면 그 폴더는 정렬한 순서로 기억해요. 뒤로·앞으로 버튼으로 돌아오면 보던 자리 그대로예요.",
                "A shuffled folder shows in its own shuffled order when you come back from another folder. Choose a sort there and that folder is remembered sorted. Coming back with Back or Forward shows it as you left it.")];
        browse.Add(resume);
        var resumeCount = Number(AppSettings.ResumePlaces, T("몇 개 폴더까지 기억할까요?", "How many folders should be remembered?"), [50, 200, 1000, 5000], 4, T("개", "folders"), Plain);
        resumeCount.Lines = [AppSettings.ResumePlaces.Description!.Now];
        resumeCount.Shown = () => AppState.Settings.Get(AppSettings.ResumeOn);
        resumeCount.Under = AppSettings.ResumeOn.Key;
        browse.Add(resumeCount);
        var recent = OnOff(AppSettings.RecentOn, T("뷰어창에서 본 파일을 기억할까요?", "Remember the files you view?"),
            T("정렬에서 [최근 본 순서]를 고르면 최근에 본 파일이 앞에 와요.", "Choose [Recently viewed] in the sort list to put the files you viewed last first."),
            T("더 기억하지 않아요. [최근 본 순서]에서는 이름순으로만 놓여요. 이미 기억한 것은 아래 [[최근 본 것 지우기]]로 지워요.", "Nothing more is remembered. [Recently viewed] then orders by name only. To delete what was remembered, use [[Clear recently viewed]] below."));
        recent.Gist = T("[최근 본 순서]로 정렬할 수 있지만, C: 기록에 본 목록이 남아요.", "Lets you sort by [Recently viewed]; keeps the list on C:.");
        recent.Lines = [T("정렬 버튼에서 [최근 본 순서]를 고르면 어느 폴더에서든 최근에 본 파일이 앞에 와요. 보는 동안에는 순서가 바뀌지 않고, 새로 고침({{F5}})하거나 다시 들어오면 새로 본 것이 앞에 와요.",
                "Choose [Recently viewed] with the sort button and, in any folder, the files you viewed last come first. The order stays still while you look; refresh ({{F5}}) or come in again and what you viewed since comes first."),
            T("이 컴퓨터의 기록(C 드라이브)에만 저장하고 어디에도 보내지 않아요.", "Kept in the records on this computer (drive C) only, and sent nowhere.")];
        recent.Extra = (_, _) => {
            var note = Words(T("뷰어창에서 본 파일 목록과, 폴더마다 마지막으로 본 파일을 지워요. 폴더마다 섞은 차례는 남아요. 파일은 그대로예요.",
                "Deletes the list of files viewed in the viewer and, for every folder, the file viewed last. The shuffled order of each folder stays. The files stay as they are."), 12.5, true);
            note.Margin = new Avalonia.Thickness(0, 10, 0, 6);
            var btn = Press(PlaceTexts.ClearRecent.Now, ClearRecent);
            btn.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            return new Avalonia.Controls.StackPanel { Children = { note, btn } };
        };
        browse.Add(recent);
        var recentCount = Number(AppSettings.RecentCount, T("최근 본 것을 몇 개까지 기억할까요?", "How many viewed files should be remembered?"), [50, 100, 500, 2000], 4, T("개", "files"), Plain);
        recentCount.Lines = [AppSettings.RecentCount.Description!.Now];
        recentCount.Shown = () => AppState.Settings.Get(AppSettings.RecentOn);
        recentCount.Under = AppSettings.RecentOn.Key;
        browse.Add(recentCount);
        var names = Of(AppSettings.TileNames, T("썸네일 아래에 파일 이름을 보여 줄까요?", "Show the file name under each thumbnail?"), 2,
            T("그림만 보여요. 썸네일에 마우스를 올리면 이름이 나와요.", "Only the pictures show. Point at a thumbnail and its name appears."),
            T("긴 이름은 뒷부분이 ‘…’로 줄어요. 마우스를 올리면 전체 이름이 보여요.", "A long name is shortened with ‘…’ at the end. Point at the tile to see the whole name."),
            T("웬만한 이름은 다 들어가요. 더 길면 ‘…’로 줄어요.", "Most names fit. Longer ones are shortened with ‘…’."),
            T("이름을 끝까지 보여 줘요.", "The name shows to the end."));
        names.Lines = [T("이름은 그림 아래의 별도 줄에 나와서 썸네일을 가리지 않아요.", "The name appears on a separate line under the picture, so it doesn't cover the thumbnail.")];
        browse.Add(names);
        var mark = Of(AppSettings.TileMark, T("썸네일 오른쪽 아래에 무엇을 보여 줄까요?", "What should show at the bottom right of each thumbnail?"), 3,
            T("mp4, webp, jpg처럼 원본의 형식이 보여요.", "The original's type, such as mp4, webp or jpg."),
            T("동영상에만 세모 표시가 보여요.", "Only videos get a triangle."),
            T("그림만 보여요.", "Only the pictures show."));
        mark.Lines = [T("사용자님이 설정한 썸네일에도 원본의 형식이 나와요. 아주 작은 썸네일에는 안 나와요.", "Your thumbnails also show the original's type. Very small thumbnails don't show it.")];
        browse.Add(mark);
        var shape = Of(AppSettings.TileShape, T("바둑판 칸은 어떤 모양으로 할까요?", "What shape should the grid's cells be?"), 3,
            T("세로로 찍은 휴대폰 영상·짤이 크게 보여요.", "Tall phone videos and pictures show big."),
            T("세로·가로가 섞여 있을 때 무난해요. 인스타그램 프로필 칸과 같은 모양이에요.", "Easy-going when tall and wide ones are mixed. The same shape as an Instagram profile."),
            T("세로·가로가 비슷한 크기로 보여요.", "Tall and wide ones show at about the same size."));
        shape.Lines = [T("칸 모양을 바꿔도 만든 썸네일은 칸 안에 다 보여요. 칸과 비율이 거의 같은 썸네일만 얇은 여백이 안 남게 조금 키워서, 가장자리가 아주 조금 가려져요(모두 합쳐 6%까지). 저장된 썸네일은 그대로예요. 썸네일을 아직 안 만든 사진과 영상은 바로 아래에서 고른 대로 보여요.", "Whatever shape you choose, the thumbnails you made are shown whole inside the cells. Only one that has almost the shape of its cells is shown a little bigger, so that no thin line stays empty, and a very little of its edges is not seen (6% at most in all). The saved thumbnails stay as they are. Photos and videos without a thumbnail show as chosen right below.")];
        browse.Add(shape);
        var fill = OnOff(AppSettings.FillTiles, T("썸네일을 안 만든 것은 칸에 어떻게 보여 줄까요?", "How should what has no thumbnail yet show in its cells?"),
            new Choice(T("칸에 꽉 채우기", "Fill the cells"), T("빈 띠 없이 칸을 꽉 채워요. 가장자리가 조금 안 보여요.", "The cells are filled, with no empty band. A little of the edges is not seen.")),
            new Choice(T("잘리지 않게", "Show all of it"), T("사진 전체가 보이고, 남는 곳은 옅은 색으로 채워요.", "All of the picture shows, and the room left over is a pale color.")));
        fill.Gist = T("빈 띠 없이 칸이 깔끔하게 차지만, 사진 가장자리가 조금 가려져요.", "Fills cells cleanly with no empty bands, but hides a little of the edges.");
        fill.Lines = [T("썸네일을 아직 안 만든 사진과 영상을 칸에 보여 주는 방법이에요. 꽉 채울 때 좌우가 넘치면 양쪽을 똑같이 가리고, 위아래가 넘치면 위쪽은 조금, 아래쪽은 더 많이 가려요. 얼굴이 보통 위쪽에 있어서요. 원본 파일은 그대로예요.",
            "This is how photos and videos without a thumbnail show in their cells. Filled, what sticks out left and right is hidden equally on both sides; what sticks out above and below is hidden a little above and more below, because faces are usually in the upper part. The files themselves stay as they are."),
            T("웹툰, 긴 캡처, 파노라마처럼 아주 길쭉한 것은 꽉 채우면 너무 많이 가려져서 늘 다 보여 줘요. 만든 썸네일은 고른 모양 그대로 보이고, 비슷한 사진 모음에서는 견주기 쉽게 늘 다 보여 줘요.",
              "Very long ones, such as a webtoon, a long screenshot or a panorama, would lose too much, so they always show whole. The thumbnails you made show in the shape you chose, and the similar-photos collection always shows all of each picture, to compare them.")];
        browse.Add(fill);
        var wide = OnOff(AppSettings.WideTiles, T("가로로 긴 것은 칸 여러 개에 보여 줄까요?", "Should wide pictures take more cells?"),
            new Choice(T("칸 여러 개 (켜기)", "More cells (on)"), T("가로로 긴 사진·영상·썸네일은 비율에 가장 잘 맞게 칸 1~3개를 합쳐서 크게 보여 줘요.", "A wide photo, video or thumbnail takes the number of cells (1 to 3) it fills best.")),
            new Choice(T("칸 하나 (끄기)", "One cell (off)"), T("모든 파일이 칸 하나씩이에요. 가로로 긴 것은 작게 보여요.", "Every file takes one cell; wide ones show smaller.")));
        wide.Gist = T("가로로 긴 그림이 1~3칸으로 크게 보이지만, 줄 끝에 빈칸이 생길 수 있어요.", "Wide pictures show bigger across 1–3 cells, but may leave empty cells at row ends.");
        wide.Lines = [T("가로로 긴 것은 칸을 나란히 차지해서, 가는 띠처럼 작게 보이지 않고 크게 보이게 할 수 있어요. 한 줄에 칸이 3개보다 적으면 한 칸씩만 써요.",
            "A wide one can take cells side by side, so it shows big instead of as a thin strip. With fewer than 3 cells in a row every picture takes one.")];
        browse.Add(wide);
        var gaps = Of(AppSettings.FillGaps, T("가로로 긴 것 때문에 줄 끝이 비면 어떻게 할까요?", "When a wide one leaves a cell empty at the end of a row?"), 1,
            T("가까이 있는 것끼리 자리를 조금 바꿔 빈칸을 없애요. 한 파일의 썸네일은 늘 붙어 있고, 차지하는 칸 수도 그대로예요. 그래도 빈칸이 남으면 앨범창의 열 수를 하나 늘리거나 줄여요(예: 7열을 6열이나 8열로). 칸이 조금 커지거나 작아지지만 9:16 같은 모양은 그대로예요.",
              "Tiles near each other swap places a little, so that no cell stays empty. The thumbnails of one file always stay together and take as many cells as before. If cells still stay empty, the number of columns in the album window goes up or down by one (for example, 7 columns become 6 or 8). The tiles get a little bigger or smaller, but a shape such as 9:16 stays the same."),
            T("바로 다음 파일을 빈칸에 놓아요.", "The very next file goes into the empty cell."),
            T("순서를 그대로 지키고 줄 끝을 비워 둬요.", "The order stays exactly as it is and the cell stays empty."),
            T("순서를 그대로 지키고 빈칸도 없어요. 넓은 칸을 남은 칸 수만큼 좁히거나, 빈칸 바로 앞 칸을 줄 끝까지 넓히고 넓은 칸은 다음 줄로 보내요. 둘 가운데 그림이 덜 잘리는 쪽을 앱이 골라요.",
              "The order stays exactly as it is and no cell stays empty. The wide tile is made as narrow as the cells left, or the tile right before the empty cells is made as wide as the rest of the row and the wide one goes to the next row. The app picks whichever cuts less of the picture."));
        gaps.Gist = T("빈칸을 채우면 깔끔해지지만, 순서가 조금 바뀌거나 그림 가장자리가 더 가려질 수 있어요.", "Filling gaps looks tidier, but may slightly shift order or crop more of the edges.");
        gaps.Lines = [T("넓은 칸은 줄 끝에 걸리면 다음 줄로 넘어가고 그 자리가 빌 수 있어요. 순서를 섞었을 때는 무엇을 골라도 늘 자리를 바꿔 채워요.", "A wide tile that does not fit at the end of a row goes to the next row and can leave that cell empty. In a shuffled order places are always swapped, whichever you choose here."),
            T("잘라서 맞출 때 썸네일을 안 만든 사진과 영상은 가장자리를 가려서 칸을 꽉 채워요(위에서 ‘잘리지 않게’를 골랐으면 가리지 않아요). 만든 썸네일, 웹툰이나 파노라마처럼 아주 길쭉한 것, 비슷한 사진 모음은 가리지 않고 그 칸 안에 다 보이게 작게 보여 줘요. 원본 파일과 썸네일은 그대로예요.",
              "With Cut to fit, photos and videos without a thumbnail fill their cells and some of their edges is hidden (not if Show all of it is chosen above). Thumbnails you made, very long ones such as a webtoon or a panorama, and the similar-photos collection are not cut but shown whole in those cells, smaller. The files and the thumbnails themselves stay as they are.")];
        gaps.Shown = () => AppState.Settings.Get(AppSettings.WideTiles);
        gaps.Under = AppSettings.WideTiles.Key;
        var gapLook = Of(AppSettings.GapLook, T("줄 끝에 남은 빈칸에는 무엇을 보여 줄까요?", "What should show in the empty cells at the end of a row?"), 1,
            T("빈칸을 그대로 둬요.", "The cells stay as they are."),
            T("빈칸 바로 앞 썸네일을 아주 흐리게 깔아요.", "The thumbnail right before them, very blurred."),
            T("‘수정한 날짜’ 순서일 때 다음 줄 첫 파일의 날짜(예: 2024년 3월)를 적어요. 다른 순서나 섞었을 때는 아무것도 없어요.",
              "Sorted by ‘Date modified’, the date of the first file of the next row (for example, March 2024). In any other order or shuffled, nothing."),
            T("옅은 빗금을 그려요.", "Faint slanting lines."),
            T("빈칸 바로 앞 파일의 다른 썸네일을 옅게 보여 줘요. 이미 만든 썸네일이나 앱이 이미 불러 둔 그림만 쓰고, 없으면 아무것도 없어요. 썸네일을 안 만든 파일은 다른 그림이 없어서 아무것도 없어요.",
              "Another thumbnail of the file right before them, faintly. Only thumbnails already made or pictures the app has already read are used; without one, nothing. A file without a thumbnail has no other picture, so nothing shows for it."),
            T("앨범 표지에 쓰는 천의 결을 깔아요. ‘수정한 날짜’ 순서일 때는 다음 줄 첫 파일의 날짜(예: 2024년 3월)를 금박 글자로 적고, 다른 순서일 때는 천 결만 보여요.",
              "The weave of the cloth on an album's cover. Sorted by ‘Date modified’, the date of the first file of the next row (for example, March 2024) is written on it in gold foil; in any other order only the cloth shows."));
        gapLook.Gist = T("빈칸을 리넨 천 결이나 날짜로 꾸며요. 이미 메모리에 있는 자료만 쓰고, 기본값인 리넨 천은 렉이 없어요.", "Decorates empty cells with linen cloth or dates using only data in memory; the default Linen cloth has no lag.");
        gapLook.Lines = [T("넓은 칸 때문에 줄 끝에 남은 빈칸에만 그리고, 맨 아래 줄의 빈칸은 늘 비워 둬요. 빈칸에 그린 것은 눌러도 파일이 열리거나 골라지지 않고, 화살표 키로 옮겨 갈 때나 마우스로 영역을 그려 고를 때도 건너뛰어요. 앱이 이미 불러 둔 그림만 써서, 빈칸 때문에 썸네일을 새로 불러오거나 만들지 않아요.",
            "Only the empty cells a wide tile leaves at the end of a row get something, and the last row's empty cells always stay empty. What is drawn there opens or chooses no file when clicked, and the arrow keys and a range drawn with the mouse pass it by. Only pictures the app has already read are used: no thumbnail is read or made for it.")];
        gapLook.Shown = () => AppState.Settings.Get(AppSettings.WideTiles);
        gapLook.Under = AppSettings.WideTiles.Key;
        var gapDateUnit = Of(AppSettings.GapDateUnit, T("빈칸 날짜에 무엇까지 보일까요?", "How detailed should the empty-cell date be?"), 3,
            T("연도와 달만 적어요.", "Year and month only."),
            T("연도, 달, 날까지 적어요.", "Year, month and day."),
            T("날짜와 시·분까지 적어요.", "Date with hour and minute."));
        gapDateUnit.Lines = [T("‘수정한 날짜’ 순서로 볼 때 리넨 천이나 날짜 빈칸에 다음 줄 첫 파일의 날짜를 어디까지 적을지 골라요.",
            "Choose how much of the next row's first file date shows in Linen cloth or Date empty cells when sorted by ‘Date modified’.")];
        gapDateUnit.Shown = () => AppState.Settings.Get(AppSettings.WideTiles) && AppState.Settings.Get(AppSettings.GapLook) is AppSettings.GapLinen or AppSettings.GapDate;
        gapDateUnit.Under = AppSettings.GapLook.Key;
        browse.Add(gaps);
        browse.Add(gapLook);
        browse.Add(gapDateUnit);
        // Two ways of a full row are marked as the ones to try first (what is chosen at first stays as it is).
        gaps.Choices = [.. gaps.Choices.Select((c, i) => AppSettings.FillGaps.Choices[i].Value is AppSettings.GapsNone or AppSettings.GapsCrop
            ? c with { Title = AiConnectTexts.RecommendedBadge.Format(c.Title) } : c)];
        // The chapter in the order of how much each setting changes what is seen: the cells, the wide ones and the row ends,
        // what is drawn in empty cells, then the words under a thumbnail. The rest follow as they were; the numbers of what is
        // remembered go into [세부 조정], and what a button of the album window changes as well goes into the fold at the end.
        object[] seenFirst = [shape, fill, wide, gaps, gapLook, gapDateUnit, names, mark];
        browse.Items.RemoveAll(seenFirst.Contains);
        browse.Items.InsertRange(0, seenFirst);
        browse.DetailsTitle = T("세부 조정", "Fine-tuning");
        browse = browseSpeed;
        var cache = Number(AppSettings.TileCacheMb, T("자동으로 설정된 썸네일 저장에 C 드라이브 용량을 얼마나 쓸까요?", "How much of drive C: should automatic thumbnails use?"), [2000, 4000, 8000, 16000], 4, "MB",
            MbAndGb);
        cache.Gist = T("클수록 폴더가 바로 뜨지만 C: 용량을 더 쓰고, 작으면 원본 하드를 더 자주 읽어요.", "Larger opens folders faster using more of C:; smaller reads the original's drive more often.");
        cache.Lines = [T("[간직하기]에 추가한 폴더의 자동으로 설정된 썸네일을 C 드라이브에 저장해 두면, 하드가 절전 중이어도 폴더를 열 때 바로 보여요. 이 용량을 넘으면 오래 안 본 자동으로 설정된 썸네일부터 지워요. 사용자님이 설정한 썸네일은 이 용량과 상관없이 지우지 않아요.",
            "Automatic thumbnails of folders added to Album Player are kept on C:, so they show at once even while the drive is asleep. Past this size the automatic ones not seen for longest are removed. Your thumbnails are never removed, whatever this size.")];
        browse.Add(cache);
        var ahead = OnOff(AppSettings.PremakeTiles, T("아무 작업도 안 할 때 자동으로 설정된 썸네일을 미리 만들어 둘까요?", "Make automatic thumbnails ahead while idle?"),
            T("추가한 폴더의 자동으로 설정된 썸네일을 조금씩 미리 만들어 둬요. 나중에 폴더를 열면 바로 보여요.", "Automatic thumbnails of added folders are made ahead, a few at a time. They show at once when you open the folder later."),
            T("폴더를 열었을 때 만들어요.", "They are made when the folder is opened."));
        ahead.Gist = T("영상을 볼 때는 쉬고, 30초쯤 아무 작업도 안 할 때 깨어 있는 하드에서만 미리 만들어 둬요.", "Pauses while watching and makes thumbnails ahead only when idle for ~30 seconds on awake drives.");
        ahead.Lines = [T("30초쯤 아무 작업도 안 하고 그 하드가 깨어 있을 때만 만들어요. 영상을 볼 때는 쉬고 절전 중인 하드를 깨우지도 않아요. 컴퓨터를 사용하지 않을 때 차례대로 만들어 두므로 보는 중에는 렉이 없어요.",
            "Only runs when nothing has been done for about 30 seconds and that drive is awake. It pauses while a video plays, never wakes a sleeping drive, and works in order while you are not using the computer, so watching stays smooth.")];
        browse.Add(ahead);
        var leadScroll = OnOff(AppSettings.LeadScroll, T("스크롤하는 쪽의 썸네일을 더 미리 불러올까요?", "Read further ahead the way the album is scrolled?"),
            T("위로 스크롤하면 위쪽을, 아래로 스크롤하면 아래쪽 썸네일을 미리 불러와요. 빠르게 스크롤할수록 더 멀리까지 불러와서 빈칸이 덜 보여요.",
                "Scrolled up, what is above is read ahead; scrolled down, what is below. The faster it goes the further ahead, so fewer tiles show blank."),
            T("스크롤하는 쪽과 상관없이 아래 한 화면만 미리 불러와요.", "One screenful below is read ahead, whichever way it goes."));
        leadScroll.Gist = T("빠르게 스크롤할 때 빈칸이 줄지만, 가는 쪽 썸네일을 메모리에 더(최대 4화면) 담아 둬요.", "Fewer blank tiles while scrolling fast, but holds up to 4 screenfuls more in memory.");
        leadScroll.Lines = [T("C 드라이브에 저장된 썸네일과 지금 깨어 있는 하드에서만 더 불러오고, 절전 중인 하드는 깨우지 않아요. 스크롤을 멈추면 원래대로 아래 한 화면만 불러와요.",
            "Only thumbnails kept on C: and drives that are turning are read further; a sleeping drive is never woken. When the album rests, one screenful below is read as usual.")];
        browse.Add(leadScroll);
        var wake = OnOff(AppSettings.WakeOnHover, T("썸네일에 마우스를 올리면 절전 중인 하드를 미리 깨워 둘까요?", "Wake a file's drive when the mouse rests on its thumbnail?"),
            T("절전 중인 하드도 누를 때쯤에는 깨어나 있어서 파일이 빨리 열려요. 마우스를 올리기만 해도 하드가 깨어나요.",
                "A sleeping drive is turning by the time you click, so the file opens sooner. The drive starts turning when the mouse only rests on a thumbnail."),
            T("파일을 열 때 하드가 깨어나요. 절전 중인 하드의 파일은 몇 초 기다릴 수 있어요.", "The drive wakes when the file is opened. A file on a sleeping drive may take a few seconds."));
        wake.Gist = T("누를 때 파일이 더 빨리 열리지만, 마우스를 올리기만 해도 절전 하드가 깨어나요.", "Files open sooner on click, but a sleeping drive wakes on hover alone.");
        wake.Lines = [T("파일을 아주 조금 읽기만 하고 아무것도 쓰지 않아요. 같은 하드는 10초에 한 번만 읽고, 파일을 옮기거나 복사하는 중인 하드와 SSD는 건드리지 않아요.",
            "A tiny bit of the file is read and nothing is written. The same drive is read at most once every 10 seconds, and a drive that files are being moved or copied on, or an SSD, is left alone.")];
        browse.Add(wake);
        var wakeSecs = Number(AppSettings.WakeHoverSeconds, T("썸네일에 마우스를 몇 초 올려 두면 하드를 깨울까요?", "After how many seconds on a thumbnail is the drive woken?"),
            [0, 0.3, 0.5, 1], 4, T("초", "s"), v => v == 0 ? T("바로", "At once") : Seconds(v));
        wakeSecs.Lines = [AppSettings.WakeHoverSeconds.Description!.Now];
        wakeSecs.Shown = () => AppState.Settings.Get(AppSettings.WakeOnHover);
        wakeSecs.Under = AppSettings.WakeOnHover.Key;
        browse.Add(wakeSecs);

        // ----- No-cover collection -----
        var uncovered = browseGroup.Child("uncovered", T("썸네일 X 모음", "No-thumbnail collection"));
        uncovered.Add(new Card { Title = T("썸네일이 없는 파일을 어디서 찾을까요", "Where the files without a thumbnail are looked for"), Lines = [
            T("썸네일 X 모음은 아직 썸네일이 없는 사진과 영상을 모아 보여 줘요. 찾는 범위는 두 가지예요. [[추가한 폴더만]]은 [간직하기]에 추가한 폴더와 그 안의 폴더에서 찾고, [[컴퓨터 전체]]는 이 컴퓨터의 드라이브에서 찾아요.",
              "This collection gathers the photos and videos that have no thumbnail yet. It can look in two ranges. [[Added folders only]] looks in the folders you added and the folders inside them. [[Whole computer]] looks on the drives of this computer."),
            T("범위는 썸네일 X 모음 왼쪽 아래 버튼이나 바로 아래에서 바꿔요. 고른 범위는 기억해요. 처음에는 [[추가한 폴더만]]이에요.",
              "Change it with the button at the bottom left of the collection, or right here. The range you choose is remembered. At first it is [[Added folders only]]."),
            T("컴퓨터 전체에서 처음 찾을 때는 파일이 많으면 몇 분 걸릴 수 있어요. 그동안 다른 폴더를 봐도 백그라운드에서 계속 찾아요. 버튼 목록의 [[멈추기]]를 누르면 그때까지 찾은 것만 보여 줘요. 새로 생긴 폴더까지 찾으려면 같은 목록의 [[다시 확인]]을 눌러요.",
              "The first look at the whole computer can take a few minutes when there are many files. It goes on in the background while you look at other folders. [[Stop]] in the button's list shows what was found until then. To find new folders too, click [[Check again]] in the same list.")],
            Tips = [T("빼고 싶은 추가한 폴더는 폴더 트리에서 오른쪽 클릭하고 [[썸네일 X 모음에서 빼기]]를 눌러요. 다시 넣으려면 같은 메뉴의 [[썸네일 X 모음에 다시 넣기]]를 눌러요.",
                "To leave an added folder out, right-click it in the folder tree and click [[Leave out of No thumbnail yet]]. To put it back, click [[Put back into No thumbnail yet]] in the same menu.")] });
        var rangeSetting = Of(AppSettings.UncoveredRange, T("썸네일 X 모음은 어디서 찾을까요?", "Where should the No-thumbnail collection look?"), 2,
            T("추가한 폴더와 그 안의 폴더예요. 빨라요.", "The folders you added and the folders inside them. Quick."),
            FolderTexts.RangeNote.Now);
        rangeSetting.Gist = T("컴퓨터 전체는 추가 안 한 폴더도 찾지만, 모든 드라이브를 훑어 처음에 시간이 걸려요.", "Whole computer finds unadded folders too, but scanning every drive takes time at first.");
        uncovered.Add(rangeSetting);
        uncovered.Add(OnOff(AppSettings.UncoveredRemovable, T("외장 드라이브에서도 찾을까요?", "Look on external drives too?"),
            T("연결된 외장하드, USB 드라이브, 메모리 카드에서도 찾아요.", "External hard disks, USB drives and memory cards that are connected are looked through too."),
            T("이 컴퓨터 안의 드라이브에서만 찾아요.", "Only the drives inside this computer.")));
        uncovered.Add(OnOff(AppSettings.UncoveredNetwork, T("네트워크 드라이브에서도 찾을까요?", "Look on network drives too?"),
            T("드라이브 문자가 붙은 네트워크 드라이브에서도 찾아요. 느릴 수 있어요.", "Network drives with a letter are looked through too. They can be slow."),
            T("네트워크 드라이브는 건너뛰어요.", "Network drives are skipped.")));
        uncovered.Add(OnOff(AppSettings.UncoveredHidden, T("숨김 폴더에서도 찾을까요?", "Look in hidden folders too?"),
            T("파일 탐색기가 숨기는 폴더에서도 찾아요.", "Folders File Explorer hides are looked through too."),
            T("파일 탐색기처럼 숨김 폴더는 건너뛰어요.", "Hidden folders are skipped, like File Explorer.")));
        uncovered.Add(OnOff(AppSettings.UncoveredSkipSystem, T("Windows·프로그램 폴더는 뺄까요?", "Leave out Windows and program folders?"),
            T("Windows와 프로그램 폴더는 건너뛰어요. 아이콘 그림이 수천 개씩 들어 있는 곳이에요.", "Windows and program folders are skipped. They hold thousands of icons."),
            T("그 폴더들에서도 모두 찾아요.", "Those folders are looked through too.")));
        // (The old app's three: Guide.cs uncoveredMinSize, uncoveredDrives, uncoveredWorkers, in its words.)
        uncovered.Add(Number(AppSettings.UncoveredMinSizeKb, T("이 크기보다 작은 파일은 뺄까요?", "Leave out files smaller than this?"), [0, 10, 100, 1024], 4, "KB",
            v => v == 0 ? T("모두 보기", "Show all") : v.ToString("N0", L.Culture) + " KB",
            v => v == 0 ? T("작은 아이콘과 스티커도 보여요", "Small icons and stickers show too") : v == 10 ? T("아주 작은 아이콘을 빼요", "Leaves out tiny icons")
                : v == 100 ? T("아이콘과 작은 그림을 대부분 빼요", "Leaves out most icons and small pictures") : v == 1024 ? T("1MB 이상인 파일만", "Only files of 1 MB or more") : ""));
        var drivesSetting = Number(AppSettings.UncoveredDrives, T("드라이브 몇 개에서 동시에 찾을까요?", "How many drives should be read at once?"), [1, 2, 4], 3, T("개", "drives"),
            v => T(Plain(v) + "개", Plain(v) + (v == 1 ? " drive" : " drives")),
            v => v == 1 ? T("하드디스크에 무리가 없어요", "Safe for hard disks") : v == 2 ? T("드라이브마다 하드·SSD가 따로 있을 때 좋아요", "Good when each drive is a separate disk") : v == 4 ? T("SSD가 여러 개일 때", "For several SSDs") : "");
        drivesSetting.Gist = T("늘릴수록 여러 SSD에서 빠르지만, 하드디스크에서는 서로 방해해 느려질 수 있어요.", "More is faster across SSDs, but hard disks can slow each other down.");
        uncovered.Add(drivesSetting);
        var helpers = Number(AppSettings.UncoveredWorkers, T("드라이브 하나를 작업 몇 개로 나눠 찾을까요?", "How many helpers should read each drive?"), [1, 4, 8, 16], 4, T("개", "helpers"),
            v => T(Plain(v) + "개", Plain(v)),
            v => v == 1 ? T("가장 조용하고 느려요", "Quietest, slowest") : v == 4 ? T("대부분 이걸로 충분해요", "Enough for most") : v == 16 ? T("SSD에서 빨라요", "Fast on SSDs") : "");
        helpers.Gist = T("늘릴수록 SSD에서 빠르지만, 1개가 가장 조용해요.", "More is faster on SSDs; 1 is the quietest.");
        helpers.Lines = [T("SSD는 많을수록 빨리 찾아요. 하드디스크는 4개보다 많아도 거의 빨라지지 않아요.", "More helpers read an SSD faster. On a hard disk, more than 4 rarely helps.")];
        uncovered.Add(helpers);
        var recheck = Number(AppSettings.UncoveredRecheckMinutes, T("컴퓨터 전체에서 얼마나 자주 다시 찾을까요?", "How often should the whole computer be looked through again?"), [0, 10, 30, 120], 4, T("분", "min"),
            v => v == 0 ? T("누를 때만", "Only when I ask") : T(Plain(v) + "분", Plain(v) + " min"),
            v => v == 0 ? T("다시 확인을 누를 때만", "Only when you click Check again") : v == 30 ? T("30분이 지난 뒤 열면", "When you open it after 30 minutes") : "");
        recheck.Lines = [T("썸네일 X 모음을 열었을 때 지난번에 찾은 뒤로 이만큼 지났으면, 백그라운드에서 처음부터 다시 찾아요.",
            "When you open the collection and this much time has passed since the last look, it looks through everything again in the background.")];
        uncovered.Add(recheck);
        foreach (var setting in uncovered.Items.OfType<Setting>().Skip(1)) { setting.Shown = () => WholeComputer; setting.Under = AppSettings.UncoveredRange.Key; }

        // ----- Making a cover -----
        var makeGroup = Add("editor", T("썸네일 및 새 파일 만들기", "Making thumbnails & new files"));
        var makeFrame = makeGroup.Child("editor.frame", T("틀 맞추기·회전·여러 장", "Frame, rotation & multiples"));
        var makeColor = makeGroup.Child("editor.color", T("색·밝기 보정", "Color & brightness"));
        var makeMotion = makeGroup.Child("editor.motion", T("화질·움직이는 썸네일", "Quality & moving thumbnails"));
        var make = makeFrame;
        make.Add(new Card { Title = T("틀 안에 맞춰요", "Fit it inside the frame"), Lines = [
            T("뷰어창에서 {{.}}를 누르면 보던 창 오른쪽에 썸네일 만들기 칸이 열려요. 썸네일을 오른쪽 클릭하고 [[썸네일 만들기]]를 눌러도 돼요. 가운데의 틀 안에 보이는 부분이 그대로 썸네일이 돼요.",
              "Press {{.}} in the viewer and the thumbnail settings open at its right. Right-clicking a thumbnail and choosing [[Make a thumbnail]] works too. The part you see inside the frame in the middle becomes the thumbnail just as it is."),
            // (the strip under the picture is gone; what it had is at the top of the column.)
            T("칸 맨 위에 [[내 바둑판에서는 이렇게 보여요]] 미리보기가 있고, 그 밑에 [[썸네일 저장]]({{/}}), 그 밑에 [[새 파일로 저장]]과 [[취소]]({{Esc}})가 있어요. 칸 제목 오른쪽의 ✕는 [[취소]]와 같아서, 저장하지 않고 썸네일 만들기를 닫아요. ▸ 를 눌러 접으면 오른쪽 가는 띠에 ◂(펴기)와 ✓(저장), ✕(취소)만 남아요.",
              "At the top of the column is the preview, [[How it shows in your grid]], with [[Save thumbnail]] ({{/}}) under it, then [[Save as new file]] and [[Cancel]] ({{Esc}}). ✕ at the right of the column's title is the same as [[Cancel]]: it closes the thumbnail maker without saving. Fold the column with ▸ and a thin strip at the right keeps only ◂ (open), ✓ (save) and ✕ (cancel)."),
            T("틀 안쪽을 끌면 옮겨지고, 모서리나 변을 끌면 모양이 바뀌어요. 휠을 굴리면 크기가 바뀌어요. 한 칸, 칸 두 개, 칸 세 개에 꽉 맞추는 버튼을 누르면 바둑판 칸에 빈 띠 없이 꽉 차는 모양이 돼요. [[원본 그대로]]는 사진 전체로 돌아가고, 가로·세로 숫자를 직접 넣어도 돼요.",
              "Drag inside the frame to move it, and drag a corner or a side to change its shape. The wheel changes its size. The buttons that fill one, two or three cells give it the shape of the grid's cells, so nothing is left empty. [[Uncropped]] goes back to the whole picture, and you can also type a width and height."),
            T("틀을 끌어도 사진은 가만히 있고 틀만 움직여요. [[화면에 맞추기]]를 누르면 사진과 틀이 다 보여요. 사진이 틀을 따라 확대·축소되게 하려면 [[틀 따라 사진 확대·축소]]를 켜요.",
              "The picture stays still while you drag the frame. [[Fit to the window]] shows the whole picture and the frame. Turn on [[Zoom the picture with the frame]] to have the picture zoom with the frame."),
            T("늘 같은 모양(예: 9:16)으로만 자른다면 그 모양을 고르고 [[비율 고정]]을 켜 두세요. 켜 두는 동안 새 썸네일은 처음부터 그 모양으로 시작해요. 이미 만든 썸네일을 고칠 때는 그 썸네일의 모양 그대로예요.",
              "Always cut the same shape, like 9:16? Pick it and turn on [[Keep this shape]]. While it stays on, every new thumbnail starts in that shape. Changing a saved thumbnail keeps that thumbnail's own shape."),
            T("[[내 바둑판에서는 이렇게 보여요]]에 썸네일이 바둑판 칸에 어떻게 들어가는지 보여요. 칸 몇 개를 차지하는지와 저장할 크기는 그 밑의 설정들 맨 위에 적혀 있어요.", "[[How it shows in your grid]] shows how the thumbnail sits in your grid's cells. How many cells it takes and the size it is saved at are written at the top of the settings under it.")],
            Keys = [K(T("틀 옮기기", "Move the frame"), T("끌기", "Drag")), K(T("틀 크기 바꾸기", "Change the frame's size"), T("휠", "Wheel"), "Num +", "Num −"),
                Bound(T("이전 장면 / 다음 장면 (영상)", "Previous / next scene (videos)"), Commands.SceneBack, Commands.SceneForward), Bound(T("뒤로 / 앞으로 건너뛰기 (영상)", "Skip back / forward (videos)"), Commands.Back, Commands.Forward),
                K(T("썸네일 저장", "Save the thumbnail"), "/"), K(T("옆 칸 접기 / 펴기", "Fold the settings / show them"), "."), K(T("저장하지 않고 되돌리기", "Give up and put back"), "Esc")],
            Tips = [T("영상을 재생하면서 장면을 고를 수 있어요. 저장하거나 취소하면 옆 칸만 닫히고 보던 화면으로 돌아와요. 저장하지 않고 다음 파일로 넘기거나 창을 닫으면 어떻게 할지 먼저 물어봐요.", "The scene can be chosen while the video plays. Saving or cancelling closes only the settings, and you are back at what you were watching. If you go to another file or close the window without saving, it asks first.")] });
        make.Add(new Card { Title = T("회전", "Rotation"), Lines = [
            // (the bar under [Rotation].)
            T("[[회전]] 바로 밑의 막대를 끌거나 누르면 사진이 그 각도로 바로 기울어요. -180도부터 180도까지 0.1도씩이고, 막대 위에서 휠을 한 칸 굴리면 0.1도씩 돌아요. 막대를 한 번 끈 것은 {{Ctrl}}+{{Z}} 한 번으로 되돌아가요.",
              "Drag the bar right under [[Rotation]], or click on it, and the picture tilts to that angle at once. It goes from -180° to 180° in steps of 0.1°, and one notch of the wheel on the bar turns it 0.1°. One {{Ctrl}}+{{Z}} takes back a whole drag of the bar."),
            T("막대 밑의 버튼을 누르면 0.1도씩 기울고, 각도를 숫자로 적어도 돼요. 막대와 각도 칸은 어느 쪽으로 돌려도 늘 같은 각도를 보여 줘요. 옆으로 누운 사진은 [[90° 돌리기]]로 한 번에 세울 수 있어요.",
              "The buttons under the bar tilt it 0.1° at a time, and you can type the angle. However it is turned, the bar and the angle box always show the same angle. A picture lying on its side can be stood up in one go with [[Turn a quarter]]."),
            T("수평선이나 벽이 기울어 있으면 [[선을 그어 기울기 맞추기]]({{G}})를 누르고 그 선을 따라 끌어요. 놓으면 그 선이 수평이 되게 돌아가요.",
              "If a horizon or a wall is tilted, click [[Draw a line to level]] ({{G}}) and drag along it. When you let go, the picture turns so the line is level.")] });
        make = makeColor;
        make.Add(new Card { Title = T("색과 밝기 보정하기", "Adjusting colors and brightness"), Lines = [
            T("썸네일 만들기 칸에서 [[밝기]], [[대비]], [[채도]], [[색 온도]], [[선명하게]]를 숫자로 바꿔요.", "In the thumbnail settings, change [[Brightness]], [[Contrast]], [[Saturation]], [[Color temp]] and [[Sharpness]] as numbers."),
            T("화면이 누렇게 나오면 [[색 온도]]를 -20부터 낮춰 보세요. 너무 파랗게 나오면 반대로 올려요. 어두우면 [[밝기]]를 올리고, 뿌옇게 보이면 [[대비]]를 10~20쯤 올려요. 색이 바래 보이면 [[채도]]를 올리고, 흐릿하면 [[선명하게]]를 20~40쯤 줘요.",
              "If it looks yellowish, lower [[Color temp]], starting at -20. If it looks too blue, raise it. If it is dark, raise [[Brightness]]; if it looks hazy, raise [[Contrast]] by about 10 to 20. If the colors look faded, raise [[Saturation]], and if it looks soft, give [[Sharpness]] about 20 to 40."),
            T("보정은 썸네일에만 적용되고 원본 파일은 그대로예요. 설정이 썸네일과 함께 남아서 나중에 [[썸네일 수정]]으로 다시 열어도 숫자를 이어서 고칠 수 있어요.",
              "Adjustments apply only to the thumbnail and never change the original file. They are saved with the thumbnail, so when you open [[Change the thumbnail]] later you can tweak the numbers again.")] });
        // (the second and third of its five.)
        make.Add(new Card { Title = T("밝은 곳·어두운 곳, 생동감", "Bright areas, dark areas and vibrance"), Lines = [
            T("보정 패널, 썸네일 만들기 칸, 움짤 만들기의 [[보정]]에서 [[더 보기]]를 누르면 나와요. 처음에는 접혀 있어요. 셋 다 -100부터 100까지 숫자로 넣을 수 있고 처음 값은 0이에요.",
              "Click [[More]] in the adjust panel, in the thumbnail settings or in [[Adjust]] of Make a GIF. It starts folded. All three take a number from -100 to 100 and begin at 0."),
            T("[[밝은 곳]]을 내리면 하얗게 날아간 하늘 같은 곳이 살아나고, 올리면 밝은 곳이 더 밝아져요. [[어두운 곳]]을 올리면 그늘이나 역광 속 얼굴이 밝아지고, 내리면 그늘이 더 짙어져요. 둘 다 반대쪽은 거의 그대로 둬요.",
              "Lower [[Bright areas]] and places blown out to white, like a sky, come back; raise it and the bright parts get brighter. Raise [[Dark areas]] and shade or a face against the light gets brighter; lower it and shade gets deeper. Each leaves the other end nearly as it was."),
            T("[[생동감]]은 [[채도]]와 비슷하지만, 이미 진한 색은 덜 바꾸고 옅은 색은 더 바꿔요. 올릴 때는 살색이 지나치게 진해지지 않게 덜 바꿔요.",
              "[[Vibrance]] is like [[Saturation]], but it changes colors that are deep already less and pale ones more. When raised, it changes skin tones less, so they do not get too deep."),
            T("얼마나 바꿔도 흰색보다 밝아지거나 검은색보다 어두워지지 않고, 색이 누렇게 바뀌지 않아요. 사진 전체에만 쓰여서 [[일부만]]을 누른 동안에는 보이지 않아요. 썸네일, jpg, 움짤에도 보이는 그대로 들어가고, 원본 파일은 그대로예요.",
              "However far they go, nothing gets brighter than white or darker than black, and colors do not turn yellowish. They are for the whole picture only, so they do not show while [[Only a part]] is on. They go into thumbnails, JPGs and GIFs just as they look, and the original file stays as it is."),
            T("렉이 걸리는 경우 이것 때문일 수 있어요: 밝은 곳·어두운 곳·생동감 중 하나라도 0이 아니면 4K 영상(한 장에 점 약 830만 개)을 재생할 때 매 장면마다 보정 셰이더(look-4)를 한 번 더 계산해요. 셋 다 0이면 추가 계산을 하지 않아요.",
              "If it lags, this may be why: when any of Bright areas, Dark areas, or Vibrance is not 0, an extra shader pass (look-4) runs on every frame of a 4K video (~8.3 million pixels). With all three at 0, nothing extra runs.")] });
        make.Add(new Card { Title = T("일부만 보정하기", "Adjusting only a part"), Lines = [
            T("보정 패널, 썸네일 만들기 칸, 움짤 만들기의 [[보정]] 맨 위에서 [[일부만]]을 누르고, 화면에서 고칠 곳을 끌어요. 그 안만 밝기, 대비, 채도, 색 온도, 선명하게가 바뀌어요. 모양은 [[사각형]]와 [[동그라미]]가 있고, 한 화면에 8개까지 그릴 수 있어요.",
              "At the top of the adjust panel, of the thumbnail settings and of [[Adjust]] when making a GIF, click [[Only a part]] and drag over the place to change. Brightness, contrast, saturation, color temperature and sharpness change only inside it. It can be a [[Box]] or an [[Ellipse]], and there can be up to 8 of them."),
            T("[[가장자리 부드럽게]]를 올리면 경계가 넓게 번져서 고친 티가 덜 나요. 처음 값은 30이에요.", "Raise [[Soft edge]] and the edge fades over a wider band, so the change shows less. It begins at 30."),
            T("그린 곳을 누르면 다시 고를 수 있어요. 그다음 숫자를 고치거나, 끌어서 옮기거나, 모서리를 끌어서 크기를 바꿔요. 고른 동안에는 {{W}}, {{E}} 같은 보정 키도 그곳에만 들어요. [[사진 전체]]를 누르면 점선은 안 보이고 보정만 남아요.",
              "Click one to choose it again: change its numbers, drag it to move it, or drag a corner to resize it. While one is chosen the adjust keys, such as {{W}} and {{E}}, work on it alone. Click [[Whole picture]] and the dotted lines go; what they adjust stays."),
            T("확대하거나 돌려도 그림의 그 자리에 붙어 있고, 썸네일과 jpg와 움짤에도 보이는 그대로 들어가요. 영상에서는 그린 자리에 그대로 있어요. 사람이 움직여도 따라가지는 않아요.",
              "Zoom or turn the picture and it stays on its place, and it goes into thumbnails, JPGs and GIFs just as it looks. In a video it stays where it was drawn. It does not follow a person who moves.")],
            Picture = SpotDrawing,
            Keys = [K(T("방금 한 것 되돌리기 / 다시 하기", "Take back / do again"), "Ctrl+", "Z", "Y"), K(T("고른 부분 지우기", "Delete the chosen part"), "Delete", T("오른쪽 클릭", "Right-click")),
                K(T("부분까지 모두 원래대로 (한 번 더: 되돌리기)", "Everything back to normal, parts too (again: undo)"), "Q"), K(T("그리기 끝내기", "Stop drawing"), "Esc")] });
        // (the first of its five.)
        make.Add(new Card { Title = T("보정을 다른 썸네일에 붙이기", "Putting one thumbnail's adjustments on others"), Lines = [
            T("앨범이나 뷰어창 오른쪽의 썸네일을 오른쪽 클릭하고 [[보정 복사]]를 눌러요. 붙일 썸네일들을 고른 다음 오른쪽 클릭해서 [[보정 붙이기]]를 누르면 고른 썸네일 모두에 같은 보정이 들어가요. 뷰어창에서는 {{Shift}}+{{C}}로 지금 화면에 보이는 보정을 복사해요.",
              "Right-click a thumbnail in the album or at the right of the viewer and choose [[Copy adjustments]]. Choose the thumbnails to put them on, right-click and choose [[Paste adjustments]]: every chosen thumbnail gets the same adjustments. In the viewer {{Shift}}+{{C}} copies the adjustments on screen."),
            T("밝기와 밝기 종류, 밝기 식의 숫자, 대비, 채도, 색 온도, 선명하게, 밝은 곳·어두운 곳, 생동감이 들어가요. 자른 곳, 회전, 일부만 보정한 곳은 썸네일마다 그대로예요.",
              "Brightness with its type and the brightness formula's numbers, contrast, saturation, color temperature, sharpness, the bright and dark areas and vibrance go across. Where each thumbnail is cut, how it is turned and the parts adjusted on their own stay as they are."),
            T("그림은 백그라운드에서 하나씩 새로 만들고, 동영상을 재생하는 동안은 기다려요. 고른 썸네일은 모두 함께 바뀌고, 일부만 바뀌는 일은 없어요. 원본이 없거나 하드가 빠진 썸네일은 건너뛰고 몇 개인지 알려 줘요. LoveMyShelf에서 그리거나 가린 것이 있는 썸네일도 건너뛰어요(하나씩 직접 고치면 바뀌지만 그린 것은 빠져요). 원본 파일은 그대로예요.",
              "The pictures are made again one by one in the background, and that waits while a video plays. Either every chosen thumbnail changes or none does. Thumbnails whose original is gone or whose drive is not plugged in are skipped, and you are told how many. So are thumbnails with something drawn or hidden on them in LoveMyShelf (changed one at a time by hand they change, but what was drawn is gone from them). The original files stay as they are.")],
            Keys = [K(T("이 썸네일의 보정 복사 (앨범창)", "Copy this thumbnail's adjustments (album window)"), "Shift+", "C"), K(T("고른 썸네일에 보정 붙이기 (앨범창)", "Paste on the chosen thumbnails (album window)"), "Shift+", "V"),
                K(T("붙인 것 한 번에 되돌리기", "Take the paste back, all at once"), "Ctrl+", "Z")] });
        make = makeFrame;
        make.Add(new Card { Title = T("원본 하나로 썸네일 여러 장", "Several thumbnails from one original"), Lines = [
            T("뷰어창에서 다른 장면에 가서 [[지금 화면 썸네일로 설정]]을 또 누르면 먼저 만든 썸네일은 그대로 두고 한 장 더 만들어요. 썸네일을 오른쪽 클릭하고 [[썸네일 하나 더 만들기]]를 눌러도 돼요.",
              "Go to another scene in the viewer and click [[Set this as the thumbnail]] again: the thumbnails made before stay and one more is made. Or right-click a thumbnail and choose [[Make one more thumbnail]]."),
            T("앨범창에서는 썸네일이 두 장 이상인 원본이 썸네일 수만큼 나란히 보여요. 이 썸네일들은 모두 같은 원본에서 만든 것이라서, 지우기·이름 바꾸기·다른 폴더로 옮기기는 원본 하나에 한 번만 해요.",
              "In the album window, an original with two or more thumbnails shows as that many thumbnails side by side. These thumbnails are all made from the same original, so Delete, Rename and moving to another folder apply once to the one original.")] });
        make.Add(new Card { Title = T("밖에서 만든 그림으로 썸네일 만들기", "A thumbnail from a picture made elsewhere"), Lines = [
            T("썸네일을 오른쪽 클릭하고 [[밖에서 만든 그림을 썸네일로…]]를 누른 다음 그림 파일(JPG, PNG, WebP, BMP)을 골라요. 그 그림으로 평소와 같은 썸네일 만들기가 열려요. 포스터나 다른 프로그램에서 손본 그림을 영상이나 사진의 썸네일로 쓸 수 있어요.",
              "Right-click a thumbnail and choose [[Use a picture made elsewhere as a thumbnail…]], then pick a picture file (JPG, PNG, WebP or BMP). The same thumbnail settings open with that picture. A poster or a picture you edited in another program can become the thumbnail of a video or photo like this."),
            T("고른 그림이 마음에 안 들면 썸네일 만들기 칸의 [[다른 그림 고르기]]를 눌러요. 밝기와 색, 모양은 그대로 두고 그림만 바꿔요. {{Ctrl}} + {{Z}}를 누르면 앞의 그림으로 돌아와요. 이미 만든 썸네일을 고칠 때도 되고, 저장하기 전에는 아무것도 안 바뀌어요.",
              "If you don't like the picture you chose, click [[Choose another picture]] in the thumbnail settings. Only the picture changes; the brightness and colors and the shape stay. {{Ctrl}} + {{Z}} brings the picture before back. It works for a thumbnail you already made too, and nothing is changed until you save.")] });
        make.Add(new Card { Title = T("썸네일 순서 바꾸기", "Changing the order of thumbnails"), Lines = [
            T("원본 하나에 썸네일이 두 장 이상 있으면, 썸네일을 오른쪽 클릭하고 [[썸네일 순서]]를 열어요. [[앞으로]], [[뒤로]], [[맨 앞으로]], [[자동 순서로]]가 있어요.",
              "When one original has two or more thumbnails, right-click a thumbnail and open [[Order of thumbnails]]: [[Earlier]], [[Later]], [[To the front]] and [[Back to the automatic order]].")] });
        // (the automatic thumbnails: chosen videos are made at once, unasked.)
        var autoSection = make;
        var autoCard = new Card { Title = T("내용 파악 도와주는 자동 썸네일", "Automatic thumbnails to preview content"), Lines = [
            T("앨범창에서 영상을 하나나 여러 개 고르고 오른쪽 클릭한 뒤 [[내용 파악 도와주는 자동 썸네일 만들기]]를 누르면, 묻지 않고 바로 만들기 시작해요. 이미 썸네일이 있는 영상도 한 장 더 만들고, 다 되면 알려요.",
              "Choose one or more videos in the album window, right-click and choose [[Auto-create thumbnails to preview content]]: making starts at once, without asking. A video that has thumbnails already gets one more, and you are told when they are done."),
            T("폴더를 오른쪽 클릭하면 장 수와 이미 썸네일이 있는 영상을 어떻게 할지 묻고, [[지금 만들기]]나 [[대기열에 넣기]]를 고를 수 있어요.",
              "Right-click a folder and you are asked how many per video and what to do with videos that have thumbnails already, then choose [[Make now]] or [[Add to queue]]."),
            T("바로 만들 때도 영상을 보는 동안에는 대기열의 ‘언제 만들지’ 설정대로 쉬어요. 원본 파일은 그대로예요.",
              "Even when made at once, they rest while you watch a video, as the queue's ‘When to make’ setting says. The original files stay as they are.")] };
        make.Add(autoCard);
        var autoCount = Number(AppSettings.AutoCoverCount, T("자동 썸네일을 영상 하나에 몇 장 만들까요?", "How many automatic thumbnails per video?"), [1, 2, 3, 4], 4, "",
            v => L.PF("{0}장", "{0}", Plain(v)), v => v == 1 ? T("가장 빨라요", "The quickest") : "");
        autoCount.Lines = [AppSettings.AutoCoverCount.Description!.Now];
        make.Add(autoCount);
        var autoShape = Of(AppSettings.AutoCoverShape, T("자동 썸네일은 어떤 모양으로 자를까요?", "What shape should automatic thumbnails be cut in?"), 2,
            T("바둑판 칸 1~3개 가운데 영상과 가장 비슷한 모양으로 잘라요. 장면이 덜 잘려요.", "Cut in the shape of 1 to 3 grid cells nearest the video's own. Less of the scene is cut off."),
            T("늘 칸 하나 모양으로 잘라요. 가로 영상은 양옆이 많이 잘려요.", "Always cut in the shape of one cell. A wide video loses much of its sides."));
        autoShape.Lines = [T("16:9 가로 영상은 칸이 9:16이면 칸 3개, 3:4나 1:1이면 칸 2개 모양이 돼요. 세로 영상은 칸 하나예요. ‘가로로 긴 것은 칸 여러 개로 보기’를 끄면 늘 칸 하나로 잘라요. 어디를 남길지는 얼굴, 움직이는 곳, 윤곽을 보고 정하고, 얼굴은 자르지 않아요.",
            "A 16:9 wide video takes the shape of three cells when the cells are 9:16, of two when they are 3:4 or 1:1. A tall video takes one cell. With ‘Wide pictures take more cells’ off, it is always cut to one cell. Where to cut is decided by the faces, what moves and the outlines, and a face is never cut through.")];
        make.Add(autoShape);
        make = makeMotion;
        make.Add(FullSetting());
        var times = OnOff(AppSettings.CoverTimes, T("썸네일에 장면 시간을 보여 줄까요?", "Show the scene time on thumbnails?"),
            new Choice(T("보이기 (켜기)", "Show (on)"), T("영상으로 만든 썸네일마다 장면 시간이 보여요.", "The scene time shows on each thumbnail made from a video.")),
            new Choice(T("보이지 않기 (끄기)", "Don't show (off)"), T("그림만 보여요.", "Only the pictures show.")), offFirst: true);
        times.Lines = [T("영상으로 만든 썸네일에, 그 장면이 영상의 어디쯤인지 12:34처럼 작게 보여 줄 수 있어요.", "A thumbnail made from a video can show, small, where its scene is in the video, like 12:34.")];
        make.Add(times);
        var hover = OnOff(AppSettings.HoverPlay, T("썸네일에 마우스를 올리면 움직일까요?", "Should a thumbnail move while the mouse is on it?"),
            new Choice(T("움직이기 (켜기)", "Move (on)"), T("썸네일에 마우스를 올리면 그 썸네일이나 움짤이 움직여요.", "Point at a thumbnail and that thumbnail or moving picture moves.")),
            new Choice(T("움직이지 않기 (끄기)", "Don't move (off)"), T("썸네일에는 항상 멈춘 그림만 보여요. 컴퓨터에 부담이 가장 적어요.", "Thumbnails always show only still pictures. The lightest on the computer.")));
        hover.Gist = T("마우스를 올리면 썸네일이 움직이지만, 끄면 컴퓨터 부담이 가장 적어요.", "Thumbnails move on hover; turning it off is the lightest on the computer.");
        hover.Lines = [AppSettings.HoverPlay.Description!.Now];
        make.Add(hover);
        var plainMove = Number(AppSettings.HoverVideoSeconds, T("썸네일을 안 만든 영상은 몇 초보다 짧은 것만 움직일까요?", "Up to how many seconds may a video without a thumbnail be to move?"),
            [0, 10, 15, 30], 4, T("초", "s"), v => v == 0 ? T("영상은 안 움직이기", "No videos") : Seconds(v), v => v == 0 ? T("GIF와 WebP는 움직여요", "GIFs and WebPs still move") : "");
        plainMove.Gist = T("길수록 더 많은 영상이 움직이지만, 원본을 최대 96MB까지 읽어 메모리와 하드를 더 써요.", "Longer lets more videos move, but reads up to 96 MB of the original into memory.");
        plainMove.Lines = [AppSettings.HoverVideoSeconds.Description!.Now];
        plainMove.Shown = () => AppState.Settings.Get(AppSettings.HoverPlay);
        plainMove.Under = AppSettings.HoverPlay.Key;
        make.Add(plainMove);
        var clip = Number(AppSettings.ClipSeconds, T("썸네일에 마우스를 올리면 몇 초 동안 움직일까요?", "For how many seconds should a thumbnail move?"), [3, 5, 10, 20], 4, T("초", "s"), Seconds, v => v == 3 ? T("짧게", "Short") : v == 5 ? T("보통", "Usual") : v == 20 ? T("길게", "Long") : "");
        clip.Gist = T("길수록 오래 움직이고 C: 용량과 만드는 시간이 늘지만, 영상을 볼 때 렉이 아니라 만들 때만 부담이 생기며 대기열에 쌓여 안 쓸 때 할 수 있어요.",
            "Longer moves for more seconds and uses more C: space and making time, but only adds work while making—jobs are saved in the queue to run anytime you are not using the computer.");
        clip.Lines = [T("썸네일을 만들 때 이 길이로 같이 저장해 두니까, 바꾼 값은 새로 만드는 썸네일부터 써요. 이미 만든 썸네일은 오른쪽 클릭해서 [[움직이는 길이…]]로 바꿔요. 길수록 C 드라이브 용량과 만드는 시간이 늘지만, 영상을 볼 때 렉이 아니라 만드는 동안만 부담이 생겨요. 이 경우에도 작업이 대기열에 쌓여 저장되므로 컴퓨터를 사용하지 않을 때 얼마든지 할 수 있어요.",
            "The seconds are saved with the thumbnail when it is made, so a new value is used from the next thumbnail on. For a thumbnail you already have, right-click it and choose [[How long it moves…]]. Longer clips use more C: space and take longer to make, but only while making, not while watching. Jobs are saved in the queue, so you can let them run anytime you are not using the computer."),
            T("영상은 썸네일 만들기 칸의 [[썸네일이 움직이는 구간 정하기]]로 썸네일마다 구간을 따로 정할 수 있어요. 썸네일 장면보다 앞에서 시작해도 되고 이 숫자보다 길어도 돼요. 길수록 만드는 데 오래 걸리고 C 드라이브를 더 쓰지만, 썸네일이 움직일 때의 렉은 길이와 상관없어요.",
            "For a video, [[Set the part where the thumbnail moves]] in the thumbnail column sets a part of its own for each thumbnail. It may start before the thumbnail's scene and be longer than this number. A longer part takes longer to make and more of drive C:, but how smoothly the thumbnail moves doesn't depend on the length.")];
        clip.Shown = () => AppState.Settings.Get(AppSettings.HoverPlay);
        clip.Under = AppSettings.HoverPlay.Key;
        make.Add(clip);
        make.Add(QueueLink());
        make = makeFrame;
        var snap = Number(AppSettings.SnapPixels, T("틀이 사진 가장자리에 얼마나 가까워지면 붙을까요?", "How near the edge should the frame snap to it?"), [0, 10, 20, 40], 4, "px",
            v => v == 0 ? Texts.Off.Now : Plain(v) + " px",
            v => v switch { 0 => T("끌어다 놓은 자리에 그대로 멈춰요", "It stops exactly where you drag it"), 10 => T("아주 가까울 때만 붙어요", "Sticks only when very close"), 20 => T("단단히 붙어요", "Sticks firmly"), _ => T("멀리서도 붙어요", "Sticks from far away") });
        snap.Lines = [T("썸네일을 만들 때 틀을 끌다가 사진 가장자리와 화면에서 이만큼(px) 가까워지면 가장자리에 딱 붙어요. 붙은 뒤에 조금 더 끌면 다시 떨어져요. 0이면 붙지 않아요.",
            "While you drag the frame of a thumbnail, when it comes this many pixels (on screen) from an edge of the picture, it sticks like a magnet so that it lines up straight. Keep dragging a little further and it comes loose again. 0 turns it off.")];
        make.Add(snap);
        var frameWheel = Number(AppSettings.FrameWheel, T("휠을 한 칸 굴릴 때 틀 크기를 얼마나 바꿀까요?", "How much should one wheel step change the frame's size?"), [3, 5, 7, 10, 15], 3, "%", v => Plain(v) + "%",
            v => v switch { 3 => T("아주 조금씩. 세밀하게 맞출 때", "Very little at a time. For fitting precisely"), 7 => T("대부분 이걸로 충분해요", "This is enough for most"), 15 => T("큼직하게. 크기를 빨리 바꿀 때", "In big steps. For changing the size quickly"), _ => "" });
        frameWheel.Lines = [T("썸네일을 만들 때 마우스 휠을 한 칸 굴릴 때마다 틀이 이만큼씩 커지거나 작아져요. 숫자가 작을수록 조금씩, 클수록 한 번에 많이 바뀌어요.",
            "Each step of the mouse wheel makes the frame of a thumbnail this much bigger or smaller. The smaller the number, the less it changes at a time; the bigger, the more.")];
        make.Add(frameWheel);
        var pin = OnOff(AppSettings.PinTopOnWheel, T("휠로 틀 크기를 바꿀 때 윗선을 고정할까요?", "Should the top line of the frame stay fixed when the wheel changes its size?"),
            new Choice(T("윗선 고정 (켜기)", "Fix the top line (on)"), T("휠로 크기를 바꿀 때 틀 윗선이 기준이 돼요.", "The top line of the frame is the base.")),
            new Choice(T("가운데 기준 (끄기)", "Middle as the base (off)"), T("휠로 크기를 바꿀 때 틀 가운데가 기준이 돼요.", "The middle of the frame is the base.")));
        pin.Lines = [T("켜 두면 휠로 크기를 바꿔도 틀 윗선이 그 자리에 그대로 있어서, 머리끝에 맞춰 둔 것이 흐트러지지 않아요. 끌 때는 언제나 자유롭게 움직여요.",
            "When this is on, the top line stays in place even when the wheel changes the frame's size, so what you lined up with it isn't disturbed. Dragging always moves freely.")];
        make.Add(pin);

        // ----- Saving -----
        var saveGroup = Add("save", T("새로 만든 파일 저장하기", "Saving new files"));
        var savePlace = saveGroup.Child("save.place", T("저장 위치·형식", "Location & format"));
        var saveCut = saveGroup.Child("save.cut", T("구간 자르기·원본 처리", "Cutting & originals"));
        var saveShow = saveGroup.Child("save.show", T("왼쪽 칸·앨범 표시", "Left column & display"));
        var save = savePlace;
        save.Add(new Card { Title = T("저장하면 어떤 파일이 생기나요?", "What appears when you save?"), Lines = [
            T("[[썸네일 저장]]을 누르면 썸네일이 앨범 플레이어의 기록 폴더에 저장돼요. 원본 화질 그림도 저장하도록 켜면 아래에서 고른 곳에 같은 모양의 그림이 하나 더 생겨요.", "Click [[Save thumbnail]] and the thumbnail is saved in Album Player's records folder. If you also save a full-resolution picture, a copy of the same crop goes to the location below."),
            T("썸네일이나 장면을 파일로 갖고 싶으면 썸네일 만들기의 [[새 파일로 저장]]을 누르거나, 뷰어창에서 {{,}}를 눌러요. 아래에서 정한 곳에 새 파일이 생겨요. 이름 뒤에 번호 등이 붙어서 원본은 덮어쓰지 않아요.",
              "To have a thumbnail or a scene as a file, click [[Save as new file]] while making a thumbnail, or press {{,}} in the viewer. A new file appears in the place chosen below, under a name of its own; the original is never overwritten.")] });
        var place = Of(AppSettings.NewFilePlace, T("새로 만든 파일은 어디에 둘까요?", "Where should new files go?"), 1,
            T("원본이 있는 폴더 안에 ‘앨범 플레이어 편집’이라는 폴더가 자동으로 생기고, 새 파일은 그 안에 저장돼요. 원본 사이에 섞이는 게 싫을 때 좋아요.\n예) 사진 › 앨범 플레이어 편집 › 강아지_편집.jpg",
              "A folder named ‘Album Player edits’ is made automatically inside the original's folder, and new files are saved in it. Good when you don't want them mixed in among the originals.\nExample: Photos › Album Player edits › Puppy_edited.jpg"),
            T("새 파일이 원본이 있는 폴더에 함께 저장돼요. 원본과 항상 붙여 두고 싶을 때 좋아요.\n예) 사진 › 강아지.jpg, 강아지_편집.jpg",
              "New files are saved together in the folder where the original is. Good when you always want them together.\nExample: Photos › Puppy.jpg, Puppy_edited.jpg"),
            T("어느 폴더의 원본으로 만들든 새 파일은 모두 아래에서 정한 폴더 한 곳에 모여요. 편집한 파일만 한곳에 모아 두고 싶을 때 좋아요.",
              "Whichever folder the original is in, every new file goes in the one folder chosen below. Good when you want the files you edited in one place."));
        place.Lines = [T("[[새 파일로 저장]], 뷰어창의 장면 저장, 움짤, 구간 자르기에 쓰는 설정이에요. 썸네일을 저장하는 곳은 바뀌지 않아요.", "This is for [[Save as new file]], scenes saved in the viewer, GIFs and cut parts. Where thumbnails are saved doesn't change.")];
        place.Tips = [T("고른 곳에 저장할 수 없으면(연결한 휴대폰, 일부 클라우드 폴더, 꽂혀 있지 않은 드라이브 등) 한곳에 모으는 폴더에 저장하고 알려 줘요. 그 폴더에도 쓸 수 없으면 사진 폴더의 ‘앨범 플레이어 편집’에 저장해요.",
                "If the place can't be written to (a connected phone, some cloud folders, a drive that isn't plugged in), the file goes to the one folder for everything and you are told. If that folder can't be written to either, it goes to ‘Album Player edits’ in your Pictures."),
            T("설정을 바꿔도 이미 저장한 파일은 원래 자리에 그대로 있어요.", "Even if you change this setting, files already saved stay where they are.")];
        place.Of = [AppSettings.NewFilePlace, AppSettings.NewFilesFolder];
        place.Extra = NewFilesFolderPicker;
        place.Now = () => { string now = AppState.Settings.Get(AppSettings.NewFilePlace); string name = AppSettings.NewFilePlace.Choices.First(c => c.Value == now).Label.Now; return now == AppSettings.NewFileTogether ? name + "  ·  " + AlbumPlayer.App.Background.ViewerSetup.NewFilesFolder() : name; };
        save.Add(place);
        var look = OnOff(AppSettings.SaveAsShown, T("장면을 저장할 때 어떤 모습으로 저장할까요?", "What should a saved scene look like?"),
            new Choice(T("지금 화면에 보이는 그대로", "Just as it looks on screen now"), T("화면에 보이는 크기, 회전, 확대, 보정 그대로 저장해요.", "Saved with the size, turn, zoom and adjustments that are on screen.")),
            new Choice(T("영상 원본 장면", "The video's own scene"), T("영상의 원래 장면을 원래 크기로 저장해요.", "The video's own scene at its own size.")));
        look.Lines = [T("뷰어창에서 {{,}}를 누르거나, 화면을 오른쪽 클릭하고 [[jpg 새로 저장]]을 누르면 지금 장면이 사진으로 저장돼요. 원본은 그대로예요. 어디에 저장할지는 바로 위에서 정해요.",
            "Press {{,}} in the viewer, or right-click the screen and click [[Save as new JPG]], and the scene is saved as a photo. The original stays as it is. Where it goes is set right above.")];
        save.Add(look);
        var saveFormat = Of(AppSettings.SaveFormat, T("저장한 장면은 어떤 파일 형식으로 저장할까요?", "What kind of file should a saved scene be?"), 2,
            T("파일이 작고 빨리 저장해요. 화질은 아주 조금 줄어요.", "Small file and saved quickly. Picture quality drops a tiny bit."),
            T("화질 손실이 없어요. 대신 파일이 커요.", "The picture quality stays as it is. The file is bigger."));
        saveFormat.Gist = T("PNG는 화질 손실이 없지만 파일이 크고, JPG는 파일이 작고 빨라요.", "PNG keeps lossless quality with larger files; JPG is smaller and faster.");
        saveFormat.Lines = [T("뷰어창에서 {{,}}를 누르거나 [[jpg 새로 저장]]으로 장면을 사진으로 저장할 때의 형식이에요.",
            "The file format used when saving a scene in the viewer with {{,}} or [[Save as new JPG]].")];
        save.Add(saveFormat);
        save = saveCut;
        // A part of a video thrown away or kept as a new file.
        var cut = Of(AppSettings.CutWay, T("구간을 버리거나 새 파일로 남길 때 어떻게 만들까요?", "How should a part be thrown away or kept as a new file?"), 1,
            T("고른 자리에서 딱 맞게, 빠르게 잘라요. 자른 자리 근처 몇 초만 다시 만들고 나머지는 그대로 옮겨서, 화질과 파일 형식이 거의 원본 그대로예요. 이 컴퓨터나 이 영상으로 그렇게 할 수 없으면 ‘정확히’로 만들고 알림에 한 줄 적어요.",
              "Cut right where you chose, and quickly: only a few seconds near each cut are made again and the rest is copied, so the quality and the kind of file stay almost the original's. When this computer or this video can't do that, it is made ‘Exactly’ and the notice says so in one line."),
            T("다시 만들지 않고 그대로 옮겨요. 몇 초면 끝나고, 화질과 파일 형식이 원본 그대로예요. 다만 구간의 시작과 끝이 조금 앞으로 당겨질 수 있어요.",
              "Copied without making it again: done in seconds, with the quality and the kind of file of the original. The part's start and end may come a little earlier."),
            T("고른 곳에서 딱 맞게 잘라요. 영상 전체를 다시 만들어서 오래 걸리고, 화질이 조금 바뀌고, mp4로 저장돼요.",
              "Cut right where you chose. The whole video is made again, so it takes long, the picture changes a little, and it is saved as MP4."));
        cut.Gist = T("빠르고 정확하게는 딱 맞으면서 몇 초만 다시 만들어요. 화질 그대로는 가장 빠르지만 시작이 조금 당겨질 수 있고, 정확히는 딱 맞지만 오래 걸려요.",
            "Quick and exact is precise and makes only a few seconds again; Quality as is is fastest but may shift the start; Exactly is precise but takes long.");
        cut.Lines = [T("뷰어창 아래 줄에서 [[구간]]을 누르면 지금부터 영상 끝까지 선택됩니다. 양쪽 손잡이를 끌거나 시작과 끝을 초 단위로 입력할 수 있습니다. [[구간 분석]]는 무음과 검은 화면, 장면이 바뀌는 곳을 재생바에 표시합니다.",
              "Click [[Selection]] to select from here to the end. Drag either handle or enter times in seconds. [[Analyze scenes]] marks silence, black frames and scene changes."),
            T("[[이 구간 버리기]]는 그 구간을 뺀 동영상을, [[이 구간만 새 파일로]]는 그 구간만 담은 새 동영상을 만들어요. 여러 구간을 남기고 싶으면 구간마다 [[이 구간 담기]]로 담아 둔 뒤 [[이어서 새 파일로]]를 누르면 한 번에 1개 파일로 이어 붙여요. 구간마다 따로 파일로 갖고 싶으면 담은 구간 목록의 [[하나씩 따로 저장]]을 눌러요(이름은 원래 이름 뒤에 _구간1, _구간2…). 원본을 어떻게 할지는 아래 두 설정에서 정해요.",
              "[[Throw this part away]] makes the video without the part, and [[Keep only this part as a new file]] a new video of only the part. To keep several parts, click [[Add this part]] for each one, then [[Join into a new file]] to join them into one video at once. To have each part as a file of its own, click [[Save one by one]] in the list of added parts (named after the original with _part1, _part2…). What happens to the original is set in the two settings below."),
            T("동영상은 화질 그대로 자를 때 정해진 기준 장면(키프레임)에서만 시작할 수 있어요. 그래서 ‘화질 그대로 바로’는 구간 시작 바로 앞의 기준 장면부터 저장되고, 버린 구간은 끝이 그 앞의 기준 장면으로 당겨져서 몇 초가 남을 수 있어요. 실제로 잘릴 자리는 재생바의 구간 표시 옆에 옅게 보이고, 다 만든 뒤 알림에도 나와요.",
              "A video can only be cut as it is starting at a scene that is stored whole, so ‘Quality as is, right away’ starts at the nearest such scene before the part's start, and a part thrown away ends at such a scene before its end, so a few seconds of it can stay. Where it will really be cut shows pale beside the part on the playback bar, and the notice says it afterwards."),
            T("‘빠르고 정확하게’는 구간 시작에서 그다음 기준 장면까지, 마지막 기준 장면에서 구간 끝까지만 원본과 같은 종류(H.264나 HEVC), 같은 크기와 색 정보로 다시 만들고 그 사이는 그대로 옮겨요. 소리는 이음매에서 끊기지 않게 한 번에 다시 만들어요.",
              "‘Quick and exact’ makes again only from the part's start to the next scene stored whole and from the last such scene to the part's end, with the original's kind of video (H.264 or HEVC), size and colour information, and copies what lies between. The sound is made again in one piece, so it doesn't break at the joins."),
            T("소리, 자막, 챕터, 회전 정보, 찍은 날짜도 그대로 옮겨요(‘빠르고 정확하게’는 챕터만 빼요). 그 형식에 넣을 수 없는 자막은 빼고 알려 줘요. ‘정확히’는 영상과 소리만 담아요.",
              "Sound, subtitles, chapters, rotation and the date it was taken go along as they are (‘Quick and exact’ leaves out only the chapters). Subtitles that kind of file can't hold are left out, and you are told. ‘Exactly’ keeps only the video and the sound.")];
        cut.Tips = [T("‘빠르고 정확하게’로 자를 수 없어서 ‘정확히’로 만드는 때: H.264·HEVC가 아닌 영상, mp4·mov·m4v·mkv가 아닌 파일, 이 컴퓨터가 같은 모양으로 다시 만들 수 없는 영상(4:2:2·12비트, 인텔 그래픽이 없을 때의 10비트 HEVC, 비월 주사 영상 등), 자른 자리 안쪽 가까이에 기준 장면이 없는 긴 구간, 다시 만든 조각이 원본과 맞지 않을 때예요. 그때도 원본은 그대로이고, 만들던 파일은 남지 않아요.",
              "When ‘Quick and exact’ can't be used and the part is made ‘Exactly’: a video that is neither H.264 nor HEVC, a file that is not MP4, MOV, M4V or MKV, a video this computer can't make again the same way (4:2:2, 12-bit, 10-bit HEVC without Intel graphics, interlaced video and the like), a long part with no scene stored whole near its cuts, or a remade stretch that doesn't match the original. The original stays as it is then too, and nothing half made is left."),
            T("화질 그대로 만들 수 없는 형식이면 까닭을 알려 주고, 알림의 [[정확히 자르기]]나 [[정확히 다시 만들기]]를 누르면 다시 만들어요. 만드는 동안 ‘뒤에서 하는 일’ 목록에서 [[멈추기]]를 누를 수 있어요. 멈추거나 실패하면 만들던 파일만 지우고, 원본은 그대로예요.",
            "If the kind of file can't be cut with the quality as is, you are told why, and [[Cut exactly]] or [[Make it exactly]] in the notice makes it again. While it is made you can press [[Stop]] in the ‘Background work’ list. Stopped or failed, only the file that was being made is deleted, and the original stays as it is."),
            T("예전 이름은 [[자르기]], [[구간 잘라서 새 파일로]], [[이 구간 빼기]], [[뺀 곳 없이 새 파일로]]예요. 빨갛게 여러 곳을 표시해 빼던 방법은 [[이 구간 버리기]]로 바뀌었어요. 여러 곳을 버리려면 새 파일에서 다시 하면 돼요.",
              "The old names were [[Cut]], [[Cut the part into a new file]], [[Take this part out]] and [[New file without them]]. Marking several parts red to take out became [[Throw this part away]]; to throw away more parts, do it again on the new file.")];
        save.Add(cut);
        // The sound of new videos: two switches, both off, each with its number shown only while it is on.
        var soundEven = OnOff(AppSettings.NewSoundEven, T("새 동영상의 소리 크기를 고르게 맞출까요?", "Should the loudness of new videos be evened out?"),
            new Choice(T("고르게 맞추기 (켜기)", "Even it out (on)"), T("너무 작은 곳은 키우고 너무 큰 곳은 줄여요. 소리만 다시 만들어서 조금 더 걸려요.", "Quiet places get louder and loud places quieter. Only the sound is made again, so it takes a little longer.")),
            new Choice(T("원본 그대로 (끄기)", "As in the original (off)"), T("소리를 원본 그대로 둬요.", "The sound stays as in the original.")), offFirst: true);
        soundEven.Lines = [AppSettings.NewSoundEven.Description!.Now];
        soundEven.ExtraSearch = ["loudnorm", "소리", "음량", "볼륨", "loudness", "volume"];
        save.Add(soundEven);
        var soundTarget = Number(AppSettings.NewSoundEvenTarget, T("소리를 어느 크기에 맞출까요?", "What loudness should the sound be evened out to?"), [-23, -16, -14], 3, "LUFS", v => Plain(v) + " LUFS",
            v => v == -23 ? T("방송 크기 · 작게", "Broadcast · quieter") : v == -16 ? T("처음 값", "First value") : T("유튜브 크기 · 크게", "YouTube · louder"));
        soundTarget.Lines = [AppSettings.NewSoundEvenTarget.Description!.Now];
        soundTarget.Shown = () => AppState.Settings.Get(AppSettings.NewSoundEven);
        soundTarget.Under = AppSettings.NewSoundEven.Key;
        save.Add(soundTarget);
        var soundQuiet = OnOff(AppSettings.NewSoundQuiet, T("새 동영상의 잡음을 줄일까요?", "Should noise be reduced in new videos?"),
            new Choice(T("잡음 줄이기 (켜기)", "Reduce noise (on)"), T("바람·에어컨처럼 계속 깔리는 잡음을 줄여요. 목소리가 조금 먹먹하게 들릴 수 있어요.", "Steady noise such as wind or an air conditioner is lowered. Voices may sound a little muffled.")),
            new Choice(T("원본 그대로 (끄기)", "As in the original (off)"), T("소리를 원본 그대로 둬요.", "The sound stays as in the original.")), offFirst: true);
        soundQuiet.Lines = [AppSettings.NewSoundQuiet.Description!.Now];
        soundQuiet.ExtraSearch = ["afftdn", "잡음", "노이즈", "소음", "noise", "denoise"];
        save.Add(soundQuiet);
        var quietStrength = Number(AppSettings.NewSoundQuietStrength, T("잡음을 얼마나 줄일까요?", "How much should the noise be lowered?"), [6, 12, 20], 3, "dB", v => Plain(v) + " dB",
            v => v == 6 ? T("살짝 · 목소리 그대로", "A little · voices as they are") : v == 12 ? T("처음 값", "First value") : T("세게 · 먹먹해질 수 있어요", "Strong · may sound muffled"));
        quietStrength.Lines = [AppSettings.NewSoundQuietStrength.Description!.Now];
        quietStrength.Shown = () => AppState.Settings.Get(AppSettings.NewSoundQuiet);
        quietStrength.Under = AppSettings.NewSoundQuiet.Key;
        save.Add(quietStrength);
        var burn = OnOff(AppSettings.NewSubtitlesBurn, T("자막을 화면에 넣어서 만들까요?", "Should subtitles be burned into new videos?"),
            new Choice(T("자막 넣어 만들기 (켜기)", "Burn them in (on)"), T("뷰어창에서 보던 자막을 새 동영상 화면에 새겨 넣어요. 화면을 모두 다시 만들어서 더 오래 걸려요.", "The subtitles watched in the viewer are burned into the new video's picture. Every picture is made again, so it takes longer.")),
            new Choice(T("넣지 않기 (끄기)", "Don't (off)"), T("자막은 따로 담아 둘 수 있는 형식이면 그대로 옮겨요.", "Subtitles go along as their own track where the kind of file holds one.")), offFirst: true);
        burn.Lines = [AppSettings.NewSubtitlesBurn.Description!.Now,
            T("뷰어창에서 자막을 켜 둔 동영상으로 [[이 구간만 새 파일로]], [[이 구간 버리기]], [[복사본으로 저장]], [[이어서 새 파일로]], [[하나씩 따로 저장]]을 할 때 쓰여요. 파일 안의 자막과 같은 이름의 자막 파일(.srt, .ass 등) 모두 돼요. 자막을 켤 수 없는 휴대폰이나 메신저로 보낼 때 쓸 수 있어요.",
              "It is used when [[Keep only this part as a new file]], [[Throw this part away]], [[Save a copy]], [[Join into a new file]] or [[Save one by one]] is done on a video watched with subtitles on. Both subtitles inside the file and a subtitle file of the same name (.srt, .ass and so on) work. It helps when sending to phones and messengers that can't turn subtitles on.")];
        burn.Tips = [T("블루레이·DVD처럼 그림으로 된 자막은 넣지 못해요. ASS 자막은 글꼴·위치·색을 그 자막 그대로 두고 크기만 뷰어처럼 맞춰요. 담은 구간 목록 창에도 같은 스위치가 있어요(자막이 보일 때만).",
            "Picture subtitles such as Blu-ray and DVD ones can't be burned in. ASS subtitles keep their own fonts, places and colours, and only their size follows the viewer. The list of added parts has the same switch (only while subtitles show).")];
        burn.ExtraSearch = ["자막", "하드섭", "burn", "subtitles", "hardsub"];
        save.Add(burn);
        // What becomes of the original. Never anything but the Recycle Bin, and only once the new file is made and read back.
        var discard = Of(AppSettings.DiscardOriginal, T("필요 없는 구간을 버린 뒤 원본은?", "After a part is thrown away, the original?"), 1,
            T("구간을 뺀 새 파일을 원본 자리에 원본 이름으로 저장하고, 옛 파일은 Windows 휴지통으로 보내요. 썸네일과 태그는 새 파일로 따라가요. 알림의 [[되돌리기]]나 {{Ctrl+Z}}로 되돌릴 수 있어요.",
              "The new file without the part is saved in the original's place under its name, and the old file goes to the Windows Recycle Bin. Thumbnails and tags go with the new file. [[Undo]] in the notice or {{Ctrl+Z}} puts it back."),
            T("원본은 그대로 두고, 구간을 뺀 새 파일을 ‘새로 만든 파일은 어디에 둘까요?’에서 정한 곳에 저장해요.",
              "The original stays as it is, and the new file without the part goes where ‘Where should new files go?’ says."));
        discard.Gist = T("휴지통으로 보내면 원본 자리에 깔끔히 바뀌고 Ctrl+Z로 되돌릴 수 있어요.", "Replaces the file cleanly via the Recycle Bin (undoable with Ctrl+Z), or keeps the original.");
        discard.Lines = [T("새 파일이 다 만들어지고 다시 읽어 맞는 것을 본 뒤에만 옛 파일을 휴지통으로 보내요. 휴지통이 없는 드라이브(USB 메모리 등)에서는 원본을 그대로 두고 새 파일로 저장한 뒤 알려 줘요.",
              "The old file goes to the Recycle Bin only after the new one is finished and read back right. On a drive without a Recycle Bin (a USB stick, say), the original stays as it is, the new file is saved as a new file, and you are told.")];
        discard.Tips = [T("썸네일 장면 시간은 앞에서 뺀 만큼 당겨져요. 버린 구간 안에 있던 썸네일은 그림은 그대로 두고, 시간만 그 구간 바로 뒤로 옮겨요.",
                "The thumbnails' scenes move earlier by what was taken out before them. A thumbnail inside the part keeps its picture, and its time goes right after the part."),
            T("정확히 만들어 확장자가 바뀌면(예: mkv → mp4) 같은 폴더에 원래 이름과 새 확장자로 두고, 옛 파일은 휴지통으로 보내요.",
                "When it is made exactly and its ending changes (MKV to MP4, say), it goes in the same folder under the original name with the new ending, and the old file goes to the Recycle Bin.")];
        save.Add(discard);
        var keepNew = Of(AppSettings.NewFileOriginal, T("새 파일로 남긴 뒤 원본은?", "After a new file is kept, the original?"), 1,
            T("원본은 그대로예요. 다 만든 알림의 [[원본을 휴지통으로]]를 누르면 그때 원본을 휴지통으로 보내고 새 파일이 원본 자리와 이름을 이어받아요.",
              "The original stays as it is. [[Original to Recycle Bin]] on the notice when it is made sends the original to the Recycle Bin then, and the new file takes its place and name."),
            T("새 파일을 다 만들면 바로 원본을 휴지통으로 보내고, 새 파일이 원본 자리와 이름을 이어받아요. 썸네일과 태그도 따라가요. {{Ctrl+Z}}로 되돌릴 수 있어요.",
              "Once the new file is made, the original goes to the Recycle Bin at once, and the new file takes its place and name, with its thumbnails and tags. {{Ctrl+Z}} puts it back."));
        keepNew.Gist = T("그대로 두면 원본이 안전하고, 휴지통으로 보내면 바로 원본을 새 파일로 바꿔요.", "Leaving it keeps the original untouched; Recycle Bin replaces it right away (undoable).");
        keepNew.Lines = [T("동영상의 [[이 구간만 새 파일로]]에 쓰는 설정이에요. 가장자리 자르기에서 [[복사본으로 저장]]을 누르면 원본을 그대로 둡니다. 원본을 휴지통으로 보내는 것은 새 파일이 원본 자리에 다 옮겨진 뒤예요. 휴지통이 없는 드라이브에서는 원본을 그대로 둬요.",
              "This is for a video's [[Keep only this part as a new file]]. [[Save a copy]] when cropping always keeps the original. The original goes to the Recycle Bin only once the new file is in its place. On a drive without a Recycle Bin the original stays as it is.")];
        save.Add(keepNew);
        savePlace.Add(OnOff(AppSettings.CoverExport, AppSettings.CoverExport.Title.Now, AppSettings.CoverExport.Description!.Now,
            T("썸네일만 앱 안에 저장해요.", "Keep just the thumbnail in the app.")));
        savePlace.Add(OnOff(AppSettings.CoverReplace, AppSettings.CoverReplace.Title.Now, AppSettings.CoverReplace.Description!.Now,
            T("고칠 때마다 새 이름으로 저장해요.", "Use a new name for each edit.")));
        save = saveShow;
        // The new files stay tied to the file they were made from.
        var column = Of(AppSettings.MadeColumn, T("뷰어창 왼쪽에 ‘이 파일로 새로 만든 파일’ 칸을 보일까요?", "Show the ‘New files made from this file’ column at the left of the viewer?"), 1,
            T("보고 있는 파일로 만든 것이 있을 때만 칸이 나와요. 없으면 영상이 그 자리까지 써요.", "The column is there only when something was made from the file you are looking at. Otherwise the video has that room too."),
            T("만든 것이 없어도 칸이 늘 나와요.", "The column is always there, also with nothing made yet."),
            T("칸이 안 나와요. 새로 만든 파일은 그대로 있고, 앨범에서 보통 파일처럼 볼 수 있어요.", "The column is not shown. The new files stay as they are, and show in the album like any file."));
        column.Choices = [.. column.Choices.Select((choice, i) => choice with { Picture = () => ColumnDrawing(left: i < 2) })];
        column.Lines = [
            T("장면을 jpg로 저장하거나({{,}}), [[새 파일로 저장]]을 누르거나, 움짤을 만들거나, 구간을 잘라 새 파일로 만들면, 그 파일이 어느 파일의 어느 장면으로 만든 것인지 앨범 플레이어가 기억해요. 원본을 뷰어창에서 열면 왼쪽 칸에 그 파일들이 작게 보여요.",
              "When you save a scene as a JPG ({{,}}), click [[Save as new file]], make a GIF or cut a part into a new file, Album Player remembers which file and which scene it was made from. Open the original in the viewer and those files show small in a column at the left."),
            T("칸의 파일을 누르면 그 자리에서 크게 보이고, [[원본 보기]]를 누르면 보던 장면으로 돌아와요. 파일을 끌어서 카카오톡 대화창이나 폴더에 놓으면 그 파일이 복사돼요. 오른쪽 클릭하면 복사, 폴더에서 보기, 원본의 그 장면으로, 휴지통으로 보내기, 이 원본에서 떼기가 나와요.",
              "Click a file in the column to see it large right there, and [[Show the original]] to come back to the scene you were at. Drag a file onto a chat window or a folder and it is copied there. A right-click offers: copy, show in its folder, go to that scene of the original, send to the Recycle Bin, take it off this original."),
            T("원본이나 만든 파일의 이름을 바꾸거나 다른 폴더로 옮겨도 이어져 있어요. 원본을 지워도 만든 파일은 지워지지 않아요.",
              "Rename or move the original or the made file and they stay tied. Deleting the original never deletes the made files."),
        ];
        column.Tips = [T("창이 좁아서 칸을 열면 아래 줄의 버튼이 밀려나는 때에는 칸이 접힌 채로 시작해요. 칸 위의 ▸ 를 누르면 펼쳐지고, ◂ 를 눌러 접어 두면 다음에도 접혀 있어요.",
            "Where the window is so narrow that the open column would push buttons out of the bar below, the column starts folded. Click ▸ on it to open it; fold it with ◂ and it stays folded next time.")];
        save.Add(column);
        var marks = OnOff(AppSettings.MadeMarks, T("썸네일에 새로 만든 파일 표시를 보일까요?", "Show marks for new files on a thumbnail?"),
            T("그 파일로 만든 것이 있으면 썸네일 왼쪽 아래에 jpg, webp 같은 작은 표시가 나와요. 표시를 끌어다 놓으면 그 파일만 보내요.", "When something was made from the file, small marks like jpg and webp show at the bottom left of the thumbnail. Drag a mark and only that file goes."),
            T("표시가 안 나와요. 썸네일을 끌어서 내보내는 것과 뷰어창 왼쪽 칸은 그대로예요.", "No marks. Dragging the thumbnail out and the column at the left of the viewer stay as they are."));
        save.Add(marks);
        var shown = Of(AppSettings.MadeShown, T("앨범에 새로 만든 파일을 보여 줄까요?", "Show new files in the album?"), 2,
            T("새로 만든 파일도 앨범에서 보통 파일처럼 칸으로 보여요. ‘썸네일 X 모음’에서만 빠져요. 이미 원본에서 골라 만든 것이라 썸네일을 따로 만들 일이 없어서요.",
              "New files show as tiles in the album like any file. They are left out of the ‘No thumbnail’ collection only: they were picked from an original already, so there is no thumbnail left to make."),
            T("어디에서나 보통 파일처럼 보여요. ‘썸네일 X 모음’에도 나와요.", "They show everywhere like any file, in the ‘No thumbnail’ collection too."),
            T("전체 모음, 썸네일 O·X 모음, 하위 폴더까지 보기처럼 여러 폴더를 모아 보는 곳에서는 안 보여요. 같은 그림이 원본과 두 번 나오지 않아요. 그 폴더를 직접 열면 보여요.",
              "They don't show where several folders are gathered: Everything, the two thumbnail collections, a folder shown with its subfolders. The same picture does not come up twice, as the original and as the new file. Open their folder itself and they show."),
            T("어디에서 무엇을 보일지 아래에서 하나씩 골라요.", "Choose below what shows where."));
        shown.Lines = [
            T("장면을 jpg로 저장하거나 움짤을 만들면 파일이 하나 생겨요. 그 파일은 지우기 전까지 그 자리에 그대로 있고, 여기서는 앨범에 칸으로 보일지만 정해요. 무엇을 골라도 파일은 바뀌지 않아요.",
              "Saving a scene as a JPG or making a GIF makes a file. That file stays where it is until you delete it; this only says whether it shows as a tile in the album. Whatever you choose, no file is changed."),
            T("안 보이게 한 곳에서는 앨범 아래 줄의 파일 수 옆에 ‘새로 만든 파일 12개는 안 보여요’라고 나와요. 그 글을 누르면 이 설정이 열려요.",
              "Where they are left out, the bar under the album says ‘12 new files are not shown’ beside the count of files. Click those words and this setting opens."),
            T("원본을 지웠거나 찾을 수 없게 된 새 파일은 무엇을 골라도 늘 보여요. 원본을 뷰어창에서 열면, 왼쪽 칸을 켜 두었으면 거기서는 늘 볼 수 있어요.",
              "A new file whose original was deleted or can't be found always shows, whatever is chosen. And with the original open in the viewer, the column at its left, if it is on, always has them."),
        ];
        shown.Tips = [T("‘비슷한 사진 모음’에서는 원본과 그 원본으로 만든 파일을 서로 비슷한 사진으로 묶지 않아요. 같은 그림이라 하나를 지우라고 권하게 되어서요. [[내가 하나씩 고르기]]에서 바꿀 수 있어요.",
            "In ‘Similar photos’ an original and a file made from it are not put together as similar: they are the same picture, and one of them would be suggested for deleting. [[I choose place by place]] can change that.")];
        save.Add(shown);
        bool Custom() => AppState.Settings.Get(AppSettings.MadeShown) == AppSettings.MadeShownCustom;
        foreach (var (where, title, about) in new (ChoiceSetting, string, string)[] {
            (AppSettings.MadeInEverything, T("전체 모음에서는", "In Everything"), T("[간직하기]에 추가한 폴더를 모두 모아 보는 곳이에요.", "Where every added folder is gathered.")),
            (AppSettings.MadeInCovered, T("썸네일 O 모음에서는", "In the collection of thumbnails"), T("새로 만든 파일에 썸네일을 따로 만들어 둔 때에만 해당돼요.", "This only matters for a new file you made a thumbnail of.")),
            (AppSettings.MadeInUncovered, T("썸네일 X 모음에서는", "In the no-thumbnail collection"), T("아직 썸네일을 안 만든 파일을 모아 보는 곳이에요.", "Where files without a thumbnail yet are gathered.")),
            (AppSettings.MadeInScope, T("하위 폴더까지 볼 때는", "In a folder shown with its subfolders"), T("폴더 하나와 그 아래 폴더를 한 화면에 모아 볼 때예요.", "When a folder and the folders under it are gathered in one page.")),
            (AppSettings.MadeInFolder, T("폴더를 직접 열 때는", "In a folder opened by itself"), T("‘앨범 플레이어 편집’ 폴더처럼 새 파일이 든 폴더를 직접 열었을 때예요.", "When the folder the new files are in, such as ‘Album Player edits’, is opened itself.")),
            (AppSettings.MadeInSimilar, T("비슷한 사진 모음에서는", "In Similar photos"), T("[[안 보이기]]면 원본과 그 원본으로 만든 파일을 서로 비슷한 사진으로 묶지 않아요.", "With [[None]], an original and a file made from it are not put together as similar.")),
        }) {
            var one = Of(where, title, 4,
                T("새로 만든 파일을 모두 보여요.", "Every new file shows."), T("움짤(gif, webp, mp4)만 보여요.", "Only GIFs (gif, webp, mp4) show."),
                T("사진(jpg)만 보여요.", "Only pictures (jpg) show."), T("새로 만든 파일은 안 보여요.", "New files don't show."));
            one.Lines = [about];
            one.Shown = Custom;
            one.Under = AppSettings.MadeShown.Key;
            save.Add(one);
        }
        var oldCovers = OnOff(AppSettings.OldCoverTiles, T("LoveMyShelf의 표지 파일도 칸으로 보일까요?", "Show LoveMyShelf's cover files as tiles too?"),
            T("LoveMyShelf가 저장한 jpg와 움짤 표지도 앨범에서 보통 파일처럼 칸으로 보여요. 위의 ‘앨범에 새로 만든 파일을 보여 줄까요?’를 따라요.", "The JPG and GIF covers LoveMyShelf saved show as tiles like any file. They follow ‘Show new files in the album?’ above."),
            T("원본에 붙어 있는 표지 파일은 앨범에서 따로 안 보여요. 폴더를 직접 열어도 안 보이고, 뷰어창 왼쪽 칸에서 볼 수 있어요.", "Cover files tied to their original don't show as tiles, not even with their folder opened. The column at the left of the viewer has them."));
        oldCovers.Lines = [T("파일은 있던 자리에 그대로 있어요. 원본이 없어졌거나 원본에 안 붙은 표지 파일은 무엇을 골라도 보여요. 안 보이는 것은 앨범 아래 줄의 ‘새로 만든 파일 12개는 안 보여요’에 함께 세요.",
            "The files stay where they are. One whose original is gone, or that is tied to none, shows whatever is chosen. Those that don't show are counted in ‘12 new files are not shown’ in the bar under the album.")];
        oldCovers.Shown = () => AppState.Catalog is { OldAppRan: true };
        save.Add(oldCovers);

        // ----- Scenes from videos -----
        var playback = Add("playback", T("장면 선택·건너뛰기", "Scenes & skipping"));
        var video = playback.Child("video", T("영상에서 장면 고르기", "Scenes from videos"));
        video.Add(new Card { Title = T("원하는 순간을 정확히 골라요", "Pick exactly the moment you want"),
            Lines = [T("영상은 수많은 장면이 빠르게 이어지는 거예요. 그중 딱 한 장면을 골라 썸네일로 만들 수 있어요.", "A video is a great many scenes following one another quickly. You can pick exactly one of them and make it a thumbnail.")],
            Steps = [T("영상 썸네일을 열어 재생하다가 원하는 순간 근처에서 {{Space}}를 눌러 멈춰요.", "Open a video from its thumbnail, play it, and press {{Space}} near the moment you want."),
                T("한 장면 뒤로·앞으로 키를 누르면 처음에는 영상 한 장씩 이동해요. 한 번에 더 많이 움직이게 하려면 아래에서 바꿔요.", "The step keys move one frame at a time by default. To move further at a time, change it below."),
                T("{{/}}를 누르면 그 장면이 바로 썸네일이 돼요. {{.}}를 누르면 썸네일 만들기 칸이 열리고, [[장면 고르기…]]를 누르면 앞뒤의 장면들을 한눈에 보고 고를 수 있어요.",
                  "Press {{/}} and that scene becomes the thumbnail at once. Press {{.}} for the thumbnail settings; [[Choose a scene…]] there shows the scenes before and after at a glance.")],
            Keys = [Bound(T("한 장면 뒤로 / 앞으로", "One scene back / forward"), Commands.SceneBack, Commands.SceneForward), Bound(T("뒤로 / 앞으로 건너뛰기", "Skip back / forward"), Commands.Back, Commands.Forward)] });
        video.Add(new Card { Title = ViewerTexts.RowArea.Now,
            Lines = [T("사진과 동영상에서 남길 부분을 정합니다. 모서리나 변을 끌고 비율과 픽셀 크기를 맞출 수 있습니다.", "Drag a corner or edge to select the part of a photo or video to keep. You can also set the ratio and size in pixels.")],
            Steps = [T("[[검은 띠 맞추기]]는 지금 화면의 검은 가장자리를 찾아 맞춥니다.", "[[Trim black bars]] detects the dark edges of the current frame."),
                T("[[앱에서만]]은 원본을 그대로 두고 다음에 열 때도 선택한 부분만 보여 줍니다. 오른쪽 클릭 메뉴에서 [[선택 해제]]를 누르면 풀립니다.", "[[In app only]] remembers the crop without changing the original. Use [[Clear selection]] in the right-click menu to remove it."),
                T("[[복사본으로 저장]]은 새 파일을 만듭니다. [[원본 자르기]]는 예전 파일을 휴지통에 보냅니다. 영상은 다시 만드는 데 시간이 걸립니다.", "[[Save a copy]] creates a new file. [[Crop original]] sends the old file to the Recycle Bin. Re-encoding videos takes time.")],
            Keys = [K(T("원본 자르기", "Crop original"), "P"), K(T("방금 자른 것 되돌리기", "Undo the cut just made"), "Ctrl+", "Z")],
            Tips = [T("JPG와 PNG 원본을 자를 수 있습니다. JPG는 화질을 유지하기 위해 왼쪽과 위에 일부 픽셀이 더 남을 수 있습니다.", "You can crop JPG and PNG originals. A JPG may keep a few extra pixels at the top and left to preserve quality.")] });
        var picture = Number(AppSettings.PictureStep, AppSettings.PictureStep.Title.Now, [0, 30, 100, 200, 500], 3, T("초", "s"),
            v => v == 0 ? T("한 장씩", "One picture at a time") : Seconds(v),
            v => v == 0 ? T("어떤 영상이든 정확히 한 장씩 넘어가요", "Exactly one picture, whatever the video") : v == 500 ? T("크게", "Big") : "", perUnit: 1000);
        picture.ExtraSearch = ["D", "F"];
        picture.Lines = [T("뷰어창과 움짤 미리보기에서 한 장면 뒤로 또는 앞으로 이동하면 영상이 멈춰요. 키를 누르고 있으면 계속 넘어가요.",
            "Stepping back or forward pauses the viewer or GIF preview. Hold the key to keep stepping."),
            AppSettings.PictureStep.Description!.Now + " " + T("한 장보다 짧은 시간을 적으면 한 장씩 움직여요.", "With a time shorter than one picture they move one picture at a time.")];
        // (0 is "one picture at a time"; a time typed in is 0.01 s at least, and the box is empty while it is none.)
        picture.Min = 0.01;
        picture.Blank = 0;
        video.Add(picture);
        var scene = Number(AppSettings.SceneStep, AppSettings.SceneStep.Title.Now, [150, 200, 250, 500], 4, T("초", "s"), Seconds,
            v => v == 200 ? T("보통", "Usual") : v == 150 ? T("촘촘하게", "Close together") : v == 500 ? T("듬성듬성", "Far apart") : "", perUnit: 1000);
        scene.Gist = T("짧을수록 장면이 촘촘하지만, 불러오는 데 더 오래 걸려요.", "Shorter shows scenes closer together, but takes longer to load.");
        scene.Lines = [AppSettings.SceneStep.Description!.Now, T("움짤의 손잡이는 이 간격으로 움직여요. 한 장면 뒤로·앞으로 이동하는 간격은 위에서 따로 정해요.", "The GIF handles use this interval. Set the frame step separately above.")];
        video.Add(scene);

        // ----- Skips (only in this program) -----
        var skip = playback.Child("skip", T("건너뛰기", "Skipping"));
        skip.Add(new Card { Title = T("영상을 건너뛰는 시간과 키", "How far the video skips, and with which keys"), Lines = [
            T("처음에는 {{←}} {{→}}가 5초, {{Ctrl}}과 함께 30초, {{Shift}}와 함께 1분, {{Ctrl}} + {{Alt}}와 함께 5분을 건너뛰어요. 나머지는 시간만 정해져 있고 키는 없어요.",
              "At first {{←}} {{→}} skip 5 seconds; with {{Ctrl}} 30 seconds, with {{Shift}} 1 minute, with {{Ctrl}} + {{Alt}} 5 minutes. The others have a time but no key yet."),
            T("시간마다 키를 정해 두면 그만큼 뒤로, 앞으로 가요. 키를 누르고 쓰고 싶은 키를 키보드에서 누르면 돼요. 10개까지 만들 수 있어요.",
              "Give a time its keys and they go that far back and forward. Click a key, then press the one you want. There can be up to 10.")] });
        skip.Add(new Setting { Id = AppSettings.SkipCount.Key, LagAt = _ => Lags.None, LagPerChoice = false, Title = T("얼마나 건너뛸까요?", "How far should it skip?"), Lines = [SkipTexts.Note.Now], Now = SkipNow, Of = [AppSettings.SkipCount, .. AppSettings.SkipTimes] });

        // ----- Moving covers and GIFs -----
        var gifGroup = Add("gif", T("움짤 만들기", "Making GIFs"));
        var gifGuide = gifGroup.Child("gif.guide", T("만드는 법·파일 형식", "How to make & formats"));
        var gifQuality = gifGroup.Child("gif.quality", T("화질·크기·용량", "Quality, size & limit"));
        var gifQueue = gifGroup.Child("gif.queue", T("미리보기·실제 파일", "Preview & the real file"));
        var gif = gifGuide;
        gif.Add(new Card { Title = T("움직이는 썸네일과 움짤", "Moving thumbnails and GIFs"), Lines = [
            T("영상이나 움짤로 만든 썸네일에 마우스를 올리면 썸네일 장면부터 몇 초 움직여요. 따로 만들 것은 없어요.", "A thumbnail made from a video or a GIF moves for a few seconds from its own scene while the mouse is on it. There is nothing else to make."),
            T("움짤은 영상의 한 구간을 gif, webp, mp4 파일로 따로 저장한 거예요. 채팅방이나 커뮤니티에 올릴 수 있어요.", "A GIF is a part of a video saved as a gif, webp or mp4 file of its own, to post in a chat or elsewhere."),
            T("뷰어창에서 {{'}}를 누르면 구간이 시작되고, 한 번 더 누르면 거기서 끝나서 바로 반복돼요. 세 번째로 누르면 지워져요. 마우스로는 재생바의 두 곳을 오른쪽 클릭하면 그 사이가 반복되고, Shift+오른쪽 클릭이면 지워져요.",
              "In the viewer, press {{'}} where the part starts, press it again where it ends and the part repeats right away, and a third press clears it. With the mouse: right-click two places on the playback bar and the part between them repeats; Shift + right-click clears it."),
            T("구간을 정한 뒤 {{;}}를 누르면 [[움짤 만들기]]를 열지 않고 백그라운드에서 만들어요. 돌리거나 확대한 모양, 그려 둔 영역, 밝기와 색이 들어가요. 처음 설정에서는 뷰어창에서 영상을 닫으면 만들기 시작해요.",
              "With a part marked, press {{;}} and the GIF is made in the background without opening [[Make a GIF]]. The turn, the zoom, the drawn box, brightness and colors go in. With the first setting, making starts once no video is open in the viewer."),
            T("구간을 그대로 동영상 파일로 갖고 싶으면 {{]}}를 누르거나 아래 줄의 [[이 구간만 새 파일로]]를 눌러요. 필요 없는 구간을 없애려면 {{\\}}나 [[이 구간 버리기]]예요. 처음 값 ‘빠르고 정확하게’는 고른 자리에서 딱 맞게, 빠르게 만들어요(‘새로 만든 파일 저장하기’의 ‘구간을 버리거나 새 파일로 남길 때 어떻게 만들까요?’).",
              "To have the part as a video file of its own, press {{]}} or click [[Keep only this part as a new file]] in the bottom row. To get rid of a part, {{\\}} or [[Throw this part away]]. The first value, ‘Quick and exact’, makes it right where you chose, and quickly (‘How should a part be thrown away or kept as a new file?’ under ‘Saving new files’).")] });
        gif.Add(QueueLink());
        gif.Add(new Card { Title = T("장면 띠에서 구간을 정해요", "Set the part on the scene strip"), Lines = [
            T("뷰어창에서 영상을 오른쪽 클릭하면 맨 위에 [[움짤 만들기]]가 있어요. 그것을 누르거나 {{[}}를 누르면 그 자리에서 움짤 만들기가 열려요. 오른쪽에 설정 칸, 아래에 장면 띠가 나와요. 앨범에서 썸네일을 오른쪽 클릭한 메뉴의 [[움짤 만들기]]와 뷰어창 오른쪽 썸네일 메뉴의 [[이 썸네일 기준으로 움짤 만들기]]도 같아요. 영상에서 정해 둔 구간이 있으면 그 구간으로 열려요. 다 만들거나 닫으면 보던 영상으로 돌아와요.",
              "In the viewer, right-click the video: [[Make a GIF]] is at the very top. Click it, or press {{[}}, and it opens right there: the settings at the right, the scene strip at the bottom. [[Make a GIF]] in a thumbnail's right-click menu in the album, and [[Make a GIF from this thumbnail]] in the menu of a thumbnail at the right of the viewer, do the same. If a part is marked in the video, it opens at that part. Made or closed, the video is there again."),
            T("아래쪽에는 영상의 장면이 가로로 길게 늘어선 띠가 있어요. 그림 위쪽에 슬라이더처럼 생긴 얇은 줄이 있어요. 색이 칠해진 부분이 움짤에 들어갈 구간이고, 그 양 끝의 동그란 손잡이 두 개가 시작과 끝이에요. 그 줄 위의 작은 카드 표시는 처음에 보던 장면이고, 그림 아래쪽에서 움직이는 동그란 점은 미리보기가 지금 재생 중인 곳이에요.",
              "At the bottom is a strip with the video's scenes laid out in a long row. Over the pictures runs a thin bar like a slider: its colored part is what goes into the GIF, and the two round handles at the ends of that part are the start and the end. The small card on that bar is the scene you were on, and the round dot moving under them is where the preview is playing now.")], Steps = [
            T("손잡이 두 개를 시작과 끝 위치로 끌어요. 손잡이는 한 장면씩([[영상에서 장면 고르기]]의 장면 간격만큼) 움직이고, 띠 아래의 [[‹]] [[›]] 버튼도 한 장면씩 옮겨 줘요.", "Drag the two handles to the start and the end. The handles move one scene at a time (by the scene step under [[Scenes from videos]]), and the [[‹]] [[›]] buttons under the strip also move them one scene at a time."),
            T("띠의 그림을 끌거나 띠 위에서 마우스 휠을 굴리면 영상의 다른 부분을 볼 수 있어요. 휠 한 칸에 띠의 4분의 1씩 움직이고, 아래로 굴리면 뒤쪽, 위로 굴리면 앞쪽으로 가요. 손잡이는 그 자리에 그대로 있어요. [[보던 장면으로]]를 누르면 처음에 보던 장면으로 돌아와요. {{Ctrl}}을 누른 채 휠을 굴리면 띠에 보이는 시간이 길어지고 짧아져요.",
              "Drag the pictures in the strip, or roll the mouse wheel over the strip, to see other parts of the video. Each notch of the wheel moves a quarter of the strip: down goes later, up goes earlier. The handles stay where they are. Click [[Back to your scene]] to return to the scene you were on. {{Ctrl}} and the wheel show more or less of the video."),
            T("구간 바깥을 더블클릭하면 구간이 그곳까지 늘어나요. 구간 왼쪽이면 시작이, 오른쪽이면 끝이 그곳으로 와요. 멀리 옮길 때는 끄는 것보다 빨라요. 구간 안쪽을 더블클릭하면 끝 하나가 그곳으로 당겨져요. 보던 장면보다 앞이면 시작이, 뒤면 끝이 와요.",
              "Double-click outside the part and the part grows to there: to the left of the part the start comes there, to the right of it the end. It is quicker than dragging when the place is far. Double-click inside the part and an end comes in to there: before your scene the start, after it the end."),
            T("속도와 재생 방식을 골라요. 속도는 [[−]]와 [[+]]로 0.1배씩 바꿔요. 0.2배부터 4배까지 되고, 누르고 있으면 계속 바뀌어요. [[원래대로]]를 누르면 1배로 돌아와요. [[2배]]를 누르면 바로 2배가 되고, 한 번 더 누르면 1배로 돌아와요. [[반복]]은 처음부터 끝까지를 계속 반복하고, [[왕복]]은 끝까지 갔다가 거꾸로 돌아오고, [[거꾸로]]는 끝에서부터 거꾸로 재생해요.",
              "Choose the speed and the play style. The speed changes by 0.1× at a time with [[−]] and [[+]], from 0.2× to 4×; hold one and it keeps changing, and [[Reset]] returns it to 1×. [[2×]] goes straight to 2×, and pressing it again returns to 1×. [[Loop]] keeps repeating from start to end, [[Back and forth]] goes to the end and then comes back in reverse, and [[Backward]] plays in reverse from the end."),
            T("구간을 바꾸면 위쪽에 미리보기가 바로 나와요. 마음에 들면 [[만들기]]를 눌러요. 움짤 만들기는 바로 닫히고 실제 파일은 백그라운드에서 만들어져요. 저장될 모습을 먼저 보고 싶으면 [[만들기]] 옆의 [[결과 보기]]를 눌러요. (아래 설정에서 ‘구간을 정하면 자동으로 미리 만들기’를 골라 두면, 기다리는 동안 실제 파일이 저절로 만들어지고 미리보기가 그 파일로 바뀌어요.)",
              "When you change the part, the preview shows at the top right away. If you like it, click [[Make]]. It closes right away and the real file is made in the background. To see how it will be saved first, click [[See the result]] beside [[Make]]. (If you choose ‘By itself in the background’ in the settings below, the real file is made by itself while you wait and the preview changes to it.)")],
            Keys = [K(T("마지막에 잡은 손잡이를 한 장면씩 옮기기 (Shift와 함께면 1초씩)", "Move the handle you last held one scene at a time (1 second with Shift)"), "←", "→"), K(T("앞뒤 장면 보기", "See earlier and later scenes"), T("휠", "Wheel")),
                K(T("구간 바깥으로 시작이나 끝 옮기기", "Bring the start or the end to a place outside the part"), T("더블클릭", "Double-click")),
                Bound(T("원래 속도 / 0.1배 느리게 / 0.1배 빠르게 / 2배", "Original speed / 0.1× slower / 0.1× faster / 2×"), Commands.SpeedReset, Commands.Slower, Commands.Faster, Commands.Double), K(T("미리보기 일시정지 / 재생", "Pause / play the preview"), "Space"),
                Bound(T("멈춘 채 한 장면씩 보기", "Look one scene at a time, paused"), Commands.SceneBack, Commands.SceneForward), K(T("보는 장면을 시작으로 / 끝으로", "Start / end at the scene you see"), "[", "]"), K(T("만들기", "Make"), "Enter"), K(T("닫기", "Close"), "Esc")],
            Tips = [T("파일은 백그라운드에서 만드니까 그동안 다른 일을 해도 돼요. 다 되면 알려 줘요.", "The making runs by itself in the background, so you can keep doing other things meanwhile. You are told when it's done.")] });
        gif.Add(new Card { Title = T("gif·webp·mp4는 무엇이 다른가요? 어떤 걸 고르면 좋을까요?", "gif, webp, mp4: which one should you choose?"), Lines = [
            T("움짤은 세 가지 파일 형식 중 하나로 저장할 수 있어요.", "A GIF can be saved in one of three file formats."),
            T("잘 모르겠다면 → webp: 색이 곱고 용량이 작아요. 디스코드에서도 움직여요.", "Not sure → webp: smooth colors and a small size. It moves on Discord too."),
            T("webp가 움직이지 않는 곳에 올릴 거라면 → gif: 어디에 올려도 움직여요.", "Posting it where webp doesn't move → gif: it moves wherever you post it."),
            T("동영상으로 올라가도 괜찮다면 → mp4: 용량이 가장 작고 선명해요.", "Fine with it going up as a video → mp4: the smallest size and sharp.")] });
        var gifCard = new Card { Title = "gif", Lines = [
            T("가장 널리 쓰이는 움직이는 그림 형식이라 거의 모든 곳에서 움직여요.", "The most widely used format for moving pictures, so it moves almost everywhere."),
            T("대신 그림 한 장에 색을 256가지까지만 쓸 수 있어요. 그래서 얼굴이나 조명처럼 색이 부드럽게 이어지는 부분에 자잘한 점무늬나 계단 같은 줄이 생길 수 있어요.", "But each picture can use only up to 256 colors. So where colors change smoothly, as on faces or under stage lights, tiny dot patterns or step-like lines can appear."),
            T("셋 중 용량이 가장 커요. 길고 크게 만들수록 용량이 빠르게 늘어요.", "Its files are the biggest of the three. The longer and bigger you make it, the faster the size grows.")],
            Tips = [T("디스코드, X(트위터) 같은 곳에서도 움직여요. 다만 올릴 수 있는 파일 용량에 제한이 있어요.", "It moves on Discord, X (Twitter) and similar places too. But there is a limit on the size of file you can upload.")] };
        var webpCard = new Card { Title = "webp", Lines = [
            T("구글이 만든 비교적 새로운 형식이에요. gif처럼 움직이면서도 색을 훨씬 곱게 담고, 용량도 훨씬 작아요.", "A fairly new format made by Google. It moves like a gif but holds colors much more smoothly, and its size is much smaller."),
            T("대신 아직 지원하지 않는 곳이 있어요. 오래된 프로그램이나 일부 앱에서는 첫 장면만 멈춘 그림으로 보이거나 아예 열리지 않아요.", "But some places don't support it yet. In older programs and some apps, only the first scene shows as a still picture, or it doesn't open at all.")],
            Tips = [T("디스코드에서도 gif처럼 움직여요.", "It moves like a gif on Discord too.")] };
        var mp4Card = new Card { Title = "mp4", Lines = [
            T("동영상 형식이에요. 셋 중 용량이 가장 작고 화질도 가장 좋아요. 소리도 들어가요.", "A video format. Of the three, its size is the smallest and its picture quality is the best. It has the sound too."),
            T("대신 그림이 아니라 동영상으로 취급돼요. 올리는 곳에 따라 재생 버튼이 붙거나, 눌러야 재생되거나, 한 번만 재생되고 멈출 수 있어요.", "But it is treated as a video, not a picture. Depending on where you post it, it may get a play button, play only when clicked, or play once and stop.")] };
        gif.Add(new FoldGroup("gif.formats.detail", T("형식별 자세한 특징", "Detailed format guide"), gifCard, webpCard, mp4Card));
        gif = gifQuality;
        var format = Of(AppSettings.MovingFormat, T("움짤을 처음에 어떤 형식으로 만들까요?", "Which format should a GIF start as?"), 1,
            T("어디서나 움직여요 · 용량이 커요", "Moves everywhere · big size"), T("색이 곱고 용량이 작아요 · 안 되는 곳도 있어요", "Smooth colors, small size · doesn't work in some places"),
            T("용량이 가장 작고 선명해요 · 동영상으로 올라가요 · 소리도 들어가요", "Smallest size and sharp · goes up as a video · with its sound"));
        format.Lines = [T("움짤 만들기를 열었을 때 처음 선택돼 있을 형식이에요. 거기서 그때그때 바꿀 수도 있어요. 뷰어창에서 구간을 정하고 {{;}}를 눌러 바로 만드는 움짤도 이 형식이에요.", "This is the format selected at first when Make a GIF opens. You can also change it there each time. A part marked in the viewer and saved with {{;}} is made in it too.")];
        gif.Add(format);
        var work = Of(AppSettings.MovingWebpWork, T("webp는 얼마나 꼼꼼하게 압축할까요?", "How carefully should webp be compressed?"), 1, T("약 10~15초", "About 10 to 15 seconds"), T("약 6~8초 · 용량이 약 2% 커져요", "About 6 to 8 seconds · about 2% bigger"), T("약 4~6초 · 용량이 약 4~10% 커져요", "About 4 to 6 seconds · about 4 to 10% bigger"));
        work.Gist = T("덜 꼼꼼할수록 빨리 만들어지지만(10~15초 → 4~6초), 용량이 2~10% 커져요.", "Less careful is faster (10–15 s → 4–6 s), but files are 2–10% bigger.");
        work.Lines = [T("webp는 용량이 작은 대신 mp4보다 만드는 데 훨씬 오래 걸려요. 덜 꼼꼼하게 압축하면 더 빨리 만들어지고 용량이 조금 커져요. 화질 설정은 그대로예요. gif와 mp4에는 영향이 없어요.",
            "Webp has a small size but takes much longer to make than mp4. Compressing it less carefully makes it sooner, and the size gets a little bigger. The picture quality setting stays the same. It has no effect on gif and mp4."),
            T("아래 숫자는 길이 3초, 1초에 30장, 가로 1280픽셀로 만들었을 때 잰 값이에요. 컴퓨터와 영상에 따라 달라요.", "The numbers below were measured for 3 seconds long, 30 pictures a second and 1280 pixels wide. They depend on the computer and the video.")];
        work.Shown = () => AppState.Settings.Get(AppSettings.MovingFormat) == AppSettings.MovingWebp;
        work.Under = AppSettings.MovingFormat.Key;
        gif.Add(work);
        var quality = Number(AppSettings.MovingQuality, T("화질은 어느 정도로 할까요?", "How high should the picture quality be?"), [MovingOptions.High, MovingOptions.Normal, MovingOptions.Low], 1, "",
            v => v == MovingOptions.High ? T("높게", "High") : v == MovingOptions.Normal ? T("보통", "Normal") : v == MovingOptions.Low ? T("낮게", "Low") : Plain(v),
            v => v == MovingOptions.High ? T("색이 가장 고와요. (숫자로는 90)", "The smoothest colors. (90 as a number)") : v == MovingOptions.Normal ? T("대부분의 움짤은 이걸로 충분해요. (75)", "This is enough for most GIFs. (75)") : T("용량이 작아져요. gif는 색을 128가지만 써서 얼굴 그림자에 줄무늬가 보일 수 있어요. (55)", "The size gets smaller. A gif uses only 128 colors, so stripes may show in shadows on faces. (55)"));
        quality.Gist = T("높을수록 선명하지만 용량이 커지고 만드는 시간이 늘어요. 작업은 대기열에 쌓여 저장되므로 컴퓨터를 안 쓸 때 얼마든지 만들 수 있어요.", "Higher looks sharper, with larger files and longer making time; jobs are saved in the queue to run anytime you are not using the computer.");
        quality.Lines = [T("화질이 높을수록 보기 좋지만 용량이 커져요. gif에서는 색을 몇 가지 쓰고 얼마나 곱게 섞을지, webp와 mp4에서는 그림을 얼마나 압축할지를 정해요. 만드는 경우에만 부담이 생기고 작업이 대기열에 쌓여 저장되므로 컴퓨터를 사용하지 않을 때 얼마든지 처리할 수 있어요.",
            "The higher the picture quality, the better it looks, but the bigger the size gets. For gif it sets how many colors are used and how finely they are mixed; for webp and mp4 it sets how much the picture is compressed. Extra work happens only while making, and jobs are saved in the queue so you can run them anytime you are not using the computer.")];
        gif.Add(quality);
        var rate = Number(AppSettings.MovingRate, T("1초에 몇 장으로 만들까요? (부드러움)", "How many pictures per second? (smoothness)"), MovingPane.PresetsOf(true), 3, T("장", "pictures"), v => L.PF("1초에 {0}장", "{0} a second", Plain(v)),
            v => v switch { 10 => T("뚝뚝 끊겨 보여요 · 용량이 작아요", "Looks choppy · small size"), 15 => T("부드러움과 용량이 적당해요", "A good balance of smoothness and size"), 24 => T("영화와 같아요", "Same as movies"), 30 => T("아주 부드러워요", "Very smooth"), _ => "" });
        rate.Gist = T("많을수록 부드럽지만 용량이 커져요(30장은 15장의 약 2배).", "More frames are smoother, but files are bigger (30 fps is about twice 15 fps).");
        rate.Lines = [T("움직이는 그림은 그림 여러 장을 빠르게 넘겨서 보여 주는 거예요. 1초에 넘기는 장수가 많을수록 부드럽지만 그만큼 용량도 커져요. 1초에 30장이면 15장일 때보다 용량이 약 2배가 돼요.",
            "A moving picture is many pictures shown quickly one after another. The more pictures per second, the smoother it is, but the bigger the size gets. At 30 a second the size is about twice that at 15.")];
        rate.Max = MovingOptions.RateLimit(highRate);
        gif.Add(rate);
        var side = Number(AppSettings.MovingSide, T("크기는 얼마로 시작할까요?", "What size should it start at?"), MovingPane.PresetsOf(false), 3, T("픽셀", "pixels"), v => T(Plain(v) + "픽셀", Plain(v) + " pixels"),
            v => v == 480 ? T("채팅에 올려 작게 볼 때", "For viewing small in a chat") : v == 960 ? T("대부분의 화면에서 선명해요", "Sharp on most screens") : v == 1280 ? T("아주 선명해요", "Very sharp") : "");
        side.Gist = T("클수록 선명하지만 용량이 크게 늘어요(크기 2배면 용량 약 4배). 만드는 작업은 대기열에 쌓여 저장되므로 컴퓨터를 안 쓸 때 얼마든지 할 수 있어요.", "Bigger is sharper, with larger files (twice as wide is ~4× bigger); making jobs are saved in the queue to run anytime you are not using the computer.");
        side.Lines = [T("가로로 긴 움짤은 가로 크기, 세로로 긴 움짤은 세로 크기예요. 클수록 선명하지만 용량이 커져요. 크기가 2배가 되면 용량은 약 4배가 돼요. 원본보다 크게 만들지는 않아요(원본이 더 작으면 원본 크기로 만들어요). 만드는 경우에만 부담이 생기고 작업이 대기열에 쌓여 저장되므로 컴퓨터를 사용하지 않을 때 얼마든지 처리할 수 있어요.",
            "The size is the width of a wide GIF or the height of a tall one. The bigger, the sharper, but the bigger the file gets. Twice as long makes it about four times as big. It is never made bigger than the original (if the original is smaller, it is made at the original's size). Extra work happens only while making, and jobs are saved in the queue so you can run them anytime you are not using the computer.")];
        side.Min = MovingOptions.SmallestSide;
        side.Max = MovingOptions.SideLimit(largeSide);
        gif.Add(side);
        var fast = OnOff(AppSettings.MovingHighRate, AppSettings.MovingHighRate.Title.Now, new Choice(Texts.On.Now), new Choice(Texts.Off.Now), offFirst: true);
        fast.Gist = T("60fps 움직임을 살리지만, 파일이 커지고 만들기·미리보기가 느려져요.", "Keeps 60 fps motion, but files are bigger and making/previewing is slower.");
        fast.Lines = [T("60fps 영상의 움직임을 그대로 살려요. 대신 파일이 커지고 만들기와 미리보기가 느려져요.", "Keeps the motion of 60 fps video. Files get bigger, and making them and previewing them take longer.")];
        var big = OnOff(AppSettings.MovingLargeSide, AppSettings.MovingLargeSide.Title.Now, new Choice(Texts.On.Now), new Choice(Texts.Off.Now), offFirst: true);
        big.Gist = T("4K 화질을 살리지만, 메모리와 만드는 시간이 크게 늘어요.", "Keeps 4K sharpness, but uses much more memory and time.");
        big.Lines = [T("4K 원본을 선명하게 살려요. 메모리와 시간이 크게 늘어서, 그래픽 카드가 있거나 빠른 PC에 맞아요.", "Keeps 4K originals sharp. It takes much more memory and time, so it suits a PC with a graphics card or a fast PC.")];
        big.Found = async () => { string? card = await Task.Run(AlbumPlayer.Windows.Graphics.StrongestName); return T("그래픽 카드 ", "Graphics card ") + (card ?? T("이름을 확인하지 못했어요", "Unknown")); };
        var around = Number(AppSettings.MovingAround, T("처음에 보던 장면 앞뒤로 몇 초를 잡을까요?", "How many seconds before and after your scene at first?"), [0.5, 1, 1.5, 2, 3], 2, T("초", "s"),
            v => L.PF("앞뒤 {0}초씩 (모두 {1}초)", "{0} s each ({1} s in all)", Plain(v), Plain(v * 2)));
        around.Lines = [T("움짤 만들기를 열면 손잡이 두 개가 보던 장면의 앞과 뒤에 놓여 있어요. 처음에 그 장면에서 각각 몇 초 떨어진 곳에 놓을지 정해요. 1.5초면 앞 1.5초 + 뒤 1.5초로 모두 3초짜리가 돼요. 손잡이를 끌어 언제든 바꿀 수 있어요. 영상에서 구간을 정해 두었으면 그 구간으로 시작해요.",
            "When Make a GIF opens, the two handles sit before and after your scene. This sets how many seconds from that scene each one sits at first. With 1.5 seconds, it is 1.5 before + 1.5 after, 3 seconds in all. You can change it any time by dragging the handles. If a part was marked in the video, it starts as that part.")];
        var strip = Number(AppSettings.MovingStripSeconds, T("장면 띠에 처음 몇 초를 보여 줄까요?", "How many seconds should the scene strip show at first?"), [4, 6, 10, 20, 30], 3, T("초", "s"), Seconds,
            v => v == 4 ? T("세밀하게 맞추기 쉬워요", "Easy to set precisely") : v == 10 ? T("적당해요", "About right") : v == 30 ? T("앞뒤를 넓게 볼 수 있어요", "You can see far before and after") : "");
        strip.Lines = [T("움짤 만들기를 처음 열었을 때 띠 한 줄에 영상을 몇 초 분량 보여 줄지 정해요. 보던 장면이 가운데에 와요. 짧을수록 손잡이를 세밀하게 옮기기 쉽고, 길수록 앞뒤를 넓게 볼 수 있어요. 띠의 그림을 끌면 안 보이던 부분도 볼 수 있어요.",
            "This sets how many seconds of the video one row of the strip shows when Make a GIF first opens. Your scene comes in the middle. The shorter it is, the easier it is to move the handles precisely; the longer, the further before and after you can see. Drag the pictures in the strip to see the parts that weren't showing.")];
        gif.AddDetails(fast, big, around, strip);
        gif = gifGuide;
        gif.Add(new Card { Title = T("뒤집기·재생 횟수·멈춤·글자·목표 용량", "Flip, plays, a pause, text and a size limit"), Lines = [
            T("움짤 만들기의 오른쪽 칸에 있어요. 창이 좁으면 칸이 접혀 있는데, 아래 줄 끝의 [[◂ 설정]]을 누르면 펴져요.", "They are in the column at the right of Make a GIF. In a narrow window the column is folded; [[◂ Settings]] at the end of the bottom row opens it."),
            T("[[뒤집기]]: 좌우나 위아래로 뒤집어요. [[자르기]]: 장면 전체를 보여 주고, 썸네일 만들 때처럼 테두리를 옮기고 크기를 바꿀 수 있어요. [[재생 횟수]]: 몇 번 재생할지예요. 0이면 계속 반복해요(mp4는 영상이라 해당 없어요). [[끝에서 멈춤]]: 마지막 장면에서 몇 초 멈췄다가 다시 시작할지예요. [[부드러운 반복]]: 끝이 처음으로 서서히 이어져요. 처음에는 0.02초로 켜져 있어요. MP4에 소리를 넣으면 소리가 먼저라서 잇지 않아요.",
              "[[Flip]]: turn the picture left ↔ right or up ↕ down. [[Crop]]: shows the scene whole and lets you move and resize the frame, like when you make a thumbnail. [[Plays]]: how many times it plays, 0 means forever (an mp4 always plays as a video). [[Pause at the end]]: how many seconds the last picture stays before it starts again. [[Smooth loop]]: the end fades into the start. It begins turned on, at 0.02 seconds. With sound in an MP4 the sound comes first and it is not joined."),
            T("[[글자]]: 글자를 넣어요. 200자까지 되고 {{Enter}}를 누르면 다음 줄이에요. [[글자 크기]]는 그림 높이의 몇 %인지예요(8이 무난해요). [[글자 꾸미기]]를 펼치면 글꼴, 글자색, 테두리, 글자 뒤 띠를 바꿀 수 있어요.",
              "[[Text]]: puts text on it, up to 200 letters; {{Enter}} begins another line. [[Text size]] is a percent of the picture's height (8 is a good start). Unfold [[Text style]] for the font, the color of the letters and their edge, and a band behind them."),
            T("글자를 원하는 자리에 정확히 놓으려면 미리보기 위의 글자를 마우스로 끌거나, [[정확한 자리]]에 가로·세로 위치(%)를 넣어요. 글자는 그림 밖으로 나가지 않아요.",
              "To put the text exactly where you want, drag it on the preview with the mouse, or type the place across and down (%) in [[Exact place]]. The text never goes outside the picture."),
            T("[[보정]]: 펼치면 [[자동 보정]]을 쓰거나 밝기, 대비, 채도, 색 온도, 선명하게를 이 움짤에 맞게 조절할 수 있어요. 밝은 곳·어두운 곳, 생동감은 [[더 보기]] 안에 있어요. [[일부만]]을 누르면 미리보기에서 고른 곳만 보정해요.", "[[Adjust]]: unfold it to use [[Auto adjust]] or set brightness, contrast, saturation, color temperature and sharpness for this GIF. The bright and dark areas and vibrance are under [[More]]. [[Only a part]] adjusts only the place you pick on the preview."),
            T("[[화질]]: 높게·보통·낮게 말고도 1~100 사이 숫자를 직접 넣을 수 있어요. 높을수록 선명하고 용량이 커요.", "[[Picture quality]]: besides High, Normal and Low you can type any number from 1 to 100. Higher is sharper and bigger."),
            T("[[목표 용량]]: [[이 크기 안으로]]를 체크하고 MB를 넣어요. 만든 파일이 더 크면 알아서 다시 작게 만들어요(먼저 크기를, 그래도 크면 장 수와 화질을 낮춰요. 더 줄일 수 없으면 큰 채로 두고 알려요).",
              "[[Size limit]]: tick [[Fit under]] and type a size in MB. If the file comes out bigger, it is made again smaller (the picture first, then fewer pictures and a lower quality; if it can't get smaller, it stays as it is and you are told).")] });
        gif = gifQuality;
        var limit = Number(AppSettings.MovingLimit, T("움짤의 최대 용량은 얼마로 할까요?", "How big may a GIF's file be at most?"), [0, 5, 10, 20], 4, "MB", v => v == 0 ? T("제한 없음", "No limit") : Plain(v) + "MB",
            v => v == 0 ? T("가장 빨리 만들어요", "Made the fastest") : "");
        limit.Gist = T("용량을 맞추면 올리기 쉽지만, 여러 번 다시 만들어 오래 걸릴 수 있어요.", "Fits upload limits, but may re-encode several times and take longer.");
        limit.Lines = [T("적은 용량을 넘으면 크기부터 줄이고, 그래도 크면 장 수와 화질을 낮춰서 다시 만들어요. 여러 번 다시 만들 수 있어서 그만큼 오래 걸려요. 0을 적으면 제한이 없어요.",
            "If the file is bigger, it is made again at a smaller size, then with fewer pictures and a lower quality. It may be made several times, so it takes longer. 0 means no limit."),
            T("{{;}}로 바로 만드는 움짤과 움짤 만들기에 모두 쓰여요. 움짤 만들기에 따로 적은 용량이 있으면 거기서는 그것을 써요.",
            "It is used for the {{;}} key and for Make a GIF. If you typed another size in Make a GIF, that one is used there.")];
        gif.Add(limit);
        gif = gifGuide;
        gif.Add(new Card { Title = T("이미 있는 움짤 용량 줄이기", "Make a moving picture you already have smaller"), Lines = [
            T("gif나 webp 파일의 썸네일을 오른쪽 클릭하고 [[움짤 용량 줄이기…]]를 눌러요. 목표 용량과 화질을 넣고 [[줄이기]]를 누르면 돼요.", "Right-click the thumbnail of a gif or webp and choose [[Make this moving picture smaller…]]. Type the size to stay under and the quality, then press [[Make it smaller]]."),
            T("같은 폴더에 ‘이름 (작게)’로 작은 사본이 생겨요. 원래 파일은 그대로 둬요.", "A smaller copy is saved next to it as ‘name (smaller)’. The file itself stays as it is.")] });
        gif = gifQueue;
        gif.Add(new Card { Title = T("미리보기와 실제 파일", "The preview and the real file"), Lines = [
            T("움짤 만들기 가운데에는 먼저 미리보기가 나와요. 미리보기는 영상에서 장면을 듬성듬성 뽑아 바로 보여 주는 것이라, 실제 파일보다 조금 끊겨 보이고 덜 선명해요. 실제 파일은 저장될 파일 그 자체예요. 실제 파일이 만들어지면 미리보기 자리에 그 파일이 그대로 재생되고, 용량도 정확하게 표시돼요.",
              "Make a GIF shows the preview in the middle first. The preview is scenes taken from the video at wide intervals and shown right away, so it looks a little choppier and less sharp than the real file. The real file is the very file that will be saved. When the real file is made, it plays as it is in the preview's place, and the size is shown exactly."),
            T("실제 파일을 만드는 데는 시간이 걸려요. 길이 3초, 1초에 30장, 가로 1280픽셀로 만들었을 때 mp4는 약 2~3초, webp는 약 10~15초, gif는 약 12~28초였어요(컴퓨터와 영상에 따라 달라요). 구간을 조금만 바꿔도 파일 속 그림이 전부 달라지기 때문에 처음부터 다시 만들어요.",
              "Making the real file takes time. For 3 seconds long, 30 pictures a second and 1280 pixels wide, MP4 took about 2 to 3 seconds, WebP about 10 to 15 and GIF about 12 to 28 (it depends on the computer and the video). Even if you change the part only a little, the file is made again from the start, because every picture in it changes."),
            T("이 둘을 어떻게 보여 줄지는 아래 설정들로 정해요. 움짤 만들기에서 [[미리보기 설정]]을 누르면 바로 여기로 와요.", "The settings below choose how these two are shown. In Make a GIF, [[Change how the preview works]] brings you straight here.")] });
        var real = Of(AppSettings.MovingReal, T("실제 파일은 언제 만들까요?", "When should the real file be made?"), 1,
            T("손잡이를 놓고 잠시 기다리면 백그라운드에서 만들기 시작해요. 다 되면 미리보기가 실제 파일로 바뀌고, [[만들기]]를 누르면 바로 끝나요.\n고르면 아래에서 기다릴 시간을 정할 수 있어요.", "Let go of the handle and wait a moment, and it starts being made in the background. When it is done the preview changes to the real file, and clicking [[Make]] finishes right away.\nChoose it and you can set how long to wait, below."),
            T("미리보기만 나오고, 용량은 ‘약 3MB’처럼 어림값으로 표시돼요. [[만들기]]를 누르면 움짤 만들기가 닫히고 백그라운드에서 만들기 시작해요.\n저장될 모습을 먼저 확인하고 싶을 때는 [[만들기]] 옆의 [[결과 보기]]를 누르면 돼요.", "Only the preview is shown, and the size is a rough value like ‘about 3 MB’. Click [[Make]] and it closes and the file starts being made in the background.\nWhen you want to check how it will be saved first, click [[See the result]] beside [[Make]]."));
        real.Gist = T("자동 미리 만들기는 결과를 바로 보지만, 고치는 동안 뒤에서 CPU를 써요.", "Auto-making shows the real result right away, but uses CPU behind while you adjust.");
        gif.Add(real);
        var delay = Number(AppSettings.MovingDelay, T("손잡이를 놓은 뒤 얼마나 기다렸다가 만들기 시작할까요?", "How long after you let go should the real file start being made?"), [500, 700, 1000, 1500, 3000], 3, T("초", "s"), Seconds,
            v => v switch { 500 => T("가장 빨리 시작해요", "Starts the soonest"), 700 => T("적당해요", "About right"), 1500 => T("조금씩 여러 번 고칠 때 좋아요", "Good when you adjust little by little"), 3000 => T("천천히 고를 때", "For choosing slowly"), _ => "" }, perUnit: 1000);
        delay.Lines = [T("구간이나 설정을 바꾼 뒤 이 시간 동안 아무것도 바꾸지 않으면 실제 파일을 만들기 시작해요. 그 전에 다시 바꾸면 처음부터 다시 기다려요. 짧으면 실제 파일이 빨리 나오지만, 조금씩 여러 번 고칠 때는 만들다 만 작업이 자주 버려져요. 위에서 ‘구간을 정하면 자동으로 미리 만들기’를 골랐을 때만 쓰는 값이에요.",
            "After you change the part or a setting, the real file starts being made if nothing changes for this long. Change something again before that and the wait starts over. A short wait brings the real file sooner, but when you adjust little by little, half-made work gets thrown away more often. This value is used only when ‘By itself in the background’ is chosen above.")];
        delay.Shown = () => AppState.Settings.Get(AppSettings.MovingReal) == AppSettings.MovingAuto;
        delay.Under = AppSettings.MovingReal.Key;
        gif.Add(delay);
        var step = Number(AppSettings.MovingPreviewStep, T("미리보기 장면을 몇 초 간격으로 뽑을까요?", "How many seconds apart should the preview read scenes?"), [50, 100, 200, 500], 4, T("초", "s"), Seconds,
            v => v switch { 50 => T("아주 부드러워요", "Very smooth"), 100 => T("조금 덜 부드러워요 · 메모리를 덜 써요", "A little less smooth · uses less memory"), 200 => T("조금 끊겨요", "A little choppy"), 500 => T("뚝뚝 끊겨요 · 메모리를 가장 덜 써요", "Choppy · uses the least memory"), _ => "" }, perUnit: 1000);
        step.Gist = T("짧을수록 미리보기가 부드럽지만, 메모리를 더 쓰고 만드는 데 오래 걸려요.", "Shorter makes the preview smoother, but uses more memory and takes longer.");
        step.Lines = [T("움짤 만들기의 미리보기에만 쓰는 값이에요. 구간을 바꾸면 이 간격으로 뽑은 장면을 바로 보여 주고, 실제 파일이 만들어지면 그 파일로 바뀌어요. 완성된 움짤에는 영향이 없고, [[영상에서 장면 고르기]]의 장면 간격과도 관계없어요.",
            "This value is used only for the preview in Make a GIF. When you change the part, scenes read this far apart are shown right away, and when the real file is made it changes to that file. It has no effect on the finished GIF and has nothing to do with the scene step under [[Scenes from videos]]."),
            T("영상은 간격을 넓혀도 미리보기가 더 빨리 나오지는 않아요. 어느 쪽이든 그 구간의 장면을 전부 읽어야 하기 때문이에요. 영상이 원래 가진 프레임보다 더 잘게 읽을 수는 없어요. 고른 구간이 길어서 장면이 400장을 넘으면(그림이 크면 그보다 적어도), 컴퓨터가 느려지지 않도록 미리보기만 간격을 조금 넓혀요.",
            "For a video, a wider spacing does not make the preview appear sooner: the video's scenes all have to be read either way. It can't read more finely than the frames the video has. If the part you chose is long and would need more than 400 scenes (fewer when the pictures are big), only the preview widens the spacing a little so that the computer doesn't slow down."),
            T("0.001초까지 적을 수 있어요. 간격이 작을수록 미리보기를 만드는 데 오래 걸릴 수 있어요.", "You can type as small as 0.001 s. The smaller it is, the longer the preview can take to make.")];
        gif.Add(step);
        var tall = Number(AppSettings.MovingStripHeight, T("장면 띠 그림 높이는 얼마로 할까요?", "How tall should the scene strip's pictures be?"), [56, 72, 156, 240], 4, "px", v => Plain(v) + " px",
            v => v switch { 56 => T("가장 작게 · 미리보기가 가장 커요", "Smallest · the biggest preview"), 72 => T("보통", "Usual"), 240 => T("크게 · 구간 고르기가 쉬워요", "Big · easier to pick the part"), _ => "" });
        tall.Lines = [T("움짤 만들기에서 미리보기와 장면 띠 사이의 선을 위아래로 끌어도 바뀌어요. 선을 두 번 누르면 보통 크기로 돌아가요. 창이 낮으면 미리보기가 절반쯤은 늘 남아요.",
            "In Make a GIF you can also drag the line between the preview and the scene strip up or down. Double-click the line for the usual size. If the window is short, the preview keeps at least about half of it.")];
        gif.Add(tall);

        // ----- Large view -----
        var largeGroup = Add("large", T("뷰어창", "Viewer"));
        var largeBasic = largeGroup.Child("large.basic", T("화면과 재생 방식", "Display and playback"));
        var menu = largeGroup.Child("large.menu", T("오른쪽 클릭 메뉴", "Right-click menu"));
        var analysis = largeGroup.Child("large.analysis", T("무음·검은 화면·장면 전환", "Silence, black frames and cuts"));
        var largeColor = largeGroup.Child("large.color", T("밝기와 색 보정", "Brightness and color"));
        var hdr = largeGroup.Child("large.hdr", T("HDR 영상 밝기", "HDR video brightness"));
        var hdrCurve = Of(AppSettings.HdrCurve, AppSettings.HdrCurve.Title.Now, 2);
        hdrCurve.Lines = [T("HDR 영상에만 적용합니다. 밝은 곳의 무늬가 사라지면 자르기 대신 다른 방법을 골라 보세요.", "Only HDR videos change. If highlights lose detail, try another curve instead of clipping.")];
        hdr.Add(hdrCurve);
        hdr.Add(Of(AppSettings.HdrTarget, AppSettings.HdrTarget.Title.Now, 2));
        var hdrPeak = Number(AppSettings.HdrPeak, AppSettings.HdrPeak.Title.Now, [100, 203, 400, 1000], 4, "nit", Plain);
        hdrPeak.Lines = [T("자르기에서 표시할 밝기 = min(영상 밝기, 화면 최대 밝기)", "Clipped brightness = min(video brightness, display peak)"), T("다른 방법은 밝기를 곡선에 따라 줄입니다. 직접 지정하려면 ‘아래 값 사용’을 선택하세요.", "Other curves compress brightness gradually. Select “Use the value below” to specify the peak.")];
        hdr.Add(hdrPeak);
        hdr.Add(Of(AppSettings.HdrMeasure, AppSettings.HdrMeasure.Title.Now, 2));
        var largeSub = largeGroup.Child("large.sub", T("자막·소리·스피커", "Subtitles, sound & speakers"));
        var largeFourK = largeGroup.Child("large.fourk", T("4K·버벅임 줄이기", "4K & reducing stutter"));
        var largeCache = largeGroup.Child("large.cache", T("미리 읽기·메모리·하드 깨우기", "Read-ahead, memory & wake"));
        var large = largeBasic;
        foreach (var criterion in new[] { AppSettings.GapDb, AppSettings.GapQuiet, AppSettings.GapBlack, AppSettings.GapDark, AppSettings.GapChange }) {
            var seconds = criterion == AppSettings.GapQuiet || criterion == AppSettings.GapDark;
            analysis.Add(Number(criterion, (seconds ? criterion.Title.Now.Replace("ms", "s") : criterion.Title.Now),
                seconds ? [250, 500, 800, 1000] : criterion == AppSettings.GapDb ? [-60, -50, -40, -30] : [5, 10, 15, 20],
                4, seconds ? "s" : criterion == AppSettings.GapDb ? "dB" : "%", Plain, perUnit: seconds ? 1000 : 1));
        }
        menu.Add(new Card { Title = T("뷰어에서 자주 쓰는 기능을 골라 보세요", "Choose your viewer controls"), Lines = [
            T("선택한 항목이 오른쪽 클릭 메뉴에 나타납니다. 메뉴에서 뺀 기능도 단축키로 사용할 수 있습니다.",
                "Checked items appear in the right-click menu. Keyboard shortcuts still work for hidden controls.")] });
        menu.Add(new Setting {
            Id = AppSettings.MenuRows.Key, LagAt = _ => Lags.None, Title = AppSettings.MenuRows.Title.Now, Of = [AppSettings.MenuRows],
            Now = () => ControlsList.OptionalRows.Count(r => ControlsList.Wants(AppState.Settings, r.Key)) + " / " + ControlsList.OptionalRows.Count,
            ExtraSearch = ["네모", ViewerTexts.RowArea.Now, ViewerTexts.RowPart.Now],
            Extra = (_, _) => {
                var list = new WrapPanel { ItemSpacing = 12 };
                foreach (var (id, name) in ControlsList.OptionalRows) {
                    var check = new CheckBox { Content = name.Now, IsChecked = ControlsList.Wants(AppState.Settings, id) };
                    check.Click += (_, _) => {
                        var changed = ControlsList.OptionalRows.Keys.Where(key => (key == id ? check.IsChecked == true : ControlsList.Wants(AppState.Settings, key)) != ControlsList.DefaultOn(key));
                        AppState.Change(AppSettings.MenuRows, string.Join(",", changed));
                    };
                    list.Children.Add(check);
                }
                return list;
            },
        });
        large.Add(Number(AppSettings.IdlePointer, AppSettings.IdlePointer.Title.Now, [0, 1, 2, 5], 4, T("초", "s"), v => v == 0 ? Texts.Off.Now : Plain(v) + T("초", "s")));
        large.Add(new Card { Title = T("뷰어창 화면", "The viewer"), Lines = [
            T("썸네일을 더블클릭하면(또는 썸네일을 선택하고 Enter) 따로 뜨는 창에서 크게 열려요. 사진, 영상, GIF, WebP 모두 여기서 열려요.", "Double-click a thumbnail (or select it and press Enter) and it opens large in a window of its own. Photos, videos, GIFs and WebPs all open here."),
            T("마우스를 아래쪽으로 내리면 재생바가 나와요. 영상의 재생바에 마우스를 올리면 그 위치의 장면이 시간과 함께 작은 그림으로 나와요. 누르면 그 위치로 이동해요.", "Move the mouse down for the playback bar. Point at a video's bar and the scene at that spot appears as a small picture with its time. Click to go to that spot."),
            T("키로 재생 속도, 밝기, 볼륨을 바꾸면 화면 왼쪽 위에 바뀐 값이 잠깐 표시돼요.", "When you change the playback speed, brightness or volume with keys, the new value shows briefly at the top left of the screen."),
            T("볼륨을 기억해요. 다음 영상도 마지막에 맞춘 볼륨으로 시작해요. {{↑}} {{↓}}로 조절하고, {{M}}으로 소리를 껐다 켜요.", "The volume is remembered: the next video starts at the volume you last set. {{↑}} {{↓}} change it, and {{M}} turns the sound off and on."),
            T("말소리가 잘 안 들리면 {{N}}(목소리 또렷하게)을 눌러 보세요. 작은 목소리가 커지고 말이 더 또렷하게 들려요. 오른쪽 클릭 메뉴의 [[소리]] › [[목소리 또렷하게]]에서 세기를 1~100 숫자로 정할 수 있어요(25쯤 약하게, 50 보통, 100 강하게). 세게 할수록 조용한 장면의 잡음도 함께 커질 수 있어요.",
              "If speech is hard to hear, press {{N}} (Clear voice). Quiet voices get louder and words sound clearer. In the right-click menu, under [[Sound]] › [[Clear voice]], you can set the strength as a number from 1 to 100 (about 25 gentle, 50 normal, 100 strong). The stronger, the more noise in quiet scenes can get louder too."),
            T("화면을 오른쪽 클릭하면 메뉴가 열려요. 조작마다 한 줄이고 키는 줄 오른쪽 끝에 적혀 있어서, 키가 기억나지 않을 때 보면 돼요. [[재생]], [[자막]], [[소리]]처럼 › 표시가 있는 줄에 마우스를 올리면 그 안의 메뉴가 열려요. 화살표 키와 Enter로도 고를 수 있고, Esc를 누르면 닫혀요.",
              "Right-click the screen and a menu opens. Each control has a line with its key at the right end, so you can look here when you can't remember a key. Point at a line marked ›, such as [[Playback]], [[Subtitles]] or [[Sound]], and its own menu opens. The arrow keys and Enter work too, and Esc closes it."),
            T("같은 메뉴의 [[화면 · 보정]] › [[보정 패널 열기]]를 누르면 영상 오른쪽 위에 작은 패널이 열려요. 영상을 보면서 밝기·대비·채도·색 온도·선명하게를 바꿀 수 있고([[더 보기]]를 누르면 밝은 곳·어두운 곳, 생동감도), 패널을 놓은 자리를 기억해요. [[자동 보정]](또는 {{=}})을 누르면 지금 장면을 기준으로 영상 전체의 밝기와 색을 맞추고, 한 번 더 누르면 되돌려요. 파일은 그대로예요.",
              "In the same menu, [[Picture · adjust]] › [[Open the adjust panel]] opens a small panel at the top right of the video, so the picture stays in view while you change brightness, contrast, saturation, color temperature and sharpness ([[More]] has the bright and dark areas and vibrance too); it stays where you put it. [[Auto adjust]] (or {{=}}) sets brightness and colors for the whole video from the scene on screen, and pressed again it goes back. The file stays as it is."),
            T("마우스 휠(또는 숫자패드 +, −)로 확대하거나 축소하고, {{Ctrl}} + 숫자패드로 보이는 부분을 옮겨요. 이 상태로 썸네일을 만들면 보이는 그대로 만들어요.", "The mouse wheel (or + and − on the number pad) zooms in and out, and {{Ctrl}} + number pad moves the part you see. A thumbnail made then is just what shows."),
            T("보정한 썸네일을 누르면 그 보정과 회전이 들어간 채로 열려요. 원래 모습은 {{Q}}를 누르면 보여요. 아래에서 끌 수 있어요.", "Click a thumbnail with adjustments and it opens with them and its turn. {{Q}} shows the file as it is. You can turn this off below."),
            T("{{Tab}}을 누르면 화면 왼쪽 위에 파일 정보가 나와요. 한 번 더 누르면 사라져요.", "Press {{Tab}} and the file information shows at the top left. Press it again to hide it."),
            T("{{Delete}}를 누르면 지금 보는 원본 파일이 휴지통으로 가고 다음 파일이 열려요. 확인 창은 뜨지 않고, Windows 휴지통에서 되살릴 수 있어요.", "Press {{Delete}} and the original file you are looking at goes to the Recycle Bin and the next file opens. There is no confirmation window, and you can restore it from the Windows Recycle Bin."),
            T("아래 줄의 [[▦ 앨범]]을 누르면 그 파일이 있는 폴더가 열려요.", "[[▦ Album]] in the bottom row opens the folder the file is in.")],
            Keys = LargeKeys() });
        // (the fourth of its five.)
        large.Add(new Card { Title = T("선을 그어 기울기 맞추기", "Levelling with a line"), Lines = [
            T("{{G}}를 누르거나, 화면을 오른쪽 클릭해서 [[회전]] 줄의 [[선을 그어 기울기 맞추기]]를 눌러요. 썸네일 만들기 칸에서는 [[회전]] 밑에 같은 버튼이 있어요.",
              "Press {{G}}, or right-click the picture and click [[Draw a line to level]] in the [[Rotation]] row. In the thumbnail settings the same button is under [[Rotation]]."),
            T("화면 위쪽에 ‘기울어진 수평선이나 벽을 따라 끌어 주세요’가 나오면, 수평선이나 벽, 문틀을 따라 끌었다가 놓아요. 그 선이 수평(세로에 가까우면 수직)이 되게 사진이 돌아가요. 끄는 동안에는 선만 보이고, 놓으면 사라져요. 그만두려면 {{Esc}}를 눌러요.",
              "When ‘Drag along a tilted horizon or wall’ shows at the top, drag along a horizon, a wall or a door frame and let go. The picture turns so the line is level (or upright, when it is nearer to that). While you drag only the line shows, and it goes when you let go. {{Esc}} stops."),
            T("A, S로 돌리는 것과 같은 회전이라 확대는 그대로예요. 뷰어창에서는 1도, 썸네일 만들기에서는 0.1도 단위로 맞춰요. {{Ctrl}}+{{Z}}나 회전의 [[되돌리기]]로 돌아오고, 썸네일에서는 썸네일의 회전으로 남아요. 원본 파일은 그대로예요.",
              "It is the same turn as A and S, so the zoom stays. The viewer levels to a whole degree, the thumbnail settings to a tenth of one. {{Ctrl}}+{{Z}} or the rotation's [[Undo]] takes it back, and in a thumbnail it stays as the thumbnail's turn. The original file stays as it is."),
            T("렉 없음: 끄는 동안 선 하나만 그리고, 놓을 때 한 번 돌려요.", "No lag: only the one line is drawn while you drag, and the picture turns once, when you let go.")],
            Keys = [K(T("선을 그어 기울기 맞추기", "Draw a line to level"), "G"), K(T("그만두기", "Stop"), "Esc"), K(T("되돌리기", "Undo"), "Ctrl+", "Z")] });
        // (what the viewer does at the end, for videos and for GIFs apart.)
        string EndSame() => T("구간 반복을 켜 둔 동안에는 그 구간을 계속 반복해요. 뷰어창에서 썸네일이나 움짤을 만드는 중에는 끝나도 처음부터 다시 재생해요. 자막을 고치고 저장하지 않았으면 넘어가거나 닫지 않고 멈춰요. 앨범창 썸네일이 움직이는 것은 이 설정과 상관없어요.",
            "While a part repeats, that part goes on repeating. While you make a thumbnail or a GIF in the viewer, it plays again from the beginning. With subtitle changes not saved it stops instead of going on or closing. Thumbnails moving in the album have nothing to do with this.");
        var videoEnd = Of(AppSettings.VideoEnd, T("영상이 끝나면 어떻게 할까요?", "What should happen when a video ends?"), 2,
            T("처음부터 다시 재생해요.", "It plays again from the beginning."),
            T("마지막 장면에서 멈춰요. 다시 재생하면 처음부터 나와요.", "It stops on the last scene. Play it again and it starts from the beginning."),
            T("앨범창의 지금 순서대로 다음 영상이나 움짤로 넘어가요. 사진은 건너뛰고, 마지막 파일이면 멈춰요.", "The next video or GIF comes, in the album's order as it is now. Photos are skipped; at the last file it stops."),
            T("뷰어창이 닫혀요.", "The viewer closes."));
        videoEnd.Lines = [T("‘이 길이보다 짧은 영상은 움짤로 봐요’보다 긴 영상에 쓰여요. 다음 파일은 {{L}}을 누를 때와 같은 차례예요. 정렬한 순서, 섞은 순서, 특정폴더만 모아 본 순서 모두 앨범창에 보이는 그대로 따라가요.",
            "For videos longer than ‘Videos shorter than this count as GIFs’. The next file is the one {{L}} goes to: the sorted order, the shuffled order or certain folders viewed together, just as the album shows them."), EndSame()];
        large.Add(videoEnd);
        var gifEnd = Of(AppSettings.GifEnd, T("움짤이 끝나면 어떻게 할까요?", "What should happen when a GIF ends?"), 2,
            T("처음부터 다시 재생해요. 지금까지처럼요.", "It plays again from the beginning, as it always did."),
            T("마지막 장면에서 멈춰요. 다시 재생하면 처음부터 나와요.", "It stops on the last scene. Play it again and it starts from the beginning."),
            T("앨범창의 지금 순서대로 다음 영상이나 움짤로 넘어가요. 사진은 건너뛰고, 마지막 파일이면 멈춰요.", "The next video or GIF comes, in the album's order as it is now. Photos are skipped; at the last file it stops."),
            T("뷰어창이 닫혀요.", "The viewer closes."));
        gifEnd.Lines = [T("GIF, 움직이는 WebP, 그리고 아래 길이보다 짧은 영상에 쓰여요.", "For GIFs, moving WebPs and videos shorter than the length below.")];
        large.Add(gifEnd);
        var gifUnder = Number(AppSettings.GifUnder, T("몇 분보다 짧은 영상을 움짤로 볼까요?", "Up to how many minutes is a video a GIF?"), [0, 1, 3, 5, 10], 5, T("분", "min"),
            v => v == 0 ? T("영상은 모두 영상으로", "No video") : T(Plain(v) + "분", Plain(v) + " min"), v => v == 0 ? T("GIF와 WebP만 움짤", "Only GIFs and WebPs") : "");
        gifUnder.Lines = [AppSettings.GifUnder.Description!.Now];
        gifUnder.Shown = () => AppState.Settings.Get(AppSettings.VideoEnd) != AppState.Settings.Get(AppSettings.GifEnd);
        gifUnder.Under = AppSettings.GifEnd.Key;
        large.Add(gifUnder);
        var opens = OnOff(AppSettings.LookOnOpen, T("썸네일을 누르면 썸네일에 적용한 보정 그대로 열까요?", "Open a thumbnail with its own adjustments?"),
            T("썸네일에서 본 밝기와 색 그대로 열려요. 회전과 확대는 바로 아래 설정을 따라요.", "It opens with the brightness and colors you see on the thumbnail. Its turn and zoom follow the settings just below."),
            T("늘 원래 모습으로 열려요. 썸네일과 다르게 보일 수 있어요.", "It always opens as the file is, which can look different from the thumbnail."));
        opens.Gist = T("썸네일과 같은 밝기·색으로 열리지만, 보정 셰이더 때문에 4K 영상에서 그래픽 카드 일이 늘어요.", "Opens with the thumbnail's brightness and colors, but adds shader work on 4K videos.");
        opens.Lines = [T("밝기, 밝기 종류, 대비, 채도, 색 온도, 선명하게, 밝은 곳·어두운 곳, 생동감, 일부만 보정한 곳이 그대로 적용돼요. 회전과 확대(자른 위치)는 바로 아래 설정을 따라요. {{Q}}를 누르면 보정 없이 보이고, 한 번 더 누르면 다시 적용돼요. 파일과 썸네일은 그대로예요. 밖에서 만든 그림으로 만든 썸네일은 원래 모습으로 열려요.",
            "Brightness and its type, contrast, saturation, color temperature, sharpness, the bright and dark areas, vibrance and the parts adjusted on their own go on. The turn and zoom (cropped area) follow the settings just below. {{Q}} shows it without the adjustments, and pressed again they are back. The file and the thumbnail stay as they are. A thumbnail made from a picture made elsewhere opens the file as it is."),
            T("오른쪽 칸에서 다른 썸네일을 누르면 그 썸네일의 것으로 바뀌어요. 그 파일에서 보정이나 회전을 직접 바꿨으면 바꾼 그대로 둬요.",
              "Click another thumbnail in the column at the right and its own go on. If you changed the adjustments or the turn of that file yourself, they stay as you set them."),
            T("4K 영상에서 보정·회전을 켰을 때 실제로 측정한 그래픽 카드 처리 시간은 ‘뷰어창 › 4K·버벅임 줄이기’의 ‘4K 영상의 렉을 줄일까요?’ 카드에 있어요.",
              "Measured graphics card times for adjusted or turned 4K videos are on the ‘Reduce lag for 4K videos?’ card under ‘Viewer › 4K & reducing stutter’.")];
        large.Add(opens);
        var turnToo = OnOff(AppSettings.LookTurn, T("썸네일을 돌려서 만들었으면 뷰어창도 그 각도로 열까요?", "Open the viewer at a turned thumbnail's angle too?"),
            T("썸네일에서 본 각도 그대로 열려요.", "It opens at the angle you see on the thumbnail."),
            T("밝기·색 같은 보정은 그대로 넣고, 회전만 빼서 원래 각도로 열려요.", "Adjustments such as brightness and colors still go on; only the turn is left out, so it opens at its own angle."));
        turnToo.Gist = T("썸네일 각도대로 열리지만, 돌린 4K 영상은 그래픽 카드 일이 늘어요.", "Opens at the thumbnail's angle, but rotated 4K videos take more graphics work.");
        turnToo.Lines = [T("썸네일만 칸에 맞추려고 돌려서 만들고 영상은 원래 각도로 보고 싶을 때는 꺼 두면 돼요. 썸네일을 눌러 열 때, 다른 파일로 넘길 때, 뷰어창 오른쪽 칸에서 썸네일을 고를 때 모두 이 설정을 따라요. 뷰어창에서 A, S로 직접 돌리는 것은 그대로 되고, 파일과 썸네일도 그대로예요.",
                "Leave it off when you turn a thumbnail only to fit its cell but want to watch the video at its own angle. Opening by a thumbnail, going to another file and choosing a thumbnail in the viewer's column all follow it. Turning with A and S in the viewer works as ever, and the file and the thumbnail stay as they are."),
            T("돌려서 보면 그래픽 카드가 할 일이 늘어요. 잰 값은 아래 ‘4K 영상의 렉을 줄일까요?’ 카드에 있어요.",
                "A turned video is more work for the graphics card. What was measured is on the ‘Reduce lag for 4K videos?’ card below.")];
        turnToo.Shown = () => AppState.Settings.Get(AppSettings.LookOnOpen) || AppState.Settings.Get(AppSettings.LookOnNext);
        turnToo.Under = AppSettings.LookOnOpen.Key;
        large.Add(turnToo);
        var zoomToo = OnOff(AppSettings.LookZoom, T("썸네일을 확대·잘라서 만들었으면 뷰어창도 그 확대·위치 그대로 열까요?", "Open the viewer at a zoomed thumbnail's zoom and position too?"),
            T("썸네일에서 확대해 잡은 위치와 크기 그대로 열려요.", "It opens at the zoom and position framed in the thumbnail."),
            T("자른 곳은 적용하지 않고 화면 전체를 보여 줘요.", "The cut is left out, and the whole picture shows."));
        zoomToo.Gist = T("원본을 열 때도 썸네일처럼 확대된 구도 그대로 보여 줘요(렉 없음).", "Opens the original framed at the thumbnail's zoom and position (no lag).");
        zoomToo.Lines = [T("썸네일을 확대하거나 잘라서 만들었으면, 원본을 열 때 뷰어창도 그 확대와 위치 그대로 열려요. 썸네일을 눌러 열 때, {{K}}·{{L}}로 다른 파일로 넘길 때, 뷰어창 오른쪽 칸에서 썸네일을 고를 때 모두 이 설정을 따라요. 뷰어창에서 휠로 확대·축소하거나 원래 크기(100%)로 되돌리는 것은 그대로 돼요.",
            "When a thumbnail was made zoomed or cropped, the viewer opens the original at that zoom and position too. Opening from a thumbnail, moving to another file with {{K}} or {{L}}, and choosing a thumbnail in the viewer's column all follow it. Zooming with the wheel or resetting to 100% in the viewer works as ever.")];
        zoomToo.Shown = () => AppState.Settings.Get(AppSettings.LookOnOpen) || AppState.Settings.Get(AppSettings.LookOnNext);
        zoomToo.Under = AppSettings.LookOnOpen.Key;
        large.Add(zoomToo);
        var goes = OnOff(AppSettings.LookOnNext, T("다른 파일로 넘길 때도 첫 번째 썸네일의 보정을 적용할까요?", "Go to another file with its first thumbnail's adjustments?"),
            T("넘긴 파일도 썸네일에서 본 모습으로 보여요.", "The file you come to looks as its thumbnail does too."),
            T("넘긴 파일은 늘 원래 모습이에요. 썸네일과 다르게 보일 수 있어요.", "The file you come to always shows as it is, which can look different from its thumbnail."));
        goes.Gist = T("넘긴 파일도 첫 썸네일 보정으로 보이지만, 4K 영상에서 그래픽 카드 일이 늘어요.", "Next files open with their first thumbnail's adjustments, adding graphics work on 4K videos.");
        goes.Lines = [T("{{K}}, {{L}}로 넘길 때 쓰는 설정이에요. 첫 번째 썸네일은 썸네일 순서의 맨 앞에 있는 것이고, 숨긴 것과 휴지통에 있는 것은 빼요. 썸네일이 없거나 첫 번째가 밖에서 만든 그림이면 원래 모습으로 보여요. 앞 파일에서 바꾼 보정은 넘어가지 않아요.",
            "For going on with {{K}} and {{L}}. The first thumbnail is the one at the front of their order, leaving out hidden ones and those in the bin. Without a thumbnail, or when the first is a picture made elsewhere, the file shows as it is. What you changed on the file before does not come along.")];
        large.Add(goes);
        var plainCard = OnOff(AppSettings.PlainCard, T("뷰어창 오른쪽에 자동으로 설정된 썸네일도 보여 줄까요?", "Show automatic thumbnails at the right of the viewer too?"),
            T("사용자님이 설정한 썸네일이 없는 파일도 뷰어창 오른쪽에 자동으로 설정된 썸네일이 그대로 나와요. 그만큼 영상이 조금 좁아지고, 창이 좁으면 접힌 채로 시작해요.",
              "Files without one of your thumbnails show their automatic thumbnail at the right of the viewer. The video is a little narrower for it; in a narrow window it starts folded."),
            T("사용자님이 설정한 썸네일이 있는 파일에만 오른쪽 칸이 나와요. 영상이 그만큼 넓어요.", "Only files with your thumbnails have the column at the right. The video is that much wider."));
        plainCard.Gist = T("썸네일 없는 파일의 자동 썸네일을 바로 보지만, 그만큼 영상 영역이 조금 좁아져요.", "Shows the automatic thumbnail right away, but makes the video area a little narrower.");
        plainCard.Lines = [T("마음에 들면 그대로 두면 되고, 바꾸고 싶으면 {{.}}로 썸네일을 만들면 돼요. 그림은 앨범이 이미 만들어 둔 자동으로 설정된 썸네일이라 원본이 있는 하드를 읽지 않아요.",
            "If you like it, leave it as it is; to change it, make a thumbnail with {{.}}. The picture is the automatic thumbnail the album already made, so the drive the original is on is not read.")];
        large.Add(plainCard);
        large = largeColor;
        var bright = Number(AppSettings.BrightnessStep, T("W, E 같은 보정 키로 한 번에 얼마나 바꿀까요?", "How much should one press of W, E and the other adjust keys change?"), [1, 2, 3, 4, 5, 10], 3, "", Plain,
            v => v == 1 ? T("가장 세밀하게", "Finest") : v == 3 ? T("보통", "Usual") : v == 10 ? T("크게", "Big") : "");
        bright.Lines = [T("{{W}}·{{E}}(밝기), {{R}}·{{T}}(대비), {{Y}}·{{U}}(채도), {{I}}·{{O}}(색 온도)를 한 번 누를 때 바뀌는 양이에요. 꾹 누르고 있으면 더 빨리 바뀌어요.",
            "How much one press of {{W}} / {{E}} (brightness), {{R}} / {{T}} (contrast), {{Y}} / {{U}} (saturation) and {{I}} / {{O}} (color temperature) changes. Held down, it speeds up."),
            T("{{4}}를 누르면 밝기 종류를 고르는 목록이 열려요(아래에서 누를 때마다 차례로 바뀌게 할 수도 있어요). 처음 종류는 ‘환하게’예요. {{Q}}를 누르면 보정이 모두 원래대로 돌아오고, 한 번 더 누르면 되돌려요.",
              "{{4}} opens a list to choose the brightness type from (below, you can have each press go on to the next type instead). The first type is Bright. {{Q}} puts every adjustment back; pressed again it undoes that."),
            // (what each type changes and when it helps, the same words as under the types in the formula column.)
            .. Light.Order.Select(style => ViewerTexts.StyleName(style).Now + ": " + LightTexts.About(style).Now),
            T("밝게 해도 색이 누렇게 돌아가지 않아요.", "Brightening does not turn the colors yellowish."),
            T("뷰어창에서 {{5}}를 누르면 오른쪽에 밝기 식이 열려요. {{W}}·{{E}}를 누를 때 영상 구석에 나오는 [[밝기 식 보기]]를 눌러도 돼요.",
              "In the viewer, {{5}} opens the brightness formula at the right. So does [[See the formula]] in the corner of the video after {{W}} or {{E}}.")];
        // (Under the brightness types, the formula with its numbers: the same part as in the column at the right of the large view.)
        bright.Of = [AppSettings.BrightnessStep, AppSettings.LightRule];
        bright.Extra = LightFormulaFold;
        large.Add(bright);
        // (the list of the five types under [밝기 종류], or the next type at each press, as before. 182: while just watching, the
        // list takes the playback bar's row.)
        var keyWay = Of(AppSettings.LightKey, T("4 키를 누르면 어떻게 할까요?", "What should the 4 key do?"), 2,
            T("다섯 종류가 펼쳐져요. 마우스를 올리거나 화살표 키로 옮기면 그 밝기로 바로 보이고, 클릭이나 Enter, 1~5로 골라요. Esc를 누르면 열기 전 종류로 돌아가요.",
              "The five types open. Point at one or move with the arrow keys and it shows at once; click, press Enter or 1 to 5 to choose. Esc goes back to the type from before."),
            T("누를 때마다 다음 종류로 바뀌어요. 어떤 종류를 돌지는 아래에서 골라요.", "Each press goes on to the next type. Choose which ones below."));
        keyWay.Lines = [T("썸네일 만들기 칸과 움짤 만들기의 [[보정]]에서는 [밝기 종류] 버튼 바로 아래에 열려요. 그냥 볼 때는 재생바 줄에 버튼들 대신 한 줄로 열려요. 둘 다 영상을 가리지 않고, 영상 칸도 줄지 않아요. 밝기가 0이면 종류를 바꿔도 화면이 그대로라서, 같은 줄에 {{W}}·{{E}}로 밝기를 바꾸면 차이가 보인다고 알려 줘요. 전체 화면에서 재생바가 숨어 있을 때는 영상 위에 띄우지 않고, 전처럼 다음 종류로 바꾼 뒤 영상 구석에 한 줄로 알려요. 일부만 보정하는 중에는 고른 곳의 종류를 바꿔요. 목록이 열려 있는 동안 {{4}}를 또 누르면 다음 종류로 가요.",
            "In the thumbnail column and in [[Adjust]] of Make a GIF it opens right under the [Brightness type] button. While just watching, it takes the playback bar's row in place of its buttons. Neither covers the video or makes it smaller. With the brightness at 0 no type changes what shows, so the same row says the difference shows once the brightness is changed with {{W}} or {{E}}. In full screen with the playback bar hidden, nothing is put over the video: the type goes on to the next, as before, and a line in the corner of the video says which. While only part of the picture is adjusted, it changes the type of the chosen spot. Press {{4}} again while the list is open to go to the next type.")];
        large.Add(keyWay);
        // (which types the 4 key goes through. What each type gives is on the card above since 192.)
        var cycle = new Setting {
            Id = AppSettings.LightCycle.Key, Title = T("4 키를 누를 때마다 어떤 밝기 종류를 차례로 보여 줄까요?", "Which brightness types should the 4 key go through?"), Of = [AppSettings.LightCycle],
            LagAt = _ => AppSettings.LightCycle.LagOf(AppState.Settings.Text(AppSettings.LightCycle)), LagPerChoice = false,
            Now = () => string.Join(", ", AppState.Settings.LightCycle.Select(s => ViewerTexts.StyleName(s).Now)),
            Extra = LightCyclePicker,
            // (Only for whoever chose that each press goes to the next type.)
            Shown = () => !AppState.Settings.LightList, Under = AppSettings.LightKey.Key,
        };
        cycle.Lines = [T("{{4}}를 누르면 여기서 고른 종류로만 차례로 바뀌어요. 보정 패널의 [[밝기 종류]] 버튼과 오른쪽 클릭 메뉴의 [[밝기 종류]]도 같아요. 처음에는 다섯 종류 모두예요.",
            "Each press of {{4}} goes on to the next of the types chosen here. So do [[Brightness type]] in the adjust panel and in the right-click menu. At first all five are on.")];
        large.Add(cycle);
        large = largeBasic;
        var turn = Number(AppSettings.RotateStep, T("A, S 키로 한 번에 얼마나 회전할까요?", "How far should A and S turn the picture?"), [1, 5, 10, 15, 30, 45], 3, T("도", "°"), v => T(Plain(v) + "도", Plain(v) + "°"),
            v => v == 1 ? T("가장 세밀해요", "Finest") : v == 10 ? T("보통", "Usual") : v == 45 ? T("크게", "Big") : "");
        turn.Lines = [T("뷰어창에서 {{A}}를 누르면 왼쪽으로, {{S}}를 누르면 오른쪽으로 회전해요. 한 번 누를 때 몇 도씩 회전할지 골라요. {{Alt}} + {{K}}를 누르면 오른쪽으로 90도씩 돌아요. 돌려도 확대는 그대로 남아요.",
            "In the viewer, {{A}} turns the picture to the left and {{S}} to the right. Choose how many degrees one press turns it. {{Alt}} + {{K}} turns it a quarter to the right at a time. Turning keeps the zoom.")];
        large.Add(turn);
        var viewWheel = Number(AppSettings.ViewWheel, T("뷰어창에서 휠을 한 칸 굴릴 때 얼마나 확대할까요?", "How much should one wheel step zoom in the viewer?"), [3, 5, 7, 10, 15, 20], 3, "%", v => Plain(v) + "%",
            v => v switch { 3 => T("아주 조금씩", "Very little at a time"), 20 => T("큼직하게. 크기를 빨리 바꿀 때", "In big steps. For changing the size quickly"), _ => "" });
        viewWheel.Lines = [T("마우스 휠을 한 칸 굴릴 때마다 영상과 사진이 이만큼씩 커지거나 작아져요. 숫자가 작을수록 조금씩, 클수록 한 번에 많이 바뀌어요.",
            "Each step of the mouse wheel makes the video or photo this much bigger or smaller. The smaller the number, the less it changes at a time; the bigger, the more.")];
        large.Add(viewWheel);
        large = largeSub;
        large.Add(new Card { Title = T("자막과 싱크 맞추기", "Subtitles and sync"),
            Lines = [T("영상과 이름이 같은 자막 파일(SMI, SRT, ASS, VTT)이 있으면 저절로 나와요.", "If there is a subtitle file (SMI, SRT, ASS, VTT) with the same name as the video, it shows automatically."),
                T("다른 자막 파일을 영상 위로 끌어다 놓으면 그 자막이 나와요.", "Drag another subtitle file onto the video and that one shows.")],
            Steps = [T("영상 화면을 오른쪽 클릭하고 [[자막 탐색기 열기]]를 눌러요.", "Right-click the video screen and click [[Open the subtitle explorer]]."),
                T("대사가 시작되는 순간에 일시정지해요.", "Pause at the moment a line of speech starts."),
                T("그 대사에 해당하는 자막 줄을 한 번 클릭해요. 한 번 클릭하면 줄만 선택되고 영상은 움직이지 않아요.", "Click the subtitle line for that speech once. One click only selects the line, and the video doesn't move."),
                T("[[고른 줄에 싱크 맞추기]]를 누르면 자막 전체의 싱크를 맞춰요.", "Click [[Sync to the selected line]] and the sync of the whole subtitle is set."),
                T("잘 맞으면 [[저장]]을 눌러 자막 파일에 덮어써요.", "If it fits, click [[Save]] to write it over the subtitle file.")],
            Tips = [T("자막 줄을 더블클릭하면 영상이 그 위치로 이동해요.", "Double-click a subtitle line and the video goes to that spot."),
                T("[[현재 위치]]를 누르면 영상에서 지금 재생 중인 위치의 자막 줄로 바로 이동해요.", "Click [[Current position]] to jump straight to the subtitle line at the video's current playback position."),
                T("뒷부분만 어긋난다면 [[이 줄부터 옮기기]]를 골라요.", "If only the later part is off, choose [[Move only this line and after]]."),
                T("덮어쓰기 전 맨 처음 자막 파일은 앨범 플레이어가 따로 보관해 둬요.", "Album Player keeps the very first version of the subtitle file aside."),
                T("영상 파일 안에 들어 있는 자막도 그대로 표시되지만, 목록으로 보고 싱크를 맞추는 건 별도의 자막 파일만 돼요.", "Subtitles inside a video file also show as usual, but only separate subtitle files can be listed and synced.")] });
        large.Add(new Card { Title = T("소리 싱크 맞추기", "Adjust sound sync"),
            Lines = [
                T("영상을 오른쪽 클릭해 [[소리 싱크 맞추기]]를 누르거나, 재생바의 [[싱크]] 버튼을 누르면 작은 조절 창이 열려요.", "Right-click a video and click [[Adjust sound sync]], or click [[Sync]] on the playback bar to open the compact sync panel."),
                T("−0.5·−0.1·+0.1·+0.5초 버튼이나 숫자 직접 입력(휠로 0.05초씩 미세 조정), [[2번 눌러 맞추기]](장면과 소리가 나오는 순간을 차례로 누르기)로 바로 맞출 수 있어요.", "Adjust with ±0.5 / ±0.1 s buttons, direct number input (scroll wheel for ±0.05 s), or [[2-tap sync]] by clicking when the scene and sound happen."),
                T("맞춘 싱크는 영상마다 자동으로 기억해서 다음에 열 때도 그대로 적용해요. [[0으로]]나 {{Shift}}+{{/}}로 되돌리면 기억도 지워져요.", "Each video remembers its sync automatically for the next time you open it. Resetting to 0 with [[Reset]] or {{Shift}}+{{/}} clears the saved offset."),
                T("[[싱크 고친 새 파일로 저장]]을 누르면 화질 손실 없이 소리 싱크만 옮긴 새 파일로 저장해요. 원본 파일은 그대로 남아요.", "Click [[Save as synced new file]] to export a new file with shifted audio and no quality loss. The original file stays untouched."),
            ] });
        large = largeBasic;
        large.Add(new Card { Title = T("썸네일 또는 원본", "Thumbnail or original"), Lines = [
            T("썸네일이 있는 파일은 크게 볼 때 오른쪽에 썸네일들이 작게 나와요. 누르면 그 장면으로 가요. [[원본 보기]]와 [[썸네일 보기]]로 썸네일과 원본을 서로 바꿔 볼 수 있어요.",
              "A file with thumbnails shows them small at the right of the viewer. Click one to go to its scene. [[Show the original]] and [[Show the thumbnail]] switch between the thumbnail and the original.")] });
        var openBy = Of(AppSettings.OpenBy, T("썸네일을 어떻게 클릭하면 뷰어창으로 열까요?", "How should clicking a thumbnail open the viewer?"), 2,
            T("한 번 클릭하면 선택되고, 더블클릭하면 뷰어창으로 열려요. 파일 탐색기와 같아요.", "One click selects a thumbnail, and double-click opens the viewer. Same as File Explorer."),
            T("한 번 클릭하면 바로 열려요. 여러 개 고르려면 Ctrl·Shift를 누른 채 클릭하거나 [[선택하기]]를 써요.", "One click opens right away. Hold Ctrl or Shift, or use [[Select]], to select thumbnails."));
        openBy.Gist = T("한 번 클릭은 바로 열려 편하지만, 여러 개 고르려면 Ctrl·Shift나 [선택하기]를 써야 해요.", "One click opens right away, but selecting tiles needs Ctrl/Shift or [Select].");
        openBy.Lines = [T("앨범창에서 썸네일과 하위폴더를 여는 방식이에요. 어느 쪽을 고르든 선택한 썸네일에서 {{Enter}}를 누르면 열려요.",
            "This is how thumbnails and subfolders open in the album window. Pressing {{Enter}} on a selected thumbnail opens it either way.")];
        large.Add(openBy);
        var openPhoto = Of(AppSettings.OpenPhotoView, T("사진 썸네일을 열면 무엇을 크게 볼까요?", "What should open large from a photo thumbnail?"), 2,
            T("원본 사진이 먼저 열려요. [[썸네일 보기]]를 누르면 썸네일로 바꿔 볼 수 있어요.", "The original photo opens first. Click [[Show the thumbnail]] to switch to the thumbnail."),
            T("사용자님이 설정한 썸네일이 있는 사진은 썸네일이 먼저 크게 열려요. [[원본 보기]]를 누르면 원본으로 바꿔 볼 수 있어요.", "A photo with your thumbnail opens the thumbnail first. Click [[Show the original]] to switch to the original."));
        openPhoto.Lines = [T("썸네일이 없는 사진은 늘 원본이 열려요.", "A photo without a thumbnail always opens the original.")];
        large.Add(openPhoto);
        var openMotion = Of(AppSettings.OpenMotionView, T("영상·GIF·WebP 썸네일을 열면 무엇을 크게 볼까요?", "What should open large from a video, GIF or WebP thumbnail?"), 2,
            T("원본 영상이 바로 재생돼요. [[썸네일 보기]]를 누르면 썸네일로 바꿔 볼 수 있어요.", "The original video plays right away. Click [[Show the thumbnail]] to switch to the thumbnail."),
            T("사용자님이 설정한 썸네일이 먼저 크게 열려요. [[원본 보기]]를 누르면 영상이 재생돼요.", "Your thumbnail opens first. Click [[Show the original]] to play the video."));
        openMotion.Lines = [T("썸네일이 없는 영상은 늘 원본이 바로 재생돼요.", "A video without a thumbnail always plays the original right away.")];
        large.Add(openMotion);
        large = largeSub;
        var subtitle = Number(AppSettings.SubtitleScale, T("자막을 얼마나 크게 보여 줄까요?", "How big should subtitles be?"), [70, 80, 100, 120, 150, 200], 3, "%", v => Plain(v) + "%",
            v => v == 70 ? T("작게", "Small") : v == 100 ? T("원래 크기", "The usual size") : v == 150 ? T("크게", "Big") : v == 200 ? T("2배", "Twice as big") : "");
        subtitle.Lines = [T("영상 위에 나오는 자막의 크기예요. 영상을 보다가 화면을 오른쪽 클릭하면 나오는 메뉴의 [[자막]] › [[크기]]에서 바꿀 수도 있어요. 거기서 바꾼 크기도 여기에 저장되고, 다음 영상에도 그대로 쓰여요.",
            "This is the size of the subtitles on a video. While watching, you can also right-click the screen and change it under [[Subtitles]] › [[Size]] in the menu. A size changed there is saved here too and is used for the next video.")];
        large.Add(subtitle);
        var subExplorerFont = Number(AppSettings.SubtitleExplorerFontSize, T("자막 탐색기 글자 크기", "Subtitle explorer font size"), [12, 14, 16, 18, 22, 26], 3, "px", v => Plain(v) + "px",
            v => v == 12 ? T("작게", "Small") : v == 14 ? T("기본 크기", "Default size") : v == 18 ? T("크게", "Large") : v == 26 ? T("아주 크게", "Extra large") : "");
        subExplorerFont.Lines = [T("자막 탐색기 목록의 글자 크기예요(10~36px). 자막 탐색기 위쪽의 [[가−]]·[[가+]] 버튼이나 숫자 입력 칸, 또는 목록 위에서 {{Ctrl}} + 마우스 휠로도 바로 바꿀 수 있어요.",
            "Font size of the subtitle explorer list (10–36 px). You can also change it right in the subtitle explorer with [[A−]] / [[A+]], the number box, or {{Ctrl}} + mouse wheel over the list.")];
        large.Add(subExplorerFont);
        var subExplorerFollow = Number(AppSettings.SubtitleExplorerFollowPause, T("자막 탐색기를 직접 움직이면 몇 초 뒤에 다시 지금 줄을 따라갈까요?", "How many seconds after you scroll the subtitle explorer should it follow the current line again?"), [2, 3, 5, 10], 4, T("초", "s"), v => Seconds(v));
        subExplorerFollow.Lines = [T("영상이 재생되는 동안 자막 탐색기 목록은 지금 나오는 줄을 가운데쯤에 두고 따라가요. 휠·스크롤바·끌기로 목록을 직접 움직이면 이 시간만큼 쉬었다가 다시 지금 줄로 돌아가요. 마우스를 목록 위에 올려 두기만 해서는 멈추지 않아요. 일시정지 중, 줄을 고치는 중, 검색 중에는 따라가지 않아요.",
            "While a video plays, the subtitle explorer list keeps the line being said near its middle. Move the list yourself with the wheel, the scroll bar or by dragging, and it waits this long, then goes back to the current line. Just resting the mouse on the list does not stop it. It does not follow while paused, while a line is being edited or while searching.")];
        large.Add(subExplorerFollow);
        large = largeFourK;
        // (the words the user chose, the numbers Drawing.cs's.)
        var light = OnOff(AppSettings.LightDrawing, T("4K 영상의 렉을 줄일까요?", "Reduce lag for 4K videos?"),
            T("4K 영상의 그래픽 카드 부담을 줄여 렉이 덜 걸려요.", "Reduces graphics card load for smoother 4K playback."),
            T("4K 영상에서 렉이 걸리는 경우 이것 때문일 수 있어요.", "If 4K videos lag, this may be why."));
        // ("4K", and one line under it for the other videos it is used for.)
        light.Gist = T("모니터보다 큰 다른 영상(1440p 등)에도 같이 써요.", "Also used for other videos bigger than the screen (1440p and the like).");
        light.Lines = [T("켜도 색 차이는 255 가운데 평균 0.3~0.5라서 사람 눈에는 안 보여요. 그래픽 카드가 할 일은 3분의 1쯤으로 줄어요.", "On, colors differ by 0.3 to 0.5 out of 255 on average, which the eye can't see. The graphics card gets about a third of the work."),
            T("파일은 그대로예요. 4K 60장 영상을 FHD 화면에서 재 봤어요(내장 그래픽 노트북. 컴퓨터마다 달라요). 1초에 60장면이 끊기지 않으려면 한 장면을 0.0167초 안에 그려야 해요. (끌 때 → 켤 때) 그냥 볼 때 0.0081초 → 0.0019초, 밝기와 대비를 올렸을 때 0.0112초 → 0.0041초, 그러면서 5도 돌렸을 때 0.0348초 → 0.0084초, 20도 돌렸을 때 0.0431초 → 0.0129초. 돌리거나 보정한 영상에서 차이가 커요.",
            "The file stays as it is. Measured with a 4K video of 60 pictures a second on an FHD screen (a laptop with built-in graphics; every computer differs). For 60 scenes a second not to stutter, each scene has to be drawn within 0.0167 seconds. (Off → on) Just watching: 0.0081 → 0.0019 seconds; with brightness and contrast raised: 0.0112 → 0.0041; turned 5 degrees as well: 0.0348 → 0.0084; turned 20 degrees: 0.0431 → 0.0129. The difference is biggest in turned or adjusted videos.")];
        large.Add(light);
        large.AddDetails(LagAutoHintSetting());
        var fourKItems = FourKDetailItems();
        var ease = OnOff(AppSettings.EaseWhenBusy, T("영상이 버벅이면 화질을 잠시 낮춰 부드럽게 재생할까요?", "Lower the quality for a while when a video stutters?"),
            T("영상이 끊기기 시작하면 화질을 잠시 낮춰서 그래픽 카드가 할 일을 줄여요. 그동안 조금 흐려지고, 여유가 생기면 천천히 다시 선명해져요.",
                "Once scenes begin to be missed, the video is drawn smaller and stretched, so the graphics card has less to do. It is a little softer meanwhile, and slowly sharp again once the card has room."),
            T("버벅여도 원래 화질 그대로 재생해요.", "Drawn as it is, stutter or not."));
        ease.Gist = T("버벅일 때 화질을 잠시 낮춰 끊김을 줄이지만, 그동안 영상이 조금 흐려져요.", "Lowers resolution temporarily to stop stutter, but the video looks a little softer meanwhile.");
        ease.Lines = [T("그래픽 카드에 버거운 영상(4K 60fps, 보정하거나 돌린 4K 영상 같은 것)을 볼 때 쓰는 설정이에요. 화면에 보이는 화질만 바뀌고 파일은 그대로예요.",
                "For videos too heavy for the graphics card (4K at 60fps, or a 4K video that is adjusted or turned). Only the size it is drawn at changes; the file stays as it is."),
            T("하드가 늦게 읽어서 멈추는 것은 이 설정으로 나아지지 않아요. 그때는 ‘미리 읽기·메모리·하드 깨우기’의 ‘일시정지한 동안에도 이어서 볼 부분을 미리 불러 둘까요?’가 도와요.",
                "A stop because the drive reads late is not helped by this. For that, ‘Read ahead while a video is paused?’ under ‘Read-ahead, memory & wake’ helps.")];
        var easeFloor = Number(AppSettings.EaseFloor, T("화질을 낮출 때 원래 해상도의 몇 %까지 낮출까요?", "How far may the quality go down?"),
            [25, 50, 70, 100], 4, "%", v => Plain(v) + "%", v => v == 25 ? T("가장 가볍게", "Lightest") : v == 100 ? T("낮추지 않기", "Never smaller") : "");
        easeFloor.Gist = T("작을수록 버벅임이 덜하지만, 흐려지는 폭이 커져요.", "Smaller reduces stutter more, but can get softer.");
        easeFloor.Lines = [AppSettings.EaseFloor.Description!.Now];
        easeFloor.Shown = () => AppState.Settings.Get(AppSettings.EaseWhenBusy);
        easeFloor.Under = AppSettings.EaseWhenBusy.Key;
        var easeAhead = Number(AppSettings.EaseAhead, T("그래픽 카드가 몇 % 넘게 바쁘면 미리 화질을 낮출까요?", "Draw lighter ahead once a scene looks like taking more than what part of its time?"),
            [70, 80, 90, 100], 4, "%", v => Plain(v) + "%", v => v == 100 ? T("끊기기 직전에만", "Only just before missing") : "");
        easeAhead.Gist = T("작을수록 끊기기 전에 일찍 낮추지만, 흐려지는 일이 조금 더 잦아져요.", "Smaller eases earlier before drops, but may soften a little more often.");
        easeAhead.Lines = [AppSettings.EaseAhead.Description!.Now,
            T("예: 1초에 60장인 영상은 한 장면을 16.7ms 안에 그려야 해요. 80%로 두면 13.3ms를 넘을 것 같을 때 화질을 낮춰요. 그래픽 카드가 80% 바쁘면 장면 하나가 그리는 시간의 4배쯤 기다리고, 90%면 9배로 갑자기 늘어서 그 전에 낮춰요.",
                "For example, a video of 60 scenes a second has 16.7 ms for each scene. At 80%, it is drawn lighter once a scene looks like taking more than 13.3 ms. A graphics card busy 80% of the time keeps a scene waiting about 4 times its drawing, and 9 times at 90%, so it is eased before that."),
            T("1초에 한 번 그래픽 카드 처리 시간을 확인해요. 화질은 3초 동안 끊김이 없으면 조금씩 다시 올리고, 올린 화질에서도 이 선을 넘지 않을 때만 올려요.",
                "The time scenes took is asked once a second. Drawing bigger again is as before, a little at a time after three quiet seconds, and only when the bigger size would stay under this line.")];
        easeAhead.Shown = () => AppState.Settings.Get(AppSettings.EaseWhenBusy);
        easeAhead.Under = AppSettings.EaseWhenBusy.Key;
        // Stage 2: 4K & quality details fold (11 4K cards + ease + easeFloor + easeAhead + MeasureCard).
        fourKItems.Add(ease);
        fourKItems.Add(easeFloor);
        fourKItems.Add(easeAhead);
        fourKItems.Add(new Part(MeasureCard, () => [MeasureTitle.Now, MeasureAbout.Now, MeasureKept.Now]));
        large.AddDetails([.. fourKItems]);
        large = largeSub;
        var sound = OnOff(AppSettings.SoundAhead, T("소리가 끊기지 않게 소리를 미리 넉넉히 불러 둘까요?", "Hold more sound so it does not break up?"),
            T("이 컴퓨터에 맞춰 소리를 미리 넉넉히 불러 두고 틀어요(적어도 0.2초). 다른 프로그램이 바빠도 소리가 덜 끊겨요.",
                "Twice the jump of the drawing is held as sound before it plays (at least 0.2 seconds). The sound breaks up less while other programs are busy."),
            T("늘 0.2초만 미리 불러 둬요.", "Always 0.2 seconds is held."));
        sound.Gist = T("소리가 덜 끊기지만, 볼륨 조절이 최대 아래 시간만큼 늦게 들릴 수 있어요.", "Sound breaks up less, but volume changes may be heard slightly later.");
        sound.Lines = [AppSettings.SoundAhead.Description!.Now,
            T("소리 장치는 뷰어창을 열고 첫 소리를 낼 때 미리 불러 둘 시간을 정해요. 그래서 바꾼 값은 다음에 여는 뷰어창부터 써요. 그래픽 메모리는 더 쓰지 않아요.",
                "The sound device sets how much to hold when a viewer first plays a sound, so a change is used from the next viewer opened. No more graphics memory is used.")];
        large.Add(sound);
        var soundMost = Number(AppSettings.SoundAheadMost, T("소리를 최대 몇 초까지 미리 불러 둘까요?", "At most how many seconds of sound to hold?"),
            [0.3, 0.5, 1, 2], 4, T("초", "s"), Seconds);
        soundMost.Lines = [AppSettings.SoundAheadMost.Description!.Now];
        soundMost.Shown = () => AppState.Settings.Get(AppSettings.SoundAhead);
        soundMost.Under = AppSettings.SoundAhead.Key;
        large.Add(soundMost);
        large = largeFourK;
        var first = OnOff(AppSettings.VideoFirst, T("다른 프로그램이 바쁠 때 영상 재생을 우선할까요?", "Put the video first when other programs are busy?"),
            T("영상을 재생하는 동안 앨범 플레이어가 다른 프로그램보다 먼저 일하고, 영상을 조금 더 미리 불러 둬요. 그동안 다른 프로그램은 조금 느려질 수 있어요.",
                "While a video plays, Album Player works ahead of other programs and reads a little more of the video ahead. Other programs may be a little slower meanwhile."),
            T("다른 프로그램과 같은 우선순위로 일해요.", "Album Player takes its turn like other programs."));
        first.Gist = T("다른 앱이 바빠도 영상이 덜 끊기지만, 그동안 다른 프로그램이 조금 느려질 수 있어요.", "Videos stutter less when other apps are busy, but those apps may run a little slower meanwhile.");
        first.Lines = [T("게임, 압축, 백신 검사처럼 컴퓨터를 많이 쓰는 프로그램이 같이 돌 때 영상이 덜 끊겨요. 영상을 멈추거나 창을 닫으면 바로 원래대로 돌아가요. 창을 내려 둬도 소리가 나고 있으면 계속 영상이 먼저예요.",
            "The video stutters less while a game, a zip tool or a virus scan keeps the computer busy. Pause the video or close its window and everything goes back at once. Minimized, it stays first as long as its sound plays.")];
        var give = OnOff(AppSettings.GiveWay, T("영상을 보는 동안 고른 프로그램의 우선순위를 낮출까요?", "Have chosen programs give way while a video plays?"),
            new Choice(Texts.On.Now, T("재생하는 동안 고른 프로그램의 우선순위를 한 단계 낮춰요. 그 프로그램이 바빠도 영상이 덜 끊기고, 그동안 그 프로그램은 조금 느려질 수 있어요.",
                "While a video plays, the chosen programs go one priority step lower. The video stutters less while they are busy, and they may be a little slower meanwhile.")),
            new Choice(Texts.Off.Now, T("다른 프로그램은 그대로 둬요.", "Other programs are left as they are.")), offFirst: true);
        give.Gist = T("고른 무거운 앱이 바빠도 영상이 덜 끊기지만, 재생 중 그 앱은 조금 느려져요.", "Keeps playback smooth while chosen heavy apps run, but slows those apps slightly meanwhile.");
        give.Lines = [T("AI 코딩 앱처럼 컴퓨터를 오래 많이 쓰는 프로그램을 골라 두면 좋아요. 영상을 멈추거나, 창을 닫거나, 창을 내려 두고 소리도 안 나면 바로 원래대로 돌아가요. 프로그램의 창이나 파일은 건드리지 않고, 관리자로 실행된 프로그램은 낮추지 못해요.",
                "Choose programs that keep the computer busy for long, such as an AI coding app. Pause the video, close its window, or minimize it with no sound, and they go back at once. Their windows and files are not touched, and a program run as administrator can't be lowered."),
            T("앨범 플레이어가 갑자기 꺼져서 낮춘 채로 남은 프로그램은 다음에 켤 때 원래대로 돌려놔요. 영상을 보는 동안 그 프로그램이 새로 켠 프로그램도 한 단계 낮게 시작해요(Windows가 그렇게 해요).",
                "If Album Player closes suddenly and leaves a program lowered, it is put back at the next start. A program the chosen one starts while a video plays starts one step lower too (Windows does that).")];
        give.Of = [AppSettings.GiveWay, AppSettings.GiveWayPrograms];
        give.Extra = GiveWayPicker;
        give.Now = () => AppState.Settings.Get(AppSettings.GiveWay)
            ? Texts.On.Now + "  ·  " + (AppSettings.GiveWayNames(AppState.Settings.Get(AppSettings.GiveWayPrograms)) is { Count: > 0 } names ? string.Join(", ", names) : T("고른 프로그램 없음", "no program chosen"))
            : Texts.Off.Now;
        // Stage 3: Priority with other programs fold.
        large.AddDetails(first, give);
        large = largeCache;
        var paused = OnOff(AppSettings.AheadWhilePaused, T("일시정지한 동안에도 이어서 볼 부분을 미리 불러 둘까요?", "Read ahead while a video is paused?"),
            T("멈추면 하드가 절전 상태에 들어가기 전에 이어서 볼 부분을 넉넉히 불러 둬요. 다시 재생하면 하드가 깨어나는 동안 불러 둔 부분이 이어서 나와요. 그만큼 메모리를 조금 더 써요.",
                "When paused, enough of what comes next is read before the drive goes to sleep. When it plays on, that plays while the drive wakes up. A little more memory is used for it."),
            T("멈추면 더 불러오지 않아요. 오래 멈췄다가 다시 재생하면 하드가 깨어나는 동안 잠깐 멈출 수 있어요.", "Nothing more is read while paused. After a long pause the video may stop for a moment while the drive wakes up."));
        paused.Gist = T("다시 재생할 때 하드 깨어남 멈춤이 줄지만, 멈춘 동안 메모리를 더 써요(20Mbps 10초 약 25MB).", "Reduces wake-up pauses on resume, but uses more memory while paused (~25 MB per 10 s at 20 Mbps).");
        paused.Lines = [T("외장하드는 한동안 쓰지 않으면 절전 상태가 되고, 다시 깨어나는 데 몇 초가 걸려요. 하드마다 영상이 하드를 기다린 시간을 기억해 두고, 느리거나 깨어나는 데 오래 걸리는 하드는 더 많이 불러 둬요. 재생하는 동안에도 그 하드에 맞춰 더 불러 둬요.",
            "An external drive that is not read for a while goes to sleep, and takes a few seconds to wake when it is read again. How long each drive kept the video waiting is remembered, and more is read for a drive that is slow or takes long to wake, while playing too.")];
        large.Add(paused);
        var pausedSecs = Number(AppSettings.PausedAheadSeconds, T("일시정지한 동안 적어도 몇 초를 미리 불러 둘까요?", "At least how many seconds to read ahead while paused?"),
            [5, 10, 20, 30], 4, T("초", "s"), Seconds);
        pausedSecs.Lines = [AppSettings.PausedAheadSeconds.Description!.Now];
        pausedSecs.Shown = () => AppState.Settings.Get(AppSettings.AheadWhilePaused);
        pausedSecs.Under = AppSettings.AheadWhilePaused.Key;
        large.Add(pausedSecs);
        var back = Number(AppSettings.BackSeconds, T("되감을 때 바로 나오게 방금 본 부분을 몇 초 남길까요?", "How many seconds of what was just played to keep for going back?"),
            [0, 30, 60, 120], 4, T("초", "s"), v => v == 0 ? T("남기지 않기", "Keep none") : Seconds(v), v => v == 0 ? T("되감으면 하드에서 다시 불러와요", "Going back reads the drive again") : "");
        back.Gist = T("클수록 되감기가 바로 나오지만, 메모리를 더 써요(20Mbps 60초 약 150MB).", "Longer rewinds instantly, but uses more memory (~150 MB per 60 s at 20 Mbps).");
        back.Lines = [AppSettings.BackSeconds.Description!.Now,
            T("남은 메모리가 적으면 이보다 덜 남겨요.", "With little memory free, less than this is kept.")];
        large.Add(back);
        var hold = OnOff(AppSettings.MemoryHoldOn, T("메모리가 부족해지기 전에 재생 중인 영상을 보호할까요?", "Hold the playing video before memory runs short?"),
            T("남은 메모리가 빠르게 줄면, 영상이 미리 불러 둔 것과 장면을 Windows가 가져가지 못하게 지켜요. 영상을 멈추거나 닫으면 바로 풀어요.",
                "When the free memory goes down fast, what the video read ahead and its scenes are held so Windows can't take them. Pause or close the video and it lets go at once."),
            T("Windows가 다른 프로그램처럼 메모리를 가져가요. 메모리가 부족하면 영상이 하드에서 다시 불러오느라 잠깐 멈출 수 있어요.",
                "Windows takes memory from it as from any program. When memory runs short the video may stop for a moment to read again from the drive."));
        hold.Gist = T("메모리가 부족해도 영상이 덜 멈추지만, 보호하는 동안 다른 앱이 쓸 메모리가 줄어요.", "Prevents video stops when memory runs low, but leaves less memory for other apps meanwhile.");
        hold.Lines = [AppSettings.MemoryHoldOn.Description!.Now,
            T("1초마다 남은 메모리와 줄어드는 빠르기를 보고, 들쭉날쭉한 값을 고르게 펴서 앞으로를 어림해요(홀트의 추세 예측). 예: 남은 메모리 3GB가 1초에 200MB씩 줄고 기준선이 1GB면 10초 뒤에 닿을 것 같다고 봐요. 미리 불러 둔 시간이 10초보다 길면 그때 보호해요.",
                "The free memory and how fast it goes down are smoothed every second (Holt's trend forecast). For example, 3 GB free going down 200 MB a second with a 1 GB safety line would reach it in 10 seconds; if more than 10 seconds were read ahead, it holds then."),
            T("보호하는 것은 앨범 플레이어 자신의 메모리뿐이고, 다른 프로그램의 메모리나 우선순위는 건드리지 않아요. 관리자 권한은 필요 없어요. 앨범 플레이어가 꺼지면 Windows가 함께 풀어요.",
                "Only Album Player's own memory is held; other programs' memory and turns are not touched. No administrator rights are needed. When Album Player closes, Windows lets go of it too.")];
        var safety = Number(AppSettings.MemorySafety, T("남은 메모리가 몇 MB 아래로 내려가기 전에 보호할까요?", "Hold before the free memory goes under how many MB?"),
            [512, 1024, 2048, 4096], 4, "MB", v => v >= 1024 ? Plain(v / 1024) + "GB" : Plain(v) + "MB");
        safety.Lines = [AppSettings.MemorySafety.Description!.Now];
        safety.Shown = () => AppState.Settings.Get(AppSettings.MemoryHoldOn);
        safety.Under = AppSettings.MemoryHoldOn.Key;
        var wakeMouse = OnOff(AppSettings.WakeOnMouse, T("오래 멈춘 영상 위에서 마우스를 움직이면 하드를 미리 깨울까요?", "Wake the drive when the mouse moves over a video paused for long?"),
            T("30초 넘게 멈춘 영상 위에서 마우스를 움직이면 그 영상이 있는 하드를 깨워 둬요. 재생을 누를 때쯤에는 하드가 깨어나 있어요.",
                "When the mouse moves over a video paused for more than 30 seconds, its drive is woken ahead. It is turning by the time you press play."),
            T("재생을 누르면 그때 하드가 깨어나요.", "The drive wakes when you press play."));
        wakeMouse.Gist = T("재생을 누를 때 덜 기다리지만, 마우스를 움직이기만 해도 절전 하드가 깨어나요.", "Less wait when pressing play, but moving the mouse wakes a sleeping drive.");
        wakeMouse.Lines = [T("영상을 아주 조금 읽기만 하고 아무것도 쓰지 않아요. 재생하는 동안에는 하지 않고, 같은 하드는 10초에 한 번만 읽어요.",
            "A tiny bit of the video is read and nothing is written. Nothing is done while it plays, and the same drive is read at most once every 10 seconds.")];
        large.Add(wakeMouse);
        var aroundScenes = OnOff(AppSettings.ReadAroundScenes, T("썸네일 장면으로 바로 가게 미리 불러 둘까요?", "Read ahead around thumbnails' scenes?"),
            T("재생하는 동안 하드에 여유가 있을 때 썸네일 장면 앞뒤를 미리 불러 둬요. 썸네일을 눌러 건너뛰면 바로 나와요.",
                "While a video plays and its drive is idle, around its thumbnails' scenes is read ahead. A click on a thumbnail jumps there at once."),
            T("썸네일을 눌러 건너뛸 때 그 자리를 하드에서 불러와요. 하드가 느리면 잠깐 멈출 수 있어요.", "Jumping to a thumbnail's scene reads it from the drive then. On a slow drive it may stop for a moment."));
        aroundScenes.Gist = T("썸네일 장면으로 바로 건너뛰지만, 재생 중 하드를 더 읽어요(영상당 최대 512MB).", "Jumping to thumbnail scenes is instant, but reads up to 512 MB more from the drive while playing.");
        aroundScenes.Lines = [T("재생에 필요한 읽기가 늘 먼저예요. 영상을 20초 넘게 멈춰 두면 불러오지 않고, SSD에 있는 영상은 원래 빨라서 불러오지 않아요. 불러 둔 것은 Windows가 기억해 두고, 메모리가 필요하면 Windows가 바로 비워요.",
            "What playing needs is always read first. Nothing is read once a video has been paused for more than 20 seconds, and videos on an SSD are fast already and are not read. Windows keeps what was read, and lets it go at once when memory is wanted.")];
        var leadSeek = OnOff(AppSettings.LeadSeek, T("재생바를 끌 때 갈 곳을 미리 불러 둘까요?", "Read ahead where the seek bar is heading?"),
            T("재생바를 끌거나 ← →를 누르고 있으면 움직이는 방향을 보고 곧 갈 곳을 먼저 불러 둬요. 빠르게 끌어도 미리보기와 장면이 덜 늦게 따라와요.",
                "While the bar is dragged or ← → is held, the way the hand is going is followed and where it is about to be is read first. Dragged fast, the preview and the scene lag behind less."),
            T("가리키는 곳에 닿았을 때 그 자리를 불러와요.", "A place is read when the hand gets there."));
        leadSeek.Gist = T("재생바를 빨리 끌 때 덜 늦지만, 갈 곳을 미리 읽어요(한 번에 최대 16MB).", "Fast dragging lags less, but reads up to 16 MB ahead on the drive.");
        leadSeek.Lines = [T("지금 가리키는 곳을 늘 먼저 불러오고, 손을 멈추거나 되돌리면 바로 그만 불러와요. 재생 중인 하드에서만 불러오고, SSD에 있는 영상은 원래 빨라서 미리 불러오지 않아요.",
            "Where it points now is always read first, and reading stops as soon as the hand rests or turns back. Only the drive the video plays from is read, and videos on an SSD are fast already and are not read.")];
        // : the seek bar's small picture, and what it holds in memory worked out from the number chosen.
        var previewSize = Number(AppSettings.SeekPreviewWidth, T("재생바 미리보기를 얼마나 크게 보여 줄까요?", "How big should the seek bar's preview be?"),
            [240, 320, 480], 3, "px", v => Plain(v) + "px");
        previewSize.Choices = [
            new Choice(T("작게", "Small"), T("가로 240px", "240 px wide")),
            new Choice(T("보통", "Medium"), T("가로 320px. 지금까지의 크기예요.", "320 px wide, the size it has been.")),
            new Choice(T("크게", "Large"), T("가로 480px", "480 px wide")),
        ];
        previewSize.Gist = T("클수록 장면이 잘 보이지만, 불러오는 시간과 메모리가 늘어요.", "Bigger is easier to see, but takes longer to load and uses more memory.");
        previewSize.Lines = [AppSettings.SeekPreviewWidth.Description!.Now];
        // One memory line: the formula with the numbers chosen in it (the setting's own line, with letters in the formula, is not shown
        // here as a second one).
        previewSize.Weight = null;
        previewSize.Extra = (setting, on) => {
            var line = Words("", 12.5, true);
            line.Margin = new Avalonia.Thickness(0, 6, 0, 0);
            line.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
            // (At the scale of the screen this window is on; another screen's may differ.)
            void Say() => line.Text = TextRules.KeepWords(PreviewMemory((int)Math.Round(setting.Number!()), Avalonia.Controls.TopLevel.GetTopLevel(line)?.RenderScaling ?? 1));
            Say();
            line.AttachedToVisualTree += (_, _) => Say();
            on.Updates.Add(Say);
            return line;
        };
        large.Add(previewSize);
        var underFull = OnOff(AppSettings.LetGoUnderFullScreen, T("영상을 전체 화면으로 볼 때 가려진 앨범창의 메모리를 비울까요?", "Let a hidden album window's memory go while a video is full screen?"),
            T("같은 모니터에서 전체 화면 영상 뒤에 가려진 앨범창은 5초쯤 뒤에 썸네일을 메모리에서 비워요. 전체 화면에서 나오면 썸네일을 다시 불러오느라 잠깐 빈칸이 보일 수 있어요.",
                "About 5 seconds after an album window is hidden behind a full-screen video on the same monitor, it lets go of the thumbnails in memory. When full screen ends they are read again, so the cells may be blank for a moment."),
            T("앨범창을 최소화했을 때만 메모리를 비워요.", "The memory is let go only when the album window is minimized."));
        underFull.Gist = T("전체 화면 중 메모리를 아끼지만, 나올 때 썸네일을 다시 불러와 잠깐 빈칸이 보일 수 있어요.", "Saves memory in full screen, but tiles may briefly show blank when returning.");
        underFull.Lines = [T("영상만 볼 때는 앨범창을 최소화(또는 영상 오른쪽 클릭 → [[앨범창 최소화]])하면 5초쯤 뒤에 썸네일 메모리를 비워요. 다른 모니터에 보이는 앨범창은 그대로 두고, 앨범창이 여러 개 열려 있으면 모두 최소화했거나 가려졌을 때 메모리를 비워요.",
            "When watching only a video, minimizing the album window (or right-clicking the video → [[Minimize the album window]]) frees its thumbnail memory after about 5 seconds. Album windows on another monitor stay as they are; if several album windows are open, memory is freed once all of them are minimized or hidden.")];
        large.Add(underFull);
        large.AddDetails(hold, safety, aroundScenes, leadSeek);
        large = largeSub;
        large.Add(new Card { Title = T("모니터마다 스피커 정하기", "A speaker for each monitor"), Lines = [
            T("모니터마다 소리가 나올 스피커를 정할 수 있어요. 예를 들어 왼쪽 모니터는 헤드셋, 오른쪽 모니터는 스피커로 정해 두면 영상 두 개를 각각 다른 곳에서 들을 수 있어요.",
              "You can choose which speaker each monitor's sound comes from. For example, set the left monitor to a headset and the right monitor to speakers, and you can listen to two videos in different places."),
            T("뷰어창을 다른 모니터로 끌어서 옮기면 1초쯤 뒤에 소리도 그 모니터의 스피커로 따라가요. 볼륨은 스피커마다 따로 기억해요.",
              "Drag the viewer to another monitor and, about a second later, its sound moves to that monitor's speaker too. The volume is remembered separately for each speaker.")],
            Tips = [T("정해 둔 스피커가 꺼져 있거나 빠져 있으면 Windows 기본 스피커로 소리가 나와요. 다시 연결하면 정해 둔 스피커로 돌아가요.",
                "If the chosen speaker is off or unplugged, the sound comes from the Windows default speaker. Connect it again and the sound goes back to it."),
                T("영상을 오른쪽 클릭하면 나오는 메뉴의 [[소리]] › [[스피커 선택]]에서도 똑같이 정할 수 있어요.", "You can choose the same under [[Sound]] › [[Choose speaker]] in the menu a right click on a video opens.")] });
        large.Add(speakers);

        // ----- Sharing -----
        var share = Add("share", T("공유하기", "Sharing"));
        var sendFiles = Of(AppSettings.DragOut, AppSettings.DragOut.Title.Now, 2);
        sendFiles.Lines = [
            T("여러 개를 고른 뒤 오른쪽 클릭하고 [[복사]]나 [[공유]]에서 이번에 보낼 파일을 고르세요. 굵은 글씨는 끌어다 놓을 때도 쓰는 설정이에요. [[공유]]를 누르면 Windows 공유 창이 열려요.",
              "Right-click a selection and choose what to send under [[Copy]] or [[Share]]. The bold choice also applies to dragging. [[Share]] opens Windows sharing."),
            T("직접 만든 썸네일은 같은 모양의 원본 화질 그림으로 보내요. 썸네일만 고르면 직접 만든 썸네일이 없는 파일은 빠져요. {{Ctrl}}+{{C}}는 언제나 원본을 복사해요.",
              "Custom thumbnails use the original resolution and crop. Thumbnail only skips files without a custom thumbnail. {{Ctrl}}+{{C}} always copies originals.")];
        share.Add(sendFiles);
        var shareLimit = Number(AppSettings.ShareLimit, AppSettings.ShareLimit.Title.Now, [0, 20, 50, 100], 4, "MB", v => v == 0 ? T("묻지 않기", "Do not ask") : Plain(v) + " MB");
        shareLimit.Lines = [T("복사와 공유에서 한 번만 물어요. 끌어다 놓을 때는 묻지 않아요.", "Ask once when copying or sharing. Dragging skips the question.")];
        share.Add(shareLimit);
        share.AddDetails(Number(AppSettings.ShareSeconds, AppSettings.ShareSeconds.Title.Now, [5, 10, 30], 3, T("초", "s"), v => Plain(v) + T("초", " s")));

        share.Add(new Card { Title = T("사진과 영상을 채팅방에 보내기", "Send photos and videos to a chat"),
            Steps = [T("썸네일을 오른쪽 클릭하고 [[복사]]를 눌러요. 그림만 보내려면 [[썸네일만]]을 고르세요.", "Right-click a thumbnail and click [[Copy]]. To send only the thumbnail, choose [[Thumbnail only]]."),
                T("채팅 앱의 메시지 입력창을 클릭하고 {{Ctrl}} + {{V}}를 눌러요. 파일이 첨부돼요.", "Click the message box of a chat app and press {{Ctrl}} + {{V}}. The files are attached."),
                T("썸네일을 채팅창으로 바로 끌어다 놓아도 돼요.", "You can also just drag the thumbnail onto the chat window.")],
            Tips = [T("앨범 플레이어가 직접 사진이나 영상을 인터넷에 올리는 일은 없어요. 보내는 건 언제나 내가 고른 앱이 해요.", "Album Player never uploads photos or videos to the internet itself. Sending is always done by the app you chose.")] });
        share.Add(new Card { Title = T("사이트에 썸네일 올리기", "Upload a thumbnail to a site"), Steps = [
            T("썸네일을 오른쪽 클릭하고 [[복사]]에서 [[썸네일 올리기용 복사]]를 눌러요.", "Right-click a thumbnail and choose [[Copy thumbnail for upload]] under [[Copy]]."),
            T("사이트에서 파일 올리기 버튼을 누르고, 뜨는 창에서 {{Ctrl}} + {{V}}와 {{Enter}}를 눌러요.", "On the site, press its upload button; in the window that opens press {{Ctrl}} + {{V}} and {{Enter}}.")] });

        // ----- Tidying up -----
        var tidy = Add("tidy", T("정리하기", "Tidying up"));
        tidy.Add(new Card { Title = T("원본 하나에 썸네일이 여러 장일 때", "When one original has several thumbnails"), Lines = [
            T("같은 원본의 썸네일들은 앨범창에서 항상 붙어 다녀요.", "The thumbnails of one original always stay together in the album window.")] });
        tidy.Add(new Card { Title = T("썸네일 숨기기와 지우기", "Hiding and deleting thumbnails"), Lines = [
            T("썸네일을 지우지 않고 숨기려면 아래 [[더 세밀하게 설정하기]]에서 [[썸네일 숨기기 메뉴 표시]]를 켜세요.", "To hide a thumbnail without deleting it, turn on [[Show the Hide thumbnail command]] under [[More settings]] below."),
            T("[[썸네일 지우기]]는 썸네일만 지워요. 원본은 그대로예요. 지운 썸네일은 썸네일 휴지통에 30일 동안 있어요. 폴더의 빈 곳을 오른쪽 클릭하면 썸네일 휴지통을 열 수 있어요.", "[[Delete the thumbnail]] deletes only the thumbnail. The original stays as it is. A deleted thumbnail stays in the thumbnail bin for 30 days; right-click an empty spot in a folder to open it."),
            T("썸네일을 실수로 지웠다면 바로 나오는 알림의 [[되돌리기]]를 누르세요.", "If you deleted a thumbnail by mistake, press [[Undo]] on the notice that shows right away."),
        ] });
        tidy.Add(new Card { Title = T("원본 파일과 휴지통", "Originals and the Recycle Bin"), Lines = [
            T("[[원본 파일 휴지통으로 보내기]]는 원본 사진이나 영상 자체를 지워요. 원본은 Windows 휴지통에서 복원할 수 있어요. 썸네일과 태그는 지우지 않고 두었다가 원본을 복원하면 다시 붙여요. 그동안 썸네일은 썸네일 O 모음에 있어요. 휴지통을 쓸 수 없는 곳이면 아예 지우지 않아요.", "[[Move the original file to the Recycle Bin]] deletes the original photo or video itself. The original can be restored from the Windows Recycle Bin. Its thumbnails and tags are not deleted; they are kept and go back to the original when it is restored. Meanwhile the thumbnails are in Thumbnails. Where there is no Recycle Bin, nothing is deleted."),
            T("왼쪽 폴더 트리에서 드라이브(C:, 외장하드)를 오른쪽 클릭하면 [[이 드라이브의 휴지통 비우기]]가 있어요. 그 드라이브의 Windows 휴지통만 비우고, 영구 삭제라서 되살릴 수 없어요. 누르면 Windows가 한 번 더 물어요. 휴지통에 있던 원본의 썸네일과 태그는 그대로 남아요.",
                "Right-click a drive (C:, an external drive) in the tree at the left for [[Empty this drive's Recycle Bin]]. It empties that drive's Windows Recycle Bin only, and deletes for good, with no way back. Windows asks once more first. The thumbnails and tags of the originals that were in it stay.")] });
        tidy.Add(new Card { Title = T("태그 붙이기", "Tags"), Lines = [
            T("썸네일을 오른쪽 클릭하고 [[태그…]]를 누르면 태그를 붙일 수 있어요. 태그는 원본에 붙어서, 그 원본의 썸네일에는 모두 같이 붙어요. 원본 파일은 안 건드려요.", "Right-click a thumbnail and choose [[Tags…]] to put tags on it. A tag is on the original, so every thumbnail of that original carries it. The file itself isn't touched."),
            T("아래 줄의 [[태그]]를 누르면 고른 태그가 붙은 것만 모아 보여 줘요.", "[[Tags]] in the bottom row shows only what carries the tags you choose.")] });
        tidy.Add(new Card { Title = T("얼굴로 사람 찾기", "Finding people by face"), Lines = [
            T("아래 줄의 [[태그]]를 누르고 목록 아래쪽의 [[얼굴로 사람 찾기…]]를 누르면 창이 열려요. 저절로 시작하지 않고, 그 창에서 [[얼굴 찾기]]를 눌러야 찾기 시작해요.", "Press [[Tags]] in the bottom row, then [[Find people by face…]] near the end of the list, and a window opens. Nothing starts by itself: it looks for faces when you press [[Find faces]] there."),
            T("사용자님이 설정한 썸네일에서 찾고, 그것이 없는 파일은 자동으로 설정된 썸네일에서 찾아요. 영상은 그 한 장면만 봐요. 이 컴퓨터에 저장된 그림만 보기 때문에 하드를 읽지 않고, 하드가 빠져 있어도 돼요.", "It looks at your thumbnails, and for files without one at their automatic thumbnail. Of a video that is the one scene. Only pictures kept on this computer are looked at, so no drive is read and a drive may be unplugged."),
            T("자동으로 설정된 썸네일은 작아서, 멀리 찍힌 작은 얼굴은 못 찾거나 흐리게 보일 수 있어요.", "Automatic thumbnails are small: small faces far away may not be found, or look blurred."),
            T("닮은 얼굴끼리 묶음으로 모여요. 묶음에 이름을 붙이면 그 파일들에 같은 이름의 태그가 붙어요. 새로 찾은 닮은 얼굴은 [[네, ‘이름’ 맞아요]]를 눌러야 태그가 붙어요.", "Faces that look alike come together in groups. Give a group a name, and those files get a tag of that name. A newly found face that looks like a person gets the tag only when you press [[Yes, they are “name”]]."),
            T("찾는 동안 앱을 계속 써도 돼요. 영상을 보는 동안에는 쉬고, 영상이 멈추면 이어서 찾아요. 중간에 멈춰도 그때까지 찾은 것은 남아요.", "You can keep using the app meanwhile. It rests while a video plays and goes on when the video stops. If you stop it, what was found until then stays."),
            T("사진과 얼굴 정보는 이 컴퓨터 밖으로 나가지 않아요. 창의 맨 아래에 있는 [[얼굴 정보 모두 지우기…]]를 누르면 알아낸 것이 모두 지워져요. 붙인 태그는 그대로 남아요.", "The pictures and the face information never leave this computer. [[Delete all face information…]] at the bottom of the window deletes everything that was worked out. The tags you gave stay.")],
            Tips = [T("얼굴 정보는 기록 폴더의 faces.sqlite 파일에만 있어요. 기록 폴더를 복사해서 다른 사람에게 줄 때는 이 파일을 빼세요.", "The face information is only in the file faces.sqlite of the records folder. Leave that file out when you copy the records folder for somebody else.")] });
        tidy.Add(new Card { Title = T("비슷한 사진 찾기", "Finding similar photos"), Lines = [
            T("비슷한 사진 모음은 똑같은 파일과 거의 같은 사진을 찾아 나란히 놓고 고르게 해 줘요. 찾아볼 폴더를 고르고 [[찾기]]를 누르면 돼요.", "The similar-photos collection finds exact copies and near copies and puts them side by side to choose from. Choose the folders to look through and click [[Find]]."),
            T("지우는 것은 고른 것만, 휴지통으로만 가요.", "Only what you choose is deleted, and only to the Recycle Bin.")] });
        tidy.Add(new Card { Title = T("원본을 다른 곳으로 옮겼다면", "If you moved an original somewhere else"), Lines = [
            T("앨범 플레이어는 원본이 어디에 있었는지 기억해요. 파일 탐색기에서 이름을 바꾸거나 같은 드라이브 안에서 옮긴 원본은 대부분 저절로 다시 찾아요.", "Album Player remembers where each original was. An original that you renamed in File Explorer or moved within the same drive is usually found again by itself."),
            T("찾지 못했을 때는 썸네일을 오른쪽 클릭해서 [[원본 다시 찾기]]를 누르고, 옮긴 위치의 파일을 골라 주세요. 그러면 전처럼 쓸 수 있어요.", "When it can't be found, right-click the thumbnail, click [[Find the original again]] and choose the file in its new place. Then it works as before.")],
            Tips = [T("앨범 플레이어 안에서 {{F2}}로 이름을 바꾸거나 파일을 옮기면 기록도 함께 바뀌어서 이런 일이 생기지 않아요.", "If you rename with {{F2}} or move files inside Album Player, its records change along with them, so this doesn't happen.")] });

        // ----- Records (backup & restore, folder location, privacy policy) -----
        var records = Add("backup", T("기록", "Records"));
        records.Add(new Part(BackupRecordsCard, () => [
            BackupTexts.CardTitle.Now, BackupTexts.CardLead.Now, BackupTexts.StoreWarning.Now,
            BackupTexts.SafeOriginals.Now, BackupTexts.SafeSecrets.Now,
            BackupTexts.OpenBackupButton.Now, BackupTexts.OpenRestoreButton.Now,
            GuideTexts.OpenRecords.Now, BackupTexts.SearchKeywords.Now,
            "백업", "복원", "이사", "새 컴퓨터", "포맷", "backup", "restore",
        ]));
        records.Add(new Card { Title = GuideTexts.RecordsTitle.Now, Lines = GuideTexts.RecordsBody.Now.Split('\n', StringSplitOptions.RemoveEmptyEntries),
            Buttons = [(GuideTexts.OpenRecords.Now, () => { if (AppState.Paths is { } paths) _ = AlbumPlayer.Windows.Feedback.Open(paths.Root, folder: true); })] });
        // The privacy policy: one line that opens the page in the browser, found by its words.
        records.Add(new Part(_ => PrivacyLine(), () => [PrivacyWords().Line]));

        if (oldApp) {
            records.Add(new Part(OldAppCard, () => [OldAppTexts.CardTitle.Now, OldAppTexts.CardBody.Now, OldAppTexts.GuideAgain.Now]));
            records.Add(new Part(_ => Spaced(OldAppParts.Story()), () => [OldAppTexts.GuideTitle.Now]));
            records.Add(new Part(_ => Spaced(OldAppParts.LargeCoverTip(this)), () => [OldAppTexts.LargeCoverTitle.Now, OldAppTexts.TurnOnZoomTurn.Now]));
        }

        // ----- Screen and language -----
        var general = Add("general", T("화면·언어·Windows", "Display, language & Windows"));
        var screen = general.Child("screen", T("화면·언어", "Screen, language"));
        var theme = Of(AppSettings.Theme, T("앨범창을 밝게 할까요, 어둡게 할까요?", "Light or dark album window?"), 1,
            T("Windows가 밝은 모드면 밝게, 어두운 모드면 어둡게 보여요. Windows 설정을 바꾸면 따라서 바뀌어요.", "Light when Windows is in light mode, dark when it is in dark mode. It changes along when you change the Windows setting."),
            T("밝은 회색 배경에 진한 글씨예요. 낮에 보기 편해요.", "Dark letters on a light gray background. Comfortable to look at in the daytime."),
            T("어두운 배경에 밝은 글씨예요. 밤에 눈이 덜 피로해요.", "Light letters on a dark background. Easier on the eyes at night."));
        theme.Lines = [T("앨범창과 설정 창처럼 뷰어창이 아닌 창의 색이에요. 뷰어창은 바로 아래에서 따로 골라요.", "The colors of the album window and of the other windows that aren't the viewer, such as Settings. The viewer has its own choice right below.")];
        screen.Add(theme);
        // The player's own colors: dark at first, as it was.
        var viewerTheme = Of(AppSettings.ViewerTheme, T("뷰어창을 밝게 할까요, 어둡게 할까요?", "Light or dark viewer?"), 1,
            T("Windows가 밝은 모드면 밝게, 어두운 모드면 어둡게 보여요. 앨범창을 무엇으로 골랐는지와는 상관없어요.", "Light when Windows is in light mode, dark when it is in dark mode, whatever the album window is set to."),
            T("제목 줄, 재생바, 옆 칸이 밝은 회색이에요.", "The title bar, the playback bar at the bottom and the side columns are light gray."),
            T("제목 줄, 재생바, 옆 칸이 어두운 색이에요. 영상 둘레의 검은색과 이어져요.", "The title bar, the playback bar at the bottom and the side columns are dark, running into the black around the video."));
        viewerTheme.Lines = [
            T("영상과 사진이 보이는 곳과 그 둘레는 색이 제대로 보이도록 어느 쪽이든 검은색이에요. 전체 화면에서 영상 위에 뜨는 막대와 칸은 늘 어두워요.", "Where videos and photos show, and around them, it is black either way so that colors look right. In full screen, the bars and columns that come over the video are always dark."),
            T("뷰어창의 오른쪽 클릭 메뉴와 보정 패널도 이 색을 따라요.", "The viewer's right-click menu and the adjust panel follow these colors too.")];
        screen.Add(viewerTheme);
        screen.Add(Of(AppSettings.Language, T("어떤 언어로 표시할까요?", "Which language should it show in?"), 3));
        var scale = Number(AppSettings.UiScale, T("글자와 버튼을 얼마나 크게 할까요?", "How big should text and buttons be?"), [70, 85, 100, 125, 150, 200], 3, "%", v => Plain(v) + "%",
            v => v == 70 ? T("작게", "Small") : v == 100 ? T("원래 크기", "The usual size") : v == 150 ? T("크게", "Big") : v == 200 ? T("2배", "Twice as big") : "");
        scale.Lines = [T("글자, 버튼, 아이콘, 간격이 같은 비율로 커져요. 썸네일 크기는 [[썸네일 크기]]로 따로 바꿔요.", "Text, buttons, icons and spacing grow by the same ratio. The size of thumbnails is changed separately with [[Thumbnail size]].")];
        screen.Add(scale);
        var firstTips = OnOff(AppSettings.FirstTips, T("처음 쓸 때 기능 근처에 설명을 띄울까요?", "Show tips near features on first use?"),
            T("태그·함께 보기·검색·구간 설정·움짤·썸네일·보정·비교 창을 처음 열 때 근처에 짧은 안내 말풍선을 띄워요.",
                "Shows a short tip near the button the first time you open Tags, View together, Search, Set a part, Make a GIF, Thumbnail, Adjust, or Compare."),
            T("처음 안내 말풍선을 띄우지 않아요.", "Never shows first-use tip popups."));
        firstTips.Gist = T("주요 기능을 처음 열 때 버튼 근처에 짧은 안내를 띄워 줘요(렉 없음, 하나씩 다시 안 보기 가능).",
            "Shows a short tip near key features on first use (no lag; hide individually or turn all off).");
        firstTips.Lines = [T("말풍선은 영상이나 사진 바깥 자리에 작게 뜨고 포커스를 빼앗지 않아요. [[이 설명 다시 안 보기]]를 누른 항목만 숨길 수 있고, [[처음 안내 모두 끄기]]로 한 번에 끌 수도 있어요.",
            "Tips appear outside the video or photo without stealing focus. Click [[Don't show this tip again]] to hide a single tip, or [[Turn off all first-use tips]] to turn them all off.")];
        firstTips.ExtraSearch = [FirstTipTexts.ResetButton.Now];
        firstTips.Extra = (_, on) => {
            var note = Rich(T("[[이 설명 다시 안 보기]]로 숨겨 둔 처음 설명 목록을 초기화해 다시 보이게 해요.", "Clears the list of tips you hid with [[Don't show this tip again]] so they can show again."), 12.5, true);
            note.Margin = new Avalonia.Thickness(0, 10, 0, 6);
            var btn = Press(FirstTipTexts.ResetButton.Now, () => {
                bool hadHidden = FirstTipTexts.HiddenCount(AppState.Settings) > 0;
                AppState.Remember(FirstTipTexts.HiddenUiKey, null);
                if (!AppState.Settings.Get(AppSettings.FirstTips)) AppState.Change(AppSettings.FirstTips, "1");
                Notices.Show(new Notice((hadHidden ? FirstTipTexts.ResetDone : FirstTipTexts.ResetNone).Now, null, NoticeKind.Done));
                Update();
            });
            btn.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            var box = new Avalonia.Controls.StackPanel { Children = { note, btn } };
            void Sync() => box.IsVisible = AppState.Settings.Get(AppSettings.FirstTips) || FirstTipTexts.HiddenCount(AppState.Settings) > 0;
            Sync();
            on.Updates.Add(Sync);
            return box;
        };
        screen.Add(firstTips);
        // The copy from GitHub only (the old app's 'updates', Guide.cs 1763): the Store brings new versions itself.
        var system = general.Child("system", T("Windows 연결·업데이트", "Windows integration & updates"));
        if (!AlbumPlayer.Windows.Packaging.IsPackaged) {
            var updates = Of(AppSettings.CheckUpdates, T("새 버전이 나오면 알려 줄까요?", "Should we tell you when a new version is out?"), 2,
                "", T("시작할 때 새 버전만 확인하지 않아요. 외부 서비스는 인터넷을 써요.", "Stops startup version checks. Online services still use the internet."));
            updates.Gist = T("켜 두면 시작할 때 한 번 GitHub에 새 버전이 있는지 확인해요.", "Check GitHub for a new version once at startup.");
            updates.Lines = [
                T("자동 업데이트가 준비되면 앨범 알림의 [[새 소식 보기]]에서 먼저 읽거나 [[바로 업데이트]]를 누를 수 있어요. 준비되지 않았거나 이전 버전으로 돌아온 경우에는 [[다운로드 페이지]]에서 설치 파일이나 ZIP을 받을 수 있어요.",
                  "When an automatic update is ready, use [[See what's new]] or [[Update now]] on the album notice. If unavailable or rolled back, get an installer or ZIP from [[Download page]]."),
                T("설치한 뒤에는 [[버전과 새 소식]]에서 [[새 소식 보기]]를 누르세요.", "After installing, open [[Version and what's new]] and choose [[See what's new]].")
            ];
            system.Add(updates);
        }
        if (!AlbumPlayer.Windows.Packaging.IsPackaged)
            system.Add(new Card { Title = GuideTexts.VideoAppButton.Now, Lines = [GuideTexts.VideoAppBody.Now],
                Buttons = [(GuideTexts.VideoAppButton.Now, () => _ = Task.Run(async () => { if (AlbumPlayer.Windows.VideoApp.Register(Environment.ProcessPath!)) await AlbumPlayer.Windows.VideoApp.OpenSettings(); }))] });
        // File Explorer right-click menu, on by default in every copy: Store MSIX uses IExplorerCommand (removed on uninstall);
        // the GitHub copy (ZIP or setup) uses HKCU static verbs put in at its first start (ExplorerMenu.Settle; no admin needed,
        // cleanly removed when turned off or via --unregister-menu).
        bool packaged = AlbumPlayer.Windows.Packaging.IsPackaged;
        system.Add(new Setting {
            Id = "explorerMenu",
            Title = T("탐색기 오른쪽 클릭 메뉴에 [앨범 플레이어로 열기] 넣기", "Add [Open with Album Player] to File Explorer's right-click menu"),
            Gist = T("사진·동영상·폴더를 오른쪽 클릭해 바로 열 수 있어요(탐색기 메뉴 렉 없음, 관리자 권한 불필요).", "Open photos, videos and folders right from File Explorer's right-click menu (no menu lag, no admin rights)."),
            Lines = [packaged
                ? T("Windows 탐색기에서 사진·동영상·폴더를 오른쪽 클릭하면 바로 [앨범 플레이어로 열기]가 나와요. 메뉴가 열릴 때 파일이나 하드를 읽지 않아 탐색기가 느려지지 않아요. 끄면 메뉴에서 숨겨지고, 스토어에서 앱을 지우면 함께 깔끔하게 빠져요.",
                    "Right-clicking a photo, video or folder in File Explorer shows [Open with Album Player] right away. It never reads files or drives while opening the menu, so Explorer stays fast. Turning it off hides it, and uninstalling the Store app removes it cleanly.")
                : T("Windows 탐색기에서 사진·동영상·폴더를 오른쪽 클릭하면 [앨범 플레이어로 열기]가 나와요. 처음부터 켜져 있어요. 현재 사용자 계정(HKCU)에만 적어 관리자 권한이 필요 없고, 메뉴가 열릴 때 파일이나 하드를 읽지 않아요. Windows 11에서 GitHub 판(ZIP·설치 파일)은 [더 많은 옵션 표시] 안에 나올 수 있어요(스토어 판은 첫 메뉴에 바로 나와요). 앨범 플레이어 폴더를 옮기면 다음에 켤 때 메뉴도 새 자리에 맞춰요. 끄면 적은 항목을 모두 깔끔하게 지우고, 다시 켤 때까지 꺼진 채로 둬요.",
                    "Right-clicking a photo, video or folder in File Explorer shows [Open with Album Player]. It is on from the start. Written only for your Windows account (HKCU) with no admin rights, and never reads files or drives when opening the menu. On Windows 11 the GitHub copy (ZIP or setup) may appear under [Show more options] (the Store copy appears on the top-level menu). If you move the Album Player folder, the menu follows it the next time the app starts. Turning it off removes every entry cleanly, and it stays off until you turn it on again.")],
            Choices = [
                new(T("끔", "Off"), T("탐색기 오른쪽 클릭 메뉴에 넣지 않아요.", "Do not show in File Explorer's right-click menu.")),
                new(T("켬", "On"), T("사진·영상은 뷰어창으로, 폴더는 앨범창으로 바로 열어요.", "Opens photos and videos in the viewer, and folders in the album window.")),
            ],
            Default = 1,
            Columns = 2,
            Get = () => AlbumPlayer.Windows.ExplorerMenu.IsEnabled() ? 1 : 0,
            Set = i => {
                bool on = i == 1;
                string exe = Environment.ProcessPath ?? "";
                _ = Task.Run(() => AlbumPlayer.Windows.ExplorerMenu.SetEnabled(on, exe));
            },
            LagAt = _ => Lags.None,
        });

        // ----- Version and what's new (drawn by News) -----
        var support = Add("support", T("도움말·의견·새 소식", "Help, feedback & news"));
        support.Child("news", T("버전과 새 소식", "Version and what's new"));
#if STORE_PREVIEW
        support.Child("store", T("체험과 구매", "Trial and purchase")).Add(StoreCard());
#endif

        // ----- All shortcuts -----
        var shortcuts = Add("shortcuts", T("단축키", "Shortcuts"));
        var keys = shortcuts.Child("keys", T("단축키 모아보기", "All shortcuts"));
        keys.Add(new Card { Lines = [T("목록에서 바꿀 단축키를 누르세요. [[+]]로 같은 기능에 키를 하나 더 지정할 수 있습니다.", "Click a viewer key below to change it. [[+]] adds a second key.")],
            Buttons = [(T("단축키 바꾸기", "Change shortcuts"), () => Go("advanced", null))] });
        keys.Add(new Card { Title = T("어디서나", "Anywhere"), Keys = [K(T("설정 및 설명 열기 (앨범창, 뷰어창, 움짤 만들기에서)", "Open Settings & Guide (in the album window, the viewer and Make a GIF)"), "F1"), K(T("전체 화면", "Full screen"), "F11")] });
        keys.Add(new Card { Title = T("설정 및 설명 창", "The Settings & Guide window"), Keys = [K(T("설정 찾기", "Find a setting"), "Ctrl+", "F"),
            K(T("찾기 칸을 비우고 보던 곳으로 (찾는 중이 아니면 창 닫기)", "Empty the search box and go back (not searching: close the window)"), "Esc")] });
        keys.Add(new Card { Title = T("파일 둘러보기", "Browsing files"), Keys = [
            K(T("이동", "Move"), "←", "→", "↑", "↓"), K(T("뷰어창으로 열기", "Open in the viewer"), "Enter"), K(T("이름 바꾸기", "Rename"), "F2"), K(T("휴지통으로 보내기", "Move to the Recycle Bin"), "Delete"),
            K(T("모두 선택", "Select all"), "Ctrl+", "A"), K(T("파일 복사 / 잘라내기 / 붙여넣기", "Copy / cut / paste files"), "Ctrl+", "C", "X", "V"), K(T("방금 옮긴 것 되돌리기", "Undo the last move"), "Ctrl+", "Z"), K(T("선택 해제", "Clear selection"), "Esc"),
            K(T("폴더 고르기", "Choose a folder"), "Ctrl+", "O"), K(T("새 창", "New window"), "Ctrl+", "N"), K(T("이름 검색", "Search names"), "Ctrl+", "F"), K(T("뒤로 / 앞으로", "Back / forward"), "Alt+", "←", "→"), K(T("위 폴더로", "Up to the folder above"), "Alt+", "↑"),
            K(T("주소창에 경로 입력 (F4, Alt+D도)", "Type a path in the address bar (also F4, Alt+D)"), "Ctrl+", "L"),
            K(T("뒤로", "Back"), "Backspace"), K(T("비슷한 사진에서 뷰어창으로 보기", "Open in the viewer in similar photos"), "Space"), K(T("썸네일 보정 복사 / 붙여넣기", "Copy / paste a thumbnail's adjustments"), "Shift+", "C", "V"),
            K(T("동영상 이어 붙이기", "Join the videos"), "J"), K(T("잘 안 되는 것 알리기", "Report something that isn't working"), "B"), K(T("폴더 트리", "Folder tree"), "Ctrl+", "T"), K(T("새로 고침", "Refresh"), "F5"),
            K(T("특정폴더만 모아 보기: 트리의 폴더 더하기·빼기", "View only certain folders together: add or take out a folder in the tree"), "Ctrl+", T("클릭", "Click"))] });
        keys.Add(new Part(on => KeysFound(Commands.Viewer.ToList(), on),
            () => [T("뷰어창 키", "Viewer keys")]));
        keys.Add(new Card { Title = T("썸네일 및 새 파일 만들기", "Making thumbnails & new files"), Keys = [
            K(T("틀 크기 바꾸기 / 원래대로", "Change the frame's size / back to normal"), "Num +", "Num −", "Num 5"), K(T("틀 옮기기 / 가운데로", "Move the frame / to the middle"), "Ctrl+", "Num 4", "6", "8", "2", "5"),
            Bound(T("왼쪽 / 오른쪽으로 회전", "Turn left / right"), Commands.TurnLeft, Commands.TurnRight), Bound(T("오른쪽으로 90도 돌리기", "Turn a quarter to the right"), Commands.Turn90), K(T("방금 한 것 되돌리기", "Undo the last change"), "Ctrl+", "Z"),
            Bound(T("이전 / 다음 장면", "Previous / next scene"), Commands.SceneBack, Commands.SceneForward), Bound(T("건너뛰기", "Skip"), Commands.Back, Commands.Forward),
            Bound(T("어둡게 / 밝게", "Darker / brighter"), Commands.Darker, Commands.Brighter), Bound(T("대비 / 채도 / 색 온도", "Contrast / saturation / color temperature"), Commands.ContrastDown, Commands.ContrastUp, Commands.SaturationDown, Commands.SaturationUp, Commands.Cooler, Commands.Warmer), Bound(T("밝기 종류", "Brightness type"), Commands.BrightnessStyle),
            K(T("썸네일 저장", "Save the thumbnail"), "/"), K(T("전체 화면", "Full screen"), "Enter"), K(T("저장하지 않고 되돌리기", "Give up and put back"), "Esc")] });
        keys.Add(new Card { Title = T("움짤 만들기", "Making a GIF"), Keys = [
            K(T("마지막에 잡은 손잡이를 한 장면씩 옮기기", "Move the handle you last held one scene at a time"), "←", "→"), K(T("1초씩 옮기기", "One second at a time"), "Shift+", "←", "→"), Bound(T("멈춘 채 한 장면씩 보기", "Look one scene at a time, paused"), Commands.SceneBack, Commands.SceneForward), K(T("보는 장면을 시작으로 / 끝으로", "Start / end at the scene you see"), "[", "]"),
            Bound(T("원래 속도 / 0.1배 느리게 / 0.1배 빠르게 / 2배", "Original speed / 0.1× slower / 0.1× faster / 2×"), Commands.SpeedReset, Commands.Slower, Commands.Faster, Commands.Double), K(T("미리보기 일시정지 / 재생", "Pause / play the preview"), "Space"),
            Bound(T("어둡게 / 밝게", "Darker / brighter"), Commands.Darker, Commands.Brighter), Bound(T("대비 / 채도 / 색 온도", "Contrast / saturation / color temperature"), Commands.ContrastDown, Commands.ContrastUp, Commands.SaturationDown, Commands.SaturationUp, Commands.Cooler, Commands.Warmer), Bound(T("밝기 종류", "Brightness type"), Commands.BrightnessStyle),
            K(T("도움말", "What do these mean?"), "F1"), K(T("만들기", "Make"), "Enter"), K(T("닫기", "Close"), "Esc")] });

        // ----- Changing the large view's keys (drawn by Advanced) -----
        shortcuts.Child("advanced", T("단축키 바꾸기", "Change shortcuts"));

        // ----- Writing to the makers -----
        var feedback = support.Child("feedback", T("원하는 기능 적기", "Write what you want"));
        feedback.Add(new Card { Title = T("원하는 기능 적기", "Write what you want"),
            Lines = [T("왼쪽 폴더 트리 맨 아래 칸에 원하는 기능을 적고 [[보내기]]를 누르면 돼요. 답장을 받고 싶으면 아래 칸에 이메일을 적을 수 있고, 비워도 보내져요.", "At the bottom of the folder tree on the left, write what you want and press [[Send]]. If you'd like a reply by email, you can write your email in the box below; leaving it blank is fine."),
                T("옆의 [[오류기록도 적기]]를 누르면 [[잘 안 되는 것 알리기]]와 같은 오류기록(버전 번호, 이번에 난 오류, 방금 누른 키, 창 상태, 지난번에 갑자기 꺼졌으면 그 기록)이 칸 끝에 적혀요. 다시 누르면 앞에 적은 것이 새것으로 바뀌어요. 파일·폴더 이름과 경로는 찾아서 지우지만 빠진 것이 있을 수 있어요. 칸에 적힌 글만 가니 보내기 전에 읽고 지울 수 있어요.",
                    "[[Add the error log]] beside it writes the same error log as [[Report something that isn't working]] at the end of the box: the version, this run's errors, the keys just pressed, the window's state, and how the app last closed if it closed suddenly. Pressed again, it puts the new log in place of the old one. File and folder names and paths are taken out, but some may be missed. Only the text in the box is sent, so you can read it and delete it before you send."),
                T("보낸 글은 스토어 평점과 상관없이 만든 사람에게 바로 가요.", "What you send goes straight to the makers and has nothing to do with Store ratings."),
                GuideTexts.AiHowBody.Now],
            Buttons = [(GuideTexts.Write.Now, () => { if (FolderWindows.Front is { } folder) { Close(); folder.ShowAiBox(); } })] });
        // (the box for telling the makers what isn't working, and what goes with it.)
        feedback.Add(new Card { Title = T("잘 안 되는 것 알리기", "Report something that isn't working"),
            Lines = [T("키나 버튼이 안 먹는 등 잘 안 되는 것이 있으면 {{B}}를 누르세요. 뷰어창의 [[조작]] 창 맨 아래와 앨범창 빈 곳의 오른쪽 클릭 메뉴에도 [[잘 안 되는 것 알리기]]가 있어요.",
                    "If something isn't working, such as a key or a button that does nothing, press {{B}}. [[Report something that isn't working]] is also at the bottom of the viewer's [[Controls]] window and in the album window's right-click menu on an empty spot."),
                T("실패 알림의 [[알려 주기]]도 같은 상자를 열어요. 앱이 갑자기 꺼졌거나 멈춰서 작업 관리자로 껐다면 다음에 켤 때 이 상자가 한 번 떠요. 앱이 Windows가 ‘응답 없음’이라고 할 만큼(5초) 멈췄다가 풀리면, 한 번 켤 때마다 한 번 알려요.",
                    "[[Report it]] on a notice that says something failed opens the same box. If the app closed suddenly, or froze and was ended in Task Manager, the box comes up once the next time it starts. If the app stops answering as long as Windows waits before it says ‘not responding’ (5 seconds) and then comes back, a notice says so, once each time the app runs."),
                T("한 줄 적고 [[보내기]]를 누르면 돼요. 답장을 받고 싶으면 이메일 칸에 주소를 적을 수 있고, 비워도 보내져요. 함께 가는 것은 앱의 버전, 오류의 종류와 오류가 난 코드 위치, 경로와 이름을 지운 오류 내용, 방금 누른 키와 버튼의 명령 이름, 창 상태(전체 화면인지, 어느 칸이 열렸는지)예요. 보내기 전에 상자에 그대로 보이고, 체크를 끄면 적은 글만 가요.",
                    "Write a line and press [[Send]]. If you'd like a reply by email, you can write your email in the email box; leaving it blank is fine. What goes with it: the app's version, the kind of error and where in the program's code it was, the error's text with paths and names taken out, the names of the commands of the keys and buttons just pressed, and the window's state (full screen or not, which panes are open). It shows in the box as it will go; untick it and only what you wrote goes."),
                T("파일·폴더 이름, 경로, 드라이브 이름, 태그, 컴퓨터와 사용자 이름은 앱이 찾아서 지운 뒤 상자에 보여 줘요. 빠진 것이 있을 수 있으니 보내기 전에 읽어 봐 주세요.",
                    "File and folder names, paths, drive names, tags, and the computer's and the user's names are found and taken out before the box shows the details. Some may be missed, so read them before you send."),
                GuideTexts.AiHowBody.Now] });

        // ----- Help -----
        var help = support.Child("help", T("문제가 생겼을 때", "If something goes wrong"));
        help.Add(new Card { Title = T("영상이 끊겨요", "Videos stutter"), Lines = [
            T("[[뷰어창]]에서 ‘4K 영상의 렉을 줄일까요?’가 켜져 있는지 봐 주세요.", "See that ‘Reduce lag for 4K videos?’ in [[Viewer]] is on.")] });
        help.Add(new Card { Title = T("자동으로 설정된 썸네일이 이상해요", "An automatic thumbnail looks wrong"), Lines = [T("{{F5}}를 누르면 폴더를 다시 읽어요.", "Press {{F5}} to read the folder again.")] });
        help.Add(new Card { Title = T("글씨가 잘 안 보여요", "Text is hard to read"), Lines = [
            T("[[화면·언어]]에서 글자·버튼 크기나 밝게·어둡게를 바꿔 보세요.", "Try changing the size of text and buttons, or light and dark, in [[Screen, language]].")] });
        help.Add(new Card { Title = T("무슨 일이 있었는지 알고 싶어요", "What happened?"), Lines = [
            T("기록 폴더의 errors.txt에 적혀 있어요. 이 파일은 이 컴퓨터에만 있고 어디로도 보내지 않아요.", "It is written in errors.txt in the records folder. It stays on this computer and is sent nowhere.")],
            Buttons = [(GuideTexts.OpenRecords.Now, () => { if (AppState.Paths is { } paths) _ = AlbumPlayer.Windows.Feedback.Open(paths.Root, folder: true); })] });

        // ----- Optional external AI connection (right before Math so Math stays last) -----
        // (Making and translating subtitles is a chapter of its own, apart from the general AI.)
        var subtitles = Add("subtitles", AiConnectTexts.SubChapter.Now);
        AddAi(Add("ai", AiConnectTexts.Chapter.Now), subtitles);

        // ----- Formulas (every formula used in the app, gathered near the end of the tree) -----
        AddMath(Add("math", T("계산식", "Formulas")));

        // ----- Security information (at the very bottom after Math, with 2 sub-items: Drive locking & File locking) -----
        var security = Add("security", T("보안 관련 정보", "Security information"));

        var driveLock = security.Child("bitlocker", T("하드 잠그기", "Locking drives"));
        driveLock.Add(new Card {
            Title = T("1. 하드를 잠그면 뭐가 달라져요?", "1. What changes when you lock a drive?"),
            Lines = [
                T("안 잠근 하드를 다른 컴퓨터에 꽂으면 사진과 영상이 그냥 열려요. Windows 로그인 비밀번호는 하드를 빼 가는 것까지 막지 못해요.",
                    "Anyone who plugs an unlocked drive into another PC can open your photos and videos right away. Your Windows sign-in password does not protect a drive taken out of the PC."),
                T("외장하드를 암호로 잠가 두면 암호를 아는 사람만 열 수 있어요. 다만 암호를 걸어도 컴퓨터가 켜져 있고 잠금이 풀려 있는 동안이나 하드 고장 자체는 막아 주지 못해요.",
                    "When you lock an external drive with encryption, only someone who knows the password can open it. Note that encryption does not protect against drive failure or access while the PC is unlocked."),
                T("앨범 플레이어에는 비밀번호를 입력하거나 저장하는 곳이 없어요. 잠그기와 잠금 해제는 모두 암호화 프로그램이나 Windows 창에서 직접 해요.",
                    "Album Player has no password box and never stores passwords. Locking and unlocking are done directly in the encryption tool or Windows."),
            ],
            Picture = BitLockerCompareDiagram,
        });
        driveLock.Add(new Card {
            Title = T("2. VeraCrypt로 외장하드 잠그기 (Windows Home·Pro 모두 무료)", "2. Locking an external drive with VeraCrypt (free on Windows Home & Pro)"),
            Lines = [
                T("Windows 판(Home·Pro)에 상관없이 누구나 무료로 쓸 수 있는 오픈소스 암호화 프로그램이에요. Windows뿐 아니라 Mac과 Linux에서도 열려요.",
                    "A free, open-source encryption tool that works on every Windows edition (Home and Pro) as well as Mac and Linux."),
                T("외장하드 전체나 파티션을 암호화할 수도 있고, 원하는 크기만큼 암호화 파일(컨테이너)을 만들어 필요할 때만 가상 드라이브처럼 열어 쓸 수도 있어요.",
                    "You can encrypt an entire external drive or partition, or create an encrypted container file of any size and mount it as a virtual drive when needed."),
                T("주의: 암호화는 백업이 아니며 암호를 잊으면 복구할 수 없어요. 중요한 파일은 먼저 다른 곳에 백업해 두고, 암호는 안전한 곳에 따로 보관하세요.",
                    "Note: Encryption is not a backup and forgotten passwords cannot be recovered. Back up important files elsewhere first and keep your password somewhere safe."),
            ],
            Buttons = [(T("VeraCrypt 공식 사이트 열기", "Open VeraCrypt official site"), () => _ = AlbumPlayer.Windows.Feedback.Open("https://www.veracrypt.fr/"))],
        });
        bool isHome = AlbumPlayer.Windows.BitLocker.IsHomeEdition();
        if (isHome) {
            driveLock.Add(new Card {
                Title = T("3. Windows Pro를 쓰고 있다면 — BitLocker (기본 내장)", "3. If you use Windows Pro — BitLocker (built-in)"),
                Lines = [
                    T("지금 쓰는 컴퓨터는 Windows Home 판이라 외장하드 BitLocker를 쓸 수 없어요. 위 2번 VeraCrypt를 이용해 주세요.",
                        "This PC is running Windows Home, so BitLocker cannot be turned on for external drives. Please use VeraCrypt in section 2 above."),
                    T("다만 Windows Pro 컴퓨터에서 이미 BitLocker로 잠근 외장하드를 꽂아 암호로 풀어 쓰는 것은 가능해요. 잠긴 하드를 열면 [[Windows 잠금 해제 창 열기]] 버튼이 나오고, 잠금을 푼 뒤 {{F5}}를 누르면 파일이 바로 보여요.",
                        "You can still unlock a drive that was already locked on a Windows Pro PC. Opening it shows an [[Open Windows unlock window]] button—unlock it in Windows, then press {{F5}} here."),
                ],
            });
        } else {
            driveLock.Add(new Card {
                Title = T("3. Windows Pro를 쓰고 있다면 — BitLocker (기본 내장)", "3. If you use Windows Pro — BitLocker (built-in)"),
                Lines = [
                    T("Windows Pro에는 외장하드나 USB를 바로 잠그는 BitLocker 기능이 기본으로 들어 있어요. 아래 버튼을 누르면 Windows 제어판의 BitLocker 관리 창이 열려요.",
                        "Windows Pro includes built-in BitLocker to lock external drives and USB drives directly. The button below opens Windows' BitLocker management window."),
                    T("잠긴 하드를 앨범 플레이어에서 열면 [[Windows 잠금 해제 창 열기]] 버튼이 나와요. Windows 창에서 암호를 넣어 잠금을 푼 뒤 {{F5}}를 누르면 파일이 바로 보여요.",
                        "When you open a locked drive in Album Player, an [[Open Windows unlock window]] button appears. Unlock it in Windows, then press {{F5}} here to see your files."),
                    T("알아 둘 것: BitLocker로 잠근 하드는 Mac이나 TV 등 Windows가 아닌 기기에서는 바로 열리지 않을 수 있고, 읽고 쓰는 속도가 조금 느려질 수 있어요.",
                        "Good to know: A BitLocker drive may not open directly on non-Windows devices such as Macs or TVs, and read/write speed can be slightly slower."),
                ],
                Steps = [
                    T("켜기 전 확인 1 — 백업: 잠그는 도중 하드가 고장 나면 파일을 살리기 어려우니 중요한 파일은 먼저 다른 곳에 복사해 두세요.",
                        "Before turning on 1 — Backup: Copy important files elsewhere first; BitLocker is not a backup."),
                    T("켜기 전 확인 2 — 48자리 복구 키: 암호를 잊었을 때 쓰는 유일한 열쇠예요. 종이와 다른 안전한 곳 등 두 군데 이상에 보관하세요(이 하드 안이나 노트북 가방 제외).",
                        "Before turning on 2 — 48-digit recovery key: The only way back if you forget your password. Keep it in at least two safe places (not on the drive itself or in its laptop bag)."),
                    T("켜기 전 확인 3 — 중간 분리 금지: 용량이 크면 오래 걸려요. 중간에 뽑으면 파일이 망가질 수 있으니, 빼야 하면 먼저 Windows BitLocker 관리에서 일시 중지해 주세요.",
                        "Before turning on 3 — Do not unplug mid-way: Large drives take time. Pause encryption in Windows first if you must unplug it."),
                    T("아래 [[BitLocker 관리 열기]] → 잠글 하드 옆의 [[BitLocker 켜기]]를 눌러 암호와 복구 키를 설정해요(파일이 이미 있으면 [[전체 드라이브 암호화]] 권장).",
                        "Click [[Open BitLocker management]] below → [[Turn on BitLocker]] next to your drive (for drives that already have files, [[Encrypt entire drive]] is recommended)."),
                ],
                Picture = BitLockerStepsDiagram,
                Buttons = [(T("BitLocker 관리 열기", "Open BitLocker management"), () => _ = Task.Run(AlbumPlayer.Windows.BitLocker.OpenManageWindow))],
            });
        }

        var fileLock = security.Child("filelock", T("파일 잠그기", "Locking files"));
        fileLock.Add(new Card {
            Title = T("클라우드에 올리기 전에 파일을 잠그는 이유", "Why encrypt files before uploading to the cloud"),
            Lines = [
                T("Google Drive, OneDrive 같은 일반 클라우드에 사진이나 영상을 암호화하지 않고 그대로 올리면, 서비스 정책 점검 과정에서 파일이 확인되거나 다른 사람이 계정에 들어왔을 때 원본 파일이 그대로 보일 수 있어요.",
                    "If you upload unencrypted photos or videos directly to cloud services like Google Drive or OneDrive, the files may be reviewed during policy checks or seen as-is if someone else gets into the account."),
                T("올리기 전에 내 컴퓨터에서 미리 암호화해 두면 암호화된 파일만 올라가므로 비밀번호를 아는 본인만 내용을 열어 볼 수 있어요.",
                    "Encrypting files on your own computer before uploading means only encrypted data reaches the cloud, so only someone with the password can open them."),
                T("앨범 플레이어에는 비밀번호를 입력하거나 파일을 암호화하는 기능이 없어요. 아래의 무료 오픈소스 도구를 사용해 내 컴퓨터에서 직접 암호화한 뒤 올리는 방법을 안내해요.",
                    "Album Player has no password box and does not encrypt files itself. Below are well-known free open-source tools you can use on your computer before uploading."),
            ],
        });
        fileLock.Add(new Card {
            Title = T("방법 1. Cryptomator (클라우드 폴더용 무료 오픈소스)", "Method 1. Cryptomator (free open-source for cloud folders)"),
            Lines = [
                T("Google Drive, OneDrive, Dropbox 같은 클라우드 동기화 폴더 안에 암호화 폴더(볼트)를 만들어 쓰는 무료 오픈소스 도구예요.",
                    "A free open-source tool that creates an encrypted vault inside your Google Drive, OneDrive, or Dropbox sync folder."),
                T("내 컴퓨터에서 비밀번호로 볼트를 열면 일반 드라이브(예: Z:)처럼 나타나 파일을 평소대로 넣고 뺄 수 있고, 클라우드에는 파일 이름과 내용이 모두 암호화된 상태로 올라가요.",
                    "When you unlock the vault on your PC, it appears as a normal drive (such as Z:) so you can add or view files as usual while only encrypted names and data sync to the cloud."),
                T("파일을 자주 넣고 빼거나 여러 기기에서 함께 쓸 때 편해요.",
                    "Handy when you frequently add or organize files and use them across devices."),
            ],
            Buttons = [(T("Cryptomator 공식 사이트 열기", "Open Cryptomator official site"), () => _ = AlbumPlayer.Windows.Feedback.Open("https://cryptomator.org/"))],
        });
        fileLock.Add(new Card {
            Title = T("방법 2. VeraCrypt (암호화 컨테이너 파일)", "Method 2. VeraCrypt (encrypted container file)"),
            Lines = [
                T("정한 크기의 암호화 파일(컨테이너) 하나를 만들어 그 안에 사진과 영상을 모아 두고, 필요할 때만 가상 드라이브로 열어 쓰는 무료 오픈소스 도구예요.",
                    "A free open-source tool that creates a single encrypted container file of a chosen size and mounts it as a virtual drive when needed."),
                T("외장하드나 PC에 보관할 때뿐 아니라, 컨테이너 파일 자체를 클라우드에 백업해 두는 용도로도 쓸 수 있어요.",
                    "Useful both for local or external drive storage and for backing up the encrypted container file to cloud storage."),
            ],
            Buttons = [(T("VeraCrypt 공식 사이트 열기", "Open VeraCrypt official site"), () => _ = AlbumPlayer.Windows.Feedback.Open("https://www.veracrypt.fr/"))],
        });
        fileLock.Add(new Card {
            Title = T("방법 3. 7-Zip AES-256 암호 압축 (간단한 보관용)", "Method 3. 7-Zip AES-256 encrypted archive (simple archival)"),
            Lines = [
                T("널리 쓰이는 무료 오픈소스 압축 프로그램 7-Zip으로 폴더를 .7z 파일로 묶으면서 AES-256 암호를 거는 방법이에요.",
                    "Use the free open-source archiver 7-Zip to pack a folder into a .7z file with AES-256 encryption."),
                T("압축 설정에서 암호화 방식을 AES-256으로 두고 ‘파일 이름 암호화’에 체크하면 압축 파일 안의 파일 목록도 암호 없이 보이지 않아요.",
                    "Choose AES-256 as the encryption method and check ‘Encrypt file names’ so even the file list inside the archive stays hidden without the password."),
                T("자주 고치지 않는 보관용 폴더를 클라우드에 올려 두거나 다른 기기로 옮길 때 가볍게 쓰기 좋아요.",
                    "Good for archived folders you rarely edit before uploading to the cloud or moving to another device."),
            ],
            Buttons = [(T("7-Zip 공식 사이트 열기", "Open 7-Zip official site"), () => _ = AlbumPlayer.Windows.Feedback.Open("https://www.7-zip.org/"))],
        });
        fileLock.Add(new Card {
            Title = T("알아 둘 것", "Things to keep in mind"),
            Lines = [
                T("어떤 도구를 쓰든 비밀번호를 잊으면 파일을 되살릴 수 없어요. 비밀번호는 종이나 비밀번호 관리자 등 안전한 곳에 따로 보관해 두세요.",
                    "With any encryption tool, forgotten passwords cannot be recovered. Keep your password written down or stored in a password manager."),
                T("앨범 플레이어는 암호화된 파일을 직접 열지 않아요. 도구를 통해 암호를 푼 뒤 일반 폴더나 가상 드라이브로 열었을 때 평소처럼 볼 수 있어요.",
                    "Album Player does not open encrypted files directly. Unlock them with your tool first, then browse the unlocked folder or virtual drive as usual."),
            ],
        });

        var hide = AppSettings.ShowHideThumbnail;
        var hideMenu = OnOff(hide, hide.Title.Now, new Choice(Texts.On.Now), new Choice(Texts.Off.Now), offFirst: true);
        hideMenu.Lines = [hide.Description!.Now];
        tidy.Add(hideMenu);

        // Keep dependent controls beside their prerequisite when both are optional.
        browseLayout.Details(resumeCount, recentCount, deep);
        browseSpeed.Details(cache, leadScroll, wakeSecs);
        queueMake.Details(rest);
        queueCool.Details(coolTau);
        uncovered.Details(helpers, recheck);
        makeFrame.Details(snap, frameWheel, pin);
        makeMotion.Details(plainMove, clip);
        saveCut.More(soundEven, soundTarget, soundQuiet, quietStrength, burn);
        saveShow.Details(oldCovers);
        video.Details(scene);
        gifQuality.Details(work);
        gifQueue.Details(step, tall);
        largeBasic.Details(gifUnder, turnToo, zoomToo, turn, viewWheel);
        largeColor.Details(cycle);
        largeSub.Details(subExplorerFont, subExplorerFollow, soundMost);
        largeCache.Details(pausedSecs, previewSize);
        share.Details(shareLimit);
        tidy.More(hideMenu);
        autoSection.More(autoCard, autoCount, autoShape);
        screen.Details(firstTips);

        support.Children.Reverse();
        foreach (var section in list.SelectMany(group => group.IsGroup ? group.Children : [group])) {
            section.FinishDetails();
            section.FinishMore();
            section.FinishMain();
        }
        string[] order = ["start", "all", "general", "shortcuts", "browse", "tidy", "large", "playback",
            "subtitles", "editor", "gif", "save", "share", "queue", "ai", "backup", "security", "support", "math"];
        return list.OrderBy(s => Array.IndexOf(order, s.Id)).ToList();
    }

    static Shortcut[] LargeKeys() => [
        K(T("이전 파일 / 다음 파일", "Previous / next file"), "K", "L"), K(T("재생 / 일시정지", "Play or pause"), "Space"),
        Bound(T("뒤로 / 앞으로 건너뛰기", "Skip back / forward"), Commands.Back, Commands.Forward), K(T("30초 뒤로 / 앞으로", "30 seconds back / forward"), "Ctrl+", "←", "→"),
        K(T("1분 뒤로 / 앞으로", "1 minute back / forward"), "Shift+", "←", "→"), K(T("5분 뒤로 / 앞으로", "5 minutes back / forward"), "Ctrl+", "Alt+", "←", "→"), Bound(T("한 장면 뒤로 / 앞으로", "One scene back / forward"), Commands.SceneBack, Commands.SceneForward),
        K(T("보정 모두 원래대로(한 번 더: 되돌리기) / 어둡게 / 밝게", "All adjustments back to normal (again: undo) / darker / brighter"), "Q", "W", "E"),
        K(T("대비 낮게 / 높게", "Contrast down / up"), "R", "T"), K(T("채도 낮게 / 높게", "Saturation down / up"), "Y", "U"), K(T("색 온도 차갑게 / 따뜻하게", "Color temperature cooler / warmer"), "I", "O"),
        K(T("선명하게 켜기 / 끄기", "Sharpen on / off"), "Ctrl+", "R"), K(T("이 장면 기준 자동 보정 (한 번 더: 되돌리기)", "Auto adjust from this scene (again: undo)"), "="), K(T("지금 화면의 보정 복사", "Copy the adjustments on screen"), "Shift+", "C"), Bound(T("밝기 종류", "Brightness type"), Commands.BrightnessStyle), K(T("밝기 식 열기 / 닫기", "Brightness formula: open / close"), "5"),
        Bound(T("원래 속도 / 느리게 / 빠르게 / 2배", "Original speed / slower / faster / 2×"), Commands.SpeedReset, Commands.Slower, Commands.Faster, Commands.Double),
        Bound(T("왼쪽 / 오른쪽으로 회전", "Turn left / right"), Commands.TurnLeft, Commands.TurnRight), Bound(T("오른쪽으로 90도 돌리기", "Turn a quarter to the right"), Commands.Turn90), K(T("선을 그어 기울기 맞추기", "Draw a line to level"), "G"),
        K(T("확대 / 축소 / 원래대로", "Zoom in / out / normal"), "Num +", "Num −", "Num 5"), K(T("화면 옮기기", "Move the picture"), "Ctrl+", "Num 4", "6", "8", "2"), K(T("화면 가운데로", "Picture back to the middle"), "Ctrl+", "Num 5"),
        K(T("볼륨", "Volume"), "↑", "↓"), K(T("소리 끄기 / 켜기", "Sound off / on"), "M"), K(T("목소리 또렷하게 켜기 / 끄기", "Clear voice on / off"), "N"),
        K(T("소리 싱크 0.1초 빠르게 / 느리게 / 원래대로", "Sound timing 0.1 s earlier / later / normal"), "Shift+", ",", ".", "/"),
        K(T("지금 장면을 jpg로 새로 저장", "Save this scene as a new JPG"), ","), K(T("썸네일 만들기", "Make a thumbnail"), "."), K(T("지금 화면 썸네일로 설정", "Set what shows as the thumbnail"), "/"),
        K(T("구간: 시작 → 끝(바로 반복) → 지우기", "Part: start → end (repeats) → clear"), "'"), K(T("구간을 움짤로 새로 저장 (백그라운드에서)", "Save the part as a new GIF (in the background)"), ";"), K(T("움짤 만들기", "Make a GIF"), "["), K(T("이 구간만 새 파일로", "Keep only this part as a new file"), "]"),
        K(T("이 구간 버리기", "Throw this part away"), "\\"), K(T("원본 자르기", "Crop original"), "P"), K(T("잘 안 되는 것 알리기", "Report something that isn't working"), "B"),
        K(T("파일 정보 보기 / 숨기기", "Show / hide the file information"), "Tab"), K(T("항상 위", "Always on top"), "Ctrl+", "T"),
        K(T("원본 파일을 휴지통으로 보내기", "Move the original file to the Recycle Bin"), "Delete"), K(T("오른쪽 클릭 메뉴 열기", "Open the right-click menu"), T("오른쪽 클릭", "Right-click")),
        K(T("전체 화면", "Full screen"), "Enter", "F11"), K(T("닫기", "Close"), "Esc", "F4")];
}
