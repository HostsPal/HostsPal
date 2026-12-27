# Builds publish\HostsPal.exe (self-contained single file) and publish\latest.json (version + SHA-256).
#
# Usage:  .\publish.ps1 -Notes "What's new"   text for the update dialog
#         .\publish.ps1 -Small                needs the .NET 10 Desktop Runtime (~1 MB)
#         .\publish.ps1 -Arm64                Windows on ARM
#         .\publish.ps1 -Website <folder>     also copies both files to <folder>\download\windows
param([switch]$Small, [switch]$Arm64, [string]$Notes = "", [string]$Website)

$ErrorActionPreference = 'Stop'
$project = "$PSScriptRoot\src\HostsPal\HostsPal.csproj"
$out = "$PSScriptRoot\publish"
$rid = if ($Arm64) { 'win-arm64' } else { 'win-x64' }
$selfContained = if ($Small) { 'false' } else { 'true' }

$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

dotnet publish $project `
    -c Release -r $rid --self-contained $selfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=$selfContained `
    -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

$exe = Join-Path $out 'HostsPal.exe'
$sha = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest = [ordered]@{
    version   = $version
    url       = 'HostsPal.exe'      # relative to latest.json
    sha256    = $sha
    notes     = $Notes
    published = (Get-Date).ToString('yyyy-MM-ddTHH:mm:ssK')
}
$manifest | ConvertTo-Json | Set-Content -Path (Join-Path $out 'latest.json') -Encoding utf8

"HostsPal $version -> $exe"
"SHA-256: $sha"

if ($Website) {
    $target = Join-Path $Website 'download\windows'
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item $exe, (Join-Path $out 'latest.json') $target -Force
    "Copied to $target"
}
