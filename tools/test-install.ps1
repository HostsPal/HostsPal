# Installs, updates and uninstalls publish\HostsPal.exe without dialogs and with winget.
# Changes the hosts file: only for throwaway machines such as the GitHub runners.
if (-not $env:GITHUB_ACTIONS) { throw 'Only for GitHub Actions.' }
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$exe = "$root\publish\HostsPal.exe"
$installed = "$env:ProgramFiles\HostsPal\HostsPal.exe"
$hosts = "$env:SystemRoot\System32\drivers\etc\hosts"
$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\HostsPal'
$version = (Get-Content "$root\publish\latest.json" -Raw | ConvertFrom-Json).version
$script:failed = 0

function Test-That([string]$What, [bool]$Ok) {
    if ($Ok) { "ok    $What" } else { "FAIL  $What"; $script:failed++ }
}
function Invoke-Exe([string]$File, [string]$Arguments, [int]$Seconds = 90) {
    $p = Start-Process $File $Arguments -PassThru
    if (-not $p.WaitForExit($Seconds * 1000)) { $p.Kill(); return 'timeout' }
    $p.ExitCode
}
function Get-Tasks { @(Get-ScheduledTask | Where-Object TaskName -like 'HostsPal*') }
function Wait-Removed { foreach ($i in 1..30) { if (-not (Test-Path (Split-Path $installed))) { return $true }; Start-Sleep 1 }; $false }

'--- quiet installation'
$before = Get-Content $hosts -Raw
Test-That 'exit code 0' ((Invoke-Exe $exe '--install --quiet') -eq 0)
Test-That 'EXE installed' (Test-Path $installed)
Test-That 'version registered' ((Get-ItemProperty $key).DisplayVersion -eq $version)
Test-That 'quiet uninstall command registered' ((Get-ItemProperty $key).QuietUninstallString -eq "`"$installed`" --uninstall --quiet")
Test-That 'no scheduled tasks' ((Get-Tasks).Count -eq 0)
Test-That 'hosts file unchanged' ((Get-Content $hosts -Raw) -ceq $before)
Test-That 'no settings created' (-not (Test-Path "$env:ProgramData\HostsPal\config.json"))

'--- installation over a running copy'
Start-Process $installed '--tray'; Start-Sleep 8
Test-That 'copy is running' (@(Get-Process HostsPal -ErrorAction SilentlyContinue).Count -gt 0)
Test-That 'exit code 0' ((Invoke-Exe $exe '--install --quiet') -eq 0)
Test-That 'same file installed' ((Get-FileHash $installed).Hash -eq (Get-FileHash $exe).Hash)
Get-Process HostsPal -ErrorAction SilentlyContinue | Stop-Process -Force

'--- quiet uninstallation with active blocklists'
Remove-Item "$env:ProgramData\HostsPal\config.json" -ErrorAction SilentlyContinue
Add-Content $hosts "`r`n10.1.2.3 own.example.test`r`n# Added by Docker Desktop`r`n10.1.2.4 host.docker.internal`r`n# End of section"
Test-That 'sync exit code 0' ((Invoke-Exe $installed '--silent-update --force' 300) -eq 0)
$lines = (Get-Content $hosts).Count
Test-That "blocklists active ($lines lines)" ($lines -gt 1000)
Test-That 'exit code 0' ((Invoke-Exe $installed '--uninstall --quiet' 240) -eq 0)
$after = Get-Content $hosts
Test-That "blocklists gone ($($after.Count) lines)" ($after.Count -lt 100)
Test-That 'own entry kept' (@($after -match '^10\.1\.2\.3\s+own\.example\.test').Count -eq 1)
Test-That 'Docker section kept' (@($after -match 'host\.docker\.internal').Count -eq 1)
Test-That 'registration gone' (-not (Test-Path $key))
Test-That 'program folder gone' (Wait-Removed)

'--- winget'
winget --version
winget settings --enable LocalManifestFiles | Out-Null
$server = Start-Process python "-m http.server 8123 --bind 127.0.0.1 --directory `"$root\publish`"" -PassThru -WindowStyle Hidden
Start-Sleep 3
& "$PSScriptRoot\winget.ps1" -Url 'http://127.0.0.1:8123/HostsPal.exe'
$manifest = "$root\publish\winget\manifests\h\HostsPal\HostsPal\$version"
winget validate --manifest $manifest --disable-interactivity
Test-That 'manifest valid' ($LASTEXITCODE -eq 0)
winget install --manifest $manifest --silent --accept-package-agreements --accept-source-agreements --disable-interactivity
Test-That "winget install ($LASTEXITCODE)" ($LASTEXITCODE -eq 0 -and (Test-Path $installed))
$list = winget list --id HostsPal --accept-source-agreements --disable-interactivity | Out-String
$list
Test-That 'winget list shows the version' ($list -match [regex]::Escape($version))
winget uninstall --manifest $manifest --silent --accept-source-agreements --disable-interactivity
Test-That "winget uninstall ($LASTEXITCODE)" ($LASTEXITCODE -eq 0 -and -not (Test-Path $key))
Test-That 'program folder gone' (Wait-Removed)
$server | Stop-Process -Force

'--- log'
Get-Content (Get-ChildItem "$env:ProgramData\HostsPal\logs" | Select-Object -Last 1).FullName -Tail 40
if ($script:failed) { throw "$($script:failed) check(s) failed" }
'All checks passed'
