# Terminus

The launcher for Terminus, a 3.3.5a realm.

1. [Create an account](https://terminus-realm.web.app/).
2. [Download the launcher](https://github.com/Neytirix25/Terminus/releases/latest/download/Terminus.exe) (Windows).
3. Open it, choose the folder with your own 3.3.5a game (build 12340) and press Play.

The game itself is not included here. The launcher points it at the Terminus server and keeps a copy of your original `realmlist.wtf` as `realmlist.wtf.bak`.

Windows may show a "Windows protected your PC" notice because the launcher is new and unsigned.

## What the launcher reads

Every time it opens, the launcher reads `launcher.json` from this repo:

| Part | What it does |
| --- | --- |
| `news` | The first item is shown in the launcher. |
| `server` | Where the game connects. |
| `launcher` | The newest launcher. An older one updates itself. |
| `files` | Terminus's own game files, each with its `path`, `url`, `size` and `sha256`. Only game data and addons are accepted, and only from this repo. |

To build it, run `build.ps1` on Windows.

Terminus is an unofficial fan project. It is not connected to or endorsed by Blizzard Entertainment.
