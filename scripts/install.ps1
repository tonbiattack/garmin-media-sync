[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\GarminMediaSync')
)

$ErrorActionPreference = 'Stop'
$appName = 'GarminMediaSync'
$displayName = 'Garmin Media Sync'

$sourceDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$sourceDir = [IO.Path]::GetFullPath($sourceDir)
$sourceExe = Join-Path $sourceDir "$appName.exe"
if (-not (Test-Path -LiteralPath $sourceExe)) {
    throw "GarminMediaSync.exe was not found next to install.ps1 ($sourceDir)."
}

$InstallDir = [IO.Path]::GetFullPath($InstallDir)
$targetExe = Join-Path $InstallDir "$appName.exe"

if ($InstallDir -ine $sourceDir) {
    $running = @(Get-Process -Name $appName -ErrorAction SilentlyContinue | Where-Object {
        $_.Path -and ([IO.Path]::GetFullPath($_.Path) -ieq $targetExe)
    })
    if ($running.Count -gt 0) {
        throw "Garmin Media Sync is running from $InstallDir. Close it and run install.ps1 again."
    }

    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    Get-ChildItem -LiteralPath $sourceDir -Force |
        Where-Object { $_.Name -notin @('install.ps1', 'uninstall.ps1') } |
        Copy-Item -Destination $InstallDir -Recurse -Force
}

$programsDir = [Environment]::GetFolderPath('Programs')
$shortcutPath = Join-Path $programsDir "$displayName.lnk"
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $targetExe
$shortcut.WorkingDirectory = $InstallDir
$shortcut.Description = 'Garmin Media Sync - Garmin music and podcast manager'
$shortcut.IconLocation = "$targetExe,0"
$shortcut.Save()

$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
$pathEntries = if ($userPath) { $userPath -split ';' } else { @() }
$alreadyOnPath = @($pathEntries | Where-Object { $_ -and ($_.TrimEnd('\') -ieq $InstallDir.TrimEnd('\')) }).Count -gt 0
if (-not $alreadyOnPath) {
    [Environment]::SetEnvironmentVariable('Path', (($pathEntries + $InstallDir) -join ';'), 'User')
}

Write-Host "Installed Garmin Media Sync to $InstallDir"
Write-Host "Start menu shortcut: $shortcutPath"
Write-Host 'Settings, cache and logs are stored in %LOCALAPPDATA%\GarminMediaSync.'
