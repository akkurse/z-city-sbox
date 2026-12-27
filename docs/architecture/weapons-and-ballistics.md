---
title: Weapons, Optics, Ballistics & Explosives
type: architecture
updated: 2026-12-27
tags:
  - architecture
  - weapons
  - ballistics
  - optics
  - explosives
---

# Weapons, Optics, Ballistics & Explosives

Back to [[INDEX|Project Memory Index]] · [[architecture/overview|System Architecture Overview]].

Handles all **183+ weapons**, **77 calibers**, **66 exact attachments**, PiP render-target optics, recursive penetration ballistics, lag compensation, and **14+ explosive/gas/trap entities** (`Code/Weapons/`, 15 files).

---

## 1. `ZWeaponController` (Split Across 8 Files)
| File | Lines | Scope | Responsibility |
|---|---:|---|---|
| `ZWeaponController.cs` | ~1,963 | Client/Shared | Synced combat/reload/cook/inspect/bipod state, `IsMatchLit`, `MeleeThrowHideWeapon`, `BroadcastMatchStrikeRpc`, `BroadcastMeleeThrowAnimRpc`, clock-skew-safe local timers, unified `GetFirearmDeployDuration` (default `1.0f / Ergonomics`, clamped `[0.35, 1.5]`), `CapturePreSwitchVisualState` (runs before `RebuildWeaponModels` on both host and client switch paths, refreshes cold async load draw), unified per-shot `[Rpc.Host]` (`RequestFireShotRpc`), 0ms physical-barrel shot prediction (`TryPredictLocalFirearmShot`), `PredictLocalReload`, shell casing pool (`ZShellCasing`, `MaxShells = 32`), weapon/attachment model loading, held-match and throw-anim cleanup on switch/destroy. |
| `ZWeaponController.Host.cs` | ~2,959 | **Server-Only** | `Server_RequestFireShot` (authoritative RPM + 25ms jitter grace, barrel validation cone), `HostTick` (guards melee auto-swing while a throw is pending, runs `TickActiveMatch` and `TickPendingMeleeThrow`), `FireGun`, magazine/chamber (`+1`) management, tactical/empty reloads, per-shell shotgun reload (`BeginShotgunReloadFinish`), revolver cylinder rolls (`hg_rolldrum`), M16A2 3-round burst, jams, medical/consumable/tool/traitor item usage (`weapon_matches` rework: LMB strikes match for 12s consuming 1 of 5, second LMB tosses lit matchstick keeping box equipped while non-empty, RMB directly ignites target within `75 HU` or blows out match; `ExtinguishHeldMatch` on switch/cuff/death; `weapon_hg_shuriken` plays `range_grenade`; `weapon_traitor_poison3` switches to slot `0`; `weapon_traitor_poison_consumable` LMB spikes ground food/meds with `4.5f` sphere + empty `ItemJson` fallback and no silent self-poison, RMB spikes carried items lowest-potency first; expanded `KcnSpikableIds`; `weapon_traitor_poison4` sphere + empty `ItemJson` fallback). |
| `ZWeaponController.Anim.cs` | ~2,300 | Client/Shared | Weapon `.zanim` playback (original Z-City draw speeds: melee `0.85f`, grenade `0.95f`, tools `0.65f`, `0.06f` blend), `tfa_nmrih/w_me_*` exchange model `maglite` bodygroup forced to `0`, `MeleeThrowHideWeapon` hiding both `_wepRenderer.SceneModel.RenderingEnabled` and `_exchangeGo` while preserving TPIK follow-through arms after release, holstered back/hip sling visuals (`HolsteredEntry` with `0.34s` `EaseInOutExpo` return lerp from hand pose), dropped magazine physics (`ZDroppedMagCollider`). |
| `ZWeaponController.Transform.cs` | ~3,168 | Client/Shared | Unified 1P/3P worldmodel transform solver — true barrel-aligned aiming, ADS sight alignment (gated during deploy without hard-snapping `_adsK`), frame-0 firearm deploy offset seeding, procedural `EaseInOutQuad` raise blends for `_usingExactReal` non-deploy anims, hand-attached items, and legacy weapons, procedural spring recoil, wall collision tuck, sprint lowering, posture cycling (`K`), suicide pose, laser beam, 6-DOF fake camera transform support, **`RefreshFirearmPoseForShot`**, machete `"melee"` holdtype (`"duel"` during shove), 1P melee throw windup/whip/follow-through overlay (distinct spear thrust vs overhand hurl), updated throw-ready `ApplyMeleeCustomBlockAnim` poses, fixed `weapon_matches` bone layers (no elbow hyperextension) and centered palm-held lit `matchhead.mdl.vmdl` visual (`0.42f` scale, `SpawnMatchFlameVfx` non-shadow flickering light, cleaned up on switch/Hands/death/`!visible`). |
| `ZWeaponController.Camera.cs` | ~450 | Client/Shared | Recoil kick, ADS FOV scaling, weapon sway/suppression viewpunch, fake-camera integration, and `CaptureCameraSwitchBlend()` / decaying `_switchCamOffset` & `_switchCamFovDelta` across Hands, non-firearm, and firearm paths. |
| `ZWeaponController.Optics.cs` | 1,119 | Client/Shared | Picture-in-Picture (PiP) RenderTexture scopes (`shaders/zcity_rt_scope.shader`) and holographic reticle projection (`shaders/zcity_holo_lens.shader`), eye-box parallax, and zoom sensitivity (`hg_zoomsensitivity`). |
| `ZWeaponController.Combat.cs` | ~470 | Client/Shared | Client combat VFX, local shooter suppression for `OnFiredExactClientRpc` / `BroadcastShootVisualRpc`, client shells for `ZGrappleHookEntity` and `ZThrownMeleeProp` (pending throw fields, `IsSpearWeapon`, `_hasBounced`, `_embedPullback`, `maglite` bodygroup `0` for `tfa_nmrih/w_me_*`, synced bone lodging fields, `All` set, `UpdateLodgedTransform`). |
| `ZWeaponController.Combat.Host.cs` | ~2,189 | **Server-Only** | Melee swings, 2x backstab, blocking & 0.5s perfect parry, door breaching, hands combat, `ZGrappleHookEntity`, 2-phase melee throw (`StartMeleeThrow`, `TickPendingMeleeThrow`, `FlushPendingMeleeThrow`, `SpawnThrownMeleeFromPlayer` with `0.13s` release delay / `0.40s` total duration, `range_spear_throw` / `range_grenade` 3P gestures, `MeleeThrowHideWeapon`), and `ZThrownMeleeProp` with per-weapon `ThrownMeleeConfig` (aerodynamic tip-first spears aligned to velocity with `20f` embed pullback; axes/shards/brick/bottle/mug spinning forward around `+Y` `rot.Left`; sharp weapons >= `400 HU/s` lodge into `ZPlayer`/`ZCorpse`/`ZDoor`/props/world, skip 12s despawn while lodged, transfer to corpse on death, and deal `10f` pull-out slash damage in `TryPickup`). |

