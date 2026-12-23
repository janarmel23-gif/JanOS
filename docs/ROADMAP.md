# JanOS roadmap

Where JanOS goes next, and why. The aim: **JanOS stands on its own.** Everything a person sees and uses comes from
JanOS's own code, comes from JanOS's own GitHub releases, and is updated by `janos update`. Third-party software stays
optional and is never changed or rebranded.

What is built, and what is being built, is in [DEVELOPMENT_STATUS.md](../DEVELOPMENT_STATUS.md). This page has only what
comes later.

## JanOS Desktop

- Widgets on the desktop itself, redrawn once a minute at most, never every second
- An app store window: a catalog, with installs through Windows' `winget`
- Files: columns and gallery views, tabs
- A Force Quit window (today JanOS opens Task Manager)
- File contents in Search (Windows Search can do it; slower, so only after a pause in typing)
- The desktop's menus and JanOS Settings in the 21 languages of `messages.txt`
- JanOS's own wallpapers (original pictures, made for JanOS)

## JanOS Protect

- A shield dashboard in JanOS Settings: Defender, firewall, last scan, history
- JanOS's own signing key, and the first signed list
- A code-signing certificate, so Windows accepts the small native shield on every PC

## JanOS on its own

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
| Live items in the menu bar (music, timers) with hiding per item | **Now Playing**, **timers**, **calls** (a calling app that uses the microphone) and Files' own **file transfers**, each can be hidden except timers |
| Transparency slider | `janos glass 0-100` (Mac desktop's glass, or JanOS Desktop's Dock and menu bar) |
| Notify me when a page changes | `janos watch add <url>` |
| Adaptive dark mode | `janos appearance auto` (light by day, dark by night) |
| Ultrawide screens | JanOS Desktop's bars fit any width, and it works on several screens |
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
