# 앨범 플레이어 (Album Player)

사진과 영상 파일을 관리하는 앨범이며, 이것을 바로 재생하는 Windows 플레이어입니다. [MuDawn](https://mudawnlab.com)에서 만듭니다.

이 저장소에는 앨범 플레이어의 소스 코드가 들어 있습니다([PolyForm Shield License 1.0.0](LICENSE)). 코드를 받아 직접 빌드하거나, 아래 링크에서 설치 파일·무설치 ZIP을 받아 바로 사용할 수 있습니다.

- **바로 받기 (Windows 10/11 64비트)**
  - **설치 파일 (권장)**: [AlbumPlayer-Setup.exe](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Setup.exe) (관리자 권한 불필요 · 자동 업데이트 지원)
  - **무설치 ZIP**: [AlbumPlayer-Windows.zip](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Windows.zip) (압축 풀어 바로 실행 · 자동 업데이트 지원)
- 공식 홈페이지: https://mudawnlab.com
- 앨범 플레이어 소개: https://mudawnlab.com/album-player/
- 개인정보처리방침: https://mudawnlab.com/privacy/
- 라이선스: [LICENSE](LICENSE) · [CONTRIBUTING.md](CONTRIBUTING.md) · [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

[English below](#album-player)

## MuDawn 소개

> 원하는 기능이나 불편한 부분이 있다면
> 앱 내에서 적고 보내기 버튼만 누르면 해결될 수 있습니다.
>
> 다른 이용자에게 영향이 가지 않도록 옵션에 추가되므로 어떤 것이든 요청할 수 있습니다.
> 기존에 있는 많은 옵션도 다른 이용자들이 원해서 넣은 것입니다.
>
> 불가능한 경우 업데이트 공지에 구체적인 이유를 기재합니다.
> 만약 이메일 주소를 입력하신다면 그곳으로도 보내드립니다.
>
> 소스코드는 Github에 공개합니다.
>
> 앱 안에서는 활용된 계산식을 볼 수 있고 수치도 조정할 수 있습니다.

## 특징

테스트 기기는 i5-8세대, 8GB 메모리, 내장 그래픽 등 구형 노트북입니다. 이러한 환경에서도 동영상 여러 개를 동시에 재생하면서 쾌적하게 사용할 수 있게 만들었습니다.

- **썸네일과 자동 썸네일**: 이 파일을 삭제하지 않는 이유를 한눈에 볼 수 있는 썸네일을 개수 제한 없이 만들 수 있습니다. 마우스를 올리면 그 장면부터 움직이고, 클릭하면 그 부분부터 재생됩니다. 썸네일을 만들 때 적용한 보정값, 회전, 확대가 원본 재생 시에도 바로 적용되도록 할 수 있으며, 영상 여러 개나 폴더를 오른쪽 클릭해 100% 오프라인으로 내용 파악용 자동 썸네일(1–4장)을 한꺼번에 만들 수도 있습니다.
- **4K 재생과 렉 줄이기**: 4K 파일을 보유하고 있지만 기기가 구형인 경우, 원활하게 볼 수 있도록 여러 방법을 선택할 수 있습니다. 재생 중 버벅임이 생기면 재생바의 [렉 줄이기] 버튼 한 번으로 렉 줄이기 설정을 자동 적용할 수 있고, AV1처럼 구형 기기에서 재생이 어려운 파일은 변환 사본이 대신 재생되게 할 수 있습니다.
- **다른 작업 중 렉 완화 및 소리 싱크**: AI 코딩 등 다른 앱을 돌리면서 동영상을 재생할 경우, 렉이 걸리지 않도록 다양한 설정을 조절할 수 있습니다. 재생 중 소리가 어긋나는 영상은 뷰어창에서 바로 소리 싱크를 맞출 수 있습니다.
- **밝기와 계산식**: '밝기'는 5가지 종류가 있습니다. 이에 관한 계산식이 설정창의 '계산식' 항목에 모두 공개되어 있으며, 방식과 보정 수치를 자유롭게 바꿀 수 있습니다.
- **여러 외장하드와 검색 범위**: 다수의 외장하드를 사용하는 사람에게 편리한 기능이 많습니다. 일시정지가 가능한 통합 대기열, 하드 위치 확인용 반짝거리기, 안전한 연결 끊기, 잠들어 있는 하드를 깨우지 않는 전체 검색과 검색 범위 선택(현재 폴더·하위 폴더·전체)을 지원합니다.
- **단축키**: 모든 단축키는 변경할 수 있으며, 1개의 동작에 여러 개의 단축키를 설정할 수도 있습니다.
- **숫자 직접 입력**: 설정값은 숫자를 직접 입력할 수 있습니다. 불필요한 상한 및 하한을 두지 않으며, 부작용이 있는 경우 친절하게 안내만 합니다.
- **오프라인·언어·선택적 AI·자막**: 계정과 광고 없이 기본 100% 오프라인으로 동작하며, 5개 언어(한국어, English, 日本語, 简体中文, 繁體中文)를 지원합니다. 원하는 경우에만 본인의 API 키(Gemini, OpenAI, Claude, DeepSeek, Groq, Deepgram, 로컬 Ollama 등)를 연결해 AI 도우미, 자막 자동 생성(조각별 즉시 저장), 번역 전용 AI 분리를 쓸 수 있고, 이때도 사진·영상 원본 파일은 외부로 보내지 않습니다. 앱 사용법 전체를 정리한 AI용 마크다운 문서(`docs/앨범 플레이어 사용법 (AI용).md`, `.en.md`)도 함께 제공합니다.

## 파일을 보며 다른 창으로 이동하지 않고 몇 초 만에 할 수 있는 것

- 동영상에서 필요 없는 부분 삭제하기 (원하는 구간만 골라 이어 붙이기 포함)
- 사진 자르기
- 썸네일 만들기
- 움짤 만들기 (GIF, WebP, MP4)
- 보정 및 변경한 새 파일 만들기

현재 간편한 보정 및 편집 기능이 있으며, 원하는 기능을 말씀해 주시면 넣을 수 있습니다.

## 필요한 것

- Windows 10(버전 2004) 이상, 64비트(x64)
- 설치 파일(`AlbumPlayer-Setup.exe`)은 약 148MB, 무설치 ZIP(`AlbumPlayer-Windows.zip`)은 약 192MB이며, 설치·압축 해제 후 약 418MB입니다. 영상 재생기(libmpv), FFmpeg, 얼굴 찾기 모델이 함께 들어 있습니다.

## 받고 켜기

### 방법 1: 설치 파일로 설치하기 (권장)

1. [AlbumPlayer-Setup.exe](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Setup.exe)를 받아 실행합니다.
2. 관리자 권한 없이 현재 사용자 폴더(`%LOCALAPPDATA%\Programs\AlbumPlayer`)에 설치되며, 시작 메뉴(원하면 바탕 화면에도) 바로 가기가 생깁니다.
3. 설치가 끝나면 바로 실행할 수 있습니다. 설치판도 앱 안에서 원클릭 자동 업데이트를 지원합니다.

### 방법 2: 무설치 ZIP으로 쓰기

1. [AlbumPlayer-Windows.zip](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Windows.zip)을 받습니다.
2. 받은 ZIP 파일을 오른쪽 클릭하고 [압축 풀기...]를 누릅니다. 열린 창에서 [압축 풀기]를 누릅니다.
3. 풀린 폴더에서 `AlbumPlayer.exe`를 두 번 눌러 실행합니다.

ZIP 파일을 연 채로 그 안에서 바로 실행하면 필요한 파일이 옆에 없어 켜지지 않습니다. 그때는 압축을 전부 풀라는 안내가 뜹니다. 바탕 화면에서 실행하려면 `AlbumPlayer.exe`는 그 폴더에 그대로 두고 바로 가기를 만들면 됩니다.

## 처음 켤 때 Windows 경고가 나오면

깃허브에서 받는 앨범 플레이어에는 코드 서명이 없습니다. 그래서 처음 실행할 때 Windows(Microsoft Defender SmartScreen)가 PC를 보호했다는 경고 창을 띄울 수 있습니다.

[추가 정보]를 누르면 창 아래에 [실행] 버튼이 나옵니다. 그 버튼을 누르면 실행됩니다. 영어 Windows에서는 창 제목이 `Windows protected your PC`이고, `More info`를 누른 다음 `Run anyway`를 누르면 됩니다.

회사나 학교 컴퓨터는 관리자가 막아 두어 이 버튼이 없을 수 있습니다.

## 소스에서 직접 빌드하기

### 필요한 도구
- Windows 10/11 64비트(x64)
- .NET 10 SDK
- Visual Studio Build Tools (C++ 데스크톱 개발 워크로드, MSVC x64 도구, Windows SDK — Native AOT 링크와 탐색기 메뉴 DLL 빌드에 필요)

### 빌드 방법
저장소를 받은 뒤 `GanJik` 폴더에서 `build.ps1`을 실행합니다.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

기본값은 Release Native AOT 빌드입니다. 빌드가 끝나면 `GanJik\app\AlbumPlayer.exe`가 생성됩니다. MSVC C++ 링커가 없는 환경에서는 `-Mode r2r` 옵션으로 ReadyToRun 빌드를 할 수 있습니다.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Mode r2r
```

외부 바이너리(libmpv, FFmpeg, libjpeg-turbo, ONNX Runtime, 얼굴 모델)는 저장소에 들어 있지 않습니다. `build.ps1`은 `.mpv\`, `.ffmpeg\bin\`, `.jpeg\`, `.ai\` 폴더에 해당 파일이 있으면 함께 복사하고, 없어도 앱 자체는 빌드됩니다. 출처와 버전은 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)에 적혀 있습니다.

## 새 판으로 바꾸기

### 원클릭 자동 업데이트 (설치판·ZIP판 공통)

새 판이 나오면 앨범 플레이어를 켤 때 앨범창 오른쪽 아래에 알림이 뜹니다.

1. 알림에서 [새 소식 보기]를 누르면 변경 내역과 실제 다운로드 용량을 먼저 확인할 수 있고, [바로 업데이트]를 누르면 바로 내려받기를 시작합니다.
2. RSA-SHA256 서명을 검증한 뒤 바뀐 파일만 골라 내려받으므로 용량이 작고 안전합니다.
3. 내려받기가 끝나면 [지금 다시 켜기]를 누릅니다. 앱이 자동으로 파일을 교체하고 새 버전으로 다시 켜집니다. 만약 새 버전이 켜지지 않으면 자동으로 이전 버전으로 되돌립니다.

### 수동으로 업데이트하기

- **설치판**: 새 `AlbumPlayer-Setup.exe`를 받아 그대로 실행하면 기존 설정을 유지한 채 덮어씁니다.
- **무설치 ZIP**: 앨범 플레이어를 종료한 뒤 새 `AlbumPlayer-Windows.zip`을 지금 쓰는 폴더에 덮어써서 압축을 풉니다.

썸네일, 태그, 설정은 앱 폴더 밖에 따로 있어 어떤 방법으로 업데이트해도 그대로 남습니다. 알림이 필요 없으면 [설정 및 설명]의 [화면·언어]에서 '새 버전 알림'을 [알림 끄기]로 바꾸면 됩니다.

## 썸네일과 태그 저장 위치

썸네일, 태그, 설정은 원본 폴더나 앱 폴더가 아니라 이 컴퓨터의 기록 폴더 한곳에 모여 있습니다.

- 위치: `%LOCALAPPDATA%\AlbumPlayer` (보통 `C:\Users\<사용자 이름>\AppData\Local\AlbumPlayer`)
- 앱 안에서는 [설정 및 설명]의 [기록]에서 [기록 폴더 열기]를 누르면 열립니다.
- 앱 폴더를 지워도 기록 폴더는 남습니다. 다시 받아서 켜면 썸네일과 태그가 그대로 있습니다.
- 기록 폴더를 지우거나 Windows를 새로 설치하면 썸네일과 태그도 없어집니다. 원본 사진과 영상은 어느 경우에도 지워지지 않습니다.

## 완전히 지우기

### 설치판으로 설치한 경우

1. Windows [설정] › [앱] › [설치된 앱]에서 **Album Player**를 찾아 [제거]를 누릅니다. 프로그램 파일과 등록해 둔 파일 연결·탐색기 우클릭 메뉴가 함께 정리됩니다.
2. 썸네일과 태그까지 지우려면 Windows 키 + R을 누르고 `%LOCALAPPDATA%`를 적어 Enter를 누릅니다. 열린 폴더에서 `AlbumPlayer` 폴더를 지우면 됩니다. 나중에 Microsoft Store 판으로 옮길 생각이면 이 폴더는 남겨 두어야 합니다.

### 무설치 ZIP으로 쓴 경우

[설정 및 설명]에서 '사진과 영상을 이 앱으로 열기'나 탐색기 우클릭 메뉴를 켰다면, 앱 폴더를 지우기 전에 그 등록부터 해제해야 합니다.

1. `AlbumPlayer.exe`를 Shift 키를 누른 채 오른쪽 클릭하고 [경로로 복사]를 누릅니다.
2. Windows 키 + R을 누르고, 열린 칸에 Ctrl + V로 붙여 넣습니다.
3. 그 뒤에 한 칸 띄우고 `--unregister-video`를 적은 다음 Enter를 누릅니다. 창은 뜨지 않고 바로 끝납니다.

그다음 아래 순서대로 지웁니다.

1. 앨범 플레이어를 끄고 앱 폴더와 바로 가기를 지웁니다.
2. 썸네일과 태그까지 지우려면 Windows 키 + R을 누르고 `%LOCALAPPDATA%`를 적어 Enter를 누릅니다. 열린 폴더에서 `AlbumPlayer` 폴더를 지우면 됩니다. 나중에 Microsoft Store 판으로 옮길 생각이면 이 폴더는 남겨 두어야 합니다.

## Microsoft Store 판으로 옮길 때

깃허브 판을 쓰다가 Microsoft Store 판을 설치하면, 스토어 판을 처음 켤 때 깃허브 판의 썸네일, 태그, 설정을 묻지 않고 한 번 가져옵니다.

- 깃허브 판 기록은 지우지 않고 그대로 둡니다. 그 뒤로는 두 판이 기록을 따로 저장합니다.
- 깃허브 판이 켜져 있으면 가져오지 못합니다. 깃허브 판을 끄고 스토어 판을 다시 켜면 가져옵니다.
- 스토어 판에서 이미 폴더를 넣었거나 썸네일·태그를 만들었으면 섞이지 않게 가져오지 않습니다.
- 스토어 판은 앱을 제거하면 기록도 함께 지워집니다.

## 개인정보

자세한 내용은 [개인정보처리방침](https://mudawnlab.com/privacy/)에서 볼 수 있습니다.

- 계정이 없고, 기본 사용에서 이름이나 이메일 같은 개인정보를 묻지 않습니다.
- 사진, 영상, 파일 이름, 폴더 경로, 사용 기록을 모으거나 보내지 않습니다. 얼굴 정보도 이 컴퓨터 밖으로 나가지 않습니다.
- 인터넷은 사용자가 쓰거나 켜 둔 기능에서만 사용합니다.
  - **새 버전 확인**: 켤 때마다 한 번 GitHub에 새 버전이 나왔는지 확인합니다. 사진이나 개인정보는 보내지 않고 가장 새 판의 번호만 받아 옵니다. [알림 끄기]로 끌 수 있습니다.
  - **의견 보내기**: 글을 적고 [보내기]를 눌렀을 때만 그 글(과 답장을 원해 적은 이메일)을 Google 설문지(Google Forms)로 보냅니다. 보내는 내용은 입력 칸에 보이는 글뿐입니다.
  - **AI 연결 (선택)**: 기본값은 꺼짐(완전 오프라인)입니다. 사용자가 직접 API 키를 넣어 실행했을 때만 선택한 AI 서버로 질문 글, 자막 텍스트, 영상 기술 정보를 보냅니다. 사진과 영상 파일은 보내지 않습니다.

## 의견 보내기와 기여

- 앨범창 왼쪽 폴더 트리의 맨 아래 칸에 적고 [보내기]를 누르면 됩니다. 계정이 필요 없습니다.
- 잘 안 되는 것은 앨범창에서 `B`를 누르거나 빈 곳을 오른쪽 클릭해서 [잘 안 되는 것 알리기]로 알릴 수 있습니다. 보내기 전에 무엇이 가는지 상자에 그대로 보입니다.
- GitHub 계정이 있으면 이 저장소의 **Issues**에 적어도 됩니다.
- 외부 코드 수정 요청(Pull Request)은 당분간 받지 않습니다. 자세한 내용은 [CONTRIBUTING.md](CONTRIBUTING.md)에서 확인할 수 있습니다.

## 라이선스

앨범 플레이어의 소스 코드는 MuDawnLab이 [PolyForm Shield License 1.0.0](LICENSE)으로 공개합니다.

- 소스 코드를 읽고, 고치고, 개인이나 일반 업무용으로 자유롭게 쓸 수 있습니다.
- 앨범 플레이어와 경쟁하는 제품을 만들어 배포하거나 판매하는 용도로는 쓸 수 없습니다.
- 앞으로 추가되는 유료 기능은 별도의 비공개 모듈로 제공될 수 있습니다.

앨범 플레이어에 포함된 오픈소스 프로그램과 글꼴 목록은 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)에 있습니다. 앱 안에서는 [설정 및 설명]의 [버전과 새 소식]에서 [오픈소스 라이선스]를 누르면 볼 수 있습니다.

---

# Album Player

A Windows album for managing photos and videos, and a player that plays them right away. Made by [MuDawn](https://mudawnlab.com).

This repository contains the source code of Album Player under the [PolyForm Shield License 1.0.0](LICENSE). You can build it from source or download the ready-to-run installer or portable ZIP below.

- **Direct download (Windows 10/11 64-bit)**
  - **Installer (Recommended)**: [AlbumPlayer-Setup.exe](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Setup.exe) (no admin prompt · supports one-click auto-update)
  - **Portable ZIP**: [AlbumPlayer-Windows.zip](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Windows.zip) (extract and run · supports one-click auto-update)
- Website: https://mudawnlab.com
- Product page: https://mudawnlab.com/album-player/
- Privacy policy: https://mudawnlab.com/privacy/
- Licenses & Contributing: [LICENSE](LICENSE) · [CONTRIBUTING.md](CONTRIBUTING.md) · [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)

## About MuDawn

> If there is a feature you want or anything that bothers you,
> just write it inside the app and press Send—it can be solved.
>
> New requests are added as options so they do not affect other users, so you can ask for anything.
> Many existing options were added because other users asked for them.
>
> If something is not possible, we explain the specific reason in the update notes.
> If you enter an email address, we will send the reply there too.
>
> All source code is open on GitHub.
>
> Inside the app, you can view the formulas used and adjust their numbers yourself.

## Features

The test machine is an older laptop with an 8th-gen Intel i5, 8 GB of RAM, and integrated graphics. The app is built to run smoothly on this hardware even while playing multiple videos at the same time.

- **Thumbnails & auto thumbnails**: Create as many thumbnails as you want so you can see at a glance why you kept a file. Hover to preview motion from that scene, and click to start playback from that exact point. Adjustments, rotation, and zoom applied when creating a thumbnail can also apply automatically when playing the original file, and you can right-click videos or a folder to generate 1–4 offline auto-thumbnails per video.
- **4K playback & automatic lag reduction**: If you have 4K files on older hardware, you can choose from several methods for smooth playback, or click the automatic [Reduce lag] button on the playback bar when stuttering occurs. For formats that are hard to play on older devices, such as AV1, you can also have a transcoded copy play in place of the original.
- **Lag mitigation & audio sync**: When playing videos while running other apps such as AI coding tools, you can adjust various settings to avoid stuttering, and adjust audio sync directly inside the viewer if audio drifts.
- **Brightness and formulas**: There are 5 brightness modes. All formulas behind them are disclosed in the **Formulas** section of Settings, and you can freely change the mode and adjustment values.
- **Multiple external drives & search scopes**: Includes many conveniences for people using multiple external hard drives: a pausable unified queue, blinking to locate a physical drive, safe disconnect, and full search with selectable scopes (current folder, subfolders, or everything) without waking sleeping drives.
- **Shortcuts**: Every shortcut can be changed, and a single action can have multiple shortcuts assigned to it.
- **Direct numeric input**: Setting values can be entered directly as numbers. There are no unnecessary minimum or maximum limits; when side effects exist, the app simply explains them clearly.
- **Offline, languages, optional AI & subtitles**: Runs 100% offline by default with no account and no ads, and supports 5 languages (한국어, English, 日本語, 简体中文, 繁體中文). Only when you choose to, you can connect your own API key (Gemini, OpenAI, Claude, DeepSeek, Groq, Deepgram, local Ollama, etc.) for the AI assistant, automatic subtitle generation saved chunk by chunk, and a separate subtitle translation AI—without ever sending photo or video originals outside. Full Markdown usage guides for AI (`docs/앨범 플레이어 사용법 (AI용).md`, `.en.md`) are also provided.

## What you can do in seconds without leaving the viewer

- Delete unwanted parts from a video (including picking segments and joining them)
- Crop photos
- Create thumbnails
- Make animated clips (GIF, WebP, MP4)
- Save a new file with adjustments and edits applied

Simple adjustment and editing features are included, and if there is a feature you want, let us know and it can be added.

## What you need

- Windows 10 (version 2004) or later, 64-bit (x64)
- The installer (`AlbumPlayer-Setup.exe`) is about 148 MB, the portable ZIP (`AlbumPlayer-Windows.zip`) is about 192 MB, and unpacked it takes about 418 MB (includes libmpv, FFmpeg, and face models).

## Download and start

### Option 1: Installer (Recommended)

1. Download and run [AlbumPlayer-Setup.exe](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Setup.exe).
2. Installs for the current user (`%LOCALAPPDATA%\Programs\AlbumPlayer`) without requiring administrator privileges, with a Start Menu entry and optional desktop shortcut.
3. Supports built-in one-click automatic updates.

### Option 2: Portable ZIP

1. Download [AlbumPlayer-Windows.zip](https://github.com/MuDawnLab/AlbumPlayer/releases/latest/download/AlbumPlayer-Windows.zip).
2. Right-click the ZIP file, choose [Extract All...], and click [Extract].
3. Open the extracted folder and double-click `AlbumPlayer.exe`.

Starting it from inside the ZIP without extracting will not work because the companion files are not unpacked beside it. To launch from the desktop, leave `AlbumPlayer.exe` in its folder and create a shortcut.

## If Windows shows a warning the first time

The GitHub release has no code signature, so Microsoft Defender SmartScreen may show `Windows protected your PC` on first launch. Click `More info`, then `Run anyway`. On a work or school PC, an administrator may restrict this button.

## Building from source

### Prerequisites
- Windows 10/11 64-bit (x64)
- .NET 10 SDK
- Visual Studio Build Tools (Desktop development with C++, MSVC x64 tools, Windows SDK — required for Native AOT linking and building the Explorer shell menu DLL)

### Build commands
From the `GanJik` directory:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

This runs a Release Native AOT build and places the output in `GanJik\app\AlbumPlayer.exe`. Without the MSVC C++ linker, you can build ReadyToRun instead:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Mode r2r
```

Third-party binaries (libmpv, FFmpeg, libjpeg-turbo, ONNX Runtime, and face models) are not stored in this repository. If placed in `.mpv\`, `.ffmpeg\bin\`, `.jpeg\`, and `.ai\`, `build.ps1` copies them automatically; otherwise the app still builds without them. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for versions and sources.

## Updating to a new version

### One-click automatic update (Installer & Portable ZIP)

When a new version is released, a notice appears at the bottom right of the folder window on startup. Click [See what's new] to preview changes and exact download size, or click [Update now] to begin right away. Album Player verifies the RSA-SHA256 signature, downloads only the changed files, and switches to the new version when you click [Restart now] — automatically rolling back if the new version fails to start.

### Manual update

- **Installer**: Download and run the new `AlbumPlayer-Setup.exe` to upgrade in place.
- **Portable ZIP**: Close Album Player and extract the new `AlbumPlayer-Windows.zip` over your existing folder.

Thumbnails, tags, and settings are stored outside the app folder and always stay intact. You can turn off version checks under [Settings & Guide] › [Screen, language].

## Where thumbnails and tags are kept

Thumbnails, tags, and settings are kept in one records folder:
- `%LOCALAPPDATA%\AlbumPlayer`
- Open it in the app via [Settings & Guide] › [Records] › [Open the records folder].
- Deleting the app folder keeps your records. Deleting the records folder removes thumbnails and tags, never your original photos or videos.

## Removing it completely

### Installed with AlbumPlayer-Setup.exe

1. Open Windows [Settings] › [Apps] › [Installed apps], find **Album Player**, and click [Uninstall]. Program files and any registered file associations or Explorer context menu entries are cleaned up automatically.
2. To also remove thumbnails, tags, and settings, delete `%LOCALAPPDATA%\AlbumPlayer` (keep it if you plan to move to the Microsoft Store version).

### Portable ZIP

If you registered Album Player to open photos and videos, unregister it before deleting the folder:
1. Hold Shift, right-click `AlbumPlayer.exe`, and click [Copy as path].
2. Press `Win + R`, paste, add a space and `--unregister-video`, and press Enter.
3. Close Album Player and delete the app folder (and `%LOCALAPPDATA%\AlbumPlayer` if you also want to remove thumbnails and tags; keep it if you plan to move to the Microsoft Store version).

## Moving to the Microsoft Store version

When you install the Microsoft Store version after using the GitHub version, it automatically imports your thumbnails, tags, and settings once on first start (while the GitHub version is closed and the Store version is still empty). Your GitHub records are left untouched.

## Privacy

See our [Privacy Policy](https://mudawnlab.com/privacy/) for full details.

- No account, no ads, and no tracking. Photos, videos, file names, folder paths, and face data never leave your computer.
- Network access happens only when enabled or triggered by you:
  - **Update check**: Checks GitHub once on startup for the latest version number only. Can be turned off in settings.
  - **Feedback**: Sends only the text you type (and optional email address) to Google Forms when you click [Send].
  - **AI connection (optional)**: Off by default (100% offline). Only when you enter your own API key and invoke it does it send your question text, subtitle text, or technical video metadata to your chosen AI endpoint. Photos and videos are never sent.

## Feedback & Contributing

- Use the feedback box at the bottom of the folder tree in the app, press `B` to report a problem, or open a GitHub **Issue**.
- External Pull Requests are not accepted at this time. See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

Album Player's source code is published by MuDawnLab under the [PolyForm Shield License 1.0.0](LICENSE).

- You may read, modify, and use the code freely for personal or general business purposes.
- You may not use the software to provide, distribute, or sell a competing product.
- Future paid features may be offered as separate closed-source modules.

Third-party open-source components and fonts are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and inside the app under [Settings & Guide] › [Version and what's new] › [Open-source licenses].
