# JanOS Golden Gate: development status

**Golden Gate** is the name of JanOS's big release: a Mac-inspired desktop for Windows 10 and 11, with its own menu
bar, Dock, Search, Settings, Control Center and more, built from JanOS's own code. Windows stays underneath, stable
and secure. Its security part is **Golden Gate Shield**, which works with Microsoft Defender.

This file says what is done, what is being built, what is next, and what Windows does not allow. It is updated with
every change.

## How it is built

JanOS stays on the base it already has: no download, no runtime to install, and light on low-end PCs.

| Part | What it is | Where |
|---|---|---|
| Installer, commands, updates | PowerShell 5.1 (comes with every Windows 10 and 11) | `src/*.ps1`, `janos.cmd`, `JanOSSetup.exe` |
| Desktop: menu bar, Dock, Search or Ask, Settings, Control Center | C# (WinForms + GDI), built on the PC by the C# compiler of .NET Framework 4, which comes with Windows | `src/JanOSDesktop.cs` |
| Shield's watcher | C#, built the same way | `src/JanOSProtect.cs`, `src/protect.ps1` |
| Windowless task launcher | C# | `src/JanOSRun.cs` |
| Releases | GitHub Actions: checks on Windows Server 2022 and 2025, then the zip and JanOSSetup.exe with SHA-256 | `.github/workflows` |

Rules every part keeps:
- No protected Windows file is changed. Microsoft Defender, the firewall, UAC and SmartScreen are never turned off or bypassed.
- Every change can be undone (`janos uninstall`, restore point before the administrator part).
- Administrator rights are asked for only when Windows needs them.
- Nothing claims to work when it did not: a failed action says so.
- Apple's names, logos, fonts and pictures are not used. JanOS uses its own names: Search or Ask (not Spotlight),
  Golden Gate Shield (not XProtect), Files, Apps, Overview.

## Status by module

Legend: **Done**, **Building** (in this change), **Next**, **Limit** (what Windows does not allow).

