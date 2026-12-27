---
title: UI Panels, Theme, Assets & Tooling
type: architecture
updated: 2026-12-27
tags:
  - architecture
  - ui
  - razor
  - assets
  - tooling
---

# UI Panels, Theme, Assets & Tooling

Back to [[INDEX|Project Memory Index]] · [[architecture/overview|System Architecture Overview]].

---

## 1. Razor UI Panels (`Code/UI/`, 9 Panels + 10 Stylesheets + Pie Canvas)
All 9 panels are mounted inside `ZCityUI` (`ScreenPanel`, `ZIndex: 100`) in `Assets/scenes/system.scene` (with a runtime self-attach safety guard for `ZLootMenu` inside `ZInventoryMenu.OnStart()`).

| Panel | Razor / SCSS Lines | Keybind | Responsibility |
|---|---:|---|---|
| `ZHud.razor` | ~1,990 / ~960 | Always on | Minimalist Homigrad/Z-City HUD: authoritative RPC role/mode intro screen (exact GMod Z-City Lua mode headers & stingers with active-handle cancellation and priority core preload), submode-aware waiting/active top pills, weapon selector fade, mag-check bar, injury/blood/tinnitus/oxygen overlays, interaction/corpse/door prompts, Traitor briefing panel (`F4`), spectator bar, admin spawn-editor overlay, admin-only live Health Debug overlay (`[M] → SERVER → HEALTH DEBUG` / `zcity_debug_health`), toast notifications (`ZNotify`), and live `ZKeybinds` key hints. |
| `ZGameMenu.razor` | ~2,200 / ~490 | `M` | 8-tab main menu: **0 `MODES`** *(admin; syncs Homicide submode selector on open)*, **1 `SHOP`** (Traitor Black Market, Defense Commander supply drops, Sandbox free shop; links to standalone Buy Menu in TDM/CS), **2 `ARSENAL`** *(admin spawn arsenal only — TDM/CS Buy Menu moved exclusively to standalone `ZBuyMenu.razor`)*, **3 `APPEARANCE`** (default tab — outfit, citizen model, clothes, face, gloves, accessories), **4 `MAPS`** *(admin + RTV catalog)*, **5 `BINDS`** *(all players — visual keybind remapper via `ZKeybinds`, search, RU/EN labels, 1-click keyboard/mouse/combo/F-key capture, unbind/reset, conflict warnings, `PRO LEAN: MOUSE4/5` preset, and `S&BOX NATIVE BINDS` bridge)*, **6 `SERVER`** / `SETTINGS` *(admin settings, bots, time, debug toggles including `HEALTH DEBUG`, spawn editor)*, **7 `GUIDE`** (RU/EN with live dynamic `ZKeybinds` labels). |
| `ZInventoryMenu.razor` | ~290 / ~182 | `I` | Personal inventory & equipment panel (equipped armor across 6 slots, virtual gear strip, carried items with use/unload/drop, reserve ammo drop presets). Looting UI moved to standalone `ZLootMenu.razor`; `OnStart()` self-attaches `ZLootMenu` if missing before `system.scene_c` recompiles. |
| `ZLootMenu.razor` | ~530 / ~290 | `E` / `RMB+E` / `E+SHIFT+ALT` | 1:1 GitHub Z-City (`cl_frame.lua` + `sh_inventory.lua`) standalone `ZFrame` loot panel: transparent root (no full-screen dim), blurred dark panel with crimson border, centered title (`Container` / `<Name>'s inventory`), `Searching...` watermark with progressive reveal (`0.9s` + `0.75s`/item for containers; `0.5s` regular / `2.0s` hidden `hg.TraitorLoot` for bodies; `1.8s` sweep on untouched empty containers), 5-column red-bordered grid with hover/reveal pouch SFX, LMB take (or `You have item like this` popup for occupied armor slots), RMB dark-red context menu, cross-round reset for reused map prop GUIDs, and auto-close on `R`/`ESC`/`×`/death/otrub/broken/distance `>145u`. |
| `ZQMenu.razor` + `ZRadialPiePanel.cs` | ~470 / ~270 | `Q` (rebindable) | 1:1 GitHub Z-City (`lua/homigrad/cl_hud.lua` + `SortedPairs("radialOptions")`) circular pie-wedge Q-menu rendered via `Sandbox.Painter` (`Painter.Pie` / `Painter.Ring`): borderless black root sectors / dark-purple submenus clockwise from 12 o'clock (no center hub, no divider strokes, no full-screen dim, no bottom hint bar), `OutExpo` open/close animation, crimson hover `+10%` pop-out, Q-release submenu pinning (`RadialSubmenuPinned`), concentric revolver drum rings, LMB/RMB dual slices (`Do Gesture`, `Change Posture`), exact bind-free option list (`Do Phrase`, `Do Gesture`, `Drop Weapon`, NVG, Commander supplies, Dislocations, Engineer craft, Bipod when restable, `Drop Equipment`, `Drop Ammo`, `Weapon Menu`), top-left RP name & role slide-in, single-slice pain/panic override, and `SuppressMouseUntilRelease()`. Replaces the deleted `ZRadialMenu` C-menu. |
| `ZScoreboard.razor` | 315 / 138 | `Tab` | Player list, pings, submode-aware mode header, anti-metagaming secret-role & kill masking across `Preparing`, `RoleIntro`, and `Active` in `Homicide`/`HomicideFear`/`Pathowogen` (revealing traitors only at `RoundEnd`), mute toggles (`ZVoiceMute`), admin actions. |
| `ZChat.razor` | ~373 / ~96 | `Enter` | Custom chat UI replacing native s&box chat (`Platform.config` `ChatEnabled: false`), supporting proximity/team/radio/traitor/dead/system channels and clickable `http(s)` URL segments opened via `Game.Overlay.OpenUrl(...)` (with clipboard fallback). |
| `ZBuyMenu.razor` | ~300 / ~350 | `B` (contextual) / `O` (backup) + auto-open | Authentic GitHub Z-City (`cl_tdm.lua` + `ZFrame`) standalone TDM / Counter-Strike Buy Menu: blurred crimson-bordered `ZFrame`, 13 priority category tabs, red-gradient weapon/armor/ammo cards, 4–8 dynamic compatible EFT attachments (`$50–$150`) in `PaintPanel2` green tiles, quick-buy caliber ammo button, synced clock-skew-free timer, and server-authoritative spawn Buy Zone status. Auto-opens once per round after Role Intro finishes during `Preparing`. |
| `ZBombKeypad.razor` | 183 / 100 | Bomb interact | Counter-Strike bomb arming / defusal keypad overlay. |

