# Publishes the check program compiled ahead of time (the way the app itself is shipped) and runs the named checks
# in it, with nothing showing. Measurements taken this way are the ones that count: the ordinary check build is
# translated while it runs, which makes the first seconds of everything slower than the real program.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\check-aot.ps1 sleep big
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\check-aot.ps1 -SkipPublish big
param([switch]$SkipPublish, [Parameter(ValueFromRemainingArguments = $true)] [string[]]$Names)
$ErrorActionPreference = "Stop"
. (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "dotnet-env.ps1")
$albumGate = Enter-AlbumBuild
try {
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$target = Join-Path $ganjikRoot "out\checks-aot"
if (-not $SkipPublish) {
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $log = & $dotnet publish (Join-Path $ganjikRoot "tests\checks\AlbumPlayer.Checks.csproj") -c Release -r win-x64 --self-contained "-p:AlbumPlayerPublish=aot" -o $target --nologo -v:q -consoleLoggerParameters:NoSummary @serialBuild 2>&1
    if ($LASTEXITCODE -ne 0) {
        $log | Select-String -Pattern "error" | ForEach-Object { $_.Line.Substring(0, [Math]::Min(340, $_.Line.Length)) } | Sort-Object -Unique | Select-Object -First 30
        Write-Host "publish FAILED"
        exit 1
    }
    Write-Host ("published ahead-of-time in {0:N0} s" -f $clock.Elapsed.TotalSeconds)
}
$exe = Join-Path $target "AlbumPlayer.Checks.exe"
if (-not (Test-Path -LiteralPath $exe)) { Write-Host "not published: $exe"; exit 1 }
$list = @($Names | Where-Object { $_ })
if ($list.Count -eq 0) { $list = @("all") }
$out = Join-Path $env:TEMP ("ganjik-check-" + [guid]::NewGuid().ToString("N") + ".txt")
$p = Start-Process -FilePath $exe -ArgumentList $list -WindowStyle Hidden -PassThru -RedirectStandardOutput $out -RedirectStandardError ($out + ".err")
$null = $p.Handle
$ended = $p.WaitForExit(900000)
if (-not $ended) { $p.Kill(); $p.WaitForExit(5000) | Out-Null }
Get-Content -LiteralPath $out -Encoding UTF8
Get-Content -LiteralPath ($out + ".err") -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -First 40
Remove-Item -LiteralPath $out, ($out + ".err") -ErrorAction SilentlyContinue
if (-not $ended) { Write-Host "FAIL  the checks did not end within fifteen minutes and were stopped"; Write-Host "exit 1"; exit 1 }
Write-Host ("exit " + $p.ExitCode)
exit $p.ExitCode
} finally { Exit-AlbumBuild $albumGate }
