# Extra Hands (White Knuckle)

Adds **two extra hands** to your character — a left and a right — positioned wide at the outer edges of your screen so your normal two hands stay where you're used to them. Both extra hands can grab and hold ledges/handholds, grab physics props, and hold items. By default they look like **robot hands** (using the game's own **DDMA `android`** hand skin) and can take on **any of the game's hand skins**.

## Features
- **Two fully functional extra hands**: integrated into the game's native hand system (climbing physics, grip stamina, hand sway, stamina drain colors, grab indicators, prop carrying and item holding).
- **Robot look by default**: uses the shipped `android` (DDMA) robotic hand skin.
- **All in-game hand skins supported**: cycle either extra hand independently through every vanilla hand skin (gloves, prosthetic, Roach, Xray, etc.) — or set custom skin IDs in the config.
- **Rebindable in the game's Settings menu**: click a binding to record any keyboard key or mouse button.
- Respects the game's **Toggle Grab** setting and survives scene/run reloads.

## Default Controls
| Action | Default key |
|---|---|
| Extra Left Hand (grab / release) | **Z** |
| Extra Right Hand (grab / release) | **X** |

## Changing Buttons and Skins (in game)
1. Open **Settings** (main menu or pause menu).
2. Go to the **Controls** tab.
3. Open the new **EXTRA HANDS** tab.
4. Click **Z** or **X** next to *Extra Left Hand* / *Extra Right Hand* and press the key or mouse button you want (**Esc** cancels; recording times out after 10 seconds). **Def** resets to the default.
5. Use **<** / **>** (or click the skin name) on *Extra Left Skin* / *Extra Right Skin* to cycle skins. `DDMA (Robot)` is the default robot skin.

Bindings and skins save immediately to `BepInEx/config/com.aries.extrahands.cfg` (also editable in r2modman's Config Editor). Placement offsets for the extra hands are also exposed in the `[Placement]` section of that config file.

## Requirements
- **White Knuckle** (PC, Steam — tested on `white knuckle-0.60h` / Unity 6000.3 Mono build)
- **BepInEx 5** (Mono x64), via `BepInEx-BepInExPack-5.4.2305` (automatically installed as a dependency when installing from Thunderstore / r2modman)

## Install
### r2modman / Thunderstore
Install through r2modman as normal, or import this zip via **Settings > Import local mod**.

### Manual BepInEx
Extract the zip and place `plugins/ExtraHands/ExtraHands.dll` into your BepInEx profile's `BepInEx/plugins/ExtraHands/` folder (so `BepInEx/plugins/ExtraHands/ExtraHands.dll` exists). Launch through BepInEx.

Make sure the game is actually running with BepInEx (look for `BepInEx` lines in `Player.log` or `BepInEx/LogOutput.log`). Hands only spawn once you are **inside a run**, not on the main menu.

## Uninstall
Remove `BepInEx/plugins/ExtraHands/` from your profile (and optionally `BepInEx/config/com.aries.extrahands.cfg`).

## Compatibility & Notes
- Single-player / local use. Not designed for online co-op mods — extra hands exist locally and are not network-synchronised by this mod.
- Mods that hardcode `player.hands` to exactly two entries or rebuild the `hands` array on every frame may conflict.
- Safe around in-game computers/OS interfaces and `HoldDrop` perks (those game arrays are extended/handled so having 4 hands doesn't cause index errors).

## Troubleshooting
If something looks wrong, check `BepInEx/LogOutput.log` inside your BepInEx profile folder. Log lines prefixed with `Extra Hands` show attach status, placement info and rebind events.

## Source Code
This zip also includes the full C# source in `src/` (`Plugin.cs`, `SettingsTab.cs`, `ExtraHands.csproj`) plus build instructions in `src/README-SOURCE.md`.

## Credits & Disclosure
- Built for **White Knuckle** by Dark Machine (all base game hand skins belong to their respective creators / Dark Machine).
- Built with **BepInEx 5.4.2305** and **HarmonyX** (`0Harmony`).
- Play-tested in-game by Aries.

## License
MIT License for the mod's code (no game files or decompiled game code are included).

## Source & AI disclosure
This mod was made with the assistance of AI.
Source: https://github.com/Arisaya1/White-Knuckle-mods
