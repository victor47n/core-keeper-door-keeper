# Changelog

## 1.6 - 2026-12-07 (Core Keeper 1.3.1)
- Settings menu in the game: Options > Interface > Door Keeper.

## 1.5 - 2026-12-06 (Core Keeper 1.3.1)
- Fixed: settings were ignored. Edits to `cfg-settings.json` never took effect, because the game's config API cannot read a group of settings from one file.
- Each setting now has its own file in `mods/DoorKeeper/`: `cfg-openDistance.json`, `cfg-closeDelay.json`, `cfg-doors.json`, `cfg-gates.json`, `cfg-onlyWhenWalking.json`. Edit the `"value"` field. The old `cfg-settings.json` can be deleted.

## 1.4 - 2026-12-04 (Core Keeper 1.3.1)
- Renamed from Auto Doors & Gates to Door Keeper.
- Smoother online play: doors open ahead of players walking towards them, so players who join no longer bump into closed doors.
- Players who join can now install the mod too, so doors near them respond faster. It stays optional: only the host or server needs it.
- Opening or closing a door by hand always wins: the mod leaves that door alone until everyone has walked away.
- Fence gates close right behind you, so animals have less time to escape.
- Doors left open because the game was closed while someone stood in a doorway are closed again the next time the world loads.
- All settings are in one file, `mods/DoorKeeper/cfg-settings.json`: `openDistance`, `closeDelay`, `doors`, `gates`, `onlyWhenWalking`. The old `mods/AutoDoors/cfg-dist.json` is no longer used.
- Faster in big bases: only doors near a player are checked.

## 1.3 - 2026-12-03 (Core Keeper 1.3.1)
- First release as Auto Doors & Gates, rewritten from the original AutoDoor mod to work with Core Keeper 1.3.1.
- Doors and fence gates are opened and closed by the host or server, so every player sees the same thing.
