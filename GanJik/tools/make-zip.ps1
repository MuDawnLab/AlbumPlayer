# Makes the fixed-name release ZIP (AlbumPlayer-Windows.zip) for GitHub Releases from App\app\
# plus LICENSE, THIRD-PARTY-NOTICES.md, and START-HERE.txt at the ZIP root.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-zip.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-zip.ps1 -OutputPath "..\Release\GitHub\release\AlbumPlayer-Windows.zip" -AllowDirty
param(
    [string]$OutputPath,
    [switch]$AllowDirty
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)  # ...\AlbumPlayer\App
$projectRoot = Split-Path -Parent $root                                       # ...\사진
$githubDir = Join-Path $projectRoot "Release\GitHub"
$app = Join-Path $root "app"

$infoText = Get-Content -LiteralPath (Join-Path $root "src\AlbumPlayer.Core\AppInfo.cs") -Raw -Encoding UTF8
$match = [regex]::Match($infoText, 'const string Version = "([0-9]+(?:\.[0-9]+){1,3})"')
if (-not $match.Success) { throw "No version in src\AlbumPlayer.Core\AppInfo.cs" }
$version = $match.Groups[1].Value

if (-not $AllowDirty) {
    $changed = & git -C $root status --porcelain -- src
    if ($LASTEXITCODE -ne 0) { throw "git could not be asked" }
    if ($changed) { $changed | ForEach-Object { Write-Host "  $_" }; throw "src has changes that are not committed. Commit them, run build.ps1, then make the ZIP (or pass -AllowDirty)." }
}

$exe = Join-Path $app "AlbumPlayer.exe"
if (-not (Test-Path -LiteralPath $exe)) { throw "No app\AlbumPlayer.exe. Run build.ps1 first." }
if (-not $AllowDirty) {
    $codeTime = [DateTimeOffset]::FromUnixTimeSeconds([long](& git -C $root log -1 --format=%ct -- src)).LocalDateTime
    if ((Get-Item -LiteralPath $exe).LastWriteTime -lt $codeTime) { throw "app\AlbumPlayer.exe is older than the last change to the code ($codeTime). Run build.ps1 first." }
}

# What may go in from app\, by folder and name.
function Allowed([string]$relative) {
    $folder = Split-Path -Parent $relative
    $name = Split-Path -Leaf $relative
    switch ($folder) {
        "" {
            return $name -eq "AlbumPlayer.exe" -or $name -like "*.dll" -or $name -like "*-LICENSE*.txt" -or $name -like "*-README*.txt"
        }
        "tools" {
            return $name -in @("ffmpeg.exe", "ffprobe.exe", "ffmpeg-LICENSE.txt") -or $name -like "*.dll"
        }
        "ai" {
            return $name -like "*.onnx" -or $name -eq "onnxruntime.dll" -or $name -like "LICENSE-*.txt" -or $name -like "ThirdPartyNotices-*.txt"
        }
        default { return $false }
    }
}

$take = @()
$left = @()
foreach ($file in Get-ChildItem -LiteralPath $app -Recurse -File -Force) {
    $relative = $file.FullName.Substring($app.Length + 1)
    if (Allowed $relative) { $take += [pscustomobject]@{ File = $file; Relative = $relative } } else { $left += $relative }
}
foreach ($must in @("AlbumPlayer.exe", "libSkiaSharp.dll", "libHarfBuzzSharp.dll", "av_libglesv2.dll", "e_sqlite3.dll", "libmpv-2.dll")) {
    if (-not ($take | Where-Object { $_.Relative -eq $must })) { throw "app\$must is missing. Run build.ps1 first." }
}

# Add LICENSE, THIRD-PARTY-NOTICES.md, START-HERE.txt at ZIP root.
foreach ($extraName in @("LICENSE", "THIRD-PARTY-NOTICES.md", "START-HERE.txt")) {
    $extraPath = Join-Path $githubDir $extraName
    if (-not (Test-Path -LiteralPath $extraPath)) { throw "Missing required release file: $extraPath" }
    $take += [pscustomobject]@{ File = (Get-Item -LiteralPath $extraPath); Relative = $extraName }
}

if (-not $OutputPath) {
    $OutputPath = Join-Path $githubDir "release\AlbumPlayer-Windows.zip"
}
$zip = [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location).Path, $OutputPath))
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $zip) | Out-Null
$part = $zip + ".part"
if (Test-Path -LiteralPath $part) { Remove-Item -LiteralPath $part -Force }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open($part, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($entry in $take | Sort-Object Relative) {
        $name = $entry.Relative.Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $entry.File.FullName, $name, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $archive.Dispose() }
Move-Item -LiteralPath $part -Destination $zip -Force

$size = (Get-Item -LiteralPath $zip).Length
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
Write-Host ("{0} files in ZIP root (version {1})" -f $take.Count, $version)
if ($left.Count -gt 0) { Write-Host "Left out:"; $left | ForEach-Object { Write-Host "  app\$_" } } else { Write-Host "Left out: nothing" }
Write-Host ("ZIP      {0}" -f $zip)
Write-Host ("Size     {0:N0} bytes ({1:N1} MB)" -f $size, ($size / 1MB))
Write-Host ("SHA-256  {0}" -f $hash)
