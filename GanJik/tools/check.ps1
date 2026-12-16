# Builds the check program and runs the named checks with nothing showing: no window, no console, no error box.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\check.ps1 hidden scale
# Output comes back as text; pictures go to tests\checks\bin\Release\...\out\.
$ErrorActionPreference = "Stop"
. (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "dotnet-env.ps1")
$albumGate = Enter-AlbumBuild
try {
$project = Join-Path $ganjikRoot "tests\checks\AlbumPlayer.Checks.csproj"
$built = & $dotnet build $project -c Release --nologo -v:q -consoleLoggerParameters:NoSummary @serialBuild 2>&1
if ($LASTEXITCODE -ne 0) {
    $built | Select-String -Pattern "error" | ForEach-Object { $_.Line.Substring(0, [Math]::Min(340, $_.Line.Length)) } | Sort-Object -Unique | Select-Object -First 30
    exit 1
}
$exe = Join-Path $ganjikRoot "tests\checks\bin\Release\net10.0-windows10.0.19041.0\AlbumPlayer.Checks.exe"
$out = Join-Path $env:TEMP ("ganjik-check-" + [guid]::NewGuid().ToString("N") + ".txt")
$list = @($args)
if ($list.Count -eq 0) { $list = @("all") }
$p = Start-Process -FilePath $exe -ArgumentList $list -WindowStyle Hidden -PassThru -RedirectStandardOutput $out -RedirectStandardError ($out + ".err")
$null = $p.Handle   # held from the start, or PowerShell can't read the exit code of a process that has ended
# The first seekhover run encodes an hour of video and a 4K clip, possibly with a second encoder.
$minutes = if ($list -contains "seekhover") { 15 } else { 10 }
$ended = $p.WaitForExit($minutes * 60000)
if (-not $ended) { $p.Kill(); $p.WaitForExit(5000) | Out-Null }
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Get-Content -LiteralPath $out -Encoding UTF8
Get-Content -LiteralPath ($out + ".err") -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -First 40
Remove-Item -LiteralPath $out, ($out + ".err") -ErrorAction SilentlyContinue
if (-not $ended) {
    $duration = if ($minutes -eq 10) { "ten" } else { "fifteen" }
    Write-Host "FAIL  the checks did not end within $duration minutes and were stopped"
    Write-Host "exit 1"
    exit 1
}
Write-Host ("exit " + $p.ExitCode)
exit $p.ExitCode
} finally { Exit-AlbumBuild $albumGate }