> [!WARNING]
> **Critical Ballistics Rule:** Never replace barrel-aligned `GetMuzzleTrace()` / `RefreshFirearmPoseForShot()` with `eye-aim`, and never accept unvalidated client muzzle vectors outside the server validation cone (`±8°` ADS / `±10°` hipfire, `±14 HU`). See [[context/pitfalls-and-decisions|Known Pitfalls & Architectural Decisions]].

---

## 2. `ZBallistics` & Analytical Lag Compensation v2 (Delta #28)
| File | Lines | Scope | Responsibility |
|---|---:|---|---|
| `ZBallistics.cs` | ~110 | Client/Shared | Public shared helpers (`SafeLookAt`, `GetSurfaceHardness`) and `ZPhysBullet : Component` client shell. |
| `ZBallistics.Host.cs` | ~2,440 | **Server-Only** | `ZBulletParams`, `Fire`, `TraceBulletRecursive` (material penetration, thickness attenuation, angle-based ricochets, organ hitbox tracing via `ZOrganHitboxes`), physical projectile stepping (`hg_phys_bullets` / `ZPhysBullet.StepPhysics` with 50 Hz historical catch-up substeps for `hg_phys_bullets 1`, crossbow, bow, and AGS-30), bullet crack/whiz audio budgeting, and **50 Hz Analytical Lag Compensation v2** (`RecordLagCompSample` called in `ZGameManager.Server_OnFixedUpdate`, 40-sample / 0.70s ring buffer covering standing/crouching/leaning players, bots, and `IsFaked` ragdolls, `ComputeRewindSeconds` using full `RTT + hg_lagcomp_interp` validated against `HostSimTime` and capped at `hg_lagcomp_max = 0.35s`, `BuildRewoundTargets`, `TryTraceLagCompTargets`, `ResolveRewoundPlayerHit`, scoped `TryGetActiveRewoundBone` / `TryGetActiveRewoundFacing` for all 28 organs and armor facing, and admin rewind ghost telemetry via `zcity_debug_ballistics 1`). |

