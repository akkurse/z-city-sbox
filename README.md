# Z-City for s&box

Open-source standalone port of [uzelezz123/Z-City](https://github.com/uzelezz123/Z-City) (Homigrad-style tactical realism) to **s&box** (ApiVersion 40, `.NET 11`, C# 15).

- **Play & Host Freely:** Download from s&box / Steam Workshop (`akurse.z_city`, Workshop ID `3858329640`) and host P2P / listen servers directly in-game via **Create Game**, or run a self-hosted dedicated server with `sbox-server` — no owner locks, no host keys.
- **License:** [GNU Affero General Public License v3.0](LICENSE)

---

## Key Features

- **Anatomical Organism & Medical Simulation:** 28 organ hitboxes, blood volume, arterial/venous bleeding, pneumothorax, O₂/CO, pain/shock/analgesia, brain damage, fractures, dislocations, amputations, CPR, and corpse forensics.
- **Conscious Ragdoll ("Fake"):** Full physics ragdoll with 360° 6-DOF camera, conscious limb control, restraints (handcuffs, duct tape, nails), grabbing, and impact trauma.
- **Physical Ballistics & Decoupled Weapons:** 183+ weapons, 77 calibers, 66 attachments, unified 1P/3P TPIK worldmodels, barrel-aligned firing, PiP render-target scopes, holographic lens shaders, penetration, ricochets, and 50 Hz analytical lag compensation.
- **Armor, Explosives, Loot & AI Bots:** 32 armor items across 6 slots, 14+ explosive/gas/fire/trap entities, weighted loot tables, 45 lootable physics props with standalone `ZFrame` loot UI, and NavMesh-backed AI bots with dynamic backfill.
- **15 Gamemodes:** Homicide (9 submodes), HomicideFear, TDM, Counter-Strike (`CStrike`), Deathmatch (`DM`), Riot, GangWars, CrisisResponse, Defense (3 submodes), HL2DM, Pathowogen, Superfighters, ScugArena, Coop, and Sandbox.

---

## 1. Play or Host In-Game (P2P / Listen Server)

1. Open **s&box** and find **Z&CITY** (`akurse.z_city`, Steam Workshop ID `3858329640`).
2. Click **Create Game**, pick any map (default: `facepunch.construct` / `3819060209`), and launch.
3. The lobby host is automatically **SuperAdmin** with full access to `[M] → MODES / MAPS / SERVER` and admin commands.

---

## 2. Self-Host a Dedicated Server (Windows & Linux)

### Prerequisites
- **s&box Dedicated Server** (`sbox-server.exe` on Windows / `sbox-server` on Linux). Set `FACEPUNCH_ENGINE` (or `SBOX_DIR` on Linux) if it is not installed in the default Steam library path.

### Quick Setup

```bash
git clone https://github.com/akkurse/z-city-sbox.git
cd z-city-sbox
```

Download the precompiled asset pack (`Assets/zcity_pack/`, ~721 MB compressed) from [GitHub Releases](https://github.com/akkurse/z-city-sbox/releases):

- **Windows (PowerShell):**
  ```powershell
  .\Tools\DownloadAssets.ps1 -Mode compiled
  ```
- **Linux / macOS:**
  ```bash
  chmod +x Tools/DownloadAssets.sh start_server.sh
  ./Tools/DownloadAssets.sh --mode compiled
  ```

*(Optional alternative: if you already have Garry's Mod with the official Z-City Workshop addons installed, run `.\Tools\LinkGModWorkshop.ps1` to hardlink them without duplicating files.)*

### Launch

- **Windows:** Edit the config block at the top of [`start_server.bat`](start_server.bat) (or set environment variables) and run:
  ```bat
  start_server.bat
  ```
- **Linux:**
  ```bash
  SERVER_NAME="My Z-City Server" \
  MAX_PLAYERS=32 \
  START_MAP=3819060209 \
  OWNERS="76561198000000000" \
  AUTO_BOTS=6 \
  PRIVACY=public \
  BROADCAST_MSG="" \
  ./start_server.sh
  ```

---

## 3. Server Configuration & Admin Commands

### Self-Hosting ConVars
| ConVar | Default | Description |
|---|---|---|
| `zcity_owners` | `""` | Comma/space/semicolon-separated SteamID64 list of dedicated server SuperAdmins (owners). Applied live and synced to clients. |
| `zcity_admin_tools` | `1` | Master toggle for host/admin controls (`0` disables admin tools even for host). |
| `zcity_privacy` | `public` | Dedicated server lobby privacy: `public`, `friends`, or `private`. |
| `zcity_broadcast_msg` | `""` | Optional periodic chat announcement (e.g., Discord or rules). Empty = disabled. |
| `zcity_broadcast_interval` | `300` | Seconds between periodic `zcity_broadcast_msg` announcements (minimum `30`). |
| `zb_forcemode` | `random` | Force a specific gamemode or keep `random` rotation. |
| `zb_auto_bots` | `6` | Target player count filled automatically with AI bots (`0` disables backfill). |
| `zb_bot_skill` | `1.0` | AI bot skill multiplier (`0.3`–`1.5`). |
| `zb_bot_chat` | `ru` | Bot chat language (`ru`, `en`, or `off`). |
| `zb_bot_sleep_empty` | `1` | Pause bot simulation while no humans are connected. |
| `zb_guilt_enabled` | `1` | Enable karma/guilt tracking for teamkills and RDM. |
| `homicide_traitoramount` | `1` | Base traitor count in Homicide. |
| `hg_lootprops_allmodes` | `0` | Spawn lootable physics props in all gamemodes. |
| `hg_lagcomp_max` | `0.35` | Maximum lag-compensation rewind window (seconds). |
| `hg_lagcomp_interp` | `0.08` | Client interpolation offset for lag compensation (seconds). |

Owners and admins are also persisted automatically inside s&box's data storage (`zcity/owners.json` and `zcity/admins.json` as JSON arrays of SteamID64 values).

### Key Console & Chat Commands
| Command | Permission | Description |
|---|---|---|
| `zcity_owner <name\|steamid64>` | SuperAdmin / Console | Persistently grant SuperAdmin (owner) privileges. |
| `zcity_unowner <name\|steamid64>` | SuperAdmin / Console | Revoke SuperAdmin (owner) privileges. |
| `zcity_admin <name\|steamid64>` / `/admin` | SuperAdmin | Persistently grant Admin privileges. |
| `zcity_unadmin <name\|steamid64>` / `/unadmin` | SuperAdmin | Revoke Admin privileges. |
| `changelevel <id\|ident\|URL>` / `!map` | Admin | Switch map natively across all clients. |
| `zcity_mode <mode>` | Admin | Switch gamemode immediately. |
| `zcity_restart` | Admin | Restart the current round. |
| `zcity_addbot [n]` / `zcity_kickbots` | Admin | Add or remove AI bots. |
| `rtv` / `!rtv` / `forcertv` | All / Admin | Start or force a Rock the Vote map poll. |
| `noclip` / `/noclip` | Admin | Toggle noclip. |
| `spawns` | Admin | Toggle per-map custom spawn editor (`zcity/spawns/<map>.json`). |

---

## 4. Developing & Publishing a Fork

1. Clone the repository and download the **source** asset pack (`~1.35 GB` compressed):
   - Windows: `.\Tools\DownloadAssets.ps1 -Mode source`
   - Linux/macOS: `./Tools/DownloadAssets.sh --mode source`
2. Open [`z_city.sbproj`](z_city.sbproj) in the **s&box Editor**.
3. If publishing your own fork to Steam Workshop, change `Org`, `Ident`, and `WorkshopId` in `z_city.sbproj`. Keep `MapStartupScene` empty (`""`) so Workshop VPK maps use s&box's native map loader.

### Repository Layout
- `Code/` — Unified C# / Razor / SCSS source (`*.Host.cs` holds the 25 host-authoritative modules; all gameplay compiles cleanly into both P2P/Listen and Dedicated Server builds).
- `Assets/` — Scenes, custom shaders (`zcity_rt_scope.shader`, `zcity_holo_lens.shader`), fonts, sounds, and `.zanim` animation banks. (`Assets/zcity_pack/` is distributed via GitHub Releases.)
- `ProjectSettings/` — Physics (`50 Hz`), collision layers, networking, mixer, input, and platform configs.
- `Tools/` — Asset download (`DownloadAssets.ps1`/`.sh`) and optional GMod hardlink helper (`LinkGModWorkshop.ps1`).
- `docs/` — Subsystem architecture notes, build guides, and engineering history.

---

## Credits

- Original Garry's Mod project: **[uzelezz123/Z-City](https://github.com/uzelezz123/Z-City)**
- s&box port & open-source release: **akurse**

## License

This project is licensed under the **GNU Affero General Public License v3.0 (AGPL-3.0)**. See [LICENSE](LICENSE) for full details.
