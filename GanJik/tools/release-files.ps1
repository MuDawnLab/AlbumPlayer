# Exact paths shared by the portable ZIP, installer and update signer.
function Get-AlbumReleaseFiles {
    @(
        'AlbumPlayer.exe', 'AlbumPlayerMenu.dll', 'av_libglesv2.dll', 'e_sqlite3.dll',
        'libHarfBuzzSharp.dll', 'libSkiaSharp.dll', 'libmpv-2.dll', 'libmpv-LICENSE.LGPL.txt',
        'turbojpeg.dll', 'libjpeg-turbo-LICENSE.md.txt', 'libjpeg-turbo-README.ijg.txt',
        'tools\ffmpeg.exe', 'tools\ffprobe.exe', 'tools\ffmpeg-LICENSE.txt',
        'tools\avcodec-62.dll', 'tools\avdevice-62.dll', 'tools\avfilter-11.dll',
        'tools\avformat-62.dll', 'tools\avutil-60.dll', 'tools\swresample-6.dll', 'tools\swscale-9.dll',
        'ai\face_detection_yunet_2023mar.onnx', 'ai\face_recognition_sface_2021dec.onnx',
        'ai\LICENSE-face_detection_yunet_2023mar.onnx.txt', 'ai\LICENSE-face_recognition_sface_2021dec.onnx.txt',
        'ai\onnxruntime.dll', 'ai\LICENSE-onnxruntime.txt', 'ai\ThirdPartyNotices-onnxruntime.txt'
    )
}

function Assert-AlbumReleaseFiles([string[]]$Names) {
    $expected = @(Get-AlbumReleaseFiles) + @('LICENSE', 'THIRD-PARTY-NOTICES.md', 'START-HERE.txt')
    if (!$Names -or (Compare-Object -ReferenceObject $expected -DifferenceObject $Names -CaseSensitive)) {
        throw 'Release ZIP has missing, duplicate or unexpected files. Check tools\release-files.ps1.'
    }
}

function Assert-AlbumReleaseZip([string]$Path) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
    try {
        Assert-AlbumReleaseFiles @($zip.Entries | ForEach-Object { $_.FullName.Replace('/', '\') })
    } finally { $zip.Dispose() }
}
