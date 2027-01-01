# Writes the winget manifests for the current version to publish\winget.
#
# Usage:  .\tools\winget.ps1                  after publish.ps1; the URL is the one of the GitHub release
#         .\tools\winget.ps1 -Url <address>   another address, for tests
param([string]$Url)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$latest = Get-Content "$root\publish\latest.json" -Raw | ConvertFrom-Json
$version = $latest.version
if (-not $Url) { $Url = "https://github.com/HostsPal/HostsPal/releases/download/v$version/HostsPal.exe" }

$out = "$root\publish\winget\manifests\h\HostsPal\HostsPal\$version"
if (Test-Path $out) { Remove-Item "$out\*.yaml" }
New-Item -ItemType Directory -Force $out | Out-Null

function Write-Manifest([string]$Name, [string]$Type, [string]$Body) {
    $text = "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$Type.1.28.0.schema.json`n`n" +
            "PackageIdentifier: HostsPal.HostsPal`nPackageVersion: $version`n$($Body.Trim())`n" +
            "ManifestType: $Type`nManifestVersion: 1.28.0`n"
    [IO.File]::WriteAllText("$out\$Name.yaml", $text.Replace("`r`n", "`n"), [Text.UTF8Encoding]::new($false))
}

Write-Manifest 'HostsPal.HostsPal' 'version' 'DefaultLocale: en-US'

Write-Manifest 'HostsPal.HostsPal.installer' 'installer' @"
InstallerType: exe
Scope: machine
MinimumOSVersion: 10.0.17763.0
InstallModes:
- interactive
- silent
InstallerSwitches:
  Silent: --install --quiet
  SilentWithProgress: --install --quiet
  Interactive: --install
UpgradeBehavior: install
ProductCode: HostsPal
ElevationRequirement: elevatesSelf
ReleaseDate: $(([datetime]$latest.published).ToString('yyyy-MM-dd'))
AppsAndFeaturesEntries:
- DisplayName: HostsPal – Hosts-Manager
  Publisher: HostsPal
  ProductCode: HostsPal
Installers:
- Architecture: x64
  InstallerUrl: $Url
  InstallerSha256: $($latest.sha256.ToUpperInvariant())
"@

Write-Manifest 'HostsPal.HostsPal.locale.en-US' 'defaultLocale' @"
PackageLocale: en-US
Publisher: HostsPal
PublisherUrl: https://www.hostspal.net
PublisherSupportUrl: https://www.hostspal.net/contact/
PrivacyUrl: https://www.hostspal.net/de/datenschutz/
PackageName: HostsPal
PackageUrl: https://www.hostspal.net
License: MIT
LicenseUrl: https://github.com/HostsPal/HostsPal/blob/main/LICENSE
ShortDescription: Hosts file manager that blocks ads, trackers and malware sites.
Description: |-
  HostsPal blocks ads, trackers and malware sites with the Windows hosts file. It keeps blocklists up to date,
  manages own entries and a whitelist, makes a backup before every change and leaves sections of other programs,
  such as Docker Desktop, untouched. Protection can be paused from the notification area.
  The hosts file is not changed by the installation, only after the setup at the first start.
Moniker: hostspal
Tags:
- ad-blocker
- adblock
- blocklist
- dns
- hosts
- hosts-file
- malware
- privacy
- tracker
ReleaseNotesUrl: https://github.com/HostsPal/HostsPal/releases/tag/v$version
"@

Write-Manifest 'HostsPal.HostsPal.locale.de-DE' 'locale' @"
PackageLocale: de-DE
ShortDescription: Verwaltet die hosts-Datei und blockiert Werbung, Tracker und Schadseiten.
Description: |-
  HostsPal blockiert Werbung, Tracker und Schadseiten über die hosts-Datei von Windows. Es hält Blocklisten
  aktuell, verwaltet eigene Einträge und eine Whitelist, legt vor jeder Änderung eine Sicherung an und lässt
  Abschnitte anderer Programme wie Docker Desktop unberührt. Der Schutz lässt sich im Infobereich pausieren.
  Die Installation ändert die hosts-Datei nicht, erst die Einrichtung beim ersten Start.
"@

"winget manifests: $out"
