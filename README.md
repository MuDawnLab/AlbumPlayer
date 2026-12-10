# 앨범 플레이어 (Album Player)

Windows에서 사진과 영상을 관리·재생·편집하는 갤러리 겸 플레이어입니다.
구형 기기, 다수의 외장하드 등의 특수한 환경에서도 쾌적하게 사용할 수 있습니다.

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

원하는 기능이나 불편한 부분이 있으시다면, 앱 내에서 적고 보내기 버튼만 누르면 해결될 수 있습니다.

다른 이용자에게 영향이 가지 않도록 옵션에 추가되므로 어떤 것이든 부담없이 요청할 수 있습니다. 기존에 있는 많은 옵션도 사용자분들께서 원해서 넣은 것입니다.

불가능한 경우 업데이트 공지에 구체적인 이유를 기재합니다.
만약 이메일 주소를 입력하신다면 그곳으로도 보내드립니다.

모든 앱의 소스코드는 GitHub에서 볼 수 있습니다.
활용된 계산식은 앱 안에서 볼 수 있으며, 수치도 조정할 수 있습니다.

## 기능

### 관리와 썸네일
![뷰어창에서 썸네일 만들기](docs/images/thumbnail-ko.webp)

- **개수 제한 없는 썸네일**: 파일을 보관하는 이유를 한눈에 볼 수 있는 장면 썸네일을 한 파일당 원하는 만큼 만들 수 있습니다. 마우스를 올리면 그 장면부터 움직이고, 클릭하면 그 시점부터 바로 재생됩니다.
- **보정·구도 연동**: 썸네일을 만들 때 적용한 색 보정, 회전, 확대가 원본 파일을 재생할 때도 그대로 적용되도록 할 수 있습니다.
- **오프라인 자동 썸네일**: 영상이나 폴더를 오른쪽 클릭해 내용 파악용 자동 썸네일(1–4장)을 오프라인으로 만들 수 있습니다. 영상을 한 번에 훑어 장면을 나누고, 오래 나오는 장면과 서로 다른 장면, 자주 나오는 인물을 먼저 고릅니다. 가로로 긴 영상은 칸 1–3개 모양에 맞춰 중요한 곳을 자르고, 고른 영상은 묻지 않고 바로 만듭니다.
- **태그 · 얼굴 찾기 · 비슷한 사진 정리**: 태그와 메모, 오프라인 얼굴 모델(YuNet + SFace) 기반 얼굴 찾기, 비슷한 사진 묶어 정리하기를 지원합니다.
- **기록 백업 · 복원**: 썸네일·태그·추가한 폴더·설정을 `.zip` 파일 하나로 백업할 수 있습니다. 복원할 때는 지금 기록과 합치거나 백업 시점으로 통째로 되돌릴 수 있습니다.
- **탐색기에서 바로 열기**: 처음 켤 때 탐색기 오른쪽 클릭 메뉴에 [앨범 플레이어로 열기]가 들어가고, 사진·영상의 [연결 프로그램] 목록에도 들어갑니다. 기본 앱은 바꾸지 않으며, 탐색기 메뉴는 설정에서 끌 수 있습니다.

### 재생과 구형 기기 최적화
![뷰어창에서 영상 재생](docs/images/player-ko.webp)

- **구형 기기 기준 설계**: 테스트 기기는 i5-8세대, 8GB 메모리, 내장 그래픽 노트북입니다. 이러한 환경에서도 동영상 여러 개를 동시에 재생하면서 쾌적하게 사용할 수 있게 만들었습니다.
- **4K·AV1 재생과 [렉 줄이기]**: 구형 기기에서 4K나 AV1 영상이 버벅이면 재생바 위 구석에 작은 창이 뜨고, 그 창이나 오른쪽 클릭 조작 창의 [렉 줄이기] 한 번으로 완화 설정을 자동 적용할 수 있으며, 재생이 어려운 파일은 변환 사본이 대신 재생되게 할 수 있습니다.
- **다른 작업 중 렉 완화 · 소리 싱크**: AI 코딩 등 다른 프로그램을 돌리면서 동영상을 볼 때 렉을 줄이는 설정과, 재생 중 어긋난 소리 싱크를 뷰어 안에서 바로 맞추는 기능을 제공합니다.
- **다중 창 자원 배분**: 창을 여러 개 띄워 재생할 때 그래픽 카드(GPU) 부하와 미리 읽기 메모리를 창별로 자동 배분합니다.

