# TaskbarOverlay

Windows tray app: taskbar always visible, maximized windows still use the full screen (they go under the taskbar),
like auto-hide's layout without the hiding.

- Turns taskbar auto-hide off, then sets every monitor's work area to its full bounds (`SPI_SETWORKAREA`).
- Re-applies when Explorer resets it (display change, settings change, Explorer restart, plus a 3 s check).
- Already-maximized windows are stretched to the new size.
- Left click on the tray icon toggles on/off, e.g. to reach a button hidden under the taskbar.
- Right click: Overlay taskbar / Start with Windows / Exit.
- Off or Exit restores the previous auto-hide setting.
- Icon: thin monochrome screen outline in Windows 11 tray style. White on a dark taskbar, black on a light one,
  dimmed when off.

Note: the work area is set without broadcasting the change, because the broadcast makes Explorer re-reserve its strip
immediately.

## Build

```
build.cmd
```

Uses the C# compiler bundled with Windows (.NET Framework 4.x), no SDK. Output: `bin\TaskbarOverlay.exe`.

`TaskbarOverlay.exe --preview <folder>` writes the tray icons as PNGs (16/24/32 px, on/off, light/dark) for checking
the design.
