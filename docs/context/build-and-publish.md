---
title: Build, Verification & Workshop Publishing
type: context
updated: 2026-12-27
tags:
  - context
  - build
  - publish
  - sbox-cli
---

# Build, Verification & Workshop Publishing

Back to [[INDEX|Project Documentation Index]].

All compilation checks and Steam Workshop uploads run through **s&box** (`sbox-cli` / `sbox-dev` or `sbox-server`).

---

## 1. Preparing Assets Locally
`Assets/zcity_pack/` is excluded from Git to keep the repository lightweight (~73 MB). Download the matching release pack before opening the editor or launching a dedicated server:

- **Windows (PowerShell):**
  ```powershell
  .\Tools\DownloadAssets.ps1 -Mode compiled   # For dedicated servers
  .\Tools\DownloadAssets.ps1 -Mode source     # For editing/recompiling assets in s&box Editor
  ```
- **Linux / macOS:**
  ```bash
  ./Tools/DownloadAssets.sh --mode compiled
  ./Tools/DownloadAssets.sh --mode source
  ```

Alternatively, if you own Garry's Mod with the official Z-City Workshop addons, run `Tools/LinkGModWorkshop.ps1` to hardlink them without duplicating files.

---

## 2. Starting an Editor Session via `sbox-cli`
1. Check for existing editors first:
   ```powershell
   & "$env:FACEPUNCH_ENGINE\bin\managed\sbox-cli.exe" --list
   ```
2. Open the project in the s&box Editor (or launch a managed session with `sbox-cli`):
   ```powershell
   & "$env:FACEPUNCH_ENGINE\bin\managed\sbox-cli.exe" --project ".\z_city.sbproj" --idle-timeout 1800 --startup-timeout 300
   ```
3. Wait for idle compilation (`IsCompiling: false`, `LastCompileErrors: 0`):
   ```powershell
   & "$env:FACEPUNCH_ENGINE\bin\managed\sbox-cli.exe" --connect ".\z_city.sbproj" --call editor_status
   ```

---

## 3. Dual-Target Build Verification
Because all 25 authoritative files are named `*.Host.cs` (no `#if SERVER` barriers), the editor's default `SANDBOX` build compiles both client and host logic for P2P/Listen servers and Editor play mode. Always also verify a `SANDBOX;SERVER` + `Whitelist = true` compile pass to ensure dedicated-server parity.

### Live Server Smoke Test
- **Windows:** `.\start_server.bat` (or `.\start_public_server.bat`)
- **Linux:** `./start_server.sh`

---

## 4. Publishing to Steam Workshop (or Forking)
When publishing a fork, update `Org`, `Ident`, and `WorkshopId` in `z_city.sbproj` before uploading.

Required `z_city.sbproj` fields:
- `"LaunchMode": "default"` (allows both P2P/Listen hosting via Create Game and Dedicated Servers)
- `"IncludeSourceFiles": true`
- `"PublishUsedAssetsOnly": true`
- `"StartupScene": "scenes/map_startup.scene"`
- `"MapStartupScene": ""` (MUST stay empty for native VPK map loading)
- `"SystemScene": "scenes/system.scene"`
- `"MapSettings.DefaultMap": "3819060209"` (`facepunch.construct`)
- Stripped `Resources` list (uses `*.vsnd` / `*.sound` so raw `.wav`/`.mp3`/`.ogg` are not uploaded)

---

## 5. Release History Summary
- **Delta #45 (2026-12-27):** Open-source release (`GNU AGPL v3.0`) — unified `*.Host.cs` architecture, removed `#if SERVER` barriers and owner DRM locks, switched `LaunchMode` to `"default"` and `IncludeSourceFiles` to `true`, added `zcity_owners` / `zcity_owner` / `zcity_unowner` / `zcity_broadcast_msg` / `zcity_broadcast_interval` / `zcity_privacy`, and split `Assets/zcity_pack/` into GitHub Release archives.
- **Delta #44 (2026-12-27):** Matches rework, machete alignment, 2-phase 1P/3P melee throw physics/animations, and 45 lootable physics props + standalone `ZLootMenu`.
- **Delta #41–#43 (2026-12-25):** Authentic Q-menu, `ZKeybinds` + `[M] → BINDS`, medicine/hands/grenade fixes, and AI bot combat improvements.
- **Delta #28–#35 (2026-12-23):** Lag Compensation v2 (50 Hz analytical rewind), native `Game.ChangeSceneAsync` map switching, `MapStartupScene = ""` VPK fix, Steam boot wait, mode intros & TAB privacy, graduated fall curve, chat separation, and delayed agonal death.

## Related Notes
- [[context/critical-rules|Engineering Rules & Invariants]]
- [[architecture/overview|System Architecture Overview]]
- [[daily-changes/2026-12-27|Daily Changes: 2026-12-27]]