### Theme Tokens (`Code/UI/ZTheme.scss`)
Always verify SCSS variables against `Code/UI/ZTheme.scss` before editing any `.razor.scss`:
- Backgrounds: `$bg-void`, `$bg-panel`, `$bg-card`, `$bg-card-hover`, `$bg-card-active`, `$zframe-bg`, `$zframe-wash`
- Borders: `$zframe-border`, `$border-subtle`, `$border-strong`, `$border-crimson` *(Note: `$border` does NOT exist!)*
- Accents & Status: `$crimson`, `$crimson-bright`, `$crimson-dark`, `$good`, `$warn`, `$danger`, `$info`
- Typography: `$text-main`, `$text-dim`, `$text-muted`, `$font-main` (`Bahnschrift`), `$font-mono` (`Consolas`), `$font-notify`, `$font-pixel` (`Ari-W9500`), `$font-berserk` (`Who asks Satan`)
- Mixin: `@include z-scroll`

---

## 2. Key Input Bindings (`ProjectSettings/Input.config` & `Code/Core/ZKeybinds.cs`)
- **Custom Keybind System (`Code/Core/ZKeybinds.cs`):** Persists client overrides to `FileSystem.Data` (`zcity/keybinds.json`), supports single keys, combos (e.g., `alt+g`), mouse buttons, and manually polled `F1`–`F12` capture (since `Input.Keyboard.Capture` excludes function keys), live conflict detection, optional quick-action hotkeys (`UnloadAmmo`, `ResetPosture`, `ToggleLaser`, `RollDrum`, `PlayPhrase`, `RandomGesture`, `Surrender`, `CheckVitals`, `Suicide`, `GiveUp`), quick preset `PRO LEAN: MOUSE4/5`, and console commands `zbind` / `zunbind` / `zbinds` / `zbind_reset`. Core engine actions (`WASD`, `Jump`, `Run`, `Duck`, `Walk`, `Use`, `attack1`/`attack2`, `Voice`, `Slot1`–`Slot6`, `SlotPrev`/`SlotNext`) are marked `EngineManaged` and edited via `Game.Overlay.ShowBinds()`.
- **Movement:** `W/A/S/D`, `Space` (Jump), `Shift` (Sprint / Hold Breath), `Alt` (Slow Walk / Whisper / Mag-Check / Ragdoll Right Grab), `Ctrl` (Crouch), `Z`/`C` (Lean Left/Right — rebindable in `[M] → BINDS`), `H` (Toggle Fake Ragdoll), `Mouse3` (AltLook).
- **Combat:** `Mouse1` (Fire / Use Self), `Mouse2` (Aim / Block / Use Other), `R` (Reload / Hold Check Mag), `T` (Check Mag), `B` (Fire Mode / Safety; contextually opens/closes standalone TDM/CS Buy Menu while inside Buy Zone & buy window without toggling safety), `K` (Posture; also default `GiveUp` while in Otrub), `Y` (Inspect), `J` (Bipod), `U` (Focus Zoom), `X` (Leg Kick / Spectator Mode).
- **Actions & Menus:** `E` (Use/Pickup/Loot), `G` (Drop), `F` (Flashlight), `Q` (Q-Menu Radial Wheel — rebindable in `[M] → BINDS`), `I` (Inventory), `M` (Z-City Menu), `O` (TDM/CS Buy Menu backup key), `Tab` (Scoreboard), `Enter` (Chat), `V` (Proximity Voice), `N` (NVG / Walkie-Talkie), `F4` (Traitor Panel), `P` (Admin Noclip), `1`–`0` / `MWheel` (Inventory Slots).

