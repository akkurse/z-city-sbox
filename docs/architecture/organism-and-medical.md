---
title: Organism, Hitboxes & Medical Simulation
type: architecture
updated: 2026-12-25
tags:
  - architecture
  - organism
  - medical
  - forensics
---

# Organism, Hitboxes & Medical Simulation

Back to [[INDEX|Project Memory Index]] · [[architecture/overview|System Architecture Overview]].

Z-City's signature realism layer simulates every living player and bot's anatomy at 10 Hz (`TickInterval = 0.1f`) strictly on the server, syncing vitals and wound counters to clients for HUD feedback, audio cues, post-processing, and medical inspection.

---

## 1. Files & Split (`Code/Organism/`, 8 files)
| File | Lines | Scope | Purpose |
|---|---:|---|---|
| `ZOrganism.cs` | 522 | Client/Shared | All `[Sync(SyncFlags.FromHost)]` physiological properties, constants (`BrainDeathScale = 4.0f`, `BrainDeathThreshold = 2.8f`, `BrainMax = 4.0f`, `FakeSpine1/2/3`), local heartbeat/tinnitus/audio VFX, client-safe helper queries. |
| `ZOrganism.Host.cs` | ~2,010 | **Server-Only** | `ZWound`, `ZDamageRequest`, `ResetOrganism`, `SimulateTick`, blood/O2/CO/heart/brain/pain/shock/temperature/adrenaline/poison/hunger loops, `ScheduleFatalFallDeath` (10s delayed agonal fatal-fall countdown protecting against premature fall-physiology death while allowing external finisher kills), `KillOrganism`, `CanFakeUp`, `GetDoctorReport`. |
| `ZOrganism.Damage.Host.cs` | 1,274 | **Server-Only** | Translates `ZDamageRequest` + hitgroup + penetrated organs into wounds, arterial severing, organ damage, bone fractures, dislocations, amputations, concussions, and forced fake/unconsciousness. |
| `ZOrganism.Medical.Host.cs` | 610 | **Server-Only** | `ApplyMedicalItem` and treatment mechanics (bandages, hemostatics, tourniquets, morphine/painkillers, adrenaline/epinephrine, naloxone, mannitol, thiamine, blood bags + blood-type compatibility, needle decompression, defibrillator, CPR, dislocation reduction). |
| `ZOrganHitboxes.cs` | 229 | Client/Shared | `ZHostDebugOverlay : Component` & `BulletTraceEntry` for admin-only 3D organ/ballistic debug visualization (`zcity_debug_organs` / `zcity_debug_ballistics`). |
| `ZOrganHitboxes.Host.cs` | 489 | **Server-Only** | `ZOrganHitboxes` (`ZOrganBoxDef` anatomical volumes attached to skeleton bones) and `TraceAnatomicalOrgans` ray-OBB intersection. |
| `ZCorpse.cs` | 1,461 | Client/Shared | `ZCorpse : Component, IDamageable`, `ZCorpseBoneStageSystem`, `ZCorpseImpactRelay`, `ZLootItem`, `CorpseArmorProp` — networked ragdoll corpse rendering, dropped armor props, and loot UI hooks. |
| `ZCorpse.Host.cs` | 543 | **Server-Only** | `SpawnFromPlayer`, `SpawnDecoyCorpse`, post-mortem spasms/damage, looting transfers, and `GetForensicText` (cause of death, wound breakdown, time/weapon clues). |

---

## 2. Simulated Physiological Subsystems
- **Blood & Circulation:**
  - `Blood` (default `5000` mL), `BleedRate`, `InternalBleed`, `InternalBleedHeal`, `WoundCount`, `ArterialCount`.
  - Five major arteries: `ArteriaNeck`, `RArmArtery`, `LArmArtery`, `RLegArtery`, `LLegArtery`.
  - `ZBloodType` (`ONeg`..`ABPos`, plus Pathowogen `CNeg`) with `HemotransfusionShock` on incompatible transfusions.
  - `Heart`, `HeartStop`, `Pulse` (default `70`), `Heartbeat`, `CantCheckPulse`, `PulseCheckedById`/`PulseCheckUntil`.
- **Respiration & Airways:**
  - `LungLDamage`, `LungRDamage`, `LungLPuncture`, `LungRPuncture`, `Trachea`, `Pneumothorax`, `Needle` (decompression), `LungsFunction`.
  - `O2` (`30f`), `O2Range`, `O2Regen`, `CO` (smoke/poison), `HoldingBreath`, `VomitInThroat`, `MaskVomited`.
