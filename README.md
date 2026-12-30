# Terminus

The launcher for Terminus, a 3.3.5a realm.

1. [Create an account](https://terminus-realm.web.app/).
2. [Download the launcher](https://github.com/Neytirix25/Terminus/releases/latest/download/Terminus.exe) (Windows).
3. Open it, press Install, and press Play when it is done.

The launcher puts everything in `C:\Games\Terminus` (on another drive when Windows' own drive has no room) and looks there every time it opens. **Change folder** picks another place, or a folder that already has the game in it; the launcher remembers it. A new place gets its own `Terminus` folder, and the old folder is left as it is. It points the game at the Terminus server and keeps a copy of your original `realmlist.wtf` as `realmlist.wtf.bak`.

Windows may show a "Windows protected your PC" notice because the launcher is new and unsigned.

## What the launcher reads

Every time it opens, the launcher reads `launcher.json` from this repo:

| Part | What it does |
| --- | --- |
| `news` | The first item is shown in the launcher. |
| `server` | Where the game connects. |
| `launcher` | The newest launcher. An older one updates itself. |
| `updates`, `key` | The server folder with the game files, and the public key its file list must be signed with. |

## Game files

The launcher puts every file from the folder on the server in the same place in the game folder: new and changed files are downloaded and checked against their SHA-256, and files taken out of the folder are taken out of the game. Play starts `Wow.exe`. A `notes.txt` in the folder is shown as the patch notes.

A file of your own that was in the way is kept in `Terminus-backup\original`.

To build it, run `build.ps1` on Windows.

Terminus is an unofficial fan project. It is not connected to or endorsed by Blizzard Entertainment.
