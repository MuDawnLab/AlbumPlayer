using static AlbumPlayer.Core.L;

namespace AlbumPlayer.App.Windows;

internal sealed partial class AiHelp {
    void Editing(Topic t) {
        if (t is Topic.Edit or Topic.Video) {
            if (t == Topic.Edit) {
                Header(P("사진   /   내 PC 또는 AI 회사", "Photos   /   PC or provider"),
                    P("작은 사진을 키우거나 흠집을 지우려면", "Enlarge a photo or remove a scratch"),
                    P("먼저 내 PC를 선택해 보세요. 설정에서 필요한 모델을 한 번 내려받으면 사진을 보내지 않고 API 요금 없이 쓸 수 있습니다.",
                      "Try processing on this PC first. Download the model once in settings. Your photos stay here and there are no API charges."));
                Row(P("확대", "Enlarge"), P("실사에는 Real-ESRGAN x4plus를 추천합니다. 얼굴과 글자의 세부 모양이 달라질 수 있으니 확대해서 확인하세요.",
                    "Try Real-ESRGAN x4plus for photos. Zoom in to check faces and lettering for invented details."));
                Row(P("지우기", "Erase"), P("LaMa가 표시한 곳을 주변과 어울리게 채웁니다. 흠집과 가장자리만 칠해 보세요. 선택이 넓으면 무늬가 달라질 수 있습니다.",
                    "LaMa fills a selection using nearby detail. Mark just the scratch and its edges. Wider selections can change patterns."));
                Row(Result, P("미리보기에서 비교한 뒤 새 파일로 저장하면 원본이 남습니다. 원본을 바꾸는 선택은 결과를 확인한 뒤에 사용하세요.",
                    "Compare the preview and save a new file to keep the original. Review before replacing anything."));
                Row(Sent, P("외부 편집을 고르면 사진을 보냅니다. 지울 때는 칠한 위치도 함께 보냅니다.", "External editing sends the photo and, for removal, the marked area."));
            } else {
                Header(P("영상   /   내 PC 또는 AI 회사", "Video   /   PC or provider"),
                    P("영상을 키우거나 글자를 지우려면", "Upscale video or erase lettering"),
                    P("움직임이 있는 구간을 짧게 골라 보세요. 내 PC에서는 파일을 보내지 않고 API 요금 없이 처리하지만 긴 영상은 오래 걸릴 수 있습니다.",
                      "Try a short clip with movement. Local processing avoids uploads and API charges but can take time on long videos."));
                Row(P("확대", "Enlarge"), P("실사는 Real-ESRGAN x4plus로 시작하세요. 선이 뚜렷한 애니메이션에는 realesr-animevideov3로 윤곽을 비교해 보세요.",
                    "Start with Real-ESRGAN x4plus for live action. For animation, compare the outlines with realesr-animevideov3."));
                Row(P("지우기", "Erase"), P("짧은 구간은 LaMa가 주변을 보고 장면마다 채웁니다. 무늬가 깜빡이면 앞뒤 장면으로 배경을 찾는 방법을, 단색 배경이면 가장자리 색으로 채우는 방법을 비교하세요.",
                    "For short clips LaMa fills each frame. If textures flicker, try recovering the background from nearby frames. For flat backgrounds try filling from edges."));
                Row(Sent,P("외부 편집은 선택한 구간의 화면과 소리를 보냅니다. 지울 때는 표시한 위치도 보냅니다.", "External editing sends the clip including its audio and, for removal, the selection."));
                Row(Result, P("원본을 남기고 MP4 파일을 새로 만듭니다.", "A new MP4 keeps the original intact."));
            }
            Settings(P("모델 다운로드와 편집 회사 설정", "Models and editing services"), "ai.media");
            Head(P("외부 서비스로 편집할 때", "Using an external service"));
            if (t == Topic.Edit) {
                More(P("fal.ai   ·   사진 한 장의 요금 계산", "fal.ai   ·   Estimate one edit"),
                    P("대시보드에서 키를 만듭니다. 기본 확대는 fal-ai/esrgan이고 무늬를 더 그려 넣으려면 fal-ai/clarity-upscaler를 비교할 수 있습니다. 기본 지우기는 fal-ai/bria/eraser입니다. 지운 자리의 윤곽이 남으면 fal-ai/object-removal과 비교해 보세요. 실제 단가는 미확인입니다. 각 모델에서 요금과 계산 단위를 확인하세요.",
                      "Create a dashboard key. Start with fal-ai/esrgan or compare fal-ai/clarity-upscaler for new detail. For removal compare fal-ai/bria/eraser with fal-ai/object-removal. Rates are unverified. Check the price and billing unit for each model."),
                    (Keys,"https://fal.ai/dashboard/keys"),("ESRGAN","https://fal.ai/models/fal-ai/esrgan"),("Bria","https://fal.ai/models/fal-ai/bria/eraser"));
                More(P("Replicate   ·   사진 모델 고르기", "Replicate   ·   Photo models"),
                    P("API 토큰을 만들어 키 칸에 저장하세요. 일반 확대는 nightmareai/real-esrgan, 무늬를 새로 그리는 확대는 philz1337x/clarity-upscaler입니다. 지우기의 기본값은 allenhooo/lama입니다. 주변 무늬를 채운 결과를 bria/eraser와 비교할 수 있습니다. 모델별 요금과 사용 가능 여부를 확인하세요.",
                      "Save an API token as your key. Use nightmareai/real-esrgan for general enlargement or philz1337x/clarity-upscaler to add texture. Compare the default allenhooo/lama fill with bria/eraser. Check each model’s availability and cost."),
                    (Keys,"https://replicate.com/account/api-tokens"), (Rates,"https://replicate.com/pricing"));
                More(P("OpenAI와 Google   ·   기본 AI 키로 지우기", "OpenAI and Google   ·   Reuse a key for removal"),
                    P("기본 AI로 연결한 회사가 OpenAI라면 gpt-image-1, Google이라면 gemini-2.5-flash-image를 씁니다. 사진을 다시 그리면서 선택 밖까지 바뀔 수 있습니다. ChatGPT 구독으로는 쓸 수 없습니다.",
                      "Reuse the general API key for gpt-image-1 with OpenAI or gemini-2.5-flash-image with Google. Nearby areas may change. A ChatGPT plan does not supply this key."),
                    ("OpenAI","https://openai.com/api/pricing/"),("Google","https://ai.google.dev/gemini-api/docs/pricing"));
            } else {
                More("fal.ai   ·   ProPainter / Video Upscaler",P("fal.ai 키를 연결하면 영상에서 글자를 지울 때 fal-ai/propainter, 확대할 때 fal-ai/video-upscaler를 씁니다. 사진 모델을 바꿔도 이 선택은 그대로입니다. 구간 길이와 요금을 먼저 확인하세요.",
                    "With a fal.ai key, removal uses fal-ai/propainter and enlargement uses fal-ai/video-upscaler. Photo presets do not change these. Check duration and rates first."),(Keys,"https://fal.ai/dashboard/keys"),(Rates,"https://fal.ai/pricing"));
                More("Replicate   ·   ProPainter / Real-ESRGAN",P("Replicate 토큰을 저장하면 지우기는 sczhou/propainter, 확대는 lucataco/real-esrgan-video를 씁니다. 모델이 보이지 않으면 해당 계정의 사용 권한을 확인하세요.",
                    "With a Replicate token, removal uses sczhou/propainter and enlargement uses lucataco/real-esrgan-video. Check access if a model is unavailable."),(Keys,"https://replicate.com/account/api-tokens"),(Rates,"https://replicate.com/pricing"));
            }
            return;
        }
        var (title, example, limit, file) = t switch {
            Topic.Restore => (P("바랜 사진의 색과 명암 보정", "Restore faded colors"),
                P("흐릿한 JPG나 PNG의 밝고 어두운 부분을 자동으로 조절합니다. 색이 옅어진 사진을 여러 장 골라도 됩니다.", "Automatically adjust light and dark areas in faded JPEG or PNG photos."),
                P("원래 색을 알아내거나 흠집을 지우지는 못합니다. 흠집은 사진 편집에서 LaMa로 지울 수 있습니다.", "This cannot recover exact colors or erase scratches. For scratches try LaMa."), ".restored.png"),
            Topic.Enlarge => (P("여러 사진을 한꺼번에 2배로 확대", "Double the size of multiple photos"),
                P("예를 들어 800×600 사진이 1600×1200이 됩니다. Real-ESRGAN x4plus로 4배 키운 뒤 2배로 줄여 저장합니다.", "An 800×600 photo becomes 1600×1200. Real-ESRGAN x4plus enlarges 4× before resizing to 2×."),
                P("JPG·PNG와 Vulkan을 지원하는 그래픽 카드가 필요합니다. 모델을 내려받은 뒤 얼굴과 작은 글자가 달라지지 않았는지 확인하세요.", "Requires JPEG or PNG and graphics with Vulkan support. Download the model and check faces and small text."), ".enlarged.png"),
            Topic.Smooth => (P("영상 움직임을 부드럽게 만들기", "Smooth video motion"),
                P("보간은 앞뒤 장면의 움직임을 계산해 중간 장면을 채우는 방법입니다. 초당 30장을 60장으로 바꾸려면 60을 입력하세요. 1–240 사이의 정수를 쓸 수 있습니다.", "Interpolation estimates frames between existing ones. Enter 60 for 30 to 60 frames per second. Use a whole number from 1 to 240."),
                P("빠르게 움직이는 손이나 장면이 바뀌는 순간에 잔상이 생길 수 있습니다.", "Watch for ghosting around quick motion and scene cuts."), ".smooth.mp4"),
            _ => (P("대화 소리만 따로 듣기", "Listen to dialogue separately"),
                P("첫 음성 트랙이 스테레오일 때 왼쪽과 오른쪽에서 공통으로 들리는 소리를 강조해 한 채널로 저장합니다.", "If the first audio track is stereo, the app emphasizes the center and saves a mono track."),
                P("가운데서 들리는 음악도 남을 수 있습니다. 모노나 다채널 음성은 이 방법을 쓸 수 없습니다.", "Centered music may remain. Mono or multichannel input is unsupported."), ".dialogue.flac")
        };
        Header(P("내 PC   /   외부 전송과 API 요금 없음", "On this PC   /   No uploads or API charges"),title,example);
        Row(P("참고", "Limits"),limit);
        Row(Result,PF("원본 옆에 {0}로 끝나는 파일을 만듭니다. 이미 있으면 건너뜁니다.", "Creates a file ending in {0} beside the original. Existing results are skipped.", file));
        if (t == Topic.Enlarge) Settings(P("Real-ESRGAN 내려받기","Download Real-ESRGAN"), "ai.media");
        if (t == Topic.Restore) Jump(P("흠집 지우기", "Erase a scratch"), Topic.Edit);
    }

}
