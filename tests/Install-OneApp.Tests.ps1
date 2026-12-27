[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$fixtureRoot = Join-Path $env:TEMP ('OneApp-installer-check-' + [guid]::NewGuid().ToString('N'))
$fixtureScript = Join-Path $fixtureRoot 'project\scripts\Install-OneApp.ps1'
$fixtureProject = Join-Path $fixtureRoot 'project\src\OneApp\OneApp.csproj'
$fixtureInstall = Join-Path $fixtureRoot 'local\Programs\One App'
New-Item -ItemType Directory -Path (Split-Path $fixtureScript), (Split-Path $fixtureProject), $fixtureInstall | Out-Null
Copy-Item -LiteralPath (Join-Path $repoRoot 'scripts\Install-OneApp.ps1') -Destination $fixtureScript
[IO.File]::WriteAllText($fixtureProject, '<Project />')
$uninstaller = Join-Path $fixtureInstall 'unins000.exe'
[IO.File]::WriteAllText($uninstaller, 'test-uninstaller-must-survive')
$beforeHash = (Get-FileHash -LiteralPath $uninstaller).Hash
$savedLocalData = $env:LOCALAPPDATA
$savedAppData = $env:APPDATA
$script:publishAttempted = $false

# No real publish or install is allowed. Reaching publish proves that the refusal
# is missing, and stops the real script before any existing file can be changed.
function dotnet {
    $script:publishAttempted = $true
    throw 'PUBLISH_REACHED_BEFORE_SETUP_GUARD'
}
function Get-Process { param($Name, $ErrorAction) }

try {
    $env:LOCALAPPDATA = Join-Path $fixtureRoot 'local'
    $env:APPDATA = Join-Path $fixtureRoot 'roaming'
    $caught = $null
    try { & $fixtureScript } catch { $caught = $_.Exception.Message }
    if ($script:publishAttempted -or $caught -notmatch 'Setup-managed') {
        throw "FAIL: Setup-managed installation was not refused before publish. Result: $caught"
    }
    if (-not (Test-Path -LiteralPath $uninstaller) -or (Get-FileHash -LiteralPath $uninstaller).Hash -ne $beforeHash) {
        throw 'FAIL: The existing uninstaller changed.'
    }
    Write-Output 'PASS: Setup-managed installation is refused before publish; uninstaller preserved.'
}
finally {
    $env:LOCALAPPDATA = $savedLocalData
    $env:APPDATA = $savedAppData
    Remove-Item -LiteralPath $fixtureRoot -Recurse -Force -ErrorAction SilentlyContinue
}
