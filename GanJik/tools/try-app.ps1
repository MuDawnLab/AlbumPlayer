# Runs the built program itself (app\AlbumPlayer.exe) the way a person would start it, with nothing showing and on
# records of its own: starts it, reads when its first frame came, starts a second copy with a file while the
# first is up (it must hand the file over and leave at once), and looks at what was left in the records folder.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\try-app.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$exe = Join-Path $root "app\AlbumPlayer.exe"
if (-not (Test-Path -LiteralPath $exe)) { throw "Not built: $exe" }
$item = Get-Item -LiteralPath $exe
Write-Host ("app\AlbumPlayer.exe  {0:N1} MB  built {1:yyyy-MM-dd HH:mm:ss}" -f ($item.Length / 1MB), $item.LastWriteTime)
$failed = 0
$data = Join-Path $env:TEMP ("ganjik-try-" + [guid]::NewGuid().ToString("N"))
$report = Join-Path $env:TEMP ("ganjik-try-" + [guid]::NewGuid().ToString("N") + ".txt")

# 1. The first copy: hidden, on its own records, closes itself two seconds after its first frame.
$first = Start-Process -FilePath $exe -ArgumentList @("--check", "startup", "--out", $report, "--nofocus", "--data", $data) -WindowStyle Hidden -PassThru
$null = $first.Handle   # held from the start, or PowerShell can't read the exit code of a process that has ended
Start-Sleep -Milliseconds 1200

# 2. A second copy with a file to open, while the first is up: it hands the path over and leaves. The path has
#    spaces and Korean in it, as real ones do; Start-Process joins its arguments with spaces and adds no quotes,
#    so the quotes are written here (File Explorer passes a path quoted in the same way).
$path = "C:\made up\" + [char]0xACE0 + [char]0xC591 + [char]0xC774 + " video"
$clock = [Diagnostics.Stopwatch]::StartNew()
$second = Start-Process -FilePath $exe -ArgumentList @("--nofocus", "--data", $data, ('"' + $path + '"')) -WindowStyle Hidden -PassThru
$null = $second.Handle
$left = $second.WaitForExit(5000)
$ms = $clock.ElapsedMilliseconds
if ($left -and $second.ExitCode -eq 0) { Write-Host "ok    second copy handed its file over and left in $ms ms" }
else { Write-Host "FAIL  second copy: left=$left exit=$($second.ExitCode)"; $failed++; if (-not $left) { $second.Kill() } }

# 3. A helper run with missing arguments exits with code 64, bypassing the single-instance check even while the app is up.
$child = Start-Process -FilePath $exe -ArgumentList @("--faces") -WindowStyle Hidden -PassThru
$null = $child.Handle
if ($child.WaitForExit(5000) -and $child.ExitCode -eq 64) { Write-Host "ok    a helper run is told apart before the one-copy check (exit 64)" }
else { Write-Host "FAIL  helper run: exit=$($child.ExitCode)"; $failed++ }

if (-not $first.WaitForExit(20000)) { Write-Host "FAIL  the first copy did not close"; $first.Kill(); $failed++ }
elseif ($first.ExitCode -ne 0) { Write-Host "FAIL  the first copy ended with $($first.ExitCode)"; $failed++ }
else { Write-Host "ok    the first copy closed by itself, exit 0" }

if (Test-Path -LiteralPath $report) {
    $line = Get-Content -LiteralPath $report -Raw -Encoding UTF8
    Remove-Item -LiteralPath $report
    Write-Host ("ok    " + ($line -replace " pending_path=.*$", ""))
    # What the first copy was handed is the whole path, spaces and Korean included.
    if ($line.Contains("pending_path=[" + $path + "]")) { Write-Host "ok    the first copy received the whole path (with spaces and Korean)" }
    else { Write-Host ("FAIL  the first copy received: " + ($line -replace "^.*pending_path=", "")); $failed++ }
} else { Write-Host "FAIL  no start-up report"; $failed++ }

# 4. What it left behind: the two record files, closed cleanly, and no error file.
$names = (Get-ChildItem -LiteralPath $data -File | Sort-Object Name | ForEach-Object { "{0} ({1:N0} bytes)" -f $_.Name, $_.Length }) -join ", "
Write-Host "      records folder: $names"
if (-not (Test-Path -LiteralPath (Join-Path $data "library.sqlite"))) { Write-Host "FAIL  no library.sqlite"; $failed++ }
if (-not (Test-Path -LiteralPath (Join-Path $data "cache.sqlite"))) { Write-Host "FAIL  no cache.sqlite"; $failed++ }
if (Test-Path -LiteralPath (Join-Path $data "errors.txt")) {
    Write-Host "FAIL  errors.txt has:"
    Get-Content -LiteralPath (Join-Path $data "errors.txt") -Encoding UTF8 | Select-Object -First 12 | ForEach-Object { Write-Host "      $_" }
    $failed++
} else { Write-Host "ok    no errors.txt" }
$wal = Join-Path $data "library.sqlite-wal"
if ((Test-Path -LiteralPath $wal) -and (Get-Item -LiteralPath $wal).Length -gt 0) { Write-Host "FAIL  library.sqlite was not closed cleanly"; $failed++ }
else { Write-Host "ok    the records were closed cleanly" }
Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "exit $failed"
exit $failed
