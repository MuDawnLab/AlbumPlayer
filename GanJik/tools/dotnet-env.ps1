# Shared by build.ps1 and test.ps1: points at the .NET 10 SDK in the lab folder and keeps everything it writes
# inside App\ (packages in .nuget, its own settings in .dotnet-home). No telemetry.
# The lab folder has a Korean name; it is found by looking for the SDK, so this file stays plain ASCII
# (Windows PowerShell reads a script without a byte-order mark in the system code page).
$ganjikRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$workRoot = Split-Path -Parent $ganjikRoot
$dotnet = $null
foreach ($first in Get-ChildItem -LiteralPath $workRoot -Directory) {
    foreach ($second in Get-ChildItem -LiteralPath $first.FullName -Directory -ErrorAction SilentlyContinue) {
        $candidate = Join-Path $second.FullName ".dotnet\dotnet.exe"
        if (Test-Path -LiteralPath $candidate) { $dotnet = $candidate; break }
    }
    if ($dotnet) { break }
}
if (-not $dotnet) { throw "The .NET SDK (.dotnet\dotnet.exe) was not found under $workRoot" }
$env:DOTNET_ROOT = Split-Path -Parent $dotnet
$env:DOTNET_MULTILEVEL_LOOKUP = "0"
$env:DOTNET_CLI_HOME = Join-Path $ganjikRoot ".dotnet-home"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = "false"
$env:NUGET_XMLDOC_MODE = "skip"
$env:MSBUILDDISABLENODEREUSE = "1"
# Ahead-of-time publishing looks the C++ linker up through Visual Studio's own scripts. One of them calls
# vswhere.exe by its bare name; when that is not on the PATH its complaint lands in the output the .NET build
# reads the linker's folder from, and the publish fails. So the folder vswhere.exe lives in goes on the PATH.
$vsInstaller = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer"
if (Test-Path -LiteralPath (Join-Path $vsInstaller "vswhere.exe")) { $env:PATH = $vsInstaller + ";" + $env:PATH }

# Limit compilation without changing the processor count seen by measurements or tests.
$serialBuild = @("-m:1", "-p:BuildInParallel=false", "-p:RestoreDisableParallel=true",
    "-p:UseSharedCompilation=false", "-p:IlcSingleThreaded=true")

function Enter-AlbumBuild {
    $gate = [Threading.Mutex]::new($false, 'Local\AlbumPlayer.BuildAndTest')
    try {
        try {
            if (-not $gate.WaitOne(0)) {
                Write-Host "Waiting for the active Album Player build or test to finish..."
                $null = $gate.WaitOne()
            }
        } catch [Threading.AbandonedMutexException] {
            # The previous shell ended unexpectedly. WaitOne transferred ownership.
        }
        # A test executable can outlive the shell that started it.
        $running = Get-Process -Name AlbumPlayer.Checks, AlbumPlayer.Tests, AlbumPlayer.UiTests -ErrorAction SilentlyContinue
        if ($running) {
            Write-Host "Waiting for the running Album Player tests to finish..."
            foreach ($process in $running) { $process.WaitForExit() }
        }
        return $gate
    } catch {
        try { $gate.ReleaseMutex() } catch [ApplicationException] { }
        $gate.Dispose()
        throw
    }
}

function Exit-AlbumBuild([Threading.Mutex]$gate) {
    try { $gate.ReleaseMutex() } finally { $gate.Dispose() }
}
