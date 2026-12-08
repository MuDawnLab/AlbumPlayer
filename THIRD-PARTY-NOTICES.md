# 다른 사람들이 만든 부분 (Third-party notices)

앨범 플레이어 안에는 아래 오픈소스 프로그램과 글꼴이 들어 있어요. 라이선스 전문은 앱의 [설정 및 설명] › [버전과 새 소식] › [오픈소스 라이선스]에서 볼 수 있고, 몇 개는 ZIP 안에도 파일로 들어 있어요.

앨범 플레이어 자체의 소스 코드는 [LICENSE](LICENSE)(PolyForm Shield License 1.0.0)에 따라 공개해요.

[English below](#third-party-notices)

## 목록

| 이름 | 판 | 라이선스 | 받은 곳 |
|---|---|---|---|
| mpv / libmpv (영상 재생) | 0.42.0 | LGPL 2.1 이상 | https://github.com/mpv-player/mpv/releases/tag/v0.42.0 |
| FFmpeg (썸네일, 움짤, 자르기) | n8.1.3 (커밋 a8029b6528) | LGPL 3 | https://ffmpeg.org, 빌드: https://github.com/BtbN/FFmpeg-Builds (win64-lgpl-shared-8.1) |
| GNU GPL 3 (LGPL 3이 가리키는 글) | 3 | | https://www.gnu.org/licenses/gpl-3.0.html |
| Avalonia | 12.2.0 | MIT | https://github.com/AvaloniaUI/Avalonia |
| ANGLE (Avalonia.Angle.Windows.Natives) | 2.1.27548.20260419 | BSD | https://chromium.googlesource.com/angle/angle |
| SkiaSharp, Skia | 3.119.4 | MIT, BSD | https://github.com/mono/SkiaSharp |
| HarfBuzzSharp, HarfBuzz | 8.3.1.3 | MIT | https://github.com/mono/SkiaSharp |
| libjpeg-turbo (JPG 원본 자르기) | 3.2.1 | BSD-3-Clause, IJG, zlib | https://github.com/libjpeg-turbo/libjpeg-turbo |
| SQLite | 3.54.0 | 퍼블릭 도메인 | https://sqlite.org |
| SQLitePCLRaw | 2.1.14 | Apache 2.0 | https://github.com/ericsink/SQLitePCL.raw |
| Microsoft.Data.Sqlite, .NET | 10.0.15, .NET 10 | MIT | https://github.com/dotnet |
| YuNet (얼굴 찾기, face_detection_yunet_2023mar.onnx) | 2023mar | MIT | https://github.com/opencv/opencv_zoo |
| SFace (얼굴 구별, face_recognition_sface_2021dec.onnx) | 2021dec | Apache 2.0 | https://github.com/opencv/opencv_zoo |
| ONNX Runtime | 1.24.4 | MIT | https://github.com/microsoft/onnxruntime |
| Pretendard (글꼴) | 1.3.9 | SIL Open Font License 1.1 | https://github.com/orioncactus/pretendard |
| Black Han Sans (글꼴) | 1.001 | SIL Open Font License 1.1 | https://github.com/zesstype/Black-Han-Sans |
| Do Hyeon (글꼴) | 1.001 | SIL Open Font License 1.1 | https://fonts.google.com/specimen/Do+Hyeon |
| Gowun Dodum (글꼴) | 2.000 | SIL Open Font License 1.1 | https://github.com/yangheeryu/Gowun-Dodum |

SkiaSharp, .NET, ONNX Runtime 안에 든 다른 라이브러리의 고지문도 앱의 [오픈소스 라이선스]에 있어요. libjpeg-turbo는 Independent JPEG Group의 작업을 바탕으로 해요.

ZIP 안에 파일로 든 라이선스:

- `libmpv-LICENSE.LGPL.txt`
- `libjpeg-turbo-LICENSE.md.txt`, `libjpeg-turbo-README.ijg.txt`
- `tools\ffmpeg-LICENSE.txt`
- `ai\LICENSE-face_detection_yunet_2023mar.onnx.txt`, `ai\LICENSE-face_recognition_sface_2021dec.onnx.txt`
- `ai\LICENSE-onnxruntime.txt`, `ai\ThirdPartyNotices-onnxruntime.txt`

## libmpv와 FFmpeg의 소스 코드

libmpv와 FFmpeg는 LGPL이에요. 둘 다 고치지 않고 받은 그대로 넣었고, 앱과 따로 된 파일이에요(`libmpv-2.dll`, `tools` 폴더의 `ffmpeg.exe`, `ffprobe.exe`와 DLL).

- libmpv: mpv v0.42.0 공식 릴리스의 `libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip`에서 꺼냈어요. 소스는 위 릴리스 페이지에 있어요.
  - 받은 ZIP의 SHA-256: `8e5f77430efc53ef175804ba6618527e3af0448a0dcabf04d3cc72659d1a6fce`
  - `libmpv-2.dll`의 SHA-256: `94fb87247732c59915cd59808bc582e843a71c22214b7b6c1e5563aa8149cef4`
- FFmpeg: BtbN/FFmpeg-Builds의 `ffmpeg-lgpl-shared-8.1.zip`(풀린 폴더 이름 `ffmpeg-n8.1.3-41-ga8029b6528-win64-lgpl-shared-8.1`)에서 꺼냈어요. FFmpeg 소스는 https://git.ffmpeg.org/ffmpeg.git 의 release/8.1 가지, 커밋 a8029b6528이에요. 빌드 방법은 BtbN/FFmpeg-Builds 저장소에 있어요.
  - 받은 ZIP의 SHA-256: `bb63313643f91add6ab97f546c216b07378476f4953f983c9e1c8875f4ff9558`

위 주소에서 소스를 받지 못하면 이 저장소(https://github.com/MuDawnLab/AlbumPlayer)의 **Issues**에 알려 주세요. 이 판에 든 것과 같은 소스 전체를 릴리스 뒤 적어도 3년 동안 드려요.

---

# Third-party notices

Album Player contains the open-source programs and fonts below. The full license texts are in the app under [Settings & Guide] › [Version and what's new] › [Open-source licenses], and some are also files inside the ZIP.

Album Player's own source code is published under [LICENSE](LICENSE) (PolyForm Shield License 1.0.0).

## List

| Name | Version | License | Source |
|---|---|---|---|
| mpv / libmpv (video playback) | 0.42.0 | LGPL 2.1 or later | https://github.com/mpv-player/mpv/releases/tag/v0.42.0 |
| FFmpeg (thumbnails, GIFs, cutting) | n8.1.3 (commit a8029b6528) | LGPL 3 | https://ffmpeg.org, build: https://github.com/BtbN/FFmpeg-Builds (win64-lgpl-shared-8.1) |
| GNU GPL 3 (referred to by LGPL 3) | 3 | | https://www.gnu.org/licenses/gpl-3.0.html |
| Avalonia | 12.2.0 | MIT | https://github.com/AvaloniaUI/Avalonia |
| ANGLE (Avalonia.Angle.Windows.Natives) | 2.1.27548.20260419 | BSD | https://chromium.googlesource.com/angle/angle |
| SkiaSharp, Skia | 3.119.4 | MIT, BSD | https://github.com/mono/SkiaSharp |
| HarfBuzzSharp, HarfBuzz | 8.3.1.3 | MIT | https://github.com/mono/SkiaSharp |
| libjpeg-turbo (cutting JPG originals) | 3.2.1 | BSD-3-Clause, IJG, zlib | https://github.com/libjpeg-turbo/libjpeg-turbo |
| SQLite | 3.54.0 | Public domain | https://sqlite.org |
| SQLitePCLRaw | 2.1.14 | Apache 2.0 | https://github.com/ericsink/SQLitePCL.raw |
| Microsoft.Data.Sqlite, .NET | 10.0.15, .NET 10 | MIT | https://github.com/dotnet |
| YuNet (finds faces, face_detection_yunet_2023mar.onnx) | 2023mar | MIT | https://github.com/opencv/opencv_zoo |
| SFace (tells faces apart, face_recognition_sface_2021dec.onnx) | 2021dec | Apache 2.0 | https://github.com/opencv/opencv_zoo |
| ONNX Runtime | 1.24.4 | MIT | https://github.com/microsoft/onnxruntime |
| Pretendard (font) | 1.3.9 | SIL Open Font License 1.1 | https://github.com/orioncactus/pretendard |
| Black Han Sans (font) | 1.001 | SIL Open Font License 1.1 | https://github.com/zesstype/Black-Han-Sans |
| Do Hyeon (font) | 1.001 | SIL Open Font License 1.1 | https://fonts.google.com/specimen/Do+Hyeon |
| Gowun Dodum (font) | 2.000 | SIL Open Font License 1.1 | https://github.com/yangheeryu/Gowun-Dodum |

The notices of the other libraries inside SkiaSharp, .NET and ONNX Runtime are also in the app's [Open-source licenses]. This software is based in part on the work of the Independent JPEG Group.

License files inside the ZIP:

- `libmpv-LICENSE.LGPL.txt`
- `libjpeg-turbo-LICENSE.md.txt`, `libjpeg-turbo-README.ijg.txt`
- `tools\ffmpeg-LICENSE.txt`
- `ai\LICENSE-face_detection_yunet_2023mar.onnx.txt`, `ai\LICENSE-face_recognition_sface_2021dec.onnx.txt`
- `ai\LICENSE-onnxruntime.txt`, `ai\ThirdPartyNotices-onnxruntime.txt`

## Source code of libmpv and FFmpeg

libmpv and FFmpeg are under the LGPL. Both are included unmodified, as downloaded, and are files separate from the app (`libmpv-2.dll`, and `ffmpeg.exe`, `ffprobe.exe` and the DLLs in the `tools` folder).

- libmpv: taken from `libmpv-v0.42.0-x86_64-w64-mingw32-lgpl.zip` of the official mpv v0.42.0 release. The source is on that release page.
  - SHA-256 of the downloaded ZIP: `8e5f77430efc53ef175804ba6618527e3af0448a0dcabf04d3cc72659d1a6fce`
  - SHA-256 of `libmpv-2.dll`: `94fb87247732c59915cd59808bc582e843a71c22214b7b6c1e5563aa8149cef4`
- FFmpeg: taken from `ffmpeg-lgpl-shared-8.1.zip` of BtbN/FFmpeg-Builds (unpacked folder name `ffmpeg-n8.1.3-41-ga8029b6528-win64-lgpl-shared-8.1`). The FFmpeg source is commit a8029b6528 on the release/8.1 branch of https://git.ffmpeg.org/ffmpeg.git. How it was built is in the BtbN/FFmpeg-Builds repository.
  - SHA-256 of the downloaded ZIP: `bb63313643f91add6ab97f546c216b07378476f4953f983c9e1c8875f4ff9558`

If you cannot get the source from the places above, open an issue in this repository's **Issues** (https://github.com/MuDawnLab/AlbumPlayer). We will provide the complete corresponding source for the files in this release for at least three years after the release.
