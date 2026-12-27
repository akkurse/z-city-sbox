---
title: GameLoop, Permissions & Gamemodes
type: architecture
updated: 2026-12-27
tags:
  - architecture
  - gameloop
  - gamemodes
  - permissions
---

# GameLoop, Permissions & Gamemodes

Back to [[INDEX|Project Documentation Index]] · [[architecture/overview|System Architecture Overview]].

Managed by the singleton `ZGameManager : Component, Component.INetworkListener` (`ZGameManager.Current`), split across:
- `Code/GameLoop/ZGameManager.cs` — synced state, admin/owner UI gating, `[Rpc.Broadcast]` visual/chat/sound dispatch, `[Rpc.Host]` stubs
- `Code/GameLoop/ZGameManager.Host.cs` — host round loop, admin/owner persistence, optional periodic broadcast, RTV/shop/spawn-editor handlers, chat router, lag-comp tick
- `Code/GameLoop/ZGameManager.Modes.Host.cs` — all 15 gamemode setups, role distribution, loadouts, victory conditions, wave logic

---

## 1. Self-Hosted Permissions Model
### Owner (SuperAdmin) & Admin Configuration
- **In-game P2P / Listen Server:** Whoever creates the lobby (`Networking.IsHost` / `Connection.Host`) is automatically SuperAdmin.
- **Dedicated Server:** Configure SuperAdmins via:
  - ConVar `zcity_owners` (comma/space/semicolon-separated SteamID64 list)
  - Persisted file `zcity/owners.json` (JSON array of SteamID64 numbers or strings)
  - Console/chat commands `zcity_owner <name|steamid64>` and `zcity_unowner <name|steamid64>`
  - Synced to clients via `[Sync(SyncFlags.FromHost)] SyncedOwnersJson`.
