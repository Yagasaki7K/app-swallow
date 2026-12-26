# Swallow

Safe Windows optimizer for gaming, in a single executable. Download
`swallow.exe` from the [latest release](https://github.com/Yagasaki7K/app-swallow/releases/latest),
run it, and click **Otimizar agora**. No installer and no .NET runtime to
install first: the executable is self-contained. The same executable is
kept in the [`release/`](release/) folder of this repository, and the
stable version is published as a GitHub Release.

The interface is in Portuguese.

## What it does by default

- Creates a system restore point and exports a registry backup before
  changing anything. If the restore point cannot be created (Windows allows
  one every 24 hours), Swallow asks before continuing.
- Deletes temporary files older than 24 hours and error reports older than
  7 days. Locked files are skipped, never forced.
- Flushes the DNS cache.
- Enables Windows Game Mode.
- Disables background game recording (Game DVR), which costs GPU and CPU
  while playing. The Game Bar overlay itself stays available.
- Enables hardware-accelerated GPU scheduling (takes effect after a restart).
- Switches to the built-in High performance power plan. On a laptop this
  uses more battery and runs hotter.

## Optional, off by default

Each of these has a real trade-off, so you opt in per run: shader cache
cleanup (games recompile shaders on next launch), emptying the Recycle Bin,
Windows Update cache cleanup, disabling mouse acceleration, visual effects
set to performance, disabling SysMain, and disabling DiagTrack telemetry.

## What it deliberately does not do

- It never kills your processes and never touches WSL, Docker or virtual disks.
- It does not "free RAM" by purging the standby list or trimming working
  sets. Cached memory is not waste: Windows releases it the moment a game
  needs it, and forcing it out makes games re-read data from disk and stutter.
  The Analyze button shows real memory, disk and startup numbers instead.
- No registry cleaner, no debloat script, no disabling security features.

## Revert

Every registry value, the previous power plan and any service start type are
recorded before they change. **Reverter ajustes** puts the last run back
exactly as it was. Backups, state and logs live in `Documents\Swallow`.

Deleted temporary files do not come back; they were disposable by definition.

## Build

C# / .NET 8 WinForms, chosen over a JavaScript stack because the deliverable
is one native Windows executable with no runtime dependency and direct access
to the registry, services and power plans. That is also why there is no
`bun-update.yaml` automodule here: there are no Bun or npm dependencies to update.

GitHub Actions builds on Windows and publishes `swallow.exe` to the release:

```powershell
dotnet publish src/Swallow/Swallow.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## License

MIT
