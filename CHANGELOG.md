# Changelog

## 0.2

- Bold rework: Essencial / Gamer / Extremo profiles. Gamer is the default.
- New gaming core: classic exclusive fullscreen, MMCSS gaming priority
  (no 20% background reserve, no network throttling), Ultimate Performance
  power plan, core parking disabled, PCIe power saving off on AC,
  transparency/animations and background apps off, startup delay removed,
  system suggestions/ads off.
- Network latency: Nagle's algorithm off on active interfaces, TCP stack
  tuning, optional Cloudflare DNS with previous servers recorded.
- Extreme opt-ins: extra and Xbox services, telemetry scheduled tasks,
  GPU MSI mode, bloat-app removal, DISM component cleanup, thumbnail/icon
  cache, SSD re-trim and standby-list purge before launching a game.
- Live dashboard (CPU/RAM/disk/processes with CPU graph), game session
  tools (process priority, 0.5 ms timer resolution, standby purge) and a
  synthetic benchmark with before/after history.
- Modern dark UI: sidebar navigation, cards and switch toggles.
- Revert now also restores scheduled tasks, DNS servers and power
  settings, and removes the created Ultimate Performance plan.

## 1.0.0

- First release: single self-contained `swallow.exe` for Windows x64.
- Safe default set: restore point, registry backup, temp and error-report
  cleanup, DNS flush, Game Mode, Game DVR off, hardware GPU scheduling and
  High performance power plan.
- Optional tweaks, off by default: shader cache, Recycle Bin, Windows Update
  cache, mouse acceleration, visual effects, SysMain and DiagTrack.
- Analyze mode with memory, disk, temp and startup numbers.
- One-click revert of the last run from the recorded state.
