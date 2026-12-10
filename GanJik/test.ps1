# Runs Album Player's tests. No window is ever shown and only made-up files are used.
#   powershell -NoProfile -ExecutionPolicy Bypass -File test.ps1            # layer 1 and 2: rules, numbers, records
#   powershell -NoProfile -ExecutionPolicy Bypass -File test.ps1 -Layout    # layer 3: every window laid out without a window
#   powershell -NoProfile -ExecutionPolicy Bypass -File test.ps1 -Windows   # layer 4 and 5: hidden real windows, lag
# The exit code is the number of failed parts.
param(
    [switch]$Layout,
    [switch]$Windows,
    [switch]$All,
    [string]$Filter = ""
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $here "tools\dotnet-env.ps1")
$failed = 0

function Build-And-Run([string]$project, [string]$exeName, [string[]]$runArgs) {
    & $dotnet build (Join-Path $here $project) -c Release --nologo -v:q -consoleLoggerParameters:NoSummary | Out-Host
    if ($LASTEXITCODE -ne 0) { return 1 }
    $folder = Split-Path -Parent (Join-Path $here $project)
    $exe = Get-ChildItem -Path (Join-Path $folder "bin\Release") -Recurse -Filter $exeName | Select-Object -First 1
    if (-not $exe) { Write-Host "Not built: $exeName"; return 1 }
    # Started hidden and waited for: no console window flashes.
    $out = Join-Path $env:TEMP ("ganjik-test-" + [guid]::NewGuid().ToString("N") + ".txt")
    $p = Start-Process -FilePath $exe.FullName -ArgumentList $runArgs -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput $out -RedirectStandardError ($out + ".err")
    $null = $p.Handle   # held from the start, or PowerShell can't read the exit code of a process that has ended
    # A run that never ends is stopped and counted as failed.
    $ended = $p.WaitForExit(900000)
    if (-not $ended) { $p.Kill(); $p.WaitForExit(5000) | Out-Null; Write-Host "FAIL  $exeName did not end within fifteen minutes and was stopped" }
    Get-Content -LiteralPath $out -Encoding UTF8 | Select-Object -Last 60 | ForEach-Object { Write-Host $_ }
    Get-Content -LiteralPath ($out + ".err") -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -Last 20 | ForEach-Object { Write-Host $_ }
    Remove-Item -LiteralPath $out, ($out + ".err") -ErrorAction SilentlyContinue
    if (-not $ended -or $p.ExitCode -ne 0) { return 1 }
    return 0
}

Push-Location $here
try {
    $logicArgs = @("-noLogo")
    if ($Filter) { $logicArgs += @("-method", $Filter) }
    if (-not $Layout -and -not $Windows -or $All) {
        $failed += Build-And-Run "tests\AlbumPlayer.Tests\AlbumPlayer.Tests.csproj" "AlbumPlayer.Tests.exe" $logicArgs
    }
    if ($Layout -or $All) {
        $failed += Build-And-Run "tests\AlbumPlayer.UiTests\AlbumPlayer.UiTests.csproj" "AlbumPlayer.UiTests.exe" @("-noLogo")
    }
    if ($Windows -or $All) {
        $failed += Build-And-Run "tests\checks\AlbumPlayer.Checks.csproj" "AlbumPlayer.Checks.exe" @("all")
    }
} finally { Pop-Location }
exit $failed
