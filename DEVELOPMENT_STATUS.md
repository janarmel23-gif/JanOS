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
| Menu bar: Control Center (Wi-Fi, Bluetooth, Focus, Night Shift, brightness, volume, Lock Screen, Screenshot, Low Power) | Done |
| Dock: pinned and running apps, Downloads, Trash, glass | Done |
| Dock: size, position left/right, magnify, auto-hide, drag to reorder | Next |
| Notification Center | Next. Limit: Windows lets only Store-packaged apps read other apps' notifications; JanOS can show its own notices and the calendar, and open Windows' list |
| Search or Ask: apps, files, settings, sums, timers, web questions | Done |
| Apps grid (all apps, search, recently installed) | Next (Search's Alt+1 grid is the start) |
| Files (file manager) | Next |
| Overview (all windows), workspaces | Next. Limit: Windows' virtual desktop switching has no public API; JanOS can use Win+Ctrl+arrows |
| Widgets, multiple monitors | Next |

### JanOS Settings
| Page | Status |
|---|---|
| General, Software Update, Appearance, Desktop & Dock, Menu Bar, Search or Ask, JanOS Protect | Done |
| Wi-Fi, Bluetooth, Network, Battery, Accessibility, Displays (with Night Shift), Wallpaper, Notifications, Sound, Focus, Privacy & Security, Lock Screen, Users & Accounts, Keyboard, Mouse, About, Storage, Date & Time, Language & Region, Login Items | Done: inside the window, no jump to Windows Settings |
| Adding a Windows display language, Windows account name and picture, other users | Limit: done in Windows' own screens (JanOS links to them) |
| Power Mode on a PC that is not on Windows' Balanced plan | Limit: Windows applies it only with that plan; the page says so |
| Password, PIN and Windows Hello | Limit: kept in Windows' own secure screens (JanOS never handles passwords) |
| Trackpad, Apps | Next |
| Windows updates inside Software Update | Next (Windows Update Agent; installing needs administrator rights) |

### Golden Gate Shield (security, with Microsoft Defender)
| Feature | Status |
|---|---|
| JanOS Protect: watcher, scans, signatures, Defender status | Done (`janos protect`) |
| Shield dashboard in Settings (Defender, firewall, last scan, history) | Next |
| Quarantine view | Next. Defender's quarantine is handled through Defender only |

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
| 2026-12-17 | Not yet tested by hand | joining a Wi-Fi network with a password, pairing a Bluetooth device, changing resolution (keep/revert), Night Shift through a night |
