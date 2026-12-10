# Starts the Terraria 1.4.6.2 test server: TShock built from the 1.4.6 pull requests
# (src\TShock), running on 32-bit .NET so it can use Re-Logic's own 32-bit GNS networking DLLs.
# The Terraria Builder plugin listens on 127.0.0.1:47821, the same port as the mod.
#
#   .\start-146.ps1            this PC only (127.0.0.1)
#   .\start-146.ps1 -Lan       every network on this PC, for consoles and other PCs on your wifi
#
# Type `exit` in the console to save the world and stop.
param([switch]$Lan)

$root = $PSScriptRoot
$env:DOTNET_ROOT = Join-Path $root 'dotnet-x86'
$env:TERRARIA_BUILDER_TEST = '1'
Remove-Item Env:TERRARIA_BUILDER_PORT -ErrorAction SilentlyContinue

$ip = if ($Lan) { '0.0.0.0' } else { '127.0.0.1' }
Set-Location (Join-Path $root 'server-146')
& (Join-Path $root 'dotnet-x86\dotnet.exe') TShock.Server.dll -world (Join-Path $root 'worlds\testworld-146.wld') -ip $ip -port 7777
