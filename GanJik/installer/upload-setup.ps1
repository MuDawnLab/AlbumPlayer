# Adds AlbumPlayer-Setup.exe to an already published GitHub release (for example v1.0.0), nothing else.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File installer\upload-setup.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File installer\upload-setup.ps1 -CheckOnly
#
# Uses the GitHub sign-in stored by Git Credential Manager. The token is never printed.
# Never replaces or deletes an existing asset with a different hash.
param(
    [string]$Setup,
    [string]$Tag,
    [switch]$CheckOnly
)
$ErrorActionPreference = "Stop"
$repoName = "MuDawnLab/AlbumPlayer"
$api = "https://api.github.com"
$projectRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$releaseDir = Join-Path $projectRoot "Release\GitHub\release"
if (-not $Setup) { $Setup = Join-Path $releaseDir "AlbumPlayer-Setup.exe" }
$file = Get-Item -LiteralPath $Setup
if ($file.Name -ne "AlbumPlayer-Setup.exe") { throw "The file must be named AlbumPlayer-Setup.exe." }

$v = $file.VersionInfo.FileVersion
if ($v -notmatch '^(\d+)\.(\d+)\.(\d+)') { throw "Could not read the setup's version ($v)." }
$version = "$($Matches[1]).$($Matches[2]).$($Matches[3])"
if (-not $Tag) { $Tag = "v$version" }
if ($Tag -ne "v$version") { throw "The setup is $version but the release is $Tag. Stopped." }
$hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLower()
Write-Host ("Setup {0}: {1:N1} MB, SHA-256 {2}" -f $version, ($file.Length / 1MB), $hash)
Write-Host "Release: $Tag"
if ($CheckOnly) { Write-Host "Check only: nothing was uploaded."; return }

$cred = "protocol=https`nhost=github.com`n`n" | git credential fill
$token = ($cred | Where-Object { $_ -like 'password=*' }) -replace '^password=', ''
if (-not $token) { throw "No GitHub sign-in found." }
$h = @{ Authorization = "Bearer $token"; Accept = "application/vnd.github+json"; "User-Agent" = "AlbumPlayer-publish"; "X-GitHub-Api-Version" = "2022-11-28" }

$rel = Invoke-RestMethod "$api/repos/$repoName/releases/tags/$Tag" -Headers $h
if ($rel.draft) { throw "$Tag is still a draft." }
$assets = @(Invoke-RestMethod "$api/repos/$repoName/releases/$($rel.id)/assets?per_page=100" -Headers $h | ForEach-Object { $_ })
$have = $assets | Where-Object { $_.name -eq $file.Name }
if ($have) {
    if ($have.state -eq "uploaded" -and $have.size -eq $file.Length -and (-not $have.digest -or $have.digest -eq "sha256:$hash")) {
        Write-Host "Already there: $($file.Name)"; return
    }
    throw "A different $($file.Name) is already on $Tag. Nothing was changed."
}

$base = $rel.upload_url -replace '\{.*$', ''
$headerFile = Join-Path ([IO.Path]::GetTempPath()) ("ap-upload-" + [Guid]::NewGuid().ToString("N") + ".txt")
[IO.File]::WriteAllText($headerFile, "Authorization: Bearer $token`r`nAccept: application/vnd.github+json`r`nX-GitHub-Api-Version: 2022-11-28`r`nContent-Type: application/octet-stream`r`n", (New-Object Text.UTF8Encoding($false)))
try {
    Write-Host "Uploading..."
    $curl = Join-Path $env:WINDIR "System32\curl.exe"
    & $curl --silent --show-error --fail --retry 3 --retry-delay 10 --retry-all-errors --max-time 3600 -A "AlbumPlayer-publish" -H "@$headerFile" -X POST -T $file.FullName "$base`?name=$($file.Name)" -o NUL
    if ($LASTEXITCODE -ne 0) { throw "Upload failed (curl $LASTEXITCODE). Run the same command again." }
} finally { Remove-Item -LiteralPath $headerFile -ErrorAction SilentlyContinue }

$a = @(Invoke-RestMethod "$api/repos/$repoName/releases/$($rel.id)/assets?per_page=100" -Headers $h | ForEach-Object { $_ }) | Where-Object { $_.name -eq $file.Name }
if (-not $a -or $a.state -ne "uploaded" -or $a.size -ne $file.Length) { throw "Upload check failed." }
if ($a.digest -and $a.digest -ne "sha256:$hash") { throw "Digest check failed." }
Write-Host "Done: https://github.com/$repoName/releases/download/$Tag/$($file.Name)"