### 뷰어 안에서 바로 하는 편집과 보정
다른 창으로 이동하지 않고 파일을 보면서 몇 초 만에 작업할 수 있습니다.

![같은 장면을 밝기 0과 '어두운 곳 자세히 보기' +80으로 나란히 비교](docs/images/brightness-ko.webp)

- **동영상 구간 편집**: 필요 없는 부분을 삭제하거나 원하는 구간만 골라 이어 붙일 수 있습니다.
- **사진 자르기 · 움짤 만들기**: 사진 자르기와 동영상 구간 움짤(GIF, WebP, MP4) 만들기를 지원합니다.
- **5가지 밝기와 색 보정**: 5가지 밝기 방식과 밝은 곳·어두운 곳, 생동감·대비·채도·선명하게를 조절하고, 보정을 적용한 새 파일로 저장할 수 있습니다.
- **가장 선명한 장면 · 겹쳐 저장**: 동영상에서 가장 선명한 장면을 찾아 옮기거나, 앞뒤 여러 장면을 겹쳐 노이즈가 적은 사진 한 장으로 저장할 수 있습니다.

<img src="docs/images/gif-ko.webp" width="72%" alt="움짤 만들기 창"> <img src="docs/images/gif-made.webp" width="25%" alt="움짤 만들기로 만든 WebP">

### 선택적 AI 기능 (무료 로컬 모델 · 외부 연결)
기본값은 모두 꺼짐(오프라인)이며, 원할 때만 필요한 기능을 선택해 사용할 수 있습니다.
- **무료 로컬 AI 모델 (원할 때만 내려받기)**: 사진·짧은 영상 화질 높이기(Real-ESRGAN)와 사진·영상 글자·워터마크 지우기(LaMa ONNX)를 추가 비용 없이 내 컴퓨터에서 오프라인으로 실행할 수 있습니다. 동영상 글자 지우기는 모델 없이 바로 쓰는 오프라인 보간과 앞뒤 장면 배경 복원도 지원합니다.
- **외부 AI 연결 (도우미 · 자막 번역)**: ChatGPT 구독 로그인 또는 API 키(OpenAI, Claude, Gemini, DeepSeek, Grok, OpenRouter, 로컬 Ollama 등 OpenAI 호환 서버)를 연결해 앱 안 AI 도우미와 자막 번역을 쓸 수 있습니다. 자막 번역만 별도 AI로 분리하고, 긴 자막은 번역 전 등장인물과 말투를 먼저 파악해 번역할 수 있습니다.
- **음성으로 자막 자동 생성**: Deepgram, Groq, OpenAI Whisper 또는 로컬 whisper.cpp 호환 서버를 연결해 영상의 말소리만으로 자막을 만들고 조각별로 즉시 저장할 수 있습니다.
- **외부 화질 높이기 · 글자 지우기 API**: 클라우드 처리가 필요할 때만 fal.ai, Replicate 또는 연결해 둔 OpenAI·Gemini 키를 선택할 수 있으며, 실행 전 전송 내용과 예상 비용 안내를 먼저 보여 줍니다.

### 여러 외장하드와 검색
![외장하드 꺼내기](docs/images/eject-ko.webp)

