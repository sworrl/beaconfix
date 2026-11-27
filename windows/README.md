# BeaconFix on Windows 11

This directory replaces the old frameless PyQt overlay with two native, memory-safe pieces:

1. **`BeaconFix.Desktop`** — a normal, resizable WPF window and tray app. It owns the live
   Wi-Fi scan, the BeaconFix fix, the interactive RF map, Windy maps/radar, webcams and the
   weather UI. Closing the window minimizes it to the tray; the data service keeps running.
2. **`BeaconFix.Widget`** — a real Windows 11 **Widgets-board provider**, packaged as MSIX and
   armed through `IWidgetProvider`/COM. The card is an Adaptive Card rendered by the Widgets
   board, updated from the same JSON snapshot the desktop app writes.

There is no Python in either path. The shared engine is **C# on .NET 8**; the only native
interop is Win32 (`wlanapi`, `ole32`) and the WinRT widget API, both marshalled by the runtime.

## Why Adaptive Cards

Windows 11 only accepts third-party Widgets-board content from packaged providers. The
supported surface is an Adaptive Card (HTML "web widgets" are EEA-only), so the board card is
deliberately a compact dashboard: fix/accuracy, current conditions, 8-hour strip, 5-day
summary, alerts, AQI/pollen, sun/moon, frost and the RainViewer nowcast. The interactive map,
Windy embeds and webcam player live in the desktop window and are one click away from the
card's **Open BeaconFix** action.

## Weather features (ported from the KDE Windy Weather widget)

| Feature | Desktop | Widget card |
|---|---|---|
| Open-Meteo current conditions, feels-like, wind/gusts, humidity/dew, pressure, precipitation, UV, visibility | yes | current + facts |
| Next-24-hours strip and 5-day summary | yes | 8 hours + 5 days (large) |
| NWS alerts (US), severity filter and notifications | yes | banner + facts |
| Open-Meteo air quality (US AQI), PM2.5/PM10/ozone and CAMS pollen | yes | facts |
| Sun rise/set, day length, moon phase/illumination | yes | footer |
| Frost/freeze/freeze-night outlook and notification | yes | footer |
| RainViewer radar mosaic, block-motion storm arrows, arrival/clearance text, 15-minute Open-Meteo fallback | yes | rain line |
| Windy radar + overlays (radar, satellite, wind, gusts, temperature, rain, accumulation, clouds, snow, pressure, humidity, waves) | yes (WebView2) | Windy action |
| Windy webcams near the fix | yes (API, optional key) | — |
| Windy point forecast (optional key) | yes | via snapshot |
| Internet forecast and NOAA Weather Radio shown side by side | yes | source facts (medium/large) |
| Units (imperial/metric), 24-hour clock, API keys, thresholds | yes | follows desktop settings |

Weather is no longer either/or: when both the internet and SpectraNode NWR answer, the
Forecast tab shows **Internet (Open-Meteo/Windy)** and **NOAA Weather Radio** cards together,
the main reading uses the internet forecast, and the radio card keeps the observed
temperature, NWR periods, synopsis and hazards. When the uplink is down the radio card and
the radio reading remain. The taskbar/big widget show both temperatures when they differ.

The UI background is an animated weather scene, not a flat tint: sun/glare when clear or hot,
moon and stars at night, drifting cloud layers, rain streaks, snow, lightning for storms, and a
red wash for active alerts. The same scene is rendered into the Widgets-board Adaptive Card's
generated PNG background. The taskbar widget uses the matching palette/gradient and condition
glyph.

Data sources and keys are the same as the KDE widget: Open-Meteo (no key), NWS (no key),
RainViewer (no key), Windy webcams/point forecast (optional key). Keys are stored in
`%LOCALAPPDATA%\BeaconFix\settings.json`.

## Optional LAN integration

BeaconFix works standalone using public Open-Meteo, NWS, RainViewer, BeaconDB, Apple Wi-Fi, and OpenStreetMap APIs. When optional self-hosted suite services are configured in Settings (or via `%LOCALAPPDATA%\BeaconFix\lan-hosts.json`), it can also use:

- **SpectraNode** (`GET /api/weather`, `GET /api/sensors`) for offline NOAA Weather Radio transcripts and a local fixed station anchor when GPS/Windows location is unavailable.
- **[Atlas](https://github.com/sworrl/atlas)** (`GET /tiles/...`, `/api/search`, `/api/health`, `/api/poi/...`, `/api/seed`) for self-hosted local map tiles, search, local HTTP relay (`127.0.0.1:8641`), and live POI publishing. Configure **Atlas LAN URL** and optional `X-Atlas-Key` in Settings (leave blank for public Esri/OSM/Nominatim endpoints).
- **Local hostname overrides (`%LOCALAPPDATA%\BeaconFix\lan-hosts.json`)**: keeps virtual-host names for TLS SNI while routing TCP directly to LAN IPs when local DNS does not resolve, and specifies the `homeSubnet` prefix used to detect when a laptop is physically on its home subnet instead of over VPN.

Location fallback order: **manual fixed location, surveyed Wi-Fi site anchor, local AP cache, BeaconDB/Google/WiGLE/Apple Wi-Fi, configured SpectraNode LAN sensor anchor, Windows location, last known BeaconFix state, IP geolocation**. Windows location is guarded against outlier Wi-Fi/IP jumps, and any site can be pinned from the map via **Set fixed**.

## Taskbar weather

`BeaconFix.Desktop` includes a native docked **taskbar weather widget** alongside the main window and tray app. It displays current temperature, condition icon, freeze risk warning badges, precipitation/next-hour countdown, and a cycleable info deck (Hi/Lo range + solar/daylight progress bar, 8-hour temperature sparkline, wind/gust/pressure trend, and active location/accuracy source) with scroll-wheel or timed auto-cycling, plus a hover flyout and settings dialog.

The third-party **Taskbar Widgets** community bridge in [taskbar-widget](taskbar-widget/README.md) is also included:

```powershell
.\windows\taskbar-widget\pack-taskbar-widget.ps1
# -> dist\windows-widget\com.falcontechnix.beaconfix.twidget
```

To hide Microsoft's built-in weather button and remove its Weather app:

```powershell
.\windows\replace-weather.ps1 -HideTaskbarWidgets -RemoveMicrosoftWeather
```

## Icons

All Windows surfaces use the canonical BeaconFix roundel from
`data/icons/beaconfix_high.png`, not the generic/radar placeholder:

- `windows/assets/beaconfix.ico` — multi-resolution app, taskbar, tray and shortcut icon.
- `windows/BeaconFix.Widget/Assets/*` — MSIX square/wide/splash/store logos.
- `windows/BeaconFix.Widget/ProviderAssets/*` — Widgets-board picker icon and preview.
- `windows/taskbar-widget/.../assets/icon.png` — taskbar community widget.

Rebuild them with `.\windows\tools\Generate-BeaconFixAssets.ps1`.

## Layout

```
windows/
  BeaconFix.Core/        state, weather maths, forecast shaping, alerts, AQI, sun/moon, nowcast, snapshot
  BeaconFix.Desktop/     WPF app: map, nowcast, forecast, webcams, settings, tray, Wi-Fi scan
  BeaconFix.Widget/      WinAppSDK widget provider, COM factory, Adaptive Card builder, MSIX manifest
  BeaconFix.Tests/       console test runner (99+ assertions ported from the KDE tests)
  tools/                 asset generator and developer certificate helper
  build-widget.ps1       build + pack + sign the MSIX
  install-widget.ps1     per-user desktop install and widget registration
  uninstall-widget.ps1
```

Runtime state is shared through:

- `%LOCALAPPDATA%\BeaconFix\widget.json` — the widget snapshot (atomic write).
- `%LOCALAPPDATA%\BeaconFix\settings.json` — units, keys, thresholds, notification bookkeeping.
- `L:\tmp\beaconfix-cmd.txt` or `%LOCALAPPDATA%\BeaconFix\cmd.txt` — desktop/daemon commands.
- `L:\tmp\beaconfix-live-state.json` (and the usual fallback paths) — read-only BeaconFix state.

## Build

Requirements: Windows 11 (Widgets board), .NET 8 SDK, and the Microsoft Edge WebView2 runtime
(preinstalled on current Windows 11). No Visual Studio is required.

```powershell
dotnet build windows\BeaconFix.Tests\BeaconFix.Tests.csproj -c Release
dotnet run   --project windows\BeaconFix.Tests\BeaconFix.Tests.csproj -c Release
dotnet build windows\BeaconFix.Desktop\BeaconFix.Desktop.csproj -c Release
.\windows\build-widget.ps1 -NoSign     # unsigned MSIX + loose layout
.\windows\build-widget.ps1            # also signs with the dev certificate
```

The repository's sandbox uses a local .NET SDK at `.tools\dotnet` and cached NuGet packages;
the scripts pick it up automatically when present and otherwise use `dotnet` from `PATH`.

## Install

```powershell
.\windows\install-widget.ps1 -StartApp
```

That publishes the self-contained desktop app to `%LOCALAPPDATA%\BeaconFix`, builds the widget,
registers the package for the current user, and optionally launches the app. Then press
**Win+W → Add widgets → BeaconFix**.

Per-user registration uses `Add-AppxPackage -Register` on the loose layout, which needs
Developer Mode (Settings → System → For developers). On a normal desktop, sign the MSIX with a
certificate you trust and use `Add-AppxPackage -Path dist\windows-widget\BeaconFix.Widget.msix`;
`build-widget.ps1` creates a self-signed developer certificate and signs with it when the
crypto profile is available. The certificate subject must stay `CN=Falcon Technix` to match the
manifest identity.

## Verify

```powershell
.\windows\BeaconFix.Tests\bin\Release\net8.0\BeaconFix.Tests.exe   # after building
```

The test suite covers WMO codes/icons, every Open-Meteo unit conversion, now-index selection,
24-hour strips, daily aggregation, frost thresholds/outlook, UV/visibility/AQI, pollen, the
location accuracy guard, nearest-city weighting, alert de-duplication, the Open-Meteo URL, tile
maths/compass and snapshot serialization.

For a quick card check without the Widgets board:

```powershell
$exe = "windows\BeaconFix.Widget\bin\Release\net8.0-windows10.0.18362.0\win-x64\BeaconFix.Widget.exe"
& $exe --cards dist\windows-widget\cards dist\windows-widget\sample-widget.json
```

## Notes and limitations

- The Widgets board cannot host arbitrary XAML, Qt or a WebView. The card is an Adaptive Card;
  the desktop window is the rich surface. Web widgets would need an EEA user and are not used.
- Widget updates are pushed when the desktop writes a new snapshot (every ~30 s) and when the
  board activates/resizes the card; the provider has a 20-second safety refresh.
- The desktop app reads the BeaconFix state that the daemon/tray already maintains. It does not
  run a second locator; it requests a fresh scan through the same command channel.
- The map uses the local tile server first and falls back to Atlas/Esri, exactly like the KDE
  widget. Without network access it shows the last cached tiles and the fix markers.
- WebView2 is only used for the Windy embeds; a missing runtime degrades to a message, not a
  crash.