- **Client SteamID Resolution:** Always uses `GetEffectiveLocalSteamId()` (prefers `Sandbox.Utility.Steam.SteamId`, NOT `Connection.Local.SteamId`, because `Connection.Local` on dedicated clients reports the GameServer's SteamID).
- **Admin Permission Tiers:**
  - `IsSuperAdminCaller()` (host): `AdminToolsEnabled && (Caller == null || Caller == Host || IsOwnerAdmin(Caller))`. Can grant/revoke runtime owners (`zcity_owner`/`zcity_unowner`) and admins (`zcity_admin`/`zcity_unadmin`, persisted in `zcity/admins.json` and synced in `SyncedAdminsJson`).
  - `IsAdminCaller()` (host): SuperAdmin OR `IsGrantedAdmin(Caller)`. Gates all mode/map/bot/spawn-editor/give/armor/heal/god/role/time RPCs.
  - `IsAdminUiAllowed()` (client): Gates admin UI tabs (`MODES`, `MAPS`, `SERVER`), `ADMIN SPAWN ARSENAL`, noclip, 3D debug overlays (`DebugOrganHitboxes`, `DebugBallistics`), and `ThirdPerson`.
- **Optional Server Announcements:** `zcity_broadcast_msg` and `zcity_broadcast_interval` (minimum 30s; empty message disables broadcasts).
- **Lobby Privacy:** `zcity_privacy` (`public`, `friends`, or `private`).

---

## 2. Round State Machine (`ZRoundState`)
Synced via `[Sync(SyncFlags.FromHost)]`: `State`, `ModeId`, `NextModeId`, `HomicideSubMode`, `DefenseSubMode`, `TimeOfDay`, `AmbientTemperature`, `StateEndTime`, `RoundStartTime`, `AttackUnlockTime`, `BuyEndTime`, `BuyTimeRemaining`, `RoundCount`, `CStrikeRoundIndex`, `WaveNumber`, `ZoneCenter`, `ZoneRadius`. Clock-skew-safe helpers `GetSyncedServerNow()`, `BuySecondsRemaining`, and `IsBuyWindowOpen` prevent dedicated-server `Time.Now` drift.

Lifecycle:
1. **`Waiting`:** Waiting for players / native map boot (`BootFromBootstrapSceneAsync` / `BootHostWithNativeSceneAsync` with plain-DTO `MapTransitionHandoff` preserving mode/submode, RP name, outfit, karma, and spectator preference across `Game.ChangeSceneAsync`).
2. **`Preparing`:** Calls `BroadcastRoundTransitionRpc(clearNotify: true, clearIntro: true)` to wipe stale client notifications and stop lingering intro audio, spawns players/bots via `SetupModeRolesAndSpawn()`, delivers authoritative round-start intros via server helper `SendRoleIntro` → `ZPlayer.ShowRoleIntroRpc(role, sub, prof, words, mode, homicideSub, defenseSub, team, cstrikeRound)` (eliminating RPC vs `[Sync]` lag-by-1 races), opens TDM/CStrike buy window (`BuyEndTime`), optionally freezes players until `AttackUnlockTime`, and spawns map loot (only in loot-enabled modes).
3. **`Active`:** Live round ticking; checks mode-specific win conditions, reinforcement timers (Police / SWAT / Crisis SWAT), shrinking zone (`ZoneRadius`), Defense waves (`WaveNumber` / `NextWaveAt`), and lag-comp recording (`ZBallistics.RecordLagCompSample( Scene )` in `Server_OnUpdate()`).
4. **`RoundEnd`:** Calls `BroadcastRoundTransitionRpc(clearNotify: false, clearIntro: true)`, populates `WinnerTitle`, `WinnerSubtitle`, `RoundSummaryJson`, evaluates CStrike carryover (`CStrikeCarryover`) and karma/guilt/XP rewards.
5. **`MapVote` (RTV):** Active when `RtvActive == true` (`RtvOptionsJson`, `RtvVotesJson`, `RtvWinner`, `RtvVotersCount`, `RtvRequiredCount`), triggered by `!rtv` / `rtv` / `forcertv` or end-of-cycle voting.

---

## 3. Gamemodes (`15` Modes in `ZGameManager.Modes.Host.cs`)
| `ZGameModeId` | Setup Method | Summary |
|---|---|---|
| `Homicide` | `SetupHomicide` | Classic Z-City/Homigrad deduction with 9 `ZHomicideSubMode`s (`Standard`, `StateOfEmergency`, `WildWest`, `GunFreeZone`, `Hardcore`, `TraitorDuo`, `Fear`, `SuicideLunatic`, `SuperMario`), 6 `ZTraitorSubRole`s (`Standard`, `Assassin`, `Bomber`, `Chemist`, `Infiltrator`, `Stalker`), 10 `ZProfession`s, Gunman/Sheriff roles, timed Police/SWAT reinforcements, and Traitor Shop. |
| `HomicideFear` | `SetupHomicideFear` | Horror homicide variant featuring `ZFearStalker`. |
| `TDM` | `SetupTdm` | Team Deathmatch (Police vs Terrorist) with `$6500` standalone `ZBuyMenu` (`[B]` contextual / `[O]` backup + auto-open after intro, spawn Buy Zone `560u` radius, 13 categories, team-filtered realistic arsenal, tiered `$50–$150` compatible attachments, clock-skew-safe buy timer). |
| `CStrike` | `SetupCStrike` | Counter-Strike bomb defusal (`BombSiteA`/`B`, `ZBombEntity`, `ZBombKeypad`, round money & equipment carryover via `CStrikeCarryover`, standalone `ZBuyMenu` with spawn Buy Zone). |
| `DM` | `SetupDm` | Free-for-all Deathmatch (`DmLoadout` randomized loadouts). |
| `Riot` | `SetupRiot` | Rioters vs Law Enforcement (`RiotRioter` / `RiotLaw` spawns, shields, batons, less-lethal/lethal escalation). |
| `GangWars` | `SetupGangWars` | Bloodz vs Groove street warfare (`GangBloodz` / `GangGroove`). |
| `CrisisResponse` | `SetupCrisisResponse` | Suspects vs timed SWAT assault (`CrisisSwatSpawnAt`, `CrisisSuspect` / `CrisisSwat`). |
| `Defense` | `SetupDefense` | Wave survival with 3 `ZDefenseSubMode`s (`Standard`, `Extended`, `Zombie`), `CommanderPoints`, and escalating AI waves. |
| `HL2DM` | `SetupHl2dm` | Half-Life 2 Rebels vs Combine (`Hl2Rebel` / `Hl2Combine`, Metrocop/Gordon classes). |
| `Pathowogen` | `SetupPathowogen` | Contagion/infection mode (`FurryInfected`, `Assimilated`, `ZBloodType.CNeg`). |
| `Superfighters` | `SetupSuperfighters` | High-mobility brawler/gunplay mode (`Superfighter` organism flag). |
| `ScugArena` | `SetupScugArena` | Slugcat arena combat (`Slugcat` role/class, `SlugcatVariant`). |
| `Coop` | `SetupCoop` | Cooperative PvE (`CoopPlayer` vs `CoopEnemy`). |
| `Sandbox` | `SetupSandbox` | Freeplay mode where admins can spawn items freely (`canFree = ModeId == Sandbox && IsAdminCaller()`). |

---

## 4. Chat Router & Economy
- **Chat Channels (`ZChatChannel`):** `Local` (proximity distance obfuscation + medical speech corruption when jaw/lungs/pain/unconscious), `Global`, `Dead`, `Radio` (walkie-talkie channel), `Traitor`, `Team`, and `System`.
- **Chat Commands:** Handles `!rtv`, `!forcertv`, admin `!map <id|ident|URL>`, `/kill`, `/suicide`, and role-gated commands server-side. Console commands `changelevel` and `zcity_map` route through `RequestLoadMapRpc` for admins and dedicated server consoles.
- **Shop / Economy:** Authoritative purchase RPCs (`RequestBuyShopItemRpc`, `RequestBuyAttachmentRpc`) validate balance, buy timer (`BuyEndTime`), server-authoritative spawn Buy Zone (`ZPlayer.IsInBuyZone`, `BuyZoneRadius = 560f` around `RoundSpawnPosition`), `ZShopEntry.TeamFilter`, attachment compatibility (`ZInventory.IsAttachmentCompatible`), tiered attachment pricing (`ZShopDatabase.GetAttachmentPrice`: `$50/$100/$150`), and Traitor status before calling `ZInventory` / `ZArmorManager` server methods.

## Related Notes
- [[architecture/world-and-maps|World, Maps, Spawns & Blood System]]
- [[architecture/player-ragdoll-bots|Player, Conscious Ragdoll & AI Bots]]
- [[architecture/ui-and-assets|UI Panels, Theme, Assets & Tooling]]
