---
title: Core Systems & Data Layer
type: architecture
updated: 2026-12-23
tags:
  - architecture
  - core
  - data
  - assets
---

# Core Systems & Data Layer

Back to [[INDEX|Project Memory Index]] · [[architecture/overview|System Architecture Overview]].

---

## 1. Core Systems (`Code/Core/`, 11 files)

| File | Lines | Key Types & Purpose |
|---|---:|---|
| `ZGModContent.cs` | 2,649 | Asset index & loader. Calls `IndexBundledPack()` on `Assets/zcity_pack/` first (`<0.1s`, indexing `.vmdl_c`, `.vmat_c`, `.vsnd_c`, `.vtex_c`, `.png` without scanning external GMod). Supports fallback `mount://gmod/` prefixes (`gmod`, `hl2`, `css` mounts) and core sound precaching. |
| `ZAnimClip.cs` | 878 | Custom binary animation bank parser & playback (`ZAnimBank`, `Track`, `Sequence`, `ZAnimPlayer`) driving the 90 bundled `.zanim` clips in `Assets/zanim/`. |
| `ZAnimStageSystem.cs` | 70 | `GameObjectSystem<ZAnimStageSystem>` coordinating animation update staging across scene objects. |
| `ZAudioDsp.cs` | 696 | `GameObjectSystem<ZAudioDsp>` handling acoustic DSP effects (tinnitus, muffled/underwater/unconscious audio, indoor/outdoor gunshot attenuation, suppressor/distant crack audio). |
| `ZDynamicMusic.cs` | 379 | `ZDynamicMusic : Component` + `TrackLayer` dynamic layered soundtrack reacting to combat/tension/round states (`hg_dmusic`, `hg_music_volume`, `hg_sandboxmusic`). |
| `ZMath.cs` | 665 | Vector/angle/spring/interpolation math utilities tailored for Homigrad-style weapon sway, recoil, and ragdoll physics. |
| `ZConVars.cs` | ~446 | All `hg_*`, `zb_*`, `zcity_*`, `homicide_*` replicated/saved ConVars (including `hg_lagcomp_max = 0.35s`, `hg_lagcomp_interp = 0.08s`, `hg_falldamage_mul = 1.0`, and `hg_fall_safe_speed = 500`) plus all client/admin `ConCmd`s (`fake`, `force_fake`, `drop`, `noclip`, `spawns`, `zcity_mode`, `zcity_submode`, `zcity_restart`, `zcity_addbot`, `zcity_kickbots`, `zcity_give`, `zcity_armor`, `zcity_heal`, `zcity_god`, `zcity_admin`, `zcity_unadmin`, `zcity_debug_organs`, `zcity_debug_ballistics`, `rtv`, `forcertv`, etc.). |
| `ZEnums.cs` | 328 | Shared enums: `ZDamageType` (flags, 18 bits), `ZHitGroup` (10), `ZOrganType` (29 incl. `None`), `ZArmorSlot` (6), `ZBloodType` (9 incl. `CNeg`), `ZWeaponCategory` (17), `ZFireMode` (4), `ZRoundState` (5), `ZGameModeId` (15), `ZHomicideSubMode` (9), `ZDefenseSubMode` (3), `ZRole` (26), `ZTraitorSubRole` (6), `ZProfession` (10), `ZTeam` (13), `ZPlayerClassId` (17), `ZSpawnKind` (24), `ZSpectatorMode` (3), `ZTimeOfDay` (5), `ZNotifyTone` (6), `ZChatChannel` (7), `ZDislocationPart` (3), `ZBotState` (11). |
| `ZNotify.cs` | ~255 | `ZNotifyEntry`, `ZChatEntry`, `ZNotify` — strictly separated character inner-thought typewriter feed (`PushLocal` / `ZPlayer.Notify`, alive & conscious only, no auto-duplication to chat) and color-coded 100-line chat buffer (`PushChatLocal` / `PushSystemChatLocal` / `ZPlayer.ChatNotice`, with `ChatCooldowns` deduplication) consumed by `ZHud.razor` and `ZChat.razor`. |
| `ZModels.cs` | 168 | `ZModels`, `ZSounds` — centralized canonical model/sound path constants and fallbacks. |
| `ZBoneUtil.cs` | 89 | ValveBiped / Citizen skeleton bone lookup and transform helpers. |

---

## 2. Data Layer (`Code/Data/`, 13 files)

