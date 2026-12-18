<#
.SYNOPSIS
    Builds the Microsoft Store package (.msix) from the same folder as the zip and the installer.

.DESCRIPTION
    The package is NOT signed: Partner Center signs it when you submit it. For the CI test install,
    Test-StorePackage.ps1 signs a copy with a throwaway certificate.

.PARAMETER SourceDir      The assembled PadCast folder (PadCast.exe, uxplay\, licenses).
.PARAMETER Version        "1.2.0" or "0.0.0-dev.48".
.PARAMETER OutFile        Where to write the .msix.
.PARAMETER IdentityName   Package/Identity/Name from Partner Center (Product identity), e.g. "12345Name.PadCast".
.PARAMETER Publisher      Package/Identity/Publisher from Partner Center, e.g. "CN=1A2B3C4D-…".
.PARAMETER PublisherDisplayName  Package/Properties/PublisherDisplayName from Partner Center.
#>
param(
    [Parameter(Mandatory)] [string]$SourceDir,
    [Parameter(Mandatory)] [string]$Version,
    [Parameter(Mandatory)] [string]$OutFile,
    [string]$IdentityName = 'PadCast.Test',
    [string]$Publisher = 'CN=PadCast Test',
    [string]$PublisherDisplayName = 'PadCast'
)
$ErrorActionPreference = 'Stop'

# MSIX versions have four numbers, and the Store wants the last one to be 0.
function ConvertTo-PackageVersion([string]$v) {
    if ($v -match '^(\d+)\.(\d+)\.(\d+)$') { return "$($Matches[1]).$($Matches[2]).$($Matches[3]).0" }
    if ($v -match '^0\.0\.0-dev\.(\d+)$') { return "0.0.$($Matches[1]).0" }
    throw "Can't turn version '$v' into a package version."
}

# The newest Windows SDK's tools (makeappx, makepri).
function Find-SdkTool([string]$name) {
    $root = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    $tool = Get-ChildItem $root -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^10\.' } | Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "x64\$name" } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $tool) { throw "$name not found (Windows SDK missing)" }
    return $tool
}

$packageVersion = ConvertTo-PackageVersion $Version
$here = $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) "padcast-msix-$PID"
$layout = Join-Path $work 'layout'
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
New-Item -ItemType Directory -Force $layout | Out-Null

Copy-Item -Recurse "$SourceDir\*" $layout
Copy-Item -Recurse "$here\Assets" "$layout\Assets"

$esc = [Security.SecurityElement]
$manifest = (Get-Content "$here\AppxManifest.xml" -Raw).
    Replace('{IDENTITY_NAME}', $esc::Escape($IdentityName)).
    Replace('{PUBLISHER}', $esc::Escape($Publisher)).
    Replace('{PUBLISHER_DISPLAY_NAME}', $esc::Escape($PublisherDisplayName)).
    Replace('{VERSION}', $packageVersion)
Set-Content "$layout\AppxManifest.xml" $manifest -Encoding utf8

# resources.pri lets Windows pick the right image size (scale-200, targetsize-24, …).
$makepri = Find-SdkTool 'makepri.exe'
& $makepri createconfig /cf "$work\priconfig.xml" /dq en-US /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makepri createconfig failed' }
& $makepri new /pr $layout /cf "$work\priconfig.xml" /mn "$layout\AppxManifest.xml" /of "$layout\resources.pri" /o
if ($LASTEXITCODE -ne 0) { throw 'makepri new failed' }

$makeappx = Find-SdkTool 'makeappx.exe'
New-Item -ItemType Directory -Force (Split-Path $OutFile) | Out-Null
& $makeappx pack /d $layout /p $OutFile /o
if ($LASTEXITCODE -ne 0) { throw 'makeappx pack failed' }

Remove-Item -Recurse -Force $work
Write-Host ("{0}: version {1}, {2:N1} MB, identity {3}" -f (Split-Path $OutFile -Leaf), $packageVersion,
    ((Get-Item $OutFile).Length / 1MB), $IdentityName)
