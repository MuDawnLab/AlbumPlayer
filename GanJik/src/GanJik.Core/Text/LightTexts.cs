namespace GanJik.Core;

/// <summary>The words of changing the brightness rule's numbers: the options' chapter "Large view" and the column at
/// the right of the large view. Written again in 192: what each type does and when to use it, 'default' for what was
/// 'the first numbers', no AI's name, results before how they are worked out.</summary>
public static class LightTexts {
    public static readonly LocalText Open = new("밝기 식 직접 고치기", "Change the brightness formula yourself");
    public static readonly LocalText Title = new("밝기 식", "Brightness formula");
    public static readonly LocalText OpenTip = new("밝기를 바꾸는 식과 그 안의 숫자를 보고, 숫자를 직접 바꿔요.", "Shows the formula that changes the brightness, with its numbers to change yourself.");
    // (the four lines that stood at the top are this one line at the bottom.)
    public static readonly LocalText Letters = new("x는 원래 밝기, y는 바뀐 밝기예요(0이 검은색, 1이 흰색). k는 밝기 숫자를 100으로 나눈 값이에요(+100이면 1, −100이면 −1).",
        "x is the brightness before and y after (0 black, 1 white). k is the brightness number divided by 100 (+100 is 1, −100 is −1).");
    public static readonly LocalText Kind = new("밝기 종류", "Brightness type");

    // What each type changes and when it helps (from the curves worked out at +50 and +100): under the types in the
    // column, and in the settings' card of the brightness.
    public static readonly LocalText AboutSoft = new("크게 밝혀요. 검은색도 살짝 뜨고, 많이 올리면 밝은 곳이 하얗게 날아가요. 어둡게 찍힌 사진이나 영상을 한 번에 환하게 볼 때 좋아요.",
        "Brightens a lot. Black lifts a little too, and pushed far, the bright parts wash out to white. Good for seeing a dark photo or video brightly at once.");
    public static readonly LocalText AboutDark = new("어두운 곳이 가장 잘 보이게 올리고, 밝은 곳은 거의 그대로 둬요. 밤 장면이나 그늘 속을 들여다볼 때 좋아요.",
        "Lifts the dark parts so they show best, and leaves the bright parts nearly as they are. Good for looking into night scenes and shade.");
    public static readonly LocalText AboutSheet = new("흰 막을 씌운 것처럼 화면 전체가 떠서 검은색도 회색이 돼요. 상한이 있어서 +100이어도 화면이 통째로 하얘지지 않아요. 어둡게 하면 흰색까지 다 같이 어두워져요. 일부러 뽀얀 느낌을 낼 때, 어둡게 해서 화면을 통째로 덜 눈부시게 할 때 좋아요.",
        "Everything lifts as if under a white veil, so black turns gray. A cap keeps +100 from turning the screen all white. Darker dims everything alike, white too. Good for a milky look on purpose, or darker for a whole screen that glares less.");
    public static readonly LocalText AboutClean = new("검은색과 흰색은 그대로 두고 그 사이를 밝혀요. 그래서 밝은 곳이 하얗게 날아가지 않아요. 또렷함은 지키면서 밝게 할 때 좋아요.",
        "Keeps black and white where they are and brightens what lies between, so the bright parts don't wash out. Good for brightening while keeping things crisp.");
    public static readonly LocalText AboutEven = new("중간 밝기를 주로 올리고 검은색 가까이는 조금만 올려서 그림자와 깊이가 남아요. 분위기는 그대로 두고 밝게 할 때 좋아요.",
        "Lifts the dark parts the least, so shadows and depth stay. Good for brightening while keeping the mood.");

    public static LocalText About(LightStyle style) => style switch {
        LightStyle.Dark => AboutDark, LightStyle.Sheet => AboutSheet, LightStyle.Clean => AboutClean, LightStyle.Even => AboutEven, _ => AboutSoft,
    };

