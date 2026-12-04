# Publicando o Door Keeper

O mod se chamava "Auto Doors & Gates" até a 1.3. O item da Steam (3850340728) e o GUID do mod continuam os mesmos depois da troca de nome. A pasta de configuração passou de `mods/AutoDoors/` para `mods/DoorKeeper/`.

## 0. Antes de tudo: testar no jogo
Publicado e testado no jogo 1.3.1. Repita o teste depois de cada mudança no código.

1. Rode `dotnet build tools/Check.csproj` para ver se o código ainda compila contra as DLLs do jogo.
2. Copie a pasta `mod/` para `CoreKeeper_Data\StreamingAssets\Mods\DoorKeeper` e abra o jogo (mods locais não passam pela checagem de versão).
   Desinscreva-se do item da Steam antes, para não rodar duas cópias.
3. Ande até uma porta de madeira e até uma porteira de cerca. Elas devem abrir a cerca de 1 bloco de distância e fechar quando você se afastar.
4. Se algo falhar, veja o `Player.log` (em `%USERPROFILE%\AppData\LocalLow\Pugstorm\Core Keeper\`). Ele deve ter as linhas `[DoorKeeper] Loaded v1.4` e `Hands-free doors active on the server world`.

Antes de testar a versão publicada, apague a pasta `StreamingAssets\Mods\DoorKeeper` (ou a antiga `AutoDoor`). Assim não rodam duas cópias do mod ao mesmo tempo.

## Arquivos
| Arquivo | Para quê |
|---|---|
| `mod/` | Conteúdo do mod enviado para a Steam |
| `dist/DoorKeeper-<versão>.zip` | O mesmo conteúdo zipado, para o passo 4 do mod.io. Gere com `.\tools\build-modio-zip.ps1` |
| `publishing/cover.png` | Capa: 1280×720, abaixo de 1 MB (limite da Steam) e em 16:9 (pedido do mod.io) |
| `publishing/upload-config.json` | Campos do envio à Steam, lidos pelo PugModUploader |

---

## mod.io
Endereço: https://mod.io/g/corekeeper/m/add

### Passo 1: Mod profile
| Campo | Valor |
|---|---|
| Mod name | `Door Keeper` |
| Mod listing image | `publishing/cover.png` |
| Summary | (abaixo) |
| Homepage | em branco, ou o link da página da Steam depois de publicar |
| Profile URL | `https://mod.io/g/corekeeper/m/door-keeper` (troque o antigo `auto-doors-and-gates`; os links no README e na descrição da Steam já apontam para este) |
| Allow comments / Allow to be added to collections | deixe marcados |
| Description | (abaixo) |
| Game Version | **1.3.1** |
| Type | **Quality of Life** |
| Application Type | **Server** (só quem hospeda precisa do mod) |
| Access Type | **Script** (não use "Elevated Access": o mod não precisa dela) |
| Mod visibility | **Private** até testar a versão baixada do mod.io; depois mude para Public |

**Summary** (cole como está):

```
Hands-free doors and fence gates: they open as you walk up and close once everyone has left. Only the host or server needs it; players who join can add it for smoother doors online. Formerly Auto Doors & Gates.
```

**Description** (cole no editor de texto do mod.io):

```
Hands-free doors and fence gates. Your doors open as you walk up to them and close again once everyone has walked away, so you never have to stop at a door again.

Door Keeper (formerly Auto Doors & Gates) is a rewrite based on the original AutoDoor mod. It works on the doors and gates you normally open by hand; the game's powered Electrical Door is left alone. The host or server opens and closes the doors, so every player sees the same thing.

Features
- Works on every door and fence gate you can open by hand.
- Doors open ahead of you while you walk, so you never bump into a closed door, even when playing online.
- A door closes once everyone has walked away. Fence gates close right behind you, so animals have little time to escape.
- Opening or closing a door by hand always wins: the mod leaves that door alone until everyone has walked away.
- Doors left open because the game was closed while you stood in a doorway are closed again the next time the world loads.
- Electrical doors and gates, locked or key doors, and doors that block interaction are left alone.
- Works in single-player, when hosting, and on dedicated servers.

Who needs the mod
- The host or dedicated server needs it.
- Players who join can play without it. Installing it too makes doors respond faster for them online. The mod is never required to join a world.

Configuration
After the first launch, all settings are in one file, mods/DoorKeeper/cfg-settings.json in your Core Keeper save folder. Edit the fields inside "value"; changes are picked up within a few seconds.
- openDistance (default 1.5): distance in tiles that opens a door.
- closeDelay (default 0.25): seconds a door waits before closing.
- doors (default true): open doors automatically.
- gates (default true): open fence gates automatically.
- onlyWhenWalking (default false): only open for players walking into a door, not for players standing next to it.

Compatibility
- Do not use together with the original AutoDoor or with Seamless Doors: they would both control the same doors.
- After a game update, check that the mod lists the new version before reporting issues.

Credits
Based on the original AutoDoor mod (https://mod.io/g/corekeeper/m/autodoors). All credit for the idea goes to its author.
Thanks to Seamless Doors (https://mod.io/g/corekeeper/m/quietdoors) for the idea of marking nearby doors on the client to sync them faster.
```

No editor, deixe "Features", "Who needs the mod", "Configuration", "Compatibility" e "Credits" como Heading 2, se quiser.

### Passo 2: Add media
Opcional: prints do jogo mostrando a porta aberta.

### Passo 3: Dependencies
Nenhuma.

### Passo 4: Upload file(s)
| Campo | Valor |
|---|---|
| Arquivo | `dist/DoorKeeper-1.4.zip`, gerado por `.\tools\build-modio-zip.ps1` (o `ModManifest.json` fica na raiz do zip) |
| Version | `1.4` |
| Changelog | `Renamed to Door Keeper (formerly Auto Doors & Gates). Smoother online play: doors open ahead of walking players, and players who join can install the mod for faster door sync. Manual door use always wins. Gates close right behind you. Doors left open when the game stopped are closed on load. All settings are now in one file, mods/DoorKeeper/cfg-settings.json (openDistance, closeDelay, doors, gates, onlyWhenWalking). The old mods/AutoDoors/cfg-dist.json is no longer used.` |

---

## Steam Workshop
Na Steam, os campos ficam no `upload-config.json`, e o envio é feito pelo programa oficial do SDK:

| Campo | Valor |
|---|---|
| Title | `Door Keeper` |
| Description | a mesma do mod.io, já formatada para a Steam |
| Preview | `publishing/cover.png` |
| Tags | `Script`, `Quality of Life`, `Server`, `1.3.1` |
| Visibility | `Private` por enquanto; troque para `Public` quando a 1.4 for aprovada (com `Private`, o envio esconde o mod) |

### Passo a passo
1. Deixe a Steam aberta e logada na conta que tem Core Keeper.
2. Baixe `PugModUploader.exe` e `steam_api64.dll` de
   https://github.com/Pugstorm/CoreKeeperModSDK/tree/main/PugModUploader/dist/win
   e coloque os dois na mesma pasta.
3. Na raiz do repositório, rode:
   ```powershell
   .\tools\upload-steam.ps1 -UploaderDir "<pasta do PugModUploader>"
   ```
4. Se der certo, aparece `SUCCESS_FILE_ID:<número>`. Guarde o número e troque `"FileId": 0` por ele no `upload-config.json`. Sem isso, o próximo envio cria um item novo.
   > Já enviado: item **3850340728** (`"FileId": 3850340728` gravado no config). Próximos envios atualizam esse item.
5. Abra `https://steamcommunity.com/sharedfiles/filedetails/?id=3850340728` e aceite o acordo do Workshop, se a página pedir.
6. Inscreva-se no item, abra o jogo e teste.
7. Funcionando, mude a visibilidade para **Public**, pela página ou com `"Visibility": "Public"` e outro envio.

## A cada atualização do jogo
1. Teste o mod na versão nova.
2. Adicione a tag da versão nova: em `Tags` no `publishing/upload-config.json` e reenvie; no mod.io, marque a versão em Game Version.
3. Se precisar mudar o código, aumente a versão no `ModManifest.json` e no `MOD_VERSION` do `AutoDoorMod.cs`, gere um zip novo e envie.
