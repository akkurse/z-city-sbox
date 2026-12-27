---
title: Project Overview & Environment
type: context
updated: 2026-12-27
tags:
  - context
  - overview
  - environment
  - open-source
---

# Project Overview & Environment

Back to [[INDEX|Project Documentation Index]].

## 1. Identity & Scope
**Z-City (s&box)** is an open-source (**GNU AGPL v3.0**) standalone port of [uzelezz123/Z-City](https://github.com/uzelezz123/Z-City) (Homigrad-style tactical realism) to **s&box** (ApiVersion 40, `.NET 11`, C# LangVersion 15).

Core gameplay pillars:
- **Anatomical Organism & Medical Simulation:** 28 anatomical organ hitboxes, blood volume, arterial/venous bleeding, pneumothorax, O2/CO, pain/shock/analgesia, brain damage, fractures, dislocations, amputations, CPR, and corpse forensics.
- **Conscious Ragdoll ("Fake"):** Full physics ragdoll with 360° 6-DOF camera, conscious limb control, restraints (handcuffs, duct tape, nails), grabbing, and impact trauma.
- **Physical Ballistics & Decoupled Weapons:** 183+ weapons, 77 calibers, 66 exact attachments, unified 1P/3P TPIK worldmodel, true barrel-aligned firing, PiP render-target scopes, holographic lens shaders, penetration, ricochets, and lag-compensation rewind.
- **Armor, Explosives, Loot & AI Bots:** 32 armor definitions across 6 slots, 14+ explosive/gas/fire/trap entities, original Z-City weighted loot tables, 45 lootable physics props, and full NavMesh-backed AI bots.
- **15 Classic Gamemodes:** Homicide (9 submodes), TDM, Counter-Strike (CStrike), DM, Riot, GangWars, CrisisResponse, Defense (3 submodes), HL2DM, HomicideFear, Pathowogen, Superfighters, ScugArena, Coop, and Sandbox.

## 2. Codebase Metrics (Baseline Snapshot)
| Category | Files | Lines |
|---|---:|---:|
| Host-authoritative C# (`Code/**/*.Host.cs`) | 25 | ~30,000+ |
| Client / Shared C# (`Code/**/*.cs`) | 53 | ~45,000+ |
| Razor UI (`Code/UI/*.razor`) | 9 | ~6,500+ |
| Stylesheets (`Code/UI/*.scss`) | 10 | ~2,500+ |

Key bundled asset counts:
- `Assets/zanim/`: `88–90` `.zanim` animation banks (included in Git)
- `Assets/sounds/zcity/`: `36` `.sound` + `36` compiled `.vsnd_c` (source included in Git)
- `Assets/shaders/`: `2` custom shaders (`zcity_rt_scope.shader`, `zcity_holo_lens.shader`, included in Git)
- `Assets/scenes/`: `4` scenes (`map_startup.scene`, `system.scene`, `zcity_block.scene`, `minimal.scene`, included in Git)
- `Assets/zcity_pack/`: ~`490` `.vmdl_c`, ~`1,199` `.vmat_c`, ~`1,864` `.vsnd_c`, ~`2,039` `.vtex_c` (distributed via **GitHub Releases** using `Tools/DownloadAssets.ps1` / `Tools/DownloadAssets.sh`)

## 3. Repository & Hosting Configuration
- **GitHub Repository:** `https://github.com/akkurse/z-city-sbox`
- **Project File:** `z_city.sbproj`
  - Default Package Ident: `akurse.z_city` (change `Org`, `Ident`, and `WorkshopId` when publishing a fork)
  - `LaunchMode`: `"default"` (supports both in-game P2P / listen servers AND dedicated servers)
  - `IncludeSourceFiles`: `true`
  - `PublishUsedAssetsOnly`: `true`
  - `TickRate`: `50` (`Physics.config`: `UseFixedUpdate: true`, `SubSteps: 4`, `FixedUpdateFrequency: 50`)
  - `Mounts`: `["gmod", "hl2", "css"]`
  - `StartupScene`: `"scenes/map_startup.scene"`
  - `MapStartupScene`: `""` (MUST remain empty so VPK maps use `Scene.CreateMapLoader`)
  - `SystemScene`: `"scenes/system.scene"`
  - `MapSettings.DefaultMap`: `"3819060209"` (`facepunch.construct`)
- **Steam Workshop Item ID:** `3858329640` (visibility: `Public`)
- **Self-Hosting Launchers:**
  - Windows: `start_server.bat` (configurable `SERVER_NAME`, `MAX_PLAYERS`, `START_MAP`, `OWNERS`, `AUTO_BOTS`, `PRIVACY`, `BROADCAST_MSG`, `BROADCAST_INTERVAL`) or `start_public_server.bat`
  - Linux: `start_server.sh` (env-overridable equivalents)
- **Self-Hosting ConVars:**
  - `zcity_owners` — comma/space/semicolon-separated SteamID64 list of dedicated server SuperAdmins
  - `zcity_owner` / `zcity_unowner` — console commands to persist owners to `zcity/owners.json`
  - `zcity_privacy` — `public`, `friends`, or `private`
  - `zcity_broadcast_msg` / `zcity_broadcast_interval` — optional periodic chat announcement (empty = disabled)
- **s&box Engine Directory:** `%FACEPUNCH_ENGINE%` (or default Steam path `<Steam>/steamapps/common/sbox`)
  - Dedicated Server: `sbox-server.exe` / `sbox-server`
  - Editor: `sbox-dev.exe` / `sbox-dev`
  - Client: `sbox.exe` / `sbox`
  - CLI / MCP Bridge: `bin/managed/sbox-cli.exe` / `bin/managed/sbox-cli`
  - Logs: `logs/sbox.log`, `logs/sbox-server.log`, `logs/sbox-dev.log`

## Related Notes
- [[context/critical-rules|Engineering Rules & Invariants]]
- [[context/build-and-publish|Build, Verification & Publishing]]
- [[architecture/overview|System Architecture Overview]]
