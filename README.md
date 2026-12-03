# Steam Stat Resetter

Bulk reset of Steam stats and achievements across your library from one window. It is built on the approach Steam Achievement Manager (SAM) uses.

## How it works

- **Library**: the Steam Web API (`IPlayerService/GetOwnedGames`, `ISteamUserStats/GetPlayerAchievements`) supplies every owned game with playtime and unlocked/total achievements.
- **Reset**: Steam binds a process to a single App ID, so each game is reset in a child copy of the exe (`SteamStatResetter.exe --reset <appId>`). The child:
  1. sets `SteamAppId` and loads `steamclient64.dll` from the Steam install,
  2. connects to the running client (`SteamClient018`, `SteamUser012`, `SteamUtils005`, `STEAMUSERSTATS_INTERFACE_VERSION013`),
  3. **loads the user's stats first** (`RequestUserStats` → waits for `UserStatsReceived_t`). Skipping this step is why a bare reset usually fails,
  4. calls `ResetAllStats(achievementsToo)` and `StoreStats()`, then waits for `UserStatsStored_t` to confirm.
- Games run one at a time with a 400 ms gap so Steam unregisters each game process before the next one starts.

There is no dependency on `SAM.API.dll`: the vtable interop is implemented directly in `Steam/SteamSession.cs`.

## Usage

1. Start Steam and log in.
2. Get a Web API key from <https://steamcommunity.com/dev/apikey>. The SteamID64 is detected from the logged-in account.
3. Click **Load library**, narrow the list with the filter sidebar, and tick games (Space toggles the highlighted rows).
4. Click **Review reset…**, check the exact App ID list, type the number of games, and confirm.

### Filters

Search by name or by a list of App IDs, has stats, ticked only, hide protected, achievement state (some or none unlocked, 100% complete, not complete, no achievements, count unavailable), completion %, playtime range, last played, and reset status.

### Safeguards

- **Protected games**: the lock column marks a game "never reset". Protected games can't be ticked, are skipped by "Tick shown", are excluded from the plan, and are skipped even if you protect them while a batch is running. The list is kept in settings.
- **Hidden-selection warning**: when ticked games are hidden by the current filters, a banner says so, and the confirmation screen highlights them.
- **Frozen plan**: the confirmation screen lists every game and App ID. Exactly that list is run, in that order. Ticking or filtering after confirming has no effect.
- **Type to confirm**: the Reset button only enables after you type the number of games. Enter and Esc cancel.
- **Audit log**: each batch writes its full App ID list, then one result line per game, to `reset-history.log`.

Settings, including the protected list, are stored in `%APPDATA%\SteamStatResetter\settings.json`. The history log is in the same folder.

To check a single game without changing anything:

```powershell
SteamStatResetter.exe --inspect 1367550 | Out-String
```

## Notes

- Playtime cannot be reset. Each worker briefly shows you as "In game", which adds a few seconds of playtime.
- Games with server-authoritative stats reject the store, and their row turns red.
- Achievement counts from the Web API can lag behind for a few minutes after a reset.

## Build

```powershell
dotnet build -c Release
dotnet publish src/SteamStatResetter -c Release -r win-x64 --self-contained false
```

Requires the .NET 10 SDK and Windows x64.
