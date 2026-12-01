# Removes the Megabyte Punch Archipelago plugin. BepInEx and your Archipelago saves (ap_saves\) are kept.
# Usage: .\uninstall.ps1 [-GameDir "..."]
param([string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\MegabytePunch")
$ErrorActionPreference = "Stop"
if (Get-Process MegabytePunch -ErrorAction SilentlyContinue) { throw "Close Megabyte Punch first." }
Remove-Item (Join-Path $GameDir "BepInEx\plugins\MegabytePunchAP") -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Uninstalled. BepInEx and your Archipelago saves in ap_saves\ were kept."
