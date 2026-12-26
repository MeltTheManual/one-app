[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$CompilerPath
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $projectRoot 'src\OneApp\OneApp.csproj'
$compiler = (Resolve-Path -LiteralPath $CompilerPath).Path
foreach ($compilerFile in @($compiler, (Join-Path (Split-Path $compiler) 'ISCmplr.dll'))) {
    $signature = Get-AuthenticodeSignature -LiteralPath $compilerFile
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Pyrsys B\.V\.') {
        throw "Expected the signed upstream Inno Setup compiler: $compilerFile"
    }
}

# New, isolated output on every run. Never clean or overwrite earlier builds.
$buildId = (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$buildRoot = Join-Path $projectRoot "artifacts\setup-$buildId"
$publishDir = Join-Path $buildRoot 'payload'
$outputDir = Join-Path $buildRoot 'release'
$dependencyDir = Join-Path $buildRoot 'dependencies'
New-Item -ItemType Directory -Path $publishDir, $outputDir, $dependencyDir | Out-Null

$manifest = Get-Content -LiteralPath (Join-Path $projectRoot 'packaging\release-inputs.json') -Raw | ConvertFrom-Json
$sourceRoot = Join-Path $projectRoot 'src\OneApp'
$actualSourceFiles = @(Get-ChildItem -LiteralPath $sourceRoot -Recurse -File -Force |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
    ForEach-Object { $_.FullName.Substring($projectRoot.Length + 1).Replace('\', '/') })
$sourceChanges = @(Compare-Object @($manifest.sourceFiles) $actualSourceFiles)
if ($sourceChanges.Count -gt 0) {
    throw ('Review packaging/release-inputs.json before exporting new or removed source files: ' +
        (($sourceChanges | ForEach-Object InputObject) -join ', '))
}
foreach ($relativePath in @($manifest.sourceFiles) + @($manifest.packageFiles)) {
    if (-not (Test-Path -LiteralPath (Join-Path $projectRoot $relativePath) -PathType Leaf)) {
        throw "Missing approved release input: $relativePath"
    }
}

[xml]$project = Get-Content -LiteralPath $projectPath
$version = [string]$project.Project.PropertyGroup.Version
dotnet publish $projectPath -c Release -r win-x64 --self-contained true `
    --artifacts-path (Join-Path $buildRoot 'dotnet') -o $publishDir `
    -p:DebugType=None -p:DebugSymbols=false -p:TreatWarningsAsErrors=true `
    -p:PublishReadyToRun=true
if ($LASTEXITCODE -ne 0) { throw 'Self-contained publish failed.' }

$runtimeConfig = Get-Content -LiteralPath (Join-Path $publishDir 'One App.runtimeconfig.json') -Raw | ConvertFrom-Json
if ($runtimeConfig.runtimeOptions.framework -or $runtimeConfig.runtimeOptions.frameworks -or
    -not $runtimeConfig.runtimeOptions.includedFrameworks) {
    throw 'The release must include .NET rather than require a separately installed runtime.'
}
foreach ($required in @('One App.exe', 'coreclr.dll', 'hostfxr.dll', 'PresentationFramework.dll', 'WebView2Loader.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $publishDir $required) -PathType Leaf)) {
        throw "Missing required runtime file: $required"
    }
}

Copy-Item -LiteralPath (Join-Path $projectRoot 'packaging\USER-README.txt') -Destination $publishDir
Copy-Item -LiteralPath (Join-Path $projectRoot 'packaging\THIRD-PARTY-NOTICES.txt') -Destination $publishDir

# Copy the actual restored components' license texts, not account or workspace data.
$assetsFile = Get-ChildItem -LiteralPath (Join-Path $buildRoot 'dotnet\obj') -Recurse -Filter project.assets.json |
    Select-Object -First 1
if (-not $assetsFile) { throw 'Restored package metadata was not found.' }
$assets = Get-Content -LiteralPath $assetsFile.FullName -Raw | ConvertFrom-Json
$packageRoots = @($assets.packageFolders.PSObject.Properties.Name)
$licenseCount = 0
foreach ($library in $assets.libraries.PSObject.Properties) {
    if ($library.Value.type -ne 'package') { continue }
    $packageDir = $null
    foreach ($packageRoot in $packageRoots) {
        $candidate = Join-Path $packageRoot $library.Value.path
        if (Test-Path -LiteralPath $candidate -PathType Container) { $packageDir = $candidate; break }
    }
    if (-not $packageDir) { throw "Restored package directory is missing: $($library.Name)" }
    $licenseFiles = @(Get-ChildItem -LiteralPath $packageDir -File |
        Where-Object Name -Match '(?i)license|third.?party.?notices|^notice')
    if ($licenseFiles.Count -eq 0) { throw "Review missing license texts for $($library.Name)" }
    $licenseDir = Join-Path $publishDir ('Licenses\' + $library.Name.Replace('/', '-'))
    New-Item -ItemType Directory -Path $licenseDir | Out-Null
    foreach ($licenseFile in $licenseFiles) {
        Copy-Item -LiteralPath $licenseFile.FullName -Destination $licenseDir
        $licenseCount++
    }
}
foreach ($framework in $runtimeConfig.runtimeOptions.includedFrameworks) {
    $runtimePackage = $framework.name.ToLowerInvariant() + '.runtime.win-x64'
    $runtimeDir = $null
    foreach ($packageRoot in $packageRoots) {
        $candidate = Join-Path $packageRoot ($runtimePackage + '\' + $framework.version)
        if (Test-Path -LiteralPath $candidate -PathType Container) { $runtimeDir = $candidate; break }
    }
    if (-not $runtimeDir) { throw "Runtime package is missing: $runtimePackage" }
    $licenseFiles = @(Get-ChildItem -LiteralPath $runtimeDir -File |
        Where-Object Name -Match '(?i)license|third.?party.?notices|^notice')
    if ($licenseFiles.Count -eq 0) { throw "Review missing license texts for $runtimePackage" }
    $licenseDir = Join-Path $publishDir ('Licenses\' + $runtimePackage + '-' + $framework.version)
    New-Item -ItemType Directory -Path $licenseDir | Out-Null
    foreach ($licenseFile in $licenseFiles) {
        Copy-Item -LiteralPath $licenseFile.FullName -Destination $licenseDir
        $licenseCount++
    }
}
if ($licenseCount -lt 4) { throw 'Dependency license collection was incomplete.' }

$bootstrapper = Join-Path $dependencyDir 'MicrosoftEdgeWebview2Setup.exe'
Invoke-WebRequest -UseBasicParsing -Uri 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $bootstrapper
$signature = Get-AuthenticodeSignature -LiteralPath $bootstrapper
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
    throw 'The WebView2 bootstrapper must have a valid Microsoft signature.'
}

$payloadFiles = @(Get-ChildItem -LiteralPath $publishDir -File -Recurse)
$unexpected = @($payloadFiles | Where-Object {
    $_.Name -match '(?i)^(AGENTS|CLAUDE|HANDOFF|PRODUCT|PROJECT_PLAN|TECHNICAL|WORKFLOW|CHANGELOG)' -or
    $_.Name -match '(?i)\.pdb$|\.log$|^\.env|cookies|login data|^preferences$|^history$' -or
    $_.FullName -match '[\\/]OneAppProfile[\\/]'
})
if ($unexpected.Count -gt 0) { throw 'Private or debug files were found in the installer payload.' }
$payloadFiles | ForEach-Object {
    [PSCustomObject]@{
        File = $_.FullName.Substring($publishDir.Length + 1)
        SHA256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
    }
} | Export-Csv -LiteralPath (Join-Path $buildRoot 'payload-manifest.csv') -NoTypeInformation

& $compiler /Qp "/DPublishDir=$publishDir" "/DOutputDir=$outputDir" `
    "/DWebViewBootstrapper=$bootstrapper" "/DAppVersion=$version" `
    (Join-Path $projectRoot 'packaging\OneApp.iss')
if ($LASTEXITCODE -ne 0) { throw 'Setup compilation failed.' }

$setup = Join-Path $outputDir 'OneApp-Setup.exe'
$hash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$setup.sha256", "$hash  OneApp-Setup.exe`r`n")
Copy-Item -LiteralPath (Join-Path $projectRoot 'packaging\download-README.md') `
    -Destination (Join-Path $outputDir 'OneApp-Install-Guide.md')
$actualReleaseFiles = @(Get-ChildItem -LiteralPath $outputDir -File | ForEach-Object Name)
if (@(Compare-Object @($manifest.distributableFiles) $actualReleaseFiles).Count -gt 0) {
    throw 'The release folder does not match the approved distributable list.'
}
Write-Output "Setup: $setup"
Write-Output "Version: $version"
Write-Output "Size: $([Math]::Round((Get-Item -LiteralPath $setup).Length / 1MB, 1)) MiB"
Write-Output "SHA256: $hash"
Write-Output "Private build evidence: $buildRoot"
