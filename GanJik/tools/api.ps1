# Looks an Avalonia API up in the packages that were downloaded (tools\apidump). For whoever writes the code:
# the installed version is asked, instead of guessing from memory.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\api.ps1 T Window Popup    # every member of the types
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\api.ps1 F Transform       # types whose name has the text
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\api.ps1 M InheritsTransform  # members whose name has it
$ErrorActionPreference = "Stop"
. (Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) "dotnet-env.ps1")
$albumGate = Enter-AlbumBuild
try {
$project = Join-Path $ganjikRoot "tools\apidump\apidump.csproj"
$dll = Join-Path $ganjikRoot "tools\apidump\bin\Release\net10.0-windows10.0.19041.0\apidump.dll"
if (-not (Test-Path -LiteralPath $dll)) {
    & $dotnet build $project -c Release --nologo -v:q -consoleLoggerParameters:NoSummary @serialBuild | Out-Host
}
& $dotnet $dll @args
} finally { Exit-AlbumBuild $albumGate }
