# custom-windows-taskbar

A macOS-style taskbar for Windows 11: always visible, floating over full-screen windows, with a blur that fades in
from its top edge instead of starting at a hard line.

| Piece | What it does |
|---|---|
| [`taskbar-overlay/`](taskbar-overlay) | Tray app. Keeps the taskbar visible while maximized windows still use the whole screen and slide under it. |
| [`translucenttb-fade/`](translucenttb-fade) | Patch for [TranslucentTB](https://github.com/TranslucentTB/TranslucentTB): the blur goes from none at the top of the taskbar to full at the bottom. |

## How it fits together

Windows normally offers two options:

- **Auto-hide on**: maximized windows use the full screen, but the taskbar disappears until you hover the bottom edge.
- **Auto-hide off**: the taskbar is always there, but it reserves its strip and maximized windows stop above it.

TaskbarOverlay gives you both at once. It turns auto-hide off (taskbar always shown, always on top) and tells Windows
that every monitor's usable area is the full screen, so maximized windows extend under the taskbar. The patched
TranslucentTB then blurs what is behind the taskbar, fading in so the page above doesn't end at a hard line.

## Setup

1. **TaskbarOverlay**: build and run it (see its README), then right-click its tray icon → **Start with Windows**.
   You do not need to touch Windows' own auto-hide setting: the app switches it off while active and restores your
   previous setting when you turn it off or exit.
2. **TranslucentTB with the fade**: build from source with the patch (see its README). Turn off the Store
   TranslucentTB's autostart so the two don't fight over the taskbar.
3. **TranslucentTB settings** (tray icon → Advanced → Edit settings, or start from
   [`settings.example.json`](translucenttb-fade/settings.example.json)):
   - `maximized_window_appearance.accent`: **`blur`**. The fade only applies to the blur effect, not acrylic.
     With TaskbarOverlay running, windows are usually maximized, so this is the state you see most.
   - `maximized_window_appearance.color`: **`#00000000`** for pure blur. Any other colour is a tint over the blur.
   - `blur_radius`: blur strength at the bottom edge (default `9`).
   - `desktop_appearance` / `visible_window_appearance`: `clear` keeps the taskbar fully see-through when nothing is
     maximized.

## Good to know

- **Cut to icons** (TaskbarOverlay right-click menu): the taskbar shrinks to two rounded islands, Start + apps and
  tray + clock. The rest of the strip is see-through and clickable. The blur then only shows behind the islands.
- **A button hidden under an island:** left-click the TaskbarOverlay icon to turn it off, click the button, then
  click the icon again.
- **Tray-app popups:** a popup positioned with `Screen.WorkingArea` will now open over the taskbar, because the work
  area is the full screen. Position it against the taskbar's real top edge instead (find the `Shell_TrayWnd` /
  `Shell_SecondaryTrayWnd` window rects).
- **After rebuilding TranslucentTB**, restart Explorer. Explorer keeps the previously injected blur code loaded until
  it restarts.
