# VistaDock Architecture

**VistaDock** follows a native-host + sandboxed-WebView2 architecture similar to KAROS, built on `.NET 10` (`net10.0-windows` / `WinForms` + Win32 P/Invoke), `WebView2`, `TypeScript`, and local atomic JSON configuration.

## 1. Module Responsibilities

```text
vistadock/
├── VistaDock.sln
├── config/default-config.json
├── assets/icons/                 # Fallback Vista-styled SVG icons
├── assets/themes/presets.json    # Glass appearance presets
├── src/
│   ├── VistaDock.Core/           # Pure domain config, atomic JSON store, layout math, fisheye curve, IPC allowlist
│   ├── VistaDock.Host/           # Win32 DWM glass backdrop, WebView2 host, Shell icon/launch COM, monitors, tray, Settings
│   └── VistaDock.UI/             # Offline TypeScript + CSS renderer (dockApp.ts, fisheye.ts, settingsApp.ts)
└── tests/
    ├── VistaDock.Core.Tests/
    └── VistaDock.IntegrationTests/
```

## 2. Native Window & Aero Glass Composition

1. **`GlassBackdropForm`**: Borderless `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_TOPMOST` window positioned immediately beneath `DockWindowForm`, clipped via `SetWindowRgn(CreateRoundRectRgn)` to the live glass shelf rectangle, and configured with `SetWindowCompositionAttribute` (`ACCENT_ENABLE_ACRYLICBLURBEHIND` / `ACCENT_ENABLE_BLURBEHIND`).
2. **`DockWindowForm`**: Hosts `WebView2` with `WEBVIEW2_DEFAULT_BACKGROUND_COLOR=00000000`, `DefaultBackgroundColor = Color.Transparent`, and `DwmExtendFrameIntoClientArea(MARGINS(-1))` so per-pixel alpha transparency renders crisp Aero highlights, shadows, icons, reflections, and tooltips over the DWM blur backdrop.
3. **Click-Through Outside Dock**: At rest, `DockWindowForm` applies `SetWindowRgn` strictly to the resting glass shelf bounds so clicks outside the rounded shelf pass directly to underlying windows and desktop icons. When hovered or dragging, the hit region expands smoothly to encompass magnified icons and tooltips, shrinking cleanly when leaving.
4. **Native Aero Context Menu (`AeroContextMenuForm`)**: GDI+ custom-painted Vista glass popup menu with `CS_DROPSHADOW`, icon gutter, and Aero selection highlight pills, clipped cleanly to monitor working areas so it is never cut off by dock window dimensions.

## 3. Taskbar Independence & Multi-Monitor Geometry

- `MonitorManager` reads `Screen.AllScreens`, per-monitor effective DPI via `GetDpiForMonitor`, and Windows taskbar geometry via `SHAppBarMessage(ABM_GETTASKBARPOS)` without modifying taskbar state or registry settings.
- `DockLayoutCalculator` anchors the dock to `WorkingArea` plus configurable `EdgeSpacing` and `TaskbarClearance` across `Top`, `Bottom`, `Left`, and `Right` edges and supports `single`, `all`, and `custom` multi-monitor modes.

## 4. IPC & Offline Security

- Local UI and assets load strictly from virtual hosts (`https://vistadock.local`, `https://vistadock-assets.local`, `https://vistadock-cache.local`, `https://vistadock-custom.local`).
- External navigations and popup windows are canceled (`NavigationStarting`, `NewWindowRequested`).
- All renderer messages are validated by `IpcValidator` against explicit action allowlists.
- Dropped File Explorer items arrive via WebView2 `CoreWebView2File` (`postMessageWithAdditionalObjects`).
