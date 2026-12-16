# Runs Album Player's tests. No window is ever shown and only made-up files are used.
#   powershell -NoProfile -ExecutionPolicy Bypass -File test.ps1            # layer 1 and 2: rules, numbers, records
#   powershell -NoProfile -ExecutionPolicy Bypass -File test.ps1 -Layout    # layer 3: every window laid out without a window
#   powershell -NoProfile -ExecutionPolicy Bypass -File test.ps1 -Windows   # layer 4 and 5: hidden real windows, lag
# The exit code is the number of failed parts.
param(
    [switch]$Layout,
    [switch]$Windows,
    [switch]$All,
    [string]$Filter = "",
    [switch]$StorePreview
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "tools\dotnet-env.ps1")
$albumGate = Enter-AlbumBuild
try {
$failed = 0
$configuration = if ($StorePreview) { "StorePreview" } else { "Release" }

function Build-And-Run([string]$project, [string]$exeName, [string[]]$runArgs) {
    & $dotnet build (Join-Path $here $project) -c $configuration --nologo -v:q -consoleLoggerParameters:NoSummary @serialBuild | Out-Host
    if ($LASTEXITCODE -ne 0) { return 1 }
    $folder = Split-Path -Parent (Join-Path $here $project)
    $exe = Get-ChildItem -Path (Join-Path $folder "bin\$configuration") -Recurse -Filter $exeName | Select-Object -First 1
    if (-not $exe) { Write-Host "Not built: $exeName"; return 1 }
    # Started hidden and waited for: no console window flashes.
    $out = Join-Path $env:TEMP ("ganjik-test-" + [guid]::NewGuid().ToString("N") + ".txt")
    $p = Start-Process -FilePath $exe.FullName -ArgumentList $runArgs -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput $out -RedirectStandardError ($out + ".err")
    $null = $p.Handle   # held from the start, or PowerShell can't read the exit code of a process that has ended
    # A complete sweep can take longer than the watchdog. Reset it when another case reports progress.
    $idle = [Diagnostics.Stopwatch]::StartNew()
    $printed = 0
    do {
        $ended = $p.WaitForExit(1000)
        if ($ended) { $p.WaitForExit() }
        $lines = @(Get-Content -LiteralPath $out -Encoding UTF8)
        while ($printed -lt $lines.Count) {
            Write-Host $lines[$printed]
            $printed++
            $idle.Restart()
        }
    } while (-not $ended -and $idle.ElapsedMilliseconds -lt 900000)
    if (-not $ended) { $p.Kill(); $p.WaitForExit(5000) | Out-Null; Write-Host "FAIL  $exeName stopped after fifteen minutes without progress" }
    Get-Content -LiteralPath ($out + ".err") -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -Last 20 | ForEach-Object { Write-Host $_ }
    Remove-Item -LiteralPath $out, ($out + ".err") -ErrorAction SilentlyContinue
    if (-not $ended -or $p.ExitCode -ne 0) { return 1 }
    return 0
}

Push-Location $here
try {
    $logicArgs = @("-noLogo", "-parallel", "none")
    if ($Filter) { $logicArgs += @("-method", $Filter) }
    if (-not $Layout -and -not $Windows -or $All) {
        $failed += Build-And-Run "tests\AlbumPlayer.Tests\AlbumPlayer.Tests.csproj" "AlbumPlayer.Tests.exe" $logicArgs
    }
    if ($Layout -or $All) {
        $layoutArgs = @("-noLogo", "-parallel", "none", "-showLiveOutput", "-reporter", "verbose")
        if ($Filter) { $layoutArgs += @("-method", $Filter) }
        $failed += Build-And-Run "tests\AlbumPlayer.UiTests\AlbumPlayer.UiTests.csproj" "AlbumPlayer.UiTests.exe" $layoutArgs
    }
    if ($Windows -or $All) {
        $failed += Build-And-Run "tests\checks\AlbumPlayer.Checks.csproj" "AlbumPlayer.Checks.exe" @("all")
    }
} finally { Pop-Location }
exit $failed
} finally { Exit-AlbumBuild $albumGate }
