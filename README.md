# VistaDock

A native Windows Vista Aero-glass desktop dock for Windows 11 inspired by classic RocketDock, built with `.NET 10`, Win32/DWM composition, Windows Shell COM APIs, `WebView2`, and offline `TypeScript`/`HTML`/`CSS`.

## Features

- **Top-Edge Default & All Four Screen Edges**: Anchors smoothly at the top edge out of the box, or switch between `Top`, `Bottom`, `Left`, and `Right` (plus drag-to-reposition).
- **Authentic Vista Aero Glass**: Dual-layer native DWM blur backdrop (`SetWindowCompositionAttribute` + rounded `SetWindowRgn`) paired with glossy translucent glass sheen, illuminated inner bevel, and configurable presets (`Classic Aero Blue`, `Dark Aero Glass`, `Clear Glass`, `Frosted Glass`, `Custom`).
- **RocketDock Fisheye Magnification**: Smooth 60 FPS `requestAnimationFrame` distance-based cosine bell curve with neighbor spreading, hover lift, click bounce, launch bounce, and 0% idle animation overhead.
- **Three Out-of-the-Box Sections**: **Default Apps** (`File Explorer`, `Settings`, `Recycle Bin`, verified default `Browser`), **Apps**, and **Files** — plus unlimited custom sections, rename, collapse, reorder, and Aero separators.
- **Native Shell Integration**: High-res 32-bit ARGB icon extraction (`IShellItemImageFactory`), `.lnk` resolution (`IShellLinkW`), File Explorer drag-and-drop (`CoreWebView2File`), Run as Administrator, Open File Location, native Windows Properties, running process indicators, system tray, auto-hide, fullscreen suppression, and multi-monitor DPI support.
- **Taskbar Independent & Offline**: Never hides, replaces, or alters the Windows taskbar. Zero telemetry or network requests.

## Quick Commands

```powershell
# Run in development
.\scripts\run-dev.ps1

# Check environment / monitors / WebView2
.\scripts\run-dev.ps1 -CheckEnvironment

# Run unit + integration tests
.\scripts\test.ps1

# Build standalone win-x64 release
.\scripts\build-release.ps1
```

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
