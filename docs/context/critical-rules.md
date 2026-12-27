---
title: Engineering Rules & Invariants
type: context
updated: 2026-12-27
tags:
  - context
  - rules
  - invariants
  - open-source
---

# Engineering Rules & Invariants

Back to [[INDEX|Project Documentation Index]].

---

## 1. Unified Client / Host Authority Architecture
1. **Open Unified Compilation (`*.Host.cs`):**
   - Authoritative gameplay simulation lives in the **25 `*.Host.cs` files** (named `*.Host.cs`, NOT `*.Server.cs`, so s&box compiles them into unified P2P/Listen/Editor builds as well as Dedicated Server builds).
   - Never rely on `#if SERVER` preprocessor barriers to gate gameplay features; always guard authoritative execution at runtime with `if ( !Networking.IsHost ) return;`.
2. **Networking & Serialization Invariants:**
   - Every `Component` attached to a scene or spawned via `NetworkSpawn()` keeps its class declaration, `[Property]`, `[Sync]`, `[Rpc.Broadcast]`, `[Rpc.Owner]`, and `[Rpc.Host]` method signatures in its primary `.cs` file.
   - `[Rpc.Host]` methods forward cleanly to their `Server_*` helper in the corresponding `*.Host.cs` partial file.
3. **Project Settings (`z_city.sbproj`):**
   - Keep `"LaunchMode": "default"` and `"IncludeSourceFiles": true` so both P2P/Listen hosting and Dedicated Server self-hosting work out of the box.
   - Keep `"PublishUsedAssetsOnly": true`.
   - Keep `StartupScene: "scenes/map_startup.scene"`, `MapStartupScene: ""` (MUST remain empty for native VPK map loading), `SystemScene: "scenes/system.scene"`.
   - `Resources` must use explicit `sounds/zcity/*.sound`, `sounds/zcity/*.vsnd`, and `zcity_pack/sound/*.vsnd` patterns — never `sounds/zcity/*` or `zcity_pack/sound/*` — to avoid uploading ~463 MB of raw `.wav`/`.mp3`/`.ogg` audio alongside compiled `.vsnd_c` assets.
4. **No Hardcoded Owner Locks or Personal Broadcasts:**
   - Never hardcode personal SteamIDs, host authorization keys, or mandatory Discord invites in source code. Use `zcity_owners` (`zcity/owners.json`), `zcity_admin` (`zcity/admins.json`), and `zcity_broadcast_msg` instead.

---

## 2. Tooling & OS Safety
1. **Windows PowerShell 5.1:** Does not support `&&` or `||`; chain commands with `;` and check `$LASTEXITCODE`. Use explicit UTF-8 without BOM when reading/writing UTF-8 files from PowerShell scripts.
2. **Batch Scripts (`.bat`):** Always begin with `chcp 65001 >nul` before referencing `%~dp0` so paths with non-ASCII characters work reliably.
3. **Editor Processes:** Check `sbox-cli --list` before starting a new editor instance to avoid duplicate editors, and avoid killing unrelated running `sbox` / `sbox-server` processes.

---

## 3. GPU / Vulkan Safety & s&box API Invariants
### GPU / Vulkan Rules
- **NEVER** call `SceneModel.Update( 0f )`.
- **NEVER** enable `PointLight.Shadows = true` or `SpotLight.Shadows = true` on mass map lights.
- **NEVER** use `EnvmapProbeMode.Realtime` or `AmbientOcclusion`.
- **NEVER** call `Material.CreateCopy` on networked renderers before `NetworkSpawn()`.

### s&box Whitelist, C# & UI Invariants
- **NEVER** use `string.Create` (blocked by s&box whitelist).
- Load scenes with `Scene.Load( string )` or `SceneLoadOptions.SetScene(...)`.
- **NEVER** apply unary `-` to `Angles` (use `angles * -1f`).
- Before editing any `.scss` file, verify exact variable names in `Code/UI/ZTheme.scss` (e.g., `$zframe-border`, not `$border`).
- Remember **client/server clock skew**: on remote dedicated server connections, Host `Time.Now != Client Time.Now`. Never compare host-stamped `[Sync]` times directly against client `Time.Now` without a duration or local tracker (see `ZWeaponController.cs` local trackers).
- Verify compilation in **both** configurations before shipping:
  1. Unified build (`SANDBOX`, includes all `*.Host.cs` files)
  2. Dedicated Server build (`SANDBOX;SERVER` + `Whitelist = true`)

---

## Related Notes
- [[context/build-and-publish|Build, Verification & Publishing]]
- [[context/pitfalls-and-decisions|Known Pitfalls & Architectural Decisions]]
- [[architecture/overview|System Architecture Overview]]
