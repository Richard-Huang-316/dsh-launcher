# Architecture

## Components

```
src/launcher.cs      C# launcher and watchdog (single file, no external runtime deps)
src/build.ps1        Build script: compiles launcher.cs with csc.exe
src/make-icon.mjs    Optional icon generator: SVG -> multi-size ICO via sharp
assets/dsh-icon.svg  Official DeepSeek Harness favicon source
assets/dsh-icon.ico  Prebuilt multi-size icon used by CI and releases
.github/workflows/release.yml  Builds and publishes GitHub Releases on tags
```

## Startup flow

1. Resolve configuration (environment variables override defaults).
2. Probe the configured port with `TcpClient.BeginConnect`.
3. If the port listens:
   - open the browser and proceed to the watchdog step.
4. Otherwise:
   - take a per-user start mutex (`DeepSeekHarnessLauncher-<user>`);
   - validate `node.exe` and the dsh `bin.js` path;
   - start `node <bin> web` hidden with `DSH_HOME` set;
   - poll the port until ready (default budget 120 s);
   - release the start mutex and open the browser.
5. If auto-stop is enabled, take a per-user watchdog mutex (`DeepSeekHarnessWatchdog-<user>`) and enter the monitor loop.

## Watchdog algorithm

```
loop every DSH_LAUNCHER_POLL_MS:
  listener = FindListenerPid(port)
  if listener == 0: exit                      # service already gone
  if HasEstablished(port):
      reset idle timer
      continue
  if idle timer is empty:
      start idle timer
      continue
  if idle timer < grace:
      continue

  running = AnyRunningSession(url)
  if running is error:
      postpone; after N errors exit without stopping
  if running:
      postpone; reopen browser (unless NO_OPEN)
      reset idle timer
      continue
  else:
      stop process tree via taskkill /T /F
      exit
```

## Detection rationale

- The Harness web UI keeps two WebSocket streams open (`/api/events.mux` and
  `/api/events.host`), so an open page has long-lived `ESTABLISHED` TCP
  connections on the server port.
- Closing the tab/window closes those connections. Ordinary HTTP keep-alive
  sockets close within Node's keep-alive timeout as well.
- The watchdog therefore treats "zero established connections for the whole
  grace period" as "the page is closed".
- Before stopping, it asks `POST /api/session.list` and checks `items[].running`
  so a still-running agent task is not killed silently.

## Known limitations

- Browser "sleeping tabs" may close their network connections while the tab is
  still open, which can look like the page was closed. Increase
  `DSH_LAUNCHER_IDLE_STOP_MS` or set `DSH_LAUNCHER_AUTO_STOP=0` if this happens.
- `taskkill /T /F` is a forceful stop; running work inside the service is not
  given a graceful dispose window when auto-stop fires.