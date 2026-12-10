# Builds AlbumPlayer-Setup.exe from the release ZIP, so the installer holds 100% the same files as the ZIP
# (excluding START-HERE.txt).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File installer\make-setup.ps1
#   (options: -Zip <release zip>  -OutputDir <folder>  -Iscc <ISCC.exe>)
#
# Reuses Inno Setup 6 from ..\LoveMyShelf-release\.tools\InnoSetup6 if present; otherwise downloads the
# official Inno Setup 6.7.3 installer, verifies its SHA-256 and Authenticode signature, and installs it
# for the current user only (no administrator prompt).
param(
    [string]$Zip,
    [string]$OutputDir,
    [string]$Iscc
)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
$ganjikRoot = Split-Path $PSScriptRoot -Parent                          # ...\AlbumPlayer\App
$projectRoot = Split-Path $ganjikRoot -Parent                           # ...\사진
$releaseDir = Join-Path $projectRoot "Release\GitHub\release"
if (-not $Zip) { $Zip = Join-Path $releaseDir "AlbumPlayer-Windows.zip" }
if (-not $OutputDir) { $OutputDir = $releaseDir }
$OutputDir = [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location).Path, $OutputDir)).TrimEnd([char]92)
if (-not (Test-Path -LiteralPath $Zip)) { throw "Release ZIP not found: $Zip" }

# ---- Inno Setup 6 ----
if (-not $Iscc) {
    $candidates = @(
        (Join-Path $projectRoot "LoveMyShelf-release\.tools\InnoSetup6\ISCC.exe"),
        (Join-Path $ganjikRoot "out\.tools\InnoSetup6\ISCC.exe"),
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c) { $Iscc = $c; break }
    }
    if (-not $Iscc) {
        $tools = Join-Path $ganjikRoot "out\.tools\InnoSetup6"
        $Iscc = Join-Path $tools "ISCC.exe"
        $url = "https://github.com/jrsoftware/issrc/releases/download/is-6_7_3/innosetup-6.7.3.exe"
        $sha = "9C73C3BAE7ED48D44112A0F48E66742C00090BDB5BEF71D9D3C056C66E97B732"
        $dl = Join-Path $env:TEMP "innosetup-6.7.3.exe"
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor 3072
        Invoke-WebRequest $url -OutFile $dl -UseBasicParsing
        if ((Get-FileHash $dl -Algorithm SHA256).Hash -ne $sha) { Remove-Item $dl -Force; throw "Inno Setup download did not match the expected SHA-256." }
        if ((Get-AuthenticodeSignature $dl).Status -ne "Valid") { Remove-Item $dl -Force; throw "Inno Setup download is not validly signed." }
        $p = Start-Process $dl -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CURRENTUSER", "/NOICONS", "/PORTABLE=1", "/DIR=`"$tools`"" -Wait -PassThru
        Remove-Item $dl -ErrorAction SilentlyContinue
        if ($p.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $Iscc)) { throw "Installing Inno Setup failed ($($p.ExitCode))." }
    }
}

# ---- unpack the release ZIP ----
$work = Join-Path $env:TEMP ("ap-setup-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $Zip).Path, $work)

    $known = @(
        "AlbumPlayer.exe",
        "AlbumPlayerMenu.dll",
        "av_libglesv2.dll",
        "e_sqlite3.dll",
        "libHarfBuzzSharp.dll",
        "libjpeg-turbo-LICENSE.md.txt",
        "libjpeg-turbo-README.ijg.txt",
        "libmpv-2.dll",
        "libmpv-LICENSE.LGPL.txt",
        "libSkiaSharp.dll",
        "turbojpeg.dll",
        "LICENSE",
        "THIRD-PARTY-NOTICES.md",
        "tools",
        "ai"
    )
    foreach ($need in $known) {
        if (-not (Test-Path -LiteralPath (Join-Path $work $need))) { throw "The ZIP is missing required item: $need" }
    }
    $extra = Get-ChildItem -LiteralPath $work -Force | Where-Object { ($known + "START-HERE.txt") -notcontains $_.Name }
    if ($extra) { throw "The ZIP has items AlbumPlayer.iss does not know yet: $($extra.Name -join ', '). Add them to AlbumPlayer.iss first." }

    $v = (Get-Item -LiteralPath (Join-Path $work "AlbumPlayer.exe")).VersionInfo.FileVersion
    if ($v -notmatch '^(\d+)\.(\d+)\.(\d+)') { throw "Could not read the version of AlbumPlayer.exe ($v)." }
    $version = "$($Matches[1]).$($Matches[2]).$($Matches[3])"

    # ---- compile ----
    $iss = Join-Path $PSScriptRoot "AlbumPlayer.iss"
    $icon = Join-Path $ganjikRoot "src\AlbumPlayer.App\app.ico"
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
    & $Iscc "/Q" "/DAppVersion=$version" "/DSourceDir=$work" "/DIconFile=$icon" "/DOutputDir=$OutputDir" $iss
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)." }
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

$setup = Get-Item -LiteralPath (Join-Path $OutputDir "AlbumPlayer-Setup.exe")
Write-Host ""
Write-Host "Made $($setup.FullName)"
Write-Host ("  version {0}, {1:N0} bytes ({2:N1} MB), SHA-256 {3}" -f $version, $setup.Length, ($setup.Length / 1MB), (Get-FileHash -LiteralPath $setup.FullName -Algorithm SHA256).Hash)
