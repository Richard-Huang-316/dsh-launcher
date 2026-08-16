# Changelog

## [0.3.0] - 2026-08-16

### Changed
- Made path defaults portable: `node.exe` is auto-detected and the working directory defaults to `DSH_HOME` instead of a hard-coded machine path.
- `build.ps1` can consume a prebuilt `assets/dsh-icon.ico` so CI builds do not need the `sharp` npm package.

## [0.2.0] - 2026-08-15

### Added
- Idle auto-stop watchdog.
- Running-session protection: postpone the stop and reopen the page when `/api/session.list` reports a running session.
- Environment overrides for grace period, poll interval, auto-stop toggle, log path, and test-only options.

## [0.1.0] - 2026-08-15

### Added
- Initial launcher: background start of `dsh web`, single-instance guard, browser open, DeepSeek icon embedded in the executable.