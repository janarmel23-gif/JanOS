# JanOS roadmap

Where JanOS goes next, and why. The aim: **JanOS stands on its own.** Everything a person sees and uses comes from
JanOS's own code, comes from JanOS's own GitHub releases, and is updated by `janos update`. Third-party software stays
optional and is never changed or rebranded.

## Where things stand (December 2026)

Done since 1.2.9 (in the next release):

- **JanOS Desktop**, JanOS's own menu bar and Dock, written from scratch (`src/JanOSDesktop.cs`), built on the PC with
  the C# compiler that comes with Windows. `janos desktop janos` turns it on, `janos desktop mac` goes back.
  Measured in preview: no measurable CPU over 30 s idle, about 28 MB of private memory, quits in under 30 ms when asked.
- **Search or Ask** in JanOS Desktop (Alt+Space or the menu bar magnifier): apps, settings pages, files (Windows Search
  index), sums, timers, and Ask, which sends the question to the web only when chosen (`ask=` in `desktop.txt` picks where).
- **Live items** in the menu bar: Now Playing (Windows' media controls, event-driven, no polling) with Play/Pause/Next/
  Previous and Hide, and timers with a notice when they end.
- **A new look** for JanOS Desktop: a see-through menu bar whose text follows the wallpaper, app menus (File, Edit,
  View, Window, Help), Wi-Fi and quick-settings icons; a big rounded Search panel with tips, filter buttons
  (All, Apps, Files, Settings), an app grid (Alt+1) and file rows with type, size, date and folder; a glass Dock with
  Downloads and Trash at the end.
- **JanOS Settings**, a window with a sidebar and rounded pages: General, Software Update (Check for Updates against
  JanOS's GitHub), Appearance (Light/Dark/Auto, the Dock's glass with a live preview, accent colors), Desktop & Dock,
  Menu Bar, Search or Ask, JanOS Protect. Windows items open the right page of Windows Settings. Same idle cost:
  16 ms of CPU over 20 s, about 30 MB.
- `janos glass` sets the Dock's glass on JanOS Desktop at once; `desktop.txt` holds JanOS Desktop's settings and is
  read again when it changes.
- **JanOS Update** page (`janos update`): JanOS's version and the latest release on JanOS's GitHub, with the date.
  With JanOS Desktop, the desktop updates with JanOS. The Mac desktop's own update check and auto-install are off;
  JanOS installs its official releases only when asked.
- `janos accent`: Mac accent colors for Windows (blue, purple, pink, red, orange, yellow, green, graphite).
- The Fast look also turns off the Mac desktop's animations and glass, which caused most of the lag measured.
- `janos doctor` finds a Mac desktop that has no sign-in task (an install stopped part way), and makes the task.
- A reinstall of the Mac desktop keeps the settings the PC had (widgets, Dock...).

What the full system check found on the development PC:

| Finding | What it means | Done / next |
|---|---|---|
| The Mac desktop had no sign-in task | It did not start after a restart: its install was stopped at 18:50, before that step | Doctor check and fix added |
| The World Clock widget stopped the desktop's interface ~0.6 s every second | Clicks felt late everywhere | Widget turned off; JanOS Desktop has no per-second redraws at all |
| ~1 s stops at each minute change, inside the Mac desktop (clock redraw, DirectWrite) | A click now and then does nothing for a second | Only its author can fix it; JanOS Desktop draws text with GDI and redraws the clock once a minute |
| LibreHardwareMonitor.exe crashes at sign-in (5 times in 24 h) | Not part of JanOS | Update or remove it (Settings > Apps) |
| Startup apps: all off except Windows Security | Good | - |
| Defender on, signatures current; 79 GB free; 5.3 of 15.7 GB memory in use | Good | - |

## Phase 1: JanOS Desktop, the basics (next release)

- [x] Menu bar: JanOS menu, front app name with Hide/Quit, battery %, date and time
- [x] Dock: pinned apps, open apps, running dots, Keep in Dock / Remove / Quit, a plain-text list
- [x] Takes its screen space like the taskbar did; hides for full-screen apps; hides the Windows taskbar
- [x] Light/dark from Windows, accent color from `janos accent`
- [x] `janos desktop janos|mac`, sign-in task, doctor checks, status, update page, uninstall
- [ ] Try it on the PC for a week, then make it the default for new installs on low-end PCs

## Phase 2: JanOS Desktop, everyday use

- Control Center from the menu bar: Wi-Fi, Bluetooth, volume, brightness, dark mode, Focus (Windows' own settings)
- Notification Center: the Windows notifications, opened from the clock (today: Windows' own panel)
- Launchpad: all apps in a grid, from the Start menu's list
- [x] Search: apps, settings and files, with Windows Search underneath (Search or Ask, done)
- File contents in Search (Windows Search can do it; slower, so only after a pause in typing)
- Dock: drag to reorder and drag apps in, Store apps with their real icons and running dots, a magnify effect that
  stays off on low-end PCs, auto-hide
- Menus in the 21 languages of `messages.txt`
- Several screens: the menu bar on each one

## Phase 3: polish, still light

- Widgets that redraw once a minute at most (clock, calendar, weather, battery), never every second
- Hot corners and Mission Control (Win+Tab) from the menu bar
- JanOS's own wallpapers (original pictures, made for JanOS)
- Window layouts from the menu bar (Windows Snap underneath)

## Phase 4: JanOS Settings, a window instead of commands

- Started: the JanOS Settings window has General, Software Update, Appearance, Desktop & Dock, Menu Bar,
  Search or Ask and JanOS Protect, and opens from the JanOS menu and from Search
- Next: optimize, privacy, boot logo and Mac shortcuts pages; JanOS Update with a progress bar inside the window;
  a Start menu entry; the `janos` command stays for scripts

## Phase 5: JanOS on its own

When JanOS Desktop does what people use the Mac desktop for:

- JanOS's own icon set for folders, drives and file types (drawn for JanOS, or one with a license that allows it)
- JanOS's own sign-in screen look, and an open font with a license that allows shipping it (for example Inter, OFL)
- The installer offers JanOS Desktop first, and the Mac desktop as an extra
- The Mac desktop is never removed from anyone's PC without asking

## macOS 27 features: what JanOS has, and what it cannot have

From the list of macOS 27 features asked for in December 2026. JanOS builds what a Windows PC can really do, and says
plainly what it cannot.

| macOS 27 feature | In JanOS |
|---|---|
| One bar for search and questions | **Search or Ask** (Alt+Space). Answers to questions come from the web service you choose (`ask=`); JanOS has no AI of its own |
| Live items in the menu bar (music, timers) with hiding per item | **Now Playing** and **timers**, each can be hidden. Calls and file transfers: not yet (Windows gives apps no shared API for them) |
| Transparency slider | `janos glass 0-100` (Mac desktop's glass, or JanOS Desktop's Dock) |
| Notify me when a page changes | `janos watch add <url>` |
| Adaptive dark mode | `janos appearance auto` (light by day, dark by night) |
| Ultrawide screens | JanOS Desktop's bars fit any width; several screens are in Phase 2 |
| A built-in assistant that knows your screen and acts across apps (bulk actions in mail, messages, photos) | Not possible: it is Apple's on-device AI. On Windows: Copilot (Win+C), or Ask in JanOS sending to the assistant you use |
| Right-click an image to identify it | Not in JanOS. On Windows: Snipping Tool > Visual search with Bing, or Copilot |
| Writing tools | Not in JanOS. On Windows: Copilot, Word's editor; Ask can send text to an assistant |
| Photo clean-up and image generation | Not in JanOS. On Windows: Photos > Generative erase, Paint > Cocreator / Image Creator |
| Assistant languages | Not applicable (JanOS has no assistant); JanOS's own text is in 21 languages |
| Browser vertical tabs, tab groups | In Edge (vertical tabs, tab groups) and Chrome (tab groups); not JanOS's to change |
| Passwords app auto-lock | Windows Hello and your password manager's own lock; JanOS never handles passwords |
| Family controls | Microsoft Family Safety (Settings > Accounts > Family) |
| iCloud shared albums, Apple hardware support | Not possible on Windows (iCloud for Windows covers photos and passwords) |

## Budgets every release must keep

| | Budget | How it is checked |
|---|---|---|
| JanOS Desktop idle CPU | under 1% of one core | preview measured over 30 s |
| Response to a click | under 16 ms (one frame) | the interface thread answers `WM_NULL` pings |
| JanOS Desktop memory | under 60 MB private | preview measured |
| Install on a low-end PC | under 5 minutes | dry run plus a real run on a test PC |
| Nothing new runs every second | - | code review |

## Rules that do not change

- **WacOS** (the Mac desktop) is by renzyxx, under its own license: personal, non-commercial use, no changes, no
  redistribution. JanOS only downloads its official releases (SHA-256 checked), runs its own tools and edits its
  settings file. JanOS never ships it, changes its files, renames it or points its updater elsewhere.
- **Apple**: no Apple logo, font, icon, wallpaper or sound in JanOS. Names like "Dock" and "menu bar" describe what a
  part does; JanOS's own mark is the J badge.
- JanOS code is MIT-licensed and written for JanOS.
