---
title: Known Pitfalls & Architectural Decisions
type: context
updated: 2026-12-23
tags:
  - context
  - pitfalls
  - decisions
  - lessons-learned
---

# Known Pitfalls & Architectural Decisions

Back to [[INDEX|Project Memory Index]]. Review these lessons before touching ballistics, networking, maps, UI, or `z_city.sbproj`.

---

## 1. Ballistics & Hipfire Muzzle Trace (Delta #25 → Reverted in Delta #26 → Solved Properly in Delta #28)
- **DO NOT** switch shooting from barrel-aligned `GetMuzzleTrace()` to eye-origin (`eye-aim`), and **DO NOT** trust unvalidated client hipfire `GetMuzzleTrace()` as the authoritative firing direction.
- **Why:** In hipfire, procedural arm/hand posture shifts `_baseGunAng` relative to eye-aim, while `eye-aim` destroys Z-City's signature physical-barrel gunplay.
- **Delta #28 Solution:** Before firing on the server, `ZWeaponController.RefreshFirearmPoseForShot` recomputes the exact physical barrel analytically from `ZWeaponExactData` (works even on headless dedicated servers without mounted GMod `.vmdl` models!). Client-reported `muzzlePos`/`muzzleDir` is then accepted **only** after clamping within a strict validation cone (`±8°` ADS / `±10°` hipfire, `±14 HU` with wall-clip guard) around the server's freshly recomputed barrel.

## 2. Dedicated Server Input Lag, Moving-Target Hitreg & SDR (Resolved in Delta #28)
- In s&box, connecting to `sbox-server.exe` — **even on the same local PC** — routes through Steam Datagram Relay (SDR), adding real network RTT plus snapshot interpolation (~80 ms) and server tick delay.
- **Root Causes Eliminated in Delta #28:**
  - Replaced half-RTT live-transform rewind with a 50 Hz analytical snapshot ring buffer covering standing/crouching/leaning players, bots, and `IsFaked` ragdolls (capsules, 13 ValveBiped bones with headless-server frame synthesis, skull/neck, armor facing, and all 28 organs). (`ZBallistics.Host.cs`, capped by `hg_lagcomp_max = 0.35s` + `hg_lagcomp_interp = 0.08s`, validated against synced `HostSimTime`).
  2. `ZGameManager.BroadcastTracersRpc` compared `Connection.Local.SteamId == shooterSteamId`, which always failed on dedicated servers (showing the shooter a delayed server tracer behind moving targets). Fixed via `GetEffectiveLocalSteamId()`.
  3. Auto-fire and 3-round burst previously ran in server `HostTick` from 33 Hz throttled input packets; unified all remote human shots onto per-shot `RequestFireShotRpc` carrying exact shot-time `shotSeq`, `eye`, `muzzlePos/Dir`, `aiming`, `lean`, `crouch`, and `clientViewTime`.
  4. `ZPlayer.GetHgEyePos` used `_duckFraction` (which never advances on headless servers without rendering); fixed to read `IsCrouching` directly on `Application.IsDedicatedServer`.
  5. Client 0ms prediction now traces from the refreshed physical barrel with anti-wall-clip, chambered-round support, and 0ms static world impact FX/sparks/sound (deduplicated on the shooter via `BroadcastBulletWorldImpactRpc`), while player blood and damage remain strictly server-authoritative.

