# Assembles installer\payload from: UE4SS v4.0.0 (downloaded once), our mod folder, and the published settings app.
# Usage: powershell -File installer\build-payload.ps1
param([string]$Ue4ssZip = "$env:TEMP\ue4ss_dl\UE4SS_v4.0.0.zip")
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $PSScriptRoot 'stage'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item "$out\payload\Win64", "$out\payload\Mods\PukeyRpc" -ItemType Directory -Force | Out-Null

# 1) UE4SS: only dwmapi.dll + ue4ss\UE4SS.dll/settings/backends/license. NO default mods (cheat/console enablers).
if (-not (Test-Path $Ue4ssZip)) { throw "UE4SS zip not found: $Ue4ssZip (gh release download v4.0.0 -R UE4SS-RE/RE-UE4SS -p UE4SS_v4.0.0.zip)" }
$tmp = Join-Path $env:TEMP 'ue4ss_payload_x'
if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
Expand-Archive $Ue4ssZip $tmp
Copy-Item "$tmp\dwmapi.dll" "$out\payload\Win64\"
New-Item "$out\payload\Win64\ue4ss\Mods" -ItemType Directory -Force | Out-Null
foreach ($f in 'UE4SS.dll', 'UE4SS-settings.ini', 'LICENSE') { Copy-Item "$tmp\ue4ss\$f" "$out\payload\Win64\ue4ss\" }
if (Test-Path "$tmp\ue4ss\UE4SS_SDK_Backends") { Copy-Item "$tmp\ue4ss\UE4SS_SDK_Backends" "$out\payload\Win64\ue4ss\" -Recurse }
Set-Content "$out\payload\Win64\ue4ss\Mods\mods.txt" "; PukeyRpc is enabled through its own enabled.txt`r`n" -Encoding ASCII

# 2) our mod, without runtime files
$src = "$root\PukeyRpc-ue4ss\Mods\PukeyRpc"
Copy-Item "$src\*" "$out\payload\Mods\PukeyRpc\" -Recurse -Exclude 'state.json', 'status.json', 'bridge.log', 'state.tmp', 'enabled.txt', 'launcher.txt'
# the PowerShell bridge/settings scripts are replaced by the C# app (no PowerShell or console at runtime)
Remove-Item "$out\payload\Mods\PukeyRpc\bridge.ps1", "$out\payload\Mods\PukeyRpc\settings.ps1", "$out\payload\Mods\PukeyRpc\Ayarlar.cmd" -ErrorAction SilentlyContinue

# 3) settings app (self-contained single file)
dotnet publish "$root\PukeyRpcSettings\PukeyRpcSettings.csproj" -c Release -o "$out\app" | Out-Host
Copy-Item "$out\app\DGR-RPC.exe" "$out\DGR RPC.exe"
Remove-Item "$out\app" -Recurse -Force

# 4) notices shown by the installer
@"
DGR RPC includes UE4SS v4.0.0 (MIT License) - https://github.com/UE4SS-RE/RE-UE4SS

$(Get-Content "$tmp\ue4ss\LICENSE" -Raw)

DGR RPC only READS game values. It does not modify gameplay and does not use any Discord account token.
Optional custom images are uploaded to a third-party host (catbox.moe) and are viewable by anyone with the link.
"@ | Set-Content "$out\THIRD_PARTY_NOTICES.txt" -Encoding UTF8
"Payload ready: $out"
