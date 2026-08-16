# dsh-launcher

Windows launcher for the [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness) Web UI with an idle auto-stop watchdog.

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows-blue)

## Features

- Double-click to start `dsh web` in the background (no console window) and open the default browser.
- Single-instance guard: repeated clicks never spawn a second server.
- Auto-stop watchdog (enabled by default):
  - When every web page has been closed, waits a configurable grace period (default 10 minutes).
  - Queries `/api/session.list` for running sessions.
  - If a session is still running: postpones the stop and reopens the page.
  - If nothing is running: terminates the DeepSeek Harness process tree and exits.
  - If the service disappears on its own: the watchdog exits quietly.
- Configurable through environment variables.
- No product code changes: it is an external launcher, so DeepSeek Harness stays untouched.
- Prebuilt executables are published through GitHub Releases.

## How it works

1. The launcher probes `http://127.0.0.1:3080`.
2. If the service is already running, it just opens the browser.
3. Otherwise it starts `node <dsh>/lib/bin.js web` hidden, waits for the port, then opens the browser.
4. After startup, the launcher becomes a watchdog:
   - Polls TCP connections on the port every 15 seconds.
   - When no `ESTABLISHED` connection is seen, starts the grace countdown.
   - When the grace period expires, calls the Harness API to check for running sessions.
   - Running sessions exist → postpone and reopen the page.
   - No running sessions → `taskkill` the service process tree.
   - Service already gone → exit.

## Requirements

- Windows 10 or Windows 11.
- Node.js (the launcher finds `node.exe` automatically or uses `DSH_LAUNCHER_NODE`).
- DeepSeek Harness installed under `%USERPROFILE%\.dsh\profiles` (the default `dsh web` profile).
- .NET Framework 4.x (built into Windows) is only needed to compile from source; the released `.exe` needs no extra runtime.

## Quick start

### Use a prebuilt executable

Download `DeepSeekHarness.exe` from the latest [GitHub Release](https://github.com/Richard-Huang-316/dsh-launcher/releases), then double-click it. Optionally create a desktop shortcut with `assets/dsh-icon.ico` as the icon.

### Build from source

```powershell
powershell -ExecutionPolicy Bypass -File .\src\build.ps1
```

Output is written to `build\`:

- `build\DeepSeekHarness.exe`
- `build\DeepSeekHarness.ico`

If you already have `assets\dsh-icon.ico`, the build skips icon generation:

```powershell
powershell -ExecutionPolicy Bypass -File .\src\build.ps1 -IconPath .\assets\dsh-icon.ico
```

## Configuration

All settings are optional environment variables.

| Variable | Default | Description |
| --- | --- | --- |
| `DSH_HOME` | `%USERPROFILE%\.dsh` | DeepSeek Harness data directory. |
| `DSH_LAUNCHER_URL` | `http://127.0.0.1:3080` | Web UI URL. |
| `DSH_LAUNCHER_PORT` | from URL | Port override; wins over `DSH_LAUNCHER_URL`. |
| `DSH_LAUNCHER_NODE` | auto-detect | Path to `node.exe`. |
| `DSH_LAUNCHER_BIN` | `$DSH_HOME\profiles\node_modules\@deepseek-ai\dsh\lib\bin.js` | Path to the dsh CLI entry. |
| `DSH_LAUNCHER_WORKDIR` | `$DSH_HOME` | Working directory for the server process. |
| `DSH_LAUNCHER_TIMEOUT_MS` | `120000` | Startup wait budget. |
| `DSH_LAUNCHER_AUTO_STOP` | `1` | Set to `0` to disable the watchdog. |
| `DSH_LAUNCHER_IDLE_STOP_MS` | `600000` | Page-closed grace period (10 minutes). |
| `DSH_LAUNCHER_POLL_MS` | `15000` | Watchdog poll interval. |
| `DSH_LAUNCHER_NO_OPEN` | *(unset)* | Set to any value to skip opening the browser (used by tests). |
| `DSH_LAUNCHER_NO_DIALOG` | *(unset)* | Set to any value to log failures instead of showing a message box. |
| `DSH_LAUNCHER_LOG` | `$DSH_HOME\dsh-launcher\launcher.log` | Log file path. |

## Manual stop

Close the browser tab **does not** stop the service. To stop immediately without waiting for the watchdog:

```powershell
$conn = Get-NetTCPConnection -LocalPort 3080 -State Listen
if ($conn) { taskkill /PID $conn.OwningProcess /T /F }
```

## Security and privacy

- Only talks to `127.0.0.1`.
- No telemetry, no network upload, no analytics.
- Logs are written only to the local launcher log.

## License

[MIT](LICENSE)

Icon is derived from the DeepSeek Harness project's favicon (MIT licensed).