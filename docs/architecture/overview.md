---
title: System Architecture Overview
type: architecture
updated: 2026-12-27
tags:
  - architecture
  - overview
  - networking
  - client-host
---

# System Architecture Overview

Back to [[INDEX|Project Documentation Index]].

Z-City is structured as a **host-authoritative s&box multiplayer game** supporting both **in-game P2P / Listen servers** and **self-hosted Dedicated Servers** (`LaunchMode: default`, `IncludeSourceFiles: true`) at a 50 Hz fixed tick rate.

---

## 1. Unified Client / Host Compilation Model
- All gameplay code compiles together in s&box's unified `SANDBOX` target (and also compiles cleanly under `SANDBOX;SERVER` with `Whitelist = true`).
- Previously server-only files use the **`*.Host.cs`** suffix (not `*.Server.cs`, which s&box automatically excludes from non-server builds).
- Server-authoritative methods are guarded at runtime with `Networking.IsHost` (and RPC caller permission checks where applicable), eliminating preprocessor drift while preserving full authority.

### Component Split Pattern
Networked `Component` classes are split into `partial class` pairs:
- **`Foo.cs` (Shared / Client):** Class declaration, `[Property]`, `[Sync(SyncFlags.FromHost)]`, `[Rpc.Broadcast]`, `[Rpc.Owner]`, `[Rpc.Host]` stubs forwarding to `Server_*` methods, visual rendering, local audio/VFX, client prediction, and UI queries.
- **`Foo.Host.cs` (Host-Authoritative Logic):** Authoritative simulation, damage, inventory mutation, AI, loot, gamemode rules, lag compensation, and admin/owner management.

---

## 2. Host-Authoritative File Map (25 `*.Host.cs` Files)
| Module | File | Responsibility |
|---|---|---|
| **Data** | `Code/Data/ZClassDatabase.Host.cs` | `ZLootTables` and host-side class/loot roll tables. |
| **GameLoop** | `Code/GameLoop/ZGameManager.Host.cs` | Round state machine, spawning/respawning, auto-bots, RTV, shop purchases, admin/owner RPCs & persistence (`zcity/owners.json`, `zcity/admins.json`), optional broadcast messages, chat routing, lag-comp sampling. |
| **GameLoop** | `Code/GameLoop/ZGameManager.Modes.Host.cs` | Setup & win/loss rules for all 15 gamemodes, role assignment, team loadouts, waves, CStrike economy carryover. |
| **Organism** | `Code/Organism/ZOrganism.Host.cs` | `ZWound`, `ZDamageRequest`, `ResetOrganism`, `SimulateTick`, full physiology (blood, pulse, O2, CO, pain, shock, adrenaline, temperature, poisons), `KillOrganism`, `CanFakeUp`, `GetDoctorReport`. |
| **Organism** | `Code/Organism/ZOrganism.Damage.Host.cs` | Hitgroup/organ trauma calculation, fractures, internal/external bleeds, dislocations, amputations, stunning. |
| **Organism** | `Code/Organism/ZOrganism.Medical.Host.cs` | Execution of bandages, tourniquets, morphine, adrenaline, naloxone, defibrillator, blood transfusions, needle decompression, CPR, etc. |
| **Organism** | `Code/Organism/ZOrganHitboxes.Host.cs` | `ZOrganHitboxes` anatomical box definitions (`ZOrganBoxDef`) and ray-OBB organ intersection tracing. |
| **Organism** | `Code/Organism/ZCorpse.Host.cs` | `SpawnFromPlayer`, `SpawnDecoyCorpse`, death spasms, post-mortem damage, forensic reports (`GetForensicText`). |
| **Player** | `Code/Player/ZPlayer.Host.cs` | `Spawn`, `ApplyClass`, `HandleDeath`, `OnDamage`, `[Rpc.Host]` handlers, leg kick, looting, appearance/inventory bridges. |
| **Player** | `Code/Player/ZPlayer.Movement.Host.cs` | Admin noclip, fall damage, wall impact damage, goomba stomp, jump stamina, breath-holding consequences. |
| **Player** | `Code/Player/ZFakeRagdoll.Host.cs` | Conscious ragdoll physics, limb control, restraints (cuffs/tape/nails), grabs, collision trauma (`ZRagdollBridge.OnDamage`). |
| **Player** | `Code/Player/ZBotController.Host.cs` | Complete AI bot brain (NavMesh navigation, combat, cover, shooting, looting, healing, bomb plant/defuse). |
| **Player** | `Code/Player/ZInventory.Host.cs` | Authoritative weapon/item add, remove, drop, equip, ammo pools, attachments, holstering. |
| **Player** | `Code/Player/ZArmorManager.Host.cs` | Armor equip/remove, NVG/helmet/vest/backpack state, ballistic/melee damage mitigation. |
| **Player** | `Code/Player/ZPlayerData.Host.cs` | Host-side stats, guilt/karma, XP, `ClampVitals`. |
| **Weapons** | `Code/Weapons/ZBallistics.Host.cs` | Recursive hitscan bullet tracing, penetration, ricochets, `ZPhysBullet` stepping, lag-comp rewind. |
| **Weapons** | `Code/Weapons/ZWeaponController.Host.cs` | `HostTick`, `FireGun`, reloads, magazines, chamber +1, jams, burst/shotgun/revolver cycles, traitor/medical/tool execution. |
| **Weapons** | `Code/Weapons/ZWeaponController.Combat.Host.cs` | Melee swings/backstab/parry, throwables, `ZGrappleHookEntity`, `ZThrownMeleeProp`, prop/body dragging. |
| **Weapons** | `Code/Weapons/ZExplosives.Host.cs` | `ZBlastUtil.Detonate`, shrapnel, blast wave, and host logic for explosive/gas/fire/trap/gadget entities. |
| **Weapons** | `Code/Weapons/ZWorldPickup.Host.cs` | Ground pickup interaction, physics settling, and lifetime cleanup. |
| **World** | `Code/World/ZMapLoader.Host.cs` | NavMesh generation, auto-spawn generation & validation, custom spawn rebuilding, map geometry checks. |
| **World** | `Code/World/ZDoor.Host.cs` | Door health/breaching/locking/wedging, `ZExplosiveProp` barrels, `ZLootSpawner`, `ZLootProp` host state. |
| **World** | `Code/World/ZCustomSpawnStore.Host.cs` | Disk persistence for `zcity/spawns/<map>.json`. |
| **World** | `Code/World/ZFearStalker.Host.cs` | HomicideFear stalker entity AI and spawning behavior. |
| **World** | `Code/World/ZBloodSystem.Host.cs` | Gas nodes, gas ignition, and leaking barrel reactions. |

