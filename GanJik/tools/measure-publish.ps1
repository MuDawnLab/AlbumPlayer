# Measure first, step 1, number 1: publishes the check program and the app both ways (ReadyToRun and ahead-of-time
# compiled), runs the "can this build do everything" probe in each, and measures start time, memory and size.
# Nothing shows on screen. Output folders: out\probe-r2r, out\probe-aot, out\app-r2r, out\app-aot.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\measure-publish.ps1 [-SkipPublish]
param([switch]$SkipPublish, [int]$Runs = 7, [string[]]$Modes = @("r2r", "aot"))
$ErrorActionPreference = "Stop"
. (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "dotnet-env.ps1")
$albumGate = Enter-AlbumBuild
try {
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$out = Join-Path $ganjikRoot "out"
# "powershell -File ... -Modes r2r,aot" hands the two over as one word: taken apart here.
$Modes = @($Modes | ForEach-Object { $_ -split "," } | Where-Object { $_ })

function Publish([string]$project, [string]$mode, [string]$folder) {
    $target = Join-Path $out $folder
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $log = & $dotnet publish (Join-Path $ganjikRoot $project) -c Release -r win-x64 --self-contained "-p:AlbumPlayerPublish=$mode" -o $target --nologo -v:q -consoleLoggerParameters:NoSummary @serialBuild 2>&1
    $ok = $LASTEXITCODE -eq 0
    Write-Host ("publish {0} ({1}): {2} in {3:N0} s" -f $folder, $mode, $(if ($ok) { "ok" } else { "FAILED" }), $clock.Elapsed.TotalSeconds)
    $log | Select-String -Pattern "error|warning" | ForEach-Object { $_.Line.Substring(0, [Math]::Min(300, $_.Line.Length)) } | Sort-Object -Unique | Select-Object -First 25 | ForEach-Object { Write-Host ("    " + $_) }
    return $ok
}

function Run-Hidden([string]$exe, [string[]]$list) {
    $file = Join-Path $env:TEMP ("ganjik-m-" + [guid]::NewGuid().ToString("N") + ".txt")
    $p = Start-Process -FilePath $exe -ArgumentList $list -WindowStyle Hidden -PassThru -Wait -RedirectStandardOutput $file -RedirectStandardError ($file + ".err")
    $text = Get-Content -LiteralPath $file -Encoding UTF8
    Remove-Item -LiteralPath $file, ($file + ".err") -ErrorAction SilentlyContinue
    return @{ Code = $p.ExitCode; Text = $text }
}

function Folder-Size([string]$folder) {
    $files = Get-ChildItem -LiteralPath $folder -Recurse -File
    $sum = ($files | Measure-Object -Property Length -Sum).Sum
    return ("{0:N1} MB in {1} files" -f ($sum / 1MB), $files.Count)
}

function Median([double[]]$values) {
    $sorted = $values | Sort-Object
    return $sorted[[int][Math]::Floor($sorted.Count / 2)]
}

if (-not $SkipPublish) {
    foreach ($mode in $Modes) {
        [void](Publish "tests\checks\AlbumPlayer.Checks.csproj" $mode "probe-$mode")
        [void](Publish "src\AlbumPlayer.App\AlbumPlayer.App.csproj" $mode "app-$mode")
    }
}

foreach ($mode in $Modes) {
    Write-Host ""
    Write-Host "===== $mode ====="
    $probe = Join-Path $out "probe-$mode\AlbumPlayer.Checks.exe"
    if (Test-Path -LiteralPath $probe) {
        $r = Run-Hidden $probe @("probe")
        $r.Text | ForEach-Object { Write-Host $_ }
        Write-Host ("probe exit " + $r.Code)
    } else { Write-Host "probe: not published" }

    $app = Join-Path $out "app-$mode\AlbumPlayer.exe"
    if (Test-Path -LiteralPath $app) {
        Write-Host ("app folder: " + (Folder-Size (Join-Path $out "app-$mode")) + ", AlbumPlayer.exe " + ("{0:N1} MB" -f ((Get-Item -LiteralPath $app).Length / 1MB)))
        $data = Join-Path $env:TEMP ("ganjik-start-" + [guid]::NewGuid().ToString("N"))
        $first = @(); $shown = @(); $work = @(); $private = @()
        for ($i = 0; $i -lt $Runs; $i++) {
            $report = Join-Path $env:TEMP ("ganjik-start-" + [guid]::NewGuid().ToString("N") + ".txt")
            $p = Start-Process -FilePath $app -ArgumentList @("--check", "startup", "--out", $report, "--nofocus", "--data", $data, "--width", "1280", "--height", "672") -WindowStyle Hidden -PassThru
            if (-not $p.WaitForExit(30000)) { $p.Kill(); Write-Host "    run $i did not end in 30 s"; continue }
            if (Test-Path -LiteralPath $report) {
                $line = Get-Content -LiteralPath $report -Raw
                Remove-Item -LiteralPath $report
                if ($i -gt 0) {   # the first run also makes the records and warms the disk cache: left out
                    if ($line -match "shown_ms=(\d+) first_frame_ms=(\d+) working_set_mb=([\d.]+) private_mb=([\d.]+)") {
                        $shown += [double]$Matches[1]; $first += [double]$Matches[2]; $work += [double]$Matches[3]; $private += [double]$Matches[4]
                    }
                } else { Write-Host ("    first run (left out): " + $line) }
            } else { Write-Host "    run $i wrote no report (exit $($p.ExitCode))" }
        }
        if ($first.Count -gt 0) {
            Write-Host ("start to first frame: median {0:N0} ms (fastest {1:N0}, slowest {2:N0}) over {3} runs; window shown at median {4:N0} ms" -f (Median $first), ($first | Measure-Object -Minimum).Minimum, ($first | Measure-Object -Maximum).Maximum, $first.Count, (Median $shown))
            Write-Host ("memory after 2 s idle: working set median {0:N0} MB, private median {1:N0} MB" -f (Median $work), (Median $private))
        }
        Remove-Item -LiteralPath $data -Recurse -Force -ErrorAction SilentlyContinue
    } else { Write-Host "app: not published" }
}
} finally { Exit-AlbumBuild $albumGate }