### Desktop shell
| Feature | Status |
|---|---|
| Menu bar: JanOS menu, front app name, app menus (File, Edit, View, Window, Help), Wi-Fi, battery, clock | Done |
| Menu bar: Now Playing and timers | Done |
| Menu bar: calls and file transfers | Done. Limits: Windows does not tell about calls, so a call is a known calling app that uses the microphone (calls in a browser show only as microphone use); transfers are Files' own copies and moves, not Nearby Sharing's |
| Menu bar: double arrow for icons that do not fit, nine more icons, dragging them in from Control Center, moving them with Ctrl or Alt | Done. Limit: other apps' tray icons are not in it (Windows has no public way to read them) |
| Menu bar: hides always, on the desktop, in full screen or never; glass from clear to tinted | Done |
| Menu bar: privacy and protection icon (camera, microphone, location, administrator apps, protection that is off) | Done |
| Menu bar: Control Center (Wi-Fi, Bluetooth, Focus, Night Shift, brightness, volume, Lock Screen, Screenshot, Low Power) | Done |
| Control Center: animated (opens with a fade and grow, views cross-fade, switches and sliders glide); views for Wi-Fi (join networks), Bluetooth, Focus, Display, Sound (outputs) and Battery (apps using significant energy); Dark Mode, Cast, Zoom, Keyboard and Timer buttons | Done |
| Menu bar: Wi-Fi and battery icons open their own Control Center view | Done |
| Menu bar: logo can be a picture the user chooses (kept on the PC only) | Done |
| Menu bar: choosing which icons show (Wi-Fi, battery, Search), Sound icon | Done (Settings > Menu Bar) |
| Animations: own engine (ease-out and spring), Settings > Appearance > Animations: On, Like Windows, Off | Done |
| Minimizing a window: a photo of it is bent pixel by pixel into its Dock icon like a genie, and back out when the icon is clicked; Shift for slow motion; or a plain scale effect | Done. Off while Windows' own minimize animation is on. Windows minimized by the keyboard or by their app use Windows' live strips (30) instead of a photo |
| Red, yellow and green buttons on every app's windows, swiped to the left or right side, with size, color and order in Settings | Done. Limit: JanOS lays them over the app's own buttons; apps run as administrator, dialogs that belong to another window, and apps that do not tell where their buttons are keep Windows' ones |
| Dock: pinned and running apps, Downloads, Trash, frosted glass, rounded icons of one size drawn by JanOS or made from each app's own icon, unread number on Settings, the usual apps filled in once for a Dock nobody changed | Done |
| Dock: size, magnification, position (bottom, left, right), auto-hide, drag to reorder or remove, bouncing icons while apps open, open-app dots on/off, up to three recent apps | Done (Settings > Desktop & Dock; right-click the Dock) |
| Notification Center (from the clock): JanOS's own notices (timers, Protect, JanOS and Windows updates, disk almost full, Defender real-time off), unread dot, Clear All | Done. Limit: Windows lets only Store-packaged apps read other apps' notifications, so those stay in Windows' list (linked) |
| Widgets in Notification Center: Calendar, Weather (Open-Meteo, only with a chosen city), Clock, Battery, System, Storage, Security; chosen in Settings > Notifications | Done |
| Search or Ask: apps, files, settings, sums, timers, web questions | Done |
| Apps grid: all apps on the whole screen on the Windows key, pages, search, Windows' tools in one folder | Done. Limit: with an administrator app in front, Windows opens its own Start |
| Files: sidebar, icons and list, search, sort, rename, copy, move, drag and drop, Trash with Put Back, Quick Look, Applications, Recents | Done (first version). Next: columns, gallery, tabs |
| Right-click menus like a Mac's, on the desktop and in Files: Open With, Compress, Duplicate, Make Alias, Quick Look, Share, seven tag colors, Quick Actions (Rotate, Markup, Create PDF, Convert Image), Copy To, Move To, Common, Launch With, Screen Capture; Control-click as a choice | Done. Limits: Shift + right click or Show More Options gives Windows' own menu; other apps keep their own menus; tags are JanOS's own list, so a file moved by another app loses them; no Import from iPhone, Trim or Remove Background |
| Overview: all windows live, side by side (Windows+Tab); hot corners | Done. Limit: Windows' virtual desktop switching has no public API; JanOS uses Win+Ctrl+arrows |
| Several screens: menu bar on each, a Dock that comes to the screen in use, Apps, Overview, Search and windows on that screen, hot corners at the outer corners, full screen on one screen only, plugging in and out, Extend or Mirror | Done, **tested only with pretended screens** (the author's PC has one). Limit: on a screen with another scale Windows enlarges the bars, so they are a little softer |
| JanOS Lock Screen: PIN, fingerprint, face with a normal camera; locks by itself when inactive; Windows' own lock takes over after five wrong PINs or when anything interferes | Done, off until chosen. Limits: an ordinary window, not Windows' protected screen; a normal camera has no depth, so a head turn is asked for; fingerprint needs a finger added in Windows |
| Widgets on the desktop | Next |
| App store window; Force Quit window | Next (today: Microsoft Store and Task Manager) |
| The front app's real menus in the menu bar | Limit: Windows apps do not share their menus; JanOS sends the usual keys |

### JanOS Settings
| Page | Status |
|---|---|
| General, Software Update, Appearance, Desktop & Dock, Menu Bar, Search or Ask, JanOS Protect | Done |
| Wi-Fi, Bluetooth, Network, Battery, Accessibility, Displays (with Night Shift), Wallpaper, Notifications, Sound, Focus, Privacy & Security, Lock Screen, Users & Accounts, Keyboard, Mouse, About, Storage, Date & Time, Language & Region, Login Items | Done: inside the window, no jump to Windows Settings |
| Adding a Windows display language, Windows account name and picture, other users | Limit: done in Windows' own screens (JanOS links to them) |
| Power Mode on a PC that is not on Windows' Balanced plan | Limit: Windows applies it only with that plan; the page says so |
| Windows' password, PIN and Windows Hello | Limit: kept in Windows' own secure screens (JanOS never handles them; its lock screen has its own PIN) |
| Animated: pages slide and fade in (direction follows back/forward), the sidebar highlight glides, switches slide, scrolling glides, loading rows shimmer, dialogs drop in like sheets | Done |
| Search finds settings inside pages (about 60), opens the page and highlights the setting | Done |
| Apps (installed apps from Windows' list, Uninstall runs each app's own uninstaller) | Done |
| Trackpad (speed, touch, secondary click, tap to click, scrolling, zoom), through Windows' own touchpad setting | Done. Needs Windows 11 24H2; a click in the bottom left corner is not something Windows offers |
| Right-Click Menus: which parts and Quick Actions show, Control-click | Done |
| Red numbers in the sidebar, on rows and on Settings in the Dock: Windows updates that wait, a new JanOS, notices not seen yet | Done. Windows updates are looked up without the internet, every 6 hours |
| Windows Update page (waiting updates, sizes, history with Windows' own results, Install Now with an administrator prompt, Restart Now) | Done (Windows Update Agent) |
| Windows Settings opens JanOS Settings (Windows+I, links, the Dock): the same page, about 45 pages mapped; others get a page with Open in Windows Settings | Done (off in General). Limit: reads Windows Settings' English page names; in another Windows language pages without a match get the Open in Windows Settings page |

### Golden Gate Shield (security, with Microsoft Defender)
| Feature | Status |
|---|---|
| JanOS Protect: event-driven watcher, Defender's scanner on new programs, disguised files (also in ZIPs), harmful scripts and shortcuts, sign-in programs, hosts file, USB drives, check and allow a file, daily scan, page in Settings | Done, running on the author's PC. Where Defender's rule "Use advanced protection against ransomware" refuses the native shield (new and unsigned, as on that PC), JanOS leaves the rule alone, does not try that version again and runs the same shield as a script (about 150 MB of memory instead of 4). A code-signing certificate would let the native one run. USB drives not tested. Limit: Microsoft Defender does the real detecting; JanOS's own list has only the test file |
| Shield dashboard in Settings (Defender, firewall, last scan, history) | Next |
| Quarantine (list, put back, delete), audit log, archives, YARA-like rules | Done. Defender's own quarantine is handled through Defender only |
| Animated windows for scan, update, test, status and Defender's quick scan; no command window | Done |
| Signed signature updates with rollback; monthly security update task | Done and tested with a test key. Next: make JanOS's own key and publish the first signed list |
| Notices as banners at the top right | Done |

### Speed
| Feature | Status |
|---|---|
| Speed settings on every PC at install, with before and now | Done. Limit: it cuts background work, the hardware stays as fast as it is |
| App Nap for minimized apps | Done |
| JanOS Settings, Files and Quick Look change size at their edges and corners; Settings and Files keep it | Done |
| Low Power Mode: on battery by default, same look, most efficient power mode, sooner App Nap, fewer Dock checks | Done. How much longer the battery lasts is **not measured yet** |
| Quit unused apps on battery: chosen apps only, asked and never forced, with a notice | Done |
| Windows 10: JanOS Desktop at install | Installer path tested as a dry run (build 19045). **Not run on a real Windows 10 PC yet** |

### Updates and install
| Feature | Status |
|---|---|
| JanOS updates from its own GitHub releases, SHA-256 checked | Done |
| Update notice at sign-in and daily | Done |
| Code signing | Limit: needs a paid certificate; releases are SHA-256 checked |
| JanOSSetup.exe in 21 languages, uninstall, restore point | Done |

## Test results

| Date | What | Result |
|---|---|---|
| 2026-12-17 | Parse, ASCII, PSScriptAnalyzer (errors fail) | 0 problems, 0 errors |
| 2026-12-17 | Desktop builds with and without Windows' media controls; Settings test | pass |
| 2026-12-17 | Quit sent during start-up, 20 times | old build crashed 20/20, fixed build 0/20 |
| 2026-12-17 | Windows calls used by the new Settings pages (as a normal user) | Wi-Fi radio and network list: work; power settings write: works; screen warmth (gamma): works; brightness read: works; battery health (WMI): not available on this PC; Defender status: readable |
| 2026-12-17 | Every new Settings page and Control Center drawn in preview (off-screen) on a real PC | all 21 pages and Control Center show this PC's real Wi-Fi, Bluetooth, network, battery, screens, sound, privacy, users, storage and login items |
| 2026-12-17 | Quit sent during start-up, 20 times, with the Settings pages and Control Center added | 0/20 failed |
| 2026-12-17 | Control Center views (main, Wi-Fi, Bluetooth, Focus, Display, Sound, Battery) drawn off-screen on a real PC | all 7 show real data |
| 2026-12-17 | Animations running in hidden previews (pages, scrolling, Search, Control Center views) | no errors logged; frames stop when nothing moves |
| 2026-12-17 | Dock drawn off-screen at the bottom, left and right, small, and magnified under a test pointer | all correct; 5 ms a frame while magnifying on an Intel N150 |
| 2026-12-17 | Notification Center drawn off-screen with sample notices and with none | notices, unread dot, all 7 widgets with this PC's real calendar, battery, CPU, memory, disk and Defender/firewall/Protect state |
| 2026-12-17 | Windows Update, Apps and Windows Settings pages drawn off-screen | real update history (Defender intelligence updates), 46 installed apps with publisher, version and size |
| 2026-12-17 | Open-Meteo city search and forecast for a sample city | answers in the form JanOS reads |
| 2026-12-17 | Windows Update opened the Windows way (ms-settings:windowsupdate) with JanOS Desktop running | first build missed it (Settings was still starting); fixed build: Windows Settings closed, JanOS Settings opened at Windows Update |
| 2026-12-17 | Not yet tested by hand (Notification Center) | opening it from the clock, clearing notices, Weather with a city set, Install Now for Windows updates, Uninstall |
| 2026-12-17 | Not yet tested by hand (Dock) | magnification and hiding with a real pointer, dragging icons |
| 2026-12-17 | Not yet tested by hand (1.3.3) | the minimize animation on screen, choosing a logo picture |
| 2026-12-17 | Not yet tested by hand | joining a Wi-Fi network with a password, pairing a Bluetooth device, changing resolution (keep/revert), Night Shift through a night |
| 2026-12-23 | Right-click menu on the real desktop: new folder and typing its name, Create PDF, Duplicate, Quick Look, Share, Move to Trash, Show More Options; file actions on scratch files | works |
| 2026-12-23 | Window buttons on File Explorer, Terminal, System Information, Clock, Photo Viewer, Store, Paint, Calculator, Windows Security | right side or left side clean, no title covered |
| 2026-12-23 | All 32 Settings pages, Control Center, notices, Search, Overview drawn | five faults found and fixed (hidden network adapters, endless loading rows, memory size, highlighted search result, button color under another window) |
| 2026-12-23 | New JanOS Protect: dry scan of 2250 programs, 3 shield tests | no false alarm, tests pass; its start on this PC was blocked by Defender's ransomware rule |
| 2026-12-23 | New JanOS Protect again, with its search patterns in plain text | 3 shield tests pass; blocked by the same Defender rule, so the patterns are not the cause; the simple watch took over by itself, then the previous shield was put back |
| 2026-12-23 | Several screens, drawn with two and three pretended screens: Dock at the bottom and side, a screen taken away, screens rearranged | works; no second screen was there to try it for real |
| 2026-12-23 | Face files (YuNet, SFace) in Windows' machine learning on two sample photos: small, dark, tilted, turned | same person 0.64-0.96, two people 0.11 (0.50 needed); first photo check could be fooled by a turned photo of a tilted face, fixed: a photo now moves the nose by at most 0.07 (0.16 needed) |
| 2026-12-23 | JanOS Lock Screen on the real screen with a test PIN: Windows key, wrong PIN, right PIN; program ended while locked | held, opened with the right PIN, and the guard would have locked Windows. Camera: pictures arrive, but it was dark, so no real face was learned yet; fingerprint: no finger was added in Windows to try |
| 2026-12-23 | Script shield installed on the author's PC, where Defender refuses the native one | one Defender notice, none after a restart; test file caught by itself; one shield runs; 0 ms of processor time in 20 quiet seconds; about 150 MB of memory |
| 2026-12-23 | Whole project: 60 tests in one run, both builds, setup program, trial installs (Windows 10 and 11) and uninstall, 22 janos commands, all 32 Settings pages drawn | all pass. Fixed: a second native shield could start (its marker was cleaned up), a downloaded list was used by it without checking the signature, programs named as documents missed by the scan, scripts saved with 16-bit letters missed, `janos protect check` did not ask Defender where the native shield is refused, an update left the old shield running, a stuck janos command held Settings forever, uninstall left the PIN and face data |
| 2026-12-23 | Red numbers in JanOS Settings, with pretended notices and with this PC's own updates; all 61 tests; the built program searched for code nothing calls | all pass; 3 waiting updates found in 3 s without the internet; three unused members and one variable removed |
| 2026-12-23 | New menu bar (1.4.0): drawn off-screen wide, narrow, full of live items, clear and tinted; hiding, moving, removing and dropping icons driven by a test program on the real screen | works; fixed: live items ran over the app's name on a narrow screen. Not yet tested by hand: a real call, an administrator's app, dragging from Control Center with the mouse, hiding with a real pointer |
