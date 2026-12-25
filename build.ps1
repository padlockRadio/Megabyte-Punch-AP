# Rebuilds everything into dist\. Needs the .NET SDK, Python, and the game installed (its assemblies are references).
#   dist\mod\            the plugin, BepInEx.cfg, install.ps1 / uninstall.ps1, LICENSE
#   dist\megabyte_punch.apworld
param([string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\MegabytePunch")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$managed = Join-Path $GameDir "MegabytePunch_Data\Managed"
if (-not (Test-Path (Join-Path $managed "Assembly-CSharp.dll"))) { throw "Megabyte Punch not found at $GameDir (use -GameDir)" }
$asm = Join-Path $managed "Assembly-CSharp.dll"
$worldVersion = (Get-Content "$root\apworld\megabyte_punch\archipelago.json" -Raw | ConvertFrom-Json).world_version
if (-not (Select-String -Path "$root\mod\src\ApHooks.cs" -SimpleMatch "ModVersion = `"$worldVersion`"" -Quiet)) {
    throw "ModVersion in ApHooks.cs is not the world_version in archipelago.json ($worldVersion)"
}
$sdk = (dotnet --list-sdks | Select-Object -Last 1) -replace '^(\S+) \[(.+)\]$', '$2\$1'
$csc = Join-Path $sdk "Roslyn\bincore\csc.dll"
if (-not (Test-Path $csc)) { throw "csc.dll not found in the .NET SDK ($sdk)" }
$sysCore = Join-Path $env:windir "assembly\GAC_MSIL\System.Core\3.5.0.0__b77a5c561934e089\System.Core.dll"
if (-not (Test-Path $sysCore)) { throw "System.Core 3.5 not found. Enable '.NET Framework 3.5' in Windows Features." }

# BepInEx (x86), downloaded once from the official release to compile against
$bepVersion = "5.4.23.5"
$bepZip = "$root\tools\bepinex\BepInEx_win_x86_$bepVersion.zip"
if (-not (Test-Path $bepZip)) {
    New-Item -ItemType Directory -Force "$root\tools\bepinex" | Out-Null
    Invoke-WebRequest "https://github.com/BepInEx/BepInEx/releases/download/v$bepVersion/BepInEx_win_x86_$bepVersion.zip" -OutFile $bepZip -UseBasicParsing
}
$bep = "$root\tools\bepinex\extracted"
if (-not (Test-Path "$bep\BepInEx\core\BepInEx.dll")) { Expand-Archive $bepZip $bep -Force }

New-Item -ItemType Directory -Force "$root\mod\bin" | Out-Null
$src = @((Get-ChildItem "$root\mod\src\*.cs").FullName)
$common = @("-nologo", "-nostdlib", "-noconfig", "-target:library", "-optimize", "-langversion:7.3",
            "-r:$managed\mscorlib.dll", "-r:$managed\System.dll", "-r:$managed\UnityEngine.dll", "-r:$asm")

# BepInEx plugin
dotnet $csc @common "-r:$sysCore" "-r:$bep\BepInEx\core\BepInEx.dll" "-r:$bep\BepInEx\core\0Harmony.dll" "-out:$root\mod\bin\MegabytePunchAP.dll" @src
if ($LASTEXITCODE -ne 0) { throw "plugin build failed" }

# dist\mod: the plugin and its installer (BepInEx itself is not shipped)
$out = "$root\dist\mod"
Remove-Item "$out\*" -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item "$root\mod\bin\MegabytePunchAP.dll", "$root\mod\BepInEx.cfg", "$root\mod\install.ps1", "$root\mod\uninstall.ps1" $out -Force
Copy-Item "$root\LICENSE" "$out\LICENSE.txt" -Force

python "$root\tools\build_apworld.py"
if ($LASTEXITCODE -ne 0) { throw "apworld build failed" }