---

## 3. Assets, Shaders & Packaging (`Assets/` & `z_city.sbproj`)
- **`Assets/zcity_pack/`:** Bundled models (`490` `.vmdl_c`, including modular citizens, weapons, armor, and 45 lootable props), materials (`1,199` `.vmat_c`), textures (`2,039` `.vtex_c`), compiled audio (`1,864` `.vsnd_c`), and UI/overlay/holo/decal `.png` textures. Excluded from Git and distributed via **GitHub Releases** (`Tools/DownloadAssets.ps1` / `Tools/DownloadAssets.sh`). Indexed in `<0.1s` by `ZGModContent.IndexBundledPack()`.
- **`Assets/sounds/zcity/`:** `36` `.sound` descriptors + `36` `.vsnd_c`.
- **`Assets/zanim/`:** `90` `.zanim` animation banks.
- **`Assets/shaders/`:**
  - `zcity_rt_scope.shader` — PiP render-target magnified optic shader.
  - `zcity_holo_lens.shader` — parallax holographic sight lens shader.
  - *Rule:* Keep `shaders/*` in `z_city.sbproj` `Resources`; s&box resolves `.shader_c` via the `.shader` path.
- **`Resources` Whitelist Rule (`z_city.sbproj`):** Explicitly lists `sounds/zcity/*.sound`, `sounds/zcity/*.vsnd`, and `zcity_pack/sound/*.vsnd` (plus `!zcity_pack/*.dmx`) so ~463 MB of raw `.wav`/`.mp3`/`.ogg` source audio is never uploaded to Workshop.

---

## 4. Helper Tooling (`Tools/` & Launchers)
- **`Tools/DownloadAssets.ps1` / `Tools/DownloadAssets.sh`:** Downloads and extracts `Assets/zcity_pack/` from GitHub Releases (`compiled` for dedicated servers, `source` for editing/recompiling in s&box Editor).
- **`Tools/LinkGModWorkshop.ps1`:** Optional developer script that creates zero-byte NTFS hardlinks from official Garry's Mod Workshop GMA addons (`3657294321` Z-City Content & `3257937532` Zcity Appearance Content) into `GarrysMod/garrysmod/cache/sbox_zcity` so s&box's `mount://gmod/` mount can access authentic source assets during development without duplicating 2.4 GB.
- **`start_server.bat` / `start_server.sh`:** Configurable Windows/Linux dedicated server launchers (`SERVER_NAME`, `MAX_PLAYERS`, `START_MAP`, `OWNERS`, `AUTO_BOTS`, `PRIVACY`, `BROADCAST_MSG`, `BROADCAST_INTERVAL`).
- **`start_public_server.bat`:** Minimal UTF-8 (`chcp 65001`) Windows dedicated server launcher.

## Related Notes
- [[context/build-and-publish|Build, Verification & Publishing]]
- [[architecture/core-and-data|Core Systems & Data Layer]]
- [[architecture/weapons-and-ballistics|Weapons, Optics, Ballistics & Explosives]]