---

## 3. `ZExplosives` & `ZWorldPickup`
| File | Lines | Scope | Responsibility |
|---|---:|---|---|
| `ZExplosives.cs` / `.Host.cs` | ~1,983 / ~3,200 | Split | `ZBallisticsAudioHub`, `ZLodgingUtil` / `ZLodgingServerUtil` (shared canonical ValveBiped bone matching, analytical headless fallback, `embedPullback` support for long weapons/spears, `pickup`+`ragdoll_pass` tag swap, `10f` pull-out slash damage), `ZBlastUtil.Detonate`, and **14 entity types**: `ZThrownGrenade` (smoke grenade uses `BoxCollider`, high friction/damping, floor-impact + exponential raycast floor damping, 2-layer `denseBillow` smoke emitter with floor collision and near `camFade`, `6s` delayed destroy after `IsSmoking = false`), `ZPlacedExplosive`, `ZRpgRocket`, `ZUnexplodedRocket`, `ZFireZone` (also burns nearby wooden `ZDoor`s and breakable `ZLootProp`s), `ZSmokeCloud` (`denseBillow` emitter), `ZCyanideCloud` (`BoxCollider`, high damping, water release pause, `76u` closest-point body check with head LOS retry, direct `ChemistResistance` HUD drain, stealthier leak sound/vapor), `ZBombEntity`, `ZThrownSpoon`, `ZMatchEntity` (centered `matchhead.mdl.vmdl` child mesh, `BoxCollider` `4.6x1.4x1.2` with floor settle damping, water extinguish, `ActiveMatches` registry capping non-shadow `SpawnMatchFlameVfx` lights to `MaxNearbyMatchLights = 2` within `200f`, periodic ignition of gas pools, explosive props, living players/ragdolls, corpses, wooden doors, `ZLootProp`s, and flammable surfaces), `ZDoorWedge`, `ZMotionDetector`, `ZBugbaitEntity`, `ZThrowableWeapon` (bone/corpse/door/world lodging, `TransferLodgedToCorpse`, `DetachAllLodgedFrom`, `TryPickup` pull-out slash). |
| `ZWorldPickup.cs` / `.Host.cs` | 693 / 188 | Split | Physical world item drops (weapons, ammo boxes, armor, medkits, loot), highlight/interaction prompts, server pickup validation and physics sleep/cleanup. |

- `weapon_hg_machete` `WorldModelExchange` alignment (`ZWeaponExactData.g.cs`): `ModelScale=0.92f`, `WeaponPos=(9.0f, 0f, 0.16f)`, `WeaponAng=(0f, -90f, -90f)`, `HoldType="melee"` (`"duel"` during shove), and `maglite` bodygroup forced to `0` across `tfa_nmrih/w_me_*` models.

## Related Notes
- [[context/pitfalls-and-decisions|Known Pitfalls & Architectural Decisions]]
- [[plans/backlog-and-open-issues|Backlog & Open Issues]]
- [[architecture/organism-and-medical|Organism, Hitboxes & Medical Simulation]]
