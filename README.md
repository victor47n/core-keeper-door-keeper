# Door Keeper

![Door Keeper](publishing/cover.jpg)

Hands-free doors and fence gates for [Core Keeper](https://store.steampowered.com/app/1621690/Core_Keeper/). Your doors open as you walk up to them and close again once everyone has walked away, so you never stop at a door again. Formerly called Auto Doors & Gates.

This is about the doors and gates you normally open by hand. The game's powered Electrical Door is not touched.

- **Steam Workshop:** https://steamcommunity.com/sharedfiles/filedetails/?id=3850340728
- **mod.io:** https://mod.io/g/corekeeper/m/door-keeper

## Features
- Works on every door and fence gate you can open by hand.
- Doors open ahead of you while you walk, so you never bump into a closed door, even when playing online.
- A door closes once everyone has walked away. Fence gates close right behind you, so animals have little time to escape.
- Opening or closing a door by hand always wins: the mod leaves that door alone until everyone has walked away.
- Doors left open because the game was closed while you stood in a doorway are closed again the next time the world loads.
- Electrical doors and gates, locked or key doors, and doors that block interaction are left alone.
- Works in single-player, when hosting, and on dedicated servers.

## Who needs the mod
- **The host or dedicated server** needs it: that is where doors are opened and closed.
- **Players who join** can play without it. Installing it too makes doors respond faster for them online (see How it works). The mod is never required to join a world.

## Configuration
After the first launch, each setting has its own file in `mods/DoorKeeper/` in your Core Keeper save folder: `cfg-<setting>.json`. Edit its `"value"`; changes are picked up within a few seconds. An invalid value falls back to the default.

```json
{
    "mod": "DoorKeeper",
    "section": "cfg",
    "description": "Tiles between a player and a door that open it (default 1.5, 0.5 to 10).",
    "key": "openDistance",
    "defaultValue": 1.5,
    "value": 2.0
}
```

Before 1.5 all settings were in `cfg-settings.json`, but the game's config API never read the fields inside its `"value"`, so edits were ignored. That file is no longer used and can be deleted.

| Setting | Default | What it does |
|---|---|---|
| `openDistance` | `1.5` | Distance in tiles that opens a door. Doors also open early for players walking towards them. |
| `closeDelay` | `0.25` | Seconds a door waits, after everyone has walked away, before closing. |
| `doors` | `true` | Open doors automatically. |
| `gates` | `true` | Open fence gates automatically. |
| `onlyWhenWalking` | `false` | Only open for players walking into a door, not for players standing next to it. |

The `worlds-<id>.json` files in the same folder remember which doors the mod was holding open in each world. They are safe to delete.

## How it works
The mod adds a system to the server world that checks, 20 times a second, which players are near each door or gate and sets the door's `ObjectDataCD.variation` (0/1 horizontal closed/open, 2/3 vertical closed/open). The server replicates the change to every client, the same way the vanilla "use door" interaction does. Door positions are indexed in a grid, so only doors near a player are checked.

A player who joins over the network sees the door change only after a round trip to the host. To hide that delay, the server opens doors along the path a player is about to walk (from their recent speed). Players who also have the mod get a second fix: their client marks doors around them as recently used, the same marker the game sets when you click a door, so the game applies the server's open/close as soon as it arrives instead of after its usual interpolation delay.

The code is plain `EntityQuery`/`EntityManager` (no `Entities.ForEach` or `SystemAPI`), so it needs no Unity source generation: the game compiles `mod/Scripts/AutoDoorMod.cs` at load time.

## Repository layout
| Path | What it is |
|---|---|
| `mod/` | The mod itself (`ModManifest.json` + `Scripts/`). This folder is what gets uploaded. |
| `CHANGELOG.md` | What changed in each version |
| `publishing/upload-config.json` | Steam Workshop fields for the official PugModUploader |
| `publishing/cover.jpg` | Cover image (1280×720, under 1 MiB) |
| `publishing/GUIA-PUBLICACAO.md` | Publishing guide (Portuguese) |
| `tools/Check.csproj` | Compile check against the game's DLLs |
| `tools/build-modio-zip.ps1` | Builds `dist/DoorKeeper-<version>.zip` for mod.io |
| `tools/upload-steam.ps1` | Uploads to the Steam Workshop with PugModUploader |

## Development
Test locally by copying `mod/` to `<Core Keeper>/CoreKeeper_Data/StreamingAssets/Mods/DoorKeeper` (local mods skip the version check). Remove it again before testing the Workshop version.

```powershell
# Check that the code still compiles after a game update
dotnet build tools/Check.csproj

# Build the mod.io zip
.\tools\build-modio-zip.ps1

# Upload to the Steam Workshop (Steam must be running)
.\tools\upload-steam.ps1 -UploaderDir "C:\path\to\PugModUploader"
```

After a game update, add the new game version to `Tags` in `publishing/upload-config.json` (the Workshop only loads mods tagged with the current version) and to Game Version on mod.io.

## Compatibility
Do not use together with the original AutoDoor or with [Seamless Doors](https://mod.io/g/corekeeper/m/quietdoors): they would both control the same doors.

## Credits
Based on the original [AutoDoor](https://mod.io/g/corekeeper/m/autodoors) mod. All credit for the idea goes to its author.
Thanks to [Seamless Doors](https://mod.io/g/corekeeper/m/quietdoors) for the idea of marking nearby doors on the client to sync them faster.

## License
[MIT](LICENSE)
