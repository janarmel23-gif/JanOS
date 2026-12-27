# JanOS

[![Check](https://github.com/janarmel23-gif/JanOS/actions/workflows/check.yml/badge.svg)](https://github.com/janarmel23-gif/JanOS/actions/workflows/check.yml)

JanOS makes Windows 10 and 11 start and look like a Mac. It installs a clean boot logo with no spinning dots
and a fast startup. It sets up a macOS-style desktop with menu bar, Dock, Finder, Spotlight, Launchpad and the
Liquid Glass look, and adds Mac icons and a Mac-style sign-in screen. Everything is undone with one click.

![JanOS boot logo](docs/janos-boot-logo.png)

JanOS is a set of PowerShell scripts. It does not include other people's software. It downloads it while
installing, from the official releases, and checks each download's SHA-256 before running it
(see [Credits](#credits-and-licenses)).

## What you get

| Part | Windows 11 | Windows 10 |
|---|---|---|
| Boot logo instead of the Windows logo | yes | yes |
| Boot logo kept in place after Windows updates (boot guard) | yes | yes |
| No spinning dots under the logo | yes | yes |
| Fast Startup | yes | yes |
| A Windows restore point before anything changes | yes | yes |
| `janos` command: status, doctor, look, logo, update and more ([Commands](#commands)) | yes | yes |
| **JanOS Protect**: a light malware shield in the spirit of XProtect ([below](#janos-protect)) | yes | yes |
| A notice when a new JanOS release is out | yes | yes |
| Private folders: only apps you allow can change Documents, Pictures, Desktop... (Defender Controlled folder access) | yes | yes |
| Privacy report: which apps used the camera, microphone, location or screen, and when | yes | yes |
| Watch a web page and get a notice when it changes or shows a text (like Safari's *Notify Me*) | yes | yes |
| Speed settings, on by default: snappier menus and sign-in, less running in the background, undone with one command (`janos optimize off`) | yes | yes |
| **App Nap**: apps you minimized use less processor and memory until you open them again | with JanOS Desktop | with JanOS Desktop |
| **Low Power Mode**, on by itself on battery: looks the same, less runs in the background ([below](#faster-and-lighter)) | with JanOS Desktop | with JanOS Desktop |
| Light and dark mode by time of day, like the macOS *Auto* appearance | yes | yes |
| Mac keyboard shortcuts: Alt+C, Alt+V, Alt+Q... (with PowerToys) | yes | yes |
| Your own startup sound | yes | yes |
| **JanOS Desktop**: JanOS's own menu bar and Dock, light on a slow PC, updated with JanOS ([below](#janos-desktop)) | yes | yes |
| Mac desktop: menu bar with battery %, Dock, Finder, Spotlight, Launchpad, Mission Control ([credits](#credits-and-licenses)) | 22H2 or newer | optional, experimental |
| Look: **Golden Gate** (macOS 27: a smaller light-glass Dock, see-through menu bar, smaller desktop icons), **Tahoe** (Liquid Glass), **Fast**, or **automatic** (Fast on battery) | with the Mac desktop | with the Mac desktop |
| Liquid Glass from clear to tinted (`janos glass`), desktop icon size (`janos icons`) | with the Mac desktop | with the Mac desktop |
| Windows taskbar and desktop icons hidden at sign-in | with the Mac desktop | with the Mac desktop |
| Mac icons for folders, drives, Trash and file types | with the Mac desktop | with the Mac desktop |
| Mac-style sign-in and lock screen (AuthUX) | 24H2 or newer | no |

On Windows 10, JanOS installs its own **JanOS Desktop** (Windows 10 version 1809 or newer for everything in it). The
other Mac desktop is made for Windows 11, and JanOS offers it on Windows 10 only as a try.

The logo the PC maker shows in the very first second after power-on is part of the PC's own firmware (BIOS).
No safe tool can change it, and JanOS does not try. JanOS replaces the Windows logo that comes right after it.
See [Shorter maker logo](#optional-a-shorter-maker-logo) to make that first logo show for less time.

## Install

### Easiest: JanOSSetup.exe

Download **JanOSSetup.exe** from [Releases](https://github.com/janarmel23-gif/JanOS/releases/latest) and double-click it.
A setup wizard asks for your language, what to install and the look, then installs JanOS. It downloads the latest
JanOS release itself and checks its SHA-256 first. Run it again later to update JanOS or to uninstall it.

- **21 languages**: English (the default), Filipino, Español, Português (Brasil), Français, Deutsch, Italiano,
  Nederlands, Polski, Türkçe, Русский, Українська, Bahasa Indonesia, Tiếng Việt, ไทย, हिन्दी, العربية, 日本語, 한국어,
  简体中文, 繁體中文. Everything uses the language you pick, and `janos update` keeps it.
  (`install.cmd -Language de` does the same without the wizard.)
- It installs like a package: no terminal window opens. A progress bar shows each step (the download, the Mac
  desktop, the administrator part, ...); the only other thing you see is Windows asking for administrator rights.
- If Windows shows *"Windows protected your PC"*, click **More info** > **Run anyway**: the exe is not signed.
- Then follow steps 5 to 7 below. Nothing asks questions in Portuguese any more: JanOS installs the Mac desktop
  with its own unattended mode (everything, fonts, sounds, cursor, start at sign-in) and keeps its output in the log.
- JanOSSetup.exe also works from inside the extracted JanOS folder: then it installs those files instead of downloading.

To add a language, copy the `[en]` block in [`setup/languages.txt`](setup/languages.txt) (the wizard) and in
[`src/messages.txt`](src/messages.txt) (the installer window) and translate them.

### Quick install (one line)

Open **PowerShell** (Start menu, type `powershell`, Enter) and paste:

```powershell
irm https://raw.githubusercontent.com/janarmel23-gif/JanOS/main/get.ps1 | iex
```

It downloads the latest release, checks its SHA-256 and starts the installer, which asks before changing anything.
Then follow steps 4 to 7 below.

### Full install, step by step

**1. Before you start**

- Windows 10 or 11, 64-bit, on an account that can approve administrator prompts.
- The PC must start in **UEFI** mode. Check: Start > type `System Information` > *BIOS Mode* says *UEFI*.
  On *Legacy*, JanOS skips the boot logo and does the rest.
- **BitLocker / Device encryption** must be off for the boot logo: Settings > Privacy & security > Device encryption,
  or Control Panel > BitLocker. With it on, JanOS skips the boot logo, because Windows would ask for the recovery key.
- **Secure Boot** must be off for the boot logo. With it on, JanOS skips the logo
  ([why](https://github.com/Metabolix/HackBGRT/blob/master/shim.md)).
  Check: System Information > *Secure Boot State*.
- An internet connection. Close your other programs.

**2. Download**

- Click the green **Code** button > **Download ZIP**, or take `JanOS-<version>.zip` from
  [Releases](https://github.com/janarmel23-gif/JanOS/releases).
- Right-click the zip > **Extract All**. Do not run JanOS from inside the zip.

**3. Start the installer**

- In the extracted folder, double-click **install.cmd**.
- If Windows shows *"Windows protected your PC"*, click **More info** > **Run anyway**.
  It shows this for any new script that is not signed.

**4. Answer the questions** (all are asked first, then JanOS works on its own)

| Question | What it means |
|---|---|
| Download and install the Mac desktop? | Answer **y**. JanOS installs all of it (fonts, sounds, cursor, start at every sign-in) with no more questions. |
| Look: 1, 2 or Enter | **1 = Tahoe**: Liquid Glass, the newest macOS look. **2 = Fast**: plain, best for low-power PCs. Enter takes the suggestion for your PC. |
| Use the Mac-style sign-in screen? | Windows 11 24H2 or newer only. If it ever fails, press **Ctrl+Alt+Shift+W** twice to get the Windows one back. |
| Turn on JanOS Protect? | The malware shield ([below](#janos-protect)). **y** is the default. |
| Show a notice when a new JanOS release is out? | Checked at sign-in and once a day; it installs nothing by itself. |
| Start? | Shows the full list of what will change. **y** to go. |

**5. Click Yes** on the Windows administrator prompt. It appears once, for the restore point, boot logo,
startup and system icons. The restore point can take a minute.

**6. Wait for** *"JanOS is installed"*. It takes 2 to 10 minutes, more if the Mac desktop is downloaded.

**7. Restart the PC.** You should see the maker's logo for a moment, then the JanOS logo on black with no dots,
then the Mac-style sign-in screen and desktop.

Check everything any time, in a new PowerShell window:

```powershell
janos status
```

### Your own boot logo

The JanOS logo comes with JanOS: [`assets/boot-logo.png`](assets/boot-logo.png). To use your own picture:

- put it in the `assets` folder as **`my-boot-logo.png`** (or .jpg, .bmp, .gif) and run install.cmd, or
- run `install.cmd -BootLogo "C:\path\to\picture.png"`.

A white logo on a black background looks the most like a Mac. JanOS remembers your picture for later installs
and updates (`install.cmd -DefaultLogo` goes back to the JanOS logo). `my-boot-logo.*` is never uploaded to
GitHub (see `.gitignore`), so use only pictures you made or have the right to use if you share your copy.

### Installer options

```powershell
.\install.cmd -DryRun                 # show what would be done, change nothing
.\install.cmd -Yes                    # no questions, take the defaults
.\install.cmd -Look Tahoe             # or Fast, or Keep
.\install.cmd -SkipDesktop -SkipSignIn  # leave parts out; also -SkipBootLogo -SkipIcons -SkipFastStartup
                                       # -SkipRestorePoint -SkipProtect -SkipUpdateNotice -SkipOptimize
.\install.cmd -Yes -Include Protect     # put back a part left out last time (-Yes otherwise keeps it out)
```

### Optional: a shorter maker logo

In the PC's BIOS setup (restart and tap **Del**, **F2** or **Esc**, depending on the maker):

- **Fast Boot**: Enabled.
- **Quiet Boot** / **Show Logo**: whichever keeps the screen clean.

Leave Secure Boot and the boot order as they are unless you know you need to change them.

## Commands

After install, in any new PowerShell or Command Prompt window. There are also Start menu shortcuts in the **JanOS**
folder (status, doctor, uninstall). `janos help` lists them all.

| Command | What it does |
|---|---|
| `janos status` | What JanOS changed and whether each part still works |
| `janos doctor` | Finds what broke (Mac desktop not running, boot guard, icons, tasks...) and fixes it |
| `janos report` | A zip of the logs and settings on your Desktop, for a bug report. It also holds the Mac desktop's own logs and its newest freeze dumps, for a freeze or crash in the desktop itself (report those to its author) |
| `janos look goldengate` / `tahoe` / `fast` / `auto` | The desktop look. **goldengate** = macOS 27: a smaller light-glass Dock, a see-through menu bar and smaller desktop icons. **auto** = Fast on battery, and the look you had (Golden Gate or Tahoe) when plugged in |
| `janos glass clear` / `tinted` / `0`-`100` | Liquid Glass from clear to fully tinted, like the macOS 27 slider. With JanOS Desktop it sets the Dock's glass, at once |
| `janos icons small` / `smaller` / `default` | Size of the desktop icons |
| `janos appearance light` / `dark` | Light or dark mode for Windows and apps |
| `janos appearance auto 07:00 19:00` | Light by day, dark by night (times optional) |
| `janos accent blue` / `purple` / `pink` / `red` / `orange` / `yellow` / `green` / `graphite` / `default` | A Mac accent color for Windows itself: Settings, buttons, links, selections, Start. `default` puts the Windows one back |
| `janos logo "C:\path\picture.png"` | Change the boot logo without reinstalling; `janos logo default` for the JanOS logo |
| `janos sound "C:\path\sound.wav"` | Play your sound when you sign in; `janos sound off`, `janos sound play` to test |
| `janos keys mac` | Mac shortcuts (Alt is where Command is): Alt+C/V/X copy/paste/cut, Alt+Z undo, Alt+Shift+Z redo, Alt+A/S/F/W/T/N/P/R, Alt+Q quit. Uses Microsoft PowerToys (offered with winget if missing); your own remaps stay. `janos keys off` |
| `janos protect` | JanOS Protect status; also `on`, `off`, `scan`, `update`, `test` |
| `janos protect check "C:\path\file"` / `allow` | Look at one file now / leave a file you trust alone |
| `janos protect folders on` / `off` | Private folders: apps you have not allowed cannot change Documents, Pictures, Videos, Music, Desktop (one administrator prompt) |
| `janos protect folders allow "C:\path\app.exe"` | Let an app you trust change the private folders |
| `janos privacy` | Which apps used the camera, microphone, location or screen capture, and when (in use now is shown in yellow) |
| `janos watch add <url> ["text"]` | A notice when the page changes, or when the text shows up or goes away (checked at sign-in, 9:00 and 18:00); `janos watch list`, `janos watch remove <n>` |
| `janos optimize on` / `off` / `status` | Sign-in apps start without Windows' 10-second wait, menus open faster, no transparency (the Mac desktop's glass follows it) or window animations, Game Bar recording, Windows tips and web results in search stop running in the background. The installer turns it on by itself on a low-end PC (4 cores or fewer, or under 8 GB). `off` puts back each old value. `status` shows the memory JanOS and the Mac desktop use |
| `janos battery never` / `always` / `battery` / `adapter` / `low` | When JanOS Desktop's Low Power Mode is on: `battery` (the default) only on battery, `adapter` only on the power adapter, `low` at 20% battery or less |
| `janos desktop janos` / `janos desktop mac` | Which desktop runs: **JanOS Desktop**, JanOS's own menu bar and Dock ([below](#janos-desktop)), or the Mac desktop. The other one stays installed, so switching back is one command. `janos desktop` alone shows which one runs |
| `janos restart` | Close the desktop (JanOS Desktop or the Mac desktop) and open it again as your account: a stuck menu, a slow desktop. Also in the Start menu as **Restart JanOS** |
| `janos screenshot windows` / `mac` | `windows`: screenshots with the Windows Snipping Tool only, the lightest (the desktop's Mac screenshot tool stops running in the background). `mac`: its Mac tool again |
| `janos windows-update` | Checks Windows Update and installs what it offers, without opening Settings (one administrator prompt) |
| `janos update` | JanOS Update (also in the Start menu): the installed and newest versions of JanOS and of the Mac desktop, and installing what is newer (SHA-256 checked), keeping your choices. JanOS keeps the Mac desktop's updates: its own update notice and automatic install are off, a new official release of it shows in JanOS's notice, and JanOS puts its settings back after installing it |
| `janos update check` | Only say whether a new JanOS release is out |
| `janos update notify on` / `off` | The notice when a new JanOS release is out |
| `janos export` / `janos import <file.zip>` | Save your choices (look, glass, icon size, appearance, Protect, private folders, optimize, watched pages, shortcuts), boot picture and sound, and use them on another PC |
| `janos desktop remove` | Take the Mac desktop off this PC and keep the rest of JanOS: the Windows taskbar, Start menu, desktop icons and Windows icons come back (one administrator prompt for the icons). Updates then leave the desktop out; `install.cmd` brings it back |
| `janos uninstall` | Undo JanOS |

## JanOS Desktop

JanOS Desktop is JanOS's own menu bar and Dock, written for JanOS from scratch (`src/JanOSDesktop.cs`). JanOS builds
it on your PC with the C# compiler that comes with Windows, so it needs no download and every JanOS update from
[JanOS's GitHub](https://github.com/janarmel23-gif/JanOS/releases) updates it too. `janos desktop janos` turns it on
(the Mac desktop closes and stays installed); `janos desktop mac` goes back.

- **Menu bar**: see-through, with the wallpaper showing behind it; its text turns dark or light to stay readable. The
  JanOS menu (About This PC, JanOS Settings, Windows Settings, App Store, JanOS Update, Force Quit, Sleep, Restart,
  Shut Down, Lock Screen, Log Out), the name of the app in front with Hide and Quit, then **File, Edit, View, Window
  and Help** for that app (they send the app its usual keys: Ctrl+N, Ctrl+S, Ctrl+Z, Ctrl+C...). On the right: the
  time (click for notifications), Control Center, Search, Wi-Fi (or a cable symbol on a wired network), and the battery.
  - **More icons**: Sound, Bluetooth, Focus, Night Shift, Display, Dark Mode, Cast, Lock Screen and Screenshot. Drag a
    control from Control Center onto the bar, right-click it there, or choose in Settings > Menu Bar.
  - **Move them**: hold **Ctrl** or **Alt** and drag an icon along the bar, or off it to remove it.
  - **Double arrow**: when the icons do not all fit, the leftmost hide behind it. Click it to show them in place of the
    app menus, and again to hide them.
  - **Hiding**: Settings > Menu Bar > Automatically hide and show the menu bar: Always, On Desktop Only, In Full Screen
    Only (as before) or Never. Hidden on the desktop, it comes back when the pointer touches the top of the screen.
  - **Background**: Settings > Appearance > Glass makes the bar, like the Dock, clear to tinted; Show menu bar
    background makes it solid.
- **Search or Ask** (**Alt+Space**, or the magnifier in the menu bar): a big rounded panel in the middle of the screen.
  Empty, it shows what it can do. Type to find apps (Store apps too), settings pages, and your files and folders by
  name (from the Windows Search index, so answers come at once), each file with its type, size, date and folder.
  **Alt+1** shows all your apps as a grid of icons (type to narrow it), **Alt+2** only files, **Alt+3** only settings,
  **Alt+0** everything; Tab goes through them, or click the buttons under the search line. It also works
  sums (`12*7+1`, Enter copies the result) and starts timers (`timer 5`, `t 90s`, `timer 1.5h`). Up/Down and Enter
  open; Ctrl+Enter shows a file in its folder. The last line is **Ask**, which sends the question to the web. What you
  type stays on your PC until you choose Ask. Ask goes to a Bing search unless you set another address (see the
  settings below), for example a chat assistant you use: `ask=https://chatgpt.com/?q={q}` or
  `ask=https://www.perplexity.ai/search?q={q}`. While JanOS Desktop runs, Alt+Space no longer opens Windows' small
  window menu (right-click a title bar for it).
- **Live items in the menu bar**: **Now Playing** shows the song or video playing in any app that uses Windows' media
  controls (Spotify, a browser, Media Player...). Click it for Play/Pause, Next, Previous or Hide Now Playing. A
  **timer** from Search counts down next to it; click it to pause, add a minute or cancel. When it ends you hear a
  sound and see a notice. **Calls** show while Teams, Zoom, WhatsApp, Discord and similar apps use the microphone, with
  how long and Mute Microphone. **File transfers** show while Files copies or moves something.
- **Privacy and protection icon**: shows only when there is something to say: an app uses the camera (green), the
  microphone (orange) or your location (blue), an app runs as administrator and so can control the others, or Defender's
  real-time protection, the firewall or Windows' administrator question is off. Click it for the names.
- **Apps** (the **Windows key**): all your apps on the whole screen, over the blurred wallpaper. Type to find one, Enter or
  a click opens it; the wheel, the arrows or a drag turn the page. With another key (Windows+L, Windows+V...) the Windows
  key works as always. While an app run as administrator is in front, Windows opens its own Start instead.
- **Files** (the Dock, or **Windows+E**): JanOS's own file window, with a sidebar, icons or a list, search, rename, copy,
  move, drag and drop, and the Trash with Put Back. **Space** shows a quick look at a file. File Explorer is still there.
- **Right-click menus** like a Mac's, on the desktop and in Files: Open With, Move to Trash, Get Info, Rename, Compress,
  Duplicate, Make Alias, Quick Look, Copy, Share, seven **tag** colors, **Quick Actions** (Rotate, Markup, Create PDF,
  Convert Image), Copy To, Move To, Launch With and more. **Shift** with a right click, or Show More Options, gives
  Windows' own menu. Settings > Right-Click Menus chooses what is in them, and can make Control-click a right click;
  Settings > Trackpad has the secondary click, tap to click, speed and scrolling (Windows 11 24H2 or newer).
- **Window buttons**: red, yellow and green on the windows of your apps, over the ones Windows gives them (no app is
  changed). Red closes, yellow minimizes, green zooms; right-click green for Windows' snap layouts. **Swipe** them to the
  other side of a window by dragging them, or with two fingers. Settings > Desktop & Dock > Window Buttons: side, size,
  color and order. Apps run as administrator, and the few that do not tell where their buttons are, keep Windows' ones.
- **Overview** (**Windows+Tab**): all open windows side by side; click one to go to it. **Hot corners** can open it,
  Apps, the desktop and more (off until you choose them in Settings > Desktop & Dock).
- **Several screens**: every screen has the menu bar, with its own wallpaper behind it. The Dock is on one screen; hold
  the pointer at the edge of another screen for a moment and it comes over. Apps, Overview, Search, Settings and Files open on the screen
  you are using. A video or game that fills one screen hides the bar and Dock only there. Plugging a screen in or out
  works at once. **Settings > Displays**: Extend or Mirror, the menu bar on every display, the moving Dock, and
  resolution and refresh rate for each one. On a screen whose scale differs from the main one, Windows enlarges
  JanOS's bars, so they look a little softer there.
- **JanOS Lock Screen** (Settings > Lock Screen, off until you turn it on): the clock over your wallpaper on every
  screen, opened with a **PIN**, your **fingerprint** or your **face**. The Lock buttons, the JanOS menu and hot corners
  show it, and it can lock by itself after some minutes. Windows+L is always Windows' own lock.
  - *PIN*: 4 to 12 digits, kept only as a hash encrypted by Windows for your account (`lock.dat`).
  - *Fingerprint*: the fingers you added in Windows' sign-in options. Windows compares them; JanOS never sees a print.
  - *Face*: with a normal camera. Setting it up downloads two files from the OpenCV project (39 MB, once, checked by
    SHA-256). They run on your PC; no picture is kept or sent. By default you turn your head to the side it asks for,
    because a flat photo cannot do that. A video of you, or someone who looks very much like you, may still open it.
  - **How safe it is**: it keeps others off your desktop while you step away. It is a program, not Windows' protected
    screen. After five wrong PINs, when another window pushes itself in front, or if JanOS Desktop is stopped, Windows'
    own lock takes over, so your Windows account needs a password or PIN. Where strangers can reach the PC, use Windows+L.
  - *Forgot the PIN*: choose **Use Windows sign-in** on the lock screen, or **Reset** in Settings.
- **Dock**: frosted glass, every icon a rounded tile of the same size. A Dock you have not changed gets the usual apps
  that are on your PC (Files, Apps, browser, mail, photos, calendar, notes, music, store, Settings) once; the list
  before is kept in `dock-before.txt`. A dot under the open apps, open apps that are not kept in it after a line, and **Downloads** and the
  **Trash** (the Recycle Bin) at the end. Click to open or bring to the front; right-click for Keep in Dock, Remove
  from Dock and Quit, or Empty Trash (Windows asks first). Drag an icon along the Dock to move it, or away from it to
  remove it. **Settings > Desktop & Dock**: size, magnification, position (bottom, left or right), automatic hiding,
  bouncing icons while apps open, dots under open apps, and up to three apps you closed lately. The list is a plain
  text file you can edit: `%LOCALAPPDATA%\JanOS\dock.txt`.
- **JanOS Settings** (JanOS menu > JanOS Settings, or search for it): one window with a sidebar of colored icons and
  rounded pages. **General**, **Software Update** (your JanOS version, Check for Updates against JanOS's GitHub,
  the update notice), **Appearance** (Light, Dark or Auto; the Dock's glass with a live preview and a slider; the
  accent color), **Desktop & Dock**, **Menu Bar**, **Search or Ask** (Alt+Space on or off, and where Ask sends
  questions: Bing, Google, DuckDuckGo, ChatGPT, Perplexity or Copilot) and **JanOS Protect**. Wi-Fi, Bluetooth,
  Network, Battery, Accessibility, Displays (with Night Shift), Wallpaper, Notifications, Sound, Focus, Privacy &
  Security, Lock Screen, Users, Keyboard, Mouse, About, Storage, Date & Time, Language & Region and Login Items are
  JanOS's own pages too. Pages slide in, the sidebar's highlight glides and switches slide. Search in the sidebar also
  finds settings inside pages (type `bright`, `night`, `firewall`...): click one and its page opens with it highlighted.
  A red number says where something is new: Windows updates that wait, a new JanOS, or notices about a page you have not
  opened since. General and the Settings icon in the Dock show them together.
- **Resizing**: drag any edge or corner of JanOS Settings, Files or Quick Look. Settings and Files open with the size you
  left them; the green button makes them as big as the screen.
- **Control Center** (the switches icon in the menu bar): Wi-Fi, Bluetooth, Focus, Night Shift, brightness, volume,
  Now Playing and buttons for Lock Screen, Screenshot, Dark Mode, Low Power, Cast, Zoom, Keyboard and Timer. Click
  Wi-Fi, Bluetooth, Focus, Display, Sound or Battery for more: networks to join, devices, outputs, and the apps using
  a lot of energy. The Wi-Fi and battery icons in the menu bar open their part of it directly.
- **Notification Center** (click the date and time in the menu bar): JanOS's own notices (timers, JanOS Protect,
  JanOS and Windows updates, a disk almost full, Defender's real-time protection off), newest first; click one to
  open its page, or Clear All. A red dot after the clock means one you have not seen. Under them, **widgets**:
  Calendar, Weather, Clock, Battery, System (CPU and memory), Storage and Security (Defender, firewall, JanOS
  Protect). Choose them in Settings > Notifications > Widgets. Weather comes from Open-Meteo only after you choose a
  city there; JanOS sends the city's name once to find it, then only its coordinates, at most every 30 minutes while
  the widget shows. Windows lets only Store apps read other apps' notifications, so those stay in Windows' own list
  (Windows+N; there is a link at the top).
- **Windows Settings opens JanOS Settings**: Windows+I, the Dock's System Settings, and links from apps or Windows
  that open a Windows Settings page now show the same page in JanOS Settings (Windows Update, Display, Sound,
  Bluetooth, Apps, Privacy & security and about 40 others). JanOS reads which page Windows Settings shows (the page
  names Windows gives screen readers, in English), closes it and opens its own. A Windows page JanOS has no page for
  yet opens a page with **Open in Windows Settings**, which brings Windows Settings back at that page. Off in
  Settings > General.
- **Windows Update** in JanOS Settings (General > Windows Update): whether updates are waiting, their sizes, the
  update history with each result as Windows reports it, Install Now (Windows asks for administrator rights; the
  result comes as a notice) and Restart Now when Windows needs it. **Apps** (General > Apps): the installed apps,
  with Uninstall (each app's own uninstaller).
- **Animations**: menus, Control Center and Settings open and move smoothly, and a window you minimize pours into its
  icon in the Dock like a genie and comes back out the same way (hold Shift for slow motion). Settings > Appearance > Animations: **On**, **Like Windows** (follows Windows' animation effects)
  or **Off**. The minimize animation stays off while Windows' own minimize animation is on, so there are never two.
- **Your own logo**: Settings > Menu Bar > Logo > My picture puts a picture of your choice at the left of the menu bar
  instead of JanOS's J. It is copied to `%LOCALAPPDATA%\JanOS\logo.png` and stays on your PC. A one-color picture with
  a see-through background takes the menu bar's text color.
- **Light**: no measurable CPU while idle and about 50 MB of memory after Apps, Overview and Files were used. Nothing redraws on a timer that ticks every
  second (the clock redraws once a minute; a timer you start redraws its few digits each second while it runs), so it
  does not slow a weak PC. Now Playing changes only when Windows reports a change, so it does not poll. Light or dark follows Windows, and the
  highlight follows the accent color (`janos accent`). Maximized windows stop at the menu bar and above the Dock, and both hide for full-screen apps.
- The Windows taskbar is hidden while it runs and comes back when it quits (JanOS menu > Quit JanOS Desktop).
- **Settings** in `%LOCALAPPDATA%\JanOS\desktop.txt`, one `key=value` per line. JanOS Desktop reads the file again
  as soon as it changes, with no restart:

  | Key | What it does |
  |---|---|
  | `glass=0`-`100` | The Dock and the menu bar from clear to tinted (`janos glass` sets it) |
  | `nowplaying=0` | No Now Playing in the menu bar (its menu's Hide Now Playing sets it) |
  | `ask=https://...{q}...` | Where Ask sends a question; `{q}` stands for it. Only `https://` addresses are used |
  | `search_key=off` | Alt+Space does not open Search or Ask (the magnifier still does) |
  | `menubar=solid` | A plain menu bar instead of the see-through one |
  | `appmenus=0` | No File, Edit, View, Window and Help in the menu bar |
  | `win_key=start`, `overview_key=0`, `files=0` | The Windows key opens Windows' Start, Windows+Tab its Task View, and folders open in File Explorer |
  | `corner_tl`, `corner_tr`, `corner_bl`, `corner_br` | Hot corners: `apps`, `overview`, `desktop`, `notices`, `search`, `lock` or `display` |
  | `menubar_wifi=0`, `menubar_battery=0`, `menubar_search=0`, `menubar_sound=1` | Menu bar icons to hide, and the Sound icon. Also `=1` for `menubar_bluetooth`, `_focus`, `_night`, `_display`, `_dark`, `_cast`, `_lock`, `_screenshot` |
  | `menubar_order=search,sound,...` | The icons' order, from right to left |
  | `menubar_hide=always`, `desktop`, `fullscreen` or `never` | When the menu bar hides |
  | `settings_size=980x700`, `files_size=950x620` | The size JanOS Settings and Files open with, in pixels at 100%. Dragging their edges or corners sets it |
  | `quit_apps=chrome.exe\|...` | The apps that quit on battery after 20 minutes minimized (Settings > Battery > Quit unused apps on battery) |
  | `low_power=battery`, `never`, `always`, `adapter` or `low` | When Low Power Mode is on (`janos battery` sets it). JanOS notes the power mode from before in `low_power_was_battery` and `low_power_was_adapter` |
  | `menubar_calls=0`, `menubar_transfers=0`, `menubar_privacy=0` | No calls, file transfers or privacy icon |
  | `buttons=0`, `buttons_side=left` or `right`, `buttons_size=small` or `large`, `buttons_color=graphite`, `buttons_order=mac` | Window buttons: off, their side, size, color, and red first on the right side too |
  | `buttons_apps=` | The apps whose buttons you swiped, as `program.exe:left,...` |
  | `minimize=scale` | Windows shrink into the Dock without the genie curve |
  | `dock_icons=windows` | Windows' own icons in the Dock, not rounded tiles |
  | `dock_ends=0` | No Downloads and Trash at the end of the Dock |
  | `dock_size=28`-`96`, `dock_magnify=0` or a size | Dock icons in pixels (48), and their size under the pointer (0: no magnification) |
  | `dock_position=bottom`, `left` or `right`; `dock_autohide=1` | Where the Dock sits; it hides until the pointer touches the edge |
  | `menubar_all=0`, `dock_follow=0` | The menu bar only on the main screen, and the Dock stays on it |
  | `lock_janos=1`, `lock_idle=`, `lock_finger=0`, `lock_face=0`, `lock_turn=0` | JanOS Lock Screen: on, minutes until it locks by itself (0: never), and without fingerprint, face or the head turn |
  | `dock_bounce=0`, `dock_dots=0`, `dock_recents=0` | No bouncing icons, no dots under open apps, no recent apps |
  | `motion=on`, `windows` or `off` | Animations always, as Windows' animation effects say, or never |
  | `widgets=calendar,weather,...` | Notification Center's widgets, in order (`none`: no widgets) |
  | `weather_place=` | The Weather widget's city, as `name\|latitude\|longitude` (Settings > Notifications sets it) |
  | `settings_redirect=0` | Windows Settings stays Windows Settings (it opens JanOS Settings by default) |
  | `logo=` | Empty: JanOS's J. A path to a PNG: that picture (Settings > Menu Bar sets it) |

  JanOS Settings changes these for you.

It is new: the Mac desktop still has more (widgets on the desktop, an app store window, real blur behind the glass).
[docs/ROADMAP.md](docs/ROADMAP.md) lists what comes next.

## JanOS Protect

A light malware shield in the spirit of macOS XProtect. It works with Microsoft Defender, which stays in charge.

- **Signatures.** JanOS keeps a list of known bad files (their SHA-256, in [`rules/protect-rules.json`](rules/protect-rules.json)).
  When a program arrives or changes in Downloads, on the Desktop or in the Startup folder and matches, JanOS moves it
  to its quarantine and shows a notice. Defender's own signatures keep working underneath. The list can also hold rules
  written like YARA (a safe part of the language: texts, bytes, regular expressions, sizes and conditions).
- **Archives.** ZIP files are looked into in memory, also one inside another, with limits on size, number and ratio, so
  a "zip bomb" cannot fill the PC. Nothing is unpacked to the disk.
- **Trust.** The scan checks who signed a program and whether Windows still trusts that signature.
- **Quarantine.** A bad file is moved, never silently deleted. It is locked so it cannot run, with a note of where it was,
  why, when, and its SHA-256. JanOS Settings > JanOS Protect (or `janos protect quarantine`) lists the files; you put one
  back or delete it. A file that was changed in the quarantine is not put back. If moving fails, the Recycle Bin is used.
- **Audit log.** Everything JanOS Protect does is in `%LOCALAPPDATA%\JanOS\protect\audit.log`; each line carries a
  fingerprint of the one before, so `janos protect audit` sees a changed or missing line.
- **Defender's scanner, at once.** A program that comes from the internet, or is on a USB drive you plug in, is shown to
  Microsoft Defender's scanner when it arrives. What Defender calls malware goes to the quarantine.
- **Behavior.** Defender's behavior monitoring and cloud protection, plus JanOS's own warnings: a program dressed up as
  a document (by its name, `invoice.pdf.exe`; by what is in it; or inside a ZIP), a name with a hidden reversed
  character, a script or shortcut that switches Defender off, deletes backups or runs something straight from the
  internet, a new program set to start at sign-in, a hosts file that sends web addresses elsewhere, and a USB drive that
  wants to start a program by itself. These go to `%LOCALAPPDATA%\JanOS\protect\suspicious.log`.
- **Your word counts.** `janos protect check <file>` (or right-click > Common > Check with JanOS Protect) looks at one
  file now; `janos protect allow <file>` leaves a file you trust alone. Defender still decides for itself.
- **Remediator.** Once a day, when the PC is awake and nobody is using it: the signatures are updated, your folders are
  checked against them, and Defender runs a quick scan. It stops when you come back.
- **Signed updates.** A new signature list is used only when it comes over HTTPS, is signed with the key that came with
  JanOS (ECDSA P-256 with SHA-256), is newer, and passes a self test. The old list is kept: if something goes wrong JanOS
  goes back to it. Without a key (`rules/protect-key.txt`) nothing is downloaded, and the list that came with JanOS is
  used. `janos protect feed https://...` sets another address.
- **Monthly security update.** On the 15th of every month at 12:30 (after Microsoft's monthly updates; later if the PC was
  off), the Windows task *JanOS Protect Monthly Update* updates JanOS's list and Microsoft Defender's signatures, and
  tells you when Windows has updates waiting. It installs no Windows updates by itself. `janos protect monthly -DryRun`
  shows what it would do; `janos protect schedule off` turns it off.

In JanOS Desktop, **Settings > JanOS Protect** shows all of this as it happens: Scan Now, Windows Security Scan, Update
Signatures, Test the Shield and Status open a window with an animated shield, no command window. Hide leaves the work
running and a notice says how it ended; Stop ends it.

**Light on the PC.** The shield is a small native program, `JanOSProtect.exe`, that JanOS builds on your PC from
[`src/JanOSProtect.cs`](src/JanOSProtect.cs) with the C# compiler that comes with Windows (nothing prebuilt is
downloaded). It sleeps until Windows says that something changed: about 4 MB of memory and no CPU while nothing happens, against about 80 MB for a PowerShell
window. If the compiler is missing, or Windows does not let the program start, the same shield runs as an open script
instead, with the same protection; it also sleeps between events, but takes about 150 MB of memory. Microsoft Defender's rule *Use advanced protection against
ransomware*, where it is turned on, can refuse the native shield, because it is new and nobody signed it. JanOS leaves
that rule alone: it notes the answer in `protect.log`, does not try the same version again (so Defender does not keep
showing notices), and uses the script. Turning JanOS Protect off and on asks Windows once more.

**Private folders.** `janos protect folders on` turns on Defender's Controlled folder access: apps you have not allowed
cannot change Documents, Pictures, Videos, Music, Desktop and Favorites, which also keeps ransomware and AI agents out
of them. Windows shows a notice when it blocks an app; allow one you trust with `janos protect folders allow "C:\path\app.exe"`.
Uninstall puts the setting back as it was.

`janos protect test` puts a harmless test file in Downloads and checks that the shield moves it away.
JanOS's own list is short: Microsoft Defender does the real detecting, and JanOS Protect does not replace it. Keep Microsoft Defender's real-time protection on (`janos protect` shows it).

## Faster and lighter

JanOS keeps its own footprint small: the shield is a ~3 MB native program, the other parts are scheduled tasks that
run for a moment and exit (nothing else stays in memory), and the Remediator scan runs only when the PC is idle.
The installer turns on the Windows settings that make the PC feel quicker (`-SkipOptimize` leaves them out), all per
account and all undone by `janos optimize off`; an update of JanOS then leaves them off. JanOS notes how busy the PC was
before: `janos optimize status` shows before and now. These settings cut background work; they do not make the hardware
faster, and how much you notice depends on the PC.

**App Nap** (JanOS Desktop): an app whose windows have all been minimized for a minute, and that plays or records no
sound, runs on the processor's low-power settings, and Windows takes memory from it first when memory runs short. It
wakes at once when you open it. Terminals, code editors, virtual machines, recorders, meeting apps and AI assistants
never nap. Turn it off in Settings > Battery or with `app_nap=0`.

**Low Power Mode** (JanOS Desktop) saves battery without changing how JanOS looks: the glass, the Dock, the icons and the
animations stay. While it is on, the battery in the menu bar is yellow and

- Windows' power mode is its most efficient one, so the processor uses less power (heavy work can take longer). The mode
  you had comes back afterwards; battery and power adapter each keep their own.
- minimized apps nap after 15 seconds instead of a minute.
- the Dock looks for closed apps every 15 seconds instead of every 4.

**Quit unused apps on battery** (Settings > Battery) is off until you choose apps. In Low Power Mode on battery, an app
you chose is asked to quit once all its windows were minimized and it was silent for 20 minutes (time asleep does not
count). JanOS never forces it, so an app with unsaved work can ask what to do; a notice says what happened. Downloads in
that app stop, and an app that keeps running in the notification area after its window closes goes on running.

Low Power Mode is on by itself on battery. Settings > Battery > Low Power Mode has the choices of a Mac (Never, Always, Only on
Battery, Only on Power Adapter) and At 20% Battery. **Low Power** in Control Center turns it on or off until you plug the
charger in or out. Windows uses the power mode only with its Balanced power plan. The screen uses a lot of the battery and
JanOS does not dim it: Energy Saver, on the same page, is Windows' own and does.

 The **Fast** look is the lightest for the Mac desktop, and `janos look auto` uses it on battery.
On a low-end PC, JanOS picks Fast by itself, and its own sign-in work (update check, page
watch) waits 3 minutes so the desktop starts first. If screenshots lag, `janos screenshot windows`. Live desktop
widgets (clocks with seconds, weather) cost a little all the time: untick the ones you do not need in their menu.
If a click or a menu sometimes does nothing for a second, `janos optimize status` shows how often the desktop's own
interface stopped answering. Those stops happen inside the Mac desktop (on this kind of PC mostly while a clock widget
redraws); fewer clock widgets make them rarer, and `janos report` collects what its author needs to fix them.
`janos optimize status` shows how much memory the Mac desktop and JanOS Protect use.

JanOS does not touch Windows services, the page file, Defender or telemetry policies: those "tweaks" often break
updates or security for little gain.

## Not in JanOS

Some macOS 27 features need Apple's own apps or services and have no Windows equivalent JanOS could add: Siri and
Apple Intelligence, Safari's own features (Edge has vertical tabs: *Settings > Appearance*; and dark pages:
`edge://flags/#enable-force-dark`), Apple TV, Freeform, iCloud and the App Store. For parental controls use
[Microsoft Family Safety](https://www.microsoft.com/microsoft-365/family-safety).

## Uninstall

Double-click **uninstall.cmd**, run `janos uninstall`, or use Start menu > JanOS > *Uninstall JanOS*.
It puts back what JanOS changed, using what it noted at install: the Windows boot logo and dots, Fast Startup,
icons, sign-in screen, taskbar, JanOS Protect and private folders, the scheduled tasks and watched pages, light/dark
mode, the Mac shortcuts, the `janos optimize` settings, the `janos` command. It asks whether to remove the Mac desktop too. PowerToys, if JanOS installed it, stays (Settings > Apps).
The restore point stays in Windows, in case you want it.

## Troubleshooting

| Problem | Fix |
|---|---|
| The PC does not start | At power-on, open the boot menu (often **F12**, **F11** or **Esc**) and choose **Windows Boot Manager**. Then run uninstall.cmd. |
| The JanOS logo is gone after a Windows update | Restart once: the boot guard puts it back. `janos status` shows the last check. |
| The sign-in screen does not work | Press **Ctrl+Alt+Shift+W** twice, or Start menu > AuthUX > *Windows default sign-in screen*. |
| Something does not work any more | Run `janos doctor`. |
| Something else went wrong | Start > type `rstrui` > choose the restore point **Before JanOS**. |
| A part says "skipped" | The reason is printed next to it: Legacy BIOS, BitLocker, Secure Boot, or a Windows version too old. |

Logs: `%LOCALAPPDATA%\JanOS\install.log`, JanOS Protect's `%LOCALAPPDATA%\JanOS\protect\protect.log`, and the boot
guard's `C:\ProgramData\JanOS\guard.log`. `janos doctor` fixes most problems; `janos report` collects the logs.

## For maintainers: monthly updates

**New JanOS Protect signatures** (no release needed): add entries to `rules/protect-rules.json`, raise its `version`
(for example `2026.12.1` to `2027.1.1`), sign it with `tools\protect-sign.ps1`, and push the list and its `.sig` to
`main`. Every PC with JanOS Protect picks the list up within a day. The first time, `tools\protect-sign.ps1 -NewKey` makes
the key: the private part stays in Windows' key store on your PC and cannot be exported; the public part,
`rules/protect-key.txt`, goes into the next release. Use hashes from a source you trust, such as MalwareBazaar; a wrong
hash sends a good file to the quarantine.

The **Fast** look also turns off the desktop's opening zoom, genie effect (scale instead), glass menus and menu bar,
drawn shadows and moving backgrounds. Measured on a 4-core Intel N150, opening System Settings froze the desktop about
a second and held its opening animation 1.5 s; with Fast, neither happened in 4 of 4 tries.

**A new JanOS version**: publish a release as below. Every PC with the update notice shows a notification the same
day, and `janos update` installs it.

## For maintainers: publishing a release

1. Change `$JanOSVersion` in `src/common.ps1`, for example to `1.3.0`, and push.
2. Tag and push: `git tag v1.3.0` then `git push origin v1.3.0`.
3. The *Release* workflow builds `JanOS-1.3.0.zip` and publishes it. GitHub shows its SHA-256, and the one-line
   install, `janos update` and JanOSSetup.exe check it. It also builds **JanOSSetup.exe** (from `setup/`) on a Windows
   runner and adds it to the release. To try the wizard yourself: `powershell -ExecutionPolicy Bypass -File setup\build.ps1`.

Every push is checked by the *Check* workflow. It parses the scripts in Windows PowerShell 5.1, runs
PSScriptAnalyzer and the Pester tests (`tests/`), tests the boot logo, and dry-runs the installer on Windows Server 2022 (the Windows 10 path) and
2025 (the Windows 11 path).

If you publish JanOS under another GitHub name, change `$JanOSRepo` in `src/common.ps1` and the name in
`get.ps1`, `setup/JanOSSetup.cs` and this README.

## Credits and licenses

JanOS's own scripts and the JanOS logo are under the MIT License ([LICENSE](LICENSE)). JanOS uses, but does not include:

- **WacOS** by renzyxx, the Mac-style desktop: https://github.com/renzyxreal/WacOS.
  It has its own license: free for personal, non-commercial use, and it may not be redistributed.
  That is why JanOS downloads it from its official release on your PC instead of shipping it.
  The Apple fonts, sounds and cursors WacOS offers are downloaded by WacOS's own installer from their sources.
- **PowerToys** by Microsoft (MIT License), only for `janos keys mac`, installed with winget if you agree:
  https://github.com/microsoft/PowerToys
- **HackBGRT** by Lauri Kenttä (MIT License): https://github.com/Metabolix/HackBGRT
- **AuthUX** by the World Windows Federation (GPL-3.0), shipped inside the Mac desktop (WacOS):
  https://github.com/world-windows-federation/AuthUX

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). JanOS is not affiliated with Apple, Microsoft or the
authors above. Apple, macOS and Mac are trademarks of Apple Inc. No Apple logo, font, icon or sound is
included in this repository.
