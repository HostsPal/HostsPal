# Checks the language files: every key used in the code exists, all files have the same keys
# and placeholders as en.json. Exit code 1 on problems.
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot '..\src\HostsPal'
$langDir = Join-Path $src 'Resources\Lang'

function Read-Lang($file) {
    $obj = Get-Content $file -Raw -Encoding UTF8 | ConvertFrom-Json
    $map = @{}
    foreach ($p in $obj.PSObject.Properties) { if (-not $p.Name.StartsWith('_')) { $map[$p.Name] = [string]$p.Value } }
    return $map
}

# Keys used in code: Loc.T("A.B" …), {l:Loc A.B}
$used = New-Object 'System.Collections.Generic.HashSet[string]'
Get-ChildItem $src -Recurse -Include *.cs, *.xaml | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and $_.Name -ne 'Loc.cs' } | ForEach-Object {
    $text = Get-Content $_.FullName -Raw -Encoding UTF8
    foreach ($m in [regex]::Matches($text, 'Loc\.T\(([^;]*?)\)')) {
        foreach ($k in [regex]::Matches($m.Groups[1].Value, '"([A-Z][A-Za-z0-9]*\.[A-Za-z0-9.]+)"')) { [void]$used.Add($k.Groups[1].Value) }
    }
    foreach ($m in [regex]::Matches($text, '\{(?:l|inf):Loc ([A-Za-z0-9.]+)\}')) { [void]$used.Add($m.Groups[1].Value) }
}

$en = Read-Lang (Join-Path $langDir 'en.json')
$problems = 0

$missing = $used | Where-Object { -not $en.ContainsKey($_) } | Sort-Object
if ($missing) { "Missing in en.json:"; $missing | ForEach-Object { "  $_" }; $problems += @($missing).Count }

$unused = $en.Keys | Where-Object { -not $used.Contains($_) } | Sort-Object
if ($unused) { "Unused keys in en.json (info):"; $unused | ForEach-Object { "  $_" } }

# {0:N0}, {1:g} … including the format
function Placeholders($s) { ([regex]::Matches($s, '\{\d+[^}]*\}') | ForEach-Object { $_.Value } | Sort-Object -Unique) -join ',' }

Get-ChildItem $langDir -Filter *.json | Where-Object Name -ne 'en.json' | ForEach-Object {
    $lang = Read-Lang $_.FullName
    $name = $_.Name
    $miss = $en.Keys | Where-Object { -not $lang.ContainsKey($_) } | Sort-Object
    $extra = $lang.Keys | Where-Object { -not $en.ContainsKey($_) } | Sort-Object
    if ($miss) { "Missing in ${name}:"; $miss | ForEach-Object { "  $_" }; $problems += @($miss).Count }
    if ($extra) { "Extra in ${name}:"; $extra | ForEach-Object { "  $_" }; $problems += @($extra).Count }
    foreach ($k in $en.Keys) {
        if ($lang.ContainsKey($k) -and (Placeholders $en[$k]) -ne (Placeholders $lang[$k])) {
            "Placeholder mismatch in ${name}: $k"; $problems++
        }
    }
}

"Keys used: $($used.Count), keys in en.json: $($en.Count), problems: $problems"
if ($problems -gt 0) { exit 1 }
