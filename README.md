# Swallow

Bold, reversible Windows optimizer for gaming, in a single executable.
Download `swallow.exe` from the
[latest release](https://github.com/Yagasaki7K/app-swallow/releases/latest),
run it as administrator, pick a profile and click **Otimizar agora**.
No installer and no .NET runtime to install first: the executable is
self-contained. The same executable is kept in the [`release/`](release/)
folder of this repository, and stable versions are published as GitHub
Releases. The interface is in Portuguese.

## Profiles

- **Essencial** - cleanup, Game Mode and Game DVR off.
- **Gamer (default)** - the bold set below, everything recorded and
  revertible in one click.
- **Extremo** - Gamer plus the aggressive opt-ins. Xbox services, app
  removal and emptying the Recycle Bin stay manual even here, because they
  can break Game Pass, remove software and delete files for good.

## What the Gamer profile does

- Restore point plus a full recorded backup (registry, services, scheduled
  tasks, DNS servers, power settings) before changing anything. If the
  restore point cannot be created (Windows allows one every 24 hours),
  Swallow asks before continuing.
- Game Mode on, background recording (Game DVR) off, classic exclusive
  fullscreen (global fullscreen optimizations off), hardware-accelerated
  GPU scheduling (HAGS).
- MMCSS gaming priority: high CPU/GPU scheduling for the Games task
  profile, no 20% background CPU reserve, no network throttling.
- Ultimate Performance power plan (the hidden one), core parking disabled
  and CPU floor at 100% on AC, PCIe link-state power saving off on AC.
- Mouse acceleration off, visual effects and transparency/animations off,
  startup delay removed, system suggestions/ads and background apps off.
- Deep cleanup: temp files older than 24 hours, error reports, thumbnail
  and icon cache, DNS flush, SSD re-trim. Locked files are skipped.
- Network latency: Nagle's algorithm disabled on active interfaces and
  the TCP stack tuned (autotuning normal, RSS on, ECN off).

## Extreme / opt-in

Each of these is labelled with its trade-off in the UI: shader cache
cleanup, Windows Update cache, DISM component cleanup, Cloudflare DNS
(previous servers recorded), disabling SysMain, DiagTrack, extra services
(WSearch, MapsBroker, RetailDemo, Fax, RemoteRegistry), Xbox services,
telemetry scheduled tasks, GPU message-signaled interrupts (MSI mode),
removing pre-installed bloat apps for the current user (reinstallable from
the Microsoft Store), and purging the standby list before launching a game.

## Live tools

- **Painel ao vivo**: CPU, RAM, disk and process count updating every
  second, with a 60-second CPU graph.
- **Sessão de jogo**: raise the running game's process priority with all
  cores, hold 0.5 ms timer resolution while Swallow stays open, and purge
  the standby list before launching. Session-only; nothing is persisted.
- **Benchmark**: ~20-second synthetic CPU/memory/disk measurement with
  history, so before/after runs can be compared on the same machine. It is
  a consistency check, not a gaming FPS measure.
- **Analisar**: hardware, HAGS state, running overlays, top RAM consumers,
  startup count and cleanable temp size, without changing anything.

## What it deliberately does not do

- It never kills your processes and never touches WSL, Docker or virtual
  disks. Security features (Defender, firewall, UAC) stay on.
- No registry cleaner and no blind debloat script: every change is a named
  setting with its previous value recorded.
- Standby-list purging is opt-in and meant for before launching a game,
  never during play, where it would force disk re-reads and stutter.

## Revert

**Reverter ajustes** restores the last run exactly: registry values,
services, scheduled tasks, DNS servers, power settings and the previous
power plan (the created Ultimate Performance plan is removed). Backups,
state, logs and benchmark history live in `Documents\Swallow`. Deleted
temp files and removed Store apps do not come back automatically; the apps
reinstall from the Microsoft Store and the removed list is logged.

## Build

C# / .NET 8 WinForms, chosen because the deliverable is one native Windows
executable with no runtime dependency and direct access to the registry,
services and power plans. There is no `bun-update.yaml` automodule here:
there are no Bun or npm dependencies to update.

GitHub Actions builds on Windows and publishes `swallow.exe` to the release:

```powershell
dotnet publish src/Swallow/Swallow.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## License

MIT
