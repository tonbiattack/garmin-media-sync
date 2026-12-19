[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\GarminMediaSync')
)

$ErrorActionPreference = 'Stop'
$appName = 'GarminMediaSync'
$displayName = 'Garmin Media Sync'
$InstallDir = [IO.Path]::GetFullPath($InstallDir)
$targetExe = Join-Path $InstallDir "$appName.exe"

$running = @(Get-Process -Name $appName -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -and ([IO.Path]::GetFullPath($_.Path) -ieq $targetExe)
})
if ($running.Count -gt 0) {
    throw "Garmin Media Sync is running from $InstallDir. Close it and run uninstall.ps1 again."
}

$shortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) "$displayName.lnk"
if (Test-Path -LiteralPath $shortcutPath) {
    Remove-Item -LiteralPath $shortcutPath -Force
}

if (Test-Path -LiteralPath $InstallDir) {
    Remove-Item -LiteralPath $InstallDir -Recurse -Force
}

$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
if ($userPath) {
    $newPath = (($userPath -split ';') | Where-Object { $_ -and ($_.TrimEnd('\') -ine $InstallDir.TrimEnd('\')) }) -join ';'
    [Environment]::SetEnvironmentVariable('Path', $newPath, 'User')
}

Write-Host "Uninstalled Garmin Media Sync from $InstallDir"
Write-Host 'Settings, cache and logs in %LOCALAPPDATA%\GarminMediaSync were kept. Delete that folder if you no longer need them.'
