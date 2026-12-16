# Writes the three winget manifest files for one PadCast release, ready for a pull request to
# https://github.com/microsoft/winget-pkgs (folder manifests/s/sabibytes/PadCast/<version>/).
#
#   ./ci/New-WingetManifest.ps1 -Version 1.0.0 -InstallerUrl <url> -Sha256 <hash> -OutDir out/winget
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$InstallerUrl,
    [Parameter(Mandatory)][string]$Sha256,
    [Parameter(Mandatory)][string]$OutDir,
    [string]$ReleaseDate = (Get-Date -Format 'yyyy-MM-dd')
)
$ErrorActionPreference = 'Stop'
$id = 'sabibytes.PadCast'
$schema = '1.9.0'
# Must match AppId in ci/installer/PadCast.iss (Inno Setup adds "_is1").
$productCode = '{6F3B2A1E-8C4D-4E5F-9A7B-2D1C0E9F8A61}_is1'
$dir = Join-Path $OutDir "manifests/s/sabibytes/PadCast/$Version"
New-Item -ItemType Directory -Force $dir | Out-Null

function Write-Manifest($name, $type, $body) {
    $text = "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$type.$schema.schema.json`n" +
        $body.Trim() + "`nManifestType: $type`nManifestVersion: $schema`n"
    [IO.File]::WriteAllText((Join-Path $dir $name), $text, [Text.UTF8Encoding]::new($false))
}

Write-Manifest "$id.yaml" 'version' @"
PackageIdentifier: $id
PackageVersion: $Version
DefaultLocale: en-US
"@

Write-Manifest "$id.installer.yaml" 'installer' @"
PackageIdentifier: $id
PackageVersion: $Version
InstallerType: inno
Scope: user
InstallModes:
- interactive
- silent
- silentWithProgress
UpgradeBehavior: install
ProductCode: '$productCode'
ReleaseDate: $ReleaseDate
MinimumOSVersion: 10.0.0.0
Installers:
- Architecture: x64
  InstallerUrl: $InstallerUrl
  InstallerSha256: $($Sha256.ToUpperInvariant())
"@

Write-Manifest "$id.locale.en-US.yaml" 'defaultLocale' @"
PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: en-US
Publisher: sabibytes
PublisherUrl: https://github.com/sabibytes
PublisherSupportUrl: https://github.com/sabibytes/PadCast/issues
PackageName: PadCast
PackageUrl: https://github.com/sabibytes/PadCast
License: MIT
LicenseUrl: https://github.com/sabibytes/PadCast/blob/main/LICENSE
ShortDescription: Mirror your iPad or iPhone to a Windows PC with AirPlay.
Description: |-
  PadCast is a free AirPlay receiver for Windows. Use Screen Mirroring on an iPad or iPhone to show its
  screen and play its sound on your PC, in a window, full screen or for OBS. Built on UxPlay.
Moniker: padcast
Tags:
- airplay
- ipad
- iphone
- screen-mirroring
- receiver
- obs
ReleaseNotesUrl: https://github.com/sabibytes/PadCast/releases/tag/v$Version
"@

Get-ChildItem $dir | ForEach-Object { Write-Host "--- $($_.Name)"; Get-Content $_.FullName }
