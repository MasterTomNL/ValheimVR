# ValheimVR

**Play Valheim in VR with full motion controls.** A BepInEx mod that puts you inside the game with SteamVR: head
tracking, physical melee, a real two-handed bow, hand-aimed building, and a HUD that lives on your wrists like a
watch, so there's nothing stuck to your face.

Version 0.9.4 - made for Valheim 1.0.31.

---

## Features

**Seeing the world**
- Stereo VR rendering at the headset's refresh rate, with head tracking at your character's eyes.
- Your body is hidden (Half-Life: Alyx style): you only see the items in your hands, carried by invisible arms that
  follow your controllers.
- Cutscenes play on a big cinema screen in a dark room instead of in your face, with the subtitles on the bottom
  of the video. This includes the cinematics you can replay from the main menu.

**Fighting**
- **Physical melee:** swing your weapon (or fist) into trees, rocks and enemies. Damage is the game's own.
- **Real bow:** hold the bow in your left hand, grab the string with your right grip, pull back and let go.
  While you draw, the arrow you're about to shoot sits nocked in your hand (it matches your selected arrow type).
  A see-through aim reticle shows where the arrow goes.
- **Shields:** raise your left arm in front of you to block.
- Spears, magic and other ranged attacks aim with your controller.

**Wrist watches instead of a flat HUD**
- **Left wrist:** health and stamina as two arcs that form a circle (with notches and numbers), eitr as a thinner
  ring inside it, a counter for the arrows or bolts you have selected, and your status effects in rows below. Look at the watch to see the effect names and timers. With a shield equipped it moves to the palm side of
  your wrist so the shield doesn't block it.
- **Right wrist:** a round minimap (touch it with your left hand to zoom out, again to zoom back in), your forsaken power, a quick-eat food button and a potion button (press them with your left
  fingertip), and the foods you've eaten with their time left.
- The watches only appear when you bring your wrist up close and look at it, just like checking a real watch.

**Sailing**
- The ship's wind and rudder indicator is mounted on the mast, at eye height and always turned towards you, so you
  can steer while looking where you're going. On bigger ships, where you stand farther from the mast, it grows so it
  stays just as easy to read. I removed the sails indicator... since you can just look at the actual sails anyways. :)

**Menus, inventory and building**
- **Continue** button in the main menu: jumps straight back into the character and world you last played, without
  going through the character and world screens (less pointing at menus with the laser). If there's no previous
  character or world, the normal selection screen opens instead.
- All menus, the inventory and the map appear on a floating panel you point at with a laser. The map gets a bigger panel and a bigger arrow for you; while it's open the left stick moves the map, and right B, left B or the left trackpad closes it. The bar at the bottom shows the controller buttons (for the default Index bindings).
- **Laser keyboard:** select a text box (server password, signs, portals, pet names, search...) and a keyboard appears
  in front of you. Point at a key and pull the trigger. Shift once = one capital or symbol, twice = locked.
- Added some quality of life fixes in the UI.
- Build by pointing with your hand: pick a piece from the build menu with the laser and place it with the trigger.
- Interact by pointing at things (doors, chests, altars) with your right hand. This also works with the hammer,
  hoe or cultivator out, so you don't have to put the tool away to open a door or a chest.

**Comfort**
- Snap or smooth turning, head- or hand-relative movement.
- Comfort vignette while moving.
- Duck in real life to crouch/sneak.
- On ships, your view turns with the ship so the deck stays still around you.
- Riding (lox): drive with the left stick (forward = walk, click it to run, back = reverse, sideways = steer / turn on the spot, let go = stop) while you look around freely; your view turns with the animal.

**Recording and streaming**
- The game window on your monitor can show a calmer view than your headset: your own view with the head shake
  smoothed out and a level horizon, or a third-person camera behind you that shows your whole character. Press
  **F10** in game to switch between your left eye, the smooth view and third person. The headset is not affected.
- **F9** zooms the left-eye view on the monitor (1x / 1.5x / 2x / 3x).

---

## Requirements

