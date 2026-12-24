# ScreenDim
<img width="553" height="313" alt="image" src="https://github.com/user-attachments/assets/23fc6f99-e872-421d-bd26-e18fa001516b" />

A small Windows tray app for adjusting the brightness of all connected displays, in the spirit of Monitorian.

- **External monitors** via DDC/CI (VCP code `0x10`)
- **Laptop panels** via WMI (`WmiMonitorBrightness`)
- One slider per display, with real model names (e.g. "DELL S3225QC")
- **HDR switch** per display, shown only on HDR-capable displays (same as "Use HDR" in Windows Settings)
- **Link all displays** to move every display together
- Mouse wheel over a slider changes brightness in steps of 2
- Re-reads values each time the flyout opens, and re-detects displays on hot-plug or resume
- "Start with Windows" option in the tray menu

## Install

Download `ScreenDim.exe` from the [latest release](https://github.com/nyko99/screendim/releases/latest), put it in a
permanent folder and run it (64-bit Windows, no .NET needed). Windows may warn about an unknown publisher because the
file isn't signed. For autostart, tick "Start with Windows" in the tray menu.

To update, exit ScreenDim and replace the file.

To publish a new version, push a tag: `git tag v0.2.0`, then `git push origin v0.2.0`.

## Build & run

Requires the .NET 9 SDK.

```bash
dotnet run --project src/ScreenDim
```

Release build: `dotnet publish src/ScreenDim -c Release -o publish`

Tests (no display hardware needed): `dotnet test tests/ScreenDim.Tests`

Left-click the tray icon to open the flyout. Right-click it to refresh, toggle autostart, or exit.

## Troubleshooting

If a monitor doesn't show up, turn on **DDC/CI** in its on-screen menu. Some docks, KVMs, and
DisplayLink adapters don't pass DDC/CI through.

## Layout

| Path | Purpose |
| --- | --- |
| `Native/` | P/Invoke: monitor enumeration, DDC/CI (dxva2), DisplayConfig names |
| `Monitors/` | `IMonitor` with DDC and WMI implementations, plus `MonitorManager` for discovery |
| `ViewModels/` | Slider state, plus throttled background writes so dragging stays smooth |
| `MainWindow.xaml` | The flyout UI |
| `TrayIcon.cs` | Notification area icon and menu |
