<#
.SYNOPSIS
    Tests, builds and zips a release of the plugin.

.DESCRIPTION
    Runs the unit tests, builds the plugin in Release with the given version, and writes
    artifacts/DevDogs.ObsRecorder-<version>.zip containing the two plugin assemblies (with symbols),
    install notes, README, CHANGELOG and licence. SimHub's own assemblies are never included; the script fails
    if anything else ends up in the package.

    Every file is named DevDogs.ObsRecorder.*: the plugin page installs the zip into the SimHub folder itself
    (docs/adr/ADR-0004) and takes only the names on Core's UpdatePackage.AllowedFiles list. A new file here
    must be on that list in the release before, or that release installs by hand only.

.PARAMETER Version
    Semantic version, for example 0.1.0 or 0.2.0-dev.1.

.PARAMETER SimHubPath
    SimHub install folder used to resolve SimHub's assemblies at build time. Defaults to the folder SimHub
    records in the registry.

.PARAMETER SkipTests
    Skip the unit tests (not for real releases).

.EXAMPLE
    ./build/New-ReleasePackage.ps1 -Version 0.1.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(-dev\.\d+)?$')]
    [string]$Version,

    [string]$SimHubPath,

    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

if (-not $SimHubPath) {
    $SimHubPath = (Get-ItemProperty -Path 'HKCU:\Software\SimHub' -Name InstallDirectory -ErrorAction SilentlyContinue).InstallDirectory
}
if (-not $SimHubPath) {
    $SimHubPath = 'C:\Program Files (x86)\SimHub'
}

if (-not $SkipTests) {
    dotnet test (Join-Path $repoRoot 'tests\DevDogs.ObsRecorder.Core.Tests') -c Release -nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Tests failed (exit code $LASTEXITCODE)."
    }
}

$project = Join-Path $repoRoot 'src\DevDogs.ObsRecorder\DevDogs.ObsRecorder.csproj'
dotnet build $project -c Release -nologo "-p:Version=$Version" "-p:SimHubPath=$SimHubPath"
if ($LASTEXITCODE -ne 0) {
    throw "Build failed (exit code $LASTEXITCODE)."
}

$output = Join-Path $repoRoot 'src\DevDogs.ObsRecorder\bin\Release\net48'
$artifacts = Join-Path $repoRoot 'artifacts'
$staging = Join-Path $artifacts "staging\$Version"
$zip = Join-Path $artifacts "DevDogs.ObsRecorder-$Version.zip"

if (Test-Path $staging) {
    Remove-Item $staging -Recurse -Force
}
New-Item -ItemType Directory -Force $staging | Out-Null

$assemblies = 'DevDogs.ObsRecorder.dll', 'DevDogs.ObsRecorder.pdb', 'DevDogs.ObsRecorder.Core.dll', 'DevDogs.ObsRecorder.Core.pdb'
foreach ($file in $assemblies) {
    Copy-Item (Join-Path $output $file) $staging
}
Copy-Item (Join-Path $repoRoot 'README.md') (Join-Path $staging 'DevDogs.ObsRecorder.README.md')
Copy-Item (Join-Path $repoRoot 'CHANGELOG.md') (Join-Path $staging 'DevDogs.ObsRecorder.CHANGELOG.md')
Copy-Item (Join-Path $repoRoot 'LICENSE') (Join-Path $staging 'DevDogs.ObsRecorder.LICENSE.txt')

@"
DevDogs OBS Recorder $Version
============================

1. Close SimHub.
2. Copy DevDogs.ObsRecorder.dll and DevDogs.ObsRecorder.Core.dll (and the .pdb files, optional) into the
   SimHub folder, usually C:\Program Files (x86)\SimHub.
3. Start SimHub and enable "DevDogs OBS Recorder" when asked.
4. In OBS, open Tools, WebSocket Server Settings, and switch the server on.
5. Open "OBS Recorder" in SimHub's left menu and enter the PC that runs OBS, the port, the password and your scenes.
6. "Watch only" is on: the plugin sends OBS nothing. Switch it off when "OBS should be" on the page is right.

The OBS Recorder page offers newer versions itself (Install, then Restart SimHub). More in DevDogs.ObsRecorder.README.md.
"@ | Set-Content -Path (Join-Path $staging 'DevDogs.ObsRecorder.INSTALL.txt') -Encoding UTF8

# Guard against shipping SimHub's or Newtonsoft's assemblies by accident, and against a name the updater refuses
# (keep in step with src/DevDogs.ObsRecorder.Core/Updates/UpdatePackage.cs, AllowedFiles).
$expected = @($assemblies) + 'DevDogs.ObsRecorder.README.md', 'DevDogs.ObsRecorder.CHANGELOG.md', 'DevDogs.ObsRecorder.INSTALL.txt', 'DevDogs.ObsRecorder.LICENSE.txt' | Sort-Object
$actual = Get-ChildItem $staging -File | ForEach-Object Name | Sort-Object
if (Compare-Object $expected $actual) {
    throw "Unexpected package contents: $($actual -join ', ')"
}

$builtVersion = (Get-Item (Join-Path $staging 'DevDogs.ObsRecorder.dll')).VersionInfo.ProductVersion
if (-not $builtVersion.StartsWith($Version)) {
    throw "Built assembly reports version '$builtVersion', expected '$Version'."
}

if (Test-Path $zip) {
    Remove-Item $zip -Force
}
Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zip

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
Write-Host "Package: $zip"
Write-Host "SHA256:  $hash"