- **통합 대기열**: 여러 드라이브에 걸친 파일 이동·복사·인코딩 작업을 하나의 대기열로 관리하며, 일시정지할 수 있습니다. 언제·얼마나 빨리 만들지와 하드 식히기는 설정의 '대기열' 장에서 한곳에 정할 수 있습니다.
- **외장하드 편의 기능**: 실제 드라이브 위치를 확인하는 반짝거리기, 안전한 연결 끊기, 대용량 이동 시 드라이브 발열을 줄이는 속도 조절을 지원합니다.
- **잠든 하드를 깨우지 않는 검색**: 절전 상태인 외장하드를 깨우지 않고 기록된 목록에서 검색할 수 있으며, 검색 범위(현재 폴더 · 하위 폴더 · 전체)를 선택할 수 있습니다.

### 공개된 계산식과 자유로운 설정
- **32개 계산식 공개 및 수치 조정**: 밝기·색 보정, 동적 해상도, 다중 창 GPU·메모리 배분, 썸네일 캐시, 외장하드 대기·냉각, 검색 관련도, 자동 썸네일 고르기·자르기 등 앱 내부 계산식 32개를 설정창의 [계산식] 항목에 모두 공개하며, 수치를 직접 조정할 수 있습니다.
- **단축키와 숫자 직접 입력**: 모든 단축키를 변경할 수 있고 한 동작에 여러 단축키를 지정할 수 있습니다. 설정값은 불필요한 상·하한 없이 숫자를 직접 입력할 수 있으며, 부작용이 있는 경우 안내만 합니다.
- **5개 언어와 AI용 사용법 문서**: 한국어, English, 日本語, 简体中文, 繁體中文을 지원하며, 앱 사용법 전체를 정리한 AI용 마크다운 문서(`docs/앨범 플레이어 사용법 (AI용).md`, `.en.md`)를 함께 제공합니다.

---

<details>
<summary>설치·실행 안내 및 시스템 사양 (처음 켤 때 Windows 보안 경고 포함)</summary>

### 필요한 것
- Windows 10(버전 2004) 이상, 64비트(x64)
- 설치 파일(`AlbumPlayer-Setup.exe`) 약 149MB, 무설치 ZIP(`AlbumPlayer-Windows.zip`) 약 192MB, 설치·압축 해제 후 약 420MB (libmpv, FFmpeg, 얼굴 찾기 모델 포함)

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

