[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$projectRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $projectRoot 'src\OneApp\OneApp.csproj'
$installRoot = Join-Path $env:LOCALAPPDATA 'Programs\One App'
$desktopShortcut = Join-Path ([Environment]::GetFolderPath('Desktop')) 'One App.lnk'
$startMenuShortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\One App.lnk'
$timestamp = Get-Date -Format 'yyyy-MM-dd_HH-mm-ss-fff'
$stagingRoot = Join-Path $projectRoot "artifacts\install-$timestamp"
$recoveryRoot = Join-Path $projectRoot "artifacts\previous-install-$timestamp"

if (Test-Path -LiteralPath $installRoot -PathType Container) {
    $setupUninstallers = @(Get-ChildItem -LiteralPath $installRoot -File -Filter 'unins*.exe')
    if ($setupUninstallers.Count -gt 0) {
        throw 'This is a Setup-managed installation. Update it with OneApp-Setup.exe; the development installer will not replace its uninstaller.'
    }
}

$runningApp = Get-Process -Name OneApp, 'One App' -ErrorAction SilentlyContinue
if ($runningApp) {
    throw 'Quit One App from its tray menu before installing or updating it.'
}

if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    throw "Project file was not found: $projectPath"
}

New-Item -ItemType Directory -Path $stagingRoot -Force | Out-Null
dotnet publish $projectPath -c Release --no-restore -o $stagingRoot `
    -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) {
    throw 'The One App publish step failed.'
}

$hasPreviousInstall = Test-Path -LiteralPath $installRoot
$hasPreviousDesktopShortcut = Test-Path -LiteralPath $desktopShortcut -PathType Leaf
$hasPreviousStartMenuShortcut = Test-Path -LiteralPath $startMenuShortcut -PathType Leaf
if ($hasPreviousInstall -or $hasPreviousDesktopShortcut -or $hasPreviousStartMenuShortcut) {
    New-Item -ItemType Directory -Path $recoveryRoot -Force | Out-Null
}

if ($hasPreviousInstall) {
    Move-Item -LiteralPath $installRoot -Destination (Join-Path $recoveryRoot 'One App')
}

if ($hasPreviousDesktopShortcut) {
    $shortcutRecovery = Join-Path $recoveryRoot 'Shortcuts\Desktop'
    New-Item -ItemType Directory -Path $shortcutRecovery -Force | Out-Null
    Move-Item -LiteralPath $desktopShortcut -Destination (Join-Path $shortcutRecovery 'One App.lnk')
}

if ($hasPreviousStartMenuShortcut) {
    $shortcutRecovery = Join-Path $recoveryRoot 'Shortcuts\Start Menu'
    New-Item -ItemType Directory -Path $shortcutRecovery -Force | Out-Null
    Move-Item -LiteralPath $startMenuShortcut -Destination (Join-Path $shortcutRecovery 'One App.lnk')
}

$installParent = Split-Path -Parent $installRoot
New-Item -ItemType Directory -Path $installParent -Force | Out-Null
Move-Item -LiteralPath $stagingRoot -Destination $installRoot

$executable = Join-Path $installRoot 'One App.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    throw "Published executable was not found: $executable"
}

$shell = New-Object -ComObject WScript.Shell
foreach ($shortcutPath in @($desktopShortcut, $startMenuShortcut)) {
    $shortcutParent = Split-Path -Parent $shortcutPath
    New-Item -ItemType Directory -Path $shortcutParent -Force | Out-Null
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = $executable
    $shortcut.WorkingDirectory = $installRoot
    $shortcut.IconLocation = "$executable,0"
    $shortcut.Description = 'Open One App'
    $shortcut.Save()
}

Write-Output "Installed One App at $installRoot"
Write-Output "Desktop shortcut: $desktopShortcut"
Write-Output "Start menu shortcut: $startMenuShortcut"
if (Test-Path -LiteralPath $recoveryRoot) {
    Write-Output "Previous installation preserved at $recoveryRoot"
}
