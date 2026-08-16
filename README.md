# dsh-launcher

<div align="center">

[中文](#zh) · [English](#english)

</div>

---

<a id="zh"></a>

## 中文


面向 [DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness) Web UI 的 Windows 启动器，带“关闭页面后自动停止”看门狗功能。

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows-blue)

## 功能

- 双击即可在后台（无黑色控制台窗口）启动 `dsh web`，并打开默认浏览器。
- 单实例保护：重复点击不会启动第二个服务。
- 自动停止看门狗（默认开启）：
  - 所有DeepSeek Harness的网页都关闭后，等待可配置的宽限期（默认 10 分钟）。
  - 查询 `/api/session.list` 判断是否有正在运行的会话。
  - 有会话在运行：推迟停止，并重新打开网页提醒你。
  - 没有运行中的会话：结束 DeepSeek Harness 进程树并退出。
  - 服务已被其他方式关闭：看门狗自动退出。
- 全部通过环境变量配置。
- 不修改 DeepSeek Harness 产品代码，是独立的外部启动器。
- 编译好的 exe 通过 GitHub Releases 发布。

## 工作原理

1. 启动器探测 `http://127.0.0.1:3080`。
2. 服务已在运行：直接打开浏览器。
3. 服务未运行：隐藏启动 `node <dsh>/lib/bin.js web`，等待端口就绪后打开浏览器。
4. 启动后成为看门狗：
   - 每 15 秒检测端口上的 TCP 连接。
   - 当没有 `ESTABLISHED` 连接时，开始宽限倒计时。
   - 宽限期结束后调用 Harness API 检查运行中的会话。
   - 有运行会话 → 推迟停止并重新打开网页。
   - 无运行会话 → 用 `taskkill` 结束服务进程树。
   - 服务已消失 → 看门狗退出。

## 环境要求

- Windows 10 或 Windows 11。
- Node.js（启动器会自动查找 `node.exe`，也可用 `DSH_LAUNCHER_NODE` 指定）。
- DeepSeek Harness 安装在 `%USERPROFILE%\.dsh\profiles`（默认 `dsh web` profile）。
- 从源码编译需要 .NET Framework 4.x（Windows 自带）；直接使用 Release 的 exe 无需额外运行时。

## 快速开始

### 使用预编译 exe

从最新 [GitHub Release](https://github.com/Richard-Huang-316/dsh-launcher/releases) 下载 `DeepSeekHarness.exe`，双击运行；可选地在桌面创建快捷方式并使用 `assets/dsh-icon.ico` 作为图标。

### 从源码构建

```powershell
powershell -ExecutionPolicy Bypass -File .\src\build.ps1
```

产物输出到 `build\`：

- `build\DeepSeekHarness.exe`
- `build\DeepSeekHarness.ico`

如果已有 `assets\dsh-icon.ico`，可跳过图标生成：

```powershell
powershell -ExecutionPolicy Bypass -File .\src\build.ps1 -IconPath .\assets\dsh-icon.ico
```

## 配置项

以下均为可选环境变量。

| 变量 | 默认值 | 说明 |
| --- | --- | --- |
| `DSH_HOME` | `%USERPROFILE%\.dsh` | DeepSeek Harness 数据目录。 |
| `DSH_LAUNCHER_URL` | `http://127.0.0.1:3080` | Web UI 地址。 |
| `DSH_LAUNCHER_PORT` | 来自 URL | 端口覆盖，优先于 `DSH_LAUNCHER_URL`。 |
| `DSH_LAUNCHER_NODE` | 自动探测 | `node.exe` 路径。 |
| `DSH_LAUNCHER_BIN` | `$DSH_HOME\profiles\node_modules\@deepseek-ai\dsh\lib\bin.js` | dsh CLI 入口。 |
| `DSH_LAUNCHER_WORKDIR` | `$DSH_HOME` | 服务进程工作目录。 |
| `DSH_LAUNCHER_TIMEOUT_MS` | `120000` | 启动等待时间。 |
| `DSH_LAUNCHER_AUTO_STOP` | `1` | 设为 `0` 可禁用看门狗。 |
| `DSH_LAUNCHER_IDLE_STOP_MS` | `600000` | 页面关闭后的宽限期（10 分钟）。 |
| `DSH_LAUNCHER_POLL_MS` | `15000` | 看门狗检测间隔。 |
| `DSH_LAUNCHER_NO_OPEN` | 未设置 | 设置为任意值可跳过打开浏览器（测试用）。 |
| `DSH_LAUNCHER_NO_DIALOG` | 未设置 | 设置为任意值可把失败写入日志而不弹窗。 |
| `DSH_LAUNCHER_LOG` | `$DSH_HOME\dsh-launcher\launcher.log` | 日志文件路径。 |

## 手动停止

关闭浏览器标签页**不会**停止服务。如需立即停止：

```powershell
$conn = Get-NetTCPConnection -LocalPort 3080 -State Listen
if ($conn) { taskkill /PID $conn.OwningProcess /T /F }
```

## 安全与隐私

- 只访问 `127.0.0.1`。
- 无遥测、无网络上报、无统计分析。
- 日志只写入本地 launcher 日志。

## 许可证

[MIT](LICENSE)

图标来自 DeepSeek Harness 项目的 favicon（MIT 许可）。

---

<a id="english"></a>

## English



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