자세한 내용은 [개인정보처리방침](https://mudawnlab.com/privacy/)에서 확인할 수 있습니다.

- 계정, 광고, 사용 기록 추적이 없으며, 기본 사용에서 사진·영상·파일 이름·폴더 경로·얼굴 정보는 이 컴퓨터 밖으로 나가지 않습니다.
- 인터넷은 사용자가 쓰거나 켜 둔 기능에서만 사용합니다.
  - **새 버전 확인**: 켤 때마다 GitHub에서 최신 버전 번호만 확인합니다. 설정에서 끌 수 있습니다.
  - **의견 보내기**: 글을 적고 [보내기]를 눌렀을 때만 입력한 내용(과 답장을 원해 적은 이메일)을 Google Forms로 보냅니다.
  - **무료 로컬 AI 모델 내려받기**: 사용자가 직접 내려받기를 눌렀을 때만 공식 배포처(GitHub · Hugging Face)에서 모델 파일을 받습니다.
  - **외부 AI 연결 · 자막 생성**: 사용자가 직접 연결해 실행할 때만 선택한 서버로 질문 글, 자막 텍스트, 영상 기술 정보 또는 음성(오디오)을 보냅니다.
  - **외부 화질 높이기 · 글자 지우기 API**: 사용자가 외부 API를 선택해 실행할 때만 해당 사진 또는 짧은 영상 구간을 선택한 서버로 보냅니다.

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
It runs comfortably even in special setups such as older hardware or many external hard drives.

It runs offline by default. Only when you want to, you can download free local AI models or connect a ChatGPT subscription or API key for editing, subtitle generation, translation, and more.

You can download the installer or portable ZIP below and use it right away, or build directly from the source code in this repository ([PolyForm Shield License 1.0.0](LICENSE)).

![Photos and videos as thumbnails in the album window](docs/images/album-en.webp)

- **Direct download (Windows 10/11 64-bit)**
  - **Installer**: [AlbumPlayer-Setup.exe](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Setup.exe) (run to install · no admin privileges required · supports automatic updates)
  - **Portable ZIP**: [AlbumPlayer-Windows.zip](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Windows.zip) (extract all files and run `AlbumPlayer.exe` · supports automatic updates)
  - If Windows shows a security warning on first launch, click [More info] → [Run anyway].
- License and notices: [LICENSE](LICENSE) · [CONTRIBUTING.md](CONTRIBUTING.md) · [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

## About MuDawn

If there is a feature you want or anything inconvenient, you can write it inside the app and press Send to have it addressed.

New requests are added as options so they do not affect other users, so you can ask for anything without hesitation. Many of the existing options were added because users asked for them.

If a request is not possible, the specific reason is written in the update notes.
If you enter an email address, a reply will be sent there as well.

The source code for all apps is available on GitHub.
The formulas used in the app can be viewed inside the app, and their values can be adjusted.

## Features

### Organization & Thumbnails
![Making a thumbnail in the viewer](docs/images/thumbnail-en.webp)

- **Unlimited thumbnails**: Create as many scene thumbnails per file as you want so you can see at a glance why you kept it. Hover to preview motion from that scene, and click to start playback from that exact point.
- **Linked adjustments & framing**: Color adjustments, rotation, and zoom applied when creating a thumbnail can also carry over automatically when playing the original file.
- **Offline auto-thumbnails**: Right-click videos or a folder to generate 1–4 overview thumbnails per video completely offline. The app reads each video in one pass, splits it into scenes, and favors long-running scenes, scenes that differ from each other, and the person who appears most. Wide videos are cropped around the important area to fit 1–3 tiles, and selected videos start right away without a prompt.
- **Tags · Face search · Similar photo cleanup**: Supports tags and notes, offline face search (YuNet + SFace), and grouping similar photos for cleanup.
- **Record backup & restore**: Back up thumbnails, tags, added folders and settings to a single `.zip` file. When restoring, you can merge with your current records or roll everything back to the backup.
- **Open from File Explorer**: On first launch, [Open with Album Player] is added to File Explorer's right-click menu, and the app joins the [Open with] list for photos and videos. Your default apps are not changed, and the Explorer menu can be turned off in Settings.

### Playback & Older Hardware Optimization
![Playing a video in the viewer](docs/images/player-en.webp)

- **Designed around older hardware**: The test machine is an 8th-gen Intel i5 laptop with 8 GB of RAM and integrated graphics. The app is built to stay responsive on this hardware even while playing multiple videos at once.
- **4K & AV1 playback with [Reduce lag]**: When 4K or AV1 playback stutters on older hardware, a small notice appears above the playback bar, and one click on [Reduce lag] there or in the right-click controls applies mitigation settings automatically. For hard-to-decode files, you can also play a transcoded copy in place of the original.
- **Background workload mitigation & audio sync**: Includes settings to avoid stuttering while running other programs such as AI coding tools, plus in-viewer audio sync adjustment when sound drifts during playback.
- **Multi-window resource allocation**: Automatically balances GPU load and read-ahead memory across windows when multiple viewers are open.

### In-Viewer Editing & Adjustments
Edit in a few seconds while viewing a file, without switching to another window.

![The same scene at brightness 0 and with the dark areas brought out (+80), side by side](docs/images/brightness-en.webp)

- **Video segment editing**: Remove unwanted parts or select multiple segments and join them into one file.
- **Photo cropping & animated clips**: Crop photos and export video segments as animated GIF, WebP, or MP4 clips.
- **Five brightness modes & color adjustments**: Adjust 5 brightness modes along with highlights, shadows, vibrance, contrast, saturation, and sharpness, and save a new file with the adjustments applied.
- **Sharpest frame & multi-frame stack**: Find the sharpest frame in a video and jump to it, or stack several nearby frames into one low-noise photo.

<img src="docs/images/gif-en.webp" width="72%" alt="The Make a GIF window"> <img src="docs/images/gif-made.webp" width="25%" alt="A WebP made with Make a GIF">

### Optional AI Features (Free Local Models & External Connections)
All AI features are off by default (offline). You can enable only the parts you want to use.
- **Free local AI models (download on demand)**: Run photo and short-video upscaling (Real-ESRGAN) and photo/video text and watermark removal (LaMa ONNX) offline on your own PC at no extra cost. Video text removal also includes offline surrounding-pixel interpolation and surrounding-frame background restoration with no model download required.
- **External AI connection (assistant & subtitle translation)**: Connect a ChatGPT subscription sign-in or an API key (OpenAI, Claude, Gemini, DeepSeek, Grok, OpenRouter, or OpenAI-compatible servers such as local Ollama) for the in-app assistant and subtitle translation. Subtitle translation can use a separate AI, and long subtitles can be analyzed for speakers and tone before translating.
- **Automatic speech-to-subtitles**: Connect Deepgram, Groq, OpenAI Whisper, or a local whisper.cpp-compatible server to generate subtitles directly from speech and save them chunk by chunk.
- **External upscale & erase APIs**: When cloud processing is needed, you can select fal.ai, Replicate, or your saved OpenAI/Gemini key. Before running, the app shows what will be sent and an estimated cost notice.

### Multiple External Drives & Search
![Ejecting external drives](docs/images/eject-en.webp)

- **Unified queue**: Manage file moves, copies, and encoding across multiple drives in a single pausable queue. When and how fast to make files, along with drive cooling, are set in one place on the Queue page in Settings.
- **External drive tools**: Blink an external drive to identify its physical unit, disconnect safely, and throttle large transfers to reduce drive heat.
- **Search without waking sleeping drives**: Search recorded listings without waking drives in sleep mode, and choose the search scope (current folder · subfolders · everything).

### Open Formulas & Flexible Settings
- **32 open formulas with numeric tuning**: All 32 internal formulas (brightness and color adjustment, dynamic resolution, multi-window GPU and memory allocation, thumbnail caching, external drive sleep and cooling, search relevance, choosing and cropping automatic thumbnails, and more) are shown under [Formulas] in Settings and can be tuned directly.
- **Custom shortcuts & direct numeric input**: Every shortcut can be customized, and multiple shortcuts can be assigned to one action. Numeric settings accept direct input without artificial caps and simply note possible side effects.
- **5 languages & AI usage guides**: Supports 한국어, English, 日本語, 简体中文, and 繁體中文, and ships with complete Markdown usage guides written for AI assistants (`docs/앨범 플레이어 사용법 (AI용).md`, `.en.md`).

---

<details>
<summary>Installation, Startup &amp; System Requirements (including Windows SmartScreen warning)</summary>

### Requirements
- Windows 10 (version 2004) or later, 64-bit (x64)
- Installer (`AlbumPlayer-Setup.exe`) about 149 MB, portable ZIP (`AlbumPlayer-Windows.zip`) about 192 MB, about 420 MB after installation or extraction (includes libmpv, FFmpeg, and face search models)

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

Full details are available in the [Privacy Policy](https://mudawnlab.com/privacy/#en).

- No accounts, no ads, and no usage tracking. During normal use, photos, videos, file names, folder paths, and face data never leave your PC.
- The internet is used only for features you trigger or leave enabled:
  - **Update check**: Checks GitHub for the latest version number on startup. Can be disabled in settings.
  - **Feedback**: Sends only what you write (and any optional email address you enter for a reply) to Google Forms when you click [Send].
  - **Free local AI model download**: Downloads model files from their official sources (GitHub and Hugging Face) only when you explicitly click download.
  - **External AI connection &amp; subtitle generation**: Sends prompt text, subtitle text, technical video metadata, or audio only to the server you connect and invoke.
  - **External upscale &amp; erase APIs**: Sends the selected photo or short video clip only when you explicitly choose and run an external API.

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