    public static readonly LocalText Brighter = new("밝게 할 때", "Brighter");
    public static readonly LocalText Darker = new("어둡게 할 때", "Darker");
    public static readonly LocalText DarkDarker = new("어둡게 할 때는 바꿀 숫자가 없어요.", "Darker has no number to change.");
    // Milky: its formulas are drawn too, to compare.
    public static readonly LocalText SheetNone = new("이 종류에는 바꿀 숫자가 없어요.", "This type has no numbers to change.");
    // Clean and Even: one formula both ways.
    public static readonly LocalText BothWays = new("밝게 할 때와 어둡게 할 때", "Brighter and darker");
    public static readonly LocalText CleanWhat = new("+50으로 밝혔다가 −50으로 어둡게 하면 정확히 원래대로 돌아와요. 검은색과 흰색은 그대로예요.",
        "Brighten by +50 and darken by −50 and it is exactly as before. Black and white stay as they are.");
    // Even: what it gives first, then what L is.
    public static readonly LocalText EvenWhat = new("사람 눈이 느끼는 밝기로 계산해요. 그래서 어두운 곳과 밝은 곳은 조금, 중간은 가장 많이 바뀌고, 검은색과 흰색은 그대로예요.",
        "It works in the brightness the eye feels, so the dark and the bright parts change a little and the middle the most. Black and white stay.");
    public static readonly LocalText EndsWhat = new("사람 눈이 느끼는 밝기를 어디에나 같은 만큼 더해요. 그래서 밝게 하면 검은색도 뜨고, 어둡게 하면 흰색도 흐려져요.",
        "The same amount of the brightness the eye feels is added everywhere, so brighter lifts black too and darker dims white too.");
    public static readonly LocalText EvenL = new("L이 사람 눈이 느끼는 밝기(L*)예요. 0이 검은색, 100이 흰색이에요. x를 L로 바꿔서 옮긴 다음 다시 y로 돌려요.",
        "L is the brightness the eye feels (L*), 0 black and 100 white. x is turned into L, moved, and turned back into y.");
    public static readonly LocalText Ends = new("검은색·흰색도 같이 바꾸기", "Move black and white too");
    public static readonly LocalText EndsTip = new("켜면 어디에나 같은 만큼 더하는 식으로 바뀌어요. 밝게 하면 검은색도 뜨고(기본값으로 +100이면 검은색이 255 중 27), 어둡게 하면 흰색도 흐려져요. 끄면 검은색과 흰색은 그대로예요.",
        "On, the formula adds the same amount everywhere: brighter lifts black too (with the default, black is 27 of 255 at +100), and darker dims white too. Off, black and white stay.");
    // Each number's plain name, beside its letter in the formula (135).
    public static readonly LocalText BaseName = new("밝히는 세기", "How strongly it brightens");
    public static readonly LocalText VeilName = new("검은색이 뜨는 정도", "How much black lifts");
    public static readonly LocalText DownName = new("어둡게 하는 세기", "How strongly it darkens");
    public static readonly LocalText DarkName = new("어두운 곳을 밝히는 세기", "How strongly the dark parts come up");
    public static readonly LocalText ToeName = new("검은색 근처를 덜 올리는 정도", "How much less it lifts near black");
    public static readonly LocalText MidName = new("+100일 때 중간 회색의 밝기", "Middle gray at +100");
    public static readonly LocalText StrengthName = new("바뀌는 세기", "How strongly it changes");
    public static readonly LocalText StepName = new("+100일 때 더하는 L", "L added at +100");
    public static readonly LocalText SheetCapName = new("상한", "Cap");
    // What each number does (its tip).
    public static readonly LocalText BaseSays = new("키우면 더 많이 밝아져요. 대신 밝은 곳끼리 차이가 줄어서 하얗게 날아가기 쉬워요.",
        "Bigger: it brightens more, but the bright parts come closer together and wash out to white sooner.");
    public static readonly LocalText VeilSays = new("키우면 검은색이 더 떠서 화면이 뿌예져요. 기본값 0.04면 +100에서 검은색이 255 중 10이에요.",
        "Bigger: black lifts more and the screen gets hazier. At the default 0.04, black is 10 of 255 at +100.");
    public static readonly LocalText DownSays = new("키우면 더 많이 어두워져요. 검은색과 흰색은 그대로예요.", "Bigger: it darkens more. Black and white stay as they are.");
    public static readonly LocalText DarkSays = new("키우면 어두운 곳이 더 많이 올라와요.", "Bigger: the dark parts come up more.");
    public static readonly LocalText ToeSays = new("키우면 검은색 바로 위가 덜 올라와서, 영상의 어두운 곳에 생기는 네모난 얼룩이 덜 보여요. 대신 조금 덜 밝아져요.",
        "Bigger: what lies just above black comes up less, so the blocks a video leaves in its dark parts show less. It gets a little less bright, though.");
    public static readonly LocalText MidSays = new("중간 회색(0.5)이 +100에서 이 밝기가 되고, −100에서는 1에서 이 숫자를 뺀 밝기가 돼요. 키우면 더 많이 바뀌어요.",
        "Middle gray (0.5) becomes this at +100, and 1 minus this at −100. Bigger: it changes more.");
    public static readonly LocalText StrengthSays = new("키우면 더 많이 바뀌어요. 0이면 그대로예요.", "Bigger: it changes more. At 0 nothing changes.");
    public static readonly LocalText StepSays = new("키우면 더 많이 바뀌어요. 너무 크면 밝게 할 때 밝은 곳이 하얗게 날아가고, 어둡게 할 때 어두운 곳이 검게 뭉개져요.",
        "Bigger: it changes more. Too big, and brighter washes the bright parts out to white while darker sinks the dark parts into black.");
    public static readonly LocalText SheetCapSays = new("+100일 때 검은색이 올라가는 상한이에요. 어둡게(−100)에도 같은 상한을 써서 화면이 통째로 하얘지거나 까매지지 않아요. 기본값 0.5면 +100에서 검은색이 중간 회색(255 중 128)에서 멈춰요.",
        "The cap on how far black lifts at +100, and how far white dims at −100, so the screen never turns all white or all black. At the default 0.5, black stops at middle gray (128 of 255) at +100.");
    // The names of the lines of the graph, under it.
    public static readonly LocalText LineNow = new("지금 밝기", "Now");
    public static readonly LocalText LineEnds = new("+100과 −100", "+100 and −100");
    public static readonly LocalText LineSame = new("그대로 (y = x)", "Unchanged (y = x)");
    public static readonly LocalText LineFirst = new("기본값", "Default");
    public static readonly LocalText BandBefore = new("원래", "Before");
    public static readonly LocalText BandAfter = new("바뀐 뒤", "After");
    public static readonly LocalText Reset = new("기본값으로", "Back to default");
    public static readonly LocalText Undo = new("되돌리기", "Undo");
    public static readonly LocalText ResetTip = new("숫자를 모두 기본값으로 되돌려요. 바로 다시 누르면 전 숫자로 돌아와요.", "Puts every number back to its default. Pressed again right away, the numbers from before come back.");
    public static readonly LocalText ResetNone = new("바꾼 숫자가 없어서 지금이 기본값이에요.", "No number has been changed: these are the defaults.");
    public static readonly LocalText Hold = new("누르는 동안 기본값으로 보기", "Hold to see the default");
    public static readonly LocalText HoldTip = new("누르고 있는 동안 화면을 기본값으로 보여 줘요. 놓으면 바꾼 숫자로 돌아와요. 바꾼 숫자와 기본값을 견줘 볼 때 써요.",
        "While you hold it, the screen shows the defaults; let go and your numbers come back. For comparing your numbers with the defaults.");
    // Why it is dim: holding it would change nothing on the screen.
    public static readonly LocalText HoldZero = new("밝기가 0이라 기본값으로 봐도 화면이 같아요. W나 E로 밝기를 바꿔 보세요.", "The brightness is 0, so the defaults look the same. Change the brightness with W or E first.");
    public static readonly LocalText HoldSheet = new("뽀얗게에는 바꿀 숫자가 없어서 기본값으로 봐도 화면이 같아요.", "Milky has no numbers, so the defaults look the same.");
    public static readonly LocalText HoldSame = new("지금 화면에 쓰이는 숫자가 기본값과 같아서 눌러도 화면이 같아요.", "The numbers the screen uses now are the defaults, so holding it changes nothing.");
    public static readonly LocalText LevelNow = new("지금 밝기 {0:+0;-0;0} · {1}", "Now {0:+0;-0;0} · {1}");
    // While spots are drawn: the chosen spot's (or the next one's), as the [밝기 종류] button.
    public static readonly LocalText LevelSpot = new("고른 곳 밝기 {0:+0;-0;0} · {1}", "This spot {0:+0;-0;0} · {1}");
    public static readonly LocalText LevelZero = new("밝기가 0이라 화면은 그대로예요. W나 E를 눌러 보세요", "The brightness is 0, so the screen stays as it is. Try W or E");
    // Beside the brightness now while the screen has a thumbnail's own numbers; what it means is its tip.
    public static readonly LocalText CoverMark = new("썸네일의 숫자", "From thumbnail");
    public static readonly LocalText CoverNumbers = new("지금 화면은 이 썸네일을 만들 때 저장한 숫자로 보여요({0}). 숫자를 바꾸면 화면도 바꾼 숫자로 바뀌어요.",
        "The screen shows the numbers saved with this thumbnail ({0}). Change a number and the screen takes the new ones.");
    // The underlined words after what W and E say in the corner of the video (135).
    public static readonly LocalText SeeFormula = new("밝기 식 보기", "See the formula");
    public static readonly LocalText BackToCover = new("썸네일로 돌아가기", "Back to the thumbnail");
    public static readonly LocalText Close = new("닫기", "Close");
    public static readonly LocalText NumberTip = new("끌거나, 휠을 굴리거나, 누른 뒤 ←/→로 바꿔요.", "Drag, roll the wheel, or click and use ← →.");
    // Why a number can't go in (the one before stays).
    public static readonly LocalText NotANumber = new("숫자를 넣어 주세요. 전 숫자를 그대로 써요.", "Please type a number. The one before stays.");
    public static readonly LocalText BaseWhy = new("1보다 작으면 밝게 할수록 오히려 어두워져요. 1 이상을 넣어 주세요. 전 숫자를 그대로 써요.",
        "Below 1, brighter would get darker. Please use 1 or more. The one before stays.");
    public static readonly LocalText VeilWhy = new("0부터 1보다 작은 수까지 돼요. 1이면 +100에서 화면이 온통 하얘지고, 0보다 작으면 검은색이 0 아래로 내려가요. 전 숫자를 그대로 써요.",
        "From 0 up to less than 1. At 1 the screen turns all white at +100, and below 0 black goes under 0. The one before stays.");
    public static readonly LocalText DownWhy = new("0부터 1까지 돼요. 1보다 크면 검은색 가까운 곳이 0 아래로 내려가 뒤집히고, 0보다 작으면 어둡게 해도 오히려 밝아져요. 전 숫자를 그대로 써요.",
        "From 0 to 1. Above 1 the parts next to black go under 0 and turn over, and below 0 darker gets brighter. The one before stays.");
    public static readonly LocalText DarkWhy = new("1보다 작으면 밝게 할수록 오히려 어두워져요. 1 이상을 넣어 주세요. 전 숫자를 그대로 써요.",
        "Below 1, brighter would get darker. Please use 1 or more. The one before stays.");
    public static readonly LocalText ToeWhy = new("0보다 큰 수만 돼요. 0이면 검은색 바로 위가 한꺼번에 올라와 얼룩이 커지고, 0보다 작으면 계산이 안 돼요. 전 숫자를 그대로 써요.",
        "Only more than 0. At 0 everything just above black jumps up and the blocks get big, and below 0 it can't be worked out. The one before stays.");
    public static readonly LocalText MidWhy = new("0.5보다 크고 1보다 작은 수만 돼요. 0.5면 밝기가 바뀌지 않고, 1이면 +100에서 화면이 온통 하얘져요. 전 숫자를 그대로 써요.",
        "Only more than 0.5 and less than 1. At 0.5 the brightness doesn't change, and at 1 the screen turns all white at +100. The one before stays.");
    public static readonly LocalText StrengthWhy = new("0부터 1까지 돼요. 1보다 크면 흰색 가까이에서 곡선이 뒤집히고, 0보다 작으면 밝게 해도 오히려 어두워져요. 전 숫자를 그대로 써요.",
        "From 0 to 1. Above 1 the curve turns over near white, and below 0 brighter gets darker. The one before stays.");
    public static readonly LocalText StepWhy = new("0부터 100까지 돼요. L은 0부터 100까지라서 그보다 더해도 뜻이 없고, 0보다 작으면 밝게 해도 오히려 어두워져요. 전 숫자를 그대로 써요.",
        "From 0 to 100. L only goes from 0 to 100, so more means nothing, and below 0 brighter gets darker. The one before stays.");
    public static readonly LocalText SheetCapWhy = new("0보다 크고 1보다 작은 수만 돼요. 1이면 +100에서 화면이 통째로 하얘지고, 0이면 밝기가 바뀌지 않아요. 전 숫자를 그대로 써요.",
        "Only more than 0 and less than 1. At 1 the screen turns all white at +100, and at 0 nothing changes. The one before stays.");
    public static readonly LocalText TooBig = new("숫자가 너무 커서 그래픽 카드가 계산하지 못해요. 전 숫자를 그대로 써요.", "That number is too big for the graphics card to work with. The one before stays.");
}
