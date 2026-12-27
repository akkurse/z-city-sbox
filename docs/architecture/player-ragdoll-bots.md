---
title: Player, Conscious Ragdoll & AI Bots
type: architecture
updated: 2026-12-25
tags:
  - architecture
  - player
  - ragdoll
  - bots
  - camera
---

# Player, Conscious Ragdoll & AI Bots

Back to [[INDEX|Project Memory Index]] · [[architecture/overview|System Architecture Overview]].

Both human players and AI bots share the exact same `ZPlayer` entity hierarchy (`Code/Player/`, 18 files).

---

## 1. `ZPlayer` Core, Movement & Camera
| File | Lines | Scope | Responsibility |
|---|---:|---|---|
| `ZPlayer.cs` | 3,017 | Client/Shared | Master player entity (`ZPlayer.Local`, scene-scoped `ZPlayer.All`), all `[Sync(SyncFlags.FromHost)]` state (appearance, outfit, role/team, bandage/tourniquet masks, `SyncedEyeAngles`, `LeanAmount`, `IsAiming` + `EffectiveAiming`, `WeaponPosture`, `IsRestingBipod`), compact unified client→host input packet (`SyncedInputBitsNet`, `SyncedMoveInputNet`, `SyncedVelocityNet`, `ForceInputFlush()`), `[Rpc.Host]` stubs, appearance/clothing assembly, `ZPoisonedProp`. |
| `ZPlayer.Host.cs` | 1,416 | **Server-Only** | `Spawn`, `ApplyClass`, `HandleDeath`, `OnDamage`, all player `[Rpc.Host]` implementations, leg kick (`hg_kick`), corpse/world looting, suicide/kill handling. |
| `ZPlayer.Camera.cs` | 2,422 | Client/Shared | `ZCameraView`, `ScreenShakeItem`, 1P eye-bone camera with headbob/suppression/pain/drunk/concussion/recoil shake, **360° 6-DOF quaternion camera in fake** (`_fakeCamRot`, `LocalEyeRotation`, `ZCameraView.RotationOverride` without `±85°` pitch clamp), GoPro (`hg_gopro`), CoolCamera (`hg_coolcamera`), RealismCam (`hg_realismcam`), admin-only `ThirdPerson`, focus zoom (`hg_zoom`). |
| `ZPlayer.Movement.cs` | 1,130 | Client/Shared | Movement controller integration (`PlayerController`, `MoveModeSwim`), leaning (`Q`/`Z`), crouching, sprinting, slow walk, stamina speed curves (`hg_movement_*`), inertia (`hg_inertiaenabled`), bipod resting. |
| `ZPlayer.Movement.Host.cs` | ~445 | **Server-Only** | Admin noclip (`P`/`F2`/`noclip`), graduated fall damage curve (`hg_fall_safe_speed = 500`, `hg_falldamage_mul = 1.0`, `Slugcat`/`Gordon`/`SuperMario` tolerances, synced landing audio, 3x fatal speed threshold `2940 HU/s` with 10s delayed agonal death via `ScheduleFatalFallDeath`, `6000 HU/s` landing speed cap), high-speed wall collision trauma, goomba stomp, jump stamina cost, breath-hold server effects. |

### Unified Input Packet Pattern
Instead of spamming 10+ owner-synced properties or per-system RPCs, `ZPlayer.cs` packs button bits (`NetInputButtons`), movement vector, velocity, eye angles, lean, look X/Y, and locomotion flags into a single throttled client→host packet, with `ForceInputFlush()` triggered immediately on fire clicks so the server receives exact click-time aim.

---

## 2. Conscious Ragdoll ("Fake") & ValveBiped Retargeting
| File | Lines | Scope | Responsibility |
|---|---:|---|---|
| `ZFakeRagdoll.cs` | 1,634 | Client/Shared | `ZFakeRagdoll`, `ZFakeRagdollBoneStageSystem`, `ZFakeRagdollImpactRelay`, `RestraintConstraint`, `ZRagdollBridge : IDamageable` — visual ragdoll synchronization, bone staging, client-side IK/pose interpolation, 360° fake camera awareness. |
| `ZFakeRagdoll.Host.cs` | 2,936 | **Server-Only** | Voluntary (`H` / `fake`) and involuntary (stun/pain/spine/knockdown) ragdoll transitions (`EnterFake` / `TryExitFake`), `TickConsciousControl` (crawling, head lifting, left/right hand grabbing & pulling), restraints (handcuffs, duct tape, nails), collision impact trauma (`ApplyRagdollImpact`, `ZRagdollBridge.OnDamage`). |
| `ZValveBipedRetarget.cs` | 3,150 | Client/Shared | `BonePair`, `BoneLayer`, `BoneMergeLayout`, `HoldTypeSeqSet` — full True First-Person / Third-Person Inverse Kinematics (TPIK), ValveBiped bone retargeting between GMod/Citizen rigs, procedural weapon grip/elbow IK, finger poses (`ZFingerPoses`), and bone-merged clothing/armor alignment. |

---

