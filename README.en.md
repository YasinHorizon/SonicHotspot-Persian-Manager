# Sonic Hotspot Persian Manager

Windows desktop app to install, remove, manage and update Persian translation patches for Sonic games.

Project state: [STATUS.md](STATUS.md) · remaining work: [TODO.md](TODO.md) · Persian README: [README.md](README.md)

## Features (core is implemented and tested)

- Data-driven game catalog (`games.json`) – add games without changing code
- Game folder detection (Steam libraries, Epic Games) plus manual folder selection
- Patch packages (`manifest.json` + payload) with strict validation (zip-slip, path traversal, zip bombs, SHA-256 per file)
- Automatic backup before any change; uninstall and restore originals; files changed after install are preserved
- Crash recovery through a write-ahead install journal
- Patches and app updates from GitHub Releases, verified by SHA-256, HTTPS and GitHub hosts only
- Operation log and error report

The WPF UI (Persian, RTL, dark/light) is written and waiting for its first compile/run on Windows – see STATUS.md.

## Build & test

Requires the .NET 10 SDK (LTS).

```powershell
dotnet restore
dotnet build -c Release
dotnet test -c Release
```

## Package format

See [docs/PACKAGE_FORMAT.md](docs/PACKAGE_FORMAT.md) (Persian).

## Legal

No copyrighted games or files are stored in this repository – only the application source and authorized localisation packages.

## Patch creator tool

Use `tools/SonicHotspot.PatchBuilder` to build validated patch ZIPs, `manifest.json`, the Release `patches.json` index, and SHA-256 files. See [`docs/PATCH_BUILDER.md`](docs/PATCH_BUILDER.md) for instructions.
