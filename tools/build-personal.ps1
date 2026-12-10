# Builds a side-loadable .prg with YOUR pairing code baked in (side-loaded apps cannot
# be configured from the Garmin Connect phone app). Copy the result to the watch's GARMIN\APPS folder.
# Usage: powershell -File tools\build-personal.ps1 -Device fr965
param([string]$Device = "fr965")
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$code = (node "$root\agent\ai-limits.mjs" code).Trim()
$sdk = Get-Content "$env:APPDATA\Garmin\ConnectIQ\current-sdk.cfg" -Raw
$key = "$env:USERPROFILE\.ciq\developer_key.der"
if (-not (Test-Path $key)) { throw "No developer key at $key (see README)." }

$tmp = Join-Path $env:TEMP "ailimits-build"
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item "$root\garmin" $tmp -Recurse
$props = "$tmp\resources\settings\properties.xml"
(Get-Content $props -Raw) -replace '<property id="pairCode" type="string"></property>', "<property id=`"pairCode`" type=`"string`">$code</property>" |
    Set-Content $props -Encoding utf8

New-Item -ItemType Directory -Force "$root\garmin\bin" | Out-Null
$out = "$root\garmin\bin\AiLimits-$Device.prg"
& "$($sdk.Trim())\bin\monkeyc.bat" -d $Device -f "$tmp\monkey.jungle" -o $out -y $key -r
Remove-Item $tmp -Recurse -Force
Write-Host "`nDone: $out`nConnect the watch by USB and copy this file to GARMIN\APPS."