- **Neurology & Consciousness:**
  - `Brain` (`BrainNorm = Brain / BrainMax`, lethal at `0.70`), `Consciousness`, `Otrub` (unconscious), `Disorientation` (clamped `[0, 10]`), `Posturing`, `FencingUntil`. Hypoxia brain damage scales by `BrainDeathScale` (`4.0f`, matching ~110–130s `sv_lungs.lua` lethality instead of 4x slower), and passive non-Mannitol brain healing is gated on `k >= 0.25f && o2 >= 4f`.
  - Potassium cyanide (`PoisonKcnStart`) plays vocal moan audio (`FemalePains` / `ZGModAssets.MalePains`) when conscious (`!Otrub`) alongside the bitter-almond notification; HCN gas (`ZCyanideCloud`) drains `ChemistResistance` directly so the Chemist HUD bar stays synchronized.
  - `ZCorpse.TryGetLiveBoneWorld` is `public`, `ZCorpse.OnUpdate` refreshes lodged weapons every frame (`UpdateAllLodgedFor`), and `ZCorpse.Host.cs` transfers weapons lodged in dying players onto the spawned corpse (`TransferLodgedToCorpse`).
  - `Skull`, `BandagedSkull`, `Jaw`, `Spine1/2/3` (thresholds `FakeSpine1 = 1.0`, `FakeSpine2 = 1.0`, `FakeSpine3 = 0.5`), `NeckBroken`, `CanMove`, `CanMoveHead`, `Incapacitated`, `Critical`, `NeedFakeFlag`.
- **Skeleton & Limbs:**
  - `Chest`, `Pelvis`, `Stomach`, `Intestines`, `Liver`, `LLeg`, `RLeg`, `LArm`, `RArm`.
  - Dislocations (`LLeg/RLeg/LArm/RArm/JawDislocation`, fixable via `hg_fixdislocation`) and Amputations (`LLeg/RLeg/LArm/RArm/HeadAmputated`).
- **Pain, Shock & Pharmacology:**
  - `Pain`, `AvgPain`, `PainAdd`, `Shock`, `Analgesia`, `Naloxone`, `Immobilization`, `Tranquilizer`, `Adrenaline`, `Noradrenaline`, `Berserk`, `Mannitol`, `Thiamine`, `ChemistResistance`.
  - Timed statuses (with clock-skew-safe `*Remaining` synced floats): `StunUntil`, `LightStunUntil`, `TaseredUntil` / `TaserRemaining`, `TinnitusUntil` / `TinnitusRemaining`, `FlashBlindUntil` / `FlashBlindRemaining`, `BurnUntil` / `BurnRemaining`, `VomitingUntil` / `VomitRemaining`.
- **Stamina & Environment:**
  - `Stamina` (`180f`), `StaminaRegen`, `Temperature` (`36.7°C`, affected by `AmbientTemperature` when `hg_temperaturesystem = 1`), `Satiety` / `Hungry` (`hg_hungersystem`), `Fear`, `Assimilated` / `FurryInfected`.
- **Wound Counters (for Forensics & Doctor Reports):**
  - `BulletWounds`, `StabWounds`, `SlashWounds`, `Bruises`, `Burns`, `ExplosionWounds`.

---

## 3. Anatomical Hitboxes (`ZOrganType` — 28 Organs)
`ZOrganHitboxes.Host.cs` maps 28 distinct `ZOrganType` volumes (`Skull`, `Jaw`, `Brain`, `Spine1..3`, `Chest`, `Pelvis`, `Heart`, `LungsL/R`, `Trachea`, `Liver`, `Stomach`, `Intestines`, `Arteria`, `L/RArmArtery`, `L/RLegArtery`, `L/RArmUp/Down`, `L/RLegUp/Down`) to live ValveBiped bone transforms. During `ZBallistics.Host.cs` penetration traces, rays intersect these OBBs to deliver multi-organ through-and-through trauma.

## Related Notes
- [[architecture/player-ragdoll-bots|Player, Conscious Ragdoll & AI Bots]]
- [[architecture/weapons-and-ballistics|Weapons, Optics, Ballistics & Explosives]]
- [[architecture/world-and-maps|World, Maps, Spawns & Blood System]]
