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

. (Join-Path $PSScriptRoot 'release-files.ps1')
$take = @()
foreach ($relative in Get-AlbumReleaseFiles) {
    $file = Get-Item -LiteralPath (Join-Path $app $relative) -Force
    $take += [pscustomobject]@{ File = $file; Relative = $relative }
}

# Add LICENSE, THIRD-PARTY-NOTICES.md, START-HERE.txt at ZIP root.
foreach ($extraName in @("LICENSE", "THIRD-PARTY-NOTICES.md", "START-HERE.txt")) {
    $extraPath = Join-Path $githubDir $extraName
    if (-not (Test-Path -LiteralPath $extraPath)) { throw "Missing required release file: $extraPath" }
    $take += [pscustomobject]@{ File = (Get-Item -LiteralPath $extraPath); Relative = $extraName }
}

Assert-AlbumReleaseFiles $take.Relative
foreach ($entry in $take) {
    $file = $entry.File
    if ($file.PSIsContainer -or (($file.Attributes -bor $file.Directory.Attributes -bor (Get-Item $app).Attributes) -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Not a regular release file: $($entry.Relative)"
    }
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
Write-Host ("ZIP      {0}" -f $zip)
Write-Host ("Size     {0:N0} bytes ({1:N1} MB)" -f $size, ($size / 1MB))
Write-Host ("SHA-256  {0}" -f $hash)
