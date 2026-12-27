---
title: Backlog & Open Issues
type: plan
status: active
updated: 2026-12-23
tags:
  - plans
  - backlog
  - networking
  - ballistics
---

# Backlog & Open Issues

Back to [[INDEX|Project Memory Index]] · [[plans/README|Plans Workflow]].

Each item below should be tackled as a **separate, focused chat (1 chat = 1 task)**.

---

## 1. Dedicated Server Shot Latency & Moving-Target Hit Registration
**Priority:** High  
**Status:** Resolved in **Delta #28 (2026-12-23)**

### Resolution Summary (Delta #28)
- **Server-Authoritative 50 Hz Analytical Lag Compensation v2** (`ZBallistics.Host.cs`, `ZGameManager.Host.cs`, `ZOrganHitboxes.Host.cs`, `ZArmorManager.Host.cs`, `ZConVars.cs`):
  - Replaced half-RTT live-transform rewind with a 50 Hz, 40-sample (~700 ms) analytical history buffer covering standing/crouching/leaning players, bots, and `IsFaked` ragdolls (capsules, 13 ValveBiped bones, skull/neck, armor facing, and all 28 organs), plus historical catch-up substeps for physical projectiles (`hg_phys_bullets 1`, crossbow, bow, AGS-30).
  - Rewind computes full `RTT + hg_lagcomp_interp (0.08s)` validated against replicated `HostSimTime` and capped at `hg_lagcomp_max (0.35s)`.
- **Unified Per-Shot RPC & Instant Physical Barrel Sync** (`ZWeaponController.cs`, `ZWeaponController.Host.cs`, `ZWeaponController.Transform.cs`, `ZPlayer.Host.cs`):
  - Unified all remote human firearm shots (single, full-auto, 3-round burst) onto `RequestFireShotRpc` carrying exact shot-time `shotSeq`, eye angles, barrel pose, ADS, lean, crouch, and `clientViewTime`.
  - Added `RefreshFirearmPoseForShot` (0-frame-lag client refresh + deterministic `ZWeaponExactData` headless server barrel evaluation) and strict server validation cone (`±8°` ADS / `±10°` hipfire, `±14 HU` + wall guard) with jitter-tolerant, non-abusable RPM enforcement.
- **0ms Client Prediction, Tracer Filter & ADS UI** (`ZWeaponController.cs`, `ZGameManager.cs`, `ZExplosives.cs`, `ZPlayer.cs`, `ZPlayer.Camera.cs`, `ZHud.razor`):
  - Fixed `BroadcastTracersRpc` dedicated-server filter via `GetEffectiveLocalSteamId()` (eliminating delayed duplicate server tracers).
  - Upgraded 0ms local prediction to true physical barrel + anti-wall-clip + chambered round support + 0ms static world impact FX/sparks/sound (deduplicated via `BroadcastBulletWorldImpactRpc`), keeping player blood/hits strictly server-authoritative.
  - Switched remaining HUD/camera/backup-sight ADS checks to `EffectiveAiming`, fixed headless server crouch eye height in `GetHgEyePos`, and added admin lag-comp ghost visualization in `zcity_debug_ballistics 1`.
- **Pre-Edit Backup:** archived locally before Delta #28

---

## 2. Synchronize `DefaultMap` Configuration (`facepunch.construct` vs `3831075786`)
**Priority:** Low  
**Status:** Resolved in **Delta #29 (2026-12-23)**

### Resolution Summary (Delta #29)
- Synchronized `DefaultMap` to `3819060209` (`facepunch.construct`) across `z_city.sbproj`, `ZMapLoader.cs`, and publish scripts.
- Replaced `zcity_block.scene` startup with minimal `scenes/map_startup.scene` and moved all multiplayer map transitions onto native `Game.ChangeSceneAsync`.

---

## 3. Retire Legacy Russian `agent_ping.md` (Optional Cleanup)
**Priority:** Low  
**Status:** Superseded

### Details
All technical handoff details from the root `agent_ping.md` have now been captured in English inside this note and [[context/pitfalls-and-decisions|Known Pitfalls & Architectural Decisions]]. Once confirmed with the user, `agent_ping.md` can be archived or removed to keep root agent documentation 100% English.
