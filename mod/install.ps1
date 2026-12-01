# Installs the Megabyte Punch Archipelago plugin into an existing BepInEx 5.4.23.5 (x86) install.
# Usage: .\install.ps1 [-GameDir "C:\Program Files (x86)\Steam\steamapps\common\MegabytePunch"]
param([string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\MegabytePunch")
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$managed = Join-Path $GameDir "MegabytePunch_Data\Managed"
if (-not (Test-Path (Join-Path $managed "Assembly-CSharp.dll"))) { throw "Megabyte Punch not found at $GameDir (use -GameDir)" }
if (Get-Process MegabytePunch -ErrorAction SilentlyContinue) { throw "Close Megabyte Punch first." }

# 1. BepInEx must already be installed in the game folder
if (-not (Test-Path (Join-Path $GameDir "BepInEx\core\BepInEx.dll")) -or -not (Test-Path (Join-Path $GameDir "winhttp.dll"))) {
    throw ("BepInEx is not installed in $GameDir. Download BepInEx_win_x86_5.4.23.5.zip from " +
           "https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.5, extract it into the game folder " +
           "(next to MegabytePunch.exe), then run this again.")
}

# 2. BepInEx needs System.Core 3.5, which this Unity 4.2 game does not ship. Use the copy from Windows' .NET 3.5.
$sysCore = Join-Path $env:windir "assembly\GAC_MSIL\System.Core\3.5.0.0__b77a5c561934e089\System.Core.dll"
if (-not (Test-Path $sysCore)) {
    throw "System.Core 3.5 not found. Enable '.NET Framework 3.5 (includes .NET 2.0 and 3.0)' in Windows Features, then run this again."
}
Copy-Item $sysCore $managed -Force

# 3. the plugin
$plugins = Join-Path $GameDir "BepInEx\plugins\MegabytePunchAP"
New-Item -ItemType Directory -Force $plugins | Out-Null
Copy-Item (Join-Path $here "MegabytePunchAP.dll") $plugins -Force

# 4. entrypoint override: the default one crashes Unity 4.2 (merged into an existing BepInEx.cfg)
New-Item -ItemType Directory -Force (Join-Path $GameDir "BepInEx\config") | Out-Null
$cfg = Join-Path $GameDir "BepInEx\config\BepInEx.cfg"
if (-not (Test-Path $cfg)) {
    Copy-Item (Join-Path $here "BepInEx.cfg") $cfg
} else {
    $text = Get-Content $cfg -Raw
    $section = [regex]::Match($text, "(?ms)^\[Preloader\.Entrypoint\].*?(?=^\[|\z)")
    $new = "[Preloader.Entrypoint]`r`n`r`nAssembly = Assembly-CSharp.dll`r`n`r`nType = GameHandler`r`n`r`nMethod = Awake`r`n`r`n"
    if ($section.Success) { $text = $text.Remove($section.Index, $section.Length).Insert($section.Index, $new) } else { $text += "`r`n" + $new }
    Set-Content $cfg $text -Encoding UTF8 -NoNewline
}
Write-Host "Installed Megabyte Punch Archipelago. Archipelago saves go to $GameDir\ap_saves;"
Write-Host "your normal save and Steam Cloud save are untouched. Log: $GameDir\BepInEx\LogOutput.log"