## 3. Dedicated Server SteamID & Admin Checks (Delta #24)
- On a client connected to a dedicated server, `Connection.Local.SteamId` resolves to the **game server's** SteamID, NOT the local player's SteamID!
- Always resolve the local client's SteamID via `Sandbox.Utility.Steam.SteamId` first (implemented in `ZGameManager.GetEffectiveLocalSteamId()`).
- Dedicated servers authenticate to Steam as GameServers (SteamID64 type bits `3` or `4`, `>= 90000000000000000UL`), not with a personal SteamID. In the open-source build (Delta #45+), all owner/lock checks were removed and SuperAdmin permissions are configured via `zcity_owners` / `zcity/owners.json`.

## 4. Client/Server Clock Skew (`Time.Now` Mismatch)
- Remote clients joining a running dedicated server have a different `Time.Now` epoch from the host.
- Comparing a host-synced absolute timestamp (like `ReloadFinishTime` or `DeployUntil`) against client `Time.Now` causes stuck animations or instant completions.
- Always track local durations or relative remaining times on clients (see `_localReloadStartTime`, `_localShotgunReloadUntil`, `_localInspectUntil` in `ZWeaponController.cs` and `BurnRemaining` / `FlashBlindRemaining` in `ZOrganism.cs`).

## 5. Native Multiplayer Map Switching, VPK `MapStartupScene` Trap, Steam Boot Timing & Third-Party Map Bugs (Delta #29–#31)
- **CRITICAL — `MapStartupScene` MUST Remain Empty (`""`) in `z_city.sbproj` and Publish Scripts (Delta #30):**
  - Verified via `Sandbox.Engine.dll` (`SceneLoadOptions::GetLegacyStartupScene()`): if `Metadata.MapStartupScene` is non-empty, s&box forces the **legacy** VPK map path and reloads `MapStartupScene` (`This game uses a legacy map startup scene: ...`) instead of calling `Scene.CreateMapLoader(vpkPath)`.
  - Setting `MapStartupScene` to `scenes/map_startup.scene` caused an infinite boot loop on dedicated servers because `ZGameManager` detected the bootstrap scene and called `Game.ChangeSceneAsync("workshop://3819060209")`, which reloaded `map_startup.scene` again forever!
  - **Required config:** `StartupScene: "scenes/map_startup.scene"`, **`MapStartupScene: ""`**, `SystemScene: "scenes/system.scene"`, `MapSettings.DefaultMap: "3819060209"`. With `MapStartupScene == ""`, VPK maps run `Scene.CreateMapLoader(vpkPath)` + `Scene.AddSystemScene()`, and `.scene` maps load cleanly + `Scene.AddSystemScene()`.
- **CRITICAL — Dedicated Server Steam GameServer Login Must Complete Before `workshop://` Queries (Delta #31):**
  - Verified via `Sandbox.Storage.QueryAsync` IL: `SceneLoadOptions.ExistsAsync` calls `Storage.GetItemAsync`, which checks `SteamClient.IsValid || SteamNative.GameServer.IsAvailable()`.
  - On `sbox-server.exe` startup without `+map`, `Networking.CreateLobby()` connects to Steam asynchronously (`Connected to Steam` calls `Sandbox.Utility.Steam.InitializeClient()`, setting `Sandbox.Utility.Steam.SteamId != 0`, followed ~1s later by `Server started!`). Calling `Game.ChangeSceneAsync("workshop://...")` on frame 1 before `Steam.SteamId != 0` fails immediately with `Couldn't find a map with Workshop ID ...`.
  - `ZGameManager.BootFromBootstrapSceneAsync` now waits for `(ulong)Sandbox.Utility.Steam.SteamId != 0 && Networking.IsActive && !Networking.IsConnecting` plus a `1.25s` settle and up to 4 retries with `1.5s` backoff.
- **`SceneLoadOptions.SetScene` vs. `Package.FetchAsync` Input Formats:**
  - `SceneLoadOptions.SetScene(string)` ONLY accepts `workshop://<id>` or `.scene`/`.vpk`/`.vmap` paths — NOT `org.ident`. Resolve `org.ident` via `Package.FetchAsync(ident, false)` to obtain `pkg.WorkshopId`.
  - Conversely, `Package.FetchAsync` ONLY accepts `org.ident` — passing a numeric Workshop ID string (like `"3819060209"`) logs `Unable to fetch package info for 3819060209: invalid ident.` Never call `Package.FetchAsync` for numeric Workshop IDs.
- **Native Multiplayer Transitions (`Game.ChangeSceneAsync`):**
  - All map switching (`[M] → MAPS`, `Game.Overlay.ShowMapSelector`, RTV, `!map`, `changelevel`/`zcity_map`, `ESC → Change Map`) uses `Game.ChangeSceneAsync(opts)`, which broadcasts `LoadSceneBeginMsg`, downloads Workshop maps on all connected and late-joining clients automatically, and replaces the scene cleanly (keeping `WaterBody` shaders/reflections intact).
- **Clue (`3831075786`) ActionGraph NRE:** Clue's own bundled `ActionGraph` throws `NullReferenceException` in dedicated server logs. This is a bug in the third-party Workshop map, not Z-City.

## 6. Resource Optimization in `z_city.sbproj`
- `ZGModContent.IndexBundledPack()` only indexes compiled runtime assets (`.vmdl_c`, `.vmat_c`, `.vsnd_c`, `.vtex_c`, `.png`). Raw `.wav`/`.mp3`/`.ogg` files are unused at runtime and excluded via explicit `*.vsnd` / `*.sound` patterns in `z_city.sbproj` `Resources` (saving ~463 MB).
- Keep `shaders/*` (`zcity_holo_lens.shader`, `zcity_rt_scope.shader`) in `Resources`: s&box resolves `.shader_c` through the `.shader` path.

## 7. TDM / CStrike Buy Menu & SCSS Variable Trap (Delta #27)
- `F3` buy menu binding was unreliable/overlooked in practice; the full TDM / CStrike Buy Menu was integrated directly into **`[M] → ARSENAL`** (and opens via `[M]` or `[B]` during prep). Admins get an inline `ADMIN SPAWN ARSENAL` toggle in the same tab.
- A previous SCSS typo (`$border` instead of `$zframe-border`) broke `ZGameMenu.razor.scss`. Always verify variable names against `Code/UI/ZTheme.scss`.

## 8. 360° 6-DOF Conscious Ragdoll Camera (Delta #27)
- Conscious ragdoll ("fake") camera uses an unconstrained quaternion `_fakeCamRot` (`ZPlayer.Camera.cs`) propagated via `ZPlayer.LocalEyeRotation` and `ZCameraView.RotationOverride` (removing the old `±85°` pitch clamp and head cone lock). Any changes to eye angles during fake must respect `LocalEyeRotation` across `ZPlayer.cs`, `ZFakeRagdoll.cs`, `ZWeaponController.Camera.cs`, and `ZWeaponController.Transform.cs`.

## 9. RPC vs. `[Sync]` Ordering Race on Mode/Round Transitions & TAB Role Privacy (Delta #32)
- **NEVER read `[Sync]` properties from `ZGameManager` inside a same-tick `[Rpc.Owner]` / `[Rpc.Broadcast]` handler!** On dedicated servers, RPCs fired right after mutating `ModeId`, `HomicideSubMode`, `DefenseSubMode`, or `State` arrive on clients **before** the next `[Sync]` snapshot, causing stale mode titles, lag-by-1 intro stingers, or `RoundEnd` suppressing the newly-started round's intro overlay.
  - Always pass authoritative round/mode parameters directly inside the RPC (`ShowRoleIntroRpc(..., modeInt, homicideSubInt, defenseSubInt, teamInt, cstrikeRound)` via server-only `SendRoleIntro`) and guard HUD intro dismissal with a monotonic `RoleIntroNonce`.
- **Mode Intro Audio:** Never fall back from an uncached or intentionally silent mode intro (`Sandbox`, `ScugArena`, `Superfighters`) to `ZSounds.RoleReveal` (`snd_jack_hmcd_psycho.mp3`). Preload all mode stingers in Priority Batch #1 of `ZGModContent.PreloadCoreAudioAsync` and cancel the previous intro `SoundHandle` (plus stale async loads via generation token) on mode switches or `BroadcastRoundTransitionRpc`.
- **TAB Privacy Covers `Preparing` AND `RoleIntro`:** Any secret-role mode (`Homicide`, `HomicideFear`, `Pathowogen`) must mask secret roles, kills, and RP identity across **both** `ZRoundState.Preparing` and `ZRoundState.Active` plus the `RoleIntro` window (`Time.Now < ZPlayer.RoleIntroUntil`), revealing traitors only in `ZRoundState.RoundEnd`.

## 10. `GameObject.Network.Active` Parent Inheritance on `NetworkMode.Never` Children & Source 1 Asset Origin / Arm Traps (Post-Delta #32)
- **CRITICAL — `GameObject.Network.Active` Walks Up `Parent` (`FindNetworkRoot()`):**
  - Verified via `Sandbox.Engine.dll` IL: `GameObject.Network` returns the `NetworkRoot` accessor by walking up `Parent`. Therefore, client-local `NetworkMode.Never` children parented to a `NetworkSpawn()`ed entity (`ZWorldPickup`'s `VisualChild`, `Holstered_*` weapons, `Armor_*`/`ArmorBM_*`, `CorpseArmor_*`, `Acc_*`) report `child.Network.Active == true` even though they are never serialized over the network!
  - Always use **`ZGModContent.IsNetworkedRenderer(ModelRenderer)`** (`go.NetworkMode != NetworkMode.Never && go.Network?.Active == true`) when gating runtime `Material.CreateCopy` overrides, Phong clamping, gunmetal calibration, or invisible arm/maglite overrides.
- **NMRiH `v_` Viewmodel Embedded Arms & Dummy Maglite:**
  - In Source 1, NMRiH `v_` models (`v_me_hatchet`, `v_me_fubar`, `v_me_pipe_lead`, `v_me_bat_metal`, `v_me_machete`, `v_me_sledge`, `v_tool_extinguisher`, `v_me_fists`) rely on `$no_draw 1` on `sleeves.vmat`, `hands_color.vmat`, and `v_item_maglite_d.vmat`. All three `.vmat` files in `Assets/zcity_pack/` now use alpha-tested 0% opacity cutout (`F_ALPHA_TEST 1`, `TextureTranslucency "[0 0 0 0]"`) so they discard 100% of color and shadow fragments even on raw/networked renderers. (`weapon_ruger` / `v_fa_ruger1022_25mag` was later completely removed per user request.)
- **Unified Armor Fit Single Source of Truth (`ZPlayer.ResolveArmorFit`):**
  - Never duplicate armor offset/scale tables between `ZPlayer.cs` and `ZCorpse.cs`. Both standing/faked players and corpses share `ZPlayer.ResolveArmorFit`, `ZPlayer.ApplyArmorPropTransform`, `ZPlayer.IsBoneMergeArmor`, `ZPlayer.ResolveWornArmorModelPath`, `ZPlayer.ShouldSkipAllArmorRender`, and `ZPlayer.ShouldSkipArmorPiece`.
  - When converting Source 1 armor `.mdl`s to `.vmdl` bind-pose meshes (e.g., `ballisticvest.vmdl` for `vest1`), always visually verify world placement on BOTH `male_07.vmdl` and `female_01.vmdl` because Source 1 idle-sequence root shifts are not baked into static `.vmdl` meshes.

## 11. Never Gate Iteratively-Accumulated `[Sync]` Properties Behind Sub-Step Epsilon Deadbands (Post-Delta #34)
- **CRITICAL — Deadband Freezing ("Zeno's Paradox") on `[Sync]` Vitals:**
  - Never read an iteratively updated `[Sync]` property (e.g., `float adren = Adrenaline;`), apply a small per-tick step (`dt / 25f = 0.004f` at 10 Hz), and gate writing it back behind `MathF.Abs(prop - next) >= eps` (e.g., `NeedsSync(..., 0.01f)`) without an independent authoritative backing field!
  - Whenever `step < eps`, every tick discards the delta and reloads the stale `[Sync]` value on the next tick, freezing the vital permanently:
    - `Adrenaline` (`dt / 25 = 0.004 < 0.01`) froze permanently at peak values (e.g., `4.79`), locking `Heartbeat` near 277 BPM and keeping `Adrenaline > 0.5` pain-decay suppression active forever.
    - `AvgPain` (`sub = 0.00667` under high adrenaline, `0.00133` when `Pain > 60`, `0.01` when `Pain > 70 && add > 0.01`, all `< 0.02`) and `PainAdd` froze permanently — which in turn kept `Shock` pinned at `70` whenever `Pain > 80`.
    - `Fear` (`dt / 50 = 0.002` and `dt / 240 = 0.000417 < 0.02`), `Temperature` (`0.5 / 30 = 0.01667 < 0.02`), and `O2` below 15 (`LosingOxy = 0.025..0.049 < 0.05`) also froze completely.
  - **Rule:** Write iteratively simulated 10 Hz organism vitals with exact `if ( Prop != next ) Prop = next;` (idle/healthy vitals remain unchanged and send zero sync updates). Only non-iterative values recomputed from scratch each tick (e.g., `O2CurRegen` with ±5% random jitter, or `*Remaining` timers computed from `*Until - Time.Now`) may use epsilon damping, and must still flush sign/zero transitions immediately.

## Related Notes
- [[context/critical-rules|Critical Rules & Invariants]]
- [[plans/backlog-and-open-issues|Backlog & Open Issues]]
- [[architecture/weapons-and-ballistics|Weapons, Optics, Ballistics & Explosives]]
