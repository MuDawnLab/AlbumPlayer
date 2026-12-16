# Builds Album Player and puts the program the person opens at app\AlbumPlayer.exe.
# Uses the .NET 10 SDK kept in the lab folder (no install needed, nothing written to the user profile).
#   powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1            # distribution build into app\AlbumPlayer.exe
#   powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Personal  # personal build only, into app-personal\AlbumPlayer-Personal.exe
#   powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -OneEdition # distribution build only
#   powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Configuration StorePreview -Mode r2r # isolated, no product configured
#   powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Only Core # one project, by name (a quick compile)
#
# The app is published compiled ahead of time (Native AOT). Measured at step 1 against ReadyToRun on this PC,
# with everything the program needs working both ways: first frame 0.60 s against 1.03 s, memory 210 MB against
# 253 MB, files 46 MB against 177 MB. It needs the C++ linker of Visual Studio Build Tools (MSVC x64 tools and a
# Windows SDK); -Mode r2r publishes ReadyToRun where that is not installed.
param(
    [string]$Only = "",
    [string]$Configuration = "Release",
    [ValidateSet("aot", "r2r", "r2rtrim")] [string]$Mode = "aot",
    [switch]$NoAot,     # for -Only: leave the ahead-of-time analyzers out
    [switch]$Personal,  # personal edition (PERSONAL_BUILD -> app-personal\AlbumPlayer-Personal.exe)
    [switch]$OneEdition # distribution build only, without the personal one after it
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$storePreview = $Configuration -eq "StorePreview"
if ($storePreview -and $Personal) { throw "StorePreview cannot include personal features." }

. (Join-Path $here "tools\dotnet-env.ps1")
$albumGate = Enter-AlbumBuild
try {

Push-Location $here
try {
    if ($Only) {
        $extra = @()
        if ($NoAot) { $extra += "-p:AlbumPlayerAot=false" }
        if ($Personal) { $extra += "-p:PersonalBuild=true" }
        $project = Get-ChildItem -Path (Join-Path $here "src"), (Join-Path $here "tests") -Recurse -Filter "AlbumPlayer.$Only.csproj" | Select-Object -First 1
        if (-not $project) { throw "No project named AlbumPlayer.$Only" }
        & $dotnet build $project.FullName -c $Configuration --nologo -v:q -consoleLoggerParameters:NoSummary @serialBuild @extra
        exit $LASTEXITCODE
    }
    $exeName = if ($Personal) { "AlbumPlayer-Personal.exe" } else { "AlbumPlayer.exe" }
    $appDirName = if ($Personal) { "app-personal" } else { "app" }
    $stageName = if ($Personal) { "app-personal-new" } else { "app-new" }
    $oldPrefix = if ($Personal) { "app-personal-old-" } else { "app-old-" }
    if ($storePreview) {
        $appDirName = "out\store-preview"
        $stageName = "store-preview-new"
        $oldPrefix = "store-preview-old-"
    }
    $publishExtra = @("-p:AlbumPlayerPublish=$Mode")
    if ($Personal) { $publishExtra += "-p:PersonalBuild=true" }
    # Published into a fresh folder first, so a failed build never leaves app\ half new and half old.
    $staging = Join-Path $here ("out\" + $stageName)
    if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
    & $dotnet publish (Join-Path $here "src\AlbumPlayer.App\AlbumPlayer.App.csproj") -c $Configuration -r win-x64 --self-contained `
        @publishExtra -o $staging --nologo -v:q -consoleLoggerParameters:NoSummary @serialBuild
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    # The bundled FFmpeg (LGPL, shared libraries) goes into tools\ beside the program, with its license. It is
    # kept in .ffmpeg\bin on this PC and is not in the repository; without it the program still runs and makes
    # tile pictures with Windows' own thumbnails.
    $ffmpeg = Join-Path $here ".ffmpeg\bin"
    if (Test-Path -LiteralPath (Join-Path $ffmpeg "ffmpeg.exe")) {
        $tools = Join-Path $staging "tools"
        New-Item -ItemType Directory -Force -Path $tools | Out-Null
        Copy-Item -Path (Join-Path $ffmpeg "*") -Destination $tools -Force
    } else { Write-Host "note: no FFmpeg in .ffmpeg\bin; the app is built without tools\" }
    # The player's library (the official LGPL build of libmpv, kept in .mpv on this PC and not in the repository)
    # goes beside the program with its license. Without it the large view can't play.
    $mpv = Join-Path $here ".mpv"
    if (Test-Path -LiteralPath (Join-Path $mpv "libmpv-2.dll")) {
        Copy-Item -LiteralPath (Join-Path $mpv "libmpv-2.dll") -Destination (Join-Path $staging "libmpv-2.dll") -Force
        Copy-Item -LiteralPath (Join-Path $mpv "LICENSE.LGPL") -Destination (Join-Path $staging "libmpv-LICENSE.LGPL.txt") -Force -ErrorAction SilentlyContinue
    } else { Write-Host "note: no libmpv in .mpv; the app is built without the player" }
    # What cuts a JPG original without compressing it again (libjpeg-turbo 3.2.1's turbojpeg.dll, the official build from
    # github.com/libjpeg-turbo/libjpeg-turbo, kept in .jpeg on this PC and not in the repository) goes beside the program with its
    # licenses. Without it a JPG original is not cut, and the large view says why.
    $jpeg = Join-Path $here ".jpeg"
    if (Test-Path -LiteralPath (Join-Path $jpeg "turbojpeg.dll")) {
        Copy-Item -LiteralPath (Join-Path $jpeg "turbojpeg.dll") -Destination (Join-Path $staging "turbojpeg.dll") -Force
        Copy-Item -LiteralPath (Join-Path $jpeg "LICENSE.md") -Destination (Join-Path $staging "libjpeg-turbo-LICENSE.md.txt") -Force -ErrorAction SilentlyContinue
        Copy-Item -LiteralPath (Join-Path $jpeg "README.ijg") -Destination (Join-Path $staging "libjpeg-turbo-README.ijg.txt") -Force -ErrorAction SilentlyContinue
    } else { Write-Host "note: no turbojpeg.dll in .jpeg; the app is built without cutting JPG originals" }
    # What finds people by face: the two models and ONNX Runtime with their licenses (the files LoveMyShelf has; kept in .ai
    # on this PC and not in the repository). Without them the window about faces says that they are missing.
    $ai = Join-Path $here ".ai"
    if (Test-Path -LiteralPath (Join-Path $ai "onnxruntime.dll")) {
        New-Item -ItemType Directory -Force -Path (Join-Path $staging "ai") | Out-Null
        Copy-Item -Path (Join-Path $ai "*") -Destination (Join-Path $staging "ai") -Force
    } else { Write-Host "note: no ONNX Runtime in .ai; the app is built without finding faces" }
    if ($exeName -ne "AlbumPlayer.exe") { Move-Item -LiteralPath (Join-Path $staging "AlbumPlayer.exe") -Destination (Join-Path $staging $exeName) }
    # Native IExplorerCommand shell menu DLL for the Store MSIX package (Windows 11 top-level right-click menu).
    $menuSrc = Join-Path $here "src\AlbumPlayer.ShellMenu\ExplorerCommand.cpp"
    $menuDef = Join-Path $here "src\AlbumPlayer.ShellMenu\AlbumPlayerMenu.def"
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (-not $Personal -and (Test-Path -LiteralPath $menuSrc) -and (Test-Path -LiteralPath $vswhere)) {
        $vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        $vcvars = if ($vsPath) { Join-Path $vsPath "VC\Auxiliary\Build\vcvars64.bat" } else { "" }
        if ($vcvars -and (Test-Path -LiteralPath $vcvars)) {
            $menuTmp = Join-Path $here "out\shellmenu-obj"
            if (Test-Path -LiteralPath $menuTmp) { Remove-Item -LiteralPath $menuTmp -Recurse -Force }
            New-Item -ItemType Directory -Force -Path $menuTmp | Out-Null
            $menuObj = Join-Path $menuTmp "ExplorerCommand.obj"
            $menuLib = Join-Path $menuTmp "AlbumPlayerMenu.lib"
            $menuDll = Join-Path $staging "AlbumPlayerMenu.dll"
            $cmdLine = "call `"$vcvars`" >nul && cl.exe /nologo /O2 /MT /LD /EHsc /DUNICODE /D_UNICODE /Fo`"$menuObj`" `"$menuSrc`" /Fe`"$menuDll`" /link /IMPLIB:`"$menuLib`" /DEF:`"$menuDef`" ole32.lib shell32.lib shlwapi.lib advapi32.lib"
            & cmd.exe /c $cmdLine
            if ($LASTEXITCODE -ne 0) { throw "AlbumPlayerMenu.dll build failed" }
            Remove-Item -LiteralPath $menuTmp -Recurse -Force
        } else { Write-Host "note: no MSVC vcvars64.bat; built without AlbumPlayerMenu.dll" }
    }
    $app = Join-Path $here $appDirName
    New-Item -ItemType Directory -Force -Path $app | Out-Null
    # The program may be open right now, and nobody is asked to close it. Windows does not let a running program's
    # files be deleted, but it lets them be renamed: the old files are moved aside one by one and the new ones put
    # in their place. The open copy carries on with the old files until it is closed; opened again, it is the new one.
    $old = Join-Path $here ("out\" + $oldPrefix + (Get-Date -Format "yyyyMMdd-HHmmss"))
    foreach ($file in Get-ChildItem -LiteralPath $app -Recurse -File) {
        $target = Join-Path $old $file.FullName.Substring($app.Length + 1)
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
        Move-Item -LiteralPath $file.FullName -Destination $target
    }
    foreach ($file in Get-ChildItem -LiteralPath $staging -Recurse -File) {
        $target = Join-Path $app $file.FullName.Substring($staging.Length + 1)
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
        Move-Item -LiteralPath $file.FullName -Destination $target
    }
    Remove-Item -LiteralPath $staging -Recurse -Force
    # Copies set aside by earlier builds go once nothing is using them any more (a copy still open is left for next time).
    foreach ($folder in Get-ChildItem -LiteralPath (Join-Path $here "out") -Directory -Filter ($oldPrefix + "*")) {
        try { Remove-Item -LiteralPath $folder.FullName -Recurse -Force -ErrorAction Stop } catch { }
    }
    $exe = Get-Item -LiteralPath (Join-Path $app $exeName)
    $files = Get-ChildItem -LiteralPath $app -Recurse -File
    $editionTag = if ($Personal) { ", personal" } else { "" }
    Write-Host ("{0}\{1}  {2:N1} MB  {3:yyyy-MM-dd HH:mm:ss}  ({4} files, {5:N1} MB in all, {6}{7})" -f `
        $appDirName, $exeName, ($exe.Length / 1MB), $exe.LastWriteTime, $files.Count, (($files | Measure-Object -Property Length -Sum).Sum / 1MB), $Mode, $editionTag)
} finally { Pop-Location }
} finally { Exit-AlbumBuild $albumGate }
