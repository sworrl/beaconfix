# BeaconFix Weather for the Windows 11 taskbar

This is a **Taskbar Widgets** community package. Windows itself does not provide a supported
API for a third-party app to draw the live weather badge inside the taskbar's Widgets button;
[Taskbar Widgets](https://github.com/pfcdev/TaskbarWidgets) is the open-source runtime that
exposes that private XAML surface. The package here is BeaconFix's content for it.

## What it shows

- BeaconFix icon, `71°F Mostly sunny`, place, and the short rain/alert line on the taskbar.
- Click to expand a 430×250 card with current conditions, wind/humidity/pressure, rain nowcast,
  the first alert, the weather source (`NOAA Weather Radio · SpectraNode` or Open-Meteo), and
  **Open BeaconFix**.
- It reads the same `%LOCALAPPDATA%\BeaconFix\widget.json` snapshot as the Windows 11 Widgets
  board card. No network calls of its own and no extra credentials.

## Build the package

```powershell
.\windows\taskbar-widget\pack-taskbar-widget.ps1
# -> dist\windows-widget\com.falcontechnix.beaconfix.twidget
```

## Install

1. Install **Taskbar Widgets** (Windows 11 x64) from
   [github.com/pfcdev/TaskbarWidgets/releases](https://github.com/pfcdev/TaskbarWidgets/releases).
2. Open its notification-area icon → **Open Settings** → **Community** → install
   `com.falcontechnix.beaconfix.twidget` (build it first with the script above).
3. Review its single required permission: `system.fullAccess`, because a native process
   provider runs PowerShell under your user. It reads only the BeaconFix snapshot and starts
   only `BeaconFix.Desktop.exe`.
4. Enable **BeaconFix Weather** in the widget library, then drag it to the bottom-left of the
   taskbar.
5. Run `.\windows\replace-weather.ps1 -HideTaskbarWidgets` to hide Microsoft's Widgets/weather
   button so there is one weather control, not two. (Optional; some users keep both.)

## Notes and risks

- Taskbar Widgets is beta software and integrates with private Windows 11 XAML surfaces. A
  Windows update may temporarily break it; the widget runtime disables itself rather than
  forcing an unstable layout. This is the trade-off for having weather in Microsoft's taskbar
  slot without patching signed Windows packages.
- The package has no network permission. It reads the local snapshot and launches BeaconFix.
- Microsoft's live taskbar weather badge cannot be redirected to a third-party provider; this
  package replaces the *visual slot* through the Taskbar Widgets runtime. The native Windows 11
  Widgets-board card (`BeaconFix.Widget`) remains the supported, no-extra-runtime option.
