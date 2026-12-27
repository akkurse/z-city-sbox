---
title: Z-City Project Memory Index
type: index
project: akurse/z-city-sbox
engine: s&box (ApiVersion 40, .NET 11)
current_delta: 45
updated: 2026-12-27
tags:
  - index
  - moc
  - z-city
  - open-source
---

# Z-City (s&box) — Project Documentation Index

This `docs/` directory is the **engineering documentation vault** for **Z-City (s&box)** (`akkurse/z-city-sbox`), an open-source (GNU AGPL v3.0) standalone **s&box** port of Homigrad / Z-City realism.

> [!NOTE]
> Z-City uses a unified client + host build (`*.Host.cs`, `LaunchMode: default`, `IncludeSourceFiles: true`) so anyone can host P2P / listen servers directly inside s&box or run self-hosted dedicated servers freely with `sbox-server`.

---

## Context (`context/`)
Project identity, development conventions, build & publishing pipeline, and architectural lessons learned.

- [[context/project-overview|Project Overview]] — Identity, codebase metrics, repository layout, self-hosting environment, and license.
- [[context/critical-rules|Engineering Rules & Invariants]] — Unified client/host authority rules, self-hosting invariants, PowerShell UTF-8 safety, GPU/Vulkan safety, and s&box API invariants.
- [[context/build-and-publish|Build, Verification & Publishing]] — `sbox-cli` editor daemon workflow, dual-target build checks (`SANDBOX` + `SANDBOX;SERVER`), and Steam Workshop publishing.
- [[context/pitfalls-and-decisions|Known Pitfalls & Architectural Decisions]] — Lessons from Delta #13–#45 (hipfire muzzle trace, SDR latency & lag comp v2, dedicated server SteamID handling, `MapStartupScene = ""` VPK loop invariant, resource stripping, and `[Sync]` deadband fixes).

---

## Architecture (`architecture/`)
Code-verified documentation of every Z-City subsystem.

- [[architecture/overview|System Architecture Overview]] — Unified compilation model, networking & RPC conventions, complete 25-file `*.Host.cs` map, scenes, and `ProjectSettings/`.
- [[architecture/core-and-data|Core Systems & Data Layer]] — `ZGModContent`, `ZAnimClip` / `.zanim` bank, `ZAudioDsp`, `ZDynamicMusic`, `ZConVars` & `ConCmd`s, `ZEnums`, and all weapon/ammo/armor/shop/class/loot databases.
- [[architecture/gameloop-and-modes|GameLoop, Permissions & Gamemodes]] — `ZGameManager`, configurable SuperAdmin/Admin permissions (`zcity_owners`, `zcity/owners.json`), round state machine, all 15 gamemodes, TDM/CS economy, RTV, and chat routing.
- [[architecture/organism-and-medical|Organism, Hitboxes & Medical Simulation]] — `ZOrganism`, `ZOrganHitboxes` (28 organ types), `ZCorpse`, anatomical trauma, physiology, medical items, and forensics.
- [[architecture/player-ragdoll-bots|Player, Conscious Ragdoll & AI Bots]] — `ZPlayer`, 360° 6-DOF fake camera, movement, `ZFakeRagdoll`, `ZValveBipedRetarget` (TPIK), `ZInventory`, `ZArmorManager`, `ZPlayerData`, `ZBotController`, `ZSpectator`, `ZPlayerVoice`.
- [[architecture/weapons-and-ballistics|Weapons, Optics, Ballistics & Explosives]] — `ZWeaponController` (1P/3P TPIK, client shot prediction), PiP/holo optics shaders, `ZBallistics` (penetration, ricochet, lag-comp rewind), `ZExplosives`, and `ZWorldPickup`.
- [[architecture/world-and-maps|World, Maps, Spawns & Blood System]] — `ZMapLoader` (native `Game.ChangeSceneAsync`, `SystemScene`, `MapStartupScene = ""` VPK loader, `WaterBody`/`WaterVolume` support), `ZCustomSpawnStore`, `ZDoor`, `ZBloodSystem`, and `ZFearStalker`.
- [[architecture/ui-and-assets|UI Panels, Theme, Assets & Tooling]] — 9 Razor HUD/menu panels (incl. `ZLootMenu`), `ZTheme.scss`, `Assets/` & `zcity_pack/` GitHub Release layout, `z_city.sbproj` resource rules, `Input.config`, and `Tools/`.

---

## Plans (`plans/`)
Scoped task plans and backlog history.

- [[plans/README|Plans Workflow]] — How to structure engineering plans.
- [[plans/backlog-and-open-issues|Backlog & Resolved Issues]] — Resolved dedicated-server lag-comp v2 and `DefaultMap` sync items.

---

## Daily Changes (`daily-changes/`)
Chronological engineering log of completed tasks, builds, and deltas.

- [[daily-changes/README|Daily Changes Convention]] — Format and rules for daily change logs.
- [[daily-changes/2026-12-27|2026-12-27 — Delta #44–#45: Matches, Machete, Melee Throw & Open-Source Self-Host Release]] — Matches rework, machete alignment, 2-phase melee throw physics/animations, and **Delta #45** open-source release (unified `*.Host.cs`, `LaunchMode: default`, `IncludeSourceFiles: true`, self-hosted owners/broadcast/privacy ConVars, GitHub Releases asset pack).
- [[daily-changes/2026-12-26|2026-12-26 — Lootable Props & ZFrame Loot Menu]] — 45 lootable physics props, `ZLootProp` / `ZLootPropCatalog`, and standalone `ZLootMenu.razor`.
- [[daily-changes/2026-12-25|2026-12-25 — Delta #41–#43: Q-Menu, Keybinds, Smoke/Lodging/Cyanide/SWEP, Medicine/Hands/Grenade & Smart AI Bots]] — Authentic Q-menu, `ZKeybinds`, `[M] → BINDS`, medicine/hands/grenade fixes, and AI bot ranged combat improvements.
- [[daily-changes/2026-12-23|2026-12-23 — Vault Bootstrap & Delta #28–#35]] — Lag Comp v2, native `Game.ChangeSceneAsync` map switching, `MapStartupScene = ""`, Steam boot wait, mode intros/TAB privacy, fall curve rework, chat separation, and 10s delayed agonal death.
