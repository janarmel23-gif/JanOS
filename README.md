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
| `janos` command: status, look, update | yes | yes |
| Mac desktop: menu bar with battery %, Dock, Finder, Spotlight, Launchpad, Mission Control ([WacOS](https://github.com/renzyxreal/WacOS)) | 22H2 or newer | optional, experimental |
| Look: **Tahoe** (Liquid Glass, real glass) or **Fast** | with WacOS | with WacOS |
| Windows taskbar and desktop icons hidden at sign-in | with WacOS | with WacOS |
| Mac icons for folders, drives, Trash and file types | with WacOS | with WacOS |
| Mac-style sign-in and lock screen (AuthUX) | 24H2 or newer | no |

On Windows 10, JanOS always gives the Mac-like startup. WacOS is made for Windows 11, and JanOS offers it
on Windows 10 only as a try.

The logo the PC maker shows in the very first second after power-on is part of the PC's own firmware (BIOS).
No safe tool can change it, and JanOS does not try. JanOS replaces the Windows logo that comes right after it.
See [Shorter maker logo](#optional-a-shorter-maker-logo) to make that first logo show for less time.

## Install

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
| Download and install WacOS? | The Mac desktop. Answer **y**. Its own installer then asks in Portuguese: **s** = yes, **n** = no. Type **1** for the full WacOS, and **s** to start it at every sign-in. |
| Look: 1, 2 or Enter | **1 = Tahoe**: Liquid Glass, the newest macOS look. **2 = Fast**: plain, best for low-power PCs. Enter takes the suggestion for your PC. |
| Use the Mac-style sign-in screen? | Windows 11 24H2 or newer only. If it ever fails, press **Ctrl+Alt+Shift+W** twice to get the Windows one back. |
| Start? | Shows the full list of what will change. **y** to go. |

**5. Click Yes** on the Windows administrator prompt. It appears once, for the restore point, boot logo,
startup and system icons. The restore point can take a minute.

**6. Wait for** *"JanOS is installed"*. It takes 2 to 10 minutes, more if WacOS is downloaded.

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
.\install.cmd -SkipWacOS -SkipSignIn  # leave parts out; also -SkipBootLogo -SkipIcons -SkipFastStartup -SkipRestorePoint
```

### Optional: a shorter maker logo

In the PC's BIOS setup (restart and tap **Del**, **F2** or **Esc**, depending on the maker):

- **Fast Boot**: Enabled.
- **Quiet Boot** / **Show Logo**: whichever keeps the screen clean.

Leave Secure Boot and the boot order as they are unless you know you need to change them.

## Commands

After install, in any new PowerShell or Command Prompt window. There are also Start menu shortcuts in the **JanOS** folder.

| Command | What it does |
|---|---|
| `janos status` | What JanOS changed and whether each part still works |
| `janos look tahoe` | Liquid Glass and real glass, the newest macOS look |
| `janos look fast` | Plain look, lightest on the PC |
| `janos update` | Install the newest JanOS release (SHA-256 checked), keeping your choices |
| `janos uninstall` | Undo JanOS |

## Uninstall

Double-click **uninstall.cmd**, run `janos uninstall`, or use Start menu > JanOS > *Uninstall JanOS*.
It puts back what JanOS changed, using what it noted at install: the Windows boot logo and dots, Fast Startup,
icons, sign-in screen, taskbar, the `janos` command. It asks whether to remove WacOS too.
The restore point stays in Windows, in case you want it.

## Troubleshooting

| Problem | Fix |
|---|---|
| The PC does not start | At power-on, open the boot menu (often **F12**, **F11** or **Esc**) and choose **Windows Boot Manager**. Then run uninstall.cmd. |
| The JanOS logo is gone after a Windows update | Restart once: the boot guard puts it back. `janos status` shows the last check. |
| The sign-in screen does not work | Press **Ctrl+Alt+Shift+W** twice, or Start menu > AuthUX > *Windows default sign-in screen*. |
| Something else went wrong | Start > type `rstrui` > choose the restore point **Before JanOS**. |
| A part says "skipped" | The reason is printed next to it: Legacy BIOS, BitLocker, Secure Boot, or a Windows version too old. |

Logs: `%LOCALAPPDATA%\JanOS\install.log`, and the boot guard's `C:\ProgramData\JanOS\guard.log`.

## For maintainers: publishing a release

1. Change `$JanOSVersion` in `src/common.ps1`, for example to `1.2.0`, and push.
2. Tag and push: `git tag v1.2.0` then `git push origin v1.2.0`.
3. The *Release* workflow builds `JanOS-1.2.0.zip` and publishes it. GitHub shows its SHA-256, and the one-line
   install and `janos update` check it.

Every push is checked by the *Check* workflow. It parses the scripts in Windows PowerShell 5.1, runs
PSScriptAnalyzer, tests the boot logo, and dry-runs the installer on Windows Server 2022 (the Windows 10 path) and
2025 (the Windows 11 path).

If you publish JanOS under another GitHub name, change `$JanOSRepo` in `src/common.ps1` and the name in
`get.ps1` and this README.

## Credits and licenses

JanOS's own scripts and the JanOS logo are under the MIT License ([LICENSE](LICENSE)). JanOS uses, but does not include:

- **WacOS** by renzyxx, the Mac-style desktop: https://github.com/renzyxreal/WacOS.
  It has its own license: free for personal, non-commercial use, and it may not be redistributed.
  That is why JanOS downloads it from its official release on your PC instead of shipping it.
  The Apple fonts, sounds and cursors WacOS offers are downloaded by WacOS's own installer from their sources.
- **HackBGRT** by Lauri Kenttä (MIT License): https://github.com/Metabolix/HackBGRT
- **AuthUX** by the World Windows Federation (GPL-3.0), shipped inside WacOS:
  https://github.com/world-windows-federation/AuthUX

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). JanOS is not affiliated with Apple, Microsoft or the
authors above. Apple, macOS and Mac are trademarks of Apple Inc. No Apple logo, font, icon or sound is
included in this repository.
