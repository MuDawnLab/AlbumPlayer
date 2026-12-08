# Builds the maker of old records (OldMaker.exe) into out\oldapp: the old app's own sources (only read) and OldMaker.cs.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\oldapp\build.ps1
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$ganjik = Split-Path -Parent (Split-Path -Parent $here)
$source = Join-Path (Split-Path -Parent $ganjik) "LoveMyShelf\src"
$out = Join-Path $ganjik "out\oldapp"
New-Item -ItemType Directory -Force -Path $out | Out-Null
$framework = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$arguments = @("/nologo", "/target:exe", "/platform:anycpu", "/optimize+", "/codepage:65001", "/main:LoveMyShelf.OldMaker", "/out:$(Join-Path $out 'OldMaker.exe')",
    "/resource:$source\Theme.xaml,LoveMyShelf.Theme.xaml", "/resource:$source\release-notes.xml,LoveMyShelf.release-notes.xml")
foreach ($r in @("System.dll", "System.Core.dll", "System.Data.dll", "System.Xml.dll", "System.Xml.Linq.dll", "System.Drawing.dll", "System.Windows.Forms.dll", "System.Xaml.dll", "WPF\PresentationCore.dll", "WPF\PresentationFramework.dll", "WPF\WindowsBase.dll",
        "System.Runtime.WindowsRuntime.dll", "System.Runtime.dll", "System.Runtime.InteropServices.WindowsRuntime.dll")) { $arguments += "/reference:" + (Join-Path $framework $r) }
foreach ($r in @("Windows.ApplicationModel.winmd", "Windows.Foundation.winmd", "Windows.Storage.winmd")) { $arguments += "/reference:" + (Join-Path $env:WINDIR ("System32\WinMetadata\" + $r)) }
$arguments += @(Get-ChildItem -LiteralPath $source -Filter "*.cs" | ForEach-Object { $_.FullName })
$arguments += (Join-Path $here "OldMaker.cs")
& (Join-Path $framework "csc.exe") @arguments
exit $LASTEXITCODE
