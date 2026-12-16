# 앨범 플레이어 (Album Player)

Windows에서 사진과 영상을 관리·재생·편집하는 갤러리 겸 플레이어입니다.
영상 한 편에 여러 장면을 썸네일로 저장하고, 각 장면을 저장할 때 맞춘 밝기와 색으로 다시 볼 수 있습니다.

기본적으로 오프라인으로 동작하며, 원할 때만 무료 로컬 AI 모델을 내려받거나 ChatGPT 구독·API 키를 연결해 편집, 자막 생성, 번역 등을 할 수 있습니다.

아래 링크에서 설치 파일 또는 무설치 ZIP을 받아 바로 사용할 수 있습니다. 또는 이 저장소의 소스 코드([PolyForm Shield License 1.0.0](LICENSE))로 직접 빌드할 수도 있습니다.

![앨범창에서 썸네일로 펼쳐 본 사진과 영상](docs/images/album-ko.webp)

- **바로 받기 (Windows 10/11 64비트)**
  - **설치 파일**: [AlbumPlayer-Setup.exe](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Setup.exe) (실행하여 설치 · 관리자 권한 불필요 · 자동 업데이트 지원)
  - **무설치 ZIP**: [AlbumPlayer-Windows.zip](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Windows.zip) (압축을 모두 푼 뒤 `AlbumPlayer.exe` 실행 · 자동 업데이트 지원)
  - 처음 실행 시 Windows 보안 경고가 뜨면 [추가 정보] → [실행]을 누르면 됩니다.
