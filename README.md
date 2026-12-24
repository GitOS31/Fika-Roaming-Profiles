# Fika Roaming Profiles (SPT 5.0 / SP-Tushonka)

Use **the exact same SPT profile** across your own solo PC and **every friend's Fika co-op server** — no more creating separate profiles on every host!

## How It Works
1. **`RoamingProfiles.Server`** (`SPT_Runtime/user/mods/RoamingProfiles/RoamingProfiles.Server.dll`)
   - Installed on every host's SPT 5.0 server.
   - Exposes `/launcher/roaming-profiles/ping`, `/status`, `/upload`, `/download` with optional shared `syncSecret`.
   - **Hot-loads uploaded profiles directly into `SaveServer` RAM** (no server restart needed!) and automatically takes rolling backups before overwriting.
   - Also supports syncing **Kord Breach** seasonal profiles alongside your main PvE profile.
2. **`RoamingProfileSync.exe`** (`RoamingProfileSync/RoamingProfileSync.exe`)
   - 1-click interactive & CLI tool with saved friend servers.
   - Compares your local profile vs. your friend's server (level, XP, timestamp, SHA-256) so you never accidentally overwrite newer progress.
   - Uploads your profile in < 1 second and optionally launches `SPT.Launcher.exe` — your character is immediately waiting in the login list!
3. **`RoamingProfiles.Client`** (`BepInEx/plugins/RoamingProfiles/RoamingProfiles.Client.dll`)
   - BepInEx 6 (IL2CPP) plugin that automatically pulls your updated profile back to your local PC **after every raid** and **on game exit** whenever you're playing on a remote friend's server (with rolling local backups and in-game notifications).

## Installation
1. Extract `FikaRoamingProfiles-v1.0.0.zip` directly into your `C:\SPT\` root folder (both Host and Clients).
2. Optional: set a shared `syncSecret` in `SPT_Runtime\user\mods\RoamingProfiles\config.json` (and matching `F1` config in-game).
3. Before joining a friend's server, run `C:\SPT\RoamingProfileSync\RoamingProfileSync.exe` → **Push + Launch**!

> **Note:** Make sure friends' servers have the same item/quest content mods installed so custom modded items aren't stripped when switching hosts.