| File | Lines | Scope | Key Types & Verified Counts |
|---|---:|---|---|
| `ZWeaponDatabase.cs` | 264 | Shared | `ZWeaponDef`, `ZWeaponDatabase` — **183** weapon definitions across all 17 `ZWeaponCategory` types (firearms, melee, medicine, consumables, grenades, explosives, tools, traitor gear). |
| `ZWeaponExactData.g.cs` | 449 | Shared (Generated) | `ZWeaponExact`, `ZAttSlotSpec`, `ZWeaponExactData` — **188** exact weapon metric records (muzzle offsets, sight alignment, attachment mount slots, recoil/ergonomics ported from Lua). |
| `ZAmmoDatabase.cs` | 146 | Shared | `ZAmmoDef`, `ZAmmoDatabase` — **77** ammunition/caliber definitions (damage, penetration, pellet count, velocity, recoil, tracer/special flags). |
| `ZShellExactData.g.cs` | 46 | Shared (Generated) | `ZShellSpec`, `ZShellExactData` — brass/shell casing ejection specs per caliber. |
| `ZAttachmentExactData.g.cs` | 141 | Shared (Generated) | `ZAttachmentExact`, `ZAttachmentExactData` — **66** exact attachment offset/reticle/optics definitions (sights, holos, scopes, suppressors, grips, lasers). |
| `ZFingerPoses.g.cs` | 140 | Shared (Generated) | `ZFingerPoses` — procedural ValveBiped finger pose vectors for weapon grips. |
| `ZArmorDatabase.cs` | 111 | Shared | `ZArmorDef`, `ZArmorDatabase` — **32** armor definitions across 6 `ZArmorSlot`s (`Head`, `Face`, `Eyes`, `Ears`, `Torso`, `Backpack`), including ballistic vests (IIIA/III/IV), helmets, ballistic masks, NVGs, gas masks, and backpacks. |
| `ZShopDatabase.cs` | ~370 | Shared | `ZShopEntry`, `ZShopDatabase` — **244** total entries (**232** TDM/CStrike + **12** Traitor) across all 13 `sh_tdm.lua` priority categories (`Pistols`, `Carbines`, `Assault`, `Submachine`, `Special`, `Shotguns`, `Heavy`, `Marksman/Sniper`, `Equipment`, `Melee`, `Medical`, `Explosive`, `Ammo`), full realistic GitHub Z-City arsenal (83 firearms, 28 melee, 14 meds, 12 explosives, 31 armors/tools, 64 ammo packs with 0 missing firearm calibers; excludes RPG/AGS-30/Kord/PTRD/HL2/meme items), extended T vs CT `TeamFilter`, dynamic compatible attachment resolver `GetAttachmentsForWeapon` (4–8 per firearm via `ZInventory.IsAttachmentCompatible`), and tiered `GetAttachmentPrice` (`$50/$100/$150`). |
| `ZAppearanceDatabase.cs` | 168 | Shared | `ZOutfitPreset`, `ZAppearanceSaveData`, `ZExperienceSaveData`, `ZAppearanceDatabase` — civilian/role outfits, citizen model keys, jackets/pants/boots, facemaps, gloves, accessories, and local client persistence. |
| `ZGModAssets.cs` | 449 | Shared | `ZGModWeaponAsset`, `ZGModArmorAsset`, `ZGModAssets` — maps weapon and armor IDs to bundled `zcity_pack` / GMod model paths, grip overrides, and animations. |
| `ZGModCatalog.cs` | 281 | Shared | `ZAccessoryDef`, `ZAttachmentDef`, `ZGModCatalog` — catalogs cosmetic hats/face/body accessories and weapon attachments. |
| `ZClassDatabase.cs` | 46 | Shared | `ZPlayerClassDef`, `ZClassDatabase` — **18** class definitions matching `ZPlayerClassId` (health/stamina/model/outfit profiles). |
| `ZClassDatabase.Host.cs` | 439 | **Server-Only** | `ZLootTables` — original Z-City weighted loot tables (weapons, ammo, medicine, armor, food, explosives) with sparse ground density and 0 ground loot in non-loot gamemodes. **Never reference `ZLootTables` in client files!** |

## Related Notes
- [[architecture/weapons-and-ballistics|Weapons, Optics, Ballistics & Explosives]]
- [[architecture/ui-and-assets|UI Panels, Theme, Assets & Tooling]]
- [[context/critical-rules|Critical Rules & Invariants]]
