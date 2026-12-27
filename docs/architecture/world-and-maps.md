---
title: World, Maps, Spawns & Blood System
type: architecture
updated: 2026-12-26
tags:
  - architecture
  - world
  - maps
  - spawns
  - blood
---

# World, Maps, Spawns & Blood System

Back to [[INDEX|Project Memory Index]] · [[architecture/overview|System Architecture Overview]].

Manages map loading, Workshop scene adoption, NavMesh generation, manual & automatic spawn points, destructible doors/barrels, lootable physics containers, blood/gore VFX, gas ignition, and horror entities (`Code/World/`, 11 files).

---

## 1. `ZMapLoader` (`Code/World/ZMapLoader.cs` / `.Host.cs`) — Native `Game.ChangeSceneAsync` Architecture (Delta #29–#30)
- **Default Map (Synced Across Code, `z_city.sbproj`, and Publish Script):** `facepunch.construct` (`DefaultMapId = "facepunch.construct"`, `DefaultMapWorkshopId = 3819060209UL`) is #1 across `CuratedWorkshopMaps`, `[M] → MAPS`, RTV, and `MapSettings.DefaultMap`. Built-in `zcity_block.scene` was removed from the map pool and RTV.
- **Scene Metadata Invariant (`z_city.sbproj` — Delta #30):**
  - `StartupScene`: `"scenes/map_startup.scene"` (minimal fallback scene with `WantsSystemScene: true` and `__ZCityBootstrapScene` marker — used only if launched with no map, immediately transitioning via `Game.ChangeSceneAsync("workshop://3819060209")`).
  - **`MapStartupScene`: `""` (MUST STAY EMPTY!)** — if non-empty, `SceneLoadOptions::GetLegacyStartupScene()` forces legacy VPK mode and reloads `MapStartupScene` in an infinite loop instead of running modern `Scene.CreateMapLoader(vpkPath)`.
  - `SystemScene`: `"scenes/system.scene"` (`Main Camera` with `ZFar: 32768`, `ZGameManager`, `ZMapLoader`, and `ZCityUI`) — automatically attached additively to every loaded VPK and `.scene` map.
- **Curated Workshop Map Catalog (11 entries):**
  1. `facepunch.construct` (`3819060209`, Construct — #1 Default)
  2. `3831075786` (Clue — #2)
  3. `facepunch.flatgrass` (`3819030036`, Flatgrass)
  4. `thieves.rpdowntown3t` (RP Downtown)
  5. `softsplit.gm_bigcity` (`3819578493`, gm_bigcity)
  6. `thieves.ttt_rooftops` (`3819548024`, TTT Rooftops)
  7. `smallboxstudio.rpunioncity` (RP Union City)
  8. `thieves.innocent_hotel` (`3819069313`, Innocent Hotel)
  9. `thieves.aesthetic` (Aesthetic)
  10. `thieves.large_backrooms` (Large Backrooms)
  11. `facepunch.flatgrass_classic` (`3819056587`, Flatgrass Classic)
- **Native Multiplayer Map Switching (`ZMapLoader.Host.cs`):**
  - `ResolveMapTargetAsync(rawInput)` resolves numeric Workshop IDs (directly to `workshop://<id>` without calling `Package.FetchAsync`, avoiding invalid-ident warnings), `workshop://` URIs, Steam Workshop URLs, `org.mapname` idents (via `Package.FetchAsync` + alias cache), and mounted `.scene`/`.vpk` paths, validating with `SceneLoadOptions.SetScene(...)` before touching the active scene.
  - `ExecuteNativeSceneChangeAsync(resolved)` runs `Game.ChangeSceneAsync(opts)`, which natively broadcasts `LoadSceneBeginMsg` to all connected clients, registers Workshop requirements for late joiners, invokes `Scene.CreateMapLoader` for VPK maps, and additively attaches `scenes/system.scene` (`ZFar: 32768`).
  - Admin entry points: `[M] → MAPS` (with native `Game.Overlay.ShowMapSelector` button), RTV (`!rtv` / `!forcertv` / auto-RTV), `!map <target>` chat command, and `changelevel` / `zcity_map` console commands.
- **Post-Load Adoption, Water & Rollback (`PrepareLoadedSceneMapAsync`):**
  - Awaits any `MapInstance` (`!IsLoaded || GameObjectFlags.Loading`), sets `Core/Main Camera` as main while preserving `RenderTexture` cameras (planar reflections/CCTV), disables `PointLight`/`SpotLight` shadows and Realtime `EnvmapProbe`s (GTX 1660 SUPER Vulkan safety), and wires doors/barrels.
  - **Water Support (`EnsureSceneWaterVolumes`):** Preserves native `Sandbox.WaterBody` components intact on clean scenes and auto-attaches `Sandbox.WaterVolume` (with top-aligned `SurfaceOffset`) + `"water"` surface to legacy Hammer/VPK `"water"`-tagged trigger colliders.
  - **Server Map Prep & Auto-Rollback (`ZMapLoader.Host.cs` / `ZGameManager.Host.cs`):** Generates `Scene.NavMesh`, calls `EnsureSpawnPoints()` + `LoadCustomSpawnsForCurrentMap()` (checking both `org.ident` and numeric Workshop ID alias keys), and automatically rolls back to the previous working map (or `facepunch.construct`) with a 2-step anti-loop guard if 0 grounded spawns exist.

---

## 2. `ZCustomSpawnStore` (`Code/World/ZCustomSpawnStore.cs` — 182 lines / `.Host.cs` — 57 lines)
- Persists per-map admin spawn points on the server disk at `zcity/spawns/<map>.json` and syncs them to clients via `ZGameManager.SyncedCustomSpawnsJson` for 3D editor visualization.
- Admin Spawn Editor toggled via `spawns` ConCmd or `[M] → SERVER` (strictly gated by `IsAdminUiAllowed()` / `IsAdminCaller()`):
  - `F6` Place at aim · `F7` Place at feet · `F8` Delete nearest · `F9` Cycle spawn kind · `F10` Undo / filter · `P` / `F2` Noclip.
- Supports all 24 `ZSpawnKind` categories (normalized via `NormalizeEditorKind` / `NormalizeToSimpleKind`).

---

## 3. Doors, Props, Loot Spawners, Blood & Stalker
| File | Lines | Scope | Key Types & Responsibility |
|---|---:|---|---|
| `ZDoor.cs` / `.Host.cs` | 563 / 1,221 | Split | `ZDoor` (open/close, lock/unlock, wedge via `ZDoorWedge`, gunshot/melee/breach damage, shattering into `ZBrokenDoorDebris`), `ZExplosiveProp` (explosive/gas barrels), `ZSpawnPoint` (scene spawn marker), `ZLootProp` server partial (`CaptureInitialState`, `EnsureLootGenerated`, `TakeDamage`, `BreakProp` with scatter spill + `BroadcastBrokenVisualRpc`, `ResetMapProp`), and `ZLootSpawner` (spawns **30** initial clustered GitHub lootable containers with `65%/23%/12%` clusters of 1–3, resets every round, spawns **1** new prop every **60s** after `BeginActive` capped at `60` active dynamic props, and keeps loose ground pickups strictly for `Superfighters`). |
| `ZLootProp.cs` | 492 | Shared | `ZLootPropCatalog` (45 exact GitHub `sv_lootspawn.lua` `loot_boxes` with measured Source 1 bounds/skin counts + map-only lookup table) and `ZLootProp` networked physics container component (local `NetworkMode.Never` `VisualChild`, exact-bounds fallback models until compiled, Source 1 break SFX/FX, `BroadcastBrokenVisualRpc`). Auto-attached to matching map props in `ZMapLoader.WireMountedBspInteractables`. Controlled by `hg_lootprops_allmodes` (ConVar) and `zcity_respawn_lootprops` (admin ConCmd). |
| `ZBloodSystem.cs` / `.Host.cs` | 3,265 / 77 | Split | `ZBloodSystem : GameObjectSystem<ZBloodSystem>` — blood drops, arterial squirt emitters, mist clouds, persistent surface decals, bloody footprints (`FootprintMark`), gore chunks (`ZGoreChunk`), bullet tracers (`TracerBeam`), impact sparks (`BulletDropSpark`), flash lights (`ZExplosionFlashLight`), leaking gas (`ZGasLeak`), and server-authoritative `GasNode` ignition chains. |
| `ZFearStalker.cs` / `.Host.cs` | 113 / 174 | Split | Stalker horror entity for `HomicideFear` mode (client visuals/audio + server stalking/ambush AI). |

## Related Notes
- [[architecture/gameloop-and-modes|GameLoop, Auth & Gamemodes]]
- [[context/pitfalls-and-decisions|Known Pitfalls & Architectural Decisions]]
- [[plans/backlog-and-open-issues|Backlog & Open Issues]]