---

## 3. Scene & `ProjectSettings/` Architecture
### Scenes (`Assets/scenes/`)
- **`map_startup.scene`:** Minimal bootstrap scene configured as `StartupScene`. `MapStartupScene` is intentionally `""` (empty) so VPK maps load via s&box's native `Scene.CreateMapLoader`.
- **`system.scene`:** Configured as `SystemScene` (additive overlay loaded alongside native Workshop scene maps). Holds `Main Camera`, `GameManager` (`ZGameManager` + `ZMapLoader`), and `ZCityUI` (`ScreenPanel` + Razor UI panels).
- **`zcity_block.scene`:** Legacy/built-in fallback arena scene.
- **`minimal.scene`:** Minimal editor testing scene.

### `ProjectSettings/` Highlights
- **`Networking.config`:** `DestroyLobbyWhenHostLeaves: true`, `AutoSwitchToBestHost: false`, `ClientsCanSpawnObjects: false`, `ClientsCanRefreshObjects: false`.
- **`Physics.config`:** `UseFixedUpdate: true`, `FixedUpdateFrequency: 50`, `SubSteps: 4`, `MaxFixedUpdates: 2`.
- **`Collision.config`:** Dedicated layers for `ragdoll`, `ragdoll_pass`, `ragdoll_fast`, `bullet`, `bolt`, `noclip`, `nocollide_props`, `nocollide_world`, `camera_entity`, `nonav`.
- **`Platform.config`:** Native s&box chat disabled in favor of `ZChat.razor`; `VoiceChatEnabled: true`, `VoiceChatShowSpeakers: false` (custom proximity/radio voice via `ZPlayerVoice`).
- **`Mixer.config`:** Hierarchy `Master` → `Music` (non-spatial), `UI` (0.75, non-spatial), `Game` (default spatial) → `Weapons` (0.25) → `FirstPerson` / `ThirdPerson`.

---

## 4. Module Deep Dives
- [[architecture/core-and-data|Core Systems & Data Layer]]
- [[architecture/gameloop-and-modes|GameLoop, Permissions & Gamemodes]]
- [[architecture/organism-and-medical|Organism, Hitboxes & Medical Simulation]]
- [[architecture/player-ragdoll-bots|Player, Conscious Ragdoll & AI Bots]]
- [[architecture/weapons-and-ballistics|Weapons, Optics, Ballistics & Explosives]]
- [[architecture/world-and-maps|World, Maps, Spawns & Blood System]]
- [[architecture/ui-and-assets|UI Panels, Theme, Assets & Tooling]]
