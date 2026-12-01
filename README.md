# Megabyte Punch Archipelago

An Archipelago randomizer for Megabyte Punch (Only tested on Windows via Steam). Level accesses and parts are items
to be received along with filler/traps. Collecting a part for the first time is a location, but the part will not be 
added into your inventory until it is unlocked. When a part is sent to you via AP, it's automatically unlocked. 
Locations are part pickups, level clears, chests(part and normal), tournament wins, and Achievements. Drop rates can 
be modified to reduce grinding. Beating the goals is usually way easier than hunting achievements, but it's an option.

## Requirements

- Megabyte Punch on Steam (Windows)
- [Archipelago](https://github.com/ArchipelagoMW/Archipelago/releases) 0.6.8 or newer
- [BepInEx 5.4.23.5 (x86)](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.5): download `BepInEx_win_x86_5.4.23.5.zip` (the game is 32-bit; the x64 build won't load)
- .NET Framework 3.5 enabled in Windows Features (BepInEx needs its `System.Core.dll`; most systems already have it)
- From the releases page: `megabyte_punch.apworld`, `MegabytePunchAP-0.9.0.zip` and `Megabyte Punch.yaml` (optional template)

## Installation

1. .apworld: Launch the archipelago client, and select Install APworld. Close and reopen the launcher so it can load in.
2. BepInEx: close the game and extract `BepInEx_win_x86_5.4.23.5.zip` into the game folder, so `winhttp.dll` and the
   `BepInEx` folder sit next to `MegabytePunch.exe`
3. Game Mod: extract the mod zip anywhere. In that folder, open PowerShelland run: `powershell -ExecutionPolicy Bypass -File .\install.ps1` 
   (add `-GameDir "<path to the game folder>"` if the game is not in `C:\Program Files (x86)\Steam\steamapps\common\MegabytePunch`). 
    It checks that BepInEx is installed, applies the two settings this Unity 4.2 game needs and copies the plugin.
4. .yaml: edit `Megabyte Punch.yaml` or generate a new .yaml using the Archipelago client's built-in options creator. 

To remove the mod, run `uninstall.ps1` from the same zip. It removes the plugin and keeps BepInEx and your Archipelago
saves. To remove BepInEx too, delete `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version` and the `BepInEx` folder
from the game folder.

The mod keeps its saves in `ap_saves/` in the game folder. Vanilla saves and steam cloud saves are not touched.

## Connecting

1. Open the Archipelago Launcher and start the Megabyte Punch Client. Connect it to the server with `/connect <host>:<port>` and your slot name
2. Start Megabyte Punch. Adventure stays blocked until the client is connected to your slot. The status notification in the top right will only be open if 
something is wrong. F1 forces it open. 
3. Choose Adventure. A new slot starts the intro like a new game. Messages from Archipelago appear in the bottom-left.

## Some quirks

- The hub changes when certain vanilla progress is reached. When a Level Access item arrives in a hub, the hub reloads and you start at its spawn point.

## Building from source

`build.ps1` needs Windows, the .NET SDK (8 or newer), Python 3 and the game. It compiles the mod against the game's
own assemblies, downloads BepInEx 5.4.23.5 (x86) from its GitHub release on the first run, and writes
`dist/megabyte_punch.apworld` and the mod package `dist/mod/`. Pass `-GameDir "<path>"` if the game is not in the
default Steam folder.

### How it works

Megabyte Punch runs Unity 4.2.2 on an old Mono runtime, which BepInEx 5 only partly supports. The installer copies
.NET 3.5 `System.Core.dll` from Windows into `MegabytePunch_Data/Managed` ) and sets the BepInEx entrypoint to 
`GameHandler.Awake`. the default runs before Unity 4.2 can create GameObjects and crashes the game.

The plugin applies Harmony patches to handle AP items in/out, scene loading, etc. 

## Credits

- padlockRadio: the apworld and the mod.
- [Archipelago](https://github.com/ArchipelagoMW/Archipelago) and its community.
- [BepInEx](https://github.com/BepInEx/BepInEx), [HarmonyX](https://github.com/BepInEx/HarmonyX),
  [MonoMod](https://github.com/MonoMod/MonoMod), [Mono.Cecil](https://github.com/jbevain/cecil)
  [UnityDoorstop](https://github.com/NeighTools/UnityDoorstop)
- Megabyte Punch is made by Reptile Games. This project is unofficial and not affiliated with them.