- 라이선스 및 안내: [LICENSE](LICENSE) · [CONTRIBUTING.md](CONTRIBUTING.md) · [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

[English below](#album-player)

## MuDawn 소개

MuDawn은 두 가지 방향으로 앱을 만듭니다.<br>
Store 판 : 검증된 기능, 안정성, UI·UX 완성도<br>
GitHub 판 : 실험적 기능, 무료, 소스공개

## 기능

각 줄 끝 괄호에 그 기능이 있는 곳을 적었습니다. '설정'은 F1로 여는 [설정 및 설명] 창입니다.

### 보고 싶은 장면마다 썸네일 저장하기

![세로 영상에서 한 칸짜리 썸네일 자리를 맞춰 저장하고, 오른쪽 썸네일 줄에서 확인하는 모습](docs/images/demo-thumbnail.webp)

영상을 보다가 `/`를 누르면 지금 장면이 썸네일로 남습니다. 다른 장면에서 한 번 더 누르면 같은 영상에 두 번째 썸네일이 생깁니다. 아래쪽 [지금 화면 썸네일로 설정]을 눌러도 됩니다.

![서핑 영상에서 3초와 4초에 각각 썸네일을 저장하는 모습](docs/images/scene-save.webp)

처음 설정에서는 뷰어창을 닫으면 움직이는 미리보기를 만듭니다. 앨범에서 썸네일에 마우스를 올리면 그 장면부터 움직입니다.

![앨범에서 첫 번째 썸네일에 마우스를 올려 이어지는 장면 미리 보기](docs/images/scene-hover.webp)

앨범에서는 두 번 누르면 그 장면부터 재생합니다. 영상을 보는 중에는 오른쪽 썸네일을 한 번 누르면 됩니다. 아래 영상에서 4초 장면의 밝기는 0입니다. 3초 장면으로 돌아가면 저장해 둔 밝기 +18이 다시 적용됩니다.

![오른쪽 썸네일을 눌러 재생 위치와 밝기를 함께 바꾸는 모습](docs/images/scene-return.webp)

#### 썸네일 모양과 움직이는 구간 고르기

여러 장면을 한 장에 담으려면 뷰어창에서 [썸네일 만들기] 또는 `.`을 누릅니다.

![뷰어창에서 영상의 한 장면을 3칸 썸네일로 만드는 모습](docs/images/thumbnail-ko.webp)

- 틀은 [1칸], [2칸], [3칸], [원본 그대로] 가운데 고르고, 앨범창에 보일 모습을 미리 봅니다. (썸네일 만들기 칸의 [모양], [내 바둑판에서는 이렇게 보여요])
- 회전 막대를 끌거나 누르면 -180°부터 180°까지 0.1°씩 돌아가고, 막대 위에서 휠을 한 칸 굴리면 0.1° 돌아갑니다. 0.1°, 90° 버튼과 [각도 (-180–180)] 숫자 칸도 있습니다. (썸네일 만들기 칸의 [회전])
- 썸네일에 넣은 색과 밝기 보정은 그 썸네일을 눌러 열 때 그대로 적용됩니다(처음 값 켬). 회전과 확대도 뷰어창에 적용할지는 따로 고릅니다. (설정 › 뷰어창)
- 마우스를 올렸을 때 썸네일이 움직일 부분을 장면 띠에서 정합니다. (썸네일 만들기 칸 › [썸네일이 움직이는 구간 정하기])
- 영상마다 1–4장(처음 값 1장)을 서로 다른 장면에서 오프라인으로 골라 썸네일로 만듭니다. 가장 자주 나오는 사람의 장면에 점수를 더 주며, 얼굴 기록에서 이름을 붙인 사람을 먼저 봅니다. (앨범창에서 영상이나 폴더 오른쪽 클릭 › [내용 파악 도와주는 자동 썸네일 만들기])
- 지운 썸네일은 30일 안에 되살릴 수 있습니다. 썸네일을 만들고 지워도 원본 파일은 바뀌지 않습니다. (폴더의 빈 곳 오른쪽 클릭 › [썸네일 휴지통])
- 썸네일을 JPG(긴 쪽 2,400 px)로, 움직이는 썸네일을 소리 없는 MP4로 복사하고, 틀 안 그림을 원래 화질 JPG 새 파일로 저장할 수 있습니다. (썸네일 오른쪽 클릭 › [썸네일 복사], [움직이는 썸네일 복사], [썸네일 새 파일로 저장(원본화질)])

### 자막이 만들어지는 동안 영상 보기

- 뷰어창의 자막 탐색기에서 [영상에서 자막 만들기 (AI)]를 누르면 처음부터 시작합니다. 기본값은 첫 10분을 먼저 받아쓰고 이후 15분씩 처리합니다. 앞부분을 번역하는 동안 다음 구간을 받아쓰므로 번역이 끝난 부분부터 볼 수 있습니다.
- [설정 › 자막 만들기·번역]에서 [지금 보는 곳부터]를 고르면 그 지점부터 끝까지 만든 뒤 앞부분도 채웁니다. 원문을 남기거나 번역을 끌 수도 있습니다. 기본 AI와 자막 번역용 AI는 따로 고를 수 있습니다.
- 여러 편은 앨범에서 영상이나 폴더를 오른쪽 클릭하고 [AI 작업하기]를 엽니다. 원문만 만들거나, 기존 자막만 한국어로 번역하거나, 두 작업을 함께 할 수 있습니다. 자막을 동시에 만들 영상 수는 기본 3편이며 1–20편까지 지정할 수 있습니다. 서비스 한도에 따라 차례로 진행할 수 있습니다.

![AI 작업하기에서 원문만 만들 때와 한국어 번역까지 할 때의 서비스와 예상 비용](docs/images/subtitle-options.webp)

- 음성 인식에는 소리만, 번역에는 자막과 번역 지시를 보냅니다. [영상별 비용과 길이]에서 시작 전에 예상액을 볼 수 있습니다. 예를 들어 음성 인식 서비스에 무료 잔액이 남아 있어도 다른 회사에 맡긴 번역에는 별도로 요금이 들 수 있습니다.
- 예를 들어 입력 100만 토큰당 $0.30, 출력 100만 토큰당 $1.20인 요금제에서 입력 3만, 출력 2만 토큰을 쓰면 번역 비용은 $0.009 + $0.024 = $0.033입니다. 토큰은 AI가 글을 세는 단위입니다. 대사량과 요금제에 따라 달라지며 음성 인식 비용은 별도입니다.
- 자막을 한국어나 영어로 번역하거나 오타와 줄바꿈을 다듬어 새 .srt 파일로 저장합니다. 영상은 보내지 않고 자막 글자만 보내며, 원본 자막은 덮어쓰지 않습니다. (자막 탐색기 › [AI 번역·다듬기])
- Deepgram(nova-3, nova-2), Groq(whisper-large-v3-turbo), OpenAI Whisper(whisper-1), 직접 입력(whisper.cpp)으로 말소리에서 자막을 만듭니다. 조각마다 저장해 중간에 멈춰도 거기까지 남습니다. (자막 탐색기 › [영상에서 자막 만들기 (AI)])

### 밝기와 색 보정

![어두운 영상에서 밝기를 올리고 밝기 종류를 바꾸며 화면에서 바로 확인하는 모습](docs/images/demo-brightness.webp)

![두 칸 넓이로 자른 썸네일에서 얼굴 둘레만 원형으로 밝게 하는 모습](docs/images/demo-local-brightness.webp)

뷰어창에서 `5`를 누르면 오른쪽에 밝기 식이 열립니다. 아래는 같은 장면에서 종류를 바꿀 때마다 밝기를 0에서 +90까지 올린 모습입니다.

**촛불** 아래쪽 그늘을 보면 [환하게]와 [어두운 곳 자세히 보기]의 차이가 보입니다.

![촛불과 그 주변의 어두운 부분 비교](docs/images/curve-light.webp)

**강과 산** 위쪽 하늘과 멀리 있는 산의 윤곽을 [환하게]와 [날림 없이]로 비교할 수 있습니다.

![강 풍경의 밝은 부분 비교](docs/images/curve-river.webp)

**파도** 검은 옷과 흰 물거품을 보면서 [환하게], [어두운 곳은 그대로], [뽀얗게]를 비교할 수 있습니다.

![파도에서 밝기 세 종류 비교](docs/images/curve-surf.webp)

- 밝기 종류는 [환하게], [어두운 곳 자세히 보기], [뽀얗게], [날림 없이], [어두운 곳은 그대로] 5가지입니다. W와 E로 어둡게, 밝게 합니다. (뷰어창 단축키)
- 4 키를 누르면 밝기 종류 목록이 열립니다(처음 값). [차례로 바꾸기]로 바꾸고, 차례로 볼 종류만 골라 둘 수 있습니다. (설정 › 뷰어창 › 밝기·보정·4 키)
- R과 T는 대비, Y와 U는 채도, I와 O는 색 온도입니다. Ctrl+R은 선명하게, =는 자동 보정, Q는 보정을 모두 원래대로 돌립니다. 키 한 번의 크기는 1–20(처음 값 3)입니다. (뷰어창 단축키)
- [밝은 곳], [어두운 곳], [생동감]도 있습니다. 대비, 채도, 색 온도, 밝은 곳, 어두운 곳, 생동감은 -100부터 100까지, 선명하게는 0부터 100까지입니다. (보정 창, 썸네일 만들기 칸, 움짤 만들기의 [보정] › [더 보기])
- 고른 곳만 따로 보정합니다. [사각형]나 [동그라미]로 최대 8곳까지 정할 수 있고 [가장자리 부드럽게]로 경계를 흐리게 합니다. (같은 [보정] 맨 위 [일부만])
- 밝기 곡선을 바꿀 수 있습니다. (뷰어창에서 5 키 › [밝기 식 직접 고치기])
- 지금 화면이나 썸네일의 보정을 복사해 다른 썸네일에 붙입니다. (썸네일 오른쪽 클릭 › [보정 복사], [보정 붙이기], 앨범창 Shift+C, Shift+V)

### 앨범창
![앨범창에서 썸네일에 마우스를 올려 저장한 장면을 미리 보고, 누르면 저장한 보정 그대로 다시 여는 모습](docs/images/demo-album-hover.webp)

![폴더 트리에서 '꽃'과 '반려동물' 폴더를 함께 골라 한 화면에 모아 본 앨범창](docs/images/together-ko.webp)

- 폴더 안 사진과 영상을 썸네일 칸으로 펼쳐 봅니다. 칸 크기는 [작은 칸] 88, [보통 칸] 120, [큰 칸] 164, [아주 큰 칸] 220 px 가운데 고르거나 60–480 px로 직접 넣을 수 있습니다. (앨범창 오른쪽 아래 [썸네일 크기])
- 칸 모양은 [9:16 세로](처음 값), [3:4 세로], [1:1 정사각형] 가운데 고릅니다. 가로로 긴 영상은 칸 여러 개를 차지해 넓게 보입니다. (설정 › 파일 둘러보기)
- [파일 이름], [수정한 날짜], [크기], [종류], [썸네일 만든 순서]로 정렬하고 순서를 뒤집거나 [섞기]로 섞을 수 있습니다. 사진만 또는 영상만 볼 수도 있습니다. (앨범창 오른쪽 아래 정렬 버튼, 위쪽 [형식])
- 영상 썸네일에 마우스를 올리면 그 장면부터 5초 동안 움직입니다(1–3600초로 바꿀 수 있음). 썸네일을 열면 그 장면부터 재생합니다. (설정 › 썸네일 및 새 파일 만들기)
- 여러 폴더를 한 화면에 모아 봅니다. 자주 보는 묶음은 [이 조합 저장]으로 남길 수 있습니다. (폴더 트리에서 Ctrl+클릭, 주소창 끝 [＋ 함께 보기])
- 사진, 영상, 폴더를 이름으로 찾습니다. 찾는 범위는 [현재 폴더](하위 폴더 포함), [추가한 폴더 전체], [내 PC 전체] 가운데 고르고, [찾은 폴더 모두 모아 보기]로 찾은 폴더를 한 화면에 모을 수 있습니다. (앨범창 위쪽 돋보기, Ctrl+F)
- [내 PC 전체]는 무료 파일 검색 프로그램 Everything이 켜져 있으면 컴퓨터 전체에서, 꺼져 있으면 기억된 폴더에서 찾습니다. (찾기 범위 [내 PC 전체])
- [간직하기]에 추가한 폴더는 기억된 목록으로 열고 찾기 때문에 절전 중인 외장하드를 깨우지 않습니다. (폴더 트리에서 폴더 오른쪽 클릭 › [[간직하기]에 추가])
- 껐다 켜도 폴더마다 섞은 순서와 마지막으로 본 파일을 기억합니다(처음 값 폴더 200개, 10–5000). 최근에 연 파일 100개(10–2000)를 다시 볼 수 있습니다. (폴더 트리 [최근 본 것], 설정 › 파일 둘러보기)
- 잘라내기, 복사, 붙여넣기, 이름 바꾸기(F2), 휴지통으로 보내기(Delete), 방금 옮긴 것 되돌리기(Ctrl+Z)를 할 수 있고, Windows 공유 창으로 다른 앱에 보낼 수도 있습니다. (썸네일 오른쪽 클릭, [Windows 공유])
- 설치 파일과 무설치 ZIP판은 처음 켤 때 탐색기 오른쪽 클릭 메뉴에 [앨범 플레이어로 열기]를 넣고, 사진과 영상의 [연결 프로그램] 목록에도 들어갑니다. 기본 앱은 바꾸지 않으며, 탐색기 메뉴는 끌 수 있습니다. (설정 › 화면·언어)

### 뷰어창과 재생
![뷰어창에서 영상을 재생하고 오른쪽에 그 영상의 썸네일이 보이는 모습](docs/images/player-ko.webp)

- 뷰어창에서 오른쪽 클릭 후 [재생 목록과 슬라이드쇼]에서 사진 한 장을 보여 줄 시간을 정할 수 있습니다. 영상은 끝까지 재생합니다. 여러 폴더에서 파일을 추가하고 끌어서 순서를 바꾼 뒤 이름을 붙여 저장할 수 있습니다.
- [TV에 띄우기]를 누르면 전체 화면으로 바뀌고 Windows 연결 창이 열립니다. TV를 선택하면 다른 창을 포함해 화면 전체가 TV에 보입니다.
- Space는 재생과 일시정지, K와 L은 이전 파일과 다음 파일입니다. D와 F는 한 장면씩 뒤로, 앞으로 갑니다. (뷰어창 단축키)
- ←와 →는 5초, Ctrl+←와 Ctrl+→는 30초, Shift+←와 Shift+→는 60초, Ctrl+Alt+←와 Ctrl+Alt+→는 300초를 건너뜁니다. 건너뛰는 칸은 6–10개, 칸마다 0.1–3600초로 바꿀 수 있습니다. (설정 › 건너뛰기)
- 재생 속도는 Z(원래 속도), X(느리게), C(빠르게), V(2배속)로 바꾸며 0.2–4배를 0.1씩 움직입니다. (뷰어창 단축키)
- A와 S는 화면을 조금씩 돌리고(한 번에 10도, 1–45도), Alt+K는 오른쪽으로 90도 돌립니다. G를 누르고 선을 그으면 기울기를 맞춥니다. (뷰어창 단축키, 설정 › 뷰어창)
- 뷰어창을 오른쪽 클릭하거나 아래 줄의 [⋯]을 누르면 자주 쓰는 기능과 단축키를 볼 수 있습니다. 설정에서 건너뛰기와 화면 이동을 비롯해 표시할 줄을 고를 수 있습니다.
- 영상이 끝나면 [반복], [멈춤], [다음 파일](처음 값), [뷰어창 닫기] 가운데 하나를 합니다. 3분(0–60분)보다 짧은 영상은 움짤로 보고 처음 값으로 반복합니다. (설정 › 뷰어창)
- Shift+, / Shift+. / Shift+/로 소리 싱크를 0.1초씩 당기고, 늦추고, 원래대로 돌립니다. 자막 싱크는 0.5초씩 맞춥니다. N은 목소리를 또렷하게 합니다. (뷰어창 단축키)
- 자막 파일(.smi .sami .srt .ass .ssa .vtt)과 영상 안 자막을 보여 줍니다. 자막 탐색기에서 줄 목록을 보며 [고른 줄에 싱크 맞추기], [줄 고치기], [저장]을 할 수 있습니다. (뷰어창 화면 오른쪽 클릭 › [자막 탐색기 열기])
- `,` 키로 지금 장면을 JPG(처음 값) 또는 PNG로 저장합니다. 처음 값은 보정까지 화면에 보이는 그대로입니다. (뷰어창 화면 오른쪽 클릭 › [jpg 새로 저장], 설정 › 새로 만든 파일 저장하기)
- 모니터마다 소리 낼 스피커를 따로 기억합니다. (설정 › 뷰어창)
- 사진 12가지(.jpg .jpeg .jfif .png .bmp .tif .tiff .gif .webp .heic .heif .avif)와 영상 13가지(.mp4 .m4v .mov .mkv .webm .avi .wmv .mpg .mpeg .mts .m2ts .ts .3gp)를 엽니다.

#### 오래된 컴퓨터에서
- 영상이 버벅이면 재생바 바로 위에 작은 창이 뜹니다. 그 창의 [렉 줄이기]를 누르면 렉을 줄이는 설정을 한 번에 적용합니다. (뷰어창 화면 오른쪽 클릭에도 있음)
- 4K 영상을 그릴 크기와 1초에 보여 줄 장 수는 처음 값이 [알아서]입니다. 버벅이면 장 수를 60장, 40장, 30장 순서로 줄입니다(가장 적은 장 수 10–60, 처음 값 30). (설정 › 뷰어창 › 4K·버벅임 줄이기)
- 이 컴퓨터에서 버벅인 4K 영상만, 영상을 보지 않을 때 모니터 크기 재생용 사본을 만들어 대신 틉니다. 원본은 그대로 둡니다. (설정 › 뷰어창 › 4K·버벅임 줄이기)
- 다른 프로그램이 바쁠 때 영상 재생을 먼저 챙기고(처음 값 켬), 메모리가 부족해지기 전에 재생 중인 영상을 보호합니다(처음 값 1024 MB). (설정 › 뷰어창)
- 창 여러 개로 영상을 틀면 그래픽 카드 부담과 미리 읽기 메모리를 창마다 나눕니다.

### 재생 목록과 슬라이드쇼

- [재생 목록과 슬라이드쇼]에서 [보는 파일 추가]나 [사진·영상 추가]를 누르고, 끌어서 순서를 바꾼 뒤 이름을 붙여 저장할 수 있습니다. 사진은 정한 시간 동안 보이고 영상은 끝까지 재생됩니다.
- [설정 › HDR 영상 밝기]에서 밝은 곳의 무늬가 보이도록 밝기 곡선을 바꾸거나, 최대 밝기를 화면에 맞추거나 직접 지정할 수 있습니다. HDR 영상에만 적용됩니다.

### 동영상 구간 편집과 사진 자르기
![재생바에 구간을 표시한 뷰어창](docs/images/edit-ko.webp)

- 아래 줄의 [구간]을 누르면 지금부터 영상 끝까지 선택됩니다. 재생바에서 양쪽 손잡이를 끌거나 시작과 끝 시간을 입력할 수 있습니다. `'` 키로 시작과 끝을 차례로 정할 수도 있습니다.
- [빈 곳 찾기]로 무음, 검은 화면과 장면 전환을 찾아 재생바에 표시합니다. 기준은 설정에서 바꿀 수 있습니다.
- 구간을 정하면 같은 줄에 [이 구간 버리기(\)]와 [이 구간만 새 파일로(])]가 나옵니다. 구간을 버린 뒤 원본은 처음 값으로 휴지통에 갑니다. (뷰어창 아래 줄)
- 자르는 방식의 처음 값은 [빠르고 정확하게]입니다. 고른 자리에서 딱 맞게 자르면서, 자른 자리 근처 몇 초만 원본과 같은 H.264·HEVC로 다시 만들고 나머지는 그대로 옮깁니다. 그렇게 자를 수 없는 영상은 [정확히]로 만들고 알림에 적습니다. [화질 그대로 바로]나 [정확히 (다시 만듦, 오래 걸림)]으로 바꿀 수 있습니다. (설정 › 새로 만든 파일 저장하기)
- 여러 구간을 모은 뒤 [이어서 새 파일로] 하나로 만듭니다. 동영상 여러 개를 하나로 잇기도 합니다. (뷰어창 아래 줄 [이 구간 담기], 앨범창에서 동영상 2개 이상 고르고 오른쪽 클릭 › [동영상 이어 붙이기] 또는 J)
- 담은 구간을 [하나씩 따로 저장]하면 구간마다 새 파일(원래 이름_구간1, _구간2…)로 저장합니다. (담은 구간 목록 창)
- 새 동영상의 [소리 고르게](처음 값 −16 LUFS)와 [잡음 줄이기](처음 값 12 dB)를 켤 수 있습니다. 둘 다 처음에는 꺼져 있고, 수치는 숫자로 바꿉니다. 움짤을 MP4로 만들 때도 쓰입니다. (설정 › 새로 만든 파일 저장하기, 담은 구간 목록 창, 움짤 만들기 창)
- 뷰어에 켜 둔 자막(자막 파일, 영상 안 글자 자막)을 새 동영상 화면에 그려 넣을 수 있습니다. 처음 값은 끔이고, 화면을 모두 다시 만들어 MP4로 저장합니다. 블루레이·DVD처럼 그림으로 된 자막은 넣지 않습니다. (설정 › 새로 만든 파일 저장하기 › [자막 넣어 만들기])
- 사진과 동영상은 [가장자리 자르기]에서 모서리와 변을 끌어 남길 부분을 정합니다. 비율과 픽셀 크기를 입력하거나 [검은 띠 맞추기]로 검은 가장자리를 찾을 수 있습니다.
- [앱에서만]은 다음에 열 때도 적용됩니다. [복사본으로 저장]은 새 파일을 만들고 [원본 자르기]는 예전 파일을 휴지통으로 보냅니다. 원본 자르기는 JPG·PNG 사진과 동영상에서 지원합니다.
- 가장 선명한 장면을 찾거나, 앞뒤 장면 3–25장(처음 값 7장)을 겹쳐 노이즈가 적은 사진 한 장으로 저장합니다. (뷰어창 화면 오른쪽 클릭 › [선명한 장면 뽑기 · 겹쳐 저장…], 썸네일 만들기 칸 [가장 선명한 장면])
- 새 파일은 처음 값으로 원본 폴더의 하위 폴더에 저장하고, [그 파일 옆]으로 바꿀 수 있습니다. 새 파일로 남긴 뒤 원본은 처음 값으로 그대로 둡니다. (설정 › 새로 만든 파일 저장하기)

### 움짤 만들기
<img src="docs/images/gif-ko.webp" width="72%" alt="움짤 만들기 창"> <img src="docs/images/gif-made.webp" width="25%" alt="움짤 만들기로 만든 WebP">

- 파일 종류는 GIF, WebP(처음 값), MP4 가운데 고릅니다. (뷰어창에서 `[` 키 또는 화면 오른쪽 클릭 › [움짤 만들기])
- [재생 방식]은 [반복], [왕복], [거꾸로]가 있고, [부드러운 반복], [재생 횟수], [끝에서 멈춤]도 고를 수 있습니다. (움짤 만들기 창)
- 크기(긴 변)는 240–3840 px(처음 값 1280), 1초 장 수는 1–60장(처음 값 30), 화질은 1–100(처음 값 90)입니다. 4K 크기와 1초 60장은 설정에서 허용하면 고를 수 있습니다. (움짤 만들기 창, 설정 › 움짤 만들기)
- [목표 용량]을 정하면 그 용량 안으로 만듭니다. [소리 넣기]는 재생 방식이 [반복]일 때 들어갑니다. (움짤 만들기 창)
- [속도], [뒤집기](좌우, 위아래), [자르기], [글자 넣기]\(200자까지), [글꼴], [빠른 스타일]로 다듬을 수 있습니다. (움짤 만들기 창)
- 정해 둔 구간을 창을 열지 않고 바로 새 움짤로 저장합니다. 만든 움짤은 다시 작게 줄일 수 있습니다. (뷰어창에서 `;` 키, 썸네일 오른쪽 클릭 › [움짤 용량 줄이기…])

### 비슷한 사진과 똑같은 파일
![스냅 사진 폴더에서 찾은 거의 같은 사진 묶음과 남기기 추천](docs/images/similar-ko.webp)

- 찾을 폴더를 고르거나 [간직하기] 폴더를 모두 넣고 [찾기]를 누릅니다. (폴더 트리 [비슷한 사진 모음])
- 결과는 [똑같은 파일]과 [거의 같은 사진]으로 나뉩니다. 얼마나 같아야 묶을지는 [엄격하게], [보통], [넓게] 가운데 고릅니다. (비슷한 사진 모음 위쪽 줄)
- 묶음마다 '남기기 추천' 사진을 표시합니다. 해상도가 가장 큰 사진, 썸네일이 있는 사진, 묶음과 가장 닮은 사진, 가장 최근에 수정한 사진 순서로 고릅니다.
- 두 장을 나란히 놓고 봅니다. 남기지 않은 사진의 썸네일은 남기는 사진으로 옮겨집니다. (썸네일 더블클릭 › [나란히 비교])
- 똑같은 파일은 사진마다 남길 폴더를 고르거나 알아서 정리합니다. Delete 키는 고른 파일을 휴지통으로 보냅니다. (비슷한 사진 모음 › [정리하기…])

### 얼굴로 사람 찾기
![얼굴로 사람 찾기 창에서 같은 사람끼리 모인 얼굴](docs/images/faces-ko.webp)

- 썸네일에서 얼굴을 찾아 닮은 얼굴끼리 모읍니다. 직접 만든 썸네일이 없는 파일은 자동 썸네일에서 찾습니다. (앨범창 아래 줄 [태그] › [얼굴로 사람 찾기…] › [얼굴 찾기])
- 앱에 함께 든 얼굴 모델(YuNet, SFace)로 이 컴퓨터 안에서 찾습니다. 사진은 컴퓨터 밖으로 나가지 않습니다.
- 같은 사람으로 볼 기준은 '느슨하게'부터 '엄격하게'까지 막대로 정합니다. 한 사람이 여러 묶음으로 나뉘면 느슨하게, 다른 사람이 섞이면 엄격하게 옮깁니다. (얼굴로 사람 찾기 창)
- 묶음에 이름을 붙이면 그 썸네일의 원본에 같은 이름의 태그가 붙습니다. (얼굴로 사람 찾기 창)
- 새로 들어온 썸네일만 이어서 찾을 수 있습니다. (얼굴로 사람 찾기 창 › [새 그림에서 얼굴 찾기])

### 태그
![고른 썸네일에 태그를 붙이는 창](docs/images/tags-ko.webp)

- 여러 개를 고른 뒤 한 번에 붙일 수도 있습니다. (썸네일 오른쪽 클릭 › [태그…])
- 태그를 누르면 붙고, 다시 누르면 떼어집니다. 고른 파일 일부에만 붙은 태그는 따로 표시합니다. (태그 창)
- 태그는 원본에 붙어서 그 원본의 썸네일 모두에 같이 붙습니다. 원본 파일은 건드리지 않습니다.
- 그 태그가 붙은 파일을 폴더와 상관없이 모아 봅니다. (앨범창 아래 줄 [태그], 찾기 칸에 #태그)
- 태그 이름을 바꾸거나 지웁니다. (앨범창 아래 줄 [태그] › [태그 이름 바꾸기·지우기…])

### 외장하드
![앨범창에서 외장하드 꺼내기 목록을 연 모습](docs/images/eject-ko.webp)

- 외장하드를 안전하게 뺍니다. 끝나면 "이제 뽑아도 돼요"라고 알려 줍니다. (앨범창 위쪽 꺼내기 버튼 › [꺼내기], [모두 꺼내기])
- 하드를 짧게 읽었다 쉬기를 되풀이해 불빛을 깜빡입니다. 여러 하드 가운데 어느 것인지 찾을 때 쓰며, 파일에는 아무것도 쓰지 않습니다. (꺼내기 목록 › [깜빡이기])
- 드라이브마다 남은 공간을 "51.8GB / 931GB"처럼 보여 주고, 그 드라이브의 휴지통을 비울 수 있습니다. (폴더 트리, 드라이브 오른쪽 클릭 › [이 드라이브의 휴지통 비우기])
- 썸네일에 마우스를 0.3초(0–5초) 올려 두면 그 파일이 있는 하드를 미리 깨웁니다(처음 값 켬). (설정 › 파일 둘러보기 › 미리 읽기·하드 깨우기)
- 다른 드라이브로 끌어다 놓을 때 [그때마다 물어보기](처음 값), [복사], [옮기기] 가운데 고르고, 복사한 뒤 원본과 똑같은지 확인하게 할 수 있습니다. (설정 › 파일 둘러보기)

### 대기열과 하드 식히기
![일시정지한 복사 작업이 있는 대기열 창](docs/images/queue-ko.webp)

- 여러 드라이브에 걸친 옮기기, 복사, 새 파일 만들기가 대기열 하나에 모입니다. 모두 또는 작업마다 일시정지할 수 있습니다. (대기열 창 [모두 일시정지], [일시정지])
- 큰 옮기기 중간에 하드를 식힐 수 있습니다(처음 값 켬). 55도(40–75도)에서 쉬기 시작해 45도(30–65도)까지 식힌 뒤 이어 가고, 곧장 다시 시작할 수도 있습니다. (설정 › 대기열 › 하드 식히기, 대기열 창 [바로 이어서])
- 새 파일을 언제 만들지 고를 수 있습니다. 처음 값은 뷰어창에서 영상을 닫은 뒤에 만들고, 직접 시작할 때만 만들게 할 수도 있습니다. (설정 › 대기열) 직접 시작하는 방식에서 [모두 시작]을 누르면 재생 중에는 천천히 만들고, 영상을 멈추거나 닫으면 제 속도로 만듭니다.
- 재생하면서 만들 때 쓸 CPU(처음 값 5%, 1–100%)와, CPU 사용량이 넘으면 만들기를 잠시 멈출 기준(처음 값 70%, 10–100%)을 정합니다. (설정 › 대기열)

### 설정과 계산식
![설정창의 계산식 장](docs/images/formulas-ko.webp)

- 설정 찾기는 띄어쓰기와 대소문자를 무시하고, 초성(ㅂㄱ → 밝기)과 옛 이름으로도 찾습니다. (설정 위쪽 [설정 찾기], Ctrl+F)
- 앱에 쓰인 계산식 32개를 모았습니다. 밝기·색 보정, 4K·재생 렉 조절, 미리 읽기·메모리·하드 식히기, 비슷한 사진·얼굴 찾기, 자동 썸네일 고르기·자르기의 다섯 묶음이며, 카드마다 값을 바꿀 수 있습니다. (설정 › 계산식, 카드의 [수치 조정])
- 숫자로 된 설정은 칸에 직접 넣을 수 있고, 설정마다 정한 범위 안으로 맞춰집니다. 처음 값보다 무거운 값을 넣으면 렉이 걸릴 수 있다는 표시가 붙습니다. (설정의 각 숫자 칸)
- 뷰어창 키를 바꾸고 [+]로 한 동작에 키를 여러 개 둡니다. Esc, F1, F11은 바꿀 수 없습니다. 창마다 쓰는 키를 한 번에 볼 수도 있습니다. (설정 › 단축키 바꾸기, 단축키 모아 보기)
- 화면 언어는 한국어, English, 日本語, 简体中文, 繁體中文 5가지이며 처음에는 Windows 언어를 따릅니다. 글자와 버튼 크기는 70–200%로 바꿀 수 있습니다. (설정 › 화면·언어)
- 앨범창 색은 처음에 Windows 설정을 따르고, 뷰어창 색은 처음에 어둡게입니다. 둘 다 밝게, 어둡게, Windows 설정 따르기 가운데 고릅니다. (설정 › 화면·언어)
- 의견 상자에 적고 [보내기]를 누르면 그 글만 MuDawn에게 갑니다. 답장 받을 이메일은 비워도 되고, [오류기록도 적기]를 누르면 파일과 폴더 이름, 경로를 지운 오류 기록을 함께 적습니다. (폴더 트리 맨 아래 칸)
- 썸네일, 태그, 추가한 폴더, 설정, 얼굴 분류 기록을 .zip 파일 하나로 묶습니다. 원본, AI 모델, API 키는 넣지 않습니다. 복원할 때는 지금 기록과 합치거나 백업 시점으로 완전히 되돌릴 수 있습니다. (설정 › 기록 › [백업 만들기…], [백업에서 복원…])

### 선택 AI 기능
![설정 › AI 연결 (선택) › 화질 높이기 · 글자 지우기 (로컬·API)](docs/images/ai-ko.webp)

- AI 기능은 처음에 모두 꺼져 있습니다. 원하는 것만 골라 켤 수 있습니다. (설정 › AI 연결 (선택))
- 연결할 수 있는 곳은 ChatGPT 구독 로그인(OpenAI 공식 'Sign in with ChatGPT'), Anthropic (Claude), OpenAI, Google Gemini, DeepSeek, Grok (xAI), OpenRouter, 직접 입력(OpenAI 호환, 로컬 Ollama 등)입니다. API 키는 Windows DPAPI로 암호화해 따로 둡니다. (설정 › AI 연결 (선택))
- 조작법을 묻거나 말로 설정을 바꾸고, [제안 적용하기]로 반영합니다. (설정 › AI 연결 (선택) › [AI에게 바로 물어보기])
- 연결하지 않아도 조작법, 설정, 지금 단축키를 정리한 글을 복사하거나 .md 파일로 저장해 평소 쓰는 AI에게 붙여 넣을 수 있습니다. (설정 › 처음 시작하기 › [내 AI에게 물어보기])

### 여러 파일에 AI 작업하기

- 사진이나 영상을 오른쪽 클릭하고 [AI 작업하기]를 엽니다. 목록에서 원하는 작업을 고르거나 채팅으로 설명할 수 있습니다. [AI 대기열]에서 진행 상황을 확인합니다.
- 내 PC에서는 바랜 사진 색 보정, 사진 2배 확대, 영상 사이에 장면을 채워 움직임을 부드럽게 하는 보간, 대화 소리 추출을 할 수 있습니다.

- 무료 로컬 모델은 원할 때만 내려받습니다. Real-ESRGAN(MIT, 2배·4배, 약 43 MB)으로 화질을 높이고, LaMa ONNX(Apache 2.0, 약 198 MB)로 글자와 물체를 내 컴퓨터에서 지웁니다. 결과는 이름 끝에 `_업스케일`이나 `_지움`(동영상은 `_글자지움`)이 붙은 새 파일입니다. (뷰어창 화면 오른쪽 클릭 › [화질 높이기 (업스케일)], [글자·물체 지우기])
- 동영상 글자 지우기는 주변 색으로 빠르게 채우기, 앞뒤 장면에서 배경 복원하기, 로컬 LaMa 모델, 외부 AI API 가운데 고릅니다. 앞의 세 가지는 무료이며 오프라인으로 합니다. (동영상을 보는 뷰어창 화면 오른쪽 클릭 › [글자·물체 지우기])
- 외부 편집 API로 fal.ai, Replicate 또는 연결해 둔 OpenAI, Gemini 키를 쓸 수 있습니다. 보내기 전에 보낼 내용과 예상 비용을 먼저 보여 줍니다. (설정 › AI 연결 (선택) › 사진·영상 AI 편집 (선택))

---

<details>
<summary>설치·실행 안내 및 시스템 사양 (처음 켤 때 Windows 보안 경고 포함)</summary>

### 필요한 것
- Windows 10(버전 2004) 이상, 64비트(x64)
- 설치 파일(`AlbumPlayer-Setup.exe`) 약 150MB, 무설치 ZIP(`AlbumPlayer-Windows.zip`) 약 195MB, 설치·압축 해제 후 약 426MB (libmpv, FFmpeg, 얼굴 찾기 모델 포함)

### 방법 1: 설치 파일로 설치하기
1. [AlbumPlayer-Setup.exe](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Setup.exe)를 받아 실행합니다.
2. 관리자 권한 없이 현재 사용자 폴더(`%LOCALAPPDATA%\Programs\AlbumPlayer`)에 설치되며, 시작 메뉴(선택 시 바탕 화면) 바로 가기가 생깁니다.
3. 설치가 끝나면 바로 실행할 수 있으며, 앱 안에서 원클릭 자동 업데이트를 지원합니다.

### 방법 2: 무설치 ZIP으로 쓰기
1. [AlbumPlayer-Windows.zip](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Windows.zip)을 받습니다.
2. ZIP 파일을 오른쪽 클릭하고 [압축 풀기...]로 압축을 모두 푼 뒤 `AlbumPlayer.exe`를 실행합니다.
3. ZIP 파일 안에서 바로 실행하면 필요한 파일이 옆에 없어 켜지지 않습니다. 바탕 화면에서 실행하려면 `AlbumPlayer.exe`는 풀린 폴더에 두고 바로 가기를 만들면 됩니다.

### 처음 켤 때 Windows 보안 경고가 나오면
GitHub 배포판에는 유료 코드 서명이 없어 처음 실행할 때 Windows(Microsoft Defender SmartScreen) 경고 창이 뜰 수 있습니다.

[추가 정보]를 누른 뒤 아래에 나타나는 [실행] 버튼을 누르면 됩니다. 영어 Windows에서는 `More info` → `Run anyway`입니다. 회사나 학교 컴퓨터는 관리자가 막아 두어 이 버튼이 보이지 않을 수 있습니다.

</details>

<details>
<summary>자동 업데이트 · 기록 저장 위치 · 완전히 지우기 · Microsoft Store 이전</summary>

### 자동 업데이트 (설치판 · 무설치 ZIP 공통)
- 새 버전이 나오면 앨범창 오른쪽 아래에 알림이 뜹니다. [새 소식 보기]로 변경 내역과 내려받을 용량을 확인하거나 [바로 업데이트]로 바로 진행할 수 있습니다.
- RSA-SHA256 서명을 검증한 뒤 바뀐 파일만 골라 내려받으며, [지금 다시 켜기]를 누르면 자동으로 교체됩니다. 새 버전이 켜지지 않으면 자동으로 이전 버전으로 되돌립니다.
- 수동으로 바꿀 때는 설치판은 새 `AlbumPlayer-Setup.exe`를 덮어써 실행하고, 무설치 ZIP은 앱을 끈 뒤 새 ZIP을 기존 폴더에 덮어써 풀면 됩니다. 알림은 [설정 및 설명] › [화면·언어]에서 끌 수 있습니다.

### 썸네일과 태그 저장 위치
- 썸네일, 태그, 설정은 `%LOCALAPPDATA%\AlbumPlayer` 한곳에 저장됩니다([설정 및 설명] › [기록] › [기록 폴더 열기]).
- 앱 폴더를 지워도 기록 폴더는 남으며, 원본 사진과 영상은 어느 경우에도 지워지지 않습니다.

### 완전히 지우기
- **설치판**: Windows [설정] › [앱] › [설치된 앱]에서 **Album Player**를 제거합니다. 프로그램 파일과 등록한 파일 연결·탐색기 메뉴가 함께 정리됩니다.
- **무설치 ZIP**: 탐색기 오른쪽 클릭 메뉴와 [연결 프로그램] 목록 등록은 앱을 처음 켤 때 저절로 되어서 앱 폴더만 지우면 남습니다. 앱 폴더를 지우기 전에 `AlbumPlayer.exe`를 `Shift + 오른쪽 클릭` → [경로로 복사]한 뒤 `Win + R`에 붙여 넣고 뒤에 ` --unregister-video`를 붙여 실행하면 탐색기 메뉴, [연결 프로그램] 목록, 파일 연결 등록이 함께 지워집니다. 그다음 앱 폴더와 바로 가기를 지웁니다.
- 썸네일과 태그까지 지우려면 `%LOCALAPPDATA%\AlbumPlayer` 폴더를 지웁니다. 나중에 Microsoft Store 판으로 옮길 생각이면 남겨 두어야 합니다.

### Microsoft Store 판으로 옮길 때
- GitHub 판을 쓰다가 Microsoft Store 판을 설치하면, 처음 켤 때 GitHub 판의 썸네일·태그·설정을 한 번 자동으로 가져옵니다(GitHub 판이 꺼져 있고 Store 판이 비어 있을 때).
- GitHub 판 기록은 지우지 않고 그대로 두며, 이후에는 두 판이 기록을 따로 저장합니다. Store 판은 앱을 제거하면 기록도 함께 지워집니다.

</details>

<details>
<summary>개인정보 및 인터넷 사용 (개인정보처리방침)</summary>

계정, 광고, 사용 기록 추적이 없으며, 기본 사용에서 사진·영상·파일 이름·폴더 경로·얼굴 정보는 이 컴퓨터 밖으로 나가지 않습니다. 인터넷은 새 버전 확인과 사용자가 누르거나 켜 둔 기능(의견 보내기, AI 모델 내려받기, 외부 AI 연결)에서만 사용합니다.

자세한 내용은 [PRIVACY.md](PRIVACY.md)에서 확인할 수 있습니다.

</details>

<details>
<summary>소스에서 직접 빌드하기</summary>

### 필요한 도구
- Windows 10/11 64비트(x64)
- .NET 10 SDK
- Visual Studio Build Tools (C++ 데스크톱 개발 워크로드, MSVC x64 도구, Windows SDK — Native AOT 링크와 탐색기 메뉴 DLL 빌드에 필요)

### 빌드 방법
저장소를 받은 뒤 `GanJik` 폴더에서 아래 명령을 실행합니다.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

기본값은 Release Native AOT 빌드이며 `GanJik\app\AlbumPlayer.exe`가 생성됩니다. MSVC C++ 링커가 없는 환경에서는 `-Mode r2r` 옵션으로 ReadyToRun 빌드를 할 수 있습니다.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Mode r2r
```

외부 바이너리(libmpv, FFmpeg, libjpeg-turbo, ONNX Runtime, 얼굴 모델)는 저장소에 들어 있지 않으며, `.mpv\`, `.ffmpeg\bin\`, `.jpeg\`, `.ai\` 폴더에 두면 `build.ps1`이 함께 복사합니다. 출처와 버전은 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)에 있습니다.

</details>

<details>
<summary>의견 보내기 및 라이선스</summary>

### 의견 보내기
- 앨범창 왼쪽 폴더 트리 맨 아래 칸에 적고 [보내기]를 누르면 됩니다. 계정이 필요 없습니다.
- 잘 안 되는 것은 앨범창에서 `B`를 누르거나 빈 곳을 오른쪽 클릭해 [잘 안 되는 것 알리기]로 보낼 수 있습니다.
- GitHub 계정이 있으면 이 저장소의 **Issues**에 적어도 됩니다.

### 라이선스
앨범 플레이어의 소스 코드는 MuDawnLab이 [PolyForm Shield License 1.0.0](LICENSE)으로 공개합니다.

- 소스 코드를 읽고, 고치고, 개인이나 일반 업무용으로 자유롭게 쓸 수 있습니다.
- 앨범 플레이어와 경쟁하는 제품을 만들어 배포하거나 판매하는 용도로는 쓸 수 없습니다.
- 앞으로 추가되는 유료 기능은 별도의 비공개 모듈로 제공될 수 있습니다.

포함된 오픈소스 프로그램과 글꼴 목록은 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) 또는 앱 안 [설정 및 설명] › [버전과 새 소식] › [오픈소스 라이선스]에서 볼 수 있습니다.

시연 영상·사진: [Pexels](https://www.pexels.com/) · 작가와 페이지 목록: [docs/pexels-credits.md](docs/pexels-credits.md)

</details>

---

# Album Player

A gallery and player for organizing, playing, and editing photos and videos on Windows.
Save several scenes from one video as thumbnails and return to each one with its own brightness and color settings.

It runs offline by default. Only when you want to, you can download free local AI models or connect a ChatGPT subscription or API key for editing, subtitle generation, translation, and more.

You can download the installer or portable ZIP below and use it right away, or build directly from the source code in this repository ([PolyForm Shield License 1.0.0](LICENSE)).

![Photos and videos as thumbnails in the album window](docs/images/album-en.webp)

- **Direct download (Windows 10/11 64-bit)**
  - **Installer**: [AlbumPlayer-Setup.exe](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Setup.exe) (run to install · no admin privileges required · supports automatic updates)
  - **Portable ZIP**: [AlbumPlayer-Windows.zip](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Windows.zip) (extract all files and run `AlbumPlayer.exe` · supports automatic updates)
  - If Windows shows a security warning on first launch, click [More info] → [Run anyway].
- License and notices: [LICENSE](LICENSE) · [CONTRIBUTING.md](CONTRIBUTING.md) · [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

## About MuDawn

MuDawn builds apps along two tracks.<br>
Store Edition: Verified features, stability, and UI/UX polish<br>
GitHub Edition: Experimental features, free, and source-available

## Features

The brackets at the end of each line say where the feature is. 'Settings' is the [Settings & Guide] window that F1 opens.

### Save several scenes from one video

![Framing a one-cell thumbnail on a portrait video, saving it, and checking it in the thumbnail strip on the right](docs/images/demo-thumbnail.webp)

Press `/` or click [Set what shows as the thumbnail] while watching. Press it again at a different scene to add a second thumbnail. The short demonstrations below use the Korean interface.

![Saving scenes at the three- and four-second marks](docs/images/scene-save.webp)

By default, the app makes moving previews when you close the viewer. Hover over a thumbnail in the album to preview the action from that point.

![Hovering over the first surfing thumbnail](docs/images/scene-hover.webp)

Double-click in the album to play from the saved time. In the viewer, click a thumbnail on the right once. The second scene has brightness 0. Returning to the first restores its saved brightness of +18.

![Switching between two saved times and brightness settings](docs/images/scene-return.webp)

#### Choose the frame and preview interval

To fit several scenes in one thumbnail, click [Make a thumbnail] or press `.` in the viewer.

![Making a three-tile thumbnail from a scene in the viewer](docs/images/thumbnail-en.webp)

- The frame can be [1 cell], [2 cells], [3 cells] or [Uncropped], with a preview of how it will look in the album window. (Thumbnail panel [Shape], [How it shows in your grid])
- Drag or click the rotation bar to turn from -180° to 180° in 0.1° steps; one notch of the wheel on the bar turns 0.1°. There are also 0.1° and 90° buttons and an [Angle (-180 to 180)] box. (Thumbnail panel [Rotation])
- Color and brightness adjustments made on a thumbnail are applied when you open the file from it (on by default). Whether rotation and zoom carry over to the viewer is set separately. (Settings › Viewer)
- Choose on a strip of scenes what plays when the mouse rests on the thumbnail. (Thumbnail panel › [Set the part a thumbnail moves in])
- 1–4 thumbnails per video (1 by default) are picked offline from different scenes. Scenes with the person who appears most score higher, with people named in your face records considered first. (Right-click videos or a folder in the album window › [Auto-create thumbnails to preview content])
- Deleted thumbnails can be restored within 30 days. Making or deleting thumbnails never changes the original file. (Right-click an empty spot in a folder › [Thumbnail bin])
- Copy a thumbnail as a JPG (2,400 px on the long side) or a moving thumbnail as an MP4 without sound, or save the framed picture as a full-quality JPG. (Right-click a thumbnail › [Copy the thumbnail], [Copy the moving thumbnail], [Save the thumbnail as a new file (original quality)])

### Watch while subtitles are being made

- Choose [Generate subtitles from video (AI)] in the subtitle explorer. By default, transcription starts at the beginning with the first 10 minutes, then continues in 15-minute sections. You can read the first translated lines while the app transcribes the next section.
- To start where you are watching, change the starting point under Settings › Make & translate subtitles. The app fills in the earlier part after reaching the end. You can keep the original text, skip translation or choose a different AI for translation.
- For several videos, right-click the files or a folder in the album and choose [AI tasks]. Transcribe, translate existing subtitles into Korean or do both. The default is three videos at once, adjustable from 1 to 20. Service limits may require processing one at a time.

![Service and cost estimates for transcription alone and transcription with Korean translation](docs/images/subtitle-options.webp)

- Transcription sends audio. Translation sends subtitle text and instructions. Review the estimate for each video before starting. Free transcription credit at one provider won’t cover translation by another.
- For example, at $0.30 per million input tokens and $1.20 per million output tokens, 30,000 input and 20,000 output tokens cost $0.009 + $0.024 = $0.033. Tokens measure the amount of text. Rates and dialogue length vary. Transcription costs extra.
- Subtitles can be translated into Korean or English, or have typos and line breaks fixed, and are saved as a new .srt. Only the subtitle text is sent, never the video, and the original subtitles are not overwritten. (Subtitle explorer › [AI translate · polish])
- Subtitles are made from speech with Deepgram (nova-3, nova-2), Groq (whisper-large-v3-turbo), OpenAI Whisper (whisper-1) or a custom whisper.cpp server. Each chunk is saved as it is done, so stopping keeps what was made. (Subtitle explorer › [Generate subtitles from video (AI)])

### Brightness and color

![Raising brightness on a dark video and switching brightness types, seen live on screen](docs/images/demo-brightness.webp)

![Brightening only an oval area around a face on a two-cell-wide thumbnail](docs/images/demo-local-brightness.webp)

Press `5` in the viewer to see the curve on the right. Each example raises brightness from 0 to +90 on the same frame for each setting.

**Candlelight.** Compare [Bright] and [See in the dark] in the shadows below the flame.

![Shadow detail around the candle](docs/images/curve-light.webp)

**River valley.** Watch the sky and distant ridges as the setting changes from [Bright] to [Keep highlights].

![Highlight detail in the valley](docs/images/curve-river.webp)

**Surf.** Compare the dark wetsuit and white foam with [Bright], [Keep shadows] and [Milky].

![Three brightness settings on the same wave](docs/images/curve-surf.webp)

- There are five brightness types: [Bright], [See in the dark], [Milky], [Keep highlights] and [Keep shadows]. W and E make the picture darker and brighter. (Viewer keys)
- The 4 key opens the list of brightness types (the default). It can [Go to the next type] instead, through only the types you choose. (Settings › Viewer › Brightness, adjust & 4 key)
- R and T change contrast, Y and U saturation, and I and O color temperature. Ctrl+R sharpens, = adjusts automatically, and Q resets all adjustments. Each key press moves 1–20 (3 by default). (Viewer keys)
- [Bright areas], [Dark areas] and [Vibrance] are there too. Contrast, saturation, color temperature, bright areas, dark areas and vibrance go from -100 to 100, sharpness from 0 to 100. (The [Adjust] section of the adjust window, the thumbnail panel and Make a GIF › [More])
- Adjust just the areas you choose: up to 8 [Box] or [Ellipse] areas, with [Soft edge] to blur the border. (Top of the same [Adjust] section › [Only a part])
- The brightness curve can be changed. (5 key in the viewer › [Change the brightness formula yourself])
- Copy the adjustments of the screen or a thumbnail and paste them onto other thumbnails. (Right-click a thumbnail › [Copy adjustments], [Paste adjustments]; Shift+C and Shift+V in the album window)

### Album window
![Hovering over a thumbnail in the album window to preview saved scenes, then clicking to reopen one with its saved adjustments](docs/images/demo-album-hover.webp)

![The album window showing the Flowers and Pets folders together on one page, chosen in the folder tree](docs/images/together-en.webp)

- Photos and videos in a folder are laid out as a grid of thumbnails. Pick [Small tiles] 88, [Medium tiles] 120, [Large tiles] 164 or [Extra large tiles] 220 px, or enter your own size from 60 to 480 px. (Album window, bottom right [Thumbnail size])
- Tiles can be [9:16 tall] (the default), [3:4 tall] or [1:1 square]. Wide videos take several tiles so they show at their full width. (Settings › Browsing files)
- Sort by [Name], [Date modified], [Size], [Type] or [Order thumbnails were made], reverse the order, or [Shuffle]. You can also show only photos or only videos. (Album window, bottom-right sort button and [Format] at the top)
- Resting the mouse on a video thumbnail plays it from that scene for 5 seconds (adjustable from 1 to 3600). Opening a thumbnail starts playback at that scene. (Settings › Making thumbnails & new files)
- Several folders can be shown on one page. A set you view often can be kept with [Save this set]. (Ctrl+click in the folder tree, [＋ View together] at the end of the address bar)
- Find photos, videos and folders by name. Search [This folder] (with its subfolders), [All added folders] or [Whole PC], and [View all found together] gathers the folders found onto one page. (Magnifier at the top of the album window, Ctrl+F)
- [Whole PC] searches the whole computer when the free file search tool Everything is running, and the remembered folders when it isn't. (Search scope [Whole PC])
- Folders added to Album Player open and search from their remembered lists, so a sleeping external drive is not woken. (Right-click a folder in the folder tree › [Add to Album Player])
- Each folder's shuffle order and last viewed file are remembered after a restart (200 folders by default, 10–5000). The last 100 files you opened (10–2000) can be viewed again. (Folder tree [Recently viewed], Settings › Browsing files)
- Cut, copy, paste, rename (F2), send to the Recycle Bin (Delete) and undo the last move (Ctrl+Z). Files can also go to other apps through the Windows share window. (Right-click a thumbnail, [Windows Share])
- The installer and portable ZIP add [Open with Album Player] to File Explorer's right-click menu on first launch, and the app joins the [Open with] list for photos and videos. Your default apps are not changed, and the Explorer menu can be turned off. (Settings › Screen, language)

### Viewer and playback
![A video playing in the viewer, with its own thumbnails on the right](docs/images/player-en.webp)

- Right-click in the viewer and choose [Playlists and slideshow] to set the display time per photo. Videos play to the end. You can add files from multiple folders, drag to reorder them and save the list by name.
- [Show on TV] enters full screen and opens Windows Cast. Choosing a TV mirrors the whole screen, including other windows.
- Space plays and pauses, K and L go to the previous and next file, and D and F step one frame back and forward. (Viewer keys)
- ← and → skip 5 seconds, Ctrl+← and Ctrl+→ 30 seconds, Shift+← and Shift+→ 60 seconds, and Ctrl+Alt+← and Ctrl+Alt+→ 300 seconds. You can have 6–10 skips, each set from 0.1 to 3600 seconds. (Settings › Skipping)
- Z (normal speed), X (slower), C (faster) and V (2×) change the speed from 0.2× to 4× in steps of 0.1. (Viewer keys)
- A and S turn the picture a little (10° at a time, 1–45°), Alt+K turns it 90° to the right, and G lets you draw a line to straighten it. (Viewer keys, Settings › Viewer)
- Right-click the viewer or click [⋯] in the bottom row to see common actions and their shortcuts. You can choose which rows to show, including skipping and panning, in Settings.
- When a video ends, the viewer can [Loop], [Pause], go to the [Next file] (the default) or [Close the viewer]. Videos shorter than 3 minutes (0–60) count as GIFs and loop by default. (Settings › Viewer)
- Shift+, / Shift+. / Shift+/ move the audio 0.1 seconds earlier, later or back to normal. Subtitle timing moves in 0.5-second steps. N makes voices clearer. (Viewer keys)
- Subtitle files (.smi .sami .srt .ass .ssa .vtt) and subtitles inside the video are shown. The subtitle explorer lists the lines, with [Sync to the selected line], [Edit line] and [Save]. (Right-click the viewer screen › [Open the subtitle explorer])
- `,` saves the current frame as JPG (the default) or PNG, as it looks on screen with its adjustments by default. (Right-click the viewer screen › [Save as new JPG], Settings › Saving new files)
- The speaker used for sound is remembered for each monitor. (Settings › Viewer)
- Opens 12 photo formats (.jpg .jpeg .jfif .png .bmp .tif .tiff .gif .webp .heic .heif .avif) and 13 video formats (.mp4 .m4v .mov .mkv .webm .avi .wmv .mpg .mpeg .mts .m2ts .ts .3gp).

#### On older computers
- When a video stutters, a small window appears just above the playback bar. [Reduce lag] there applies the lag-reducing settings at once. (Also in the viewer's right-click controls)
- The size 4K videos are drawn at and the scenes a second they show both start at [Automatically]. When playback stutters, the frame rate drops from 60 to 40 to 30 (the lowest is 10–60, 30 by default). (Settings › Viewer › 4K & reducing stutter)
- Only 4K videos that stuttered on this computer get a monitor-sized playback copy, made while you aren't watching, which then plays in their place. The original is left as it is. (Settings › Viewer › 4K & reducing stutter)
- Video playback comes first when other programs are busy (on by default), and the playing video is protected before memory runs short (1024 MB by default). (Settings › Viewer)
- With videos playing in several windows, graphics load and read-ahead memory are shared out between the windows.

### Playlists and slideshows

- Open [Playlists and slideshow], choose [Add current file] or [Add photos and videos], drag to reorder and save the list under a name. Choose how long each photo stays on screen. Videos play to the end.
- Under HDR video brightness in Settings, adjust the curve to retain highlight detail. Use the display's peak brightness or enter a value manually. This applies only to HDR video.

### Video parts and photo cropping
![A part of a video marked on the playback bar in the viewer](docs/images/edit-en.webp)

- Click [Selection] to select from the current position to the end. Drag the handles on the playback bar or enter start and end times. You can also press `'` at each end.
- [Find gaps] marks silence, black frames and scene changes on the playback bar. Adjust thresholds in Settings.
- Once a part is set, [Throw this part away (\)] and [Keep only this part as a new file (])] appear in the same row. After a part is thrown away, the original goes to the Recycle Bin by default. (Viewer bottom row)
- Cutting starts as [Quick and exact]: it cuts right where you chose, makes again only a few seconds near each cut with the original's H.264 or HEVC, and copies the rest. A video that can't be cut that way is made [Exactly], and the notice says so. You can switch to [Quality as is, right away] or [Exactly (made again, takes long)]. (Settings › Saving new files)
- Collect several parts and make them one file with [Join into a new file]. Several videos can be joined into one too. (Viewer bottom row [Add this part]; choose two or more videos in the album window and right-click › [Join the videos] or J)
- [Save one by one] saves each added part as a new file of its own (the original name with _part1, _part2…). (The list of added parts)
- New videos can have [Even sound] (−16 LUFS at first) and [Less noise] (12 dB at first) turned on. Both start off, and their numbers can be typed in. They also apply when a GIF is made as MP4. (Settings › Saving new files, the list of added parts, the Make a GIF window)
- The subtitles turned on in the viewer (subtitle files and text subtitles inside the video) can be burned into the new video's picture. Off at first; every picture is made again and saved as MP4. Picture subtitles such as Blu-ray and DVD ones are not burned in. (Settings › Saving new files › [Burn subtitles into new videos])
- With [Crop edges], drag the edges or corners of a photo or video, specify a ratio and pixel size, or use [Trim black bars] to detect dark borders.
- [In app only] remembers the crop. [Save a copy] creates a new file. [Crop original] sends the previous file to the Recycle Bin and supports JPG and PNG photos and videos.
- Find the sharpest frame, or stack 3–25 nearby frames (7 by default) into one photo with less noise. (Right-click the viewer screen › [Sharp frame & multi-frame stack…], thumbnail panel [Sharpest scene])
- New files go to [A folder inside that folder] by default, or [Beside the file]. The original is kept as it is by default. (Settings › Saving new files)

### Making GIFs
<img src="docs/images/gif-en.webp" width="72%" alt="The Make a GIF window"> <img src="docs/images/gif-made.webp" width="25%" alt="A WebP made with Make a GIF">

- The file type can be GIF, WebP (the default) or MP4. (`[` in the viewer, or right-click the viewer screen › [Make a GIF])
- [Play style] can be [Loop], [Back and forth] or [Backward], with [Smooth loop], [Plays] and [Pause at the end] as well. (Make a GIF window)
- Size (long side) is 240–3840 px (1280 by default), 1–60 scenes a second (30 by default) and quality 1–100 (90 by default). 4K sizes and 60 scenes a second open up once allowed in Settings. (Make a GIF window, Settings › Making GIFs)
- With a [Size limit], the file is made to fit within it. [Put the sound in] works when the play style is [Loop]. (Make a GIF window)
- [Speed], [Flip] (left-right, up-down), [Crop], [Add text] (up to 200 characters), [Font] and [Quick look] are there to finish it. (Make a GIF window)
- A marked part can be saved as a new GIF right away, without opening the window. A GIF already made can be shrunk. (`;` in the viewer, right-click a thumbnail › [Make this moving picture smaller…])

### Similar photos and identical files
![Groups of nearly identical photos found in the Snapshots folder, with the one suggested to keep](docs/images/similar-en.webp)

- Choose where to look, or add every Album Player folder, then press [Find]. (Folder tree [Similar photos])
- Results are split into [Exactly the same files] and [Nearly the same photos]. How alike photos must be is [Strict], [Normal] or [Loose]. (Top row of Similar photos)
- Each group marks one photo as 'Suggested to keep': the most pixels first, then one with a thumbnail, then the one most like the rest, then the most recently modified.
- See two photos side by side. Thumbnails of a photo you don't keep move to the one you keep. (Double-click a thumbnail › [Compare side by side])
- Identical files can be tidied by choosing the folder to keep for each photo, or automatically. Delete sends the chosen files to the Recycle Bin. (Similar photos › [Tidy up…])

### Finding people by face
![Faces of the same person gathered in Find people by face](docs/images/faces-en.webp)

- Faces on your thumbnails are found and those that look alike are gathered. Files without a thumbnail of yours are looked at through their automatic thumbnails. (Album window bottom row [Tags] › [Find people by face…] › [Find faces])
- Faces are found on this computer with the face models included in the app (YuNet, SFace). Photos never leave the computer.
- A bar sets how alike two faces must be, from 'Loose' to 'Strict'. Move it toward Loose when one person is split into several groups, and toward Strict when different people are mixed. (Find people by face window)
- Naming a group puts a tag with that name on the originals of its thumbnails. (Find people by face window)
- Only thumbnails added since the last search can be looked at. (Find people by face window › [Find faces in new pictures])

### Tags
![The window for putting tags on the chosen thumbnails](docs/images/tags-en.webp)

- Several files can be tagged at once. (Right-click a thumbnail › [Tags…])
- Click a tag to put it on and click again to take it off. A tag on only some of the chosen files is shown as such. (Tag window)
- A tag belongs to the original, so every thumbnail of that original carries it. The original file is not touched.
- Every file with a tag can be gathered, whatever folder it is in. (Album window bottom row [Tags], #tag in the search box)
- Tags can be renamed or deleted. (Album window bottom row [Tags] › [Rename or delete tags…])

### External drives
![The list for ejecting external drives in the album window](docs/images/eject-en.webp)

- Remove external drives safely; you are told "You can unplug it now" when it's done. (Eject button at the top of the album window › [Eject], [Eject all])
- The drive is read in short bursts with pauses, so its light blinks. It helps find which of several drives is which, and nothing is written to any file. (Eject list › [Blink])
- Each drive shows its free space as "51.8GB / 931GB", and its Recycle Bin can be emptied. (Folder tree; right-click a drive › [Empty this drive's Recycle Bin])
- Resting the mouse on a thumbnail for 0.3 seconds (0–5) wakes the drive the file is on (on by default). (Settings › Browsing files › Read-ahead & waking drives)
- Dragging to another drive can [Ask each time] (the default), [Copy] or [Move], and copies can be checked against the original afterwards. (Settings › Browsing files)

### Queue and drive cooling
![The queue window with a paused copy](docs/images/queue-en.webp)

- Moves, copies and new files across several drives wait in one queue. Everything or each job can be paused. (Queue window [Pause all], [Pause])
- Big moves can stop to let the drive cool (on by default): it rests at 55° (40–75°) until it cools to 45° (30–65°), then goes on. It can also start again at once. (Settings › Queue › Drive cooling, queue window [Resume now])
- You can choose when new files are made. By default they are made after the video is closed in the viewer, and they can also wait until you start them yourself. (Settings › Queue) In manual mode, [Start all] runs slowly during playback and returns to normal speed when paused or closed.
- Set how much CPU making files may use while a video plays (5% by default, 1–100%) and the CPU use above which making pauses (70% by default, 10–100%). (Settings › Queue)

### Settings and formulas
![The Formulas page of Settings](docs/images/formulas-en.webp)

- Finding a setting ignores spaces and capitals, and also finds settings by their old names. (Settings, [Find a setting] at the top, Ctrl+F)
- The 32 formulas the app uses are gathered in five groups: brightness and color, 4K and playback lag, read-ahead, memory and drive cooling, similar photos and faces, and choosing and cropping automatic thumbnails. Each card's values can be changed. (Settings › Formulas, [Tune numbers] on each card)
- Number settings can be typed in directly and are kept within each setting's range. A value heavier than the default is marked as one that may cause lag. (Each number box in Settings)
- Change the viewer's keys, and give one action several keys with [+]. Esc, F1 and F11 cannot be changed. The keys of every window can be seen at once. (Settings › Change shortcuts, All shortcuts)
- The app comes in 5 languages (한국어, English, 日本語, 简体中文, 繁體中文) and follows the Windows language at first. Text and button size can be set from 70 to 200%. (Settings › Screen, language)
- The album window follows Windows at first and the viewer starts dark; each can be Light, Dark or Follow Windows. (Settings › Screen, language)
- Write in the feedback box and press [Send]: only that text goes to MuDawn. The reply email can stay empty, and [Add the error log] adds an error record with file and folder names and paths removed. (Bottom of the folder tree)
- Thumbnails, tags, added folders, settings and face records go into one .zip file, without originals, AI models or API keys. Restoring can merge with your current records or roll everything back to the backup. (Settings › Records › [Create backup…], [Restore from backup…])

### Optional AI features
![Settings › AI connection (optional) › Upscale & erase (local & API)](docs/images/ai-en.webp)

- All AI features are off at first. Turn on only the ones you want. (Settings › AI connection (optional))
- You can connect a ChatGPT subscription sign-in (OpenAI's official 'Sign in with ChatGPT'), Anthropic (Claude), OpenAI, Google Gemini, DeepSeek, Grok (xAI), OpenRouter, or a custom OpenAI-compatible server such as local Ollama. API keys are encrypted with Windows DPAPI and kept apart. (Settings › AI connection (optional))
- Ask how to do something or change settings in plain words, then apply them with [Apply suggestions]. (Settings › AI connection (optional) › [Ask AI directly])
- Without connecting anything, a guide to the controls, settings and current shortcuts can be copied or saved as a .md file to paste into the AI you already use. (Settings › Getting started › [Ask my AI])

### Run AI tasks on several files

- Right-click photos or videos and open [AI tasks]. Choose a task or describe it in chat. Follow progress in the AI queue.
- Local tasks include restoring faded colors, enlarging a photo 2×, interpolating frames for smoother motion and extracting dialogue.

- Free local models are downloaded only when you want them: Real-ESRGAN (MIT, 2× and 4×, about 43 MB) raises quality, and LaMa ONNX (Apache 2.0, about 198 MB) erases text and objects, both on your own PC. Results are new files whose names end in `_upscale` or `_erased`. (Right-click the viewer screen › [Upscale photo / video], [Erase text or objects])
- Text on videos can be erased by filling from surrounding colors, rebuilding the background from nearby frames, the local LaMa model, or an external AI API. The first three are free and offline. (Right-click the screen of a video in the viewer › [Erase text or objects])
- External editing APIs can use fal.ai, Replicate, or your connected OpenAI or Gemini key. Before anything is sent, the app shows what will be sent and an estimated cost. (Settings › AI connection (optional) › Photo & video AI editing (optional))

---

<details>
<summary>Installation, Startup &amp; System Requirements (including Windows SmartScreen warning)</summary>

### Requirements
- Windows 10 (version 2004) or later, 64-bit (x64)
- Installer (`AlbumPlayer-Setup.exe`) about 150 MB, portable ZIP (`AlbumPlayer-Windows.zip`) about 195 MB, about 426 MB after installation or extraction (includes libmpv, FFmpeg, and face search models)

### Option 1: Install with the installer
1. Download and run [AlbumPlayer-Setup.exe](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Setup.exe).
2. Installs into the current user's folder (`%LOCALAPPDATA%\Programs\AlbumPlayer`) without administrator privileges, and adds Start Menu (and optional Desktop) shortcuts.
3. Ready to run right after installation, with built-in one-click automatic updates.

### Option 2: Use the portable ZIP
1. Download [AlbumPlayer-Windows.zip](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Windows.zip).
2. Right-click the ZIP file, choose [Extract All...] to unpack every file, and then run `AlbumPlayer.exe`.
3. Running `AlbumPlayer.exe` directly from inside the ZIP will not work because its companion files are not unpacked beside it. To launch from the Desktop, keep `AlbumPlayer.exe` in the extracted folder and create a shortcut.

### If Windows shows a security warning on first launch
The GitHub release does not carry a paid code-signing certificate, so Windows (Microsoft Defender SmartScreen) may display a warning on first launch.

Click [More info] and then click the [Run anyway] button that appears below. On a work or school PC, an administrator may restrict this button.

</details>

<details>
<summary>Automatic Updates · Records Location · Uninstalling · Moving to Microsoft Store</summary>

### Automatic updates (Installer &amp; Portable ZIP)
- When a new version is released, a notice appears at the bottom right of the album window. You can click [See what's new] to check the changes and download size, or click [Update now] to begin right away.
- The updater verifies the RSA-SHA256 signature, downloads only the changed files, and applies them automatically when you click [Restart now]. If the new version fails to start, it rolls back automatically to the previous version.
- To update manually, run the new `AlbumPlayer-Setup.exe` over your installation, or close the app and extract the new ZIP over your existing folder. Update notices can be turned off under [Settings &amp; Guide] › [Screen, language].

### Where thumbnails and tags are stored
- Thumbnails, tags, and settings are stored together in `%LOCALAPPDATA%\AlbumPlayer` ([Settings &amp; Guide] › [Records] › [Open the records folder]).
- Deleting the app folder leaves the records folder intact, and original photos and videos are never deleted.

### Uninstalling completely
- **Installer version**: Open Windows [Settings] › [Apps] › [Installed apps] and uninstall **Album Player**. Program files along with any registered file associations and Explorer menu entries are cleaned up automatically.
- **Portable ZIP**: The Explorer context menu and the [Open with] list entry are added when the app first starts, so deleting only the app folder leaves them behind. Before deleting the app folder, hold `Shift`, right-click `AlbumPlayer.exe`, choose [Copy as path], press `Win + R`, paste, append ` --unregister-video`, and press Enter; this removes the Explorer menu, the [Open with] entry and any file associations. Then delete the app folder and shortcuts.
- To also remove thumbnails and tags, delete `%LOCALAPPDATA%\AlbumPlayer`. Keep this folder if you plan to move to the Microsoft Store version later.

### Moving to the Microsoft Store version
- If you install the Microsoft Store version after using the GitHub version, it imports your thumbnails, tags, and settings once automatically on first start (while the GitHub version is closed and the Store version is empty).
- The GitHub version's records are left intact, and the two versions store records separately afterward. Uninstalling the Store version also removes its records.

</details>

<details>
<summary>Privacy &amp; Internet Use (Privacy Policy)</summary>

No accounts, no ads, and no usage tracking. During normal use, photos, videos, file names, folder paths, and face data never leave your PC. The internet is used only for the update check and for features you press or turn on (feedback, AI model downloads, external AI connections).

Full details are in [PRIVACY.md](PRIVACY.md#english).

</details>

<details>
<summary>Building from Source</summary>

### Prerequisites
- Windows 10/11 64-bit (x64)
- .NET 10 SDK
- Visual Studio Build Tools (Desktop development with C++ workload, MSVC x64 tools, Windows SDK — required for Native AOT linking and building the Explorer menu DLL)

### Build commands
After cloning the repository, run the following command inside the `GanJik` folder:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

By default, this runs a Release Native AOT build and outputs `GanJik\app\AlbumPlayer.exe`. Without the MSVC C++ linker, you can build ReadyToRun using `-Mode r2r`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Mode r2r
```

Third-party binaries (libmpv, FFmpeg, libjpeg-turbo, ONNX Runtime, and face models) are not included in this repository. If placed in `.mpv\`, `.ffmpeg\bin\`, `.jpeg\`, and `.ai\`, `build.ps1` copies them automatically. Sources and versions are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

</details>

<details>
<summary>Feedback &amp; License</summary>

### Feedback
- Write in the box at the bottom of the folder tree in the album window and click [Send]. No account is required.
- To report a problem, press `B` in the album window or right-click an empty area and select [Report a problem].
- If you have a GitHub account, you can also open an entry under **Issues** in this repository.

### License
Album Player's source code is published by MuDawnLab under the [PolyForm Shield License 1.0.0](LICENSE).

- You may read, modify, and use the source code freely for personal or general business purposes.
- You may not use the software to build, distribute, or sell a competing product.
- Future paid features may be provided as separate closed-source modules.

Included open-source programs and fonts are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) or inside the app under [Settings &amp; Guide] › [Version and what's new] › [Open-source licenses].

Demo videos and photos: [Pexels](https://www.pexels.com/) · Authors and pages: [docs/pexels-credits.md](docs/pexels-credits.md)

</details>
