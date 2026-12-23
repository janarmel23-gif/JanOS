# From Windows to Mac: what JanOS has, and what is missing

Made on 2026-12-23 from the source (`src/JanOSDesktop.cs`), `DEVELOPMENT_STATUS.md` and two pictures of a Mac: the Dock
with an app store window above it, and a file window with a sidebar and a grid of icons.

JanOS keeps its rules: Windows stays underneath, no protected file is changed, everything can be undone, and Apple's
names, logos and icons are not used. Icons that look like a Mac's are drawn by JanOS; other companies' apps keep their
own icon, on a rounded tile.

## The parts of a Mac

| On a Mac | In JanOS before | Plan |
|---|---|---|
| Menu bar, Control Center, Notification Center, widgets | Done | Choose which icons show; a Sound icon (step 6) |
| System Settings | Done (about 45 pages) | New choices for the steps below |
| Spotlight | Done: Search or Ask (Alt+Space) | - |
| **Dock look**: one frosted bar, every icon the same rounded square, close together, a red number on Settings | A see-through bar with Windows' own icons, all shapes and sizes | **Step 1** |
| **Dock apps**: files, apps, browser, mail, photos, calendar with today's date, reminders, notes, music, store, settings, Downloads, Trash | File Explorer, the apps pinned to the taskbar, Settings | **Step 2** |
| **Launchpad** | A small grid inside Search (Alt+1); the Windows key opened Windows' Start | **Step 3**: a full-screen Apps grid on the **Windows key** |
| **Finder** | Windows' File Explorer | **Step 4**: Files, JanOS's own file window (also on Windows+E) |
| **Quick Look** (Space on a file) | Missing | **Step 4** |
| **Mission Control and Spaces** | Windows' Task View | **Step 5**: Overview (Windows+Tab), with the desktops at the top |
| **Hot corners** | Missing | **Step 5** |

## Steps

All six are built. They were checked on one PC (Windows 11, one screen); see "Still missing" for the rest.

1. **Dock look.** Icons become rounded tiles of one size (`dock_icons=mac`, or `windows` for the old look). The bar is
   frosted: the wallpaper behind it, blurred and tinted. It gets smaller by itself when it would not fit the screen.
2. **Dock apps.** A Dock nobody changed gets the usual apps that are installed on this PC. A changed Dock stays as it is;
   Settings > Desktop & Dock has a button for it. The list it had is kept in `dock-before.txt`. Store apps get their
   real names, running dots and one icon, not two.
3. **Windows key.** Pressed alone it opens or closes the Apps grid; with another key (Windows+L, Windows+V...) Windows
   works as always. `win_key=start` gives it back to Windows' Start.
4. **Files.** Sidebar, back and forward, icons or list, search, sort, rename, copy, move, drag and drop, Trash with Put
   Back, Quick Look.
5. **Overview and hot corners.** All windows side by side; click one to go to it.
6. **Menu bar choices.** Wi-Fi, battery, Search and Sound icons on or off.

## Still missing after this

| On a Mac | Why it is not here yet |
|---|---|
| App Store window like the first picture | A module of its own: a catalog and installs through Windows' `winget`. Until then the Dock opens Microsoft Store |
| Force Quit window | JanOS opens Task Manager |
| Files: columns and gallery views, tabs | After the first version is used for a while |
| Widgets on the desktop, Dock and menu bar on every screen | Next |
| Shield dashboard | Next (see `DEVELOPMENT_STATUS.md`) |
| Red, yellow and green buttons on every Windows app | **Built**: JanOS lays its own over each app's buttons, without changing the app. Administrator apps and apps that do not tell where their buttons are keep Windows' ones |
| The front app's real menus in the menu bar | **Limit**: Windows apps do not share their menus. JanOS sends the usual keys |
| The Windows key while an administrator app is in front | **Limit**: Windows keeps keys for such apps from normal programs, so Start opens there |
| Messages, FaceTime, iCloud | **Limit**: Apple's services |
