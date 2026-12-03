# Auto Doors & Gates

![Auto Doors & Gates](publishing/cover.png)

A [Core Keeper](https://store.steampowered.com/app/1621690/Core_Keeper/) mod. Doors and fence gates open automatically when you walk up to them, and close again once everyone has walked away.

- **Steam Workshop:** https://steamcommunity.com/sharedfiles/filedetails/?id=3850340728
- **mod.io:** https://mod.io/g/corekeeper/m/auto-doors-and-gates

## Features
- Works on every door and fence gate you can open by hand.
- Electrical doors and gates, locked or key doors, and doors that block interaction are left alone.
- A door closes once nobody is near it anymore. Doors that nobody walks past are left as they are.
- Works in single-player, when hosting, and on dedicated servers.
- Only the host or server needs the mod. Friends joining your world do not.

## Configuration
After the first launch, edit `mods/AutoDoors/cfg-dist.json` in your Core Keeper save folder. The `value` field is the squared distance that opens a door. The default is `0.95`, about one tile. Changes are picked up within a few seconds.

## How it works
The mod adds a system to the server world that checks, every frame, which players are near each door or gate and sets the door's `ObjectDataCD.variation` (0/1 horizontal closed/open, 2/3 vertical closed/open). The server replicates the change to every client, the same way the vanilla "use door" interaction does.

The code is plain `EntityQuery`/`EntityManager` (no `Entities.ForEach` or `SystemAPI`), so it needs no Unity source generation: the game compiles `mod/Scripts/AutoDoorMod.cs` at load time.

## Repository layout
| Path | What it is |
|---|---|
| `mod/` | The mod itself (`ModManifest.json` + `Scripts/`). This folder is what gets uploaded. |
| `publishing/upload-config.json` | Steam Workshop fields for the official PugModUploader |
| `publishing/cover.png` | Cover image (1280×720, under 1 MiB) |
| `publishing/GUIA-PUBLICACAO.md` | Publishing guide (Portuguese) |
| `tools/Check.csproj` | Compile check against the game's DLLs |
| `tools/build-modio-zip.ps1` | Builds `dist/AutoDoorsAndGates-<version>.zip` for mod.io |
| `tools/upload-steam.ps1` | Uploads to the Steam Workshop with PugModUploader |

## Development
Test locally by copying `mod/` to `<Core Keeper>/CoreKeeper_Data/StreamingAssets/Mods/AutoDoor` (local mods skip the version check). Remove it again before testing the Workshop version.

```powershell
# Check that the code still compiles after a game update
dotnet build tools/Check.csproj

# Build the mod.io zip
.\tools\build-modio-zip.ps1

# Upload to the Steam Workshop (Steam must be running)
.\tools\upload-steam.ps1 -UploaderDir "C:\path\to\PugModUploader"
```

After a game update, add the new game version to `Tags` in `publishing/upload-config.json` (the Workshop only loads mods tagged with the current version) and to Game Version on mod.io.

## Credits
Based on the original [AutoDoor](https://mod.io/g/corekeeper/m/autodoors) mod. All credit for the idea goes to its author.

## License
[MIT](LICENSE)