- **Valheim** (Steam) on Windows, or on Linux through Proton or natively (see below).
- **BepInExPack for Valheim** (from Nexus Mods or Thunderstore).
- **SteamVR** and a SteamVR headset.
- **Controllers:** default bindings are included for **Valve Index** controllers. Other controllers work through
  SteamVR's binding editor, but you have to make the binding yourself (see Controls).

## Installation

1. Install BepInExPack for Valheim, start the game once to the main menu, then quit.
2. Extract this mod's archive into your Valheim folder (the folder with `valheim.exe`). You should end up with:
   - `Valheim/BepInEx/plugins/ValheimVR/ValheimVR.dll` (plus `actions.json` and `bindings_knuckles.json`)
   - `Valheim/openvr_api.dll`
3. Start **SteamVR first**, then Valheim. If SteamVR isn't running, the mod stays off and the game starts flat
   (it won't launch SteamVR for you), so you can still play without the headset.
4. In SteamVR, go to *Settings > Controllers > Manage Controller Bindings > Valheim* and make sure
   **"ValheimVR Index defaults"** is selected. If another binding is selected, the controls won't work.

To uninstall, delete `BepInEx/plugins/ValheimVR/` and `openvr_api.dll`, or set `Enabled = false` in the config to
switch VR off without removing anything.

### Linux

- **Proton (recommended):** works with the Windows version of Valheim, using the same installation steps. If BepInEx
  doesn't load (no `BepInEx/LogOutput.log` appears), add the launch option `WINEDLLOVERRIDES="winhttp=n,b" %command%`.
- **Native Linux build (not recommended):** Valheim has to run in OpenGL, which costs a lot of performance in VR.
  On the same PC (RTX 3060 Ti, Valve Index), the native build ran at about 45 fps, against a steady 80 fps with
  Proton. Use Proton unless you have a reason not to. If you still want the native build: copy `libopenvr_api.so` from Valve's
  [OpenVR SDK](https://github.com/ValveSoftware/openvr) (`bin/linux64/`) into `valheim_Data/Plugins/` and use the
  launch option `./run_bepinex.sh %command% -force-glcore`. Vulkan (the Linux default) is not supported.
- Make sure the headset's audio output is selected in your sound settings before starting the game.

---

## Controls (Valve Index)

| Input | In game | Building (hammer, hoe, cultivator) | In menus |
|---|---|---|---|
| Left stick | move; riding: drive and steer the animal | move | |
| Left stick click | run | run | |
| Left trackpad press | map | map | map: close |
| Left trackpad swipe up/down | | previous / next snap point | |
| Left trackpad touch (thumb resting, no click) | | free placement while touching | |
| Left trigger | block | remove piece | click (left laser) |
| Left A / B | crouch / inventory | crouch / inventory | map: A pings, B closes it |
| Right stick left/right | snap turn (or smooth turn) | snap turn | |
| Right stick up/down | next / previous item in your hotbar (not while riding) | next / previous item | scroll |
| Right stick click | pause menu | pause menu | |
| Right trigger | attack | place piece | click |
| Right trackpad press | secondary attack (pointing at a tamed creature: put your saddle on it) | build menu | right-click |
| Right trackpad touch (no click) | | | inventory: split a stack when you click it, craft 5 at once |
| Right trackpad swipe up/down | | rotate piece | |
| Right A / B | jump / interact | jump / interact | A: right-click; map: B closes it |
| Right grip | grab the bow string | | |

- **Melee:** swing the weapon into what you want to hit.
- **Bow:** bring your right hand to the bow, squeeze the right grip, pull back, release.
- **Shield:** raise your left arm in front of you.
- **Watches:** bring a wrist up close and look at it. Press the right watch's buttons with your left fingertip.
- **Build menu:** right trackpad press opens it, point at a piece and pull the trigger, trackpad press again (or A)
  closes it.
- **Snapping:** pieces snap to each other on their own. Swipe the left trackpad up or down to pick which snap point
  of the piece is used. Rest your thumb on the left trackpad (without clicking) to place freely, without snapping,
  for as long as it rests there.
- **Spears:** held point-up; the right trigger stabs. Rest your right thumb on the trackpad (no click) for a throw grip: point forward along your right hand's aim, with the aim reticle, and the right trigger throws. Lift your thumb to go back.
- **Grappling hook:** held in the right hand like a gun and aimed with it (the reticle shows where it lands). Right trigger fires the hook, right trackpad press fires the repel hook, right A (jump) pulls you in.
- **Saddles:** point at a tamed lox (or other rideable creature) and click the right trackpad: the first matching
  saddle in your inventory goes on.
- **Split stacks / craft 5 at once:** with the inventory open, rest your right thumb on the trackpad (without clicking)
  and click a stack to split it, or press Craft to make 5.
- The grips never trigger game actions, so holding the controllers tightly is fine.

---

## Configuration

Everything can be tuned in `BepInEx/config/local.valheimvr.cfg` (created on first launch). Restart the game after
changing it. The most useful settings:

| Setting | Default | What it does |
|---|---|---|
| `[Input] SnapTurn` | true | Snap turn (true) or smooth turn (false) |
| `[Input] SnapTurnAngle` | 30 | Degrees per snap turn |
| `[Input] RideStickSteers` | true | Riding: the left stick drives and steers the animal and your view turns with it (off = vanilla controls: it goes where you look) |
| `[Input] RideTurnSpeed` | 90 | How fast the left stick steers a ridden animal (degrees per second) |
| `[Input] RideReverseSpeed` | 0.4 | How fast a ridden animal backs up (fraction of its walk speed) |
| `[Input] MoveDirection` | Head | Stick forward follows your head or your left controller |
| `[Comfort] Vignette` | 0.6 | Darken the edges of your view while moving (0 = off) |
| `[Comfort] AutoCrouch` | true | Crouch when you duck in real life (turn off for seated play) |
| `[Comfort] ShipTurnsView` | true | Your view turns with the ship |
| `[Input] InteractWhileBuilding` | true | Open doors and chests while holding the hammer (vanilla doesn't allow it) |
| `[Combat] PhysicalHits` | true | Physical melee (off = trigger attacks only) |
| `[Combat] PhysicalBow` | true | Draw the bow string with your hand |
| `[Combat] AimReticle` | true | Aim reticle for the bow |
| `[Combat] AimReticleOpacity` | 0.25 | How see-through the aim reticle is (0 to 1) |
| `[UI] Distance` / `Width` | 1.5 / 1.9 | Distance and size of the floating panel (metres) |
| `[UI] InventoryDistance` | 1.1 | Panel distance while the inventory is open |
| `[UI] CinemaWidth` / `CinemaDistance` | 4.6 / 3.5 | Size and distance of the cutscene screen (metres) |
| `[UI] KeyboardOffset` / `KeyboardWidth` | 0, -0.55, 0.75 / 0.85 | Where the keyboard opens (right, up, forward from your head) and its width (metres) |
| `[UI] SteamVRKeyboard` | false | Use SteamVR's keyboard instead of the mod's own (keys didn't reach the game with SteamVR 2.19.7) |
| `[UI] MenuWindowGap` | 0.02 | Main menu: space between the world list and the campfire (larger = further left) |
| `[UI] WristHudWatch` | true | Watch-style wrist HUDs (false = older forearm layout) |
| `[UI] WristHudRound` | true | Health and stamina as arcs around a circle (false = straight bars; needs a restart) |
| `[UI] WristAmmo` | true | Count of your selected arrows/bolts on the left watch |
| `[UI] WristMinimap` | true | Round minimap on the right watch |
| `[UI] WristMinimapZoomOut` | 3 | How far the wrist minimap zooms out when you touch it |
| `[UI] WristMinimapSize` / `WristMinimapOffset` | 0.08 / -0.085, -0.02, 0 | Diameter and position of the wrist minimap (metres) |
| `[UI] WristStatusPerRow` | 5 | Status effects per row on the left watch |
| `[UI] ShipHudInView` | true | Wind/rudder indicator on the ship's mast |
| `[UI] ShipHudDistance` | 0.25 | How far the mast indicator sits out from the mast towards you (metres) |
| `[UI] ShipHudHeight` | -0.1 | Height of the mast indicator's centre relative to your eyes (metres, negative = lower) |
| `[UI] ShipHudSizeDistance` | 3 | Beyond this distance (metres) the mast indicator grows, so it's just as readable on bigger ships (0 = fixed size) |
| `[Spectator] Mode` | Off | What the monitor shows: Off (your left eye), Smooth or ThirdPerson. F10 switches in game. Smooth/ThirdPerson cost some GPU |
| `[Spectator] Smoothing` / `FieldOfView` | 0.25 / 70 | How calmly the monitor camera follows your head (seconds), and its field of view |
| `[Spectator] Distance` / `Height` / `Side` | 2.2 / 0.35 / 0.5 | Third-person camera position behind your head (metres) |
| `[UI] VRHud` | true | Wrist HUDs (false = the original flat HUD on the panel) |
| `[Rendering] RenderScale` | 1.0 | Resolution scale; the biggest performance setting |
| `[Rendering] ShadowDistance` | 0 | Shadow distance in the headset (0 = game setting; 40-60 saves a lot) |
| `[Rendering] LodBias` | 1.75 | Detail distance multiplier (lower = faster) |
| `[General] Enabled` | true | Switch VR off without uninstalling |

### Performance

VR needs a lot more GPU power than a flat screen. If it stutters, lower `RenderScale` first (e.g. 0.8), then set
`ShadowDistance` to about 50 and `LodBias` to about 1. Set `[Debug] PerfLog` to true to get a `Perf:` line in the log
(`BepInEx/LogOutput.log`) every 10 seconds, showing whether you're limited by the GPU or the CPU.

---

## Compatibility and known issues

- Made and tested in **singleplayer** and **Multiplayer**.
- Only Valve Index bindings are included. Other controllers (Quest via Link/Air Link, Vive wands, WMR) need a
  binding made in SteamVR's binding editor.
- Mods that change the HUD, inventory or menus may not look right in VR.
- Tested with Valve Index on Linux (Proton and native). Windows should work the same, but has had less testing.

## Troubleshooting

- **Buttons do nothing:** select "ValheimVR Index defaults" in SteamVR's binding settings for Valheim (see
  Installation step 4).
- **Game stays flat:** start SteamVR before Valheim and wait until it's fully up; the mod only switches on when
  SteamVR is already running. Also check that `openvr_api.dll` is next to `valheim.exe`.
  `BepInEx/LogOutput.log` says why VR didn't start.
- **No sound in the headset:** select the headset as your audio output before starting the game.

- **Joining a crossplay server times out:** try again; if it keeps happening, set `[Debug] JoinLog` to true so the log
  shows which step gets stuck.

When reporting a problem, include `BepInEx/LogOutput.log`.

---

## Building from source

Needs the .NET SDK (any recent version) and Valheim with BepInExPack installed.

```
dotnet build -c Release
```

The project finds Valheim in the default Steam folder; otherwise pass `-p:ValheimDir="/path/to/Valheim"`. After a
build the DLL is copied into `BepInEx/plugins/ValheimVR` automatically. `./package.sh` builds the release archive in
`dist/`.

---

## Credits

- [BepInEx](https://github.com/BepInEx/BepInEx) and [Harmony](https://github.com/pardeike/Harmony).
- [OpenVR SDK](https://github.com/ValveSoftware/openvr) by Valve (BSD 3-Clause licence; `openvr_api.dll` is
  redistributed under that licence).
- Valheim is a trademark of Iron Gate AB. This is an unofficial fan mod, not affiliated with or endorsed by Iron
  Gate or Coffee Stain.

## Licence

ValheimVR is released under the MIT licence (see `LICENSE`). Third-party files are listed in
`THIRD_PARTY_LICENSES.md`.
