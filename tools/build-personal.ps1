# Builds a side-loadable .prg with YOUR pairing code baked in (side-loaded apps cannot
# be configured from the Garmin Connect phone app). Copy the result to the watch's GARMIN\APPS folder.
# Usage: powershell -File tools\build-personal.ps1 -Device fr965            (app + glance)
#        powershell -File tools\build-personal.ps1 -Device fr965 -Face      (watch face)
param([string]$Device = "fr965", [switch]$Face)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$proj = if ($Face) { "face" } else { "garmin" }
$name = if ($Face) { "AiLimitsFace" } else { "AiLimits" }
$code = (node "$root\agent\ai-limits.mjs" code).Trim()
$sdk = (Get-Content "$env:APPDATA\Garmin\ConnectIQ\current-sdk.cfg" -Raw).Trim()
$key = "$env:USERPROFILE\.ciq\developer_key.der"
if (-not (Test-Path $key)) { throw "No developer key at $key (see README)." }

# Copy the project and the shared sources side by side, so ../shared still resolves.
$tmp = Join-Path $env:TEMP "ailimits-build"
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $tmp | Out-Null
Copy-Item "$root\$proj" "$tmp\$proj" -Recurse
Copy-Item "$root\shared" "$tmp\shared" -Recurse
Remove-Item "$tmp\$proj\bin" -Recurse -Force -ErrorAction SilentlyContinue
$props = "$tmp\$proj\resources\settings\properties.xml"
(Get-Content $props -Raw) -replace '<property id="pairCode" type="string"></property>', "<property id=`"pairCode`" type=`"string`">$code</property>" |
    Set-Content $props -Encoding utf8

New-Item -ItemType Directory -Force "$root\$proj\bin" | Out-Null
$out = "$root\$proj\bin\$name-$Device.prg"
& "$sdk\bin\monkeyc.bat" -d $Device -f "$tmp\$proj\monkey.jungle" -o $out -y $key -r
Remove-Item $tmp -Recurse -Force
Write-Host "`nDone: $out`nConnect the watch by USB and copy this file to GARMIN\APPS."