### Camera and body alignment in fake
- The mouse integrates local rotations into `_fakeCamRot`. `FakeEyeAngles` preserves small tilts and roll near a vertical view for the existing input and shot packets. Both server paths accept ±90° in fake and keep ±89° while standing. CoolCamera presentation stays separate from the fake pose target.
- Free look remains available without E. Holding E or aiming requests physical alignment. On the floor, `GroundedFacing` keeps the look direction and mirrors inverted bank to avoid driving the head through the floor. A shared intermediate target keeps the neck and hips turning the same way near 180°. `AssistGroundTurn` adds bounded horizontal impulses around the combined mass center, skipping grips, restraints, ducking, fast motion and impaired spine control.
- During free A/D rolls, the camera follows measured twist about the spine. The pelvis rolls about that same axis. Q/Z and A/D during active alignment retain manual lean control. Rapid vertical flips can still outpace the physical body.

## 3. Inventory, Armor, Persistence, Voice, Spectator & AI Bots
| File | Lines | Scope | Responsibility |
|---|---:|---|---|
| `ZInventory.cs` / `.Host.cs` | 629 / 776 | Split | `ZWeaponItem` & `ZInventory` — multi-slot inventory (Slots 1–0), per-weapon clip/chamber/attachment/firemode/laser state, reserve ammo pools, server-authoritative add/remove/drop/switch/attachment management. |
| `ZArmorManager.cs` / `.Host.cs` | 105 / 374 | Split | `ZEquippedArmor` & `ZArmorManager` — 6 armor slots (`Head`, `Face`, `Eyes`, `Ears`, `Torso`, `Backpack`), NVG/gas-mask toggles, visual armor props, server ballistic & blunt damage absorption/durability. |
| `ZPlayerData.cs` / `.Host.cs` | 275 / 66 | Split | Per-player persistent match record (`ZPlayerData.Local`, `ZPlayerData.All()`), `SteamId`, `DisplayName`, `RpName`, `IsBot`, `ActivePlayer`, role/team, balance (`$` / Traitor points), kills/deaths, guilt/karma (`ZKarmaSaveData`), XP, `ClampVitals`. |
| `ZBotController.cs` / `.Host.cs` | 20 / ~3,445 | Split | Client file is a 20-line component shell. Server file implements a de-overlapped living FSM (`ZBotState`: `Idle`, `Patrol`, `Loot`, `Investigate`, `Chase`, `Combat`, `Flee`, `Heal`, `Ambush`, `PlantBomb`, `DefuseBomb`) split into Social/Stealth (`Waiting`, `Homicide`, `HomicideFear`, `Pathowogen`, `Sandbox`: `Idle` pauses & head-only social glances) vs Action/Arena (`DM`, `TDM`, `CStrike`, `HL2DM`, `GangWars`, `Riot`, `CrisisResponse`, `Defense`, `Superfighters`, `ScugArena`, `Coop`: no `Idle` pauses + imprecise `200–350 HU` enemy-area sweep after `4.5s` without contact). Priority order guarantees DM shrinking-zone escape beats `Flee`/`Chase`/`Investigate`, persistent `_fleeUntil` prevents `0.25s` flee resets, `NotifyPlayerDied` ignores lawful Police/Sheriff kills, Homicide Traitor stealth (`0–45s`) aligns `FindBestEnemy` with `TryTraitorAmbush`, and `ZBombEntity.Server_OnUpdate` tracks `_botCarrier` even during combat interruptions. Ranged combat uses weapon-aware sight/fire caps (`Sniper: 2800 HU`, `Rifle/Carbine/LMG: 2400 HU`, `SMG/Pistol: 1650–2000 HU`, `Shotgun: 950/1750 HU`, provoked `3000 HU`), inverse-distance angular sway so `aligned` stays reachable at long range, persistent `_lastCombatEnemy` memory with `0.85s` ADS angle-hold grace in `Chase`, `1.6s` `_combatClosing`/`_nextWeaponSwitchAt` hysteresis, melee closing hysteresis (`125/88 HU`), immediate `NetInputRun`/`IsSprintingInput` clearing before firing, `1400 HU` unarmed Innocent flee threshold, and one-shot opening enemy-spawn pushes (`TryPickEnemySpawnTarget`) before first sighting in DM/TDM/team-arena modes. Dynamic backfill (`zb_auto_bots = 6`, `zb_bot_sleep_empty = true`) pauses in `MapVote` and `Sandbox`; `AutoBuyBotLoadout` buys primary/secondary, replaces `<55%` armor, tops up reserve ammo (incl. carried-over CStrike guns), mounts up to 2 compatible attachments (keeping `$200` buffer), and buys medkit/painkillers instead of unused grenades. |
| `ZSpectator.cs` | 687 | Client/Shared | Dead/spectator camera cycling (`FreeCam`, `Chase`, `FirstPerson` via `X`), target switching, spectated player HUD readout. |
| `ZPlayerVoice.cs` | 765 | Client/Shared | `ZProximityVoice : Voice`, `ZPlayerVoice`, `ZVoiceMute` (`ZVoiceMuteSaveData`) — 3D spatial proximity voice, whisper (`Alt`), walkie-talkie radio relay (`N`), dead-player voice isolation, and client mute list persistence. |

## Related Notes
- [[architecture/organism-and-medical|Organism, Hitboxes & Medical Simulation]]
- [[architecture/weapons-and-ballistics|Weapons, Optics, Ballistics & Explosives]]
- [[architecture/gameloop-and-modes|GameLoop, Auth & Gamemodes]]
